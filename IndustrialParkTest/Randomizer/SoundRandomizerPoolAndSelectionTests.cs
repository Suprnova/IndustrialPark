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
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class SoundRandomizerPoolAndSelectionTests
{
    private readonly ITestOutputHelper output;

    public SoundRandomizerPoolAndSelectionTests(ITestOutputHelper output)
    {
        this.output = output;
    }

    #region IndexedRemovalPool<T> unit tests

    [Fact]
    public void IndexedRemovalPool_EmptyAndSingleItem_AndArgumentValidation()
    {
        Assert.Throws<ArgumentNullException>(() => new IndexedRemovalPool<int>((int[])null));
        Assert.Throws<ArgumentNullException>(() => new IndexedRemovalPool<int>((IReadOnlyList<int>)null));

        var emptyFromArray = new IndexedRemovalPool<int>(Array.Empty<int>());
        Assert.Equal(0, emptyFromArray.RemainingCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => emptyFromArray.TakeAt(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => emptyFromArray.TakeAt(-1));

        var emptyFromList = new IndexedRemovalPool<int>(new List<int>());
        Assert.Equal(0, emptyFromList.RemainingCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => emptyFromList.TakeAt(0));

        var single = new IndexedRemovalPool<string>(["only"]);
        Assert.Equal(1, single.RemainingCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => single.TakeAt(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => single.TakeAt(1));
        Assert.Equal("only", single.TakeAt(0));
        Assert.Equal(0, single.RemainingCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => single.TakeAt(0));
    }

    [Theory]
    [InlineData(1, 42)]
    [InlineData(2, 42)]
    [InlineData(3, 99)]
    [InlineData(7, 123)]
    [InlineData(8, 123)]
    [InlineData(9, 123)]
    [InlineData(15, 777)]
    [InlineData(16, 777)]
    [InlineData(17, 777)]
    [InlineData(63, 2025)]
    [InlineData(64, 2025)]
    [InlineData(65, 2025)]
    [InlineData(250, 1337)]
    [InlineData(1000, 42)]
    public void IndexedRemovalPool_MatchesListRemoveAtOracleExactly(int size, int seed)
    {
        var arraySource = Enumerable.Range(100, size).ToArray();
        var listSource = new List<int>(arraySource);
        var oracle = new List<int>(arraySource);

        var poolFromArray = new IndexedRemovalPool<int>(arraySource);
        var poolFromList = new IndexedRemovalPool<int>(listSource);

        var rngOracle = new Random(seed);
        var rngArray = new Random(seed);
        var rngList = new Random(seed);

        for (int step = 0; step < size; step++)
        {
            Assert.Equal(oracle.Count, poolFromArray.RemainingCount);
            Assert.Equal(oracle.Count, poolFromList.RemainingCount);

            int idxOracle = rngOracle.Next(0, oracle.Count);
            int expected = oracle[idxOracle];
            oracle.RemoveAt(idxOracle);

            int idxArray = rngArray.Next(0, poolFromArray.RemainingCount);
            int actualArray = poolFromArray.TakeAt(idxArray);

            int idxList = rngList.Next(0, poolFromList.RemainingCount);
            int actualList = poolFromList.TakeAt(idxList);

            Assert.Equal(expected, actualArray);
            Assert.Equal(expected, actualList);
        }

        Assert.Equal(0, poolFromArray.RemainingCount);
        Assert.Equal(0, poolFromList.RemainingCount);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void IndexedRemovalPool_TakeAt_AllocatesZeroBytes()
    {
        const int size = 256;
        IndexedRemovalPool<int> pool = null;
        Random rng = null;

        AllocationAssert.ZeroBytes(
            action: () =>
            {
                while (pool.RemainingCount > 0)
                    _ = pool.TakeAt(rng.Next(0, pool.RemainingCount));
            },
            beforeEach: () =>
            {
                var items = new int[size];
                for (int i = 0; i < size; i++)
                    items[i] = i;
                pool = new IndexedRemovalPool<int>(items);
                rng = new Random(42);
            });
    }

    #endregion

    #region Typed SoundInfoAsset seed-equivalence tests

    [Fact]
    public void TypedSoundInfo_GcnV2_MatchesListRemoveAtOracleExactly()
    {
        const int seed = 4242;
        const int nonStreamingCount = 35;
        const int streamingCount = 27;

        var sndi = new SoundInfoAsset { Id = new AssetId(1), Name = "SNDI_GCN_V2" };
        var oracleNonStreaming = new List<uint>();
        var oracleStreaming = new List<uint>();

        for (int i = 0; i < nonStreamingCount + streamingCount; i++)
        {
            bool isStream = (i % 2 == 1 && oracleStreaming.Count < streamingCount) || oracleNonStreaming.Count >= nonStreamingCount;
            uint id = (uint)(0x1000 + i);
            sndi.Sounds.Add(new SoundInfoAsset.Sound
            {
                SoundAssetId = new AssetId(id),
                Flags = isStream ? SoundInfoAsset.Sound.Identity.Streaming : SoundInfoAsset.Sound.Identity.None
            });
            if (isStream)
                oracleStreaming.Add(id);
            else
                oracleNonStreaming.Add(id);
        }

        var ctx = new FakeSoundRandomizerContext { Platform = Platform.GameCube, Random = new Random(seed) };
        ctx.AddHost(AssetHost.FromEvilHop(sndi, GameVersion.TSSM, Platform.GameCube));

        var pass = new SoundRandomizerPass(ctx);
        Assert.True(pass.RandomizeSounds(mixTypes: false));

        // Oracle
        var oracleRng = new Random(seed);
        var expectedNonStreaming = DrainWithOracle(oracleNonStreaming, oracleRng);
        var expectedStreaming = DrainWithOracle(oracleStreaming, oracleRng);

        var actualNonStreaming = sndi.Sounds
            .Where(s => (s.Flags & SoundInfoAsset.Sound.Identity.Streaming) == 0)
            .Select(s => s.SoundAssetId.Value)
            .ToArray();
        var actualStreaming = sndi.Sounds
            .Where(s => (s.Flags & SoundInfoAsset.Sound.Identity.Streaming) != 0)
            .Select(s => s.SoundAssetId.Value)
            .ToArray();

        Assert.Equal(expectedNonStreaming, actualNonStreaming);
        Assert.Equal(expectedStreaming, actualStreaming);
    }

    [Theory]
    [InlineData(Platform.GameCube, false, false, false)]
    [InlineData(Platform.GameCube, true, false, false)]
    [InlineData(Platform.GameCube, false, true, false)]
    [InlineData(Platform.GameCube, false, false, true)]
    [InlineData(Platform.PlayStation2, false, false, false)]
    [InlineData(Platform.PlayStation2, true, false, false)]
    [InlineData(Platform.PlayStation2, false, true, false)]
    [InlineData(Platform.PlayStation2, false, false, true)]
    [InlineData(Platform.Xbox, false, false, false)]
    [InlineData(Platform.Xbox, true, false, false)]
    [InlineData(Platform.Xbox, false, true, false)]
    [InlineData(Platform.Xbox, false, false, true)]
    public void TypedSoundInfo_AllModesAndPlatforms_MatchListRemoveAtOracleExactly(
        Platform platform,
        bool mixTypes,
        bool scoobyBoot,
        bool limited)
    {
        const int seed = 2025;
        string levelName = "spsb";
        string[] limitedNames = RandomizerLookupTables.GetLimitedSoundRandomizerNamesBfbb(levelName);

        var (ctx, sndi, initialEffects, initialStreams) = BuildTypedSoundContext(
            platform,
            levelName,
            seed,
            effectCount: 30,
            streamCount: 20,
            includeThera: true,
            injectNames: limited ? limitedNames : null);

        var pass = new SoundRandomizerPass(ctx);
        Assert.True(pass.RandomizeSounds(mixTypes: mixTypes, scoobyBoot: scoobyBoot, limited: limited));

        var oracleResult = RunOracleHeaders(
            platform,
            levelName,
            seed,
            mixTypes,
            scoobyBoot,
            limited,
            initialEffects,
            initialStreams);

        Assert.Equal(oracleResult.EffectSampleRates, sndi.Effects.Select(GetTypedSampleRate).ToArray());
        Assert.Equal(oracleResult.StreamSampleRates, sndi.Streams.Select(GetTypedSampleRate).ToArray());
        Assert.Equal(oracleResult.EffectIds, sndi.Effects.Select(h => h.SoundAssetId.Value).ToArray());
        Assert.Equal(oracleResult.StreamIds, sndi.Streams.Select(h => h.SoundAssetId.Value).ToArray());

        foreach (var (id, expectedPayload) in oracleResult.Payloads)
            Assert.Equal(expectedPayload, ctx.GetPayload(id));

        if (platform == Platform.PlayStation2 && mixTypes)
        {
            // Verify stream headers were cloned and streams remained unaliased from effects.
            foreach (var stream in sndi.Streams)
                foreach (var effect in sndi.Effects)
                    Assert.False(ReferenceEquals(stream, effect));
        }
    }

    #endregion

    #region Edge cases: empty/single pools, duplicate SoundAssetIds, unknown LevelName

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    public void EmptyAndSingleItemPools_Typed_SucceedSafely(int effectCount, int streamCount)
    {
        foreach (Platform platform in new[] { Platform.GameCube, Platform.PlayStation2, Platform.Xbox })
        {
            foreach (var (mix, boot, limited) in new[] { (false, false, false), (true, false, false), (false, true, false), (false, false, true) })
            {
                var (typedCtx, _, _, _) = BuildTypedSoundContext(platform, "spsb", 42, effectCount, streamCount, includeThera: false, injectNames: null);
                Assert.True(new SoundRandomizerPass(typedCtx).RandomizeSounds(mix, boot, limited));
            }
        }
    }

    [Fact]
    public void LimitedMode_DuplicateSoundAssetIdsInEffects_MatchesFirstOccurrenceOnly()
    {
        const int seed = 999;
        string levelName = "mnu5"; // ["Check1", "fanfare"]
        uint check1Id = new AssetID("Check1");
        uint fanfareId = new AssetID("fanfare");

        // Typed SoundInfoAsset with duplicate Check1 and fanfare entries.
        var ctx = new FakeSoundRandomizerContext { Platform = Platform.GameCube, LevelName = levelName, Random = new Random(seed) };
        var sndi = new SoundInfoAsset { Id = new AssetId(1), Name = "SNDI_DUP" };

        sndi.Effects.Add(CreateTypedHeader(Platform.GameCube, check1Id, 11111));   // index 0: first Check1 (should participate)
        sndi.Effects.Add(CreateTypedHeader(Platform.GameCube, fanfareId, 22222));  // index 1: first fanfare (should participate)
        sndi.Effects.Add(CreateTypedHeader(Platform.GameCube, check1Id, 33333));   // index 2: duplicate Check1 (MUST stay untouched)
        sndi.Effects.Add(CreateTypedHeader(Platform.GameCube, fanfareId, 44444));  // index 3: duplicate fanfare (MUST stay untouched)

        ctx.AddHost(AssetHost.FromEvilHop(sndi, GameVersion.BFBB, Platform.GameCube));
        ctx.AddSoundHost(check1Id, "Check1", [1, 1, 1, 1]);
        ctx.AddSoundHost(fanfareId, "fanfare", [2, 2, 2, 2]);

        Assert.True(new SoundRandomizerPass(ctx).RandomizeSounds(mixTypes: false, scoobyBoot: false, limited: true));

        // Duplicate indices 2 and 3 must never be overwritten.
        Assert.Equal(33333u, GetTypedSampleRate(sndi.Effects[2]));
        Assert.Equal(44444u, GetTypedSampleRate(sndi.Effects[3]));
        // First occurrences must only contain rates from {11111, 22222}.
        var firstRates = new[] { GetTypedSampleRate(sndi.Effects[0]), GetTypedSampleRate(sndi.Effects[1]) };
        Assert.Equal([11111u, 22222u], firstRates.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void LimitedMode_UnknownLevelName_ReturnsSafelyWithNoMutations()
    {
        var (typedCtx, sndi, initialEffects, _) = BuildTypedSoundContext(Platform.GameCube, "not_a_real_level", 42, 10, 5, false, null);
        Assert.True(new SoundRandomizerPass(typedCtx).RandomizeSounds(mixTypes: false, scoobyBoot: false, limited: true));
        Assert.Equal(initialEffects.Select(e => e.SampleRate).ToArray(), sndi.Effects.Select(GetTypedSampleRate).ToArray());
        // Only the SNDI host itself is committed; no sound payload hosts were written.
        Assert.Single(typedCtx.CommittedHosts);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void LimitedMode_LargeEffectsTable_UsesBoundedO_L_Allocations()
    {
        string levelName = "spsb";
        string[] limitedNames = RandomizerLookupTables.GetLimitedSoundRandomizerNamesBfbb(levelName);

        long MeasureLimitedAlloc(int effectCount)
        {
            // Warmup once
            {
                var (warmCtx, _, _, _) = BuildTypedSoundContext(Platform.GameCube, levelName, 42, effectCount, 0, false, limitedNames);
                new SoundRandomizerPass(warmCtx).RandomizeSounds(mixTypes: false, scoobyBoot: false, limited: true);
            }

            var (ctx, _, _, _) = BuildTypedSoundContext(Platform.GameCube, levelName, 42, effectCount, 0, false, limitedNames);
            var pass = new SoundRandomizerPass(ctx);
            long before = GC.GetAllocatedBytesForCurrentThread();
            pass.RandomizeSounds(mixTypes: false, scoobyBoot: false, limited: true);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        long alloc500 = MeasureLimitedAlloc(500);
        long alloc5000 = MeasureLimitedAlloc(5000);

        output.WriteLine($"Limited mode allocations: E=500 -> {alloc500:N0} B, E=5000 -> {alloc5000:N0} B");
        // Allocation must remain O(L) (independent of E=500 vs E=5000, not growing 10x with E).
        Assert.True(alloc5000 < 32_768, $"Expected O(L) allocations (< 32 KB) for limited mode with E=5000, got {alloc5000:N0} B.");
        Assert.True(alloc5000 <= alloc500 + 8_192, $"Expected O(L) allocations independent of E, got E=500: {alloc500:N0} B vs E=5000: {alloc5000:N0} B.");
    }

    #endregion

    #region Headless Release microbenchmarks (no brittle wall-clock assertions)

    [Fact]
    [Trait("Category", "Benchmark")]
    public void HeadlessMicrobenchmark_SoundRandomizer_MeasuresRuntimeAndAllocations()
    {
        const int warmupTrials = 1;
        const int measuredTrials = 5;
        const int seed = 42;

        // 1. Typed SoundInfoAsset mixTypes=true (S = 200, 1000, 2000)
        foreach (int s in new[] { 200, 1000, 2000 })
        {
            int half = s / 2;
            var res = RunBench(
                () =>
                {
                    var (ctx, _, _, _) = BuildTypedSoundContext(Platform.GameCube, "bb01", seed, half, s - half, false, null);
                    return new SoundRandomizerPass(ctx);
                },
                pass => Assert.True(pass.RandomizeSounds(mixTypes: true)),
                warmupTrials,
                measuredTrials);
            output.WriteLine($"Typed  SoundInfoAsset   mixTypes=true S={s,4}: median={res.MedianMs:F4} ms, mean={res.MeanMs:F4} ms, alloc={res.MedianBytes:N0} B");
        }

        // 2. Limited mode (spsb, L=18, E = 500, 2000, 5000)
        string[] spsbNames = RandomizerLookupTables.GetLimitedSoundRandomizerNamesBfbb("spsb");
        foreach (int e in new[] { 500, 2000, 5000 })
        {
            var res = RunBench(
                () =>
                {
                    var (ctx, _, _, _) = BuildTypedSoundContext(Platform.GameCube, "spsb", seed, e, 0, false, spsbNames);
                    return new SoundRandomizerPass(ctx);
                },
                pass => Assert.True(pass.RandomizeSounds(mixTypes: false, scoobyBoot: false, limited: true)),
                warmupTrials,
                measuredTrials);
            output.WriteLine($"Typed  Limited spsb (L=18)          E={e,4}: median={res.MedianMs:F4} ms, mean={res.MeanMs:F4} ms, alloc={res.MedianBytes:N0} B");
        }
    }

    #endregion

    #region Helpers and Oracle

    private sealed record SoundSpec(uint Id, string Name, uint SampleRate, byte[] Payload);

    private sealed record OracleResult(
        uint[] EffectIds,
        uint[] EffectSampleRates,
        uint[] StreamIds,
        uint[] StreamSampleRates,
        Dictionary<uint, byte[]> Payloads);

    private static uint[] DrainWithOracle(List<uint> items, Random rng)
    {
        var pool = new List<uint>(items);
        var result = new uint[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            int idx = rng.Next(0, pool.Count);
            result[i] = pool[idx];
            pool.RemoveAt(idx);
        }
        return result;
    }

    private static OracleResult RunOracleHeaders(
        Platform platform,
        string levelName,
        int seed,
        bool mixTypes,
        bool scoobyBoot,
        bool limited,
        List<SoundSpec> initialEffects,
        List<SoundSpec> initialStreams)
    {
        var rng = new Random(seed);
        var effects = initialEffects.Select(e => (e.Id, e.SampleRate)).ToArray();
        var streams = initialStreams.Select(s => (s.Id, s.SampleRate)).ToArray();
        var payloads = new Dictionary<uint, byte[]>();
        foreach (var e in initialEffects) payloads[e.Id] = e.Payload;
        foreach (var s in initialStreams) payloads[s.Id] = s.Payload;

        if (scoobyBoot)
        {
            var pool = new List<(uint SampleRate, byte[] Data)>();
            var targets = new List<(int Index, uint OriginalId)>();
            for (int i = 0; i < initialStreams.Count; i++)
            {
                if (!initialStreams[i].Name.Contains("thera"))
                {
                    pool.Add((initialStreams[i].SampleRate, payloads[initialStreams[i].Id]));
                    targets.Add((i, initialStreams[i].Id));
                }
            }
            foreach (var (i, originalId) in targets)
            {
                int idx = rng.Next(0, pool.Count);
                var (rate, data) = pool[idx];
                pool.RemoveAt(idx);
                streams[i] = (originalId, rate);
                payloads[originalId] = data;
            }
        }
        else if (mixTypes)
        {
            var pool = new List<(uint SampleRate, byte[] Data)>(initialEffects.Count + initialStreams.Count);
            foreach (var e in initialEffects)
                pool.Add((e.SampleRate, payloads[e.Id]));
            foreach (var s in initialStreams)
                pool.Add((s.SampleRate, payloads[s.Id]));

            for (int i = 0; i < initialEffects.Count; i++)
            {
                int idx = rng.Next(0, pool.Count);
                var (rate, data) = pool[idx];
                pool.RemoveAt(idx);
                effects[i] = (initialEffects[i].Id, rate);
                payloads[initialEffects[i].Id] = data;
            }
            if (platform != Platform.PlayStation2)
            {
                for (int i = 0; i < initialStreams.Count; i++)
                {
                    int idx = rng.Next(0, pool.Count);
                    var (rate, data) = pool[idx];
                    pool.RemoveAt(idx);
                    streams[i] = (initialStreams[i].Id, rate);
                    payloads[initialStreams[i].Id] = data;
                }
            }
        }
        else
        {
            var effectPool = new List<(uint SampleRate, byte[] Data)>();
            var effectTargets = new List<(int Index, uint OriginalId)>();
            if (limited)
            {
                foreach (string name in RandomizerLookupTables.GetLimitedSoundRandomizerNamesBfbb(levelName))
                {
                    uint targetId = new AssetID(name);
                    int idx = -1;
                    for (int j = 0; j < initialEffects.Count; j++)
                    {
                        if (initialEffects[j].Id == targetId)
                        {
                            idx = j;
                            break;
                        }
                    }
                    if (idx >= 0)
                    {
                        effectPool.Add((initialEffects[idx].SampleRate, payloads[targetId]));
                        effectTargets.Add((idx, targetId));
                    }
                }
            }
            else
            {
                for (int i = 0; i < initialEffects.Count; i++)
                {
                    effectPool.Add((initialEffects[i].SampleRate, payloads[initialEffects[i].Id]));
                    effectTargets.Add((i, initialEffects[i].Id));
                }
            }

            foreach (var (i, originalId) in effectTargets)
            {
                int idx = rng.Next(0, effectPool.Count);
                var (rate, data) = effectPool[idx];
                effectPool.RemoveAt(idx);
                effects[i] = (originalId, rate);
                payloads[originalId] = data;
            }

            if (!limited)
            {
                var streamPool = new List<(uint SampleRate, byte[] Data)>(initialStreams.Count);
                for (int i = 0; i < initialStreams.Count; i++)
                    streamPool.Add((initialStreams[i].SampleRate, payloads[initialStreams[i].Id]));

                for (int i = 0; i < initialStreams.Count; i++)
                {
                    int idx = rng.Next(0, streamPool.Count);
                    var (rate, data) = streamPool[idx];
                    streamPool.RemoveAt(idx);
                    streams[i] = (initialStreams[i].Id, rate);
                    payloads[initialStreams[i].Id] = data;
                }
            }
        }

        return new OracleResult(
            effects.Select(e => e.Id).ToArray(),
            effects.Select(e => e.SampleRate).ToArray(),
            streams.Select(s => s.Id).ToArray(),
            streams.Select(s => s.SampleRate).ToArray(),
            payloads);
    }

    private static (FakeSoundRandomizerContext Context, SoundInfoAsset Sndi, List<SoundSpec> Effects, List<SoundSpec> Streams) BuildTypedSoundContext(
        Platform platform,
        string levelName,
        int seed,
        int effectCount,
        int streamCount,
        bool includeThera,
        string[] injectNames)
    {
        var ctx = new FakeSoundRandomizerContext
        {
            Platform = platform,
            LevelName = levelName,
            Random = new Random(seed)
        };

        var sndi = new SoundInfoAsset { Id = new AssetId(1), Name = "SNDI_TYPED" };
        var effectSpecs = BuildSoundSpecs("SFX", effectCount, 22050, false, injectNames);
        var streamSpecs = BuildSoundSpecs("STRM", streamCount, 48000, includeThera, null);

        foreach (var spec in effectSpecs)
        {
            sndi.Effects.Add(CreateTypedHeader(platform, spec.Id, spec.SampleRate));
            ctx.AddSoundHost(spec.Id, spec.Name, spec.Payload);
        }

        foreach (var spec in streamSpecs)
        {
            sndi.Streams.Add(CreateTypedHeader(platform, spec.Id, spec.SampleRate));
            ctx.AddSoundHost(spec.Id, spec.Name, spec.Payload);
        }

        ctx.AddHost(AssetHost.FromEvilHop(sndi, GameVersion.BFBB, platform));
        return (ctx, sndi, effectSpecs, streamSpecs);
    }

    private static List<SoundSpec> BuildSoundSpecs(
        string prefix,
        int count,
        uint baseSampleRate,
        bool includeThera,
        string[] injectNames)
    {
        var specs = new List<SoundSpec>(count);
        int injectCount = injectNames?.Length ?? 0;

        for (int i = 0; i < count; i++)
        {
            string name;
            if (includeThera && i == 0)
                name = "music_thera_test";
            else if (injectCount > 0 && i >= count - injectCount)
                name = injectNames[i - (count - injectCount)];
            else
                name = $"{prefix}_{i:D5}";

            uint id = new AssetID(name);
            byte[] payload = [(byte)(i & 0xFF), (byte)((i >> 8) & 0xFF), (byte)(baseSampleRate & 0xFF), 0x5A];
            specs.Add(new SoundSpec(id, name, baseSampleRate + (uint)(i * 7), payload));
        }

        return specs;
    }

    private static SoundInfoAsset.SoundHeader CreateTypedHeader(Platform platform, uint id, uint sampleRate) => platform switch
    {
        Platform.GameCube => new SoundInfoAsset.DspHeader
        {
            SoundAssetId = new AssetId(id),
            SampleRate = sampleRate
        },
        Platform.PlayStation2 => new SoundInfoAsset.VagHeader
        {
            SoundAssetId = new AssetId(id),
            SampleRate = sampleRate,
            DataSize = 48
        },
        Platform.Xbox => new SoundInfoAsset.WaveHeader
        {
            SoundAssetId = new AssetId(id),
            SampleRate = sampleRate,
            DataSize = 48
        },
        _ => throw new ArgumentOutOfRangeException(nameof(platform))
    };

    private static uint GetTypedSampleRate(SoundInfoAsset.SoundHeader header) => header switch
    {
        SoundInfoAsset.DspHeader dsp => dsp.SampleRate,
        SoundInfoAsset.VagHeader vag => vag.SampleRate,
        SoundInfoAsset.WaveHeader wave => wave.SampleRate,
        _ => throw new NotSupportedException(header.GetType().FullName)
    };

    private static (double MedianMs, double MeanMs, long MedianBytes) RunBench<T>(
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

        return (
            MedianMs: timesMs[measuredTrials / 2],
            MeanMs: timesMs.Average(),
            MedianBytes: allocBytes[measuredTrials / 2]);
    }

    private sealed class FakeSoundRandomizerContext : IRandomizerArchiveContext
    {
        private readonly Dictionary<uint, AssetHost> hosts = new();
        private readonly Dictionary<uint, byte[]> payloads = new();

        public List<AssetHost> CommittedHosts { get; } = new();
        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public string LevelName { get; set; } = "bb01";
        public string CurrentFilePath { get; set; } = "/fake/bb01.hip";
        public string EditorFilesFolder { get; set; } = "/fake/editor_files";
        public Random Random { get; set; } = new Random(42);

        public void AddHost(AssetHost host) => hosts[host.AssetID] = host;

        public AssetHost AddSoundHost(uint assetId, string name, byte[] payload)
        {
            var asset = new AssetWithData(name, AssetType.Sound, payload) { assetID = assetId };
            var host = AssetHost.FromLegacy(asset, Platform);
            hosts[assetId] = host;
            payloads[assetId] = payload;
            return host;
        }

        public byte[] GetPayload(uint assetId) => payloads[assetId];

        public bool TryGetRemovableAssetIds(string hipFileName, out uint[] assetIds)
        {
            assetIds = null;
            return false;
        }

        public bool ContainsAsset(uint assetId) => hosts.ContainsKey(assetId);
        public bool ContainsAssetWithType(AssetType assetType) => hosts.Values.Any(h => h.AssetType == assetType);
        public bool ContainsAssetWithType(AssetKind kind) => hosts.Values.Any(h => h.AssetKind == kind);
        public AssetHost GetAssetHost(uint assetId) => hosts[assetId];
        public IReadOnlyList<AssetHost> GetAssetHosts() => hosts.Values.ToList();
        public IEnumerable<AssetHost> RawHosts => hosts.Values;
        public IReadOnlyList<AssetHost> FindWhoTargetsHosts(uint assetId) => [];
        public bool TryGetHost(uint assetId, out AssetHost host) => hosts.TryGetValue(assetId, out host);

        public bool TryGetEvilHopHost<T>(uint assetId, out AssetHost host, out T evilAsset) where T : EvilAsset
        {
            if (hosts.TryGetValue(assetId, out var existing) && existing.TryGetEvilHopAsset(out evilAsset))
            {
                host = existing;
                return true;
            }
            host = null;
            evilAsset = null;
            return false;
        }

        public List<AssetHost> GetHostsByType(AssetType assetType) =>
            hosts.Values.Where(h => h.AssetType == assetType).ToList();

        public List<AssetHost> GetHostsByKind(AssetKind kind) =>
            hosts.Values.Where(h => h.AssetKind == kind).ToList();

        public List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes) =>
            hosts.Values.Where(h => Array.IndexOf(assetTypes, h.AssetType) >= 0).ToList();

        public List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate) =>
            hosts.Values.Where(predicate).ToList();

        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset => [];
        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset => [];

        public void CommitAssetHost(AssetHost host) => CommittedHosts.Add(host);

        public void CommitAssetHosts(IEnumerable<AssetHost> committed)
        {
            foreach (var h in committed)
                CommittedHosts.Add(h);
        }

        public void RemoveAsset(uint assetId) => hosts.Remove(assetId);
        public void RemoveIfContains(uint assetId) => hosts.Remove(assetId);
        public AssetHost AddNewAssetHost(AssetHost host, int layerIndex = -1)
        {
            hosts[host.AssetID] = host;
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
