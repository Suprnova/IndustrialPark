using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static IndustrialPark.Randomizer.RandomizerHelper;

namespace IndustrialPark.Randomizer
{
    public partial class RandomizableArchive : Archive
    {
        private readonly Random random;
        private readonly string editorFilesFolder;

        private RandomizableArchive(ArchiveLoadContext context, Random random, string editorFilesFolder, out List<AssetError> errors) : base(context, out errors)
        {
            this.random = random ?? new Random();
            this.editorFilesFolder = string.IsNullOrEmpty(editorFilesFolder)
                ? AutomaticUpdater.editorFilesFolder
                : editorFilesFolder;
            layerRepository.AutoLayers = true;
            layerRepository.ClearLayers();
        }

        public static new RandomizableArchive Open(string path, ArchiveOpenOptions options = null)
            => Open(path, options, random: null, editorFilesFolder: null);

        public static RandomizableArchive Open(string path, ArchiveOpenOptions options, Random random, string editorFilesFolder = null)
        {
            var result = Open(path, options, (ArchiveLoadContext context, out List<AssetError> errors) =>
                new RandomizableArchive(context, random, editorFilesFolder, out errors));
            return (RandomizableArchive)result.Archive;
        }

        public bool Randomize(RandomizerSettings settings)
        {
            if (Game == GameVersion.BFBB && LevelName == "hb09")
                return RandomizePoliceStation(settings);

            bool shuffled = false;

            if (settings.Timers)
                shuffled |= RandomizeTimers(settings.timerMin, settings.timerMax);

            if (settings.Texture_Animations)
                shuffled |= RandomizeSurfs(settings.surfMin, settings.surfMax);

            if (settings.disableFlythroughs)
                shuffled |= DisableFlys();

            if (settings.Disco_Floors && ContainsAssetWithType(AssetType.DiscoFloor))
                shuffled |= RandomizeDisco();

            if (settings.BoulderSettings && ContainsAssetWithType(AssetType.Boulder))
                shuffled |= RandomizeBoulderSettings(settings);

            if (Game != GameVersion.N100F && settings.Pickups && ContainsAssetWithType(AssetType.Pickup))
                shuffled |= RandomizePickupPositions(settings.Skip_Springs);

            if (Game == GameVersion.N100F && settings.Food && ContainsAssetWithType(AssetType.Pickup))
                shuffled |= RandomizeFood();

            if (Game == GameVersion.N100F && settings.SnackGates && ContainsAssetWithType(AssetType.Pickup))
                shuffled |= RandomizeSnackGates(settings.snackReqMin, settings.snackReqMax);

            shuffled |= RandomizeTikisCrates(settings);

            shuffled |= RandomizeEnemies(settings);

            if (settings.MovePoint_Radius && ContainsAssetWithType(AssetType.MovePoint))
                shuffled |= RandomizeMovePointRadius(settings);

            if ((Game == GameVersion.BFBB || Game.IsIncrediblesOrTssm()) && (settings.Markers || settings.Pointers))
                shuffled |= ShufflePositionAssets(
                    settings.Markers,
                    settings.Pointers,
                    settings.Teleport_Box_Positions);

            if (settings.Cameras && ContainsAssetWithType(AssetType.Camera))
                shuffled |= ShuffleCameras();

            bool shinyNumbers = false;
            bool spatNumbers = false;

            if (Game == GameVersion.BFBB && settings.Shiny_Object_Gates && ContainsAssetWithType(AssetType.Conditional))
                shuffled |= ShuffleShinyGates(settings, out shinyNumbers);

            if (Game == GameVersion.BFBB)
                if ((settings.spatReqChum != 75 || settings.Spatula_Gates) && ContainsAssetWithType(AssetType.Conditional))
                    shuffled |= ShuffleSpatulaGates(settings.Spatula_Gates, settings, out spatNumbers);

            if (Game.IsIncrediblesOrTssm() && settings.CombatArenaCounts && ContainsAssetWithType(AssetType.Counter))
                shuffled |= ShuffleCombatArenas(settings.combatMin, settings.combatMax);

            if (settings.PlatformSpeed && (ContainsAssetWithType(AssetType.Platform)|| ContainsAssetWithType(AssetType.Pendulum)))
                shuffled |= ShufflePlatSpeeds(settings);

            if (shinyNumbers || spatNumbers)
                ImportNumbers();

            if (settings.Scale_Of_Things)
                shuffled |= ShuffleScales(settings);

            if (settings.RingSizes && ContainsAssetWithType(DynamicKind.Ring))
                shuffled |= ShuffleRingScales(settings);

            if (settings.FloatingBlockChallenge && Game.IsIncrediblesOrTssm() && ContainsAssetWithType(AssetType.Platform))
                shuffled |= ShuffleFloatingBlocks();

            if (settings.Colors)
                shuffled |=
                    ShufflePlaceableColors(settings.brightColors, settings.strongColors) |
                    ShufflePlaceableDynaColors(settings.brightColors, settings.strongColors) |
                    ShuffleLevelModelColors(settings.brightColors, settings.strongColors, settings.VertexColors);

            if (Game == GameVersion.BFBB && settings.PlayerCharacters && ContainsAssetWithType(DynamicKind.BusStop))
                shuffled |= ShuffleBusStops();

            if (settings.Music)
                shuffled |= RandomizePlaylistLocal();

            if (Game == GameVersion.BFBB && settings.disableCutscenes)
                shuffled |= DisableCutscenes();

            if (Game.IsIncrediblesOrTssm() && settings.disableCutscenes)
                shuffled |= DisableCutscenesMovie();

            if (settings.openTeleportBoxes && ContainsAssetWithType(DynamicKind.Teleport))
                shuffled |= OpenTeleportBoxes();

            if (settings.invisibleLevel && ContainsAssetWithType(new AssetKind(AssetType.JSP)))
                shuffled |= MakeLevelInvisible();

            if (settings.invisibleObjects && ContainsAssetWithType(AssetType.SimpleObject))
                shuffled |= MakeObjectsInvisible();

            if (settings.Set_Scale)
            {
                shuffled |= true;
                ArchiveModelTransformer.ApplyScale(this, new Vector3(settings.scaleFactorX, settings.scaleFactorY, settings.scaleFactorZ));
            }

            if (settings.Textures && ContainsAssetWithType(AssetType.Texture))
                shuffled |= RandomizeTextures(settings.Textures_Special);

            if (settings.Sounds && ContainsAssetWithType(AssetType.SoundInfo))
                shuffled |= RandomizeSounds(settings.Mix_Sound_Types);

            return shuffled;
        }

