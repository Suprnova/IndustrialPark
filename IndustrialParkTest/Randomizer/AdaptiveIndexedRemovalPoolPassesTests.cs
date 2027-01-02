using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;
using EvilLink = EvilHop.Assets.Link;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class AdaptiveIndexedRemovalPoolPassesTests
{
    private readonly ITestOutputHelper output;

    public AdaptiveIndexedRemovalPoolPassesTests(ITestOutputHelper output)
    {
        this.output = output;
    }

    #region IndexedRemovalPool<T> adaptive threshold, parity, and allocation tests

    [Theory]
    [InlineData(0, 42)]
    [InlineData(1, 42)]
    [InlineData(16, 101)]
    [InlineData(511, 2025)]
    [InlineData(512, 2025)]
    [InlineData(513, 2025)]
    [InlineData(1024, 9999)]
    public void IndexedRemovalPool_ReferenceType_MatchesListRemoveAtOracleAcrossThreshold(int size, int seed)
    {
        int threshold = IndexedRemovalPool<string>.FenwickThreshold;
        Assert.Equal(512, threshold);

        var sourceArray = Enumerable.Range(0, size).Select(i => $"tex_{i:D5}").ToArray();
        var sourceList = new List<string>(sourceArray);
        var oracle = new List<string>(sourceArray);

        var poolFromArray = new IndexedRemovalPool<string>((string[])sourceArray.Clone());
        var poolFromList = new IndexedRemovalPool<string>(sourceList);

        bool expectedFenwick = size > threshold;
        Assert.Equal(expectedFenwick, poolFromArray.UsesFenwickTree);
        Assert.Equal(expectedFenwick, poolFromList.UsesFenwickTree);

        var rngOracle = new Random(seed);
        var rngArray = new Random(seed);
        var rngList = new Random(seed);

        for (int step = 0; step < size; step++)
        {
            Assert.Equal(oracle.Count, poolFromArray.RemainingCount);
            Assert.Equal(oracle.Count, poolFromList.RemainingCount);

            int idxOracle = rngOracle.Next(0, oracle.Count);
            string expected = oracle[idxOracle];
            oracle.RemoveAt(idxOracle);

            int idxArray = rngArray.Next(0, poolFromArray.RemainingCount);
            string actualArray = poolFromArray.TakeAt(idxArray);

            int idxList = rngList.Next(0, poolFromList.RemainingCount);
            string actualList = poolFromList.TakeAt(idxList);

            Assert.Equal(expected, actualArray);
            Assert.Equal(expected, actualList);
        }

        Assert.Equal(0, poolFromArray.RemainingCount);
        Assert.Equal(0, poolFromList.RemainingCount);

        // Verify exact post-loop RNG state parity.
        int nextOracle = rngOracle.Next();
        Assert.Equal(nextOracle, rngArray.Next());
        Assert.Equal(nextOracle, rngList.Next());
    }

    [Theory]
    [InlineData(0, 42)]
    [InlineData(1, 42)]
    [InlineData(64, 1337)]
    [InlineData(2047, 2026)]
    [InlineData(2048, 2026)]
    [InlineData(2049, 2026)]
    [InlineData(3000, 7777)]
    public void IndexedRemovalPool_ValueType_MatchesListRemoveAtOracleAcrossThreshold(int size, int seed)
    {
        int threshold = IndexedRemovalPool<Vector3>.FenwickThreshold;
        Assert.Equal(2048, threshold);

        var sourceArray = Enumerable.Range(0, size).Select(i => new Vector3(i, i * 2f, i * 3f)).ToArray();
        var sourceList = new List<Vector3>(sourceArray);
        var oracle = new List<Vector3>(sourceArray);

        var poolFromArray = new IndexedRemovalPool<Vector3>((Vector3[])sourceArray.Clone());
        var poolFromList = new IndexedRemovalPool<Vector3>(sourceList);

        bool expectedFenwick = size > threshold;
        Assert.Equal(expectedFenwick, poolFromArray.UsesFenwickTree);
        Assert.Equal(expectedFenwick, poolFromList.UsesFenwickTree);

        var rngOracle = new Random(seed);
        var rngArray = new Random(seed);
        var rngList = new Random(seed);

        for (int step = 0; step < size; step++)
        {
            Assert.Equal(oracle.Count, poolFromArray.RemainingCount);
            Assert.Equal(oracle.Count, poolFromList.RemainingCount);

            int idxOracle = rngOracle.Next(0, oracle.Count);
            Vector3 expected = oracle[idxOracle];
            oracle.RemoveAt(idxOracle);

            int idxArray = rngArray.Next(0, poolFromArray.RemainingCount);
            Vector3 actualArray = poolFromArray.TakeAt(idxArray);

            int idxList = rngList.Next(0, poolFromList.RemainingCount);
            Vector3 actualList = poolFromList.TakeAt(idxList);

            Assert.Equal(expected, actualArray);
            Assert.Equal(expected, actualList);
        }

        Assert.Equal(0, poolFromArray.RemainingCount);
        Assert.Equal(0, poolFromList.RemainingCount);

        int nextOracle = rngOracle.Next();
        Assert.Equal(nextOracle, rngArray.Next());
        Assert.Equal(nextOracle, rngList.Next());
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void IndexedRemovalPool_BelowAndAtThreshold_AllocatesZeroFenwickTreeArray()
    {
        // Reference type at threshold (512): a Fenwick int[513] would allocate >= 2,076 bytes.
        int refThreshold = IndexedRemovalPool<byte[]>.FenwickThreshold;
        var refItems = new byte[refThreshold][];
        for (int i = 0; i < refThreshold; i++)
            refItems[i] = [(byte)(i & 0xFF)];

        // Warm up JIT / type initialization.
        _ = new IndexedRemovalPool<byte[]>(refItems);

        long refMinAlloc = MeasureMinConstructionBytes(() => new IndexedRemovalPool<byte[]>(refItems));
        Assert.True(refMinAlloc < 256, $"Expected only small pool wrapper allocation (< 256 B) at reference threshold {refThreshold}, got {refMinAlloc} B.");

        // Value type at threshold: a Fenwick int[threshold + 1] would allocate >= 4,124 bytes.
        int valThreshold = IndexedRemovalPool<Vector3>.FenwickThreshold;
        var valItems = new Vector3[valThreshold];
        for (int i = 0; i < valThreshold; i++)
            valItems[i] = new Vector3(i, i + 1f, i + 2f);

        _ = new IndexedRemovalPool<Vector3>(valItems);

        long valMinAlloc = MeasureMinConstructionBytes(() => new IndexedRemovalPool<Vector3>(valItems));
        Assert.True(valMinAlloc < 256, $"Expected only small pool wrapper allocation (< 256 B) at value threshold {valThreshold}, got {valMinAlloc} B.");

        // Above threshold (valThreshold + 1): Fenwick int[] is allocated (>= (valThreshold + 2) * sizeof(int)).
        var aboveItems = new Vector3[valThreshold + 1];
        _ = new IndexedRemovalPool<Vector3>(aboveItems);
        long aboveMinAlloc = MeasureMinConstructionBytes(() => new IndexedRemovalPool<Vector3>(aboveItems));
        long expectedMinFenwickBytes = (valThreshold + 2) * sizeof(int);
        Assert.True(aboveMinAlloc >= expectedMinFenwickBytes, $"Expected Fenwick array allocation (>= {expectedMinFenwickBytes} B) above threshold, got {aboveMinAlloc} B.");
    }

    [Theory]
    [InlineData(513)]
    [InlineData(5000)]
    public void IndexedRemovalPool_ReferenceTypeAboveThreshold_EnforcesLogarithmicFenwickBound(int size)
    {
        var items = new byte[size][];
        for (int i = 0; i < size; i++)
            items[i] = [(byte)(i & 0xFF)];

        var pool = new IndexedRemovalPool<byte[]>(items);
        Assert.True(pool.UsesFenwickTree);

        int expectedLog2 = BitOperations.Log2((uint)size);
        Assert.Equal(1 << expectedLog2, pool.FenwickHighestBit);
        Assert.True(pool.FenwickHighestBit <= size && pool.FenwickHighestBit * 2 > size);

        var rng = new Random(42);
        int taken = 0;
        while (pool.RemainingCount > 0)
        {
            Assert.NotNull(pool.TakeAt(rng.Next(0, pool.RemainingCount)));
            taken++;
        }

        Assert.Equal(size, taken);
    }

    [Theory]
    [InlineData(2049)]
    [InlineData(10000)]
    public void IndexedRemovalPool_ValueTypeAboveThreshold_EnforcesLogarithmicFenwickBound(int size)
    {
        var items = new Vector3[size];
        for (int i = 0; i < size; i++)
            items[i] = new Vector3(i, i * 2f, i * 3f);

        var pool = new IndexedRemovalPool<Vector3>(items);
        Assert.True(pool.UsesFenwickTree);

        int expectedLog2 = BitOperations.Log2((uint)size);
        Assert.Equal(1 << expectedLog2, pool.FenwickHighestBit);
        Assert.True(pool.FenwickHighestBit <= size && pool.FenwickHighestBit * 2 > size);

        var rng = new Random(42);
        int taken = 0;
        while (pool.RemainingCount > 0)
        {
            _ = pool.TakeAt(rng.Next(0, pool.RemainingCount));
            taken++;
        }

        Assert.Equal(size, taken);
    }

    [Theory]
    [Trait("Category", "Allocation")]
    [InlineData(256)]
    [InlineData(2500)]
    public void IndexedRemovalPool_TakeAt_AllocatesZeroBytesInBothModes(int size)
    {
        IndexedRemovalPool<Vector3> pool = null;
        Random rng = null;

        AllocationAssert.ZeroBytes(
            action: () =>
            {
                while (pool.RemainingCount > 0)
                    _ = pool.TakeAt(rng.Next(0, pool.RemainingCount));
            },
            beforeEach: () =>
            {
                var items = new Vector3[size];
                for (int i = 0; i < size; i++)
                    items[i] = new Vector3(i, i * 0.5f, i * 2f);
                pool = new IndexedRemovalPool<Vector3>(items);
                rng = new Random(1337);
            });
    }

    #endregion

    #region Six migrated randomizer passes — oracle parity tests

    [Theory]
    [InlineData(false, 25, 101)]
    [InlineData(true, 25, 202)]
    [InlineData(false, 600, 303)]
    public void TextureAndModelRandomizerPass_RandomizeTextures_MatchesOracle(bool hud, int count, int seed)
    {
        var ctx = new FakePassArchiveContext { Random = new Random(seed) };
        var initialPayloads = new List<(uint AssetId, byte[] Data, bool MatchesFilter)>();

        for (int i = 0; i < count; i++)
        {
            bool isHud = i % 2 == 0;
            string name = isHud ? $"HUD_RW3_TEX_{i:D4}" : $"WORLD_TEX_{i:D4}";
            uint id = (uint)(0x10000 + i);
            byte[] payload = [(byte)(i & 0xFF), (byte)((i >> 8) & 0xFF), 0xA5, 0x5A];
            ctx.AddTextureHost(id, name, payload);
            initialPayloads.Add((id, payload, !hud || name.ToLowerInvariant().Contains("rw3")));
        }

        var pass = new TextureAndModelRandomizerPass(ctx);
        Assert.True(pass.RandomizeTextures(hud));

        // Oracle
        var oracleRng = new Random(seed);
        var filtered = initialPayloads.Where(x => x.MatchesFilter).ToList();
        var oracleDatas = filtered.Select(x => x.Data).ToList();
        var expectedById = new Dictionary<uint, byte[]>();
        foreach (var item in filtered)
        {
            int index = oracleRng.Next(0, oracleDatas.Count);
            expectedById[item.AssetId] = oracleDatas[index];
            oracleDatas.RemoveAt(index);
        }

        foreach (var item in initialPayloads)
        {
            byte[] actual = ctx.GetPayload(item.AssetId);
            byte[] expected = expectedById.TryGetValue(item.AssetId, out var exp) ? exp : item.Data;
            Assert.Equal(expected, actual);
        }

        Assert.Equal(oracleRng.Next(), ctx.Random.Next());
    }

    [Theory]
    [InlineData(30, 404)]
    [InlineData(2100, 505)]
    public void PickupRandomizerPass_RandomizePickupPositions_MatchesOracle(int count, int seed)
    {
        var ctx = new FakePassArchiveContext
        {
            Game = GameVersion.BFBB,
            LevelName = "jf02",
            Random = new Random(seed)
        };

        var pickups = new List<(uint Id, PickupAsset Asset, Vector3 InitialPos)>();
        for (int i = 0; i < count; i++)
        {
            uint id = (uint)(0x20000 + i);
            var pos = new Vector3(i * 1.5f, i * 2.5f, i * -0.5f);
            var asset = new PickupAsset
            {
                Id = new AssetId(id),
                Name = $"PKUP_{i:D4}",
                Position = pos
            };
            ctx.AddHost(AssetHost.FromEvilHop(asset, GameVersion.BFBB, Platform.GameCube));
            pickups.Add((id, asset, pos));
        }

        var pass = new PickupRandomizerPass(ctx);
        Assert.True(pass.RandomizePickupPositions(skipSprings: false));

        var oracleRng = new Random(seed);
        var oraclePositions = pickups.Select(p => p.InitialPos).ToList();
        var expected = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            int idx = oracleRng.Next(0, oraclePositions.Count);
            expected[i] = oraclePositions[idx];
            oraclePositions.RemoveAt(idx);
        }

        for (int i = 0; i < count; i++)
            Assert.Equal(expected[i], pickups[i].Asset.Position);

        Assert.Equal(oracleRng.Next(), ctx.Random.Next());
    }

    [Theory]
    [InlineData(24, 606)]
    [InlineData(2100, 707)]
    public void PickupRandomizerPass_PlanScoobyPickupPositions_MatchesOracle(int count, int seed)
    {
        var ctx = new FakePassArchiveContext
        {
            Game = GameVersion.N100F,
            LevelName = "o001",
            Random = new Random(seed)
        };

        var pickups = new List<(uint Id, Vector3 InitialPos)>();
        for (int i = 0; i < count; i++)
        {
            uint id = (uint)(0x25000 + i);
            var pos = new Vector3(i * 3f, i * -1f, i * 0.25f);
            var asset = new PickupAsset
            {
                Id = new AssetId(id),
                Name = $"SCOOBY_PKUP_{i:D4}",
                Position = pos
            };
            ctx.AddHost(AssetHost.FromEvilHop(asset, GameVersion.N100F, Platform.GameCube));
            pickups.Add((id, pos));
        }

        var pass = new PickupRandomizerPass(ctx);
        var planned = pass.PlanScoobyPickupPositions(skipSprings: false, TestContext.Current.CancellationToken);
        Assert.NotNull(planned);
        Assert.Equal(count, planned.Count);

        var oracleRng = new Random(seed);
        var oraclePositions = pickups.Select(p => p.InitialPos).ToList();
        foreach (var (id, _) in pickups)
        {
            int idx = oracleRng.Next(0, oraclePositions.Count);
            Assert.Equal(oraclePositions[idx], planned[id]);
            oraclePositions.RemoveAt(idx);
        }

        Assert.Equal(oracleRng.Next(), ctx.Random.Next());
    }

    [Fact]
    public void PickupRandomizerPass_RandomizeFood_MultiRefillMatchesOracle()
    {
        const int seed = 808;
        var allFood = RandomizerHelper.Food.OrderBy(f => f).ToArray();
        int foodCount = allFood.Length;
        int pickupCount = foodCount * 3 + 5; // Forces multiple refills.

        var ctx = new FakePassArchiveContext
        {
            Game = GameVersion.N100F,
            LevelName = "o001",
            Random = new Random(seed)
        };

        var pickups = new List<PickupAsset>(pickupCount);
        for (int i = 0; i < pickupCount; i++)
        {
            uint id = (uint)(0x28000 + i);
            var asset = new PickupAsset
            {
                Id = new AssetId(id),
                Name = $"FOOD_{i:D4}",
                PickupHash = (uint)allFood[i % foodCount]
            };
            ctx.AddHost(AssetHost.FromEvilHop(asset, GameVersion.N100F, Platform.GameCube));
            pickups.Add(asset);
        }

        var pass = new PickupRandomizerPass(ctx);
        Assert.True(pass.RandomizeFood());

        // Oracle
        var oracleRng = new Random(seed);
        var oracleFood = new List<PickupReference>();
        var expectedHashes = new uint[pickupCount];
        for (int i = 0; i < pickupCount; i++)
        {
            if (oracleFood.Count == 0)
                oracleFood.AddRange(RandomizerHelper.Food.OrderBy(f => f));

            int idx = oracleRng.Next(0, oracleFood.Count);
            expectedHashes[i] = (uint)oracleFood[idx];
            oracleFood.RemoveAt(idx);
        }

        for (int i = 0; i < pickupCount; i++)
            Assert.Equal(expectedHashes[i], pickups[i].PickupHash);

        Assert.Equal(oracleRng.Next(), ctx.Random.Next());
    }

    [Theory]
    [InlineData(false, false, false, 20, 901)]
    [InlineData(true, false, false, 20, 902)]
    [InlineData(false, true, false, 20, 903)]
    [InlineData(true, true, false, 20, 904)]
    [InlineData(false, false, true, 20, 905)]
    [InlineData(true, false, true, 20, 906)]
    [InlineData(false, true, true, 20, 907)]
    [InlineData(true, true, true, 20, 908)]
    [InlineData(true, false, false, 2100, 909)]
    public void BfbbVillainPass_ShuffleVilTypes_MatchesOracle_AndBatchesCommitOnce(
        bool mixModels,
        bool veryRandom,
        bool enemies,
        int count,
        int seed)
    {
        var npcPool = new[]
        {
            NpcType_BFBB.tiki_wooden_bind,
            NpcType_BFBB.tiki_lovey_dovey_bind,
            NpcType_BFBB.tiki_thunder_bind,
            NpcType_BFBB.tiki_shhhh_bind,
            NpcType_BFBB.tiki_stone_bind
        };

        var ctx = new FakePassArchiveContext
        {
            Game = GameVersion.BFBB,
            LevelName = "jf01",
            Random = new Random(seed)
        };

        // Pre-seed MINF assets so ImportNpcFile is a no-op.
        foreach (var npc in npcPool)
        {
            uint minfId = new AssetID(npc.ToString().Replace("sleepytime", "sleepy-time") + ".MINF");
            ctx.AddDummyAsset(minfId, npc + ".MINF");
        }

        var villains = new List<(VillainAsset Asset, NpcType_BFBB InitialType, uint InitialModel)>();
        for (int i = 0; i < count; i++)
        {
            var initialType = npcPool[i % npcPool.Length];
            uint initialModel = (uint)(0x50000 + i);
            var vil = new VillainAsset
            {
                Id = new AssetId((uint)(0x30000 + i)),
                Name = $"VIL_{i:D4}",
                NpcModelId = new AssetId((uint)initialType)
            };
            vil.Physical.ModelId = new AssetId(initialModel);
            ctx.AddHost(AssetHost.FromEvilHop(vil, GameVersion.BFBB, Platform.GameCube));
            villains.Add((vil, initialType, initialModel));
        }

        var chooseFrom = npcPool.ToList();
        var setTo = npcPool.ToList();

        var importService = new RandomizerHipImportService(ctx);
        var pass = new BfbbVillainPass(ctx, importService);
        Assert.True(pass.ShuffleVilTypes(chooseFrom, setTo, mixModels, veryRandom, enemies));

        // Verify batched commit: CommitAssetHost never called; CommitAssetHosts called once with all vilHosts.
        Assert.Equal(0, ctx.CommitAssetHostCallCount);
        Assert.Equal(1, ctx.CommitAssetHostsCallCount);
        Assert.Equal(count, ctx.CommittedHosts.Count);

        // Oracle
        var oracleRng = new Random(seed);
        var oracleTypes = villains.Select(v => v.InitialType).ToList();
        var oracleModels = villains.Select(v => v.InitialModel).ToList();
        var expectedTypes = new NpcType_BFBB[count];
        var expectedModels = new uint[count];

        for (int i = 0; i < count; i++)
        {
            int vilTypesIndex = oracleRng.Next(0, oracleTypes.Count);
            int modelIndex = mixModels ? oracleRng.Next(0, oracleTypes.Count) : vilTypesIndex;

            var nextType = veryRandom ? setTo[oracleRng.Next(0, setTo.Count)] : oracleTypes[vilTypesIndex];
            uint nextModelId = enemies && veryRandom
                ? BKDRHash.Calculate(nextType == NpcType_BFBB.robot_sleepytime_bind
                    ? "robot_sleepy-time_bind.MINF"
                    : nextType + ".MINF")
                : oracleModels[modelIndex];

            expectedTypes[i] = nextType;
            expectedModels[i] = nextModelId;

            oracleTypes.RemoveAt(vilTypesIndex);
            oracleModels.RemoveAt(modelIndex);
        }

        for (int i = 0; i < count; i++)
        {
            Assert.Equal((uint)expectedTypes[i], villains[i].Asset.NpcModelId.Value);
            Assert.Equal(expectedModels[i], villains[i].Asset.Physical.ModelId.Value);
        }

        Assert.Equal(oracleRng.Next(), ctx.Random.Next());
    }

    [Theory]
    [InlineData(false, 200, 1101)]
    [InlineData(true, 200, 1102)]
    public void BfbbVillainPass_ShuffleVilTypes_EnemyPool_MatchesOracle_AndDeduplicatesImportChecks(
        bool veryRandom,
        int count,
        int seed)
    {
        var npcPool = new[]
        {
            NpcType_BFBB.robot_0a_fodder_bind,
            NpcType_BFBB.ham_bind,
            NpcType_BFBB.robot_tar_bind,
            NpcType_BFBB.g_love_bind,
            NpcType_BFBB.robot_sleepytime_bind
        };

        var ctx = new FakePassArchiveContext
        {
            Game = GameVersion.BFBB,
            LevelName = "hb01",
            Random = new Random(seed)
        };

        foreach (var npc in npcPool)
        {
            string minfName = npc == NpcType_BFBB.robot_sleepytime_bind
                ? "robot_sleepy-time_bind.MINF"
                : npc + ".MINF";
            ctx.AddDummyAsset(BKDRHash.Calculate(minfName), minfName);
        }

        var villains = new List<(VillainAsset Asset, NpcType_BFBB InitialType, uint InitialModel)>(count);
        for (int i = 0; i < count; i++)
        {
            var initialType = npcPool[i % npcPool.Length];
            uint initialModel = (uint)(0x60000 + i);
            var vil = new VillainAsset
            {
                Id = new AssetId((uint)(0x31000 + i)),
                Name = $"ENEMY_{i:D4}",
                NpcModelId = new AssetId((uint)initialType)
            };
            vil.Physical.ModelId = new AssetId(initialModel);
            ctx.AddHost(AssetHost.FromEvilHop(vil, GameVersion.BFBB, Platform.GameCube));
            villains.Add((vil, initialType, initialModel));
        }

        var chooseFrom = npcPool.ToList();
        var setTo = npcPool.ToList();

        var importService = new RandomizerHipImportService(ctx);
        var pass = new BfbbVillainPass(ctx, importService);
        Assert.True(pass.ShuffleVilTypes(chooseFrom, setTo, mixModels: false, veryRandom: veryRandom, enemies: true));

        Assert.Equal(0, ctx.CommitAssetHostCallCount);
        Assert.Equal(1, ctx.CommitAssetHostsCallCount);
        Assert.Equal(count, ctx.CommittedHosts.Count);
        Assert.InRange(ctx.ContainsAssetCallCount, 1, npcPool.Length);

        var oracleRng = new Random(seed);
        var oracleTypes = villains.Select(v => v.InitialType).ToList();
        var oracleModels = villains.Select(v => v.InitialModel).ToList();
        var expectedTypes = new NpcType_BFBB[count];
        var expectedModels = new uint[count];

        for (int i = 0; i < count; i++)
        {
            int vilTypesIndex = oracleRng.Next(0, oracleTypes.Count);
            var nextType = veryRandom ? setTo[oracleRng.Next(0, setTo.Count)] : oracleTypes[vilTypesIndex];
            uint nextModelId = veryRandom
                ? BKDRHash.Calculate(nextType == NpcType_BFBB.robot_sleepytime_bind
                    ? "robot_sleepy-time_bind.MINF"
                    : nextType + ".MINF")
                : oracleModels[vilTypesIndex];

            expectedTypes[i] = nextType;
            expectedModels[i] = nextModelId;

            oracleTypes.RemoveAt(vilTypesIndex);
            oracleModels.RemoveAt(vilTypesIndex);
        }

        for (int i = 0; i < count; i++)
        {
            Assert.Equal((uint)expectedTypes[i], villains[i].Asset.NpcModelId.Value);
            Assert.Equal(expectedModels[i], villains[i].Asset.Physical.ModelId.Value);
        }

        Assert.Equal(oracleRng.Next(), ctx.Random.Next());
    }

    [Fact]
    public void BfbbVillainPass_ShuffleVilTypes_EmptyChooseFromOrNoMatchingHosts_ReturnsFalseWithoutCommit()
    {
        var ctx = new FakePassArchiveContext
        {
            Game = GameVersion.BFBB,
            LevelName = "hb01",
            Random = new Random(123)
        };

        var vil = new VillainAsset
        {
            Id = new AssetId(0x32001),
            Name = "VIL_ONLY",
            NpcModelId = new AssetId((uint)NpcType_BFBB.ham_bind)
        };
        ctx.AddHost(AssetHost.FromEvilHop(vil, GameVersion.BFBB, Platform.GameCube));

        var pass = new BfbbVillainPass(ctx, new RandomizerHipImportService(ctx));
        Assert.False(pass.ShuffleVilTypes([], [NpcType_BFBB.ham_bind], false, true, true));
        Assert.False(pass.ShuffleVilTypes([NpcType_BFBB.robot_tar_bind], [NpcType_BFBB.ham_bind], false, true, true));
        Assert.Equal(0, ctx.CommitAssetHostsCallCount);
        Assert.Equal(0, ctx.ContainsAssetCallCount);
    }

    [Theory]
    [InlineData(20, 1001)]
    [InlineData(2100, 1002)]
    public void WorldGameplayPass_ShuffleCameras_MatchesOracle(int count, int seed)
    {
        var ctx = new FakePassArchiveContext
        {
            Game = GameVersion.BFBB,
            LevelName = "bb01",
            Random = new Random(seed)
        };

        var startCam = new StaticCameraAsset
        {
            Id = new AssetId(0x40000),
            Name = "STARTCAM",
            Position = new Vector3(999f, 999f, 999f),
            Forward = new Vector3(1f, 0f, 0f),
            Up = new Vector3(0f, 1f, 0f),
            Left = new Vector3(0f, 0f, 1f),
            ViewOffset = new Vector3(0.5f, 0.5f, 0.5f)
        };
        ctx.AddHost(AssetHost.FromEvilHop(startCam, GameVersion.BFBB, Platform.GameCube));

        var freeCams = new List<(CameraAsset Asset, Vector3 Pos, Vector3 Fwd, Vector3 Up, Vector3 Left, Vector3 View)>();
        for (int i = 0; i < count; i++)
        {
            var pos = new Vector3(i, i * 2f, i * 3f);
            var fwd = new Vector3(i + 0.1f, 0f, 1f);
            var up = new Vector3(0f, i + 0.2f, 0f);
            var left = new Vector3(1f, 0f, i + 0.3f);
            var view = new Vector3(i * 0.1f, i * 0.2f, i * 0.3f);

            var cam = new StaticCameraAsset
            {
                Id = new AssetId((uint)(0x40001 + i)),
                Name = $"CAM_{i:D4}",
                Position = pos,
                Forward = fwd,
                Up = up,
                Left = left,
                ViewOffset = view
            };
            ctx.AddHost(AssetHost.FromEvilHop(cam, GameVersion.BFBB, Platform.GameCube));
            freeCams.Add((cam, pos, fwd, up, left, view));
        }

        var pass = new WorldGameplayPass(ctx);
        Assert.True(pass.ShuffleCameras());

        // STARTCAM untouched.
        Assert.Equal(new Vector3(999f, 999f, 999f), startCam.Position);

        var oracleRng = new Random(seed);
        var oraclePos = freeCams.Select(c => c.Pos).ToList();
        var oracleAngles = freeCams.Select(c => (c.Fwd, c.Up, c.Left, c.View)).ToList();

        for (int i = 0; i < count; i++)
        {
            int idx1 = oracleRng.Next(0, oraclePos.Count);
            int idx2 = oracleRng.Next(0, oracleAngles.Count);

            Assert.Equal(oraclePos[idx1], freeCams[i].Asset.Position);
            Assert.Equal(oracleAngles[idx2].Fwd, freeCams[i].Asset.Forward);
            Assert.Equal(oracleAngles[idx2].Up, freeCams[i].Asset.Up);
            Assert.Equal(oracleAngles[idx2].Left, freeCams[i].Asset.Left);
            Assert.Equal(oracleAngles[idx2].View, freeCams[i].Asset.ViewOffset);

            oraclePos.RemoveAt(idx1);
            oracleAngles.RemoveAt(idx2);
        }

        Assert.Equal(oracleRng.Next(), ctx.Random.Next());
    }

    [Theory]
    [InlineData(25, 1101)]
    [InlineData(2100, 1102)]
    public void PositionAssetPass_ShufflePositionAssets_MatchesOracle(int count, int seed)
    {
        var ctx = new FakePassArchiveContext
        {
            Game = GameVersion.TSSM,
            LevelName = "bb01",
            Random = new Random(seed)
        };

        var pointers = new List<(PointerDynamicAsset Asset, Vector3 InitialPos)>();
        for (int i = 0; i < count; i++)
        {
            var pos = new Vector3(i * 2f, i * -0.5f, i * 4f);
            var ptr = new PointerDynamicAsset
            {
                Id = new AssetId((uint)(0x60000 + i)),
                Name = $"PTR_{i:D4}",
                Position = pos
            };
            ctx.AddHost(AssetHost.FromEvilHop(ptr, GameVersion.TSSM, Platform.GameCube));
            pointers.Add((ptr, pos));
        }

        var pass = new PositionAssetPass(ctx);
        Assert.True(pass.ShufflePositionAssets(markers: false, pointers: true, teleBox: false));

        var oracleRng = new Random(seed);
        var oraclePos = pointers.Select(p => p.InitialPos).ToList();

        for (int i = 0; i < count; i++)
        {
            int idx = oracleRng.Next(0, oraclePos.Count);
            Assert.Equal(oraclePos[idx], pointers[i].Asset.Position);
            oraclePos.RemoveAt(idx);
        }

        Assert.Equal(oracleRng.Next(), ctx.Random.Next());
    }

    [Theory]
    [InlineData(20, 1201)]
    [InlineData(600, 1202)]
    public void EntityTransformPass_ShuffleRingScales_MatchesOracle(int count, int seed)
    {
        var ctx = new FakePassArchiveContext
        {
            Game = GameVersion.TSSM,
            LevelName = "bb01",
            Random = new Random(seed)
        };

        var settings = new RandomizerSettings
        {
            ringScaleMin = 0.5f,
            ringScaleMax = 2.0f
        };

        var rings = new List<(AssetHost Host, RingDynamicAsset Asset, Vector3 InitialScale, float InitialRadius)>();
        for (int i = 0; i < count; i++)
        {
            var initialScale = new Vector3(1f + i * 0.01f, 1f + i * 0.02f, 1f + i * 0.03f);
            float initialRadius = 2.5f + i * 0.1f;
            var ring = new RingDynamicAsset
            {
                Id = new AssetId((uint)(0x70000 + i)),
                Name = $"RING_{i:D4}"
            };
            ring.Physical.Scale = initialScale;
            ring.Physical.Radius = initialRadius;
            var host = AssetHost.FromEvilHop(ring, GameVersion.TSSM, Platform.GameCube);
            ctx.AddHost(host);
            rings.Add((host, ring, initialScale, initialRadius));
        }

        var pass = new EntityTransformPass(ctx);
        Assert.True(pass.ShuffleRingScales(settings));

        var oracleRng = new Random(seed);
        var oracleRings = Enumerable.Range(0, count).ToList();
        var expectedScales = new Vector3[count];
        var expectedRadii = new float[count];
        var expectedCommitOrder = new List<uint>(count);

        while (oracleRings.Count > 0)
        {
            int index = oracleRng.Next(0, oracleRings.Count);
            float scale = RandomizerEvilHopHelpers.NextRandomFloat(oracleRng, settings.ringScaleMin, settings.ringScaleMax);

            int ringIdx = oracleRings[index];
            expectedScales[ringIdx] = rings[ringIdx].InitialScale * scale;
            expectedRadii[ringIdx] = rings[ringIdx].InitialRadius * (2f * scale);
            expectedCommitOrder.Add(rings[ringIdx].Host.AssetID);
            oracleRings.RemoveAt(index);
        }

        for (int i = 0; i < count; i++)
        {
            Assert.Equal(expectedScales[i], rings[i].Asset.Physical.Scale);
            Assert.Equal(expectedRadii[i], rings[i].Asset.Physical.Radius);
        }

        Assert.Equal(expectedCommitOrder, ctx.CommittedHosts.Select(h => h.AssetID).ToList());
        Assert.Equal(oracleRng.Next(), ctx.Random.Next());
    }

    [Theory]
    [InlineData(20, 1301)]
    [InlineData(2100, 1302)]
    public void EntityTransformPass_ShuffleFloatingBlocks_MatchesOracle(int count, int seed)
    {
        var ctx = new FakePassArchiveContext
        {
            Game = GameVersion.TSSM,
            LevelName = "fb01",
            Random = new Random(seed)
        };

        var platforms = new List<(PlatformAsset Asset, Vector3 InitialPos)>();
        for (int i = 0; i < count; i++)
        {
            var pos = new Vector3(i * 10f, i * 2f, i * -5f);
            var plat = new PlatformAsset
            {
                Id = new AssetId((uint)(0x80000 + i)),
                Name = $"FB_BLOCK_{i:D4}",
                Position = pos
            };
            ctx.AddHost(AssetHost.FromEvilHop(plat, GameVersion.TSSM, Platform.GameCube));
            platforms.Add((plat, pos));
        }

        // Add a driven SimpleObject attached to platform 0.
        var drivenInitialPos = new Vector3(1f, 2f, 3f);
        var driven = new SimpleObjectAsset
        {
            Id = new AssetId(0x89000),
            Name = "DRIVEN_SIMP",
            Position = drivenInitialPos
        };
        driven.Links.Add(new EvilLink
        {
            SourceEvent = (short)TSSMEvent.SceneBegin,
            DestinationEvent = (short)TSSMEvent.Drivenby,
            DestinationAssetId = new AssetId(0x80000)
        });
        ctx.AddHost(AssetHost.FromEvilHop(driven, GameVersion.TSSM, Platform.GameCube));

        var pass = new EntityTransformPass(ctx);
        Assert.True(pass.ShuffleFloatingBlocks());

        var oracleRng = new Random(seed);
        var oraclePos = platforms.Select(p => p.InitialPos).ToList();
        Vector3 expectedDrivenPos = drivenInitialPos;

        for (int i = 0; i < count; i++)
        {
            int idx = oracleRng.Next(0, oraclePos.Count);
            Vector3 target = oraclePos[idx];
            if (i == 0)
                expectedDrivenPos += target - platforms[0].InitialPos;

            Assert.Equal(target, platforms[i].Asset.Position);
            oraclePos.RemoveAt(idx);
        }

        Assert.Equal(expectedDrivenPos, driven.Position);
        Assert.Equal(oracleRng.Next(), ctx.Random.Next());
    }

    #endregion

    #region Headless Release microbenchmarks (no wall-clock CI assertions)

    [Fact]
    [Trait("Category", "Benchmark")]
    public void Benchmark_AdaptiveIndexedRemovalPool_VsListRemoveAt()
    {
        RunVector3Benchmark(500, warmupTrials: 5, measuredTrials: 15);
        RunVector3Benchmark(2000, warmupTrials: 5, measuredTrials: 15);
        RunTextureBenchmark(5000, warmupTrials: 3, measuredTrials: 9);
        RunVector3Benchmark(10000, warmupTrials: 3, measuredTrials: 9);
    }

    private void RunVector3Benchmark(int count, int warmupTrials, int measuredTrials)
    {
        var template = Enumerable.Range(0, count).Select(i => new Vector3(i, i * 2f, i * 3f)).ToArray();

        var listResult = RunBench(
            setup: () => (List: new List<Vector3>(template), Rng: new Random(42)),
            action: state =>
            {
                Vector3 acc = default;
                while (state.List.Count > 0)
                {
                    int idx = state.Rng.Next(0, state.List.Count);
                    acc += state.List[idx];
                    state.List.RemoveAt(idx);
                }
                GC.KeepAlive(acc);
            },
            warmupTrials,
            measuredTrials);

        var poolResult = RunBench(
            setup: () => (Items: (Vector3[])template.Clone(), Rng: new Random(42)),
            action: state =>
            {
                var pool = new IndexedRemovalPool<Vector3>(state.Items);
                Vector3 acc = default;
                while (pool.RemainingCount > 0)
                {
                    int idx = state.Rng.Next(0, pool.RemainingCount);
                    acc += pool.TakeAt(idx);
                }
                GC.KeepAlive(acc);
            },
            warmupTrials,
            measuredTrials);

        double speedup = listResult.MedianMs / Math.Max(poolResult.MedianMs, 1e-6);
        output.WriteLine(
            $"[Vector3 N={count}] List.RemoveAt: median={listResult.MedianMs:F3} ms ({listResult.MedianBytes} B) | " +
            $"IndexedRemovalPool (Fenwick={count > IndexedRemovalPool<Vector3>.FenwickThreshold}): median={poolResult.MedianMs:F3} ms ({poolResult.MedianBytes} B) | " +
            $"speedup={speedup:F2}x");
    }

    private void RunTextureBenchmark(int count, int warmupTrials, int measuredTrials)
    {
        var template = Enumerable.Range(0, count).Select(i => new byte[] { (byte)(i & 0xFF), (byte)(i >> 8) }).ToArray();

        var listResult = RunBench(
            setup: () => (List: new List<byte[]>(template), Rng: new Random(42)),
            action: state =>
            {
                int acc = 0;
                while (state.List.Count > 0)
                {
                    int idx = state.Rng.Next(0, state.List.Count);
                    acc += state.List[idx][0];
                    state.List.RemoveAt(idx);
                }
                GC.KeepAlive(acc);
            },
            warmupTrials,
            measuredTrials);

        var poolResult = RunBench(
            setup: () => (Items: (byte[][])template.Clone(), Rng: new Random(42)),
            action: state =>
            {
                var pool = new IndexedRemovalPool<byte[]>(state.Items);
                int acc = 0;
                while (pool.RemainingCount > 0)
                {
                    int idx = state.Rng.Next(0, pool.RemainingCount);
                    acc += pool.TakeAt(idx)[0];
                }
                GC.KeepAlive(acc);
            },
            warmupTrials,
            measuredTrials);

        double speedup = listResult.MedianMs / Math.Max(poolResult.MedianMs, 1e-6);
        output.WriteLine(
            $"[Texture byte[] N={count}] List.RemoveAt: median={listResult.MedianMs:F3} ms ({listResult.MedianBytes} B) | " +
            $"IndexedRemovalPool (Fenwick={count > IndexedRemovalPool<byte[]>.FenwickThreshold}): median={poolResult.MedianMs:F3} ms ({poolResult.MedianBytes} B) | " +
            $"speedup={speedup:F2}x");
    }

    #endregion

    #region Helpers and Fake IRandomizerArchiveContext

    private static long MeasureMinConstructionBytes<T>(Func<T> factory)
    {
        long minBytes = long.MaxValue;
        for (int trial = 0; trial < 8; trial++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var instance = factory();
            long after = GC.GetAllocatedBytesForCurrentThread();
            GC.KeepAlive(instance);

            long delta = after - before;
            if (delta < minBytes)
                minBytes = delta;
        }
        return minBytes;
    }

    private static (double MedianMs, long MedianBytes) RunBench<T>(
        Func<T> setup,
        Action<T> action,
        int warmupTrials,
        int measuredTrials)
    {
        for (int i = 0; i < warmupTrials; i++)
            action(setup());

        var timesMs = new double[measuredTrials];
        var allocBytes = new long[measuredTrials];

        for (int i = 0; i < measuredTrials; i++)
        {
            var state = setup();
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            action(state);
            sw.Stop();
            long afterBytes = GC.GetAllocatedBytesForCurrentThread();

            timesMs[i] = sw.Elapsed.TotalMilliseconds;
            allocBytes[i] = afterBytes - beforeBytes;
        }

        Array.Sort(timesMs);
        Array.Sort(allocBytes);

        return (timesMs[measuredTrials / 2], allocBytes[measuredTrials / 2]);
    }

    private sealed class FakePassArchiveContext : IRandomizerArchiveContext
    {
        private readonly List<AssetHost> hostList = new();
        private readonly Dictionary<uint, AssetHost> hostsById = new();
        private readonly Dictionary<uint, byte[]> payloads = new();

        public List<AssetHost> CommittedHosts { get; } = new();
        public int CommitAssetHostCallCount { get; private set; }
        public int CommitAssetHostsCallCount { get; private set; }
        public int ContainsAssetCallCount { get; private set; }

        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public string LevelName { get; set; } = "bb01";
        public string CurrentFilePath { get; set; } = "/fake/bb01.hip";
        public string EditorFilesFolder { get; set; } = "/fake/editor_files";
        public Random Random { get; set; } = new Random(42);

        public void AddHost(AssetHost host)
        {
            hostsById[host.AssetID] = host;
            hostList.Add(host);
        }

        public void AddTextureHost(uint assetId, string name, byte[] payload)
        {
            var asset = new AssetWithData(name, AssetType.Texture, payload) { assetID = assetId };
            var host = AssetHost.FromLegacy(asset, Platform);
            AddHost(host);
            payloads[assetId] = payload;
        }

        public void AddDummyAsset(uint assetId, string name)
        {
            var asset = new AssetGeneric(name, AssetType.ModelInfo, []) { assetID = assetId };
            var host = AssetHost.FromLegacy(asset, Platform);
            AddHost(host);
        }

        public byte[] GetPayload(uint assetId) => payloads[assetId];

        public bool TryGetRemovableAssetIds(string hipFileName, out uint[] assetIds)
        {
            assetIds = null;
            return false;
        }

        public bool ContainsAsset(uint assetId)
        {
            ContainsAssetCallCount++;
            return hostsById.ContainsKey(assetId);
        }
        public bool ContainsAssetWithType(AssetType assetType) => hostList.Any(h => h.AssetType == assetType);
        public bool ContainsAssetWithType(AssetKind kind) => hostList.Any(h => h.AssetKind == kind);
        public AssetHost GetAssetHost(uint assetId) => hostsById[assetId];
        public IReadOnlyList<AssetHost> GetAssetHosts() => hostList;
        public IEnumerable<AssetHost> RawHosts => hostList;
        public IReadOnlyList<AssetHost> FindWhoTargetsHosts(uint assetId) => [];
        public bool TryGetHost(uint assetId, out AssetHost host) => hostsById.TryGetValue(assetId, out host);

        public bool TryGetEvilHopHost<T>(uint assetId, out AssetHost host, out T evilAsset) where T : EvilAsset
        {
            if (hostsById.TryGetValue(assetId, out var existing) && existing.TryGetEvilHopAsset(out evilAsset))
            {
                host = existing;
                return true;
            }
            host = null;
            evilAsset = null;
            return false;
        }

        public List<AssetHost> GetHostsByType(AssetType assetType) =>
            hostList.Where(h => h.AssetType == assetType).ToList();

        public List<AssetHost> GetHostsByKind(AssetKind kind) =>
            hostList.Where(h => h.AssetKind == kind).ToList();

        public List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes) =>
            hostList.Where(h => Array.IndexOf(assetTypes, h.AssetType) >= 0).ToList();

        public List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate) =>
            hostList.Where(predicate).ToList();

        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>();
            foreach (var host in hostList)
            {
                if (host.AssetType == assetType && host.IsEvilHopBacked && host.TryGetEvilHopAsset(out T evil))
                    result.Add((host, evil));
            }
            return result;
        }

        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>();
            foreach (var host in hostList)
            {
                if (host.AssetKind == kind && host.IsEvilHopBacked && host.TryGetEvilHopAsset(out T evil))
                    result.Add((host, evil));
            }
            return result;
        }

        public void CommitAssetHost(AssetHost host)
        {
            CommitAssetHostCallCount++;
            CommittedHosts.Add(host);
        }

        public void CommitAssetHosts(IEnumerable<AssetHost> committed)
        {
            CommitAssetHostsCallCount++;
            foreach (var h in committed)
                CommittedHosts.Add(h);
        }

        public void RemoveAsset(uint assetId)
        {
            if (hostsById.Remove(assetId, out var host))
                hostList.Remove(host);
        }

        public void RemoveIfContains(uint assetId) => RemoveAsset(assetId);

        public AssetHost AddNewAssetHost(AssetHost host, int layerIndex = -1)
        {
            AddHost(host);
            return host;
        }

        public int GetLayerFromAssetID(uint assetId) => 0;

        public AssetHost PlaceTemplateHost(AssetTemplate template, string assetName = null, Vector3 position = default) =>
            throw new NotImplementedException();

        public AssetHost DuplicateHost(AssetHost host) => host;

        public bool TryGetPayloadData(AssetHost host, out byte[] data) =>
            payloads.TryGetValue(host.AssetID, out data);

        public bool SetPayloadData(AssetHost host, byte[] data)
        {
            payloads[host.AssetID] = data;
            return true;
        }

        public IEnumerable<uint> ImportHipFile(string hipFileName, bool overwrite = true) => [];
    }

    #endregion
}
