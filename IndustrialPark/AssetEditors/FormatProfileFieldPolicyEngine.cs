using EvilHop.Assets;
using EvilHop.Serialization;
using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Instantiable policy engine that owns a lazy <see cref="FormatProfilePolicyIndex"/>, per-instance
/// query caches, BFS reachability traversal, and unified logical/physical hidden-property evaluation.
/// </summary>
internal sealed class FormatProfileFieldPolicyEngine
{
    private const string PhysicalPrefix = FormatProfilePolicyIndexBuilder.PhysicalPrefix;

    private static readonly FrozenSet<string> EmptySet = FrozenSet<string>.Empty;

    private readonly IFormatProfileSchemaProvider _schemaProvider;
    private readonly Lazy<FormatProfilePolicyIndex> _index;

    private readonly ConcurrentDictionary<(Type OwnerType, FormatProfile Profile), FrozenSet<string>> _hiddenPropertiesCache = new();
    private readonly ConcurrentDictionary<(Type OwnerType, FormatProfile Profile), FrozenSet<string>> _hiddenPhysicalPropertiesCache = new();
    private readonly ConcurrentDictionary<(Type OwnerType, FormatProfile Profile), bool> _needsProfileContextCache = new();
    private readonly ConcurrentDictionary<(FrozenSet<string> First, FrozenSet<string> Second), FrozenSet<string>> _combinedHiddenSetsCache = new();

    internal FormatProfileFieldPolicyEngine(IFormatProfileSchemaProvider schemaProvider)
    {
        ArgumentNullException.ThrowIfNull(schemaProvider);
        _schemaProvider = schemaProvider;
        _index = new Lazy<FormatProfilePolicyIndex>(() => FormatProfilePolicyIndexBuilder.Build(_schemaProvider));
    }

    internal FrozenSet<string> GetHiddenProperties(Type ownerType, FormatProfile profile)
    {
        if (ownerType == null || profile == null || profile.Platform == null)
            return EmptySet;

        var key = (ownerType, profile);
        if (_hiddenPropertiesCache.TryGetValue(key, out FrozenSet<string> cached))
            return cached;

        return _hiddenPropertiesCache.GetOrAdd(
            key,
            static (k, engine) => engine.ComputeHiddenProperties(k.OwnerType, k.Profile),
            this);
    }

    internal FrozenSet<string> GetHiddenPhysicalProperties(Type ownerType, FormatProfile profile)
    {
        if (ownerType == null || profile == null || profile.Platform == null)
            return EmptySet;

        var key = (ownerType, profile);
        if (_hiddenPhysicalPropertiesCache.TryGetValue(key, out FrozenSet<string> cached))
            return cached;

        return _hiddenPhysicalPropertiesCache.GetOrAdd(
            key,
            static (k, engine) => engine.ComputeHiddenPhysicalProperties(k.OwnerType, k.Profile),
            this);
    }

    internal bool NeedsProfileContext(Type ownerType, FormatProfile profile)
    {
        if (ownerType == null || profile == null || profile.Platform == null)
            return false;

        var key = (ownerType, profile);
        if (_needsProfileContextCache.TryGetValue(key, out bool cached))
            return cached;

        return _needsProfileContextCache.GetOrAdd(
            key,
            static (k, engine) => engine.ComputeNeedsProfileContext(k.OwnerType, k.Profile),
            this);
    }

    internal FrozenSet<string> CombineHiddenProperties(FrozenSet<string> first, FrozenSet<string> second)
    {
        if (first == null || first.Count == 0)
            return second ?? EmptySet;
        if (second == null || second.Count == 0)
            return first;
        if (ReferenceEquals(first, second))
            return first;

        var key = (first, second);
        if (_combinedHiddenSetsCache.TryGetValue(key, out FrozenSet<string> cached))
            return cached;

        return _combinedHiddenSetsCache.GetOrAdd(
            key,
            static k =>
            {
                var merged = new HashSet<string>(k.First, StringComparer.Ordinal);
                merged.UnionWith(k.Second);
                return merged.ToFrozenSet(StringComparer.Ordinal);
            });
    }