        private bool RandomizeTikisCrates(RandomizerSettings settings)
        {
            if (Game == GameVersion.BFBB)
            {
                if (settings.Tiki_Types && ContainsAssetWithType(AssetType.Villain))
                {
                    List<NpcType_BFBB> chooseFrom = new List<NpcType_BFBB>();
                    if (settings.TikiProbabilities.WoodenTiki >= 0)
                        chooseFrom.Add(NpcType_BFBB.tiki_wooden_bind);
                    if (settings.TikiProbabilities.FloatingTiki >= 0)
                        chooseFrom.Add(NpcType_BFBB.tiki_lovey_dovey_bind);
                    if (settings.TikiProbabilities.ThunderTiki >= 0)
                        chooseFrom.Add(NpcType_BFBB.tiki_thunder_bind);
                    if (settings.TikiProbabilities.ShhhTiki >= 0)
                        chooseFrom.Add(NpcType_BFBB.tiki_shhhh_bind);
                    if (settings.TikiProbabilities.StoneTiki >= 0)
                        chooseFrom.Add(NpcType_BFBB.tiki_stone_bind);

                    List<NpcType_BFBB> setTo = new List<NpcType_BFBB>();
                    for (int i = 0; i < settings.TikiProbabilities.WoodenTiki; i++)
                        setTo.Add(NpcType_BFBB.tiki_wooden_bind);
                    for (int i = 0; i < settings.TikiProbabilities.FloatingTiki; i++)
                        setTo.Add(NpcType_BFBB.tiki_lovey_dovey_bind);
                    for (int i = 0; i < settings.TikiProbabilities.ThunderTiki; i++)
                        setTo.Add(NpcType_BFBB.tiki_thunder_bind);
                    for (int i = 0; i < settings.TikiProbabilities.ShhhTiki; i++)
                        setTo.Add(NpcType_BFBB.tiki_shhhh_bind);
                    for (int i = 0; i < settings.TikiProbabilities.StoneTiki; i++)
                        setTo.Add(NpcType_BFBB.tiki_stone_bind);

                    if (LevelName == "kf04")
                        chooseFrom.Remove(NpcType_BFBB.tiki_stone_bind);

                    return ShuffleVilTypes(chooseFrom, setTo, settings.Tiki_Models, settings.Tiki_Allow_Any_Type, false);
                }
            }
            else if (Game.IsIncrediblesOrTssm())
            {
                if (settings.Tiki_Types && ContainsAssetWithType(DynamicKind.EnemySBSupplyCrate))
                {
                    List<EnemySupplyCrateType> chooseFrom = new List<EnemySupplyCrateType>();
                    if (settings.TikiProbabilities.WoodenTiki >= 0)
                        chooseFrom.Add(EnemySupplyCrateType.crate_wood_bind);
                    if (settings.TikiProbabilities.FloatingTiki >= 0)
                        chooseFrom.Add(EnemySupplyCrateType.crate_hover_bind);
                    if (settings.TikiProbabilities.ThunderTiki >= 0)
                        chooseFrom.Add(EnemySupplyCrateType.crate_explode_bind);
                    if (settings.TikiProbabilities.ShhhTiki >= 0)
                        chooseFrom.Add(EnemySupplyCrateType.crate_shrink_bind);
                    if (settings.TikiProbabilities.StoneTiki >= 0)
                        chooseFrom.Add(EnemySupplyCrateType.crate_steel_bind);

                    List<EnemySupplyCrateType> setTo = new List<EnemySupplyCrateType>();
                    for (int i = 0; i < settings.TikiProbabilities.WoodenTiki; i++)
                        setTo.Add(EnemySupplyCrateType.crate_wood_bind);
                    for (int i = 0; i < settings.TikiProbabilities.FloatingTiki; i++)
                        setTo.Add(EnemySupplyCrateType.crate_wood_bind);
                    for (int i = 0; i < settings.TikiProbabilities.ThunderTiki; i++)
                        setTo.Add(EnemySupplyCrateType.crate_explode_bind);
                    for (int i = 0; i < settings.TikiProbabilities.ShhhTiki; i++)
                        setTo.Add(EnemySupplyCrateType.crate_shrink_bind);
                    for (int i = 0; i < settings.TikiProbabilities.StoneTiki; i++)
                        setTo.Add(EnemySupplyCrateType.crate_steel_bind);

                    return ShuffleBoxDynaTypes(chooseFrom, setTo);
                }
            }

            return false;
        }

