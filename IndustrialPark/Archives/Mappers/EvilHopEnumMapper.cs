using System;
using HipHopFile;
using EvilHopAssetType = EvilHop.Common.AssetType;
using EvilHopGameVersion = EvilHop.Common.GameVersion;
using EvilHopLayerType = EvilHop.Common.LayerType;
using EvilHopPlatform = EvilHop.Common.Platform;

namespace IndustrialPark.Archives.Mappers;

/// <summary>
/// Single bidirectional enum translation boundary between Industrial Park domain enums
/// and EvilHop.Common enums. All EvilHop.Common enum references are isolated here.
/// </summary>
public static class EvilHopEnumMapper
{
    private const uint FourCC_TRCK = 0x5452434B; // "TRCK"
    private const uint FourCC_UIFN = 0x5549464E; // "UIFN"

    #region Game <-> EvilHop.Common.GameVersion

    public static Game FromEvilHop(EvilHopGameVersion game) => game switch
    {
        EvilHopGameVersion.N100F => Game.Scooby,
        EvilHopGameVersion.BFBB => Game.BFBB,
        EvilHopGameVersion.Incredibles => Game.Incredibles,
        EvilHopGameVersion.TSSM => Game.TSSM,
        EvilHopGameVersion.ROTU => Game.ROTU,
        EvilHopGameVersion.Ratatouille => Game.RatProto,
        _ => throw new ArgumentOutOfRangeException(nameof(game), game, "Unsupported EvilHop GameVersion."),
    };

    public static EvilHopGameVersion ToEvilHop(Game game) => game switch
    {
        Game.Scooby => EvilHopGameVersion.N100F,
        Game.BFBB => EvilHopGameVersion.BFBB,
        Game.Incredibles => EvilHopGameVersion.Incredibles,
        Game.TSSM => EvilHopGameVersion.TSSM,
        Game.ROTU => EvilHopGameVersion.ROTU,
        Game.RatProto => EvilHopGameVersion.Ratatouille,
        _ => throw new ArgumentOutOfRangeException(nameof(game), game, "Cannot convert Game to EvilHop.Common.GameVersion."),
    };

    public static bool TryToEvilHop(Game game, out EvilHopGameVersion result)
    {
        switch (game)
        {
            case Game.Scooby:
                result = EvilHopGameVersion.N100F;
                return true;
            case Game.BFBB:
                result = EvilHopGameVersion.BFBB;
                return true;
            case Game.Incredibles:
                result = EvilHopGameVersion.Incredibles;
                return true;
            case Game.TSSM:
                result = EvilHopGameVersion.TSSM;
                return true;
            case Game.ROTU:
                result = EvilHopGameVersion.ROTU;
                return true;
            case Game.RatProto:
                result = EvilHopGameVersion.Ratatouille;
                return true;
            default:
                result = default;
                return false;
        }
    }

    #endregion

    #region Platform <-> EvilHop.Common.Platform

