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
using EvilAsset = EvilHop.Assets.Asset;
using Asset = IndustrialPark.Assets.Asset;
using LegacyLink = IndustrialPark.Assets.Link;
using RandomizerEngine = IndustrialPark.Randomizer.Randomizer;
using SharpVector3 = SharpDX.Vector3;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class RandomizerCameraAndFloatingBlockShuffleTests : IDisposable
{
    private readonly ITestOutputHelper output;
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_opt_{Guid.NewGuid():N}");

    public RandomizerCameraAndFloatingBlockShuffleTests(ITestOutputHelper output)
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

        var busStop = CreateRawAssetFromEvilHop(
            new BusStopDynamicAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("BUS_STOP_01")),
                Name = "BUS_STOP_01",
                CameraId = new EvilHop.Common.AssetId(busCam.assetID),
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dynamic);
        var taxi = CreateDynaTaxi("TAXI_01", taxiCam.assetID);
        var filler = Enumerable.Range(0, 10)
            .Select(i => CreateSimpleObject($"FILLER_SIMP_{i:D2}", new SharpVector3(i, i * 2f, i * 3f), GameVersion.BFBB))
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

        var plat0 = CreatePlatform("BLOCK_0", new SharpVector3(10f, 0f, 0f), GameVersion.TSSM, "block_model");
        var plat1 = CreatePlatform("BLOCK_1", new SharpVector3(50f, 10f, 0f), GameVersion.TSSM, "block_model");
        var plat2 = CreatePlatform("BLOCK_2", new SharpVector3(90f, 20f, 0f), GameVersion.TSSM, "block_model");
        var plat3 = CreatePlatform("BLOCK_3", new SharpVector3(130f, 30f, 0f), GameVersion.TSSM, "block_model");
        var dizzyPlat = CreatePlatform("DIZZY_BLOCK", new SharpVector3(500f, 0f, 0f), GameVersion.TSSM, "block_model");
        var fbPlat = CreatePlatform("FB_EXCLUDED", new SharpVector3(600f, 0f, 0f), GameVersion.TSSM, modelId: fbModelHash);

        // Single Drivenby link (EvilHop-backed).
        var singleDriven = CreateSimpleObject("SINGLE_DRIVEN", new SharpVector3(12f, 5f, 1f), GameVersion.TSSM, drivenByIds: [plat0.assetID]);

        // Duplicate Drivenby links to the SAME platform (EvilHop-backed): delta must apply only ONCE.
        var dupDrivenEvil = CreateSimpleObject("DUP_DRIVEN_EVIL", new SharpVector3(14f, 7f, 2f), GameVersion.TSSM, drivenByIds: [plat0.assetID, plat0.assetID]);

        // TSSM TRCK asset (unsupported by EvilHop): loads as AssetGeneric and is preserved byte-for-byte untouched.
        var dupDrivenLegacy = (AssetGeneric)CreateSimpleObject(
            "DUP_DRIVEN_LEGACY",
            new SharpVector3(54f, 17f, 3f),
            GameVersion.TSSM,
            assetType: EvilHopExtensions.AssetTypeTrack,
            drivenByIds: [plat1.assetID, plat1.assetID]);
        byte[] dupDrivenLegacyOriginalBytes = dupDrivenLegacy.Data.ToArray();

        // Entity driven by TWO DIFFERENT platforms (EvilHop-backed): must accumulate delta0 + delta1.
        var multiDriverEntity = CreateSimpleObject("MULTI_DRIVER_ENTITY", new SharpVector3(25f, 15f, 4f), GameVersion.TSSM, drivenByIds: [plat0.assetID, plat1.assetID]);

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

        // TSSM TRCK loads as AssetGeneric and is preserved byte-for-byte untouched.
        Assert.True(archive.GetHost(dupDrivenLegacy.assetID).TryGetLegacyAsset(out AssetGeneric legacyDup));
        Assert.Equal(dupDrivenLegacyOriginalBytes, legacyDup.Data);

        // Multi-driver entity accumulated delta0 + delta1.
        var posMulti = Assert.IsAssignableFrom<SimpleObjectAsset>(archive.GetAssetHost(multiDriverEntity.assetID).EvilHopAsset).Position;
        AssertVectorEqual(new Vector3(25f, 15f, 4f) + delta0 + delta1, posMulti);

        // Unrelated legacy host was never promoted.
        Assert.False(archive.GetHost(unrelatedLegacy.assetID).IsEvilHopBacked);
    }

    [Theory]
    [InlineData("fb01")]
    [InlineData("fb02")]
    [InlineData("fb03")]
    public void ShuffleFloatingBlocks_CompactsAndBatchesCommitsOnce_AndPreservesExclusionAndParityAcrossLevels(string levelName)
    {
        var sourcePath = Path.Combine(tempRoot, $"{levelName}.hip");
        uint fbModelHash = BKDRHash.Calculate("fb_platform");

        var plat0 = CreatePlatform("BLOCK_0", new SharpVector3(10f, 0f, 0f), GameVersion.TSSM, "block_model");
        var plat1 = CreatePlatform("BLOCK_1", new SharpVector3(50f, 10f, 0f), GameVersion.TSSM, "block_model");
        var plat2 = CreatePlatform("BLOCK_2", new SharpVector3(90f, 20f, 0f), GameVersion.TSSM, "block_model");
        var plat3 = CreatePlatform("BLOCK_3", new SharpVector3(130f, 30f, 0f), GameVersion.TSSM, "block_model");
        var springPlat = CreatePlatform("SPRING_SPRING_06", new SharpVector3(170f, 40f, 0f), GameVersion.TSSM, "block_model");
        var springMechPlat = CreatePlatform("SPRING_DRIVE_MECH_06", new SharpVector3(210f, 50f, 0f), GameVersion.TSSM, "block_model");

        var dizzyPlat = CreatePlatform("DiZzY_BLOCK", new SharpVector3(500f, 0f, 0f), GameVersion.TSSM, "block_model");
        var fbPlat = CreatePlatform("FB_EXCLUDED", new SharpVector3(600f, 0f, 0f), GameVersion.TSSM, modelId: fbModelHash);
        var drivenPlat = CreatePlatform("DRIVEN_PLAT", new SharpVector3(700f, 0f, 0f), GameVersion.TSSM, "block_model", drivenById: plat0.assetID);

        var singleDriven = CreateSimpleObject("SINGLE_DRIVEN", new SharpVector3(12f, 5f, 1f), GameVersion.TSSM, drivenByIds: [plat0.assetID]);
        var dupDrivenEvil = CreateSimpleObject("DUP_DRIVEN_EVIL", new SharpVector3(14f, 7f, 2f), GameVersion.TSSM, drivenByIds: [plat0.assetID, plat0.assetID]);
        var dupDrivenLegacy = (AssetGeneric)CreateSimpleObject(
            "DUP_DRIVEN_LEGACY",
            new SharpVector3(54f, 17f, 3f),
            GameVersion.TSSM,
            assetType: EvilHopExtensions.AssetTypeTrack,
            drivenByIds: [plat1.assetID, plat1.assetID]);
        byte[] dupDrivenLegacyOriginalBytes = dupDrivenLegacy.Data.ToArray();
        var multiDriverEntity = CreateSimpleObject("MULTI_DRIVER_ENTITY", new SharpVector3(25f, 15f, 4f), GameVersion.TSSM, drivenByIds: [plat0.assetID, plat1.assetID]);

        WriteSyntheticHip(
            sourcePath,
            GameVersion.TSSM,
            Platform.GameCube,
            [
                plat0,
                dizzyPlat,
                plat1,
                fbPlat,
                springPlat,
                drivenPlat,
                plat2,
                springMechPlat,
                plat3,
                singleDriven,
                dupDrivenEvil,
                dupDrivenLegacy,
                multiDriverEntity
            ]);

        const int seed = 4242;
        var archive = OpenRandomizable(sourcePath, GameVersion.TSSM, Platform.GameCube, seed);
        Assert.True(archive.GetHost(dupDrivenEvil.assetID).IsEvilHopBacked);
        Assert.False(archive.GetHost(dupDrivenLegacy.assetID).IsEvilHopBacked);

        var innerContext = new RandomizableArchiveContextAdapter(archive);
        var countingContext = new CountingRandomizerArchiveContext(innerContext);
        var pass = new EntityTransformPass(countingContext);

        // Compute expected positions using the exact pre-compaction platform order and PRNG sequence.
        bool isFb03 = levelName == "fb03";
        var expectedMovablePlatforms = new List<(uint Id, Vector3 InitialPos)>();
        foreach (var host in innerContext.GetHostsByType(AssetType.Platform))
        {
            bool exclude =
                host.AssetName.Contains("dizzy", StringComparison.OrdinalIgnoreCase) ||
                (isFb03 && (host.AssetName.Equals("SPRING_SPRING_06") || host.AssetName.Equals("SPRING_DRIVE_MECH_06")));

            if (!exclude && host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PlatformAsset evilPlat))
            {
                exclude = evilPlat.Physical.ModelId.Value == fbModelHash ||
                          evilPlat.Links.Any(l => l.DestinationEvent == (short)TSSMEvent.Drivenby);
            }

            if (!exclude)
            {
                var platAsset = Assert.IsAssignableFrom<PlatformAsset>(host.EvilHopAsset);
                expectedMovablePlatforms.Add((host.AssetID, platAsset.Position));
            }
        }

        Assert.Equal(isFb03 ? 4 : 6, expectedMovablePlatforms.Count);

        var expectedRng = new Random(seed);
        var expectedPool = new List<Vector3>(expectedMovablePlatforms.Select(p => p.InitialPos));
        var expectedPositions = new Dictionary<uint, Vector3>();
        foreach (var (id, _) in expectedMovablePlatforms)
        {
            int idx = expectedRng.Next(0, expectedPool.Count);
            expectedPositions[id] = expectedPool[idx];
            expectedPool.RemoveAt(idx);
        }

        Assert.True(pass.ShuffleFloatingBlocks());

        // Single batched CommitAssetHosts call and zero single-host commits.
        Assert.Equal(1, countingContext.CommitAssetHostsCalls);
        Assert.Equal(0, countingContext.CommitAssetHostCalls);

        // Exact position parity for all movable platforms.
        foreach (var (id, _) in expectedMovablePlatforms)
        {
            var actualPos = Assert.IsAssignableFrom<PlatformAsset>(archive.GetAssetHost(id).EvilHopAsset).Position;
            AssertVectorEqual(expectedPositions[id], actualPos);
            Assert.Contains(id, countingContext.CommittedAssetIds);
        }

        // Excluded platforms remain untouched (except drivenPlat, which is driven by plat0).
        AssertVectorEqual(
            new Vector3(500f, 0f, 0f),
            Assert.IsAssignableFrom<PlatformAsset>(archive.GetAssetHost(dizzyPlat.assetID).EvilHopAsset).Position);
        AssertVectorEqual(
            new Vector3(600f, 0f, 0f),
            Assert.IsAssignableFrom<PlatformAsset>(archive.GetAssetHost(fbPlat.assetID).EvilHopAsset).Position);
        Assert.DoesNotContain(dizzyPlat.assetID, countingContext.CommittedAssetIds);
        Assert.DoesNotContain(fbPlat.assetID, countingContext.CommittedAssetIds);

        if (isFb03)
        {
            AssertVectorEqual(
                new Vector3(170f, 40f, 0f),
                Assert.IsAssignableFrom<PlatformAsset>(archive.GetAssetHost(springPlat.assetID).EvilHopAsset).Position);
            AssertVectorEqual(
                new Vector3(210f, 50f, 0f),
                Assert.IsAssignableFrom<PlatformAsset>(archive.GetAssetHost(springMechPlat.assetID).EvilHopAsset).Position);
            Assert.DoesNotContain(springPlat.assetID, countingContext.CommittedAssetIds);
            Assert.DoesNotContain(springMechPlat.assetID, countingContext.CommittedAssetIds);
        }

        var delta0 = expectedPositions[plat0.assetID] - new Vector3(10f, 0f, 0f);
        var delta1 = expectedPositions[plat1.assetID] - new Vector3(50f, 10f, 0f);

        // Driven platform was excluded from shuffle pool and moved by delta0 as a driven entity.
        AssertVectorEqual(
            new Vector3(700f, 0f, 0f) + delta0,
            Assert.IsAssignableFrom<PlatformAsset>(archive.GetAssetHost(drivenPlat.assetID).EvilHopAsset).Position);
        Assert.Contains(drivenPlat.assetID, countingContext.CommittedAssetIds);

        // EvilHop driven entities updated accurately and committed in the single batch; TSSM TRCK remains untouched AssetGeneric.
        AssertVectorEqual(
            new Vector3(12f, 5f, 1f) + delta0,
            Assert.IsAssignableFrom<SimpleObjectAsset>(archive.GetAssetHost(singleDriven.assetID).EvilHopAsset).Position);
        AssertVectorEqual(
            new Vector3(14f, 7f, 2f) + delta0,
            Assert.IsAssignableFrom<SimpleObjectAsset>(archive.GetAssetHost(dupDrivenEvil.assetID).EvilHopAsset).Position);
        Assert.True(archive.GetHost(dupDrivenLegacy.assetID).TryGetLegacyAsset(out AssetGeneric legacyDup));
        Assert.Equal(dupDrivenLegacyOriginalBytes, legacyDup.Data);
        AssertVectorEqual(
            new Vector3(25f, 15f, 4f) + delta0 + delta1,
            Assert.IsAssignableFrom<SimpleObjectAsset>(archive.GetAssetHost(multiDriverEntity.assetID).EvilHopAsset).Position);

        Assert.Contains(singleDriven.assetID, countingContext.CommittedAssetIds);
        Assert.Contains(dupDrivenEvil.assetID, countingContext.CommittedAssetIds);
        Assert.DoesNotContain(dupDrivenLegacy.assetID, countingContext.CommittedAssetIds);
        Assert.Contains(multiDriverEntity.assetID, countingContext.CommittedAssetIds);
    }

    [Fact]
    public void ShuffleFloatingBlocks_HandlesAllExcludedAndNonFloatingBlockLevels()
    {
        uint fbModelHash = BKDRHash.Calculate("fb_platform");

        // All platforms excluded on fb03: returns true and still issues exactly one batched commit with 0 hosts.
        var allExcludedPath = Path.Combine(tempRoot, "fb03.hip");
        var dizzyOnly = CreatePlatform("DIZZY_ONLY", new SharpVector3(10f, 20f, 30f), GameVersion.TSSM, "block_model");
        var fbOnly = CreatePlatform("FB_ONLY", new SharpVector3(40f, 50f, 60f), GameVersion.TSSM, modelId: fbModelHash);
        var springOnly = CreatePlatform("SPRING_SPRING_06", new SharpVector3(70f, 80f, 90f), GameVersion.TSSM, "block_model");
        var springMechOnly = CreatePlatform("SPRING_DRIVE_MECH_06", new SharpVector3(100f, 110f, 120f), GameVersion.TSSM, "block_model");
        WriteSyntheticHip(allExcludedPath, GameVersion.TSSM, Platform.GameCube, [dizzyOnly, fbOnly, springOnly, springMechOnly]);

        var excludedArchive = OpenRandomizable(allExcludedPath, GameVersion.TSSM, Platform.GameCube, 1234);
        var excludedContext = new CountingRandomizerArchiveContext(new RandomizableArchiveContextAdapter(excludedArchive));
        Assert.True(new EntityTransformPass(excludedContext).ShuffleFloatingBlocks());
        Assert.Equal(1, excludedContext.CommitAssetHostsCalls);
        Assert.Equal(0, excludedContext.CommitAssetHostCalls);
        Assert.Empty(excludedContext.CommittedAssetIds);
        AssertVectorEqual(
            new Vector3(10f, 20f, 30f),
            Assert.IsAssignableFrom<PlatformAsset>(excludedArchive.GetAssetHost(dizzyOnly.assetID).EvilHopAsset).Position);

        // Non-floating-block level (bb01): returns false and issues zero commits.
        var nonFbPath = Path.Combine(tempRoot, "bb01.hip");
        var normalPlat0 = CreatePlatform("NORMAL_0", new SharpVector3(1f, 2f, 3f), GameVersion.TSSM, "block_model");
        var normalPlat1 = CreatePlatform("NORMAL_1", new SharpVector3(4f, 5f, 6f), GameVersion.TSSM, "block_model");
        WriteSyntheticHip(nonFbPath, GameVersion.TSSM, Platform.GameCube, [normalPlat0, normalPlat1]);

        var nonFbArchive = OpenRandomizable(nonFbPath, GameVersion.TSSM, Platform.GameCube, 1234);
        var nonFbContext = new CountingRandomizerArchiveContext(new RandomizableArchiveContextAdapter(nonFbArchive));
        Assert.False(new EntityTransformPass(nonFbContext).ShuffleFloatingBlocks());
        Assert.Equal(0, nonFbContext.CommitAssetHostsCalls);
        Assert.Equal(0, nonFbContext.CommitAssetHostCalls);
        AssertVectorEqual(
            new Vector3(1f, 2f, 3f),
            Assert.IsAssignableFrom<PlatformAsset>(nonFbArchive.GetAssetHost(normalPlat0.assetID).EvilHopAsset).Position);
        AssertVectorEqual(
            new Vector3(4f, 5f, 6f),
            Assert.IsAssignableFrom<PlatformAsset>(nonFbArchive.GetAssetHost(normalPlat1.assetID).EvilHopAsset).Position);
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
                Assert.False(theraHost.IsEvilHopBacked);
                Assert.True(theraHost.TryGetPayloadBytes(out var actualTheraPayload));
                Assert.Equal(theraPayload, actualTheraPayload);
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
    public void RandomizeSoundInfoHeaders_PlayStation2Mixed_PreservesStreamHeadersAndLookupOrder()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_ps2_mixed_sounds.hip");
        var assets = BuildSyntheticPs2SoundAssets(effectCount: 8, streamCount: 8, out var originalStreamPayloads);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.PlayStation2, assets);

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.PlayStation2, 2025);
        var sndiHost = archive.Hosts.Single(h => h.AssetType == AssetType.SoundInfo);
        Assert.True(sndiHost.TryGetEvilHopAsset<SoundInfoAsset>(out var sndi));

        var originalEffectIds = sndi.Effects.Select(h => h.SoundAssetId.Value).ToArray();
        var originalStreams = sndi.Streams
            .Select(h =>
            {
                var vag = Assert.IsType<SoundInfoAsset.VagHeader>(h);
                return (
                    Header: vag,
                    SoundAssetId: vag.SoundAssetId.Value,
                    vag.Magic,
                    vag.Version,
                    vag.DataSize,
                    vag.SampleRate,
                    Unknown: vag.Unknown.ToArray(),
                    Name: vag.Name.ToArray());
            })
            .ToArray();

        Assert.True(archive.RandomizeSounds(mixTypes: true, scoobyBoot: false));

        // Effects retain their own target SoundAssetIds and draw at least one stream header.
        Assert.Equal(originalEffectIds, sndi.Effects.Select(h => h.SoundAssetId.Value).ToArray());
        Assert.Contains(sndi.Effects, h => Assert.IsType<SoundInfoAsset.VagHeader>(h).SampleRate >= 48000);

        // Streams remain completely unmutated and unaliased from Effects.
        Assert.Equal(originalStreams.Length, sndi.Streams.Count);
        for (int i = 0; i < originalStreams.Length; i++)
        {
            var actual = Assert.IsType<SoundInfoAsset.VagHeader>(sndi.Streams[i]);
            var expected = originalStreams[i];
            Assert.Equal(expected.SoundAssetId, actual.SoundAssetId.Value);
            Assert.Equal(expected.Magic, actual.Magic);
            Assert.Equal(expected.Version, actual.Version);
            Assert.Equal(expected.DataSize, actual.DataSize);
            Assert.Equal(expected.SampleRate, actual.SampleRate);
            Assert.Equal(expected.Unknown, actual.Unknown.ToArray());
            Assert.Equal(expected.Name, actual.Name.ToArray());

            foreach (var effect in sndi.Effects)
            {
                Assert.False(ReferenceEquals(effect, actual));
                if (effect is SoundInfoAsset.VagHeader effectVag)
                {
                    Assert.False(ReferenceEquals(effectVag.Unknown, actual.Unknown));
                    Assert.False(ReferenceEquals(effectVag.Name, actual.Name));
                }
            }
        }

        // Save and reload: verify sorted stream lookup table and preserved payloads.
        var outPath = Path.Combine(tempRoot, "bb01_ps2_mixed_sounds_out.hip");
        archive.Save(outPath);

        var reloaded = OpenRandomizable(outPath, GameVersion.BFBB, Platform.PlayStation2, 2025);
        var reloadedSndiHost = reloaded.Hosts.Single(h => h.AssetType == AssetType.SoundInfo);
        Assert.True(reloadedSndiHost.TryGetEvilHopAsset<SoundInfoAsset>(out var reloadedSndi));

        var expectedSortedStreams = originalStreams.OrderBy(s => s.SoundAssetId).ToArray();
        Assert.Equal(
            expectedSortedStreams.Select(s => s.SoundAssetId).ToArray(),
            reloadedSndi.Streams.Select(h => h.SoundAssetId.Value).ToArray());

        for (int i = 0; i < expectedSortedStreams.Length; i++)
        {
            var actual = Assert.IsType<SoundInfoAsset.VagHeader>(reloadedSndi.Streams[i]);
            var expected = expectedSortedStreams[i];
            Assert.Equal(expected.Magic, actual.Magic);
            Assert.Equal(expected.Version, actual.Version);
            Assert.Equal(expected.DataSize, actual.DataSize);
            Assert.Equal(expected.SampleRate, actual.SampleRate);
            Assert.Equal(expected.Unknown, actual.Unknown.ToArray());
            Assert.Equal(expected.Name, actual.Name.ToArray());

            var streamHost = reloaded.GetAssetHost(expected.SoundAssetId);
            Assert.False(streamHost.IsEvilHopBacked);
            Assert.True(streamHost.TryGetPayloadBytes(out var actualStreamPayload));
            Assert.Equal(originalStreamPayloads[expected.SoundAssetId], actualStreamPayload);
        }
    }

    [Fact]
    public void RandomizeSoundInfoHeaders_PlayStation2Mixed_HandlesEmptyEffectsOrStreams()
    {
        // Empty effects with non-empty streams
        {
            var path = Path.Combine(tempRoot, "ps2_empty_effects.hip");
            var assets = BuildSyntheticPs2SoundAssets(effectCount: 0, streamCount: 4, out _);
            WriteSyntheticHip(path, GameVersion.BFBB, Platform.PlayStation2, assets);

            var archive = OpenRandomizable(path, GameVersion.BFBB, Platform.PlayStation2, 42);
            var sndiHost = archive.Hosts.Single(h => h.AssetType == AssetType.SoundInfo);
            Assert.True(sndiHost.TryGetEvilHopAsset<SoundInfoAsset>(out var sndi));
            var expectedStreamIds = sndi.Streams.Select(h => h.SoundAssetId.Value).ToArray();

            Assert.True(archive.RandomizeSounds(mixTypes: true, scoobyBoot: false));
            Assert.Empty(sndi.Effects);
            Assert.Equal(expectedStreamIds, sndi.Streams.Select(h => h.SoundAssetId.Value).ToArray());
        }

        // Empty streams with non-empty effects
        {
            var path = Path.Combine(tempRoot, "ps2_empty_streams.hip");
            var assets = BuildSyntheticPs2SoundAssets(effectCount: 4, streamCount: 0, out _);
            WriteSyntheticHip(path, GameVersion.BFBB, Platform.PlayStation2, assets);

            var archive = OpenRandomizable(path, GameVersion.BFBB, Platform.PlayStation2, 42);
            var sndiHost = archive.Hosts.Single(h => h.AssetType == AssetType.SoundInfo);
            Assert.True(sndiHost.TryGetEvilHopAsset<SoundInfoAsset>(out var sndi));
            var expectedEffectIds = sndi.Effects.Select(h => h.SoundAssetId.Value).ToArray();

            Assert.True(archive.RandomizeSounds(mixTypes: true, scoobyBoot: false));
            Assert.Equal(expectedEffectIds, sndi.Effects.Select(h => h.SoundAssetId.Value).ToArray());
            Assert.Empty(sndi.Streams);
        }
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
            CreatePlatform("FB_PLAT_1", new SharpVector3(10f, 0f, 0f), GameVersion.TSSM, "block_model"),
            CreatePlatform("FB_PLAT_2", new SharpVector3(60f, 0f, 0f), GameVersion.TSSM, "block_model")
        };
        var driven = CreateSimpleObject("FB_DRIVEN", new SharpVector3(15f, 3f, 0f), GameVersion.TSSM, drivenByIds: [fbAssets[4].assetID]);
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
    [Trait("Category", "Benchmark")]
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

    [Theory]
    [InlineData(GameVersion.TSSM)]
    public void RandomizePickupPositions_BatchesVolumeGroupRemoval_PreservesDeterminismAndNonPickupItems(GameVersion game)
    {
        var sourcePath = Path.Combine(tempRoot, $"pickup_vol_{game}.hip");

        var pickup1 = CreatePickup("PKUP_01", game, new SharpVector3(10f, 20f, 30f));
        var pickup2 = CreatePickup("PKUP_02", game, new SharpVector3(40f, 50f, 60f));
        var pickup3 = CreatePickup("PKUP_03", game, new SharpVector3(70f, 80f, 90f));
        var pickup4 = CreatePickup("PKUP_04", game, new SharpVector3(100f, 110f, 120f));

        var simpA = CreateSimpleObject("SIMP_KEEP_A", new SharpVector3(1f, 0f, 0f), game);
        var simpB = CreateSimpleObject("SIMP_KEEP_B", new SharpVector3(2f, 0f, 0f), game);
        var simpC = CreateSimpleObject("SIMP_KEEP_C", new SharpVector3(3f, 0f, 0f), game);

        var mixedVolumeGroup = CreateGroupAsset(
            "TEST_VOLUME_MIXED",
            game,
            [
                simpA.assetID,
                pickup1.assetID,
                pickup2.assetID,
                pickup1.assetID, // duplicate pickup reference
                simpB.assetID,
                pickup3.assetID,
                pickup3.assetID, // duplicate pickup reference
                simpC.assetID,
                pickup4.assetID
            ]);

        var onlyPickupsVolumeGroup = CreateGroupAsset(
            "lower_volume_only_pickups",
            game,
            [
                pickup2.assetID,
                pickup4.assetID,
                pickup2.assetID // duplicate pickup reference
            ]);

        var untouchedVolumeGroup = CreateGroupAsset(
            "UNTOUCHED_VOLUME_GRUP",
            game,
            [simpA.assetID, simpC.assetID]);

        var nonVolumeGroup = CreateGroupAsset(
            "REGULAR_GRUP",
            game,
            [pickup1.assetID, simpA.assetID, pickup2.assetID, simpB.assetID]);

        WriteSyntheticHip(
            sourcePath,
            game,
            Platform.GameCube,
            [
                pickup1,
                pickup2,
                pickup3,
                pickup4,
                simpA,
                simpB,
                simpC,
                mixedVolumeGroup,
                onlyPickupsVolumeGroup,
                untouchedVolumeGroup,
                nonVolumeGroup
            ]);

        const int seed = 4242;
        var archive = OpenRandomizable(sourcePath, game, Platform.GameCube, seed);

        // Compute exact expected pickup positions in host iteration order using the same RNG seed.
        static Vector3 ReadPickupPosition(AssetHost host)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPickup))
                return evilPickup.Position;
            throw new InvalidOperationException($"Unsupported pickup host {host.AssetName}.");
        }

        var orderedPickups = archive.GetHostsByType(AssetType.Pickup);
        Assert.Equal(4, orderedPickups.Count);
        var initialPositions = orderedPickups
            .Select(ReadPickupPosition)
            .ToList();
        var expectedPositions = new Dictionary<uint, Vector3>(orderedPickups.Count);
        var expectedRng = new Random(seed);
        var remainingPositions = new List<Vector3>(initialPositions);
        foreach (var host in orderedPickups)
        {
            int idx = expectedRng.Next(0, remainingPositions.Count);
            expectedPositions[host.AssetID] = remainingPositions[idx];
            remainingPositions.RemoveAt(idx);
        }

        // Track AssetPropertyChanged commit notifications per group host.
        var commitCounts = new Dictionary<uint, int>
        {
            [mixedVolumeGroup.assetID] = 0,
            [onlyPickupsVolumeGroup.assetID] = 0,
            [untouchedVolumeGroup.assetID] = 0,
            [nonVolumeGroup.assetID] = 0
        };
        foreach (var groupId in commitCounts.Keys.ToList())
        {
            var groupHost = archive.GetAssetHost(groupId);
            groupHost.AssetPropertyChanged += _ => commitCounts[groupId]++;
        }

        Assert.True(archive.RandomizePickupPositions(skipSprings: false));

        // Verify exact seeded pickup positions.
        foreach (var (pickupId, expectedPos) in expectedPositions)
            AssertVectorEqual(expectedPos, ReadPickupPosition(archive.GetAssetHost(pickupId)));

        // Verify batched single-commit behavior and zero commits on untouched/non-volume groups.
        Assert.Equal(1, commitCounts[mixedVolumeGroup.assetID]);
        Assert.Equal(1, commitCounts[onlyPickupsVolumeGroup.assetID]);
        Assert.Equal(0, commitCounts[untouchedVolumeGroup.assetID]);
        Assert.Equal(0, commitCounts[nonVolumeGroup.assetID]);

        // Save and reload via EvilHop to verify serialized round-trip.
        var outPath1 = Path.Combine(tempRoot, $"pickup_vol_{game}_out1.hip");
        archive.Save(outPath1);

        using (var fs = File.OpenRead(outPath1))
        {
            var evilArchive = EvilArchive.Load(fs, Serializer.Create(game, Platform.GameCube));
            var groups = evilArchive.ReadAssets().Layers.SelectMany(l => l.Assets).OfType<GroupAsset>()
                .ToDictionary(g => g.Id.Value);

            Assert.Equal(
                [new AssetId(simpA.assetID), new AssetId(simpB.assetID), new AssetId(simpC.assetID)],
                groups[mixedVolumeGroup.assetID].Items);
            Assert.Empty(groups[onlyPickupsVolumeGroup.assetID].Items);
            Assert.Equal(
                [new AssetId(simpA.assetID), new AssetId(simpC.assetID)],
                groups[untouchedVolumeGroup.assetID].Items);
            Assert.Equal(
                [new AssetId(pickup1.assetID), new AssetId(simpA.assetID), new AssetId(pickup2.assetID), new AssetId(simpB.assetID)],
                groups[nonVolumeGroup.assetID].Items);
        }

        // Verify exact determinism across repeated runs with the same seed.
        var archive2 = OpenRandomizable(sourcePath, game, Platform.GameCube, seed);
        Assert.True(archive2.RandomizePickupPositions(skipSprings: false));
        var outPath2 = Path.Combine(tempRoot, $"pickup_vol_{game}_out2.hip");
        archive2.Save(outPath2);
        Assert.Equal(
            ReadDeterministicArchiveSnapshot(outPath1, game),
            ReadDeterministicArchiveSnapshot(outPath2, game));
    }

    [Fact]
    public void RandomizePickupPositions_EmptyOrFilteredPickups_DoesNotTouchVolumeGroups()
    {
        // Case 1: Fewer than 2 pickups in TSSM archive (returns false, volume group untouched).
        var singlePath = Path.Combine(tempRoot, "single_pkup.hip");
        var onlyPickup = CreatePickup("SOLO_PKUP", GameVersion.TSSM, new SharpVector3(1f, 2f, 3f));
        var singleVolume = CreateGroupAsset("SOLO_VOLUME_GRUP", GameVersion.TSSM, [onlyPickup.assetID]);
        WriteSyntheticHip(singlePath, GameVersion.TSSM, Platform.GameCube, [onlyPickup, singleVolume]);

        var singleArchive = OpenRandomizable(singlePath, GameVersion.TSSM, Platform.GameCube, 101);
        int singleCommits = 0;
        singleArchive.GetAssetHost(singleVolume.assetID).AssetPropertyChanged += _ => singleCommits++;

        Assert.False(singleArchive.RandomizePickupPositions(skipSprings: false));
        Assert.Equal(0, singleCommits);
        Assert.Equal(
            [new AssetId(onlyPickup.assetID)],
            Assert.IsAssignableFrom<GroupAsset>(singleArchive.GetAssetHost(singleVolume.assetID).EvilHopAsset).Items);

        // Case 2: Zero pickups in Incredibles archive (returns false, volume group untouched).
        var emptyPath = Path.Combine(tempRoot, "empty_pkup.hip");
        var simp = CreateSimpleObject("ONLY_SIMP", new SharpVector3(0f, 0f, 0f), GameVersion.Incredibles);
        var emptyVolume = CreateGroupAsset("EMPTY_VOLUME_GRUP", GameVersion.Incredibles, [simp.assetID]);
        WriteSyntheticHip(emptyPath, GameVersion.Incredibles, Platform.GameCube, [simp, emptyVolume]);

        var emptyArchive = OpenRandomizable(emptyPath, GameVersion.Incredibles, Platform.GameCube, 102);
        int emptyCommits = 0;
        emptyArchive.GetAssetHost(emptyVolume.assetID).AssetPropertyChanged += _ => emptyCommits++;

        Assert.False(emptyArchive.RandomizePickupPositions(skipSprings: false));
        Assert.Equal(0, emptyCommits);
        Assert.Equal(
            [new AssetId(simp.assetID)],
            Assert.IsAssignableFrom<GroupAsset>(emptyArchive.GetAssetHost(emptyVolume.assetID).EvilHopAsset).Items);

        // Case 3: TSSM am04 where VerifyPickupsMovie filters out all pickups (hash 0x60F808B7),
        // leaving pickups empty so RemoveFromVolumes is skipped and volume groups are untouched.
        var am04Path = Path.Combine(tempRoot, "am04.hip");
        var filtered1 = CreatePickup("AM04_FILTERED_01", GameVersion.TSSM, new SharpVector3(1f, 2f, 3f), pickRefId: 0x60F808B7u);
        var filtered2 = CreatePickup("AM04_FILTERED_02", GameVersion.TSSM, new SharpVector3(4f, 5f, 6f), pickRefId: 0x60F808B7u);
        var am04Volume = CreateGroupAsset("AM04_VOLUME_GRUP", GameVersion.TSSM, [filtered1.assetID, filtered2.assetID]);
        WriteSyntheticHip(am04Path, GameVersion.TSSM, Platform.GameCube, [filtered1, filtered2, am04Volume]);

        var am04Archive = OpenRandomizable(am04Path, GameVersion.TSSM, Platform.GameCube, 103);
        int am04Commits = 0;
        am04Archive.GetAssetHost(am04Volume.assetID).AssetPropertyChanged += _ => am04Commits++;

        Assert.True(am04Archive.RandomizePickupPositions(skipSprings: false));
        Assert.Equal(0, am04Commits);
        Assert.Equal(
            [new AssetId(filtered1.assetID), new AssetId(filtered2.assetID)],
            Assert.IsAssignableFrom<GroupAsset>(am04Archive.GetAssetHost(am04Volume.assetID).EvilHopAsset).Items);
    }

    [Fact]
    public void RandomizePickupPositions_Bfbb_DoesNotModifyVolumeGroups()
    {
        var bfbbPath = Path.Combine(tempRoot, "bfbb_vol.hip");
        var p1 = CreatePickup("BFBB_PKUP_01", GameVersion.BFBB, new SharpVector3(1f, 2f, 3f));
        var p2 = CreatePickup("BFBB_PKUP_02", GameVersion.BFBB, new SharpVector3(4f, 5f, 6f));
        var vol = CreateGroupAsset("BFBB_VOLUME_GRUP", GameVersion.BFBB, [p1.assetID, p2.assetID]);
        WriteSyntheticHip(bfbbPath, GameVersion.BFBB, Platform.GameCube, [p1, p2, vol]);

        var archive = OpenRandomizable(bfbbPath, GameVersion.BFBB, Platform.GameCube, 202);
        int commits = 0;
        archive.GetAssetHost(vol.assetID).AssetPropertyChanged += _ => commits++;

        Assert.True(archive.RandomizePickupPositions(skipSprings: false));
        Assert.Equal(0, commits);
        Assert.Equal(
            [new AssetId(p1.assetID), new AssetId(p2.assetID)],
            Assert.IsAssignableFrom<GroupAsset>(archive.GetAssetHost(vol.assetID).EvilHopAsset).Items);
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void HeadlessMicrobenchmark_PickupVolumeRemoval_1822Hosts_MeasuresRuntimeAndAllocations()
    {
        const int warmupTrials = 2;
        const int measuredTrials = 9;

        var benchPath = Path.Combine(tempRoot, "bench_pickup_vol_1822.hip");
        WriteSyntheticHip(benchPath, GameVersion.TSSM, Platform.GameCube, BuildPickupVolumeBenchmarkAssets());

        var result = RunBenchmark(
            () => OpenRandomizable(benchPath, GameVersion.TSSM, Platform.GameCube, 12345),
            a => Assert.True(a.RandomizePickupPositions(skipSprings: false)),
            warmupTrials,
            measuredTrials);

        output.WriteLine($"RandomizePickupPositions 1822 hosts (TSSM): median={result.MedianMs:F3} ms, mean={result.MeanMs:F3} ms, alloc={result.MedianBytes:N0} B");
    }

    private static List<Asset> BuildPickupVolumeBenchmarkAssets()
    {
        const int pickupCount = 300;
        const int volumeGroupCount = 20;
        const int nonVolumeGroupCount = 2;
        const int fillerCount = 1500;

        var assets = new List<Asset>(pickupCount + volumeGroupCount + nonVolumeGroupCount + fillerCount);
        var pickups = new List<Asset>(pickupCount);
        var fillers = new List<Asset>(fillerCount);

        for (int i = 0; i < pickupCount; i++)
        {
            var pkup = CreatePickup($"BENCH_PKUP_{i:D4}", GameVersion.TSSM, new SharpVector3(i * 2f, i, i * 0.5f));
            pickups.Add(pkup);
            assets.Add(pkup);
        }

        for (int i = 0; i < fillerCount; i++)
        {
            var simp = CreateSimpleObject($"BENCH_SIMP_{i:D4}", new SharpVector3(i, 0f, 0f), GameVersion.TSSM);
            fillers.Add(simp);
            assets.Add(simp);
        }

        // 20 VOLUME_* groups with 526 total item refs (pickups + duplicate refs + non-pickup fillers).
        int pickupsPerGroup = pickupCount / volumeGroupCount; // 15
        for (int g = 0; g < volumeGroupCount; g++)
        {
            var items = new List<AssetID>();
            int start = g * pickupsPerGroup;
            for (int p = 0; p < pickupsPerGroup; p++)
                items.Add(pickups[start + p].assetID);

            // Add 1 duplicate pickup ref per group (20 total) + 10 filler refs per group (200 total) + 6 extra on first 6 groups = 526 refs.
            items.Add(pickups[start].assetID);
            for (int f = 0; f < 10; f++)
                items.Add(fillers[g * 10 + f].assetID);
            if (g < 6)
                items.Add(fillers[500 + g].assetID);

            assets.Add(CreateGroupAsset($"VOLUME_GROUP_{g:D2}", GameVersion.TSSM, items.Select(id => (uint)id)));
        }

        for (int g = 0; g < nonVolumeGroupCount; g++)
        {
            assets.Add(CreateGroupAsset(
                $"NON_VOL_GROUP_{g:D2}",
                GameVersion.TSSM,
                [pickups[g].assetID, fillers[g].assetID]));
        }

        return assets;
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

        assets.Add(CreateRawAssetFromEvilHop(
            new BusStopDynamicAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("BUS_STOP_BENCH")),
                Name = "BUS_STOP_BENCH",
                CameraId = new EvilHop.Common.AssetId(busCam.assetID),
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dynamic));
        assets.Add(CreateDynaTaxi("TAXI_BENCH", taxiCam.assetID));

        int fillerIndex = 0;
        while (assets.Count < totalHosts)
        {
            assets.Add(CreateSimpleObject($"SIMP_FILL_{fillerIndex:D4}", new SharpVector3(fillerIndex, 0f, 0f), GameVersion.BFBB));
            fillerIndex++;
        }

        return assets;
    }

    private static List<Asset> BuildFloatingBlockBenchmarkAssets(int totalHosts)
    {
        var assets = new List<Asset>(totalHosts);
        int platformCount = totalHosts / 4;
        var platforms = new List<Asset>(platformCount);

        for (int i = 0; i < platformCount; i++)
        {
            var plat = CreatePlatform($"PLAT_{i:D4}", new SharpVector3(i * 10f, i, 0f), GameVersion.TSSM, "block_model");
            platforms.Add(plat);
            assets.Add(plat);
        }

        int drivenCount = totalHosts / 4;
        for (int i = 0; i < drivenCount; i++)
        {
            var targetPlat = platforms[i % platforms.Count];
            var simp = CreateSimpleObject($"DRIVEN_{i:D4}", new SharpVector3(i * 10f + 1f, i + 2f, 0f), GameVersion.TSSM, drivenByIds: [targetPlat.assetID]);
            assets.Add(simp);
        }

        int fillerIndex = 0;
        while (assets.Count < totalHosts)
        {
            assets.Add(CreateSimpleObject($"FILLER_{fillerIndex:D4}", new SharpVector3(fillerIndex, 0f, 0f), GameVersion.TSSM));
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

        var sndi = SyntheticTableAssetFixtures.CreateSyntheticGcnV1Sndi(
            "SOUND_INFO",
            effectEntries.Select(e => ((uint)e.Sound, e.SoundHeader)),
            streamEntries.Select(e => ((uint)e.Sound, e.SoundHeader)),
            GameVersion.BFBB,
            Platform.GameCube);
        assets.Add(sndi);

        return assets;
    }

    private static List<Asset> BuildSyntheticPs2SoundAssets(
        int effectCount,
        int streamCount,
        out Dictionary<uint, byte[]> streamPayloads)
    {
        var assets = new List<Asset>(effectCount + streamCount + 1);
        var effectEntries = new List<EntrySoundInfo_PS2>(effectCount);
        var streamEntries = new List<EntrySoundInfo_PS2>(streamCount);
        streamPayloads = new Dictionary<uint, byte[]>(streamCount);

        for (int i = 0; i < effectCount; i++)
        {
            byte[] data = new byte[32];
            data[16] = (byte)(i + 1);
            data[17] = 0xA1;
            var snd = new AssetWithData($"PS2_SFX_{i:D4}", AssetType.Sound, data);
            assets.Add(snd);
            effectEntries.Add(new EntrySoundInfo_PS2
            {
                Version = 0x20,
                SoundAssetID = snd.assetID,
                DataSize = (uint)data.Length,
                SampleRate = (uint)(22050 + i * 10),
                StreamInterleaveSize = 0,
                StreamInterleaveCount = 0,
                reserved2 = (uint)(100 + i),
                TrackName = $"sfx_{i:D2}"
            });
        }

        for (int i = 0; i < streamCount; i++)
        {
            byte[] data = new byte[48];
            data[16] = (byte)(i + 1);
            data[17] = 0xC3;
            var snds = new AssetWithData($"PS2_STRM_{i:D4}", AssetType.StreamingSound, data);
            assets.Add(snds);
            streamPayloads[snds.assetID] = data;
            streamEntries.Add(new EntrySoundInfo_PS2
            {
                Version = 0x20,
                SoundAssetID = snds.assetID,
                DataSize = (uint)data.Length,
                SampleRate = (uint)(48000 + i * 10),
                StreamInterleaveSize = (uint)(0x800 + i * 0x10),
                StreamInterleaveCount = (uint)(2 + i),
                reserved2 = (uint)(200 + i),
                TrackName = $"strm_{i:D2}"
            });
        }

        var sndi = SyntheticTableAssetFixtures.CreateSyntheticPs2Sndi(
            "SOUND_INFO",
            effectEntries,
            streamEntries,
            GameVersion.BFBB,
            Platform.PlayStation2);
        assets.Add(sndi);

        return assets;
    }

    private static Asset CreateCamera(string name, SharpVector3 position, int seedOffset)
    {
        var cam = new FollowCameraAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(position.X, position.Y, position.Z),
            Forward = new Vector3(0f, 0f, 1f),
            Up = new Vector3(0f, 1f, 0f),
            Left = new Vector3(1f, 0f, 0f),
            ViewOffset = new Vector3(seedOffset * 0.1f, seedOffset * 0.2f, seedOffset * 0.3f)
        };
        return CreateRawAssetFromEvilHop(cam, GameVersion.BFBB, Platform.GameCube, AssetType.Camera);
    }

    private static Asset CreatePlatform(
        string name,
        SharpVector3 position,
        GameVersion game,
        string modelName = null,
        uint? modelId = null,
        uint? drivenById = null)
    {
        var plat = new PlatformAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(position.X, position.Y, position.Z),
            Scale = Vector3.One
        };
        uint resolvedModel = modelId ?? (modelName != null ? BKDRHash.Calculate(modelName) : 0u);
        if (resolvedModel != 0u)
            plat.Physical.ModelId = new EvilHop.Common.AssetId(resolvedModel);
        if (drivenById.HasValue)
        {
            plat.Links.Add(new EvilHop.Assets.Link
            {
                DestinationEvent = (short)BFBBEvent.Drivenby,
                DestinationAssetId = new EvilHop.Common.AssetId(drivenById.Value)
            });
        }
        return CreateRawAssetFromEvilHop(plat, game, Platform.GameCube, AssetType.Platform);
    }

    private static Asset CreateSimpleObject(
        string name,
        SharpVector3 position,
        GameVersion game,
        AssetType assetType = AssetType.SimpleObject,
        uint[] drivenByIds = null)
    {
        var simp = new SimpleObjectAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(position.X, position.Y, position.Z),
            Scale = Vector3.One
        };
        if (drivenByIds != null)
        {
            foreach (uint driverId in drivenByIds)
            {
                simp.Links.Add(new EvilHop.Assets.Link
                {
                    SourceEvent = (short)TSSMEvent.SceneBegin,
                    DestinationEvent = (short)TSSMEvent.Drivenby,
                    DestinationAssetId = new EvilHop.Common.AssetId(driverId)
                });
            }
        }
        return CreateRawAssetFromEvilHop(simp, game, Platform.GameCube, assetType);
    }

    private static Asset CreatePickup(string name, GameVersion game, SharpVector3 position, uint? pickRefId = null)
    {
        var pkup = new PickupAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name,
            Position = new Vector3(position.X, position.Y, position.Z),
            Scale = Vector3.One,
            PickupHash = pickRefId ?? 0x11111111u
        };
        return CreateRawAssetFromEvilHop(pkup, game, Platform.GameCube, AssetType.Pickup);
    }

    private static AssetDYNA CreateDynaTaxi(string name, uint cameraAssetId)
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
            // DynamicKind.Taxi payload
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
        return new DynaGeneric(record, DynamicKind.Taxi, reader);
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

    private static AssetGeneric CreateRawAssetFromEvilHop(
        EvilHop.Assets.Asset evilAsset,
        GameVersion game,
        Platform platform,
        AssetType assetType)
    {
        byte[] data = AssetCodec.Write(evilAsset, Serializer.Create(game, platform).Profile);
        return new AssetGeneric(evilAsset.Name, assetType, data) { assetID = evilAsset.Id.Value };
    }

    private static AssetGeneric CreateGroupAsset(string name, GameVersion game, IEnumerable<uint> items)
    {
        var group = new GroupAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name,
        };
        foreach (var id in items)
            group.Items.Add(new AssetId(id));
        return CreateRawAssetFromEvilHop(
            group,
            game,
            Platform.GameCube,
            AssetType.Group);
    }

    private sealed class CountingRandomizerArchiveContext : IRandomizerArchiveContext
    {
        private readonly IRandomizerArchiveContext inner;

        public CountingRandomizerArchiveContext(IRandomizerArchiveContext inner)
        {
            this.inner = inner;
        }

        public int CommitAssetHostCalls { get; private set; }
        public int CommitAssetHostsCalls { get; private set; }
        public List<uint> CommittedAssetIds { get; } = [];

        public GameVersion Game => inner.Game;
        public Platform Platform => inner.Platform;
        public string LevelName => inner.LevelName;
        public string CurrentFilePath => inner.CurrentFilePath;
        public string EditorFilesFolder => inner.EditorFilesFolder;
        public Random Random => inner.Random;

        public bool TryGetRemovableAssetIds(string hipFileName, out uint[] assetIds) =>
            inner.TryGetRemovableAssetIds(hipFileName, out assetIds);

        public bool ContainsAsset(uint assetId) => inner.ContainsAsset(assetId);
        public bool ContainsAssetWithType(AssetType assetType) => inner.ContainsAssetWithType(assetType);
        public bool ContainsAssetWithType(AssetKind kind) => inner.ContainsAssetWithType(kind);
        public AssetHost GetAssetHost(uint assetId) => inner.GetAssetHost(assetId);
        public IReadOnlyList<AssetHost> GetAssetHosts() => inner.GetAssetHosts();
        public IEnumerable<AssetHost> RawHosts => inner.RawHosts;
        public IReadOnlyList<AssetHost> FindWhoTargetsHosts(uint assetId) => inner.FindWhoTargetsHosts(assetId);
        public bool TryGetHost(uint assetId, out AssetHost host) => inner.TryGetHost(assetId, out host);
        public bool TryGetEvilHopHost<T>(uint assetId, out AssetHost host, out T evilAsset) where T : EvilAsset =>
            inner.TryGetEvilHopHost(assetId, out host, out evilAsset);
        public List<AssetHost> GetHostsByType(AssetType assetType) => inner.GetHostsByType(assetType);
        public List<AssetHost> GetHostsByKind(AssetKind kind) => inner.GetHostsByKind(kind);
        public List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes) => inner.GetHostsByTypes(assetTypes);
        public List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate) => inner.GetHostsWhere(predicate);
        public List<AssetHost> GetHostsByTypeWhere(AssetType assetType, Func<AssetHost, bool> predicate) =>
            inner.GetHostsByTypeWhere(assetType, predicate);
        public List<AssetHost> GetHostsByTypesWhere(AssetType[] assetTypes, Func<AssetHost, bool> predicate) =>
            inner.GetHostsByTypesWhere(assetTypes, predicate);
        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset =>
            inner.GetEvilHopHostsByType<T>(assetType);
        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset =>
            inner.GetEvilHopHostsByKind<T>(kind);

        public void CommitAssetHost(AssetHost host)
        {
            CommitAssetHostCalls++;
            CommittedAssetIds.Add(host.AssetID);
            inner.CommitAssetHost(host);
        }

        public void CommitAssetHosts(IEnumerable<AssetHost> hosts)
        {
            CommitAssetHostsCalls++;
            var batch = hosts as IList<AssetHost> ?? hosts.ToList();
            foreach (var host in batch)
                CommittedAssetIds.Add(host.AssetID);
            inner.CommitAssetHosts(batch);
        }

        public void RemoveAsset(uint assetId) => inner.RemoveAsset(assetId);
        public void RemoveIfContains(uint assetId) => inner.RemoveIfContains(assetId);
        public AssetHost AddNewAssetHost(AssetHost host, int layerIndex = -1) => inner.AddNewAssetHost(host, layerIndex);
        public int GetLayerFromAssetID(uint assetId) => inner.GetLayerFromAssetID(assetId);
        public AssetHost PlaceTemplateHost(AssetTemplate template, string assetName = null, Vector3 position = default) =>
            inner.PlaceTemplateHost(template, assetName, position);
        public AssetHost DuplicateHost(AssetHost host) => inner.DuplicateHost(host);
        public bool TryGetPayloadData(AssetHost host, out byte[] data) => inner.TryGetPayloadData(host, out data);
        public bool SetPayloadData(AssetHost host, byte[] data) => inner.SetPayloadData(host, data);
        public IEnumerable<uint> ImportHipFile(string hipFileName, bool overwrite = true) =>
            inner.ImportHipFile(hipFileName, overwrite);
    }
}
