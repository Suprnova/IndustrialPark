using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Reflection;
using System.Threading;

namespace IndustrialPark.AssetEditors;

public sealed class AssetMetadataRegistry
{
    internal readonly record struct ResolvedPropertyReferenceFlags(
        bool? IsValidReferenceRequired,
        bool? IgnoreVerification,
        bool? IgnoreReferenceDisplay,
        bool? IsAssetReference = null);

    internal readonly record struct ResolvedEffectiveReferenceFlags(
        bool IsValidReferenceRequired,
        bool IgnoreVerification,
        bool IgnoreReferenceDisplay,
        bool IsAssetReference = false);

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
        public ConcurrentDictionary<(Type OwnerAssetType, Type PhysicalInterfaceType), bool> ExposedPhysicalProperties { get; } = new();
        public ConcurrentDictionary<Type, AssetTypeDescriptionProvider> OverlayProviders { get; } = new();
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
            (_, existing) => PropertyMetadataOverride.MergePropertyOverrides(existing, metadata));
        NotifyMetadataChanged(type);
    }

    public void RegisterPropertyReferenceRules(
        Type type,
        string propertyName,
        bool? isValidReferenceRequired = null,
        bool? ignoreVerification = null,
        bool? ignoreReferenceDisplay = null,
        bool? isAssetReference = null)
    {
        MergeProperty(type, propertyName, new PropertyMetadataOverride
        {
            IsValidReferenceRequired = isValidReferenceRequired,
            IgnoreVerification = ignoreVerification,
            IgnoreReferenceDisplay = ignoreReferenceDisplay,
            IsAssetReference = isAssetReference
        });
    }

    internal IEnumerable<Type> GetRegisteredTypes() => typeOverrides.Keys;

    public bool TryGetTypeOverride(Type type, out TypeMetadataOverride typeOverride) =>
        AssetMetadataHierarchyResolver.TryGetTypeOverride(typeOverrides, type, out typeOverride);

    public bool TryGetPropertyOverride(Type type, string propertyName, out PropertyMetadataOverride propertyOverride) =>
        TryGetPropertyOverrideWithOwner(type, propertyName, out propertyOverride, out _);

    internal bool TryGetPropertyOverrideWithOwner(
        Type type,
        string propertyName,
        out PropertyMetadataOverride propertyOverride,
        out Type declaringOverrideType) =>
        AssetMetadataHierarchyResolver.TryGetPropertyOverrideWithOwner(
            typeOverrides,
            type,
            propertyName,
            out propertyOverride,
            out declaringOverrideType);

    internal ResolvedPropertyReferenceFlags ResolvePropertyReferenceFlags(Type type, string propertyName)
    {
        if (type == null || string.IsNullOrEmpty(propertyName))
            return default;

        ProviderCache cache = GetProviderCache();
        return cache.ResolvedPropertyFlags.GetOrAdd(
            (type, propertyName),
            static (key, self) => AssetMetadataHierarchyResolver.ComputePropertyReferenceFlags(self.typeOverrides, key.Type, key.PropertyName),
            this);
    }

    internal bool? ResolvePropertyFlag(
        Type type,
        string propertyName,
        Func<PropertyMetadataOverride, bool?> selector) =>
        AssetMetadataHierarchyResolver.ResolvePropertyFlag(typeOverrides, type, propertyName, selector);

    public bool HasAnyOverrideForTypeHierarchy(Type type) =>
        AssetMetadataHierarchyResolver.HasAnyOverrideForTypeHierarchy(typeOverrides, type);
}
