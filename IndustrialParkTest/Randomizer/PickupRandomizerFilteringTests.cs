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
using LegacyLink = IndustrialPark.Assets.Link;
using SharpVector3 = SharpDX.Vector3;

namespace IndustrialParkTest.Randomizer;

public sealed class PickupRandomizerFilteringTests
{
    private readonly ITestOutputHelper output;

    public PickupRandomizerFilteringTests(ITestOutputHelper output)
    {
        this.output = output;
    }

    private sealed class MinimalPickupContext : IRandomizerArchiveContext
    {
        private readonly List<AssetHost> orderedHosts = new();
        private readonly Dictionary<uint, AssetHost> hostsById = new();

        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public string LevelName { get; set; } = "hb02";
        public string CurrentFilePath { get; set; } = "/fake/hb02.hip";
        public string EditorFilesFolder { get; set; } = "/fake/editor_files";
        public Random Random { get; set; } = new Random(12345);
        public List<AssetHost> CommittedHosts { get; } = new();

        public AssetHost AddHost(AssetHost host)
        {
            orderedHosts.Add(host);
            hostsById[host.AssetID] = host;
            return host;
        }

        public AssetHost AddPickup(string name, Vector3 position = default, uint pickupHash = 0x1111u, uint? idOverride = null)
        {
            uint id = idOverride ?? BKDRHash.Calculate(name);
            var asset = new PickupAsset
            {
                Id = new AssetId(id),
                Name = name,
                Position = position,
                PickupHash = pickupHash
            };
            var host = AssetHost.FromEvilHop(asset, Game, Platform);
            return AddHost(host);
        }

        public bool ContainsAsset(uint assetId) => hostsById.ContainsKey(assetId);
        public bool ContainsAssetWithType(AssetType assetType) => orderedHosts.Any(h => h.AssetType == assetType);
        public bool ContainsAssetWithType(AssetKind kind) => orderedHosts.Any(h => h.AssetKind == kind);
        public AssetHost GetAssetHost(uint assetId) => hostsById[assetId];
        public IReadOnlyList<AssetHost> GetAssetHosts() => orderedHosts;
        public IEnumerable<AssetHost> RawHosts => orderedHosts;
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

