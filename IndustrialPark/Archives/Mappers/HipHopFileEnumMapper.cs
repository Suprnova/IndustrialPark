using System;
using EvilHop.Assets;
using EvilHop.Common;

namespace IndustrialPark.Archives.Mappers;

/// <summary>
/// Isolated translation boundary between EvilHop.Common/EvilHop.Assets enums
/// and legacy HipHopFile enums at the HipFile/Section_AHDR/Section_HIPB I/O boundary.
/// </summary>
public static class HipHopFileEnumMapper
{
    public static GameVersion? FromHipHop(HipHopFile.Game game) => game switch
    {
        HipHopFile.Game.Unknown => null,
        HipHopFile.Game.Scooby => GameVersion.N100F,
        HipHopFile.Game.BFBB => GameVersion.BFBB,
        HipHopFile.Game.Incredibles => GameVersion.Incredibles,
        HipHopFile.Game.ROTU => GameVersion.ROTU,
        HipHopFile.Game.RatProto => GameVersion.Ratatouille,
        _ => throw new ArgumentOutOfRangeException(nameof(game), game, "Unsupported HipHopFile.Game."),
    };

    public static HipHopFile.Game ToHipHop(GameVersion? game) => game switch
    {
        null => HipHopFile.Game.Unknown,
        GameVersion.N100F => HipHopFile.Game.Scooby,
        GameVersion.BFBB => HipHopFile.Game.BFBB,
        GameVersion.Incredibles or GameVersion.TSSM => HipHopFile.Game.Incredibles,
        GameVersion.ROTU => HipHopFile.Game.ROTU,
        GameVersion.Ratatouille => HipHopFile.Game.RatProto,
        _ => throw new ArgumentOutOfRangeException(nameof(game), game, "Unsupported EvilHop GameVersion."),
    };

    public static HipHopFile.Game ToHipHop(GameVersion game) => ToHipHop((GameVersion?)game);