        private bool RandomizeEnemies(RandomizerSettings settings)
        {
            if (Game == GameVersion.BFBB)
            {
                if (settings.Enemy_Types && ContainsAssetWithType(AssetType.Villain))
                {
                    List<NpcType_BFBB> chooseFrom = new List<NpcType_BFBB>(16);
                    if (settings.EnemyProbabilities.Fodder >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_0a_fodder_bind);
                    if (settings.EnemyProbabilities.Hammer >= 0)
                        chooseFrom.Add(NpcType_BFBB.ham_bind);
                    if (settings.EnemyProbabilities.Tartar >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_tar_bind);
                    if (settings.EnemyProbabilities.GLove >= 0)
                        chooseFrom.Add(NpcType_BFBB.g_love_bind);
                    if (settings.EnemyProbabilities.Chuck >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_chuck_bind);
                    if (settings.EnemyProbabilities.Monsoon >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_4a_monsoon_bind);
                    if (settings.EnemyProbabilities.Sleepytime >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_sleepytime_bind);
                    if (settings.EnemyProbabilities.Arf >= 0 && ArfAllowed())
                        chooseFrom.Add(NpcType_BFBB.robot_arf_bind);
                    if (settings.EnemyProbabilities.Tubelets >= 0 && TubeletsAllowed())
                        chooseFrom.Add(NpcType_BFBB.tubelet_bind);
                    if (settings.EnemyProbabilities.Slick >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_9a_bind);
                    if (settings.EnemyProbabilities.BombBot >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_0a_bomb_bind);
                    if (settings.EnemyProbabilities.BzztBot >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_0a_bzzt_bind);
                    if (settings.EnemyProbabilities.ChompBot >= 0)
                        chooseFrom.Add(NpcType_BFBB.robot_0a_chomper_bind);

                    List<NpcType_BFBB> setTo = new List<NpcType_BFBB>();
                    for (int i = 0; i < settings.EnemyProbabilities.Fodder; i++)
                        setTo.Add(NpcType_BFBB.robot_0a_fodder_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.Hammer; i++)
                        setTo.Add(NpcType_BFBB.ham_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.Tartar; i++)
                        setTo.Add(NpcType_BFBB.robot_tar_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.GLove; i++)
                        setTo.Add(NpcType_BFBB.g_love_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.Chuck; i++)
                        setTo.Add(NpcType_BFBB.robot_chuck_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.Monsoon; i++)
                        setTo.Add(NpcType_BFBB.robot_4a_monsoon_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.Sleepytime; i++)
                        setTo.Add(NpcType_BFBB.robot_sleepytime_bind);
                    if (ArfAllowed())
                        for (int i = 0; i < settings.EnemyProbabilities.Arf; i++)
                            setTo.Add(NpcType_BFBB.robot_arf_bind);
                    if (TubeletsAllowed())
                        for (int i = 0; i < settings.EnemyProbabilities.Tubelets; i++)
                            setTo.Add(NpcType_BFBB.tubelet_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.Slick; i++)
                        setTo.Add(NpcType_BFBB.robot_9a_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.BombBot; i++)
                        setTo.Add(NpcType_BFBB.robot_0a_bomb_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.BzztBot; i++)
                        setTo.Add(NpcType_BFBB.robot_0a_bzzt_bind);
                    for (int i = 0; i < settings.EnemyProbabilities.ChompBot; i++)
                        setTo.Add(NpcType_BFBB.robot_0a_chomper_bind);

                    return ShuffleVilTypes(chooseFrom, setTo, false, settings.Enemies_Allow_Any_Type, true);
                }
            }
            else if (Game.IsIncrediblesOrTssm())
            {
                if (settings.Enemy_Types && ContainsAssetWithType(DynamicKind.EnemySBStandard))
                {
                    List<EnemyStandardType> chooseFrom = new List<EnemyStandardType>(24);

                    if (settings.EnemyProbabilitiesMovie.Flinger_Desert >= 0)
                        chooseFrom.Add(EnemyStandardType.flinger_v1_bind);
                    if (settings.EnemyProbabilitiesMovie.Flinger_Desert >= 0)
                        chooseFrom.Add(EnemyStandardType.flinger_v1_bind);
                    if (settings.EnemyProbabilitiesMovie.Flinger_Trench >= 0)
                        chooseFrom.Add(EnemyStandardType.flinger_v2_bind);
                    if (settings.EnemyProbabilitiesMovie.Flinger_Junk >= 0)
                        chooseFrom.Add(EnemyStandardType.flinger_v3_bind);
                    if (settings.EnemyProbabilitiesMovie.Fogger_Desert >= 0)
                        chooseFrom.Add(EnemyStandardType.fogger_de_bind);
                    if (settings.EnemyProbabilitiesMovie.Fogger_Goofy >= 0)
                        chooseFrom.Add(EnemyStandardType.fogger_gg_bind);
                    if (settings.EnemyProbabilitiesMovie.Fogger_Junk >= 0)
                        chooseFrom.Add(EnemyStandardType.fogger_jk_bind);
                    if (settings.EnemyProbabilitiesMovie.Fogger_Plankton >= 0)
                        chooseFrom.Add(EnemyStandardType.fogger_pt_bind);
                    if (settings.EnemyProbabilitiesMovie.Fogger_Trench >= 0)
                        chooseFrom.Add(EnemyStandardType.fogger_tr_bind);
                    if (settings.EnemyProbabilitiesMovie.Fogger_Thug >= 0)
                        chooseFrom.Add(EnemyStandardType.fogger_tt_bind);
                    if (settings.EnemyProbabilitiesMovie.Fogger_Arena1 >= 0)
                        chooseFrom.Add(EnemyStandardType.fogger_v1_bind);
                    if (settings.EnemyProbabilitiesMovie.Fogger_Arena2 >= 0)
                        chooseFrom.Add(EnemyStandardType.fogger_v2_bind);
                    if (settings.EnemyProbabilitiesMovie.Fogger_Arena3 >= 0)
                        chooseFrom.Add(EnemyStandardType.fogger_v3_bind);
                    if (settings.EnemyProbabilitiesMovie.Mervyn >= 0)
                        chooseFrom.Add(EnemyStandardType.mervyn_v3_bind);
                    if (settings.EnemyProbabilitiesMovie.Minimerv >= 0)
                        chooseFrom.Add(EnemyStandardType.minimerv_v1_bind);
                    if (settings.EnemyProbabilitiesMovie.Popper_Trench >= 0)
                        chooseFrom.Add(EnemyStandardType.popper_v1_bind);
                    if (settings.EnemyProbabilitiesMovie.Popper_Plankton >= 0)
                        chooseFrom.Add(EnemyStandardType.popper_v3_bind);
                    if (settings.EnemyProbabilitiesMovie.Slammer_Goofy >= 0)
                        chooseFrom.Add(EnemyStandardType.slammer_v1_bind);
                    if (settings.EnemyProbabilitiesMovie.Slammer_Desert >= 0)
                        chooseFrom.Add(EnemyStandardType.slammer_des_bind);
                    if (settings.EnemyProbabilitiesMovie.Slammer_Thug >= 0)
                        chooseFrom.Add(EnemyStandardType.slammer_v3_bind);
                    if (settings.EnemyProbabilitiesMovie.Spinner_Thug >= 0)
                        chooseFrom.Add(EnemyStandardType.spinner_v1_bind);
                    if (settings.EnemyProbabilitiesMovie.Spinner_Junk >= 0)
                        chooseFrom.Add(EnemyStandardType.spinner_v2_bind);
                    if (settings.EnemyProbabilitiesMovie.Spinner_Plankton >= 0)
                        chooseFrom.Add(EnemyStandardType.spinner_v3_bind);

                    List<EnemyStandardType> setTo = new List<EnemyStandardType>();
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Flinger_Desert; i++)
                        setTo.Add(EnemyStandardType.flinger_v1_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Flinger_Trench; i++)
                        setTo.Add(EnemyStandardType.flinger_v2_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Flinger_Junk; i++)
                        setTo.Add(EnemyStandardType.flinger_v3_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Desert; i++)
                        setTo.Add(EnemyStandardType.fogger_de_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Goofy; i++)
                        setTo.Add(EnemyStandardType.fogger_gg_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Junk; i++)
                        setTo.Add(EnemyStandardType.fogger_jk_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Plankton; i++)
                        setTo.Add(EnemyStandardType.fogger_pt_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Trench; i++)
                        setTo.Add(EnemyStandardType.fogger_tr_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Thug; i++)
                        setTo.Add(EnemyStandardType.fogger_tt_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Arena1; i++)
                        setTo.Add(EnemyStandardType.fogger_v1_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Arena2; i++)
                        setTo.Add(EnemyStandardType.fogger_v2_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Fogger_Arena3; i++)
                        setTo.Add(EnemyStandardType.fogger_v3_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Mervyn; i++)
                        setTo.Add(EnemyStandardType.mervyn_v3_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Minimerv; i++)
                        setTo.Add(EnemyStandardType.minimerv_v1_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Popper_Trench; i++)
                        setTo.Add(EnemyStandardType.popper_v1_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Popper_Plankton; i++)
                        setTo.Add(EnemyStandardType.popper_v3_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Slammer_Goofy; i++)
                        setTo.Add(EnemyStandardType.slammer_v1_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Slammer_Desert; i++)
                        setTo.Add(EnemyStandardType.slammer_des_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Slammer_Thug; i++)
                        setTo.Add(EnemyStandardType.slammer_v3_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Spinner_Thug; i++)
                        setTo.Add(EnemyStandardType.spinner_v1_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Spinner_Junk; i++)
                        setTo.Add(EnemyStandardType.spinner_v2_bind);
                    for (int i = 0; i < settings.EnemyProbabilitiesMovie.Spinner_Plankton; i++)
                        setTo.Add(EnemyStandardType.spinner_v3_bind);

                    return ShuffleEnemyDynaTypes(chooseFrom, setTo, settings.Enemies_Allow_Any_Type);
                }
            }

