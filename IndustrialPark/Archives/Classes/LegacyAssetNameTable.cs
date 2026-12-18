using System;
using System.Collections.Generic;
using EvilHop.Assets;
using EvilHop.Common;

namespace IndustrialPark.Archives;

/// <summary>
/// Maps between Industrial Park's legacy asset type names (used in saved ProjectJson.dontRender,
/// IPSettings.toolbarAssetTypes, and Resources/Icons/Assets Config.ini + PNG filenames)
/// and the canonical EvilHop.Common.AssetType / EvilHop.Assets.DynamicKind editor key (AssetKind).
/// Includes the 17 renamed types, the NPC/Villain swap, JSPInfo, Track/UIFN, and all DYNA subtypes.
/// </summary>
public static class LegacyAssetNameTable
{
    private static readonly Dictionary<AssetKind, string> KindToLegacyName = new()
    {
        // 17 renamed non-DYNA asset types + NPC/Villain swap + JSPInfo + Track/UIFN
        [AssetKind.JspInfo] = "JSPInfo",
        [new AssetKind(AssetType.CutsceneTable)] = "CutsceneTableOfContents",
        [new AssetKind(AssetType.DestructibleAsset)] = "Destructible",
        [new AssetKind(AssetType.Fly)] = "Flythrough",
        [new AssetKind(AssetType.LODTable)] = "LevelOfDetailTable",
        [new AssetKind(AssetType.NPC)] = "Villain",
        [new AssetKind(AssetType.ParticleEmitterProperty)] = "ParticleProperties",
        [new AssetKind(AssetType.SoundEffect)] = "SDFX",
        [new AssetKind(AssetType.SoundFX)] = "SFX",
        [new AssetKind(AssetType.SimpleShadowTable)] = "ShadowTable",
        [new AssetKind(AssetType.StreamingSound)] = "SoundStream",
        [new AssetKind(AssetType.StreamingTexture)] = "TextureStream",
        [new AssetKind(AssetType.UI)] = "UserInterface",
        [new AssetKind(AssetType.UIFont)] = "UserInterfaceFont",
        [new AssetKind(AssetType.UIMotion)] = "UserInterfaceMotion",
        [new AssetKind(AssetType.Villain)] = "NPC",
        [new AssetKind(AssetType.VillainProperties)] = "NPCProperties",
        [new AssetKind(AssetType.Wireframe)] = "WireframeModel",
        [new AssetKind(EvilHopExtensions.AssetTypeTrack)] = "Track",
        [new AssetKind(EvilHopExtensions.AssetTypeUIFN)] = "UIFN",

        // DYNA subtypes (all 131 legacy Industrial Park names)
        [AssetKind.FromDynamic(DynamicKind.AnalogDeflection)] = "AnalogDeflection",
        [AssetKind.FromDynamic(DynamicKind.AnalogDirection)] = "AnalogDirection",
        [AssetKind.FromDynamic(DynamicKind.CarryingCarryableObject)] = "CarryableObject",
        [AssetKind.FromDynamic(DynamicKind.CarryingCarryablePropertyGenericUseProperty)] = "CarryablePropertyGeneric",
        [AssetKind.FromDynamic(DynamicKind.CarryingCarryablePropertyUsePropertyAttract)] = "CarryablePropertyAttract",
        [AssetKind.FromDynamic(DynamicKind.CarryingCarryablePropertyUsePropertyRepel)] = "CarryablePropertyRepel",
        [AssetKind.FromDynamic(DynamicKind.CarryingCarryablePropertyUsePropertySwipe)] = "CarryablePropertySwipe",
        [AssetKind.FromDynamic(DynamicKind.Checkpoint)] = "Checkpoint",
        [AssetKind.FromDynamic(DynamicKind.ContextObjectPoleSwing)] = "PoleSwing",
        [AssetKind.FromDynamic(DynamicKind.ContextObjectSpringboard)] = "Springboard",
        [AssetKind.FromDynamic(DynamicKind.ContextObjectTightrope)] = "Tightrope",
        [AssetKind.FromDynamic(DynamicKind.EffectParticleGenerator)] = "ParticleGenerator",
        [AssetKind.FromDynamic(DynamicKind.EnemyIN2Bomber)] = "Bomber",
        [AssetKind.FromDynamic(DynamicKind.EnemyIN2BossUnderminerDrill)] = "BossUnderminerDrill",
        [AssetKind.FromDynamic(DynamicKind.EnemyIN2BossUnderminerUM)] = "BossUnderminerUM",
        [AssetKind.FromDynamic(DynamicKind.EnemyIN2Chicken)] = "Chicken",
        [AssetKind.FromDynamic(DynamicKind.EnemyIN2Driller)] = "Driller",
        [AssetKind.FromDynamic(DynamicKind.EnemyIN2Enforcer)] = "Enforcer",
        [AssetKind.FromDynamic(DynamicKind.EnemyIN2Humanoid)] = "Humanoid",
        [AssetKind.FromDynamic(DynamicKind.Unknown3)] = "Rat",
        [AssetKind.FromDynamic(DynamicKind.EnemyIN2RobotTank)] = "RobotTank",
        [AssetKind.FromDynamic(DynamicKind.EnemyIN2Scientist)] = "Scientist",
        [AssetKind.FromDynamic(DynamicKind.EnemyIN2Shooter)] = "Shooter",
        [AssetKind.FromDynamic(DynamicKind.EnemyNPCGate)] = "NPCGate",
        [AssetKind.FromDynamic(DynamicKind.EnemyNPCWalls)] = "NPCWalls",
        [AssetKind.FromDynamic(DynamicKind.EnemyRATSLeftArm)] = "EnemyLeftArm",
        [AssetKind.FromDynamic(DynamicKind.EnemyRATSRightArm)] = "EnemyRightArm",
        [AssetKind.FromDynamic(DynamicKind.EnemyRATSSwarmBug)] = "EnemySwarmBug",
        [AssetKind.FromDynamic(DynamicKind.EnemyRATSSwarmOwl)] = "EnemySwarmOwl",
        [AssetKind.FromDynamic(DynamicKind.EnemyRATSThief)] = "EnemyThief",
        [AssetKind.FromDynamic(DynamicKind.EnemyRATSWaiter)] = "EnemyWaiter",
        [AssetKind.FromDynamic(EvilHopExtensions.DynamicKindEnemySB)] = "EnemySB",
        [AssetKind.FromDynamic(DynamicKind.EnemySBBucketOTron)] = "Spawner",
        [AssetKind.FromDynamic(DynamicKind.EnemySBCastNCrew)] = "CastNCrew",
        [AssetKind.FromDynamic(DynamicKind.EnemySBCritter)] = "Critter",
        [AssetKind.FromDynamic(DynamicKind.EnemySBDennis)] = "Dennis",
        [AssetKind.FromDynamic(DynamicKind.EnemySBFrogFish)] = "FrogFish",
        [AssetKind.FromDynamic(DynamicKind.EnemySBMindy)] = "Mindy",
        [AssetKind.FromDynamic(DynamicKind.EnemySBNeptune)] = "Neptune",
        [AssetKind.FromDynamic(DynamicKind.EnemySBStandard)] = "Enemy",
        [AssetKind.FromDynamic(DynamicKind.EnemySBSupplyCrate)] = "Crate",
        [AssetKind.FromDynamic(DynamicKind.EnemySBTurret)] = "Turret",
        [AssetKind.FromDynamic(DynamicKind.HUDCompassObject)] = "HUDCompassObject",
        [AssetKind.FromDynamic(DynamicKind.HUDCompassSystem)] = "HUDCompassSystem",
        [AssetKind.FromDynamic(DynamicKind.IncrediblesIcon)] = "IncrediblesIcon",
        [AssetKind.FromDynamic(DynamicKind.InterestPointer)] = "InterestPointer",
        [AssetKind.FromDynamic(DynamicKind.JSPExtraData)] = "JSPExtraData",
        [AssetKind.FromDynamic(DynamicKind.PourWidget)] = "PourWidget",
        [AssetKind.FromDynamic(DynamicKind.Unknown1)] = "SceneProperties",
        [AssetKind.FromDynamic(DynamicKind.Twiddler)] = "Twiddler",
        [AssetKind.FromDynamic(DynamicKind.Unknown2)] = "Unknown_EBC04E7B",
        [AssetKind.FromDynamic(DynamicKind.AudioConversation)] = "AudioConversation",
        [AssetKind.FromDynamic(DynamicKind.CameraBinaryPOI)] = "CameraBinaryPoi",
        [AssetKind.FromDynamic(DynamicKind.CameraPreset)] = "CameraPreset",
        [AssetKind.FromDynamic(EvilHopExtensions.DynamicKindCameraTransitionPath)] = "CameraTransitionPath",
        [AssetKind.FromDynamic(DynamicKind.CameraTransitionTime)] = "CameraTransitionTime",
        [AssetKind.FromDynamic(DynamicKind.Unknown5)] = "BossBrain",
        [AssetKind.FromDynamic(DynamicKind.EffectFlamethrower)] = "Flamethrower",
        [AssetKind.FromDynamic(DynamicKind.EffectLensFlareElement)] = "LensFlareElement",
        [AssetKind.FromDynamic(DynamicKind.EffectLensFlareSource)] = "LensFlareSource",
        [AssetKind.FromDynamic(DynamicKind.EffectLightEffectFlicker)] = "LightEffectFlicker",
        [AssetKind.FromDynamic(DynamicKind.EffectLightEffectStrobe)] = "LightEffectStrobe",
        [AssetKind.FromDynamic(DynamicKind.EffectLightning)] = "Lightning",
        [AssetKind.FromDynamic(DynamicKind.EffectRumble)] = "Rumble",
        [AssetKind.FromDynamic(DynamicKind.EffectRumbleBoxEmitter)] = "RumbleBoxEmitter",
        [AssetKind.FromDynamic(DynamicKind.EffectRumbleSphericalEmitter)] = "RumbleSphericalEmitter",
        [AssetKind.FromDynamic(DynamicKind.EffectScreenFade)] = "ScreenFade",
        [AssetKind.FromDynamic(DynamicKind.EffectScreenWarp)] = "ScreenWarp",
        [AssetKind.FromDynamic(DynamicKind.EffectSplash)] = "Splash",
        [AssetKind.FromDynamic(EvilHopExtensions.DynamicKindWaterHose)] = "WaterHose",
        [AssetKind.FromDynamic(DynamicKind.EffectGrass)] = "Grass",
        [AssetKind.FromDynamic(DynamicKind.EffectLight)] = "LightEffect",
        [AssetKind.FromDynamic(DynamicKind.EffectSmokeEmitter)] = "SmokeEmitter",
        [AssetKind.FromDynamic(DynamicKind.EffectSparkEmitter)] = "SparkEmitter",
        [AssetKind.FromDynamic(DynamicKind.EffectSpotlight)] = "Spotlight",
        [AssetKind.FromDynamic(DynamicKind.EffectUberLaser)] = "UberLaser",
        [AssetKind.FromDynamic(DynamicKind.EffectWaterBody)] = "WaterBody",
        [AssetKind.FromDynamic(DynamicKind.BoulderGenerator)] = "BoulderGenerator",
        [AssetKind.FromDynamic(DynamicKind.BusStop)] = "BusStop",
        [AssetKind.FromDynamic(DynamicKind.CameraTweak)] = "CameraTweak",
        [AssetKind.FromDynamic(DynamicKind.Flythrough)] = "FlythroughObject",
        [AssetKind.FromDynamic(DynamicKind.FreezableObject)] = "FreezableObject",
        [AssetKind.FromDynamic(DynamicKind.Grapple)] = "Grapple",
        [AssetKind.FromDynamic(DynamicKind.Hangable)] = "HangableObject",
        [AssetKind.FromDynamic(DynamicKind.INPickup)] = "IncrediblesPickup",
        [AssetKind.FromDynamic(DynamicKind.NPCSettings)] = "NPCSettingsObject",
        [AssetKind.FromDynamic(DynamicKind.RaceTimer)] = "RaceTimer",
        [AssetKind.FromDynamic(DynamicKind.Ring)] = "Ring",
        [AssetKind.FromDynamic(DynamicKind.RingControl)] = "RingControl",
        [AssetKind.FromDynamic(DynamicKind.RubbleGenerator)] = "RubbleGenerator",
        [AssetKind.FromDynamic(DynamicKind.Taxi)] = "Taxi",
        [AssetKind.FromDynamic(DynamicKind.Teleport)] = "TeleportBox",
        [AssetKind.FromDynamic(DynamicKind.Turret)] = "TurretObject",
        [AssetKind.FromDynamic(DynamicKind.Vent)] = "Vent",
        [AssetKind.FromDynamic(DynamicKind.VentType)] = "VentType",
        [AssetKind.FromDynamic(DynamicKind.BulletMark)] = "BulletMark",
        [AssetKind.FromDynamic(DynamicKind.BulletTime)] = "BulletTime",
        [AssetKind.FromDynamic(DynamicKind.BungeeDrop)] = "BungeeDrop",
        [AssetKind.FromDynamic(DynamicKind.BungeeHook)] = "BungeeHook",
        [AssetKind.FromDynamic(DynamicKind.CameraParamAsset)] = "CameraParamAsset",
        [AssetKind.FromDynamic(DynamicKind.DashCameraSpline)] = "DashCameraSpline",
        [AssetKind.FromDynamic(DynamicKind.FlameEmitter)] = "FlameEmitter",
        [AssetKind.FromDynamic(DynamicKind.LaserBeam)] = "LaserBeam",
        [AssetKind.FromDynamic(DynamicKind.RbandCameraAsset)] = "RbandCameraAsset",
        [AssetKind.FromDynamic(DynamicKind.TalkBox)] = "TalkBox",
        [AssetKind.FromDynamic(DynamicKind.TaskBox)] = "TaskBox",
        [AssetKind.FromDynamic(DynamicKind.TextBox)] = "TextBox",
        [AssetKind.FromDynamic(DynamicKind.TrainCar)] = "TrainCar",
        [AssetKind.FromDynamic(DynamicKind.TrainJunction)] = "TrainJunction",
        [AssetKind.FromDynamic(DynamicKind.HUDImage)] = "HUDImage",
        [AssetKind.FromDynamic(DynamicKind.HUDMeterFont)] = "HUDMeterFont",
        [AssetKind.FromDynamic(DynamicKind.HUDMeterUnit)] = "HUDMeterUnit",
        [AssetKind.FromDynamic(DynamicKind.HUDModel)] = "HUDModel",
        [AssetKind.FromDynamic(DynamicKind.HUDText)] = "HUDText",
        [AssetKind.FromDynamic(DynamicKind.Unknown4)] = "InteractionIceBridge",
        [AssetKind.FromDynamic(DynamicKind.InteractionLaunch)] = "InteractionLaunch",
        [AssetKind.FromDynamic(DynamicKind.InteractionLift)] = "InteractionLift",
        [AssetKind.FromDynamic(DynamicKind.InteractionSwitchLever)] = "InteractionSwitchLever",
        [AssetKind.FromDynamic(DynamicKind.InteractionTurn)] = "InteractionTurn",
        [AssetKind.FromDynamic(DynamicKind.LogicFunctionGenerator)] = "LogicFunctionGenerator",
        [AssetKind.FromDynamic(DynamicKind.LogicMission)] = "LogicMission",
        [AssetKind.FromDynamic(DynamicKind.LogicTask)] = "LogicTask",
        [AssetKind.FromDynamic(DynamicKind.LogicReference)] = "LogicReference",
        [AssetKind.FromDynamic(DynamicKind.NPCCoverPoint)] = "NPCCoverPoint",
        [AssetKind.FromDynamic(DynamicKind.NPCNPCCustomAV)] = "NPCCustomAV",
        [AssetKind.FromDynamic(DynamicKind.NPCGroup)] = "NPCGroup",
        [AssetKind.FromDynamic(DynamicKind.Pointer)] = "Pointer",
        [AssetKind.FromDynamic(DynamicKind.UIBox)] = "UserInterfaceBox",
        [AssetKind.FromDynamic(DynamicKind.UIController)] = "UserInterfaceController",
        [AssetKind.FromDynamic(DynamicKind.UIImage)] = "UserInterfaceImage",
        [AssetKind.FromDynamic(DynamicKind.UIModel)] = "UserInterfaceModel",
        [AssetKind.FromDynamic(DynamicKind.UIText)] = "UserInterfaceText",
        [AssetKind.FromDynamic(DynamicKind.UITextUserString)] = "UserInterfaceTextUserString",
    };

