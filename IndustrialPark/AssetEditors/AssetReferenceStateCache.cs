using IndustrialPark.Assets;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark.AssetEditors;

internal sealed class AssetReferenceStateCache
{
    private readonly record struct SingleValueCacheKey(Type ComponentType, string PropertyName, bool Required, uint RawId)
    {
        public bool Equals(SingleValueCacheKey other) =>
            RawId == other.RawId
            && Required == other.Required
            && ComponentType == other.ComponentType
            && StringComparer.Ordinal.Equals(PropertyName, other.PropertyName);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(ComponentType);
            hash.Add(PropertyName, StringComparer.Ordinal);
            hash.Add(Required);
            hash.Add(RawId);
            return hash.ToHashCode();
        }
    }

    private readonly struct MultiValueCacheKey(Type componentType, bool required, string[] propertyPath, int hashCode)
    {
        public Type ComponentType { get; } = componentType;
        public bool Required { get; } = required;
        public string[] PropertyPath { get; } = propertyPath;
        public int HashCode { get; } = hashCode;
    }

    private readonly struct MultiValueLookupKey(Type componentType, bool required, IReadOnlyList<string> propertyPath)
    {
        public Type ComponentType { get; } = componentType;
        public bool Required { get; } = required;
        public IReadOnlyList<string> PropertyPath { get; } = propertyPath;
    }

    private sealed class MultiValueCacheKeyComparer
        : IEqualityComparer<MultiValueCacheKey>,
          IAlternateEqualityComparer<MultiValueLookupKey, MultiValueCacheKey>
    {
        public static MultiValueCacheKeyComparer Instance { get; } = new();

        public bool Equals(MultiValueCacheKey x, MultiValueCacheKey y)
        {
            if (x.HashCode != y.HashCode || x.Required != y.Required || x.ComponentType != y.ComponentType)
                return false;

            string[] left = x.PropertyPath;
            string[] right = y.PropertyPath;
            if (left.Length != right.Length)
                return false;

            for (int i = 0; i < left.Length; i++)
            {
                if (!StringComparer.Ordinal.Equals(left[i], right[i]))
                    return false;
            }

            return true;
        }

        public int GetHashCode(MultiValueCacheKey obj) => obj.HashCode;

        public bool Equals(MultiValueLookupKey alternate, MultiValueCacheKey other)
        {
            if (alternate.Required != other.Required || alternate.ComponentType != other.ComponentType)
                return false;

            IReadOnlyList<string> altPath = alternate.PropertyPath;
            string[] otherPath = other.PropertyPath;
            if (altPath.Count != otherPath.Length)
                return false;

            for (int i = 0; i < otherPath.Length; i++)
            {
                if (!StringComparer.Ordinal.Equals(altPath[i], otherPath[i]))
                    return false;
            }

            return true;
        }

        public int GetHashCode(MultiValueLookupKey alternate) =>
            ComputeHashCode(alternate.ComponentType, alternate.Required, alternate.PropertyPath);

        public MultiValueCacheKey Create(MultiValueLookupKey alternate)
        {
            IReadOnlyList<string> path = alternate.PropertyPath;
            var copy = new string[path.Count];
            for (int i = 0; i < copy.Length; i++)
                copy[i] = path[i];

            int hash = ComputeHashCode(alternate.ComponentType, alternate.Required, path);
            return new MultiValueCacheKey(alternate.ComponentType, alternate.Required, copy, hash);
        }

        private static int ComputeHashCode(Type componentType, bool required, IReadOnlyList<string> path)
        {
            var hash = new HashCode();
            hash.Add(componentType);
            hash.Add(required);
            for (int i = 0; i < path.Count; i++)
                hash.Add(path[i], StringComparer.Ordinal);
            return hash.ToHashCode();
        }
    }

    private sealed class SegmentDescriptorCache(long version)
    {
        public long Version { get; } = version;
        public ConcurrentDictionary<(Type OwnerType, Type ParentConverterType, Type ParentPropertyType, string PropertyName), PropertyDescriptor> Descriptors { get; } = new();
    }

    private sealed class SegmentTypeDescriptorContext(object instance, PropertyDescriptor propertyDescriptor) : ITypeDescriptorContext
    {
        public IContainer Container => null;
        public object Instance => instance;
        public PropertyDescriptor PropertyDescriptor => propertyDescriptor;
        public object GetService(Type serviceType) => null;
        public void OnComponentChanged() { }
        public bool OnComponentChanging() => true;
    }

    private static SegmentDescriptorCache segmentCache = new(AssetMetadataRegistry.Default.Version);

    private static SegmentDescriptorCache GetSegmentCache()
    {
        long currentVersion = AssetMetadataRegistry.Default.Version;
        SegmentDescriptorCache current = Volatile.Read(ref segmentCache);
        if (current != null && current.Version == currentVersion)
            return current;

        var updated = new SegmentDescriptorCache(currentVersion);
        SegmentDescriptorCache previous = Interlocked.CompareExchange(ref segmentCache, updated, current);
        if (previous == current)
            return updated;

        return previous != null && previous.Version == currentVersion ? previous : updated;
    }

    internal static void ClearSegmentDescriptorCache()
    {
        Volatile.Write(ref segmentCache, new SegmentDescriptorCache(AssetMetadataRegistry.Default.Version));
    }

    internal static PropertyDescriptor ResolveSegmentProperty(
        object value,
        string propertyName,
        PropertyDescriptor parentProperty = null)
    {
        if (value == null || string.IsNullOrEmpty(propertyName))
            return null;

        if (value is ICustomTypeDescriptor || value is Array)
            return ResolveSegmentPropertyUncached(value, propertyName, parentProperty);

        SegmentDescriptorCache currentCache = GetSegmentCache();
        Type parentConverterType = parentProperty?.Converter?.GetType();
        Type parentPropertyType = parentProperty?.PropertyType;
        return currentCache.Descriptors.GetOrAdd(
            (value.GetType(), parentConverterType, parentPropertyType, propertyName),
            static (key, state) => ResolveSegmentPropertyUncached(state.Value, key.PropertyName, state.ParentProperty),
            (Value: value, ParentProperty: parentProperty));
    }

    private static PropertyDescriptor ResolveSegmentPropertyUncached(
        object value,
        string propertyName,
        PropertyDescriptor parentProperty)
    {
        PropertyDescriptor property = TypeDescriptor.GetProperties(value)[propertyName];
        if (property != null)
            return property;

        if (parentProperty?.Converter is TypeConverter parentConverter && parentConverter.GetPropertiesSupported())
        {
            property = parentConverter.GetProperties(new SegmentTypeDescriptorContext(value, parentProperty), value)?[propertyName];
            if (property != null)
                return property;
        }

        return TypeDescriptor.GetConverter(value).GetProperties(value)?[propertyName];
    }

    private readonly Func<uint, bool, AssetReferencePropertyGrid.ReferenceState> stateResolver;
    private readonly Dictionary<SingleValueCacheKey, AssetReferencePropertyGrid.ReferenceState> singleValueCache = new();
    private readonly Dictionary<MultiValueCacheKey, AssetReferencePropertyGrid.ReferenceState> multiValueCache = new(MultiValueCacheKeyComparer.Instance);
    private readonly List<string> pathBuffer = [];
    private long metadataVersion = AssetMetadataRegistry.Default.Version;

    public AssetReferenceStateCache(
        Func<uint, bool, AssetReferencePropertyGrid.ReferenceState> stateResolver = null)
    {
        this.stateResolver = stateResolver ?? AssetReferencePropertyGrid.GetReferenceState;
    }

    private void EnsureMetadataVersionCurrent()
    {
        long currentVersion = AssetMetadataRegistry.Default.Version;
        if (metadataVersion != currentVersion)
        {
            metadataVersion = currentVersion;
            singleValueCache.Clear();
            multiValueCache.Clear();
        }
    }

    public long SelectionGeneration { get; private set; }
    public long ReferenceGeneration { get; private set; }
    public long ValueGeneration { get; private set; }
    public int CachedEntryCount => singleValueCache.Count + multiValueCache.Count;

    public void InvalidateSelection()
    {
        SelectionGeneration++;
        singleValueCache.Clear();
        multiValueCache.Clear();
    }

    public void InvalidatePropertyValues()
    {
        ValueGeneration++;
        singleValueCache.Clear();
        multiValueCache.Clear();
    }

    public void InvalidateReferences()
    {
        ReferenceGeneration++;
        singleValueCache.Clear();
        multiValueCache.Clear();
    }

    public IReadOnlyList<string> BuildPropertyPath(GridItem item)
    {
        pathBuffer.Clear();
        for (GridItem current = item; current != null; current = current.Parent)
        {
            if (current.PropertyDescriptor != null)
                pathBuffer.Add(current.PropertyDescriptor.Name);
        }
        pathBuffer.Reverse();
        return pathBuffer;
    }

    public AssetReferencePropertyGrid.ReferenceState GetOrResolveSingleValue(
        PropertyDescriptor itemProperty,
        IReadOnlyList<string> propertyPath,
        object itemValue)
    {
        return GetOrResolveSingleValue(itemProperty, propertyPath, itemValue, out _);
    }

    public AssetReferencePropertyGrid.ReferenceState GetOrResolveSingleValue(
        PropertyDescriptor itemProperty,
        IReadOnlyList<string> propertyPath,
        object itemValue,
        out bool cacheHit)
    {
        cacheHit = false;

        if (!AssetReferencePropertyGrid.IsAssetReferenceProperty(itemProperty))
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        EnsureMetadataVersionCurrent();

        AttributeCollection attributes = itemProperty.Attributes;
        if (AssetReferencePropertyGrid.IsIgnoreReferenceDisplay(itemProperty, attributes))
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        if (!AssetReferencePropertyGrid.TryGetAssetIdValue(itemValue, out uint rawId))
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        bool required = AssetReferencePropertyGrid.IsValidReferenceRequired(itemProperty, attributes);
        var cacheKey = new SingleValueCacheKey(itemProperty.ComponentType, itemProperty.Name, required, rawId);
        if (singleValueCache.TryGetValue(cacheKey, out AssetReferencePropertyGrid.ReferenceState cachedState))
        {
            cacheHit = true;
            return cachedState;
        }

        AssetReferencePropertyGrid.ReferenceState resolved = stateResolver(rawId, required);
        singleValueCache[cacheKey] = resolved;
        return resolved;
    }

    public AssetReferencePropertyGrid.ReferenceState GetOrResolve(
        PropertyDescriptor itemProperty,
        IReadOnlyList<string> propertyPath,
        IEnumerable<object> selectedObjects)
    {
        return GetOrResolve(itemProperty, propertyPath, selectedObjects, out _);
    }

    public AssetReferencePropertyGrid.ReferenceState GetOrResolve(
        PropertyDescriptor itemProperty,
        IReadOnlyList<string> propertyPath,
        IEnumerable<object> selectedObjects,
        out bool cacheHit)
    {
        cacheHit = false;

        if (!AssetReferencePropertyGrid.IsAssetReferenceProperty(itemProperty))
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        EnsureMetadataVersionCurrent();

        AttributeCollection attributes = itemProperty.Attributes;
        if (AssetReferencePropertyGrid.IsIgnoreReferenceDisplay(itemProperty, attributes))
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        if (selectedObjects == null || propertyPath == null || propertyPath.Count == 0)
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        bool required = AssetReferencePropertyGrid.IsValidReferenceRequired(itemProperty, attributes);
        Dictionary<MultiValueCacheKey, AssetReferencePropertyGrid.ReferenceState>.AlternateLookup<MultiValueLookupKey> lookup =
            multiValueCache.GetAlternateLookup<MultiValueLookupKey>();
        var lookupKey = new MultiValueLookupKey(itemProperty.ComponentType, required, propertyPath);
        if (lookup.TryGetValue(lookupKey, out AssetReferencePropertyGrid.ReferenceState cachedState))
        {
            cacheHit = true;
            return cachedState;
        }

        AssetReferencePropertyGrid.ReferenceState resolved = ResolveAcrossSelectedObjects(propertyPath, selectedObjects, required, stateResolver);
        lookup[lookupKey] = resolved;
        return resolved;
    }

    internal static AssetReferencePropertyGrid.ReferenceState ResolveAcrossSelectedObjects(
        IEnumerable<string> propertyPath,
        IEnumerable<object> selectedObjects,
        bool required,
        Func<uint, bool, AssetReferencePropertyGrid.ReferenceState> stateResolver)
    {
        if (selectedObjects == null || propertyPath == null)
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        IReadOnlyList<string> segments = propertyPath as IReadOnlyList<string> ?? propertyPath.ToArray();
        if (segments.Count == 0)
            return AssetReferencePropertyGrid.ReferenceState.Normal;

        Func<uint, bool, AssetReferencePropertyGrid.ReferenceState> resolver =
            stateResolver ?? AssetReferencePropertyGrid.GetReferenceState;

        AssetReferencePropertyGrid.ReferenceState state = AssetReferencePropertyGrid.ReferenceState.Normal;
        foreach (object selected in selectedObjects)
        {
            object value = selected;
            PropertyDescriptor previousProperty = null;
            for (int i = 0; i < segments.Count; i++)
            {
                if (value == null)
                    break;

                string name = segments[i];
                PropertyDescriptor property = ResolveSegmentProperty(value, name, previousProperty);
                if (property == null)
                {
                    value = null;
                    break;
                }

                object owner = value is ICustomTypeDescriptor descriptor ? descriptor.GetPropertyOwner(property) : value;
                value = property.GetValue(owner);
                previousProperty = property;
            }

            if ((previousProperty == null || AssetReferencePropertyGrid.IsAssetReferenceProperty(previousProperty))
                && AssetReferencePropertyGrid.TryGetAssetIdValue(value, out uint reference))
            {
                AssetReferencePropertyGrid.ReferenceState currentState = resolver(reference, required);
                if (currentState == AssetReferencePropertyGrid.ReferenceState.RequiredZero)
                    return currentState;
                if (currentState == AssetReferencePropertyGrid.ReferenceState.NotLoaded)
                    state = currentState;
            }
        }

        return state;
    }
}
