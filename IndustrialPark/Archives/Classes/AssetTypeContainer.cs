using System.Text.RegularExpressions;

namespace IndustrialPark.Archives;

public class AssetTypeContainer
{
    private static readonly Regex r = new Regex(
        @"(?<=[A-Z])(?=[A-Z][a-z]) | (?<=[^A-Z])(?=[A-Z]) | (?<=[A-Za-z])(?=[^A-Za-z])",
        RegexOptions.IgnorePatternWhitespace);

    public AssetKind? assetType;

    public AssetTypeContainer(AssetKind? assetType)
    {
        this.assetType = assetType;
    }

    public override string ToString() => AssetTypeToString(assetType);

    public static bool LegacyAssetNameFormat = false;

    public static string AssetTypeToString(AssetKind? assetKind)
    {
        if (assetKind is null)
            return "All Assets";

        var kind = assetKind.Value;
        string legacyName = LegacyAssetNameTable.GetLegacyName(kind);

        if (!LegacyAssetNameFormat)
            return AssetTypeToString(legacyName);

        if (kind.IsDynamic)
            return $"DYNA [{AssetTypeToString(legacyName)}]";

        return kind.AssetType.GetCode();
    }

    public static string AssetTypeToString(AssetType assetType) =>
        AssetTypeToString((AssetKind?)new AssetKind(assetType));

    public static string AssetTypeToString(string assetType) => r.Replace(assetType, " ");
}
