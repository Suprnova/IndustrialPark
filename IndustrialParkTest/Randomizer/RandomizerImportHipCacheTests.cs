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
public sealed class RandomizerImportHipCacheTests : IDisposable
{
    private static readonly string[] BfbbTwentyLevels =
    [
        "jf01", "jf02", "jf03", "jf04",
        "gl01", "gl02", "gl03",
        "bc01", "bc02",
        "kf01", "kf02",
        "bb01", "bb02", "bb03", "bb04",
        "rb01", "rb02", "rb03",
        "sm01", "sm02"
    ];

    private static readonly (NpcType_BFBB NpcType, string FileName)[] SharedTikiArchives =
    [
        (NpcType_BFBB.tiki_wooden_bind, "tiki_wooden.HIP"),
        (NpcType_BFBB.tiki_lovey_dovey_bind, "tiki_floating.HIP"),
        (NpcType_BFBB.tiki_thunder_bind, "tiki_thunder.HIP"),
        (NpcType_BFBB.tiki_stone_bind, "tiki_stone.HIP"),
        (NpcType_BFBB.tiki_shhhh_bind, "tiki_shhh.HIP")
    ];

    private readonly ITestOutputHelper output;
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_import_cache_{Guid.NewGuid():N}");

    public RandomizerImportHipCacheTests(ITestOutputHelper output)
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
    public void Randomizer_PerformWithResult_Bfbb20LevelSharedImports_ParsesEachHipOnceAndMatchesUncachedBytes()
    {
        var backupDir = Path.Combine(tempRoot, "bfbb20_backup");
        var cachedDestDir = Path.Combine(tempRoot, "bfbb20_cached_dest");
        var uncachedDestDir = Path.Combine(tempRoot, "bfbb20_uncached_dest");
        var editorFilesDir = Path.Combine(tempRoot, "bfbb20_editor_files");
        Directory.CreateDirectory(cachedDestDir);
        Directory.CreateDirectory(uncachedDestDir);

        Assert.Equal(20, BfbbTwentyLevels.Length);

        var expectedHipPaths = new List<string>(SharedTikiArchives.Length);
        foreach (var (npcType, fileName) in SharedTikiArchives)
        {
            var hipPath = Path.Combine(editorFilesDir, "BattleForBikiniBottom", "GameCube", "Utility", fileName);
            WriteSyntheticHip(hipPath, GameVersion.BFBB, Platform.GameCube, CreateSharedTikiAssets(npcType, $"TIKI_{npcType}"));
            expectedHipPaths.Add(Path.GetFullPath(hipPath));
        }

        foreach (var level in BfbbTwentyLevels)
        {
            var relPath = Path.Combine(level[..2], $"{level}.hip");
            var sourcePath = Path.Combine(backupDir, relPath);
            WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, CreateLevelWithAllFiveTikis(level));
        }

        var loadedPaths = new List<string>();
        var randomizer = new RandomizerEngine(0);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.Tiki_Types = true;
        randomizer.settings.Tiki_Allow_Any_Type = false;
        randomizer.settings.TikiProbabilities.FloatingTiki = 1;
        randomizer.SetSeed("bfbb-20-import-cache");
        randomizer.ImportHipLoaderForTesting = (path, knownGame) =>
        {
            loadedPaths.Add(Path.GetFullPath(path));
            return ArchiveContainerAdapter.Default.Load(path, knownGame);
        };