            return false;
        }

        private Asset PlaceTemplate(AssetTemplate template, string assetName = null, Vector3 position = new Vector3())
        {
            var assets = AssetFactory.GenerateTemplate(Game, Platform, ContainsAsset, template, assetName, position);

            AddMultipleAssets(assets, -1, false);

            return assets[0];
        }

        private Asset PlaceTemplateAt(AssetTemplate template, string assetName, float x, float y, float z)
            => PlaceTemplate(template, assetName, new Vector3(x, y, z));

        private static bool ReplacementAllowedAt(string levelName, PickupReference pickup, float x, float y, float z)
            => ReplacementAllowed(levelName, pickup, new Vector3(x, y, z));

        private bool RandomizeDisco()
        {
            var assets = (from asset in assetRepository.Assets where asset.assetType == AssetType.DiscoFloor select (AssetDSCO)asset).ToList();

            foreach (var dsco in assets)
            {
                var patterns = dsco.Patterns;
                for (int i = 0; i < patterns.Length; i++)
                    patterns[i].Pattern = GenerateRandomDiscoPattern(dsco.AmountOfTiles);
            }

            return true;
        }

        private DiscoTileState[] GenerateRandomDiscoPattern(int amountOfTiles)
        {
            var result = new DiscoTileState[amountOfTiles];
            for (int i = 0; i < result.Length; i++)
                result[i] = (DiscoTileState)random.Next(0, 3);
            return result;
        }

