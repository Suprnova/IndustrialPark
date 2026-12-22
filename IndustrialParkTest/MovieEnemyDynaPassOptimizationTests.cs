using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class MovieEnemyDynaPassOptimizationTests
{
    private static readonly EnemyStandardType[] AllStandardEnemyTypes =
    [
        EnemyStandardType.flinger_v1_bind,
        EnemyStandardType.flinger_v2_bind,
        EnemyStandardType.flinger_v3_bind,
        EnemyStandardType.fogger_de_bind,
        EnemyStandardType.fogger_gg_bind,
        EnemyStandardType.fogger_jk_bind,
        EnemyStandardType.fogger_pt_bind,
        EnemyStandardType.fogger_tr_bind,
        EnemyStandardType.fogger_tt_bind,
        EnemyStandardType.fogger_v1_bind,
        EnemyStandardType.fogger_v2_bind,
        EnemyStandardType.fogger_v3_bind,
        EnemyStandardType.mervyn_v3_bind,
        EnemyStandardType.minimerv_v1_bind,
        EnemyStandardType.popper_v1_bind,
        EnemyStandardType.popper_v3_bind,
        EnemyStandardType.slammer_v1_bind,
        EnemyStandardType.slammer_des_bind,
        EnemyStandardType.slammer_v3_bind,
        EnemyStandardType.spinner_v1_bind,
        EnemyStandardType.spinner_v2_bind,
        EnemyStandardType.spinner_v3_bind
    ];

    private static readonly EnemySupplyCrateType[] AllSupplyCrateTypes =
    [
        EnemySupplyCrateType.crate_wood_bind,
        EnemySupplyCrateType.crate_hover_bind,
        EnemySupplyCrateType.crate_explode_bind,
        EnemySupplyCrateType.crate_shrink_bind,
        EnemySupplyCrateType.crate_steel_bind
    ];

    private readonly ITestOutputHelper output;

    public MovieEnemyDynaPassOptimizationTests(ITestOutputHelper output)
    {
        this.output = output;
    }

    #region Deterministic shuffle parity tests

    [Theory]
    [InlineData(0, 42, false)]
    [InlineData(1, 42, false)]
    [InlineData(16, 101, false)]
    [InlineData(2048, 2026, false)]
    [InlineData(2049, 2026, false)]
    [InlineData(5000, 7777, false)]
    [InlineData(0, 42, true)]
    [InlineData(1, 42, true)]
    [InlineData(16, 101, true)]
    [InlineData(2049, 2026, true)]
    [InlineData(5000, 7777, true)]
    public void ShuffleEnemyDynaTypes_MatchesLegacyListRemoveAtOracleExactly_EvilHopHosts(
        int hostCount,
        int seed,
        bool veryRandom)
    {
        var chooseFrom = new List<EnemyStandardType>(AllStandardEnemyTypes);
        var setTo = BuildWeightedEnemyList();

        var initialTypes = new EnemyStandardType[hostCount];
        for (int i = 0; i < hostCount; i++)
            initialTypes[i] = AllStandardEnemyTypes[i % AllStandardEnemyTypes.Length];

        var (expectedChanged, expectedTypes, expectedNextRng, expectedImportOrder) =
            RunEnemyShuffleOracle(initialTypes, chooseFrom, setTo, veryRandom, seed);

        var ctx = new CountingMovieArchiveContext { Random = new Random(seed) };
        ctx.SeedAllEnemyMinfs();
        var assets = new List<EnemySBStandardDynamicAsset>(hostCount);
        for (int i = 0; i < hostCount; i++)
        {
            var asset = CreateEvilEnemy((uint)(i + 1), $"ENEMY_{i:D5}", initialTypes[i]);
            assets.Add(asset);
            ctx.AddEvilEnemyHost(asset);
        }

        var pass = new MovieEnemyDynaPass(ctx, new RandomizerHipImportService(ctx));
        bool actualChanged = pass.ShuffleEnemyDynaTypes(chooseFrom, setTo, veryRandom);

        Assert.Equal(expectedChanged, actualChanged);
        Assert.Equal(expectedNextRng, ctx.Random.Next());
        Assert.Equal(hostCount, ctx.CommittedHosts.Count);

        for (int i = 0; i < hostCount; i++)
        {
            Assert.Equal((uint)expectedTypes[i], assets[i].Physical.ModelId.Value);
            if (veryRandom)
            {
                Assert.Equal((byte)12, assets[i].Physical.EnemyFlags);
                Assert.Equal(0u, assets[i].Physical.Unknown1);
                Assert.Equal(0u, assets[i].Physical.Unknown2);
                Assert.Equal(0u, assets[i].Physical.Unknown3);
                Assert.Equal(0u, assets[i].Physical.Unknown4);
            }
            else
            {
                Assert.Equal((byte)7, assets[i].Physical.EnemyFlags);
                Assert.Equal(11u, assets[i].Physical.Unknown1);
                Assert.Equal(22u, assets[i].Physical.Unknown2);
                Assert.Equal(33u, assets[i].Physical.Unknown3);
                Assert.Equal(44u, assets[i].Physical.Unknown4);
            }
        }

        // Verify ContainsAsset lookup order matches exact first-seen distinct type order.
        var expectedMinfIds = expectedImportOrder.Select(t => (uint)new AssetID(t.ToString() + ".MINF")).ToList();
        Assert.Equal(expectedMinfIds, ctx.DistinctContainsAssetOrder);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShuffleEnemyDynaTypes_MatchesOracle_MixedEvilHopAndLegacyHosts_WithPartialFilter(bool veryRandom)
    {
        const int hostCount = 240;
        const int seed = 314159;

        // Only allow even-indexed enemy types; odd-indexed hosts must remain untouched.
        var chooseFrom = new List<EnemyStandardType>();
        for (int i = 0; i < AllStandardEnemyTypes.Length; i += 2)
            chooseFrom.Add(AllStandardEnemyTypes[i]);

        // Include duplicate entries in chooseFrom to ensure deduplication has no semantic effect.
        chooseFrom.Add(AllStandardEnemyTypes[0]);
        chooseFrom.Add(AllStandardEnemyTypes[2]);

        var setTo = BuildWeightedEnemyList();
        var initialTypes = new EnemyStandardType[hostCount];
        for (int i = 0; i < hostCount; i++)
            initialTypes[i] = AllStandardEnemyTypes[i % AllStandardEnemyTypes.Length];

        var (expectedChanged, expectedTypes, expectedNextRng, _) =
            RunEnemyShuffleOracle(initialTypes, chooseFrom, setTo, veryRandom, seed);

        var ctx = new CountingMovieArchiveContext { Random = new Random(seed) };
        ctx.SeedAllEnemyMinfs();

        var evilByIndex = new Dictionary<int, EnemySBStandardDynamicAsset>();
        var legacyByIndex = new Dictionary<int, DynaEnemyStandard>();

        for (int i = 0; i < hostCount; i++)
        {
            if (i % 2 == 0)
            {
                var evil = CreateEvilEnemy((uint)(i + 1), $"EVIL_ENEMY_{i:D4}", initialTypes[i]);
                evilByIndex[i] = evil;
                ctx.AddEvilEnemyHost(evil);
            }
            else
            {
                var legacy = CreateLegacyEnemy((uint)(i + 1), $"LEG_ENEMY_{i:D4}", initialTypes[i]);
                legacyByIndex[i] = legacy;
                ctx.AddLegacyHost(legacy);
            }
        }

        var pass = new MovieEnemyDynaPass(ctx, new RandomizerHipImportService(ctx));
        bool actualChanged = pass.ShuffleEnemyDynaTypes(chooseFrom, setTo, veryRandom);

        Assert.Equal(expectedChanged, actualChanged);
        Assert.Equal(expectedNextRng, ctx.Random.Next());

        var chooseFromSet = new HashSet<EnemyStandardType>(chooseFrom);
        int expectedCommitted = initialTypes.Count(chooseFromSet.Contains);
        Assert.Equal(expectedCommitted, ctx.CommittedHosts.Count);

        for (int i = 0; i < hostCount; i++)
        {
            bool eligible = chooseFromSet.Contains(initialTypes[i]);
            if (evilByIndex.TryGetValue(i, out var evil))
            {
                Assert.Equal((uint)expectedTypes[i], evil.Physical.ModelId.Value);
                if (eligible && veryRandom)
                {
                    Assert.Equal((byte)12, evil.Physical.EnemyFlags);
                    Assert.Equal(0u, evil.Physical.Unknown1);
                }
                else
                {
                    Assert.Equal((byte)7, evil.Physical.EnemyFlags);
                    Assert.Equal(11u, evil.Physical.Unknown1);
                }
            }
            else
            {
                var legacy = legacyByIndex[i];
                Assert.Equal(expectedTypes[i], legacy.EnemyType);
                if (eligible && veryRandom)
                {
                    Assert.Equal(12u, legacy.EnemyFlags.FlagValueInt);
                    Assert.Equal(0u, (uint)legacy.Unknown5C);
                    Assert.Equal(0u, (uint)legacy.Unknown60);
                    Assert.Equal(0u, (uint)legacy.Unknown64);
                    Assert.Equal(0u, (uint)legacy.Unknown68);
                }
                else
                {
                    Assert.Equal(7u, legacy.EnemyFlags.FlagValueInt);
                    Assert.Equal(11u, (uint)legacy.Unknown5C);
                    Assert.Equal(22u, (uint)legacy.Unknown60);
                    Assert.Equal(33u, (uint)legacy.Unknown64);
                    Assert.Equal(44u, (uint)legacy.Unknown68);
                }
            }
        }
    }

    [Fact]
    public void ShuffleBoxDynaTypes_MatchesOracleAndDeduplicatesImports()
    {
        const int hostCount = 500;
        const int seed = 55555;

        var chooseFrom = new List<EnemySupplyCrateType>
        {
            EnemySupplyCrateType.crate_wood_bind,
            EnemySupplyCrateType.crate_hover_bind,
            EnemySupplyCrateType.crate_explode_bind
        };
        var setTo = new List<EnemySupplyCrateType>(AllSupplyCrateTypes);

        var ctx = new CountingMovieArchiveContext { Random = new Random(seed) };
        ctx.SeedAllCrateMinfs();

        var crates = new List<EnemySBSupplyCrateDynamicAsset>(hostCount);
        var initialTypes = new EnemySupplyCrateType[hostCount];
        for (int i = 0; i < hostCount; i++)
        {
            initialTypes[i] = AllSupplyCrateTypes[i % AllSupplyCrateTypes.Length];
            var crate = new EnemySBSupplyCrateDynamicAsset { Id = new AssetId((uint)(i + 1)), Name = $"CRATE_{i:D4}" };
            crate.Physical.ModelId = new AssetId((uint)initialTypes[i]);
            crates.Add(crate);
            ctx.AddEvilCrateHost(crate);
        }

        // Compute oracle result
        var oracleRng = new Random(seed);
        var expectedTypes = (EnemySupplyCrateType[])initialTypes.Clone();
        var expectedImportOrder = new List<EnemySupplyCrateType>();
        var seenImports = new HashSet<EnemySupplyCrateType>();
        int expectedMatched = 0;
        for (int i = 0; i < hostCount; i++)
        {
            if (!chooseFrom.Contains(initialTypes[i]))
                continue;

            expectedMatched++;
            var nextType = setTo[oracleRng.Next(0, setTo.Count)];
            expectedTypes[i] = nextType;
            if (seenImports.Add(nextType))
                expectedImportOrder.Add(nextType);
        }

        var pass = new MovieEnemyDynaPass(ctx, new RandomizerHipImportService(ctx));
        bool changed = pass.ShuffleBoxDynaTypes(chooseFrom, setTo);

        Assert.True(changed);
        Assert.Equal(oracleRng.Next(), ctx.Random.Next());
        Assert.Equal(expectedMatched, ctx.CommittedHosts.Count);
        for (int i = 0; i < hostCount; i++)
            Assert.Equal((uint)expectedTypes[i], crates[i].Physical.ModelId.Value);

        // At most 5 crate types checked despite 300 matched crate hosts.
        Assert.Equal(expectedImportOrder.Count, ctx.ContainsAssetCallCount);
        Assert.True(ctx.ContainsAssetCallCount <= AllSupplyCrateTypes.Length);
    }

    #endregion

    #region Filter & edge cases

    [Fact]
    public void ShuffleEnemyDynaTypes_EdgeCases_ReturnFalseAndDoNotConsumeRngOrImport()
    {
        var allTypes = new List<EnemyStandardType>(AllStandardEnemyTypes);

        // 1. Empty setTo
        var ctx1 = new CountingMovieArchiveContext { Random = new Random(123) };
        ctx1.AddEvilEnemyHost(CreateEvilEnemy(1, "E1", EnemyStandardType.fogger_de_bind));
        var pass1 = new MovieEnemyDynaPass(ctx1, new RandomizerHipImportService(ctx1));
        Assert.False(pass1.ShuffleEnemyDynaTypes(allTypes, new List<EnemyStandardType>(), veryRandom: false));
        Assert.Equal(new Random(123).Next(), ctx1.Random.Next());
        Assert.Equal(0, ctx1.ContainsAssetCallCount);
        Assert.Empty(ctx1.CommittedHosts);

        // 2. Empty chooseFrom
        var ctx2 = new CountingMovieArchiveContext { Random = new Random(123) };
        ctx2.AddEvilEnemyHost(CreateEvilEnemy(1, "E1", EnemyStandardType.fogger_de_bind));
        var pass2 = new MovieEnemyDynaPass(ctx2, new RandomizerHipImportService(ctx2));
        Assert.False(pass2.ShuffleEnemyDynaTypes(new List<EnemyStandardType>(), allTypes, veryRandom: false));
        Assert.Equal(new Random(123).Next(), ctx2.Random.Next());
        Assert.Equal(0, ctx2.ContainsAssetCallCount);
        Assert.Empty(ctx2.CommittedHosts);

        // 3. No matching hosts (disjoint chooseFrom)
        var ctx3 = new CountingMovieArchiveContext { Random = new Random(123) };
        ctx3.AddEvilEnemyHost(CreateEvilEnemy(1, "E1", EnemyStandardType.fogger_de_bind));
        var pass3 = new MovieEnemyDynaPass(ctx3, new RandomizerHipImportService(ctx3));
        Assert.False(pass3.ShuffleEnemyDynaTypes([EnemyStandardType.mervyn_v3_bind], allTypes, veryRandom: true));
        Assert.Equal(new Random(123).Next(), ctx3.Random.Next());
        Assert.Equal(0, ctx3.ContainsAssetCallCount);
        Assert.Empty(ctx3.CommittedHosts);

        // 4. Empty archive
        var ctx4 = new CountingMovieArchiveContext { Random = new Random(123) };
        var pass4 = new MovieEnemyDynaPass(ctx4, new RandomizerHipImportService(ctx4));
        Assert.False(pass4.ShuffleEnemyDynaTypes(allTypes, allTypes, veryRandom: false));
        Assert.Equal(new Random(123).Next(), ctx4.Random.Next());
        Assert.Equal(0, ctx4.ContainsAssetCallCount);
        Assert.Empty(ctx4.CommittedHosts);
    }

    #endregion

    #region Import deduplication and allocation invariants

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShuffleEnemyDynaTypes_DeduplicatesImportChecksAndImports_At5000Hosts(bool veryRandom)
    {
        const int hostCount = 5000;
        const int seed = 202604;

        var chooseFrom = new List<EnemyStandardType>(AllStandardEnemyTypes);
        var setTo = BuildWeightedEnemyList();

        // Case A: All MINFs already present -> ContainsAsset called once per distinct selected type, 0 ImportHipFile calls.
        var presentCtx = new CountingMovieArchiveContext { Random = new Random(seed) };
        presentCtx.SeedAllEnemyMinfs();
        for (int i = 0; i < hostCount; i++)
            presentCtx.AddEvilEnemyHost(CreateEvilEnemy((uint)(i + 1), $"E_{i:D5}", AllStandardEnemyTypes[i % AllStandardEnemyTypes.Length]));

        var presentPass = new MovieEnemyDynaPass(presentCtx, new RandomizerHipImportService(presentCtx));
        Assert.True(presentPass.ShuffleEnemyDynaTypes(chooseFrom, setTo, veryRandom));

        Assert.InRange(presentCtx.ContainsAssetCallCount, 1, AllStandardEnemyTypes.Length);
        Assert.Empty(presentCtx.ImportedHipFiles);

        // Case B: MINFs absent -> each distinct selected type triggers ContainsAsset once and ImportHipFile once, in exact first-seen order.
        var absentCtx = new CountingMovieArchiveContext { Random = new Random(seed) };
        for (int i = 0; i < hostCount; i++)
            absentCtx.AddEvilEnemyHost(CreateEvilEnemy((uint)(i + 1), $"E_{i:D5}", AllStandardEnemyTypes[i % AllStandardEnemyTypes.Length]));

        var absentPass = new MovieEnemyDynaPass(absentCtx, new RandomizerHipImportService(absentCtx));
        Assert.True(absentPass.ShuffleEnemyDynaTypes(chooseFrom, setTo, veryRandom));

        Assert.InRange(absentCtx.ContainsAssetCallCount, 1, AllStandardEnemyTypes.Length);
        Assert.Equal(absentCtx.ContainsAssetCallCount, absentCtx.ImportedHipFiles.Count);
        Assert.Equal(absentCtx.ImportedHipFiles.Count, new HashSet<string>(absentCtx.ImportedHipFiles, StringComparer.OrdinalIgnoreCase).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShuffleEnemyDynaTypes_5000Hosts_MaintainsBoundedAllocations(bool veryRandom)
    {
        const int hostCount = 5000;
        var chooseFrom = new List<EnemyStandardType>(AllStandardEnemyTypes);
        var setTo = BuildWeightedEnemyList();

        // Warmup JIT and type initializers before measuring allocations.
        for (int w = 0; w < 5; w++)
        {
            var warmCtx = BuildSeededEnemyContext(hostCount, seed: 100 + w);
            new MovieEnemyDynaPass(warmCtx, new RandomizerHipImportService(warmCtx))
                .ShuffleEnemyDynaTypes(chooseFrom, setTo, veryRandom);
        }

        const int trials = 5;
        long minAllocated = long.MaxValue;
        for (int t = 0; t < trials; t++)
        {
            var ctx = BuildSeededEnemyContext(hostCount, seed: 500 + t);
            var pass = new MovieEnemyDynaPass(ctx, new RandomizerHipImportService(ctx));

            long before = GC.GetAllocatedBytesForCurrentThread();
            bool changed = pass.ShuffleEnemyDynaTypes(chooseFrom, setTo, veryRandom);
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.True(changed);
            long allocated = after - before;
            if (allocated < minAllocated)
                minAllocated = allocated;
        }

        output.WriteLine($"ShuffleEnemyDynaTypes(5000 hosts, veryRandom={veryRandom}) min allocated: {minAllocated:N0} B");

        // Pre-fix allocated ~673 KB at 5,000 hosts (5,000 string concats + LINQ + un-sized lists).
        // Post-fix allocates only: GetHostsByKind list (~40 KB) + enemyHosts (~40 KB) + committed (~40 KB)
        // + optional altTypes (~20 KB) + Fenwick tree (~20 KB) + tiny HashSets (~2 KB) <= ~250 KB.
        Assert.True(
            minAllocated < 260_000,
            $"Expected ShuffleEnemyDynaTypes(5000 hosts, veryRandom={veryRandom}) to allocate < 260,000 bytes, got {minAllocated:N0} bytes.");
    }

    [Fact(Skip = "Opt-in headless microbenchmark; remove Skip to run locally when profiling.")]
    public void Benchmark_ShuffleEnemyDynaTypes_5000Hosts()
    {
        const int hostCount = 5000;
        var chooseFrom = new List<EnemyStandardType>(AllStandardEnemyTypes);
        var setTo = BuildWeightedEnemyList();

        var nonVeryRandom = MeasureMedian(
            warmupTrials: 35,
            measuredTrials: 15,
            setup: () =>
            {
                var ctx = BuildSeededEnemyContext(hostCount, seed: 4242);
                return (ctx, new MovieEnemyDynaPass(ctx, new RandomizerHipImportService(ctx)));
            },
            action: state =>
            {
                state.Item2.ShuffleEnemyDynaTypes(chooseFrom, setTo, veryRandom: false);
            });

        var veryRandom = MeasureMedian(
            warmupTrials: 35,
            measuredTrials: 15,
            setup: () =>
            {
                var ctx = BuildSeededEnemyContext(hostCount, seed: 4242);
                return (ctx, new MovieEnemyDynaPass(ctx, new RandomizerHipImportService(ctx)));
            },
            action: state =>
            {
                state.Item2.ShuffleEnemyDynaTypes(chooseFrom, setTo, veryRandom: true);
            });

        var countCtx = BuildSeededEnemyContext(hostCount, seed: 4242);
        new MovieEnemyDynaPass(countCtx, new RandomizerHipImportService(countCtx))
            .ShuffleEnemyDynaTypes(chooseFrom, setTo, veryRandom: false);

        output.WriteLine(
            $"[MovieEnemyDynaPass 5000 hosts] veryRandom=false: median={nonVeryRandom.MedianMs:F3} ms, alloc={nonVeryRandom.MedianBytes:N0} B, ContainsAsset={countCtx.ContainsAssetCallCount}");
        output.WriteLine(
            $"[MovieEnemyDynaPass 5000 hosts] veryRandom=true:  median={veryRandom.MedianMs:F3} ms, alloc={veryRandom.MedianBytes:N0} B");
    }

    #endregion

    #region Helpers

    private static List<EnemyStandardType> BuildWeightedEnemyList()
    {
        var list = new List<EnemyStandardType>(AllStandardEnemyTypes.Length * 2);
        for (int i = 0; i < AllStandardEnemyTypes.Length; i++)
        {
            list.Add(AllStandardEnemyTypes[i]);
            if (i % 3 == 0)
                list.Add(AllStandardEnemyTypes[i]);
        }
        return list;
    }

    private static (bool Changed, EnemyStandardType[] FinalTypes, int NextRng, List<EnemyStandardType> ImportOrder)
        RunEnemyShuffleOracle(
            EnemyStandardType[] initialTypes,
            List<EnemyStandardType> chooseFrom,
            List<EnemyStandardType> setTo,
            bool veryRandom,
            int seed)
    {
        var rng = new Random(seed);
        var finalTypes = (EnemyStandardType[])initialTypes.Clone();
        var importOrder = new List<EnemyStandardType>();
        var seenImports = new HashSet<EnemyStandardType>();

        if (setTo.Count == 0)
            return (false, finalTypes, rng.Next(), importOrder);

        var eligibleIndices = new List<int>();
        for (int i = 0; i < initialTypes.Length; i++)
        {
            if (chooseFrom.Contains(initialTypes[i]))
                eligibleIndices.Add(i);
        }

        var altSetTo = eligibleIndices.Select(idx => initialTypes[idx]).ToList();

        foreach (int hostIdx in eligibleIndices)
        {
            EnemyStandardType nextType;
            if (veryRandom)
            {
                int index = rng.Next(0, setTo.Count);
                nextType = setTo[index];
            }
            else
            {
                int index = rng.Next(0, altSetTo.Count);
                nextType = altSetTo[index];
                altSetTo.RemoveAt(index);
            }

            finalTypes[hostIdx] = nextType;
            if (seenImports.Add(nextType))
                importOrder.Add(nextType);
        }

        return (eligibleIndices.Count != 0, finalTypes, rng.Next(), importOrder);
    }

    private static EnemySBStandardDynamicAsset CreateEvilEnemy(uint id, string name, EnemyStandardType type)
    {
        var enemy = new EnemySBStandardDynamicAsset { Id = new AssetId(id), Name = name };
        enemy.Physical.ModelId = new AssetId((uint)type);
        enemy.Physical.EnemyFlags = 7;
        enemy.Physical.Unknown1 = 11u;
        enemy.Physical.Unknown2 = 22u;
        enemy.Physical.Unknown3 = 33u;
        enemy.Physical.Unknown4 = 44u;
        return enemy;
    }

    private static DynaEnemyStandard CreateLegacyEnemy(uint id, string name, EnemyStandardType type)
    {
        var enemy = new DynaEnemyStandard(name, AssetTemplate.Fogger_Desert, new SharpDX.Vector3(1f, 2f, 3f), 0u)
        {
            assetID = id,
            EnemyType = type,
            Unknown5C = 11,
            Unknown60 = 22,
            Unknown64 = 33,
            Unknown68 = 44
        };
        enemy.EnemyFlags.FlagValueInt = 7;
        return enemy;
    }

    private static CountingMovieArchiveContext BuildSeededEnemyContext(int hostCount, int seed)
    {
        var ctx = new CountingMovieArchiveContext { Random = new Random(seed) };
        ctx.SeedAllEnemyMinfs();
        for (int i = 0; i < hostCount; i++)
            ctx.AddEvilEnemyHost(CreateEvilEnemy((uint)(i + 1), $"E_{i:D5}", AllStandardEnemyTypes[i % AllStandardEnemyTypes.Length]));
        return ctx;
    }

    private static (double MedianMs, long MedianBytes) MeasureMedian<TState>(
        int warmupTrials,
        int measuredTrials,
        Func<TState> setup,
        Action<TState> action)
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

    private sealed class CountingMovieArchiveContext : IRandomizerArchiveContext
    {
        private readonly List<AssetHost> hostList = new();
        private readonly Dictionary<uint, AssetHost> hostsById = new();
        private readonly HashSet<uint> existingAssetIds = new();
        private readonly HashSet<uint> seenContainsIds = new();

        public List<AssetHost> CommittedHosts { get; } = new();
        public List<uint> DistinctContainsAssetOrder { get; } = new();
        public List<string> ImportedHipFiles { get; } = new();
        public int ContainsAssetCallCount { get; private set; }

        public GameVersion Game { get; set; } = GameVersion.TSSM;
        public Platform Platform { get; set; } = Platform.GameCube;
        public string LevelName { get; set; } = "bb01";
        public string CurrentFilePath { get; set; } = "/fake/bb01.hip";
        public string EditorFilesFolder { get; set; } = "/fake/editor_files";
        public Random Random { get; set; } = new Random(42);

        public void SeedAllEnemyMinfs()
        {
            foreach (var enemyType in AllStandardEnemyTypes)
                existingAssetIds.Add(new AssetID(enemyType.ToString() + ".MINF"));
        }

        public void SeedAllCrateMinfs()
        {
            foreach (var crateType in AllSupplyCrateTypes)
                existingAssetIds.Add(new AssetID(crateType.ToString() + ".MINF"));
        }

        public void AddEvilEnemyHost(EnemySBStandardDynamicAsset enemy)
        {
            var host = AssetHost.FromEvilHop(enemy, Game, Platform);
            hostsById[host.AssetID] = host;
            existingAssetIds.Add(host.AssetID);
            hostList.Add(host);
        }

        public void AddEvilCrateHost(EnemySBSupplyCrateDynamicAsset crate)
        {
            var host = AssetHost.FromEvilHop(crate, Game, Platform);
            hostsById[host.AssetID] = host;
            existingAssetIds.Add(host.AssetID);
            hostList.Add(host);
        }

        public void AddLegacyHost(IndustrialPark.Assets.Asset legacy)
        {
            var host = AssetHost.FromLegacy(legacy, Platform);
            hostsById[host.AssetID] = host;
            existingAssetIds.Add(host.AssetID);
            hostList.Add(host);
        }

        public bool TryGetRemovableAssetIds(string hipFileName, out uint[] assetIds)
        {
            assetIds = null;
            return false;
        }

        public bool ContainsAsset(uint assetId)
        {
            ContainsAssetCallCount++;
            if (seenContainsIds.Add(assetId))
                DistinctContainsAssetOrder.Add(assetId);
            return existingAssetIds.Contains(assetId);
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

        public List<AssetHost> GetHostsByType(AssetType assetType)
        {
            var result = new List<AssetHost>();
            for (int i = 0; i < hostList.Count; i++)
            {
                if (hostList[i].AssetType == assetType)
                    result.Add(hostList[i]);
            }
            return result;
        }

        public List<AssetHost> GetHostsByKind(AssetKind kind)
        {
            var result = new List<AssetHost>(hostList.Count);
            for (int i = 0; i < hostList.Count; i++)
            {
                if (hostList[i].AssetKind == kind)
                    result.Add(hostList[i]);
            }
            return result;
        }

        public List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes) =>
            hostList.Where(h => Array.IndexOf(assetTypes, h.AssetType) >= 0).ToList();

        public List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate) =>
            hostList.Where(predicate).ToList();

        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset => [];
        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset => [];

        public void CommitAssetHost(AssetHost host) => CommittedHosts.Add(host);

        public void CommitAssetHosts(IEnumerable<AssetHost> committed)
        {
            if (committed is ICollection<AssetHost> collection)
                CommittedHosts.EnsureCapacity(CommittedHosts.Count + collection.Count);

            foreach (var host in committed)
                CommittedHosts.Add(host);
        }

        public void RemoveAsset(uint assetId)
        {
            if (hostsById.Remove(assetId, out var host))
                hostList.Remove(host);
            existingAssetIds.Remove(assetId);
        }

        public void RemoveIfContains(uint assetId) => RemoveAsset(assetId);

        public AssetHost AddNewAssetHost(AssetHost host, int layerIndex = -1)
        {
            hostsById[host.AssetID] = host;
            existingAssetIds.Add(host.AssetID);
            hostList.Add(host);
            return host;
        }

        public int GetLayerFromAssetID(uint assetId) => 0;

        public AssetHost PlaceTemplateHost(AssetTemplate template, string assetName = null, Vector3 position = default) =>
            throw new NotImplementedException();

        public AssetHost DuplicateHost(AssetHost host) => host;
        public bool TryGetPayloadData(AssetHost host, out byte[] data) { data = null; return false; }
        public bool SetPayloadData(AssetHost host, byte[] data) => false;

        public IEnumerable<uint> ImportHipFile(string hipFileName, bool overwrite = true)
        {
            ImportedHipFiles.Add(Path.GetFileName(hipFileName));
            return [];
        }
    }

    #endregion
}
