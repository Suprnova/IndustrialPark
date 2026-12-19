using EvilHop.Assets;
using EvilHop.Primitives;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Xunit;
using EvilArchive = EvilHop.Archive;
using Asset = IndustrialPark.Assets.Asset;
using LegacyLink = IndustrialPark.Assets.Link;
using RandomizerEngine = IndustrialPark.Randomizer.Randomizer;
using SharpVector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class RandomizerLookupOptimizationTests : IDisposable
{
    private readonly ITestOutputHelper output;
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_opt_{Guid.NewGuid():N}");

    public RandomizerLookupOptimizationTests(ITestOutputHelper output)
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
    public void ShuffleCameras_ExcludesStartCamBusStopAndTaxi_AndPreservesDeterministicOrder()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_cams.hip");

        var startCam = CreateCamera("STARTCAM", new SharpVector3(1000f, 1000f, 1000f), 0);
        var busCam = CreateCamera("BUS_CAM", new SharpVector3(2000f, 2000f, 2000f), 1);
        var taxiCam = CreateCamera("TAXI_CAM", new SharpVector3(3000f, 3000f, 3000f), 2);

        var freeCams = Enumerable.Range(0, 6)
            .Select(i => CreateCamera($"FREE_CAM_{i:D2}", new SharpVector3(10f * (i + 1), 20f * (i + 1), 30f * (i + 1)), i + 3))
            .ToList();

        var busStop = new DynaGObjectBusStop("BUS_STOP_01", 0u, busCam.assetID, 0u);
        var taxi = CreateDynaTaxi("TAXI_01", taxiCam.assetID);
        var filler = Enumerable.Range(0, 10)
            .Select(i => (Asset)new AssetSIMP($"FILLER_SIMP_{i:D2}", new SharpVector3(i, i * 2f, i * 3f), AssetTemplate.Simple_Object))
            .ToList();

        var allAssets = new List<Asset> { startCam, busCam, taxiCam, busStop, taxi };
        allAssets.AddRange(freeCams);
        allAssets.AddRange(filler);

        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, allAssets);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Cameras = true;

        (byte[] Snapshot, Dictionary<uint, (Vector3 Pos, Vector3 Fwd, Vector3 Up, Vector3 Left, Vector3 View)> Cameras) RunShuffle(int seed, string outName)
        {
            var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, seed);
            Assert.True(archive.Randomize(settings));

            var outPath = Path.Combine(tempRoot, outName);
            archive.Save(outPath);

            var cams = new Dictionary<uint, (Vector3, Vector3, Vector3, Vector3, Vector3)>();
            foreach (var id in new[] { startCam.assetID, busCam.assetID, taxiCam.assetID }.Concat(freeCams.Select(c => c.assetID)))
            {
                var cam = Assert.IsAssignableFrom<CameraAsset>(archive.GetAssetHost(id).EvilHopAsset);
                cams[id] = (cam.Position, cam.Forward, cam.Up, cam.Left, cam.ViewOffset);
            }

            return (ReadDeterministicArchiveSnapshot(outPath, GameVersion.BFBB), cams);
        }

        var runA1 = RunShuffle(1337, "cams_a1.hip");
        var runA2 = RunShuffle(1337, "cams_a2.hip");
        var runB = RunShuffle(7331, "cams_b.hip");

        // Exact seeded determinism.
        Assert.Equal(runA1.Snapshot, runA2.Snapshot);
        Assert.NotEqual(runA1.Snapshot, runB.Snapshot);

        // STARTCAM, BusStop-targeted, and Taxi-targeted cameras must never move.
        Assert.Equal(new Vector3(1000f, 1000f, 1000f), runA1.Cameras[startCam.assetID].Pos);
        Assert.Equal(new Vector3(2000f, 2000f, 2000f), runA1.Cameras[busCam.assetID].Pos);
        Assert.Equal(new Vector3(3000f, 3000f, 3000f), runA1.Cameras[taxiCam.assetID].Pos);

        // Free cameras must be a permutation of the original 6 positions.
        var expectedX = freeCams.Select((_, i) => 10f * (i + 1)).OrderBy(x => x).ToArray();
        var actualX = freeCams.Select(c => runA1.Cameras[c.assetID].Pos.X).OrderBy(x => x).ToArray();
        Assert.Equal(expectedX, actualX);

        // Also verify zero-BusStop / zero-Taxi fast path produces deterministic shuffle.
        var noBusTaxiPath = Path.Combine(tempRoot, "bb01_cams_no_bustaxi.hip");
        var noBusTaxiAssets = new List<Asset> { startCam };
        noBusTaxiAssets.AddRange(freeCams);
        WriteSyntheticHip(noBusTaxiPath, GameVersion.BFBB, Platform.GameCube, noBusTaxiAssets);

        var fast1 = OpenRandomizable(noBusTaxiPath, GameVersion.BFBB, Platform.GameCube, 9001);
        var fast2 = OpenRandomizable(noBusTaxiPath, GameVersion.BFBB, Platform.GameCube, 9001);
        Assert.True(fast1.Randomize(settings));
        Assert.True(fast2.Randomize(settings));

        var fastOut1 = Path.Combine(tempRoot, "fast1.hip");
        var fastOut2 = Path.Combine(tempRoot, "fast2.hip");
        fast1.Save(fastOut1);
        fast2.Save(fastOut2);
        Assert.Equal(
            ReadDeterministicArchiveSnapshot(fastOut1, GameVersion.BFBB),
            ReadDeterministicArchiveSnapshot(fastOut2, GameVersion.BFBB));
        Assert.Equal(
            new Vector3(1000f, 1000f, 1000f),
            Assert.IsAssignableFrom<CameraAsset>(fast1.GetAssetHost(startCam.assetID).EvilHopAsset).Position);
    }

    [Fact]
    public void ShuffleFloatingBlocks_MovesEvilHopAndLegacyDrivenHostsOnce_AndAccumulatesMultiDriverDeltas()
    {
        var sourcePath = Path.Combine(tempRoot, "fb01.hip");
        uint fbModelHash = BKDRHash.Calculate("fb_platform");

        var plat0 = new AssetPLAT("BLOCK_0", new SharpVector3(10f, 0f, 0f), AssetTemplate.Platform) { Model = "block_model" };
        var plat1 = new AssetPLAT("BLOCK_1", new SharpVector3(50f, 10f, 0f), AssetTemplate.Platform) { Model = "block_model" };
        var plat2 = new AssetPLAT("BLOCK_2", new SharpVector3(90f, 20f, 0f), AssetTemplate.Platform) { Model = "block_model" };
        var plat3 = new AssetPLAT("BLOCK_3", new SharpVector3(130f, 30f, 0f), AssetTemplate.Platform) { Model = "block_model" };
        var dizzyPlat = new AssetPLAT("DIZZY_BLOCK", new SharpVector3(500f, 0f, 0f), AssetTemplate.Platform) { Model = "block_model" };
        var fbPlat = new AssetPLAT("FB_EXCLUDED", new SharpVector3(600f, 0f, 0f), AssetTemplate.Platform) { Model = fbModelHash };

        // Single Drivenby link (EvilHop-backed).
        var singleDriven = new AssetSIMP("SINGLE_DRIVEN", new SharpVector3(12f, 5f, 1f), AssetTemplate.Simple_Object)
        {
            Links = [CreateDrivenByLink(plat0.assetID)]
        };

        // Duplicate Drivenby links to the SAME platform (EvilHop-backed): delta must apply only ONCE.
        var dupDrivenEvil = new AssetSIMP("DUP_DRIVEN_EVIL", new SharpVector3(14f, 7f, 2f), AssetTemplate.Simple_Object)
        {
            Links = [CreateDrivenByLink(plat0.assetID), CreateDrivenByLink(plat0.assetID)]
        };

        // Duplicate Drivenby links to the SAME platform (Legacy-backed AssetDSTR in TSSM): delta must apply only ONCE.
        var dupDrivenLegacy = new AssetDSTR("DUP_DRIVEN_LEGACY", new SharpVector3(54f, 17f, 3f), AssetTemplate.Crate)
        {
            Links = [CreateDrivenByLink(plat1.assetID), CreateDrivenByLink(plat1.assetID)]
        };

        // Entity driven by TWO DIFFERENT platforms (EvilHop-backed): must accumulate delta0 + delta1.
        var multiDriverEntity = new AssetSIMP("MULTI_DRIVER_ENTITY", new SharpVector3(25f, 15f, 4f), AssetTemplate.Simple_Object)
        {
            Links = [CreateDrivenByLink(plat0.assetID), CreateDrivenByLink(plat1.assetID)]
        };

        var unrelatedLegacy = new AssetGeneric("UNRELATED_LEGACY", AssetType.RawImage, [1, 2, 3, 4]);

        WriteSyntheticHip(
            sourcePath,
            GameVersion.TSSM,
            Platform.GameCube,
            [plat0, plat1, plat2, plat3, dizzyPlat, fbPlat, singleDriven, dupDrivenEvil, dupDrivenLegacy, multiDriverEntity, unrelatedLegacy]);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.FloatingBlockChallenge = true;

        (byte[] Snapshot, RandomizableArchive Archive) RunFloatingBlocks(int seed, string outName)
        {
            var archive = OpenRandomizable(sourcePath, GameVersion.TSSM, Platform.GameCube, seed);

            Assert.True(archive.GetHost(dupDrivenEvil.assetID).IsEvilHopBacked);
            Assert.False(archive.GetHost(dupDrivenLegacy.assetID).IsEvilHopBacked);

            Assert.True(archive.Randomize(settings));

            var outPath = Path.Combine(tempRoot, outName);
            archive.Save(outPath);
            return (ReadDeterministicArchiveSnapshot(outPath, GameVersion.TSSM), archive);
        }

        var runA1 = RunFloatingBlocks(4242, "fb_a1.hip");
        var runA2 = RunFloatingBlocks(4242, "fb_a2.hip");
        var runB = RunFloatingBlocks(9999, "fb_b.hip");

        Assert.Equal(runA1.Snapshot, runA2.Snapshot);
        Assert.NotEqual(runA1.Snapshot, runB.Snapshot);

        var archive = runA1.Archive;
        var pos0 = Assert.IsAssignableFrom<PlatformAsset>(archive.GetAssetHost(plat0.assetID).EvilHopAsset).Position;
        var pos1 = Assert.IsAssignableFrom<PlatformAsset>(archive.GetAssetHost(plat1.assetID).EvilHopAsset).Position;
        var posDizzy = Assert.IsAssignableFrom<PlatformAsset>(archive.GetAssetHost(dizzyPlat.assetID).EvilHopAsset).Position;
        var posFb = Assert.IsAssignableFrom<PlatformAsset>(archive.GetAssetHost(fbPlat.assetID).EvilHopAsset).Position;

        var delta0 = pos0 - new Vector3(10f, 0f, 0f);
        var delta1 = pos1 - new Vector3(50f, 10f, 0f);

        // Excluded platforms remain untouched.
        Assert.Equal(new Vector3(500f, 0f, 0f), posDizzy);
        Assert.Equal(new Vector3(600f, 0f, 0f), posFb);

        // Single-driven EvilHop entity moved by delta0.
        var posSingle = Assert.IsAssignableFrom<SimpleObjectAsset>(archive.GetAssetHost(singleDriven.assetID).EvilHopAsset).Position;
        AssertVectorEqual(new Vector3(12f, 5f, 1f) + delta0, posSingle);

        // Duplicate-link EvilHop entity moved by delta0 ONCE (not 2 * delta0).
        var posDupEvil = Assert.IsAssignableFrom<SimpleObjectAsset>(archive.GetAssetHost(dupDrivenEvil.assetID).EvilHopAsset).Position;
        AssertVectorEqual(new Vector3(14f, 7f, 2f) + delta0, posDupEvil);

        // Duplicate-link Legacy entity moved by delta1 ONCE (not 2 * delta1).
        Assert.True(archive.GetHost(dupDrivenLegacy.assetID).TryGetLegacyAsset(out IndustrialPark.Assets.EntityAsset legacyDup));
        AssertVectorEqual(new Vector3(54f, 17f, 3f) + delta1, new Vector3(legacyDup.PositionX, legacyDup.PositionY, legacyDup.PositionZ));

        // Multi-driver entity accumulated delta0 + delta1.
        var posMulti = Assert.IsAssignableFrom<SimpleObjectAsset>(archive.GetAssetHost(multiDriverEntity.assetID).EvilHopAsset).Position;
        AssertVectorEqual(new Vector3(25f, 15f, 4f) + delta0 + delta1, posMulti);

        // Unrelated legacy host was never promoted.
        Assert.False(archive.GetHost(unrelatedLegacy.assetID).IsEvilHopBacked);
    }

    [Fact]
    public void RandomizeSoundInfoHeaders_PreservesDeterministicOutputAcrossModes()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_sounds.hip");
        var assets = BuildSyntheticSoundAssets(effectCount: 16, streamCount: 16, includeThera: true, out var theraId, out var theraPayload);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, assets);

        byte[] RunSounds(int seed, bool mixTypes, bool scoobyBoot, string outName)
        {
            var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, seed);
            Assert.True(archive.RandomizeSounds(mixTypes: mixTypes, scoobyBoot: scoobyBoot));
            var outPath = Path.Combine(tempRoot, outName);
            archive.Save(outPath);

            if (scoobyBoot)
            {
                var theraHost = archive.GetAssetHost(theraId);
                Assert.True(theraHost.TryGetEvilHopAsset<PayloadAsset>(out var payloadAsset));
                using var ms = new MemoryStream();
                payloadAsset.SaveTo(ms);
                Assert.Equal(theraPayload, ms.ToArray());
            }

            return ReadDeterministicArchiveSnapshot(outPath, GameVersion.BFBB);
        }

        // Standard mode (mixTypes: false)
        var stdA1 = RunSounds(2025, mixTypes: false, scoobyBoot: false, "snd_std_a1.hip");
        var stdA2 = RunSounds(2025, mixTypes: false, scoobyBoot: false, "snd_std_a2.hip");
        var stdB = RunSounds(2026, mixTypes: false, scoobyBoot: false, "snd_std_b.hip");
        Assert.Equal(stdA1, stdA2);
        Assert.NotEqual(stdA1, stdB);

        // Mixed mode (mixTypes: true)
        var mixA1 = RunSounds(2025, mixTypes: true, scoobyBoot: false, "snd_mix_a1.hip");
        var mixA2 = RunSounds(2025, mixTypes: true, scoobyBoot: false, "snd_mix_a2.hip");
        Assert.Equal(mixA1, mixA2);
        Assert.NotEqual(stdA1, mixA1);

        // Scooby boot mode (scoobyBoot: true)
        var bootA1 = RunSounds(2025, mixTypes: false, scoobyBoot: true, "snd_boot_a1.hip");
        var bootA2 = RunSounds(2025, mixTypes: false, scoobyBoot: true, "snd_boot_a2.hip");
        Assert.Equal(bootA1, bootA2);
    }

    [Fact]
    public void Randomizer_Perform_SeededParity_WithCamerasFloatingBlocksAndSounds()
    {
        var backupDir = Path.Combine(tempRoot, "dir_backup");

        // TSSM fb01 with cameras, floating blocks + driven entities, and sounds.
        var fbAssets = new List<Asset>
        {
            CreateCamera("STARTCAM", new SharpVector3(0f, 0f, 0f), 0),
            CreateCamera("CAM_A", new SharpVector3(10f, 20f, 30f), 1),
            CreateCamera("CAM_B", new SharpVector3(40f, 50f, 60f), 2),
            CreateCamera("CAM_C", new SharpVector3(70f, 80f, 90f), 3),
            new AssetPLAT("FB_PLAT_1", new SharpVector3(10f, 0f, 0f), AssetTemplate.Platform) { Model = "block_model" },
            new AssetPLAT("FB_PLAT_2", new SharpVector3(60f, 0f, 0f), AssetTemplate.Platform) { Model = "block_model" }
        };
        var driven = new AssetSIMP("FB_DRIVEN", new SharpVector3(15f, 3f, 0f), AssetTemplate.Simple_Object)
        {
            Links = [CreateDrivenByLink(fbAssets[4].assetID)]
        };
        fbAssets.Add(driven);
        fbAssets.AddRange(BuildSyntheticSoundAssets(effectCount: 6, streamCount: 6, includeThera: false, out _, out _));

        WriteSyntheticHip(Path.Combine(backupDir, "fb", "fb01.hip"), GameVersion.TSSM, Platform.GameCube, fbAssets);

        byte[] RunPerform(string seed, string destName)
        {
            var destDir = Path.Combine(tempRoot, destName);
            Directory.CreateDirectory(destDir);

            var randomizer = new RandomizerEngine(2); // TSSM
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Cameras = true;
            randomizer.settings.FloatingBlockChallenge = true;
            randomizer.settings.Sounds = true;
            randomizer.SetSeed(seed);

            var host = new HeadlessRandomizerHost(
                editorFilesFolder: tempRoot,
                defaultUnknownGame: GameVersion.TSSM);
            var message = randomizer.Perform(backupDir, destDir, NullProgressBar.Instance, host);
            Assert.Contains("Randomization complete!", message);

            return ReadDeterministicArchiveSnapshot(Path.Combine(destDir, "fb", "fb01.hip"), GameVersion.TSSM);
        }

        var runA1 = RunPerform("55555", "dir_dest_a1");
        var runA2 = RunPerform("55555", "dir_dest_a2");
        var runB = RunPerform("66666", "dir_dest_b");

        Assert.Equal(runA1, runA2);
        Assert.NotEqual(runA1, runB);
    }

    [Fact]
    public void HeadlessMicrobenchmark_250And500Hosts_MeasuresRuntimeAndAllocations()
    {
        const int warmupTrials = 1;
        const int measuredTrials = 5;

        var cam250Path = Path.Combine(tempRoot, "bench_cam_250.hip");
        var cam500Path = Path.Combine(tempRoot, "bench_cam_500.hip");
        WriteSyntheticHip(cam250Path, GameVersion.BFBB, Platform.GameCube, BuildCameraBenchmarkAssets(250));
        WriteSyntheticHip(cam500Path, GameVersion.BFBB, Platform.GameCube, BuildCameraBenchmarkAssets(500));

        var fb250Path = Path.Combine(tempRoot, "fb01.hip");
        var fb500Dir = Path.Combine(tempRoot, "fb500");
        var fb500Path = Path.Combine(fb500Dir, "fb01.hip");
        WriteSyntheticHip(fb250Path, GameVersion.TSSM, Platform.GameCube, BuildFloatingBlockBenchmarkAssets(250));
        WriteSyntheticHip(fb500Path, GameVersion.TSSM, Platform.GameCube, BuildFloatingBlockBenchmarkAssets(500));

        var snd250Path = Path.Combine(tempRoot, "bench_snd_250.hip");
        var snd500Path = Path.Combine(tempRoot, "bench_snd_500.hip");
        WriteSyntheticHip(snd250Path, GameVersion.BFBB, Platform.GameCube, BuildSyntheticSoundAssets(125, 125, false, out _, out _));
        WriteSyntheticHip(snd500Path, GameVersion.BFBB, Platform.GameCube, BuildSyntheticSoundAssets(250, 250, false, out _, out _));

        var camSettings = new RandomizerSettings();
        camSettings.SetAllFalse();
        camSettings.Cameras = true;

        var fbSettings = new RandomizerSettings();
        fbSettings.SetAllFalse();
        fbSettings.FloatingBlockChallenge = true;

        var cam250 = RunBenchmark(
            () => OpenRandomizable(cam250Path, GameVersion.BFBB, Platform.GameCube, 12345),
            a => Assert.True(a.Randomize(camSettings)),
            warmupTrials,
            measuredTrials);
        var cam500 = RunBenchmark(
            () => OpenRandomizable(cam500Path, GameVersion.BFBB, Platform.GameCube, 12345),
            a => Assert.True(a.Randomize(camSettings)),
            warmupTrials,
            measuredTrials);

        var fb250 = RunBenchmark(
            () => OpenRandomizable(fb250Path, GameVersion.TSSM, Platform.GameCube, 12345),
            a => Assert.True(a.Randomize(fbSettings)),
            warmupTrials,
            measuredTrials);
        var fb500 = RunBenchmark(
            () => OpenRandomizable(fb500Path, GameVersion.TSSM, Platform.GameCube, 12345),
            a => Assert.True(a.Randomize(fbSettings)),
            warmupTrials,
            measuredTrials);

        var snd250 = RunBenchmark(
            () => OpenRandomizable(snd250Path, GameVersion.BFBB, Platform.GameCube, 12345),
            a => Assert.True(a.RandomizeSounds(mixTypes: true)),
            warmupTrials,
            measuredTrials);
        var snd500 = RunBenchmark(
            () => OpenRandomizable(snd500Path, GameVersion.BFBB, Platform.GameCube, 12345),
            a => Assert.True(a.RandomizeSounds(mixTypes: true)),
            warmupTrials,
            measuredTrials);

        output.WriteLine($"ShuffleCameras        250 hosts: median={cam250.MedianMs:F3} ms, mean={cam250.MeanMs:F3} ms, alloc={cam250.MedianBytes:N0} B");
        output.WriteLine($"ShuffleCameras        500 hosts: median={cam500.MedianMs:F3} ms, mean={cam500.MeanMs:F3} ms, alloc={cam500.MedianBytes:N0} B (time ratio={cam500.MedianMs / Math.Max(cam250.MedianMs, 0.0001):F2}x, alloc ratio={cam500.MedianBytes / Math.Max((double)cam250.MedianBytes, 1.0):F2}x)");
        output.WriteLine($"ShuffleFloatingBlocks 250 hosts: median={fb250.MedianMs:F3} ms, mean={fb250.MeanMs:F3} ms, alloc={fb250.MedianBytes:N0} B");
        output.WriteLine($"ShuffleFloatingBlocks 500 hosts: median={fb500.MedianMs:F3} ms, mean={fb500.MeanMs:F3} ms, alloc={fb500.MedianBytes:N0} B (time ratio={fb500.MedianMs / Math.Max(fb250.MedianMs, 0.0001):F2}x, alloc ratio={fb500.MedianBytes / Math.Max((double)fb250.MedianBytes, 1.0):F2}x)");
        output.WriteLine($"RandomizeSounds       250 hosts: median={snd250.MedianMs:F3} ms, mean={snd250.MeanMs:F3} ms, alloc={snd250.MedianBytes:N0} B");
        output.WriteLine($"RandomizeSounds       500 hosts: median={snd500.MedianMs:F3} ms, mean={snd500.MeanMs:F3} ms, alloc={snd500.MedianBytes:N0} B (time ratio={snd500.MedianMs / Math.Max(snd250.MedianMs, 0.0001):F2}x, alloc ratio={snd500.MedianBytes / Math.Max((double)snd250.MedianBytes, 1.0):F2}x)");
    }

    private static (double MedianMs, double MeanMs, long MedianBytes) RunBenchmark(
        Func<RandomizableArchive> setup,
        Action<RandomizableArchive> action,
        int warmupTrials,
        int measuredTrials)
    {
        for (int i = 0; i < warmupTrials; i++)
        {
            var warm = setup();
            action(warm);
        }

        var timesMs = new double[measuredTrials];
        var allocBytes = new long[measuredTrials];

        for (int i = 0; i < measuredTrials; i++)
        {
            var archive = setup();
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            action(archive);
            sw.Stop();
            long afterBytes = GC.GetAllocatedBytesForCurrentThread();

            timesMs[i] = sw.Elapsed.TotalMilliseconds;
            allocBytes[i] = afterBytes - beforeBytes;
        }

        Array.Sort(timesMs);
        Array.Sort(allocBytes);

        return (
            MedianMs: timesMs[measuredTrials / 2],
            MeanMs: timesMs.Average(),
            MedianBytes: allocBytes[measuredTrials / 2]);
    }

    private static List<Asset> BuildCameraBenchmarkAssets(int totalHosts)
    {
        var assets = new List<Asset>(totalHosts);
        int cameraCount = totalHosts / 4;

        var startCam = CreateCamera("STARTCAM", new SharpVector3(0f, 0f, 0f), 0);
        assets.Add(startCam);

        var busCam = CreateCamera("BUS_CAM", new SharpVector3(1f, 2f, 3f), 1);
        var taxiCam = CreateCamera("TAXI_CAM", new SharpVector3(4f, 5f, 6f), 2);
        assets.Add(busCam);
        assets.Add(taxiCam);

        for (int i = 3; i < cameraCount; i++)
            assets.Add(CreateCamera($"CAM_{i:D4}", new SharpVector3(i, i * 2f, i * 3f), i));

        assets.Add(new DynaGObjectBusStop("BUS_STOP_BENCH", 0u, busCam.assetID, 0u));
        assets.Add(CreateDynaTaxi("TAXI_BENCH", taxiCam.assetID));

        int fillerIndex = 0;
        while (assets.Count < totalHosts)
        {
            assets.Add(new AssetSIMP($"SIMP_FILL_{fillerIndex:D4}", new SharpVector3(fillerIndex, 0f, 0f), AssetTemplate.Simple_Object));
            fillerIndex++;
        }

        return assets;
    }

    private static List<Asset> BuildFloatingBlockBenchmarkAssets(int totalHosts)
    {
        var assets = new List<Asset>(totalHosts);
        int platformCount = totalHosts / 4;
        var platforms = new List<AssetPLAT>(platformCount);

        for (int i = 0; i < platformCount; i++)
        {
            var plat = new AssetPLAT($"PLAT_{i:D4}", new SharpVector3(i * 10f, i, 0f), AssetTemplate.Platform)
            {
                Model = "block_model"
            };
            platforms.Add(plat);
            assets.Add(plat);
        }

        int drivenCount = totalHosts / 4;
        for (int i = 0; i < drivenCount; i++)
        {
            var targetPlat = platforms[i % platforms.Count];
            var simp = new AssetSIMP($"DRIVEN_{i:D4}", new SharpVector3(i * 10f + 1f, i + 2f, 0f), AssetTemplate.Simple_Object)
            {
                Links = [CreateDrivenByLink(targetPlat.assetID)]
            };
            assets.Add(simp);
        }

        int fillerIndex = 0;
        while (assets.Count < totalHosts)
        {
            assets.Add(new AssetSIMP($"FILLER_{fillerIndex:D4}", new SharpVector3(fillerIndex, 0f, 0f), AssetTemplate.Simple_Object));
            fillerIndex++;
        }

        return assets;
    }

    private static List<Asset> BuildSyntheticSoundAssets(
        int effectCount,
        int streamCount,
        bool includeThera,
        out uint theraId,
        out byte[] theraPayload)
    {
        var assets = new List<Asset>(effectCount + streamCount + 1);
        var effectEntries = new List<EntrySoundInfo_GCN_V1>(effectCount);
        var streamEntries = new List<EntrySoundInfo_GCN_V1>(streamCount);

        theraId = 0;
        theraPayload = [];

        for (int i = 0; i < effectCount; i++)
        {
            byte[] data = [(byte)(i & 0xFF), (byte)((i >> 8) & 0xFF), 0xA1, 0xB2];
            var snd = new AssetWithData($"SFX_{i:D4}", AssetType.Sound, data);
            assets.Add(snd);
            effectEntries.Add(new EntrySoundInfo_GCN_V1
            {
                Sound = snd.assetID,
                SoundHeader = CreateGcnHeader((uint)(22050 + i * 10))
            });
        }

        for (int i = 0; i < streamCount; i++)
        {
            bool isThera = includeThera && i == 0;
            string name = isThera ? "music_thera_bench" : $"STRM_{i:D4}";
            byte[] data = [(byte)(i & 0xFF), (byte)((i >> 8) & 0xFF), 0xC3, 0xD4];
            var snds = new AssetWithData(name, AssetType.StreamingSound, data);
            assets.Add(snds);
            streamEntries.Add(new EntrySoundInfo_GCN_V1
            {
                Sound = snds.assetID,
                SoundHeader = CreateGcnHeader((uint)(32000 + i * 10))
            });

            if (isThera)
            {
                theraId = snds.assetID;
                theraPayload = data;
            }
        }

        var sndi = new AssetSNDI_GCN_V1("SOUND_INFO")
        {
            Entries_SND = effectEntries.ToArray(),
            Entries_SNDS = streamEntries.ToArray()
        };
        assets.Add(sndi);

        return assets;
    }

    private static AssetCAM CreateCamera(string name, SharpVector3 position, int seedOffset)
    {
        return new AssetCAM(name, position, AssetTemplate.Camera)
        {
            NormalizedForwardX = 0f,
            NormalizedForwardY = 0f,
            NormalizedForwardZ = 1f,
            NormalizedUpX = 0f,
            NormalizedUpY = 1f,
            NormalizedUpZ = 0f,
            NormalizedLeftX = 1f,
            NormalizedLeftY = 0f,
            NormalizedLeftZ = 0f,
            ViewOffsetX = seedOffset * 0.1f,
            ViewOffsetY = seedOffset * 0.2f,
            ViewOffsetZ = seedOffset * 0.3f
        };
    }

    private static DynaGObjectTaxi CreateDynaTaxi(string name, uint cameraAssetId)
    {
        uint assetId = BKDRHash.Calculate(name);
        using var ms = new MemoryStream();
        using (var writer = new EndianWriter(ms, EvilHop.Primitives.Endianness.Big))
        {
            // BaseAsset header: assetID (4), baseType (1), linkCount (1), baseFlags (2)
            writer.Write(assetId);
            writer.Write((byte)BaseAssetType.Unknown_Other);
            writer.Write((byte)0);
            writer.Write((ushort)0);
            // AssetDYNA header: dynaType (4), version (2), handle (2)
            writer.Write((uint)DynamicKind.Taxi);
            writer.Write((short)1);
            writer.Write((short)0);
            // DynaGObjectTaxi payload
            writer.Write(0u);            // Marker
            writer.Write(cameraAssetId); // Camera
            writer.Write(0u);            // Portal
            writer.Write(0u);            // TalkBox
            writer.Write(0u);            // Text
            writer.Write(0u);            // SimpleObject
            writer.Write(0f);            // InvisibleTimer
            writer.Write(0f);            // TeleportTimer
        }

        var record = new AssetRecord
        {
            AssetID = assetId,
            AssetKind = AssetKind.FromDynamic(DynamicKind.Taxi),
            AssetName = name,
            AssetFileName = string.Empty,
            Data = ms.ToArray(),
            Checksum = 0,
            Flags = AssetFlags.None,
            Alignment = -1,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };

        using var readStream = new MemoryStream(record.Data);
        using var reader = new EndianReader(readStream, EvilHop.Primitives.Endianness.Big);
        return new DynaGObjectTaxi(record, reader);
    }

    private static LegacyLink CreateDrivenByLink(uint targetPlatformId)
    {
        return new LegacyLink(GameVersion.TSSM)
        {
            EventReceiveTSSM = TSSMEvent.SceneBegin,
            EventSendTSSM = TSSMEvent.Drivenby,
            TargetAsset = targetPlatformId
        };
    }

    private static byte[] CreateGcnHeader(uint sampleRate)
    {
        var header = new byte[0x60];
        header[8] = (byte)(sampleRate >> 24);
        header[9] = (byte)(sampleRate >> 16);
        header[10] = (byte)(sampleRate >> 8);
        header[11] = (byte)(sampleRate & 0xFF);
        return header;
    }

    private static void AssertVectorEqual(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(expected.X, actual.X, 3);
        Assert.Equal(expected.Y, actual.Y, 3);
        Assert.Equal(expected.Z, actual.Z, 3);
    }

    private RandomizableArchive OpenRandomizable(string path, GameVersion game, Platform platform, int seed)
    {
        return RandomizableArchive.Open(
            path,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = game,
                KnownPlatform = platform
            },
            new Random(seed),
            tempRoot);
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
            hipb: new ArchiveHipbMetadata
            {
                ScoobyPlatform = platform,
                IncrediblesGame = game
            });

        new EvilHopContainerAdapter().Save(container, path, includeHipb: true);
    }

    private static byte[] ReadDeterministicArchiveSnapshot(string path, GameVersion game)
    {
        var adapter = new EvilHopContainerAdapter();
        var container = adapter.Load(path, knownGame: game);
        Assert.NotEmpty(container.Assets);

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
}
