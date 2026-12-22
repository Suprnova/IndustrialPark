using IndustrialPark.Assets;
using System.Collections.Generic;

namespace IndustrialPark.Archives;

public abstract record TemplateMenuEntry;
public sealed record TemplateMenuSeparator : TemplateMenuEntry
{
    public static TemplateMenuSeparator Instance { get; } = new();
}
public sealed record TemplateMenuItem(AssetTemplate Template) : TemplateMenuEntry;
public sealed record TemplateMenuGroup(string Title, IReadOnlyList<TemplateMenuEntry> Items) : TemplateMenuEntry;

public static class AssetFactoryService
{
    private static TemplateMenuItem Item(AssetTemplate template) => new(template);
    private static TemplateMenuSeparator Sep => TemplateMenuSeparator.Instance;
    private static TemplateMenuGroup Group(string title, params TemplateMenuEntry[] items) => new(title, items);

    public static IReadOnlyList<TemplateMenuEntry> GetTemplateMenuTree(bool pasteClipboard)
    {
        var controllers = Group("Logic",
            Item(AssetTemplate.Counter),
            Item(AssetTemplate.Conditional),
            Item(AssetTemplate.Dispatcher),
            Item(AssetTemplate.Fog),
            Item(AssetTemplate.Flythrough),
            Item(AssetTemplate.Group),
            Item(AssetTemplate.Portal),
            Item(AssetTemplate.Progress_Script),
            Item(AssetTemplate.Script),
            Item(AssetTemplate.Sound_Group),
            Item(AssetTemplate.Text),
            Item(AssetTemplate.Timer),
            Sep,
            Item(AssetTemplate.Cam_Tweak),
            Item(AssetTemplate.Disco_Floor));

        var placeable = Group("Placeable",
            Item(AssetTemplate.Box_Trigger),
            Item(AssetTemplate.Sphere_Trigger),
            Item(AssetTemplate.Cylinder_Trigger),
            Sep,
            Item(AssetTemplate.Camera),
            Item(AssetTemplate.Marker),
            Item(AssetTemplate.MovePoint),
            Item(AssetTemplate.MovePoint_Arena),
            Item(AssetTemplate.Light),
            Item(AssetTemplate.Player),
            Item(AssetTemplate.Pointer),
            Item(AssetTemplate.SDFX),
            Item(AssetTemplate.SFX_OnEvent),
            Item(AssetTemplate.SFX_OnRadius),
            Sep,
            Item(AssetTemplate.Boulder),
            Item(AssetTemplate.Button),
            Item(AssetTemplate.Destructible_Object),
            Item(AssetTemplate.Duplicator),
            Item(AssetTemplate.Electric_Arc_Generator),
            Item(AssetTemplate.Hangable),
            Item(AssetTemplate.NPC),
            Item(AssetTemplate.Pendulum),
            Item(AssetTemplate.Platform),
            Item(AssetTemplate.Simple_Object),
            Item(AssetTemplate.Villain),
            Item(AssetTemplate.User_Interface),
            Item(AssetTemplate.User_Interface_Font));

        #region Scooby
        var scoobyPickups = Group("Pickups",
            Item(AssetTemplate.Scooby_Snack),
            Item(AssetTemplate.Snack_Box),
            Item(AssetTemplate.Warp_Gate),
            Item(AssetTemplate.Snack_Gate),
            Item(AssetTemplate.Save_Point),
            Item(AssetTemplate.Clue),
            Item(AssetTemplate.Key),
            Item(AssetTemplate.Gum),
            Item(AssetTemplate.Gum_Pack),
            Item(AssetTemplate.Soap),
            Item(AssetTemplate.Soap_Pack),
            Sep,
            Item(AssetTemplate.Cake),
            Item(AssetTemplate.Hamburger),
            Item(AssetTemplate.Ice_Cream),
            Item(AssetTemplate.Sandwich),
            Item(AssetTemplate.Turkey),
            Sep,
            Item(AssetTemplate.Shovel),
            Item(AssetTemplate.Springs),
            Item(AssetTemplate.Slippers),
            Item(AssetTemplate.Lampshade),
            Item(AssetTemplate.Helmet),
            Item(AssetTemplate.Knight_Helmet),
            Item(AssetTemplate.Boots),
            Item(AssetTemplate.Super_Smash),
            Item(AssetTemplate.Plungers),
            Item(AssetTemplate.Super_Sonic_Smash),
            Item(AssetTemplate.Umbrella),
            Item(AssetTemplate.Gum_Machine),
            Item(AssetTemplate.Soap_Bubble));

        var scoobyEnemies = Group("Enemies",
            Item(AssetTemplate.Caveman),
            Item(AssetTemplate.Creeper),
            Item(AssetTemplate.Funland_Robot),
            Item(AssetTemplate.Gargoyle),
            Item(AssetTemplate.Geronimo),
            Item(AssetTemplate.Ghost),
            Item(AssetTemplate.Ghost_Diver),
            Item(AssetTemplate.Ghost_of_Captain_Moody),
            Item(AssetTemplate.Headless_Specter),
            Item(AssetTemplate.Sea_Creature),
            Item(AssetTemplate.Scarecrow),
            Item(AssetTemplate.Space_Kook),
            Item(AssetTemplate.Tar_Monster),
            Item(AssetTemplate.Witch),
            Item(AssetTemplate.Witch_Doctor),
            Item(AssetTemplate.Wolfman),
            Item(AssetTemplate.Zombie),
            Sep,
            Item(AssetTemplate.Bat),
            Item(AssetTemplate.Crab),
            Item(AssetTemplate.Flying_Fish),
            Item(AssetTemplate.Rat),
            Item(AssetTemplate.Spider),
            Sep,
            Item(AssetTemplate.Groundskeeper),
            Item(AssetTemplate.Holly),
            Sep,
            Item(AssetTemplate.Killer_Plant));

        var stageitemsScooby = Group("Stage Items",
            Item(AssetTemplate.Gust),
            Item(AssetTemplate.Volume_Box),
            Item(AssetTemplate.Volume_Sphere),
            Sep,
            Item(AssetTemplate.Red_Button),
            Item(AssetTemplate.Red_Button_Smash),
            Item(AssetTemplate.Floor_Button),
            Item(AssetTemplate.Floor_Button_Smash),
            Item(AssetTemplate.Crate),
            Item(AssetTemplate.Cauldron),
            Item(AssetTemplate.Flower));

        var scooby = Group("Scooby", scoobyPickups, scoobyEnemies, stageitemsScooby);
        #endregion

        #region BFBB
        var pickupsBFBB = Group("Pickups and Tikis",
            Item(AssetTemplate.Shiny_Red),
            Item(AssetTemplate.Shiny_Yellow),
            Item(AssetTemplate.Shiny_Green),
            Item(AssetTemplate.Shiny_Blue),
            Item(AssetTemplate.Shiny_Purple),
            Item(AssetTemplate.Underwear),
            Item(AssetTemplate.Spongeball),
            Sep,
            Item(AssetTemplate.Wooden_Tiki),
            Item(AssetTemplate.Floating_Tiki),
            Item(AssetTemplate.Thunder_Tiki),
            Item(AssetTemplate.Shhh_Tiki),
            Item(AssetTemplate.Stone_Tiki),
            Sep,
            Item(AssetTemplate.Spatula),
            Item(AssetTemplate.Sock),
            Item(AssetTemplate.Golden_Underwear),
            Item(AssetTemplate.Smelly_Sundae),
            Sep,
            Item(AssetTemplate.Steering_Wheel),
            Item(AssetTemplate.Artwork),
            Item(AssetTemplate.Power_Crystal));

        var enemiesBFBB = Group("Enemies",
            Item(AssetTemplate.Fodder),
            Item(AssetTemplate.Hammer),
            Item(AssetTemplate.TarTar),
            Item(AssetTemplate.ChompBot),
            Item(AssetTemplate.GLove),
            Item(AssetTemplate.Chuck),
            Item(AssetTemplate.Chuck_Trigger),
            Item(AssetTemplate.Monsoon),
            Item(AssetTemplate.Monsoon_Trigger),
            Item(AssetTemplate.Sleepytime),
            Item(AssetTemplate.Sleepytime_Moving),
            Item(AssetTemplate.Arf),
            Item(AssetTemplate.BombBot),
            Item(AssetTemplate.Tubelet),
            Item(AssetTemplate.BzztBot),
            Item(AssetTemplate.Slick),
            Item(AssetTemplate.Slick_Trigger),
            Item(AssetTemplate.Jellyfish_Pink),
            Item(AssetTemplate.Jellyfish_Blue),
            Item(AssetTemplate.Duplicatotron),
            Sep,
            Item(AssetTemplate.NPC_Settings_Object),
            Item(AssetTemplate.Duplicatotron_Settings));

        var stageitemsBFBB = Group("Stage Items",
            Item(AssetTemplate.Button_Red),
            Item(AssetTemplate.Button_Red_WithBase),
            Item(AssetTemplate.Pressure_Plate),
            Item(AssetTemplate.Checkpoint_Set),
            Item(AssetTemplate.Checkpoint_Invisible),
            Item(AssetTemplate.Bus_Stop),
            Item(AssetTemplate.Teleport_Box),
            Item(AssetTemplate.Throw_Fruit),
            Item(AssetTemplate.Freezy_Fruit),
            Item(AssetTemplate.Texas_Hitch),
            Item(AssetTemplate.Texas_Hitch_Platform),
            Item(AssetTemplate.Bungee_Hook),
            Item(AssetTemplate.Bungee_Drop),
            Item(AssetTemplate.Hovering_Platform),
            Item(AssetTemplate.Springboard),
            Item(AssetTemplate.Taxi_Stand),
            Item(AssetTemplate.Button_Red_Base));

        var bfbb = Group("BFBB", pickupsBFBB, enemiesBFBB, stageitemsBFBB);
        #endregion

        #region TSSM
        var pickupsTSSM = Group("Pickups and Crates",
            Item(AssetTemplate.Manliness_Red),
            Item(AssetTemplate.Manliness_Yellow),
            Item(AssetTemplate.Manliness_Green),
            Item(AssetTemplate.Manliness_Blue),
            Item(AssetTemplate.Manliness_Purple),
            Item(AssetTemplate.Krabby_Patty),
            Item(AssetTemplate.Goofy_Goober_Token),
            Item(AssetTemplate.Treasure_Chest),
            Item(AssetTemplate.Nitro),
            Sep,
            Item(AssetTemplate.Wood_Crate),
            Item(AssetTemplate.Hover_Crate),
            Item(AssetTemplate.Explode_Crate),
            Item(AssetTemplate.Shrink_Crate),
            Item(AssetTemplate.Steel_Crate));

        var enemiesTSSM = Group("Enemies",
            Item(AssetTemplate.Fogger_GoofyGoober),
            Item(AssetTemplate.Fogger_Desert),
            Item(AssetTemplate.Fogger_ThugTug),
            Item(AssetTemplate.Fogger_Trench),
            Item(AssetTemplate.Fogger_Junkyard),
            Item(AssetTemplate.Fogger_Planktopolis),
            Item(AssetTemplate.Fogger_v1),
            Item(AssetTemplate.Fogger_v2),
            Item(AssetTemplate.Fogger_v3),
            Sep,
            Item(AssetTemplate.Slammer_GoofyGoober),
            Item(AssetTemplate.Slammer_Desert),
            Item(AssetTemplate.Slammer_ThugTug),
            Sep,
            Item(AssetTemplate.Flinger_Desert),
            Item(AssetTemplate.Flinger_Trench),
            Item(AssetTemplate.Flinger_Junkyard),
            Sep,
            Item(AssetTemplate.Spinner_ThugTug),
            Item(AssetTemplate.Spinner_Junkyard),
            Item(AssetTemplate.Spinner_Planktopolis),
            Sep,
            Item(AssetTemplate.Popper_Trench),
            Item(AssetTemplate.Popper_Planktopolis),
            Sep,
            Item(AssetTemplate.Minimerv),
            Item(AssetTemplate.Mervyn));

        var moreEnemiesTSSM = Group("More Enemies",
            Item(AssetTemplate.Jellyfish),
            Item(AssetTemplate.Jellyfish_Bucket),
            Sep,
            Item(AssetTemplate.Turret_v1),
            Item(AssetTemplate.Turret_v2),
            Item(AssetTemplate.Turret_v3),
            Sep,
            Item(AssetTemplate.Spawner_BB),
            Item(AssetTemplate.Spawner_DE),
            Item(AssetTemplate.Spawner_GG),
            Item(AssetTemplate.Spawner_TR),
            Item(AssetTemplate.Spawner_JK),
            Item(AssetTemplate.Spawner_PT));

        var stageitemsTSSM = Group("Stage Items",
            Item(AssetTemplate.Button_Red),
            Item(AssetTemplate.Button_Red_WithBase),
            Item(AssetTemplate.Checkpoint_Set),
            Item(AssetTemplate.Checkpoint_Invisible),
            Item(AssetTemplate.Teleport_Box),
            Item(AssetTemplate.Throw_Fruit),
            Item(AssetTemplate.Freezy_Fruit),
            Item(AssetTemplate.Swinger),
            Item(AssetTemplate.Swinger_Platform),
            Item(AssetTemplate.CollapsePlatform_Planktopolis),
            Item(AssetTemplate.CollapsePlatform_Spongeball),
            Item(AssetTemplate.CollapsePlatform_ThugTug),
            Item(AssetTemplate.Button_Red_Base),
            Item(AssetTemplate.Ring),
            Item(AssetTemplate.Ring_Control));

        var floatingBlocksTSSM = Group("Floating Blocks",
            Item(AssetTemplate.Floating_Block),
            Item(AssetTemplate.Floating_Block_Spiked),
            Item(AssetTemplate.Scale_Block),
            Item(AssetTemplate.Scale_Block_Driven),
            Item(AssetTemplate.Scale_Block_Spiked_Driven),
            Item(AssetTemplate.Ice_Block),
            Item(AssetTemplate.Ice_Block_Spiked),
            Item(AssetTemplate.Trampoline_Block),
            Item(AssetTemplate.Trampoline_Block_Driven),
            Item(AssetTemplate.Trampoline_Block_Spiked_Driven),
            Sep,
            Item(AssetTemplate.Wooden_Platform),
            Item(AssetTemplate.Block_Spikes));

        var tssm = Group("Movie", pickupsTSSM, enemiesTSSM, moreEnemiesTSSM, stageitemsTSSM, floatingBlocksTSSM);
        #endregion

        #region Incredibles
        var incrediblesPickups = Group("Pickups",
            Item(AssetTemplate.Health_10),
            Item(AssetTemplate.Health_25),
            Item(AssetTemplate.Health_50),
            Item(AssetTemplate.Power_25),
            Item(AssetTemplate.Power_50),
            Item(AssetTemplate.Bonus));

        var incrediblesObjects = Group("Stage Items",
            Item(AssetTemplate.Rubble_Generator),
            Item(AssetTemplate.Zip_Line));

        var incredibles = Group("Incredibles", incrediblesPickups, incrediblesObjects);
        #endregion

        #region ROTU
        var rotuEnemies = Group("Enemies",
            Item(AssetTemplate.Bomber),
            Item(AssetTemplate.Boss_Underminer_Drill),
            Item(AssetTemplate.Boss_Underminer_UM),
            Item(AssetTemplate.Chicken),
            Item(AssetTemplate.Driller),
            Item(AssetTemplate.Enforcer),
            Item(AssetTemplate.Humanoid),
            Item(AssetTemplate.RotuRat),
            Item(AssetTemplate.RobotTank),
            Item(AssetTemplate.Scientist),
            Item(AssetTemplate.Shooter));

        var rotu = Group("Underminer", rotuEnemies);
        #endregion

        #region RatProto
        var stageitemsRatproto = Group("Stage Items",
            Item(AssetTemplate.Carryable_Property_Attract),
            Item(AssetTemplate.Carryable_Property_Generic),
            Item(AssetTemplate.Carryable_Property_Repel),
            Item(AssetTemplate.Carryable_Property_Swipe),
            Item(AssetTemplate.Hud_Compass_System),
            Item(AssetTemplate.Hud_Compass_Object),
            Item(AssetTemplate.Pole_Swing),
            Item(AssetTemplate.CObject_SpringBoard),
            Item(AssetTemplate.Tightrope));

        var ratprotoEnemies = Group("Enemies",
            Item(AssetTemplate.Waiter),
            Item(AssetTemplate.Thief),
            Item(AssetTemplate.Swarm_Bug),
            Item(AssetTemplate.Swarm_Owl));

        var ratproto = Group("RatProto", stageitemsRatproto, ratprotoEnemies);
        #endregion

        var others = Group("Other",
            Item(AssetTemplate.Animation_List),
            Item(AssetTemplate.Boulder_Generator),
            Item(AssetTemplate.Collision_Table),
            Item(AssetTemplate.Credits),
            Item(AssetTemplate.DefaultGlowSceneProp),
            Item(AssetTemplate.Destructible),
            Item(AssetTemplate.Environment),
            Item(AssetTemplate.Jaw_Data_Table),
            Item(AssetTemplate.Level_Of_Detail_Table),
            Item(AssetTemplate.Model_Info),
            Item(AssetTemplate.One_Liner),
            Item(AssetTemplate.Pipe_Info_Table),
            Item(AssetTemplate.Shadow_Table),
            Item(AssetTemplate.Shrapnel),
            Item(AssetTemplate.Sound_Info),
            Item(AssetTemplate.Surface_Mapper),
            Item(AssetTemplate.Surface),
            Item(AssetTemplate.Throwable_Table),
            Sep,
            Item(AssetTemplate.Empty_BSP),
            Item(AssetTemplate.Jsp_Info),
            Sep,
            Item(AssetTemplate.Camera_Curve),
            Item(AssetTemplate.Checkpoint),
            Item(AssetTemplate.Light_Effect),
            Item(AssetTemplate.Light_Effect_Flicker),
            Item(AssetTemplate.Light_Effect_Strobe));

        var entries = new List<TemplateMenuEntry>();
        if (pasteClipboard)
            entries.Add(Item(AssetTemplate.Paste_Clipboard));

        entries.AddRange([controllers, placeable, Sep, scooby, bfbb, tssm, incredibles, rotu, ratproto, Sep, others]);
        return entries;
    }

