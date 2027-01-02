using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using IpAsset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class RandomizerPayloadNonPromotionTests : IDisposable
{
    private readonly string tempRoot;

    public RandomizerPayloadNonPromotionTests()
    {
        tempRoot = Path.Combine(Path.GetTempPath(), "ip_payload_non_promo_" + Guid.NewGuid().ToString("N"));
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

        public CountingSerializeSimpAsset(string assetName, float positionX = 0f)
            : base(assetName, AssetType.SimpleObject, SerializeSimpleObject(assetName, positionX))
        {
        }

        private static byte[] SerializeSimpleObject(string assetName, float positionX)
        {
            var model = new SimpleObjectAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(assetName)),
                Name = assetName,
                Position = new System.Numerics.Vector3(positionX, 0f, 0f),
                Scale = System.Numerics.Vector3.One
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

    [Fact]
    public void RepeatedPayloadHostReads_DoNotSerializeOrCreateDetachedHosts()
    {
        var sourcePath = Path.Combine(tempRoot, "payload_zero_churn.hip");
        var seedAsset = new AssetWithData("SEED_TEX", AssetType.Texture, [0x01, 0x02, 0x03, 0x04]);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [seedAsset]);

        using var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, 101);

        var countingAssets = new[]
        {
            new CountingSerializePayloadAsset("COUNT_TEX", AssetType.Texture, [0x10, 0x20, 0x30, 0x40]),
            new CountingSerializePayloadAsset("COUNT_MODL", AssetType.Model, [0x21, 0x22, 0x23, 0x24]),
            new CountingSerializePayloadAsset("COUNT_JSP", AssetType.JSP, [0x31, 0x32, 0x33, 0x34]),
            new CountingSerializePayloadAsset("COUNT_SND", AssetType.Sound, [0x41, 0x42, 0x43, 0x44]),
            new CountingSerializePayloadAsset("COUNT_SNDS", AssetType.StreamingSound, [0x51, 0x52, 0x53, 0x54]),
        };

        var expectedHosts = new Dictionary<uint, AssetHost>();
        foreach (var asset in countingAssets)
        {
            var host = AssetHost.FromLegacy(asset, Platform.GameCube, asset.alignment);
            archive.AddNewAssetHost(host, -1);
            expectedHosts[asset.assetID] = host;
        }

        // Repeated GetAssetHost and GetHostsByType calls must return the exact repository host with zero Serialize calls.
        for (int iteration = 0; iteration < 5; iteration++)
        {
            foreach (var asset in countingAssets)
            {
                var byId = archive.GetAssetHost(asset.assetID);
                Assert.Same(expectedHosts[asset.assetID], byId);
                Assert.False(byId.IsEvilHopBacked);

                var byType = archive.GetHostsByType(asset.assetType);
                var matched = Assert.Single(byType, h => h.AssetID == asset.assetID);
                Assert.Same(expectedHosts[asset.assetID], matched);
                Assert.Equal(0, asset.SerializeCallCount);
            }
        }
    }

    [Fact]
    public void PayloadMutationViaTrySetPayloadBytes_PersistsInRepositoryAndAcrossSaveReload()
    {
        var sourcePath = Path.Combine(tempRoot, "payload_write_src.hip");
        var outputPath = Path.Combine(tempRoot, "payload_write_out.hip");

        byte[] initialTexBytes = [0xAA, 0xBB, 0xCC, 0xDD];
        byte[] updatedTexBytes = [0xDE, 0xAD, 0xBE, 0xEF, 0x42, 0x99];
        byte[] initialSndBytes = [0x01, 0x02, 0x03, 0x04];
        byte[] updatedSndBytes = [0xFE, 0xED, 0xFA, 0xCE];

        var tex = new AssetWithData("MUT_TEX", AssetType.Texture, initialTexBytes);
        var snd = new AssetWithData("MUT_SND", AssetType.Sound, initialSndBytes);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [tex, snd]);

        using (var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, 202))
        {
            var texHost = archive.GetAssetHost(tex.assetID);
            var sndHost = Assert.Single(archive.GetHostsByType(AssetType.Sound));

            Assert.Same(archive.GetHost(tex.assetID), texHost);
            Assert.Same(archive.GetHost(snd.assetID), sndHost);
            Assert.False(texHost.IsEvilHopBacked);
            Assert.False(sndHost.IsEvilHopBacked);

            Assert.True(texHost.TrySetPayloadBytes(updatedTexBytes));
            Assert.True(sndHost.TrySetPayloadBytes(updatedSndBytes));

            // Subsequent reads observe the updated bytes immediately without needing a re-add.
            Assert.True(archive.GetAssetHost(tex.assetID).TryGetPayloadBytes(out var readTex));
            Assert.Equal(updatedTexBytes, readTex);
            Assert.True(archive.GetAssetHost(snd.assetID).TryGetPayloadBytes(out var readSnd));
            Assert.Equal(updatedSndBytes, readSnd);

            archive.Save(outputPath);
        }

        // Verify persisted bytes survive full archive save and reload.
        var reloadedContainer = new EvilHopContainerAdapter().Load(outputPath, knownGame: GameVersion.BFBB);
        Assert.Equal(updatedTexBytes, Assert.Single(reloadedContainer.Assets, a => a.AssetID == tex.assetID).Data);
        Assert.Equal(updatedSndBytes, Assert.Single(reloadedContainer.Assets, a => a.AssetID == snd.assetID).Data);
    }

    [Fact]
    public void PromotingOptInLegacyHost_CachesEvilHopHostInRepositoryAcrossAllLookupPaths()
    {
        var sourcePath = Path.Combine(tempRoot, "optin_cache_src.hip");
        var outputPath = Path.Combine(tempRoot, "optin_cache_out.hip");

        var seed = new AssetWithData("SEED_TEX", AssetType.Texture, [0x01, 0x02, 0x03, 0x04]);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [seed]);

        var counterById = new CountingSerializeSimpAsset("SIMP_BY_ID", 3.5f);
        var counterByAll = new CountingSerializeSimpAsset("SIMP_BY_ALL", 4.5f);
        var counterByWhere = new CountingSerializeSimpAsset("SIMP_BY_WHERE", 5.5f);

        using (var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, 303))
        {
            archive.AddNewAssetHost(AssetHost.FromLegacy(counterById, Platform.GameCube), -1);
            archive.AddNewAssetHost(AssetHost.FromLegacy(counterByAll, Platform.GameCube), -1);
            archive.AddNewAssetHost(AssetHost.FromLegacy(counterByWhere, Platform.GameCube), -1);

            // 1. GetAssetHost promotes once and caches in assetRepository.
            var promoted1 = archive.GetAssetHost(counterById.assetID);
            Assert.True(promoted1.IsEvilHopBacked);
            Assert.Same(promoted1, archive.GetHost(counterById.assetID));
            Assert.Equal(1, counterById.SerializeCallCount);

            // Subsequent reads hit the cached EvilHop host with zero additional serialization.
            var promoted1Again = archive.GetAssetHost(counterById.assetID);
            Assert.Same(promoted1, promoted1Again);
            Assert.Equal(1, counterById.SerializeCallCount);

            // Mutating the promoted host without an explicit CommitAssetHost still persists because it is cached in assetRepository.
            var evilSimp1 = Assert.IsType<SimpleObjectAsset>(promoted1.EvilHopAsset);
            evilSimp1.Position = new System.Numerics.Vector3(12.25f, 0f, 0f);

            // 2. GetHostsWhere promotes and caches without throwing InvalidOperationException during enumeration.
            var whereHosts = archive.GetHostsWhere(h => h.AssetID == counterByWhere.assetID);
            var promotedWhere = Assert.Single(whereHosts);
            Assert.True(promotedWhere.IsEvilHopBacked);
            Assert.Same(promotedWhere, archive.GetHost(counterByWhere.assetID));
            Assert.Equal(1, counterByWhere.SerializeCallCount);

            // 3. GetAssetHosts promotes remaining opted-in legacy hosts without throwing during enumeration.
            var allHosts = archive.GetAssetHosts();
            var promotedAll = Assert.Single(allHosts, h => h.AssetID == counterByAll.assetID);
            Assert.True(promotedAll.IsEvilHopBacked);
            Assert.Same(promotedAll, archive.GetHost(counterByAll.assetID));
            Assert.Equal(1, counterByAll.SerializeCallCount);

            // Repeated GetHostsByType returns the exact cached instances with zero extra serialization.
            var countersByType = archive.GetHostsByType(AssetType.SimpleObject);
            Assert.Contains(countersByType, h => ReferenceEquals(h, promoted1));
            Assert.Contains(countersByType, h => ReferenceEquals(h, promotedAll));
            Assert.Contains(countersByType, h => ReferenceEquals(h, promotedWhere));
            Assert.Equal(1, counterById.SerializeCallCount);
            Assert.Equal(1, counterByAll.SerializeCallCount);
            Assert.Equal(1, counterByWhere.SerializeCallCount);

            archive.Save(outputPath);
        }

        // Verify the mutation made to the cached promoted host persisted on save.
        using var reloaded = OpenRandomizable(outputPath, GameVersion.BFBB, Platform.GameCube, 303);
        var reloadedSimp = Assert.IsType<SimpleObjectAsset>(reloaded.GetAssetHost(counterById.assetID).EvilHopAsset);
        Assert.Equal(12.25f, reloadedSimp.Position.X);
    }

    private static void WriteSyntheticHip(
        string filePath,
        GameVersion game,
        Platform platform,
        IReadOnlyList<IpAsset> assets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath));

        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01");
        var records = new List<AssetRecord>(assets.Count);
        foreach (var asset in assets)
        {
            asset.SetGame(game);
            records.Add(AssetService.BuildAssetRecord(asset, platform));
        }

        var layers = LayerService.BuildLayers(assets, game).Select(l => l.ToLayerEntry()).ToList();
        var hipb = new ArchiveHipbMetadata
        {
            HasNoLayers = 0,
            ScoobyPlatform = platform,
            IncrediblesGame = game,
            LayerNames = []
        };

        var container = new ArchiveContainer(game, platform, package, records, layers, hipb);
        new EvilHopContainerAdapter().Save(container, filePath, includeHipb: true);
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
}
