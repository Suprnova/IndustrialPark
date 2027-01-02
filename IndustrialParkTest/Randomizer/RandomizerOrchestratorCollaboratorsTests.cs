using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace IndustrialParkTest.Randomizer
{
    public class RandomizerOrchestratorCollaboratorsTests
    {
        private static string CreateTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ip_orch_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        [Fact]
        public void DirectoryScanner_ScanHipPaths_FiltersExtensionsExclusionsAndUsSuffix()
        {
            string root = CreateTempDir();
            try
            {
                string sub = Path.Combine(root, "hb");
                Directory.CreateDirectory(sub);
                string keep = Path.Combine(sub, "hb01.hip");
                string skipUs = Path.Combine(sub, "hb01us.hip");
                string skipMn = Path.Combine(sub, "mnu4.hip");
                string skipCustom = Path.Combine(sub, "gy04.hip");
                string skipHop = Path.Combine(sub, "hb01.hop");
                File.WriteAllBytes(keep, []);
                File.WriteAllBytes(skipUs, []);
                File.WriteAllBytes(skipMn, []);
                File.WriteAllBytes(skipCustom, []);
                File.WriteAllBytes(skipHop, []);

                var scanner = new RandomizerDirectoryScanner();
                var scanned = scanner.ScanHipPaths(root, ["gy04"]);

                Assert.Single(scanned);
                Assert.Equal(keep, scanned[0]);

                var bootNames = scanner.CollectBootLevelNames([keep, keep]);
                Assert.Equal(["hb01"], bootNames);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void DirectoryScanner_ScanHipPaths_SortsDirectoriesAndFilesOrdinalIgnoreCase()
        {
            string root = CreateTempDir();
            try
            {
                string zDir = Path.Combine(root, "z_dir");
                string bDir = Path.Combine(root, "B_dir");
                string aDir = Path.Combine(root, "a_dir");
                Directory.CreateDirectory(zDir);
                Directory.CreateDirectory(bDir);
                Directory.CreateDirectory(aDir);

                string z01 = Path.Combine(zDir, "z01.hip");
                string b02 = Path.Combine(bDir, "b02.hip");
                string b01 = Path.Combine(bDir, "b01.hip");
                string jf02 = Path.Combine(aDir, "jf02.hip");
                string bb01 = Path.Combine(aDir, "BB01.HIP");
                string hb01 = Path.Combine(aDir, "hb01.hip");

                File.WriteAllBytes(z01, []);
                File.WriteAllBytes(b02, []);
                File.WriteAllBytes(b01, []);
                File.WriteAllBytes(jf02, []);
                File.WriteAllBytes(bb01, []);
                File.WriteAllBytes(hb01, []);

                var scanner = new RandomizerDirectoryScanner();
                var scanned = scanner.ScanHipPaths(root, null);

                Assert.Equal([bb01, hb01, jf02, b01, b02, z01], scanned);
                Assert.False(scanner.IsExcludedLevelFile(hb01, null));
                Assert.False(scanner.IsWarpExcludedFile(hb01, null));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void DirectoryScanner_TurkishLocale_UsesOrdinalCaseMatchingAndInvariantBootNames()
        {
            string root = CreateTempDir();
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");

                string sub = Path.Combine(root, "HI");
                Directory.CreateDirectory(sub);
                string keepUpperHip = Path.Combine(sub, "HI01.HIP");
                string skipCustomI = Path.Combine(sub, "BI02.HIP");
                string skipUpperUs = Path.Combine(sub, "HB01US.HIP");
                string skipUpperMn = Path.Combine(sub, "MN01.HIP");
                File.WriteAllBytes(keepUpperHip, []);
                File.WriteAllBytes(skipCustomI, []);
                File.WriteAllBytes(skipUpperUs, []);
                File.WriteAllBytes(skipUpperMn, []);

                var scanner = new RandomizerDirectoryScanner();
                var scanned = scanner.ScanHipPaths(root, ["bi02"]);

                Assert.Equal([keepUpperHip], scanned);
                Assert.True(scanner.IsExcludedLevelFile(skipCustomI, ["bi02"]));
                Assert.True(scanner.IsExcludedLevelFile(Path.Combine(sub, "bi02.hip"), ["BI02"]));
                Assert.True(scanner.IsWarpExcludedFile(skipCustomI, ["bi02"]));
                Assert.True(scanner.IsWarpExcludedFile(Path.Combine(sub, "bi02.hip"), ["BI02"]));

                var bootNames = scanner.CollectBootLevelNames([keepUpperHip, Path.Combine(sub, "hi01.hip")]);
                Assert.Equal(["hi01"], bootNames);
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void WarpGraphPlanner_NormalizeWarpNames_SortsUsingOrdinalUnderTurkishLocale()
        {
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");

                var warps = new List<string> { "hb01", "HB01", "bi01", "BI01", "a_01", "a-01", "i001", "I001", "I001" };
                var unique = new HashSet<string>();

                RandomizerWarpGraphPlanner.NormalizeWarpNames(warps, unique);

                Assert.Equal(["BI01", "HB01", "I001", "a-01", "a_01", "bi01", "hb01", "i001"], warps);
                Assert.Equal(8, unique.Count);
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        [Fact]
        public void WarpGraphPlanner_ScanPass1Metadata_UsesInvariantLevelNamesAndOrdinalWarpExclusionsUnderTurkishLocale()
        {
            string root = CreateTempDir();
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");

                string bfbbHb01 = Path.Combine(root, "HB01.HIP");
                string bfbbBi01 = Path.Combine(root, "BI01.HIP");
                WriteMinimalHip(bfbbHb01, GameVersion.BFBB);
                WriteMinimalHip(bfbbBi01, GameVersion.BFBB);

                var planner = new RandomizerWarpGraphPlanner();
                var scanner = new RandomizerDirectoryScanner();

                var bfbbSettings = new RandomizerSettings();
                bfbbSettings.SetAllFalse();
                bfbbSettings.Warps = true;
                bfbbSettings.skipFilesWarps = ["bi01"];

                var openedBfbb = new List<string>();
                var bfbbResult = planner.ScanPass1Metadata(
                    [bfbbHb01, bfbbBi01],
                    bfbbSettings,
                    RandomizerRunSettings.From(bfbbSettings),
                    [],
                    [],
                    scanner,
                    (path, filter) =>
                    {
                        openedBfbb.Add(Path.GetFileName(path));
                        return RandomizableArchive.Open(path, new ArchiveOpenOptions
                        {
                            Subscriptions = false,
                            Host = HeadlessArchiveHost.Instance,
                            KnownGame = GameVersion.BFBB,
                            KnownPlatform = Platform.GameCube,
                            AssetTypeFilter = filter
                        }, new Random(1), root);
                    },
                    NullProgressBar.Instance,
                    TestContext.Current.CancellationToken);

                Assert.Equal(["HB01.HIP"], openedBfbb);
                Assert.True(bfbbResult.MarkerNames.ContainsKey("hb01"));
                Assert.NotEmpty(bfbbResult.MarkerNames["hb01"]);

                string scoobyH001 = Path.Combine(root, "H001.HIP");
                string scoobyH003 = Path.Combine(root, "H003.HIP");
                string scoobyS005 = Path.Combine(root, "S005.HIP");
                WriteMinimalHip(scoobyH001, GameVersion.N100F);
                WriteMinimalHip(scoobyH003, GameVersion.N100F);
                WriteMinimalHip(scoobyS005, GameVersion.N100F);

                var scoobySettings = new RandomizerSettings();
                scoobySettings.SetAllFalse();
                scoobySettings.Include_MonsterTokens = true;
                scoobySettings.Power_Up_Levels_Scooby = true;

                var filtersByFile = new Dictionary<string, Func<AssetKind, bool>>(StringComparer.Ordinal);
                planner.ScanPass1Metadata(
                    [scoobyH001, scoobyH003, scoobyS005],
                    scoobySettings,
                    RandomizerRunSettings.From(scoobySettings),
                    [],
                    [],
                    scanner,
                    (path, filter) =>
                    {
                        filtersByFile[Path.GetFileName(path)] = filter;
                        return RandomizableArchive.Open(path, new ArchiveOpenOptions
                        {
                            Subscriptions = false,
                            Host = HeadlessArchiveHost.Instance,
                            KnownGame = GameVersion.N100F,
                            KnownPlatform = Platform.GameCube,
                            AssetTypeFilter = filter
                        }, new Random(1), root);
                    },
                    NullProgressBar.Instance,
                    TestContext.Current.CancellationToken);

                Assert.True(filtersByFile["H001.HIP"](new AssetKind(AssetType.Model)));
                Assert.True(filtersByFile["H001.HIP"](new AssetKind(AssetType.Pickup)));
                Assert.False(filtersByFile["H003.HIP"](new AssetKind(AssetType.Model)));
                Assert.True(filtersByFile["H003.HIP"](new AssetKind(AssetType.Pickup)));
                Assert.True(filtersByFile["S005.HIP"](new AssetKind(AssetType.Model)));
                Assert.False(filtersByFile["S005.HIP"](new AssetKind(AssetType.Pickup)));
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
                Directory.Delete(root, true);
            }
        }

        [Theory]
        [InlineData(false, false, false, false, false, false)]
        [InlineData(true, false, false, true, false, false)]
        [InlineData(false, true, false, false, true, false)]
        [InlineData(false, false, true, false, false, true)]
        [InlineData(true, true, true, true, true, true)]
        public void WarpGraphPlanner_SelectPass1Filter_MatchesRequestedAssetTypes(
            bool needsWarps,
            bool needsTokens,
            bool needsPowerups,
            bool expectPortal,
            bool expectModel,
            bool expectPickup)
        {
            var filter = RandomizerWarpGraphPlanner.SelectPass1Filter(needsWarps, needsTokens, needsPowerups);

            Assert.Equal(expectPortal, filter(new AssetKind(AssetType.Portal)));
            Assert.Equal(expectModel, filter(new AssetKind(AssetType.Model)));
            Assert.Equal(expectPickup, filter(new AssetKind(AssetType.Pickup)));
            Assert.False(filter(new AssetKind(AssetType.Timer)));
        }

        [Fact]
        public void WarpGraphPlanner_NormalizeAndWriteWarpLog_GeneratesValidCypherOutput()
        {
            var warps = new List<string> { "jf01", "bb01", "jf01", "hb01" };
            var unique = new HashSet<string>();
            RandomizerWarpGraphPlanner.NormalizeWarpNames(warps, unique);

            Assert.Equal(["bb01", "hb01", "jf01"], warps);
            Assert.Equal(3, unique.Count);

            var edges = new List<(string, string, string)>
            {
                ("hb01", "jf01", "bb01"),
                ("jf01", "hb01", "bb01"),
                ("bb01", "jf01", "hb01")
            };

            var counts = RandomizerWarpGraphPlanner.GetRoomsPerWarpCount(edges);
            Assert.Equal(1, counts[1]); // hb01 reached once
            Assert.Equal(1, counts[2]); // bb01 reached twice

            string outDir = CreateTempDir();
            try
            {
                RandomizerWarpGraphPlanner.WriteWarpLog(edges, outDir);
                string logPath = Path.Combine(outDir, "warps_log.txt");
                Assert.True(File.Exists(logPath));
                string content = File.ReadAllText(logPath);
                Assert.Contains("Total amount of rooms: 3", content);
                Assert.Contains("Total amount of warps: 3", content);
                Assert.Contains("(hb01)-[:jf01]->(bb01),", content);
                Assert.Contains("(bb01)-[:jf01]->(hb01)", content);
            }
            finally
            {
                Directory.Delete(outDir, true);
            }
        }

        [Fact]
        public void SpecialArchivePatcher_SkipsMissingFilesWithoutOpeningArchives()
        {
            string emptyDir = CreateTempDir();
            try
            {
                var patcher = new RandomizerSpecialArchivePatcher();
                var settings = new RandomizerSettings();
                settings.ResetToDefault(1);
                settings.PlayerSounds = true;
                settings.restoreRobotLaugh = true;
                settings.widescreen = true;

                int openCalls = 0;
                patcher.PatchAll(
                    emptyDir,
                    emptyDir,
                    settings,
                    RandomizerRunSettings.From(settings),
                    GameVersion.BFBB,
                    new Dictionary<uint, uint>(),
                    (_, _) => { openCalls++; throw new InvalidOperationException("Should not open missing files"); },
                    NullProgressBar.Instance,
                    TestContext.Current.CancellationToken);

                Assert.Equal(0, openCalls);
            }
            finally
            {
                Directory.Delete(emptyDir, true);
            }
        }

        [Fact]
        public void SpecialArchivePatcher_RespectsPreCanceledToken_WithoutOpeningArchives()
        {
            string root = CreateTempDir();
            try
            {
                File.WriteAllBytes(Path.Combine(root, "boot.hip"), []);
                Directory.CreateDirectory(Path.Combine(root, "sp"));
                File.WriteAllBytes(Path.Combine(root, "sp", "sppa.hop"), []);
                Directory.CreateDirectory(Path.Combine(root, "mn"));
                File.WriteAllBytes(Path.Combine(root, "mn", "mnu5.hip"), []);
                File.WriteAllBytes(Path.Combine(root, "mn", "mnu4.hip"), []);

                var patcher = new RandomizerSpecialArchivePatcher();
                var settings = new RandomizerSettings();
                settings.ResetToDefault(1);
                settings.PlayerSounds = true;
                settings.restoreRobotLaugh = true;
                settings.widescreen = true;
                var runSettings = RandomizerRunSettings.From(settings);

                using var cts = new CancellationTokenSource();
                cts.Cancel();

                int openCalls = 0;
                RandomizableArchive NeverOpen(string _, Func<AssetKind, bool> __)
                {
                    openCalls++;
                    throw new InvalidOperationException("Should not open archives when canceled.");
                }

                Assert.Throws<OperationCanceledException>(() =>
                    patcher.PatchAll(root, root, settings, runSettings, GameVersion.BFBB, new Dictionary<uint, uint>(), NeverOpen, NullProgressBar.Instance, cts.Token));
                Assert.Throws<OperationCanceledException>(() =>
                    patcher.PatchBootHip(root, root, settings, runSettings, GameVersion.BFBB, new Dictionary<uint, uint>(), NeverOpen, cts.Token));
                Assert.Throws<OperationCanceledException>(() =>
                    patcher.PatchPlayerSoundHops(root, root, NeverOpen, cts.Token));
                Assert.Throws<OperationCanceledException>(() =>
                    patcher.PatchMnu5Hip(root, root, settings, NeverOpen, cts.Token));
                Assert.Throws<OperationCanceledException>(() =>
                    patcher.PatchMnu4Hip(root, root, settings, NeverOpen, cts.Token));

                Assert.Equal(0, openCalls);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void SpecialArchivePatcher_PatchPlayerSoundHops_CancelsBeforeSaveAndBeforeNextArchive()
        {
            string backupDir = CreateTempDir();
            string destDir = CreateTempDir();
            try
            {
                string spDir = Path.Combine(backupDir, "sp");
                Directory.CreateDirectory(spDir);
                string sppaPath = Path.Combine(spDir, "sppa.hop");
                string spsbPath = Path.Combine(spDir, "spsb.hop");
                WriteMinimalHip(sppaPath);
                WriteMinimalHip(spsbPath);

                var patcher = new RandomizerSpecialArchivePatcher();
                using var cts = new CancellationTokenSource();
                var openedPaths = new List<string>();

                RandomizableArchive OpenAndCancelOnFirst(string path, Func<AssetKind, bool> filter)
                {
                    openedPaths.Add(Path.GetFileName(path));
                    var archive = RandomizableArchive.Open(path, new ArchiveOpenOptions
                    {
                        Subscriptions = false,
                        Host = HeadlessArchiveHost.Instance,
                        KnownGame = GameVersion.BFBB,
                        KnownPlatform = Platform.GameCube,
                        AssetTypeFilter = filter
                    }, new Random(1), backupDir);

                    // Cancel after opening sppa.hop so SaveToDestination and spsb.hop must be skipped.
                    cts.Cancel();
                    return archive;
                }

                Assert.Throws<OperationCanceledException>(() =>
                    patcher.PatchPlayerSoundHops(backupDir, destDir, OpenAndCancelOnFirst, cts.Token));

                Assert.Equal(["sppa.hop"], openedPaths);
                Assert.False(File.Exists(Path.Combine(destDir, "sp", "sppa.hop")));
                Assert.False(File.Exists(Path.Combine(destDir, "sp", "spsb.hop")));
            }
            finally
            {
                Directory.Delete(backupDir, true);
                Directory.Delete(destDir, true);
            }
        }

        [Fact]
        public void SpecialArchivePatcher_PatchMnu5AndMnu4_CancelBeforeSaveToDestination()
        {
            string backupDir = CreateTempDir();
            string destDir = CreateTempDir();
            try
            {
                string mnDir = Path.Combine(backupDir, "mn");
                Directory.CreateDirectory(mnDir);
                WriteMinimalHip(Path.Combine(mnDir, "mnu5.hip"));
                WriteMinimalHip(Path.Combine(mnDir, "mnu4.hip"));

                var patcher = new RandomizerSpecialArchivePatcher();
                var settings = new RandomizerSettings();
                settings.SetAllFalse();
                settings.PlayerSounds = true;

                using var mnu5Cts = new CancellationTokenSource();
                Assert.Throws<OperationCanceledException>(() =>
                    patcher.PatchMnu5Hip(backupDir, destDir, settings, (path, filter) =>
                    {
                        var archive = RandomizableArchive.Open(path, new ArchiveOpenOptions
                        {
                            Subscriptions = false,
                            Host = HeadlessArchiveHost.Instance,
                            KnownGame = GameVersion.BFBB,
                            KnownPlatform = Platform.GameCube,
                            AssetTypeFilter = filter
                        }, new Random(1), backupDir);
                        mnu5Cts.Cancel();
                        return archive;
                    }, mnu5Cts.Token));
                Assert.False(File.Exists(Path.Combine(destDir, "mn", "mnu5.hip")));

                using var mnu4Cts = new CancellationTokenSource();
                Assert.Throws<OperationCanceledException>(() =>
                    patcher.PatchMnu4Hip(backupDir, destDir, settings, (path, filter) =>
                    {
                        var archive = RandomizableArchive.Open(path, new ArchiveOpenOptions
                        {
                            Subscriptions = false,
                            Host = HeadlessArchiveHost.Instance,
                            KnownGame = GameVersion.BFBB,
                            KnownPlatform = Platform.GameCube,
                            AssetTypeFilter = filter
                        }, new Random(1), backupDir);
                        mnu4Cts.Cancel();
                        return archive;
                    }, mnu4Cts.Token));
                Assert.False(File.Exists(Path.Combine(destDir, "mn", "mnu4.hip")));
            }
            finally
            {
                Directory.Delete(backupDir, true);
                Directory.Delete(destDir, true);
            }
        }

        private static void WriteMinimalHip(string path, GameVersion game = GameVersion.BFBB)
        {
            var archive = new Archive(
                Platform.GameCube,
                game,
                new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                "2004-05-01",
                autoLayers: false,
                addDefaultAssets: false,
                subscriptions: false,
                host: HeadlessArchiveHost.Instance);
            archive.AddLayer(LayerType.Default);
            archive.Save(path);
        }

        [Fact]
        public void LevelBatchRunner_ReportsUnplacedScoobyPowerupsDiagnostic()
        {
            var runner = new RandomizerLevelBatchRunner();
            var settings = new RandomizerSettings();
            settings.ResetToDefault(0);
            settings.Power_Up_Levels_Scooby = true;

            var host = new HeadlessRandomizerHost();
            var remaining = new List<uint> { (uint)PickupReference.Shovel, (uint)PickupReference.Springs };

            var result = runner.RunBatch(
                Array.Empty<string>(),
                "/fake/src",
                "/fake/dst",
                settings,
                RandomizerRunSettings.From(settings),
                GameVersion.N100F,
                new List<string>(),
                new List<string>(),
                new HashSet<string>(),
                new Dictionary<string, List<string>>(),
                new HashSet<PickupReference>(),
                remaining,
                new Dictionary<uint, List<AssetHost>>(),
                new Dictionary<uint, uint>(),
                null,
                null,
                new RandomizerDirectoryScanner(),
                (_, _) => throw new InvalidOperationException("No HIPs to open"),
                NullProgressBar.Instance,
                host,
                CancellationToken.None);

            Assert.Empty(result.WarpRandomizerOutput);
            Assert.Empty(result.ImportedRelativeHops);
            Assert.Single(host.Diagnostics);
            Assert.Equal(RandomizerDiagnosticCodes.UnplacedScoobyPowerups, host.Diagnostics[0].Code);
        }

        [Fact]
        public void IniBuilder_BuildsExpectedKeysForBfbbAndScooby()
        {
            var builder = new RandomizerIniBuilder();

            var bfbbSettings = new RandomizerSettings();
            bfbbSettings.ResetToDefault(1);
            bfbbSettings.dontShowMenuOnBoot = true;
            bfbbSettings.cheatInvincible = true;
            bfbbSettings.allMenuWarpsHB01 = true;

            string bfbbIni = builder.BuildIni(bfbbSettings, ["hb01"], GameVersion.BFBB, new Random(1), false);
            Assert.Contains("ShowMenuOnBoot=0", bfbbIni);
            Assert.Contains("G.TakeDamage=0", bfbbIni);
            Assert.Contains("G.BubbleBowl=", bfbbIni);
            Assert.Contains("Menu01=HB 01 01 01 01 01 01 01 01", bfbbIni);
            Assert.Contains("Menu15=HB 01 01 01 01 01 01 01 01", bfbbIni);

            var scoobySettings = new RandomizerSettings();
            scoobySettings.ResetToDefault(0);
            string scoobyIni = builder.BuildIni(scoobySettings, ["h001"], GameVersion.N100F, new Random(1), false);
            Assert.Contains("eSPECIAL_Spring=", scoobyIni);
            Assert.Contains("eSPECIAL_Umbrella=", scoobyIni);
        }

        [Fact]
        public void RunSummaryWriter_WritesSettingsJsonWithPreservedSchemaAndReturnsMessage()
        {
            string outDir = CreateTempDir();
            try
            {
                var randomizer = new IndustrialPark.Randomizer.Randomizer(1);
                randomizer.SetSeed("TESTSEED");

                var writer = new RandomizerRunSummaryWriter();
                string message = writer.WriteSummaryAndGetMessage(randomizer, outDir, hasWarpLog: true);

                Assert.Contains("Randomization complete!", message);
                Assert.Contains("warps_log.txt", message);
                Assert.Contains("settings.json", message);

                string jsonPath = Path.Combine(outDir, "settings.json");
                Assert.True(File.Exists(jsonPath));

                var parsed = JObject.Parse(File.ReadAllText(jsonPath));
                var propertyNames = parsed.Properties().Select(p => p.Name).OrderBy(n => n).ToArray();
                Assert.Equal(["game", "seed", "seedText", "settings", "version"], propertyNames);
            }
            finally
            {
                Directory.Delete(outDir, true);
            }
        }
    }
}
