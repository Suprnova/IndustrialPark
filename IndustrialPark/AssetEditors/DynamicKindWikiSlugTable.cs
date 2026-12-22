using EvilHop.Assets;
using System.Collections.Generic;

namespace IndustrialPark.ArchiveEditors;

/// <summary>
/// Maps canonical <see cref="DynamicKind"/> values to their exact Heavy Iron Modding Wiki
/// dynamic type slugs (matching Heavy Iron's BKDR-hashed dynamic type strings and EvilHop 0.10.0
/// documentation, preserving literal colons, underscores, and spaces).
/// </summary>
public static class DynamicKindWikiSlugTable
{
    private static readonly Dictionary<DynamicKind, string> KindToWikiSlug = new()
    {
        // Audio, logic, mission, and control
        [DynamicKind.AnalogDeflection] = "Analog Deflection",
        [DynamicKind.AnalogDirection] = "Analog Direction",
        [DynamicKind.AudioConversation] = "audio:conversation",
        [DynamicKind.Checkpoint] = "Checkpoint",
        [DynamicKind.LogicFunctionGenerator] = "logic:Function Generator",
        [DynamicKind.LogicMission] = "logic:Mission",
        [DynamicKind.LogicReference] = "logic:reference",
        [DynamicKind.LogicTask] = "logic:Task",
        [DynamicKind.PourWidget] = "Pour Widget",
        [DynamicKind.Twiddler] = "Twiddler",

        // Camera
        [DynamicKind.CameraBinaryPOI] = "camera:binary_poi",
        [DynamicKind.CameraPreset] = "camera:preset",
        [DynamicKind.CameraTransitionTime] = "camera:transition_time",
        [EvilHopExtensions.DynamicKindCameraTransitionPath] = "camera:transition_path",

        // Carryable
        [DynamicKind.CarryingCarryableObject] = "Carrying:Carryable Object",
        [DynamicKind.CarryingCarryablePropertyGenericUseProperty] = "Carrying:Carryable Property:Generic Use Property",
        [DynamicKind.CarryingCarryablePropertyUsePropertyAttract] = "Carrying:Carryable Property:Use Property Attract",
        [DynamicKind.CarryingCarryablePropertyUsePropertyRepel] = "Carrying:Carryable Property:Use Property Repel",
        [DynamicKind.CarryingCarryablePropertyUsePropertySwipe] = "Carrying:Carryable Property:Use Property Swipe",

        // Context objects
        [DynamicKind.ContextObjectPoleSwing] = "Context Object:Pole Swing",
        [DynamicKind.ContextObjectSpringboard] = "Context Object:Springboard",
        [DynamicKind.ContextObjectTightrope] = "Context Object:Tightrope",

        // Effects
        [DynamicKind.EffectFlamethrower] = "effect:Flamethrower",
        [DynamicKind.EffectGrass] = "effect:grass",
        [DynamicKind.EffectLensFlareElement] = "effect:Lens Flare Element",
        [DynamicKind.EffectLensFlareSource] = "effect:Lens Flare Source",
        [DynamicKind.EffectLight] = "effect:light",
        [DynamicKind.EffectLightEffectFlicker] = "effect:Light Effect Flicker",
        [DynamicKind.EffectLightEffectStrobe] = "effect:Light Effect Strobe",
        [DynamicKind.EffectLightning] = "effect:Lightning",
        [DynamicKind.EffectParticleGenerator] = "effect:particle_generator",
        [DynamicKind.EffectRumble] = "effect:Rumble",
        [DynamicKind.EffectRumbleBoxEmitter] = "effect:Rumble Box Emitter",
        [DynamicKind.EffectRumbleSphericalEmitter] = "effect:Rumble Spherical Emitter",
        [DynamicKind.EffectScreenFade] = "effect:ScreenFade",
        [DynamicKind.EffectScreenWarp] = "effect:Screen Warp",
        [DynamicKind.EffectSmokeEmitter] = "effect:smoke_emitter",
        [DynamicKind.EffectSparkEmitter] = "effect:spark_emitter",
        [DynamicKind.EffectSplash] = "effect:Splash",
        [DynamicKind.EffectSpotlight] = "effect:spotlight",
        [DynamicKind.EffectUberLaser] = "effect:uber_laser",
        [DynamicKind.EffectWaterBody] = "effect:water_body",
        [EvilHopExtensions.DynamicKindWaterHose] = "effect:WaterHose",

        // Enemies (IN2, NPC, RATS, SB)
        [DynamicKind.EnemyIN2Bomber] = "Enemy:IN2:Bomber",
        [DynamicKind.EnemyIN2BossUnderminerDrill] = "Enemy:IN2:BossUnderminerDrill",
        [DynamicKind.EnemyIN2BossUnderminerUM] = "Enemy:IN2:BossUnderminerUM",
        [DynamicKind.EnemyIN2Chicken] = "Enemy:IN2:Chicken",
        [DynamicKind.EnemyIN2Driller] = "Enemy:IN2:Driller",
        [DynamicKind.EnemyIN2Enforcer] = "Enemy:IN2:Enforcer",
        [DynamicKind.EnemyIN2Humanoid] = "Enemy:IN2:Humanoid",
        [DynamicKind.EnemyIN2RobotTank] = "Enemy:IN2:RobotTank",
        [DynamicKind.EnemyIN2Scientist] = "Enemy:IN2:Scientist",
        [DynamicKind.EnemyIN2Shooter] = "Enemy:IN2:Shooter",
        [DynamicKind.EnemyNPCGate] = "Enemy:NPC Gate",
        [DynamicKind.EnemyNPCWalls] = "Enemy:NPC Walls",
        [DynamicKind.EnemyRATSLeftArm] = "Enemy:RATS:LeftArm",
        [DynamicKind.EnemyRATSRightArm] = "Enemy:RATS:RightArm",
        [DynamicKind.EnemyRATSSwarmBug] = "Enemy:RATS:Swarm:Bug",
        [DynamicKind.EnemyRATSSwarmOwl] = "Enemy:RATS:Swarm:Owl",
        [DynamicKind.EnemyRATSThief] = "Enemy:RATS:Thief",
        [DynamicKind.EnemyRATSWaiter] = "Enemy:RATS:Waiter",
        [EvilHopExtensions.DynamicKindEnemySB] = "Enemy:SB",
        [DynamicKind.EnemySBBucketOTron] = "Enemy:SB:BucketOTron",
        [DynamicKind.EnemySBCastNCrew] = "Enemy:SB:CastNCrew",
        [DynamicKind.EnemySBCritter] = "Enemy:SB:Critter",
        [DynamicKind.EnemySBDennis] = "Enemy:SB:Dennis",
        [DynamicKind.EnemySBFrogFish] = "Enemy:SB:FrogFish",
        [DynamicKind.EnemySBMindy] = "Enemy:SB:Mindy",
        [DynamicKind.EnemySBNeptune] = "Enemy:SB:Neptune",
        [DynamicKind.EnemySBStandard] = "Enemy:SB:Standard",
        [DynamicKind.EnemySBSupplyCrate] = "Enemy:SB:SupplyCrate",
        [DynamicKind.EnemySBTurret] = "Enemy:SB:Turret",

        // Game objects
        [DynamicKind.BoulderGenerator] = "game_object:BoulderGenerator",
        [DynamicKind.BulletMark] = "game_object:bullet_mark",
        [DynamicKind.BulletTime] = "game_object:bullet_time",
        [DynamicKind.BungeeDrop] = "game_object:bungee_drop",
        [DynamicKind.BungeeHook] = "game_object:bungee_hook",
        [DynamicKind.BusStop] = "game_object:BusStop",
        [DynamicKind.CameraParamAsset] = "game_object:camera_param_asset",
        [DynamicKind.CameraTweak] = "game_object:Camera_Tweak",
        [DynamicKind.DashCameraSpline] = "game_object:dash_camera_spline",
        [DynamicKind.FlameEmitter] = "game_object:flame_emitter",
        [DynamicKind.Flythrough] = "game_object:Flythrough",
        [DynamicKind.FreezableObject] = "game_object:FreezableObject",
        [DynamicKind.Grapple] = "game_object:Grapple",
        [DynamicKind.Hangable] = "game_object:Hangable",
        [DynamicKind.INPickup] = "game_object:IN_Pickup",
        [DynamicKind.LaserBeam] = "game_object:laser_beam",
        [DynamicKind.NPCSettings] = "game_object:NPCSettings",
        [DynamicKind.RaceTimer] = "game_object:RaceTimer",
        [DynamicKind.RbandCameraAsset] = "game_object:rband_camera_asset",
        [DynamicKind.Ring] = "game_object:Ring",
        [DynamicKind.RingControl] = "game_object:RingControl",
        [DynamicKind.RubbleGenerator] = "game_object:RubbleGenerator",
        [DynamicKind.TalkBox] = "game_object:talk_box",
        [DynamicKind.TaskBox] = "game_object:task_box",
        [DynamicKind.Taxi] = "game_object:Taxi",
        [DynamicKind.Teleport] = "game_object:Teleport",
        [DynamicKind.TextBox] = "game_object:text_box",
        [DynamicKind.TrainCar] = "game_object:train_car",
        [DynamicKind.TrainJunction] = "game_object:train_junction",
        [DynamicKind.Turret] = "game_object:Turret",
        [DynamicKind.Vent] = "game_object:Vent",
        [DynamicKind.VentType] = "game_object:VentType",

        // HUD
        [DynamicKind.HUDImage] = "hud:image",
        [DynamicKind.HUDMeterFont] = "hud:meter:font",
        [DynamicKind.HUDMeterUnit] = "hud:meter:unit",
        [DynamicKind.HUDModel] = "hud:model",
        [DynamicKind.HUDText] = "hud:text",
        [DynamicKind.HUDCompassObject] = "HUD_Compass_Object",
        [DynamicKind.HUDCompassSystem] = "HUD_Compass_System",

        // Miscellaneous / Interaction / NPC / Pointer / UI
        [DynamicKind.IncrediblesIcon] = "Incredibles:Icon",
        [DynamicKind.InteractionLaunch] = "interaction:Launch",
        [DynamicKind.InteractionLift] = "interaction:Lift",
        [DynamicKind.InteractionSwitchLever] = "interaction:SwitchLever",
        [DynamicKind.InteractionTurn] = "interaction:Turn",
        [DynamicKind.InterestPointer] = "Interest_Pointer",
        [DynamicKind.JSPExtraData] = "JSP Extra Data",
        [DynamicKind.NPCCoverPoint] = "npc:CoverPoint",
        [DynamicKind.NPCGroup] = "npc:group",
        [DynamicKind.NPCNPCCustomAV] = "npc:NPC_Custom_AV",
        [DynamicKind.Pointer] = "pointer",
        [DynamicKind.UIBox] = "ui:box",
        [DynamicKind.UIController] = "ui:controller",
        [DynamicKind.UIImage] = "ui:image",
        [DynamicKind.UIModel] = "ui:model",
        [DynamicKind.UIText] = "ui:text",
        [DynamicKind.UITextUserString] = "ui:text:user string",
    };

    /// <summary>
    /// Attempts to resolve a <see cref="DynamicKind"/> to its Heavy Iron Modding Wiki slug.
    /// </summary>
    public static bool TryGetWikiSlug(DynamicKind dynamicKind, out string slug) =>
        KindToWikiSlug.TryGetValue(dynamicKind, out slug);

    /// <summary>
    /// Resolves a <see cref="DynamicKind"/> to its Heavy Iron Modding Wiki slug, falling back
    /// to <see cref="DynamicKind.ToString()"/> for unmapped or custom dynamic kinds.
    /// </summary>
    public static string GetWikiSlugOrFallback(DynamicKind dynamicKind) =>
        KindToWikiSlug.TryGetValue(dynamicKind, out var slug) ? slug : dynamicKind.ToString();
}
