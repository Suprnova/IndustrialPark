using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;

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

        private static readonly Func<AssetKind, bool> MetadataOnlyFilter = static _ => false;
        private static readonly Func<AssetKind, bool> Pass1WarpsOnlyFilter = static kind => kind.AssetType == AssetType.Portal;
        private static readonly Func<AssetKind, bool> Pass1TokensOnlyFilter = static kind =>
            kind.AssetType == AssetType.Model || kind.AssetType == AssetType.Texture;
        private static readonly Func<AssetKind, bool> Pass1PickupsOnlyFilter = static kind => kind.AssetType == AssetType.Pickup;
        private static readonly Func<AssetKind, bool> Pass1WarpsAndTokensFilter = static kind =>
            kind.AssetType == AssetType.Portal ||
            kind.AssetType == AssetType.Model ||
            kind.AssetType == AssetType.Texture;
        private static readonly Func<AssetKind, bool> Pass1WarpsAndPickupsFilter = static kind =>
            kind.AssetType == AssetType.Portal ||
            kind.AssetType == AssetType.Pickup;
        private static readonly Func<AssetKind, bool> Pass1TokensAndPickupsFilter = static kind =>
            kind.AssetType == AssetType.Model ||
            kind.AssetType == AssetType.Texture ||
            kind.AssetType == AssetType.Pickup;
        private static readonly Func<AssetKind, bool> Pass1WarpsTokensAndPickupsFilter = static kind =>
            kind.AssetType == AssetType.Portal ||
            kind.AssetType == AssetType.Model ||
            kind.AssetType == AssetType.Texture ||
            kind.AssetType == AssetType.Pickup;

        private RandomizerRunResult PerformDirRandomizer(string backupDir, string destinationDir, IProgressBar progressBar, IRandomizerHost host, Random random, CancellationToken cancellationToken)
        {
            var runSettings = RandomizerRunSettings.From(settings);

            string firstDir = RandomizerPathMapper.ResolveSourceRoot(backupDir, destinationDir);
            List<string> hipPaths = new List<string>();
            foreach (string dir in Directory.GetDirectories(firstDir))
                foreach (string hipPath in Directory.GetFiles(dir))
                {
                    if (Path.GetExtension(hipPath).ToLower() != ".hip" || FileInFirstBox(hipPath, runSettings.SkipFiles) || Path.GetFileNameWithoutExtension(hipPath).ToLower().Contains("us"))
                        continue;
                    hipPaths.Add(hipPath);
                }

            bool needsPass1Scan = settings.Warps || settings.Include_MonsterTokens || settings.Power_Up_Levels_Scooby;
            int totalSteps = (needsPass1Scan ? hipPaths.Count : 0) + hipPaths.Count * 2 + 4;
            progressBar.SetProgressBar(0, totalSteps, 1);

            List<string> warpNames = new List<string>(); // Names of all warps in the game for the Warps randomizer
            Dictionary<string, List<string>> markerNames = new Dictionary<string, List<string>>(); // Names of all markers which can be warp destinations
            List<string> namesForBoot = new List<string>(); // Names of all levels in the game for sb.ini boot level randomizer

            GameVersion? game = null;
            Platform? scoobyPlatform = null;

            List<string> toSkip = [.. runSettings.CombinedWarpSkipFiles]; // Uses these to skip warps that shouldn't be randomized

            Dictionary<uint, List<AssetHost>> tokens = null;
            var pickEntries = new Dictionary<uint, uint>();

            var scoobyPowerups = RandomizerHelper.ScoobyPowerupsFrom(
                !settings.Skip_Slippers_Lampshade,
                settings.Include_MonsterTokens,
                settings.Include_GumSoap_Upgrades);
            HashSet<PickupReference> powerupsFrom = settings.Power_Up_Levels_Scooby ? [.. scoobyPowerups] : null;
            List<ScoobyPowerupSlot> scoobyPowerupSlots = settings.Power_Up_Levels_Scooby ? new List<ScoobyPowerupSlot>() : null;
            Dictionary<string, Dictionary<uint, System.Numerics.Vector3>> precomputedScoobyPickupPositions =
                settings.Power_Up_Levels_Scooby && settings.Pickups
                    ? new Dictionary<string, Dictionary<uint, System.Numerics.Vector3>>(StringComparer.OrdinalIgnoreCase)
                    : null;

            var unimportManifestCache = new UnimportManifestCache(UnimportManifestLoaderForTesting);

            RandomizableArchive OpenHipFile(string hipPath, Func<AssetKind, bool> assetTypeFilter = null)
            {
                var archive = RandomizableArchive.Open(hipPath, new ArchiveOpenOptions
                {
                    Subscriptions = false,
                    Host = host.ArchiveHost,
                    KnownGame = game,
                    KnownPlatform = scoobyPlatform,
                    AssetTypeFilter = assetTypeFilter,
                    ResolveUnknownGame = candidates =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var resolved = host.ResolveUnknownGame(candidates);
                        if (!resolved.HasValue)
                            throw new OperationCanceledException("Game selection was canceled.");
                        game = resolved;
                        return resolved;
                    },
                    ResolveUnknownPlatform = () =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var resolved = host.ResolveUnknownPlatform();
                        if (!resolved.HasValue)
                            throw new OperationCanceledException("Platform selection was canceled.");
                        scoobyPlatform = resolved;
                        return resolved;
                    }
                }, random, host.EditorFilesFolder, unimportManifestCache);
                OnArchiveOpenedForTesting?.Invoke(archive);
                return archive;
            }

            if (settings.bootLevelMode == BootLevelMode.Random)
            {
                foreach (string hipPath in hipPaths)
                {
                    string levelName = Path.GetFileNameWithoutExtension(hipPath).ToLower();
                    if (!namesForBoot.Contains(levelName))
                        namesForBoot.Add(levelName);
                }
            }

            if (needsPass1Scan)
            {
                bool platformVerified = false; // Not all game/platform combinations support all methods

                // Stream each level archive once to collect cross-level warp/token metadata without retaining whole archives
                foreach (string hipPath in hipPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(hipPath);
                    string levelName = fileNameWithoutExtension.ToLower();
                    bool needsWarps = settings.Warps && !FileInSecondBox(hipPath, runSettings.SkipFilesWarps);
                    bool needsTokens = settings.Include_MonsterTokens && (!platformVerified || game == GameVersion.N100F) && levelName != "h003";
                    bool needsScoobyPowerups = settings.Power_Up_Levels_Scooby && (!platformVerified || game == GameVersion.N100F) && levelName != "s005";

                    if (!needsWarps && !needsTokens && !needsScoobyPowerups && platformVerified)
                    {
                        progressBar.PerformStep($" | Skipping {fileNameWithoutExtension}...");
                        continue;
                    }

                    Func<AssetKind, bool> pass1Filter = (needsWarps, needsTokens, needsScoobyPowerups) switch
                    {
                        (true, true, true) => Pass1WarpsTokensAndPickupsFilter,
                        (true, true, false) => Pass1WarpsAndTokensFilter,
                        (true, false, true) => Pass1WarpsAndPickupsFilter,
                        (true, false, false) => Pass1WarpsOnlyFilter,
                        (false, true, true) => Pass1TokensAndPickupsFilter,
                        (false, true, false) => Pass1TokensOnlyFilter,
                        (false, false, true) => Pass1PickupsOnlyFilter,
                        (false, false, false) => MetadataOnlyFilter
                    };

                    using var hip = OpenHipFile(hipPath, pass1Filter);

                    progressBar.PerformStep($" | Opening {Path.GetFileNameWithoutExtension(hip.CurrentFilePath)}...");

                    // Verifies if game/platform combination is ok, also checks for EditorFiles in case it needs those
                    if (!platformVerified)
                    {
                        game = hip.Game;
                        scoobyPlatform = hip.Platform;
                        platformVerified = true;
                        if (game == GameVersion.N100F)
                            tokens = new Dictionary<uint, List<AssetHost>>();
                    }

                    if (needsWarps)
                    {
                        warpNames.AddRange(hip.GetWarpNames(toSkip));
                        var localMarkerNames =
                            game == GameVersion.BFBB ? RandomizerHelper.GetMarkerNamesBfbb(levelName) :
                            game == GameVersion.N100F ? RandomizerHelper.GetMarkerNamesScooby(levelName) :
                            [];
                        if (localMarkerNames.Length != 0)
                        {
                            if (!markerNames.ContainsKey(levelName))
                                markerNames[levelName] = [];
                            markerNames[levelName].AddRange(localMarkerNames);
                        }
                    }

                    if (needsTokens)
                        hip.GetMonsterTokens(tokens);

                    if (needsScoobyPowerups && game == GameVersion.N100F)
                    {
                        Dictionary<uint, System.Numerics.Vector3> plannedPositions = null;
                        if (precomputedScoobyPickupPositions != null)
                        {
                            plannedPositions = hip.PlanScoobyPickupPositions(settings.Skip_Springs, cancellationToken);
                            if (plannedPositions != null)
                                precomputedScoobyPickupPositions[hipPath] = plannedPositions;
                        }

                        hip.CollectScoobyPowerupSlots(powerupsFrom, plannedPositions, scoobyPowerupSlots, cancellationToken);
                    }
                }
            }
            else if (hipPaths.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var probe = OpenHipFile(hipPaths[0], MetadataOnlyFilter);
                game = probe.Game;
                scoobyPlatform = probe.Platform;
                if (game == GameVersion.N100F)
                    tokens = new Dictionary<uint, List<AssetHost>>();
            }

            List<uint> powerupsTo = game != GameVersion.N100F ? null : [.. scoobyPowerups.Select(u => (uint)u)];
            if (game != GameVersion.N100F)
                powerupsFrom = null;

            IReadOnlyDictionary<string, Dictionary<uint, uint>> plannedScoobyPowerupAssignments = null;
            if (game == GameVersion.N100F && settings.Power_Up_Levels_Scooby)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var planResult = ScoobyPowerupAssignmentPlanner.Plan(scoobyPowerupSlots, powerupsTo, random, cancellationToken);
                if (!planResult.IsSuccess)
                {
                    host.ReportDiagnostic(planResult.FailureDiagnostic);
                    INI = null;
                    RemoveFiles = null;
                    return RandomizerRunResult.Failed(planResult.FailureDiagnostic.Message);
                }

                plannedScoobyPowerupAssignments = planResult.AssignmentsByArchive;
            }

            HashSet<string> uniqueWarpNames = new HashSet<string>();
            if (settings.Warps)
            {
                foreach (string s in warpNames)
                    uniqueWarpNames.Add(s);
                warpNames.Clear();
                warpNames.AddRange(uniqueWarpNames.OrderBy(w => w));
            }

            progressBar.PerformStep(" | Patching boot.hip...");

            // Perform things on boot.hip
            string bootPath = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "boot.hip");

            if (File.Exists(bootPath))
            {
                using var boot = OpenHipFile(bootPath);
                boot.GetPickEntries(pickEntries);

                bool shouldSave = false;

                if (settings.Music)
                {
                    if (game == GameVersion.N100F)
                        shouldSave |= boot.RandomizeSounds(false, true);
                    else
                        shouldSave |= boot.RandomizePlaylist();
                }

                if (settings.bootHipLodtMulti)
                    shouldSave |= boot.MultiplyLODT(settings.lodtValue);

                if (runSettings.UnlockCharacters)
                {
                    boot.ProgImportHip("Utility", "patrick.hip");
                    boot.ProgImportHip("Utility", "sandy.hip");
                    shouldSave = true;
                }

                if (settings.RandomCharacters)
                    shouldSave |= boot.RandomizePlayerOnSpawn();

                if (game == GameVersion.BFBB && settings.Textures)
                {
                    boot.RemoveAsset(new AssetID("tiki_wooden.RW3"));
                    shouldSave = true;
                }

                if (settings.PlayerSounds)
                {
                    shouldSave |= boot.RandomizeSounds(false, limited: true);
                }

                if (shouldSave)
                {
                    var destPath = RandomizerPathMapper.MapToDestination(backupDir, destinationDir, boot.CurrentFilePath);
                    var destDir = Path.GetDirectoryName(destPath);
                    if (!Directory.Exists(destDir))
                        Directory.CreateDirectory(destDir);
                    boot.Save(destPath);
                }
            }

            if (settings.PlayerSounds)
            {
                // Randomize sppa
                string sppaPath = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "sp", "sppa.hop");
                if (File.Exists(sppaPath))
                {
                    using var sppa = OpenHipFile(sppaPath);

                    sppa.RandomizeSounds(false, limited: true);

                    var destPath = RandomizerPathMapper.MapToDestination(backupDir, destinationDir, sppa.CurrentFilePath);
                    var destDir = Path.GetDirectoryName(destPath);
                    if (!Directory.Exists(destDir))
                        Directory.CreateDirectory(destDir);
                    sppa.Save(destPath);
                }

                // Randomize spsb
                string spsbPath = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "sp", "spsb.hop");
                if (File.Exists(spsbPath))
                {
                    using var spsb = OpenHipFile(spsbPath);

                    spsb.RandomizeSounds(false, limited: true);

                    var destPath = RandomizerPathMapper.MapToDestination(backupDir, destinationDir, spsb.CurrentFilePath);
                    var destDir = Path.GetDirectoryName(destPath);
                    if (!Directory.Exists(destDir))
                        Directory.CreateDirectory(destDir);
                    spsb.Save(destPath);
                }

                // Randomize spsc
                string spscPath = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "sp", "spsc.hop");
                if (File.Exists(spscPath))
                {
                    using var spsc = OpenHipFile(spscPath);

                    spsc.RandomizeSounds(false, limited: true);

                    var destPath = RandomizerPathMapper.MapToDestination(backupDir, destinationDir, spsc.CurrentFilePath);
                    var destDir = Path.GetDirectoryName(destPath);
                    if (!Directory.Exists(destDir))
                        Directory.CreateDirectory(destDir);
                    spsc.Save(destPath);
                }
            }

            progressBar.PerformStep(" | Patching mnu5.hip...");

            if (settings.restoreRobotLaugh || settings.PlayerSounds)
            {
                string mnu5path = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "mn", "mnu5.hip");
                if (File.Exists(mnu5path))
                {
                    using var mnu5 = OpenHipFile(mnu5path);

                    if (settings.restoreRobotLaugh)
                        mnu5.RestoreRobotLaugh();

                    if (settings.PlayerSounds)
                        mnu5.RandomizeSounds(false, limited: true);

                    var destPath = RandomizerPathMapper.MapToDestination(backupDir, destinationDir, mnu5.CurrentFilePath);
                    var destDir = Path.GetDirectoryName(destPath);
                    if (!Directory.Exists(destDir))
                        Directory.CreateDirectory(destDir);
                    mnu5.Save(destPath);
                }
            }

            progressBar.PerformStep(" | Patching mnu4.hip...");

            if (settings.widescreen || settings.PlayerSounds)
            {
                string mnu4path = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "mn", "mnu4.hip");
                if (File.Exists(mnu4path))
                {
                    using var mnu4 = OpenHipFile(mnu4path);

                    if (settings.widescreen)
                        mnu4.WidescreenMenu();

                    if (settings.PlayerSounds)
                        mnu4.RandomizeSounds(false, limited: true);

                    var destPath = RandomizerPathMapper.MapToDestination(backupDir, destinationDir, mnu4.CurrentFilePath);
                    var destDir = Path.GetDirectoryName(destPath);
                    if (!Directory.Exists(destDir))
                        Directory.CreateDirectory(destDir);
                    mnu4.Save(destPath);
                }
            }

            // Randomize level files now

            List<(string, string, string)> warpRandomizerOutput = new List<(string, string, string)>();

            var hops = new List<string>();
            bool isInPlace = RandomizerPathMapper.IsInPlace(backupDir, destinationDir);

            foreach (string hipPath in hipPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var hip = OpenHipFile(hipPath);

                progressBar.PerformStep($" | Randomizing {Path.GetFileNameWithoutExtension(hip.CurrentFilePath)}...");

                string hopPath = Path.ChangeExtension(hipPath, ".HOP");

                if (File.Exists(hopPath))
                {
                    hip.Transformer.ImportHip(hopPath, true, knownGame: hip.Game);
                    hops.Add(RandomizerPathMapper.GetRelativePathFromSource(backupDir, destinationDir, hopPath));
                }

                if (runSettings.UnlockCharacters)
                {
                    hip.UnimportCharacters();
                    hip.FixTreedome();
                }
                if (game == GameVersion.BFBB && (runSettings.UnlockCharacters || settings.disableCutscenes))
                    hip.KillFinalBossCutscenes();
                if (settings.Warps && !FileInSecondBox(hip.CurrentFilePath, runSettings.SkipFilesWarps))
                    hip.SetWarpNames(toSkip, ref warpNames, ref warpRandomizerOutput, uniqueWarpNames, ref markerNames);

                if (game == GameVersion.N100F)
                {
                    if (settings.Hedge1_UnlockGate)
                        hip.Hedge1_UnlockGate();
                    if (settings.Wreck1_Softlock)
                        hip.Wreck1_Softlock();
                    if (settings.Aghast1_PlungersWork)
                        hip.Aghast1_PlungersOnDeck();
                    if (settings.Cellar1_UnlockDoor)
                        hip.UnlockCellar1Door();
                    if (settings.Unlock_Groundskeeper)
                        hip.UnlockGroundskeeper();

                    if (settings.Pickups) // scooby pickup positions should be before power ups
                    {
                        if (precomputedScoobyPickupPositions != null &&
                            precomputedScoobyPickupPositions.TryGetValue(hipPath, out var plannedPositions))
                        {
                            hip.ApplyScoobyPickupPositions(plannedPositions, cancellationToken);
                        }
                        else
                        {
                            hip.RandomizePickupPositions(settings.Skip_Springs);
                        }
                    }
                    if (settings.Power_Up_Levels_Scooby)
                    {
                        Dictionary<uint, uint> archiveAssignments = null;
                        plannedScoobyPowerupAssignments?.TryGetValue(hipPath, out archiveAssignments);
                        hip.RandomizePowerupLevels(
                            powerupsFrom,
                            powerupsTo,
                            settings.Power_Up_Levels_Scooby_Hints,
                            tokens,
                            pickEntries,
                            archiveAssignments,
                            cancellationToken);
                    }

                    if (settings.DontLookDown_Softlock)
                        hip.AddWarpGateToDontLookDown2();
                    if (settings.Redbeard_Softlock)
                        hip.AddWarpGateToRedbeard();
                }

                hip.Randomize(settings);

                progressBar.PerformStep($" | Saving {Path.GetFileNameWithoutExtension(hip.CurrentFilePath)}...");

                var destPath = RandomizerPathMapper.MapToDestination(backupDir, destinationDir, hip.CurrentFilePath);
                var destDir = Path.GetDirectoryName(destPath);
                if (!Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);
                hip.Save(destPath);

                if (isInPlace && File.Exists(hopPath))
                    File.Delete(hopPath);
            }

            if (settings.Power_Up_Levels_Scooby && powerupsTo != null && powerupsTo.Count != 0)
            {
                var unplaced = powerupsTo.ToArray();
                var message = $"There was an error with the Scooby Powerups randomizer: {string.Join(", ", unplaced.Select(a => $"0x{a:X8}"))} were not placed.";
                host.ReportDiagnostic(new RandomizerDiagnostic(
                    RandomizerDiagnosticCodes.UnplacedScoobyPowerups,
                    message,
                    RandomizerDiagnosticSeverity.Warning,
                    unplaced));
            }

            RemoveFiles = string.Join("\n", hops);

            ApplyINISettings(namesForBoot, game ?? GameVersion.BFBB, random, runSettings.UnlockCharacters);

            if (warpRandomizerOutput.Count != 0)
                WriteLog(warpRandomizerOutput, destinationDir);
            
            progressBar.PerformStep();

            return RandomizerRunResult.Success(GetMessage(destinationDir, warpRandomizerOutput.Count != 0), INI, RemoveFiles);
        }

        private string GetMessage(string destinationDir, bool warpRandomizerOutput)
        {
            string message = "Randomization complete!";

            if (warpRandomizerOutput)
                message += "\n* A warps_log.txt file with the result of the Warps randomizer was saved to your root folder. Don't look at that file, it spoils the fun.";

            Directory.CreateDirectory(destinationDir);
            File.WriteAllText(Path.Combine(destinationDir, "settings.json"), JsonConvert.SerializeObject(this, Formatting.Indented));
            message += "\n* The settings.json file with the settings used was saved to your root folder.";

            return message;
        }

        private readonly string[] skipHips = new string[] { "mn", "sp", "pl" };

        private bool FileInFirstBox(string levelName, IReadOnlyList<string> skipFiles)
        {
            foreach (string s in skipHips)
                if (Path.GetFileNameWithoutExtension(levelName).ToLower().Contains(s.ToLower()))
                    return true;
            foreach (string s in skipFiles)
                if (Path.GetFileNameWithoutExtension(levelName).ToLower().Contains(s.ToLower()))
                    return true;
            return false;
        }

        private bool FileInSecondBox(string levelName, IReadOnlyList<string> skipFilesWarps)
        {
            foreach (string s in skipFilesWarps)
                if (Path.GetFileNameWithoutExtension(levelName).ToLower().Contains(s.ToLower()))
                    return true;
            return false;
        }

        private void ApplyINISettings(List<string> namesForBoot, GameVersion game, Random random, bool effectiveUnlockCharacters)
        {
            var replacements = new Dictionary<string, string>();
            replacements["ShowMenuOnBoot"] = settings.dontShowMenuOnBoot ? "0" : "1";
            if (settings.cheatInvincible)
            {
                replacements["G.TakeDamage"] = "0";
                replacements["TakeDamage"] = "0";
            }
            if (game == GameVersion.BFBB)
            {
                replacements["G.CheatPlayerSwitch"] = settings.PowerupCheatsBFBB.PlayerSwitch ? "1" : "0";
                replacements["G.BubbleBowl"] = settings.PowerupCheatsBFBB.BubbleBowl ? "1" : "0";
                replacements["G.CruiseBubble"] = settings.PowerupCheatsBFBB.CruiseBubble ? "1" : "0";
            }
            if (game == GameVersion.N100F)
            {
                replacements["eSPECIAL_Spring"] = settings.PowerupCheatsScooby.Spring ? "1" : "0";
                replacements["eSPECIAL_FootballHelmet"] = settings.PowerupCheatsScooby.Helmet ? "1" : "0";
                replacements["eSPECIAL_LightningBolt"] = settings.PowerupCheatsScooby.Smash ? "1" : "0";
                replacements["eSPECIAL_Umbrella"] = settings.PowerupCheatsScooby.Umbrella ? "1" : "0";
            }
            if (game.IsIncrediblesOrTssm())
            {
                replacements["G.KarateSpin"] = GetLine(settings.PowerupCheatsMovie.SB_KarateSpin);
                replacements["G.Bash"] = GetLine(settings.PowerupCheatsMovie.SB_Bash);
                replacements["G.MachoBowl"] = GetLine(settings.PowerupCheatsMovie.SB_Bowl);
                replacements["G.WaveGuitar"] = GetLine(settings.PowerupCheatsMovie.SB_Guitar);
                replacements["G.BellyBump"] = GetLine(settings.PowerupCheatsMovie.Pat_StarSpin);
                replacements["G.Cartwheel"] = GetLine(settings.PowerupCheatsMovie.Pat_Cartwheel);
                replacements["G.BellyFlop"] = GetLine(settings.PowerupCheatsMovie.Pat_BellyFlop);
                replacements["G.Throw"] = GetLine(settings.PowerupCheatsMovie.Pat_Throw);
                replacements["G.HealthSB"] = GetLine(settings.PowerupCheatsMovie.SB_Health);
                replacements["G.HealthPat"] = GetLine(settings.PowerupCheatsMovie.Pat_Health);
            }
            //["G.BBashHeight"] = (0.315 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)).ToString(),
            //["G.Gravity"] = (30.0 / (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)).ToString(),
            //["Carry.ThrowMaxDist"] = (12.0 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)).ToString(),
            //["SB.MoveSpeed"] = $"{0.6 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},{4.0 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},{5.0 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},  {0.1 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},{0.8 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},{1.0 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)}",
            //["Patrick.MoveSpeed"] = $"{0.6 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},{2.5 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},{5.0 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},  {0.1 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},{0.6 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},{1.0 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)}",
            //["Sandy.MoveSpeed"] = $"{0.6 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},{2.5 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},{5.0 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},  {0.1 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},{0.6 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)},{1.0 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)}",
            //["SB.cb.fly.live_time"] = (6.0 * (settings.Set_Scale_Physics ? settings.scaleFactor : 1.0)).ToString(),

            var ini = new List<string>();

            foreach (var entry in replacements)
                ini.Add($"{entry.Key}={entry.Value}");

            string bootIniLine = RandomizerBootLevelResolver.ResolveBootIniLine(
                settings.bootLevelMode,
                settings.BootLevel,
                game,
                effectiveUnlockCharacters,
                namesForBoot,
                random);
            if (!string.IsNullOrEmpty(bootIniLine))
                ini.Add(bootIniLine);

            if (settings.allMenuWarpsHB01 && game == GameVersion.BFBB)
                for (int i = 1; i <= 15; i++)
                    ini.Add($"Menu{i:D2}=HB 01 01 01 01 01 01 01 01");

            INI = string.Join("\n", ini);
        }

        [JsonIgnore]
        internal Action<RandomizableArchive> OnArchiveOpenedForTesting { get; set; }

        [JsonIgnore]
        internal Func<string, IReadOnlyList<AssetManifestEntry>> UnimportManifestLoaderForTesting { get; set; }

        [JsonIgnore]
        public string INI { get; private set; }

        [JsonIgnore]
        public string RemoveFiles { get; private set; }

        private string GetLine<T>(T status) where T : struct, IConvertible
        {
            return Convert.ToInt32(Enum.Parse<T>(status.ToString()) as Enum).ToString();
        }

        private void WriteLog(List<(string, string, string)> warpRandomizerOutput, string destinationDir)
        {
            Directory.CreateDirectory(destinationDir);
            using StreamWriter streamWriter = new StreamWriter(new FileStream(Path.Combine(destinationDir, "warps_log.txt"), FileMode.Create));
            HashSet<string> uniqueNames = new HashSet<string>();
            foreach (var s in warpRandomizerOutput)
                uniqueNames.Add(s.Item1);

            streamWriter.WriteLine($"// Warps randomizer log:");
            streamWriter.WriteLine($"// Format is: (Level)-[Default Warp Destination]->(New Warp Destination)");
            streamWriter.WriteLine($"// This log is actually a script in the Cypher Query Language, which can be used to generate a graph in Neo4j.");
            streamWriter.WriteLine();
            streamWriter.WriteLine($"// Total amount of rooms: {uniqueNames.Count}");
            streamWriter.WriteLine($"// Total amount of warps: {warpRandomizerOutput.Count}");

            var roomsPerWarpCount = GetRoomsPerWarpCount(warpRandomizerOutput);
            foreach (var key in roomsPerWarpCount.Keys.OrderBy(k => k))
                streamWriter.WriteLine($"// Number of rooms reached by {key} warps: {roomsPerWarpCount[key]}");
            streamWriter.WriteLine();

            streamWriter.WriteLine($"CREATE");
            foreach (var s in uniqueNames)
                streamWriter.WriteLine($"({s}: Level {{ name: '{s}'}} ),");
            for (int i = 0; i < warpRandomizerOutput.Count - 1; i++)
            {
                var s = warpRandomizerOutput[i];
                streamWriter.WriteLine($"({s.Item1})-[:{s.Item2}]->({s.Item3}),");
            }
            var c = warpRandomizerOutput[warpRandomizerOutput.Count - 1];
            streamWriter.WriteLine($"({c.Item1})-[:{c.Item2}]->({c.Item3})");
        }

        private static Dictionary<int, int> GetRoomsPerWarpCount(List<(string, string, string)> warpRandomizerOutput)
        {
            var step1 = new Dictionary<string, int>();
            foreach ((_, _, var dest) in warpRandomizerOutput)
            {
                if (!step1.ContainsKey(dest))
                    step1[dest] = 0;
                step1[dest]++;
            }
            var step2 = new Dictionary<int, int>();
            foreach (var count in step1.Values)
            {
                if (!step2.ContainsKey(count))
                    step2[count] = 0;
                step2[count]++;
            }
            return step2;
        }
    }
}