        private static HashSet<string> DontRandomizeKeys = ["b003", "g001", "g007", "g009", "i001", "i003", "i005", "p002", "p003", "p005"];

        private bool ShuffleLevelModelColors(bool brightColors, bool strongColors, bool vertexColors)
        {
            if (!vertexColors)
                return ShuffleLevelModelMaterialColors(brightColors, strongColors);

            var assets = (from asset in assetRepository.Assets
                          where asset is AssetJSP assetJsp
                          select (AssetJSP)asset).ToList();

            bool colored = false;

            foreach (var a in assets)
            {
                try
                {
                    var performOperation = new Func<Vector4, Vector4>((Vector4 oldColor) =>
                    {
                        var c = GetRandomColorVector(brightColors, strongColors);
                        return new Vector4(c.X, c.Y, c.Z, oldColor.W);
                    });

                    a.ApplyVertexColors(performOperation);
                    colored = true;
                }
                catch { }
            }

            return colored;
        }

        public void ImportNpcFile(NpcType_BFBB npcType)
        {
            if (ContainsAsset(new AssetID(npcType.ToString().Replace("sleepytime", "sleepy-time") + ".MINF")))
                return;

            string hipFileName;
            switch (npcType)
            {
                case NpcType_BFBB.g_love_bind:
                    hipFileName = "g-love.HIP";
                    break;
                case NpcType_BFBB.ham_bind:
                    hipFileName = "ham-mer.HIP";
                    break;
                case NpcType_BFBB.robot_0a_bomb_bind:
                    hipFileName = "bomb-bot.HIP";
                    break;
                case NpcType_BFBB.robot_0a_bzzt_bind:
                    hipFileName = "bzzt-bot.HIP";
                    break;
                case NpcType_BFBB.robot_0a_chomper_bind:
                    hipFileName = "chomp-bot.HIP";
                    break;
                case NpcType_BFBB.robot_0a_fodder_bind:
                    hipFileName = "fodder.HIP";
                    break;
                case NpcType_BFBB.robot_4a_monsoon_bind:
                    hipFileName = "monsoon.HIP";
                    break;
                case NpcType_BFBB.robot_9a_bind:
                    hipFileName = "slick.HIP";
                    break;
                case NpcType_BFBB.robot_chuck_bind:
                    hipFileName = "chuck.HIP";
                    break;
                case NpcType_BFBB.robot_sleepytime_bind:
                    hipFileName = "sleepytime.HIP";
                    break;
                case NpcType_BFBB.robot_tar_bind:
                    hipFileName = "tar-tar.HIP";
                    break;
                case NpcType_BFBB.robot_arf_bind:
                    hipFileName = "arf_arf-dawg.HIP";
                    break;
                case NpcType_BFBB.tubelet_bind:
                    hipFileName = "tubelet.HIP";
                    break;
                case NpcType_BFBB.tiki_wooden_bind:
                    hipFileName = "tiki_wooden.HIP";
                    break;
                case NpcType_BFBB.tiki_lovey_dovey_bind:
                    hipFileName = "tiki_floating.HIP";
                    break;
                case NpcType_BFBB.tiki_thunder_bind:
                    hipFileName = "tiki_thunder.HIP";
                    break;
                case NpcType_BFBB.tiki_stone_bind:
                    hipFileName = "tiki_stone.HIP";
                    break;
                case NpcType_BFBB.tiki_shhhh_bind:
                    hipFileName = "tiki_shhh.HIP";
                    break;
                default:
                    throw new Exception("Invalid VilType");
            }

            ProgImportHip(npcType.ToString().Contains("tiki") ? "Utility" : "Enemies", hipFileName);
        }