    public static Platform? FromHipHop(HipHopFile.Platform platform) => platform switch
    {
        HipHopFile.Platform.Unknown => null,
        HipHopFile.Platform.PS2 => Platform.PlayStation2,
        HipHopFile.Platform.GameCube => Platform.GameCube,
        HipHopFile.Platform.Xbox => Platform.Xbox,
        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "Unsupported HipHopFile.Platform."),
    };

    public static HipHopFile.Platform ToHipHop(Platform? platform) => platform switch
    {
        null => HipHopFile.Platform.Unknown,
        Platform.PlayStation2 => HipHopFile.Platform.PS2,
        Platform.GameCube => HipHopFile.Platform.GameCube,
        Platform.Xbox => HipHopFile.Platform.Xbox,
        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "Unsupported EvilHop Platform."),
    };

    public static HipHopFile.Platform ToHipHop(Platform platform) => ToHipHop((Platform?)platform);

    public static AssetKind KindFromHipHop(HipHopFile.AssetType assetType, string customAssetTypeCode = null, DynamicKind? dynamicKind = null)
    {
        if (assetType == HipHopFile.AssetType.Custom)
        {
            if (!string.IsNullOrEmpty(customAssetTypeCode) && EvilHopExtensions.TryAssetTypeFromCode(customAssetTypeCode, out var customType))
                return new AssetKind(customType);
            return new AssetKind(default);
        }

        if (assetType == HipHopFile.AssetType.JSPInfo)
            return AssetKind.JspInfo;

        if (assetType == HipHopFile.AssetType.CustomDyna)
            return new AssetKind(AssetType.Dynamic, dynamicKind);

        if (LegacyAssetNameTable.TryParse(assetType.ToString(), out var kind))
        {
            if (kind.IsDynamic && dynamicKind.HasValue)
                return AssetKind.FromDynamic(dynamicKind.Value);
            return kind;
        }

        throw new ArgumentOutOfRangeException(nameof(assetType), assetType, "Unsupported HipHopFile.AssetType.");
    }

    public static AssetKind KindFromAHDR(HipHopFile.Section_AHDR ahdr)
    {
        DynamicKind? dynaKind = null;
        if (ahdr.IsDyna && ahdr.data != null && ahdr.data.Length >= 12)
        {
            uint hash = ahdr.Platform == HipHopFile.Platform.GameCube
                ? BitConverter.ToUInt32([ahdr.data[0xB], ahdr.data[0xA], ahdr.data[0x9], ahdr.data[0x8]], 0)
                : BitConverter.ToUInt32(ahdr.data, 8);
            dynaKind = (DynamicKind)hash;
        }

        return KindFromHipHop(ahdr.assetType, ahdr.customAssetTypeCode, dynaKind);
    }

    public static AssetType FromHipHop(HipHopFile.AssetType assetType, string customAssetTypeCode = null) =>
        KindFromHipHop(assetType, customAssetTypeCode).AssetType;

    public static HipHopFile.AssetType ToHipHop(AssetKind kind, out string customAssetTypeCode)
    {
        customAssetTypeCode = null;

        if (kind.IsJspInfo)
            return HipHopFile.AssetType.JSPInfo;

        if (kind.IsDynamic)
        {
            string dynaName = LegacyAssetNameTable.GetLegacyName(kind);
            if (Enum.TryParse(dynaName, out HipHopFile.AssetType hipDyna) && hipDyna != HipHopFile.AssetType.Custom)
                return hipDyna;
            return HipHopFile.AssetType.CustomDyna;
        }

        if (kind.AssetType.IsKnownAssetType())
        {
            string legacyName = LegacyAssetNameTable.GetLegacyName(kind);
            if (Enum.TryParse(legacyName, out HipHopFile.AssetType hipType) && hipType != HipHopFile.AssetType.Custom)
                return hipType;
        }

        customAssetTypeCode = kind.AssetType.GetCode();
        return HipHopFile.AssetType.Custom;
    }

    public static HipHopFile.AssetType ToHipHop(AssetType assetType, out string customAssetTypeCode) =>
        ToHipHop(new AssetKind(assetType), out customAssetTypeCode);

    public static HipHopFile.AssetType ToHipHop(AssetKind kind) =>
        ToHipHop(kind, out _);

    public static LayerType FromHipHop(HipHopFile.LayerType layerType) => layerType switch
    {
        HipHopFile.LayerType.DEFAULT => LayerType.Default,
        HipHopFile.LayerType.TEXTURE => LayerType.Texture,
        HipHopFile.LayerType.TEXTURE_STRM => LayerType.TextureStream,
        HipHopFile.LayerType.BSP => LayerType.BSP,
        HipHopFile.LayerType.MODEL => LayerType.Model,
        HipHopFile.LayerType.ANIMATION => LayerType.Animation,
        HipHopFile.LayerType.VRAM => LayerType.VRAM,
        HipHopFile.LayerType.SRAM => LayerType.SRAM,
        HipHopFile.LayerType.SNDTOC => LayerType.SoundTable,
        HipHopFile.LayerType.CUTSCENE => LayerType.Cutscene,
        HipHopFile.LayerType.CUTSCENETOC => LayerType.CutsceneTable,
        HipHopFile.LayerType.JSPINFO => LayerType.JSPInfo,
        _ => throw new ArgumentOutOfRangeException(nameof(layerType), layerType, "Unsupported HipHopFile.LayerType."),
    };

    public static HipHopFile.LayerType ToHipHop(LayerType layerType) => layerType switch
    {
        LayerType.Default => HipHopFile.LayerType.DEFAULT,
        LayerType.Texture => HipHopFile.LayerType.TEXTURE,
        LayerType.TextureStream => HipHopFile.LayerType.TEXTURE_STRM,
        LayerType.BSP => HipHopFile.LayerType.BSP,
        LayerType.Model => HipHopFile.LayerType.MODEL,
        LayerType.Animation => HipHopFile.LayerType.ANIMATION,
        LayerType.VRAM => HipHopFile.LayerType.VRAM,
        LayerType.SRAM => HipHopFile.LayerType.SRAM,
        LayerType.SoundTable => HipHopFile.LayerType.SNDTOC,
        LayerType.Cutscene => HipHopFile.LayerType.CUTSCENE,
        LayerType.CutsceneTable => HipHopFile.LayerType.CUTSCENETOC,
        LayerType.JSPInfo => HipHopFile.LayerType.JSPINFO,
        _ => throw new ArgumentOutOfRangeException(nameof(layerType), layerType, "Unsupported EvilHop LayerType."),
    };

    public static DynamicKind FromHipHop(HipHopFile.DynaType dynaType) => (DynamicKind)(uint)dynaType;
    public static HipHopFile.DynaType ToHipHop(DynamicKind dynamicKind) => (HipHopFile.DynaType)(uint)dynamicKind;

    public static AssetFlags FromHipHop(HipHopFile.AHDRFlags flags) => (AssetFlags)unchecked((uint)flags);
    public static HipHopFile.AHDRFlags ToHipHop(AssetFlags flags) => (HipHopFile.AHDRFlags)unchecked((int)(uint)flags);

    public static Endianness Endianness(this HipHopFile.Platform platform) => FromHipHop(platform).Endianness();

    public static HipHopFile.Game ToHipHopFile(this GameVersion game) => ToHipHop(game);
    public static HipHopFile.Game ToHipHopFile(this GameVersion? game) => ToHipHop(game);
    public static HipHopFile.Platform ToHipHopFile(this Platform platform) => ToHipHop(platform);
    public static HipHopFile.Platform ToHipHopFile(this Platform? platform) => ToHipHop(platform);
    public static HipHopFile.LayerType ToHipHopFile(this LayerType layerType) => ToHipHop(layerType);

    public static HipHopFile.Section_AHDR CreateAHDR(
        uint assetID,
        AssetKind kind,
        HipHopFile.AHDRFlags flags,
        HipHopFile.Section_ADBG ADBG,
        byte[] data,
        GameVersion game,
        Platform platform)
    {
        var hipType = ToHipHop(kind, out string customCode);
        return new HipHopFile.Section_AHDR(assetID, hipType, flags, ADBG, data, ToHipHop(game), ToHipHop(platform))
        {
            customAssetTypeCode = customCode
        };
    }

    public static HipHopFile.Section_AHDR CreateAHDR(
        string assetName,
        AssetKind kind,
        HipHopFile.AHDRFlags flags,
        byte[] data,
        GameVersion game,
        Platform platform)
    {
        var hipType = ToHipHop(kind, out string customCode);
        return new HipHopFile.Section_AHDR(assetName, hipType, flags, data, ToHipHop(game), ToHipHop(platform))
        {
            customAssetTypeCode = customCode
        };
    }
}