    public static string GetName(this AssetTemplate template)
    {
        return template switch
        {
            AssetTemplate.NPC => "NPC (BFBB/Incredibles)",
            AssetTemplate.Villain => "Villain (Scooby)",
            AssetTemplate.MovePoint => "Move Point",
            AssetTemplate.MovePoint_Arena => "Move Point (arena, off)",
            AssetTemplate.SFX_OnEvent => "SFX (on event)",
            AssetTemplate.SFX_OnRadius => "SFX (on radius)",
            AssetTemplate.Shiny_Blue => "Shiny Object (Blue)",
            AssetTemplate.Shiny_Green => "Shiny Object (Green)",
            AssetTemplate.Shiny_Purple => "Shiny Object (Purple)",
            AssetTemplate.Shiny_Red => "Shiny Object (Red)",
            AssetTemplate.Shiny_Yellow => "Shiny Object (Yellow)",
            AssetTemplate.Manliness_Red => "Manliness Point (Red)",
            AssetTemplate.Manliness_Yellow => "Manliness Point (Yellow)",
            AssetTemplate.Manliness_Green => "Manliness Point (Green)",
            AssetTemplate.Manliness_Blue => "Manliness Point (Blue)",
            AssetTemplate.Manliness_Purple => "Manliness Point (Purple)",
            AssetTemplate.Hammer => "Ham-mer",
            AssetTemplate.TarTar => "Tar-Tar",
            AssetTemplate.ChompBot => "Chomp Bot",
            AssetTemplate.GLove => "G-Love",
            AssetTemplate.Chuck_Trigger => "Chuck (trigger)",
            AssetTemplate.Monsoon_Trigger => "Monsoon (trigger)",
            AssetTemplate.Sleepytime => "Sleepytime (stationary)",
            AssetTemplate.Sleepytime_Moving => "Sleepytime (moving)",
            AssetTemplate.BombBot => "Bomb Bot",
            AssetTemplate.BzztBot => "Bzzt Bot",
            AssetTemplate.Slick_Trigger => "Slick (trigger)",
            AssetTemplate.Jellyfish_Pink => "Jellyfish (Pink)",
            AssetTemplate.Jellyfish_Blue => "Jellyfish (Blue)",
            AssetTemplate.Jellyfish => "Jellyfish",
            AssetTemplate.Jellyfish_Bucket => "Jellyfish (Buckethead)",
            AssetTemplate.Fogger_GoofyGoober => "Fogger (Goofy Goober)",
            AssetTemplate.Fogger_Desert => "Fogger (Desert)",
            AssetTemplate.Fogger_ThugTug => "Fogger (Thug Tug)",
            AssetTemplate.Fogger_Trench => "Fogger (Trench)",
            AssetTemplate.Fogger_Junkyard => "Fogger (Junkyard)",
            AssetTemplate.Fogger_Planktopolis => "Fogger (Planktopolis)",
            AssetTemplate.Fogger_v1 => "Fogger (v1)",
            AssetTemplate.Fogger_v2 => "Fogger (v2)",
            AssetTemplate.Fogger_v3 => "Fogger (v3)",
            AssetTemplate.Slammer_GoofyGoober => "Slammer (Goofy Goober)",
            AssetTemplate.Slammer_Desert => "Slammer (Desert)",
            AssetTemplate.Slammer_ThugTug => "Slammer (Thug Tug)",
            AssetTemplate.Flinger_Desert => "Flinger (Desert)",
            AssetTemplate.Flinger_Trench => "Flinger (Trench)",
            AssetTemplate.Flinger_Junkyard => "Flinger (Junkyard)",
            AssetTemplate.Spinner_ThugTug => "Spinner (Thug Tug)",
            AssetTemplate.Spinner_Junkyard => "Spinner (Junkyard)",
            AssetTemplate.Spinner_Planktopolis => "Spinner (Planktopolis)",
            AssetTemplate.Popper_Trench => "Popper (Trench)",
            AssetTemplate.Popper_Planktopolis => "Popper (Planktopolis)",
            AssetTemplate.Turret_v1 => "Turret (v1)",
            AssetTemplate.Turret_v2 => "Turret (v2)",
            AssetTemplate.Turret_v3 => "Turret (v3)",
            AssetTemplate.Spawner_BB => "Spawner (Goofy Goober)",
            AssetTemplate.Spawner_DE => "Spawner (Desert)",
            AssetTemplate.Spawner_TR => "Spawner (Trench)",
            AssetTemplate.Spawner_JK => "Spawner (Junkyard)",
            AssetTemplate.Spawner_PT => "Spawner (Planktopolis)",
            AssetTemplate.Spawner_GG => "Spawner (GG, unused)",
            AssetTemplate.Button_Red => "Red Button",
            AssetTemplate.Button_Red_WithBase => "Red Button + Base",
            AssetTemplate.Button_Red_Base => "Button Base",
            AssetTemplate.Texas_Hitch_Platform => "Texas Hitch (Platform)",
            AssetTemplate.Swinger_Platform => "Swinger (Platform)",
            AssetTemplate.Checkpoint_Invisible => "Checkpoint (Invisible)",
            AssetTemplate.CollapsePlatform_Planktopolis => "Collapse Platform (Planktopolis)",
            AssetTemplate.CollapsePlatform_Spongeball => "Collapse Platform (Spongeball)",
            AssetTemplate.CollapsePlatform_ThugTug => "Collapse Platform (Thug Tug)",
            AssetTemplate.Health_10 => "Health (10)",
            AssetTemplate.Health_25 => "Health (25)",
            AssetTemplate.Health_50 => "Health (50)",
            AssetTemplate.Power_25 => "Power (25)",
            AssetTemplate.Power_50 => "Power (50)",
            AssetTemplate.Bonus => "Bonus Item",
            AssetTemplate.Red_Button => "Red Button (Helmet)",
            AssetTemplate.Red_Button_Smash => "Red Button (Super Smash)",
            AssetTemplate.Floor_Button => "Floor Button (Step)",
            AssetTemplate.Floor_Button_Smash => "Floor Button (Super Smash)",
            AssetTemplate.Volume_Box => "Volume (Box)",
            AssetTemplate.Volume_Sphere => "Volume (Sphere)",
            AssetTemplate.Floating_Block_Spiked => "Floating Block (spiked)",
            AssetTemplate.Scale_Block_Driven => "Scale Block (with driver)",
            AssetTemplate.Scale_Block_Spiked_Driven => "Scale Block (spiked with driver)",
            AssetTemplate.Ice_Block_Spiked => "Ice Block (spiked)",
            AssetTemplate.Trampoline_Block_Driven => "Trampoline Block (with driver)",
            AssetTemplate.Trampoline_Block_Spiked_Driven => "Trampoline Block (spiked with driver)",
            AssetTemplate.Block_Spikes => "Spikes",
            AssetTemplate.CObject_SpringBoard => "SpringBoard",
            AssetTemplate.RotuRat => "Rat",
            _ => template.ToString().Replace('_', ' '),
        };
    }

