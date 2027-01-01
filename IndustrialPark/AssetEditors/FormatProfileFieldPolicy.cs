using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Serialization;
using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;

namespace IndustrialPark;

/// <summary>
/// Determines which asset, physical, and nested collection item properties are absent from a given
/// <see cref="FormatProfile"/> using EvilHop's <see cref="FieldPaths"/> metadata and should be hidden
/// from property grids.
/// </summary>
internal static class FormatProfileFieldPolicy
{
    private const string PhysicalPrefix = "Physical.";

    private sealed record NestedTypeMetadata(
        (Type OwnerAssetType, string PathPrefix)[] Owners,
        FrozenSet<string> AllProperties);

    private sealed class PolicyIndex
    {
        public FrozenDictionary<Type, FrozenSet<string>> AllLogicalPropertiesByAsset { get; }
        public FrozenDictionary<Type, FrozenSet<string>> AllPhysicalPropertiesByAsset { get; }
        public FrozenDictionary<Type, NestedTypeMetadata> NestedTypes { get; }

        public PolicyIndex(
            FrozenDictionary<Type, FrozenSet<string>> allLogicalPropertiesByAsset,
            FrozenDictionary<Type, FrozenSet<string>> allPhysicalPropertiesByAsset,
            FrozenDictionary<Type, NestedTypeMetadata> nestedTypes)
        {
            AllLogicalPropertiesByAsset = allLogicalPropertiesByAsset;
            AllPhysicalPropertiesByAsset = allPhysicalPropertiesByAsset;
            NestedTypes = nestedTypes;
        }
    }

    private static readonly FrozenSet<string> EmptySet = FrozenSet<string>.Empty;
    private static readonly Lazy<PolicyIndex> Index = new(BuildIndex);

    private static readonly ConcurrentDictionary<(Type OwnerType, FormatProfile Profile), FrozenSet<string>> HiddenPropertiesCache = new();
    private static readonly ConcurrentDictionary<(Type OwnerAssetType, FormatProfile Profile), FrozenSet<string>> HiddenPhysicalPropertiesCache = new();
    private static readonly ConcurrentDictionary<(FrozenSet<string> First, FrozenSet<string> Second), FrozenSet<string>> CombinedHiddenSetsCache = new();

    /// <summary>
    /// Returns the cached set of property names hidden on <paramref name="ownerType"/> under
    /// <paramref name="profile"/>. Supports both <see cref="Asset"/> subclasses and nested CLR
    /// collection/sub-object types mapped from <see cref="FieldPaths"/>.
    /// Returns an empty set when <paramref name="ownerType"/> or <paramref name="profile"/> is
    /// <see langword="null"/>, when <paramref name="profile"/> has no platform, or when the profile
    /// does not support the type.
    /// </summary>
    internal static FrozenSet<string> GetHiddenProperties(Type ownerType, FormatProfile profile)
    {
        if (ownerType == null || profile == null || profile.Platform == null)
            return EmptySet;

        return HiddenPropertiesCache.GetOrAdd(
            (ownerType, profile),
            static key => ComputeHiddenProperties(key.OwnerType, key.Profile));
    }

    /// <summary>
    /// Returns the cached set of <see cref="Asset.Physical"/> sub-property names hidden on
    /// <paramref name="ownerAssetType"/> under <paramref name="profile"/>.
    /// Returns an empty set when <paramref name="ownerAssetType"/> or <paramref name="profile"/> is
    /// <see langword="null"/>, when <paramref name="ownerAssetType"/> is not an <see cref="Asset"/>,
    /// when <paramref name="profile"/> has no platform, or when the profile does not support the type.
    /// </summary>
    internal static FrozenSet<string> GetHiddenPhysicalProperties(Type ownerAssetType, FormatProfile profile)
    {
        if (ownerAssetType == null || profile == null || profile.Platform == null || !typeof(Asset).IsAssignableFrom(ownerAssetType))
            return EmptySet;

        return HiddenPhysicalPropertiesCache.GetOrAdd(
            (ownerAssetType, profile),
            static key => ComputeHiddenPhysicalProperties(key.OwnerAssetType, key.Profile));
    }