    internal bool IsHidden(Type ownerType, string propertyName, FormatProfile profile)
    {
        if (propertyName == null)
            return false;

        return GetHiddenProperties(ownerType, profile).Contains(propertyName);
    }

    internal bool IsPhysicalPropertyHidden(Type ownerAssetType, string propertyName, FormatProfile profile)
    {
        if (propertyName == null)
            return false;

        return GetHiddenPhysicalProperties(ownerAssetType, profile).Contains(propertyName);
    }

    internal bool HidesAnyProperty(Type ownerType, FormatProfile profile) =>
        GetHiddenProperties(ownerType, profile).Count > 0;

    internal bool HidesAnyPhysicalProperty(Type ownerAssetType, FormatProfile profile) =>
        GetHiddenPhysicalProperties(ownerAssetType, profile).Count > 0;

    private FrozenSet<string> ComputeHiddenProperties(Type ownerType, FormatProfile profile)
    {
        FormatProfilePolicyIndex index = _index.Value;

        if (index.AllLogicalPropertiesByAsset.TryGetValue(ownerType, out FrozenSet<string> allLogical))
        {
            IReadOnlyList<FieldPath> activePaths = _schemaProvider.GetFieldPaths(ownerType, profile);
            if (activePaths.Count == 0)
                return EmptySet;

            var present = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < activePaths.Count; i++)
            {
                FieldPath fieldPath = activePaths[i];
                if (fieldPath.Surface == FieldSurface.Logical)
                    present.Add(FormatProfilePathReflection.ExtractFirstSegment(fieldPath.Path));
            }

            if (present.Count == 0)
                return EmptySet;

            return ComputeDifference(allLogical, present);
        }

        if (typeof(Asset).IsAssignableFrom(ownerType))
            return EmptySet;

