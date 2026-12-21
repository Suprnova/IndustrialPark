using EvilHop.Assets;
using EvilHop.Serialization;
using System.Collections.Generic;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialPark.Archives;

/// <summary>
/// Explicit opt-in policy governing which asset types and dynamic kinds are stored natively as
/// EvilHop-backed <see cref="AssetHost"/> instances in <see cref="AssetRepository"/>.
///
/// Covers all parity-verified EvilHop <see cref="SupportState.Typed"/> asset types (82)
/// and <see cref="DynamicKind"/> values (124). Types with known serialization limitations
/// (such as <see cref="AssetType.Cutscene"/>), non-Typed/raw-bytes asset types, and
/// <see cref="AssetKind.IsJspInfo"/> remain hosted on transitional legacy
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
        AssetType.PickupTable,

        // Wave 2a parity-verified non-rendered / editor-backed types (11):
        AssetType.Animation,
        AssetType.AnimationList,
        AssetType.Fly,
        AssetType.Fog,
        AssetType.Group,
        AssetType.ModelInfo,
        AssetType.NPCSettings,
        AssetType.ProgressScript,
        AssetType.Script,
        AssetType.SoundGroup,
        AssetType.Text,

        // Wave 2b parity-verified rendered entity types (15):
        AssetType.Boulder,
        AssetType.Button,
        AssetType.DestructibleObject,
        AssetType.ElectricArcGenerator,
        AssetType.Hangable,
        AssetType.NPC,
        AssetType.Pendulum,
        AssetType.Pickup,
        AssetType.Platform,
        AssetType.Player,
        AssetType.SimpleObject,
        AssetType.Trigger,
        AssetType.UI,
        AssetType.UIFont,
        AssetType.Villain,

        // Wave 2b parity-verified rendered non-entity types (14):
        AssetType.Camera,
        AssetType.DashTrack,
        AssetType.Duplicator,
        AssetType.GrassMesh,
        AssetType.Light,
        AssetType.Marker,
        AssetType.MovePoint,
        AssetType.NavigationMesh,
        AssetType.SoundEffect,
        AssetType.SoundFX,
        AssetType.Spline,
        AssetType.Volume,
        AssetType.Wireframe,
        AssetType.ZipLine
    ];

    private static readonly HashSet<DynamicKind> optInDynamicKinds =
    [
        // Wave 1 logic dynamics (5):
        DynamicKind.BusStop,
        DynamicKind.Flythrough,
        DynamicKind.RaceTimer,
        DynamicKind.TalkBox,
        DynamicKind.TaskBox,

        // Wave 2a non-rendered dynamic (1):
        DynamicKind.RingControl,

        // Wave 2b rendered dynamics (13):
        DynamicKind.EnemySBBucketOTron,
        DynamicKind.EnemySBCastNCrew,
        DynamicKind.EnemySBCritter,
        DynamicKind.EnemySBDennis,
        DynamicKind.EnemySBFrogFish,
        DynamicKind.EnemySBMindy,
        DynamicKind.EnemySBNeptune,
        DynamicKind.EnemySBStandard,
        DynamicKind.EnemySBSupplyCrate,
        DynamicKind.EnemySBTurret,
        DynamicKind.Pointer,
        DynamicKind.Ring,
        DynamicKind.Teleport,

        // Wave 3a gameplay dynamics (7):
        DynamicKind.CameraPreset,
        DynamicKind.ContextObjectSpringboard,
        DynamicKind.FreezableObject,
        DynamicKind.INPickup,
        DynamicKind.InteractionSwitchLever,
        DynamicKind.InterestPointer,
        DynamicKind.Vent,

        // Wave 3b enemy and NPC dynamics (18):
        DynamicKind.EnemyIN2Bomber,
        DynamicKind.EnemyIN2BossUnderminerDrill,
        DynamicKind.EnemyIN2BossUnderminerUM,
        DynamicKind.EnemyIN2Chicken,
        DynamicKind.EnemyIN2Driller,
        DynamicKind.EnemyIN2Enforcer,
        DynamicKind.EnemyIN2Humanoid,
        DynamicKind.EnemyIN2RobotTank,
        DynamicKind.EnemyIN2Scientist,
        DynamicKind.EnemyIN2Shooter,
        DynamicKind.EnemyRATSLeftArm,
        DynamicKind.EnemyRATSRightArm,
        DynamicKind.EnemyRATSSwarmBug,
        DynamicKind.EnemyRATSSwarmOwl,
        DynamicKind.EnemyRATSThief,
        DynamicKind.EnemyRATSWaiter,
        DynamicKind.EnemyNPCGate,
        DynamicKind.EnemyNPCWalls,

        // Wave 3c effect dynamics (7):
        DynamicKind.EffectFlamethrower,
        DynamicKind.EffectLight,
        DynamicKind.EffectLightning,
        DynamicKind.EffectParticleGenerator,
        DynamicKind.EffectRumbleSphericalEmitter,
        DynamicKind.EffectScreenWarp,
        DynamicKind.EffectSmokeEmitter,

        // Wave 4a v0.10.0 spatial dynamics (7):
        DynamicKind.TrainCar,
        DynamicKind.CarryingCarryableObject,
        DynamicKind.EffectSparkEmitter,
        DynamicKind.FlameEmitter,
        DynamicKind.HUDCompassObject,
        DynamicKind.IncrediblesIcon,
        DynamicKind.NPCCoverPoint,

        // Wave 4b v0.10.0 UI and HUD dynamics (12):
        DynamicKind.UIBox,
        DynamicKind.UIController,
        DynamicKind.UIImage,
        DynamicKind.UIModel,
        DynamicKind.UIText,
        DynamicKind.UITextUserString,
        DynamicKind.HUDCompassSystem,
        DynamicKind.HUDImage,
        DynamicKind.HUDMeterFont,
        DynamicKind.HUDMeterUnit,
        DynamicKind.HUDModel,
        DynamicKind.HUDText,

        // Wave 4c v0.10.0 non-renderable gameplay, camera, carryable-property, interaction, and NPC dynamics (33):
        // Gameplay (15):
        DynamicKind.BoulderGenerator,
        DynamicKind.BulletMark,
        DynamicKind.BulletTime,
        DynamicKind.BungeeDrop,
        DynamicKind.BungeeHook,
        DynamicKind.Grapple,
        DynamicKind.Hangable,
        DynamicKind.JSPExtraData,
        DynamicKind.LaserBeam,
        DynamicKind.RubbleGenerator,
        DynamicKind.Taxi,
        DynamicKind.TextBox,
        DynamicKind.TrainJunction,
        DynamicKind.Turret,
        DynamicKind.VentType,

        // Camera (6):
        DynamicKind.CameraBinaryPOI,
        DynamicKind.CameraParamAsset,
        DynamicKind.CameraTransitionTime,
        DynamicKind.CameraTweak,
        DynamicKind.DashCameraSpline,
        DynamicKind.RbandCameraAsset,

        // Carryable-property (4):
        DynamicKind.CarryingCarryablePropertyGenericUseProperty,
        DynamicKind.CarryingCarryablePropertyUsePropertyAttract,
        DynamicKind.CarryingCarryablePropertyUsePropertyRepel,
        DynamicKind.CarryingCarryablePropertyUsePropertySwipe,

        // Context-object and interaction (5):
        DynamicKind.ContextObjectPoleSwing,
        DynamicKind.ContextObjectTightrope,
        DynamicKind.InteractionLaunch,
        DynamicKind.InteractionLift,
        DynamicKind.InteractionTurn,

        // NPC (3):
        DynamicKind.NPCGroup,
        DynamicKind.NPCNPCCustomAV,
        DynamicKind.NPCSettings,

        // Wave 4d v0.10.0 non-renderable effect, audio, logic, mission, and control dynamics (21):
        // Effect (11):
        DynamicKind.EffectGrass,
        DynamicKind.EffectLensFlareElement,
        DynamicKind.EffectLensFlareSource,
        DynamicKind.EffectLightEffectFlicker,
        DynamicKind.EffectLightEffectStrobe,
        DynamicKind.EffectRumble,
        DynamicKind.EffectScreenFade,
        DynamicKind.EffectSplash,
        DynamicKind.EffectSpotlight,
        DynamicKind.EffectUberLaser,
        DynamicKind.EffectWaterBody,

        // Audio, logic, mission, and control (10):
        DynamicKind.AnalogDeflection,
        DynamicKind.AnalogDirection,
        DynamicKind.AudioConversation,
        DynamicKind.Checkpoint,
        DynamicKind.LogicFunctionGenerator,
        DynamicKind.LogicMission,
        DynamicKind.LogicReference,
        DynamicKind.LogicTask,
        DynamicKind.PourWidget,
        DynamicKind.Twiddler
    ];

    private static readonly HashSet<AssetType> optInPayloadAssetTypes =
    [
        AssetType.BinkVideo
    ];

    public static IReadOnlySet<AssetType> OptInAssetTypes => optInAssetTypes;

    public static IReadOnlySet<AssetType> OptInPayloadAssetTypes => optInPayloadAssetTypes;

    public static IReadOnlySet<DynamicKind> OptInDynamicKinds => optInDynamicKinds;

    public static bool IsOptInAssetType(AssetType assetType) => optInAssetTypes.Contains(assetType);

    public static bool IsOptInPayloadAssetType(AssetType assetType) => optInPayloadAssetTypes.Contains(assetType);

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

        if (!record.AssetKind.IsDynamic && !record.AssetKind.IsJspInfo && IsOptInPayloadAssetType(record.AssetType))
            return AssetHost.GetEvilHopSupport(record, game, platform) == SupportState.Payload;

        if (!IsOptInKind(record.AssetKind))
            return false;

        return AssetHost.GetEvilHopSupport(record, game, platform) == SupportState.Typed;
    }

    /// <summary>
    /// Determines whether an <see cref="AssetHost"/> may be promoted to EvilHop storage for callers
    /// that accept both opted-in <see cref="SupportState.Typed"/> and <see cref="SupportState.Payload"/>
    /// hosts (such as <c>RandomizableArchive</c>).
    /// Rejects <see cref="AssetKind.IsJspInfo"/>, unknown custom asset types,
    /// <see cref="SupportState.Untyped"/>, and any <see cref="SupportState.Typed"/> kind that fails
    /// <see cref="IsOptInKind"/>, while allowing <see cref="SupportState.Payload"/>.
    /// </summary>
    public static bool ShouldPromoteToEvilHop(AssetHost host, GameVersion game)
    {
        if (host == null)
            return false;

        short? dynamicVersion = host.LegacyAsset is IndustrialPark.Assets.AssetDYNA dyna
            ? dyna.Version
            : null;

        return ShouldPromoteToEvilHop(host.AssetKind, game, dynamicVersion);
    }

    /// <summary>
    /// Determines whether an <see cref="AssetKind"/> may be promoted to EvilHop storage for callers
    /// that accept both opted-in <see cref="SupportState.Typed"/> and <see cref="SupportState.Payload"/>
    /// hosts.
    /// Rejects <see cref="AssetKind.IsJspInfo"/>, unknown custom asset types,
    /// <see cref="SupportState.Untyped"/>, and any <see cref="SupportState.Typed"/> kind that fails
    /// <see cref="IsOptInKind"/>, while allowing <see cref="SupportState.Payload"/>.
    /// </summary>
    public static bool ShouldPromoteToEvilHop(AssetKind assetKind, GameVersion game, short? dynamicVersion = null)
    {
        if (assetKind.IsJspInfo)
            return false;

        SupportState support;
        if (assetKind.IsDynamic)
        {
            if (assetKind.DynamicKind is not { } dynamicKind)
                return false;

            if (!dynamicVersion.HasValue)
                return IsOptInDynamicKind(dynamicKind);

            support = AssetSupport.Of(dynamicKind, game, dynamicVersion.Value);
        }
        else
        {
            if (!assetKind.AssetType.IsKnownAssetType())
                return false;

            support = AssetSupport.Of(assetKind.AssetType, game);
        }

        return support switch
        {
            SupportState.Payload => true,
            SupportState.Typed => IsOptInKind(assetKind),
            _ => false
        };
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
            if (dynamicAsset is TextBoxDynamicAsset textBox)
                textBox.Physical.LayoutVersion = version;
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
        EvilHopSelfIdSync.Sync(defaultAsset, defaultAsset.Id, preserveExistingSpecialIds: false);
        EvilHopEffectDynamicSync.SyncPolymorphicDiscriminators(defaultAsset);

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

        // Wave 2a non-rendered / editor-backed types (11):
        AssetType.Animation => new AnimationAsset(),
        AssetType.AnimationList => new AnimationListAsset(),
        AssetType.Fly => CreateDefaultFlyAsset(),
        AssetType.Fog => new FogAsset(),
        AssetType.Group => new GroupAsset(),
        AssetType.ModelInfo => new ModelInfoAsset(),
        AssetType.NPCSettings => new NPCSettingsAsset(),
        AssetType.ProgressScript => new ProgressScriptAsset(),
        AssetType.Script => new ScriptAsset(),
        AssetType.SoundGroup => new SoundGroupAsset(),
        AssetType.Text => new TextAsset(),

        // Wave 2b rendered EntityAsset types (15):
        AssetType.Boulder => new BoulderAsset(),
        AssetType.Button => new ButtonAsset(),
        AssetType.DestructibleObject => new DestructibleObjectAsset(),
        AssetType.ElectricArcGenerator => new ElectricArcGeneratorAsset(),
        AssetType.Hangable => new HangableAsset(),
        AssetType.NPC => new NPCAsset(),
        AssetType.Pendulum => new PendulumAsset(),
        AssetType.Pickup => new PickupAsset(),
        AssetType.Platform => new PlatformAsset(),
        AssetType.Player => new PlayerAsset(),
        AssetType.SimpleObject => new SimpleObjectAsset(),
        AssetType.Trigger => new TriggerAsset(),
        AssetType.UI => new UIAsset(),
        AssetType.UIFont => new UIFontAsset(),
        AssetType.Villain => new VillainAsset(),

        // Wave 2b non-entity rendered types (14):
        AssetType.Camera => new FollowCameraAsset(),
        AssetType.DashTrack => new DashTrackAsset(),
        AssetType.Duplicator => new DuplicatorAsset(),
        AssetType.GrassMesh => new GrassMeshAsset(),
        AssetType.Light => new LightAsset(),
        AssetType.Marker => new MarkerAsset(),
        AssetType.MovePoint => new MovePointAsset(),
        AssetType.NavigationMesh => new NavigationMeshAsset(),
        AssetType.SoundEffect => new SoundEffectAsset(),
        AssetType.SoundFX => new SoundFXAsset(),
        AssetType.Spline => new SplineAsset(),
        AssetType.Volume => new VolumeAsset(),
        AssetType.Wireframe => new WireframeAsset(),
        AssetType.ZipLine => new ZipLineAsset(),
        _ => null
    };

    private static FlyAsset CreateDefaultFlyAsset()
    {
        var fly = new FlyAsset();
        fly.Keys.Add(new FlyAsset.Key
        {
            Frame = 0,
            Right = new System.Numerics.Vector3(1f, 0f, 0f),
            Up = new System.Numerics.Vector3(0f, 1f, 0f),
            At = new System.Numerics.Vector3(0f, 0f, 1f),
            Position = System.Numerics.Vector3.Zero,
            Aperture = new System.Numerics.Vector2(1f, 1f),
            FocalLength = 1f
        });
        return fly;
    }

    private static DynamicAsset CreateDefaultDynamicAsset(DynamicKind dynamicKind) => dynamicKind switch
    {
        DynamicKind.BusStop => new BusStopDynamicAsset(),
        DynamicKind.Flythrough => new FlythroughDynamicAsset(),
        DynamicKind.RaceTimer => new RaceTimerDynamicAsset(),
        DynamicKind.TalkBox => new TalkBoxDynamicAsset(),
        DynamicKind.TaskBox => new TaskBoxDynamicAsset(),
        DynamicKind.RingControl => new RingControlDynamicAsset(),
        DynamicKind.EnemySBBucketOTron => new EnemySBBucketOTronDynamicAsset(),
        DynamicKind.EnemySBCastNCrew => new EnemySBCastNCrewDynamicAsset(),
        DynamicKind.EnemySBCritter => new EnemySBCritterDynamicAsset(),
        DynamicKind.EnemySBDennis => new EnemySBDennisDynamicAsset(),
        DynamicKind.EnemySBFrogFish => new EnemySBFrogFishDynamicAsset(),
        DynamicKind.EnemySBMindy => new EnemySBMindyDynamicAsset(),
        DynamicKind.EnemySBNeptune => new EnemySBNeptuneDynamicAsset(),
        DynamicKind.EnemySBStandard => new EnemySBStandardDynamicAsset(),
        DynamicKind.EnemySBSupplyCrate => new EnemySBSupplyCrateDynamicAsset(),
        DynamicKind.EnemySBTurret => new EnemySBTurretDynamicAsset(),
        DynamicKind.Pointer => new PointerDynamicAsset(),
        DynamicKind.Ring => new RingDynamicAsset(),
        DynamicKind.Teleport => new TeleportDynamicAsset(),
        DynamicKind.CameraPreset => new CameraPresetDynamicAsset(),
        DynamicKind.ContextObjectSpringboard => new ContextObjectSpringboardDynamicAsset(),
        DynamicKind.FreezableObject => new FreezableObjectDynamicAsset(),
        DynamicKind.INPickup => new INPickupDynamicAsset(),
        DynamicKind.InteractionSwitchLever => new InteractionSwitchLeverDynamicAsset(),
        DynamicKind.InterestPointer => new InterestPointerDynamicAsset(),
        DynamicKind.Vent => new VentDynamicAsset(),
        DynamicKind.EnemyIN2Bomber => new EnemyIN2BomberDynamicAsset(),
        DynamicKind.EnemyIN2BossUnderminerDrill => new EnemyIN2BossUnderminerDrillDynamicAsset(),
        DynamicKind.EnemyIN2BossUnderminerUM => new EnemyIN2BossUnderminerUMDynamicAsset(),
        DynamicKind.EnemyIN2Chicken => new EnemyIN2ChickenDynamicAsset(),
        DynamicKind.EnemyIN2Driller => new EnemyIN2DrillerDynamicAsset(),
        DynamicKind.EnemyIN2Enforcer => new EnemyIN2EnforcerDynamicAsset(),
        DynamicKind.EnemyIN2Humanoid => new EnemyIN2HumanoidDynamicAsset(),
        DynamicKind.EnemyIN2RobotTank => new EnemyIN2RobotTankDynamicAsset(),
        DynamicKind.EnemyIN2Scientist => new EnemyIN2ScientistDynamicAsset(),
        DynamicKind.EnemyIN2Shooter => new EnemyIN2ShooterDynamicAsset(),
        DynamicKind.EnemyRATSLeftArm => new EnemyRATSLeftArmDynamicAsset(),
        DynamicKind.EnemyRATSRightArm => new EnemyRATSRightArmDynamicAsset(),
        DynamicKind.EnemyRATSSwarmBug => new EnemyRATSSwarmBugDynamicAsset(),
        DynamicKind.EnemyRATSSwarmOwl => new EnemyRATSSwarmOwlDynamicAsset(),
        DynamicKind.EnemyRATSThief => new EnemyRATSThiefDynamicAsset(),
        DynamicKind.EnemyRATSWaiter => new EnemyRATSWaiterDynamicAsset(),
        DynamicKind.EnemyNPCGate => new EnemyNPCGateDynamicAsset(),
        DynamicKind.EnemyNPCWalls => new EnemyNPCWallsDynamicAsset(),
        DynamicKind.EffectFlamethrower => new EffectFlamethrowerDynamicAsset(),
        DynamicKind.EffectLight => new EffectLightDynamicAsset(),
        DynamicKind.EffectLightning => new EffectLightningDynamicAsset(),
        DynamicKind.EffectParticleGenerator => new EffectParticleGeneratorDynamicAsset(),
        DynamicKind.EffectRumbleSphericalEmitter => new EffectRumbleSphericalEmitterDynamicAsset(),
        DynamicKind.EffectScreenWarp => new EffectScreenWarpDynamicAsset(),
        DynamicKind.EffectSmokeEmitter => new EffectSmokeEmitterDynamicAsset(),
        DynamicKind.TrainCar => new TrainCarDynamicAsset(),
        DynamicKind.CarryingCarryableObject => new CarryingCarryableObjectDynamicAsset(),
        DynamicKind.EffectSparkEmitter => new EffectSparkEmitterDynamicAsset(),
        DynamicKind.FlameEmitter => new FlameEmitterDynamicAsset(),
        DynamicKind.HUDCompassObject => new HUDCompassObjectDynamicAsset(),
        DynamicKind.IncrediblesIcon => new IncrediblesIconDynamicAsset(),
        DynamicKind.NPCCoverPoint => new NPCCoverPointDynamicAsset(),
        DynamicKind.UIBox => new UIBoxDynamicAsset(),
        DynamicKind.UIController => new UIControllerDynamicAsset(),
        DynamicKind.UIImage => new UIImageDynamicAsset(),
        DynamicKind.UIModel => new UIModelDynamicAsset(),
        DynamicKind.UIText => new UITextDynamicAsset(),
        DynamicKind.UITextUserString => new UITextUserStringDynamicAsset(),
        DynamicKind.HUDCompassSystem => new HUDCompassSystemDynamicAsset(),
        DynamicKind.HUDImage => new HUDImageDynamicAsset(),
        DynamicKind.HUDMeterFont => new HUDMeterFontDynamicAsset(),
        DynamicKind.HUDMeterUnit => new HUDMeterUnitDynamicAsset(),
        DynamicKind.HUDModel => new HUDModelDynamicAsset(),
        DynamicKind.HUDText => new HUDTextDynamicAsset(),
        DynamicKind.BoulderGenerator => new BoulderGeneratorDynamicAsset(),
        DynamicKind.BulletMark => new BulletMarkDynamicAsset(),
        DynamicKind.BulletTime => new BulletTimeDynamicAsset(),
        DynamicKind.BungeeDrop => new BungeeDropDynamicAsset(),
        DynamicKind.BungeeHook => new BungeeHookDynamicAsset(),
        DynamicKind.Grapple => new GrappleDynamicAsset(),
        DynamicKind.Hangable => new HangableDynamicAsset(),
        DynamicKind.JSPExtraData => new JSPExtraDataDynamicAsset(),
        DynamicKind.LaserBeam => new LaserBeamDynamicAsset(),
        DynamicKind.RubbleGenerator => new RubbleGeneratorDynamicAsset(),
        DynamicKind.Taxi => new TaxiDynamicAsset(),
        DynamicKind.TextBox => new TextBoxDynamicAsset(),
        DynamicKind.TrainJunction => new TrainJunctionDynamicAsset(),
        DynamicKind.Turret => new TurretDynamicAsset(),
        DynamicKind.VentType => new VentTypeDynamicAsset(),
        DynamicKind.CameraBinaryPOI => new CameraBinaryPOIDynamicAsset(),
        DynamicKind.CameraParamAsset => new CameraParamAssetDynamicAsset(),
        DynamicKind.CameraTransitionTime => new CameraTransitionTimeDynamicAsset(),
        DynamicKind.CameraTweak => new CameraTweakDynamicAsset(),
        DynamicKind.DashCameraSpline => new DashCameraSplineDynamicAsset(),
        DynamicKind.RbandCameraAsset => new RbandCameraAssetDynamicAsset(),
        DynamicKind.CarryingCarryablePropertyGenericUseProperty => new CarryingCarryablePropertyGenericUsePropertyDynamicAsset(),
        DynamicKind.CarryingCarryablePropertyUsePropertyAttract => new CarryingCarryablePropertyUsePropertyAttractDynamicAsset(),
        DynamicKind.CarryingCarryablePropertyUsePropertyRepel => new CarryingCarryablePropertyUsePropertyRepelDynamicAsset(),
        DynamicKind.CarryingCarryablePropertyUsePropertySwipe => new CarryingCarryablePropertyUsePropertySwipeDynamicAsset(),
        DynamicKind.ContextObjectPoleSwing => new ContextObjectPoleSwingDynamicAsset(),
        DynamicKind.ContextObjectTightrope => new ContextObjectTightropeDynamicAsset(),
        DynamicKind.InteractionLaunch => new InteractionLaunchDynamicAsset(),
        DynamicKind.InteractionLift => new InteractionLiftDynamicAsset(),
        DynamicKind.InteractionTurn => new InteractionTurnDynamicAsset(),
        DynamicKind.NPCGroup => new NPCGroupDynamicAsset(),
        DynamicKind.NPCNPCCustomAV => new NPCNPCCustomAVDynamicAsset(),
        DynamicKind.NPCSettings => new NPCSettingsDynamicAsset(),
        DynamicKind.EffectGrass => new EffectGrassDynamicAsset(),
        DynamicKind.EffectLensFlareElement => new EffectLensFlareElementDynamicAsset(),
        DynamicKind.EffectLensFlareSource => new EffectLensFlareSourceDynamicAsset(),
        DynamicKind.EffectLightEffectFlicker => new EffectLightEffectFlickerDynamicAsset(),
        DynamicKind.EffectLightEffectStrobe => new EffectLightEffectStrobeDynamicAsset(),
        DynamicKind.EffectRumble => new EffectRumbleDynamicAsset(),
        DynamicKind.EffectScreenFade => new EffectScreenFadeDynamicAsset(),
        DynamicKind.EffectSplash => new EffectSplashDynamicAsset(),
        DynamicKind.EffectSpotlight => new EffectSpotlightDynamicAsset(),
        DynamicKind.EffectUberLaser => new EffectUberLaserDynamicAsset(),
        DynamicKind.EffectWaterBody => new EffectWaterBodyDynamicAsset(),
        DynamicKind.AnalogDeflection => new AnalogDeflectionDynamicAsset(),
        DynamicKind.AnalogDirection => new AnalogDirectionDynamicAsset(),
        DynamicKind.AudioConversation => new AudioConversationDynamicAsset(),
        DynamicKind.Checkpoint => new CheckpointDynamicAsset(),
        DynamicKind.LogicFunctionGenerator => new LogicFunctionGeneratorDynamicAsset(),
        DynamicKind.LogicMission => new LogicMissionDynamicAsset(),
        DynamicKind.LogicReference => new LogicReferenceDynamicAsset(),
        DynamicKind.LogicTask => new LogicTaskDynamicAsset(),
        DynamicKind.PourWidget => new PourWidgetDynamicAsset(),
        DynamicKind.Twiddler => new TwiddlerDynamicAsset(),
        _ => null
    };
}