    private static readonly Dictionary<string, AssetKind> LegacyNameToKind = BuildLegacyNameToKind();
    private static readonly Dictionary<string, AssetKind> CanonicalNameToKind = BuildCanonicalNameToKind();

    // Frozen historical ordinal table matching HipHopFile.AssetType (0..231) so legacy saved
    // clipboards/templates that serialized integer enum values still deserialize without HipHopFile.
    private static readonly string[] LegacyAssetTypeOrdinalNames =
    [
        "Null",
        "AnimationList",
        "Animation",
        "AnimationTable",
        "AttackTable",
        "BinkVideo",
        "Boulder",
        "BSP",
        "Button",
        "Camera",
        "CameraCurve",
        "Counter",
        "CollisionTable",
        "Conditional",
        "Credits",
        "Cutscene",
        "CutsceneManager",
        "CutsceneStreamingSound",
        "CutsceneTableOfContents",
        "Destructible",
        "Dispatcher",
        "DiscoFloor",
        "DestructibleObject",
        "DashTrack",
        "Duplicator",
        "ElectricArcGenerator",
        "Environment",
        "Flythrough",
        "Fog",
        "GrassMesh",
        "Group",
        "Gust",
        "Hangable",
        "JawDataTable",
        "JSP",
        "JSPInfo",
        "Light",
        "LightKit",
        "LobMaster",
        "LevelOfDetailTable",
        "SurfaceMapper",
        "ModelInfo",
        "Model",
        "MorphTarget",
        "Marker",
        "MovePoint",
        "NavigationMesh",
        "Villain",
        "NPCSettings",
        "OneLiner",
        "ParticleEmitter",
        "ParticleProperties",
        "ParticleSystem",
        "Pendulum",
        "ProgressScript",
        "PickupTable",
        "PipeInfoTable",
        "Pickup",
        "Platform",
        "Player",
        "Portal",
        "Projectile",
        "ReactiveAnimation",
        "RawImage",
        "Texture",
        "Script",
        "SDFX",
        "SFX",
        "SoundGroup",
        "ShadowTable",
        "Shrapnel",
        "SimpleObject",
        "SlideProperty",
        "Sound",
        "SoundInfo",
        "SoundStream",
        "Spline",
        "SplinePath",
        "SceneSettings",
        "Subtitles",
        "Surface",
        "TextureStream",
        "Text",
        "Timer",
        "PickupTypes",
        "Track",
        "Trigger",
        "ThrowableTable",
        "UserInterface",
        "UIFN",
        "UserInterfaceFont",
        "UserInterfaceMotion",
        "NPC",
        "NPCProperties",
        "Volume",
        "WireframeModel",
        "ZipLine",
        "AnalogDeflection",
        "AnalogDirection",
        "AudioConversation",
        "Bomber",
        "BossBrain",
        "BossUnderminerDrill",
        "BossUnderminerUM",
        "BoulderGenerator",
        "BulletMark",
        "BulletTime",
        "BungeeDrop",
        "BungeeHook",
        "BusStop",
        "CameraBinaryPoi",
        "CameraParamAsset",
        "CameraPreset",
        "CameraTransitionPath",
        "CameraTransitionTime",
        "CameraTweak",
        "CarryableObject",
        "CarryablePropertyGeneric",
        "CarryablePropertyAttract",
        "CarryablePropertyRepel",
        "CarryablePropertySwipe",
        "CastNCrew",
        "Checkpoint",
        "Chicken",
        "Crate",
        "Critter",
        "DashCameraSpline",
        "Dennis",
        "Driller",
        "Enemy",
        "EnemyLeftArm",
        "EnemyRightArm",
        "EnemySB",
        "EnemySwarmBug",
        "EnemySwarmOwl",
        "EnemyThief",
        "EnemyWaiter",
        "Enforcer",
        "FlameEmitter",
        "Flamethrower",
        "FlythroughObject",
        "FreezableObject",
        "FrogFish",
        "LogicFunctionGenerator",
        "NPCGate",
        "Grapple",
        "Grass",
        "HUDCompassObject",
        "HUDCompassSystem",
        "HangableObject",
        "HUDImage",
        "HUDMeterFont",
        "HUDMeterUnit",
        "HUDModel",
        "HUDText",
        "Humanoid",
        "IncrediblesIcon",
        "IncrediblesPickup",
        "InteractionIceBridge",
        "InteractionLaunch",
        "InteractionLift",
        "InteractionSwitchLever",
        "InteractionTurn",
        "InterestPointer",
        "JSPExtraData",
        "LaserBeam",
        "LensFlareElement",
        "LensFlareSource",
        "LightEffect",
        "LightEffectFlicker",
        "LightEffectStrobe",
        "Lightning",
        "LogicMission",
        "LogicReference",
        "LogicTask",
        "Mindy",
        "NPCCoverPoint",
        "NPCCustomAV",
        "NPCGroup",
        "NPCSettingsObject",
        "Neptune",
        "ParticleGenerator",
        "Pointer",
        "PoleSwing",
        "PourWidget",
        "RaceTimer",
        "Rat",
        "RbandCameraAsset",
        "Ring",
        "RingControl",
        "RobotTank",
        "RubbleGenerator",
        "Rumble",
        "RumbleBoxEmitter",
        "RumbleSphericalEmitter",
        "SceneProperties",
        "Scientist",
        "ScreenFade",
        "ScreenWarp",
        "Shooter",
        "SmokeEmitter",
        "SparkEmitter",
        "Spawner",
        "Splash",
        "Spotlight",
        "Springboard",
        "TalkBox",
        "TaskBox",
        "Taxi",
        "TeleportBox",
        "TextBox",
        "Tightrope",
        "TrainCar",
        "TrainJunction",
        "Turret",
        "TurretObject",
        "Twiddler",
        "UberLaser",
        "UserInterfaceBox",
        "UserInterfaceController",
        "UserInterfaceImage",
        "UserInterfaceModel",
        "UserInterfaceText",
        "UserInterfaceTextUserString",
        "Vent",
        "VentType",
        "NPCWalls",
        "WaterBody",
        "WaterHose",
        "Unknown_EBC04E7B",
        "Custom",
        "CustomDyna",
    ];

