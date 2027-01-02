using EvilHop.Assets;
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
using System.Security.Cryptography;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;
using SharpVector3 = SharpDX.Vector3;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class RandomizableArchiveHostIndexTests : IDisposable
{
    private static readonly AssetType[] PlaceableColorTypes =
    [
        AssetType.Boulder, AssetType.Button, AssetType.DestructibleObject, AssetType.Hangable,
        AssetType.NPC, AssetType.Pendulum, AssetType.Pickup, AssetType.Platform,
        AssetType.Player, AssetType.SimpleObject, AssetType.Villain
    ];

    private readonly ITestOutputHelper output;
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_host_idx_{Guid.NewGuid():N}");

    public RandomizableArchiveHostIndexTests(ITestOutputHelper output)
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
    public void IndexedQueries_MatchRawHostScans_InExactOrderAndPromotionSemantics()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_index_parity.hip");
        var legacyUnrelated = new AssetGeneric("LEGACY_RAW_01", AssetType.RawImage, [1, 2, 3, 4]);
        var assets = BuildDiverseBfbbAssets(totalHosts: 48);
        assets.Add(legacyUnrelated);

        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, assets);

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, seed: 1337);
        var context = new RandomizableArchiveContextAdapter(archive);
        var rawHosts = archive.RawHostsInternal.ToList();

        // ContainsAssetWithType(AssetType) — present and absent
        foreach (var type in new[]
        {
            AssetType.Platform, AssetType.Pendulum, AssetType.SimpleObject, AssetType.Pickup,
            AssetType.Camera, AssetType.Timer, AssetType.MovePoint, AssetType.Boulder,
            AssetType.Button, AssetType.RawImage, AssetType.DiscoFloor, AssetType.SoundInfo
        })
        {
            bool expected = rawHosts.Any(h => h.AssetType == type);
            Assert.Equal(expected, archive.ContainsAssetWithType(type));
            Assert.Equal(expected, context.ContainsAssetWithType(type));
        }

        // ContainsAssetWithType(AssetKind) — present and absent (standard + dynamic)
        foreach (var kind in new AssetKind[]
        {
            new AssetKind(AssetType.Platform),
            new AssetKind(AssetType.Pendulum),
            new AssetKind(AssetType.DiscoFloor),
            DynamicKind.BusStop,
            DynamicKind.Teleport
        })
        {
            bool expected = rawHosts.Any(h => h.AssetKind == kind);
            Assert.Equal(expected, archive.ContainsAssetWithType(kind));
            Assert.Equal(expected, context.ContainsAssetWithType(kind));
        }

        // GetHostsByType — exact ID order
        foreach (var type in new[] { AssetType.Platform, AssetType.Pendulum, AssetType.SimpleObject, AssetType.Pickup, AssetType.DiscoFloor })
        {
            var expectedIds = rawHosts.Where(h => h.AssetType == type).Select(h => h.AssetID).ToArray();
            var actualHosts = archive.GetHostsByType(type);
            Assert.Equal(expectedIds, actualHosts.Select(h => h.AssetID).ToArray());

            // Caller-owned list mutation must not corrupt internal index buckets.
            actualHosts.Clear();
            Assert.Equal(expectedIds, archive.GetHostsByType(type).Select(h => h.AssetID).ToArray());
        }

        // GetHostsByKind — exact ID order
        foreach (var kind in new AssetKind[] { DynamicKind.BusStop, DynamicKind.Teleport, new AssetKind(AssetType.Camera) })
        {
            var expectedIds = rawHosts.Where(h => h.AssetKind == kind).Select(h => h.AssetID).ToArray();
            var actualHosts = archive.GetHostsByKindInternal(kind);
            Assert.Equal(expectedIds, actualHosts.Select(h => h.AssetID).ToArray());

            actualHosts.Clear();
            Assert.Equal(expectedIds, archive.GetHostsByKindInternal(kind).Select(h => h.AssetID).ToArray());
        }

        // GetHostsByTypes — 0, 1, 2, 11 types, missing types, and duplicates
        AssetType[][] typeQueries =
        [
            [],
            [AssetType.DiscoFloor, AssetType.SoundInfo],
            [AssetType.Platform],
            [AssetType.Platform, AssetType.Pendulum],
            [AssetType.Platform, AssetType.Pendulum, AssetType.Platform],
            PlaceableColorTypes
        ];

        foreach (var queryTypes in typeQueries)
        {
            var expectedIds = rawHosts
                .Where(h => Array.IndexOf(queryTypes, h.AssetType) >= 0)
                .Select(h => h.AssetID)
                .ToArray();
            var actualIds = archive.GetHostsByTypesInternal(queryTypes).Select(h => h.AssetID).ToArray();
            Assert.Equal(expectedIds, actualIds);
        }

        // GetEvilHopHostsByType & GetEvilHopHostsByKind
        var expectedPlatIds = rawHosts.Where(h => h.AssetType == AssetType.Platform).Select(h => h.AssetID).ToArray();
        var actualEvilPlats = archive.GetEvilHopHostsByTypeInternal<PlatformAsset>(AssetType.Platform);
        Assert.Equal(expectedPlatIds, actualEvilPlats.Select(x => x.Host.AssetID).ToArray());
        Assert.Empty(archive.GetEvilHopHostsByTypeInternal<DiscoFloorAsset>(AssetType.DiscoFloor));

        var expectedBusIds = rawHosts.Where(h => h.AssetKind == (AssetKind)DynamicKind.BusStop).Select(h => h.AssetID).ToArray();
        var actualEvilBus = archive.GetEvilHopHostsByKindInternal<BusStopDynamicAsset>(DynamicKind.BusStop);
        Assert.Equal(expectedBusIds, actualEvilBus.Select(x => x.Host.AssetID).ToArray());
        Assert.Empty(archive.GetEvilHopHostsByKindInternal<TeleportDynamicAsset>(DynamicKind.Teleport));

        // Unrelated legacy host was never promoted by queries for other types.
        Assert.False(archive.GetHost(legacyUnrelated.assetID).IsEvilHopBacked);
    }

    [Fact]
    public void HostIndex_InvalidatesAcrossAllMutationPaths()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_mutations.hip");
        var plat = CreateRawAssetFromEvilHop(
            new PlatformAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("PLAT_BASE")),
                Name = "PLAT_BASE",
                Position = new Vector3(1f, 2f, 3f),
                Scale = Vector3.One,
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Platform);
        var timr = CreateRawAssetFromEvilHop(
            new TimerAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("TIMR_BASE")),
                Name = "TIMR_BASE",
                Seconds = 1f,
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Timer);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [plat, timr]);

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, seed: 42);
        var context = new RandomizableArchiveContextAdapter(archive);

        // Warm index
        Assert.True(archive.ContainsAssetWithType(AssetType.Platform));
        Assert.False(archive.ContainsAssetWithType(AssetType.SimpleObject));
        Assert.False(archive.ContainsAssetWithType(AssetType.Villain));
        Assert.False(archive.ContainsAssetWithType(AssetType.Boulder));

        // 1. AddNewAssetHost
        var legacySimp = SceneAssetHostTestFixtures.CreateSimpleObjectRaw("SIMP_ADDED", new SharpVector3(1.5f, 0f, 0f));
        legacySimp.SetGame(GameVersion.BFBB);
        var addedLegacyHost = AssetHost.FromLegacy(legacySimp, Platform.GameCube, legacySimp.alignment);
        archive.AddNewAssetHost(addedLegacyHost, -1);

        Assert.False(archive.GetHost(legacySimp.assetID).IsEvilHopBacked);
        Assert.True(archive.ContainsAssetWithType(AssetType.SimpleObject));
        Assert.Equal(
            archive.RawHostsInternal.Where(h => h.AssetType == AssetType.SimpleObject).Select(h => h.AssetID).ToArray(),
            archive.GetHostsByType(AssetType.SimpleObject).Select(h => h.AssetID).ToArray());

        // 2. GetHostsByType promotes and caches the opted-in legacy host, and CommitAssetHost keeps it indexed
        Assert.True(archive.GetHost(legacySimp.assetID).IsEvilHopBacked);
        var promotedSimpHost = archive.GetAssetHost(legacySimp.assetID);
        Assert.True(promotedSimpHost.IsEvilHopBacked);
        archive.CommitAssetHost(promotedSimpHost);

        Assert.True(archive.GetHost(legacySimp.assetID).IsEvilHopBacked);
        var evilSimps = archive.GetEvilHopHostsByTypeInternal<SimpleObjectAsset>(AssetType.SimpleObject);
        Assert.Single(evilSimps);
        Assert.Equal(legacySimp.assetID, evilSimps[0].Host.AssetID);

        // 3. CommitAssetHost (in-place EvilHop commit)
        evilSimps[0].Asset.Position = new Vector3(9.25f, 0f, 0f);
        archive.CommitAssetHost(evilSimps[0].Host);
        var updatedSimps = archive.GetEvilHopHostsByTypeInternal<SimpleObjectAsset>(AssetType.SimpleObject);
        Assert.Single(updatedSimps);
        Assert.Equal(9.25f, updatedSimps[0].Asset.Position.X);

        // 4. RemoveAsset
        archive.RemoveAsset(legacySimp.assetID);
        Assert.False(archive.ContainsAssetWithType(AssetType.SimpleObject));
        Assert.Empty(archive.GetHostsByType(AssetType.SimpleObject));

        // 5. PlaceTemplateHost
        var placedVillain = archive.PlaceTemplateHost(AssetTemplate.ArfDog, "PLACED_ARFDOG", new Vector3(10f, 20f, 30f));
        Assert.True(archive.ContainsAssetWithType(AssetType.Villain));
        Assert.Equal(
            [placedVillain.AssetID],
            archive.GetHostsByType(AssetType.Villain).Select(h => h.AssetID).ToArray());

        // 6. DuplicateHost
        var dupPlat = archive.DuplicateHostInternal(archive.GetAssetHost(plat.assetID));
        Assert.Equal(
            archive.RawHostsInternal.Where(h => h.AssetType == AssetType.Platform).Select(h => h.AssetID).ToArray(),
            archive.GetHostsByType(AssetType.Platform).Select(h => h.AssetID).ToArray());
        Assert.Contains(dupPlat.AssetID, archive.GetHostsByType(AssetType.Platform).Select(h => h.AssetID));

        // 7. ImportHipFile
        var importPath = Path.Combine(tempRoot, "import_boulder.hip");
        var importedBoulder = CreateRawAssetFromEvilHop(
            new BoulderAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("IMPORTED_BOUL")),
                Name = "IMPORTED_BOUL",
                Position = new Vector3(7f, 8f, 9f),
                Scale = Vector3.One,
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Boulder);
        WriteSyntheticHip(importPath, GameVersion.BFBB, Platform.GameCube, [importedBoulder]);

        Assert.False(archive.ContainsAssetWithType(AssetType.Boulder));
        context.ImportHipFile(importPath, overwrite: true);
        Assert.True(archive.ContainsAssetWithType(AssetType.Boulder));
        Assert.Equal(
            [importedBoulder.assetID],
            archive.GetHostsByType(AssetType.Boulder).Select(h => h.AssetID).ToArray());

        // 8. Dispose() ignores HostRemoved with isDisposingArchive == true without error
        archive.Dispose();
    }

    [Fact]
    public void Randomize_SeededOutput_IsByteIdenticalWithMultiTypePasses()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_seeded_parity.hip");
        var assets = BuildDiverseBfbbAssets(totalHosts: 64);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, assets);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Timers = true;
        settings.Pickups = true;
        settings.MovePoint_Radius = true;
        settings.Cameras = true;
        settings.PlatformSpeed = true;
        settings.Colors = true;

        byte[] RunSeeded(int seed, string fileName)
        {
            var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, seed);
            Assert.True(archive.Randomize(settings));
            var outPath = Path.Combine(tempRoot, fileName);
            archive.Save(outPath);
            return ReadDeterministicArchiveSnapshot(outPath, GameVersion.BFBB);
        }

        var runA1 = RunSeeded(202604, "seeded_a1.hip");
        var runA2 = RunSeeded(202604, "seeded_a2.hip");
        var runB = RunSeeded(999999, "seeded_b.hip");

        Assert.Equal(runA1, runA2);
        Assert.NotEqual(runA1, runB);

        output.WriteLine($"Seeded BFBB snapshot SHA-256 (seed 202604): {Convert.ToHexString(SHA256.HashData(runA1))}");
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ContainsAssetWithType_SteadyState_AllocatesZeroBytes()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_zero_alloc.hip");
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, BuildDiverseBfbbAssets(totalHosts: 64));

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, seed: 7);
        var context = new RandomizableArchiveContextAdapter(archive);

        // Warm lazy index once.
        Assert.True(archive.ContainsAssetWithType(AssetType.Platform));
        Assert.False(archive.ContainsAssetWithType(AssetType.DiscoFloor));
        Assert.True(archive.ContainsAssetWithType(DynamicKind.BusStop));
        Assert.False(archive.ContainsAssetWithType(DynamicKind.Teleport));

        bool result = false;
        AllocationAssert.ZeroBytes(() =>
        {
            result ^= archive.ContainsAssetWithType(AssetType.Platform);
            result ^= archive.ContainsAssetWithType(AssetType.DiscoFloor);
            result ^= archive.ContainsAssetWithType(DynamicKind.BusStop);
            result ^= archive.ContainsAssetWithType(DynamicKind.Teleport);
            result ^= context.ContainsAssetWithType(AssetType.Pickup);
            result ^= context.ContainsAssetWithType(AssetType.SoundInfo);
            result ^= context.ContainsAssetWithType(DynamicKind.BusStop);
            result ^= context.ContainsAssetWithType(DynamicKind.Ring);
        });
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void HeadlessMicrobenchmark_38QueriesAcross500_2000_5000Hosts()
    {
        const int warmupTrials = 1;
        const int measuredTrials = 5;
        const int repsPerTrial = 10;

        foreach (int hostCount in new[] { 500, 2000, 5000 })
        {
            var hipPath = Path.Combine(tempRoot, $"bench_bfbb_{hostCount}.hip");
            WriteSyntheticHip(hipPath, GameVersion.BFBB, Platform.GameCube, BuildDiverseBfbbAssets(hostCount));

            // Pre-open repsPerTrial archives once so file I/O is excluded from query timing.
            var archives = new RandomizableArchive[repsPerTrial];
            for (int r = 0; r < repsPerTrial; r++)
                archives[r] = OpenRandomizable(hipPath, GameVersion.BFBB, Platform.GameCube, seed: 100 + r);

            void InvalidateAll()
            {
                for (int r = 0; r < repsPerTrial; r++)
                {
                    var dummy = new AssetGeneric($"DUMMY_INV_{r}", AssetType.RawImage, [0]);
                    var host = AssetHost.FromLegacy(dummy, Platform.GameCube, -1);
                    archives[r].AddNewAssetHost(host, -1);
                    archives[r].RemoveAsset(dummy.assetID);
                }
            }

            ulong expectedChecksum = 0;
            for (int w = 0; w < warmupTrials; w++)
            {
                InvalidateAll();
                for (int r = 0; r < repsPerTrial; r++)
                    expectedChecksum = Execute38QuerySequence(archives[r]);
            }

            var trialMs = new double[measuredTrials];
            var trialBytes = new long[measuredTrials];

            for (int t = 0; t < measuredTrials; t++)
            {
                InvalidateAll();
                long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
                var sw = Stopwatch.StartNew();
                for (int r = 0; r < repsPerTrial; r++)
                {
                    ulong checksum = Execute38QuerySequence(archives[r]);
                    Assert.Equal(expectedChecksum, checksum);
                }
                sw.Stop();
                long afterBytes = GC.GetAllocatedBytesForCurrentThread();

                trialMs[t] = sw.Elapsed.TotalMilliseconds / repsPerTrial;
                trialBytes[t] = (afterBytes - beforeBytes) / repsPerTrial;
            }

            Array.Sort(trialMs);
            Array.Sort(trialBytes);

            output.WriteLine(
                $"H={hostCount,4}: median={trialMs[measuredTrials / 2]:F3} ms/pass, mean={trialMs.Average():F3} ms/pass, alloc={trialBytes[measuredTrials / 2]:N0} B/pass, checksum=0x{expectedChecksum:X16}");
        }
    }

    private static ulong Execute38QuerySequence(RandomizableArchive archive)
    {
        ulong hash = 14695981039346656037UL;
        static ulong Mix(ulong h, ulong v) => (h ^ v) * 1099511628211UL;

        // 19 ContainsAssetWithType guards matching RandomizableArchive.Randomize + passes
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.DiscoFloor) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.Boulder) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.Pickup) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.MovePoint) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.Camera) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.Conditional) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.Conditional) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.Platform) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.Pendulum) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(DynamicKind.Ring) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(DynamicKind.BusStop) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(DynamicKind.Teleport) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(new AssetKind(AssetType.JSP)) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.SimpleObject) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.Texture) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.SoundInfo) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.Villain) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.NPC) ? 1UL : 0UL);
        hash = Mix(hash, archive.ContainsAssetWithType(AssetType.Trigger) ? 1UL : 0UL);

        // 19 host lookup queries matching Randomize passes
        static ulong MixHosts(ulong h, List<AssetHost> list)
        {
            h = Mix(h, (ulong)list.Count);
            for (int i = 0; i < list.Count; i++)
                h = Mix(h, list[i].AssetID);
            return h;
        }

        static ulong MixTyped<T>(ulong h, List<(AssetHost Host, T Asset)> list)
        {
            h = Mix(h, (ulong)list.Count);
            for (int i = 0; i < list.Count; i++)
                h = Mix(h, list[i].Host.AssetID);
            return h;
        }

        hash = MixTyped(hash, archive.GetEvilHopHostsByTypeInternal<TimerAsset>(AssetType.Timer));
        hash = MixTyped(hash, archive.GetEvilHopHostsByTypeInternal<SurfaceAsset>(AssetType.Surface));
        hash = MixTyped(hash, archive.GetEvilHopHostsByTypeInternal<DiscoFloorAsset>(AssetType.DiscoFloor));
        hash = MixTyped(hash, archive.GetEvilHopHostsByTypeInternal<BoulderAsset>(AssetType.Boulder));
        hash = MixHosts(hash, archive.GetHostsByType(AssetType.Pickup));
        hash = MixHosts(hash, archive.GetHostsByType(AssetType.Villain));
        hash = MixTyped(hash, archive.GetEvilHopHostsByTypeInternal<MovePointAsset>(AssetType.MovePoint));
        hash = MixHosts(hash, archive.GetHostsByType(AssetType.Marker));
        hash = MixTyped(hash, archive.GetEvilHopHostsByKindInternal<PointerDynamicAsset>(DynamicKind.Pointer));
        hash = MixTyped(hash, archive.GetEvilHopHostsByKindInternal<TeleportDynamicAsset>(DynamicKind.Teleport));
        hash = MixHosts(hash, archive.GetHostsByType(AssetType.Camera));
        hash = MixTyped(hash, archive.GetEvilHopHostsByKindInternal<BusStopDynamicAsset>(DynamicKind.BusStop));
        hash = MixHosts(hash, archive.GetHostsByKindInternal(DynamicKind.Taxi));
        hash = MixHosts(hash, archive.GetHostsByType(AssetType.Conditional));
        hash = MixHosts(hash, archive.GetHostsByTypesInternal(AssetType.Platform, AssetType.Pendulum));
        hash = MixTyped(hash, archive.GetEvilHopHostsByKindInternal<RingDynamicAsset>(DynamicKind.Ring));
        hash = MixHosts(hash, archive.GetHostsByTypesInternal(PlaceableColorTypes));
        hash = MixHosts(hash, archive.GetHostsByType(AssetType.SimpleObject));
        hash = MixHosts(hash, archive.GetHostsByType(AssetType.Texture));

        return hash;
    }

    private static List<Asset> BuildDiverseBfbbAssets(int totalHosts)
    {
        var assets = new List<Asset>(totalHosts);

        // Seed a BusStop + Camera pair so DynamicKind.BusStop is present.
        uint busCamId = BKDRHash.Calculate("BUS_CAM_00");
        assets.Add(CreateRawAssetFromEvilHop(
            new StaticCameraAsset
            {
                Id = new EvilHop.Common.AssetId(busCamId),
                Name = "BUS_CAM_00",
                Position = new Vector3(100f, 50f, 25f),
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Camera));
        assets.Add(CreateRawAssetFromEvilHop(
            new BusStopDynamicAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("BUS_STOP_00")),
                Name = "BUS_STOP_00",
                CameraId = new EvilHop.Common.AssetId(busCamId),
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dynamic));

        int i = 0;
        while (assets.Count < totalHosts)
        {
            switch (i % 10)
            {
                case 0:
                    assets.Add(CreateRawAssetFromEvilHop(
                        new PlatformAsset
                        {
                            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate($"PLAT_{i:D4}")),
                            Name = $"PLAT_{i:D4}",
                            Position = new Vector3(i, 0f, 0f),
                            Scale = Vector3.One,
                        },
                        GameVersion.BFBB,
                        Platform.GameCube,
                        AssetType.Platform));
                    break;
                case 1:
                    assets.Add(CreateRawAssetFromEvilHop(
                        new PendulumAsset
                        {
                            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate($"PEND_{i:D4}")),
                            Name = $"PEND_{i:D4}",
                            Position = new Vector3(i, 1f, 0f),
                            Scale = Vector3.One,
                        },
                        GameVersion.BFBB,
                        Platform.GameCube,
                        AssetType.Pendulum));
                    break;
                case 2:
                    assets.Add(CreateRawAssetFromEvilHop(
                        new PickupAsset
                        {
                            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate($"PKUP_{i:D4}")),
                            Name = $"PKUP_{i:D4}",
                            Position = new Vector3(i, 2f, 0f),
                            Scale = Vector3.One,
                            PickupHash = 0x9A9F64A0u,
                        },
                        GameVersion.BFBB,
                        Platform.GameCube,
                        AssetType.Pickup));
                    break;
                case 3:
                    assets.Add(CreateRawAssetFromEvilHop(
                        new StaticCameraAsset
                        {
                            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate($"CAM_{i:D4}")),
                            Name = $"CAM_{i:D4}",
                            Position = new Vector3(i, 3f, 0f),
                        },
                        GameVersion.BFBB,
                        Platform.GameCube,
                        AssetType.Camera));
                    break;
                case 4:
                    assets.Add(CreateRawAssetFromEvilHop(
                        new TimerAsset
                        {
                            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate($"TIMR_{i:D4}")),
                            Name = $"TIMR_{i:D4}",
                            Seconds = 1f + (i % 5),
                        },
                        GameVersion.BFBB,
                        Platform.GameCube,
                        AssetType.Timer));
                    break;
                case 5:
                    assets.Add(CreateRawAssetFromEvilHop(
                        new MovePointAsset
                        {
                            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate($"MVPT_{i:D4}")),
                            Name = $"MVPT_{i:D4}",
                            Position = new Vector3(i, 4f, 0f),
                        },
                        GameVersion.BFBB,
                        Platform.GameCube,
                        AssetType.MovePoint));
                    break;
                case 6:
                    assets.Add(CreateRawAssetFromEvilHop(
                        new BoulderAsset
                        {
                            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate($"BOUL_{i:D4}")),
                            Name = $"BOUL_{i:D4}",
                            Position = new Vector3(i, 5f, 0f),
                            Scale = Vector3.One,
                        },
                        GameVersion.BFBB,
                        Platform.GameCube,
                        AssetType.Boulder));
                    break;
                case 7:
                    assets.Add(CreateRawAssetFromEvilHop(
                        new CounterAsset
                        {
                            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate($"CNTR_{i:D4}")),
                            Name = $"CNTR_{i:D4}",
                        },
                        GameVersion.BFBB,
                        Platform.GameCube,
                        AssetType.Counter));
                    break;
                default:
                    assets.Add(SceneAssetHostTestFixtures.CreateSimpleObjectRaw($"SIMP_{i:D4}", new SharpVector3(i, 7f, 0f)));
                    break;
            }
            i++;
        }

        return assets;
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
}
