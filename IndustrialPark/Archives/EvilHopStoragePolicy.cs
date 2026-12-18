using EvilHop.Assets;
using EvilHop.Serialization;
using System.Collections.Generic;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialPark.Archives;

/// <summary>
/// Explicit opt-in policy governing which asset types and dynamic kinds are stored natively as
/// EvilHop-backed <see cref="AssetHost"/> instances in <see cref="AssetRepository"/>.
///
/// Only non-rendered, parity-verified EvilHop v0.8.0 <see cref="SupportState.Typed"/> types
/// and logic <see cref="DynamicKind"/> values are opted in. Types with known layout divergences,
/// serialization limitations (such as <see cref="AssetType.Cutscene"/>), renderer hooks, or
/// WinForms/subscriber dependencies remain hosted on transitional legacy
/// <see cref="IndustrialPark.Assets.Asset"/> models.
/// </summary>
public static class EvilHopStoragePolicy
{
    private const short MaxDynamicVersionScan = 32;

    private static readonly HashSet<AssetType> optInAssetTypes =
    [
        // EvilHop-typed assets unimplemented in legacy AssetService (3):
        AssetType.MorphTarget,
        AssetType.SceneSettings,
        AssetType.SlideProperty,

        // Parity-verified table/sound asset types migrated to host-native TableAssetManager,
        // SoundManager, ArchiveTransformer, ModelTableControllers, and InternalSoundEditor (6):
        AssetType.CollisionTable,
        AssetType.JawDataTable,
        AssetType.LODTable,
        AssetType.PipeInfoTable,
        AssetType.SimpleShadowTable,
        AssetType.SoundInfo,

        // Parity-verified non-rendered asset types without renderer, ArchiveSubscriber,
        // table-merging, or legacy WinForms dependencies (9):
        AssetType.AttackTable,
        AssetType.CameraCurve,
        AssetType.Credits,
        AssetType.CutsceneTable,
        AssetType.OneLiner,
        AssetType.ReactiveAnimation,
        AssetType.Subtitles,
        AssetType.ThrowableTable,
        AssetType.VillainProperties,

        // Wave 1 parity-verified non-rendered logic, particle, table, and scene-descriptor types (24):
        AssetType.Counter,
        AssetType.Conditional,
        AssetType.Timer,
        AssetType.Dispatcher,
        AssetType.Portal,
        AssetType.Surface,
        AssetType.SurfaceMapper,
        AssetType.CutsceneManager,
        AssetType.DiscoFloor,
        AssetType.Gust,
        AssetType.LobMaster,
        AssetType.Projectile,
        AssetType.ParticleEmitter,
        AssetType.ParticleEmitterProperty,
        AssetType.ParticleSystem,
        AssetType.Shrapnel,
        AssetType.AnimationTable,
        AssetType.DestructibleAsset,
        AssetType.SplinePath,
        AssetType.UIMotion,
        AssetType.PickupTypes,
        AssetType.Environment,
        AssetType.LightKit,
        AssetType.PickupTable
    ];

    private static readonly HashSet<DynamicKind> optInDynamicKinds =
    [
        DynamicKind.BusStop,
        DynamicKind.Flythrough,
        DynamicKind.RaceTimer,
        DynamicKind.TalkBox,
        DynamicKind.TaskBox
    ];

    public static IReadOnlySet<AssetType> OptInAssetTypes => optInAssetTypes;

    public static IReadOnlySet<DynamicKind> OptInDynamicKinds => optInDynamicKinds;

    public static bool IsOptInAssetType(AssetType assetType) => optInAssetTypes.Contains(assetType);

    public static bool IsOptInDynamicKind(DynamicKind dynamicKind) => optInDynamicKinds.Contains(dynamicKind);

    public static bool IsOptInKind(AssetKind assetKind)
    {
        if (assetKind.IsJspInfo)
            return false;

        if (assetKind.IsDynamic)
            return assetKind.DynamicKind is { } dynamicKind && optInDynamicKinds.Contains(dynamicKind);

        return optInAssetTypes.Contains(assetKind.AssetType);
    }

    public static bool IsNonDefaultProfile(FormatProfile profile, GameVersion game, Platform platform)
    {
        if (profile == null || profile.Game != game)
            return false;

        var defaultProfile = Serializer.Create(game, platform).Profile;
        return (profile with { Platform = platform }) != defaultProfile;
    }

    public static bool ShouldStoreAsEvilHop(AssetRecord record, GameVersion game, Platform platform) =>
        ShouldStoreAsEvilHop(record, game, platform, formatProfile: null);

    public static bool ShouldStoreAsEvilHop(AssetRecord record, GameVersion game, Platform platform, FormatProfile formatProfile)
    {
        if (record == null)
            return false;

        if (record.AssetKind.IsJspInfo)
            return false;

        if (IsNonDefaultProfile(formatProfile, game, platform))
            return AssetHost.GetEvilHopSupport(record, game, platform) == SupportState.Typed;

        if (record.AssetKind.IsDynamic)
        {
            if (record.AssetKind.DynamicKind is not { } dynamicKind || !optInDynamicKinds.Contains(dynamicKind))
                return false;

            return AssetHost.GetEvilHopSupport(record, game, platform) == SupportState.Typed;
        }

        if (!optInAssetTypes.Contains(record.AssetType))
            return false;

        return AssetHost.GetEvilHopSupport(record, game, platform) == SupportState.Typed;
    }

