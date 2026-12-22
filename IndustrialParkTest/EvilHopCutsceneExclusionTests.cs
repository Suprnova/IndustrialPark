using EvilHop.Assets;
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
using Xunit;
using Archive = IndustrialPark.Archives.Archive;
using IpAsset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class EvilHopCutsceneExclusionTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_csn_excl_{Guid.NewGuid():N}");

    public EvilHopCutsceneExclusionTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    private static FormatProfile CreatePrototype2001Profile(Platform? platform = Platform.PlayStation2) =>
        Serializer.Create(GameVersion.N100F).Profile with
        {
            Platform = platform,
            StreamDataHasPaddingField = false,
            EntityHasExtendedFields = false,
            LinkHasExtendedFields = false,
            TriggerHasDirectionAndFlags = false,
            CameraHasExtendedFields = false,
            AnimationTableHasStateSpeed = false,
            EnvironmentHasExtendedFields = false,
            NPCHasExtendedFields = false,
        };

    private static byte[] BuildSyntheticCutsceneBytes(
        uint cutsceneAssetId,
        uint topEntryId,
        byte[] topEntryBytes,
        uint timeEntryId,
        byte[] timeEntryBytes)
    {
        byte[] data = new byte[0x1800];
        using (var ms = new MemoryStream(data))
        using (var bw = new BinaryWriter(ms))
        {
            // Header (12 uints = 0x30 bytes, little-endian)
            bw.Write(new byte[] { (byte)'C', (byte)'T', (byte)'S', (byte)'N' });
            bw.Write(cutsceneAssetId); // embeddedAssetID
            bw.Write(1u); // numData
            bw.Write(1u); // numTime
            bw.Write(0u); // maxModel
            bw.Write(0u); // maxBufEven
            bw.Write(0u); // maxBufOdd
            // headerSize: AssetCSN subtracts (numData*16 + numTime*4 + visSize*4 + breakCount*8 + 4)
            // For v1 (1 audio track), remaining headerSize must equal 0x50 -> 0x50 + 16 + 4 + 4 = 0x68.
            bw.Write(0x68u);
            bw.Write(0u); // visCount
            bw.Write(0u); // visSize
            bw.Write(0u); // breakCount
            bw.Write(0u); // pad

            // 1 AudioTrackV1 (0x20 bytes)
            bw.Write(new byte[0x20]);

            // 1 top-level CutsceneData header (16 bytes): DataType=Model(1), AssetID, chunkSize, fileOffset=0x0800
            bw.Write((uint)CutsceneDataType.Model);
            bw.Write(topEntryId);
            bw.Write(topEntryBytes.Length);
            bw.Write(0x0800u);

            // 1 TimeChunk offset (4 bytes) -> 0x1000
            bw.Write(0x1000u);

            // total file size (4 bytes)
            bw.Write((uint)data.Length);

            // Top-level payload at 0x0800
            ms.Position = 0x0800;
            bw.Write(topEntryBytes);

            // TimeChunk at 0x1000
            ms.Position = 0x1000;
            bw.Write(0.0f); // startTime
            bw.Write(1.0f); // endTime
            bw.Write(1u);   // numData
            bw.Write(0u);   // chunkIndex

            // TimeChunk CutsceneData header (16 bytes): DataType=Sound(5), AssetID, chunkSize, fileOffset=0
            bw.Write((uint)CutsceneDataType.Sound);
            bw.Write(timeEntryId);
            bw.Write(timeEntryBytes.Length);
            bw.Write(0u);
            bw.Write(timeEntryBytes);
        }

        return data;
    }

    private static (AssetCSN Asset, AssetRecord Record, byte[] CanonicalBytes) CreateSyntheticCutscene(
        GameVersion game,
        Platform platform,
        uint assetId = 0x11223344u)
    {
        byte[] topPayload = [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x23, 0x45, 0x67];
        byte[] timePayload = [0xCA, 0xFE, 0xBA, 0xBE, 0x89, 0xAB, 0xCD, 0xEF];
        byte[] rawBytes = BuildSyntheticCutsceneBytes(assetId, 0xAABBCCDDu, topPayload, 0x55667788u, timePayload);

        var initialRecord = new AssetRecord
        {
            AssetID = assetId,
            AssetKind = new AssetKind(AssetType.Cutscene),
            Flags = AssetFlags.SourceFile,
            AssetName = "TEST_CUTSCENE",
            AssetFileName = "",
            Data = rawBytes,
            FileSize = rawBytes.Length,
            Game = game,
            Platform = platform
        };

        IpAsset parsed = AssetService.ConvertRecordToAsset(initialRecord, testBuild: false, out var error);
        Assert.Equal(ErrorReason.NoError, error.reason);
        var csn = Assert.IsType<AssetCSN>(parsed);
        csn.SetGame(game);

        // Normalize through AssetCSN.Serialize so maxModel/maxBufEven/maxBufOdd are canonical.
        var canonicalRecord = AssetService.BuildAssetRecord(csn, platform);
        Assert.Equal(0x1800, canonicalRecord.Data.Length);
        return (csn, canonicalRecord, canonicalRecord.Data);
    }

    private static void WriteSyntheticHip(
        string outputPath,
        GameVersion game,
        Platform platform,
        IReadOnlyList<IpAsset> assets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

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
        new EvilHopContainerAdapter().Save(container, outputPath, includeHipb: true);
    }

    private sealed class ThrowingSerializeCustomAsset : AssetGeneric
    {
        public bool SerializeCalled { get; private set; }

        public ThrowingSerializeCustomAsset(string assetName, AssetType customType, byte[] data)
            : base(assetName, customType, data)
        {
        }

        public override void Serialize(EvilHop.Primitives.EndianWriter writer)
        {
            SerializeCalled = true;
            throw new InvalidOperationException("CreateAssetHost should not serialize unknown custom asset types.");
        }
    }

    [Fact]
    public void ShouldStoreAsEvilHop_ReturnsFalseForCutscene_UnderDefaultAndPrototypeProfiles()
    {
        var (_, bfbbRecord, _) = CreateSyntheticCutscene(GameVersion.BFBB, Platform.Xbox);
        var (_, n100fRecord, _) = CreateSyntheticCutscene(GameVersion.N100F, Platform.PlayStation2);
        var protoProfile = CreatePrototype2001Profile(Platform.PlayStation2);

        Assert.NotEqual(Serializer.Create(GameVersion.N100F, Platform.PlayStation2).Profile, protoProfile);

        // Guardrail: AssetHost.GetEvilHopSupport still reports raw EvilHop v0.9.0 capability.
        Assert.Equal(SupportState.Typed, AssetHost.GetEvilHopSupport(bfbbRecord, GameVersion.BFBB, Platform.Xbox));
        Assert.Equal(SupportState.Typed, AssetHost.GetEvilHopSupport(n100fRecord, GameVersion.N100F, Platform.PlayStation2));

        // Storage policy rejects Cutscene regardless of profile.
        Assert.False(EvilHopStoragePolicy.ShouldStoreAsEvilHop(bfbbRecord, GameVersion.BFBB, Platform.Xbox));
        Assert.False(EvilHopStoragePolicy.ShouldStoreAsEvilHop(n100fRecord, GameVersion.N100F, Platform.PlayStation2));
    }

    [Fact]
    public void ShouldPromoteToEvilHop_EnforcesOptInAndPayloadPolicy()
    {
        // Cutscene is SupportState.Typed in EvilHop v0.9.0, but NOT opted in -> rejected.
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.Cutscene), GameVersion.BFBB));
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.Cutscene), GameVersion.N100F));

        // JspInfo -> rejected.
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(AssetKind.JspInfo, GameVersion.BFBB));

        // Unknown custom asset type -> rejected.
        AssetType customType = (AssetType)0x58595A57;
        Assert.False(customType.IsKnownAssetType());
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(customType), GameVersion.BFBB));

        // Untyped non-dynamic and dynamic kinds -> rejected.
        Assert.Equal(SupportState.Untyped, AssetSupport.Of(AssetType.DashTrack, GameVersion.BFBB));
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.DashTrack), GameVersion.BFBB));
        Assert.Equal(SupportState.Untyped, AssetSupport.Of(DynamicKind.EnemySBStandard, GameVersion.Incredibles, 1));
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(AssetKind.FromDynamic(DynamicKind.EnemySBStandard), GameVersion.Incredibles, dynamicVersion: 1));

        // Non-opt-in SupportState.Payload types -> rejected.
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.Texture), GameVersion.BFBB));
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.Model), GameVersion.BFBB));
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.BSP), GameVersion.BFBB));
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.JSP), GameVersion.BFBB));
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.Sound), GameVersion.BFBB));
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.StreamingSound), GameVersion.BFBB));
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.StreamingTexture), GameVersion.BFBB));
        Assert.False(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.RawImage), GameVersion.BFBB));

        // Opted-in SupportState.Payload type -> allowed.
        Assert.True(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.BinkVideo), GameVersion.BFBB));

        // Opted-in SupportState.Typed types -> allowed.
        Assert.True(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.Timer), GameVersion.BFBB));
        Assert.True(EvilHopStoragePolicy.ShouldPromoteToEvilHop(new AssetKind(AssetType.Player), GameVersion.N100F));
        Assert.True(EvilHopStoragePolicy.ShouldPromoteToEvilHop(AssetKind.FromDynamic(DynamicKind.TalkBox), GameVersion.BFBB, dynamicVersion: 11));
    }

    [Fact]
    public void ArchiveHostCreationAndPastePaths_KeepCutsceneLegacyBackedUnderNonDefaultProfile_AndPreserveBytes()
    {
        var protoProfile = CreatePrototype2001Profile(Platform.PlayStation2);
        var (csn, canonicalRecord, canonicalBytes) = CreateSyntheticCutscene(GameVersion.N100F, Platform.PlayStation2);

        // 1. Archive.CreateAssetHostForStorage (legacy overload & record overload)
        var storageHostFromLegacy = Archive.CreateAssetHostForStorage(csn, GameVersion.N100F, Platform.PlayStation2, protoProfile);
        Assert.False(storageHostFromLegacy.IsEvilHopBacked);
        Assert.IsType<AssetCSN>(storageHostFromLegacy.LegacyAsset);
        Assert.Equal(canonicalBytes, storageHostFromLegacy.ToAssetRecord(GameVersion.N100F, Platform.PlayStation2).Data);

        var storageHostFromRecord = Archive.CreateAssetHostForStorage(
            canonicalRecord, GameVersion.N100F, Platform.PlayStation2, testBuild: false, out var storageErr, protoProfile);
        Assert.Equal(ErrorReason.NoError, storageErr.reason);
        Assert.False(storageHostFromRecord.IsEvilHopBacked);
        Assert.IsType<AssetCSN>(storageHostFromRecord.LegacyAsset);
        Assert.Equal(canonicalBytes, storageHostFromRecord.ToAssetRecord(GameVersion.N100F, Platform.PlayStation2).Data);

        // 2. Archive.CreateDefaultAssetHost (legacy overload & record overload)
        var defaultHostFromLegacy = Archive.CreateDefaultAssetHost(csn, GameVersion.N100F, Platform.PlayStation2, protoProfile);
        Assert.False(defaultHostFromLegacy.IsEvilHopBacked);
        Assert.IsType<AssetCSN>(defaultHostFromLegacy.LegacyAsset);
        Assert.Equal(canonicalBytes, defaultHostFromLegacy.ToAssetRecord(GameVersion.N100F, Platform.PlayStation2).Data);

        var defaultHostFromRecord = Archive.CreateDefaultAssetHost(
            canonicalRecord, GameVersion.N100F, Platform.PlayStation2, out var defaultErr, protoProfile);
        Assert.Equal(ErrorReason.NoError, defaultErr.reason);
        Assert.False(defaultHostFromRecord.IsEvilHopBacked);
        Assert.IsType<AssetCSN>(defaultHostFromRecord.LegacyAsset);
        Assert.Equal(canonicalBytes, defaultHostFromRecord.ToAssetRecord(GameVersion.N100F, Platform.PlayStation2).Data);

        // 3. Archive.AddMultipleAssetHosts under a non-default FormatProfile
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.N100F,
            new DateTime(2001, 6, 11, 12, 0, 0, DateTimeKind.Utc),
            "Mon Jun 11 12:00:00 2001",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance,
            formatProfile: protoProfile);
        try
        {
            archive.AddLayer(LayerType.Default);
            Assert.Equal(protoProfile, archive.FormatProfile);

            var pastedHost = AssetHost.FromLegacy(csn, Platform.PlayStation2, csn.alignment, protoProfile);
            var addedHosts = archive.AddMultipleAssetHosts([pastedHost], layerIndex: 0, overwrite: true);

            var added = Assert.Single(addedHosts);
            Assert.False(added.IsEvilHopBacked);
            Assert.IsType<AssetCSN>(added.LegacyAsset);
            Assert.Equal(canonicalBytes, added.ToAssetRecord(GameVersion.N100F, Platform.PlayStation2).Data);

            // Save and reload via container adapter to confirm chunked media bytes survive full round-trip.
            var savedPath = Path.Combine(tempRoot, "proto_csn.hip");
            archive.Save(savedPath);

            var loadedContainer = new EvilHopContainerAdapter().Load(savedPath, knownGame: GameVersion.N100F);
            var savedRecord = Assert.Single(loadedContainer.Assets, a => a.AssetID == csn.assetID);
            Assert.Equal(canonicalBytes, savedRecord.Data);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void RandomizableArchive_KeepsCutsceneLegacyBackedAcrossAllHostLookups_AndPreservesChunkedMediaBytes()
    {
        var sourcePath = Path.Combine(tempRoot, "bfbb_csn.hip");
        var outputPath = Path.Combine(tempRoot, "bfbb_csn_out.hip");

        var (csn, _, canonicalBytes) = CreateSyntheticCutscene(GameVersion.BFBB, Platform.Xbox);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.Xbox, [csn]);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.BFBB,
                KnownPlatform = Platform.Xbox
            },
            new Random(1234),
            tempRoot);
        try
        {
            // GetAssetHost
            var byId = archive.GetAssetHost(csn.assetID);
            Assert.False(byId.IsEvilHopBacked);
            Assert.IsType<AssetCSN>(byId.LegacyAsset);

            // GetAssetHosts
            var allHosts = archive.GetAssetHosts();
            var fromAll = Assert.Single(allHosts, h => h.AssetID == csn.assetID);
            Assert.False(fromAll.IsEvilHopBacked);
            Assert.IsType<AssetCSN>(fromAll.LegacyAsset);

            // TryGetEvilHopHost<CutsceneAsset>
            Assert.False(archive.TryGetEvilHopHost<CutsceneAsset>(csn.assetID, out var evilHost, out var evilCsn));
            Assert.Null(evilHost);
            Assert.Null(evilCsn);

            // GetHostsByType
            var byType = Assert.Single(archive.GetHostsByType(AssetType.Cutscene));
            Assert.False(byType.IsEvilHopBacked);
            Assert.IsType<AssetCSN>(byType.LegacyAsset);

            // GetHostsWhere
            var byWhere = Assert.Single(archive.GetHostsWhere(h => h.AssetID == csn.assetID));
            Assert.False(byWhere.IsEvilHopBacked);
            Assert.IsType<AssetCSN>(byWhere.LegacyAsset);

            // CommitAssetHost + Save
            archive.CommitAssetHost(byId);
            archive.Save(outputPath);

            // Verify saved bytes preserve full chunked media data byte-for-byte.
            var loadedContainer = new EvilHopContainerAdapter().Load(outputPath, knownGame: GameVersion.BFBB);
            var savedRecord = Assert.Single(loadedContainer.Assets, a => a.AssetID == csn.assetID);
            Assert.Equal(canonicalBytes, savedRecord.Data);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void RandomizableArchive_EnsurePreferredHost_ReturnsExistingLegacyHostImmediatelyForUnknownCustomAssetType()
    {
        var sourcePath = Path.Combine(tempRoot, "bfbb_custom.hip");
        var tex = new AssetWithData("DUMMY_TEX", AssetType.Texture, [0x01, 0x02, 0x03, 0x04]);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [tex]);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.BFBB,
                KnownPlatform = Platform.GameCube
            },
            new Random(99),
            tempRoot);
        try
        {
            AssetType unknownCustomType = (AssetType)0x58595A57;
            Assert.False(unknownCustomType.IsKnownAssetType());

            var customAsset = new ThrowingSerializeCustomAsset("CUSTOM_RAW_ASSET", unknownCustomType, [0xAA, 0xBB, 0xCC, 0xDD]);
            var legacyHost = AssetHost.FromLegacy(customAsset, Platform.GameCube, customAsset.alignment);
            archive.AddNewAssetHost(legacyHost, -1);

            // If EnsurePreferredHost called CreateAssetHost, ThrowingSerializeCustomAsset.Serialize would throw.
            var resolved = archive.GetAssetHost(customAsset.assetID);
            Assert.Same(legacyHost, resolved);
            Assert.False(resolved.IsEvilHopBacked);
            Assert.False(customAsset.SerializeCalled);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void RandomizableArchive_KeepsNonOptInPayloadsLegacyBacked_AndPromotesOptInBinkVideo()
    {
        var sourcePath = Path.Combine(tempRoot, "bfbb_payloads.hip");

        var tex = new AssetWithData("PAYLOAD_TEX", AssetType.Texture, [0x10, 0x20, 0x30, 0x40]);
        var jsp = new AssetJSP("PAYLOAD_JSP", AssetType.JSP, [0x50, 0x60, 0x70, 0x80]);
        var snd = new AssetWithData("PAYLOAD_SND", AssetType.Sound, [0x01, 0x02, 0x03, 0x04]);
        var snds = new AssetWithData("PAYLOAD_SNDS", AssetType.StreamingSound, [0x11, 0x12, 0x13, 0x14]);
        var bik = new AssetWithData("PAYLOAD_BIK", AssetType.BinkVideo, [0x42, 0x49, 0x4B, 0x69]);

        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [tex, jsp, snd, snds, bik]);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.BFBB,
                KnownPlatform = Platform.GameCube
            },
            new Random(7),
            tempRoot);
        try
        {
            foreach (var asset in new IpAsset[] { tex, jsp, snd, snds })
            {
                var repoHost = archive.GetHost(asset.assetID);
                var host = archive.GetAssetHost(asset.assetID);
                Assert.Same(repoHost, host);
                Assert.False(host.IsEvilHopBacked, $"Expected {asset.assetType} to remain legacy-backed without read-time promotion.");
                Assert.True(host.TryGetPayloadBytes(out var payload));
                Assert.NotEmpty(payload);
            }

            var bikHost = archive.GetAssetHost(bik.assetID);
            Assert.True(bikHost.IsEvilHopBacked, "Expected opted-in BinkVideo to remain EvilHop-backed.");
            Assert.Equal(SupportState.Payload, bikHost.SupportState);
            Assert.True(bikHost.TryGetEvilHopAsset<PayloadAsset>(out _));
        }
        finally
        {
            archive.Dispose();
        }
    }
}