    internal static bool TryParseLegacyAssetTypeOrdinal(int raw, out AssetKind kind)
    {
        if ((uint)raw >= (uint)LegacyAssetTypeOrdinalNames.Length)
        {
            kind = default;
            return false;
        }

        string name = LegacyAssetTypeOrdinalNames[raw];
        if (name == "Custom")
        {
            kind = new AssetKind(default);
            return true;
        }

        return TryParse(name, out kind);
    }

    private static Dictionary<string, AssetKind> BuildLegacyNameToKind()
    {
        var map = new Dictionary<string, AssetKind>(StringComparer.Ordinal);
        foreach (var (kind, name) in KindToLegacyName)
            map[name] = kind;

        // Add all non-renamed EvilHop AssetType names so legacy lookups work uniformly.
        foreach (AssetType value in Enum.GetValues<AssetType>())
        {
            if (value == AssetType.Dynamic)
                continue;
            var kind = new AssetKind(value);
            if (!KindToLegacyName.ContainsKey(kind))
                map.TryAdd(value.ToString(), kind);
        }

        map["CustomDyna"] = new AssetKind(AssetType.Dynamic);
        return map;
    }

    private static Dictionary<string, AssetKind> BuildCanonicalNameToKind()
    {
        var map = new Dictionary<string, AssetKind>(StringComparer.Ordinal);
        foreach (AssetType value in Enum.GetValues<AssetType>())
            map[value.ToString()] = new AssetKind(value);

        foreach (DynamicKind value in Enum.GetValues<DynamicKind>())
            map.TryAdd(value.ToString(), AssetKind.FromDynamic(value));

        return map;
    }

