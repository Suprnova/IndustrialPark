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
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;
using EvilPickupTableAsset = EvilHop.Assets.PickupTableAsset;
using RandomizerEngine = IndustrialPark.Randomizer.Randomizer;

namespace IndustrialParkTest.Randomizer;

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
            [CreateTimerRawAsset("SCOOBY_TIMER", 5.0f, GameVersion.N100F, Platform.GameCube)]);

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
            [CreateTimerRawAsset("SCOOBY_TIMER", 2.5f, GameVersion.N100F, Platform.GameCube)],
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
    public void Randomizer_Perform_ResolvesAmbiguousGameOnceAndCachesAcrossFiles()
    {
        var backupDir = Path.Combine(tempRoot, "tssm_ambig_backup");
        var destDir = Path.Combine(tempRoot, "tssm_ambig_dest");
        Directory.CreateDirectory(destDir);

        WriteSyntheticHip(
            Path.Combine(backupDir, "b0", "b001.hip"),
            GameVersion.TSSM,
            Platform.PlayStation2,
            [CreateTimerRawAsset("TSSM_TIMER_1", 1.0f, GameVersion.TSSM, Platform.PlayStation2)],
            includeHipb: true);
        WriteSyntheticHip(
            Path.Combine(backupDir, "b0", "b002.hip"),
            GameVersion.TSSM,
            Platform.PlayStation2,
            [CreateTimerRawAsset("TSSM_TIMER_2", 2.0f, GameVersion.TSSM, Platform.PlayStation2)],
            includeHipb: true);

        var randomizer = new RandomizerEngine(2);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.SetSeed("tssm-cache");

        int resolveCalls = 0;
        IReadOnlyList<GameVersion> receivedCandidates = null;
        var host = new HeadlessRandomizerHost(
            editorFilesFolder: tempRoot,
            resolveUnknownGame: candidates =>
            {
                resolveCalls++;
                receivedCandidates = candidates;
                return GameVersion.TSSM;
            });

        var message = randomizer.Perform(backupDir, destDir, NullProgressBar.Instance, host);

        Assert.Contains("Randomization complete!", message);
        Assert.Equal(1, resolveCalls);
        Assert.Equal([GameVersion.Incredibles, GameVersion.TSSM], receivedCandidates);
        Assert.True(File.Exists(Path.Combine(destDir, "b0", "b001.hip")));
        Assert.True(File.Exists(Path.Combine(destDir, "b0", "b002.hip")));
    }

    [Fact]
    public void Randomizer_PerformWithResult_WhenResolveUnknownGameReturnsNull_CancelsCleanly()
    {
        var backupDir = Path.Combine(tempRoot, "tssm_cancel_backup");
        var destDir = Path.Combine(tempRoot, "tssm_cancel_dest");
        Directory.CreateDirectory(destDir);

        WriteSyntheticHip(
            Path.Combine(backupDir, "b0", "b001.hip"),
            GameVersion.TSSM,
            Platform.PlayStation2,
            [CreateTimerRawAsset("TSSM_CANCEL_TIMER", 1.0f, GameVersion.TSSM, Platform.PlayStation2)],
            includeHipb: true);

        var randomizer = new RandomizerEngine(2);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.SetSeed("tssm-cancel");

        int resolveCalls = 0;
        var host = new HeadlessRandomizerHost(
            editorFilesFolder: tempRoot,
            resolveUnknownGame: _ =>
            {
                resolveCalls++;
                return null;
            });

        var result = randomizer.PerformWithResult(backupDir, destDir, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);

        Assert.Equal(RandomizerRunStatus.Canceled, result.Status);
        Assert.Equal("Canceled", result.Message);
        Assert.Null(result.Error);
        Assert.Null(result.Ini);
        Assert.Equal(1, resolveCalls);
    }

    [Fact]
    public void RandomizableArchive_ProgImportHip_UsesInjectedEditorFilesFolder()
    {
        var customEditorFiles = Path.Combine(tempRoot, "custom_editor_files");
        var utilityHipPath = Path.Combine(customEditorFiles, "BattleForBikiniBottom", "GameCube", "Utility", "test_import.hip");

        var importedTimer = CreateTimerRawAsset("INJECTED_EDITOR_TIMER", 9.5f);
        WriteSyntheticHip(utilityHipPath, GameVersion.BFBB, Platform.GameCube, [importedTimer]);

        var targetHipPath = Path.Combine(tempRoot, "target.hip");
        WriteSyntheticHip(targetHipPath, GameVersion.BFBB, Platform.GameCube, [CreateTimerRawAsset("EXISTING_TIMER", 1.0f)]);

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Randomizer_Perform_StreamsBfbbLevelsDeterministicallyAndMatchesProgressSteps(bool enableWarps)
    {
        var backupDir = Path.Combine(tempRoot, $"stream_bfbb_backup_{enableWarps}");
        var levels = new (string Folder, string Name, string WarpDest)[]
        {
            ("bb", "bb01", "JF01"),
            ("jf", "jf01", "GL01"),
            ("gl", "gl01", "BB01")
        };

        foreach (var (folder, name, warpDest) in levels)
        {
            WriteSyntheticHip(
                Path.Combine(backupDir, folder, $"{name}.hip"),
                GameVersion.BFBB,
                Platform.GameCube,
                CreateBfbbLevelAssets(warpDest));
            WriteSyntheticHip(
                Path.Combine(backupDir, folder, $"{name}.HOP"),
                GameVersion.BFBB,
                Platform.GameCube,
                [new AssetGeneric($"HOP_DATA_{name}", AssetType.RawImage, [1, 2, 3, 4])]);
        }

        (string ini, string removeFiles, string warpsLog, string settingsJson, Dictionary<string, byte[]> archives, RecordingProgressBar progress) RunOnce(string seed, string srcDir, string destDir)
        {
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
            randomizer.settings.Warps = enableWarps;
            randomizer.settings.bootLevelMode = BootLevelMode.Random;
            randomizer.SetSeed(seed);

            var host = new HeadlessRandomizerHost(editorFilesFolder: tempRoot);
            var progress = new RecordingProgressBar();
            var result = randomizer.PerformWithResult(srcDir, destDir, progress, host, TestContext.Current.CancellationToken);

            Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
            Assert.Empty(host.Warnings);

            var warpsLogPath = Path.Combine(destDir, "warps_log.txt");
            Assert.Equal(enableWarps, File.Exists(warpsLogPath));

            var savedArchives = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var (folder, name, _) in levels)
            {
                var relPath = Path.Combine(folder, $"{name}.hip");
                var fullPath = Path.Combine(destDir, relPath);
                Assert.True(File.Exists(fullPath));
                savedArchives[relPath] = ReadDeterministicArchiveSnapshot(fullPath, GameVersion.BFBB);
            }

            return (
                result.Ini,
                result.RemoveFiles,
                enableWarps ? File.ReadAllText(warpsLogPath) : null,
                File.ReadAllText(Path.Combine(destDir, "settings.json")),
                savedArchives,
                progress);
        }

        var runA1 = RunOnce("stream-seed-1", backupDir, Path.Combine(tempRoot, $"stream_dest_a1_{enableWarps}"));
        var runA2 = RunOnce("stream-seed-1", backupDir, Path.Combine(tempRoot, $"stream_dest_a2_{enableWarps}"));
        var runB = RunOnce("stream-seed-2", backupDir, Path.Combine(tempRoot, $"stream_dest_b_{enableWarps}"));

        Assert.Equal(runA1.ini, runA2.ini);
        Assert.Equal(runA1.removeFiles, runA2.removeFiles);
        Assert.Equal(runA1.warpsLog, runA2.warpsLog);
        Assert.Equal(runA1.settingsJson, runA2.settingsJson);
        foreach (var kvp in runA1.archives)
            Assert.Equal(kvp.Value, runA2.archives[kvp.Key]);

        Assert.Contains(runA1.archives, kvp => !kvp.Value.SequenceEqual(runB.archives[kvp.Key]));
        Assert.Contains("BOOT=", runA1.ini);

        // Progress bar max matches exact step count; Warps=false skips pass 1 opening steps.
        Assert.Equal(runA1.progress.LastMax, runA1.progress.StepCount);
        int openingSteps = runA1.progress.Labels.Count(l => l.Contains("Opening", StringComparison.Ordinal));
        Assert.Equal(enableWarps ? levels.Length : 0, openingSteps);

        // Verify in-place execution (backupDir == destinationDir) produces identical archives and deletes .HOP files.
        var inPlaceDir = Path.Combine(tempRoot, $"stream_inplace_{enableWarps}");
        foreach (var (folder, name, warpDest) in levels)
        {
            WriteSyntheticHip(
                Path.Combine(inPlaceDir, folder, $"{name}.hip"),
                GameVersion.BFBB,
                Platform.GameCube,
                CreateBfbbLevelAssets(warpDest));
            WriteSyntheticHip(
                Path.Combine(inPlaceDir, folder, $"{name}.HOP"),
                GameVersion.BFBB,
                Platform.GameCube,
                [new AssetGeneric($"HOP_DATA_{name}", AssetType.RawImage, [1, 2, 3, 4])]);
        }

        var inPlaceRun = RunOnce("stream-seed-1", inPlaceDir, inPlaceDir);
        Assert.Equal(runA1.ini, inPlaceRun.ini);
        Assert.Equal(runA1.warpsLog, inPlaceRun.warpsLog);
        Assert.Equal(runA1.settingsJson, inPlaceRun.settingsJson);
        foreach (var kvp in runA1.archives)
            Assert.Equal(kvp.Value, inPlaceRun.archives[kvp.Key]);
        foreach (var (folder, name, _) in levels)
            Assert.False(File.Exists(Path.Combine(inPlaceDir, folder, $"{name}.HOP")));
    }

    [Fact]
    public void Randomizer_Perform_ScoobyMonsterTokensCollectedInPass1WorkInPass2Deterministically()
    {
        var backupDir = Path.Combine(tempRoot, "scooby_tokens_backup");
        var customEditorFiles = Path.Combine(tempRoot, "scooby_tokens_editor_files");
        var powerupsDir = Path.Combine(customEditorFiles, "Scooby", "GameCube", "Powerups");

        string[] powerupHipNames =
        [
            "shovel.hip", "springs.hip", "umbrella.hip", "helmet.hip", "knight_helmet.hip",
            "boots.hip", "smash.hip", "smash_stun.hip", "gum.hip", "soap.hip", "plungers.hip"
        ];
        foreach (var hipName in powerupHipNames)
        {
            WriteSyntheticHip(
                Path.Combine(powerupsDir, hipName),
                GameVersion.N100F,
                Platform.GameCube,
                [new AssetMODL($"pwr_{Path.GetFileNameWithoutExtension(hipName)}_modl", [0x00, 0x00, 0x00, 0x00])]);
        }

        var tokenRefs = RandomizerHelper.ScoobyPowerupsFrom(
                slippersLamp: false,
                monsterTokens: true,
                gumSoapUpgrades: false)
            .Where(r => r.ToString().StartsWith("Token", StringComparison.Ordinal))
            .ToList();

        var pickTableEvil = new EvilPickupTableAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("SCOOBY_BOOT_PICK")),
            Name = "SCOOBY_BOOT_PICK"
        };
        var tokenModels = new List<Asset>();
        var tokenModelIds = new HashSet<uint>();
        for (int i = 0; i < tokenRefs.Count; i++)
        {
            string modelName = $"token_{i:D2}_modl";
            var model = new AssetMODL(modelName, [0x00, 0x00, 0x00, 0x00]);
            tokenModels.Add(model);
            tokenModelIds.Add(model.assetID);
            pickTableEvil.Entries.Add(new EvilPickupTableAsset.Entry
            {
                PickupHash = (uint)tokenRefs[i],
                ModelId = new EvilHop.Common.AssetId(model.assetID)
            });
        }

        var bootPickRaw = new AssetGeneric(
            pickTableEvil.Name,
            AssetType.PickupTable,
            EvilHop.Assets.AssetCodec.Write(pickTableEvil, Serializer.Create(GameVersion.N100F, Platform.GameCube).Profile));
        WriteSyntheticHip(Path.Combine(backupDir, "boot.hip"), GameVersion.N100F, Platform.GameCube, [bootPickRaw]);

        // Source level b001 holds all token models; target level w028 holds 15 powerup pickups and no token models.
        // Because only 11 non-token powerups exist in powerupsTo, at least 4 pickups in w028 must receive monster tokens
        // whose AssetHost entries were collected from b001 during pass 1 and retained after b001 was released.
        WriteSyntheticHip(Path.Combine(backupDir, "b0", "b001.hip"), GameVersion.N100F, Platform.GameCube, tokenModels);

        var targetPickups = new List<Asset>();
        for (int i = 0; i < 15; i++)
        {
            targetPickups.Add(SceneAssetHostTestFixtures.CreateRawAssetFromEvilHop(
                new EvilHop.Assets.PickupAsset
                {
                    Id = new EvilHop.Common.AssetId(new AssetID($"SCOOBY_PWR_{i:D2}")),
                    Name = $"SCOOBY_PWR_{i:D2}",
                    Position = new System.Numerics.Vector3(i * 2f, 1f, 3f),
                    Scale = System.Numerics.Vector3.One,
                    PickupHash = (uint)PickupReference.Shovel
                },
                GameVersion.N100F,
                Platform.GameCube,
                AssetType.Pickup));
        }
        WriteSyntheticHip(Path.Combine(backupDir, "w0", "w028.hip"), GameVersion.N100F, Platform.GameCube, targetPickups);

        (string ini, string settingsJson, byte[] b001Snap, byte[] w028Snap, HashSet<uint> w028AssetIds) RunScooby(string seed, string destName)
        {
            var destDir = Path.Combine(tempRoot, destName);
            Directory.CreateDirectory(destDir);

            var randomizer = new RandomizerEngine(1);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Power_Up_Levels_Scooby = true;
            randomizer.settings.Skip_Slippers_Lampshade = true;
            randomizer.settings.Include_MonsterTokens = true;
            randomizer.settings.Include_GumSoap_Upgrades = false;
            randomizer.SetSeed(seed);

            var host = new HeadlessRandomizerHost(editorFilesFolder: customEditorFiles);
            var progress = new RecordingProgressBar();
            var result = randomizer.PerformWithResult(backupDir, destDir, progress, host, TestContext.Current.CancellationToken);

            Assert.True(
                result.Status == RandomizerRunStatus.Succeeded,
                $"Expected Succeeded, got {result.Status}: {result.Message} | {result.Error}");
            Assert.Equal(progress.LastMax, progress.StepCount);

            var b001Out = Path.Combine(destDir, "b0", "b001.hip");
            var w028Out = Path.Combine(destDir, "w0", "w028.hip");
            var w028Container = new EvilHopContainerAdapter().Load(w028Out, knownGame: GameVersion.N100F);

            return (
                result.Ini,
                File.ReadAllText(Path.Combine(destDir, "settings.json")),
                ReadDeterministicArchiveSnapshot(b001Out, GameVersion.N100F),
                ReadDeterministicArchiveSnapshot(w028Out, GameVersion.N100F),
                w028Container.Assets.Select(a => a.AssetID).ToHashSet());
        }

        var runA1 = RunScooby("scooby-tokens-seed-1", "scooby_tokens_a1");
        var runA2 = RunScooby("scooby-tokens-seed-1", "scooby_tokens_a2");
        var runB = RunScooby("scooby-tokens-seed-2", "scooby_tokens_b");

        Assert.Equal(runA1.ini, runA2.ini);
        Assert.Equal(runA1.settingsJson, runA2.settingsJson);
        Assert.Equal(runA1.b001Snap, runA2.b001Snap);
        Assert.Equal(runA1.w028Snap, runA2.w028Snap);
        Assert.NotEqual(runA1.w028Snap, runB.w028Snap);

        // Confirm at least one token model from b001 was imported into w028 in pass 2.
        Assert.Contains(runA1.w028AssetIds, id => tokenModelIds.Contains(id));
    }

    [Fact]
    public void Randomizer_Perform_ProbesFirstLevelForUnknownScoobyPlatformBeforeBootHipWhenPass1ScanSkipped()
    {
        var backupDir = Path.Combine(tempRoot, "scooby_probe_backup");
        var destDir = Path.Combine(tempRoot, "scooby_probe_dest");
        Directory.CreateDirectory(destDir);

        // Save boot.hip and two level .hip archives without HIPB so platform resolution must happen via host probe.
        WriteSyntheticHip(
            Path.Combine(backupDir, "boot.hip"),
            GameVersion.N100F,
            Platform.GameCube,
            [CreateTimerRawAsset("BOOT_TIMER", 1.0f, GameVersion.N100F, Platform.GameCube)],
            includeHipb: false);
        WriteSyntheticHip(
            Path.Combine(backupDir, "b0", "b001.hip"),
            GameVersion.N100F,
            Platform.GameCube,
            [CreateTimerRawAsset("LEVEL1_TIMER", 2.0f, GameVersion.N100F, Platform.GameCube)],
            includeHipb: false);
        WriteSyntheticHip(
            Path.Combine(backupDir, "c0", "c001.hip"),
            GameVersion.N100F,
            Platform.GameCube,
            [CreateTimerRawAsset("LEVEL2_TIMER", 3.0f, GameVersion.N100F, Platform.GameCube)],
            includeHipb: false);

        var randomizer = new RandomizerEngine(1);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.Warps = false;
        randomizer.settings.Include_MonsterTokens = false;
        randomizer.settings.Timers = true;
        randomizer.settings.timerMin = 0.5f;
        randomizer.settings.timerMax = 2.0f;
        randomizer.SetSeed("scooby-probe-seed");

        int resolveCalls = 0;
        var host = new HeadlessRandomizerHost(
            editorFilesFolder: tempRoot,
            resolveUnknownPlatform: () =>
            {
                resolveCalls++;
                return Platform.GameCube;
            });

        var progress = new RecordingProgressBar();
        var result = randomizer.PerformWithResult(backupDir, destDir, progress, host, TestContext.Current.CancellationToken);

        Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
        Assert.Equal(1, resolveCalls);
        Assert.Contains("eSPECIAL_Spring=", result.Ini);
        Assert.Equal(progress.LastMax, progress.StepCount);
        Assert.DoesNotContain(progress.Labels, l => l.Contains("Opening", StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(destDir, "b0", "b001.hip")));
        Assert.True(File.Exists(Path.Combine(destDir, "c0", "c001.hip")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Randomizer_Perform_RetainedHeapDuringPass2SavingDoesNotGrowLinearlyWithLevelCount(bool enableWarps)
    {
        const int hipPayloadBytes = 256 * 1024;
        const int hopPayloadBytes = 1024 * 1024;

        long MeasurePeakLiveHeap(int levelCount)
        {
            var runRoot = Path.Combine(tempRoot, $"heap_w{enableWarps}_n{levelCount}_{Guid.NewGuid():N}");
            var backupDir = Path.Combine(runRoot, "backup");
            var destDir = Path.Combine(runRoot, "dest");
            Directory.CreateDirectory(destDir);

            for (int i = 0; i < levelCount; i++)
            {
                string folder = $"l{i:D2}";
                string name = $"lv{i:D2}";
                string nextDest = $"LV{(i + 1) % levelCount:D2}";

                var hipPayload = new byte[hipPayloadBytes];
                new Random(1000 + i).NextBytes(hipPayload);
                var hipAssets = CreateBfbbLevelAssets(nextDest);
                hipAssets.Add(new AssetGeneric($"HIP_BLOB_{i:D2}", AssetType.RawImage, hipPayload));
                WriteSyntheticHip(Path.Combine(backupDir, folder, $"{name}.hip"), GameVersion.BFBB, Platform.GameCube, hipAssets);

                var hopPayload = new byte[hopPayloadBytes];
                new Random(2000 + i).NextBytes(hopPayload);
                WriteSyntheticHip(
                    Path.Combine(backupDir, folder, $"{name}.HOP"),
                    GameVersion.BFBB,
                    Platform.GameCube,
                    [new AssetGeneric($"HOP_BLOB_{i:D2}", AssetType.RawImage, hopPayload)]);
            }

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
            randomizer.settings.Warps = enableWarps;
            randomizer.settings.bootLevelMode = BootLevelMode.Random;
            randomizer.SetSeed("heap-regression-seed");

            var sampler = new HeapSamplingProgressBar();
            var host = new HeadlessRandomizerHost(editorFilesFolder: runRoot);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var result = randomizer.PerformWithResult(backupDir, destDir, sampler, host, TestContext.Current.CancellationToken);
            Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
            Assert.Equal(levelCount, sampler.SampleCount);
            return sampler.PeakLiveBytes;
        }

        // Warmup once to stabilize JIT/type metadata caches before measuring.
        MeasurePeakLiveHeap(2);

        long peakSmall = MeasurePeakLiveHeap(4);
        long peakLarge = MeasurePeakLiveHeap(16);

        // 12 additional 1.25 MiB levels would add > 15 MiB of raw payload (and ~45 MiB in-memory) if retained.
        // Streaming one level at a time must keep growth well under 8 MiB.
        long deltaBytes = peakLarge - peakSmall;
        Assert.True(
            deltaBytes < 8L * 1024 * 1024,
            $"Expected O(1) retained heap during pass 2 saving (Warps={enableWarps}), but peak live heap grew by {deltaBytes / (1024.0 * 1024.0):F2} MiB from 4 levels ({peakSmall / (1024.0 * 1024.0):F2} MiB) to 16 levels ({peakLarge / (1024.0 * 1024.0):F2} MiB).");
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
            CreateTimerRawAsset("TEST_TIMR_01", 5.0f),
            CreateTimerRawAsset("TEST_TIMR_02", 12.0f),
            SceneAssetHostTestFixtures.CreateRawAssetFromEvilHop(
                new EvilHop.Assets.PickupAsset
                {
                    Id = new EvilHop.Common.AssetId(new AssetID("TEST_PKUP_01")),
                    Name = "TEST_PKUP_01",
                    Position = new System.Numerics.Vector3(1f, 2f, 3f),
                    Scale = System.Numerics.Vector3.One,
                    PickupHash = 0x57B279B4u
                },
                GameVersion.BFBB,
                Platform.GameCube,
                AssetType.Pickup),
            SceneAssetHostTestFixtures.CreateRawAssetFromEvilHop(
                new EvilHop.Assets.PickupAsset
                {
                    Id = new EvilHop.Common.AssetId(new AssetID("TEST_PKUP_02")),
                    Name = "TEST_PKUP_02",
                    Position = new System.Numerics.Vector3(10f, 20f, 30f),
                    Scale = System.Numerics.Vector3.One,
                    PickupHash = 0x58B27B47u
                },
                GameVersion.BFBB,
                Platform.GameCube,
                AssetType.Pickup),
            SceneAssetHostTestFixtures.CreateRawAssetFromEvilHop(
                new EvilHop.Assets.PickupAsset
                {
                    Id = new EvilHop.Common.AssetId(new AssetID("TEST_PKUP_03")),
                    Name = "TEST_PKUP_03",
                    Position = new System.Numerics.Vector3(-5f, 4f, 15f),
                    Scale = System.Numerics.Vector3.One,
                    PickupHash = 0x57B279B4u
                },
                GameVersion.BFBB,
                Platform.GameCube,
                AssetType.Pickup),
            SceneAssetHostTestFixtures.CreateRawAssetFromEvilHop(
                new EvilHop.Assets.MovePointAsset
                {
                    Id = new EvilHop.Common.AssetId(new AssetID("TEST_MVPT_01")),
                    Name = "TEST_MVPT_01",
                    Position = new System.Numerics.Vector3(0f, 1f, 0f),
                    ZoneRadius = 4.0f
                },
                GameVersion.BFBB,
                Platform.GameCube,
                AssetType.MovePoint),
            CreatePortalRawAsset("TEST_PORT_01", warpDestinationLevel)
        ];
    }

    private static AssetGeneric CreateTimerRawAsset(
        string name,
        float seconds = 1.0f,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        var timer = new EvilHop.Assets.TimerAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Seconds = seconds,
        };
        byte[] data = EvilHop.Assets.AssetCodec.Write(timer, Serializer.Create(game, platform).Profile);
        return new AssetGeneric(name, AssetType.Timer, data) { assetID = timer.Id.Value };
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
        public int LastMax { get; private set; }
        public int StepCount { get; private set; }
        public List<string> Labels { get; } = [];

        public void SetProgressBar(int min, int max, int step)
        {
            SetCount++;
            LastMax = max;
        }

        public void PerformStep(string label = "")
        {
            StepCount++;
            Labels.Add(label ?? "");
        }
    }

    private sealed class HeapSamplingProgressBar : IProgressBar
    {
        public int SampleCount { get; private set; }
        public long PeakLiveBytes { get; private set; }

        public void SetProgressBar(int min, int max, int step) { }

        public void PerformStep(string label = "")
        {
            if (label != null && label.Contains("Saving", StringComparison.Ordinal))
            {
                SampleCount++;
                long live = GC.GetTotalMemory(true);
                if (live > PeakLiveBytes)
                    PeakLiveBytes = live;
            }
        }
    }
}
