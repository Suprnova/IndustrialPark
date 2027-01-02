using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;
using EvilAsset = EvilHop.Assets.Asset;
using SharpVector3 = SharpDX.Vector3;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class RandomizerHostIndexFilteredQueryTests : IDisposable
{
    private static readonly AssetType[] ScaleTypes =
    [
        AssetType.Boulder,
        AssetType.Button,
        AssetType.DestructibleObject,
        AssetType.Platform,
        AssetType.SimpleObject
    ];

    private static readonly AssetKind JspKind = new(AssetType.JSP);

    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_host_idx_filt_{Guid.NewGuid():N}");

    public RandomizerHostIndexFilteredQueryTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    private sealed class CountingSerializePayloadAsset : AssetWithData
    {
        public int SerializeCallCount { get; private set; }

        public CountingSerializePayloadAsset(string assetName, AssetType assetType, byte[] data)
            : base(assetName, assetType, data)
        {
        }

        public override void Serialize(EndianWriter writer)
        {
            SerializeCallCount++;
            base.Serialize(writer);
        }
    }

    private sealed class CountingSerializeSimpAsset : AssetGeneric
    {
        public int SerializeCallCount { get; private set; }

        public CountingSerializeSimpAsset(string assetName, SharpVector3 position)
            : base(assetName, AssetType.SimpleObject, SerializeSimpleObject(assetName, position))
        {
        }

        private static byte[] SerializeSimpleObject(string assetName, SharpVector3 position)
        {
            var model = new SimpleObjectAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(assetName)),
                Name = assetName,
                Position = new Vector3(position.X, position.Y, position.Z),
                Scale = Vector3.One
            };
            var profile = EvilHop.Serialization.Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile;
            return EvilHop.Assets.AssetCodec.Write(model, profile);
        }

        public override void Serialize(EndianWriter writer)
        {
            SerializeCallCount++;
            base.Serialize(writer);
        }
    }

    private sealed class CountingArchiveContext : IRandomizerArchiveContext
    {
        private readonly IRandomizerArchiveContext inner;

        public CountingArchiveContext(IRandomizerArchiveContext inner)
        {
            this.inner = inner;
        }

        public int RawHostsCalls { get; private set; }
        public int GetHostsWhereCalls { get; private set; }
        public int GetHostsByTypeCalls { get; private set; }
        public int GetHostsByKindCalls { get; private set; }
        public int GetHostsByTypesCalls { get; private set; }
        public int GetHostsByTypeWhereCalls { get; private set; }
        public int GetHostsByTypesWhereCalls { get; private set; }

        public void ResetCounts()
        {
            RawHostsCalls = 0;
            GetHostsWhereCalls = 0;
            GetHostsByTypeCalls = 0;
            GetHostsByKindCalls = 0;
            GetHostsByTypesCalls = 0;
            GetHostsByTypeWhereCalls = 0;
            GetHostsByTypesWhereCalls = 0;
        }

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

        public IEnumerable<AssetHost> RawHosts
        {
            get
            {
                RawHostsCalls++;
                return inner.RawHosts;
            }
        }

        public IReadOnlyList<AssetHost> FindWhoTargetsHosts(uint assetId) => inner.FindWhoTargetsHosts(assetId);
        public bool TryGetHost(uint assetId, out AssetHost host) => inner.TryGetHost(assetId, out host);
        public bool TryGetEvilHopHost<T>(uint assetId, out AssetHost host, out T evilAsset) where T : EvilAsset =>
            inner.TryGetEvilHopHost(assetId, out host, out evilAsset);

        public List<AssetHost> GetHostsByType(AssetType assetType)
        {
            GetHostsByTypeCalls++;
            return inner.GetHostsByType(assetType);
        }

        public List<AssetHost> GetHostsByKind(AssetKind kind)
        {
            GetHostsByKindCalls++;
            return inner.GetHostsByKind(kind);
        }

        public List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes)
        {
            GetHostsByTypesCalls++;
            return inner.GetHostsByTypes(assetTypes);
        }

        public List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate)
        {
            GetHostsWhereCalls++;
            return inner.GetHostsWhere(predicate);
        }

        public List<AssetHost> GetHostsByTypeWhere(AssetType assetType, Func<AssetHost, bool> predicate)
        {
            GetHostsByTypeWhereCalls++;
            return inner.GetHostsByTypeWhere(assetType, predicate);
        }

        public List<AssetHost> GetHostsByTypesWhere(AssetType[] assetTypes, Func<AssetHost, bool> predicate)
        {
            GetHostsByTypesWhereCalls++;
            return inner.GetHostsByTypesWhere(assetTypes, predicate);
        }

        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset =>
            inner.GetEvilHopHostsByType<T>(assetType);

        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset =>
            inner.GetEvilHopHostsByKind<T>(kind);

        public void CommitAssetHost(AssetHost host) => inner.CommitAssetHost(host);
        public void CommitAssetHosts(IEnumerable<AssetHost> hosts) => inner.CommitAssetHosts(hosts);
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

    private sealed class DefaultFallbackOnlyContext : IRandomizerArchiveContext
    {
        private readonly List<AssetHost> hosts;
        public int GetHostsWhereCalls { get; private set; }

        public DefaultFallbackOnlyContext(List<AssetHost> hosts) => this.hosts = hosts;

        public GameVersion Game => GameVersion.BFBB;
        public Platform Platform => Platform.GameCube;
        public string LevelName => "bb01";
        public string CurrentFilePath => "bb01.hip";
        public string EditorFilesFolder => string.Empty;
        public Random Random { get; } = new(1);
        public bool TryGetRemovableAssetIds(string hipFileName, out uint[] assetIds) { assetIds = null; return false; }
        public bool ContainsAsset(uint assetId) => hosts.Any(h => h.AssetID == assetId);
        public bool ContainsAssetWithType(AssetType assetType) => hosts.Any(h => h.AssetType == assetType);
        public bool ContainsAssetWithType(AssetKind kind) => hosts.Any(h => h.AssetKind == kind);
        public AssetHost GetAssetHost(uint assetId) => hosts.First(h => h.AssetID == assetId);
        public IReadOnlyList<AssetHost> GetAssetHosts() => hosts;
        public IEnumerable<AssetHost> RawHosts => hosts;
        public IReadOnlyList<AssetHost> FindWhoTargetsHosts(uint assetId) => Array.Empty<AssetHost>();
        public bool TryGetHost(uint assetId, out AssetHost host) { host = hosts.FirstOrDefault(h => h.AssetID == assetId); return host != null; }
        public bool TryGetEvilHopHost<T>(uint assetId, out AssetHost host, out T evilAsset) where T : EvilAsset { host = null; evilAsset = null; return false; }
        public List<AssetHost> GetHostsByType(AssetType assetType) => hosts.Where(h => h.AssetType == assetType).ToList();
        public List<AssetHost> GetHostsByKind(AssetKind kind) => hosts.Where(h => h.AssetKind == kind).ToList();
        public List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes) => hosts.Where(h => Array.IndexOf(assetTypes, h.AssetType) >= 0).ToList();
        public List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate)
        {
            GetHostsWhereCalls++;
            return hosts.Where(predicate).ToList();
        }
        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset => [];
        public List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset => [];
        public void CommitAssetHost(AssetHost host) { }
        public void CommitAssetHosts(IEnumerable<AssetHost> hosts) { }
        public void RemoveAsset(uint assetId) { }
        public void RemoveIfContains(uint assetId) { }
        public AssetHost AddNewAssetHost(AssetHost host, int layerIndex = -1) => host;
        public int GetLayerFromAssetID(uint assetId) => 0;
        public AssetHost PlaceTemplateHost(AssetTemplate template, string assetName = null, Vector3 position = default) => null;
        public AssetHost DuplicateHost(AssetHost host) => host;
        public bool TryGetPayloadData(AssetHost host, out byte[] data) => host.TryGetPayloadBytes(out data);
        public bool SetPayloadData(AssetHost host, byte[] data) => host.TrySetPayloadBytes(data);
        public IEnumerable<uint> ImportHipFile(string hipFileName, bool overwrite = true) => [];
    }

    [Fact]
    public void FilteredHostIndexQueries_MatchBaselinePredicates_InExactHostIdOrder_ForAllSixSitesAndEdgeCases()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_filtered_parity.hip");
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, BuildAllSixSitesAssets());

        using var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, seed: 42);
        var context = new RandomizableArchiveContextAdapter(archive);
        var rawHosts = archive.RawHostsInternal.ToList();

        // 1. RandomizeTextures (hud = true and hud = false)
        var expectedHudTexIds = rawHosts
            .Where(h => h.AssetType == AssetType.Texture && h.AssetName.ToLowerInvariant().Contains("rw3"))
            .Select(h => h.AssetID)
            .ToArray();
        var actualHudTexHosts = context.GetHostsByTypeWhere(
            AssetType.Texture,
            h => h.AssetName.Contains("rw3", StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(expectedHudTexIds);
        Assert.Equal(expectedHudTexIds, actualHudTexHosts.Select(h => h.AssetID).ToArray());

        // Caller-owned list mutation must not corrupt HostIndex buckets.
        actualHudTexHosts.Clear();
        Assert.Equal(
            expectedHudTexIds,
            context.GetHostsByTypeWhere(AssetType.Texture, h => h.AssetName.Contains("rw3", StringComparison.OrdinalIgnoreCase))
                .Select(h => h.AssetID)
                .ToArray());

        var expectedAllTexIds = rawHosts
            .Where(h => h.AssetType == AssetType.Texture)
            .Select(h => h.AssetID)
            .ToArray();
        Assert.Equal(expectedAllTexIds, context.GetHostsByType(AssetType.Texture).Select(h => h.AssetID).ToArray());

        // 2. RemoveFromVolumes
        var expectedVolumeGroupIds = rawHosts
            .Where(h => h.AssetType == AssetType.Group && h.AssetName.Contains("volume", StringComparison.OrdinalIgnoreCase))
            .Select(h => h.AssetID)
            .ToArray();
        Assert.NotEmpty(expectedVolumeGroupIds);
        Assert.Equal(
            expectedVolumeGroupIds,
            context.GetHostsByTypeWhere(AssetType.Group, h => h.AssetName.Contains("volume", StringComparison.OrdinalIgnoreCase))
                .Select(h => h.AssetID)
                .ToArray());

        // 3. ShuffleScales (5 types merged in archive ordinal order)
        var expectedScaleIds = rawHosts
            .Where(h => Array.IndexOf(ScaleTypes, h.AssetType) >= 0 &&
                        !h.AssetName.Contains("track", StringComparison.OrdinalIgnoreCase))
            .Select(h => h.AssetID)
            .ToArray();
        Assert.NotEmpty(expectedScaleIds);
        Assert.Equal(
            expectedScaleIds,
            context.GetHostsByTypesWhere(ScaleTypes, h => !h.AssetName.Contains("track", StringComparison.OrdinalIgnoreCase))
                .Select(h => h.AssetID)
                .ToArray());

        // 4. ShufflePlaceableDynaColors
        var expectedDynaIds = rawHosts
            .Where(h => h.AssetKind.IsDynamic)
            .Select(h => h.AssetID)
            .ToArray();
        Assert.NotEmpty(expectedDynaIds);
        Assert.Equal(expectedDynaIds, context.GetHostsByType(AssetType.Dynamic).Select(h => h.AssetID).ToArray());

        // 5. MakeLevelInvisible / ShuffleLevelModelMaterialColors / ShuffleLevelModelVertexColors (JSP excludes JspInfo)
        var expectedJspIds = rawHosts
            .Where(h => h.AssetType == AssetType.JSP && !h.AssetKind.IsJspInfo)
            .Select(h => h.AssetID)
            .ToArray();
        var jspInfoIds = rawHosts
            .Where(h => h.AssetKind.IsJspInfo)
            .Select(h => h.AssetID)
            .ToArray();
        Assert.NotEmpty(expectedJspIds);
        Assert.NotEmpty(jspInfoIds);

        var actualJspHosts = context.GetHostsByKind(JspKind);
        Assert.Equal(expectedJspIds, actualJspHosts.Select(h => h.AssetID).ToArray());
        foreach (uint infoId in jspInfoIds)
            Assert.DoesNotContain(actualJspHosts, h => h.AssetID == infoId);

        // 6. ShuffleCameras excluded BusStop + Taxi dynamics
        var expectedExcludedCamIds = new HashSet<uint>();
        foreach (var host in rawHosts)
        {
            if (host.AssetKind.DynamicKind is DynamicKind.BusStop or DynamicKind.Taxi)
            {
                foreach (uint id in host.GetHierarchy())
                    expectedExcludedCamIds.Add(id);
            }
        }
        var actualExcludedCamIds = new HashSet<uint>();
        foreach (var host in context.GetHostsByKind(DynamicKind.BusStop))
            foreach (uint id in host.GetHierarchy())
                actualExcludedCamIds.Add(id);
        foreach (var host in context.GetHostsByKind(DynamicKind.Taxi))
            foreach (uint id in host.GetHierarchy())
                actualExcludedCamIds.Add(id);

        Assert.NotEmpty(expectedExcludedCamIds);
        Assert.Equal(expectedExcludedCamIds, actualExcludedCamIds);

        // Edge cases for GetHostsByTypeWhereInternal / GetHostsByTypesWhereInternal
        Assert.Throws<ArgumentNullException>((Action)(() => archive.GetHostsByTypeWhereInternal(AssetType.Texture, null)));
        Assert.Throws<ArgumentNullException>((Action)(() => archive.GetHostsByTypesWhereInternal(ScaleTypes, null)));
        Assert.Empty(archive.GetHostsByTypeWhereInternal(AssetType.DiscoFloor, _ => true));
        Assert.Empty(archive.GetHostsByTypesWhereInternal(null, _ => true));
        Assert.Empty(archive.GetHostsByTypesWhereInternal([], _ => true));
        Assert.Empty(archive.GetHostsByTypesWhereInternal([AssetType.DiscoFloor, AssetType.SoundInfo], _ => true));

        // Single-type, two-type, and duplicate-type deduplication with exact ordinal order
        AssetType[][] edgeQueries =
        [
            [AssetType.Platform],
            [AssetType.Platform, AssetType.SimpleObject],
            [AssetType.Platform, AssetType.SimpleObject, AssetType.Platform, AssetType.DiscoFloor],
            [AssetType.Boulder, AssetType.Platform, AssetType.SimpleObject, AssetType.Boulder]
        ];
        foreach (var queryTypes in edgeQueries)
        {
            var expected = rawHosts
                .Where(h => Array.IndexOf(queryTypes, h.AssetType) >= 0 && !h.AssetName.Contains("track", StringComparison.OrdinalIgnoreCase))
                .Select(h => h.AssetID)
                .ToArray();
            var actual = archive
                .GetHostsByTypesWhereInternal(queryTypes, h => !h.AssetName.Contains("track", StringComparison.OrdinalIgnoreCase))
                .Select(h => h.AssetID)
                .ToArray();
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void AllSixMigratedPasses_MakeZeroGetHostsWhereAndZeroRawHostsCalls()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_zero_full_scans.hip");
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, BuildAllSixSitesAssets());

        using var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, seed: 2026);
        var counting = new CountingArchiveContext(new RandomizableArchiveContextAdapter(archive));

        var texturePass = new TextureAndModelRandomizerPass(counting);
        var transformPass = new EntityTransformPass(counting);
        var visualPass = new EntityVisualPass(counting);
        var gameplayPass = new WorldGameplayPass(counting);

        // 1a. RandomizeTextures(hud: true)
        counting.ResetCounts();
        Assert.True(texturePass.RandomizeTextures(hud: true));
        Assert.Equal(0, counting.GetHostsWhereCalls);
        Assert.Equal(0, counting.RawHostsCalls);
        Assert.Equal(1, counting.GetHostsByTypeWhereCalls);

        // 1b. RandomizeTextures(hud: false)
        counting.ResetCounts();
        Assert.True(texturePass.RandomizeTextures(hud: false));
        Assert.Equal(0, counting.GetHostsWhereCalls);
        Assert.Equal(0, counting.RawHostsCalls);
        Assert.Equal(1, counting.GetHostsByTypeCalls);

        // 2. RemoveFromVolumes
        counting.ResetCounts();
        RandomizerEvilHopHelpers.RemoveFromVolumes(counting, [new AssetId(BKDRHash.Calculate("SIMP_01"))]);
        Assert.Equal(0, counting.GetHostsWhereCalls);
        Assert.Equal(0, counting.RawHostsCalls);
        Assert.Equal(1, counting.GetHostsByTypeWhereCalls);

        // 3. ShuffleScales
        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.scaleMin = 0.5f;
        settings.scaleMax = 1.5f;

        counting.ResetCounts();
        Assert.True(transformPass.ShuffleScales(settings));
        Assert.Equal(0, counting.GetHostsWhereCalls);
        Assert.Equal(0, counting.RawHostsCalls);
        Assert.Equal(1, counting.GetHostsByTypesWhereCalls);

        // 4. ShufflePlaceableDynaColors
        counting.ResetCounts();
        visualPass.ShufflePlaceableDynaColors(brightColors: true, strongColors: false);
        Assert.Equal(0, counting.GetHostsWhereCalls);
        Assert.Equal(0, counting.RawHostsCalls);
        Assert.Equal(1, counting.GetHostsByTypeCalls);

        // 5a-c. MakeLevelInvisible, ShuffleLevelModelMaterialColors, ShuffleLevelModelVertexColors
        counting.ResetCounts();
        Assert.True(texturePass.MakeLevelInvisible());
        Assert.Equal(0, counting.GetHostsWhereCalls);
        Assert.Equal(0, counting.RawHostsCalls);
        Assert.Equal(1, counting.GetHostsByKindCalls);

        counting.ResetCounts();
        texturePass.ShuffleLevelModelMaterialColors(brightColors: true, strongColors: false);
        Assert.Equal(0, counting.GetHostsWhereCalls);
        Assert.Equal(0, counting.RawHostsCalls);
        Assert.Equal(1, counting.GetHostsByKindCalls);

        counting.ResetCounts();
        texturePass.ShuffleLevelModelVertexColors(brightColors: true, strongColors: false);
        Assert.Equal(0, counting.GetHostsWhereCalls);
        Assert.Equal(0, counting.RawHostsCalls);
        Assert.Equal(1, counting.GetHostsByKindCalls);

        // 6. ShuffleCameras
        counting.ResetCounts();
        Assert.True(gameplayPass.ShuffleCameras());
        Assert.Equal(0, counting.GetHostsWhereCalls);
        Assert.Equal(0, counting.RawHostsCalls);
        Assert.Equal(2, counting.GetHostsByKindCalls);
    }

    [Fact]
    public void PreMaterializationFiltering_DoesNotPromoteOrSerializeNonMatchingLegacyHosts()
    {
        var sourcePath = Path.Combine(tempRoot, "bb01_non_promotion.hip");
        var seedAsset = new AssetWithData("SEED_TEX", AssetType.Texture, [0x01, 0x02, 0x03, 0x04]);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [seedAsset]);

        using var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, seed: 77);
        var context = new RandomizableArchiveContextAdapter(archive);

        // Non-matching legacy textures + matching HUD ("rw3") legacy textures
        var nonMatchingTex1 = new CountingSerializePayloadAsset("WORLD_GRASS_01", AssetType.Texture, [0x11, 0x22, 0x33, 0x44]);
        var nonMatchingTex2 = new CountingSerializePayloadAsset("SKY_CLOUDS_02", AssetType.Texture, [0x55, 0x66, 0x77, 0x88]);
        var hudTex1 = new CountingSerializePayloadAsset("HUD_RW3_ICON_A", AssetType.Texture, [0xA1, 0xA2, 0xA3, 0xA4]);
        var hudTex2 = new CountingSerializePayloadAsset("hud_rw3_icon_b", AssetType.Texture, [0xB1, 0xB2, 0xB3, 0xB4]);

        var nonMatchingTexHost1 = AssetHost.FromLegacy(nonMatchingTex1, Platform.GameCube, nonMatchingTex1.alignment);
        var nonMatchingTexHost2 = AssetHost.FromLegacy(nonMatchingTex2, Platform.GameCube, nonMatchingTex2.alignment);
        var hudTexHost1 = AssetHost.FromLegacy(hudTex1, Platform.GameCube, hudTex1.alignment);
        var hudTexHost2 = AssetHost.FromLegacy(hudTex2, Platform.GameCube, hudTex2.alignment);

        archive.AddNewAssetHost(nonMatchingTexHost1, -1);
        archive.AddNewAssetHost(nonMatchingTexHost2, -1);
        archive.AddNewAssetHost(hudTexHost1, -1);
        archive.AddNewAssetHost(hudTexHost2, -1);

        var texturePass = new TextureAndModelRandomizerPass(context);
        Assert.True(texturePass.RandomizeTextures(hud: true));

        // Non-matching legacy textures remain unpromoted and untouched.
        Assert.Same(nonMatchingTexHost1, archive.GetHost(nonMatchingTex1.assetID));
        Assert.Same(nonMatchingTexHost2, archive.GetHost(nonMatchingTex2.assetID));
        Assert.False(archive.GetHost(nonMatchingTex1.assetID).IsEvilHopBacked);
        Assert.False(archive.GetHost(nonMatchingTex2.assetID).IsEvilHopBacked);
        Assert.Equal(0, nonMatchingTex1.SerializeCallCount);
        Assert.Equal(0, nonMatchingTex2.SerializeCallCount);

        // Also verify pre-materialization filtering on an EvilHop-opted-in type (SimpleObject):
        // "TRACK_SIMP_01" is excluded by ShuffleScales and must not be promoted by EnsurePreferredHost.
        var trackPlat = new CountingSerializeSimpAsset("TRACK_SIMP_01", new SharpVector3(1f, 2f, 3f));
        var normalPlat = new CountingSerializeSimpAsset("NORMAL_SIMP_01", new SharpVector3(4f, 5f, 6f));
        trackPlat.SetGame(GameVersion.BFBB);
        normalPlat.SetGame(GameVersion.BFBB);

        var trackHost = AssetHost.FromLegacy(trackPlat, Platform.GameCube, trackPlat.alignment);
        var normalHost = AssetHost.FromLegacy(normalPlat, Platform.GameCube, normalPlat.alignment);
        archive.AddNewAssetHost(trackHost, -1);
        archive.AddNewAssetHost(normalHost, -1);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.scaleMin = 0.75f;
        settings.scaleMax = 1.25f;

        var transformPass = new EntityTransformPass(context);
        Assert.True(transformPass.ShuffleScales(settings));

        // Non-matching TRACK_PLAT_01 was filtered out before EnsurePreferredHost.
        Assert.Same(trackHost, archive.GetHost(trackPlat.assetID));
        Assert.False(archive.GetHost(trackPlat.assetID).IsEvilHopBacked);
        Assert.Equal(0, trackPlat.SerializeCallCount);

        // Matching NORMAL_PLAT_01 was promoted once and scaled.
        Assert.True(archive.GetHost(normalPlat.assetID).IsEvilHopBacked);
        Assert.Equal(1, normalPlat.SerializeCallCount);
    }

    [Fact]
    public void InterfaceDefaultImplementations_FallbackToGetHostsWhere()
    {
        var tex1 = new AssetWithData("HUD_RW3_01", AssetType.Texture, [1, 2]);
        var tex2 = new AssetWithData("WORLD_01", AssetType.Texture, [3, 4]);
        var plat = SceneAssetHostTestFixtures.CreatePlatformHost("PLAT_01");
        var trackPlat = SceneAssetHostTestFixtures.CreatePlatformHost("TRACK_01", new SharpVector3(1f, 0f, 0f));

        var hosts = new List<AssetHost>
        {
            AssetHost.FromLegacy(tex1, Platform.GameCube),
            AssetHost.FromLegacy(tex2, Platform.GameCube),
            plat,
            trackPlat,
        };

        var stub = new DefaultFallbackOnlyContext(hosts);
        IRandomizerArchiveContext iface = stub;

        var rw3 = iface.GetHostsByTypeWhere(AssetType.Texture, h => h.AssetName.Contains("rw3", StringComparison.OrdinalIgnoreCase));
        Assert.Equal([tex1.assetID], rw3.Select(h => h.AssetID).ToArray());
        Assert.Equal(1, stub.GetHostsWhereCalls);

        var scaled = iface.GetHostsByTypesWhere(ScaleTypes, h => !h.AssetName.Contains("track", StringComparison.OrdinalIgnoreCase));
        Assert.Equal([plat.AssetID], scaled.Select(h => h.AssetID).ToArray());
        Assert.Equal(2, stub.GetHostsWhereCalls);

        Assert.Empty(iface.GetHostsByTypesWhere([], _ => true));
        Assert.Empty(iface.GetHostsByTypesWhere(null, _ => true));
    }

    private static List<Asset> BuildAllSixSitesAssets()
    {
        var assets = new List<Asset>();

        // Interleave textures (matching RW3 mixed case + non-matching)
        assets.Add(new AssetWithData("WORLD_TEX_01", AssetType.Texture, [0x01, 0x02, 0x03, 0x04]));
        assets.Add(new AssetWithData("HUD_RW3_01", AssetType.Texture, [0x11, 0x12, 0x13, 0x14]));
        assets.Add(new AssetWithData("hud_rw3_02", AssetType.Texture, [0x21, 0x22, 0x23, 0x24]));
        assets.Add(new AssetWithData("GROUND_TEX_02", AssetType.Texture, [0x31, 0x32, 0x33, 0x34]));

        // Interleave scale entity types + "track" exclusions
        var simp1 = SceneAssetHostTestFixtures.CreateSimpleObjectRaw("SIMP_01", new SharpVector3(1f, 0f, 0f));
        assets.Add(simp1);
        assets.Add(CreateRawAssetFromEvilHop(
            new PlatformAsset { Id = new AssetId(BKDRHash.Calculate("PLAT_01")), Name = "PLAT_01", Position = new Vector3(2f, 0f, 0f), Scale = Vector3.One },
            GameVersion.BFBB, Platform.GameCube, AssetType.Platform));
        assets.Add(CreateRawAssetFromEvilHop(
            new PlatformAsset { Id = new AssetId(BKDRHash.Calculate("TRACK_PLAT_02")), Name = "TRACK_PLAT_02", Position = new Vector3(3f, 0f, 0f), Scale = Vector3.One },
            GameVersion.BFBB, Platform.GameCube, AssetType.Platform));
        assets.Add(CreateRawAssetFromEvilHop(
            new BoulderAsset { Id = new AssetId(BKDRHash.Calculate("BOUL_01")), Name = "BOUL_01", Position = new Vector3(4f, 0f, 0f), Scale = Vector3.One },
            GameVersion.BFBB, Platform.GameCube, AssetType.Boulder));
        assets.Add(CreateRawAssetFromEvilHop(
            new ButtonAsset
            {
                Id = new AssetId(BKDRHash.Calculate("BUTN_01")),
                Name = "BUTN_01",
                Position = new Vector3(5f, 0f, 0f),
                Scale = Vector3.One
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Button));
        assets.Add(CreateRawAssetFromEvilHop(
            new DestructibleObjectAsset
            {
                Id = new AssetId(BKDRHash.Calculate("DSTR_01")),
                Name = "DSTR_01",
                Position = new Vector3(6f, 0f, 0f),
                Scale = Vector3.One
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.DestructibleObject));
        assets.Add(SceneAssetHostTestFixtures.CreateSimpleObjectRaw("MY_TRACK_SIMP", new SharpVector3(7f, 0f, 0f)));

        // Volume and non-volume groups
        assets.Add(CreateRawAssetFromEvilHop(
            new GroupAsset
            {
                Id = new AssetId(BKDRHash.Calculate("VOLUME_GROUP_01")),
                Name = "VOLUME_GROUP_01",
                Items = { new AssetId(simp1.assetID) }
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Group));
        assets.Add(CreateRawAssetFromEvilHop(
            new GroupAsset
            {
                Id = new AssetId(BKDRHash.Calculate("GENERAL_GROUP_01")),
                Name = "GENERAL_GROUP_01",
                Items = { new AssetId(simp1.assetID) }
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Group));

        // Cameras + BusStop + Taxi dynamics
        var startCam = CreateRawAssetFromEvilHop(new FollowCameraAsset { Id = new AssetId(BKDRHash.Calculate("STARTCAM")), Name = "STARTCAM", Position = new Vector3(0f, 0f, 0f) }, GameVersion.BFBB, Platform.GameCube, AssetType.Camera);
        var busCam = CreateRawAssetFromEvilHop(new FollowCameraAsset { Id = new AssetId(BKDRHash.Calculate("BUS_CAM_01")), Name = "BUS_CAM_01", Position = new Vector3(10f, 0f, 0f) }, GameVersion.BFBB, Platform.GameCube, AssetType.Camera);
        var taxiCam = CreateRawAssetFromEvilHop(new FollowCameraAsset { Id = new AssetId(BKDRHash.Calculate("TAXI_CAM_01")), Name = "TAXI_CAM_01", Position = new Vector3(20f, 0f, 0f) }, GameVersion.BFBB, Platform.GameCube, AssetType.Camera);
        var freeCam1 = CreateRawAssetFromEvilHop(new FollowCameraAsset { Id = new AssetId(BKDRHash.Calculate("FREE_CAM_01")), Name = "FREE_CAM_01", Position = new Vector3(30f, 0f, 0f) }, GameVersion.BFBB, Platform.GameCube, AssetType.Camera);
        var freeCam2 = CreateRawAssetFromEvilHop(new FollowCameraAsset { Id = new AssetId(BKDRHash.Calculate("FREE_CAM_02")), Name = "FREE_CAM_02", Position = new Vector3(40f, 0f, 0f) }, GameVersion.BFBB, Platform.GameCube, AssetType.Camera);
        assets.Add(startCam);
        assets.Add(busCam);
        assets.Add(taxiCam);
        assets.Add(freeCam1);
        assets.Add(freeCam2);

        assets.Add(CreateRawAssetFromEvilHop(
            new BusStopDynamicAsset
            {
                Id = new AssetId(BKDRHash.Calculate("BUS_STOP_01")),
                Name = "BUS_STOP_01",
                CameraId = new AssetId(busCam.assetID)
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dynamic));

        assets.Add(CreateRawAssetFromEvilHop(
            new TaxiDynamicAsset
            {
                Id = new AssetId(BKDRHash.Calculate("TAXI_01")),
                Name = "TAXI_01",
                CameraId = new AssetId(taxiCam.assetID)
            },
            GameVersion.BFBB,
            Platform.GameCube,
            AssetType.Dynamic));

        // JSP + JSP_INFO assets
        assets.Add(new AssetWithData("LEVEL_JSP_01", AssetType.JSP, [0x01, 0x02, 0x03, 0x04]));
        assets.Add(new AssetWithData("LEVEL_JSP_02", AssetType.JSP, [0x05, 0x06, 0x07, 0x08]));
        assets.Add(new AssetJSP_INFO("LEVEL_JSP_INFO_01", GameVersion.BFBB, Platform.GameCube));

        return assets;
    }

    private RandomizableArchive OpenRandomizable(string path, GameVersion game, Platform platform, int seed) =>
        RandomizableArchive.Open(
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

    private static void WriteSyntheticHip(
        string path,
        GameVersion game,
        Platform platform,
        IEnumerable<Asset> assets)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var assetList = assets.ToList();
        var package = ArchiveService.GeneratePackage(
            platform,
            game,
            new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            "2004-05-01");

        var records = new List<AssetRecord>(assetList.Count);
        var defaultIds = new List<uint>();
        var jspInfoIds = new List<uint>();
        foreach (var asset in assetList)
        {
            asset.SetGame(game);
            records.Add(AssetService.BuildAssetRecord(asset, platform));
            if (asset.IsJspInfo)
                jspInfoIds.Add(asset.assetID);
            else
                defaultIds.Add(asset.assetID);
        }

        var layers = new List<ArchiveLayerEntry>
        {
            new()
            {
                Type = LayerType.Default,
                AssetIds = defaultIds,
                DebugValue = -1
            }
        };
        if (jspInfoIds.Count > 0)
        {
            layers.Add(new ArchiveLayerEntry
            {
                Type = LayerType.JSPInfo,
                AssetIds = jspInfoIds,
                DebugValue = -1
            });
        }

        var container = new ArchiveContainer(
            game: game,
            platform: platform,
            package: package,
            assets: records,
            layers: layers,
            hipb: new ArchiveHipbMetadata
            {
                ScoobyPlatform = platform,
                IncrediblesGame = game
            });

        new EvilHopContainerAdapter().Save(container, path, includeHipb: true);
    }

    private static AssetGeneric CreateRawAssetFromEvilHop(
        EvilAsset evilAsset,
        GameVersion game,
        Platform platform,
        AssetType assetType)
    {
        byte[] data = AssetCodec.Write(evilAsset, Serializer.Create(game, platform).Profile);
        return new AssetGeneric(evilAsset.Name, assetType, data) { assetID = evilAsset.Id.Value };
    }
}
