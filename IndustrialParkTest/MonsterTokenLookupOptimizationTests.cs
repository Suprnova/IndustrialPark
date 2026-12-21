using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;
using EvilAsset = EvilHop.Assets.Asset;
using SharpVector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class MonsterTokenLookupOptimizationTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_monster_tokens_{Guid.NewGuid():N}");

    public MonsterTokenLookupOptimizationTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    private sealed class CountingRandomizerArchiveContext : IRandomizerArchiveContext
    {
        private readonly List<AssetHost> orderedHosts = new();
        private readonly Dictionary<uint, AssetHost> hostsById = new();
        private readonly Dictionary<uint, byte[]> payloads = new();

        public int GetHostsWhereCalls { get; private set; }
        public Dictionary<AssetType, int> GetHostsByTypeCalls { get; } = new();
        public int GetHostsByKindCalls { get; private set; }
        public int GetHostsByTypesCalls { get; private set; }

        public GameVersion Game { get; set; } = GameVersion.N100F;
        public Platform Platform { get; set; } = Platform.GameCube;
        public string LevelName { get; set; } = "e001";
        public string CurrentFilePath { get; set; } = "/fake/e001.hip";
        public string EditorFilesFolder { get; set; } = "/fake/editor_files";
        public Random Random { get; set; } = new Random(12345);

        public int GetHostsByTypeCount(AssetType assetType) =>
            GetHostsByTypeCalls.TryGetValue(assetType, out int count) ? count : 0;

        public void AddHost(AssetHost host, byte[] payloadOverride = null)
        {
            orderedHosts.Add(host);
            hostsById[host.AssetID] = host;
            if (payloadOverride != null)
                payloads[host.AssetID] = payloadOverride;
        }

        public bool TryGetRemovableAssetIds(string hipFileName, out uint[] assetIds)
        {
            assetIds = null;
            return false;
        }

        public bool ContainsAsset(uint assetId) => hostsById.ContainsKey(assetId);
        public bool ContainsAssetWithType(AssetType assetType) => orderedHosts.Any(h => h.AssetType == assetType);
        public bool ContainsAssetWithType(AssetKind kind) => orderedHosts.Any(h => h.AssetKind == kind);

        public AssetHost GetAssetHost(uint assetId) => hostsById[assetId];
        public IReadOnlyList<AssetHost> GetAssetHosts() => orderedHosts.ToList();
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

        public List<AssetHost> GetHostsByType(AssetType assetType)
        {
            GetHostsByTypeCalls[assetType] = GetHostsByTypeCount(assetType) + 1;
            return orderedHosts.Where(h => h.AssetType == assetType).ToList();
        }

        public List<AssetHost> GetHostsByKind(AssetKind kind)
        {
            GetHostsByKindCalls++;
            return orderedHosts.Where(h => h.AssetKind == kind).ToList();
        }

        public List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes)
        {
            GetHostsByTypesCalls++;
            return orderedHosts.Where(h => Array.IndexOf(assetTypes, h.AssetType) >= 0).ToList();
        }

        public List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate)
        {
            GetHostsWhereCalls++;
            return orderedHosts.Where(predicate).ToList();
        }

        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>();
            foreach (var host in orderedHosts)
            {
                if (host.AssetType == assetType && host.TryGetEvilHopAsset(out T typed))
                    result.Add((host, typed));
            }
            return result;
        }

        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>();
            foreach (var host in orderedHosts)
            {
                if (host.AssetKind == kind && host.TryGetEvilHopAsset(out T typed))
                    result.Add((host, typed));
            }
            return result;
        }

        public void CommitAssetHost(AssetHost host) { }
        public void CommitAssetHosts(IEnumerable<AssetHost> hosts) { }
        public void RemoveAsset(uint assetId) => hostsById.Remove(assetId);
        public void RemoveIfContains(uint assetId) => hostsById.Remove(assetId);
        public AssetHost AddNewAssetHost(AssetHost host, int layerIndex = -1)
        {
            AddHost(host);
            return host;
        }

        public int GetLayerFromAssetID(uint assetId) => 0;
        public AssetHost PlaceTemplateHost(AssetTemplate template, string assetName = null, Vector3 position = default) =>
            throw new NotSupportedException();
        public AssetHost DuplicateHost(AssetHost host) => host;

        public bool TryGetPayloadData(AssetHost host, out byte[] data)
        {
            if (payloads.TryGetValue(host.AssetID, out data))
                return true;
            return host.TryGetPayloadBytes(out data);
        }

        public bool SetPayloadData(AssetHost host, byte[] data)
        {
            payloads[host.AssetID] = data;
            return true;
        }

        public IEnumerable<uint> ImportHipFile(string hipFileName, bool overwrite = true) => Array.Empty<uint>();
    }

    private static byte[] BuildClumpBytes(params string[] diffuseTextureNames)
    {
        var materials = diffuseTextureNames.Length == 0
            ? new[]
            {
                new Material_0007(
                    materialStruct: new MaterialStruct_0001
                    {
                        unusedFlags = 0,
                        color = new RenderWareFile.Color(255, 255, 255, 255),
                        unusedInt2 = 0,
                        isTextured = 0,
                        ambient = 1f,
                        specular = 0f,
                        diffuse = 1f
                    },
                    texture: null,
                    materialExtension: new Extension_0003())
            }
            : diffuseTextureNames.Select(name => new Material_0007(
                materialStruct: new MaterialStruct_0001
                {
                    unusedFlags = 0,
                    color = new RenderWareFile.Color(255, 255, 255, 255),
                    unusedInt2 = 0,
                    isTextured = 1,
                    ambient = 1f,
                    specular = 0f,
                    diffuse = 1f
                },
                texture: new Texture_0006
                {
                    textureStruct = new TextureStruct_0001(),
                    diffuseTextureName = new String_0002(name),
                    alphaTextureName = new String_0002(string.Empty),
                    textureExtension = new Extension_0003()
                },
                materialExtension: new Extension_0003())).ToArray();

        var geo = new Geometry_000F(
            materialList: new MaterialList_0008(materials),
            geometryStruct: new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                numTriangles = 0,
                numVertices = 3,
                numMorphTargets = 1,
                ambient = 1f,
                specular = 0f,
                diffuse = 1f,
                triangles = Array.Empty<Triangle>(),
                morphTargets =
                [
                    new MorphTarget
                    {
                        sphereCenter = new Vertex3(0f, 0f, 0f),
                        radius = 1f,
                        hasVertices = 1,
                        hasNormals = 0,
                        vertices = [new Vertex3(0, 0, 0), new Vertex3(1, 0, 0), new Vertex3(0, 1, 0)]
                    }
                ]
            },
            geometryExtension: new Extension_0003());

        var atomic = new Atomic_0014
        {
            atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.Render),
            atomicExtension = new Extension_0003()
        };

        var clump = new Clump_0010(
            frameList: new FrameList_000E([new Frame { parentFrame = -1 }], [new Extension_0003()]),
            geometryList: new GeometryList_001A([geo]),
            atomicList: [atomic],
            clumpExtension: new Extension_0003());

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    private static AssetHost MakeModelHost(string name, byte[] payload) =>
        AssetHost.FromLegacy(new AssetMODL(name, payload), Platform.GameCube);

    private static AssetHost MakeTextureHost(string name) =>
        AssetHost.FromLegacy(new AssetWithData(name, AssetType.Texture, [0xDE, 0xAD, 0xBE, 0xEF]), Platform.GameCube);

    private static AssetHost MakeFillerHost(string name) =>
        AssetHost.FromEvilHop(new SimpleObjectAsset { Id = new AssetId(BKDRHash.Calculate(name)), Name = name }, GameVersion.N100F, Platform.GameCube);

    /// <summary>
    /// Reference oracle matching the pre-optimization implementation of GetMonsterTokens.
    /// </summary>
    private static void ReferenceGetMonsterTokens(IRandomizerArchiveContext context, Dictionary<uint, List<AssetHost>> tokens)
    {
        if (tokens == null || context.LevelName == "h003")
            return;

        var modelHosts = context.GetHostsWhere(h => h.AssetType == AssetType.Model && h.AssetName.Contains("token"));
        foreach (var modelHost in modelHosts)
        {
            if (!tokens.TryGetValue(modelHost.AssetID, out var list))
            {
                list = new List<AssetHost>();
                tokens[modelHost.AssetID] = list;
            }

            list.Add(modelHost);

            var textureNames = context.TryGetPayloadData(modelHost, out var data)
                ? RenderWareModelSectionUtility.ExtractTextureNames(data)
                : Array.Empty<string>();

            if (textureNames.Length > 0)
            {
                var textureHosts = context.GetHostsWhere(
                    h => h.AssetType == AssetType.Texture &&
                         textureNames.Any(t => h.AssetName.Contains(t)));
                list.AddRange(textureHosts);
            }
        }
    }

    private static void AssertTokenDictionariesEqual(
        Dictionary<uint, List<AssetHost>> expected,
        Dictionary<uint, List<AssetHost>> actual)
    {
        Assert.Equal(expected.Keys.OrderBy(k => k), actual.Keys.OrderBy(k => k));
        foreach (var kv in expected)
        {
            var actualList = actual[kv.Key];
            Assert.Equal(kv.Value.Select(h => h.AssetID), actualList.Select(h => h.AssetID));
            Assert.Equal(kv.Value.Select(h => h.AssetName), actualList.Select(h => h.AssetName));
        }
    }

    [Fact]
    public void GetMonsterTokens_UsesIndexedLookupsAndCachesTexturesOnce_AcrossMultipleTokenModels()
    {
        var ctx = new CountingRandomizerArchiveContext();
        var token1 = MakeModelHost("monster_token_01.dff", BuildClumpBytes("ghost_tex", "glow_tex"));
        var token2 = MakeModelHost("monster_token_02.dff", BuildClumpBytes("vampire_tex"));
        var tokenNoTex = MakeModelHost("monster_token_untextured.dff", BuildClumpBytes());
        var nonToken = MakeModelHost("prop_crate.dff", BuildClumpBytes("ghost_tex"));

        var texGhostA = MakeTextureHost("ghost_tex_a.RW3");
        var texGhostB = MakeTextureHost("01_ghost_tex_b.RW3");
        var texGlow = MakeTextureHost("glow_tex.RW3");
        var texVampire = MakeTextureHost("vampire_tex_01.RW3");
        var texUnrelated = MakeTextureHost("floor_stone.RW3");

        ctx.AddHost(MakeFillerHost("SIMP_01"));
        ctx.AddHost(token1);
        ctx.AddHost(nonToken);
        ctx.AddHost(tokenNoTex);
        ctx.AddHost(token2);
        ctx.AddHost(texGhostA);
        ctx.AddHost(texUnrelated);
        ctx.AddHost(texGlow);
        ctx.AddHost(texVampire);
        ctx.AddHost(texGhostB);

        var actual = new Dictionary<uint, List<AssetHost>>();
        var pass = new TextureAndModelRandomizerPass(ctx);
        pass.GetMonsterTokens(actual);

        Assert.Equal(0, ctx.GetHostsWhereCalls);
        Assert.Equal(1, ctx.GetHostsByTypeCount(AssetType.Model));
        Assert.Equal(1, ctx.GetHostsByTypeCount(AssetType.Texture));
        Assert.Equal(0, ctx.GetHostsByKindCalls);
        Assert.Equal(0, ctx.GetHostsByTypesCalls);

        var oracleCtx = new CountingRandomizerArchiveContext();
        foreach (var h in ctx.RawHosts)
            oracleCtx.AddHost(h);
        var expected = new Dictionary<uint, List<AssetHost>>();
        ReferenceGetMonsterTokens(oracleCtx, expected);

        AssertTokenDictionariesEqual(expected, actual);
        Assert.Equal(3, actual.Count);
        Assert.Equal(new[] { token1.AssetID, texGhostA.AssetID, texGlow.AssetID, texGhostB.AssetID }, actual[token1.AssetID].Select(h => h.AssetID));
        Assert.Equal(new[] { token2.AssetID, texVampire.AssetID }, actual[token2.AssetID].Select(h => h.AssetID));
        Assert.Equal(new[] { tokenNoTex.AssetID }, actual[tokenNoTex.AssetID].Select(h => h.AssetID));
    }

    [Fact]
    public void GetMonsterTokens_SkipsTextureLookup_WhenNoTokenModelsHaveExtractedTextures()
    {
        // Case 1: No models contain "token".
        var noTokenCtx = new CountingRandomizerArchiveContext();
        noTokenCtx.AddHost(MakeModelHost("prop_bench.dff", BuildClumpBytes("bench_tex")));
        noTokenCtx.AddHost(MakeModelHost("MONSTER_TOKEN_UPPER.dff", BuildClumpBytes("upper_tex")));
        noTokenCtx.AddHost(MakeTextureHost("bench_tex.RW3"));
        noTokenCtx.AddHost(MakeTextureHost("upper_tex.RW3"));

        var tokens1 = new Dictionary<uint, List<AssetHost>>();
        new TextureAndModelRandomizerPass(noTokenCtx).GetMonsterTokens(tokens1);

        Assert.Empty(tokens1);
        Assert.Equal(0, noTokenCtx.GetHostsWhereCalls);
        Assert.Equal(1, noTokenCtx.GetHostsByTypeCount(AssetType.Model));
        Assert.Equal(0, noTokenCtx.GetHostsByTypeCount(AssetType.Texture));

        // Case 2: Token models exist, but none yield extracted texture names (untextured, empty, corrupt).
        var untexturedCtx = new CountingRandomizerArchiveContext();
        var untexturedToken = MakeModelHost("token_untextured.dff", BuildClumpBytes());
        var emptyToken = MakeModelHost("token_empty.dff", Array.Empty<byte>());
        var corruptToken = MakeModelHost("token_corrupt.dff", [0x01, 0x02, 0x03, 0x04]);
        untexturedCtx.AddHost(untexturedToken);
        untexturedCtx.AddHost(emptyToken);
        untexturedCtx.AddHost(corruptToken);
        untexturedCtx.AddHost(MakeTextureHost("any_tex.RW3"));

        var tokens2 = new Dictionary<uint, List<AssetHost>>();
        new TextureAndModelRandomizerPass(untexturedCtx).GetMonsterTokens(tokens2);

        Assert.Equal(0, untexturedCtx.GetHostsWhereCalls);
        Assert.Equal(1, untexturedCtx.GetHostsByTypeCount(AssetType.Model));
        Assert.Equal(0, untexturedCtx.GetHostsByTypeCount(AssetType.Texture));
        Assert.Equal(3, tokens2.Count);
        Assert.Single(tokens2[untexturedToken.AssetID]);
        Assert.Single(tokens2[emptyToken.AssetID]);
        Assert.Single(tokens2[corruptToken.AssetID]);
    }

    [Fact]
    public void GetMonsterTokens_EarlyReturns_WhenTokensNullOrLevelIsH003()
    {
        var ctxNull = new CountingRandomizerArchiveContext { LevelName = "e001" };
        ctxNull.AddHost(MakeModelHost("token_01.dff", BuildClumpBytes("tex_01")));
        ctxNull.AddHost(MakeTextureHost("tex_01.RW3"));

        new TextureAndModelRandomizerPass(ctxNull).GetMonsterTokens(null);

        Assert.Equal(0, ctxNull.GetHostsWhereCalls);
        Assert.Equal(0, ctxNull.GetHostsByTypeCount(AssetType.Model));
        Assert.Equal(0, ctxNull.GetHostsByTypeCount(AssetType.Texture));

        var ctxH003 = new CountingRandomizerArchiveContext { LevelName = "h003" };
        ctxH003.AddHost(MakeModelHost("token_01.dff", BuildClumpBytes("tex_01")));
        ctxH003.AddHost(MakeTextureHost("tex_01.RW3"));

        var prePopulated = new Dictionary<uint, List<AssetHost>>();
        var sentinel = MakeFillerHost("SENTINEL_HOST");
        prePopulated[sentinel.AssetID] = new List<AssetHost> { sentinel };

        new TextureAndModelRandomizerPass(ctxH003).GetMonsterTokens(prePopulated);

        Assert.Equal(0, ctxH003.GetHostsWhereCalls);
        Assert.Equal(0, ctxH003.GetHostsByTypeCount(AssetType.Model));
        Assert.Equal(0, ctxH003.GetHostsByTypeCount(AssetType.Texture));
        Assert.Single(prePopulated);
        Assert.Single(prePopulated[sentinel.AssetID]);
        Assert.Same(sentinel, prePopulated[sentinel.AssetID][0]);
    }

    [Fact]
    public void GetMonsterTokens_MatchesReferenceOracle_ForCaseSensitivityPrePopulatedAppendingAndRngInvariance()
    {
        const int seed = 987654;

        var tokenModel = MakeModelHost("scooby_token_boss.dff", BuildClumpBytes("alpha", "beta"));
        var upperTokenModel = MakeModelHost("SCOOBY_TOKEN_UPPER.dff", BuildClumpBytes("alpha"));
        var mixedTokenModel = MakeModelHost("Scooby_Token_Mixed.dff", BuildClumpBytes("alpha"));

        var texAlphaLower = MakeTextureHost("prefix_alpha_01.RW3");
        var texAlphaUpper = MakeTextureHost("prefix_ALPHA_01.RW3");
        var texBoth = MakeTextureHost("alpha_and_beta.RW3");
        var texBetaOnly = MakeTextureHost("beta_only.RW3");
        var texBetaUpper = MakeTextureHost("BETA_ONLY.RW3");

        var hosts = new[]
        {
            MakeFillerHost("SIMP_FILLER"),
            upperTokenModel,
            mixedTokenModel,
            tokenModel,
            texAlphaUpper,
            texAlphaLower,
            texBoth,
            texBetaUpper,
            texBetaOnly
        };

        var optimizedCtx = new CountingRandomizerArchiveContext { Random = new Random(seed) };
        var oracleCtx = new CountingRandomizerArchiveContext { Random = new Random(seed) };
        foreach (var h in hosts)
        {
            optimizedCtx.AddHost(h);
            oracleCtx.AddHost(h);
        }

        // Pre-populate tokens[tokenModel.AssetID] with existing entries (including a texture that will match again)
        // to verify appending without deduplication.
        var actual = new Dictionary<uint, List<AssetHost>>
        {
            [tokenModel.AssetID] = new List<AssetHost> { texAlphaLower }
        };
        var expected = new Dictionary<uint, List<AssetHost>>
        {
            [tokenModel.AssetID] = new List<AssetHost> { texAlphaLower }
        };

        new TextureAndModelRandomizerPass(optimizedCtx).GetMonsterTokens(actual);
        ReferenceGetMonsterTokens(oracleCtx, expected);

        AssertTokenDictionariesEqual(expected, actual);

        // Verify exact sequence: pre-populated texAlphaLower, then tokenModel, then texAlphaLower (not deduplicated),
        // then texBoth (added once even though it matches both "alpha" and "beta"), then texBetaOnly.
        Assert.Equal(
            new[] { texAlphaLower.AssetID, tokenModel.AssetID, texAlphaLower.AssetID, texBoth.AssetID, texBetaOnly.AssetID },
            actual[tokenModel.AssetID].Select(h => h.AssetID));

        // Verify uppercase / mixed-case token models were excluded (ordinal case-sensitive).
        Assert.Single(actual);
        Assert.False(actual.ContainsKey(upperTokenModel.AssetID));
        Assert.False(actual.ContainsKey(mixedTokenModel.AssetID));

        // Verify RNG state invariance against both the oracle and a fresh Random(seed).
        var freshRng = new Random(seed);
        for (int i = 0; i < 16; i++)
        {
            int freshVal = freshRng.Next();
            Assert.Equal(freshVal, optimizedCtx.Random.Next());
            Assert.Equal(freshVal, oracleCtx.Random.Next());
        }

        Assert.Equal(0, optimizedCtx.GetHostsWhereCalls);
        Assert.Equal(1, optimizedCtx.GetHostsByTypeCount(AssetType.Model));
        Assert.Equal(1, optimizedCtx.GetHostsByTypeCount(AssetType.Texture));
    }

    [Fact]
    public void GetMonsterTokens_EndToEndRandomizableArchive_MatchesReferenceOracle()
    {
        var path = Path.Combine(tempRoot, "e001_end_to_end.hip");
        var tokenModl1 = new AssetMODL("monster_token_01.dff", BuildClumpBytes("ghost_tex", "cape_tex"));
        var tokenModl2 = new AssetMODL("monster_token_02.dff", BuildClumpBytes("slime_tex"));
        var nonTokenModl = new AssetMODL("bench_prop.dff", BuildClumpBytes("ghost_tex"));
        var texGhost = new AssetWithData("ghost_tex_01.RW3", AssetType.Texture, [1, 2, 3, 4]);
        var texCape = new AssetWithData("cape_tex_01.RW3", AssetType.Texture, [5, 6, 7, 8]);
        var texSlime = new AssetWithData("slime_tex_01.RW3", AssetType.Texture, [9, 10, 11, 12]);
        var texUpper = new AssetWithData("GHOST_TEX_01.RW3", AssetType.Texture, [13, 14, 15, 16]);
        var filler = new AssetSIMP("SIMP_01", new SharpVector3(1f, 2f, 3f), AssetTemplate.Simple_Object);

        WriteSyntheticHip(
            path,
            GameVersion.N100F,
            Platform.GameCube,
            [filler, tokenModl1, nonTokenModl, tokenModl2, texUpper, texGhost, texCape, texSlime]);

        using var archive = RandomizableArchive.Open(
            path,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.N100F,
                KnownPlatform = Platform.GameCube
            },
            new Random(4242),
            tempRoot);

        var actual = new Dictionary<uint, List<AssetHost>>();
        archive.GetMonsterTokens(actual);

        var expected = new Dictionary<uint, List<AssetHost>>();
        ReferenceGetMonsterTokens(new RandomizableArchiveContextAdapter(archive), expected);

        AssertTokenDictionariesEqual(expected, actual);
        Assert.Equal(2, actual.Count);
        Assert.Equal(new[] { tokenModl1.assetID, texGhost.assetID, texCape.assetID }, actual[tokenModl1.assetID].Select(h => h.AssetID));
        Assert.Equal(new[] { tokenModl2.assetID, texSlime.assetID }, actual[tokenModl2.assetID].Select(h => h.AssetID));
    }

    private static void WriteSyntheticHip(
        string path,
        GameVersion game,
        Platform platform,
        IEnumerable<Asset> assets)
    {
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
}