    public static Platform FromEvilHop(EvilHopPlatform platform) => platform switch
    {
        EvilHopPlatform.GameCube => Platform.GameCube,
        EvilHopPlatform.Xbox => Platform.Xbox,
        EvilHopPlatform.PlayStation2 => Platform.PS2,
        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "Unsupported EvilHop Platform."),
    };

    public static Platform FromEvilHop(EvilHopPlatform? platform) =>
        platform.HasValue ? FromEvilHop(platform.Value) : Platform.Unknown;

    public static EvilHopPlatform ToEvilHop(Platform platform) => platform switch
    {
        Platform.GameCube => EvilHopPlatform.GameCube,
        Platform.Xbox => EvilHopPlatform.Xbox,
        Platform.PS2 => EvilHopPlatform.PlayStation2,
        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "Cannot convert Platform to EvilHop.Common.Platform."),
    };

    public static bool TryToEvilHop(Platform platform, out EvilHopPlatform result)
    {
        switch (platform)
        {
            case Platform.GameCube:
                result = EvilHopPlatform.GameCube;
                return true;
            case Platform.Xbox:
                result = EvilHopPlatform.Xbox;
                return true;
            case Platform.PS2:
                result = EvilHopPlatform.PlayStation2;
                return true;
            default:
                result = default;
                return false;
        }
    }

    #endregion

    #region AssetType <-> EvilHop.Common.AssetType

    public static AssetType FromEvilHop(EvilHopAssetType assetType, uint? dynaSubtypeHash = null, bool isJspInfo = false)
    {
        if (assetType == EvilHopAssetType.Dynamic)
            return dynaSubtypeHash.HasValue
                ? ((DynaType)dynaSubtypeHash.Value).ToDomainAssetType()
                : AssetType.CustomDyna;

        if (assetType == EvilHopAssetType.JSP && isJspInfo)
            return AssetType.JSPInfo;

        if ((uint)assetType == FourCC_TRCK)
            return AssetType.Track;

        if ((uint)assetType == FourCC_UIFN)
            return AssetType.UIFN;

        return assetType switch
        {
            EvilHopAssetType.AnimationList => AssetType.AnimationList,
            EvilHopAssetType.Animation => AssetType.Animation,
            EvilHopAssetType.AnimationTable => AssetType.AnimationTable,
            EvilHopAssetType.AttackTable => AssetType.AttackTable,
            EvilHopAssetType.BinkVideo => AssetType.BinkVideo,
            EvilHopAssetType.Boulder => AssetType.Boulder,
            EvilHopAssetType.BSP => AssetType.BSP,
            EvilHopAssetType.Button => AssetType.Button,
            EvilHopAssetType.Camera => AssetType.Camera,
            EvilHopAssetType.CameraCurve => AssetType.CameraCurve,
            EvilHopAssetType.Counter => AssetType.Counter,
            EvilHopAssetType.CollisionTable => AssetType.CollisionTable,
            EvilHopAssetType.Conditional => AssetType.Conditional,
            EvilHopAssetType.Credits => AssetType.Credits,
            EvilHopAssetType.Cutscene => AssetType.Cutscene,
            EvilHopAssetType.CutsceneManager => AssetType.CutsceneManager,
            EvilHopAssetType.CutsceneStreamingSound => AssetType.CutsceneStreamingSound,
            EvilHopAssetType.CutsceneTable => AssetType.CutsceneTableOfContents,
            EvilHopAssetType.DestructibleAsset => AssetType.Destructible,
            EvilHopAssetType.Dispatcher => AssetType.Dispatcher,
            EvilHopAssetType.DiscoFloor => AssetType.DiscoFloor,
            EvilHopAssetType.DestructibleObject => AssetType.DestructibleObject,
            EvilHopAssetType.DashTrack => AssetType.DashTrack,
            EvilHopAssetType.Duplicator => AssetType.Duplicator,
            EvilHopAssetType.ElectricArcGenerator => AssetType.ElectricArcGenerator,
            EvilHopAssetType.Environment => AssetType.Environment,
            EvilHopAssetType.Fly => AssetType.Flythrough,
            EvilHopAssetType.Fog => AssetType.Fog,
            EvilHopAssetType.GrassMesh => AssetType.GrassMesh,
            EvilHopAssetType.Group => AssetType.Group,
            EvilHopAssetType.Gust => AssetType.Gust,
            EvilHopAssetType.Hangable => AssetType.Hangable,
            EvilHopAssetType.JawDataTable => AssetType.JawDataTable,
            EvilHopAssetType.JSP => AssetType.JSP,
            EvilHopAssetType.Light => AssetType.Light,
            EvilHopAssetType.LightKit => AssetType.LightKit,
            EvilHopAssetType.LobMaster => AssetType.LobMaster,
            EvilHopAssetType.LODTable => AssetType.LevelOfDetailTable,
            EvilHopAssetType.SurfaceMapper => AssetType.SurfaceMapper,
            EvilHopAssetType.ModelInfo => AssetType.ModelInfo,
            EvilHopAssetType.Model => AssetType.Model,
            EvilHopAssetType.MorphTarget => AssetType.MorphTarget,
            EvilHopAssetType.Marker => AssetType.Marker,
            EvilHopAssetType.MovePoint => AssetType.MovePoint,
            EvilHopAssetType.NavigationMesh => AssetType.NavigationMesh,
            EvilHopAssetType.NPC => AssetType.Villain,
            EvilHopAssetType.NPCSettings => AssetType.NPCSettings,
            EvilHopAssetType.OneLiner => AssetType.OneLiner,
            EvilHopAssetType.ParticleEmitter => AssetType.ParticleEmitter,
            EvilHopAssetType.ParticleEmitterProperty => AssetType.ParticleProperties,
            EvilHopAssetType.ParticleSystem => AssetType.ParticleSystem,
            EvilHopAssetType.Pendulum => AssetType.Pendulum,
            EvilHopAssetType.ProgressScript => AssetType.ProgressScript,
            EvilHopAssetType.PickupTable => AssetType.PickupTable,
            EvilHopAssetType.PipeInfoTable => AssetType.PipeInfoTable,
            EvilHopAssetType.Pickup => AssetType.Pickup,
            EvilHopAssetType.Platform => AssetType.Platform,
            EvilHopAssetType.Player => AssetType.Player,
            EvilHopAssetType.Portal => AssetType.Portal,
            EvilHopAssetType.Projectile => AssetType.Projectile,
            EvilHopAssetType.ReactiveAnimation => AssetType.ReactiveAnimation,
            EvilHopAssetType.RawImage => AssetType.RawImage,
            EvilHopAssetType.Texture => AssetType.Texture,
            EvilHopAssetType.Script => AssetType.Script,
            EvilHopAssetType.SoundEffect => AssetType.SDFX,
            EvilHopAssetType.SoundFX => AssetType.SFX,
            EvilHopAssetType.SoundGroup => AssetType.SoundGroup,
            EvilHopAssetType.SimpleShadowTable => AssetType.ShadowTable,
            EvilHopAssetType.Shrapnel => AssetType.Shrapnel,
            EvilHopAssetType.SimpleObject => AssetType.SimpleObject,
            EvilHopAssetType.SlideProperty => AssetType.SlideProperty,
            EvilHopAssetType.Sound => AssetType.Sound,
            EvilHopAssetType.SoundInfo => AssetType.SoundInfo,
            EvilHopAssetType.StreamingSound => AssetType.SoundStream,
            EvilHopAssetType.Spline => AssetType.Spline,
            EvilHopAssetType.SplinePath => AssetType.SplinePath,
            EvilHopAssetType.SceneSettings => AssetType.SceneSettings,
            EvilHopAssetType.Subtitles => AssetType.Subtitles,
            EvilHopAssetType.Surface => AssetType.Surface,
            EvilHopAssetType.StreamingTexture => AssetType.TextureStream,
            EvilHopAssetType.Text => AssetType.Text,
            EvilHopAssetType.Timer => AssetType.Timer,
            EvilHopAssetType.PickupTypes => AssetType.PickupTypes,
            EvilHopAssetType.Trigger => AssetType.Trigger,
            EvilHopAssetType.ThrowableTable => AssetType.ThrowableTable,
            EvilHopAssetType.UI => AssetType.UserInterface,
            EvilHopAssetType.UIFont => AssetType.UserInterfaceFont,
            EvilHopAssetType.UIMotion => AssetType.UserInterfaceMotion,
            EvilHopAssetType.Villain => AssetType.NPC,
            EvilHopAssetType.VillainProperties => AssetType.NPCProperties,
            EvilHopAssetType.Volume => AssetType.Volume,
            EvilHopAssetType.Wireframe => AssetType.WireframeModel,
            EvilHopAssetType.ZipLine => AssetType.ZipLine,
            _ => AssetType.Custom,
        };
    }

    public static EvilHopAssetType ToEvilHop(AssetType assetType)
    {
        if (assetType.IsDyna())
            return EvilHopAssetType.Dynamic;

        return assetType switch
        {
            AssetType.AnimationList => EvilHopAssetType.AnimationList,
            AssetType.Animation => EvilHopAssetType.Animation,
            AssetType.AnimationTable => EvilHopAssetType.AnimationTable,
            AssetType.AttackTable => EvilHopAssetType.AttackTable,
            AssetType.BinkVideo => EvilHopAssetType.BinkVideo,
            AssetType.Boulder => EvilHopAssetType.Boulder,
            AssetType.BSP => EvilHopAssetType.BSP,
            AssetType.Button => EvilHopAssetType.Button,
            AssetType.Camera => EvilHopAssetType.Camera,
            AssetType.CameraCurve => EvilHopAssetType.CameraCurve,
            AssetType.Counter => EvilHopAssetType.Counter,
            AssetType.CollisionTable => EvilHopAssetType.CollisionTable,
            AssetType.Conditional => EvilHopAssetType.Conditional,
            AssetType.Credits => EvilHopAssetType.Credits,
            AssetType.Cutscene => EvilHopAssetType.Cutscene,
            AssetType.CutsceneManager => EvilHopAssetType.CutsceneManager,
            AssetType.CutsceneStreamingSound => EvilHopAssetType.CutsceneStreamingSound,
            AssetType.CutsceneTableOfContents => EvilHopAssetType.CutsceneTable,
            AssetType.Destructible => EvilHopAssetType.DestructibleAsset,
            AssetType.Dispatcher => EvilHopAssetType.Dispatcher,
            AssetType.DiscoFloor => EvilHopAssetType.DiscoFloor,
            AssetType.DestructibleObject => EvilHopAssetType.DestructibleObject,
            AssetType.DashTrack => EvilHopAssetType.DashTrack,
            AssetType.Duplicator => EvilHopAssetType.Duplicator,
            AssetType.ElectricArcGenerator => EvilHopAssetType.ElectricArcGenerator,
            AssetType.Environment => EvilHopAssetType.Environment,
            AssetType.Flythrough => EvilHopAssetType.Fly,
            AssetType.Fog => EvilHopAssetType.Fog,
            AssetType.GrassMesh => EvilHopAssetType.GrassMesh,
            AssetType.Group => EvilHopAssetType.Group,
            AssetType.Gust => EvilHopAssetType.Gust,
            AssetType.Hangable => EvilHopAssetType.Hangable,
            AssetType.JawDataTable => EvilHopAssetType.JawDataTable,
            AssetType.JSP or AssetType.JSPInfo => EvilHopAssetType.JSP,
            AssetType.Light => EvilHopAssetType.Light,
            AssetType.LightKit => EvilHopAssetType.LightKit,
            AssetType.LobMaster => EvilHopAssetType.LobMaster,
            AssetType.LevelOfDetailTable => EvilHopAssetType.LODTable,
            AssetType.SurfaceMapper => EvilHopAssetType.SurfaceMapper,
            AssetType.ModelInfo => EvilHopAssetType.ModelInfo,
            AssetType.Model => EvilHopAssetType.Model,
            AssetType.MorphTarget => EvilHopAssetType.MorphTarget,
            AssetType.Marker => EvilHopAssetType.Marker,
            AssetType.MovePoint => EvilHopAssetType.MovePoint,
            AssetType.NavigationMesh => EvilHopAssetType.NavigationMesh,
            AssetType.Villain => EvilHopAssetType.NPC,
            AssetType.NPCSettings => EvilHopAssetType.NPCSettings,
            AssetType.OneLiner => EvilHopAssetType.OneLiner,
            AssetType.ParticleEmitter => EvilHopAssetType.ParticleEmitter,
            AssetType.ParticleProperties => EvilHopAssetType.ParticleEmitterProperty,
            AssetType.ParticleSystem => EvilHopAssetType.ParticleSystem,
            AssetType.Pendulum => EvilHopAssetType.Pendulum,
            AssetType.ProgressScript => EvilHopAssetType.ProgressScript,
            AssetType.PickupTable => EvilHopAssetType.PickupTable,
            AssetType.PipeInfoTable => EvilHopAssetType.PipeInfoTable,
            AssetType.Pickup => EvilHopAssetType.Pickup,
            AssetType.Platform => EvilHopAssetType.Platform,
            AssetType.Player => EvilHopAssetType.Player,
            AssetType.Portal => EvilHopAssetType.Portal,
            AssetType.Projectile => EvilHopAssetType.Projectile,
            AssetType.ReactiveAnimation => EvilHopAssetType.ReactiveAnimation,
            AssetType.RawImage => EvilHopAssetType.RawImage,
            AssetType.Texture => EvilHopAssetType.Texture,
            AssetType.Script => EvilHopAssetType.Script,
            AssetType.SDFX => EvilHopAssetType.SoundEffect,
            AssetType.SFX => EvilHopAssetType.SoundFX,
            AssetType.SoundGroup => EvilHopAssetType.SoundGroup,
            AssetType.ShadowTable => EvilHopAssetType.SimpleShadowTable,
            AssetType.Shrapnel => EvilHopAssetType.Shrapnel,
            AssetType.SimpleObject => EvilHopAssetType.SimpleObject,
            AssetType.SlideProperty => EvilHopAssetType.SlideProperty,
            AssetType.Sound => EvilHopAssetType.Sound,
            AssetType.SoundInfo => EvilHopAssetType.SoundInfo,
            AssetType.SoundStream => EvilHopAssetType.StreamingSound,
            AssetType.Spline => EvilHopAssetType.Spline,
            AssetType.SplinePath => EvilHopAssetType.SplinePath,
            AssetType.SceneSettings => EvilHopAssetType.SceneSettings,
            AssetType.Subtitles => EvilHopAssetType.Subtitles,
            AssetType.Surface => EvilHopAssetType.Surface,
            AssetType.TextureStream => EvilHopAssetType.StreamingTexture,
            AssetType.Text => EvilHopAssetType.Text,
            AssetType.Timer => EvilHopAssetType.Timer,
            AssetType.PickupTypes => EvilHopAssetType.PickupTypes,
            AssetType.Track => (EvilHopAssetType)FourCC_TRCK,
            AssetType.Trigger => EvilHopAssetType.Trigger,
            AssetType.ThrowableTable => EvilHopAssetType.ThrowableTable,
            AssetType.UserInterface => EvilHopAssetType.UI,
            AssetType.UIFN => (EvilHopAssetType)FourCC_UIFN,
            AssetType.UserInterfaceFont => EvilHopAssetType.UIFont,
            AssetType.UserInterfaceMotion => EvilHopAssetType.UIMotion,
            AssetType.NPC => EvilHopAssetType.Villain,
            AssetType.NPCProperties => EvilHopAssetType.VillainProperties,
            AssetType.Volume => EvilHopAssetType.Volume,
            AssetType.WireframeModel => EvilHopAssetType.Wireframe,
            AssetType.ZipLine => EvilHopAssetType.ZipLine,
            _ => throw new ArgumentOutOfRangeException(nameof(assetType), assetType, "Cannot convert AssetType to EvilHop.Common.AssetType."),
        };
    }

    public static bool TryGetDynaSubtypeHash(AssetType assetType, out uint dynaSubtypeHash)
    {
        if (assetType.TryGetDynaType(out DynaType dynaType))
        {
            dynaSubtypeHash = (uint)dynaType;
            return true;
        }

        dynaSubtypeHash = 0;
        return false;
    }

    #endregion

    #region LayerType <-> EvilHop.Common.LayerType

    public static LayerType FromEvilHop(EvilHopLayerType layerType) => layerType switch
    {
        EvilHopLayerType.Default => LayerType.DEFAULT,
        EvilHopLayerType.Texture => LayerType.TEXTURE,
        EvilHopLayerType.TextureStream => LayerType.TEXTURE_STRM,
        EvilHopLayerType.BSP => LayerType.BSP,
        EvilHopLayerType.Model => LayerType.MODEL,
        EvilHopLayerType.Animation => LayerType.ANIMATION,
        EvilHopLayerType.VRAM => LayerType.VRAM,
        EvilHopLayerType.SRAM => LayerType.SRAM,
        EvilHopLayerType.SoundTable => LayerType.SNDTOC,
        EvilHopLayerType.Cutscene => LayerType.CUTSCENE,
        EvilHopLayerType.CutsceneTable => LayerType.CUTSCENETOC,
        EvilHopLayerType.JSPInfo => LayerType.JSPINFO,
        _ => throw new ArgumentOutOfRangeException(nameof(layerType), layerType, "Unsupported EvilHop LayerType."),
    };

    public static EvilHopLayerType ToEvilHop(LayerType layerType) => layerType switch
    {
        LayerType.DEFAULT => EvilHopLayerType.Default,
        LayerType.TEXTURE => EvilHopLayerType.Texture,
        LayerType.TEXTURE_STRM => EvilHopLayerType.TextureStream,
        LayerType.BSP => EvilHopLayerType.BSP,
        LayerType.MODEL => EvilHopLayerType.Model,
        LayerType.ANIMATION => EvilHopLayerType.Animation,
        LayerType.VRAM => EvilHopLayerType.VRAM,
        LayerType.SRAM => EvilHopLayerType.SRAM,
        LayerType.SNDTOC => EvilHopLayerType.SoundTable,
        LayerType.CUTSCENE => EvilHopLayerType.Cutscene,
        LayerType.CUTSCENETOC => EvilHopLayerType.CutsceneTable,
        LayerType.JSPINFO => EvilHopLayerType.JSPInfo,
        _ => throw new ArgumentOutOfRangeException(nameof(layerType), layerType, "Cannot convert LayerType to EvilHop.Common.LayerType."),
    };

    public static int ToGameSpecificLayerType(EvilHopLayerType layerType, Game game) =>
        LayerService.LayerTypeGenericToSpecific(FromEvilHop(layerType), game);

    public static EvilHopLayerType FromGameSpecificLayerType(int layerType, Game game) =>
        ToEvilHop(LayerService.LayerTypeSpecificToGeneric(layerType, game));

    #endregion
}
