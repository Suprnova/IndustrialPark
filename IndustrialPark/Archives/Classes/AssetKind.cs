using EvilHop.Common;
using IndustrialPark.Assets;

namespace IndustrialPark.Archives;

/// <summary>
/// Editor key identifying an asset kind for icons, toolbar filters, hidden-type lists,
/// template menus, asset list filtering, and choosing the property-grid editor.
/// Uses EvilHop.Common.AssetType + optional EvilHop.Assets.DynamicKind, with JSPInfo
/// identified by its layer (IsJspInfo).
/// </summary>
public readonly record struct AssetKind(
    AssetType AssetType,
    DynamicKind? DynamicKind = null,
    bool IsJspInfo = false)
{
    public static readonly AssetKind JspInfo = new(AssetType.JSP, null, IsJspInfo: true);

    public bool IsDynamic => AssetType == AssetType.Dynamic;

    public static AssetKind FromDynamic(DynamicKind dynamicKind) =>
        new(AssetType.Dynamic, dynamicKind, IsJspInfo: false);

    public static AssetKind FromAsset(Asset asset) => asset switch
    {
        AssetDYNA dyna => FromDynamic(dyna.Type),
        AssetJSP_INFO => JspInfo,
        _ => new AssetKind(asset.assetType),
    };

    public static implicit operator AssetKind(AssetType assetType) => new(assetType);

    public static implicit operator AssetKind(DynamicKind dynamicKind) => FromDynamic(dynamicKind);

    public string LegacyName => LegacyAssetNameTable.GetLegacyName(this);

    public override string ToString() => LegacyName;
}
