using IndustrialPark.Assets;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Threading;

namespace IndustrialPark;

public sealed class PropertyMetadataOverride
{
    public string Category { get; init; }
    public string DisplayName { get; init; }
    public string Description { get; init; }
    public bool? IsBrowsable { get; init; }
    public bool? IsReadOnly { get; init; }
    public Type TypeConverterType { get; init; }
    public Type EditorType { get; init; }
    public Type EditorBaseType { get; init; } = typeof(UITypeEditor);
    public Attribute[] AdditionalAttributes { get; init; }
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

        propertyOverride = null;
        declaringOverrideType = null;
        return false;
    }

    public bool HasAnyOverrideForTypeHierarchy(Type type)
    {
        for (Type current = type; current != null; current = current.BaseType)
        {
            if (typeOverrides.ContainsKey(current))
                return true;
        }
        return false;
    }
}
