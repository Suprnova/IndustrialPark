#nullable enable
using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

public class TableAndSoundEvilHopHostTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"ip_table_sound_evilhop_{Guid.NewGuid():N}");

    public TableAndSoundEvilHopHostTests()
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

    private static Archive CreateArchive(GameVersion game, Platform platform, bool autoLayers = false) =>
        new(platform, game, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), "test", autoLayers, false, false, HeadlessArchiveHost.Instance);

    private static byte[] BuildSyntheticDspSound(uint sampleRate = 32000, uint numSamples = 64000, byte[]? payload = null)
    {
        var entry = new EntrySoundInfo_GCN_V1
        {
            num_samples = numSamples,
            num_adpcm_nibbles = numSamples,
            sample_rate = sampleRate,
            Loop = false,
            format = 0,
            loop_start_offset = 0,
            loop_end_offset = 0,
            initial_offset_value = 2,
            gain_factor = 0,
            pred_scale = 0x1234,
            yn1 = 1,
            yn2 = 2
        };
        entry.coefs[0] = 100;
        entry.coefs[1] = -50;
        byte[] header = entry.SoundHeader;
        byte[] body = payload ?? [0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88];
        return [.. header, .. body];
    }

    private static byte[] BuildSyntheticXboxWav(short formatTag = (short)XboxFormat.PCM, int sampleRate = 22050, byte[]? payload = null)
    {
        byte[] body = payload ?? [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];
        bool isAdpcm = formatTag == (short)XboxFormat.XboxADPCM;
        int fmtLen = isAdpcm ? 0x14 : 0x10;
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        bw.Write("RIFF"u8);
        bw.Write(4 + 8 + fmtLen + 8 + body.Length);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(fmtLen);
        bw.Write(formatTag);
        bw.Write((short)1); // channels
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2); // avgBytesPerSec
        bw.Write((short)(isAdpcm ? 36 : 2)); // blockAlign
        bw.Write((short)(isAdpcm ? 4 : 16)); // bitsPerSample
        if (isAdpcm)
        {
            bw.Write((short)2); // cbSize
            bw.Write((short)64); // samplesPerBlock
        }
        bw.Write("data"u8);
        bw.Write(body.Length);
        bw.Write(body);
        return ms.ToArray();
    }

    private static byte[] BuildSyntheticPs2Vag(uint sampleRate = 22050, string trackName = "TEST_VAG", byte[]? payload = null)
    {
        byte[] body = payload ?? new byte[64];
        for (int i = 16; i < body.Length; i++)
            body[i] = (byte)(i & 0xFF);

        // Big-endian VAGp header (as produced by raw VAG files before VagHeaderToLittleEndian)
        byte[] header = new byte[0x30];
        header[0] = (byte)'V';
        header[1] = (byte)'A';
        header[2] = (byte)'G';
        header[3] = (byte)'p';
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), 3u); // Version
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(12, 4), (uint)body.Length); // DataSize
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16, 4), sampleRate); // SampleRate
        byte[] nameBytes = Encoding.ASCII.GetBytes(trackName.PadRight(16, '\0'));
        Buffer.BlockCopy(nameBytes, 0, header, 32, 16);

        return [.. header, .. body];
    }

    private static byte[] BuildSyntheticGcnV2Fsb3(string sampleName = "TEST_FSB", uint sampleRate = 32000, uint sampleCount = 32000, byte[]? payload = null)
    {
        byte[] data = payload ?? [0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF, 0x10, 0x20];
        var bank = new SoundInfoAsset.SoundBank
        {
            Version = 196609u,
            Mode = SoundInfoAsset.BankMode.None,
            Padding = ImmutableArray<byte>.Empty
        };
        var sample = new SoundInfoAsset.Sample
        {
            Name = sampleName,
            SampleCount = sampleCount,
            LoopStart = 0,
            LoopEnd = sampleCount > 0 ? sampleCount - 1 : 0,
            Mode = SoundInfoAsset.SampleMode.LoopOff | SoundInfoAsset.SampleMode.Mono | SoundInfoAsset.SampleMode.Hardware3D | SoundInfoAsset.SampleMode.GcAdpcm,
            SampleRate = sampleRate,
            Volume = 255,
            Pan = 128,
            Priority = 255,
            ChannelCount = 1,
            MinDistance = 1f,
            MaxDistance = 1000000f,
            Data = ImmutableArray.Create(data)
        };
        var ch = new SoundInfoAsset.DspChannel
        {
            Gain = 0,
            PredictorScale = 0x10,
            History1 = 1,
            History2 = 2
        };
        ch.Coefficients.Clear();
        for (int i = 0; i < 16; i++)
            ch.Coefficients.Add((short)(i * 10));
        sample.DspChannels.Add(ch);
        bank.Samples.Add(sample);

        using var ms = new MemoryStream();
        bank.SaveTo(ms);
        return ms.ToArray();
    }

    #region TableAssetManager

    [Theory]
    [InlineData(AssetType.PipeInfoTable, typeof(PipeInfoTableAsset), LayerType.Default)]
    [InlineData(AssetType.CollisionTable, typeof(CollisionTableAsset), LayerType.Default)]
    [InlineData(AssetType.LODTable, typeof(LODTableAsset), LayerType.Default)]
    [InlineData(AssetType.SimpleShadowTable, typeof(SimpleShadowTableAsset), LayerType.Default)]
    [InlineData(AssetType.JawDataTable, typeof(JawDataTableAsset), LayerType.Default)]
    [InlineData(AssetType.SoundInfo, typeof(SoundInfoAsset), LayerType.SoundTable)]
    public void TableAssetManager_GetTableHost_CreatesEvilHopHostForOptedInTypes_AndNeverReturnsNull(
        AssetType assetType,
        Type expectedEvilHopType,
        LayerType expectedLayerType)
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);

        Assert.Null(archive.TableManager.GetTableHost(assetType, create: false));

        AssetHost created = archive.TableManager.GetTableHost(assetType, create: true);
        Assert.NotNull(created);
        Assert.True(created.IsEvilHopBacked);
        Assert.Null(created.LegacyAsset);
        Assert.IsType(expectedEvilHopType, created.EvilHopAsset);
        Assert.Equal(assetType, created.AssetType);
        Assert.True(archive.ContainsAsset(created.AssetID));

        int layerIdx = archive.GetLayerFromAssetID(created.AssetID);
        Assert.True(layerIdx >= 0);
        Assert.Equal(expectedLayerType, archive.GetLayerTypeGeneric(layerIdx));

        // Second lookup returns the exact same host without duplicating.
        AssetHost second = archive.TableManager.GetTableHost(assetType, create: true);
        Assert.Same(created, second);
        Assert.Equal(1, archive.AssetCount);
    }

    [Fact]
    public void TableAssetManager_GetTableHost_PreservesExistingLegacyHostFallback()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        var legacyPipt = new AssetPIPT("legacy_pipt");
        archive.AddNewAssetHost(AssetHost.FromLegacy(legacyPipt, archive.Platform), layer);

        AssetHost host = archive.TableManager.GetPIPTHost(create: true);
        Assert.NotNull(host);
        Assert.False(host.IsEvilHopBacked);
        Assert.Same(legacyPipt, host.LegacyAsset);
        Assert.Same(legacyPipt, archive.TableManager.GetPIPT(create: false));
        Assert.Equal(1, archive.AssetCount);
    }

    #endregion

    #region SoundManager (EvilHop + Legacy Parity across PS2, Xbox, GCN V1, GCN V2)

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, AssetType.Sound)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, AssetType.StreamingSound)]
    [InlineData(GameVersion.BFBB, Platform.Xbox, AssetType.Sound)]
    [InlineData(GameVersion.BFBB, Platform.Xbox, AssetType.StreamingSound)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, AssetType.Sound)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, AssetType.StreamingSound)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, AssetType.Sound)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, AssetType.StreamingSound)]
    public void SoundManager_EvilHopHost_MatchesLegacyParity_ForAddHeaderCompleteDataAndRemove(
        GameVersion game,
        Platform platform,
        AssetType soundType)
    {
        byte[] rawSound = (game, platform) switch
        {
            (_, Platform.PlayStation2) => BuildSyntheticPs2Vag(),
            (_, Platform.Xbox) => BuildSyntheticXboxWav(),
            (GameVersion.Incredibles, Platform.GameCube) => BuildSyntheticGcnV2Fsb3(),
            (_, Platform.GameCube) => BuildSyntheticDspSound(),
            _ => throw new NotSupportedException()
        };

        // 1. EvilHop-backed archive (auto-creates EvilHop SoundInfoAsset via TableAssetManager)
        var evilArchive = CreateArchive(game, platform);
        int evilSram = evilArchive.GetOrCreateLayerOfType(LayerType.SRAM);
        var evilSound = new AssetSound("test_snd_01", soundType, game, platform, (byte[])rawSound.Clone());
        evilArchive.AddNewAsset(evilSound, evilSram);

        AssetHost evilSndiHost = evilArchive.TableManager.GetSNDIHost(create: true);
        Assert.True(evilSndiHost.IsEvilHopBacked);

        int evilNotifications = 0;
        evilSndiHost.AssetPropertyChanged += hard =>
        {
            Assert.False(hard);
            evilNotifications++;
        };

        evilArchive.SoundManager.AddToSoundInfo(evilSound);
        Assert.Equal(1, evilNotifications);

        byte[] evilHeader = evilArchive.SoundManager.GetHeaderFromSoundInfo(evilSound.assetID, soundType);
        byte[] evilComplete = evilArchive.SoundManager.GetCompleteSoundData(evilSound.assetID, soundType, evilSound.Data);

        // 2. Legacy-backed archive for parity comparison
        var legacyArchive = CreateArchive(game, platform);
        int legacySram = legacyArchive.GetOrCreateLayerOfType(LayerType.SRAM);
        int legacySndiLayer = legacyArchive.GetOrCreateLayerOfType(LayerType.SoundTable);
        Asset legacySndi = (game, platform) switch
        {
            (_, Platform.PlayStation2) => new AssetSNDI_PS2("sound_info"),
            (_, Platform.Xbox) => new AssetSNDI_XBOX("sound_info"),
            (GameVersion.Incredibles, Platform.GameCube) => new AssetSNDI_GCN_V2("sound_info"),
            _ => new AssetSNDI_GCN_V1("sound_info")
        };
        legacySndi.SetGame(game);
        legacyArchive.AddNewAsset(legacySndi, legacySndiLayer);

        var legacySound = new AssetSound("test_snd_01", soundType, game, platform, (byte[])rawSound.Clone());
        legacyArchive.AddNewAsset(legacySound, legacySram);
        legacyArchive.SoundManager.AddToSoundInfo(legacySound);

        byte[] legacyHeader = legacyArchive.SoundManager.GetHeaderFromSoundInfo(legacySound.assetID, soundType);
        byte[] legacyComplete = legacyArchive.SoundManager.GetCompleteSoundData(legacySound.assetID, soundType, legacySound.Data);

        // Verify byte parity between EvilHop and legacy SoundManager outputs.
        Assert.Equal(legacySound.Data, evilSound.Data);
        Assert.Equal(legacyHeader, evilHeader);
        Assert.Equal(legacyComplete, evilComplete);

        // Add a JAW entry (EvilHop-backed where Typed, legacy fallback otherwise) and verify RemoveFromSoundInfo removes both SNDI and JAW entries and notifies both.
        SoundEditorCoordinator.ApplyJawData(evilArchive.TableManager, evilSound, [1, 2, 3, 4]);
        AssetHost evilJawHost = evilArchive.TableManager.GetJAWHost(create: false);
        Assert.NotNull(evilJawHost);
        bool expectEvilHopJaw = AssetSupport.Of(AssetType.JawDataTable, game) == SupportState.Typed;
        Assert.Equal(expectEvilHopJaw, evilJawHost.IsEvilHopBacked);
        if (expectEvilHopJaw)
        {
            var evilJaw = Assert.IsType<JawDataTableAsset>(evilJawHost.EvilHopAsset);
            Assert.Single(evilJaw.Entries);
        }
        else
        {
            var legacyJaw = Assert.IsType<AssetJAW>(evilJawHost.LegacyAsset);
            Assert.Single(legacyJaw.Entries);
        }

        int jawNotifications = 0;
        evilJawHost.AssetPropertyChanged += hard =>
        {
            Assert.False(hard);
            jawNotifications++;
        };

        evilArchive.SoundManager.RemoveFromSoundInfo(evilSound.assetID, soundType);
        Assert.Equal(2, evilNotifications);
        Assert.Equal(1, jawNotifications);
        if (expectEvilHopJaw)
            Assert.Empty(((JawDataTableAsset)evilJawHost.EvilHopAsset).Entries);
        else
            Assert.Empty(((AssetJAW)evilJawHost.LegacyAsset).Entries);
        Assert.Throws<Exception>(() => evilArchive.SoundManager.GetHeaderFromSoundInfo(evilSound.assetID, soundType));
    }

    [Fact]
    public void SoundManager_GcnV2_MultiSoundAddAndRemove_CompactsBankAndSampleIndices()
    {
        var archive = CreateArchive(GameVersion.Incredibles, Platform.GameCube);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);

        var sfx1 = new AssetSound("sfx_one", AssetType.Sound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("SFX1", 32000, 16000, [1, 2, 3, 4]));
        var sfx2 = new AssetSound("sfx_two", AssetType.Sound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("SFX2", 44100, 22050, [5, 6, 7, 8]));
        var stream1 = new AssetSound("stream_one", AssetType.StreamingSound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("STRM1", 22050, 11025, [9, 10, 11, 12]));

        archive.AddNewAsset(sfx1, sram);
        archive.AddNewAsset(sfx2, sram);
        archive.AddNewAsset(stream1, sram);

        archive.SoundManager.AddToSoundInfo(sfx1);
        archive.SoundManager.AddToSoundInfo(sfx2);
        archive.SoundManager.AddToSoundInfo(stream1);

        var sndi = Assert.IsType<SoundInfoAsset>(archive.TableManager.GetSNDIHost(false).EvilHopAsset);
        Assert.Equal(2, sndi.SoundBanks.Count); // bank 0 = effects (2 samples), bank 1 = stream1
        Assert.Equal(3, sndi.Sounds.Count);

        // Remove first SFX -> sfx2's SampleIndex should compact to 0 and still resolve cleanly.
        archive.SoundManager.RemoveFromSoundInfo(sfx1.assetID, AssetType.Sound);
        Assert.Equal(2, sndi.SoundBanks.Count);
        Assert.Equal(2, sndi.Sounds.Count);
        Assert.NotEmpty(archive.SoundManager.GetHeaderFromSoundInfo(sfx2.assetID, AssetType.Sound));
        Assert.NotEmpty(archive.SoundManager.GetHeaderFromSoundInfo(stream1.assetID, AssetType.StreamingSound));

        // Remove second SFX -> empty bank 0 is removed and stream1's SoundBankIndex compacts to 0.
        archive.SoundManager.RemoveFromSoundInfo(sfx2.assetID, AssetType.Sound);
        Assert.Single(sndi.SoundBanks);
        Assert.Single(sndi.Sounds);
        Assert.Equal(0, sndi.Sounds[0].SoundBankIndex);
        Assert.NotEmpty(archive.SoundManager.GetHeaderFromSoundInfo(stream1.assetID, AssetType.StreamingSound));
    }

    #endregion

    #region Archive.ImportSounds and Archive.GetSoundData

    [Fact]
    public void Archive_ImportSounds_And_GetSoundData_WorkOnEvilHopSoundInfoHost()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.Xbox);
        byte[] wav = BuildSyntheticXboxWav((short)XboxFormat.XboxADPCM, 22050, [0x10, 0x20, 0x30, 0x40]);
        var sound = new AssetSound("imported_xbox_snd", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, wav);

        var imported = archive.ImportSounds([sound], forceOverwrite: true).ToList();
        Assert.Single(imported);

        AssetHost sndiHost = archive.TableManager.GetSNDIHost(false);
        Assert.NotNull(sndiHost);
        Assert.True(sndiHost.IsEvilHopBacked);

        byte[] complete = archive.GetSoundData(sound.assetID, sound.Data);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(complete, 0, 4));
        Assert.Equal(complete.Length - 8, BitConverter.ToInt32(complete, 4));
    }

    #endregion

    #region ArchiveTransformer.MakePiptVcolors

    [Theory]
    [InlineData(GameVersion.BFBB, (uint)PiptPreset.VertexColors)]
    [InlineData(GameVersion.Incredibles, 64u)]
    public void ArchiveTransformer_MakePiptVcolors_UpdatesEvilHopPipeInfoTableAndNotifies(
        GameVersion game,
        uint expectedFlags)
    {
        var archive = CreateArchive(game, Platform.GameCube);
        int modelLayer = archive.AddLayer(LayerType.Model);

        var model1 = new AssetMODL("vcolor_modl_1", []);
        var model2 = new AssetMODL("vcolor_modl_2", []);
        archive.AddNewAsset(model1, modelLayer);
        archive.AddNewAsset(model2, modelLayer);

        // Pre-create EvilHop PIPT with model1 already present so we verify no duplicate is added.
        AssetHost piptHost = archive.TableManager.GetPIPTHost(create: true);
        var evilPipt = Assert.IsType<PipeInfoTableAsset>(piptHost.EvilHopAsset);
        evilPipt.Entries.Add(new PipeInfoTableAsset.Entry
        {
            ModelId = new AssetId(model1.assetID),
            SubObjectBits = 0xFFFFFFFFu,
            Flags = new PipeInfoTableAsset.RenderBehavior((uint)PiptPreset.Default)
        });

        int notifications = 0;
        piptHost.AssetPropertyChanged += hard =>
        {
            Assert.False(hard);
            notifications++;
        };

        archive.Transformer.MakePiptVcolors([model1, model2]);

        Assert.Equal(1, notifications);
        Assert.Equal(2, evilPipt.Entries.Count);
        var added = evilPipt.Entries.Single(e => e.ModelId.Value == model2.assetID);
        Assert.Equal(0xFFFFFFFFu, added.SubObjectBits);
        Assert.Equal(PipeInfoTableAsset.LightingMode.PrelightOnly, added.Flags.LightingMode);
        Assert.Equal(expectedFlags, added.Flags.Value);
    }

    [Fact]
    public void ArchiveTransformer_MakePiptVcolors_PreservesLegacyAssetPiptFallbackAndNotifies()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        var legacyPipt = new AssetPIPT("legacy_pipt");
        archive.AddNewAssetHost(AssetHost.FromLegacy(legacyPipt, archive.Platform), layer);
        AssetHost piptHost = archive.GetHost(legacyPipt.assetID);

        int notifications = 0;
        piptHost.AssetPropertyChanged += hard =>
        {
            Assert.False(hard);
            notifications++;
        };

        var model = new AssetMODL("legacy_vcolor_modl", []);
        archive.Transformer.MakePiptVcolors([model]);

        Assert.Equal(1, notifications);
        Assert.Single(legacyPipt.Entries);
        Assert.Equal(model.assetID, (uint)legacyPipt.Entries[0].Model);
        Assert.Equal(LightingMode.Prelight, legacyPipt.Entries[0].LightingMode);
    }

    #endregion

    #region ModelTableControllers (EvilHop + Legacy)

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ModelTableControllers_CrudAndNotify_WorkOnEvilHopAndLegacyHosts(bool useEvilHop)
    {
        var archive = CreateArchive(GameVersion.Incredibles, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);
        const uint modelId = 0x12345678u;

        if (!useEvilHop)
        {
            var p = new AssetPIPT("legacy_pipt"); p.SetGame(GameVersion.Incredibles);
            var l = new AssetLODT("legacy_lodt"); l.SetGame(GameVersion.Incredibles);
            var c = new AssetCOLL("legacy_coll"); c.SetGame(GameVersion.Incredibles);
            var s = new AssetSHDW("legacy_shdw"); s.SetGame(GameVersion.Incredibles);
            archive.AddNewAssetHost(AssetHost.FromLegacy(p, archive.Platform), layer);
            archive.AddNewAssetHost(AssetHost.FromLegacy(l, archive.Platform), layer);
            archive.AddNewAssetHost(AssetHost.FromLegacy(c, archive.Platform), layer);
            archive.AddNewAssetHost(AssetHost.FromLegacy(s, archive.Platform), layer);
        }

        // PIPT
        var piptAccess = new TableManagerPiptAccess(() => archive.TableManager);
        var piptController = new ModelPiptTableController(piptAccess);
        var piptState = piptController.CreateEntry(modelId, GameVersion.Incredibles);
        Assert.Equal(1, piptState.TotalCount);
        AssetHost piptHost = archive.TableManager.GetPIPTHost(false);
        Assert.Equal(useEvilHop, piptHost.IsEvilHopBacked);

        int piptNotifications = 0;
        piptHost.AssetPropertyChanged += _ => piptNotifications++;

        piptState.CurrentEntry.LightingMode = LightingMode.Prelight;
        ((PipeInfoMovie)piptState.CurrentEntry).AlphaDiscard = 77;
        piptController.NotifyEntryModified(modelId);
        Assert.Equal(1, piptNotifications);

        var reloadedPipt = piptController.Select(modelId, 0);
        Assert.Equal(LightingMode.Prelight, reloadedPipt.CurrentEntry.LightingMode);
        Assert.Equal((byte)77, ((PipeInfoMovie)reloadedPipt.CurrentEntry).AlphaDiscard);

        Assert.True(piptController.TryDeleteCurrent(modelId, out var deletedPiptState));
        Assert.Equal(0, deletedPiptState.TotalCount);
        Assert.Equal(2, piptNotifications);

        // LODT
        var lodtAccess = new TableManagerLodtAccess(() => archive.TableManager);
        var lodtController = new SingleEntryTableController<EntryLODT>(lodtAccess);
        var lodtState = lodtController.ToggleCreateOrRemove(modelId, () => new EntryLODT(GameVersion.Incredibles)
        {
            BaseModel = modelId,
            MaxDistance = 250f,
            LOD1_Model = 0x1111u,
            LOD1_MinDistance = 50f
        });
        Assert.True(lodtState.HasEntry);
        Assert.Equal(250f, (float)lodtState.Entry.MaxDistance);
        AssetHost lodtHost = archive.TableManager.GetLODTHost(false);
        Assert.Equal(useEvilHop, lodtHost.IsEvilHopBacked);
        int lodtNotifications = 0;
        lodtHost.AssetPropertyChanged += _ => lodtNotifications++;
        lodtState.Entry.MaxDistance = 500f;
        Assert.True(lodtController.NotifyEntryModified());
        Assert.Equal(1, lodtNotifications);
        Assert.Equal(500f, (float)lodtController.Refresh(modelId).Entry.MaxDistance);
        Assert.False(lodtController.ToggleCreateOrRemove(modelId, () => new EntryLODT(GameVersion.Incredibles)).HasEntry);
        Assert.Equal(2, lodtNotifications);

        // COLL
        var collAccess = new TableManagerCollAccess(() => archive.TableManager);
        var collController = new ModelCollTableController(collAccess);
        var collState = collController.ToggleCreateOrRemove(modelId, () => new EntryCOLL { Model = modelId, CollisionModel = 0x2222u });
        Assert.True(collState.HasEntry);
        AssetHost collHost = archive.TableManager.GetCOLLHost(false);
        Assert.Equal(useEvilHop, collHost.IsEvilHopBacked);
        int collNotifications = 0;
        collHost.AssetPropertyChanged += _ => collNotifications++;
        var importResult = collController.ApplyImportedCollisionModel(modelId, 0x3333u);
        Assert.True(importResult.Updated);
        Assert.Equal(0x2222u, importResult.ReplacedCollisionModelId);
        Assert.Equal(0x3333u, (uint)collController.Refresh(modelId).Entry.CollisionModel);
        Assert.Equal(1, collNotifications);

        // SHDW (SimpleShadowTable is Typed in BFBB)
        var shdwArchive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int shdwLayer = shdwArchive.AddLayer(LayerType.Default);
        if (!useEvilHop)
        {
            var s = new AssetSHDW("legacy_shdw");
            s.SetGame(GameVersion.BFBB);
            shdwArchive.AddNewAssetHost(AssetHost.FromLegacy(s, shdwArchive.Platform), shdwLayer);
        }

        var shdwAccess = new TableManagerShdwAccess(() => shdwArchive.TableManager);
        var shdwController = new SingleEntryTableController<EntrySHDW>(shdwAccess);
        var shdwState = shdwController.ToggleCreateOrRemove(modelId, () => new EntrySHDW { Model = modelId, ShadowModel = 0x4444u, Unknown = 7 });
        Assert.True(shdwState.HasEntry);
        AssetHost shdwHost = shdwArchive.TableManager.GetSHDWHost(false);
        Assert.Equal(useEvilHop, shdwHost.IsEvilHopBacked);
        int shdwNotifications = 0;
        shdwHost.AssetPropertyChanged += _ => shdwNotifications++;
        shdwState.Entry.ShadowModel = 0x5555u;
        Assert.True(shdwController.NotifyEntryModified());
        Assert.Equal(1, shdwNotifications);
        Assert.Equal(0x5555u, (uint)shdwController.Refresh(modelId).Entry.ShadowModel);
        Assert.False(shdwController.ToggleCreateOrRemove(modelId, () => new EntrySHDW()).HasEntry);
        Assert.Equal(2, shdwNotifications);
    }

    #endregion

    #region SoundEditorCoordinator (EvilHop + Legacy)

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2)]
    [InlineData(GameVersion.BFBB, Platform.Xbox)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube)]
    public void SoundEditorCoordinator_BuildSnapshotAndApplyEdit_WorkOnEvilHopSoundInfoHost(
        GameVersion game,
        Platform platform)
    {
        byte[] rawSound = (game, platform) switch
        {
            (_, Platform.PlayStation2) => BuildSyntheticPs2Vag(sampleRate: 22050),
            (_, Platform.Xbox) => BuildSyntheticXboxWav(sampleRate: 22050),
            (GameVersion.Incredibles, Platform.GameCube) => BuildSyntheticGcnV2Fsb3(sampleRate: 32000),
            (_, Platform.GameCube) => BuildSyntheticDspSound(sampleRate: 32000),
            _ => throw new NotSupportedException()
        };

        var archive = CreateArchive(game, platform);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        var sound = new AssetSound("coord_test_snd", AssetType.Sound, game, platform, rawSound);
        archive.AddNewAsset(sound, sram);
        archive.SoundManager.AddToSoundInfo(sound);

        AssetHost sndiHost = archive.TableManager.GetSNDIHost(false);
        Assert.True(sndiHost.IsEvilHopBacked);

        var snapshot = SoundEditorCoordinator.BuildDisplaySnapshot(sndiHost, sound);
        Assert.NotNull(snapshot.SelectedObject);
        Assert.NotNull(snapshot.Duration);

        int notifications = 0;
        sndiHost.AssetPropertyChanged += hard =>
        {
            Assert.False(hard);
            notifications++;
        };

        switch (snapshot.SelectedObject)
        {
            case SoundInfoPs2Wrapper ps2:
                ps2.SampleRate = 44100;
                break;
            case SoundInfoXboxWrapper xbox:
                xbox.nSamplesPerSec = 44100;
                break;
            case SoundInfoGcn1Wrapper gcn1:
                gcn1.sample_rate = 44100;
                break;
            case FSB3_SampleHeader gcn2:
                gcn2.Frequency = 44100;
                break;
            default:
                Assert.Fail($"Unexpected selected object type: {snapshot.SelectedObject.GetType().Name}");
                break;
        }

        SoundEditorCoordinator.ApplySoundInfoEdit(sndiHost, sound, snapshot.SelectedObject);
        Assert.Equal(1, notifications);

        var updated = SoundEditorCoordinator.BuildDisplaySnapshot(sndiHost, sound);
        uint updatedRate = updated.SelectedObject switch
        {
            SoundInfoPs2Wrapper ps2 => ps2.SampleRate,
            SoundInfoXboxWrapper xbox => (uint)xbox.nSamplesPerSec,
            SoundInfoGcn1Wrapper gcn1 => gcn1.sample_rate,
            FSB3_SampleHeader gcn2 => (uint)gcn2.Frequency,
            _ => 0u
        };
        Assert.Equal(44100u, updatedRate);
    }

    #endregion

    #region Round-Trip & Byte Parity for All Six Opted-In Table Types

    [Theory]
    [InlineData(AssetType.PipeInfoTable, GameVersion.BFBB, Platform.GameCube)]
    [InlineData(AssetType.CollisionTable, GameVersion.BFBB, Platform.GameCube)]
    [InlineData(AssetType.LODTable, GameVersion.BFBB, Platform.GameCube)]
    [InlineData(AssetType.SimpleShadowTable, GameVersion.BFBB, Platform.GameCube)]
    [InlineData(AssetType.JawDataTable, GameVersion.BFBB, Platform.GameCube)]
    [InlineData(AssetType.SoundInfo, GameVersion.BFBB, Platform.GameCube)]
    [InlineData(AssetType.SoundInfo, GameVersion.BFBB, Platform.PlayStation2)]
    [InlineData(AssetType.SoundInfo, GameVersion.BFBB, Platform.Xbox)]
    [InlineData(AssetType.SoundInfo, GameVersion.Incredibles, Platform.GameCube)]
    public void OptedInTableTypes_ArchiveSaveAndReload_StayEvilHopBackedWithIdenticalBytes(
        AssetType assetType,
        GameVersion game,
        Platform platform)
    {
        Assert.True(EvilHopStoragePolicy.IsOptInAssetType(assetType));

        var fixture = EvilHopCodecParityFixtures.CreateAsset(assetType, game, platform);
        var host = AssetHost.FromEvilHop(fixture, game, platform);
        byte[] expectedBytes = host.ToAssetRecord(game, platform).Data;

        var archive = CreateArchive(game, platform);
        int layer = archive.AddLayer(assetType == AssetType.SoundInfo ? LayerType.SoundTable : LayerType.Default);
        archive.AddNewAssetHost(host, layer);

        string hipPath = Path.Combine(tempRoot, $"roundtrip_{assetType}_{game}_{platform}.hip");
        archive.Save(hipPath);

        var openResult = Archive.Open(hipPath, new ArchiveOpenOptions
        {
            Subscriptions = false,
            Host = HeadlessArchiveHost.Instance,
            KnownGame = game,
            KnownPlatform = platform
        });

        Assert.Empty(openResult.Errors);
        AssetHost reloaded = openResult.Archive.TableManager.GetTableHost(assetType, create: false);
        Assert.NotNull(reloaded);
        Assert.True(reloaded.IsEvilHopBacked);
        Assert.Null(reloaded.LegacyAsset);
        Assert.Equal(expectedBytes, reloaded.ToAssetRecord(game, platform).Data);
    }

    #endregion

    #region SoundInfo Ordering & Copy-on-Merge

    private static SoundInfoAsset.VagHeader CreateSyntheticVagHeader(uint assetId, uint sampleRate = 22050) =>
        new()
        {
            Magic = 0x70474156u,
            Version = 3u,
            SoundAssetId = new AssetId(assetId),
            DataSize = 64u,
            SampleRate = sampleRate
        };

    private static SoundInfoAsset DeserializeSoundInfoFromContainer(ArchiveContainer container)
    {
        AssetRecord record = Assert.Single(container.Assets, a => a.AssetType == AssetType.SoundInfo);
        AssetHost decoded = AssetHost.FromRecord(record, preferEvilHop: true);
        return Assert.IsType<SoundInfoAsset>(decoded.EvilHopAsset);
    }

    private static ArchiveContainer BuildSoundInfoContainer(
        GameVersion game, Platform platform, AssetHost sndiHost, params uint[] layerSoundIds)
    {
        var session = new ArchiveSession(platform, game, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var layers = new LayerRepository(autoLayers: false);
        int sndiLayer = layers.GetOrCreateLayerOfType(LayerType.SoundTable);
        layers.AddAsset(sndiLayer, sndiHost.AssetID);
        int soundLayer = layers.GetOrCreateLayerOfType(LayerType.SRAM);
        foreach (uint id in layerSoundIds)
            layers.AddAsset(soundLayer, id);
        return ArchiveService.BuildContainer(session, [sndiHost], layers);
    }

    [Fact]
    public void SoundManager_Ps2_DescendingIds_SortsEffectsAndStreamsInMemoryAndSerializedContainer()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);

        var sfxHigh = new AssetSound("ps2_sfx_high", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "SFX_HI"))
        {
            assetID = 0x20000002u
        };
        var sfxLow = new AssetSound("ps2_sfx_low", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "SFX_LO"))
        {
            assetID = 0x10000001u
        };
        var streamHigh = new AssetSound("ps2_strm_high", AssetType.StreamingSound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "STRM_HI"))
        {
            assetID = 0x40000004u
        };
        var streamLow = new AssetSound("ps2_strm_low", AssetType.StreamingSound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "STRM_LO"))
        {
            assetID = 0x30000003u
        };

        archive.AddNewAsset(sfxHigh, sram);
        archive.AddNewAsset(sfxLow, sram);
        archive.AddNewAsset(streamHigh, sram);
        archive.AddNewAsset(streamLow, sram);

        archive.SoundManager.AddToSoundInfo(sfxHigh);
        archive.SoundManager.AddToSoundInfo(sfxLow);
        archive.SoundManager.AddToSoundInfo(streamHigh);
        archive.SoundManager.AddToSoundInfo(streamLow);

        AssetHost sndiHost = archive.TableManager.GetSNDIHost(create: false);
        Assert.NotNull(sndiHost);
        var sndi = Assert.IsType<SoundInfoAsset>(sndiHost.EvilHopAsset);

        Assert.Equal([0x10000001u, 0x20000002u], sndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.Equal([0x30000003u, 0x40000004u], sndi.Streams.Select(e => e.SoundAssetId.Value).ToArray());

        ArchiveContainer container = BuildSoundInfoContainer(GameVersion.BFBB, Platform.PlayStation2, sndiHost);
        SoundInfoAsset serialized = DeserializeSoundInfoFromContainer(container);

        Assert.Equal([0x10000001u, 0x20000002u], serialized.Effects.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.Equal([0x30000003u, 0x40000004u], serialized.Streams.Select(e => e.SoundAssetId.Value).ToArray());
    }

    [Fact]
    public void ArchiveService_BuildContainer_OrdersPs2SoundInfoLikeTheLayer_WithoutSortingCutscenes()
    {
        var sndi = new SoundInfoAsset
        {
            Id = new AssetId(0x99990001u),
            Name = "sound_info"
        };
        sndi.Effects.Add(CreateSyntheticVagHeader(0x20000002u));
        sndi.Effects.Add(CreateSyntheticVagHeader(0x10000001u));
        sndi.Effects.Add(CreateSyntheticVagHeader(0x25000000u));
        sndi.Streams.Add(CreateSyntheticVagHeader(0x40000004u));
        sndi.Streams.Add(CreateSyntheticVagHeader(0x30000003u));
        sndi.Cutscenes.Add(CreateSyntheticVagHeader(0x60000006u));
        sndi.Cutscenes.Add(CreateSyntheticVagHeader(0x50000005u));

        var sndiHost = AssetHost.FromEvilHop(sndi, GameVersion.BFBB, Platform.PlayStation2);
        ArchiveContainer container = BuildSoundInfoContainer(
            GameVersion.BFBB, Platform.PlayStation2, sndiHost, 0x25000000u, 0x10000001u, 0x20000002u, 0x40000004u, 0x30000003u);

        Assert.Equal([0x60000006u, 0x50000005u], sndi.Cutscenes.Select(e => e.SoundAssetId.Value).ToArray());

        SoundInfoAsset serialized = DeserializeSoundInfoFromContainer(container);
        Assert.Equal([0x25000000u, 0x10000001u, 0x20000002u], serialized.Effects.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.Equal([0x40000004u, 0x30000003u], serialized.Streams.Select(e => e.SoundAssetId.Value).ToArray());
    }

    [Fact]
    public void ArchiveService_BuildContainer_NormalizesUnsortedGcnV2SoundInfo_PreservingBankAndSampleReferences()
    {
        var sndi = new SoundInfoAsset
        {
            Id = new AssetId(0x99990002u),
            Name = "sound_info"
        };

        using var ms0 = new MemoryStream(BuildSyntheticGcnV2Fsb3("SAMPLE_HIGH", 32000, 16000, [1, 2, 3, 4]), writable: false);
        var bank0 = SoundInfoAsset.SoundBank.Load(ms0);
        using var ms1 = new MemoryStream(BuildSyntheticGcnV2Fsb3("SAMPLE_MID", 22050, 11025, [5, 6, 7, 8]), writable: false);
        bank0.Samples.Add(SoundInfoAsset.SoundBank.Load(ms1).Samples[0]);

        using var ms2 = new MemoryStream(BuildSyntheticGcnV2Fsb3("SAMPLE_LOW", 44100, 22050, [9, 10, 11, 12]), writable: false);
        var bank1 = SoundInfoAsset.SoundBank.Load(ms2);

        sndi.SoundBanks.Add(bank0);
        sndi.SoundBanks.Add(bank1);

        // Intentionally populate in descending SoundAssetId order.
        sndi.Sounds.Add(new SoundInfoAsset.Sound
        {
            SoundAssetId = new AssetId(0x30000003u),
            Flags = SoundInfoAsset.Sound.Identity.None,
            SoundBankIndex = 0,
            SampleIndex = 0,
            SoundInfoIndex = 0
        });
        sndi.Sounds.Add(new SoundInfoAsset.Sound
        {
            SoundAssetId = new AssetId(0x20000002u),
            Flags = SoundInfoAsset.Sound.Identity.None,
            SoundBankIndex = 0,
            SampleIndex = 1,
            SoundInfoIndex = 0
        });
        sndi.Sounds.Add(new SoundInfoAsset.Sound
        {
            SoundAssetId = new AssetId(0x10000001u),
            Flags = SoundInfoAsset.Sound.Identity.Streaming,
            SoundBankIndex = 1,
            SampleIndex = 0,
            SoundInfoIndex = 0
        });

        var sndiHost = AssetHost.FromEvilHop(sndi, GameVersion.Incredibles, Platform.GameCube);
        ArchiveContainer container = BuildSoundInfoContainer(GameVersion.Incredibles, Platform.GameCube, sndiHost);
        SoundInfoAsset serialized = DeserializeSoundInfoFromContainer(container);

        Assert.Equal([0x10000001u, 0x20000002u, 0x30000003u], serialized.Sounds.Select(s => s.SoundAssetId.Value).ToArray());
        Assert.Equal("SAMPLE_LOW", serialized.SoundBanks[serialized.Sounds[0].SoundBankIndex].Samples[serialized.Sounds[0].SampleIndex].Name);
        Assert.Equal("SAMPLE_MID", serialized.SoundBanks[serialized.Sounds[1].SoundBankIndex].Samples[serialized.Sounds[1].SampleIndex].Name);
        Assert.Equal("SAMPLE_HIGH", serialized.SoundBanks[serialized.Sounds[2].SoundBankIndex].Samples[serialized.Sounds[2].SampleIndex].Name);
    }

    [Fact]
    public void TableAssetManager_TryMergeHost_Ps2SoundInfo_SortsTargetEffectsAndStreams()
    {
        var targetArchive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        int targetSram = targetArchive.GetOrCreateLayerOfType(LayerType.SRAM);
        var targetSfx = new AssetSound("target_sfx", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "TGT_SFX"))
        {
            assetID = 0x20000002u
        };
        var targetStream = new AssetSound("target_strm", AssetType.StreamingSound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "TGT_STRM"))
        {
            assetID = 0x40000004u
        };
        targetArchive.AddNewAsset(targetSfx, targetSram);
        targetArchive.AddNewAsset(targetStream, targetSram);
        targetArchive.SoundManager.AddToSoundInfo(targetSfx);
        targetArchive.SoundManager.AddToSoundInfo(targetStream);

        var sourceArchive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        int sourceSram = sourceArchive.GetOrCreateLayerOfType(LayerType.SRAM);
        var sourceSfx = new AssetSound("source_sfx", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "SRC_SFX"))
        {
            assetID = 0x10000001u
        };
        var sourceStream = new AssetSound("source_strm", AssetType.StreamingSound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "SRC_STRM"))
        {
            assetID = 0x30000003u
        };
        sourceArchive.AddNewAsset(sourceSfx, sourceSram);
        sourceArchive.AddNewAsset(sourceStream, sourceSram);
        sourceArchive.SoundManager.AddToSoundInfo(sourceSfx);
        sourceArchive.SoundManager.AddToSoundInfo(sourceStream);

        AssetHost sourceSndiHost = sourceArchive.TableManager.GetSNDIHost(create: false);
        Assert.NotNull(sourceSndiHost);
        Assert.True(targetArchive.TableManager.TryMergeHost(sourceSndiHost));

        var targetSndi = Assert.IsType<SoundInfoAsset>(targetArchive.TableManager.GetSNDIHost(create: false).EvilHopAsset);
        Assert.Equal([0x10000001u, 0x20000002u], targetSndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.Equal([0x30000003u, 0x40000004u], targetSndi.Streams.Select(e => e.SoundAssetId.Value).ToArray());
    }

    [Fact]
    public void TableAssetManager_TryMergeHost_GcnV2SoundInfo_SortsTargetAndPreservesIncomingSoundBankIndices()
    {
        var targetArchive = CreateArchive(GameVersion.Incredibles, Platform.GameCube);
        int targetSram = targetArchive.GetOrCreateLayerOfType(LayerType.SRAM);
        var targetSfx = new AssetSound("tgt_sfx", AssetType.Sound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("TGT_SFX", 32000, 16000, [1, 2, 3, 4]))
        {
            assetID = 0x40000004u
        };
        var targetStream = new AssetSound("tgt_strm", AssetType.StreamingSound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("TGT_STRM", 22050, 11025, [5, 6, 7, 8]))
        {
            assetID = 0x30000003u
        };
        targetArchive.AddNewAsset(targetSfx, targetSram);
        targetArchive.AddNewAsset(targetStream, targetSram);
        targetArchive.SoundManager.AddToSoundInfo(targetSfx);
        targetArchive.SoundManager.AddToSoundInfo(targetStream);

        var sourceArchive = CreateArchive(GameVersion.Incredibles, Platform.GameCube);
        int sourceSram = sourceArchive.GetOrCreateLayerOfType(LayerType.SRAM);
        var sourceSfx = new AssetSound("src_sfx", AssetType.Sound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("SRC_SFX", 44100, 22050, [9, 10, 11, 12]))
        {
            assetID = 0x20000002u
        };
        var sourceStream = new AssetSound("src_strm", AssetType.StreamingSound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("SRC_STRM", 16000, 8000, [13, 14, 15, 16]))
        {
            assetID = 0x10000001u
        };
        sourceArchive.AddNewAsset(sourceSfx, sourceSram);
        sourceArchive.AddNewAsset(sourceStream, sourceSram);
        sourceArchive.SoundManager.AddToSoundInfo(sourceSfx);
        sourceArchive.SoundManager.AddToSoundInfo(sourceStream);

        AssetHost sourceSndiHost = sourceArchive.TableManager.GetSNDIHost(create: false);
        var sourceSndi = Assert.IsType<SoundInfoAsset>(sourceSndiHost.EvilHopAsset);
        var originalIncomingIndices = sourceSndi.Sounds
            .Select(s => (Id: s.SoundAssetId.Value, s.SoundBankIndex, s.SampleIndex))
            .ToList();
        var originalIncomingRefs = sourceSndi.Sounds.ToList();

        Assert.True(targetArchive.TableManager.TryMergeHost(sourceSndiHost));

        var targetSndi = Assert.IsType<SoundInfoAsset>(targetArchive.TableManager.GetSNDIHost(create: false).EvilHopAsset);
        Assert.Equal([0x10000001u, 0x20000002u, 0x30000003u, 0x40000004u], targetSndi.Sounds.Select(s => s.SoundAssetId.Value).ToArray());

        // Verify every merged sound resolves to its original sample in target.
        Assert.Equal("SRC_STRM", targetSndi.SoundBanks[targetSndi.Sounds[0].SoundBankIndex].Samples[targetSndi.Sounds[0].SampleIndex].Name);
        Assert.Equal("SRC_SFX", targetSndi.SoundBanks[targetSndi.Sounds[1].SoundBankIndex].Samples[targetSndi.Sounds[1].SampleIndex].Name);
        Assert.Equal("TGT_STRM", targetSndi.SoundBanks[targetSndi.Sounds[2].SoundBankIndex].Samples[targetSndi.Sounds[2].SampleIndex].Name);
        Assert.Equal("TGT_SFX", targetSndi.SoundBanks[targetSndi.Sounds[3].SoundBankIndex].Samples[targetSndi.Sounds[3].SampleIndex].Name);

        // Verify incoming.Sounds in the open source archive was never mutated in place.
        Assert.Equal(
            originalIncomingIndices,
            sourceSndi.Sounds.Select(s => (Id: s.SoundAssetId.Value, s.SoundBankIndex, s.SampleIndex)).ToList());
        foreach (var incomingSound in originalIncomingRefs)
            Assert.DoesNotContain(targetSndi.Sounds, s => ReferenceEquals(s, incomingSound));
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.Xbox)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    public void SoundManager_And_BuildContainer_XboxAndGcnV1_PreserveInsertionOrder(
        GameVersion game,
        Platform platform)
    {
        byte[] MakeRawSound() => platform == Platform.Xbox
            ? BuildSyntheticXboxWav()
            : BuildSyntheticDspSound();

        var archive = CreateArchive(game, platform);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);

        var sfxHigh = new AssetSound("sfx_high", AssetType.Sound, game, platform, MakeRawSound()) { assetID = 0x20000002u };
        var sfxLow = new AssetSound("sfx_low", AssetType.Sound, game, platform, MakeRawSound()) { assetID = 0x10000001u };
        var streamHigh = new AssetSound("strm_high", AssetType.StreamingSound, game, platform, MakeRawSound()) { assetID = 0x40000004u };
        var streamLow = new AssetSound("strm_low", AssetType.StreamingSound, game, platform, MakeRawSound()) { assetID = 0x30000003u };

        archive.AddNewAsset(sfxHigh, sram);
        archive.AddNewAsset(sfxLow, sram);
        archive.AddNewAsset(streamHigh, sram);
        archive.AddNewAsset(streamLow, sram);

        archive.SoundManager.AddToSoundInfo(sfxHigh);
        archive.SoundManager.AddToSoundInfo(sfxLow);
        archive.SoundManager.AddToSoundInfo(streamHigh);
        archive.SoundManager.AddToSoundInfo(streamLow);

        AssetHost sndiHost = archive.TableManager.GetSNDIHost(create: false);
        var sndi = Assert.IsType<SoundInfoAsset>(sndiHost.EvilHopAsset);

        Assert.Equal([0x20000002u, 0x10000001u], sndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.Equal([0x40000004u, 0x30000003u], sndi.Streams.Select(e => e.SoundAssetId.Value).ToArray());

        ArchiveContainer container = BuildSoundInfoContainer(game, platform, sndiHost);
        SoundInfoAsset serialized = DeserializeSoundInfoFromContainer(container);

        Assert.Equal([0x20000002u, 0x10000001u], serialized.Effects.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.Equal([0x40000004u, 0x30000003u], serialized.Streams.Select(e => e.SoundAssetId.Value).ToArray());
    }

    #endregion

    #region Sound Import Batching & Single-Copy Slicing Regressions

    private sealed class RecordingPromptService : IArchivePromptService
    {
        public List<string> Messages { get; } = [];

        public void ShowMessage(string message, string? title = null, ArchivePromptIcon icon = ArchivePromptIcon.None) =>
            Messages.Add(message);

        public bool Confirm(string message, string? title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question) => true;

        public ArchiveHeaderEditResult? PromptEditArchiveHeader(
            Platform currentPlatform,
            GameVersion currentGame,
            int currentCreatedDate,
            string currentCreatedDateString) => null;

        public byte[] PromptChangeRenderWareVersion(
            string assetName,
            byte[] data,
            ref RenderWareFile.RWVersion? targetVersion,
            ref bool rememberForAll) => data;
    }

    private static byte[] BuildRawPs2VagWithExactPayload(byte[] rawPayload, uint sampleRate = 22050, string trackName = "PS2_EDGE")
    {
        byte[] header = new byte[0x30];
        header[0] = (byte)'V';
        header[1] = (byte)'A';
        header[2] = (byte)'G';
        header[3] = (byte)'p';
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), 3u);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(12, 4), (uint)rawPayload.Length);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16, 4), sampleRate);
        byte[] nameBytes = Encoding.ASCII.GetBytes(trackName.PadRight(16, '\0'));
        Buffer.BlockCopy(nameBytes, 0, header, 32, 16);

        byte[] result = new byte[0x30 + rawPayload.Length];
        Buffer.BlockCopy(header, 0, result, 0, 0x30);
        Buffer.BlockCopy(rawPayload, 0, result, 0x30, rawPayload.Length);
        return result;
    }

    [Theory]
    [InlineData(AssetType.Sound, false, 48)]       // non-zero prefix, aligned -> prepends 16 zero bytes
    [InlineData(AssetType.Sound, true, 48)]        // existing 16-byte null prefix -> no prepend
    [InlineData(AssetType.Sound, false, 37)]       // non-zero prefix, unaligned -> truncates to 32 then prepends 16
    [InlineData(AssetType.Sound, true, 37)]        // existing 16-byte null prefix, unaligned -> truncates to 32
    [InlineData(AssetType.Sound, false, 15)]       // < 16 bytes -> alignedLen == 0 -> empty, no prepend
    [InlineData(AssetType.Sound, false, 0)]        // empty payload -> alignedLen == 0 -> empty, no prepend
    [InlineData(AssetType.StreamingSound, false, 48)] // streaming clears looping flags on all blocks
    [InlineData(AssetType.StreamingSound, true, 53)]  // streaming + existing null prefix + unaligned
    public void EvilHopSoundInfoAdapter_Ps2EdgeCases_MatchLegacyAssetSndiPs2ByteForByte(
        AssetType soundType,
        bool withLeadingNullBlock,
        int rawPayloadLength)
    {
        byte[] body = new byte[rawPayloadLength];
        for (int i = 0; i < rawPayloadLength; i++)
            body[i] = (byte)((i % 251) + 1);

        if (withLeadingNullBlock && rawPayloadLength >= 16)
            Array.Clear(body, 0, 16);

        // Set non-zero loop flag bytes (block * 16 + 1) to verify ClearLoopingFlags on StreamingSound.
        for (int block = (withLeadingNullBlock ? 1 : 0); (block * 16) + 1 < rawPayloadLength; block++)
            body[(block * 16) + 1] = 0x06;

        byte[] rawVag = BuildRawPs2VagWithExactPayload(body, 22050, "EDGE_VAG");

        var evilArchive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        int evilSram = evilArchive.GetOrCreateLayerOfType(LayerType.SRAM);
        var evilSound = new AssetSound("edge_ps2", soundType, GameVersion.BFBB, Platform.PlayStation2, (byte[])rawVag.Clone());
        evilArchive.AddNewAsset(evilSound, evilSram);
        evilArchive.SoundManager.AddToSoundInfo(evilSound);

        var legacyArchive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        int legacySram = legacyArchive.GetOrCreateLayerOfType(LayerType.SRAM);
        int legacySndiLayer = legacyArchive.GetOrCreateLayerOfType(LayerType.SoundTable);
        var legacySndi = new AssetSNDI_PS2("sound_info");
        legacySndi.SetGame(GameVersion.BFBB);
        legacyArchive.AddNewAsset(legacySndi, legacySndiLayer);
        var legacySound = new AssetSound("edge_ps2", soundType, GameVersion.BFBB, Platform.PlayStation2, (byte[])rawVag.Clone());
        legacyArchive.AddNewAsset(legacySound, legacySram);
        legacyArchive.SoundManager.AddToSoundInfo(legacySound);

        Assert.Equal(legacySound.Data, evilSound.Data);
        Assert.Equal(
            legacyArchive.SoundManager.GetHeaderFromSoundInfo(legacySound.assetID, soundType),
            evilArchive.SoundManager.GetHeaderFromSoundInfo(evilSound.assetID, soundType));
        Assert.Equal(
            legacyArchive.SoundManager.GetCompleteSoundData(legacySound.assetID, soundType, legacySound.Data),
            evilArchive.SoundManager.GetCompleteSoundData(evilSound.assetID, soundType, evilSound.Data));
    }

    [Fact]
    public void EvilHopSoundInfoAdapter_GcnV1MinimalPayloadAndXboxAdpcm_MatchLegacyByteForByte()
    {
        // GCN V1 with minimal 4-byte payload (EntrySoundInfo_GCN_V1(reader) reads 0x60 header + 4-byte Sound field)
        byte[] gcnMinimal = BuildSyntheticDspSound(payload: [0xDE, 0xAD, 0xBE, 0xEF]);
        Assert.Equal(0x64, gcnMinimal.Length);

        var evilGcnArchive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        var evilGcnSound = new AssetSound("gcn_min", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, (byte[])gcnMinimal.Clone());
        evilGcnArchive.ImportSoundHosts([evilGcnSound], forceOverwrite: true);
        Assert.Equal([0xDE, 0xAD, 0xBE, 0xEF], evilGcnSound.Data);

        var legacyGcnArchive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        var legacyGcnSndi = new AssetSNDI_GCN_V1("sound_info");
        legacyGcnSndi.SetGame(GameVersion.BFBB);
        legacyGcnArchive.AddNewAsset(legacyGcnSndi, legacyGcnArchive.GetOrCreateLayerOfType(LayerType.SoundTable));
        var legacyGcnSound = new AssetSound("gcn_min", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, (byte[])gcnMinimal.Clone());
        legacyGcnArchive.ImportSoundHosts([legacyGcnSound], forceOverwrite: true);

        Assert.Equal(legacyGcnSound.Data, evilGcnSound.Data);
        Assert.Equal(
            legacyGcnArchive.SoundManager.GetHeaderFromSoundInfo(legacyGcnSound.assetID, AssetType.Sound),
            evilGcnArchive.SoundManager.GetHeaderFromSoundInfo(evilGcnSound.assetID, AssetType.Sound));

        // Xbox ADPCM (fmtLength == 0x14)
        byte[] xboxAdpcm = BuildSyntheticXboxWav(formatTag: (short)XboxFormat.XboxADPCM, sampleRate: 22050, payload: [0x10, 0x20, 0x30, 0x40, 0x50, 0x60]);

        var evilXboxArchive = CreateArchive(GameVersion.BFBB, Platform.Xbox);
        var evilXboxSound = new AssetSound("xbox_adpcm", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, (byte[])xboxAdpcm.Clone());
        evilXboxArchive.ImportSoundHosts([evilXboxSound], forceOverwrite: true);

        var legacyXboxArchive = CreateArchive(GameVersion.BFBB, Platform.Xbox);
        var legacyXboxSndi = new AssetSNDI_XBOX("sound_info");
        legacyXboxSndi.SetGame(GameVersion.BFBB);
        legacyXboxArchive.AddNewAsset(legacyXboxSndi, legacyXboxArchive.GetOrCreateLayerOfType(LayerType.SoundTable));
        var legacyXboxSound = new AssetSound("xbox_adpcm", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, (byte[])xboxAdpcm.Clone());
        legacyXboxArchive.ImportSoundHosts([legacyXboxSound], forceOverwrite: true);

        Assert.Equal(legacyXboxSound.Data, evilXboxSound.Data);
        Assert.Equal(
            legacyXboxArchive.SoundManager.GetHeaderFromSoundInfo(legacyXboxSound.assetID, AssetType.Sound),
            evilXboxArchive.SoundManager.GetHeaderFromSoundInfo(evilXboxSound.assetID, AssetType.Sound));
    }

    [Fact]
    public void BulkImportSoundHosts_Ps2SortsEffectsAndStreams_WithoutTouchingCutscenes_AndSingleAddMaintainsOrder()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        AssetHost sndiHost = archive.TableManager.GetSNDIHost(create: true);
        var sndi = Assert.IsType<SoundInfoAsset>(sndiHost.EvilHopAsset);

        // Seed Cutscenes in descending order to verify they remain untouched.
        sndi.Cutscenes.Add(CreateSyntheticVagHeader(0x90000002u));
        sndi.Cutscenes.Add(CreateSyntheticVagHeader(0x90000001u));

        var bulkSounds = new List<AssetSound>
        {
            new("sfx_3", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "SFX3")) { assetID = 0x30000003u },
            new("sfx_1", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "SFX1")) { assetID = 0x10000001u },
            new("strm_3", AssetType.StreamingSound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "STRM3")) { assetID = 0x70000003u },
            new("strm_1", AssetType.StreamingSound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "STRM1")) { assetID = 0x50000001u }
        };

        archive.ImportSoundHosts(bulkSounds, forceOverwrite: true);

        Assert.Equal([0x10000001u, 0x30000003u], sndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.Equal([0x50000001u, 0x70000003u], sndi.Streams.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.Equal([0x90000002u, 0x90000001u], sndi.Cutscenes.Select(e => e.SoundAssetId.Value).ToArray());

        // Single AddToSoundInfo calls should insert via binary search in sorted position.
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        var sfxMid = new AssetSound("sfx_2", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "SFX2")) { assetID = 0x20000002u };
        var strmMid = new AssetSound("strm_2", AssetType.StreamingSound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "STRM2")) { assetID = 0x60000002u };
        archive.AddNewAsset(sfxMid, sram);
        archive.AddNewAsset(strmMid, sram);
        archive.SoundManager.AddToSoundInfo(sfxMid);
        archive.SoundManager.AddToSoundInfo(strmMid);

        Assert.Equal([0x10000001u, 0x20000002u, 0x30000003u], sndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.Equal([0x50000001u, 0x60000002u, 0x70000003u], sndi.Streams.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.Equal([0x90000002u, 0x90000001u], sndi.Cutscenes.Select(e => e.SoundAssetId.Value).ToArray());
    }

    [Fact]
    public void BulkImportSoundHosts_GcnV2SortsSoundsAndPreservesBankAndSampleIndices_AndSingleAddMaintainsOrder()
    {
        var archive = CreateArchive(GameVersion.Incredibles, Platform.GameCube);

        var bulkSounds = new List<AssetSound>
        {
            new("g2_4", AssetType.Sound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("S4", 32000, 16000, [4, 4, 4, 4])) { assetID = 0x40000004u },
            new("g2_3", AssetType.StreamingSound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("S3", 22050, 11025, [3, 3, 3, 3])) { assetID = 0x30000003u },
            new("g2_1", AssetType.Sound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("S1", 44100, 22050, [1, 1, 1, 1])) { assetID = 0x10000001u }
        };

        archive.ImportSoundHosts(bulkSounds, forceOverwrite: true);

        var sndi = Assert.IsType<SoundInfoAsset>(archive.TableManager.GetSNDIHost(create: false).EvilHopAsset);
        Assert.Equal([0x10000001u, 0x30000003u, 0x40000004u], sndi.Sounds.Select(s => s.SoundAssetId.Value).ToArray());
        Assert.Equal("S1", sndi.SoundBanks[sndi.Sounds[0].SoundBankIndex].Samples[sndi.Sounds[0].SampleIndex].Name);
        Assert.Equal("S3", sndi.SoundBanks[sndi.Sounds[1].SoundBankIndex].Samples[sndi.Sounds[1].SampleIndex].Name);
        Assert.Equal("S4", sndi.SoundBanks[sndi.Sounds[2].SoundBankIndex].Samples[sndi.Sounds[2].SampleIndex].Name);

        // Single AddToSoundInfo should insert into sorted position while keeping bank/sample indices valid.
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        var mid = new AssetSound("g2_2", AssetType.StreamingSound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("S2", 16000, 8000, [2, 2, 2, 2])) { assetID = 0x20000002u };
        archive.AddNewAsset(mid, sram);
        archive.SoundManager.AddToSoundInfo(mid);

        Assert.Equal([0x10000001u, 0x20000002u, 0x30000003u, 0x40000004u], sndi.Sounds.Select(s => s.SoundAssetId.Value).ToArray());
        Assert.Equal("S1", sndi.SoundBanks[sndi.Sounds[0].SoundBankIndex].Samples[sndi.Sounds[0].SampleIndex].Name);
        Assert.Equal("S2", sndi.SoundBanks[sndi.Sounds[1].SoundBankIndex].Samples[sndi.Sounds[1].SampleIndex].Name);
        Assert.Equal("S3", sndi.SoundBanks[sndi.Sounds[2].SoundBankIndex].Samples[sndi.Sounds[2].SampleIndex].Name);
        Assert.Equal("S4", sndi.SoundBanks[sndi.Sounds[3].SoundBankIndex].Samples[sndi.Sounds[3].SampleIndex].Name);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.Xbox)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    public void BulkImportSoundHosts_XboxAndGcnV1_PreserveInsertionOrder(GameVersion game, Platform platform)
    {
        byte[] MakeRaw() => platform == Platform.Xbox ? BuildSyntheticXboxWav() : BuildSyntheticDspSound();

        var archive = CreateArchive(game, platform);
        var sounds = new List<AssetSound>
        {
            new("sfx_high", AssetType.Sound, game, platform, MakeRaw()) { assetID = 0x30000003u },
            new("sfx_low", AssetType.Sound, game, platform, MakeRaw()) { assetID = 0x10000001u },
            new("sfx_mid", AssetType.Sound, game, platform, MakeRaw()) { assetID = 0x20000002u }
        };

        archive.ImportSoundHosts(sounds, forceOverwrite: true);

        var sndi = Assert.IsType<SoundInfoAsset>(archive.TableManager.GetSNDIHost(create: false).EvilHopAsset);
        Assert.Equal([0x30000003u, 0x10000001u, 0x20000002u], sndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());
    }

    [Fact]
    public void ImportSoundHosts_IsolatesTruncatedPs2VagError_AndStillNormalizesAndNotifiesValidSoundsOnce()
    {
        var prompts = new RecordingPromptService();
        var host = new HeadlessArchiveHost(prompts: prompts);
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: host);

        AssetHost sndiHost = archive.TableManager.GetSNDIHost(create: true);
        int notifications = 0;
        sndiHost.AssetPropertyChanged += hard =>
        {
            Assert.False(hard);
            notifications++;
        };

        var sounds = new List<AssetSound>
        {
            new("valid_high", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "HI")) { assetID = 0x30000003u },
            new("truncated_bad", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, [0x56, 0x41, 0x47, 0x70, 0x00, 0x00]) { assetID = 0x20000002u },
            new("valid_low", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "LO")) { assetID = 0x10000001u }
        };

        var imported = archive.ImportSoundHosts(sounds, forceOverwrite: true);

        Assert.Equal(2, imported.Count);
        Assert.Single(prompts.Messages);
        Assert.Equal(1, notifications);

        var sndi = Assert.IsType<SoundInfoAsset>(sndiHost.EvilHopAsset);
        Assert.Equal([0x10000001u, 0x30000003u], sndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    [InlineData(Platform.Xbox)]
    public void BulkImportSoundHosts_128KbPayloads_AllocatesBelow125PercentAndNotifiesOncePerBatch(Platform platform)
    {
        const int count = 32;
        const int payloadSize = 128 * 1024;

        byte[] BuildRawPayload()
        {
            byte[] body = new byte[payloadSize];
            body[0] = 0x55; // non-zero prefix to exercise PS2 16-byte prepend path
            return platform switch
            {
                Platform.PlayStation2 => BuildRawPs2VagWithExactPayload(body),
                Platform.GameCube => BuildSyntheticDspSound(payload: body),
                Platform.Xbox => BuildSyntheticXboxWav(payload: body),
                _ => throw new NotSupportedException()
            };
        }

        // Warm up JIT/types outside the measured batch.
        var warmupArchive = CreateArchive(GameVersion.BFBB, platform);
        warmupArchive.ImportSoundHosts(
            [new AssetSound("warmup", AssetType.Sound, GameVersion.BFBB, platform, BuildRawPayload()) { assetID = 0x01000001u }],
            forceOverwrite: true);

        var archive = CreateArchive(GameVersion.BFBB, platform);
        AssetHost sndiHost = archive.TableManager.GetSNDIHost(create: true);
        int notifications = 0;
        sndiHost.AssetPropertyChanged += hard =>
        {
            Assert.False(hard);
            notifications++;
        };

        var sounds = new List<AssetSound>(count);
        for (int i = 0; i < count; i++)
        {
            sounds.Add(new AssetSound($"bulk_{i}", AssetType.Sound, GameVersion.BFBB, platform, BuildRawPayload())
            {
                assetID = 0x80000000u - (uint)i
            });
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        var imported = archive.ImportSoundHosts(sounds, forceOverwrite: true);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(count, imported.Count);
        Assert.Equal(1, notifications);

        long rawPayloadBytes = (long)count * payloadSize;
        Assert.True(
            allocated < (long)(rawPayloadBytes * 1.25),
            $"Expected allocated bytes ({allocated:N0}) to be < 1.25x raw payload bytes ({rawPayloadBytes:N0}, limit {(long)(rawPayloadBytes * 1.25):N0}) for {platform}.");
    }

    [Fact]
    public void SoundManager_NestedBatchAndNonSoundImportAssetHosts_NotifyOnceAndAvoidSpuriousSndiCreation()
    {
        // 1. Nested batch scopes normalize and notify exactly once on outermost dispose.
        var archive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        AssetHost sndiHost = archive.TableManager.GetSNDIHost(create: true);
        int notifications = 0;
        sndiHost.AssetPropertyChanged += _ => notifications++;

        var s1 = new AssetSound("n1", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag()) { assetID = 0x20000002u };
        var s2 = new AssetSound("n2", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag()) { assetID = 0x10000001u };
        archive.AddNewAsset(s1, sram);
        archive.AddNewAsset(s2, sram);

        using (var outer = archive.SoundManager.BeginSoundInfoBatch())
        {
            archive.SoundManager.AddToSoundInfo(s1);
            using (var inner = archive.SoundManager.BeginSoundInfoBatch())
            {
                archive.SoundManager.AddToSoundInfo(s2);
                Assert.Equal(0, notifications);
            }
            Assert.Equal(0, notifications);
        }

        Assert.Equal(1, notifications);
        var sndi = Assert.IsType<SoundInfoAsset>(sndiHost.EvilHopAsset);
        Assert.Equal([0x10000001u, 0x20000002u], sndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());

        // 2. Non-sound ImportAssetHosts does not create an SNDI asset.
        var emptyArchive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        int defaultLayer = emptyArchive.AddLayer(LayerType.Default);
        emptyArchive.ImportAssetHosts([], defaultLayer, overwrite: true);
        Assert.Null(emptyArchive.TableManager.GetSNDIHost(create: false));
    }

    [Fact]
    public void ImportAssetHosts_OverwriteSameIdSndiMidBatch_WritesPostOverwriteSoundsToLiveSndiAndDeduplicatesHeaders()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        AssetHost initialSndiHost = archive.TableManager.GetSNDIHost(create: true);
        int oldNotifications = 0;
        initialSndiHost.AssetPropertyChanged += _ => oldNotifications++;

        // Build a replacement SNDI with the same AssetID that already contains a header for 0x15000001u.
        const uint duplicateSoundId = 0x15000001u;
        var seedArchive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        int seedSram = seedArchive.GetOrCreateLayerOfType(LayerType.SRAM);
        var seededDupSound = new AssetSound("dup_old", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(sampleRate: 16000, trackName: "OLD"))
        {
            assetID = duplicateSoundId
        };
        seedArchive.AddNewAsset(seededDupSound, seedSram);
        seedArchive.SoundManager.AddToSoundInfo(seededDupSound);
        AssetHost seedSndiHost = seedArchive.TableManager.GetSNDIHost(create: false)!;
        AssetRecord replacementSndiRecord = seedSndiHost.ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2) with
        {
            AssetID = initialSndiHost.AssetID,
            AssetName = initialSndiHost.AssetName
        };

        byte[] afterVag = BuildSyntheticPs2Vag(sampleRate: 22050, trackName: "AFTER");
        byte[] updatedDupVag = BuildSyntheticPs2Vag(sampleRate: 32000, trackName: "NEWDUP");

        var soundBefore = new AssetSound("before_sndi", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "BEFORE"))
        {
            assetID = 0x30000003u
        };
        var soundAfter = new AssetSound("after_sndi", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, (byte[])afterVag.Clone())
        {
            assetID = 0x20000002u
        };
        var soundDup = new AssetSound("dup_new", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, (byte[])updatedDupVag.Clone())
        {
            assetID = duplicateSoundId
        };

        var records = new[]
        {
            AssetHost.FromLegacy(soundBefore, Platform.PlayStation2).ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2),
            replacementSndiRecord,
            AssetHost.FromLegacy(soundAfter, Platform.PlayStation2).ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2),
            AssetHost.FromLegacy(soundDup, Platform.PlayStation2).ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2)
        };

        archive.ImportAssetHosts(records, sram, overwrite: true);

        Assert.Equal(0, oldNotifications);

        AssetHost? liveSndiHost = archive.TableManager.GetSNDIHost(create: false);
        Assert.NotNull(liveSndiHost);
        Assert.False(ReferenceEquals(initialSndiHost, liveSndiHost));
        Assert.Equal(initialSndiHost.AssetID, liveSndiHost.AssetID);

        var liveSndi = Assert.IsType<SoundInfoAsset>(liveSndiHost.EvilHopAsset);
        Assert.Equal([duplicateSoundId, 0x20000002u], liveSndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());

        var importedAfter = Assert.IsType<AssetSound>(archive.GetAsset(0x20000002u));
        var importedDup = Assert.IsType<AssetSound>(archive.GetAsset(duplicateSoundId));

        byte[] completeAfter = archive.SoundManager.GetCompleteSoundData(importedAfter.assetID, importedAfter.assetType, importedAfter.Data);
        byte[] completeDup = archive.SoundManager.GetCompleteSoundData(importedDup.assetID, importedDup.assetType, importedDup.Data);
        Assert.True(completeAfter.Length > importedAfter.Data.Length);
        Assert.True(completeDup.Length > importedDup.Data.Length);
        Assert.Equal(32000u, BinaryPrimitives.ReadUInt32LittleEndian(completeDup.AsSpan(16, 4)));
    }

    [Fact]
    public void AddMultipleAssetHosts_OverwriteSameIdSndiMidBatch_WritesPostOverwriteSoundsToLiveSndiAndNotifiesOnlyLiveHost()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        AssetHost initialSndiHost = archive.TableManager.GetSNDIHost(create: true);
        int oldNotifications = 0;
        initialSndiHost.AssetPropertyChanged += _ => oldNotifications++;

        var replacementSndi = new SoundInfoAsset
        {
            Id = new AssetId(initialSndiHost.AssetID),
            Name = initialSndiHost.AssetName
        };
        AssetHost replacementSndiHost = AssetHost.FromEvilHop(replacementSndi, GameVersion.BFBB, Platform.GameCube);
        int newNotifications = 0;
        replacementSndiHost.AssetPropertyChanged += hard =>
        {
            Assert.False(hard);
            newNotifications++;
        };

        byte[] beforeDsp = BuildSyntheticDspSound(sampleRate: 22050, payload: [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08]);
        byte[] afterDsp = BuildSyntheticDspSound(sampleRate: 32000, payload: [0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8]);

        var soundBefore = new AssetSound("gcn_before", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, (byte[])beforeDsp.Clone())
        {
            assetID = 0x20000002u
        };
        var soundAfter = new AssetSound("gcn_after", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, (byte[])afterDsp.Clone())
        {
            assetID = 0x10000001u
        };

        archive.AddMultipleAssetHosts(
            [
                AssetHost.FromLegacy(soundBefore, Platform.GameCube),
                replacementSndiHost,
                AssetHost.FromLegacy(soundAfter, Platform.GameCube)
            ],
            sram,
            overwrite: true);

        Assert.Equal(0, oldNotifications);
        Assert.Equal(1, newNotifications);

        AssetHost? liveSndiHost = archive.TableManager.GetSNDIHost(create: false);
        Assert.Same(replacementSndiHost, liveSndiHost);
        Assert.Equal([0x10000001u], replacementSndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());

        byte[] completeAfter = archive.SoundManager.GetCompleteSoundData(soundAfter.assetID, soundAfter.assetType, soundAfter.Data);
        Assert.Equal(afterDsp, completeAfter);
    }

    [Fact]
    public void BatchOverwriteSameIdSndiAfterLastSound_DoesNotNormalizeOrNotifyRemovedSndi()
    {
        // 1. ImportAssetHosts path
        var importArchive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        int importSram = importArchive.GetOrCreateLayerOfType(LayerType.SRAM);
        AssetHost initialImportSndiHost = importArchive.TableManager.GetSNDIHost(create: true);
        var initialImportSndi = Assert.IsType<SoundInfoAsset>(initialImportSndiHost.EvilHopAsset);
        int importOldNotifications = 0;
        initialImportSndiHost.AssetPropertyChanged += _ => importOldNotifications++;

        var replacementImportSndi = new SoundInfoAsset
        {
            Id = new AssetId(initialImportSndiHost.AssetID),
            Name = initialImportSndiHost.AssetName
        };
        AssetRecord replacementImportRecord = AssetHost
            .FromEvilHop(replacementImportSndi, GameVersion.BFBB, Platform.PlayStation2)
            .ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2);

        var sHigh = new AssetSound("high", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "HI")) { assetID = 0x30000003u };
        var sLow = new AssetSound("low", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "LO")) { assetID = 0x10000001u };

        importArchive.ImportAssetHosts(
            [
                AssetHost.FromLegacy(sHigh, Platform.PlayStation2).ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2),
                AssetHost.FromLegacy(sLow, Platform.PlayStation2).ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2),
                replacementImportRecord
            ],
            importSram,
            overwrite: true);

        Assert.Equal(0, importOldNotifications);
        // Removed SNDI must not have been normalized at EndSoundInfoBatch.
        Assert.Equal([0x30000003u, 0x10000001u], initialImportSndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.False(ReferenceEquals(initialImportSndiHost, importArchive.TableManager.GetSNDIHost(create: false)));

        // 2. AddMultipleAssetHosts path
        var addArchive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        int addSram = addArchive.GetOrCreateLayerOfType(LayerType.SRAM);
        AssetHost initialAddSndiHost = addArchive.TableManager.GetSNDIHost(create: true);
        var initialAddSndi = Assert.IsType<SoundInfoAsset>(initialAddSndiHost.EvilHopAsset);
        int addOldNotifications = 0;
        initialAddSndiHost.AssetPropertyChanged += _ => addOldNotifications++;

        var replacementAddSndi = new SoundInfoAsset
        {
            Id = new AssetId(initialAddSndiHost.AssetID),
            Name = initialAddSndiHost.AssetName
        };
        AssetHost replacementAddSndiHost = AssetHost.FromEvilHop(replacementAddSndi, GameVersion.BFBB, Platform.PlayStation2);
        int addNewNotifications = 0;
        replacementAddSndiHost.AssetPropertyChanged += _ => addNewNotifications++;

        var sHigh2 = new AssetSound("high2", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "HI2")) { assetID = 0x30000003u };
        var sLow2 = new AssetSound("low2", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "LO2")) { assetID = 0x10000001u };

        addArchive.AddMultipleAssetHosts(
            [
                AssetHost.FromLegacy(sHigh2, Platform.PlayStation2),
                AssetHost.FromLegacy(sLow2, Platform.PlayStation2),
                replacementAddSndiHost
            ],
            addSram,
            overwrite: true);

        Assert.Equal(0, addOldNotifications);
        Assert.Equal(0, addNewNotifications);
        Assert.Equal([0x30000003u, 0x10000001u], initialAddSndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());
        Assert.Same(replacementAddSndiHost, addArchive.TableManager.GetSNDIHost(create: false));
    }

    [Fact]
    public void AddMultipleAssetHosts_OverwriteSameIdSndiMidBatch_FailedPostOverwriteSound_DoesNotNotifyReplacementSndi()
    {
        var prompts = new RecordingPromptService();
        var host = new HeadlessArchiveHost(prompts: prompts);
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: host);

        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        AssetHost initialSndiHost = archive.TableManager.GetSNDIHost(create: true);
        int oldNotifications = 0;
        initialSndiHost.AssetPropertyChanged += _ => oldNotifications++;

        var replacementSndi = new SoundInfoAsset
        {
            Id = new AssetId(initialSndiHost.AssetID),
            Name = initialSndiHost.AssetName
        };
        AssetHost replacementSndiHost = AssetHost.FromEvilHop(replacementSndi, GameVersion.BFBB, Platform.PlayStation2);
        int newNotifications = 0;
        replacementSndiHost.AssetPropertyChanged += _ => newNotifications++;

        var validBefore = new AssetSound("valid_before", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, BuildSyntheticPs2Vag(trackName: "OK"))
        {
            assetID = 0x10000001u
        };
        var truncatedBadAfter = new AssetSound("truncated_after", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, [0x56, 0x41, 0x47, 0x70, 0x00, 0x00])
        {
            assetID = 0x20000002u
        };

        archive.AddMultipleAssetHosts(
            [
                AssetHost.FromLegacy(validBefore, Platform.PlayStation2),
                replacementSndiHost,
                AssetHost.FromLegacy(truncatedBadAfter, Platform.PlayStation2)
            ],
            sram,
            overwrite: true);

        Assert.Single(prompts.Messages);
        Assert.Equal(0, oldNotifications);
        Assert.Equal(0, newNotifications);
        Assert.Empty(replacementSndi.Effects);
    }

    [Fact]
    public void SoundManagerBatch_OverwriteSameIdLegacySndiMidBatchAndAfterLastSound_UsesLiveLegacyHostOnly()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int sndiLayer = archive.GetOrCreateLayerOfType(LayerType.SoundTable);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);

        var initialLegacySndi = new AssetSNDI_GCN_V1("sound_info");
        initialLegacySndi.SetGame(GameVersion.BFBB);
        AssetHost initialLegacyHost = AssetHost.FromLegacy(initialLegacySndi, Platform.GameCube);
        archive.AddNewAssetHost(initialLegacyHost, sndiLayer);
        int oldNotifications = 0;
        initialLegacyHost.AssetPropertyChanged += _ => oldNotifications++;

        var replacementLegacySndi = new AssetSNDI_GCN_V1("sound_info") { assetID = initialLegacySndi.assetID };
        replacementLegacySndi.SetGame(GameVersion.BFBB);
        AssetHost replacementLegacyHost = AssetHost.FromLegacy(replacementLegacySndi, Platform.GameCube);
        int replacementNotifications = 0;
        replacementLegacyHost.AssetPropertyChanged += hard =>
        {
            Assert.False(hard);
            replacementNotifications++;
        };

        byte[] beforeDsp = BuildSyntheticDspSound(sampleRate: 22050, payload: [0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80]);
        byte[] afterDsp = BuildSyntheticDspSound(sampleRate: 32000, payload: [0x91, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98]);

        var soundBefore = new AssetSound("leg_before", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, (byte[])beforeDsp.Clone()) { assetID = 0x10000001u };
        var soundAfter = new AssetSound("leg_after", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, (byte[])afterDsp.Clone()) { assetID = 0x20000002u };
        archive.AddNewAsset(soundBefore, sram);
        archive.AddNewAsset(soundAfter, sram);

        using (archive.SoundManager.BeginSoundInfoBatch())
        {
            archive.SoundManager.AddToSoundInfo(soundBefore);
            archive.RemoveAsset(initialLegacySndi.assetID);
            archive.AddNewAssetHost(replacementLegacyHost, sndiLayer);
            archive.SoundManager.AddToSoundInfo(soundAfter);
        }

        Assert.Equal(0, oldNotifications);
        Assert.Equal(1, replacementNotifications);
        Assert.False(replacementLegacyHost.IsEvilHopBacked);
        Assert.Same(replacementLegacyHost, archive.TableManager.GetSNDIHost(create: false));
        Assert.Equal(afterDsp, archive.SoundManager.GetCompleteSoundData(soundAfter.assetID, soundAfter.assetType, soundAfter.Data));

        // Now verify replacing a legacy SNDI after the last sound in a batch does not notify the removed host.
        var finalLegacySndi = new AssetSNDI_GCN_V1("sound_info") { assetID = initialLegacySndi.assetID };
        finalLegacySndi.SetGame(GameVersion.BFBB);
        AssetHost finalLegacyHost = AssetHost.FromLegacy(finalLegacySndi, Platform.GameCube);
        int finalNotifications = 0;
        finalLegacyHost.AssetPropertyChanged += _ => finalNotifications++;

        var soundThird = new AssetSound("leg_third", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, BuildSyntheticDspSound()) { assetID = 0x30000003u };
        archive.AddNewAsset(soundThird, sram);

        using (archive.SoundManager.BeginSoundInfoBatch())
        {
            archive.SoundManager.AddToSoundInfo(soundThird);
            archive.RemoveAsset(replacementLegacySndi.assetID);
            archive.AddNewAssetHost(finalLegacyHost, sndiLayer);
        }

        Assert.Equal(1, replacementNotifications);
        Assert.Equal(0, finalNotifications);
        Assert.Same(finalLegacyHost, archive.TableManager.GetSNDIHost(create: false));
    }

    #endregion

    #region SoundHeaderIndex Parity, Precedence & Allocation Invariants

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.Xbox, AssetType.Sound, true, (short)XboxFormat.PCM)]
    [InlineData(GameVersion.BFBB, Platform.Xbox, AssetType.StreamingSound, true, (short)XboxFormat.XboxADPCM)]
    [InlineData(GameVersion.BFBB, Platform.Xbox, AssetType.Sound, false, (short)XboxFormat.PCM)]
    [InlineData(GameVersion.BFBB, Platform.Xbox, AssetType.StreamingSound, false, (short)XboxFormat.XboxADPCM)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, AssetType.Sound, true, 0)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, AssetType.StreamingSound, true, 0)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, AssetType.Sound, false, 0)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, AssetType.StreamingSound, false, 0)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, AssetType.Sound, true, 0)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, AssetType.StreamingSound, true, 0)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, AssetType.Sound, false, 0)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, AssetType.StreamingSound, false, 0)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, AssetType.Sound, true, 0)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, AssetType.StreamingSound, true, 0)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, AssetType.Sound, false, 0)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, AssetType.StreamingSound, false, 0)]
    public void SoundHeaderIndex_MatchesSingleSoundCompleteData_AcrossAllPlatformsAndLegacySndi(
        GameVersion game,
        Platform platform,
        AssetType soundType,
        bool useEvilHop,
        short xboxFormatTag)
    {
        byte[] rawSound = (game, platform) switch
        {
            (_, Platform.PlayStation2) => BuildSyntheticPs2Vag(sampleRate: 22050, trackName: "IDX_VAG"),
            (_, Platform.Xbox) => BuildSyntheticXboxWav(formatTag: xboxFormatTag, sampleRate: 22050),
            (GameVersion.Incredibles, Platform.GameCube) => BuildSyntheticGcnV2Fsb3(sampleName: "IDX_FSB"),
            (_, Platform.GameCube) => BuildSyntheticDspSound(sampleRate: 32000),
            _ => throw new NotSupportedException()
        };

        var archive = CreateArchive(game, platform);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);

        if (!useEvilHop)
        {
            int sndiLayer = archive.GetOrCreateLayerOfType(LayerType.SoundTable);
            Asset legacySndi = (game, platform) switch
            {
                (_, Platform.PlayStation2) => new AssetSNDI_PS2("sound_info"),
                (_, Platform.Xbox) => new AssetSNDI_XBOX("sound_info"),
                (GameVersion.Incredibles, Platform.GameCube) => new AssetSNDI_GCN_V2("sound_info"),
                _ => new AssetSNDI_GCN_V1("sound_info")
            };
            legacySndi.SetGame(game);
            archive.AddNewAsset(legacySndi, sndiLayer);
        }

        var sound = new AssetSound("idx_parity_snd", soundType, game, platform, (byte[])rawSound.Clone());
        archive.AddNewAsset(sound, sram);
        archive.SoundManager.AddToSoundInfo(sound);

        SoundHeaderIndex index = archive.SoundManager.CreateHeaderIndex();

        byte[] expectedHeader = archive.SoundManager.GetHeaderFromSoundInfo(sound.assetID, soundType);
        byte[] expectedComplete = archive.SoundManager.GetCompleteSoundData(sound.assetID, soundType, sound.Data);

        Assert.Equal(expectedHeader, index.GetHeader(sound.assetID, soundType));
        Assert.Equal(expectedComplete, index.GetCompleteSoundData(sound.assetID, soundType, sound.Data));
        Assert.Throws<Exception>((Action)(() => index.GetCompleteSoundData(0xDEAD1234u, soundType, sound.Data)));
    }

    [Fact]
    public void SoundHeaderIndex_EvilHopNonGcnV2_PreservesDuplicatePrecedenceAndFirstHostWins()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.Xbox);
        int sndiLayer = archive.GetOrCreateLayerOfType(LayerType.SoundTable);

        const uint idPrimaryOverCutscene = 0x10000001u;
        const uint idCutsceneOnly = 0x10000002u;
        const uint idFirstHostCutsceneWins = 0x10000003u;
        const uint idFallthroughToSecondHost = 0x10000004u;

        static SoundInfoAsset.WaveHeader MakeWave(uint id, uint sampleRate) =>
            new()
            {
                SoundAssetId = new AssetId(id),
                Format = SoundInfoAsset.WaveHeader.WaveFormat.Pcm,
                ChannelCount = 1,
                SampleRate = sampleRate,
                AverageBytesPerSecond = sampleRate * 2,
                BlockAlign = 2,
                BitsPerSample = 16,
                DataSize = 16
            };

        var host1Sndi = new SoundInfoAsset { Id = new AssetId(0x90000001u), Name = "sndi_first" };
        // Primary overrides Cutscenes, and last match wins in Effects, Streams, and Cutscenes.
        host1Sndi.Cutscenes.Add(MakeWave(idPrimaryOverCutscene, 11025));
        host1Sndi.Effects.Add(MakeWave(idPrimaryOverCutscene, 22050));
        host1Sndi.Effects.Add(MakeWave(idPrimaryOverCutscene, 32000)); // winning effect
        host1Sndi.Streams.Add(MakeWave(idPrimaryOverCutscene, 16000));
        host1Sndi.Streams.Add(MakeWave(idPrimaryOverCutscene, 44100)); // winning stream

        host1Sndi.Cutscenes.Add(MakeWave(idCutsceneOnly, 12000));
        host1Sndi.Cutscenes.Add(MakeWave(idCutsceneOnly, 24000)); // winning cutscene (last match)

        host1Sndi.Cutscenes.Add(MakeWave(idFirstHostCutsceneWins, 28000)); // host1 cutscene beats host2 effect

        // Host 1 only has idFallthroughToSecondHost in Effects, not Streams.
        host1Sndi.Effects.Add(MakeWave(idFallthroughToSecondHost, 36000));

        var host2Sndi = new SoundInfoAsset { Id = new AssetId(0x90000002u), Name = "sndi_second" };
        host2Sndi.Effects.Add(MakeWave(idPrimaryOverCutscene, 48000)); // shadowed by host1
        host2Sndi.Effects.Add(MakeWave(idFirstHostCutsceneWins, 48000)); // shadowed by host1 cutscene
        host2Sndi.Streams.Add(MakeWave(idFallthroughToSecondHost, 48000)); // wins for StreamingSound

        archive.AddNewAssetHost(AssetHost.FromEvilHop(host1Sndi, GameVersion.BFBB, Platform.Xbox), sndiLayer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(host2Sndi, GameVersion.BFBB, Platform.Xbox), sndiLayer);

        byte[] payload = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        SoundHeaderIndex index = archive.SoundManager.CreateHeaderIndex();

        uint[] ids = [idPrimaryOverCutscene, idCutsceneOnly, idFirstHostCutsceneWins, idFallthroughToSecondHost];
        foreach (uint id in ids)
        {
            foreach (AssetType type in new[] { AssetType.Sound, AssetType.StreamingSound })
            {
                byte[] expected = archive.SoundManager.GetCompleteSoundData(id, type, payload);
                byte[] actual = index.GetCompleteSoundData(id, type, payload);
                Assert.Equal(expected, actual);
            }
        }

        // Verify expected winning sample rates explicitly (RIFF fmt sample rate at offset 24).
        Assert.Equal(32000, BinaryPrimitives.ReadInt32LittleEndian(index.GetCompleteSoundData(idPrimaryOverCutscene, AssetType.Sound, payload).AsSpan(24, 4)));
        Assert.Equal(44100, BinaryPrimitives.ReadInt32LittleEndian(index.GetCompleteSoundData(idPrimaryOverCutscene, AssetType.StreamingSound, payload).AsSpan(24, 4)));
        Assert.Equal(24000, BinaryPrimitives.ReadInt32LittleEndian(index.GetCompleteSoundData(idCutsceneOnly, AssetType.Sound, payload).AsSpan(24, 4)));
        Assert.Equal(28000, BinaryPrimitives.ReadInt32LittleEndian(index.GetCompleteSoundData(idFirstHostCutsceneWins, AssetType.Sound, payload).AsSpan(24, 4)));
        Assert.Equal(36000, BinaryPrimitives.ReadInt32LittleEndian(index.GetCompleteSoundData(idFallthroughToSecondHost, AssetType.Sound, payload).AsSpan(24, 4)));
        Assert.Equal(48000, BinaryPrimitives.ReadInt32LittleEndian(index.GetCompleteSoundData(idFallthroughToSecondHost, AssetType.StreamingSound, payload).AsSpan(24, 4)));
    }

    [Fact]
    public void SoundHeaderIndex_EvilHopGcnV2_PreservesFirstMatchAndInvalidFirstMatchFallthrough()
    {
        var archive = CreateArchive(GameVersion.Incredibles, Platform.GameCube);
        int sndiLayer = archive.GetOrCreateLayerOfType(LayerType.SoundTable);

        const uint idDuplicate = 0x20000001u;
        const uint idInvalidFirstInHost1 = 0x20000002u;

        static SoundInfoAsset.Sample MakeSample(string name, uint rate, byte[] data) =>
            new()
            {
                Name = name,
                SampleCount = 100,
                LoopStart = 0,
                LoopEnd = 99,
                Mode = SoundInfoAsset.SampleMode.LoopOff | SoundInfoAsset.SampleMode.Mono | SoundInfoAsset.SampleMode.GcAdpcm,
                SampleRate = rate,
                Volume = 255,
                Pan = 128,
                Priority = 255,
                ChannelCount = 1,
                MinDistance = 1f,
                MaxDistance = 1000000f,
                Data = ImmutableArray.Create(data)
            };

        var bank1 = new SoundInfoAsset.SoundBank { Version = 196609u, Mode = SoundInfoAsset.BankMode.None, Padding = ImmutableArray<byte>.Empty };
        bank1.Samples.Add(MakeSample("FIRST_WIN", 32000, [0x11, 0x22, 0x33, 0x44]));
        bank1.Samples.Add(MakeSample("SECOND_LOSE", 44100, [0x55, 0x66, 0x77, 0x88]));

        var host1Sndi = new SoundInfoAsset { Id = new AssetId(0x91000001u), Name = "gcn2_first" };
        host1Sndi.SoundBanks.Add(bank1);
        host1Sndi.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(idDuplicate), SoundBankIndex = 0, SampleIndex = 0 });
        host1Sndi.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(idDuplicate), SoundBankIndex = 0, SampleIndex = 1 });
        // First match in host1 has out-of-range bank index -> must not fall through to second match in host1, must fall through to host2.
        host1Sndi.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(idInvalidFirstInHost1), SoundBankIndex = 99, SampleIndex = 0 });
        host1Sndi.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(idInvalidFirstInHost1), SoundBankIndex = 0, SampleIndex = 1 });

        var bank2 = new SoundInfoAsset.SoundBank { Version = 196609u, Mode = SoundInfoAsset.BankMode.None, Padding = ImmutableArray<byte>.Empty };
        bank2.Samples.Add(MakeSample("HOST2_FALLBACK", 22050, [0xAA, 0xBB, 0xCC, 0xDD]));

        var host2Sndi = new SoundInfoAsset { Id = new AssetId(0x91000002u), Name = "gcn2_second" };
        host2Sndi.SoundBanks.Add(bank2);
        host2Sndi.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(idDuplicate), SoundBankIndex = 0, SampleIndex = 0 });
        host2Sndi.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(idInvalidFirstInHost1), SoundBankIndex = 0, SampleIndex = 0 });

        archive.AddNewAssetHost(AssetHost.FromEvilHop(host1Sndi, GameVersion.Incredibles, Platform.GameCube), sndiLayer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(host2Sndi, GameVersion.Incredibles, Platform.GameCube), sndiLayer);

        SoundHeaderIndex index = archive.SoundManager.CreateHeaderIndex();

        Assert.Equal(
            archive.SoundManager.GetCompleteSoundData(idDuplicate, AssetType.Sound, []),
            index.GetCompleteSoundData(idDuplicate, AssetType.Sound, []));
        Assert.Equal(
            archive.SoundManager.GetCompleteSoundData(idInvalidFirstInHost1, AssetType.Sound, []),
            index.GetCompleteSoundData(idInvalidFirstInHost1, AssetType.Sound, []));
    }

    [Fact]
    public void SoundManager_GetCompleteSoundData_And_SoundHeaderIndex_AllocateSingleOutputBuffer()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.Xbox);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);

        byte[] payload = new byte[64 * 1024];
        for (int i = 0; i < payload.Length; i++)
            payload[i] = (byte)(i * 31);

        byte[] rawWav = BuildSyntheticXboxWav((short)XboxFormat.PCM, 22050, payload);
        var sound = new AssetSound("alloc_test_snd", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, rawWav);
        archive.AddNewAsset(sound, sram);
        archive.SoundManager.AddToSoundInfo(sound);

        SoundHeaderIndex index = archive.SoundManager.CreateHeaderIndex();

        // Warmup
        byte[] warmupSingle = archive.SoundManager.GetCompleteSoundData(sound.assetID, sound.assetType, sound.Data);
        byte[] warmupIndexed = index.GetCompleteSoundData(sound.assetID, sound.assetType, sound.Data);
        Assert.Equal(warmupSingle, warmupIndexed);
        int expectedOutputBytes = warmupSingle.Length;

        long beforeSingle = GC.GetAllocatedBytesForCurrentThread();
        byte[] singleResult = archive.SoundManager.GetCompleteSoundData(sound.assetID, sound.assetType, sound.Data);
        long singleAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeSingle;

        long beforeIndexed = GC.GetAllocatedBytesForCurrentThread();
        byte[] indexedResult = index.GetCompleteSoundData(sound.assetID, sound.assetType, sound.Data);
        long indexedAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeIndexed;

        Assert.Equal(singleResult, indexedResult);

        // Single exact-sized byte[] allocation should stay well below 1.25x output size (versus >2.0x with List<byte> + ToArray()).
        long maxAllowedBytes = expectedOutputBytes + 4096;
        Assert.InRange(singleAllocated, expectedOutputBytes, maxAllowedBytes);
        Assert.InRange(indexedAllocated, expectedOutputBytes, maxAllowedBytes);
    }

    #endregion

    #region Batched Bulk Sound Removal Parity, Coalescing & Allocation Invariants

    private static byte[] BuildSyntheticSoundForPlatform(GameVersion game, Platform platform, int index) =>
        (game, platform) switch
        {
            (_, Platform.PlayStation2) => BuildSyntheticPs2Vag(sampleRate: (uint)(22050 + (index % 7) * 1000), trackName: $"SND_{index:D4}"),
            (_, Platform.Xbox) => BuildSyntheticXboxWav(sampleRate: 22050 + (index % 7) * 1000, payload: [(byte)index, (byte)(index >> 8), 0x11, 0x22, 0x33, 0x44, 0x55, 0x66]),
            (GameVersion.Incredibles, Platform.GameCube) => BuildSyntheticGcnV2Fsb3(sampleName: $"FSB_{index:D4}", sampleRate: (uint)(22050 + (index % 7) * 1000), sampleCount: (uint)(16000 + index), payload: [(byte)index, (byte)(index >> 8), 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF]),
            (_, Platform.GameCube) => BuildSyntheticDspSound(sampleRate: (uint)(22050 + (index % 7) * 1000), numSamples: (uint)(32000 + index), payload: [(byte)index, (byte)(index >> 8), 0x10, 0x20, 0x30, 0x40, 0x50, 0x60]),
            _ => throw new NotSupportedException()
        };

    private static (Archive Archive, List<(uint Id, AssetType Type)> Sounds, int SoundLayer) CreateArchiveWithSoundsAndJaw(
        GameVersion game,
        Platform platform,
        int soundCount,
        int extraNonSoundHosts = 0,
        bool useLegacySndiAndJaw = false)
    {
        var archive = CreateArchive(game, platform);
        int defaultLayer = archive.AddLayer(LayerType.Default);
        int soundLayer = archive.GetOrCreateLayerOfType(LayerType.SRAM);

        if (useLegacySndiAndJaw)
        {
            int sndiLayer = archive.GetOrCreateLayerOfType(LayerType.SoundTable);
            Asset legacySndi = (game, platform) switch
            {
                (_, Platform.PlayStation2) => new AssetSNDI_PS2("sound_info"),
                (_, Platform.Xbox) => new AssetSNDI_XBOX("sound_info"),
                (GameVersion.Incredibles, Platform.GameCube) => new AssetSNDI_GCN_V2("sound_info"),
                _ => new AssetSNDI_GCN_V1("sound_info")
            };
            legacySndi.SetGame(game);
            archive.AddNewAsset(legacySndi, sndiLayer);

            var legacyJaw = new AssetJAW("jaw_data");
            legacyJaw.SetGame(game);
            archive.AddNewAsset(legacyJaw, defaultLayer);
        }

        for (int i = 0; i < extraNonSoundHosts; i++)
        {
            var dummy = new AssetMODL($"filler_modl_{i:D4}", []) { assetID = 0x50000000u + (uint)i };
            archive.AddNewAsset(dummy, defaultLayer);
        }

        var sounds = new List<(uint Id, AssetType Type)>(soundCount);
        using (archive.SoundManager.BeginSoundInfoBatch())
        {
            for (int i = 0; i < soundCount; i++)
            {
                AssetType type = (i % 2 == 0) ? AssetType.StreamingSound : AssetType.Sound;
                uint id = 0x30000000u + (uint)(i * 17 + 1);
                var sound = new AssetSound($"bulk_snd_{i:D4}", type, game, platform, BuildSyntheticSoundForPlatform(game, platform, i))
                {
                    assetID = id
                };
                archive.AddNewAsset(sound, soundLayer);
                archive.SoundManager.AddToSoundInfo(sound);
                sounds.Add((id, type));
            }
        }

        AssetHost jawHost = archive.TableManager.GetJAWHost(create: true);
        if (jawHost.TryGetEvilHopAsset(out JawDataTableAsset evilJaw))
        {
            for (int i = 0; i < sounds.Count; i++)
            {
                var entry = new JawDataTableAsset.Entry
                {
                    SoundId = new AssetId(sounds[i].Id)
                };
                entry.JawData.Add((byte)(i & 0xFF));
                entry.JawData.Add((byte)((i + 1) & 0xFF));
                evilJaw.Entries.Add(entry);
            }
        }
        else if (jawHost.TryGetLegacyAsset(out AssetJAW legacyJaw))
        {
            var entries = new EntryJAW[sounds.Count];
            for (int i = 0; i < sounds.Count; i++)
                entries[i] = new EntryJAW(sounds[i].Id, [(byte)(i & 0xFF), (byte)((i + 1) & 0xFF)]);
            legacyJaw.Entries = entries;
        }

        return (archive, sounds, soundLayer);
    }

    private static void AssertSoundAndJawStateEqual(
        Archive expectedArchive,
        Archive actualArchive,
        IEnumerable<(uint Id, AssetType Type)> survivingSounds)
    {
        AssetHost expectedSndiHost = expectedArchive.TableManager.GetSNDIHost(create: false);
        AssetHost actualSndiHost = actualArchive.TableManager.GetSNDIHost(create: false);
        Assert.NotNull(expectedSndiHost);
        Assert.NotNull(actualSndiHost);

        if (expectedSndiHost.TryGetEvilHopAsset(out SoundInfoAsset expectedSndi))
        {
            var actualSndi = Assert.IsType<SoundInfoAsset>(actualSndiHost.EvilHopAsset);
            Assert.Equal(
                expectedSndi.Effects.Select(e => e.SoundAssetId.Value).ToArray(),
                actualSndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());
            Assert.Equal(
                expectedSndi.Streams.Select(e => e.SoundAssetId.Value).ToArray(),
                actualSndi.Streams.Select(e => e.SoundAssetId.Value).ToArray());
            Assert.Equal(
                expectedSndi.Sounds.Select(s => (s.SoundAssetId.Value, s.SoundBankIndex, s.SampleIndex, s.Flags)).ToArray(),
                actualSndi.Sounds.Select(s => (s.SoundAssetId.Value, s.SoundBankIndex, s.SampleIndex, s.Flags)).ToArray());
            Assert.Equal(expectedSndi.SoundBanks.Count, actualSndi.SoundBanks.Count);
            for (int b = 0; b < expectedSndi.SoundBanks.Count; b++)
            {
                Assert.Equal(
                    expectedSndi.SoundBanks[b].Samples.Select(s => s.Name).ToArray(),
                    actualSndi.SoundBanks[b].Samples.Select(s => s.Name).ToArray());
            }
        }

        foreach (var (id, type) in survivingSounds)
        {
            Assert.Equal(
                expectedArchive.SoundManager.GetHeaderFromSoundInfo(id, type),
                actualArchive.SoundManager.GetHeaderFromSoundInfo(id, type));
        }

        AssetHost expectedJawHost = expectedArchive.TableManager.GetJAWHost(create: false);
        AssetHost actualJawHost = actualArchive.TableManager.GetJAWHost(create: false);
        Assert.NotNull(expectedJawHost);
        Assert.NotNull(actualJawHost);

        if (expectedJawHost.TryGetEvilHopAsset(out JawDataTableAsset expectedJaw))
        {
            var actualJaw = Assert.IsType<JawDataTableAsset>(actualJawHost.EvilHopAsset);
            Assert.Equal(
                expectedJaw.Entries.Select(e => e.SoundId.Value).ToArray(),
                actualJaw.Entries.Select(e => e.SoundId.Value).ToArray());
        }
        else if (expectedJawHost.TryGetLegacyAsset(out AssetJAW expectedLegacyJaw))
        {
            var actualLegacyJaw = Assert.IsType<AssetJAW>(actualJawHost.LegacyAsset);
            Assert.Equal(
                expectedLegacyJaw.Entries.Select(e => (uint)e.Sound).ToArray(),
                actualLegacyJaw.Entries.Select(e => (uint)e.Sound).ToArray());
        }
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, false)]
    [InlineData(GameVersion.BFBB, Platform.Xbox, false)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, false)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, false)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, true)]
    [InlineData(GameVersion.BFBB, Platform.Xbox, true)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, true)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, true)]
    public void Archive_RemoveAssets_MatchesSequentialRemoveAssetParity_AcrossPlatformsAndLegacyHosts(
        GameVersion game,
        Platform platform,
        bool useLegacy)
    {
        const int totalSounds = 24;
        var (sequentialArchive, seqSounds, _) = CreateArchiveWithSoundsAndJaw(game, platform, totalSounds, useLegacySndiAndJaw: useLegacy);
        var (batchedArchive, batchSounds, _) = CreateArchiveWithSoundsAndJaw(game, platform, totalSounds, useLegacySndiAndJaw: useLegacy);

        // Remove an interleaved subset (mix of effects and streams) in non-sorted order.
        var idsToRemove = seqSounds
            .Where((_, idx) => idx % 2 == 0 || idx % 5 == 0)
            .Select(s => s.Id)
            .Reverse()
            .ToList();
        var removeSet = new HashSet<uint>(idsToRemove);
        var surviving = seqSounds.Where(s => !removeSet.Contains(s.Id)).ToList();

        foreach (uint id in idsToRemove)
            sequentialArchive.RemoveAsset(id);

        AssetHost batchSndiHost = batchedArchive.TableManager.GetSNDIHost(create: false);
        AssetHost batchJawHost = batchedArchive.TableManager.GetJAWHost(create: false);
        int sndiNotifications = 0;
        int jawNotifications = 0;
        batchSndiHost.AssetPropertyChanged += hard => { Assert.False(hard); sndiNotifications++; };
        batchJawHost.AssetPropertyChanged += hard => { Assert.False(hard); jawNotifications++; };

        batchedArchive.RemoveAssets(idsToRemove);

        Assert.Equal(1, sndiNotifications);
        Assert.Equal(1, jawNotifications);
        AssertSoundAndJawStateEqual(sequentialArchive, batchedArchive, surviving);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2)]
    [InlineData(GameVersion.BFBB, Platform.Xbox)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube)]
    public void Archive_RemoveLayer_MatchesSequentialRemoveAssetParity_AcrossPlatforms(
        GameVersion game,
        Platform platform)
    {
        var (sequentialArchive, seqSounds, seqLayer) = CreateArchiveWithSoundsAndJaw(game, platform, 18);
        var (batchedArchive, batchSounds, batchLayer) = CreateArchiveWithSoundsAndJaw(game, platform, 18);

        // Add a second SRAM layer with surviving sounds so SNDI and JAW remain non-empty after removing the first sound layer.
        int keepLayerSeq = sequentialArchive.AddLayer(LayerType.SRAM);
        int keepLayerBatch = batchedArchive.AddLayer(LayerType.SRAM);
        var surviving = new List<(uint Id, AssetType Type)>();

        for (int i = 0; i < 6; i++)
        {
            AssetType type = (i % 2 == 0) ? AssetType.Sound : AssetType.StreamingSound;
            uint id = 0x40000000u + (uint)i;

            var s1 = new AssetSound($"keep_snd_{i}", type, game, platform, BuildSyntheticSoundForPlatform(game, platform, 100 + i)) { assetID = id };
            sequentialArchive.AddNewAsset(s1, keepLayerSeq);
            sequentialArchive.SoundManager.AddToSoundInfo(s1);

            var s2 = new AssetSound($"keep_snd_{i}", type, game, platform, BuildSyntheticSoundForPlatform(game, platform, 100 + i)) { assetID = id };
            batchedArchive.AddNewAsset(s2, keepLayerBatch);
            batchedArchive.SoundManager.AddToSoundInfo(s2);

            surviving.Add((id, type));
        }

        foreach (var (id, _) in seqSounds.AsEnumerable().Reverse())
            sequentialArchive.RemoveAsset(id);

        AssetHost batchSndiHost = batchedArchive.TableManager.GetSNDIHost(create: false);
        AssetHost batchJawHost = batchedArchive.TableManager.GetJAWHost(create: false);
        int sndiNotifications = 0;
        int jawNotifications = 0;
        batchSndiHost.AssetPropertyChanged += _ => sndiNotifications++;
        batchJawHost.AssetPropertyChanged += _ => jawNotifications++;

        batchedArchive.RemoveLayer(batchLayer);

        Assert.Equal(1, sndiNotifications);
        Assert.Equal(1, jawNotifications);
        AssertSoundAndJawStateEqual(sequentialArchive, batchedArchive, surviving);
    }

    [Fact]
    public void Archive_RemoveAssets_GcnV2_PreservesPreExistingEmptyUntouchedBankAndUntouchedPadding()
    {
        var archive = CreateArchive(GameVersion.Incredibles, Platform.GameCube);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);

        var sfx1 = new AssetSound("sfx_drop", AssetType.Sound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("DROP_SFX")) { assetID = 0x11000001u };
        var streamKeep = new AssetSound("strm_keep", AssetType.StreamingSound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("KEEP_STRM")) { assetID = 0x11000002u };
        var streamDrop = new AssetSound("strm_drop", AssetType.StreamingSound, GameVersion.Incredibles, Platform.GameCube, BuildSyntheticGcnV2Fsb3("DROP_STRM")) { assetID = 0x11000003u };

        archive.AddNewAsset(sfx1, sram);
        archive.AddNewAsset(streamKeep, sram);
        archive.AddNewAsset(streamDrop, sram);
        archive.SoundManager.AddToSoundInfo(sfx1);
        archive.SoundManager.AddToSoundInfo(streamKeep);
        archive.SoundManager.AddToSoundInfo(streamDrop);

        var sndi = Assert.IsType<SoundInfoAsset>(archive.TableManager.GetSNDIHost(create: false).EvilHopAsset);

        // Insert a pre-existing empty untouched bank at the end, and set padding on the surviving stream bank.
        ImmutableArray<byte> untouchedPadding = ImmutableArray.Create<byte>(0xDE, 0xAD, 0xBE, 0xEF);
        sndi.SoundBanks[1].Padding = untouchedPadding; // streamKeep bank
        sndi.SoundBanks.Add(new SoundInfoAsset.SoundBank
        {
            Version = 196609u,
            Mode = SoundInfoAsset.BankMode.None,
            Padding = untouchedPadding
        });

        // Remove sfx1 (empties bank 0) and streamDrop (empties bank 2). Bank 1 (streamKeep) and bank 3 (pre-existing empty) must survive.
        archive.RemoveAssets([sfx1.assetID, streamDrop.assetID]);

        Assert.Equal(2, sndi.SoundBanks.Count);
        Assert.Single(sndi.Sounds);
        Assert.Equal(streamKeep.assetID, sndi.Sounds[0].SoundAssetId.Value);
        Assert.Equal(0, sndi.Sounds[0].SoundBankIndex);
        Assert.Equal(0, sndi.Sounds[0].SampleIndex);
        Assert.Equal(untouchedPadding, sndi.SoundBanks[0].Padding);
        Assert.Empty(sndi.SoundBanks[1].Samples);
        Assert.Equal(untouchedPadding, sndi.SoundBanks[1].Padding);
        Assert.NotEmpty(archive.SoundManager.GetHeaderFromSoundInfo(streamKeep.assetID, AssetType.StreamingSound));
    }

    [Fact]
    public void Archive_RemoveAssets_DeletingSndiAndJawHostsInSameBatch_SkipsDeletedHostsWithoutNotifying()
    {
        var (archive, sounds, _) = CreateArchiveWithSoundsAndJaw(GameVersion.BFBB, Platform.PlayStation2, 10);
        AssetHost sndiHost = archive.TableManager.GetSNDIHost(create: false);
        AssetHost jawHost = archive.TableManager.GetJAWHost(create: false);

        int sndiNotifications = 0;
        int jawNotifications = 0;
        sndiHost.AssetPropertyChanged += _ => sndiNotifications++;
        jawHost.AssetPropertyChanged += _ => jawNotifications++;

        var idsToDelete = sounds.Select(s => s.Id).Append(sndiHost.AssetID).Append(jawHost.AssetID).ToList();
        archive.RemoveAssets(idsToDelete);

        Assert.Equal(0, sndiNotifications);
        Assert.Equal(0, jawNotifications);
        Assert.Null(archive.TableManager.GetSNDIHost(create: false));
        Assert.Null(archive.TableManager.GetJAWHost(create: false));
    }

    [Fact]
    public void Archive_RemoveAssets_Bulk400Sounds_FiresExactlyOneSndiAndOneJawNotification()
    {
        var (archive, sounds, _) = CreateArchiveWithSoundsAndJaw(GameVersion.BFBB, Platform.PlayStation2, 500);
        AssetHost sndiHost = archive.TableManager.GetSNDIHost(create: false);
        AssetHost jawHost = archive.TableManager.GetJAWHost(create: false);

        int sndiNotifications = 0;
        int jawNotifications = 0;
        sndiHost.AssetPropertyChanged += hard => { Assert.False(hard); sndiNotifications++; };
        jawHost.AssetPropertyChanged += hard => { Assert.False(hard); jawNotifications++; };

        var toRemove = sounds.Take(400).Select(s => s.Id).ToList();
        archive.RemoveAssets(toRemove);

        Assert.Equal(1, sndiNotifications);
        Assert.Equal(1, jawNotifications);

        var sndi = Assert.IsType<SoundInfoAsset>(sndiHost.EvilHopAsset);
        Assert.Equal(100, sndi.Effects.Count + sndi.Streams.Count);
        var jaw = Assert.IsType<JawDataTableAsset>(jawHost.EvilHopAsset);
        Assert.Equal(100, jaw.Entries.Count);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube)]
    public void Archive_ImportSoundHosts_ForceOverwriteInBatch_KeepsNewSndiEntriesAndRemovesStaleJawEntries(
        GameVersion game,
        Platform platform)
    {
        var (archive, sounds, _) = CreateArchiveWithSoundsAndJaw(game, platform, 8);
        AssetHost sndiHost = archive.TableManager.GetSNDIHost(create: false);
        AssetHost jawHost = archive.TableManager.GetJAWHost(create: false);

        int sndiNotifications = 0;
        int jawNotifications = 0;
        sndiHost.AssetPropertyChanged += hard => { Assert.False(hard); sndiNotifications++; };
        jawHost.AssetPropertyChanged += hard => { Assert.False(hard); jawNotifications++; };

        // Overwrite the first 4 sounds with updated sample rates.
        var overwrittenIds = new HashSet<uint>();
        var replacements = new List<AssetSound>();
        for (int i = 0; i < 4; i++)
        {
            var (id, type) = sounds[i];
            overwrittenIds.Add(id);
            byte[] updatedRaw = (game, platform) switch
            {
                (_, Platform.PlayStation2) => BuildSyntheticPs2Vag(sampleRate: 48000, trackName: $"NEW_{i:D4}"),
                (GameVersion.Incredibles, Platform.GameCube) => BuildSyntheticGcnV2Fsb3(sampleName: $"NEW_FSB_{i:D4}", sampleRate: 48000, sampleCount: 48000),
                _ => throw new NotSupportedException()
            };
            replacements.Add(new AssetSound($"bulk_snd_{i:D4}", type, game, platform, updatedRaw) { assetID = id });
        }

        archive.ImportSoundHosts(replacements, forceOverwrite: true);

        Assert.Equal(1, sndiNotifications);
        Assert.Equal(1, jawNotifications);

        // All 8 sounds must still have valid headers in SNDI, and the 4 overwritten ones must reflect the new data.
        foreach (var (id, type) in sounds)
            Assert.NotEmpty(archive.SoundManager.GetHeaderFromSoundInfo(id, type));

        // Stale JAW entries for the 4 overwritten sounds must be removed; the 4 untouched sounds keep their JAW entries.
        if (jawHost.TryGetEvilHopAsset(out JawDataTableAsset evilJaw))
        {
            Assert.Equal(4, evilJaw.Entries.Count);
            Assert.All(evilJaw.Entries, e => Assert.DoesNotContain(e.SoundId.Value, overwrittenIds));
        }
        else if (jawHost.TryGetLegacyAsset(out AssetJAW legacyJaw))
        {
            Assert.Equal(4, legacyJaw.Entries.Length);
            Assert.All(legacyJaw.Entries, e => Assert.DoesNotContain((uint)e.Sound, overwrittenIds));
        }
    }

    [Fact]
    public void Archive_RemoveAssets_GcnV2_2000Hosts500Sounds_HasBoundedLinearGcAllocation()
    {
        // Warmup JIT and type initializers on a small archive first.
        var (warmupArchive, warmupSounds, _) = CreateArchiveWithSoundsAndJaw(GameVersion.Incredibles, Platform.GameCube, 12, extraNonSoundHosts: 20);
        warmupArchive.RemoveAssets(warmupSounds.Take(8).Select(s => s.Id).ToList());

        // 2,000 hosts total: 500 sounds + 1,498 non-sound hosts + 1 SNDI + 1 JAW.
        var (archive, sounds, _) = CreateArchiveWithSoundsAndJaw(GameVersion.Incredibles, Platform.GameCube, 500, extraNonSoundHosts: 1498);
        var toRemove = sounds.Take(400).Select(s => s.Id).ToList();

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        archive.RemoveAssets(toRemove);
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        // Baseline unbatched removal allocated ~86.78 MiB; batched linear compaction stays well under 1 MiB.
        Assert.True(
            allocatedBytes < 1024 * 1024,
            $"Expected batched GCN V2 bulk removal of 400/500 sounds in a 2,000-host archive to allocate < 1 MiB, but allocated {allocatedBytes:N0} bytes.");

        var sndi = Assert.IsType<SoundInfoAsset>(archive.TableManager.GetSNDIHost(create: false).EvilHopAsset);
        Assert.Equal(100, sndi.Sounds.Count);
    }

    [Fact]
    public void JawDataTable_ApplyJawDataDefaultsFrameCountAndRoundTripsMismatchedFrameCount()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int sram = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        var sound = new AssetSound("jaw_framecount_snd", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, [0x11, 0x22, 0x33, 0x44]);
        archive.AddNewAsset(sound, sram);

        SoundEditorCoordinator.ApplyJawData(archive.TableManager, sound, [10, 20, 30, 40]);

        AssetHost jawHost = archive.TableManager.GetJAWHost(create: false);
        Assert.NotNull(jawHost);
        var evilJaw = Assert.IsType<JawDataTableAsset>(jawHost.EvilHopAsset);
        JawDataTableAsset.Entry entry = Assert.Single(evilJaw.Entries);
        Assert.Equal(4, entry.FrameCount);
        Assert.Equal([10, 20, 30, 40], entry.JawData.ToArray());

        // EvilHop 0.11.0 stores FrameCount separately when it disagrees with JawData.Count.
        entry.FrameCount = 2;
        jawHost.NotifyAssetChanged(false);

        string tempPath = Path.Combine(Path.GetTempPath(), $"ip_jaw_framecount_{Guid.NewGuid():N}.hip");
        try
        {
            archive.Save(tempPath);

            var openResult = Archive.Open(tempPath, new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.BFBB,
                KnownPlatform = Platform.GameCube
            });
            Assert.Empty(openResult.Errors);
            Archive reloaded = openResult.Archive;
            AssetHost reloadedJawHost = reloaded.TableManager.GetJAWHost(create: false);
            Assert.NotNull(reloadedJawHost);
            var reloadedJaw = Assert.IsType<JawDataTableAsset>(reloadedJawHost.EvilHopAsset);
            JawDataTableAsset.Entry reloadedEntry = Assert.Single(reloadedJaw.Entries);
            Assert.Equal(sound.assetID, reloadedEntry.SoundId.Value);
            Assert.Equal(2, reloadedEntry.FrameCount);
            Assert.Equal([10, 20, 30, 40], reloadedEntry.JawData.ToArray());
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    private static byte[] BuildNonSequentialJawBytesBigEndian()
    {
        // JAW layout (big-endian GameCube):
        // [0..3]   entryCount = 2
        // [4..15]  entry 0: soundId=0x11111111, offset=8, length=8 (out-of-order offset)
        // [16..27] entry 1: soundId=0x22222222, offset=0, length=8
        // [28..43] payload: two 8-byte blocks (4-byte frameCount + 4 jaw bytes each)
        byte[] bytes = new byte[4 + (2 * 12) + 16];
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0, 4), 2u);

        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4, 4), 0x11111111u);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8, 4), 8u);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(12, 4), 8u);

        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16, 4), 0x22222222u);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20, 4), 0u);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(24, 4), 8u);

        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(28, 4), 4u);
        bytes[32] = 0xA1;
        bytes[33] = 0xA2;
        bytes[34] = 0xA3;
        bytes[35] = 0xA4;

        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(36, 4), 4u);
        bytes[40] = 0xB1;
        bytes[41] = 0xB2;
        bytes[42] = 0xB3;
        bytes[43] = 0xB4;

        return bytes;
    }

    private static AssetHost CreateDegradedNonSequentialJawHost(
        string assetName,
        byte[] rawBytes,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        var record = new AssetRecord(
            assetName,
            new AssetKind(AssetType.JawDataTable),
            AssetFlags.None,
            rawBytes,
            game,
            platform);

        return AssetHost.FromRecord(record, preferEvilHop: true);
    }

    private static AssetHost CreateTypedEvilHopJawHost(
        string assetName,
        uint soundId,
        byte[] jawBytes,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        var jaw = new JawDataTableAsset
        {
            Id = new AssetId(AssetRecord.BKDRHash(assetName)),
            Name = assetName
        };
        var entry = new JawDataTableAsset.Entry
        {
            SoundId = new AssetId(soundId),
            FrameCount = jawBytes.Length
        };
        foreach (byte b in jawBytes)
            entry.JawData.Add(b);
        jaw.Entries.Add(entry);

        return AssetHost.FromEvilHop(jaw, game, platform);
    }

    [Fact]
    public void JawDataTable_NonSequentialOffsets_DegradesToGenericAsset_PreservingRawBytes()
    {
        byte[] rawBytes = BuildNonSequentialJawBytesBigEndian();
        AssetHost degradedHost = CreateDegradedNonSequentialJawHost("jaw_nonseq_degraded", rawBytes);

        Assert.NotNull(degradedHost.EvilHopAsset);
        Assert.IsNotType<JawDataTableAsset>(degradedHost.EvilHopAsset);
        Assert.Equal("GenericAsset", degradedHost.EvilHopAsset!.GetType().Name);
        Assert.Equal(SupportState.Untyped, degradedHost.EvilHopAsset.Support);
        Assert.NotNull(degradedHost.LoadDiagnostic);
        Assert.Equal(rawBytes, degradedHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);
    }

    [Fact]
    public void MergeTableAssets_DegradedAndSingleTypedJawHost_LeavesBothHostsIntactWithUnchangedBytes()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        byte[] rawDegraded = BuildNonSequentialJawBytesBigEndian();
        AssetHost degradedHost = CreateDegradedNonSequentialJawHost("jaw_degraded_only", rawDegraded);
        AssetHost typedHost = CreateTypedEvilHopJawHost("jaw_typed_only", 0x33333333u, [1, 2, 3, 4]);
        byte[] typedBytesBefore = typedHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data;

        archive.AddNewAssetHost(degradedHost, layer);
        archive.AddNewAssetHost(typedHost, layer);

        int degradedNotifications = 0;
        int typedNotifications = 0;
        degradedHost.AssetPropertyChanged += _ => degradedNotifications++;
        typedHost.AssetPropertyChanged += _ => typedNotifications++;

        archive.TableManager.MergeTableAssets();

        Assert.True(archive.ContainsAsset(degradedHost.AssetID));
        Assert.True(archive.ContainsAsset(typedHost.AssetID));
        Assert.Contains(degradedHost.AssetID, archive.GetLayerAssetIDs(layer));
        Assert.Contains(typedHost.AssetID, archive.GetLayerAssetIDs(layer));
        Assert.Equal(rawDegraded, degradedHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);
        Assert.Equal(typedBytesBefore, typedHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);
        Assert.Equal(0, degradedNotifications);
        Assert.Equal(0, typedNotifications);
    }

    [Fact]
    public void MergeTableAssets_DegradedFirstHostAndTwoTypedDuplicates_MergesTypedHostsAndPreservesDegradedHost()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        byte[] rawDegraded = BuildNonSequentialJawBytesBigEndian();
        AssetHost degradedFirst = CreateDegradedNonSequentialJawHost("jaw_degraded_first", rawDegraded);
        AssetHost typedTarget = CreateTypedEvilHopJawHost("jaw_typed_target", 0x10000001u, [10, 20]);
        AssetHost typedDuplicate = CreateTypedEvilHopJawHost("jaw_typed_dup", 0x10000002u, [30, 40, 50]);

        archive.AddNewAssetHost(degradedFirst, layer);
        archive.AddNewAssetHost(typedTarget, layer);
        archive.AddNewAssetHost(typedDuplicate, layer);

        int degradedNotifications = 0;
        degradedFirst.AssetPropertyChanged += _ => degradedNotifications++;

        archive.TableManager.MergeTableAssets();

        Assert.True(archive.ContainsAsset(degradedFirst.AssetID));
        Assert.Contains(degradedFirst.AssetID, archive.GetLayerAssetIDs(layer));
        Assert.Equal(rawDegraded, degradedFirst.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);
        Assert.Equal(0, degradedNotifications);

        Assert.True(archive.ContainsAsset(typedTarget.AssetID));
        Assert.Contains(typedTarget.AssetID, archive.GetLayerAssetIDs(layer));
        Assert.False(archive.ContainsAsset(typedDuplicate.AssetID));
        Assert.DoesNotContain(typedDuplicate.AssetID, archive.GetLayerAssetIDs(layer));

        var mergedJaw = Assert.IsType<JawDataTableAsset>(typedTarget.EvilHopAsset);
        Assert.Equal(2, mergedJaw.Entries.Count);
        Assert.Contains(mergedJaw.Entries, e => e.SoundId.Value == 0x10000001u && e.JawData.SequenceEqual(new byte[] { 10, 20 }));
        Assert.Contains(mergedJaw.Entries, e => e.SoundId.Value == 0x10000002u && e.JawData.SequenceEqual(new byte[] { 30, 40, 50 }));
    }

    [Fact]
    public void PreparedTableMerge_DegradedFirstHostAndTwoTypedDuplicates_MergesTypedHostsAndPreservesDegradedHost()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        byte[] rawDegraded = BuildNonSequentialJawBytesBigEndian();
        AssetHost degradedFirst = CreateDegradedNonSequentialJawHost("jaw_prep_degraded_first", rawDegraded);
        AssetHost typedTarget = CreateTypedEvilHopJawHost("jaw_prep_typed_target", 0x20000001u, [5, 6]);
        AssetHost typedDuplicate = CreateTypedEvilHopJawHost("jaw_prep_typed_dup", 0x20000002u, [7, 8, 9]);

        archive.AddNewAssetHost(degradedFirst, layer);
        archive.AddNewAssetHost(typedTarget, layer);
        archive.AddNewAssetHost(typedDuplicate, layer);

        TableAssetManager.TableMergeSnapshot snapshot = archive.TableManager.CaptureMergeTableAssetsSnapshot();
        TableAssetManager.TableMergeGroupSnapshot groupSnapshot = Assert.Single(snapshot.Groups);
        Assert.Equal(typedTarget.AssetID, groupSnapshot.TargetAssetId);
        Assert.Equal([typedDuplicate.AssetID], groupSnapshot.Duplicates.Select(d => d.AssetId).ToArray());

        TableAssetManager.PreparedTableMerge prepared = TableAssetManager.PrepareMergeTableAssets(snapshot);
        TableAssetManager.PreparedTableMergeGroup preparedGroup = Assert.Single(prepared.Groups);
        Assert.True(preparedGroup.MergedAny);
        Assert.Equal([typedDuplicate.AssetID], preparedGroup.MergedDuplicateAssetIds);

        archive.TableManager.ApplyPreparedMergeTableAssets(prepared);

        Assert.True(archive.ContainsAsset(degradedFirst.AssetID));
        Assert.Contains(degradedFirst.AssetID, archive.GetLayerAssetIDs(layer));
        Assert.Equal(rawDegraded, degradedFirst.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);

        Assert.True(archive.ContainsAsset(typedTarget.AssetID));
        Assert.False(archive.ContainsAsset(typedDuplicate.AssetID));
        Assert.DoesNotContain(typedDuplicate.AssetID, archive.GetLayerAssetIDs(layer));

        var mergedJaw = Assert.IsType<JawDataTableAsset>(typedTarget.EvilHopAsset);
        Assert.Equal(2, mergedJaw.Entries.Count);
        Assert.Contains(mergedJaw.Entries, e => e.SoundId.Value == 0x20000001u && e.JawData.SequenceEqual(new byte[] { 5, 6 }));
        Assert.Contains(mergedJaw.Entries, e => e.SoundId.Value == 0x20000002u && e.JawData.SequenceEqual(new byte[] { 7, 8, 9 }));
    }

    [Fact]
    public void PreparedTableMerge_TypedAndDegradedDuplicates_RemovesOnlyMergedTypedDuplicate()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        byte[] rawDegraded = BuildNonSequentialJawBytesBigEndian();
        AssetHost typedTarget = CreateTypedEvilHopJawHost("jaw_mixed_target", 0x30000001u, [11, 12]);
        AssetHost typedDuplicate = CreateTypedEvilHopJawHost("jaw_mixed_typed_dup", 0x30000002u, [13, 14]);
        AssetHost degradedDuplicate = CreateDegradedNonSequentialJawHost("jaw_mixed_degraded_dup", rawDegraded);

        archive.AddNewAssetHost(typedTarget, layer);
        archive.AddNewAssetHost(typedDuplicate, layer);
        archive.AddNewAssetHost(degradedDuplicate, layer);

        // Exercise PrepareMergeTableAssets and ApplyPreparedMergeTableAssets when a snapshot contains both a typed
        // duplicate and a degraded duplicate to verify per-duplicate MergedDuplicateAssetIds tracking.
        var manualSnapshot = new TableAssetManager.TableMergeSnapshot(
            GameVersion.BFBB,
            Platform.GameCube,
            archive.FormatProfile,
            [
                new TableAssetManager.TableMergeGroupSnapshot(
                    AssetType.JawDataTable,
                    typedTarget.AssetID,
                    TargetIsEvilHop: true,
                    typedTarget.ToAssetRecord(GameVersion.BFBB, Platform.GameCube),
                    typedTarget.FormatProfile ?? archive.FormatProfile,
                    [
                        new TableAssetManager.TableMergeDuplicateRecord(
                            typedDuplicate.AssetID,
                            typedDuplicate.ToAssetRecord(GameVersion.BFBB, Platform.GameCube),
                            typedDuplicate.FormatProfile ?? archive.FormatProfile),
                        new TableAssetManager.TableMergeDuplicateRecord(
                            degradedDuplicate.AssetID,
                            degradedDuplicate.ToAssetRecord(GameVersion.BFBB, Platform.GameCube),
                            degradedDuplicate.FormatProfile ?? archive.FormatProfile)
                    ])
            ]);

        TableAssetManager.PreparedTableMerge prepared = TableAssetManager.PrepareMergeTableAssets(manualSnapshot);
        TableAssetManager.PreparedTableMergeGroup preparedGroup = Assert.Single(prepared.Groups);
        Assert.True(preparedGroup.MergedAny);
        Assert.Equal([typedDuplicate.AssetID, degradedDuplicate.AssetID], preparedGroup.DuplicateAssetIds);
        Assert.Equal([typedDuplicate.AssetID], preparedGroup.MergedDuplicateAssetIds);

        archive.TableManager.ApplyPreparedMergeTableAssets(prepared);

        Assert.True(archive.ContainsAsset(typedTarget.AssetID));
        Assert.False(archive.ContainsAsset(typedDuplicate.AssetID));
        Assert.DoesNotContain(typedDuplicate.AssetID, archive.GetLayerAssetIDs(layer));

        Assert.True(archive.ContainsAsset(degradedDuplicate.AssetID));
        Assert.Contains(degradedDuplicate.AssetID, archive.GetLayerAssetIDs(layer));
        Assert.Equal(rawDegraded, degradedDuplicate.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);

        var mergedJaw = Assert.IsType<JawDataTableAsset>(typedTarget.EvilHopAsset);
        Assert.Equal(2, mergedJaw.Entries.Count);
        Assert.Contains(mergedJaw.Entries, e => e.SoundId.Value == 0x30000001u && e.JawData.SequenceEqual(new byte[] { 11, 12 }));
        Assert.Contains(mergedJaw.Entries, e => e.SoundId.Value == 0x30000002u && e.JawData.SequenceEqual(new byte[] { 13, 14 }));
    }

    [Fact]
    public void ApplyPreparedMergeTableAssets_WhenTargetHostIsDegraded_DoesNotDeleteDuplicatesOrNotify()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        byte[] rawDegraded = BuildNonSequentialJawBytesBigEndian();
        AssetHost degradedTarget = CreateDegradedNonSequentialJawHost("jaw_apply_degraded_target", rawDegraded);
        AssetHost typedDuplicate = CreateTypedEvilHopJawHost("jaw_apply_typed_dup", 0x40000001u, [21, 22]);

        archive.AddNewAssetHost(degradedTarget, layer);
        archive.AddNewAssetHost(typedDuplicate, layer);

        int targetNotifications = 0;
        degradedTarget.AssetPropertyChanged += _ => targetNotifications++;

        var prepared = new TableAssetManager.PreparedTableMerge(
        [
            new TableAssetManager.PreparedTableMergeGroup(
                AssetType.JawDataTable,
                degradedTarget.AssetID,
                [typedDuplicate.AssetID],
                [typedDuplicate.AssetID],
                MergedEvilHopAsset: new JawDataTableAsset(),
                MergedLegacyAsset: null,
                MergedAny: true)
        ]);

        archive.TableManager.ApplyPreparedMergeTableAssets(prepared);

        Assert.True(archive.ContainsAsset(degradedTarget.AssetID));
        Assert.True(archive.ContainsAsset(typedDuplicate.AssetID));
        Assert.Contains(typedDuplicate.AssetID, archive.GetLayerAssetIDs(layer));
        Assert.Equal(rawDegraded, degradedTarget.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);
        Assert.Equal(0, targetNotifications);
    }

    [Fact]
    public void SoundEditorCoordinator_TryApplyJawData_AndWorkflowApplyJawData_OnDegradedJawHost_ReturnFalseWithoutMutatingOrNotifying()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int defaultLayer = archive.AddLayer(LayerType.Default);
        int sramLayer = archive.AddLayer(LayerType.SRAM);

        byte[] rawDegraded = BuildNonSequentialJawBytesBigEndian();
        AssetHost degradedJawHost = CreateDegradedNonSequentialJawHost("jaw_degraded_sound_write", rawDegraded);
        archive.AddNewAssetHost(degradedJawHost, defaultLayer);

        var sound = new AssetSound("jaw_degraded_snd", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, [0x11, 0x22, 0x33, 0x44]);
        archive.AddNewAsset(sound, sramLayer);
        AssetHost soundHost = archive.GetHost(sound.assetID);

        int jawNotifications = 0;
        int soundNotifications = 0;
        degradedJawHost.AssetPropertyChanged += _ => jawNotifications++;
        soundHost.AssetPropertyChanged += _ => soundNotifications++;

        Assert.False(SoundEditorCoordinator.ApplyJawData(archive.TableManager, sound, [1, 2, 3, 4]));
        Assert.False(SoundEditorCoordinator.TryApplyJawData(archive, sound, [1, 2, 3, 4]));

        Exception? capturedError = null;
        bool workflowResult = SoundTransferWorkflowCoordinator.ApplyJawData(
            archive,
            sound,
            [1, 2, 3, 4],
            onError: ex => capturedError = ex);

        Assert.False(workflowResult);
        Assert.Null(capturedError);
        Assert.Equal(rawDegraded, degradedJawHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);
        Assert.Equal(0, jawNotifications);
        Assert.Equal(0, soundNotifications);

        // Also verify legacy AssetGeneric degraded JAW host returns false without mutating or notifying.
        var legacyArchive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int legacyDefaultLayer = legacyArchive.AddLayer(LayerType.Default);
        int legacySramLayer = legacyArchive.AddLayer(LayerType.SRAM);

        var legacyGenericJaw = new AssetGeneric("jaw_legacy_generic", AssetType.JawDataTable, rawDegraded);
        AssetHost legacyDegradedHost = AssetHost.FromLegacy(legacyGenericJaw, Platform.GameCube);
        legacyArchive.AddNewAssetHost(legacyDegradedHost, legacyDefaultLayer);

        var legacySound = new AssetSound("jaw_legacy_snd", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, [0x55, 0x66]);
        legacyArchive.AddNewAsset(legacySound, legacySramLayer);
        AssetHost legacySoundHost = legacyArchive.GetHost(legacySound.assetID);

        int legacyJawNotifications = 0;
        int legacySoundNotifications = 0;
        legacyDegradedHost.AssetPropertyChanged += _ => legacyJawNotifications++;
        legacySoundHost.AssetPropertyChanged += _ => legacySoundNotifications++;

        Assert.False(SoundEditorCoordinator.TryApplyJawData(legacyArchive, legacySound, [9, 8, 7]));
        Assert.Equal(rawDegraded, legacyGenericJaw.Data);
        Assert.Equal(0, legacyJawNotifications);
        Assert.Equal(0, legacySoundNotifications);
    }

    #endregion
}