        private bool ArfAllowed() => !new string[] { "hb07", "bb02", "rb01", "sm03" }.Contains(LevelName);

        private bool TubeletsAllowed() => !new string[] { "jf01", "jf02", "jf03", "bb02", "gl01", "rb01", "sm03", "db04" }.Contains(LevelName);

        public void ImportCrateType(EnemySupplyCrateType v, bool unimport)
        {
            if (ContainsAsset(new AssetID(v.ToString() + ".MINF")))
                return;

            string hipFileName;
            switch (v)
            {
                case EnemySupplyCrateType.crate_wood_bind:
                    hipFileName = "crate_wood.hip";
                    break;
                case EnemySupplyCrateType.crate_hover_bind:
                    hipFileName = "crate_hover.hip";
                    break;
                case EnemySupplyCrateType.crate_explode_bind:
                    hipFileName = "crate_explode.hip";
                    break;
                case EnemySupplyCrateType.crate_shrink_bind:
                    hipFileName = "crate_shrink.hip";
                    break;
                case EnemySupplyCrateType.crate_steel_bind:
                    hipFileName = "crate_steel.hip";
                    break;
                default:
                    throw new Exception("Invalid Crate Type");
            }

            if (unimport)
                ProgUnimportHip("Utility", hipFileName);
            else
                ProgImportHip("Utility", hipFileName);
        }

        public void ImportDynaEnemyTypes(EnemyStandardType v, bool unimport)
        {
            if (ContainsAsset(new AssetID(v.ToString() + ".MINF")))
                return;

            string hipFileName;
            switch (v)
            {
                case EnemyStandardType.flinger_v1_bind:
                    hipFileName = "flinger_desert.hip";
                    break;
                case EnemyStandardType.flinger_v2_bind:
                    hipFileName = "flinger_trench.hip";
                    break;
                case EnemyStandardType.flinger_v3_bind:
                    hipFileName = "flinger_junkyard.hip";
                    break;
                case EnemyStandardType.fogger_de_bind:
                    hipFileName = "fogger_desert.HIP";
                    break;
                case EnemyStandardType.fogger_gg_bind:
                    hipFileName = "fogger_goofy_goober.HIP";
                    break;
                case EnemyStandardType.fogger_jk_bind:
                    hipFileName = "fogger_junkyard.hip";
                    break;
                case EnemyStandardType.fogger_pt_bind:
                    hipFileName = "fogger_planktopolis.hip";
                    break;
                case EnemyStandardType.fogger_tr_bind:
                    hipFileName = "fogger_trench.hip";
                    break;
                case EnemyStandardType.fogger_tt_bind:
                    hipFileName = "fogger_thugtug.hip";
                    break;
                case EnemyStandardType.fogger_v1_bind:
                    hipFileName = "fogger_v1.hip";
                    break;
                case EnemyStandardType.fogger_v2_bind:
                    hipFileName = "fogger_v2.hip";
                    break;
                case EnemyStandardType.fogger_v3_bind:
                    hipFileName = "fogger_v3.hip";
                    break;
                case EnemyStandardType.mervyn_v3_bind:
                    hipFileName = "mervyn.hip";
                    break;
                case EnemyStandardType.minimerv_v1_bind:
                    hipFileName = "mini_merv.hip";
                    break;
                case EnemyStandardType.popper_v1_bind:
                    hipFileName = "popper_trench.hip";
                    break;
                case EnemyStandardType.popper_v3_bind:
                    hipFileName = "popper_planktopolis.hip";
                    break;
                case EnemyStandardType.slammer_v1_bind:
                    hipFileName = "slammer_goofy_goober.hip";
                    break;
                case EnemyStandardType.slammer_des_bind:
                    hipFileName = "slammer_desert.hip";
                    break;
                case EnemyStandardType.slammer_v3_bind:
                    hipFileName = "slammer_thugtug.hip";
                    break;
                case EnemyStandardType.spinner_v1_bind:
                    hipFileName = "spinner_thugtug.hip";
                    break;
                case EnemyStandardType.spinner_v2_bind:
                    hipFileName = "spinner_junkyard.hip";
                    break;
                case EnemyStandardType.spinner_v3_bind:
                    hipFileName = "spinner_planktopolis.hip";
                    break;
                default:
                    throw new Exception("Invalid Enemy Type");
            }

            if (unimport)
                ProgUnimportHip("Enemies", hipFileName);
            else
                ProgImportHip("Enemies", hipFileName);
        }