    /// <summary>
    /// Returns the legacy Industrial Park name for an editor AssetKind
    /// (e.g., "SFX", "SDFX", "UserInterface", "Villain" for NPC, "NPC" for Villain,
    /// "JSPInfo", "TeleportBox", "CustomDyna", or "Custom" for unknown 4CCs).
    /// </summary>
    public static string GetLegacyName(AssetKind kind)
    {
        if (KindToLegacyName.TryGetValue(kind, out string legacy))
            return legacy;

        if (kind.IsDynamic)
        {
            if (kind.DynamicKind.HasValue && Enum.IsDefined(kind.DynamicKind.Value))
                return kind.DynamicKind.Value.ToString();
            return "CustomDyna";
        }

        if (Enum.IsDefined(kind.AssetType))
            return kind.AssetType.ToString();

        return "Custom";
    }

    /// <summary>
    /// Returns the canonical EvilHop name for an editor AssetKind (used as secondary fallback).
    /// </summary>
    public static string GetCanonicalName(AssetKind kind)
    {
        if (kind.IsJspInfo)
            return "JSPInfo";
        if (kind.IsDynamic && kind.DynamicKind.HasValue)
            return Enum.IsDefined(kind.DynamicKind.Value)
                ? kind.DynamicKind.Value.ToString()
                : $"0x{(uint)kind.DynamicKind.Value:X8}";
        if (kind.AssetType == EvilHopExtensions.AssetTypeTrack)
            return "Track";
        if (kind.AssetType == EvilHopExtensions.AssetTypeUIFN)
            return "UIFN";
        return Enum.IsDefined(kind.AssetType)
            ? kind.AssetType.ToString()
            : kind.AssetType.GetCode().TrimEnd(' ');
    }

