using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using RandomizerEngine = IndustrialPark.Randomizer.Randomizer;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class RandomizerHeadlessTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_randomizer_tests_{Guid.NewGuid():N}");

    public RandomizerHeadlessTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Fact]
    public void RandomizableArchive_Randomize_IsDeterministicForSameSeedAndDistinctForDifferentSeeds()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01.hip");
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, CreateBfbbLevelAssets("JF01"));

        var settings = CreateSafeBfbbSettings();

        byte[] RunOnce(int seed, string outputName)
        {
            var archive = RandomizableArchive.Open(
                sourcePath,
                new ArchiveOpenOptions
                {
                    Subscriptions = false,
                    Host = HeadlessArchiveHost.Instance,
                    KnownGame = GameVersion.BFBB,
                    KnownPlatform = Platform.GameCube
                },
                new Random(seed),
                tempRoot);

            Assert.True(archive.Randomize(settings));

            var outputPath = Path.Combine(tempRoot, outputName);
            archive.Save(outputPath);

            // Round-trip through EvilHopContainerAdapter to verify container integrity and deterministic payload.
            return ReadDeterministicArchiveSnapshot(outputPath, GameVersion.BFBB);
        }

        var seedA1 = RunOnce(12345, "out_a1.hip");
        var seedA2 = RunOnce(12345, "out_a2.hip");
        var seedB = RunOnce(67890, "out_b.hip");

        Assert.Equal(seedA1, seedA2);
        Assert.NotEqual(seedA1, seedB);

        // Verify two concurrently open RandomizableArchive instances maintain independent RNG state.
        var openOptions = new ArchiveOpenOptions
        {
            Subscriptions = false,
            Host = HeadlessArchiveHost.Instance,
            KnownGame = GameVersion.BFBB,
            KnownPlatform = Platform.GameCube
        };
        var archive1 = RandomizableArchive.Open(sourcePath, openOptions, new Random(424242), tempRoot);
        var archive2 = RandomizableArchive.Open(sourcePath, openOptions, new Random(424242), tempRoot);

        Assert.True(archive1.Randomize(settings));
        Assert.True(archive2.Randomize(settings));

        var path1 = Path.Combine(tempRoot, "concurrent_1.hip");
        var path2 = Path.Combine(tempRoot, "concurrent_2.hip");
        archive1.Save(path1);
        archive2.Save(path2);

        Assert.Equal(
            ReadDeterministicArchiveSnapshot(path1, GameVersion.BFBB),
            ReadDeterministicArchiveSnapshot(path2, GameVersion.BFBB));
    }

    [Fact]
    public void Randomizer_Perform_IsDeterministicAndGeneratesWarpsLogSettingsJsonAndIni()
    {
        var backupDir = Path.Combine(tempRoot, "backup");
        WriteSyntheticHip(Path.Combine(backupDir, "bb", "bb01.hip"), GameVersion.BFBB, Platform.GameCube, CreateBfbbLevelAssets("JF01"));
        WriteSyntheticHip(Path.Combine(backupDir, "jf", "jf01.hip"), GameVersion.BFBB, Platform.GameCube, CreateBfbbLevelAssets("GL01"));
        WriteSyntheticHip(Path.Combine(backupDir, "gl", "gl01.hip"), GameVersion.BFBB, Platform.GameCube, CreateBfbbLevelAssets("BB01"));

        (string message, string ini, string warpsLog, string settingsJson, Dictionary<string, byte[]> archives, RecordingProgressBar progress) RunPerform(string seed, string destName)
        {
            var destDir = Path.Combine(tempRoot, destName);
            Directory.CreateDirectory(destDir);

            var randomizer = new RandomizerEngine(0);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Timers = true;
            randomizer.settings.timerMin = 0.25f;
            randomizer.settings.timerMax = 4.0f;
            randomizer.settings.Pickups = true;
            randomizer.settings.MovePoint_Radius = true;
            randomizer.settings.mvptMin = 0.5f;
            randomizer.settings.mvptMax = 3.0f;
            randomizer.settings.Warps = true;
            randomizer.settings.bootLevelMode = BootLevelMode.Random;
            randomizer.settings.cheatInvincible = true;
            randomizer.settings.allMenuWarpsHB01 = true;
            randomizer.SetSeed(seed);

            var host = new HeadlessRandomizerHost(editorFilesFolder: tempRoot);
            var progress = new RecordingProgressBar();

            var message = randomizer.Perform(backupDir, destDir, progress, host);

            Assert.Empty(host.Warnings);
            Assert.Contains("Randomization complete!", message);
            Assert.Contains("warps_log.txt", message);
            Assert.Contains("settings.json", message);

            var warpsLogPath = Path.Combine(destDir, "warps_log.txt");
            var settingsJsonPath = Path.Combine(destDir, "settings.json");
            Assert.True(File.Exists(warpsLogPath));
            Assert.True(File.Exists(settingsJsonPath));

            var savedArchives = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var relPath in new[] { Path.Combine("bb", "bb01.hip"), Path.Combine("jf", "jf01.hip"), Path.Combine("gl", "gl01.hip") })
            {
                var fullPath = Path.Combine(destDir, relPath);
                Assert.True(File.Exists(fullPath));
                savedArchives[relPath] = ReadDeterministicArchiveSnapshot(fullPath, GameVersion.BFBB);
            }

            return (
                message,
                randomizer.INI,
                File.ReadAllText(warpsLogPath),
                File.ReadAllText(settingsJsonPath),
                savedArchives,
                progress);
        }

        var runA1 = RunPerform("123456", "dest_a1");
        var runA2 = RunPerform("123456", "dest_a2");
        var runB = RunPerform("987654", "dest_b");

        // Same seed produces identical archive bytes, warps_log.txt, settings.json, and INI.
        Assert.Equal(runA1.ini, runA2.ini);
        Assert.Equal(runA1.warpsLog, runA2.warpsLog);
        Assert.Equal(runA1.settingsJson, runA2.settingsJson);
        foreach (var kvp in runA1.archives)
            Assert.Equal(kvp.Value, runA2.archives[kvp.Key]);

        // Different seed produces distinct randomized archive output.
        Assert.Contains(runA1.archives, kvp => !kvp.Value.SequenceEqual(runB.archives[kvp.Key]));

        // Progress bar was driven without WinForms.
        Assert.True(runA1.progress.SetCount > 0);
        Assert.True(runA1.progress.StepCount > 0);

        // Verify warps_log.txt Cypher structure.
        Assert.Contains("CREATE", runA1.warpsLog);
        Assert.Contains("(BB01: Level", runA1.warpsLog);
        Assert.Contains("(JF01: Level", runA1.warpsLog);
        Assert.Contains("(GL01: Level", runA1.warpsLog);

        // Verify INI contents.
        Assert.Contains("G.TakeDamage=0", runA1.ini);
        Assert.Contains("BOOT=", runA1.ini);
        Assert.Contains("Menu01=HB 01 01 01 01 01 01 01 01", runA1.ini);
        Assert.Contains("Menu15=HB 01 01 01 01 01 01 01 01", runA1.ini);

        // Verify settings.json round-trips back into Randomizer without breaking compatibility.
        var deserialized = JsonConvert.DeserializeObject<RandomizerEngine>(runA1.settingsJson);
        Assert.NotNull(deserialized);
        Assert.Equal(RandomizerEngine.currVersion, deserialized.version);
        Assert.Equal(123456u, deserialized.seed);
        Assert.Equal("123456", deserialized.seedText);
        Assert.Equal(0, deserialized.game);
        Assert.True(deserialized.settings.Warps);
        Assert.True(deserialized.settings.Timers);
    }

    [Fact]
    public void Randomizer_Perform_EmitsStructuredWarningForUnplacedScoobyPowerups()
    {
        var backupDir = Path.Combine(tempRoot, "scooby_backup");
        var destDir = Path.Combine(tempRoot, "scooby_dest");
        Directory.CreateDirectory(destDir);

        WriteSyntheticHip(
            Path.Combine(backupDir, "b0", "b001.hip"),
            GameVersion.N100F,
            Platform.GameCube,
            [new AssetTIMR("SCOOBY_TIMER") { Time = 5.0f }]);

        var randomizer = new RandomizerEngine(1);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.Power_Up_Levels_Scooby = true;
        randomizer.settings.Skip_Slippers_Lampshade = true;
        randomizer.settings.Include_MonsterTokens = false;
        randomizer.settings.Include_GumSoap_Upgrades = false;
        randomizer.SetSeed("scooby-warning-seed");

        var host = new HeadlessRandomizerHost(editorFilesFolder: tempRoot);
        var message = randomizer.Perform(backupDir, destDir, NullProgressBar.Instance, host);

        Assert.Contains("Randomization complete!", message);
        var warning = Assert.Single(host.Warnings);
        Assert.Equal(RandomizerDiagnosticCodes.UnplacedScoobyPowerups, warning.Code);
        Assert.Equal(RandomizerDiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains("Scooby Powerups randomizer", warning.Message);
        Assert.NotNull(warning.AssetIds);
        Assert.NotEmpty(warning.AssetIds);
        Assert.Contains((uint)PickupReference.Shovel, warning.AssetIds);
    }

    [Fact]
    public void Randomizer_Perform_ResolvesUnknownScoobyPlatformViaHost()
    {
        var backupDir = Path.Combine(tempRoot, "scooby_no_hipb_backup");
        var destDir = Path.Combine(tempRoot, "scooby_no_hipb_dest");
        Directory.CreateDirectory(destDir);

        // Save Scooby archive without HIPB so platform resolution must go through IRandomizerHost.
        WriteSyntheticHip(
            Path.Combine(backupDir, "b0", "b001.hip"),
            GameVersion.N100F,
            Platform.GameCube,
            [new AssetTIMR("SCOOBY_TIMER") { Time = 2.5f }],
            includeHipb: false);

        var randomizer = new RandomizerEngine(1);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.Timers = true;
        randomizer.settings.timerMin = 0.5f;
        randomizer.settings.timerMax = 2.0f;
        randomizer.SetSeed("scooby-platform-seed");

        int resolveCalls = 0;
        var host = new HeadlessRandomizerHost(
            editorFilesFolder: tempRoot,
            resolveUnknownPlatform: () =>
            {
                resolveCalls++;
                return Platform.GameCube;
            });

        var message = randomizer.Perform(backupDir, destDir, NullProgressBar.Instance, host);

        Assert.Contains("Randomization complete!", message);
        Assert.Equal(1, resolveCalls);
        Assert.True(File.Exists(Path.Combine(destDir, "b0", "b001.hip")));
    }

    [Fact]
    public void RandomizableArchive_ProgImportHip_UsesInjectedEditorFilesFolder()
    {
        var customEditorFiles = Path.Combine(tempRoot, "custom_editor_files");
        var utilityHipPath = Path.Combine(customEditorFiles, "BattleForBikiniBottom", "GameCube", "Utility", "test_import.hip");

        var importedTimer = new AssetTIMR("INJECTED_EDITOR_TIMER") { Time = 9.5f };
        WriteSyntheticHip(utilityHipPath, GameVersion.BFBB, Platform.GameCube, [importedTimer]);

        var targetHipPath = Path.Combine(tempRoot, "target.hip");
        WriteSyntheticHip(targetHipPath, GameVersion.BFBB, Platform.GameCube, [new AssetTIMR("EXISTING_TIMER") { Time = 1.0f }]);

        var archive = RandomizableArchive.Open(
            targetHipPath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.BFBB,
                KnownPlatform = Platform.GameCube
            },
            new Random(77),
            customEditorFiles);

        var importedIds = archive.ProgImportHip("Utility", "test_import.hip").ToList();

        Assert.Contains(importedTimer.assetID, importedIds);
        Assert.True(archive.ContainsAsset(importedTimer.assetID));
    }

    [Fact]
    public void Randomizer_Perform_RestoresHexUIntLegacyAndHandlesUpdateStatuses()
    {
        var backupDir = Path.Combine(tempRoot, "legacy_backup");
        var destDir = Path.Combine(tempRoot, "legacy_dest");
        Directory.CreateDirectory(destDir);
        WriteSyntheticHip(Path.Combine(backupDir, "bb", "bb01.hip"), GameVersion.BFBB, Platform.GameCube, CreateBfbbLevelAssets("JF01"));

        var randomizer = new RandomizerEngine(0);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.SetSeed("101");

        bool originalLegacy = HexUIntTypeConverter.Legacy;
        try
        {
            HexUIntTypeConverter.Legacy = false;

            var canceledHost = new HeadlessRandomizerHost(editorFilesUpdateStatus: UpdateStatus.UserDeclined);
            Assert.Equal("Canceled", randomizer.Perform(backupDir, destDir, NullProgressBar.Instance, canceledHost));
            Assert.False(HexUIntTypeConverter.Legacy);

            var errorHost = new HeadlessRandomizerHost(editorFilesUpdateStatus: UpdateStatus.Error);
            Assert.Equal("Error", randomizer.Perform(backupDir, destDir, NullProgressBar.Instance, errorHost));
            Assert.False(HexUIntTypeConverter.Legacy);

            var okHost = new HeadlessRandomizerHost(editorFilesFolder: tempRoot);
            Assert.Contains("Randomization complete!", randomizer.Perform(backupDir, destDir, NullProgressBar.Instance, okHost));
            Assert.False(HexUIntTypeConverter.Legacy);

            HexUIntTypeConverter.Legacy = true;
            Assert.Contains("Randomization complete!", randomizer.Perform(backupDir, destDir, NullProgressBar.Instance, okHost));
            Assert.True(HexUIntTypeConverter.Legacy);
        }
        finally
        {
            HexUIntTypeConverter.Legacy = originalLegacy;
        }
    }

    private static RandomizerSettings CreateSafeBfbbSettings()
    {
        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.skipFiles = [];
        settings.skipFilesWarps = [];
        settings.Timers = true;
        settings.timerMin = 0.25f;
        settings.timerMax = 4.0f;
        settings.Pickups = true;
        settings.MovePoint_Radius = true;
        settings.mvptMin = 0.5f;
        settings.mvptMax = 3.0f;
        return settings;
    }

    private static List<Asset> CreateBfbbLevelAssets(string warpDestinationLevel)
    {
        return
        [
            new AssetTIMR("TEST_TIMR_01") { Time = 5.0f },
            new AssetTIMR("TEST_TIMR_02") { Time = 12.0f },
            new AssetPKUP("TEST_PKUP_01", GameVersion.BFBB, new Vector3(1f, 2f, 3f), AssetTemplate.Shiny_Red),
            new AssetPKUP("TEST_PKUP_02", GameVersion.BFBB, new Vector3(10f, 20f, 30f), AssetTemplate.Shiny_Yellow),
            new AssetPKUP("TEST_PKUP_03", GameVersion.BFBB, new Vector3(-5f, 4f, 15f), AssetTemplate.Shiny_Red),
            new AssetMVPT("TEST_MVPT_01", new Vector3(0f, 1f, 0f), GameVersion.BFBB, AssetTemplate.MovePoint) { ZoneRadius = 4.0f },
            new AssetPORT("TEST_PORT_01") { DestinationLevel = warpDestinationLevel }
        ];
    }

    private static void WriteSyntheticHip(
        string path,
        GameVersion game,
        Platform platform,
        IEnumerable<Asset> assets,
        bool includeHipb = true)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var staging = new Archive(
            platform,
            game,
            new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            "2004-05-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

        var layerIndex = staging.AddLayer(LayerType.Default);
        foreach (var asset in assets)
            staging.AddNewAsset(asset, layerIndex);

        var records = staging.Assets.Select(asset =>
        {
            asset.SetGame(game);
            return AssetService.BuildAssetRecord(asset, platform);
        }).ToList();
        var package = ArchiveService.GeneratePackage(
            platform,
            game,
            new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            "2004-05-01");

        var container = new ArchiveContainer(
            game: game,
            platform: platform,
            package: package,
            assets: records,
            layers:
            [
                new ArchiveLayerEntry
                {
                    Type = LayerType.Default,
                    AssetIds = records.Select(r => r.AssetID).ToList(),
                    DebugValue = -1
                }
            ],
            hipb: includeHipb
                ? new ArchiveHipbMetadata
                {
                    ScoobyPlatform = platform,
                    IncrediblesGame = game
                }
                : null);

        new EvilHopContainerAdapter().Save(container, path, includeHipb: includeHipb);
    }

    private static byte[] ReadDeterministicArchiveSnapshot(string path, GameVersion game)
    {
        var adapter = new EvilHopContainerAdapter();
        var container = adapter.Load(path, knownGame: game);
        Assert.NotEmpty(container.Assets);

        // Normalize PMOD modified timestamp so byte comparison is immune to wall-clock second boundaries.
        var normalized = new ArchiveContainer(
            game: container.Game,
            platform: container.Platform,
            package: container.Package with { ModifiedDate = 0 },
            assets: container.Assets,
            layers: container.Layers,
            hipb: container.Hipb,
            assetTableInf: container.AssetTableInf,
            layerTableInf: container.LayerTableInf);
        return adapter.SaveToBytes(normalized, includeHipb: true);
    }

    private sealed class RecordingProgressBar : IProgressBar
    {
        public int SetCount { get; private set; }
        public int StepCount { get; private set; }
        public List<string> Labels { get; } = [];

        public void SetProgressBar(int min, int max, int step) => SetCount++;

        public void PerformStep(string label = "")
        {
            StepCount++;
            Labels.Add(label ?? "");
        }
    }
}