        return ComputeNestedHiddenProperties(index, ownerType, profile, physicalOnly: false);
    }

    private FrozenSet<string> ComputeHiddenPhysicalProperties(Type ownerType, FormatProfile profile)
    {
        FormatProfilePolicyIndex index = _index.Value;

        if (index.AllPhysicalPropertiesByAsset.TryGetValue(ownerType, out FrozenSet<string> allPhysical))
        {
            IReadOnlyList<FieldPath> activePaths = _schemaProvider.GetFieldPaths(ownerType, profile);
            if (activePaths.Count == 0)
                return EmptySet;

            var present = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < activePaths.Count; i++)
            {
                FieldPath fieldPath = activePaths[i];
                if (fieldPath.Surface == FieldSurface.Physical &&
                    fieldPath.Path.StartsWith(PhysicalPrefix, StringComparison.Ordinal))
                {
                    present.Add(FormatProfilePathReflection.ExtractFirstSegment(fieldPath.Path.AsSpan(PhysicalPrefix.Length)));
                }
            }

            if (present.Count == 0)
                return EmptySet;

            return ComputeDifference(allPhysical, present);
        }

        if (typeof(Asset).IsAssignableFrom(ownerType))
            return EmptySet;

        return ComputeNestedHiddenProperties(index, ownerType, profile, physicalOnly: true);
    }

    private FrozenSet<string> ComputeNestedHiddenProperties(
        FormatProfilePolicyIndex index,
        Type ownerType,
        FormatProfile profile,
        bool physicalOnly)
    {
        List<NestedTypeMetadata> matchedNested = FindNestedTypeMetadataChain(index, ownerType);
        if (matchedNested == null)
            return EmptySet;

        var present = new HashSet<string>(StringComparer.Ordinal);
        HashSet<string> allCombined = null;
        FrozenSet<string> singleAll = null;
        int matchedMetadataCount = 0;

        for (int m = 0; m < matchedNested.Count; m++)
        {
            NestedTypeMetadata nested = matchedNested[m];
            FrozenSet<string> allForNested = physicalOnly ? nested.AllPhysicalProperties : nested.AllProperties;
            if (allForNested.Count == 0)
                continue;

            matchedMetadataCount++;
            if (matchedMetadataCount == 1)
            {
                singleAll = allForNested;
            }
            else
            {
                allCombined ??= new HashSet<string>(singleAll, StringComparer.Ordinal);
                allCombined.UnionWith(allForNested);
            }

            (Type OwnerAssetType, string PathPrefix)[] owners = nested.Owners;
            for (int i = 0; i < owners.Length; i++)
            {
                (Type ownerAssetType, string pathPrefix) = owners[i];
                IReadOnlyList<FieldPath> activePaths = _schemaProvider.GetFieldPaths(ownerAssetType, profile);
                if (activePaths.Count == 0)
                    continue;

                for (int j = 0; j < activePaths.Count; j++)
                {
                    FieldPath fieldPath = activePaths[j];
                    if (physicalOnly)
                    {
                        if (fieldPath.Surface != FieldSurface.Physical)
                            continue;
                    }
                    else
                    {
                        if (fieldPath.Surface is not (FieldSurface.Logical or FieldSurface.Physical))
                            continue;
                    }

                    string path = fieldPath.Path;
                    if (!path.StartsWith(pathPrefix, StringComparison.Ordinal))
                        continue;

                    ReadOnlySpan<char> remainder = path.AsSpan(pathPrefix.Length);
                    if (physicalOnly)
                    {
                        if (remainder.StartsWith(PhysicalPrefix, StringComparison.Ordinal))
                            present.Add(FormatProfilePathReflection.ExtractFirstSegment(remainder[PhysicalPrefix.Length..]));
                    }
                    else
                    {
                        present.Add(FormatProfilePathReflection.ExtractFirstSegment(remainder));
                    }
                }
            }
        }

        if (matchedMetadataCount == 0 || present.Count == 0)
            return EmptySet;

        if (allCombined == null)
            return ComputeDifference(singleAll, present);

        return ComputeDifference(allCombined, present);
    }

    private bool ComputeNeedsProfileContext(Type ownerType, FormatProfile profile)
    {
        if (HidesAnyProperty(ownerType, profile) || HidesAnyPhysicalProperty(ownerType, profile))
            return true;

        FormatProfilePolicyIndex index = _index.Value;
        var visited = new HashSet<Type> { ownerType };
        var queue = new Queue<Type>();
        EnqueueReachableChildren(index, ownerType, visited, queue);

        while (queue.Count > 0)
        {
            Type current = queue.Dequeue();
            if (HidesAnyProperty(current, profile) || HidesAnyPhysicalProperty(current, profile))
                return true;

            EnqueueReachableChildren(index, current, visited, queue);
        }

        return false;
    }

    private static void EnqueueReachableChildren(
        FormatProfilePolicyIndex index,
        Type type,
        HashSet<Type> visited,
        Queue<Type> queue)
    {
        for (Type current = type; current != null && current != typeof(object) && current != typeof(ValueType); current = current.BaseType)
        {
            if (index.ChildNestedTypes.TryGetValue(current, out Type[] children))
            {
                for (int i = 0; i < children.Length; i++)
                {
                    Type child = children[i];
                    if (visited.Add(child))
                        queue.Enqueue(child);
                }
            }

            if (typeof(Asset).IsAssignableFrom(current) ||
                index.AllLogicalPropertiesByAsset.ContainsKey(current) ||
                index.AllPhysicalPropertiesByAsset.ContainsKey(current))
                break;
        }
    }

    private static List<NestedTypeMetadata> FindNestedTypeMetadataChain(FormatProfilePolicyIndex index, Type ownerType)
    {
        List<NestedTypeMetadata> result = null;
        for (Type current = ownerType; FormatProfilePathReflection.IsTrackableNestedType(current); current = current.BaseType)
        {
            if (index.NestedTypes.TryGetValue(current, out NestedTypeMetadata metadata))
            {
                result ??= new List<NestedTypeMetadata>(2);
                result.Add(metadata);
            }
        }

        return result;
    }

    private static FrozenSet<string> ComputeDifference(IEnumerable<string> allProperties, HashSet<string> presentProperties)
    {
        List<string> hidden = null;
        foreach (string propertyName in allProperties)
        {
            if (!presentProperties.Contains(propertyName))
            {
                hidden ??= new List<string>();
                hidden.Add(propertyName);
            }
        }

        return hidden == null ? EmptySet : hidden.ToFrozenSet(StringComparer.Ordinal);
    }
}
