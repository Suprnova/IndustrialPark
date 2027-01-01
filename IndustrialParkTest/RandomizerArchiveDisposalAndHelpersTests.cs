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
        Assert.NotNull(archive.EvilHopArchive);

        int layerIndex = archive.AddLayer(LayerType.Default);
        archive.AddNewAssetHost(
            AssetHost.FromEvilHop(
                new EvilHop.Assets.TimerAsset
                {
                    Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("DISPOSE_TEST_TIMR")),
                    Name = "DISPOSE_TEST_TIMR",
                    Seconds = 1.0f
                },
                GameVersion.BFBB,
                Platform.GameCube),
            layerIndex);

        using (archive)
        {
            Assert.False(archive.IsDisposed);
        }

        Assert.True(archive.IsDisposed);

        // Calling Dispose() a second time must be a safe no-op.
        var ex = Record.Exception(() => archive.Dispose());
        Assert.Null(ex);
        Assert.True(archive.IsDisposed);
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
        WriteSyntheticHip(Path.Combine(backupDir, "boot.hip"), GameVersion.BFBB, Platform.GameCube, [CreateTimerRawAsset("BOOT_TIMR", 1f)]);
        WriteSyntheticHip(Path.Combine(backupDir, "sp", "sppa.hop"), GameVersion.BFBB, Platform.GameCube, [CreateTimerRawAsset("SPPA_TIMR", 1f)]);
        WriteSyntheticHip(Path.Combine(backupDir, "sp", "spsb.hop"), GameVersion.BFBB, Platform.GameCube, [CreateTimerRawAsset("SPSB_TIMR", 1f)]);
        WriteSyntheticHip(Path.Combine(backupDir, "sp", "spsc.hop"), GameVersion.BFBB, Platform.GameCube, [CreateTimerRawAsset("SPSC_TIMR", 1f)]);
        WriteSyntheticHip(Path.Combine(backupDir, "mn", "mnu5.hip"), GameVersion.BFBB, Platform.GameCube, [CreateTimerRawAsset("MNU5_TIMR", 1f)]);
        WriteSyntheticHip(Path.Combine(backupDir, "mn", "mnu4.hip"), GameVersion.BFBB, Platform.GameCube, [CreateTimerRawAsset("MNU4_TIMR", 1f)]);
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
                [CreateTimerRawAsset($"TIMR_{level}", 1.0f)]);
        }

        WriteSyntheticHip(
            Path.Combine(backupDir, "bb", "bb01.hip"),
            GameVersion.BFBB,
            Platform.GameCube,
            [CreateTimerRawAsset("TIMR_bb01", 1.0f)]);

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
        WriteSyntheticHip(Path.Combine(utilityDir, "patrick.hip"), GameVersion.BFBB, Platform.GameCube, [CreateTimerRawAsset("PATRICK_UTIL", 1.0f)]);
        WriteSyntheticHip(Path.Combine(utilityDir, "sandy.hip"), GameVersion.BFBB, Platform.GameCube, [CreateTimerRawAsset("SANDY_UTIL", 1.0f)]);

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

    [Fact]
    public void Randomizer_Pass1_WarpsOnly_DecodesOnlyPortalHostsAndMatchesUnfilteredWarpExtraction()
    {
        var backupDir = Path.Combine(tempRoot, "pass1_warps_only_backup");
        var destDir = Path.Combine(tempRoot, "pass1_warps_only_dest");
        Directory.CreateDirectory(destDir);

        string bb01Path = Path.Combine(backupDir, "bb", "bb01.hip");
        string jf01Path = Path.Combine(backupDir, "jf", "jf01.hip");

        WriteSyntheticHip(bb01Path, GameVersion.BFBB, Platform.GameCube, CreateMixedLevelAssets("JF01", "HB01"));
        WriteSyntheticHip(jf01Path, GameVersion.BFBB, Platform.GameCube, CreateMixedLevelAssets("BB01", "GL01"));

        // Collect unfiltered reference warps directly from both archives.
        var expectedWarps = new HashSet<string>();
        foreach (string path in new[] { bb01Path, jf01Path })
        {
            using var unfiltered = RandomizableArchive.Open(path, new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance
            }, new Random(1), tempRoot);
            foreach (string warp in unfiltered.GetWarpNames([]))
                expectedWarps.Add(warp);
        }

        var randomizer = new RandomizerEngine(0);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.Warps = true;
        randomizer.settings.Include_MonsterTokens = false;
        randomizer.SetSeed("pass1-warps-only");

        var opens = new List<OpenedArchiveSnapshot>();
        randomizer.OnArchiveOpenedForTesting = archive => opens.Add(CaptureOpenSnapshot(archive));

        var progress = new RecordingProgressBar();
        var result = randomizer.PerformWithResult(backupDir, destDir, progress, new HeadlessRandomizerHost(editorFilesFolder: tempRoot), TestContext.Current.CancellationToken);

        Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
        Assert.Equal(progress.Max, progress.StepCount);

        // 2 Pass 1 opens + 2 Pass 2 opens = 4 total opens.
        Assert.Equal(4, opens.Count);

        var pass1Opens = opens.Take(2).ToList();
        var pass2Opens = opens.Skip(2).ToList();

        Assert.All(pass1Opens, open =>
        {
            Assert.Equal(2, open.HostCount);
            Assert.Equal([AssetType.Portal], open.AssetTypes);
        });

        // Pass 2 opens must remain completely unfiltered (2 portals + timer + counter + model + texture = 6 assets).
        Assert.All(pass2Opens, open =>
        {
            Assert.Equal(6, open.HostCount);
            Assert.Contains(AssetType.Timer, open.AssetTypes);
            Assert.Contains(AssetType.Counter, open.AssetTypes);
            Assert.Contains(AssetType.Model, open.AssetTypes);
            Assert.Contains(AssetType.Texture, open.AssetTypes);
            Assert.Contains(AssetType.Portal, open.AssetTypes);
        });

        Assert.All(opens, open => Assert.True(open.Archive.IsDisposed));

        // Verify warps_log.txt contains the exact same warp destinations as unfiltered extraction.
        string warpsLog = File.ReadAllText(Path.Combine(destDir, "warps_log.txt"));
        foreach (string warp in expectedWarps)
            Assert.Contains($"[:{warp}]", warpsLog);

        // Verify saved Pass 2 archives retained all 6 assets.
        using var savedBb01 = RandomizableArchive.Open(Path.Combine(destDir, "bb", "bb01.hip"), new ArchiveOpenOptions
        {
            Subscriptions = false,
            Host = HeadlessArchiveHost.Instance
        }, new Random(1), tempRoot);
        Assert.Equal(6, savedBb01.Hosts.Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Randomizer_Pass1_ScoobyMonsterTokens_FiltersToModelAndTextureAndPreservesExtraction(bool enableWarps)
    {
        var backupDir = Path.Combine(tempRoot, $"pass1_scooby_tokens_backup_{enableWarps}");
        var destDir = Path.Combine(tempRoot, $"pass1_scooby_tokens_dest_{enableWarps}");
        Directory.CreateDirectory(destDir);

        string b001Path = Path.Combine(backupDir, "b0", "b001.hip");
        string h003Path = Path.Combine(backupDir, "h0", "h003.hip");

        WriteSyntheticHip(b001Path, GameVersion.N100F, Platform.GameCube, CreateMixedLevelAssets("H003"));
        WriteSyntheticHip(h003Path, GameVersion.N100F, Platform.GameCube, CreateMixedLevelAssets("B001"));

        // Verify filtered GetMonsterTokens output matches unfiltered output on b001.hip.
        var unfilteredTokens = new Dictionary<uint, List<AssetHost>>();
        var filteredTokens = new Dictionary<uint, List<AssetHost>>();
        using (var unfiltered = RandomizableArchive.Open(b001Path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            Host = HeadlessArchiveHost.Instance
        }, new Random(1), tempRoot))
        {
            unfiltered.GetMonsterTokens(unfilteredTokens);
        }
        using (var filtered = RandomizableArchive.Open(b001Path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            Host = HeadlessArchiveHost.Instance,
            AssetTypeFilter = static kind => kind.AssetType == AssetType.Model || kind.AssetType == AssetType.Texture
        }, new Random(1), tempRoot))
        {
            filtered.GetMonsterTokens(filteredTokens);
        }
        Assert.NotEmpty(unfilteredTokens);
        Assert.Equal(unfilteredTokens.Keys.OrderBy(k => k), filteredTokens.Keys.OrderBy(k => k));
        foreach (uint key in unfilteredTokens.Keys)
            Assert.Equal(
                unfilteredTokens[key].Select(h => h.AssetID).OrderBy(id => id),
                filteredTokens[key].Select(h => h.AssetID).OrderBy(id => id));

        var randomizer = new RandomizerEngine(1);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.Warps = enableWarps;
        randomizer.settings.Include_MonsterTokens = true;
        randomizer.SetSeed("pass1-scooby-tokens");

        var opens = new List<OpenedArchiveSnapshot>();
        randomizer.OnArchiveOpenedForTesting = archive => opens.Add(CaptureOpenSnapshot(archive));

        var progress = new RecordingProgressBar();
        var result = randomizer.PerformWithResult(backupDir, destDir, progress, new HeadlessRandomizerHost(editorFilesFolder: tempRoot), TestContext.Current.CancellationToken);

        Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
        Assert.Equal(progress.Max, progress.StepCount);

        // Pass 2 always opens both archives (last 2 opens); earlier opens are Pass 1.
        Assert.True(opens.Count >= 3);
        var pass1Opens = opens.Take(opens.Count - 2).ToList();
        var pass2Opens = opens.Skip(opens.Count - 2).ToList();

        var b001Pass1 = Assert.Single(pass1Opens, o => o.LevelName == "b001");
        if (enableWarps)
        {
            Assert.Equal(3, b001Pass1.HostCount);
            Assert.Equal([AssetType.Model, AssetType.Portal, AssetType.Texture], b001Pass1.AssetTypes.OrderBy(t => t.ToString()).ToArray());

            var h003Pass1 = Assert.Single(pass1Opens, o => o.LevelName == "h003");
            Assert.Equal(1, h003Pass1.HostCount);
            Assert.Equal([AssetType.Portal], h003Pass1.AssetTypes);
        }
        else
        {
            Assert.Equal(2, b001Pass1.HostCount);
            Assert.Equal([AssetType.Model, AssetType.Texture], b001Pass1.AssetTypes.OrderBy(t => t.ToString()).ToArray());

            var h003Pass1 = pass1Opens.SingleOrDefault(o => o.LevelName == "h003");
            if (h003Pass1 != null)
            {
                // Only opened if filesystem enumeration visited h003 before platformVerified; must decode 0 hosts.
                Assert.Same(pass1Opens[0], h003Pass1);
                Assert.Equal(0, h003Pass1.HostCount);
                Assert.Empty(h003Pass1.AssetTypes);
            }
        }

        // Pass 2 opens must remain unfiltered (5 assets: 1 portal + timer + counter + model + texture).
        Assert.All(pass2Opens, open => Assert.Equal(5, open.HostCount));
        Assert.All(opens, open => Assert.True(open.Archive.IsDisposed));
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.GameCube, "G.CheatPlayerSwitch=")]
    [InlineData(GameVersion.N100F, Platform.PlayStation2, "eSPECIAL_Spring=")]
    public void Randomizer_NonPass1Probe_DecodesZeroHostsWhileDetectingGameAndPlatform(
        GameVersion expectedGame,
        Platform expectedPlatform,
        string expectedIniKeyPrefix)
    {
        var backupDir = Path.Combine(tempRoot, $"probe_only_backup_{expectedGame}_{expectedPlatform}");
        var destDir = Path.Combine(tempRoot, $"probe_only_dest_{expectedGame}_{expectedPlatform}");
        Directory.CreateDirectory(destDir);

        WriteSyntheticHip(Path.Combine(backupDir, "bb", "bb01.hip"), expectedGame, expectedPlatform, CreateMixedLevelAssets("JF01"));
        WriteSyntheticHip(Path.Combine(backupDir, "jf", "jf01.hip"), expectedGame, expectedPlatform, CreateMixedLevelAssets("BB01"));

        var randomizer = new RandomizerEngine(expectedGame == GameVersion.N100F ? 1 : 0);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.Warps = false;
        randomizer.settings.Include_MonsterTokens = false;
        randomizer.SetSeed("probe-zero-hosts");

        var opens = new List<OpenedArchiveSnapshot>();
        randomizer.OnArchiveOpenedForTesting = archive => opens.Add(CaptureOpenSnapshot(archive));

        var progress = new RecordingProgressBar();
        var result = randomizer.PerformWithResult(backupDir, destDir, progress, new HeadlessRandomizerHost(editorFilesFolder: tempRoot), TestContext.Current.CancellationToken);

        Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
        Assert.Equal(progress.Max, progress.StepCount);

        // 1 metadata probe + 2 Pass 2 opens = 3 total opens.
        Assert.Equal(3, opens.Count);

        var probe = opens[0];
        Assert.Equal(0, probe.HostCount);
        Assert.Empty(probe.AssetTypes);
        Assert.Equal(expectedGame, probe.Game);
        Assert.Equal(expectedPlatform, probe.Platform);

        // INI confirms detected GameVersion was propagated downstream.
        Assert.Contains(expectedIniKeyPrefix, result.Ini);

        // Pass 2 opens must remain completely unfiltered (5 assets each).
        Assert.All(opens.Skip(1), open => Assert.Equal(5, open.HostCount));
        Assert.All(opens, open => Assert.True(open.Archive.IsDisposed));
    }

    [Fact]
    public void Randomizer_Pass1_SkipsSkipFilesWarpsAfterPlatformVerifiedAndKeepsProgressAndDisposalAligned()
    {
        var backupDir = Path.Combine(tempRoot, "pass1_skip_warps_backup");
        var destDir = Path.Combine(tempRoot, "pass1_skip_warps_dest");
        Directory.CreateDirectory(destDir);

        WriteSyntheticHip(Path.Combine(backupDir, "bb", "bb01.hip"), GameVersion.BFBB, Platform.GameCube, CreateMixedLevelAssets("JF01"));
        WriteSyntheticHip(Path.Combine(backupDir, "jf", "jf01.hip"), GameVersion.BFBB, Platform.GameCube, CreateMixedLevelAssets("HB01"));
        WriteSyntheticHip(Path.Combine(backupDir, "hb", "hb01.hip"), GameVersion.BFBB, Platform.GameCube, CreateMixedLevelAssets("BB01"));

        // Case 1: All 3 levels are in skipFilesWarps with Warps=true, Include_MonsterTokens=false.
        // Regardless of filesystem enumeration order, the first archive opens with 0 decoded hosts
        // to verify Game/Platform, and the remaining 2 archives are skipped completely in Pass 1.
        {
            var randomizer = new RandomizerEngine(0);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = ["bb01", "jf01", "hb01"];
            randomizer.settings.Warps = true;
            randomizer.settings.Include_MonsterTokens = false;
            randomizer.SetSeed("pass1-skip-all-warps");

            var opens = new List<OpenedArchiveSnapshot>();
            randomizer.OnArchiveOpenedForTesting = archive => opens.Add(CaptureOpenSnapshot(archive));

            var progress = new RecordingProgressBar();
            var result = randomizer.PerformWithResult(backupDir, destDir, progress, new HeadlessRandomizerHost(editorFilesFolder: tempRoot), TestContext.Current.CancellationToken);

            Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
            Assert.Equal(progress.Max, progress.StepCount);

            // 1 Pass 1 metadata probe + 3 Pass 2 opens = 4 total opens (2 Pass 1 opens skipped).
            Assert.Equal(4, opens.Count);
            Assert.Equal(0, opens[0].HostCount);
            Assert.Empty(opens[0].AssetTypes);
            Assert.All(opens.Skip(1), open => Assert.Equal(5, open.HostCount));
            Assert.All(opens, open => Assert.True(open.Archive.IsDisposed));
        }

        // Case 2: Non-Scooby (BFBB) with Include_MonsterTokens=true, Warps=false.
        // First archive decodes only Model/Texture (game not yet verified), remaining 2 are skipped after BFBB is verified.
        {
            var destDir2 = Path.Combine(tempRoot, "pass1_skip_non_scooby_dest");
            Directory.CreateDirectory(destDir2);

            var randomizer = new RandomizerEngine(0);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Warps = false;
            randomizer.settings.Include_MonsterTokens = true;
            randomizer.SetSeed("pass1-non-scooby-tokens");

            var opens = new List<OpenedArchiveSnapshot>();
            randomizer.OnArchiveOpenedForTesting = archive => opens.Add(CaptureOpenSnapshot(archive));

            var progress = new RecordingProgressBar();
            var result = randomizer.PerformWithResult(backupDir, destDir2, progress, new HeadlessRandomizerHost(editorFilesFolder: tempRoot), TestContext.Current.CancellationToken);

            Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
            Assert.Equal(progress.Max, progress.StepCount);

            // 1 Pass 1 open (before platformVerified) + 3 Pass 2 opens = 4 total opens.
            Assert.Equal(4, opens.Count);
            Assert.Equal(2, opens[0].HostCount);
            Assert.Equal([AssetType.Model, AssetType.Texture], opens[0].AssetTypes.OrderBy(t => t.ToString()).ToArray());
            Assert.All(opens.Skip(1), open => Assert.Equal(5, open.HostCount));
            Assert.All(opens, open => Assert.True(open.Archive.IsDisposed));
        }
    }

    [Fact]
    public void RandomizerEvilHopHelpers_TryGetEntityPosition_HandlesEvilHopEntitiesAndRejectsLegacyAndNonEntityHosts()
    {
        var villainPos = new System.Numerics.Vector3(1.5f, 2.5f, 3.5f);
        var villainHost = AssetHost.FromEvilHop(
            new EvilHop.Assets.VillainAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("EVIL_VIL_POS")),
                Name = "EVIL_VIL_POS",
                Position = villainPos
            },
            GameVersion.BFBB,
            Platform.GameCube);

        Assert.True(RandomizerEvilHopHelpers.TryGetEntityPosition(villainHost, out var actualVillainPos));
        Assert.Equal(villainPos, actualVillainPos);

        var platformPos = new System.Numerics.Vector3(-4f, 5f, 6.25f);
        var platformHost = AssetHost.FromEvilHop(
            new EvilHop.Assets.PlatformAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("EVIL_PLAT_POS")),
                Name = "EVIL_PLAT_POS",
                Position = platformPos
            },
            GameVersion.TSSM,
            Platform.GameCube);

        Assert.True(RandomizerEvilHopHelpers.TryGetEntityPosition(platformHost, out var actualPlatformPos));
        Assert.Equal(platformPos, actualPlatformPos);

        var markerHost = AssetHost.FromEvilHop(
            new EvilHop.Assets.MarkerAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("EVIL_MRKR_NON_ENTITY")),
                Name = "EVIL_MRKR_NON_ENTITY",
                Position = new System.Numerics.Vector3(7f, 8f, 9f)
            },
            GameVersion.BFBB,
            Platform.GameCube);

        Assert.False(RandomizerEvilHopHelpers.TryGetEntityPosition(markerHost, out var nonEntityMarkerPos));
        Assert.Equal(default, nonEntityMarkerPos);

        var pointerHost = AssetHost.FromEvilHop(
            new EvilHop.Assets.PointerDynamicAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("EVIL_PTR_NON_ENTITY")),
                Name = "EVIL_PTR_NON_ENTITY",
                Position = new System.Numerics.Vector3(10f, 11f, 12f)
            },
            GameVersion.TSSM,
            Platform.GameCube);

        Assert.False(RandomizerEvilHopHelpers.TryGetEntityPosition(pointerHost, out var nonEntityPointerPos));
        Assert.Equal(default, nonEntityPointerPos);

        var legacyPlatHost = AssetHost.FromLegacy(
            new AssetPLAT("LEGACY_PLAT_POS", new Vector3(1f, 2f, 3f), AssetTemplate.Null),
            Platform.GameCube);
        Assert.False(RandomizerEvilHopHelpers.TryGetEntityPosition(legacyPlatHost, out var legacyPlatPos));
        Assert.Equal(default, legacyPlatPos);

        var legacyVilHost = AssetHost.FromLegacy(
            new AssetVIL("LEGACY_VIL_POS", new Vector3(4f, 5f, 6f), 0u, 0u),
            Platform.GameCube);
        Assert.False(RandomizerEvilHopHelpers.TryGetEntityPosition(legacyVilHost, out var legacyVilPos));
        Assert.Equal(default, legacyVilPos);

        var legacySimpHost = AssetHost.FromLegacy(
            new AssetSIMP("LEGACY_SIMP_POS", new Vector3(7f, 8f, 9f), AssetTemplate.Null),
            Platform.GameCube);
        Assert.False(RandomizerEvilHopHelpers.TryGetEntityPosition(legacySimpHost, out var legacySimpPos));
        Assert.Equal(default, legacySimpPos);
    }

    [Fact]
    public void RandomizerEvilHopHelpers_TryGetPositionableHostPosition_HandlesEvilHopHostsAndRejectsLegacyHosts()
    {
        var villainPos = new System.Numerics.Vector3(1f, 2f, 3f);
        var villainHost = AssetHost.FromEvilHop(
            new EvilHop.Assets.VillainAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("EVIL_POS_VIL")),
                Name = "EVIL_POS_VIL",
                Position = villainPos
            },
            GameVersion.BFBB,
            Platform.GameCube);

        Assert.True(RandomizerEvilHopHelpers.TryGetPositionableHostPosition(villainHost, out var actualVillainPos));
        Assert.Equal(villainPos, actualVillainPos);

        var markerPos = new System.Numerics.Vector3(4f, 5f, 6f);
        var markerHost = AssetHost.FromEvilHop(
            new EvilHop.Assets.MarkerAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("EVIL_POS_MRKR")),
                Name = "EVIL_POS_MRKR",
                Position = markerPos
            },
            GameVersion.N100F,
            Platform.GameCube);

        Assert.True(RandomizerEvilHopHelpers.TryGetPositionableHostPosition(markerHost, out var actualMarkerPos));
        Assert.Equal(markerPos, actualMarkerPos);

        var pointerPos = new System.Numerics.Vector3(7f, 8f, 9f);
        var pointerHost = AssetHost.FromEvilHop(
            new EvilHop.Assets.PointerDynamicAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("EVIL_POS_PTR")),
                Name = "EVIL_POS_PTR",
                Position = pointerPos
            },
            GameVersion.TSSM,
            Platform.GameCube);

        Assert.True(RandomizerEvilHopHelpers.TryGetPositionableHostPosition(pointerHost, out var actualPointerPos));
        Assert.Equal(pointerPos, actualPointerPos);

        var entityPos = new System.Numerics.Vector3(10f, 11f, 12f);
        var entityHost = AssetHost.FromEvilHop(
            new EvilHop.Assets.PlatformAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("EVIL_POS_PLAT")),
                Name = "EVIL_POS_PLAT",
                Position = entityPos
            },
            GameVersion.BFBB,
            Platform.GameCube);

        Assert.True(RandomizerEvilHopHelpers.TryGetPositionableHostPosition(entityHost, out var actualEntityPos));
        Assert.Equal(entityPos, actualEntityPos);

        var timerHost = AssetHost.FromEvilHop(
            new EvilHop.Assets.TimerAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("EVIL_NON_POS_TIMR")),
                Name = "EVIL_NON_POS_TIMR"
            },
            GameVersion.BFBB,
            Platform.GameCube);

        Assert.False(RandomizerEvilHopHelpers.TryGetPositionableHostPosition(timerHost, out var timerPos));
        Assert.Equal(default, timerPos);

        var legacyMarkerHost = AssetHost.FromLegacy(
            new AssetMRKR("LEGACY_POS_MRKR", new Vector3(13f, 14f, 15f)),
            Platform.GameCube);
        Assert.False(RandomizerEvilHopHelpers.TryGetPositionableHostPosition(legacyMarkerHost, out var legacyMarkerPos));
        Assert.Equal(default, legacyMarkerPos);

        var legacyPlatHost = AssetHost.FromLegacy(
            new AssetPLAT("LEGACY_POS_PLAT", new Vector3(16f, 17f, 18f), AssetTemplate.Null),
            Platform.GameCube);
        Assert.False(RandomizerEvilHopHelpers.TryGetPositionableHostPosition(legacyPlatHost, out var legacyPlatPos));
        Assert.Equal(default, legacyPlatPos);

        var legacyVilHost = AssetHost.FromLegacy(
            new AssetVIL("LEGACY_POS_VIL", new Vector3(19f, 20f, 21f), 0u, 0u),
            Platform.GameCube);
        Assert.False(RandomizerEvilHopHelpers.TryGetPositionableHostPosition(legacyVilHost, out var legacyVilPos));
        Assert.Equal(default, legacyVilPos);
    }

    private static OpenedArchiveSnapshot CaptureOpenSnapshot(RandomizableArchive archive) =>
        new(
            archive,
            Path.GetFileNameWithoutExtension(archive.CurrentFilePath).ToLowerInvariant(),
            archive.Game,
            archive.Platform,
            archive.Hosts.Count(),
            archive.Hosts.Select(h => h.AssetType).Distinct().ToArray());

    private static List<Asset> CreateMixedLevelAssets(params string[] warpDestinationLevels)
    {
        var assets = new List<Asset>
        {
            CreateTimerRawAsset("TEST_TIMR_01", 5.0f),
            CreateCounterRawAsset("TEST_CNTR_01"),
            new AssetGeneric("monster_token.dff", AssetType.Model, [1, 2, 3, 4]),
            new AssetGeneric("monster_token_tex.RW3", AssetType.Texture, [5, 6, 7, 8])
        };

        for (int i = 0; i < warpDestinationLevels.Length; i++)
            assets.Add(CreatePortalRawAsset($"TEST_PORT_{i + 1:D2}", warpDestinationLevels[i]));

        return assets;
    }

    private sealed record OpenedArchiveSnapshot(
        RandomizableArchive Archive,
        string LevelName,
        GameVersion Game,
        Platform Platform,
        int HostCount,
        AssetType[] AssetTypes);

    private sealed class RecordingProgressBar : IProgressBar
    {
        public int Max { get; private set; }
        public int StepCount { get; private set; }

        public void SetProgressBar(int min, int max, int step)
        {
            Max = max;
            StepCount = 0;
        }

        public void PerformStep(string label = "")
        {
            StepCount++;
        }
    }

    private static List<Asset> CreateLevelAssets(string warpDestinationLevel)
    {
        return
        [
            CreateTimerRawAsset("TEST_TIMR_01", 5.0f),
            CreatePortalRawAsset("TEST_PORT_01", warpDestinationLevel)
        ];
    }

    private static AssetGeneric CreateTimerRawAsset(string name, float seconds = 1.0f)
    {
        var timer = new EvilHop.Assets.TimerAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Seconds = seconds,
        };
        byte[] data = EvilHop.Assets.AssetCodec.Write(timer, Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile);
        return new AssetGeneric(name, AssetType.Timer, data) { assetID = timer.Id.Value };
    }

    private static AssetGeneric CreateCounterRawAsset(string name)
    {
        var counter = new EvilHop.Assets.CounterAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name,
        };
        byte[] data = EvilHop.Assets.AssetCodec.Write(counter, Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile);
        return new AssetGeneric(name, AssetType.Counter, data) { assetID = counter.Id.Value };
    }

    private static AssetGeneric CreatePortalRawAsset(string name, string destinationLevel)
    {
        var portal = new EvilHop.Assets.PortalAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name,
            SceneId = destinationLevel,
        };
        byte[] data = EvilHop.Assets.AssetCodec.Write(portal, Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile);
        return new AssetGeneric(name, AssetType.Portal, data) { assetID = portal.Id.Value };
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
