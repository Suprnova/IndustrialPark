using System;
using System.Collections.Frozen;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Immutable metadata describing a trackable nested CLR type, its owning asset paths, and all
/// logical and physical property names observed across canonical profiles.
/// </summary>
internal sealed record NestedTypeMetadata(
    (Type OwnerAssetType, string PathPrefix)[] Owners,
    FrozenSet<string> AllProperties,
    FrozenSet<string> AllPhysicalProperties);

/// <summary>
/// Immutable lookup index built from canonical <see cref="IFormatProfileSchemaProvider"/> metadata.
/// </summary>
internal sealed class FormatProfilePolicyIndex
{
    public FrozenDictionary<Type, FrozenSet<string>> AllLogicalPropertiesByAsset { get; }
    public FrozenDictionary<Type, FrozenSet<string>> AllPhysicalPropertiesByAsset { get; }
    public FrozenDictionary<Type, NestedTypeMetadata> NestedTypes { get; }
    public FrozenDictionary<Type, Type[]> ChildNestedTypes { get; }

    public FormatProfilePolicyIndex(
        FrozenDictionary<Type, FrozenSet<string>> allLogicalPropertiesByAsset,
        FrozenDictionary<Type, FrozenSet<string>> allPhysicalPropertiesByAsset,
        FrozenDictionary<Type, NestedTypeMetadata> nestedTypes,
        FrozenDictionary<Type, Type[]> childNestedTypes)
    {
        AllLogicalPropertiesByAsset = allLogicalPropertiesByAsset;
        AllPhysicalPropertiesByAsset = allPhysicalPropertiesByAsset;
        NestedTypes = nestedTypes;
        ChildNestedTypes = childNestedTypes;
    }
}
