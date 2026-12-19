using EvilHop.Serialization;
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
using System.Threading;
using Xunit;
using Archive = IndustrialPark.Archives.Archive;
using Asset = IndustrialPark.Assets.Asset;
using RandomizerEngine = IndustrialPark.Randomizer.Randomizer;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class RandomizerArchiveDisposalAndHelpersTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_disposal_helpers_{Guid.NewGuid():N}");

    public RandomizerArchiveDisposalAndHelpersTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Fact]
    public void Archive_ImplementsIDisposable_AndDisposeIsIdempotent()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            "2004-05-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

        Assert.IsAssignableFrom<IDisposable>(archive);
        Assert.False(archive.IsDisposed);
        Assert.NotNull(archive.LiveAssetSession);

        int layerIndex = archive.AddLayer(LayerType.Default);
        archive.AddNewAsset(new AssetTIMR("DISPOSE_TEST_TIMR") { Time = 1.0f }, layerIndex);

        using (archive)
        {
            Assert.False(archive.IsDisposed);
            Assert.NotNull(archive.LiveAssetSession);
        }

        Assert.True(archive.IsDisposed);
        Assert.Null(archive.LiveAssetSession);

        // Calling Dispose() a second time must be a safe no-op.
        var ex = Record.Exception(() => archive.Dispose());
        Assert.Null(ex);
        Assert.True(archive.IsDisposed);
        Assert.Null(archive.LiveAssetSession);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Randomizer_PerformWithResult_DisposesEveryOpenedArchiveAcrossAllOpenHipFilePaths(bool enableWarps)
    {
        var backupDir = Path.Combine(tempRoot, $"dispose_all_backup_{enableWarps}");
        var destDir = Path.Combine(tempRoot, $"dispose_all_dest_{enableWarps}");
        Directory.CreateDirectory(destDir);

        // Populate all archive paths exercised by PerformDirRandomizer:
        // 1) level .hip files (pass 1 scan when Warps=true OR probe when Warps=false, plus pass 2)
        // 2) boot.hip
        // 3) sp/sppa.hop, sp/spsb.hop, sp/spsc.hop
        // 4) mn/mnu5.hip, mn/mnu4.hip
        WriteSyntheticHip(Path.Combine(backupDir, "boot.hip"), GameVersion.BFBB, Platform.GameCube, [new AssetTIMR("BOOT_TIMR") { Time = 1f }]);
        WriteSyntheticHip(Path.Combine(backupDir, "sp", "sppa.hop"), GameVersion.BFBB, Platform.GameCube, [new AssetTIMR("SPPA_TIMR") { Time = 1f }]);
        WriteSyntheticHip(Path.Combine(backupDir, "sp", "spsb.hop"), GameVersion.BFBB, Platform.GameCube, [new AssetTIMR("SPSB_TIMR") { Time = 1f }]);
        WriteSyntheticHip(Path.Combine(backupDir, "sp", "spsc.hop"), GameVersion.BFBB, Platform.GameCube, [new AssetTIMR("SPSC_TIMR") { Time = 1f }]);
        WriteSyntheticHip(Path.Combine(backupDir, "mn", "mnu5.hip"), GameVersion.BFBB, Platform.GameCube, [new AssetTIMR("MNU5_TIMR") { Time = 1f }]);
        WriteSyntheticHip(Path.Combine(backupDir, "mn", "mnu4.hip"), GameVersion.BFBB, Platform.GameCube, [new AssetTIMR("MNU4_TIMR") { Time = 1f }]);
        WriteSyntheticHip(Path.Combine(backupDir, "bb", "bb01.hip"), GameVersion.BFBB, Platform.GameCube, CreateLevelAssets("JF01"));
        WriteSyntheticHip(Path.Combine(backupDir, "jf", "jf01.hip"), GameVersion.BFBB, Platform.GameCube, CreateLevelAssets("BB01"));

        var randomizer = new RandomizerEngine(0);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.Warps = enableWarps;
        randomizer.settings.Timers = true;
        randomizer.settings.timerMin = 0.5f;
        randomizer.settings.timerMax = 2.0f;
        randomizer.settings.PlayerSounds = true;
        randomizer.SetSeed("dispose-all-sites");

        var openedArchives = new List<RandomizableArchive>();
        randomizer.OnArchiveOpenedForTesting = openedArchives.Add;

        var host = new HeadlessRandomizerHost(editorFilesFolder: tempRoot);
        var result = randomizer.PerformWithResult(backupDir, destDir, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);

        Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);

        // Expected archive opens:
        // Warps=true:  2 (pass 1) + 1 (boot) + 3 (sppa/spsb/spsc) + 1 (mnu5) + 1 (mnu4) + 2 (pass 2) = 10
        // Warps=false: 1 (probe)  + 1 (boot) + 3 (sppa/spsb/spsc) + 1 (mnu5) + 1 (mnu4) + 2 (pass 2) = 9
        int expectedCount = enableWarps ? 10 : 9;
        Assert.Equal(expectedCount, openedArchives.Count);
        Assert.All(openedArchives, archive =>
        {
            Assert.True(archive.IsDisposed, $"Archive '{archive.CurrentFilePath}' was not disposed.");
            Assert.Null(archive.LiveAssetSession);
        });
    }

    [Fact]
    public void Randomizer_PerformWithResult_DisposesOpenArchiveOnCancellationAndFailure()
    {
        var backupDir = Path.Combine(tempRoot, "dispose_fail_backup");
        var destDir = Path.Combine(tempRoot, "dispose_fail_dest");
        Directory.CreateDirectory(destDir);

        WriteSyntheticHip(Path.Combine(backupDir, "bb", "bb01.hip"), GameVersion.BFBB, Platform.GameCube, CreateLevelAssets("JF01"));
        WriteSyntheticHip(Path.Combine(backupDir, "jf", "jf01.hip"), GameVersion.BFBB, Platform.GameCube, CreateLevelAssets("BB01"));

        // 1) Cancellation mid-pass while an archive is open in pass 1.
        {
            var randomizer = new RandomizerEngine(0);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Warps = true;
            randomizer.SetSeed("cancel-mid-run");

            var openedArchives = new List<RandomizableArchive>();
            randomizer.OnArchiveOpenedForTesting = openedArchives.Add;

            using var cts = new CancellationTokenSource();
            var cancelingProgress = new CallbackProgressBar(label =>
            {
                if (label.Contains("Opening", StringComparison.Ordinal))
                {
                    cts.Cancel();
                    cts.Token.ThrowIfCancellationRequested();
                }
            });

            var result = randomizer.PerformWithResult(backupDir, destDir, cancelingProgress, new HeadlessRandomizerHost(editorFilesFolder: tempRoot), cts.Token);

            Assert.Equal(RandomizerRunStatus.Canceled, result.Status);
            Assert.NotEmpty(openedArchives);
            Assert.All(openedArchives, archive => Assert.True(archive.IsDisposed));
        }

        // 2) Exception thrown while an archive is open in pass 2.
        {
            var randomizer = new RandomizerEngine(0);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Timers = true;
            randomizer.settings.timerMin = 0.5f;
            randomizer.settings.timerMax = 2.0f;
            randomizer.SetSeed("fail-mid-run");

            var openedArchives = new List<RandomizableArchive>();
            randomizer.OnArchiveOpenedForTesting = openedArchives.Add;

            var throwingProgress = new CallbackProgressBar(label =>
            {
                if (label.Contains("Randomizing", StringComparison.Ordinal))
                    throw new InvalidOperationException("Simulated failure during pass 2.");
            });

            var result = randomizer.PerformWithResult(backupDir, destDir, throwingProgress, new HeadlessRandomizerHost(editorFilesFolder: tempRoot), TestContext.Current.CancellationToken);

            Assert.Equal(RandomizerRunStatus.Failed, result.Status);
            Assert.IsType<InvalidOperationException>(result.Error);
            Assert.NotEmpty(openedArchives);
            Assert.All(openedArchives, archive => Assert.True(archive.IsDisposed));
        }
    }

    [Theory]
    [InlineData("bc05", "gy04", "b302", "b303", "pg12", "s005", "s006")]
    [InlineData("BC05", "GY04", "B302", "B303", "PG12", "S005", "S006")]
    [InlineData("Bc05", "gY04", "b302", "B303", "Pg12", "s005", "S006")]
    public void RandomizerBootLevelResolver_ExcludesDisallowedLevelsRegardlessOfCasing(
        string d1, string d2, string d3, string d4, string d5, string d6, string d7)
    {
        var disallowed = new[] { d1, d2, d3, d4, d5, d6, d7 };
        var disallowedSet = new HashSet<string>(disallowed, StringComparer.OrdinalIgnoreCase);

        Assert.Empty(RandomizerBootLevelResolver.FilterCandidates(disallowed));
        Assert.Null(RandomizerBootLevelResolver.ResolveBootLevel(
            BootLevelMode.Random,
            "HB01",
            GameVersion.BFBB,
            effectiveUnlockCharacters: false,
            disallowed,
            new Random(42)));

        var candidatesWithAllowed = disallowed.Concat(["bb01", "jf01"]).ToArray();
        var filtered = RandomizerBootLevelResolver.FilterCandidates(candidatesWithAllowed);
        Assert.Equal(["bb01", "jf01"], filtered);

        for (int seed = 0; seed < 50; seed++)
        {
            string selected = RandomizerBootLevelResolver.ResolveBootLevel(
                BootLevelMode.Random,
                "HB01",
                GameVersion.BFBB,
                effectiveUnlockCharacters: false,
                candidatesWithAllowed,
                new Random(seed));

            Assert.NotNull(selected);
            Assert.DoesNotContain(selected, disallowedSet);
        }
    }

    [Fact]
    public void Randomizer_PerformWithResult_RandomBootLevelNeverSelectsDisallowedLowercaseFiles()
    {
        var backupDir = Path.Combine(tempRoot, "boot_filter_backup");
        var destDir = Path.Combine(tempRoot, "boot_filter_dest");
        Directory.CreateDirectory(destDir);

        string[] disallowedLevels = ["bc05", "gy04", "b302", "b303", "pg12", "s005", "s006"];
        foreach (string level in disallowedLevels)
        {
            string folder = level.Substring(0, 2);
            WriteSyntheticHip(
                Path.Combine(backupDir, folder, $"{level}.hip"),
                GameVersion.BFBB,
                Platform.GameCube,
                [new AssetTIMR($"TIMR_{level}") { Time = 1.0f }]);
        }

        WriteSyntheticHip(
            Path.Combine(backupDir, "bb", "bb01.hip"),
            GameVersion.BFBB,
            Platform.GameCube,
            [new AssetTIMR("TIMR_bb01") { Time = 1.0f }]);

        var host = new HeadlessRandomizerHost(editorFilesFolder: tempRoot);

        for (int seed = 1; seed <= 10; seed++)
        {
            var randomizer = new RandomizerEngine(0);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.bootLevelMode = BootLevelMode.Random;
            randomizer.SetSeed($"boot-filter-seed-{seed}");

            var result = randomizer.PerformWithResult(backupDir, destDir, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);

            Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
            var bootLine = result.Ini.Split('\n').Single(l => l.StartsWith("BOOT=", StringComparison.Ordinal));
            Assert.Equal("BOOT=bb01", bootLine);
        }
    }

    [Fact]
    public void RandomizerPathMapper_HandlesNullEmptyTrailingSeparatorsMixedSeparatorsAndCasing()
    {
        var baseDir = Path.Combine(tempRoot, "PathCases");
        var backupDir = Path.Combine(baseDir, "Backup");
        var destDir = Path.Combine(baseDir, "Dest");
        var sourceFile = Path.Combine(backupDir, "bb", "bb01.hip");
        var hopFile = Path.Combine(backupDir, "bb", "bb01.HOP");

        // Null and empty backupDir fall back to destinationDir and report in-place.
        Assert.Equal(Path.GetFullPath(destDir), RandomizerPathMapper.ResolveSourceRoot(null, destDir));
        Assert.Equal(Path.GetFullPath(destDir), RandomizerPathMapper.ResolveSourceRoot("", destDir));
        Assert.True(RandomizerPathMapper.IsInPlace(null, destDir));
        Assert.True(RandomizerPathMapper.IsInPlace("", destDir));
        Assert.Equal(
            Path.Combine(Path.GetFullPath(destDir), "bb", "bb01.hip"),
            RandomizerPathMapper.MapToDestination(null, destDir, Path.Combine(destDir, "bb", "bb01.hip")));
        Assert.Equal(
            Path.Combine("bb", "bb01.HOP"),
            RandomizerPathMapper.GetRelativePathFromSource("", destDir, Path.Combine(destDir, "bb", "bb01.HOP")));

        // Trailing slashes on backupDir and destinationDir.
        string trailingBackup = backupDir + Path.DirectorySeparatorChar;
        string trailingDest = destDir + Path.DirectorySeparatorChar;
        Assert.Equal(
            Path.Combine(Path.GetFullPath(destDir), "bb", "bb01.hip"),
            RandomizerPathMapper.MapToDestination(trailingBackup, trailingDest, sourceFile));
        Assert.Equal(
            Path.Combine("bb", "bb01.HOP"),
            RandomizerPathMapper.GetRelativePathFromSource(trailingBackup, trailingDest, hopFile));
        Assert.False(RandomizerPathMapper.IsInPlace(trailingBackup, trailingDest));

        // Mixed directory separators (\ and /).
        string mixedBackup = baseDir + "\\Backup/";
        string mixedSourceFile = baseDir + "/Backup\\bb/bb01.hip";
        Assert.Equal(
            Path.Combine(Path.GetFullPath(destDir), "bb", "bb01.hip"),
            RandomizerPathMapper.MapToDestination(mixedBackup, destDir, mixedSourceFile));
        Assert.True(RandomizerPathMapper.IsInPlace(destDir + "/", destDir + "\\"));

        // Casing differences between backupDir and CurrentFilePath.
        string differentlyCasedBackup = Path.Combine(baseDir, "BACKUP");
        string differentlyCasedSource = Path.Combine(baseDir, "backup", "bb", "bb01.hip");
        Assert.Equal(
            Path.Combine(Path.GetFullPath(destDir), "bb", "bb01.hip"),
            RandomizerPathMapper.MapToDestination(differentlyCasedBackup, destDir, differentlyCasedSource));
        Assert.Equal(
            Path.Combine("bb", "bb01.HOP"),
            RandomizerPathMapper.GetRelativePathFromSource(differentlyCasedBackup, destDir, Path.Combine(baseDir, "backup", "bb", "bb01.HOP")));
        Assert.True(RandomizerPathMapper.IsInPlace(Path.Combine(baseDir, "DEST"), destDir));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Randomizer_PerformWithResult_SucceedsInPlaceWhenBackupDirIsNullOrEmpty(string backupDir)
    {
        var destDir = Path.Combine(tempRoot, $"inplace_{(backupDir == null ? "null" : "empty")}");
        WriteSyntheticHip(Path.Combine(destDir, "bb", "bb01.hip"), GameVersion.BFBB, Platform.GameCube, CreateLevelAssets("BB01"));
        WriteSyntheticHip(
            Path.Combine(destDir, "bb", "bb01.HOP"),
            GameVersion.BFBB,
            Platform.GameCube,
            [new AssetGeneric("HOP_INPLACE", AssetType.RawImage, [1, 2, 3, 4])]);

        var randomizer = new RandomizerEngine(0);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.Timers = true;
        randomizer.settings.timerMin = 0.5f;
        randomizer.settings.timerMax = 2.0f;
        randomizer.SetSeed("inplace-null-empty");

        var result = randomizer.PerformWithResult(backupDir, destDir, NullProgressBar.Instance, new HeadlessRandomizerHost(editorFilesFolder: tempRoot), TestContext.Current.CancellationToken);

        Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
        Assert.Equal(Path.Combine("bb", "bb01.HOP"), result.RemoveFiles);
        Assert.True(File.Exists(Path.Combine(destDir, "bb", "bb01.hip")));
        Assert.False(File.Exists(Path.Combine(destDir, "bb", "bb01.HOP")));
    }

    [Fact]
    public void Randomizer_PerformWithResult_SucceedsWithTrailingSlashAndMixedSeparatorBackupDir()
    {
        var backupDir = Path.Combine(tempRoot, "trailing_backup");
        var destDir = Path.Combine(tempRoot, "trailing_dest");
        Directory.CreateDirectory(destDir);

        WriteSyntheticHip(Path.Combine(backupDir, "bb", "bb01.hip"), GameVersion.BFBB, Platform.GameCube, CreateLevelAssets("BB01"));
        WriteSyntheticHip(
            Path.Combine(backupDir, "bb", "bb01.HOP"),
            GameVersion.BFBB,
            Platform.GameCube,
            [new AssetGeneric("HOP_TRAILING", AssetType.RawImage, [5, 6, 7, 8])]);

        var randomizer = new RandomizerEngine(0);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.Timers = true;
        randomizer.settings.timerMin = 0.5f;
        randomizer.settings.timerMax = 2.0f;
        randomizer.SetSeed("trailing-slash-seed");

        string backupWithTrailingSlash = backupDir + Path.DirectorySeparatorChar;
        var result = randomizer.PerformWithResult(backupWithTrailingSlash, destDir + Path.DirectorySeparatorChar, NullProgressBar.Instance, new HeadlessRandomizerHost(editorFilesFolder: tempRoot), TestContext.Current.CancellationToken);

        Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
        Assert.Equal(Path.Combine("bb", "bb01.HOP"), result.RemoveFiles);
        Assert.True(File.Exists(Path.Combine(destDir, "bb", "bb01.hip")));
        // Backup .HOP must remain untouched because backupDir != destinationDir.
        Assert.True(File.Exists(Path.Combine(backupDir, "bb", "bb01.HOP")));
    }

    [Fact]
    public void RandomizerRunSettings_DerivesEffectiveSettingsWithoutMutatingLiveSettings()
    {
        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.PlayerCharacters = true;
        settings.UnlockCharacters = false;
        settings.skipFiles = ["hb10", "HB10", "db05"];
        settings.skipFilesWarps = ["gy04", "GY04"];

        var runSettings = RandomizerRunSettings.From(settings);

        Assert.True(runSettings.UnlockCharacters);
        Assert.Equal(["hb10", "db05", "hb05"], runSettings.SkipFiles);
        Assert.Equal(["gy04"], runSettings.SkipFilesWarps);
        Assert.Equal(["hb10", "db05", "hb05", "gy04"], runSettings.CombinedWarpSkipFiles);

        // Live settings must remain untouched.
        Assert.False(settings.UnlockCharacters);
        Assert.Equal(["hb10", "HB10", "db05"], settings.skipFiles);
        Assert.Equal(["gy04", "GY04"], settings.skipFilesWarps);

        // If HB05 is already present in uppercase, hb05 must not be duplicated.
        settings.skipFiles = ["HB05", "hb10"];
        var dedupRunSettings = RandomizerRunSettings.From(settings);
        Assert.Equal(["HB05", "hb10"], dedupRunSettings.SkipFiles);
    }

    [Fact]
    public void Randomizer_PerformWithResult_RepeatedRunsLeaveSettingsUnchangedAndDoNotDuplicateHb05()
    {
        var backupDir = Path.Combine(tempRoot, "repeat_backup");
        var customEditorFiles = Path.Combine(tempRoot, "repeat_editor_files");
        var utilityDir = Path.Combine(customEditorFiles, "BattleForBikiniBottom", "GameCube", "Utility");
        WriteSyntheticHip(Path.Combine(utilityDir, "patrick.hip"), GameVersion.BFBB, Platform.GameCube, [new AssetTIMR("PATRICK_UTIL") { Time = 1.0f }]);
        WriteSyntheticHip(Path.Combine(utilityDir, "sandy.hip"), GameVersion.BFBB, Platform.GameCube, [new AssetTIMR("SANDY_UTIL") { Time = 1.0f }]);

        WriteSyntheticHip(Path.Combine(backupDir, "bb", "bb01.hip"), GameVersion.BFBB, Platform.GameCube, CreateLevelAssets("BB01"));
        WriteSyntheticHip(Path.Combine(backupDir, "hb", "hb05.hip"), GameVersion.BFBB, Platform.GameCube, CreateLevelAssets("BB01"));

        var randomizer = new RandomizerEngine(0);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = ["hb10"];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.PlayerCharacters = true;
        randomizer.settings.UnlockCharacters = false;
        randomizer.settings.bootLevelMode = BootLevelMode.Set;
        randomizer.settings.BootLevel = "HB00";
        randomizer.settings.Timers = true;
        randomizer.settings.timerMin = 0.5f;
        randomizer.settings.timerMax = 2.0f;
        randomizer.SetSeed("repeat-run-seed");

        var host = new HeadlessRandomizerHost(editorFilesFolder: customEditorFiles);

        for (int run = 1; run <= 2; run++)
        {
            var destDir = Path.Combine(tempRoot, $"repeat_dest_{run}");
            Directory.CreateDirectory(destDir);

            var result = randomizer.PerformWithResult(backupDir, destDir, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);

            Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
            Assert.Contains("BOOT=HB02", result.Ini);

            // hb05 was skipped during randomization because effective UnlockCharacters was true.
            Assert.True(File.Exists(Path.Combine(destDir, "bb", "bb01.hip")));
            Assert.False(File.Exists(Path.Combine(destDir, "hb", "hb05.hip")));

            // Live settings remain completely unchanged after each run.
            Assert.False(randomizer.settings.UnlockCharacters);
            Assert.Equal(["hb10"], randomizer.settings.skipFiles);
            Assert.Equal("HB00", randomizer.settings.BootLevel);

            // settings.json serializes cleanly and does not duplicate hb05.
            string settingsJson = File.ReadAllText(Path.Combine(destDir, "settings.json"));
            var deserialized = JsonConvert.DeserializeObject<RandomizerEngine>(settingsJson);
            Assert.NotNull(deserialized);
            Assert.False(deserialized.settings.UnlockCharacters);
            Assert.Equal(["hb10"], deserialized.settings.skipFiles);
            Assert.Equal("HB00", deserialized.settings.BootLevel);
        }
    }

    private static List<Asset> CreateLevelAssets(string warpDestinationLevel)
    {
        return
        [
            new AssetTIMR("TEST_TIMR_01") { Time = 5.0f },
            new AssetPORT("TEST_PORT_01") { DestinationLevel = warpDestinationLevel }
        ];
    }

    private static void WriteSyntheticHip(
        string path,
        GameVersion game,
        Platform platform,
        IEnumerable<Asset> assets)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var staging = new Archive(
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

        var records = staging.Hosts.Select(host => host.ToAssetRecord(game, platform)).ToList();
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
            hipb: new ArchiveHipbMetadata
            {
                ScoobyPlatform = platform,
                IncrediblesGame = game
            });

        new EvilHopContainerAdapter().Save(container, path, includeHipb: true);
    }

    private sealed class CallbackProgressBar : IProgressBar
    {
        private readonly Action<string> onStep;

        public CallbackProgressBar(Action<string> onStep)
        {
            this.onStep = onStep;
        }

        public void SetProgressBar(int min, int max, int step) { }

        public void PerformStep(string label = "")
        {
            onStep?.Invoke(label ?? "");
        }
    }
}
