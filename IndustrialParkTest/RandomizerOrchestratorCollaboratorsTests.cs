using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace IndustrialParkTest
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
                    NullProgressBar.Instance);

                Assert.Equal(0, openCalls);
            }
            finally
            {
                Directory.Delete(emptyDir, true);
            }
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
