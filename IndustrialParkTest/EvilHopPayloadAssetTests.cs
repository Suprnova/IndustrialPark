using EvilHop.Assets;
using EvilHop.Blocks;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class EvilHopPayloadAssetTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_payload_assets_{Guid.NewGuid():N}");

    public EvilHopPayloadAssetTests()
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
        }
    }

    private Archive SaveAndReload(Archive archive, string fileName, bool allowUnsupportedRawImage = false)
    {
        string path = Path.Combine(tempRoot, fileName);
        archive.Save(path, createBackup: false);

        var result = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            ResolveUnknownGame = archive.Game == GameVersion.Incredibles ? _ => GameVersion.Incredibles : null
        });
        Assert.NotNull(result.Archive);
        if (allowUnsupportedRawImage)
            Assert.All(result.Errors, e =>
            {
                Assert.Equal(ErrorReason.NotImplemented, e.reason);
                Assert.Equal(AssetType.RawImage, e.assetType.AssetType);
            });
        else
            Assert.Empty(result.Errors);
        return result.Archive;
    }

    [Fact]
    public void EvilHopPayloadAsset_StoresMutatesAndRoundTripsThroughAssetCodec()
    {
        byte[] initial = [0x42, 0x49, 0x4B, 0x69, 0x01, 0x02, 0x03, 0x04];
        var payload = new EvilHopPayloadAsset(AssetType.BinkVideo, initial);

        Assert.Equal(SupportState.Payload, payload.Support);
        Assert.Equal(AssetType.BinkVideo, payload.Type);
        Assert.Equal(initial.Length, payload.ByteLength);
        Assert.Equal(initial, payload.GetBytes());
        Assert.Equal(initial, payload.GetPayloadBytes());
        Assert.Equal(initial.Length, payload.GetPayloadByteLength());

        var profile = ArchiveSession.ResolveFormatProfile(null, GameVersion.BFBB, Platform.GameCube);
        byte[] written = AssetCodec.Write(payload, profile);
        Assert.Equal(initial, written);

        var roundTrippedHost = AssetHost.FromRecord(
            new AssetRecord
            {
                AssetID = 1,
                AssetType = AssetType.BinkVideo,
                AssetName = "TEST_BINK",
                Data = written,
                FileSize = written.Length,
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            },
            preferEvilHop: true,
            formatProfile: profile);
        var readPayload = Assert.IsAssignableFrom<PayloadAsset>(roundTrippedHost.EvilHopAsset);
        Assert.Equal(SupportState.Payload, readPayload.Support);
        Assert.Equal(initial, readPayload.GetPayloadBytes());

        byte[] updated = [0xDE, 0xAD, 0xBE, 0xEF];
        payload.SetPayloadBytes(updated);
        Assert.Equal(updated, payload.GetBytes());
        Assert.Equal(updated, AssetCodec.Write(payload, profile));

        payload.SetBytes(null);
        Assert.Empty(payload.GetBytes());
        Assert.Equal(0, payload.ByteLength);
        Assert.Empty(AssetCodec.Write(payload, profile));
    }

    [Fact]
    public void AssetWithData_Subclasses_AreCanonicallyBackedByEvilHopPayloadAsset()
    {
        byte[] modelBytes = [0x10, 0x00, 0x00, 0x00, 0xAA, 0xBB];
        byte[] jspBytes = [0x20, 0x00, 0x00, 0x00, 0xCC, 0xDD];
        byte[] soundBytes = [0x52, 0x49, 0x46, 0x46, 0x11, 0x22, 0x33, 0x44];

        var modl = new AssetMODL("test_model.dff", modelBytes);
        var jsp = new AssetJSP("test_level.jsp", AssetType.JSP, jspBytes);
        var bsp = new AssetJSP("test_level.bsp", AssetType.BSP, jspBytes);
        var snd = new AssetSound("test_sfx", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, soundBytes);
        var snds = new AssetSound("test_stream", AssetType.StreamingSound, GameVersion.BFBB, Platform.GameCube, soundBytes);

        AssetWithData[] assets = [modl, jsp, bsp, snd, snds];
        foreach (var asset in assets)
        {
            var backed = Assert.IsAssignableFrom<IPayloadBackedAsset>(asset);
            Assert.NotNull(backed.BackingPayloadAsset);
            Assert.Equal(asset.assetType, backed.BackingPayloadAsset.Type);
            Assert.Equal(SupportState.Payload, backed.BackingPayloadAsset.Support);

            var host = AssetHost.FromLegacy(asset, Platform.GameCube);
            Assert.True(host.HasBackingPayloadAsset);
            Assert.True(host.TryGetBackingEvilHopAsset(out var evil));
            Assert.Same(backed.BackingPayloadAsset, evil);
            Assert.True(host.TryGetPayloadBytes(out var hostBytes));
            Assert.Equal(asset.Data, hostBytes);

            byte[] serialized = AssetService.BuildAssetRecord(asset, Platform.GameCube).Data;
            Assert.Equal(asset.Data, serialized);

            byte[] mutated = [0x01, 0x02, 0x03, 0x04, 0x05];
            Assert.True(host.TrySetPayloadBytes(mutated));
            Assert.Equal(mutated, asset.Data);
            Assert.Equal(mutated, backed.BackingPayloadAsset.GetPayloadBytes());
            Assert.Equal(mutated, AssetService.BuildAssetRecord(asset, Platform.GameCube).Data);
        }
    }

    [Fact]
    public void AssetGeneric_RawImage_IsBackedByPayloadAsset_WhileUntypedAndCustomRemainRaw()
    {
        byte[] rawBytes = [0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07];
        var rawImage = new AssetGeneric("test_raw", AssetType.RawImage, rawBytes);
        var rawBacked = Assert.IsAssignableFrom<IPayloadBackedAsset>(rawImage);
        Assert.NotNull(rawBacked.BackingPayloadAsset);
        Assert.Equal(AssetType.RawImage, rawBacked.BackingPayloadAsset.Type);
        Assert.Equal(rawBytes, rawBacked.BackingPayloadAsset.GetPayloadBytes());

        var rawHost = AssetHost.FromLegacy(rawImage, Platform.GameCube);
        Assert.True(rawHost.HasBackingPayloadAsset);
        Assert.True(rawHost.TryGetBackingEvilHopAsset(out var rawEvil));
        Assert.Same(rawBacked.BackingPayloadAsset, rawEvil);

        byte[] updated = [0x11, 0x22, 0x33, 0x44];
        Assert.True(rawHost.TrySetPayloadBytes(updated));
        Assert.Equal(updated, rawImage.Data);
        Assert.Equal(updated, rawBacked.BackingPayloadAsset.GetPayloadBytes());

        var cutscene = new AssetGeneric("test_cutscene", AssetType.Cutscene, rawBytes);
        Assert.Null(((IPayloadBackedAsset)cutscene).BackingPayloadAsset);
        var cutsceneHost = AssetHost.FromLegacy(cutscene, Platform.GameCube);
        Assert.False(cutsceneHost.HasBackingPayloadAsset);
        Assert.False(cutsceneHost.TryGetBackingEvilHopAsset(out _));

        var customType = (AssetType)0x58585858u; // "XXXX"
        var customAsset = new AssetGeneric("test_custom", customType, rawBytes);
        Assert.Null(((IPayloadBackedAsset)customAsset).BackingPayloadAsset);
        Assert.False(AssetHost.FromLegacy(customAsset, Platform.GameCube).HasBackingPayloadAsset);
    }

    [Fact]
    public void BinkVideo_OptInPayloadHosting_NonEmptyIsEvilHopBacked_EmptyReturnsNoData()
    {
        Assert.Equal(82, EvilHopStoragePolicy.OptInAssetTypes.Count);
        Assert.Contains(AssetType.BinkVideo, EvilHopStoragePolicy.OptInPayloadAssetTypes);
        Assert.True(EvilHopStoragePolicy.IsOptInPayloadAssetType(AssetType.BinkVideo));

        byte[] binkBytes = [0x42, 0x49, 0x4B, 0x69, 0x10, 0x20, 0x30, 0x40];
        var record = new AssetRecord
        {
            AssetID = BKDRHash.Calculate("INTRO_BINK"),
            AssetType = AssetType.BinkVideo,
            AssetName = "INTRO_BINK",
            Data = binkBytes,
            FileSize = binkBytes.Length,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };

        Assert.True(EvilHopStoragePolicy.ShouldStoreAsEvilHop(record, GameVersion.BFBB, Platform.GameCube));

        var host = Archive.CreateDefaultAssetHost(record, GameVersion.BFBB, Platform.GameCube, out var error);
        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.True(host.IsEvilHopBacked);
        Assert.Null(host.LegacyAsset);
        Assert.Equal(SupportState.Payload, host.SupportState);
        Assert.IsAssignableFrom<PayloadAsset>(host.EvilHopAsset);
        Assert.Equal($"{binkBytes.Length} B", AssetHostDisplayMetadata.FormatInfo(host));

        Assert.True(host.TryGetPayloadBytes(out var readBytes));
        Assert.Equal(binkBytes, readBytes);

        byte[] mutated = [0x42, 0x49, 0x4B, 0x69, 0x99, 0x88];
        Assert.True(host.TrySetPayloadBytes(mutated));
        Assert.Equal(mutated, host.ToAssetRecord().Data);
        Assert.Equal($"{mutated.Length} B", AssetHostDisplayMetadata.FormatInfo(host));

        // Legacy AssetGeneric(BinkVideo) with non-empty data upgrades to native EvilHop PayloadAsset host.
        var legacyBink = new AssetGeneric("LEGACY_BINK", AssetType.BinkVideo, binkBytes);
        var upgradedHost = Archive.CreateDefaultAssetHost(legacyBink, GameVersion.BFBB, Platform.GameCube);
        Assert.True(upgradedHost.IsEvilHopBacked);
        Assert.IsAssignableFrom<PayloadAsset>(upgradedHost.EvilHopAsset);
        Assert.Equal(binkBytes, upgradedHost.ToAssetRecord().Data);

        // Empty BinkVideo preserves ErrorReason.NoData and AssetGeneric fallback.
        var emptyRecord = record with { Data = [], FileSize = 0 };
        var emptyHost = Archive.CreateDefaultAssetHost(emptyRecord, GameVersion.BFBB, Platform.GameCube, out var emptyError);
        Assert.Equal(ErrorReason.NoData, emptyError.reason);
        Assert.False(emptyHost.IsEvilHopBacked);
        Assert.IsType<AssetGeneric>(emptyHost.LegacyAsset);
    }

    [Fact]
    public void Sound_GameCubeIncrediblesPlus_ZeroBytePayload_PreservesNoErrorAndRoundTrips()
    {
        foreach (var soundType in new[] { AssetType.Sound, AssetType.StreamingSound })
        {
            var zeroRecord = new AssetRecord
            {
                AssetID = BKDRHash.Calculate($"GC_EMPTY_{soundType}"),
                AssetType = soundType,
                AssetName = $"GC_EMPTY_{soundType}",
                Data = [],
                FileSize = 0,
                Game = GameVersion.Incredibles,
                Platform = Platform.GameCube
            };

            var host = Archive.CreateDefaultAssetHost(zeroRecord, GameVersion.Incredibles, Platform.GameCube, out var error);
            Assert.Equal(ErrorReason.NoError, error.reason);
            Assert.False(host.IsEvilHopBacked);
            Assert.True(host.HasBackingPayloadAsset);
            var sound = Assert.IsType<AssetSound>(host.LegacyAsset);
            Assert.Empty(sound.Data);
            Assert.Equal("GameCube FSB3  0 B", AssetHostDisplayMetadata.FormatInfo(host));

            // BFBB GameCube 0-byte sound still reports NoData.
            var bfbbZero = zeroRecord with { Game = GameVersion.BFBB };
            var bfbbHost = Archive.CreateDefaultAssetHost(bfbbZero, GameVersion.BFBB, Platform.GameCube, out var bfbbError);
            Assert.Equal(ErrorReason.NoData, bfbbError.reason);
            Assert.IsType<AssetGeneric>(bfbbHost.LegacyAsset);

            // PS2 Incredibles 0-byte sound still reports NoData.
            var ps2Zero = zeroRecord with { Platform = Platform.PlayStation2 };
            var ps2Host = Archive.CreateDefaultAssetHost(ps2Zero, GameVersion.Incredibles, Platform.PlayStation2, out var ps2Error);
            Assert.Equal(ErrorReason.NoData, ps2Error.reason);
            Assert.IsType<AssetGeneric>(ps2Host.LegacyAsset);
        }

        // Full Archive save/reload round-trip for GameCube Incredibles 0-byte sound.
        var archive = new Archive(Platform.GameCube, GameVersion.Incredibles, DateTime.UtcNow, "test", autoLayers: false, addDefaultAssets: false, subscriptions: false);
        int layerIndex = archive.AddLayer(LayerType.Default);
        var sndHost = Archive.CreateDefaultAssetHost(
            new AssetRecord
            {
                AssetID = BKDRHash.Calculate("GC_FSB3_EMPTY"),
                AssetType = AssetType.Sound,
                AssetName = "GC_FSB3_EMPTY",
                Data = [],
                FileSize = 0,
                Game = GameVersion.Incredibles,
                Platform = Platform.GameCube
            },
            GameVersion.Incredibles,
            Platform.GameCube,
            out var createError);
        Assert.Equal(ErrorReason.NoError, createError.reason);
        archive.AddNewAssetHost(sndHost, layerIndex);

        var reloaded = SaveAndReload(archive, "gc_incredibles_empty_sound.hip");
        Assert.True(reloaded.TryGetHost(sndHost.AssetID, out var reloadedHost));
        Assert.True(reloadedHost.HasBackingPayloadAsset);
        Assert.IsType<AssetSound>(reloadedHost.LegacyAsset);
        Assert.True(reloadedHost.TryGetPayloadBytes(out var reloadedBytes));
        Assert.Empty(reloadedBytes);
    }

    [Fact]
    public void PayloadBackedAssets_SaveAndReloadRoundTrip_ThroughArchiveAndEvilHopContainerAdapter()
    {
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "test", autoLayers: false, addDefaultAssets: false, subscriptions: false);

        int defaultLayer = archive.AddLayer(LayerType.Default);
        int soundLayer = archive.AddLayer(LayerType.SRAM);

        byte[] rawBytes = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];
        byte[] binkBytes = [0x42, 0x49, 0x4B, 0x69, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF];
        byte[] soundBytes = [0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77];
        byte[] mutatedRaw = [0xFE, 0xED, 0xFA, 0xCE];
        byte[] mutatedBink = [0x42, 0x49, 0x4B, 0x69, 0x01, 0x02];

        var rawHost = Archive.CreateDefaultAssetHost(
            new AssetRecord
            {
                AssetID = BKDRHash.Calculate("TEST_RAW_IMAGE"),
                AssetType = AssetType.RawImage,
                AssetName = "TEST_RAW_IMAGE",
                Data = rawBytes,
                FileSize = rawBytes.Length,
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            },
            GameVersion.BFBB,
            Platform.GameCube,
            out _);

        var binkHost = Archive.CreateDefaultAssetHost(
            new AssetRecord
            {
                AssetID = BKDRHash.Calculate("TEST_BINK_VIDEO"),
                AssetType = AssetType.BinkVideo,
                AssetName = "TEST_BINK_VIDEO",
                Data = binkBytes,
                FileSize = binkBytes.Length,
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            },
            GameVersion.BFBB,
            Platform.GameCube,
            out _);

        var soundHost = Archive.CreateDefaultAssetHost(
            new AssetRecord
            {
                AssetID = BKDRHash.Calculate("TEST_SOUND_CLIP"),
                AssetType = AssetType.Sound,
                AssetName = "TEST_SOUND_CLIP",
                Data = soundBytes,
                FileSize = soundBytes.Length,
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            },
            GameVersion.BFBB,
            Platform.GameCube,
            out _);

        Assert.True(rawHost.HasBackingPayloadAsset);
        Assert.True(binkHost.IsEvilHopBacked);
        Assert.True(soundHost.HasBackingPayloadAsset);

        archive.AddNewAssetHost(rawHost, defaultLayer);
        archive.AddNewAssetHost(binkHost, defaultLayer);
        archive.AddNewAssetHost(soundHost, soundLayer);

        Assert.True(rawHost.TrySetPayloadBytes(mutatedRaw));
        Assert.True(binkHost.TrySetPayloadBytes(mutatedBink));

        var reloaded = SaveAndReload(archive, "payload_roundtrip.hip", allowUnsupportedRawImage: true);

        Assert.True(reloaded.TryGetHost(rawHost.AssetID, out var reloadedRaw));
        Assert.True(reloadedRaw.HasBackingPayloadAsset);
        Assert.IsType<AssetGeneric>(reloadedRaw.LegacyAsset);
        Assert.True(reloadedRaw.TryGetPayloadBytes(out var reloadedRawBytes));
        Assert.Equal(mutatedRaw, reloadedRawBytes);

        Assert.True(reloaded.TryGetHost(binkHost.AssetID, out var reloadedBink));
        Assert.True(reloadedBink.IsEvilHopBacked);
        Assert.IsAssignableFrom<PayloadAsset>(reloadedBink.EvilHopAsset);
        Assert.True(reloadedBink.TryGetPayloadBytes(out var reloadedBinkBytes));
        Assert.Equal(mutatedBink, reloadedBinkBytes);

        Assert.True(reloaded.TryGetHost(soundHost.AssetID, out var reloadedSound));
        Assert.True(reloadedSound.HasBackingPayloadAsset);
        Assert.IsType<AssetSound>(reloadedSound.LegacyAsset);
        Assert.True(reloadedSound.TryGetPayloadBytes(out var reloadedSoundBytes));
        Assert.Equal(soundBytes, reloadedSoundBytes);
    }

    [Fact]
    public void AssetHostDisplayMetadata_FormatsSoundAndGenericPayloadAssets()
    {
        byte[] sample = new byte[16];

        var gcBfbbSound = AssetHost.FromEvilHop(
            new EvilHopPayloadAsset(AssetType.Sound, sample) { Id = new AssetId(1), Name = "S1" },
            GameVersion.BFBB,
            Platform.GameCube);
        Assert.Equal("GameCube DSP  16 B", AssetHostDisplayMetadata.FormatInfo(gcBfbbSound));

        var gcIncSound = AssetHost.FromEvilHop(
            new EvilHopPayloadAsset(AssetType.StreamingSound, sample) { Id = new AssetId(2), Name = "S2" },
            GameVersion.Incredibles,
            Platform.GameCube);
        Assert.Equal("GameCube FSB3  16 B", AssetHostDisplayMetadata.FormatInfo(gcIncSound));

        var xboxSound = AssetHost.FromEvilHop(
            new EvilHopPayloadAsset(AssetType.Sound, sample) { Id = new AssetId(3), Name = "S3" },
            GameVersion.BFBB,
            Platform.Xbox);
        Assert.Equal("Xbox WAV  16 B", AssetHostDisplayMetadata.FormatInfo(xboxSound));

        var ps2Sound = AssetHost.FromEvilHop(
            new EvilHopPayloadAsset(AssetType.Sound, sample) { Id = new AssetId(4), Name = "S4" },
            GameVersion.BFBB,
            Platform.PlayStation2);
        Assert.Equal("PS2 VAG  16 B", AssetHostDisplayMetadata.FormatInfo(ps2Sound));

        var bink = AssetHost.FromEvilHop(
            new EvilHopPayloadAsset(AssetType.BinkVideo, sample) { Id = new AssetId(5), Name = "B1" },
            GameVersion.BFBB,
            Platform.GameCube);
        Assert.Equal("16 B", AssetHostDisplayMetadata.FormatInfo(bink));
    }

    [Fact]
    public void NonOptedInAndGuardrailTypes_RemainUnchanged()
    {
        byte[] sample = [0x01, 0x02, 0x03, 0x04];

        var cutsceneRecord = new AssetRecord
        {
            AssetID = BKDRHash.Calculate("TEST_CUTS"),
            AssetType = AssetType.Cutscene,
            AssetName = "TEST_CUTS",
            Data = sample,
            FileSize = sample.Length,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        Assert.False(EvilHopStoragePolicy.ShouldStoreAsEvilHop(cutsceneRecord, GameVersion.BFBB, Platform.GameCube));

        var jspInfoRecord = new AssetRecord
        {
            AssetID = BKDRHash.Calculate("TEST_JSP_INFO"),
            AssetType = AssetType.JSP,
            AssetKind = AssetKind.JspInfo,
            AssetName = "TEST_JSP_INFO",
            Data = sample,
            FileSize = sample.Length,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        Assert.False(EvilHopStoragePolicy.ShouldStoreAsEvilHop(jspInfoRecord, GameVersion.BFBB, Platform.GameCube));

        var customRecord = new AssetRecord
        {
            AssetID = BKDRHash.Calculate("TEST_CUSTOM"),
            AssetType = (AssetType)0x5A5A5A5Au, // "ZZZZ"
            AssetName = "TEST_CUSTOM",
            Data = sample,
            FileSize = sample.Length,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        Assert.False(EvilHopStoragePolicy.ShouldStoreAsEvilHop(customRecord, GameVersion.BFBB, Platform.GameCube));
    }

    [Fact]
    public void AssetWithData_And_AssetGeneric_PreserveNullDataSemantics_WhileSynchronizingPayloadBacking()
    {
        var nullJsp = new AssetJSP("corrupt_jsp", AssetType.JSP, null);
        Assert.Null(nullJsp.Data);
        Assert.Empty(((IPayloadBackedAsset)nullJsp).BackingPayloadAsset.GetPayloadBytes());
        Assert.EndsWith("0 B", nullJsp.AssetInfo);

        byte[] populated = [0x01, 0x02, 0x03];
        var host = AssetHost.FromLegacy(nullJsp, Platform.GameCube);
        Assert.True(host.TrySetPayloadBytes(populated));
        Assert.Equal(populated, nullJsp.Data);
        Assert.Equal(populated, ((IPayloadBackedAsset)nullJsp).BackingPayloadAsset.GetPayloadBytes());

        nullJsp.Data = null;
        Assert.Null(nullJsp.Data);
        Assert.Empty(((IPayloadBackedAsset)nullJsp).BackingPayloadAsset.GetPayloadBytes());

        var nullRawImage = new AssetGeneric("null_raw", AssetType.RawImage, null);
        Assert.Null(nullRawImage.Data);
        Assert.Empty(((IPayloadBackedAsset)nullRawImage).BackingPayloadAsset.GetPayloadBytes());

        nullRawImage.Data = populated;
        Assert.Equal(populated, nullRawImage.Data);
        Assert.Equal(populated, ((IPayloadBackedAsset)nullRawImage).BackingPayloadAsset.GetPayloadBytes());

        var nullCutscene = new AssetGeneric("null_cutscene", AssetType.Cutscene, null);
        Assert.Null(nullCutscene.Data);
    }

    [Fact]
    public void PayloadAsset_DynamicTypeDescriptor_ExposesEditableDataAndPreservesHeaderRules()
    {
        byte[] initial = [0x42, 0x49, 0x4B, 0x69, 0x10, 0x20, 0x30, 0x40];
        var record = new AssetRecord
        {
            AssetID = BKDRHash.Calculate("EDITOR_BINK"),
            AssetType = AssetType.BinkVideo,
            AssetName = "EDITOR_BINK",
            Data = initial,
            FileSize = initial.Length,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };

        var host = Archive.CreateDefaultAssetHost(record, GameVersion.BFBB, Platform.GameCube, out var error);
        Assert.Equal(ErrorReason.NoError, error.reason);
        var payload = Assert.IsAssignableFrom<PayloadAsset>(host.EvilHopAsset);

        DynamicTypeDescriptor descriptor = DynamicTypeDescriptor.Create(payload);
        Assert.True(AssetMetadataRegistration.IsProviderRegisteredForType(typeof(PayloadAsset)));

        PropertyDescriptorCollection props = ((ICustomTypeDescriptor)descriptor).GetProperties();
        PropertyDescriptor dataProp = props["Data"];
        Assert.NotNull(dataProp);
        Assert.Equal(typeof(byte[]), dataProp.PropertyType);
        Assert.Equal("Generic Asset", dataProp.Category);
        Assert.False(dataProp.IsReadOnly);
        Assert.True(dataProp.IsBrowsable);

        // Existing read-only EvilAsset header fields remain read-only; Layer and Physical remain hidden.
        foreach (string headerName in new[] { nameof(EvilAsset.Id), nameof(EvilAsset.Type), nameof(EvilAsset.Name), nameof(EvilAsset.FileName), nameof(EvilAsset.Support) })
        {
            PropertyDescriptor headerProp = props[headerName];
            Assert.NotNull(headerProp);
            Assert.True(headerProp.IsReadOnly);
        }
        Assert.Null(props[nameof(EvilAsset.Layer)]);
        Assert.Null(props[nameof(EvilAsset.Physical)]);

        // Reading and editing Data persists through AssetHost.ToAssetRecord().
        Assert.Equal(initial, Assert.IsType<byte[]>(dataProp.GetValue(payload)));

        byte[] updated = [0x42, 0x49, 0x4B, 0x69, 0xFE, 0xED];
        dataProp.SetValue(payload, updated);
        Assert.Equal(updated, Assert.IsType<byte[]>(dataProp.GetValue(payload)));
        Assert.Equal(updated, host.ToAssetRecord().Data);

        // Setting Data to null or an empty array writes zero bytes without throwing.
        dataProp.SetValue(payload, null);
        Assert.Empty(Assert.IsType<byte[]>(dataProp.GetValue(payload)));
        Assert.Empty(host.ToAssetRecord().Data);

        dataProp.SetValue(payload, updated);
        Assert.Equal(updated, host.ToAssetRecord().Data);

        dataProp.SetValue(payload, Array.Empty<byte>());
        Assert.Empty(Assert.IsType<byte[]>(dataProp.GetValue(payload)));
        Assert.Empty(host.ToAssetRecord().Data);

        // EvilHopPayloadAsset subclass also exposes editable Data cleanly.
        var managedPayload = new EvilHopPayloadAsset(AssetType.BinkVideo, initial) { Id = new AssetId(42), Name = "MANAGED_BINK" };
        DynamicTypeDescriptor managedDescriptor = DynamicTypeDescriptor.Create(managedPayload);
        PropertyDescriptor managedDataProp = ((ICustomTypeDescriptor)managedDescriptor).GetProperties()["Data"];
        Assert.NotNull(managedDataProp);
        Assert.Equal("Generic Asset", managedDataProp.Category);
        Assert.False(managedDataProp.IsReadOnly);
        Assert.Equal(initial, Assert.IsType<byte[]>(managedDataProp.GetValue(managedPayload)));

        managedDataProp.SetValue(managedPayload, null);
        Assert.Empty(Assert.IsType<byte[]>(managedDataProp.GetValue(managedPayload)));
        Assert.Equal(0, managedPayload.ByteLength);
    }

    [Fact]
    public void PayloadAsset_InternalMultiAssetEditor_CreateDescriptors_ExposesEditableDataAndPersistsEdits()
    {
        byte[] firstBytes = [0x42, 0x49, 0x4B, 0x69, 0x01, 0x02];
        byte[] secondBytes = [0x42, 0x49, 0x4B, 0x69, 0x03, 0x04, 0x05];

        var firstHost = Archive.CreateDefaultAssetHost(
            new AssetRecord
            {
                AssetID = BKDRHash.Calculate("MULTI_BINK_1"),
                AssetType = AssetType.BinkVideo,
                AssetName = "MULTI_BINK_1",
                Data = firstBytes,
                FileSize = firstBytes.Length,
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            },
            GameVersion.BFBB,
            Platform.GameCube,
            out _);

        var secondHost = Archive.CreateDefaultAssetHost(
            new AssetRecord
            {
                AssetID = BKDRHash.Calculate("MULTI_BINK_2"),
                AssetType = AssetType.BinkVideo,
                AssetName = "MULTI_BINK_2",
                Data = secondBytes,
                FileSize = secondBytes.Length,
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            },
            GameVersion.BFBB,
            Platform.GameCube,
            out _);

        object[] descriptors = InternalMultiAssetEditor.CreateDescriptors([firstHost, secondHost]);
        Assert.Equal(2, descriptors.Length);

        byte[] replacement = [0x42, 0x49, 0x4B, 0x69, 0xAA, 0xBB];
        for (int i = 0; i < descriptors.Length; i++)
        {
            var dtd = Assert.IsType<DynamicTypeDescriptor>(descriptors[i]);
            PropertyDescriptor dataProp = ((ICustomTypeDescriptor)dtd).GetProperties()["Data"];
            Assert.NotNull(dataProp);
            Assert.Equal(typeof(byte[]), dataProp.PropertyType);
            Assert.Equal("Generic Asset", dataProp.Category);
            Assert.False(dataProp.IsReadOnly);

            dataProp.SetValue(dtd.Component, replacement);
        }

        Assert.Equal(replacement, firstHost.ToAssetRecord().Data);
        Assert.Equal(replacement, secondHost.ToAssetRecord().Data);
    }

    [Fact]
    public void NonPayloadEvilAsset_DoesNotExposeSyntheticDataProperty()
    {
        var group = new GroupAsset { Id = new AssetId(100), Name = "TEST_GROUP" };
        DynamicTypeDescriptor descriptor = DynamicTypeDescriptor.Create(group);
        PropertyDescriptorCollection props = ((ICustomTypeDescriptor)descriptor).GetProperties();

        Assert.Null(props["Data"]);
    }

    [Fact]
    public void CustomPayloadAssetWithDeclaredDataProperty_DoesNotDuplicateDataDescriptor()
    {
        var custom = new CustomDeclaredDataPayloadAsset(AssetType.BinkVideo) { Id = new AssetId(101), Name = "CUSTOM_PAYLOAD" };
        DynamicTypeDescriptor descriptor = DynamicTypeDescriptor.Create(custom);
        PropertyDescriptorCollection props = ((ICustomTypeDescriptor)descriptor).GetProperties();

        PropertyDescriptor[] dataProps = props.Cast<PropertyDescriptor>().Where(p => p.Name == "Data").ToArray();
        Assert.Single(dataProps);
        Assert.Equal(typeof(string), dataProps[0].PropertyType);
    }

    private sealed class CustomDeclaredDataPayloadAsset(AssetType type) : PayloadAsset(type)
    {
        public string Data { get; set; } = "custom";
    }
}
