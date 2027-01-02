using EvilHop.Assets;
using EvilHop.Serialization;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Builds an immutable <see cref="FormatProfilePolicyIndex"/> from any
/// <see cref="IFormatProfileSchemaProvider"/>.
/// </summary>
internal static class FormatProfilePolicyIndexBuilder
{
    internal const string PhysicalPrefix = "Physical.";

    internal static FormatProfilePolicyIndex Build(IFormatProfileSchemaProvider schemaProvider)
    {
        ArgumentNullException.ThrowIfNull(schemaProvider);

        var logicalByAsset = new Dictionary<Type, HashSet<string>>();
        var physicalByAsset = new Dictionary<Type, HashSet<string>>();
        var nestedOwnersByType = new Dictionary<Type, HashSet<(Type OwnerAssetType, string PathPrefix)>>();
        var nestedPropsByType = new Dictionary<Type, HashSet<string>>();
        var nestedPhysicalPropsByType = new Dictionary<Type, HashSet<string>>();
        var childNestedTypesByOwner = new Dictionary<Type, HashSet<Type>>();

        IReadOnlyList<FormatProfile> canonicalProfiles = schemaProvider.GetCanonicalProfiles();
        for (int profileIndex = 0; profileIndex < canonicalProfiles.Count; profileIndex++)
        {
            FormatProfile profile = canonicalProfiles[profileIndex];
            IReadOnlyList<Type> assetClasses = schemaProvider.GetAssetClasses(profile);
            for (int c = 0; c < assetClasses.Count; c++)
            {
                Type assetClass = assetClasses[c];
                IReadOnlyList<FieldPath> paths = schemaProvider.GetFieldPaths(assetClass, profile);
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
                        logicalSet.Add(FormatProfilePathReflection.ExtractFirstSegment(fieldPath.Path));
                    }
                    else if (fieldPath.Surface == FieldSurface.Physical)
                    {
                        if (fieldPath.Path.StartsWith(PhysicalPrefix, StringComparison.Ordinal))
                            physicalSet.Add(FormatProfilePathReflection.ExtractFirstSegment(fieldPath.Path.AsSpan(PhysicalPrefix.Length)));
                    }
                    else
                    {
                        continue;
                    }

                    if (!assetClass.IsAbstract && fieldPath.Path.Contains('.'))
                    {
                        IReadOnlyList<NestedSegmentStep> steps = FormatProfilePathReflection.WalkNestedSegments(
                            assetClass,
                            fieldPath.Path,
                            fieldPath.Surface);

                        for (int s = 0; s < steps.Count; s++)
                        {
                            NestedSegmentStep step = steps[s];
                            if (step.ParentTrackableType != null && step.ParentTrackableType != step.NestedType)
                            {
                                if (!childNestedTypesByOwner.TryGetValue(step.ParentTrackableType, out HashSet<Type> children))
                                {
                                    children = new HashSet<Type>();
                                    childNestedTypesByOwner[step.ParentTrackableType] = children;
                                }
                                children.Add(step.NestedType);
                            }

                            if (!nestedOwnersByType.TryGetValue(step.NestedType, out HashSet<(Type OwnerAssetType, string PathPrefix)> owners))
                            {
                                owners = new HashSet<(Type OwnerAssetType, string PathPrefix)>();
                                nestedOwnersByType[step.NestedType] = owners;
                            }
                            owners.Add((assetClass, step.PathPrefix));

                            Dictionary<Type, HashSet<string>> targetMembers = step.IsPhysicalMember
                                ? nestedPhysicalPropsByType
                                : nestedPropsByType;

                            if (!targetMembers.TryGetValue(step.NestedType, out HashSet<string> members))
                            {
                                members = new HashSet<string>(StringComparer.Ordinal);
                                targetMembers[step.NestedType] = members;
                            }
                            members.Add(step.MemberName);
                        }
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

        var frozenNested = new Dictionary<Type, NestedTypeMetadata>(nestedOwnersByType.Count);
        foreach (KeyValuePair<Type, HashSet<(Type OwnerAssetType, string PathPrefix)>> kvp in nestedOwnersByType)
        {
            Type nestedType = kvp.Key;
            HashSet<(Type OwnerAssetType, string PathPrefix)> owners = kvp.Value;
            if (owners.Count == 0)
                continue;

            FrozenSet<string> logicalProps = nestedPropsByType.TryGetValue(nestedType, out HashSet<string> props) && props.Count > 0
                ? props.ToFrozenSet(StringComparer.Ordinal)
                : FrozenSet<string>.Empty;
            FrozenSet<string> physicalProps = nestedPhysicalPropsByType.TryGetValue(nestedType, out HashSet<string> physProps) && physProps.Count > 0
                ? physProps.ToFrozenSet(StringComparer.Ordinal)
                : FrozenSet<string>.Empty;

            if (logicalProps.Count == 0 && physicalProps.Count == 0)
                continue;

            var ownerArray = new (Type OwnerAssetType, string PathPrefix)[owners.Count];
            owners.CopyTo(ownerArray);
            frozenNested[nestedType] = new NestedTypeMetadata(ownerArray, logicalProps, physicalProps);
        }

        var frozenChildren = new Dictionary<Type, Type[]>(childNestedTypesByOwner.Count);
        foreach (KeyValuePair<Type, HashSet<Type>> kvp in childNestedTypesByOwner)
        {
            if (kvp.Value.Count == 0)
                continue;

            var childArray = new Type[kvp.Value.Count];
            kvp.Value.CopyTo(childArray);
            frozenChildren[kvp.Key] = childArray;
        }

        return new FormatProfilePolicyIndex(
            frozenLogical.ToFrozenDictionary(),
            frozenPhysical.ToFrozenDictionary(),
            frozenNested.ToFrozenDictionary(),
            frozenChildren.ToFrozenDictionary());
    }
}