        public List<AssetHost> GetHostsByType(AssetType assetType) => orderedHosts.Where(h => h.AssetType == assetType).ToList();
        public List<AssetHost> GetHostsByKind(AssetKind kind) => orderedHosts.Where(h => h.AssetKind == kind).ToList();
        public List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes) => orderedHosts.Where(h => Array.IndexOf(assetTypes, h.AssetType) >= 0).ToList();
        public List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate) => orderedHosts.Where(predicate).ToList();

        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>();
            foreach (var h in orderedHosts)
                if (h.AssetType == assetType && h.TryGetEvilHopAsset(out T asset))
                    result.Add((h, asset));
            return result;
        }

        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>();
            foreach (var h in orderedHosts)
                if (h.AssetKind == kind && h.TryGetEvilHopAsset(out T asset))
                    result.Add((h, asset));
            return result;
        }

        public void CommitAssetHost(AssetHost host) => CommittedHosts.Add(host);

        public void CommitAssetHosts(IEnumerable<AssetHost> committed)
        {
            foreach (var h in committed)
                CommittedHosts.Add(h);
        }

        public void RemoveAsset(uint assetId) => hostsById.Remove(assetId);
        public void RemoveIfContains(uint assetId) => hostsById.Remove(assetId);
        public AssetHost AddNewAssetHost(AssetHost host, int layerIndex = -1) => AddHost(host);
        public int GetLayerFromAssetID(uint assetId) => 0;
        public AssetHost PlaceTemplateHost(AssetTemplate template, string assetName = null, Vector3 position = default) => throw new NotSupportedException();
        public AssetHost DuplicateHost(AssetHost host) => host;
        public bool TryGetPayloadData(AssetHost host, out byte[] data) { data = null; return false; }
        public bool SetPayloadData(AssetHost host, byte[] data) => false;
        public IEnumerable<uint> ImportHipFile(string hipFileName, bool overwrite = true) => Array.Empty<uint>();
        public bool TryGetRemovableAssetIds(string hipFileName, out uint[] assetIds) { assetIds = null; return false; }
    }

    private static bool LegacyShouldRemoveBfbbHb02RedPickup(string assetName)
    {
        if (!assetName.Contains("RED"))
            return false;

        int shinyNum = Convert.ToInt32(assetName.Split('_')[2]);
        return shinyNum >= 32 && shinyNum <= 47 && shinyNum != 42;
    }

    [Theory]
    [InlineData("SHINY_RED_31", false)]
    [InlineData("SHINY_RED_32", true)]
    [InlineData("SHINY_RED_41", true)]
    [InlineData("SHINY_RED_42", false)]
    [InlineData("SHINY_RED_43", true)]
    [InlineData("SHINY_RED_47", true)]
    [InlineData("SHINY_RED_48", false)]
    [InlineData("SHINY_RED_032", true)]
    [InlineData("SHINY_RED_042", false)]
    [InlineData("SHINY_RED_047", true)]
    [InlineData("SHINY_RED_35_EXTRA", true)]
    [InlineData("SHINY_RED_42_EXTRA", false)]
    [InlineData("SHINY_RED_35_A_B", true)]
    [InlineData("_RED_35", true)]
    [InlineData("__35_RED", true)]
    [InlineData("__42_RED", false)]
    [InlineData("SHINY_RED_ 35 ", true)]
    [InlineData("SHINY_RED_+35", true)]
    [InlineData("SHINY_RED_-35", false)]
    [InlineData("SHINY_red_35", false)]
    [InlineData("SHINY_Red_35", false)]
    [InlineData("SHINY_BLUE_35", false)]
    [InlineData("PICKUP_35", false)]
    [InlineData("", false)]
    public void ShouldRemoveBfbbHb02RedPickup_MatchesLegacyOracle(string assetName, bool expected)
    {
        Assert.Equal(expected, LegacyShouldRemoveBfbbHb02RedPickup(assetName));
        Assert.Equal(expected, PickupRandomizerPass.ShouldRemoveBfbbHb02RedPickup(assetName));
    }

    [Theory]
    [InlineData("RED", typeof(IndexOutOfRangeException))]
    [InlineData("RED_35", typeof(IndexOutOfRangeException))]
    [InlineData("SHINY_RED_", typeof(FormatException))]
    [InlineData("SHINY_RED__35", typeof(FormatException))]
    [InlineData("SHINY_RED_ABC", typeof(FormatException))]
    [InlineData("SHINY_RED_99999999999999999999", typeof(OverflowException))]
    public void ShouldRemoveBfbbHb02RedPickup_MalformedNames_MatchLegacyExceptionType(string assetName, Type expectedExceptionType)
    {
        var legacyEx = Record.Exception((Action)(() => _ = LegacyShouldRemoveBfbbHb02RedPickup(assetName)));
        var actualEx = Record.Exception((Action)(() => _ = PickupRandomizerPass.ShouldRemoveBfbbHb02RedPickup(assetName)));

        Assert.NotNull(legacyEx);
        Assert.NotNull(actualEx);
        Assert.IsType(expectedExceptionType, legacyEx);
        Assert.IsType(expectedExceptionType, actualEx);
    }

    [Fact]
    public void VerifyPickupsBFBB_Hb01_Hb02_Bb01_Gl01_Sm02_PreservesOrderAndExactFiltering()
    {
        // hb01: exact names + contains substrings (case-sensitive)
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.BFBB, LevelName = "hb01" };
            var hosts = new List<AssetHost>
            {
                ctx.AddPickup("KEEP_01"),
                ctx.AddPickup("GREENSHINY_PICKUP_02"),
                ctx.AddPickup("GREENSHINY_PICKUP_02_EXTRA"), // exact match only -> keep
                ctx.AddPickup("GREENSHINY_PICKUP_03"),
                ctx.AddPickup("GS_MRKRABS_PICKUP_01"),
                ctx.AddPickup("KEEP_02"),
                ctx.AddPickup("GREENSHINY_PICKUP_18"),
                ctx.AddPickup("GREENSHINY_PICKUP_20"),
                ctx.AddPickup("YELLOWSHINY_PICKUP_21"),
                ctx.AddPickup("MY_GS_PATRICK_PICKUP_X"),
                ctx.AddPickup("gs_patrick_pickup_lower"), // case-sensitive -> keep
                ctx.AddPickup("KEEP_03")
            };

            var pass = new PickupRandomizerPass(ctx);
            pass.VerifyPickupsBFBB(hosts);

            Assert.Equal(
                ["KEEP_01", "GREENSHINY_PICKUP_02_EXTRA", "KEEP_02", "gs_patrick_pickup_lower", "KEEP_03"],
                hosts.Select(h => h.AssetName).ToArray());
        }

        // hb02: red pickup range [32..47] excluding 42
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.BFBB, LevelName = "hb02" };
            var hosts = new List<AssetHost>
            {
                ctx.AddPickup("SHINY_RED_31"),
                ctx.AddPickup("SHINY_RED_32"),
                ctx.AddPickup("SHINY_BLUE_35"),
                ctx.AddPickup("SHINY_RED_41_TAG"),
                ctx.AddPickup("SHINY_RED_42"),
                ctx.AddPickup("SHINY_RED_43"),
                ctx.AddPickup("SHINY_red_44"),
                ctx.AddPickup("SHINY_RED_47"),
                ctx.AddPickup("SHINY_RED_48"),
                ctx.AddPickup("_RED_36")
            };

            var pass = new PickupRandomizerPass(ctx);
            pass.VerifyPickupsBFBB(hosts);

            Assert.Equal(
                ["SHINY_RED_31", "SHINY_BLUE_35", "SHINY_RED_42", "SHINY_red_44", "SHINY_RED_48"],
                hosts.Select(h => h.AssetName).ToArray());
        }

        // bb01
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.BFBB, LevelName = "bb01" };
            var hosts = new List<AssetHost>
            {
                ctx.AddPickup("SHINY_RED_017"),
                ctx.AddPickup("SHINY_RED_018"),
                ctx.AddPickup("SHINY_RED_019"),
                ctx.AddPickup("SHINY_RED_020")
            };

            var pass = new PickupRandomizerPass(ctx);
            pass.VerifyPickupsBFBB(hosts);

            Assert.Equal(["SHINY_RED_017", "SHINY_RED_020"], hosts.Select(h => h.AssetName).ToArray());
        }

        // gl01: removes SHINY_YELLOW_004 and raises GOLDENSPATULA_04 by Y+2
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.BFBB, LevelName = "gl01" };
            var hosts = new List<AssetHost>
            {
                ctx.AddPickup("SHINY_YELLOW_004", new Vector3(1f, 2f, 3f)),
                ctx.AddPickup("GOLDENSPATULA_04", new Vector3(10f, 20f, 30f)),
                ctx.AddPickup("KEEP_GL01", new Vector3(4f, 5f, 6f))
            };

            var pass = new PickupRandomizerPass(ctx);
            pass.VerifyPickupsBFBB(hosts);

            Assert.Equal(["GOLDENSPATULA_04", "KEEP_GL01"], hosts.Select(h => h.AssetName).ToArray());
            Assert.True(hosts[0].TryGetEvilHopAsset(out PickupAsset spatula));
            Assert.Equal(new Vector3(10f, 22f, 30f), spatula.Position);
        }

        // sm02
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.BFBB, LevelName = "sm02" };
            var hosts = new List<AssetHost>
            {
                ctx.AddPickup("PU_SHINY_RED"),
                ctx.AddPickup("KEEP_A"),
                ctx.AddPickup("PU_SHINY_GREEN"),
                ctx.AddPickup("PU_SHINY_YELLOW"),
                ctx.AddPickup("KEEP_B"),
                ctx.AddPickup("PU_SHINY_BLUE"),
                ctx.AddPickup("PU_SHINY_PURPLE")
            };

            var pass = new PickupRandomizerPass(ctx);
            pass.VerifyPickupsBFBB(hosts);

            Assert.Equal(["KEEP_A", "KEEP_B"], hosts.Select(h => h.AssetName).ToArray());
        }
    }

    [Theory]
    [InlineData("jf01")]
    [InlineData("bc01")]
    [InlineData("rb03")]
    [InlineData("sm01")]
    public void VerifyPickupsBFBB_MountLinkedLevels_FiltersEvilHopAndLegacyMountPickupsInOrder(string levelName)
    {
        var ctx = new MinimalPickupContext { Game = GameVersion.BFBB, LevelName = levelName };

        var keepEvil = ctx.AddPickup("KEEP_EVIL_01");
        var mountEvilAsset = new PickupAsset
        {
            Id = new AssetId(BKDRHash.Calculate("MOUNT_EVIL")),
            Name = "MOUNT_EVIL",
            Position = new Vector3(1f, 2f, 3f)
        };
        mountEvilAsset.Links.Add(RandomizerEvilHopHelpers.CreateEvilLink(BFBBEvent.SceneBegin, BFBBEvent.Mount, 99u));
        var mountEvil = ctx.AddHost(AssetHost.FromEvilHop(mountEvilAsset, GameVersion.BFBB, Platform.GameCube));

        var nonMountEvilAsset = new PickupAsset
        {
            Id = new AssetId(BKDRHash.Calculate("NON_MOUNT_EVIL")),
            Name = "NON_MOUNT_EVIL",
            Position = new Vector3(4f, 5f, 6f)
        };
        nonMountEvilAsset.Links.Add(RandomizerEvilHopHelpers.CreateEvilLink(BFBBEvent.SceneBegin, BFBBEvent.Visible, 99u));
        var nonMountEvil = ctx.AddHost(AssetHost.FromEvilHop(nonMountEvilAsset, GameVersion.BFBB, Platform.GameCube));

        var mountEvil2Asset = new PickupAsset
        {
            Id = new AssetId(BKDRHash.Calculate("MOUNT_EVIL_2")),
            Name = "MOUNT_EVIL_2",
            Position = new Vector3(7f, 8f, 9f)
        };
        mountEvil2Asset.Links.Add(RandomizerEvilHopHelpers.CreateEvilLink(BFBBEvent.SceneBegin, BFBBEvent.Mount, 99u));
        var mountEvil2 = ctx.AddHost(AssetHost.FromEvilHop(mountEvil2Asset, GameVersion.BFBB, Platform.GameCube));

        var keepEvil2Asset = new PickupAsset
        {
            Id = new AssetId(BKDRHash.Calculate("KEEP_EVIL_2")),
            Name = "KEEP_EVIL_2",
            Position = new Vector3(10f, 11f, 12f)
        };
        keepEvil2Asset.Links.Add(RandomizerEvilHopHelpers.CreateEvilLink(BFBBEvent.SceneBegin, BFBBEvent.Visible, 99u));
        var keepEvil2 = ctx.AddHost(AssetHost.FromEvilHop(keepEvil2Asset, GameVersion.BFBB, Platform.GameCube));

        var hosts = new List<AssetHost> { keepEvil, mountEvil, nonMountEvil, mountEvil2, keepEvil2 };

        var pass = new PickupRandomizerPass(ctx);
        pass.VerifyPickupsBFBB(hosts);

        Assert.Equal(
            ["KEEP_EVIL_01", "NON_MOUNT_EVIL", "KEEP_EVIL_2"],
            hosts.Select(h => h.AssetName).ToArray());
    }

    [Theory]
    [InlineData("am04")]
    [InlineData("b101")]
    [InlineData("b201")]
    [InlineData("b301")]
    [InlineData("b401")]
    [InlineData("bb01")]
    [InlineData("de02")]
    [InlineData("fb01")]
    [InlineData("fb02")]
    [InlineData("fb03")]
    [InlineData("gg02")]
    [InlineData("pt02")]
    [InlineData("pt03")]
    [InlineData("sc02")]
    [InlineData("tr01")]
    [InlineData("tt02")]
    public void VerifyPickupsMovie_All16Levels_FiltersHash0x60F808B7AndPreservesOrder(string levelName)
    {
        var ctx = new MinimalPickupContext { Game = GameVersion.TSSM, LevelName = levelName };
        var hosts = new List<AssetHost>
        {
            ctx.AddPickup("KEEP_1", pickupHash: 0x11111111u),
            ctx.AddPickup("FILTER_1", pickupHash: 0x60F808B7u),
            ctx.AddPickup("FILTER_2", pickupHash: 0x60F808B7u),
            ctx.AddPickup("KEEP_2", pickupHash: 0x22222222u),
            ctx.AddPickup("FILTER_3", pickupHash: 0x60F808B7u),
            ctx.AddPickup("KEEP_3", pickupHash: 0x33333333u)
        };

        var pass = new PickupRandomizerPass(ctx);
        pass.VerifyPickupsMovie(hosts);

        Assert.Equal(["KEEP_1", "KEEP_2", "KEEP_3"], hosts.Select(h => h.AssetName).ToArray());
    }

    [Fact]
    public void VerifyPickupsMovie_UnlistedLevel_LeavesAllPickupsIntact()
    {
        var ctx = new MinimalPickupContext { Game = GameVersion.TSSM, LevelName = "bb02" };
        var hosts = new List<AssetHost>
        {
            ctx.AddPickup("PKUP_1", pickupHash: 0x60F808B7u),
            ctx.AddPickup("PKUP_2", pickupHash: 0x11111111u)
        };

        var pass = new PickupRandomizerPass(ctx);
        pass.VerifyPickupsMovie(hosts);

        Assert.Equal(["PKUP_1", "PKUP_2"], hosts.Select(h => h.AssetName).ToArray());
    }

    [Fact]
    public void VerifyPickupsScooby_AllLevelRulesAndKeyFiltering_PreservesOrderAndSkipSpringsSemantics()
    {
        // e002: SLIPPERS + LAMPSHADE
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.N100F, LevelName = "e002" };
            var hosts = new List<AssetHost>
            {
                ctx.AddPickup("KEEP_01"),
                ctx.AddPickup("PKUP_SLIPPERS_01"),
                ctx.AddPickup("PKUP_LAMPSHADE_01"),
                ctx.AddPickup("KEEP_02"),
                ctx.AddPickup("slippers_lower"),
                ctx.AddPickup("PKUP_LAMPSHADE_02"),
                ctx.AddPickup("KEEP_03")
            };

            var pass = new PickupRandomizerPass(ctx);
            pass.VerifyPickupsScooby(hosts, skipSprings: false);

            Assert.Equal(["KEEP_01", "KEEP_02", "slippers_lower", "KEEP_03"], hosts.Select(h => h.AssetName).ToArray());
        }

        // f010: skipSprings true vs false
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.N100F, LevelName = "f010" };
            var h1 = ctx.AddPickup("KEEP_01");
            var h2 = ctx.AddPickup("PKUP_SPRINGS_01");
            var h3 = ctx.AddPickup("KEEP_02");

            var pass = new PickupRandomizerPass(ctx);

            var withSkip = new List<AssetHost> { h1, h2, h3 };
            pass.VerifyPickupsScooby(withSkip, skipSprings: true);
            Assert.Equal(["KEEP_01", "KEEP_02"], withSkip.Select(h => h.AssetName).ToArray());

            var withoutSkip = new List<AssetHost> { h1, h2, h3 };
            pass.VerifyPickupsScooby(withoutSkip, skipSprings: false);
            Assert.Equal(["KEEP_01", "PKUP_SPRINGS_01", "KEEP_02"], withoutSkip.Select(h => h.AssetName).ToArray());
        }

        // g009: FLOAT + DontRandomizeKeys (hash 0x6F24CBD8)
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.N100F, LevelName = "g009" };
            var hosts = new List<AssetHost>
            {
                ctx.AddPickup("KEEP_01", pickupHash: 0x1111u),
                ctx.AddPickup("PKUP_FLOAT_01", pickupHash: 0x1111u),
                ctx.AddPickup("KEY_01", pickupHash: 0x6F24CBD8u),
                ctx.AddPickup("KEEP_02", pickupHash: 0x2222u)
            };

            var pass = new PickupRandomizerPass(ctx);
            pass.VerifyPickupsScooby(hosts, skipSprings: false);

            Assert.Equal(["KEEP_01", "KEEP_02"], hosts.Select(h => h.AssetName).ToArray());
        }

        // o008 (BOOTS) and w028 (GUMMACHINE)
        foreach (var (level, excludedName) in new[] { ("o008", "PKUP_BOOTS_01"), ("w028", "PKUP_GUMMACHINE_01") })
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.N100F, LevelName = level };
            var hosts = new List<AssetHost>
            {
                ctx.AddPickup("KEEP_A"),
                ctx.AddPickup(excludedName),
                ctx.AddPickup("KEEP_B")
            };

            var pass = new PickupRandomizerPass(ctx);
            pass.VerifyPickupsScooby(hosts, skipSprings: false);

            Assert.Equal(["KEEP_A", "KEEP_B"], hosts.Select(h => h.AssetName).ToArray());
        }
    }

    [Fact]
    public void RandomizePickupPositions_BfbbHb02_And_PlanScoobyPickupPositions_EndToEndSeededParity()
    {
        // BFBB hb02 end-to-end: excluded red pickups keep original positions, remaining pickups shuffle deterministically.
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.BFBB, LevelName = "hb02", Random = new Random(777) };
            var keep1 = ctx.AddPickup("SHINY_RED_31", new Vector3(1f, 0f, 0f));
            var excl1 = ctx.AddPickup("SHINY_RED_32", new Vector3(100f, 0f, 0f));
            var keep2 = ctx.AddPickup("SHINY_RED_42", new Vector3(2f, 0f, 0f));
            var excl2 = ctx.AddPickup("SHINY_RED_47", new Vector3(200f, 0f, 0f));
            var keep3 = ctx.AddPickup("SHINY_BLUE_35", new Vector3(3f, 0f, 0f));

            var pass = new PickupRandomizerPass(ctx);
            Assert.True(pass.RandomizePickupPositions(skipSprings: false));

            Assert.True(excl1.TryGetEvilHopAsset(out PickupAsset excl1Asset));
            Assert.True(excl2.TryGetEvilHopAsset(out PickupAsset excl2Asset));
            Assert.Equal(new Vector3(100f, 0f, 0f), excl1Asset.Position);
            Assert.Equal(new Vector3(200f, 0f, 0f), excl2Asset.Position);

            var keptHosts = new[] { keep1, keep2, keep3 };
            var expectedRng = new Random(777);
            var pool = new List<Vector3> { new(1f, 0f, 0f), new(2f, 0f, 0f), new(3f, 0f, 0f) };
            foreach (var h in keptHosts)
            {
                int idx = expectedRng.Next(0, pool.Count);
                Assert.True(h.TryGetEvilHopAsset(out PickupAsset pa));
                Assert.Equal(pool[idx], pa.Position);
                pool.RemoveAt(idx);
            }
        }

        // Scooby e002 end-to-end PlanScoobyPickupPositions
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.N100F, LevelName = "e002", Random = new Random(888) };
            var keep1 = ctx.AddPickup("SNACK_01", new Vector3(10f, 0f, 0f));
            var excl1 = ctx.AddPickup("PKUP_SLIPPERS", new Vector3(99f, 0f, 0f));
            var keep2 = ctx.AddPickup("SNACK_02", new Vector3(20f, 0f, 0f));
            var excl2 = ctx.AddPickup("PKUP_LAMPSHADE", new Vector3(88f, 0f, 0f));
            var keep3 = ctx.AddPickup("SNACK_03", new Vector3(30f, 0f, 0f));

            var pass = new PickupRandomizerPass(ctx);
            var planned = pass.PlanScoobyPickupPositions(skipSprings: false, TestContext.Current.CancellationToken);

            Assert.NotNull(planned);
            Assert.Equal(3, planned.Count);
            Assert.False(planned.ContainsKey(excl1.AssetID));
            Assert.False(planned.ContainsKey(excl2.AssetID));

            var expectedRng = new Random(888);
            var pool = new List<Vector3> { new(10f, 0f, 0f), new(20f, 0f, 0f), new(30f, 0f, 0f) };
            foreach (var h in new[] { keep1, keep2, keep3 })
            {
                int idx = expectedRng.Next(0, pool.Count);
                Assert.Equal(pool[idx], planned[h.AssetID]);
                pool.RemoveAt(idx);
            }
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ShouldRemoveBfbbHb02RedPickup_SteadyState_AllocatesZeroBytes()
    {
        string[] samples =
        [
            "SHINY_RED_31",
            "SHINY_RED_32",
            "SHINY_RED_42",
            "SHINY_RED_47",
            "SHINY_RED_35_EXTRA",
            "_RED_36",
            "SHINY_BLUE_35",
            "SHINY_red_35"
        ];

        bool sink = false;
        AllocationAssert.ZeroBytes(
            () =>
            {
                for (int i = 0; i < samples.Length; i++)
                    sink ^= PickupRandomizerPass.ShouldRemoveBfbbHb02RedPickup(samples[i]);
            },
            warmupIterations: 64,
            measuredTrials: 8);

        _ = sink;
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void VerifyPickups_BfbbHb02_Hb01_Jf01_Movie_Scooby_SteadyState_AllocatesZeroBytes()
    {
        // BFBB hb02 with 4,000 red pickups (half removed, half kept) -> 0 bytes allocated!
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.BFBB, LevelName = "hb02" };
            var template = BuildHb02RedPickups(ctx, 4000);
            var buffer = new List<AssetHost>(template.Count);
            var pass = new PickupRandomizerPass(ctx);

            AllocationAssert.ZeroBytes(
                action: () => pass.VerifyPickupsBFBB(buffer),
                beforeEach: () =>
                {
                    buffer.Clear();
                    buffer.AddRange(template);
                },
                warmupIterations: 35,
                measuredTrials: 8);

            Assert.Equal(2000, buffer.Count);
        }

        // BFBB hb01 (RemovePickupHostsByName + RemovePickupHostsByContains) -> 0 bytes!
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.BFBB, LevelName = "hb01" };
            var template = new List<AssetHost>(256);
            for (int i = 0; i < 256; i++)
            {
                string name = (i % 4) switch
                {
                    0 => "GREENSHINY_PICKUP_02",
                    1 => $"GS_MRKRABS_PICKUP_{i}",
                    _ => $"KEEP_HB01_{i}"
                };
                template.Add(ctx.AddPickup(name, idOverride: (uint)(i + 1)));
            }

            var buffer = new List<AssetHost>(template.Count);
            var pass = new PickupRandomizerPass(ctx);

            AllocationAssert.ZeroBytes(
                action: () => pass.VerifyPickupsBFBB(buffer),
                beforeEach: () =>
                {
                    buffer.Clear();
                    buffer.AddRange(template);
                },
                warmupIterations: 35,
                measuredTrials: 8);

            Assert.Equal(128, buffer.Count);
        }

        // Movie am04 -> 0 bytes!
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.TSSM, LevelName = "am04" };
            var template = new List<AssetHost>(256);
            for (int i = 0; i < 256; i++)
                template.Add(ctx.AddPickup($"MOVIE_PKUP_{i}", pickupHash: (i & 1) == 0 ? 0x60F808B7u : 0x1111u, idOverride: (uint)(i + 1)));

            var buffer = new List<AssetHost>(template.Count);
            var pass = new PickupRandomizerPass(ctx);

            AllocationAssert.ZeroBytes(
                action: () => pass.VerifyPickupsMovie(buffer),
                beforeEach: () =>
                {
                    buffer.Clear();
                    buffer.AddRange(template);
                },
                warmupIterations: 35,
                measuredTrials: 8);

            Assert.Equal(128, buffer.Count);
        }

        // Scooby e002 -> 0 bytes!
        {
            var ctx = new MinimalPickupContext { Game = GameVersion.N100F, LevelName = "e002" };
            var template = new List<AssetHost>(256);
            for (int i = 0; i < 256; i++)
            {
                string name = (i % 4) switch
                {
                    0 => $"PKUP_SLIPPERS_{i}",
                    1 => $"PKUP_LAMPSHADE_{i}",
                    _ => $"SNACK_{i}"
                };
                template.Add(ctx.AddPickup(name, idOverride: (uint)(i + 1)));
            }

            var buffer = new List<AssetHost>(template.Count);
            var pass = new PickupRandomizerPass(ctx);

            AllocationAssert.ZeroBytes(
                action: () => pass.VerifyPickupsScooby(buffer, skipSprings: false),
                beforeEach: () =>
                {
                    buffer.Clear();
                    buffer.AddRange(template);
                },
                warmupIterations: 35,
                measuredTrials: 8);

            Assert.Equal(128, buffer.Count);
        }
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void HeadlessMicrobenchmark_Hb02Filtering_4000Hosts_ComparesLegacyVsOptimized()
    {
        const int hostCount = 4000;
        const int warmupTrials = 40;
        const int measuredTrials = 15;

        var ctx = new MinimalPickupContext { Game = GameVersion.BFBB, LevelName = "hb02" };
        var template = BuildHb02RedPickups(ctx, hostCount);
        var pass = new PickupRandomizerPass(ctx);
        var buffer = new List<AssetHost>(hostCount);

        static void RunLegacyHb02(List<AssetHost> assets)
        {
            for (int i = 0; i < assets.Count; i++)
            {
                if (assets[i].AssetName.Contains("RED"))
                {
                    int shinyNum = Convert.ToInt32(assets[i].AssetName.Split('_')[2]);
                    if (shinyNum >= 32 && shinyNum <= 47 && shinyNum != 42)
                    {
                        assets.RemoveAt(i);
                        i--;
                    }
                }
            }
        }

        (double MedianMs, long MinBytes) Measure(Action<List<AssetHost>> filter)
        {
            for (int i = 0; i < warmupTrials; i++)
            {
                buffer.Clear();
                buffer.AddRange(template);
                filter(buffer);
            }

            var times = new double[measuredTrials];
            long minBytes = long.MaxValue;
            var sw = new Stopwatch();

            for (int t = 0; t < measuredTrials; t++)
            {
                buffer.Clear();
                buffer.AddRange(template);

                long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                sw.Restart();
                filter(buffer);
                sw.Stop();
                long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

                times[t] = sw.Elapsed.TotalMilliseconds;
                if (allocDelta < minBytes)
                    minBytes = allocDelta;
            }

            Array.Sort(times);
            return (times[measuredTrials / 2], minBytes);
        }

        var legacy = Measure(RunLegacyHb02);
        var optimized = Measure(pass.VerifyPickupsBFBB);

        output.WriteLine($"BFBB hb02 ({hostCount} hosts) Legacy    : median={legacy.MedianMs:F3} ms, minAlloc={legacy.MinBytes:N0} B");
        output.WriteLine($"BFBB hb02 ({hostCount} hosts) Optimized : median={optimized.MedianMs:F3} ms, minAlloc={optimized.MinBytes:N0} B (speedup={legacy.MedianMs / Math.Max(optimized.MedianMs, 0.0001):F2}x)");

        // Deterministic allocation invariant: legacy allocates per-pickup split arrays + substrings; optimized allocates 0 B.
        Assert.True(legacy.MinBytes > 0);
        Assert.Equal(0L, optimized.MinBytes);
    }

    private static List<AssetHost> BuildHb02RedPickups(MinimalPickupContext ctx, int count)
    {
        var list = new List<AssetHost>(count);
        for (int i = 0; i < count; i++)
        {
            // Half match [32..47] excluding 42 (35), half kept (42)
            string name = (i & 1) == 0 ? $"SHINY_RED_35_{i:D4}" : $"SHINY_RED_42_{i:D4}";
            list.Add(ctx.AddPickup(name, idOverride: (uint)(i + 1)));
        }
        return list;
    }
}
