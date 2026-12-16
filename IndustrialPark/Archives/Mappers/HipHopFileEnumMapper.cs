using System;

namespace IndustrialPark.Archives.Mappers;

/// <summary>
/// Translates between Industrial Park domain enums and legacy HipHopFile enums
/// at the HipFile/Section_AHDR/Section_HIPB archive I/O boundary.
/// </summary>
public static class HipHopFileEnumMapper
{
    public static Game FromHipHop(HipHopFile.Game game) => game switch
    {
        HipHopFile.Game.Unknown => Game.Unknown,
        HipHopFile.Game.Scooby => Game.Scooby,
        HipHopFile.Game.BFBB => Game.BFBB,
        HipHopFile.Game.Incredibles => Game.Incredibles,
        HipHopFile.Game.ROTU => Game.ROTU,
        HipHopFile.Game.RatProto => Game.RatProto,
        _ => (Game)(int)game,
    };

    public static HipHopFile.Game ToHipHop(Game game) => game switch
    {
        Game.Unknown => HipHopFile.Game.Unknown,
        Game.Scooby => HipHopFile.Game.Scooby,
        Game.BFBB => HipHopFile.Game.BFBB,
        Game.Incredibles or Game.TSSM => HipHopFile.Game.Incredibles,
        Game.ROTU => HipHopFile.Game.ROTU,
        Game.RatProto => HipHopFile.Game.RatProto,
        _ => (HipHopFile.Game)(int)game,
    };

    public static Platform FromHipHop(HipHopFile.Platform platform) => (Platform)(int)platform;

    public static HipHopFile.Platform ToHipHop(Platform platform) => (HipHopFile.Platform)(int)platform;

    public static AssetType FromHipHop(HipHopFile.AssetType assetType) => (AssetType)(int)assetType;

    public static HipHopFile.AssetType ToHipHop(AssetType assetType) => (HipHopFile.AssetType)(int)assetType;

    public static LayerType FromHipHop(HipHopFile.LayerType layerType) => (LayerType)(int)layerType;

    public static HipHopFile.LayerType ToHipHop(LayerType layerType) => (HipHopFile.LayerType)(int)layerType;

    public static Game ToDomain(this HipHopFile.Game game) => FromHipHop(game);
    public static HipHopFile.Game ToHipHopFile(this Game game) => ToHipHop(game);

    public static Platform ToDomain(this HipHopFile.Platform platform) => FromHipHop(platform);
    public static HipHopFile.Platform ToHipHopFile(this Platform platform) => ToHipHop(platform);

    public static AssetType ToDomain(this HipHopFile.AssetType assetType) => FromHipHop(assetType);
    public static HipHopFile.AssetType ToHipHopFile(this AssetType assetType) => ToHipHop(assetType);

    public static LayerType ToDomain(this HipHopFile.LayerType layerType) => FromHipHop(layerType);
    public static HipHopFile.LayerType ToHipHopFile(this LayerType layerType) => ToHipHop(layerType);

    public static HipHopFile.Section_AHDR CreateAHDR(
        uint assetID,
        AssetType assetType,
        HipHopFile.AHDRFlags flags,
        HipHopFile.Section_ADBG ADBG,
        byte[] data,
        Game game,
        Platform platform,
        string customAssetTypeCode = null) =>
        new HipHopFile.Section_AHDR(assetID, ToHipHop(assetType), flags, ADBG, data, ToHipHop(game), ToHipHop(platform))
        {
            customAssetTypeCode = customAssetTypeCode
        };

    public static HipHopFile.Section_AHDR CreateAHDR(
        string assetName,
        AssetType assetType,
        HipHopFile.AHDRFlags flags,
        byte[] data,
        Game game,
        Platform platform) =>
        new HipHopFile.Section_AHDR(assetName, ToHipHop(assetType), flags, data, ToHipHop(game), ToHipHop(platform));
}
