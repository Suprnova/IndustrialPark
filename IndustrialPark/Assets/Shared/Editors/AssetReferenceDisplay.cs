using System.Drawing;

namespace IndustrialPark.Assets;

internal static class AssetReferenceDisplay
{
    internal static Color MissingBackColor => (AssetServices.IsDarkModeProvider?.Invoke() ?? false) ? Color.FromArgb(110, 95, 0) : Color.Yellow;
    internal static Color MissingForeColor => (AssetServices.IsDarkModeProvider?.Invoke() ?? false) ? Color.White : Color.Black;
    internal const string MissingToolTip = "Asset not found in open archives.";

    internal static bool IsMissing(uint assetID) =>
        assetID != 0 && !(AssetServices.ArchiveContext?.ContainsAssetInOpenArchives(assetID) ?? false);

    internal static bool IsMissing(AssetID assetID) => IsMissing((uint)assetID);

    internal static bool IsMissing(AssetId assetId) => IsMissing(assetId.Value);
}
