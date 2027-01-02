using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Xunit;
using Archive = IndustrialPark.Archives.Archive;
using Asset = IndustrialPark.Assets.Asset;
using RandomizerEngine = IndustrialPark.Randomizer.Randomizer;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class RandomizerUnimportManifestCacheTests : IDisposable
{
    private static readonly string[] BfbbPatrickLevels =
    [
        "jf01", "jf02", "jf03", "jf04",
        "gl01", "gl02", "gl03",
        "bc01", "bc02",
        "kf01", "kf02", "kf04", "kf05",
        "b101"
    ];

    private static readonly string[] BfbbSandyLevels =
    [
        "bb01", "bb02", "bb03", "bb04",
        "rb01", "rb02", "rb03",
        "sm01", "sm02", "sm03", "sm04",
        "gy01", "gy02", "gy03", "gy04",
        "db02", "b201"
    ];

    private readonly ITestOutputHelper output;
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_unimport_cache_{Guid.NewGuid():N}");

    public RandomizerUnimportManifestCacheTests(ITestOutputHelper output)
    {
        this.output = output;
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Fact]
    public void Randomizer_PerformWithResult_Bfbb31LevelUnimportCharacters_ParsesStaticHipsTwiceAndMatchesUncachedBaseline()
    {
        var backupDir = Path.Combine(tempRoot, "bfbb31_backup");
        var destDir = Path.Combine(tempRoot, "bfbb31_dest");
        var editorFilesDir = Path.Combine(tempRoot, "bfbb31_editor_files");
        Directory.CreateDirectory(destDir);

        var patrickRemovable = CreateRemovableTemplateAssets("PATRICK");
        var sandyRemovable = CreateRemovableTemplateAssets("SANDY");
        var preservedAssets = CreateAllSixPreservedAssets("SHARED");

        var patrickHipPath = Path.Combine(editorFilesDir, "BattleForBikiniBottom", "GameCube", "Utility", "patrick.hip");
        var sandyHipPath = Path.Combine(editorFilesDir, "BattleForBikiniBottom", "GameCube", "Utility", "sandy.hip");
        WriteSyntheticHip(patrickHipPath, GameVersion.BFBB, Platform.GameCube, [.. patrickRemovable, .. preservedAssets]);
        WriteSyntheticHip(sandyHipPath, GameVersion.BFBB, Platform.GameCube, [.. sandyRemovable, .. preservedAssets]);

        Assert.Equal(14, BfbbPatrickLevels.Length);
        Assert.Equal(17, BfbbSandyLevels.Length);

        var levelPaths = new List<(string LevelName, string SourcePath, string RelativePath, Asset Unrelated)>(31);

        foreach (var level in BfbbPatrickLevels)
        {
            var subdir = level[..2];
            var relPath = Path.Combine(subdir, $"{level}.hip");
            var sourcePath = Path.Combine(backupDir, relPath);
            var unrelated = SceneAssetHostTestFixtures.CreateSimpleObjectRaw($"KEEP_{level.ToUpperInvariant()}", Vector3.Zero);
            WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [.. patrickRemovable, .. preservedAssets, unrelated]);
            levelPaths.Add((level, sourcePath, relPath, unrelated));
        }

        foreach (var level in BfbbSandyLevels)
        {
            var subdir = level[..2];
            var relPath = Path.Combine(subdir, $"{level}.hip");
            var sourcePath = Path.Combine(backupDir, relPath);
            var unrelated = SceneAssetHostTestFixtures.CreateSimpleObjectRaw($"KEEP_{level.ToUpperInvariant()}", Vector3.Zero);
            WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [.. sandyRemovable, .. preservedAssets, unrelated]);
            levelPaths.Add((level, sourcePath, relPath, unrelated));
        }

        var loadedPaths = new List<string>();
        var randomizer = new RandomizerEngine(0);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.UnlockCharacters = true;
        randomizer.SetSeed("bfbb-31-unimport-cache");
        randomizer.UnimportManifestLoaderForTesting = path =>
        {
            loadedPaths.Add(Path.GetFullPath(path));
            return Archive.InspectManifest(path);
        };

        var host = new HeadlessRandomizerHost(editorFilesFolder: editorFilesDir);
        var result = randomizer.PerformWithResult(backupDir, destDir, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);

        Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);

        // 31 BFBB levels (14 patrick + 17 sandy) must parse each static .hip exactly once.
        Assert.Equal(2, loadedPaths.Count);
        Assert.Contains(Path.GetFullPath(patrickHipPath), loadedPaths, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(Path.GetFullPath(sandyHipPath), loadedPaths, StringComparer.OrdinalIgnoreCase);

        // Compare every randomized output archive against an uncached standalone UnimportCharacters baseline.
        foreach (var (levelName, sourcePath, relPath, unrelated) in levelPaths)
        {
            var destPath = Path.Combine(destDir, relPath);
            Assert.True(File.Exists(destPath), $"Expected output archive for {levelName}");

            using var cachedOutput = OpenStandalone(destPath, editorFilesDir);
            using var uncachedBaseline = OpenStandalone(sourcePath, editorFilesDir);
            Assert.True(uncachedBaseline.UnimportCharacters());

            uint[] expectedRemaining = uncachedBaseline.Hosts.Select(a => a.AssetID).OrderBy(id => id).ToArray();
            uint[] actualRemaining = cachedOutput.Hosts.Select(a => a.AssetID).OrderBy(id => id).ToArray();
            Assert.Equal(expectedRemaining, actualRemaining);

            Assert.True(cachedOutput.ContainsAsset(unrelated.assetID));
            foreach (var preserved in preservedAssets)
                Assert.True(cachedOutput.ContainsAsset(preserved.assetID), $"Preserved asset {preserved.assetType} missing in {levelName}");
        }
    }

    [Fact]
    public void UnimportHip_PreservesAllSixExcludedAssetTypes_OnCacheMissAndCacheHit()
    {
        var templatePath = Path.Combine(tempRoot, "excluded_types_template.hip");
        var level1Path = Path.Combine(tempRoot, "jf01.hip");
        var level2Path = Path.Combine(tempRoot, "jf02.hip");

        var removable = CreateRemovableTemplateAssets("EX_TEST");
        var preserved = CreateAllSixPreservedAssets("EX_TEST");
        var keep = SceneAssetHostTestFixtures.CreateSimpleObjectRaw("UNRELATED_KEEP", Vector3.Zero);

        WriteSyntheticHip(templatePath, GameVersion.BFBB, Platform.GameCube, [.. removable, .. preserved]);
        WriteSyntheticHip(level1Path, GameVersion.BFBB, Platform.GameCube, [.. removable, .. preserved, keep]);
        WriteSyntheticHip(level2Path, GameVersion.BFBB, Platform.GameCube, [.. removable, .. preserved, keep]);

        int loadCount = 0;
        var cache = new UnimportManifestCache(path =>
        {
            loadCount++;
            return Archive.InspectManifest(path);
        });

        // Cache miss on first archive
        using (var archive1 = OpenWithCache(level1Path, tempRoot, cache))
        {
            archive1.UnimportHip(templatePath);
            Assert.Equal(1, loadCount);
            AssertUnimportResult(archive1, removable, preserved, keep);
        }

        // Cache hit on second archive
        using (var archive2 = OpenWithCache(level2Path, tempRoot, cache))
        {
            archive2.UnimportHip(templatePath);
            Assert.Equal(1, loadCount);
            AssertUnimportResult(archive2, removable, preserved, keep);
        }
    }

    [Fact]
    public void RandomizableArchive_StandaloneOpenWithoutCache_FallsBackToInspectManifest()
    {
        var templatePath = Path.Combine(tempRoot, "standalone_template.hip");
        var level1Path = Path.Combine(tempRoot, "standalone_level1.hip");
        var level2Path = Path.Combine(tempRoot, "standalone_level2.hip");

        var removable1 = SceneAssetHostTestFixtures.CreateSimpleObjectRaw("STANDALONE_REM_1", Vector3.Zero);
        var removable2 = SceneAssetHostTestFixtures.CreateSimpleObjectRaw("STANDALONE_REM_2", Vector3.Zero);
        var preserved = CreateAllSixPreservedAssets("STANDALONE");
        var keep = SceneAssetHostTestFixtures.CreateSimpleObjectRaw("STANDALONE_KEEP", Vector3.Zero);

        WriteSyntheticHip(templatePath, GameVersion.BFBB, Platform.GameCube, [removable1, .. preserved]);
        WriteSyntheticHip(level1Path, GameVersion.BFBB, Platform.GameCube, [removable1, removable2, .. preserved, keep]);
        WriteSyntheticHip(level2Path, GameVersion.BFBB, Platform.GameCube, [removable1, removable2, .. preserved, keep]);

        // Public 2-argument Open overload (no cache)
        using (var archive1 = RandomizableArchive.Open(level1Path, CreateOpenOptions()))
        {
            archive1.UnimportHip(templatePath);
            Assert.False(archive1.ContainsAsset(removable1.assetID));
            Assert.True(archive1.ContainsAsset(removable2.assetID));
            Assert.True(archive1.ContainsAsset(keep.assetID));
            foreach (var p in preserved)
                Assert.True(archive1.ContainsAsset(p.assetID));
        }

        // Modify template on disk; standalone fallback must observe the updated file without stale caching.
        WriteSyntheticHip(templatePath, GameVersion.BFBB, Platform.GameCube, [removable1, removable2, .. preserved]);

        // Public 4-argument Open overload (no cache)
        using (var archive2 = RandomizableArchive.Open(level2Path, CreateOpenOptions(), new Random(123), tempRoot))
        {
            archive2.UnimportHip(templatePath);
            Assert.False(archive2.ContainsAsset(removable1.assetID));
            Assert.False(archive2.ContainsAsset(removable2.assetID));
            Assert.True(archive2.ContainsAsset(keep.assetID));
            foreach (var p in preserved)
                Assert.True(archive2.ContainsAsset(p.assetID));
        }
    }

    [Fact]
    public void Randomizer_ConsecutiveRuns_DoNotShareCacheAcrossRuns()
    {
        var backupDir = Path.Combine(tempRoot, "cross_run_backup");
        var destRun1 = Path.Combine(tempRoot, "cross_run_dest1");
        var destRun2 = Path.Combine(tempRoot, "cross_run_dest2");
        var editorFilesDir = Path.Combine(tempRoot, "cross_run_editor_files");
        Directory.CreateDirectory(destRun1);
        Directory.CreateDirectory(destRun2);

        var patrickBase = SceneAssetHostTestFixtures.CreateSimpleObjectRaw("PATRICK_BASE_SCRP", Vector3.Zero);
        var patrickExtra = SceneAssetHostTestFixtures.CreateSimpleObjectRaw("PATRICK_EXTRA_SCRP", Vector3.Zero);
        var keep = SceneAssetHostTestFixtures.CreateSimpleObjectRaw("LEVEL_KEEP_SCRP", Vector3.Zero);

        var patrickHipPath = Path.Combine(editorFilesDir, "BattleForBikiniBottom", "GameCube", "Utility", "patrick.hip");
        WriteSyntheticHip(patrickHipPath, GameVersion.BFBB, Platform.GameCube, [patrickBase]);

        WriteSyntheticHip(Path.Combine(backupDir, "jf", "jf01.hip"), GameVersion.BFBB, Platform.GameCube, [patrickBase, patrickExtra, keep]);
        WriteSyntheticHip(Path.Combine(backupDir, "jf", "jf02.hip"), GameVersion.BFBB, Platform.GameCube, [patrickBase, patrickExtra, keep]);

        int run1Loads = 0;
        var randomizer = new RandomizerEngine(0);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.UnlockCharacters = true;
        randomizer.SetSeed("cross-run-isolation");
        randomizer.UnimportManifestLoaderForTesting = path =>
        {
            run1Loads++;
            return Archive.InspectManifest(path);
        };

        var host = new HeadlessRandomizerHost(editorFilesFolder: editorFilesDir);
        var result1 = randomizer.PerformWithResult(backupDir, destRun1, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);
        Assert.Equal(RandomizerRunStatus.Succeeded, result1.Status);
        Assert.Equal(1, run1Loads);

        foreach (var level in new[] { "jf01.hip", "jf02.hip" })
        {
            using var out1 = OpenStandalone(Path.Combine(destRun1, "jf", level), editorFilesDir);
            Assert.False(out1.ContainsAsset(patrickBase.assetID));
            Assert.True(out1.ContainsAsset(patrickExtra.assetID));
            Assert.True(out1.ContainsAsset(keep.assetID));
        }

        // Simulate EditorFiles update between runs: patrick.hip now also contains patrickExtra.
        WriteSyntheticHip(patrickHipPath, GameVersion.BFBB, Platform.GameCube, [patrickBase, patrickExtra]);

        int run2Loads = 0;
        randomizer.UnimportManifestLoaderForTesting = path =>
        {
            run2Loads++;
            return Archive.InspectManifest(path);
        };

        var result2 = randomizer.PerformWithResult(backupDir, destRun2, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);
        Assert.Equal(RandomizerRunStatus.Succeeded, result2.Status);
        Assert.Equal(1, run2Loads);

        foreach (var level in new[] { "jf01.hip", "jf02.hip" })
        {
            using var out2 = OpenStandalone(Path.Combine(destRun2, "jf", level), editorFilesDir);
            Assert.False(out2.ContainsAsset(patrickBase.assetID));
            Assert.False(out2.ContainsAsset(patrickExtra.assetID));
            Assert.True(out2.ContainsAsset(keep.assetID));
        }
    }

    [Fact]
    public void UnimportManifestCache_NormalizesPathsCaseInsensitively_AndDoesNotCacheErrors()
    {
        var nestedDir = Path.Combine(tempRoot, "norm_a", "norm_b");
        Directory.CreateDirectory(nestedDir);
        var realPath = Path.Combine(nestedDir, "Template.hip");
        var removable = SceneAssetHostTestFixtures.CreateSimpleObjectRaw("NORM_SCRP", Vector3.Zero);
        WriteSyntheticHip(realPath, GameVersion.BFBB, Platform.GameCube, [removable]);

        int loadCount = 0;
        var cache = new UnimportManifestCache(path =>
        {
            loadCount++;
            return Archive.InspectManifest(path);
        });

        var dotSegmentPath = Path.Combine(nestedDir, "..", "norm_b", "Template.hip");
        var upperCasePath = realPath.ToUpperInvariant();

        uint[] first = cache.GetRemovableAssetIds(realPath);
        uint[] second = cache.GetRemovableAssetIds(dotSegmentPath);
        uint[] third = cache.GetRemovableAssetIds(upperCasePath);

        Assert.Equal(1, loadCount);
        Assert.Same(first, second);
        Assert.Same(first, third);
        Assert.Equal([removable.assetID], first);

        // Invalid extension propagates InvalidDataException without caching.
        var invalidExtPath = Path.Combine(tempRoot, "not_a_hip.txt");
        Assert.Throws<InvalidDataException>(() => cache.GetRemovableAssetIds(invalidExtPath));

        // Missing .hip file propagates FileNotFoundException without caching; subsequent creation succeeds.
        var missingPath = Path.Combine(tempRoot, "created_later.hip");
        Assert.Throws<FileNotFoundException>(() => cache.GetRemovableAssetIds(missingPath));

        WriteSyntheticHip(missingPath, GameVersion.BFBB, Platform.GameCube, [removable]);
        uint[] afterCreate = cache.GetRemovableAssetIds(missingPath);
        Assert.Equal([removable.assetID], afterCreate);
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void UnimportManifestCache_31LevelSchedule_ReducesAllocationsAndMatchesUncachedChecksum()
    {
        var editorFilesDir = Path.Combine(tempRoot, "bench_editor_files");
        var patrickHipPath = Path.Combine(editorFilesDir, "BattleForBikiniBottom", "GameCube", "Utility", "patrick.hip");
        var sandyHipPath = Path.Combine(editorFilesDir, "BattleForBikiniBottom", "GameCube", "Utility", "sandy.hip");

        var patrickAssets = BuildSyntheticCharacterArchiveAssets("PAT", removableCount: 320, payloadSize: 2048);
        var sandyAssets = BuildSyntheticCharacterArchiveAssets("SND", removableCount: 320, payloadSize: 2048);
        WriteSyntheticHip(patrickHipPath, GameVersion.BFBB, Platform.GameCube, patrickAssets);
        WriteSyntheticHip(sandyHipPath, GameVersion.BFBB, Platform.GameCube, sandyAssets);

        // Build 31 schedule entries (14 Patrick + 17 Sandy) matching RandomizableArchive.UnimportCharacters.
        var schedule = new List<string>(31);
        for (int i = 0; i < BfbbPatrickLevels.Length; i++)
            schedule.Add(patrickHipPath);
        for (int i = 0; i < BfbbSandyLevels.Length; i++)
            schedule.Add(sandyHipPath);

        static (int RemovedCount, ulong Checksum, int ParseCount) RunUncached(IReadOnlyList<string> paths)
        {
            int removed = 0;
            int parses = 0;
            ulong checksum = 14695981039346656037UL;
            for (int i = 0; i < paths.Count; i++)
            {
                parses++;
                foreach (var entry in Archive.InspectManifest(paths[i]))
                {
                    if (UnimportManifestCache.IsPreservedAssetType(entry.AssetType.AssetType))
                        continue;

                    removed++;
                    checksum ^= entry.AssetID;
                    checksum *= 1099511628211UL;
                }
            }

            return (removed, checksum, parses);
        }

        static (int RemovedCount, ulong Checksum, int ParseCount) RunCached(IReadOnlyList<string> paths)
        {
            int removed = 0;
            int parses = 0;
            ulong checksum = 14695981039346656037UL;
            var cache = new UnimportManifestCache(p =>
            {
                parses++;
                return Archive.InspectManifest(p);
            });

            for (int i = 0; i < paths.Count; i++)
            {
                uint[] ids = cache.GetRemovableAssetIds(paths[i]);
                for (int j = 0; j < ids.Length; j++)
                {
                    removed++;
                    checksum ^= ids[j];
                    checksum *= 1099511628211UL;
                }
            }

            return (removed, checksum, parses);
        }

        // Warmup
        var warmUncached = RunUncached(schedule);
        var warmCached = RunCached(schedule);
        Assert.Equal(warmUncached.RemovedCount, warmCached.RemovedCount);
        Assert.Equal(warmUncached.Checksum, warmCached.Checksum);
        Assert.Equal(31, warmUncached.ParseCount);
        Assert.Equal(2, warmCached.ParseCount);

        const int runs = 5;
        var uncachedTimes = new double[runs];
        var cachedTimes = new double[runs];
        var uncachedAllocs = new long[runs];
        var cachedAllocs = new long[runs];

        for (int r = 0; r < runs; r++)
        {
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            var res = RunUncached(schedule);
            sw.Stop();
            uncachedAllocs[r] = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            uncachedTimes[r] = sw.Elapsed.TotalMilliseconds;
            Assert.Equal(warmUncached.Checksum, res.Checksum);

            allocBefore = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            res = RunCached(schedule);
            sw.Stop();
            cachedAllocs[r] = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            cachedTimes[r] = sw.Elapsed.TotalMilliseconds;
            Assert.Equal(warmUncached.Checksum, res.Checksum);
        }

        Array.Sort(uncachedTimes);
        Array.Sort(cachedTimes);
        Array.Sort(uncachedAllocs);
        Array.Sort(cachedAllocs);

        double medianUncachedMs = uncachedTimes[runs / 2];
        double medianCachedMs = cachedTimes[runs / 2];
        long medianUncachedBytes = uncachedAllocs[runs / 2];
        long medianCachedBytes = cachedAllocs[runs / 2];

        output.WriteLine(
            $"31-level BFBB unimport schedule: uncached={medianUncachedMs:F3} ms / {medianUncachedBytes:N0} B (31 parses), " +
            $"cached={medianCachedMs:F3} ms / {medianCachedBytes:N0} B (2 parses), " +
            $"speedup={(medianCachedMs > 0 ? medianUncachedMs / medianCachedMs : 0):F2}x, " +
            $"alloc_reduction={(1.0 - (double)medianCachedBytes / medianUncachedBytes) * 100.0:F2}%, " +
            $"removed={warmCached.RemovedCount}, checksum=0x{warmCached.Checksum:X16}");

        // Deterministic allocation invariant (no wall-clock assertions).
        Assert.True(
            medianCachedBytes < medianUncachedBytes / 5,
            $"Expected cached allocations ({medianCachedBytes:N0} B) to be less than 20% of uncached ({medianUncachedBytes:N0} B).");
    }

    private static ArchiveOpenOptions CreateOpenOptions() => new()
    {
        Subscriptions = false,
        Host = HeadlessArchiveHost.Instance,
        KnownGame = GameVersion.BFBB,
        KnownPlatform = Platform.GameCube
    };

    private static RandomizableArchive OpenStandalone(string path, string editorFilesFolder)
    {
        return RandomizableArchive.Open(path, CreateOpenOptions(), new Random(42), editorFilesFolder);
    }

    private static RandomizableArchive OpenWithCache(string path, string editorFilesFolder, UnimportManifestCache cache)
    {
        return RandomizableArchive.Open(path, CreateOpenOptions(), new Random(42), editorFilesFolder, cache);
    }

    private static Asset[] CreateRemovableTemplateAssets(string prefix) =>
    [
        SceneAssetHostTestFixtures.CreateSimpleObjectRaw($"{prefix}_SCRP_01", Vector3.Zero),
        SyntheticTableAssetFixtures.CreateSyntheticMinf($"{prefix}_MINF_01"),
        SceneAssetHostTestFixtures.CreateSimpleObjectRaw($"{prefix}_SIMP_01", new Vector3(1f, 2f, 3f))
    ];

    private static Asset[] CreateAllSixPreservedAssets(string prefix) =>
    [
        SyntheticTableAssetFixtures.ToSyntheticAsset(new CollisionTableAsset { Id = new AssetId(BKDRHash.Calculate($"{prefix}_COLL")), Name = $"{prefix}_COLL" }),
        SyntheticTableAssetFixtures.ToSyntheticAsset(new JawDataTableAsset { Id = new AssetId(BKDRHash.Calculate($"{prefix}_JAW")), Name = $"{prefix}_JAW" }),
        SyntheticTableAssetFixtures.CreateSyntheticLodt($"{prefix}_LODT", []),
        SyntheticTableAssetFixtures.ToSyntheticAsset(new SimpleShadowTableAsset { Id = new AssetId(BKDRHash.Calculate($"{prefix}_SHDW")), Name = $"{prefix}_SHDW" }),
        SyntheticTableAssetFixtures.ToSyntheticAsset(new PipeInfoTableAsset { Id = new AssetId(BKDRHash.Calculate($"{prefix}_PIPT")), Name = $"{prefix}_PIPT" }),
        SyntheticTableAssetFixtures.CreateSyntheticGcnV1Sndi($"{prefix}_SNDI", [], [])
    ];

    private static List<Asset> BuildSyntheticCharacterArchiveAssets(string prefix, int removableCount, int payloadSize)
    {
        var assets = new List<Asset>(removableCount + 6);
        assets.AddRange(CreateAllSixPreservedAssets(prefix));

        for (int i = 0; i < removableCount; i++)
        {
            byte[] payload = new byte[payloadSize];
            payload[0] = (byte)(i & 0xFF);
            payload[^1] = (byte)((i >> 8) & 0xFF);
            assets.Add(new AssetGeneric($"{prefix}_REM_{i:D4}", AssetType.RawImage, payload));
        }

        return assets;
    }

    private static void AssertUnimportResult(
        RandomizableArchive archive,
        IEnumerable<Asset> removable,
        IEnumerable<Asset> preserved,
        Asset keep)
    {
        foreach (var rem in removable)
            Assert.False(archive.ContainsAsset(rem.assetID), $"Removable asset {rem.assetName} should have been removed.");

        foreach (var pres in preserved)
            Assert.True(archive.ContainsAsset(pres.assetID), $"Preserved asset {pres.assetType} should remain untouched.");

        Assert.True(archive.ContainsAsset(keep.assetID), "Unrelated asset should remain untouched.");
    }

    private static void WriteSyntheticHip(
        string path,
        GameVersion game,
        Platform platform,
        IReadOnlyList<Asset> assets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));

        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01");
        var records = new List<AssetRecord>(assets.Count);
        foreach (var asset in assets)
        {
            asset.SetGame(game);
            records.Add(AssetService.BuildAssetRecord(asset, platform));
        }

        var layers = LayerService.BuildLayers(assets, game).Select(l => l.ToLayerEntry()).ToList();
        var hipb = new ArchiveHipbMetadata
        {
            HasNoLayers = 0,
            ScoobyPlatform = platform,
            IncrediblesGame = game,
            LayerNames = []
        };

        var container = new ArchiveContainer(game, platform, package, records, layers, hipb);
        new EvilHopContainerAdapter().Save(container, path, includeHipb: true);
    }
}
