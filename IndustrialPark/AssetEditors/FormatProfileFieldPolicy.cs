using EvilHop.Assets;
using EvilHop.Serialization;
using System;
using System.Collections.Frozen;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Determines which asset, physical, and nested collection item properties are absent from a given
/// <see cref="FormatProfile"/> using EvilHop's <see cref="FieldPaths"/> metadata and should be hidden
/// from property grids.
/// </summary>
internal static class FormatProfileFieldPolicy
{
    private static readonly FormatProfileFieldPolicyEngine DefaultEngine =
        new(EvilHopFieldPathSchemaProvider.Instance);

    /// <summary>
    /// Returns the cached set of property names hidden on <paramref name="ownerType"/> under
    /// <paramref name="profile"/>. Supports both <see cref="Asset"/> subclasses and nested CLR
    /// collection/sub-object types mapped from <see cref="FieldPaths"/>.
    /// Returns an empty set when <paramref name="ownerType"/> or <paramref name="profile"/> is
    /// <see langword="null"/>, when <paramref name="profile"/> has no platform, or when the profile
    /// does not support the type.
    /// </summary>
    internal static FrozenSet<string> GetHiddenProperties(Type ownerType, FormatProfile profile) =>
        DefaultEngine.GetHiddenProperties(ownerType, profile);

    /// <summary>
    /// Returns the cached set of <c>.Physical</c> sub-property names hidden on
    /// <paramref name="ownerType"/> under <paramref name="profile"/>. Supports both
    /// <see cref="Asset"/> subclasses and nested EvilHop types with <c>.Physical</c> views.
    /// Returns an empty set when <paramref name="ownerType"/> or <paramref name="profile"/> is
    /// <see langword="null"/>, when <paramref name="profile"/> has no platform, or when the profile
    /// does not support the type.
    /// </summary>
    internal static FrozenSet<string> GetHiddenPhysicalProperties(Type ownerType, FormatProfile profile) =>
        DefaultEngine.GetHiddenPhysicalProperties(ownerType, profile);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="ownerType"/>, its <c>.Physical</c> view,
    /// or any reachable nested type hides at least one field under <paramref name="profile"/>.
    /// Cached for zero managed allocations in steady state.
    /// </summary>
    internal static bool NeedsProfileContext(Type ownerType, FormatProfile profile) =>
        DefaultEngine.NeedsProfileContext(ownerType, profile);

    /// <summary>
    /// Returns the cached union of two hidden property sets for multi-selection filtering.
    /// Allocates zero managed bytes in steady state.
    /// </summary>
    internal static FrozenSet<string> CombineHiddenProperties(FrozenSet<string> first, FrozenSet<string> second) =>
        DefaultEngine.CombineHiddenProperties(first, second);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="profile"/> lacks <paramref name="propertyName"/>
    /// on <paramref name="ownerType"/>. A <see langword="null"/> or unsupported profile hides nothing.
    /// </summary>
    internal static bool IsHidden(Type ownerType, string propertyName, FormatProfile profile) =>
        DefaultEngine.IsHidden(ownerType, propertyName, profile);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="profile"/> lacks the
    /// <see cref="Asset.Physical"/> sub-property <paramref name="propertyName"/> on
    /// <paramref name="ownerAssetType"/>.
    /// </summary>
    internal static bool IsPhysicalPropertyHidden(Type ownerAssetType, string propertyName, FormatProfile profile) =>
        DefaultEngine.IsPhysicalPropertyHidden(ownerAssetType, propertyName, profile);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="profile"/> hides at least one property
    /// on <paramref name="ownerType"/>.
    /// </summary>
    internal static bool HidesAnyProperty(Type ownerType, FormatProfile profile) =>
        DefaultEngine.HidesAnyProperty(ownerType, profile);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="profile"/> hides at least one
    /// <see cref="Asset.Physical"/> sub-property on <paramref name="ownerAssetType"/>.
    /// </summary>
    internal static bool HidesAnyPhysicalProperty(Type ownerAssetType, FormatProfile profile) =>
        DefaultEngine.HidesAnyPhysicalProperty(ownerAssetType, profile);
}
