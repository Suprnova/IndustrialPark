using IndustrialPark.Assets;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Reflection;
using System.Threading;

namespace IndustrialPark;

public sealed class PropertyMetadataOverride
{
    public string Category { get; init; }
    public string DisplayName { get; init; }
    public string Description { get; init; }
    public bool? IsBrowsable { get; init; }
    public bool? IsReadOnly { get; init; }
    public bool? IsValidReferenceRequired { get; init; }
    public bool? IgnoreVerification { get; init; }
    public bool? IgnoreReferenceDisplay { get; init; }
    public Type TypeConverterType { get; init; }
    public Type EditorType { get; init; }
    public Type EditorBaseType { get; init; } = typeof(UITypeEditor);
    public Attribute[] AdditionalAttributes { get; init; }
    public Action<object, object> AfterSetValue { get; init; }
}

public sealed class TypeMetadataOverride
{
    public TypeMetadataOverride()
    {
        Properties = new ConcurrentDictionary<string, PropertyMetadataOverride>(StringComparer.Ordinal);
    }

    internal TypeMetadataOverride(
        Type typeConverterType,
        Type editorType,
        Type editorBaseType,
        ConcurrentDictionary<string, PropertyMetadataOverride> properties)
    {
        TypeConverterType = typeConverterType;
        EditorType = editorType;
        EditorBaseType = editorBaseType ?? typeof(UITypeEditor);
        Properties = properties ?? new ConcurrentDictionary<string, PropertyMetadataOverride>(StringComparer.Ordinal);
    }

    public Type TypeConverterType { get; set; }
    public Type EditorType { get; set; }
    public Type EditorBaseType { get; set; } = typeof(UITypeEditor);
    public ConcurrentDictionary<string, PropertyMetadataOverride> Properties { get; }
}

public sealed class AssetMetadataRegistry
{
    internal readonly record struct ResolvedPropertyReferenceFlags(
        bool? IsValidReferenceRequired,
        bool? IgnoreVerification,
        bool? IgnoreReferenceDisplay);

    internal readonly record struct ResolvedEffectiveReferenceFlags(
        bool IsValidReferenceRequired,
        bool IgnoreVerification,
        bool IgnoreReferenceDisplay);

    internal sealed class ProviderCache(long version)
    {
        public long Version { get; } = version;
        public ConcurrentDictionary<Type, TypeConverter> Converters { get; } = new();
        public ConcurrentDictionary<Type, object> Editors { get; } = new();
        public ConcurrentDictionary<Type, PropertyDescriptor[]> UnfilteredProperties { get; } = new();
        public ConcurrentDictionary<Type, PropertyDescriptorCollection> UnfilteredPropertyCollections { get; } = new();
        public ConcurrentDictionary<Type, PropertyDescriptorCollection> BrowsablePropertyCollections { get; } = new();
        public ConcurrentDictionary<(Type TargetType, AttributeFilterKey Filter), PropertyDescriptorCollection> FilteredPropertyCollections { get; } = new();
        public ConcurrentDictionary<Type, AttributeCollection> Attributes { get; } = new();
        public ConcurrentDictionary<(Type Type, string PropertyName), ResolvedPropertyReferenceFlags> ResolvedPropertyFlags { get; } = new();
        public ConcurrentDictionary<(Type TargetType, Type ViewType, PropertyInfo Property), ResolvedEffectiveReferenceFlags> ResolvedEffectivePropertyInfoFlags { get; } = new();
        public ConcurrentDictionary<(Type TargetType, Type ViewType, string PropertyName), ResolvedEffectiveReferenceFlags> ResolvedEffectiveNamedPropertyFlags { get; } = new();
    }