        public bool ImportCharacters()
        {
            bool patrick = false;
            bool sandy = false;

            switch (LevelName)
            {
                case "hb01":
                case "hb02":
                case "hb03":
                case "hb04":
                case "hb05":
                case "hb06":
                case "hb07":
                case "hb08":
                case "hb09":
                case "hb10":
                case "bc03":
                case "bc04":
                case "bc05":
                case "db01":
                case "db03":
                case "db04":
                case "db06":
                    patrick = sandy = true;
                    break;
                case "jf01":
                case "jf02":
                case "jf03":
                case "jf04":
                case "gl01":
                case "gl02":
                case "gl03":
                case "bc01":
                case "bc02":
                case "kf01":
                case "kf02":
                case "kf04":
                case "kf05":
                    sandy = true;
                    break;
                case "bb01":
                case "bb02":
                case "bb03":
                case "bb04":
                case "rb01":
                case "rb02":
                case "rb03":
                case "sm01":
                case "sm02":
                case "sm03":
                case "sm04":
                case "gy01":
                case "gy02":
                case "gy03":
                case "gy04":
                case "db02":
                    patrick = true;
                    break;
            }

            if (sandy)
                ProgImportHip("Utility", "sandy.hip");
            if (patrick)
                ProgImportHip("Utility", "patrick.hip");

            return patrick || sandy;
        }

        public bool UnimportCharacters()
        {
            switch (LevelName)
            {
                case "jf01":
                case "jf02":
                case "jf03":
                case "jf04":
                case "gl01":
                case "gl02":
                case "gl03":
                case "bc01":
                case "bc02":
                case "kf01":
                case "kf02":
                case "kf04":
                case "kf05":
                case "b101":
                    ProgUnimportHip("Utility", "patrick.hip");
                    break;
                case "bb01":
                case "bb02":
                case "bb03":
                case "bb04":
                case "rb01":
                case "rb02":
                case "rb03":
                case "sm01":
                case "sm02":
                case "sm03":
                case "sm04":
                case "gy01":
                case "gy02":
                case "gy03":
                case "gy04":
                case "db02":
                case "b201":
                    ProgUnimportHip("Utility", "sandy.hip");
                    break;
                default:
                    return false;
            }

            return true;
        }

        private void RemoveIfContains(uint assetID)
        {
            if (ContainsAsset(assetID))
                RemoveAsset(assetID);
        }

        public bool UnimportEnemies(HashSet<NpcType_BFBB> enemyVils)
        {
            foreach (NpcType_BFBB v in enemyVils)
            {
                string hipFileName;
                switch (v)
                {
                    case NpcType_BFBB.g_love_bind:
                        hipFileName = "g-love.HIP";
                        break;
                    case NpcType_BFBB.ham_bind:
                        hipFileName = "ham-mer.HIP";
                        break;
                    case NpcType_BFBB.robot_0a_bomb_bind:
                        hipFileName = "bomb-bot.HIP";
                        break;
                    case NpcType_BFBB.robot_0a_bzzt_bind:
                        hipFileName = "bzzt-bot.HIP";
                        break;
                    case NpcType_BFBB.robot_0a_chomper_bind:
                        hipFileName = "chomp-bot.HIP";
                        break;
                    case NpcType_BFBB.robot_0a_fodder_bind:
                        hipFileName = "fodder.HIP";
                        break;
                    case NpcType_BFBB.robot_4a_monsoon_bind:
                        hipFileName = "monsoon.HIP";
                        break;
                    case NpcType_BFBB.robot_9a_bind:
                        hipFileName = "slick.HIP";
                        break;
                    case NpcType_BFBB.robot_chuck_bind:
                        hipFileName = "chuck.HIP";
                        break;
                    case NpcType_BFBB.robot_sleepytime_bind:
                        hipFileName = "sleepytime.HIP";
                        break;
                    case NpcType_BFBB.robot_tar_bind:
                        hipFileName = "tar-tar.HIP";
                        break;
                    case NpcType_BFBB.robot_arf_bind:
                        hipFileName = "arf_arf-dawg.HIP";
                        break;
                    case NpcType_BFBB.tubelet_bind:
                        hipFileName = "tubelet.HIP";
                        break;
                    case NpcType_BFBB.tiki_wooden_bind:
                        hipFileName = "tiki_wooden.HIP";
                        break;
                    case NpcType_BFBB.tiki_lovey_dovey_bind:
                        hipFileName = "tiki_floating.HIP";
                        break;
                    case NpcType_BFBB.tiki_thunder_bind:
                        hipFileName = "tiki_thunder.HIP";
                        break;
                    case NpcType_BFBB.tiki_stone_bind:
                        hipFileName = "tiki_stone.HIP";
                        break;
                    case NpcType_BFBB.tiki_shhhh_bind:
                        hipFileName = "tiki_shhh.HIP";
                        break;
                    default:
                        throw new Exception("Invalid VilType");
                }

                string folderName = v.ToString().Contains("tiki") ? "Utility" : "Enemies";
                ProgUnimportHip(folderName, hipFileName);
            }

            return true;
        }