        var host = new HeadlessRandomizerHost(editorFilesFolder: editorFilesDir);
        var result = randomizer.PerformWithResult(backupDir, cachedDestDir, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);

        Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);

        // 20 BFBB levels x 5 shared tiki HIPs = 100 imports, parsed exactly 5 times.
        Assert.Equal(5, loadedPaths.Count);
        foreach (var expectedPath in expectedHipPaths)
            Assert.Contains(expectedPath, loadedPaths, StringComparer.OrdinalIgnoreCase);

        // Replay the exact same scan order and RNG seed using standalone uncached RandomizableArchive.Open.
        var scanner = new RandomizerDirectoryScanner();
        var hipPaths = scanner.ScanHipPaths(backupDir, []);
        Assert.Equal(20, hipPaths.Count);

        var baselineRandom = new Random((int)randomizer.seed);
        foreach (var sourcePath in hipPaths)
        {
            var relPath = Path.GetRelativePath(backupDir, sourcePath);
            var cachedPath = Path.Combine(cachedDestDir, relPath);
            var uncachedPath = Path.Combine(uncachedDestDir, relPath);
            Directory.CreateDirectory(Path.GetDirectoryName(uncachedPath));

            using (var baseline = RandomizableArchive.Open(sourcePath, CreateOpenOptions(), baselineRandom, editorFilesDir))
            {
                baseline.Randomize(randomizer.settings);
                baseline.Save(uncachedPath);
            }

            Assert.True(File.Exists(cachedPath), $"Expected cached output archive at {cachedPath}");
            AssertArchiveBytesEqualIgnoringModifiedDate(File.ReadAllBytes(uncachedPath), File.ReadAllBytes(cachedPath));
        }
    }

    [Fact]
    public void ImportHipCache_RepeatedOverwriteAndNoOverwriteImports_PreserveTemplateAndMatchUncachedResults()
    {
        var sharedHipPath = Path.Combine(tempRoot, "shared_overwrite_test.hip");
        var collidingAsset = CreateFogRaw("SHARED_COLLIDE_SCRP", 38f);
        var uniqueAsset1 = CreateFogRaw("SHARED_UNIQUE_SCRP_1", 13f);
        var uniqueAsset2 = SceneAssetHostTestFixtures.CreateSimpleObjectRaw("SHARED_UNIQUE_SIMP_2", new Vector3(4f, 5f, 6f));
        var sharedLodt = SyntheticTableAssetFixtures.CreateSyntheticLodt("SHARED_LODT", []);

        WriteSyntheticHip(sharedHipPath, GameVersion.BFBB, Platform.GameCube, [collidingAsset, uniqueAsset1, uniqueAsset2, sharedLodt]);

        int loadCount = 0;
        var cache = new ImportHipCache((path, knownGame) =>
        {
            loadCount++;
            return ArchiveContainerAdapter.Default.Load(path, knownGame);
        });

        // Verify clone sharing and isolation invariants directly.
        ArchiveContainer clone1 = cache.GetContainerClone(sharedHipPath, GameVersion.BFBB);
        ArchiveContainer clone2 = cache.GetContainerClone(sharedHipPath, GameVersion.BFBB);
        Assert.Equal(1, loadCount);
        Assert.Null(clone1.EvilHopArchive);
        Assert.Null(clone2.EvilHopArchive);
        Assert.Same(clone1.Package, clone2.Package);
        Assert.Same(clone1.Hipb, clone2.Hipb);
        Assert.Same(clone1.FormatProfile, clone2.FormatProfile);
        Assert.NotSame(clone1.Assets, clone2.Assets);
        Assert.NotSame(clone1.Layers, clone2.Layers);
        Assert.Equal(clone1.Assets.Count, clone2.Assets.Count);
        for (int i = 0; i < clone1.Assets.Count; i++)
            Assert.Same(clone1.Assets[i], clone2.Assets[i]);
        Assert.Equal(clone1.Layers.Count, clone2.Layers.Count);
        for (int i = 0; i < clone1.Layers.Count; i++)
        {
            Assert.NotSame(clone1.Layers[i], clone2.Layers[i]);
            Assert.NotSame(clone1.Layers[i].AssetIds, clone2.Layers[i].AssetIds);
            Assert.Equal(clone1.Layers[i].AssetIds, clone2.Layers[i].AssetIds);
        }

        int initialLayerAssetCount = clone1.Layers.Sum(l => l.AssetIds.Count);

        // Run alternating forceOverwrite: false (triggers excludedAssetIds + layer.AssetIds.RemoveAll)
        // and forceOverwrite: true imports across multiple target archives and compare with uncached runs.
        bool[] overwriteSequence = [false, true, false, true];
        for (int i = 0; i < overwriteSequence.Length; i++)
        {
            bool overwrite = overwriteSequence[i];
            var targetPath = Path.Combine(tempRoot, $"target_ow_{i}.hip");
            var existingCollide = CreateFogRaw("SHARED_COLLIDE_SCRP", 5f);
            var targetLodt = SyntheticTableAssetFixtures.CreateSyntheticLodt("TARGET_LODT", []);
            var targetKeep = CreateFogRaw($"TARGET_KEEP_{i}", 8f);
            WriteSyntheticHip(targetPath, GameVersion.BFBB, Platform.GameCube, [existingCollide, targetLodt, targetKeep]);

            var cachedSavePath = Path.Combine(tempRoot, $"target_ow_{i}_cached.hip");
            var uncachedSavePath = Path.Combine(tempRoot, $"target_ow_{i}_uncached.hip");

            uint[] cachedIds;
            using (var cachedArchive = OpenWithImportCache(targetPath, tempRoot, cache))
            {
                var adapter = new RandomizableArchiveContextAdapter(cachedArchive);
                cachedIds = adapter.ImportHipFile(sharedHipPath, overwrite).ToArray();
                cachedArchive.Save(cachedSavePath);
            }

            uint[] uncachedIds;
            using (var uncachedArchive = OpenStandalone(targetPath, tempRoot))
            {
                uncachedIds = uncachedArchive.Transformer.ImportHip(sharedHipPath, overwrite, knownGame: uncachedArchive.Game).ToArray();
                uncachedArchive.Save(uncachedSavePath);
            }

            Assert.Equal(uncachedIds, cachedIds);
            AssertArchiveBytesEqualIgnoringModifiedDate(File.ReadAllBytes(uncachedSavePath), File.ReadAllBytes(cachedSavePath));
        }

        // Verify the cached template was never mutated by any of the imports.
        Assert.Equal(1, loadCount);
        ArchiveContainer cloneAfter = cache.GetContainerClone(sharedHipPath, GameVersion.BFBB);
        Assert.Equal(1, loadCount);
        Assert.Equal(clone1.Assets.Count, cloneAfter.Assets.Count);
        Assert.Equal(initialLayerAssetCount, cloneAfter.Layers.Sum(l => l.AssetIds.Count));
        Assert.Null(cloneAfter.EvilHopArchive);
    }

    [Fact]
    public void ImportHipCache_NormalizesPathsAndGameKeys_FallsBackForNonHip_AndDoesNotCacheErrors()
    {
        var nestedDir = Path.Combine(tempRoot, "norm_a", "norm_b");
        Directory.CreateDirectory(nestedDir);
        var realPath = Path.Combine(nestedDir, "Template.hip");
        var sampleAsset = CreateFogRaw("NORM_IMPORT_SCRP", 4f);
        WriteSyntheticHip(realPath, GameVersion.BFBB, Platform.GameCube, [sampleAsset]);

        int loadCount = 0;
        var cache = new ImportHipCache((path, knownGame) =>
        {
            loadCount++;
            return ArchiveContainerAdapter.Default.Load(path, knownGame);
        });

        var dotSegmentPath = Path.Combine(nestedDir, "..", "norm_b", "Template.hip");
        var upperCasePath = realPath.ToUpperInvariant();

        ArchiveContainer first = cache.GetContainerClone(realPath, GameVersion.BFBB);
        ArchiveContainer second = cache.GetContainerClone(dotSegmentPath, GameVersion.BFBB);
        ArchiveContainer third = cache.GetContainerClone(upperCasePath, GameVersion.BFBB);

        Assert.Equal(1, loadCount);
        Assert.NotSame(first, second);
        Assert.NotSame(first, third);
        Assert.Equal(first.Assets.Select(a => a.AssetID), second.Assets.Select(a => a.AssetID));
        Assert.Equal(first.Assets.Select(a => a.AssetID), third.Assets.Select(a => a.AssetID));

        // Different GameVersion key on the same path must be cached separately (Incredibles vs TSSM share container format).
        var sharedMoviePath = Path.Combine(nestedDir, "SharedMovie.hip");
        WriteSyntheticHip(sharedMoviePath, GameVersion.Incredibles, Platform.GameCube, [sampleAsset]);
        ArchiveContainer incrediblesClone = cache.GetContainerClone(sharedMoviePath, GameVersion.Incredibles);
        ArchiveContainer tssmClone = cache.GetContainerClone(sharedMoviePath, GameVersion.TSSM);
        Assert.Equal(3, loadCount);
        Assert.NotNull(incrediblesClone);
        Assert.NotNull(tssmClone);
        Assert.Equal(GameVersion.Incredibles, incrediblesClone.Game);
        Assert.Equal(GameVersion.TSSM, tssmClone.Game);

        // Missing file throws without poisoning the cache; creating the file afterward succeeds.
        var missingPath = Path.Combine(tempRoot, "created_later_import.hip");
        Assert.Throws<FileNotFoundException>(() => { cache.GetContainerClone(missingPath, GameVersion.BFBB); });

        WriteSyntheticHip(missingPath, GameVersion.BFBB, Platform.GameCube, [sampleAsset]);
        ArchiveContainer afterCreate = cache.GetContainerClone(missingPath, GameVersion.BFBB);
        Assert.Equal(5, loadCount);
        Assert.Contains(afterCreate.Assets, a => a.AssetID == sampleAsset.assetID);

        // Corrupt file throws without poisoning the cache; replacing with valid archive succeeds.
        var corruptPath = Path.Combine(tempRoot, "corrupt_import.hip");
        File.WriteAllBytes(corruptPath, [0x01, 0x02, 0x03, 0x04]);
        Assert.ThrowsAny<Exception>(() => { cache.GetContainerClone(corruptPath, GameVersion.BFBB); });

        WriteSyntheticHip(corruptPath, GameVersion.BFBB, Platform.GameCube, [sampleAsset]);
        ArchiveContainer afterRepair = cache.GetContainerClone(corruptPath, GameVersion.BFBB);
        Assert.Equal(7, loadCount);
        Assert.Contains(afterRepair.Assets, a => a.AssetID == sampleAsset.assetID);

        // Context adapter falls back to path-based ImportHip for invalid extensions without hitting the cache.
        var targetPath = Path.Combine(tempRoot, "fallback_target.hip");
        WriteSyntheticHip(targetPath, GameVersion.BFBB, Platform.GameCube, [CreateFogRaw("TARGET_ONLY", 4f)]);
        int loadsBeforeFallback = loadCount;
        using (var target = OpenWithImportCache(targetPath, tempRoot, cache))
        {
            var adapter = new RandomizableArchiveContextAdapter(target);
            var invalidResult = adapter.ImportHipFile(Path.Combine(tempRoot, "invalid_file.txt"), overwrite: true);
            Assert.Null(invalidResult);
            Assert.Equal(loadsBeforeFallback, loadCount);
        }
    }

    [Fact]
    public void Randomizer_ConsecutiveRuns_DoNotShareImportCacheAndObserveDiskChanges()
    {
        var backupDir = Path.Combine(tempRoot, "consec_backup");
        var destRun1 = Path.Combine(tempRoot, "consec_dest1");
        var destRun2 = Path.Combine(tempRoot, "consec_dest2");
        var editorFilesDir = Path.Combine(tempRoot, "consec_editor_files");
        Directory.CreateDirectory(destRun1);
        Directory.CreateDirectory(destRun2);

        var tikiMinf = SyntheticTableAssetFixtures.CreateSyntheticMinf("tiki_wooden_bind.MINF");
        var assetV1 = CreateFogRaw("TIKI_WOOD_V1", 4f);
        var assetV2 = CreateFogRaw("TIKI_WOOD_V2", 8f);

        var woodenHipPath = Path.Combine(editorFilesDir, "BattleForBikiniBottom", "GameCube", "Utility", "tiki_wooden.HIP");
        WriteSyntheticHip(woodenHipPath, GameVersion.BFBB, Platform.GameCube, [tikiMinf, assetV1]);

        foreach (var level in new[] { "jf01", "jf02" })
        {
            var vil = CreateVilRaw($"VIL_TIKI_{level}", new Vector3(1f, 2f, 3f), NpcType_BFBB.tiki_wooden_bind);
            WriteSyntheticHip(Path.Combine(backupDir, "jf", $"{level}.hip"), GameVersion.BFBB, Platform.GameCube, [vil]);
        }

        int run1Loads = 0;
        var randomizer = new RandomizerEngine(0);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.Tiki_Types = true;
        randomizer.settings.Tiki_Allow_Any_Type = false;
        randomizer.SetSeed("consec-import-cache");
        randomizer.ImportHipLoaderForTesting = (path, knownGame) =>
        {
            run1Loads++;
            return ArchiveContainerAdapter.Default.Load(path, knownGame);
        };

        var host = new HeadlessRandomizerHost(editorFilesFolder: editorFilesDir);
        var result1 = randomizer.PerformWithResult(backupDir, destRun1, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);
        Assert.Equal(RandomizerRunStatus.Succeeded, result1.Status);
        Assert.Equal(1, run1Loads);

        foreach (var level in new[] { "jf01.hip", "jf02.hip" })
        {
            using var out1 = OpenStandalone(Path.Combine(destRun1, "jf", level), editorFilesDir);
            Assert.True(out1.ContainsAsset(assetV1.assetID));
            Assert.False(out1.ContainsAsset(assetV2.assetID));
        }

        // Update the shared EditorFiles archive on disk between runs.
        WriteSyntheticHip(woodenHipPath, GameVersion.BFBB, Platform.GameCube, [tikiMinf, assetV1, assetV2]);

        int run2Loads = 0;
        randomizer.ImportHipLoaderForTesting = (path, knownGame) =>
        {
            run2Loads++;
            return ArchiveContainerAdapter.Default.Load(path, knownGame);
        };

        var result2 = randomizer.PerformWithResult(backupDir, destRun2, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);
        Assert.Equal(RandomizerRunStatus.Succeeded, result2.Status);
        Assert.Equal(1, run2Loads);

        foreach (var level in new[] { "jf01.hip", "jf02.hip" })
        {
            using var out2 = OpenStandalone(Path.Combine(destRun2, "jf", level), editorFilesDir);
            Assert.True(out2.ContainsAsset(assetV1.assetID));
            Assert.True(out2.ContainsAsset(assetV2.assetID));
        }
    }

    [Fact]
    public void RandomizableArchive_StandaloneOpenWithoutCache_FallsBackDirectlyToTransformerImportHip()
    {
        var editorFilesDir = Path.Combine(tempRoot, "standalone_editor_files");
        var sharedHipPath = Path.Combine(editorFilesDir, "BattleForBikiniBottom", "GameCube", "Utility", "numbers.hip");
        var level1Path = Path.Combine(tempRoot, "standalone_imp_1.hip");
        var level2Path = Path.Combine(tempRoot, "standalone_imp_2.hip");

        var assetV1 = CreateFogRaw("STANDALONE_IMP_V1", 4f);
        var assetV2 = CreateFogRaw("STANDALONE_IMP_V2", 8f);
        var keep = CreateFogRaw("STANDALONE_IMP_KEEP", 12f);

        WriteSyntheticHip(sharedHipPath, GameVersion.BFBB, Platform.GameCube, [assetV1]);
        WriteSyntheticHip(level1Path, GameVersion.BFBB, Platform.GameCube, [keep]);
        WriteSyntheticHip(level2Path, GameVersion.BFBB, Platform.GameCube, [keep]);

        // Public 2-argument Open overload (no cache)
        using (var archive1 = RandomizableArchive.Open(level1Path, CreateOpenOptions()))
        {
            var adapter1 = new RandomizableArchiveContextAdapter(archive1);
            adapter1.ImportHipFile(sharedHipPath, overwrite: true);
            Assert.True(archive1.ContainsAsset(assetV1.assetID));
            Assert.False(archive1.ContainsAsset(assetV2.assetID));
            Assert.True(archive1.ContainsAsset(keep.assetID));
        }

        // Modify shared file on disk; standalone 4-argument overload must observe the update without stale caching.
        WriteSyntheticHip(sharedHipPath, GameVersion.BFBB, Platform.GameCube, [assetV1, assetV2]);

        using (var archive2 = RandomizableArchive.Open(level2Path, CreateOpenOptions(), new Random(123), editorFilesDir))
        {
            archive2.ProgImportHip("Utility", "numbers.hip");
            Assert.True(archive2.ContainsAsset(assetV1.assetID));
            Assert.True(archive2.ContainsAsset(assetV2.assetID));
            Assert.True(archive2.ContainsAsset(keep.assetID));
        }
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void ImportHipCache_20Level5SharedArchiveBenchmark_ReducesAllocationsAndProducesIdenticalBytes()
    {
        var editorFilesDir = Path.Combine(tempRoot, "bench_editor_files");
        var targetsDir = Path.Combine(tempRoot, "bench_targets");
        var uncachedSaveDir = Path.Combine(tempRoot, "bench_uncached_out");
        var cachedSaveDir = Path.Combine(tempRoot, "bench_cached_out");
        Directory.CreateDirectory(targetsDir);
        Directory.CreateDirectory(uncachedSaveDir);
        Directory.CreateDirectory(cachedSaveDir);

        // 5 shared 60-asset BFBB GameCube .hip files
        var sharedHipPaths = new string[5];
        for (int s = 0; s < sharedHipPaths.Length; s++)
        {
            sharedHipPaths[s] = Path.Combine(editorFilesDir, "BattleForBikiniBottom", "GameCube", "Utility", $"shared_{s}.hip");
            var sharedAssets = BuildSyntheticSharedImportAssets($"SH{s}", assetCount: 60, payloadSize: 16384);
            WriteSyntheticHip(sharedHipPaths[s], GameVersion.BFBB, Platform.GameCube, sharedAssets);
        }

        // 20 synthetic BFBB GameCube target archives
        var targetPaths = new string[20];
        for (int t = 0; t < targetPaths.Length; t++)
        {
            targetPaths[t] = Path.Combine(targetsDir, $"lvl{t:D2}.hip");
            WriteSyntheticHip(targetPaths[t], GameVersion.BFBB, Platform.GameCube, [CreateFogRaw($"LVL_{t:D2}_KEEP", 4f)]);
        }

        static (int ImportCount, int ParseCount) RunUncachedTrial(
            string[] targets,
            string[] sharedHips,
            string editorFiles,
            string saveDir)
        {
            int imports = 0;
            int parses = 0;
            for (int t = 0; t < targets.Length; t++)
            {
                using var archive = OpenStandalone(targets[t], editorFiles);
                for (int s = 0; s < sharedHips.Length; s++)
                {
                    parses++;
                    imports++;
                    archive.Transformer.ImportHip(sharedHips[s], true, knownGame: archive.Game);
                }

                if (saveDir != null)
                    archive.Save(Path.Combine(saveDir, $"lvl{t:D2}.hip"));
            }

            return (imports, parses);
        }

        static (int ImportCount, int ParseCount) RunCachedTrial(
            string[] targets,
            string[] sharedHips,
            string editorFiles,
            string saveDir)
        {
            int imports = 0;
            int parses = 0;
            var cache = new ImportHipCache((path, knownGame) =>
            {
                parses++;
                return ArchiveContainerAdapter.Default.Load(path, knownGame);
            });

            for (int t = 0; t < targets.Length; t++)
            {
                using var archive = OpenWithImportCache(targets[t], editorFiles, cache);
                var adapter = new RandomizableArchiveContextAdapter(archive);
                for (int s = 0; s < sharedHips.Length; s++)
                {
                    imports++;
                    adapter.ImportHipFile(sharedHips[s], overwrite: true);
                }

                if (saveDir != null)
                    archive.Save(Path.Combine(saveDir, $"lvl{t:D2}.hip"));
            }

            return (imports, parses);
        }

        // Warmup + byte-equivalence check across all 20 saved archives.
        var warmUncached = RunUncachedTrial(targetPaths, sharedHipPaths, editorFilesDir, uncachedSaveDir);
        var warmCached = RunCachedTrial(targetPaths, sharedHipPaths, editorFilesDir, cachedSaveDir);

        Assert.Equal(100, warmUncached.ImportCount);
        Assert.Equal(100, warmUncached.ParseCount);
        Assert.Equal(100, warmCached.ImportCount);
        Assert.Equal(5, warmCached.ParseCount);

        for (int t = 0; t < targetPaths.Length; t++)
        {
            byte[] expectedBytes = File.ReadAllBytes(Path.Combine(uncachedSaveDir, $"lvl{t:D2}.hip"));
            byte[] actualBytes = File.ReadAllBytes(Path.Combine(cachedSaveDir, $"lvl{t:D2}.hip"));
            AssertArchiveBytesEqualIgnoringModifiedDate(expectedBytes, actualBytes);
        }

        const int trials = 5;
        var uncachedTimes = new double[trials];
        var cachedTimes = new double[trials];
        var uncachedAllocs = new long[trials];
        var cachedAllocs = new long[trials];

        for (int r = 0; r < trials; r++)
        {
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            var uRes = RunUncachedTrial(targetPaths, sharedHipPaths, editorFilesDir, saveDir: null);
            sw.Stop();
            uncachedAllocs[r] = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            uncachedTimes[r] = sw.Elapsed.TotalMilliseconds;
            Assert.Equal(100, uRes.ParseCount);

            allocBefore = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            var cRes = RunCachedTrial(targetPaths, sharedHipPaths, editorFilesDir, saveDir: null);
            sw.Stop();
            cachedAllocs[r] = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            cachedTimes[r] = sw.Elapsed.TotalMilliseconds;
            Assert.Equal(5, cRes.ParseCount);
        }

        Array.Sort(uncachedTimes);
        Array.Sort(cachedTimes);
        Array.Sort(uncachedAllocs);
        Array.Sort(cachedAllocs);

        double medianUncachedMs = uncachedTimes[trials / 2];
        double medianCachedMs = cachedTimes[trials / 2];
        long medianUncachedBytes = uncachedAllocs[trials / 2];
        long medianCachedBytes = cachedAllocs[trials / 2];

        output.WriteLine(
            $"20-level x 5-shared-archive BFBB import benchmark (100 imports/trial): " +
            $"uncached={medianUncachedMs:F3} ms / {medianUncachedBytes:N0} B (100 parses), " +
            $"cached={medianCachedMs:F3} ms / {medianCachedBytes:N0} B (5 parses), " +
            $"speedup={(medianCachedMs > 0 ? medianUncachedMs / medianCachedMs : 0):F2}x, " +
            $"alloc_reduction={(1.0 - (double)medianCachedBytes / medianUncachedBytes) * 100.0:F2}%");

        // Deterministic allocation invariant (no wall-clock assertions).
        Assert.True(
            medianCachedBytes < medianUncachedBytes * 80 / 100,
            $"Expected cached allocations ({medianCachedBytes:N0} B) to be under 80% of uncached ({medianUncachedBytes:N0} B).");
    }

    private static ArchiveOpenOptions CreateOpenOptions() => new()
    {
        Subscriptions = false,
        Host = HeadlessArchiveHost.Instance,
        KnownGame = GameVersion.BFBB,
        KnownPlatform = Platform.GameCube
    };

    private static RandomizableArchive OpenStandalone(string path, string editorFilesFolder) =>
        RandomizableArchive.Open(path, CreateOpenOptions(), new Random(42), editorFilesFolder);

    private static RandomizableArchive OpenWithImportCache(string path, string editorFilesFolder, ImportHipCache cache) =>
        RandomizableArchive.Open(path, CreateOpenOptions(), new Random(42), editorFilesFolder, unimportManifestCache: null, importHipCache: cache);

    private static List<Asset> CreateSharedTikiAssets(NpcType_BFBB npcType, string prefix)
    {
        string minfName = npcType + ".MINF";
        return
        [
            SyntheticTableAssetFixtures.CreateSyntheticMinf(minfName),
            CreateFogRaw($"{prefix}_SCRP", 8f),
            SceneAssetHostTestFixtures.CreateSimpleObjectRaw($"{prefix}_SIMP", new Vector3(1f, 2f, 3f)),
            SyntheticTableAssetFixtures.CreateSyntheticLodt($"{prefix}_LODT", [])
        ];
    }

    private static List<Asset> CreateLevelWithAllFiveTikis(string levelName)
    {
        var assets = new List<Asset>(SharedTikiArchives.Length + 1);
        for (int i = 0; i < SharedTikiArchives.Length; i++)
        {
            var npcType = SharedTikiArchives[i].NpcType;
            assets.Add(CreateVilRaw($"VIL_{levelName.ToUpperInvariant()}_{i}", new Vector3(i * 2f, 0f, 0f), npcType));
        }

        assets.Add(CreateFogRaw($"KEEP_{levelName.ToUpperInvariant()}", 6f));
        return assets;
    }

    private static AssetGeneric CreateFogRaw(string name, float startDistance)
    {
        return SceneAssetHostTestFixtures.CreateRawAssetFromEvilHop(
            new EvilHop.Assets.FogAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
                Name = name,
                StartDistance = startDistance
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Fog);
    }

    private static AssetGeneric CreateVilRaw(string name, Vector3 pos, NpcType_BFBB npcType)
    {
        var vil = new EvilHop.Assets.VillainAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Position = new System.Numerics.Vector3(pos.X, pos.Y, pos.Z),
            Scale = System.Numerics.Vector3.One,
            NpcModelId = new EvilHop.Common.AssetId((uint)npcType)
        };
        vil.Physical.ModelId = new EvilHop.Common.AssetId(RandomizerHipImportService.GetBfbbNpcMinfHash(npcType));
        return SceneAssetHostTestFixtures.CreateRawAssetFromEvilHop(vil, GameVersion.BFBB, Platform.GameCube, AssetType.Villain);
    }

    private static List<Asset> BuildSyntheticSharedImportAssets(string prefix, int assetCount, int payloadSize)
    {
        var assets = new List<Asset>(assetCount);
        for (int i = 0; i < assetCount; i++)
        {
            byte[] payload = new byte[payloadSize];
            payload[0] = (byte)(i & 0xFF);
            payload[^1] = (byte)((i >> 8) & 0xFF);
            assets.Add(new AssetGeneric($"{prefix}_ASSET_{i:D4}", AssetType.RawImage, payload));
        }

        return assets;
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

    private static void AssertArchiveBytesEqualIgnoringModifiedDate(byte[] expected, byte[] actual)
    {
        byte[] normalizedExpected = ZeroPmodTimestamp(expected);
        byte[] normalizedActual = ZeroPmodTimestamp(actual);
        Assert.Equal(normalizedExpected, normalizedActual);
    }

    private static byte[] ZeroPmodTimestamp(byte[] hipBytes)
    {
        byte[] copy = (byte[])hipBytes.Clone();
        // PMOD block: 4-byte tag 'P','M','O','D' + 4-byte length (4) + 4-byte Unix timestamp.
        int limit = Math.Min(copy.Length - 12, 256);
        for (int i = 0; i <= limit; i++)
        {
            if (copy[i] == (byte)'P' &&
                copy[i + 1] == (byte)'M' &&
                copy[i + 2] == (byte)'O' &&
                copy[i + 3] == (byte)'D')
            {
                copy[i + 8] = 0;
                copy[i + 9] = 0;
                copy[i + 10] = 0;
                copy[i + 11] = 0;
                break;
            }
        }

        return copy;
    }
}
