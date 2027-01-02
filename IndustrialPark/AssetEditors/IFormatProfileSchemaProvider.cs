using EvilHop.Assets;
using EvilHop.Serialization;
using System;
using System.Collections.Generic;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Supplies canonical <see cref="FormatProfile"/> schemas, asset classes, and <see cref="FieldPath"/>
/// metadata for <see cref="FormatProfileFieldPolicyEngine"/> and <see cref="FormatProfilePolicyIndexBuilder"/>.
/// </summary>
internal interface IFormatProfileSchemaProvider
{
    /// <summary>
    /// Returns the canonical <see cref="FormatProfile"/> instances used to build the policy index.
    /// </summary>
    IReadOnlyList<FormatProfile> GetCanonicalProfiles();

    /// <summary>
    /// Returns the asset classes supported by <paramref name="profile"/>.
    /// </summary>
    IReadOnlyList<Type> GetAssetClasses(FormatProfile profile);

    /// <summary>
    /// Returns the active <see cref="FieldPath"/> entries for <paramref name="assetType"/> under
    /// <paramref name="profile"/>.
    /// </summary>
    IReadOnlyList<FieldPath> GetFieldPaths(Type assetType, FormatProfile profile);
}