        public bool ImportNumbers()
        {
            ProgImportHip("Utility", "numbers.hip");
            return true;
        }

        public bool RestoreRobotLaugh()
        {
            uint assetID = new AssetID("RSB_laugh_8");
            RemoveAsset(assetID);
            ProgImportHip("Utility", "robot_laugh.HIP");
            return true;
        }

        public IEnumerable<uint> ProgImportHip(string folderName, string fileName)
        {
            var hipFileName = Path.Combine(editorFilesFolder, EditorFilesGameFolderName(Game), EditorFilesPlatformFolderName(Platform), folderName, fileName);
            return Transformer.ImportHip(hipFileName, true);
        }

        private void ProgUnimportHip(string folderName, string fileName)
        {
            var hipFileName = Path.Combine(editorFilesFolder, EditorFilesGameFolderName(Game), EditorFilesPlatformFolderName(Platform), folderName, fileName);
            UnimportHip(hipFileName);
        }

        public void UnimportHip(string hipFileName)
        {
            foreach (var entry in Archive.InspectManifest(hipFileName))
            {
                switch (entry.AssetType.AssetType)
                {
                    case AssetType.CollisionTable:
                    case AssetType.JawDataTable:
                    case AssetType.LODTable:
                    case AssetType.SimpleShadowTable:
                    case AssetType.PipeInfoTable:
                    case AssetType.SoundInfo:
                        continue;
                }

                RemoveIfContains(entry.AssetID);
            }
        }

        public List<AssetPORT> ValidWarps(List<string> toSkip) => assetRepository.Assets.OfType<AssetPORT>().Where(port => !IsWarpToSameLevel(LevelName, port.DestinationLevel) && !PortInToSkip(Game, LevelName, port, toSkip)).ToList();

        public bool ShouldFillWithUnique(List<string> items)
        {
            if (items.Count == 0)
                return true;
            for (int i = 0; i < items.Count; i++)
                if (!string.Equals(items[i], LevelName, StringComparison.OrdinalIgnoreCase))
                    return false;
            return true;
        }

        public bool RandomizePoliceStation(RandomizerSettings settings)
        {
            bool shuffled = false;

            if (settings.Pickups && ContainsAssetWithType(AssetType.Pickup))
                shuffled |= RandomizePickupPositions(false);

            if (settings.Colors)
                shuffled |=
                    ShufflePlaceableColors(settings.brightColors, settings.strongColors) |
                    ShufflePlaceableDynaColors(settings.brightColors, settings.strongColors) |
                    ShuffleLevelModelColors(settings.brightColors, settings.strongColors, settings.VertexColors);

            if (settings.invisibleLevel && ContainsAssetWithType(new AssetKind(AssetType.JSP)))
                shuffled |= MakeLevelInvisible();

            if (settings.invisibleObjects && ContainsAssetWithType(AssetType.SimpleObject))
                shuffled |= MakeObjectsInvisible();

            if (settings.Set_Scale)
            {
                shuffled |= true;
                ArchiveModelTransformer.ApplyScale(this, new Vector3(settings.scaleFactorX, settings.scaleFactorY, settings.scaleFactorZ));
            }

            if (settings.Textures && ContainsAssetWithType(AssetType.Texture))
                shuffled |= RandomizeTextures(settings.Textures_Special);

            if (settings.Sounds && ContainsAssetWithType(AssetType.SoundInfo))
                shuffled |= RandomizeSounds(settings.Mix_Sound_Types);

            return shuffled;
        }

        public void GetMonsterTokens(Dictionary<uint, List<Asset>> tokens)
        {
            if (LevelName == "h003")
                return;

            var models = assetRepository.Assets.OfType<AssetMODL>().Where(a => a.assetName.Contains("token")).ToList();
            foreach (var model in models)
            {
                if (!tokens.ContainsKey(model.assetID))
                    tokens[model.assetID] = new List<Asset>();
                tokens[model.assetID].Add(model);
                var textures = assetRepository.Assets.OfType<AssetRWTX>().Where(a => model.Textures.Any(t => a.assetName.Contains(t)));
                tokens[model.assetID].AddRange(textures);
            }
        }
    }
}