    private sealed class RegistrationBatchScope(AssetMetadataRegistry owner) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
                owner.EndRegistrationBatch();
        }
    }

    public static AssetMetadataRegistry Default { get; } = new();

    private static readonly ConcurrentDictionary<Type, Type[]> TypeInterfacesCache = new();

    private static Type[] GetCachedInterfaces(Type type) =>
        TypeInterfacesCache.GetOrAdd(type, static t => t.GetInterfaces());

    private readonly ConcurrentDictionary<Type, TypeMetadataOverride> typeOverrides = new();
    private readonly Action<Type> refreshType;
    private readonly object batchLock = new();
    private int activeBatchDepth;
    private bool batchHasChanges;
    private HashSet<Type> pendingRefreshTypes;
    private ProviderCache providerCache;
    private long version;

    public AssetMetadataRegistry()
        : this(TypeDescriptor.Refresh)
    {
    }

    internal AssetMetadataRegistry(Action<Type> refreshType)
    {
        this.refreshType = refreshType ?? TypeDescriptor.Refresh;
    }

    internal long Version => Volatile.Read(ref version);

    internal ProviderCache GetProviderCache()
    {
        long currentVersion = Version;
        ProviderCache current = Volatile.Read(ref providerCache);
        if (current != null && current.Version == currentVersion)
            return current;

        var updated = new ProviderCache(currentVersion);
        ProviderCache previous = Interlocked.CompareExchange(ref providerCache, updated, current);
        if (previous == current)
            return updated;

        return previous != null && previous.Version == currentVersion ? previous : updated;
    }

    internal IDisposable BeginRegistrationBatch()
    {
        lock (batchLock)
        {
            activeBatchDepth++;
        }

        return new RegistrationBatchScope(this);
    }

    private void EndRegistrationBatch()
    {
        bool shouldBumpVersion = false;
        Type[] typesToRefresh = null;

        lock (batchLock)
        {
            if (activeBatchDepth <= 0)
                return;

            activeBatchDepth--;
            if (activeBatchDepth == 0)
            {
                shouldBumpVersion = batchHasChanges;
                batchHasChanges = false;
                if (pendingRefreshTypes != null && pendingRefreshTypes.Count > 0)
                {
                    typesToRefresh = new Type[pendingRefreshTypes.Count];
                    pendingRefreshTypes.CopyTo(typesToRefresh);
                    pendingRefreshTypes.Clear();
                }
            }
        }

        if (shouldBumpVersion)
            Interlocked.Increment(ref version);

        if (typesToRefresh != null)
        {
            for (int i = 0; i < typesToRefresh.Length; i++)
                refreshType(typesToRefresh[i]);
        }
    }

    internal void NotifyMetadataChanged(Type type)
    {
        bool deferred = false;
        lock (batchLock)
        {
            if (activeBatchDepth > 0)
            {
                batchHasChanges = true;
                if (type != null)
                {
                    pendingRefreshTypes ??= new HashSet<Type>();
                    pendingRefreshTypes.Add(type);
                }

                deferred = true;
            }
        }

        if (!deferred)
        {
            Interlocked.Increment(ref version);
            if (type != null)
                refreshType(type);
        }
    }

    public void RegisterType(Type type, Type typeConverterType = null, Type editorType = null, Type editorBaseType = null)
    {
        if (type == null)
            throw new ArgumentNullException(nameof(type));

        typeOverrides.AddOrUpdate(
            type,
            _ => new TypeMetadataOverride(
                typeConverterType,
                editorType,
                editorType != null ? (editorBaseType ?? typeof(UITypeEditor)) : typeof(UITypeEditor),
                properties: null),
            (_, existing) => new TypeMetadataOverride(
                typeConverterType ?? existing.TypeConverterType,
                editorType ?? existing.EditorType,
                editorType != null ? (editorBaseType ?? typeof(UITypeEditor)) : existing.EditorBaseType,
                existing.Properties));

        NotifyMetadataChanged(type);
    }

    public void RegisterProperty(Type type, string propertyName, PropertyMetadataOverride metadata)
    {
        if (type == null)
            throw new ArgumentNullException(nameof(type));
        if (string.IsNullOrEmpty(propertyName))
            throw new ArgumentException("Property name is required.", nameof(propertyName));
        if (metadata == null)
            throw new ArgumentNullException(nameof(metadata));

        var entry = typeOverrides.GetOrAdd(type, static _ => new TypeMetadataOverride());
        entry.Properties[propertyName] = metadata;
        NotifyMetadataChanged(type);
    }

    public void MergeProperty(Type type, string propertyName, PropertyMetadataOverride metadata)
    {
        if (type == null)
            throw new ArgumentNullException(nameof(type));
        if (string.IsNullOrEmpty(propertyName))
            throw new ArgumentException("Property name is required.", nameof(propertyName));
        if (metadata == null)
            throw new ArgumentNullException(nameof(metadata));

        var entry = typeOverrides.GetOrAdd(type, static _ => new TypeMetadataOverride());
        entry.Properties.AddOrUpdate(
            propertyName,
            _ => metadata,
            (_, existing) => MergePropertyOverrides(existing, metadata));
        NotifyMetadataChanged(type);
    }

    public void RegisterPropertyReferenceRules(
        Type type,
        string propertyName,
        bool? isValidReferenceRequired = null,
        bool? ignoreVerification = null,
        bool? ignoreReferenceDisplay = null)
    {
        MergeProperty(type, propertyName, new PropertyMetadataOverride
        {
            IsValidReferenceRequired = isValidReferenceRequired,
            IgnoreVerification = ignoreVerification,
            IgnoreReferenceDisplay = ignoreReferenceDisplay
        });
    }

    private static PropertyMetadataOverride MergePropertyOverrides(
        PropertyMetadataOverride existing,
        PropertyMetadataOverride incoming)
    {
        if (existing == null)
            return incoming;

        Attribute[] mergedAdditionalAttributes;
        if (existing.AdditionalAttributes == null || existing.AdditionalAttributes.Length == 0)
        {
            mergedAdditionalAttributes = incoming.AdditionalAttributes;
        }
        else if (incoming.AdditionalAttributes == null || incoming.AdditionalAttributes.Length == 0)
        {
            mergedAdditionalAttributes = existing.AdditionalAttributes;
        }
        else
        {
            mergedAdditionalAttributes = new Attribute[existing.AdditionalAttributes.Length + incoming.AdditionalAttributes.Length];
            Array.Copy(existing.AdditionalAttributes, 0, mergedAdditionalAttributes, 0, existing.AdditionalAttributes.Length);
            Array.Copy(incoming.AdditionalAttributes, 0, mergedAdditionalAttributes, existing.AdditionalAttributes.Length, incoming.AdditionalAttributes.Length);
        }

        return new PropertyMetadataOverride
        {
            Category = incoming.Category ?? existing.Category,
            DisplayName = incoming.DisplayName ?? existing.DisplayName,
            Description = incoming.Description ?? existing.Description,
            IsBrowsable = incoming.IsBrowsable ?? existing.IsBrowsable,
            IsReadOnly = incoming.IsReadOnly ?? existing.IsReadOnly,
            IsValidReferenceRequired = incoming.IsValidReferenceRequired ?? existing.IsValidReferenceRequired,
            IgnoreVerification = incoming.IgnoreVerification ?? existing.IgnoreVerification,
            IgnoreReferenceDisplay = incoming.IgnoreReferenceDisplay ?? existing.IgnoreReferenceDisplay,
            TypeConverterType = incoming.TypeConverterType ?? existing.TypeConverterType,
            EditorType = incoming.EditorType ?? existing.EditorType,
            EditorBaseType = incoming.EditorType != null
                ? (incoming.EditorBaseType ?? typeof(UITypeEditor))
                : (existing.EditorBaseType ?? typeof(UITypeEditor)),
            AdditionalAttributes = mergedAdditionalAttributes,
            AfterSetValue = incoming.AfterSetValue ?? existing.AfterSetValue
        };
    }

    internal IEnumerable<Type> GetRegisteredTypes() => typeOverrides.Keys;

    public bool TryGetTypeOverride(Type type, out TypeMetadataOverride typeOverride)
    {
        for (Type current = type; current != null; current = current.BaseType)
        {
            if (typeOverrides.TryGetValue(current, out var candidate) &&
                (candidate.TypeConverterType != null || candidate.EditorType != null))
            {
                typeOverride = candidate;
                return true;
            }
        }

        typeOverride = null;
        return false;
    }

    public bool TryGetPropertyOverride(Type type, string propertyName, out PropertyMetadataOverride propertyOverride) =>
        TryGetPropertyOverrideWithOwner(type, propertyName, out propertyOverride, out _);

    internal bool TryGetPropertyOverrideWithOwner(
        Type type,
        string propertyName,
        out PropertyMetadataOverride propertyOverride,
        out Type declaringOverrideType)
    {
        if (type == null || string.IsNullOrEmpty(propertyName))
        {
            propertyOverride = null;
            declaringOverrideType = null;
            return false;
        }

        for (Type current = type; current != null; current = current.BaseType)
        {
            if (typeOverrides.TryGetValue(current, out var candidate) &&
                candidate.Properties.TryGetValue(propertyName, out propertyOverride))
            {
                declaringOverrideType = current;
                return true;
            }
        }

        Type bestInterface = null;
        PropertyMetadataOverride bestOverride = null;
        foreach (Type iface in GetCachedInterfaces(type))
        {
            if (typeOverrides.TryGetValue(iface, out var candidate) &&
                candidate.Properties.TryGetValue(propertyName, out var candidateOverride))
            {
                if (bestInterface == null || bestInterface.IsAssignableFrom(iface))
                {
                    bestInterface = iface;
                    bestOverride = candidateOverride;
                }
            }
        }

        if (bestOverride != null)
        {
            propertyOverride = bestOverride;
            declaringOverrideType = bestInterface;
            return true;
        }

        propertyOverride = null;
        declaringOverrideType = null;
        return false;
    }

    internal ResolvedPropertyReferenceFlags ResolvePropertyReferenceFlags(Type type, string propertyName)
    {
        if (type == null || string.IsNullOrEmpty(propertyName))
            return default;

        ProviderCache cache = GetProviderCache();
        return cache.ResolvedPropertyFlags.GetOrAdd(
            (type, propertyName),
            static (key, self) => self.ComputePropertyReferenceFlags(key.Type, key.PropertyName),
            this);
    }

    private ResolvedPropertyReferenceFlags ComputePropertyReferenceFlags(Type type, string propertyName)
    {
        bool? isValidReferenceRequired = null;
        bool? ignoreVerification = null;
        bool? ignoreReferenceDisplay = null;

        for (Type current = type; current != null; current = current.BaseType)
        {
            if (typeOverrides.TryGetValue(current, out var candidate) &&
                candidate.Properties.TryGetValue(propertyName, out var propOverride))
            {
                if (!isValidReferenceRequired.HasValue && propOverride.IsValidReferenceRequired.HasValue)
                    isValidReferenceRequired = propOverride.IsValidReferenceRequired.Value;
                if (!ignoreVerification.HasValue && propOverride.IgnoreVerification.HasValue)
                    ignoreVerification = propOverride.IgnoreVerification.Value;
                if (!ignoreReferenceDisplay.HasValue && propOverride.IgnoreReferenceDisplay.HasValue)
                    ignoreReferenceDisplay = propOverride.IgnoreReferenceDisplay.Value;

                if (isValidReferenceRequired.HasValue && ignoreVerification.HasValue && ignoreReferenceDisplay.HasValue)
                    return new ResolvedPropertyReferenceFlags(isValidReferenceRequired, ignoreVerification, ignoreReferenceDisplay);
            }
        }

        Type bestRequiredInterface = null;
        Type bestIgnoreVerificationInterface = null;
        Type bestIgnoreReferenceDisplayInterface = null;
        bool? ifaceRequired = null;
        bool? ifaceIgnoreVerification = null;
        bool? ifaceIgnoreReferenceDisplay = null;

        foreach (Type iface in GetCachedInterfaces(type))
        {
            if (typeOverrides.TryGetValue(iface, out var candidate) &&
                candidate.Properties.TryGetValue(propertyName, out var propOverride))
            {
                if (!isValidReferenceRequired.HasValue &&
                    propOverride.IsValidReferenceRequired.HasValue &&
                    (bestRequiredInterface == null || bestRequiredInterface.IsAssignableFrom(iface)))
                {
                    bestRequiredInterface = iface;
                    ifaceRequired = propOverride.IsValidReferenceRequired.Value;
                }

                if (!ignoreVerification.HasValue &&
                    propOverride.IgnoreVerification.HasValue &&
                    (bestIgnoreVerificationInterface == null || bestIgnoreVerificationInterface.IsAssignableFrom(iface)))
                {
                    bestIgnoreVerificationInterface = iface;
                    ifaceIgnoreVerification = propOverride.IgnoreVerification.Value;
                }

                if (!ignoreReferenceDisplay.HasValue &&
                    propOverride.IgnoreReferenceDisplay.HasValue &&
                    (bestIgnoreReferenceDisplayInterface == null || bestIgnoreReferenceDisplayInterface.IsAssignableFrom(iface)))
                {
                    bestIgnoreReferenceDisplayInterface = iface;
                    ifaceIgnoreReferenceDisplay = propOverride.IgnoreReferenceDisplay.Value;
                }
            }
        }

        return new ResolvedPropertyReferenceFlags(
            isValidReferenceRequired ?? ifaceRequired,
            ignoreVerification ?? ifaceIgnoreVerification,
            ignoreReferenceDisplay ?? ifaceIgnoreReferenceDisplay);
    }

    internal bool? ResolvePropertyFlag(
        Type type,
        string propertyName,
        Func<PropertyMetadataOverride, bool?> selector)
    {
        if (type == null || string.IsNullOrEmpty(propertyName) || selector == null)
            return null;

        for (Type current = type; current != null; current = current.BaseType)
        {
            if (typeOverrides.TryGetValue(current, out var candidate) &&
                candidate.Properties.TryGetValue(propertyName, out var propOverride))
            {
                bool? value = selector(propOverride);
                if (value.HasValue)
                    return value.Value;
            }
        }

        Type bestInterface = null;
        bool? bestValue = null;
        foreach (Type iface in GetCachedInterfaces(type))
        {
            if (typeOverrides.TryGetValue(iface, out var candidate) &&
                candidate.Properties.TryGetValue(propertyName, out var propOverride))
            {
                bool? value = selector(propOverride);
                if (value.HasValue && (bestInterface == null || bestInterface.IsAssignableFrom(iface)))
                {
                    bestInterface = iface;
                    bestValue = value.Value;
                }
            }
        }

        return bestValue;
    }

    public bool HasAnyOverrideForTypeHierarchy(Type type)
    {
        if (type == null)
            return false;

        for (Type current = type; current != null; current = current.BaseType)
        {
            if (typeOverrides.ContainsKey(current))
                return true;
        }

        foreach (Type iface in GetCachedInterfaces(type))
        {
            if (typeOverrides.ContainsKey(iface))
                return true;
        }

        return false;
    }
}
