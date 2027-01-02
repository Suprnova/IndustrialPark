using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialPark.Randomizer
{
    public enum RandomizerActMode
    {
        Backup,
        Directory,
        SingleFile
    }

    public class Randomizer
    {
        public static int currVersion = 61;
        public int version = currVersion;
        public string seedText;
        public uint seed;
        public int game;
        public RandomizerSettings settings;

        private static readonly RandomizerDirectoryScanner DirectoryScanner = new();
        private static readonly RandomizerWarpGraphPlanner WarpGraphPlanner = new();
        private static readonly RandomizerSpecialArchivePatcher SpecialArchivePatcher = new();
        private static readonly RandomizerLevelBatchRunner LevelBatchRunner = new();
        private static readonly RandomizerIniBuilder IniBuilder = new();
        private static readonly RandomizerRunSummaryWriter RunSummaryWriter = new();

        private Randomizer()
        {
        }

        public Randomizer(int game)
        {
            this.game = game;
            settings = new RandomizerSettings();
            settings.ResetToDefault(game);
        }

        public void SetSeed(string seed)
        {
            seedText = seed;
            this.seed = uint.TryParse(seed, out uint result) ? result : BKDRHash.Calculate(seed ?? "");
        }

        public void RandomSeed()
        {
            byte[] bytes = new byte[4];
            new Random().NextBytes(bytes);
            seed = BitConverter.ToUInt32(bytes, 0);
            seedText = seed.ToString();
        }

        public string Perform(string backupDir, string destinationDir, IProgressBar progressBar, IRandomizerHost host = null)
        {
            var result = PerformWithResult(backupDir, destinationDir, progressBar, host);
            if (result.Error != null)
                ExceptionDispatchInfo.Capture(result.Error).Throw();

            return result.Message;
        }

        public RandomizerRunResult PerformWithResult(
            string backupDir,
            string destinationDir,
            IProgressBar progressBar,
            IRandomizerHost host = null,
            CancellationToken cancellationToken = default)
        {
            progressBar ??= NullProgressBar.Instance;
            host ??= new HeadlessRandomizerHost();

            INI = null;
            RemoveFiles = null;

            bool previousLegacy = HexUIntTypeConverter.Legacy;
            HexUIntTypeConverter.Legacy = true;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var editorFilesUpdateStatus = host.CheckForUpdatesOnEditorFiles();
                // always returns AlreadyUpToDate, UserDeclined, Downloaded or Error
                switch (editorFilesUpdateStatus)
                {
                    case UpdateStatus.UserDeclined:
                        return RandomizerRunResult.Canceled("Canceled");
                    case UpdateStatus.Error:
                        return RandomizerRunResult.Failed("Error");
                }

                cancellationToken.ThrowIfCancellationRequested();

                var random = new Random((int)this.seed);
                return PerformDirRandomizer(backupDir, destinationDir, progressBar, host, random, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                INI = null;
                RemoveFiles = null;
                return RandomizerRunResult.Canceled("Canceled");
            }
            catch (Exception ex)
            {
                INI = null;
                RemoveFiles = null;
                return RandomizerRunResult.Failed($"Randomization failed: {ex.Message}", ex);
            }
            finally
            {
                HexUIntTypeConverter.Legacy = previousLegacy;
            }
        }

        private RandomizerRunResult PerformDirRandomizer(
            string backupDir,
            string destinationDir,
            IProgressBar progressBar,
            IRandomizerHost host,
            Random random,
            CancellationToken cancellationToken)
        {
            var runSettings = RandomizerRunSettings.From(settings);
            string firstDir = RandomizerPathMapper.ResolveSourceRoot(backupDir, destinationDir);
            List<string> hipPaths = DirectoryScanner.ScanHipPaths(firstDir, runSettings.SkipFiles);

            bool needsPass1Scan = settings.Warps || settings.Include_MonsterTokens || settings.Power_Up_Levels_Scooby;
            int totalSteps = (needsPass1Scan ? hipPaths.Count : 0) + hipPaths.Count * 2 + 4;
            progressBar.SetProgressBar(0, totalSteps, 1);

            GameVersion? detectedGame = null;
            Platform? detectedPlatform = null;
            var unimportManifestCache = new UnimportManifestCache(UnimportManifestLoaderForTesting);
            var importHipCache = new ImportHipCache(ImportHipLoaderForTesting);

            RandomizableArchive OpenHipFile(string hipPath, Func<AssetKind, bool> assetTypeFilter = null)
            {
                var archive = RandomizableArchive.Open(hipPath, new ArchiveOpenOptions
                {
                    Subscriptions = false,
                    Host = host.ArchiveHost,
                    KnownGame = detectedGame,
                    KnownPlatform = detectedPlatform,
                    AssetTypeFilter = assetTypeFilter,
                    ResolveUnknownGame = candidates =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var resolved = host.ResolveUnknownGame(candidates);
                        if (!resolved.HasValue)
                            throw new OperationCanceledException("Game selection was canceled.");
                        detectedGame = resolved;
                        return resolved;
                    },
                    ResolveUnknownPlatform = () =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var resolved = host.ResolveUnknownPlatform();
                        if (!resolved.HasValue)
                            throw new OperationCanceledException("Platform selection was canceled.");
                        detectedPlatform = resolved;
                        return resolved;
                    }
                }, random, host.EditorFilesFolder, unimportManifestCache, importHipCache);
                OnArchiveOpenedForTesting?.Invoke(archive);
                return archive;
            }

            List<string> namesForBoot = settings.bootLevelMode == BootLevelMode.Random
                ? DirectoryScanner.CollectBootLevelNames(hipPaths)
                : new List<string>();

            List<string> toSkip = [.. runSettings.CombinedWarpSkipFiles];
            var pickEntries = new Dictionary<uint, uint>();

            var scoobyPowerups = RandomizerHelper.ScoobyPowerupsFrom(
                !settings.Skip_Slippers_Lampshade,
                settings.Include_MonsterTokens,
                settings.Include_GumSoap_Upgrades);
            HashSet<PickupReference> powerupsFrom = settings.Power_Up_Levels_Scooby ? [.. scoobyPowerups] : null;

            RandomizerWarpGraphPlanner.Pass1ScanResult pass1;
            if (needsPass1Scan)
            {
                pass1 = WarpGraphPlanner.ScanPass1Metadata(
                    hipPaths,
                    settings,
                    runSettings,
                    toSkip,
                    powerupsFrom,
                    DirectoryScanner,
                    OpenHipFile,
                    progressBar,
                    cancellationToken);
                detectedGame = pass1.Game;
                detectedPlatform = pass1.Platform;
            }
            else
            {
                pass1 = new RandomizerWarpGraphPlanner.Pass1ScanResult();
                if (hipPaths.Count > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var (probedGame, probedPlatform) = DirectoryScanner.ProbeGameAndPlatform(hipPaths[0], OpenHipFile);
                    detectedGame = probedGame;
                    detectedPlatform = probedPlatform;
                    pass1.Game = probedGame;
                    pass1.Platform = probedPlatform;
                    if (detectedGame == GameVersion.N100F)
                        pass1.Tokens = new Dictionary<uint, List<AssetHost>>();
                }
            }

            List<uint> powerupsTo = detectedGame != GameVersion.N100F ? null : [.. scoobyPowerups.Select(u => (uint)u)];
            if (detectedGame != GameVersion.N100F)
                powerupsFrom = null;

            IReadOnlyDictionary<string, Dictionary<uint, uint>> plannedScoobyPowerupAssignments = null;
            if (detectedGame == GameVersion.N100F && settings.Power_Up_Levels_Scooby)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var planResult = ScoobyPowerupAssignmentPlanner.Plan(pass1.ScoobyPowerupSlots, powerupsTo, random, cancellationToken);
                if (!planResult.IsSuccess)
                {
                    host.ReportDiagnostic(planResult.FailureDiagnostic);
                    INI = null;
                    RemoveFiles = null;
                    return RandomizerRunResult.Failed(planResult.FailureDiagnostic.Message);
                }

                plannedScoobyPowerupAssignments = planResult.AssignmentsByArchive;
            }

            SpecialArchivePatcher.PatchAll(
                backupDir,
                destinationDir,
                settings,
                runSettings,
                detectedGame,
                pickEntries,
                OpenHipFile,
                progressBar,
                cancellationToken);

            var batchResult = LevelBatchRunner.RunBatch(
                hipPaths,
                backupDir,
                destinationDir,
                settings,
                runSettings,
                detectedGame,
                toSkip,
                pass1.WarpNames,
                pass1.UniqueWarpNames,
                pass1.MarkerNames,
                powerupsFrom,
                powerupsTo,
                pass1.Tokens,
                pickEntries,
                pass1.PrecomputedScoobyPickupPositions,
                plannedScoobyPowerupAssignments,
                DirectoryScanner,
                OpenHipFile,
                progressBar,
                host,
                cancellationToken);

            RemoveFiles = string.Join("\n", batchResult.ImportedRelativeHops);
            INI = IniBuilder.BuildIni(settings, namesForBoot, detectedGame ?? GameVersion.BFBB, random, runSettings.UnlockCharacters);

            bool hasWarpLog = batchResult.WarpRandomizerOutput.Count != 0;
            if (hasWarpLog)
                RandomizerWarpGraphPlanner.WriteWarpLog(batchResult.WarpRandomizerOutput, destinationDir);

            progressBar.PerformStep();

            string summary = RunSummaryWriter.WriteSummaryAndGetMessage(this, destinationDir, hasWarpLog);
            return RandomizerRunResult.Success(summary, INI, RemoveFiles);
        }

        [JsonIgnore]
        internal Action<RandomizableArchive> OnArchiveOpenedForTesting { get; set; }

        [JsonIgnore]
        internal Func<string, IReadOnlyList<AssetManifestEntry>> UnimportManifestLoaderForTesting { get; set; }

        [JsonIgnore]
        internal Func<string, GameVersion?, ArchiveContainer> ImportHipLoaderForTesting { get; set; }

        [JsonIgnore]
        public string INI { get; private set; }

        [JsonIgnore]
        public string RemoveFiles { get; private set; }
    }
}
