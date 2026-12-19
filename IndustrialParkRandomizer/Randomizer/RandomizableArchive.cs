using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Threading;
using NumericsVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Randomizer
{
    public partial class RandomizableArchive : Archive
    {
        private readonly Random random;
        private readonly string editorFilesFolder;
        private readonly UnimportManifestCache unimportManifestCache;

        private readonly IRandomizerArchiveContext context;
        private readonly RandomizerHipImportService hipImportService;
        private readonly GameplayRandomizerPass gameplayPass;
        private readonly EntityVisualRandomizerPass entityVisualPass;
        private readonly VillainAndEnemyPass villainAndEnemyPass;
        private readonly GateAndCutscenePass gateAndCutscenePass;
        private readonly MusicPlaylistPass musicPlaylistPass;
        private readonly ScoobyProgressionPass scoobyProgressionPass;
        private readonly MediaAndModelRandomizerPass mediaAndModelPass;
        private readonly WarpRandomizerPass warpPass;

        private RandomizableArchive(
            ArchiveLoadContext loadContext,
            Random random,
            string editorFilesFolder,
            UnimportManifestCache unimportManifestCache,
            out List<AssetError> errors) : base(loadContext, out errors)
        {
            this.random = random ?? new Random();
            this.editorFilesFolder = string.IsNullOrEmpty(editorFilesFolder)
                ? AutomaticUpdater.editorFilesFolder
                : editorFilesFolder;
            this.unimportManifestCache = unimportManifestCache;
            layerRepository.AutoLayers = true;
            layerRepository.ClearLayers();

            context = new RandomizableArchiveContextAdapter(this);
            hipImportService = new RandomizerHipImportService(context);
            gameplayPass = new GameplayRandomizerPass(context);
            entityVisualPass = new EntityVisualRandomizerPass(context);
            villainAndEnemyPass = new VillainAndEnemyPass(context, hipImportService);
            gateAndCutscenePass = new GateAndCutscenePass(context);
            musicPlaylistPass = new MusicPlaylistPass(context);
            scoobyProgressionPass = new ScoobyProgressionPass(context, hipImportService);
            mediaAndModelPass = new MediaAndModelRandomizerPass(context);
            warpPass = new WarpRandomizerPass(context);
        }

        public static new RandomizableArchive Open(string path, ArchiveOpenOptions options = null)
            => Open(path, options, random: null, editorFilesFolder: null);

        public static RandomizableArchive Open(string path, ArchiveOpenOptions options, Random random, string editorFilesFolder = null)
            => Open(path, options, random, editorFilesFolder, unimportManifestCache: null);

        internal static RandomizableArchive Open(
            string path,
            ArchiveOpenOptions options,
            Random random,
            string editorFilesFolder,
            UnimportManifestCache unimportManifestCache)
        {
            var result = Open(path, options, (ArchiveLoadContext context, out List<AssetError> errors) =>
                new RandomizableArchive(context, random, editorFilesFolder, unimportManifestCache, out errors));
            return (RandomizableArchive)result.Archive;
        }

        public bool Randomize(RandomizerSettings settings)
        {
            if (Game == GameVersion.BFBB && LevelName == "hb09")
                return RandomizePoliceStation(settings);

            bool shuffled = false;

            if (settings.Timers)
                shuffled |= gameplayPass.RandomizeTimers(settings.timerMin, settings.timerMax);

            if (settings.Texture_Animations)
                shuffled |= gameplayPass.RandomizeSurfs(settings.surfMin, settings.surfMax);

            if (settings.disableFlythroughs)
                shuffled |= gameplayPass.DisableFlys();

            if (settings.Disco_Floors && ContainsAssetWithType(AssetType.DiscoFloor))
                shuffled |= gameplayPass.RandomizeDisco();

            if (settings.BoulderSettings && ContainsAssetWithType(AssetType.Boulder))
                shuffled |= gameplayPass.RandomizeBoulderSettings(settings);

            if (Game != GameVersion.N100F && settings.Pickups && ContainsAssetWithType(AssetType.Pickup))
                shuffled |= gameplayPass.RandomizePickupPositions(settings.Skip_Springs);

            if (Game == GameVersion.N100F && settings.Food && ContainsAssetWithType(AssetType.Pickup))
                shuffled |= gameplayPass.RandomizeFood();

            if (Game == GameVersion.N100F && settings.SnackGates && ContainsAssetWithType(AssetType.Pickup))
                shuffled |= gameplayPass.RandomizeSnackGates(settings.snackReqMin, settings.snackReqMax);

            shuffled |= villainAndEnemyPass.RandomizeTikisCrates(settings);

            shuffled |= villainAndEnemyPass.RandomizeEnemies(settings);

            if (settings.MovePoint_Radius && ContainsAssetWithType(AssetType.MovePoint))
                shuffled |= gameplayPass.RandomizeMovePointRadius(settings);

            if ((Game == GameVersion.BFBB || Game.IsIncrediblesOrTssm()) && (settings.Markers || settings.Pointers))
                shuffled |= gameplayPass.ShufflePositionAssets(
                    settings.Markers,
                    settings.Pointers,
                    settings.Teleport_Box_Positions);

            if (settings.Cameras && ContainsAssetWithType(AssetType.Camera))
                shuffled |= gameplayPass.ShuffleCameras();

            bool shinyNumbers = false;
            bool spatNumbers = false;

            if (Game == GameVersion.BFBB && settings.Shiny_Object_Gates && ContainsAssetWithType(AssetType.Conditional))
                shuffled |= gateAndCutscenePass.ShuffleShinyGates(settings, out shinyNumbers);

            if (Game == GameVersion.BFBB)
                if ((settings.spatReqChum != 75 || settings.Spatula_Gates) && ContainsAssetWithType(AssetType.Conditional))
                    shuffled |= gateAndCutscenePass.ShuffleSpatulaGates(settings.Spatula_Gates, settings, out spatNumbers);

            if (Game.IsIncrediblesOrTssm() && settings.CombatArenaCounts && ContainsAssetWithType(AssetType.Counter))
                shuffled |= gameplayPass.ShuffleCombatArenas(settings.combatMin, settings.combatMax);

            if (settings.PlatformSpeed && (ContainsAssetWithType(AssetType.Platform) || ContainsAssetWithType(AssetType.Pendulum)))
                shuffled |= entityVisualPass.ShufflePlatSpeeds(settings);

            if (shinyNumbers || spatNumbers)
                ImportNumbers();

            if (settings.Scale_Of_Things)
                shuffled |= entityVisualPass.ShuffleScales(settings);

            if (settings.RingSizes && ContainsAssetWithType(DynamicKind.Ring))
                shuffled |= entityVisualPass.ShuffleRingScales(settings);

            if (settings.FloatingBlockChallenge && Game.IsIncrediblesOrTssm() && ContainsAssetWithType(AssetType.Platform))
                shuffled |= entityVisualPass.ShuffleFloatingBlocks();

            if (settings.Colors)
                shuffled |=
                    entityVisualPass.ShufflePlaceableColors(settings.brightColors, settings.strongColors) |
                    entityVisualPass.ShufflePlaceableDynaColors(settings.brightColors, settings.strongColors) |
                    mediaAndModelPass.ShuffleLevelModelColors(settings.brightColors, settings.strongColors, settings.VertexColors);

            if (Game == GameVersion.BFBB && settings.PlayerCharacters && ContainsAssetWithType(DynamicKind.BusStop))
                shuffled |= gameplayPass.ShuffleBusStops();

            if (settings.Music)
                shuffled |= musicPlaylistPass.RandomizePlaylistLocal();

            if (Game == GameVersion.BFBB && settings.disableCutscenes)
                shuffled |= gateAndCutscenePass.DisableCutscenes();

            if (Game.IsIncrediblesOrTssm() && settings.disableCutscenes)
                shuffled |= gateAndCutscenePass.DisableCutscenesMovie();

            if (settings.openTeleportBoxes && ContainsAssetWithType(DynamicKind.Teleport))
                shuffled |= gateAndCutscenePass.OpenTeleportBoxes();

            if (settings.invisibleLevel && ContainsAssetWithType(new AssetKind(AssetType.JSP)))
                shuffled |= mediaAndModelPass.MakeLevelInvisible();

            if (settings.invisibleObjects && ContainsAssetWithType(AssetType.SimpleObject))
                shuffled |= entityVisualPass.MakeObjectsInvisible();

            if (settings.Set_Scale)
            {
                shuffled |= true;
                ArchiveModelTransformer.ApplyScale(this, new Vector3(settings.scaleFactorX, settings.scaleFactorY, settings.scaleFactorZ));
            }

            if (settings.Textures && ContainsAssetWithType(AssetType.Texture))
                shuffled |= mediaAndModelPass.RandomizeTextures(settings.Textures_Special);

            if (settings.Sounds && ContainsAssetWithType(AssetType.SoundInfo))
                shuffled |= mediaAndModelPass.RandomizeSounds(settings.Mix_Sound_Types);

            return shuffled;
        }

        public bool RandomizePoliceStation(RandomizerSettings settings)
        {
            bool shuffled = false;

            if (settings.Pickups && ContainsAssetWithType(AssetType.Pickup))
                shuffled |= gameplayPass.RandomizePickupPositions(false);

            if (settings.Colors)
                shuffled |=
                    entityVisualPass.ShufflePlaceableColors(settings.brightColors, settings.strongColors) |
                    entityVisualPass.ShufflePlaceableDynaColors(settings.brightColors, settings.strongColors) |
                    mediaAndModelPass.ShuffleLevelModelColors(settings.brightColors, settings.strongColors, settings.VertexColors);

            if (settings.invisibleLevel && ContainsAssetWithType(new AssetKind(AssetType.JSP)))
                shuffled |= mediaAndModelPass.MakeLevelInvisible();

            if (settings.invisibleObjects && ContainsAssetWithType(AssetType.SimpleObject))
                shuffled |= entityVisualPass.MakeObjectsInvisible();

            if (settings.Set_Scale)
            {
                shuffled |= true;
                ArchiveModelTransformer.ApplyScale(this, new Vector3(settings.scaleFactorX, settings.scaleFactorY, settings.scaleFactorZ));
            }

            if (settings.Textures && ContainsAssetWithType(AssetType.Texture))
                shuffled |= mediaAndModelPass.RandomizeTextures(settings.Textures_Special);

            if (settings.Sounds && ContainsAssetWithType(AssetType.SoundInfo))
                shuffled |= mediaAndModelPass.RandomizeSounds(settings.Mix_Sound_Types);

            return shuffled;
        }

        public bool RandomizePickupPositions(bool skipSprings) => gameplayPass.RandomizePickupPositions(skipSprings);
        internal Dictionary<uint, NumericsVector3> PlanScoobyPickupPositions(bool skipSprings, CancellationToken cancellationToken = default) => gameplayPass.PlanScoobyPickupPositions(skipSprings, cancellationToken);
        internal bool ApplyScoobyPickupPositions(IReadOnlyDictionary<uint, NumericsVector3> plannedPositions, CancellationToken cancellationToken = default) => gameplayPass.ApplyScoobyPickupPositions(plannedPositions, cancellationToken);
        public bool RandomizeFood() => gameplayPass.RandomizeFood();
        public bool RandomizePlayerOnSpawn() => villainAndEnemyPass.RandomizePlayerOnSpawn();

        public bool MultiplyLODT(float mult) => entityVisualPass.MultiplyLODT(mult);
        public bool WidescreenMenu() => entityVisualPass.WidescreenMenu();

        public List<string> GetWarpNames(List<string> toSkip) => warpPass.GetWarpNames(toSkip);
        public bool SetWarpNames(
            List<string> toSkip,
            ref List<string> warpNames,
            ref List<(string, string, string)> warpRandomizerOutput,
            HashSet<string> unique,
            ref Dictionary<string, List<string>> markerNames) =>
            warpPass.SetWarpNames(toSkip, ref warpNames, ref warpRandomizerOutput, unique, ref markerNames);
        public bool ShouldFillWithUnique(List<string> items) => warpPass.ShouldFillWithUnique(items);

        public HashSet<NpcType_BFBB> GetEnemyTypes() => villainAndEnemyPass.GetEnemyTypes();

        public bool FixTreedome() => gateAndCutscenePass.FixTreedome();
        public bool KillFinalBossCutscenes() => gateAndCutscenePass.KillFinalBossCutscenes();

        public bool RandomizePlaylistLocal() => musicPlaylistPass.RandomizePlaylistLocal();
        public bool RandomizePlaylist() => musicPlaylistPass.RandomizePlaylist();

        internal void CollectScoobyPowerupSlots(HashSet<PickupReference> powerupsFrom, IReadOnlyDictionary<uint, NumericsVector3> plannedPositions, List<ScoobyPowerupSlot> destination, CancellationToken cancellationToken = default) => scoobyProgressionPass.CollectScoobyPowerupSlots(powerupsFrom, plannedPositions, destination, cancellationToken);
        public void GetPickEntries(Dictionary<uint, uint> pickEntries) => scoobyProgressionPass.GetPickEntries(pickEntries);
        public bool RandomizePowerupLevels(HashSet<PickupReference> powerupsFrom, List<uint> powerupsTo, bool createBossHints, Dictionary<uint, List<AssetHost>> tokens, Dictionary<uint, uint> pickEntries) => scoobyProgressionPass.RandomizePowerupLevels(powerupsFrom, powerupsTo, createBossHints, tokens, pickEntries);
        public bool RandomizePowerupLevels(HashSet<PickupReference> powerupsFrom, List<uint> powerupsTo, bool createBossHints, Dictionary<uint, List<AssetHost>> tokens, Dictionary<uint, uint> pickEntries, IReadOnlyDictionary<uint, uint> plannedAssignments = null, CancellationToken cancellationToken = default) => scoobyProgressionPass.RandomizePowerupLevels(powerupsFrom, powerupsTo, createBossHints, tokens, pickEntries, plannedAssignments, cancellationToken);
        public bool UnlockGroundskeeper() => scoobyProgressionPass.UnlockGroundskeeper();
        public bool UnlockCellar1Door() => scoobyProgressionPass.UnlockCellar1Door();
        public bool Hedge1_UnlockGate() => scoobyProgressionPass.Hedge1_UnlockGate();
        public bool Aghast1_PlungersOnDeck() => scoobyProgressionPass.Aghast1_PlungersOnDeck();
        public bool Wreck1_Softlock() => scoobyProgressionPass.Wreck1_Softlock();
        public void AddWarpGateToRedbeard() => scoobyProgressionPass.AddWarpGateToRedbeard();
        public void AddWarpGateToDontLookDown2() => scoobyProgressionPass.AddWarpGateToDontLookDown2();

        public bool RandomizeSounds(bool mixTypes, bool scoobyBoot = false, bool limited = false) => mediaAndModelPass.RandomizeSounds(mixTypes, scoobyBoot, limited);
        internal bool RandomizeSoundInfoLegacyFallback(AssetHost host, bool mixTypes, bool scoobyBoot, bool limited, List<AssetHost> modifiedHosts) => mediaAndModelPass.RandomizeSoundInfoLegacyFallback(host, mixTypes, scoobyBoot, limited, modifiedHosts);
        internal bool ShuffleLevelModelMaterialColors(bool brightColors, bool strongColors) => mediaAndModelPass.ShuffleLevelModelMaterialColors(brightColors, strongColors);
        internal static bool TryApplyMaterialColorsToRwModel(byte[] data, Func<NumericsVector3> nextColorVector, out byte[] updatedData) => MediaAndModelRandomizerPass.TryApplyMaterialColorsToRwModel(data, nextColorVector, out updatedData);
        internal static bool TryApplyMaterialColorsToRwModel(byte[] data, Func<NumericsVector3> nextColorVector, Func<byte[], (RWSection[] Sections, int RenderWareVersion)> parseModel, out byte[] updatedData) => MediaAndModelRandomizerPass.TryApplyMaterialColorsToRwModel(data, nextColorVector, parseModel, out updatedData);
        public void GetMonsterTokens(Dictionary<uint, List<AssetHost>> tokens) => mediaAndModelPass.GetMonsterTokens(tokens);

        public void ImportNpcFile(NpcType_BFBB npcType) => hipImportService.ImportNpcFile(npcType);
        public void ImportCrateType(EnemySupplyCrateType v, bool unimport) => hipImportService.ImportCrateType(v, unimport);
        public void ImportDynaEnemyTypes(EnemyStandardType v, bool unimport) => hipImportService.ImportDynaEnemyTypes(v, unimport);
        public bool ImportCharacters() => hipImportService.ImportCharacters();
        public bool UnimportCharacters() => hipImportService.UnimportCharacters();
        public bool UnimportEnemies(HashSet<NpcType_BFBB> enemyVils) => hipImportService.UnimportEnemies(enemyVils);
        public bool ImportNumbers() => hipImportService.ImportNumbers();
        public bool RestoreRobotLaugh() => hipImportService.RestoreRobotLaugh();
        public IEnumerable<uint> ProgImportHip(string folderName, string fileName) => hipImportService.ProgImportHip(folderName, fileName);
        public void UnimportHip(string hipFileName) => hipImportService.UnimportHip(hipFileName);
    }
}