    /// <summary>
    /// Returns the cached union of two hidden property sets for multi-selection filtering.
    /// Allocates zero managed bytes in steady state.
    /// </summary>
    internal static FrozenSet<string> CombineHiddenProperties(FrozenSet<string> first, FrozenSet<string> second)
    {
        if (first == null || first.Count == 0)
            return second ?? EmptySet;
        if (second == null || second.Count == 0)
            return first;
        if (ReferenceEquals(first, second))
            return first;

        return CombinedHiddenSetsCache.GetOrAdd(
            (first, second),
            static key =>
            {
                var merged = new HashSet<string>(key.First, StringComparer.Ordinal);
                merged.UnionWith(key.Second);
                return merged.ToFrozenSet(StringComparer.Ordinal);
            });
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="profile"/> lacks <paramref name="propertyName"/>
    /// on <paramref name="ownerType"/>. A <see langword="null"/> or unsupported profile hides nothing.
    /// </summary>
    internal static bool IsHidden(Type ownerType, string propertyName, FormatProfile profile)
    {
        if (propertyName == null)
            return false;

        return GetHiddenProperties(ownerType, profile).Contains(propertyName);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="profile"/> lacks the
    /// <see cref="Asset.Physical"/> sub-property <paramref name="propertyName"/> on
    /// <paramref name="ownerAssetType"/>.
    /// </summary>
    internal static bool IsPhysicalPropertyHidden(Type ownerAssetType, string propertyName, FormatProfile profile)
    {
        if (propertyName == null)
            return false;

        return GetHiddenPhysicalProperties(ownerAssetType, profile).Contains(propertyName);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="profile"/> hides at least one property
    /// on <paramref name="ownerType"/>.
    /// </summary>
    internal static bool HidesAnyProperty(Type ownerType, FormatProfile profile) =>
        GetHiddenProperties(ownerType, profile).Count > 0;

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="profile"/> hides at least one
    /// <see cref="Asset.Physical"/> sub-property on <paramref name="ownerAssetType"/>.
    /// </summary>
    internal static bool HidesAnyPhysicalProperty(Type ownerAssetType, FormatProfile profile) =>
        GetHiddenPhysicalProperties(ownerAssetType, profile).Count > 0;

    private static FrozenSet<string> ComputeHiddenProperties(Type ownerType, FormatProfile profile)
    {
        PolicyIndex index = Index.Value;

        if (typeof(Asset).IsAssignableFrom(ownerType))
        {
            if (!index.AllLogicalPropertiesByAsset.TryGetValue(ownerType, out FrozenSet<string> allLogical))
                return EmptySet;

            IReadOnlyList<FieldPath> activePaths = FieldPaths.Of(ownerType, profile);
            if (activePaths.Count == 0)
                return EmptySet;

            var present = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < activePaths.Count; i++)
            {
                FieldPath fieldPath = activePaths[i];
                if (fieldPath.Surface == FieldSurface.Logical)
                    present.Add(ExtractFirstSegment(fieldPath.Path));
            }

            if (present.Count == 0)
                return EmptySet;

            return ComputeDifference(allLogical, present);
        }

        if (index.NestedTypes.TryGetValue(ownerType, out NestedTypeMetadata nested))
        {
            var present = new HashSet<string>(StringComparer.Ordinal);
            (Type OwnerAssetType, string PathPrefix)[] owners = nested.Owners;
            for (int i = 0; i < owners.Length; i++)
            {
                (Type ownerAssetType, string pathPrefix) = owners[i];
                IReadOnlyList<FieldPath> activePaths = FieldPaths.Of(ownerAssetType, profile);
                if (activePaths.Count == 0)
                    continue;

                for (int j = 0; j < activePaths.Count; j++)
                {
                    FieldPath fieldPath = activePaths[j];
                    if (fieldPath.Surface is not (FieldSurface.Logical or FieldSurface.Physical))
                        continue;

                    string path = fieldPath.Path;
                    if (path.StartsWith(pathPrefix, StringComparison.Ordinal))
                        present.Add(ExtractFirstSegment(path.AsSpan(pathPrefix.Length)));
                }
            }

            if (present.Count == 0)
                return EmptySet;

            return ComputeDifference(nested.AllProperties, present);
        }

        return EmptySet;
    }

    private static FrozenSet<string> ComputeHiddenPhysicalProperties(Type ownerAssetType, FormatProfile profile)
    {
        PolicyIndex index = Index.Value;
        if (!index.AllPhysicalPropertiesByAsset.TryGetValue(ownerAssetType, out FrozenSet<string> allPhysical))
            return EmptySet;

        IReadOnlyList<FieldPath> activePaths = FieldPaths.Of(ownerAssetType, profile);
        if (activePaths.Count == 0)
            return EmptySet;

        var present = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < activePaths.Count; i++)
        {
            FieldPath fieldPath = activePaths[i];
            if (fieldPath.Surface == FieldSurface.Physical &&
                fieldPath.Path.StartsWith(PhysicalPrefix, StringComparison.Ordinal))
            {
                present.Add(ExtractFirstSegment(fieldPath.Path.AsSpan(PhysicalPrefix.Length)));
            }
        }

        if (present.Count == 0)
            return EmptySet;

        return ComputeDifference(allPhysical, present);
    }

    private static FrozenSet<string> ComputeDifference(FrozenSet<string> allProperties, HashSet<string> presentProperties)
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

    private static PolicyIndex BuildIndex()
    {
        var canonicalProfiles = new List<FormatProfile>();
        foreach (GameVersion game in Enum.GetValues<GameVersion>())
        {
            foreach (Platform platform in Enum.GetValues<Platform>())
            {
                try
                {
                    canonicalProfiles.Add(Serializer.Create(game, platform).Profile);
                }
                catch (NotSupportedException)
                {
                }
                catch (ArgumentException)
                {
                }
            }
        }

        var logicalByAsset = new Dictionary<Type, HashSet<string>>();
        var physicalByAsset = new Dictionary<Type, HashSet<string>>();
        var nestedOwnersByType = new Dictionary<Type, HashSet<(Type OwnerAssetType, string PathPrefix)>>();
        var nestedPropsByType = new Dictionary<Type, HashSet<string>>();

        foreach (FormatProfile profile in canonicalProfiles)
        {
            IReadOnlyList<Type> assetClasses = FieldPaths.ClassesOf(profile);
            for (int c = 0; c < assetClasses.Count; c++)
            {
                Type assetClass = assetClasses[c];
                IReadOnlyList<FieldPath> paths = FieldPaths.Of(assetClass, profile);
                if (paths.Count == 0)
                    continue;

                if (!logicalByAsset.TryGetValue(assetClass, out HashSet<string> logicalSet))
                {
                    logicalSet = new HashSet<string>(StringComparer.Ordinal);
                    logicalByAsset[assetClass] = logicalSet;
                }

                if (!physicalByAsset.TryGetValue(assetClass, out HashSet<string> physicalSet))
                {
                    physicalSet = new HashSet<string>(StringComparer.Ordinal);
                    physicalByAsset[assetClass] = physicalSet;
                }

                for (int p = 0; p < paths.Count; p++)
                {
                    FieldPath fieldPath = paths[p];
                    if (fieldPath.Surface == FieldSurface.Logical)
                    {
                        logicalSet.Add(ExtractFirstSegment(fieldPath.Path));
                    }
                    else if (fieldPath.Surface == FieldSurface.Physical &&
                             fieldPath.Path.StartsWith(PhysicalPrefix, StringComparison.Ordinal))
                    {
                        physicalSet.Add(ExtractFirstSegment(fieldPath.Path.AsSpan(PhysicalPrefix.Length)));
                    }
                    else
                    {
                        continue;
                    }

                    if (!assetClass.IsAbstract && fieldPath.Path.Contains('.'))
                    {
                        IndexNestedSegments(
                            assetClass,
                            fieldPath.Path,
                            nestedOwnersByType,
                            nestedPropsByType);
                    }
                }
            }
        }

        var frozenLogical = new Dictionary<Type, FrozenSet<string>>(logicalByAsset.Count);
        foreach (KeyValuePair<Type, HashSet<string>> kvp in logicalByAsset)
        {
            if (kvp.Value.Count > 0)
                frozenLogical[kvp.Key] = kvp.Value.ToFrozenSet(StringComparer.Ordinal);
        }

        var frozenPhysical = new Dictionary<Type, FrozenSet<string>>(physicalByAsset.Count);
        foreach (KeyValuePair<Type, HashSet<string>> kvp in physicalByAsset)
        {
            if (kvp.Value.Count > 0)
                frozenPhysical[kvp.Key] = kvp.Value.ToFrozenSet(StringComparer.Ordinal);
        }

        var frozenNested = new Dictionary<Type, NestedTypeMetadata>(nestedPropsByType.Count);
        foreach (KeyValuePair<Type, HashSet<string>> kvp in nestedPropsByType)
        {
            if (kvp.Value.Count == 0 || !nestedOwnersByType.TryGetValue(kvp.Key, out var owners) || owners.Count == 0)
                continue;

            var ownerArray = new (Type OwnerAssetType, string PathPrefix)[owners.Count];
            owners.CopyTo(ownerArray);
            frozenNested[kvp.Key] = new NestedTypeMetadata(ownerArray, kvp.Value.ToFrozenSet(StringComparer.Ordinal));
        }

        return new PolicyIndex(
            frozenLogical.ToFrozenDictionary(),
            frozenPhysical.ToFrozenDictionary(),
            frozenNested.ToFrozenDictionary());
    }

    private static void IndexNestedSegments(
        Type assetClass,
        string path,
        Dictionary<Type, HashSet<(Type OwnerAssetType, string PathPrefix)>> nestedOwnersByType,
        Dictionary<Type, HashSet<string>> nestedPropsByType)
    {
        string[] segments = path.Split('.');
        if (segments.Length < 2)
            return;

        Type currentType = assetClass;
        string prefix = string.Empty;

        for (int i = 0; i < segments.Length - 1; i++)
        {
            string segment = segments[i];
            bool isIndexed = segment.EndsWith("[]", StringComparison.Ordinal);
            string propertyName = isIndexed ? segment[..^2] : segment;

            PropertyInfo prop = FindProperty(currentType, propertyName);
            if (prop == null)
                return;

            Type nextType = isIndexed
                ? GetCollectionElementType(prop.PropertyType)
                : prop.PropertyType;

            if (nextType == null)
                return;

            prefix = prefix.Length == 0 ? segment + "." : prefix + segment + ".";
            currentType = nextType;

            if (IsTrackableNestedType(currentType))
            {
                string memberName = StripIndexerSuffix(segments[i + 1]);
                if (!nestedOwnersByType.TryGetValue(currentType, out var owners))
                {
                    owners = new HashSet<(Type OwnerAssetType, string PathPrefix)>();
                    nestedOwnersByType[currentType] = owners;
                }
                owners.Add((assetClass, prefix));

                if (!nestedPropsByType.TryGetValue(currentType, out var members))
                {
                    members = new HashSet<string>(StringComparer.Ordinal);
                    nestedPropsByType[currentType] = members;
                }
                members.Add(memberName);
            }
        }
    }

    private static bool IsTrackableNestedType(Type type)
    {
        if (type == null || type.IsInterface || type.IsPrimitive || type.IsEnum || type == typeof(string))
            return false;

        return !typeof(Asset).IsAssignableFrom(type);
    }

    private static PropertyInfo FindProperty(Type type, string name)
    {
        if (type.IsInterface)
        {
            PropertyInfo direct = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (direct != null)
                return direct;

            foreach (Type iface in type.GetInterfaces())
            {
                PropertyInfo inherited = iface.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (inherited != null)
                    return inherited;
            }

            return null;
        }

        for (Type current = type; current != null; current = current.BaseType)
        {
            PropertyInfo prop = current.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (prop != null)
                return prop;
        }

        return null;
    }

    private static Type GetCollectionElementType(Type collectionType)
    {
        if (collectionType == null || collectionType == typeof(string))
            return null;

        if (collectionType.IsArray)
            return collectionType.GetElementType();

        if (collectionType.IsGenericType)
        {
            Type genericDef = collectionType.GetGenericTypeDefinition();
            if (genericDef == typeof(ImmutableArray<>) ||
                genericDef == typeof(IList<>) ||
                genericDef == typeof(List<>) ||
                genericDef == typeof(IReadOnlyList<>))
            {
                return collectionType.GetGenericArguments()[0];
            }
        }

        foreach (Type iface in collectionType.GetInterfaces())
        {
            if (iface.IsGenericType)
            {
                Type genericDef = iface.GetGenericTypeDefinition();
                if (genericDef == typeof(IList<>) || genericDef == typeof(IReadOnlyList<>))
                    return iface.GetGenericArguments()[0];
            }
        }

        return null;
    }

    private static string ExtractFirstSegment(string path) => ExtractFirstSegment(path.AsSpan());

    private static string ExtractFirstSegment(ReadOnlySpan<char> path)
    {
        int dotIndex = path.IndexOf('.');
        ReadOnlySpan<char> segment = dotIndex >= 0 ? path[..dotIndex] : path;
        if (segment.EndsWith("[]", StringComparison.Ordinal))
            segment = segment[..^2];

        return segment.ToString();
    }

    private static string StripIndexerSuffix(string segment) =>
        segment.EndsWith("[]", StringComparison.Ordinal) ? segment[..^2] : segment;
}
