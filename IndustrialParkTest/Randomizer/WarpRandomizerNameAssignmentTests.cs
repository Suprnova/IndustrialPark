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
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using static IndustrialPark.Randomizer.RandomizerHelper;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class WarpRandomizerNameAssignmentTests
{
    private readonly ITestOutputHelper output;

    public WarpRandomizerNameAssignmentTests(ITestOutputHelper output)
    {
        this.output = output;
    }

    private sealed class FakeWarpArchiveContext : IRandomizerArchiveContext
    {
        private readonly List<(AssetHost Host, PortalAsset Portal)> portals = new();
        private readonly Dictionary<uint, AssetHost> hostsById = new();

        public List<AssetHost> CommittedHosts { get; } = new();
        public List<uint> RemovedAssetIds { get; } = new();

        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public string LevelName { get; set; } = "bb01";
        public string CurrentFilePath { get; set; } = "/fake/bb01.hip";
        public string EditorFilesFolder { get; set; } = "/fake/editor_files";
        public Random Random { get; set; } = new Random(12345);

        public void AddPortal(PortalAsset portal)
        {
            var host = AssetHost.FromEvilHop(portal, Game, Platform);
            hostsById[host.AssetID] = host;
            portals.Add((host, portal));
        }

        public bool TryGetRemovableAssetIds(string hipFileName, out uint[] assetIds)
        {
            assetIds = null;
            return false;
        }

        public bool ContainsAsset(uint assetId) => hostsById.ContainsKey(assetId);
        public bool ContainsAssetWithType(AssetType assetType) => assetType == AssetType.Portal && portals.Count > 0;
        public bool ContainsAssetWithType(AssetKind kind) => kind.AssetType == AssetType.Portal && portals.Count > 0;

        public AssetHost GetAssetHost(uint assetId) => hostsById[assetId];
        public IReadOnlyList<AssetHost> GetAssetHosts() => hostsById.Values.ToList();
        public IEnumerable<AssetHost> RawHosts => hostsById.Values;
        public IReadOnlyList<AssetHost> FindWhoTargetsHosts(uint assetId) => Array.Empty<AssetHost>();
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
            assetType == AssetType.Portal ? portals.Select(p => p.Host).ToList() : new List<AssetHost>();

        public List<AssetHost> GetHostsByKind(AssetKind kind) =>
            kind.AssetType == AssetType.Portal ? portals.Select(p => p.Host).ToList() : new List<AssetHost>();

        public List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes) =>
            Array.IndexOf(assetTypes, AssetType.Portal) >= 0 ? portals.Select(p => p.Host).ToList() : new List<AssetHost>();

        public List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate) =>
            hostsById.Values.Where(predicate).ToList();

        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>();
            if (assetType == AssetType.Portal)
            {
                foreach (var (host, portal) in portals)
                {
                    if (portal is T typed)
                        result.Add((host, typed));
                }
            }
            return result;
        }

        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset =>
            GetEvilHopHostsByType<T>(kind.AssetType);

        public void CommitAssetHost(AssetHost host) => CommittedHosts.Add(host);

        public void CommitAssetHosts(IEnumerable<AssetHost> hosts)
        {
            foreach (var h in hosts)
                CommittedHosts.Add(h);
        }

        public void RemoveAsset(uint assetId)
        {
            hostsById.Remove(assetId);
            RemovedAssetIds.Add(assetId);
        }

        public void RemoveIfContains(uint assetId)
        {
            if (hostsById.ContainsKey(assetId))
                RemoveAsset(assetId);
        }

        public AssetHost AddNewAssetHost(AssetHost host, int layerIndex = -1)
        {
            hostsById[host.AssetID] = host;
            return host;
        }

        public int GetLayerFromAssetID(uint assetId) => 0;
        public AssetHost PlaceTemplateHost(AssetTemplate template, string assetName = null, Vector3 position = default) => throw new NotSupportedException();
        public AssetHost DuplicateHost(AssetHost host) => throw new NotSupportedException();
        public bool TryGetPayloadData(AssetHost host, out byte[] data) { data = null; return false; }
        public bool SetPayloadData(AssetHost host, byte[] data) => false;
        public IEnumerable<uint> ImportHipFile(string hipFileName, bool overwrite = true) => Array.Empty<uint>();
    }

    private sealed record PortalSnapshot(uint Id, string Name, string SceneId, float Angle, uint MarkerId);

    private sealed record WarpRunResult(
        bool Changed,
        List<(string, string, string)> Output,
        List<string> RemainingWarpNames,
        Dictionary<string, List<string>> MarkerNames,
        List<PortalSnapshot> Portals,
        List<uint> CommittedIds,
        List<uint> RemovedIds,
        int NextRandomValue);

    /// <summary>
    /// Exact reference implementation matching the original O(W * P) SetWarpNames algorithm.
    /// </summary>
    private static bool RunReferenceSetWarpNames(
        IRandomizerArchiveContext context,
        List<string> toSkip,
        ref List<string> warpNames,
        ref List<(string, string, string)> warpRandomizerOutput,
        HashSet<string> unique,
        ref Dictionary<string, List<string>> markerNames)
    {
        var pass = new WarpRandomizerPass(context);
        var warpsRandomizer = pass.ValidWarpHosts(toSkip);
        var modifiedHosts = new List<AssetHost>(warpsRandomizer.Count);

        foreach (var (host, port) in warpsRandomizer)
        {
            if (pass.ShouldFillWithUnique(warpNames))
                warpNames.AddRange(unique.OrderBy(x => x));

            var localWarpNames = warpNames.Where(name => !IsWarpToSameLevel(context.LevelName, name)).ToList();
            if (localWarpNames.Count == 0)
                continue;

            int index = context.Random.Next(0, localWarpNames.Count);

            warpRandomizerOutput.Add((context.LevelName.ToUpper(), port.SceneId.ToUpper(), localWarpNames[index].ToUpper()));

            port.SceneId = localWarpNames[index];
            port.Angle = NextRandomFloat(context.Random, 0f, 360f);
            port.MarkerId = default;

            if (markerNames.TryGetValue(port.SceneId.ToLower(), out var localMarkerNames))
            {
                if (localMarkerNames.Count == 0 && context.Game == GameVersion.N100F)
                    localMarkerNames.AddRange(GetMarkerNamesScooby(localWarpNames[index]));

                if (localMarkerNames.Count > 0)
                {
                    var mrkrIndex = context.Random.Next(0, localMarkerNames.Count);
                    port.MarkerId = new AssetId(BKDRHash.Calculate(localMarkerNames[mrkrIndex]));
                    localMarkerNames.RemoveAt(mrkrIndex);
                }
            }

            warpNames.Remove(localWarpNames[index]);
            modifiedHosts.Add(host);
        }

        context.CommitAssetHosts(modifiedHosts);

        if (context.Game == GameVersion.N100F && context.LevelName == "w026")
        {
            context.RemoveAsset(new AssetID("BLOCKER_SO"));
            context.RemoveAsset(new AssetID("GUM_COND"));
        }

        return modifiedHosts.Count != 0;
    }

    private static FakeWarpArchiveContext BuildContext(
        GameVersion game,
        string levelName,
        int seed,
        IReadOnlyList<(uint Id, string Name, string SceneId, float Angle, uint MarkerId)> portalSpecs)
    {
        var ctx = new FakeWarpArchiveContext
        {
            Game = game,
            Platform = Platform.GameCube,
            LevelName = levelName,
            Random = new Random(seed)
        };

        foreach (var spec in portalSpecs)
        {
            ctx.AddPortal(new PortalAsset
            {
                Id = new AssetId(spec.Id),
                Name = spec.Name,
                SceneId = spec.SceneId,
                Angle = spec.Angle,
                MarkerId = new AssetId(spec.MarkerId)
            });
        }

        return ctx;
    }

    private static Dictionary<string, List<string>> CloneMarkers(Dictionary<string, List<string>> source) =>
        source.ToDictionary(kvp => kvp.Key, kvp => new List<string>(kvp.Value));

    private static WarpRunResult ExecuteRun(
        bool useReference,
        GameVersion game,
        string levelName,
        int seed,
        IReadOnlyList<(uint Id, string Name, string SceneId, float Angle, uint MarkerId)> portalSpecs,
        List<string> toSkip,
        List<string> initialWarpNames,
        HashSet<string> unique,
        Dictionary<string, List<string>> initialMarkers)
    {
        var ctx = BuildContext(game, levelName, seed, portalSpecs);
        var warpNames = new List<string>(initialWarpNames);
        var warpOutput = new List<(string, string, string)>();
        var markers = CloneMarkers(initialMarkers);

        bool changed = useReference
            ? RunReferenceSetWarpNames(ctx, toSkip, ref warpNames, ref warpOutput, unique, ref markers)
            : new WarpRandomizerPass(ctx).SetWarpNames(toSkip, ref warpNames, ref warpOutput, unique, ref markers);

        var portalSnapshots = ctx.GetEvilHopHostsByType<PortalAsset>(AssetType.Portal)
            .Select(p => new PortalSnapshot(p.Asset.Id.Value, p.Asset.Name, p.Asset.SceneId, p.Asset.Angle, p.Asset.MarkerId.Value))
            .ToList();

        return new WarpRunResult(
            changed,
            warpOutput,
            warpNames,
            markers,
            portalSnapshots,
            ctx.CommittedHosts.Select(h => h.AssetID).ToList(),
            ctx.RemovedAssetIds.ToList(),
            ctx.Random.Next());
    }

    private static void AssertRunsBitForBitIdentical(WarpRunResult expected, WarpRunResult actual)
    {
        Assert.Equal(expected.Changed, actual.Changed);
        Assert.Equal(expected.Output, actual.Output);
        Assert.Equal(expected.RemainingWarpNames, actual.RemainingWarpNames);
        Assert.Equal(expected.Portals, actual.Portals);
        Assert.Equal(expected.CommittedIds, actual.CommittedIds);
        Assert.Equal(expected.RemovedIds, actual.RemovedIds);
        Assert.Equal(expected.NextRandomValue, actual.NextRandomValue);

        Assert.Equal(expected.MarkerNames.Count, actual.MarkerNames.Count);
        foreach (var (key, expectedList) in expected.MarkerNames)
        {
            Assert.True(actual.MarkerNames.TryGetValue(key, out var actualList), $"Missing marker key '{key}'.");
            Assert.Equal(expectedList, actualList);
        }
    }

    [Theory]
    [InlineData(101)]
    [InlineData(1337)]
    [InlineData(424242)]
    [InlineData(999999)]
    public void SetWarpNames_BitForBitParity_WithSameLevelDuplicatesAndUniqueRefills(int seed)
    {
        var portalSpecs = Enumerable.Range(0, 40)
            .Select(i => (
                Id: (uint)(1000 + i),
                Name: $"PORT_{i:D3}",
                SceneId: i % 7 == 0 ? "bb01" : $"JF{(i % 5) + 1:D2}",
                Angle: i * 9f,
                MarkerId: (uint)(5000 + i)))
            .ToList();

        // Pool includes forward and reversed same-level entries, mixed-case duplicates, and repeated names.
        var initialWarpNames = new List<string>
        {
            "bb01", "GL01", "10BB", "JF01", "GL01", "gl01", "BB01", "BC01",
            "JF01", "10bb", "RB01", "GL01", "KF01", "BC01", "gl01", "SM01"
        };

        var unique = new HashSet<string> { "bb01", "10BB", "GL01", "gl01", "JF01", "RB01", "SM01", "KF01" };

        var markers = new Dictionary<string, List<string>>
        {
            ["gl01"] = ["FROMHB01", "FROMBB01", "FROMJF01"],
            ["jf01"] = ["FROMHB01", "FROMGL01"],
            ["rb01"] = ["FROMHB01"]
        };

        var expected = ExecuteRun(true, GameVersion.BFBB, "bb01", seed, portalSpecs, new List<string>(), initialWarpNames, unique, markers);
        var actual = ExecuteRun(false, GameVersion.BFBB, "bb01", seed, portalSpecs, new List<string>(), initialWarpNames, unique, markers);

        AssertRunsBitForBitIdentical(expected, actual);
    }

    [Fact]
    public void SetWarpNames_DuplicateLaterOccurrenceDrawn_RemovesFirstOccurrenceAndPreservesRelativeOrder()
    {
        // Construct a pool with duplicates interleaved with other eligible and same-level entries.
        // Run across many seeds so we deterministically hit cases where a later duplicate index is drawn.
        var portalSpecs = new List<(uint, string, string, float, uint)>
        {
            (1, "PORT_A", "JF01", 10f, 100u),
            (2, "PORT_B", "JF02", 20f, 200u),
            (3, "PORT_C", "JF03", 30f, 300u),
            (4, "PORT_D", "JF04", 40f, 400u)
        };

        var initialWarpNames = new List<string>
        {
            "bb01", "DUP1", "MID1", "10bb", "DUP1", "MID2", "DUP1", "dup1", "MID3", "DUP1"
        };
        var unique = new HashSet<string> { "DUP1", "MID1", "bb01" };
        var markers = new Dictionary<string, List<string>>();

        for (int seed = 0; seed < 50; seed++)
        {
            var expected = ExecuteRun(true, GameVersion.BFBB, "bb01", seed, portalSpecs, new List<string>(), initialWarpNames, unique, markers);
            var actual = ExecuteRun(false, GameVersion.BFBB, "bb01", seed, portalSpecs, new List<string>(), initialWarpNames, unique, markers);
            AssertRunsBitForBitIdentical(expected, actual);
        }
    }

    [Fact]
    public void SetWarpNames_EmptyAndAllSameLevelUnique_MatchesReferenceOracle()
    {
        var portalSpecs = new List<(uint, string, string, float, uint)>
        {
            (1, "PORT_1", "JF01", 15f, 111u),
            (2, "PORT_2", "GL01", 30f, 222u),
            (3, "PORT_3", "RB01", 45f, 333u)
        };

        // Case 1: Empty warpNames and empty unique -> eligibleCount stays 0 on every portal.
        {
            var expected = ExecuteRun(true, GameVersion.BFBB, "bb01", 77, portalSpecs, new List<string>(), new List<string>(), new HashSet<string>(), new Dictionary<string, List<string>>());
            var actual = ExecuteRun(false, GameVersion.BFBB, "bb01", 77, portalSpecs, new List<string>(), new List<string>(), new HashSet<string>(), new Dictionary<string, List<string>>());
            Assert.False(actual.Changed);
            AssertRunsBitForBitIdentical(expected, actual);
        }

        // Case 2: Only same-level warpNames and all-same-level unique -> repeated refills still leave eligibleCount == 0.
        {
            var initialWarpNames = new List<string> { "10bb" };
            var unique = new HashSet<string> { "bb01", "10BB" };
            var expected = ExecuteRun(true, GameVersion.BFBB, "bb01", 88, portalSpecs, new List<string>(), initialWarpNames, unique, new Dictionary<string, List<string>>());
            var actual = ExecuteRun(false, GameVersion.BFBB, "bb01", 88, portalSpecs, new List<string>(), initialWarpNames, unique, new Dictionary<string, List<string>>());
            Assert.False(actual.Changed);
            AssertRunsBitForBitIdentical(expected, actual);
        }

        // Case 3: One eligible entry initially, then empty unique -> first portal mutates, remaining portals continue.
        {
            var initialWarpNames = new List<string> { "bb01", "GL01", "10bb" };
            var expected = ExecuteRun(true, GameVersion.BFBB, "bb01", 99, portalSpecs, new List<string>(), initialWarpNames, new HashSet<string>(), new Dictionary<string, List<string>>());
            var actual = ExecuteRun(false, GameVersion.BFBB, "bb01", 99, portalSpecs, new List<string>(), initialWarpNames, new HashSet<string>(), new Dictionary<string, List<string>>());
            Assert.True(actual.Changed);
            Assert.Single(actual.Output);
            AssertRunsBitForBitIdentical(expected, actual);
        }
    }

    [Fact]
    public void SetWarpNames_ScoobyMarkerRefillsAndW026Cleanup_MatchesReferenceOracle()
    {
        var portalSpecs = Enumerable.Range(0, 12)
            .Select(i => (
                Id: (uint)(2000 + i),
                Name: $"SCOOBY_PORT_{i:D2}",
                SceneId: "b001",
                Angle: i * 15f,
                MarkerId: (uint)(7000 + i)))
            .ToList();

        var initialWarpNames = new List<string> { "w026", "b001", "c001", "620w" };
        var unique = new HashSet<string> { "w026", "b001", "c001", "f001", "g001" };
        var markers = new Dictionary<string, List<string>>
        {
            ["b001"] = ["INITIAL_B001"],
            ["c001"] = [], // empty -> triggers GetMarkerNamesScooby("c001") refill
            ["f001"] = [],
            ["g001"] = []
        };

        var expected = ExecuteRun(true, GameVersion.N100F, "w026", 2026, portalSpecs, new List<string>(), initialWarpNames, unique, markers);
        var actual = ExecuteRun(false, GameVersion.N100F, "w026", 2026, portalSpecs, new List<string>(), initialWarpNames, unique, markers);

        Assert.True(actual.Changed);
        Assert.Equal(new uint[] { new AssetID("BLOCKER_SO"), new AssetID("GUM_COND") }, actual.RemovedIds);
        AssertRunsBitForBitIdentical(expected, actual);
    }

    [Fact]
    public void SetWarpNames_MultiLevelSequentialCalls_PreservesSharedWarpNamesPoolParity()
    {
        string[] levels = ["bb01", "jf01", "gl01", "rb01", "sm01"];
        var unique = new HashSet<string> { "bb01", "jf01", "gl01", "rb01", "sm01", "bc01", "kf01" };
        var initialWarpNames = new List<string> { "bb01", "jf01", "gl01", "bb01", "rb01", "sm01", "jf01", "bc01" };
        var initialMarkers = new Dictionary<string, List<string>>
        {
            ["bb01"] = ["M1", "M2", "M3"],
            ["jf01"] = ["M4", "M5"],
            ["gl01"] = ["M6", "M7", "M8"]
        };

        var refWarpNames = new List<string>(initialWarpNames);
        var refOutput = new List<(string, string, string)>();
        var refMarkers = CloneMarkers(initialMarkers);
        var refRng = new Random(314159);

        var optWarpNames = new List<string>(initialWarpNames);
        var optOutput = new List<(string, string, string)>();
        var optMarkers = CloneMarkers(initialMarkers);
        var optRng = new Random(314159);

        foreach (var level in levels)
        {
            var portalSpecs = Enumerable.Range(0, 6)
                .Select(i => (
                    Id: (uint)(3000 + i),
                    Name: $"P_{level}_{i}",
                    SceneId: levels[(i + 1) % levels.Length],
                    Angle: i * 10f,
                    MarkerId: 0u))
                .ToList();

            var refCtx = BuildContext(GameVersion.BFBB, level, 0, portalSpecs);
            refCtx.Random = refRng;
            var optCtx = BuildContext(GameVersion.BFBB, level, 0, portalSpecs);
            optCtx.Random = optRng;

            bool refChanged = RunReferenceSetWarpNames(refCtx, new List<string>(), ref refWarpNames, ref refOutput, unique, ref refMarkers);
            bool optChanged = new WarpRandomizerPass(optCtx).SetWarpNames(new List<string>(), ref optWarpNames, ref optOutput, unique, ref optMarkers);

            Assert.Equal(refChanged, optChanged);
            Assert.Equal(refOutput, optOutput);
            Assert.Equal(refWarpNames, optWarpNames);
            Assert.Equal(refRng.Next(), optRng.Next());
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void SetWarpNames_2000Warps_AllocationInvariant_StaysSubQuadratic()
    {
        const int warpCount = 2000;
        var (portalSpecs, initialWarpNames, unique, markers) = BuildBenchmarkDataset(warpCount);

        // Warmup so JIT/static caches settle.
        for (int i = 0; i < 2; i++)
            ExecuteRun(false, GameVersion.BFBB, "bb01", 12345, portalSpecs, new List<string>(), initialWarpNames, unique, markers);

        long minAllocated = long.MaxValue;
        for (int trial = 0; trial < 3; trial++)
        {
            var ctx = BuildContext(GameVersion.BFBB, "bb01", 12345, portalSpecs);
            var pass = new WarpRandomizerPass(ctx);
            var warpNames = new List<string>(initialWarpNames);
            var warpOutput = new List<(string, string, string)>(warpCount);
            var markerNames = CloneMarkers(markers);
            var toSkip = new List<string>();

            long before = GC.GetAllocatedBytesForCurrentThread();
            bool changed = pass.SetWarpNames(toSkip, ref warpNames, ref warpOutput, unique, ref markerNames);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.True(changed);
            Assert.Equal(warpCount, warpOutput.Count);

            if (allocated < minAllocated)
                minAllocated = allocated;
        }

        output.WriteLine($"SetWarpNames 2,000 warps min allocated bytes: {minAllocated:N0} B ({minAllocated / (1024.0 * 1024.0):F2} MB)");

        // O(W * P) baseline allocates ~276 MB; O((W + P) log P) indexed pool stays well under 8 MB.
        Assert.True(
            minAllocated < 8L * 1024 * 1024,
            $"Expected < 8 MB allocated for 2,000 warps, but measured {minAllocated:N0} bytes.");
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void HeadlessMicrobenchmark_500And2000Warps_MeasuresRuntimeAndAllocations()
    {
        foreach (int size in new[] { 500, 2000 })
        {
            var (portalSpecs, initialWarpNames, unique, markers) = BuildBenchmarkDataset(size);

            // Verify bit-for-bit parity on the benchmark dataset itself.
            var expected = ExecuteRun(true, GameVersion.BFBB, "bb01", 12345, portalSpecs, new List<string>(), initialWarpNames, unique, markers);
            var actual = ExecuteRun(false, GameVersion.BFBB, "bb01", 12345, portalSpecs, new List<string>(), initialWarpNames, unique, markers);
            AssertRunsBitForBitIdentical(expected, actual);

            var baseline = MeasureWarpPass(useReference: true, portalSpecs, initialWarpNames, unique, markers, warmupTrials: 3, measuredTrials: 5);
            var optimized = MeasureWarpPass(useReference: false, portalSpecs, initialWarpNames, unique, markers, warmupTrials: 3, measuredTrials: 5);

            double speedup = baseline.MedianMs / Math.Max(optimized.MedianMs, 0.0001);
            double allocReduction = baseline.MedianBytes / Math.Max((double)optimized.MedianBytes, 1.0);

            output.WriteLine(
                $"Warps={size,4} | Baseline: median={baseline.MedianMs,8:F3} ms, mean={baseline.MeanMs,8:F3} ms, alloc={baseline.MedianBytes,11:N0} B | " +
                $"Optimized: median={optimized.MedianMs,7:F3} ms, mean={optimized.MeanMs,7:F3} ms, alloc={optimized.MedianBytes,9:N0} B | " +
                $"Speedup={speedup:F2}x, AllocReduction={allocReduction:F2}x");
        }
    }

    [Fact]
    public void WarpSkipRules_IsWarpToSameLevel_ParityAndEdgeCases()
    {
        static bool ReferenceIsWarpToSameLevel(string levelName, string warpName) =>
            levelName.ToLower().Equals(warpName.ToLower()) ||
            new string(warpName.Reverse().ToArray()).ToLower().Equals(levelName.ToLower());

        (string Level, string Warp, bool Expected)[] cases =
        [
            // Forward matches (same and mixed case)
            ("bb01", "bb01", true),
            ("bb01", "BB01", true),
            ("Bb01", "bB01", true),
            // Reversed matches (same and mixed case)
            ("bb01", "10bb", true),
            ("bb01", "10BB", true),
            ("HB01", "10bh", true),
            // Palindrome and single-char
            ("abba", "ABBA", true),
            ("a", "A", true),
            ("a", "b", false),
            // Empty strings
            ("", "", true),
            ("", "a", false),
            ("a", "", false),
            // Non-matching same-length and different-length
            ("bb01", "bb02", false),
            ("bb01", "jf01", false),
            ("bb01", "bb012", false),
            ("bb01", "bb0", false),
            ("bb01", "10bb0", false),
        ];

        foreach (var (level, warp, expected) in cases)
        {
            Assert.Equal(expected, ReferenceIsWarpToSameLevel(level, warp));
            Assert.Equal(expected, WarpSkipRules.IsWarpToSameLevel(level, warp));
        }

        // Preserve existing NullReferenceException behavior on null arguments.
        Assert.Throws<NullReferenceException>((Action)(() => WarpSkipRules.IsWarpToSameLevel(null, "bb01")));
        Assert.Throws<NullReferenceException>((Action)(() => WarpSkipRules.IsWarpToSameLevel("bb01", null)));
        Assert.Throws<NullReferenceException>((Action)(() => WarpSkipRules.IsWarpToSameLevel(null, null)));
    }

    [Fact]
    public void WarpSkipRules_PortInToSkip_ParityAndEdgeCases()
    {
        // BFBB rules (case-insensitive destination checks and exact portAssetName checks)
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "bb01", "TOHB01", "gl01", null));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "bb01", "OTHER", "BB03", []));
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "bb01", "tohb01", "bb02", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "bc01", "PORT", "HB01", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "bc02", "PORT", "Bc04", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "hb01", "PORT", "TL01", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "jf02", "PORT", "JF04", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "jf04", "PORT", "Jf02", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "jf04", "PORT", "JF80", []));

        // Scooby (N100F) rules including i001 pattern match and h002 negated check
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "i001", "TOS005", "g001", null));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "i001", "TOE001", "g001", null));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "i001", "T0F001", "g001", null));
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.N100F, "i001", "tos005", "g001", null));
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.N100F, "i001", "OTHER", "g001", null));
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.N100F, "i001", null, "g001", null));

        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.N100F, "h002", "PORT", "H001", null));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "h002", "PORT", "g001", null));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "h002", "PORT", null, null));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "h002", "PORT", "", null));

        foreach (string h001Dest in new[] { "B001", "C001", "G001", "L011", "MNU5", "O001", "P001", "R001", "S001", "W020" })
            Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "h001", "PORT", h001Dest, []));
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.N100F, "h001", "PORT", "F001", []));

        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "g001", "PORT", "H001", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "i020", "PORT", "I003", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "i005", "PORT", "R001", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "i006", "PORT", "I004", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "i006", "TOR001A", "f001", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "o006", "PORT", "H001", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "p001", "PORT", "UNTI", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "r020", "PORT", "R003", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "r021", "PORT", "R001", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "w027", "PORT", "W024", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "w028", "PORT", "w024", []));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.N100F, "s005", "PORT", null, null));

        // Null / empty destinationLevel and null / empty toSkip entries
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", null, [null, "", "hb00"]));
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", "", [null, "", "hb00"]));
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", "jf01", null));
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", "jf01", []));
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", "jf01", [null, ""]));

        // Substring and reversed substring matching in toSkip
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", "prefix_HB00_suffix", ["hb00"]));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", "prefix_00BH_suffix", ["HB00"]));
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", "prefix_jf01_suffix", ["hb00", "rb01"]));

        // Stackalloc boundary (64 chars) and heap-fallback (>64 chars) destination strings
        string exact64 = new string('a', 30) + "00BH" + new string('z', 30);
        Assert.Equal(64, exact64.Length);
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", exact64, ["hb00"]));
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", exact64, ["jf99"]));

        string longForward = new string('x', 40) + "HB00" + new string('y', 40);
        string longReversed = new string('x', 40) + "00bH" + new string('y', 40);
        Assert.True(longForward.Length > 64);
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", longForward, [null, "", "hb00"]));
        Assert.True(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", longReversed, [null, "", "HB00"]));
        Assert.False(WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT", longForward, [null, "", "jf99"]));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void WarpSkipRules_HotPaths_AllocateZeroBytes()
    {
        var toSkip = new List<string> { null, "", "hb00", "mnu3", "b001" };
        bool sink = false;

        AllocationAssert.ZeroBytes(() =>
        {
            for (int i = 0; i < 200; i++)
            {
                sink ^= WarpSkipRules.IsWarpToSameLevel("bb01", "BB01");
                sink ^= WarpSkipRules.IsWarpToSameLevel("bb01", "10BB");
                sink ^= WarpSkipRules.IsWarpToSameLevel("bb01", "jf01");
                sink ^= WarpSkipRules.IsWarpToSameLevel("bb01", "jf012");

                sink ^= WarpSkipRules.PortInToSkip(GameVersion.BFBB, "bb01", "PORT_A", "bb02", toSkip);
                sink ^= WarpSkipRules.PortInToSkip(GameVersion.BFBB, "gl01", "PORT_B", "00BH", toSkip);
                sink ^= WarpSkipRules.PortInToSkip(GameVersion.N100F, "i001", "TOS005", "g001", toSkip);
                sink ^= WarpSkipRules.PortInToSkip(GameVersion.N100F, "i001", "OTHER", "g001", toSkip);
                sink ^= WarpSkipRules.PortInToSkip(GameVersion.N100F, "h001", "PORT_C", "f001", toSkip);
                sink ^= WarpSkipRules.PortInToSkip(GameVersion.N100F, "h002", "PORT_D", "H001", toSkip);
                sink ^= WarpSkipRules.PortInToSkip(GameVersion.TSSM, "jk02", "OTHER", "jk01", toSkip);
            }
        });

        // Prevent dead-code elimination of the loop result.
        Assert.True(sink || !sink);
    }

    private static (
        List<(uint Id, string Name, string SceneId, float Angle, uint MarkerId)> PortalSpecs,
        List<string> InitialWarpNames,
        HashSet<string> Unique,
        Dictionary<string, List<string>> Markers)
        BuildBenchmarkDataset(int count)
    {
        var levelCodes = Enumerable.Range(0, 64)
            .Select(i => $"LV{i:D2}")
            .ToArray();

        var portalSpecs = new List<(uint, string, string, float, uint)>(count);
        var initialWarpNames = new List<string>(count);

        for (int i = 0; i < count; i++)
        {
            string srcDest = levelCodes[i % levelCodes.Length];
            portalSpecs.Add(((uint)(10000 + i), $"PORT_{i:D4}", srcDest, 0f, 0u));

            // Mix ~10% same-level entries (forward & reversed) with duplicate eligible level codes.
            if (i % 10 == 0)
                initialWarpNames.Add(i % 20 == 0 ? "bb01" : "10BB");
            else
                initialWarpNames.Add(levelCodes[i % levelCodes.Length]);
        }

        var unique = new HashSet<string>(levelCodes) { "bb01" };
        var markers = new Dictionary<string, List<string>>();

        return (portalSpecs, initialWarpNames, unique, markers);
    }

    private static (double MedianMs, double MeanMs, long MedianBytes) MeasureWarpPass(
        bool useReference,
        List<(uint Id, string Name, string SceneId, float Angle, uint MarkerId)> portalSpecs,
        List<string> initialWarpNames,
        HashSet<string> unique,
        Dictionary<string, List<string>> markers,
        int warmupTrials,
        int measuredTrials)
    {
        var toSkip = new List<string>();

        for (int i = 0; i < warmupTrials; i++)
        {
            var ctx = BuildContext(GameVersion.BFBB, "bb01", 12345, portalSpecs);
            var warpNames = new List<string>(initialWarpNames);
            var warpOutput = new List<(string, string, string)>(portalSpecs.Count);
            var markerNames = CloneMarkers(markers);
            if (useReference)
                RunReferenceSetWarpNames(ctx, toSkip, ref warpNames, ref warpOutput, unique, ref markerNames);
            else
                new WarpRandomizerPass(ctx).SetWarpNames(toSkip, ref warpNames, ref warpOutput, unique, ref markerNames);
        }

        var timesMs = new double[measuredTrials];
        var allocBytes = new long[measuredTrials];

        for (int i = 0; i < measuredTrials; i++)
        {
            var ctx = BuildContext(GameVersion.BFBB, "bb01", 12345, portalSpecs);
            var pass = new WarpRandomizerPass(ctx);
            var warpNames = new List<string>(initialWarpNames);
            var warpOutput = new List<(string, string, string)>(portalSpecs.Count);
            var markerNames = CloneMarkers(markers);

            long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            if (useReference)
                RunReferenceSetWarpNames(ctx, toSkip, ref warpNames, ref warpOutput, unique, ref markerNames);
            else
                pass.SetWarpNames(toSkip, ref warpNames, ref warpOutput, unique, ref markerNames);
            sw.Stop();
            long afterAlloc = GC.GetAllocatedBytesForCurrentThread();

            timesMs[i] = sw.Elapsed.TotalMilliseconds;
            allocBytes[i] = afterAlloc - beforeAlloc;
        }

        Array.Sort(timesMs);
        Array.Sort(allocBytes);

        return (
            MedianMs: timesMs[measuredTrials / 2],
            MeanMs: timesMs.Average(),
            MedianBytes: allocBytes[measuredTrials / 2]);
    }
}