    internal static bool TryCreateDefaultEvilHopRecord(
        AssetRecord record,
        GameVersion game,
        Platform platform,
        out AssetRecord populatedRecord,
        FormatProfile formatProfile = null)
    {
        populatedRecord = null;
        if (record == null || !IsOptInKind(record.AssetKind))
            return false;

        EvilAsset defaultAsset;
        if (record.AssetKind.IsDynamic)
        {
            if (record.AssetKind.DynamicKind is not { } dynamicKind)
                return false;

            if (!TryGetDefaultTypedDynamicVersion(dynamicKind, game, out short version))
                return false;

            DynamicAsset dynamicAsset = CreateDefaultDynamicAsset(dynamicKind);
            if (dynamicAsset == null)
                return false;

            dynamicAsset.Physical.Version = version;
            defaultAsset = dynamicAsset;
        }
        else
        {
            if (AssetSupport.Of(record.AssetType, game) != SupportState.Typed)
                return false;

            defaultAsset = CreateDefaultAsset(record.AssetType);
            if (defaultAsset == null)
                return false;
        }

        defaultAsset.Id = new AssetId(record.AssetID);
        defaultAsset.Name = record.AssetName ?? "";
        defaultAsset.FileName = record.AssetFileName ?? "";
        defaultAsset.Physical.Flags = record.Flags;
        defaultAsset.Physical.Checksum = unchecked((uint)record.Checksum);
        defaultAsset.Physical.Alignment = record.Alignment;

        var profile = formatProfile != null && formatProfile.Game == game
            ? formatProfile with { Platform = platform }
            : Serializer.Create(game, platform).Profile;
        byte[] data = AssetCodec.Write(defaultAsset, profile);
        if (data == null || data.Length == 0)
            return false;

        populatedRecord = record with
        {
            Data = data,
            Game = game,
            Platform = platform,
            FileSize = data.Length
        };
        return true;
    }

    private static bool TryGetDefaultTypedDynamicVersion(DynamicKind dynamicKind, GameVersion game, out short version)
    {
        for (short candidate = 0; candidate <= MaxDynamicVersionScan; candidate++)
        {
            if (AssetSupport.Of(dynamicKind, game, candidate) == SupportState.Typed)
            {
                version = candidate;
                return true;
            }
        }

        version = 0;
        return false;
    }

    private static EvilAsset CreateDefaultAsset(AssetType assetType) => assetType switch
    {
        AssetType.MorphTarget => new MorphTargetAsset(),
        AssetType.SceneSettings => new SceneSettingsAsset(),
        AssetType.SlideProperty => new SlidePropertyAsset(),
        AssetType.CollisionTable => new CollisionTableAsset(),
        AssetType.JawDataTable => new JawDataTableAsset(),
        AssetType.LODTable => new LODTableAsset(),
        AssetType.PipeInfoTable => new PipeInfoTableAsset(),
        AssetType.SimpleShadowTable => new SimpleShadowTableAsset(),
        AssetType.SoundInfo => new SoundInfoAsset(),
        AssetType.AttackTable => new AttackTableAsset(),
        AssetType.CameraCurve => new CameraCurveAsset(),
        AssetType.Credits => new CreditsAsset(),
        AssetType.CutsceneTable => new CutsceneTableAsset(),
        AssetType.OneLiner => new OneLinerAsset(),
        AssetType.ReactiveAnimation => new ReactiveAnimationAsset(),
        AssetType.Subtitles => new SubtitlesAsset(),
        AssetType.ThrowableTable => new ThrowableTableAsset(),
        AssetType.VillainProperties => new VillainPropertiesAsset(),
        AssetType.Counter => new CounterAsset(),
        AssetType.Conditional => new ConditionalAsset(),
        AssetType.Timer => new TimerAsset(),
        AssetType.Dispatcher => new DispatcherAsset(),
        AssetType.Portal => new PortalAsset(),
        AssetType.Surface => new SurfaceAsset(),
        AssetType.SurfaceMapper => new SurfaceMapperAsset(),
        AssetType.CutsceneManager => new CutsceneManagerAsset(),
        AssetType.DiscoFloor => new DiscoFloorAsset(),
        AssetType.Gust => new GustAsset(),
        AssetType.LobMaster => new LobMasterAsset(),
        AssetType.Projectile => new ProjectileAsset(),
        AssetType.ParticleEmitter => new ParticleEmitterAsset(),
        AssetType.ParticleEmitterProperty => new ParticleEmitterPropertyAsset(),
        AssetType.ParticleSystem => new ParticleSystemAsset(),
        AssetType.Shrapnel => new ShrapnelAsset(),
        AssetType.AnimationTable => new AnimationTableAsset(),
        AssetType.DestructibleAsset => new DestructibleAsset(),
        AssetType.SplinePath => new SplinePathAsset(),
        AssetType.UIMotion => new UIMotionAsset(),
        AssetType.PickupTypes => new PickupTypesAsset(),
        AssetType.Environment => new EnvironmentAsset(),
        AssetType.LightKit => new LightKitAsset(),
        AssetType.PickupTable => new PickupTableAsset(),
        _ => null
    };

    private static DynamicAsset CreateDefaultDynamicAsset(DynamicKind dynamicKind) => dynamicKind switch
    {
        DynamicKind.BusStop => new BusStopDynamicAsset(),
        DynamicKind.Flythrough => new FlythroughDynamicAsset(),
        DynamicKind.RaceTimer => new RaceTimerDynamicAsset(),
        DynamicKind.TalkBox => new TalkBoxDynamicAsset(),
        DynamicKind.TaskBox => new TaskBoxDynamicAsset(),
        _ => null
    };
}