    private static readonly HashSet<AssetTemplate> noModelTemplates =
    [
        AssetTemplate.Boulder,
        AssetTemplate.Button,
        AssetTemplate.Destructible_Object,
        AssetTemplate.Electric_Arc_Generator,
        AssetTemplate.Hangable,
        AssetTemplate.Pendulum,
        AssetTemplate.Platform,
        AssetTemplate.Simple_Object,
        AssetTemplate.User_Interface
    ];

    public static AssetID TemplateModelAssetID = 0;

    public static void AssignDefaultModelToTemplate(AssetTemplate template, Asset asset)
    {
        if (TemplateModelAssetID != 0 &&
            noModelTemplates.Contains(template) &&
            asset is EntityAsset entity &&
            entity.Model == 0)
            entity.Model = TemplateModelAssetID;
    }

    public static void AssignDefaultModelToTemplate(AssetTemplate template, AssetHost host)
    {
        if (TemplateModelAssetID == 0 || host == null || !noModelTemplates.Contains(template))
            return;

        if (host.EvilHopAsset is EvilHop.Assets.EntityAsset evilEntity && evilEntity.Physical.ModelId.Value == 0)
        {
            evilEntity.Physical.ModelId = new EvilHop.Common.AssetId(TemplateModelAssetID);
            return;
        }

        if (host.LegacyAsset is EntityAsset legacyEntity && legacyEntity.Model == 0)
            legacyEntity.Model = TemplateModelAssetID;
    }
}