    /// <summary>
    /// Returns the canonical EvilHop name for an editor AssetKind only when that name is not
    /// already claimed as the legacy Industrial Park name of a different AssetKind.
    /// </summary>
    public static bool TryGetUnambiguousCanonicalName(AssetKind kind, out string canonicalName)
    {
        string candidate = GetCanonicalName(kind);
        if (LegacyNameToKind.TryGetValue(candidate, out AssetKind owner) && owner != kind)
        {
            canonicalName = null;
            return false;
        }

        canonicalName = candidate;
        return true;
    }

    /// <summary>
    /// Parses a saved setting or Config.ini asset type name into an editor AssetKind.
    /// Legacy Industrial Park names take precedence (preserving the NPC/Villain swap for
    /// existing ProjectJson, IPSettings, and icon pack Config.ini files), with canonical
    /// EvilHop names accepted as fallback.
    /// </summary>
    public static bool TryParse(string name, out AssetKind kind)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            kind = default;
            return false;
        }

        if (LegacyNameToKind.TryGetValue(name, out kind))
            return true;

        if (CanonicalNameToKind.TryGetValue(name, out kind))
            return true;

        kind = default;
        return false;
    }

    /// <summary>
    /// Enumerates all known legacy-named editor AssetKinds (non-DYNA + JSPInfo + all 131 DYNA subtypes).
    /// </summary>
    public static IEnumerable<AssetKind> AllKnownKinds
    {
        get
        {
            var yielded = new HashSet<AssetKind>();
            foreach (AssetType value in Enum.GetValues<AssetType>())
            {
                if (value == AssetType.Dynamic)
                    continue;
                var k = new AssetKind(value);
                if (yielded.Add(k))
                    yield return k;
            }
            if (yielded.Add(AssetKind.JspInfo))
                yield return AssetKind.JspInfo;
            if (yielded.Add(new AssetKind(EvilHopExtensions.AssetTypeTrack)))
                yield return new AssetKind(EvilHopExtensions.AssetTypeTrack);
            if (yielded.Add(new AssetKind(EvilHopExtensions.AssetTypeUIFN)))
                yield return new AssetKind(EvilHopExtensions.AssetTypeUIFN);
            foreach (var kind in KindToLegacyName.Keys)
            {
                if (yielded.Add(kind))
                    yield return kind;
            }
        }
    }
}
