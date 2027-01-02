using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.Rendering;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest.Assets;

[Collection("Asset reference display")]
public class AssetFactoryFlagsAndHostNativeFlowTests
{
    private sealed class RecordingPromptService : IArchivePromptService
    {
        public bool ConfirmResult { get; set; } = true;
        public List<string> ConfirmMessages { get; } = [];
        public List<string> ShownMessages { get; } = [];

        public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None) =>
            ShownMessages.Add(message);

        public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question)
        {
            ConfirmMessages.Add(message);
            return ConfirmResult;
        }

        public ArchiveHeaderEditResult? PromptEditArchiveHeader(
            Platform currentPlatform,
            GameVersion currentGame,
            int currentCreatedDate,
            string currentCreatedDateString) => null;

        public byte[] PromptChangeRenderWareVersion(
            string assetName,
            byte[] data,
            ref RWVersion? targetVersion,
            ref bool rememberForAll) => data;
    }

    private static Archive CreateArchive(
        GameVersion game,
        Platform platform,
        bool addDefaultAssets = false,
        bool autoLayers = false,
        bool subscriptions = false,
        IArchiveHost host = null) =>
        new(
            platform,
            game,
            DateTime.UnixEpoch,
            "Thu Jan 01 00:00:00 1970",
            autoLayers,
            addDefaultAssets,
            subscriptions: subscriptions,
            host: host);

    private static byte[] BuildSyntheticXboxWav(short formatTag, int sampleRate, byte[] audioData)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

        int dataChunkSize = audioData.Length;
        int fmtChunkSize = 16;
        int riffSize = 4 + (8 + fmtChunkSize) + (8 + dataChunkSize);

        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(riffSize);
        bw.Write(Encoding.ASCII.GetBytes("WAVE"));

        bw.Write(Encoding.ASCII.GetBytes("fmt "));
        bw.Write(fmtChunkSize);
        bw.Write(formatTag);
        bw.Write((short)1); // channels
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2); // byteRate
        bw.Write((short)2); // blockAlign
        bw.Write((short)16); // bitsPerSample

        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(dataChunkSize);
        bw.Write(audioData);
        bw.Flush();

        return ms.ToArray();
    }

    private static byte[] BuildSyntheticDspSound(uint sampleRate = 32000, uint numSamples = 64000, byte[] payload = null)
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

    private static byte[] BuildSyntheticPs2Vag(uint sampleRate = 22050, string trackName = "TEST_VAG", byte[] payload = null)
    {
        byte[] body = payload ?? new byte[64];
        for (int i = 16; i < body.Length; i++)
            body[i] = (byte)(i & 0xFF);

        byte[] header = new byte[0x30];
        header[0] = (byte)'V';
        header[1] = (byte)'A';
        header[2] = (byte)'G';
        header[3] = (byte)'p';
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), 3u);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(12, 4), (uint)body.Length);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16, 4), sampleRate);
        byte[] nameBytes = Encoding.ASCII.GetBytes(trackName.PadRight(16, '\0'));
        Buffer.BlockCopy(nameBytes, 0, header, 32, 16);

        return [.. header, .. body];
    }

    private static byte[] BuildSyntheticGcnV2Fsb3(string sampleName = "TEST_FSB", uint sampleRate = 32000, uint sampleCount = 32000, byte[] payload = null)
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

    private static byte[] BuildSyntheticSoundForTarget(GameVersion game, Platform platform) =>
        (game, platform) switch
        {
            (_, Platform.PlayStation2) => BuildSyntheticPs2Vag(),
            (_, Platform.Xbox) => BuildSyntheticXboxWav((short)XboxFormat.XboxADPCM, 22050, [0x01, 0x02, 0x03, 0x04]),
            ( >= GameVersion.Incredibles, Platform.GameCube) => BuildSyntheticGcnV2Fsb3(),
            (_, Platform.GameCube) => BuildSyntheticDspSound(),
            _ => [0x01, 0x02, 0x03, 0x04]
        };

    private sealed class LegacyDefaultAsset(string assetName, AssetType assetType) : Asset(assetName, assetType)
    {
        public override void Serialize(EvilHop.Primitives.EndianWriter writer) { }
    }

    [Fact]
    public void GenerateDefaultAssetHosts_N100F_GameCube_StampsUpperFlagBitOnEmptyBspAndAllDefaultAssets()
    {
        const AssetFlags n100fGameCubeBit = (AssetFlags)0x80000000u;

        var (_, hostsEnumerable) = AssetFactory.GenerateDefaultAssetHosts(GameVersion.N100F, Platform.GameCube);
        var hosts = hostsEnumerable.ToList();

        Assert.NotEmpty(hosts);

        var emptyBsp = Assert.Single(hosts, a => a.AssetName == "empty_bsp");
        Assert.Equal(AssetType.BSP, emptyBsp.AssetType);
        Assert.Equal(
            AssetService.AssetFlagsFromAssetType(emptyBsp.AssetKind, GameVersion.N100F, Platform.GameCube),
            emptyBsp.Flags);
        Assert.NotEqual(AssetFlags.None, emptyBsp.Flags & n100fGameCubeBit);

        foreach (var host in hosts)
        {
            Assert.Equal(
                AssetService.AssetFlagsFromAssetType(host.AssetKind, GameVersion.N100F, Platform.GameCube),
                host.Flags);
        }
    }

    [Theory]
    [InlineData(GameVersion.N100F, Platform.GameCube)]
    [InlineData(GameVersion.N100F, Platform.PlayStation2)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.BFBB, Platform.Xbox)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube)]
    [InlineData(GameVersion.Incredibles, Platform.PlayStation2)]
    public void GenerateDefaultAssetHosts_And_GenerateTemplateHosts_StampTargetGameAndPlatformFlags(
        GameVersion game,
        Platform platform)
    {
        var (_, defaultHosts) = AssetFactory.GenerateDefaultAssetHosts(game, platform);
        foreach (var host in defaultHosts)
        {
            Assert.Equal(
                AssetService.AssetFlagsFromAssetType(host.AssetKind, game, platform),
                host.Flags);
        }

        var generatedTemplates = new[]
        {
            AssetFactory.GenerateTemplateHosts(game, platform, _ => false, AssetTemplate.Simple_Object, "test_simp", Vector3.Zero, true)[0],
            AssetFactory.GenerateTemplateHosts(game, platform, _ => false, AssetTemplate.Group, "test_grup", Vector3.Zero, true)[0],
            AssetFactory.GenerateTemplateHosts(game, platform, _ => false, AssetTemplate.Counter, "test_cntr", Vector3.Zero, true)[0],
        };

        foreach (var host in generatedTemplates)
        {
            Assert.Equal(
                AssetService.AssetFlagsFromAssetType(host.AssetKind, game, platform),
                host.Flags);
        }
    }

    [Theory]
    [InlineData(GameVersion.N100F, Platform.GameCube)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube)]
    public void ArchiveConstructor_WithAddDefaultAssets_StoresOptedInEnvAndLkitAsEvilHopHosts(
        GameVersion game,
        Platform platform)
    {
        var archive = CreateArchive(game, platform, addDefaultAssets: true);

        var envHosts = archive.Hosts.Where(h => h.AssetType == AssetType.Environment).ToList();
        var lkitHosts = archive.Hosts.Where(h => h.AssetType == AssetType.LightKit).ToList();

        Assert.NotEmpty(envHosts);
        foreach (var envHost in envHosts)
        {
            Assert.True(envHost.IsEvilHopBacked, $"Expected {envHost.AssetName} to be EvilHop-backed for {game}/{platform}.");
            Assert.Equal(
                AssetService.AssetFlagsFromAssetType(envHost.AssetKind, game, platform),
                envHost.Flags);
        }

        if (game != GameVersion.N100F)
        {
            Assert.NotEmpty(lkitHosts);
            foreach (var lkitHost in lkitHosts)
            {
                Assert.True(lkitHost.IsEvilHopBacked, $"Expected {lkitHost.AssetName} to be EvilHop-backed for {game}/{platform}.");
                Assert.Equal(
                    AssetService.AssetFlagsFromAssetType(lkitHost.AssetKind, game, platform),
                    lkitHost.Flags);
            }
        }
    }

    [Fact]
    public void ArchiveAddNewAsset_PromotesOptedInLegacyAssetToEvilHopHost_AndReturnsLegacyCompatibilityInstance()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int defaultLayer = archive.AddLayer(LayerType.Default);

        var simpHost = SceneAssetHostTestFixtures.CreateSimpleObjectHost("promoted_simp", SharpDX.Vector3.Zero, game: GameVersion.BFBB, platform: Platform.GameCube);
        var simp = new AssetGeneric(simpHost.ToAssetRecord());
        simp.SetGame(GameVersion.BFBB);

        Asset returned = archive.AddNewAsset(simp, defaultLayer);

        Assert.Same(simp, returned);
        Assert.True(archive.TryGetHost(simp.assetID, out var storedHost));
        Assert.True(storedHost.IsEvilHopBacked);
        Assert.Equal(simp.assetID, storedHost.AssetID);
        Assert.Equal(AssetType.SimpleObject, storedHost.AssetType);
        Assert.Null(storedHost.LegacyAsset);
    }

    [Fact]
    public void ArchiveTransformer_MakeSimpHosts_And_MakeSimps_CreateAndRegisterSimpsWithTargetFlags()
    {
        var archive = CreateArchive(GameVersion.Incredibles, Platform.PlayStation2);
        int modelLayer = archive.AddLayer(LayerType.Model);

        var model = new AssetMODL("hero_prop.dff", []);
        var modelHost = Archive.CreateAssetHostForStorage(model, archive.Game, archive.Platform);
        archive.AddNewAssetHost(modelHost, modelLayer);

        var simpHosts = archive.Transformer.MakeSimpHosts([modelHost], visible: false, solid: false, ledgeGrabSimps: true);

        var simpHost = Assert.Single(simpHosts);
        Assert.Equal("SIMP_HERO_PROP", simpHost.AssetName);
        Assert.True(archive.ContainsAsset(simpHost.AssetID));
        Assert.Same(simpHost, archive.GetHost(simpHost.AssetID));
        Assert.Equal(
            AssetService.AssetFlagsFromAssetType(simpHost.AssetKind, archive.Game, archive.Platform),
            simpHost.Flags);

        var simp = Assert.IsType<EvilHop.Assets.SimpleObjectAsset>(simpHost.EvilHopAsset);
        Assert.Equal(modelHost.AssetID, simp.Physical.ModelId.Value);
        Assert.Equal((byte)0, (byte)simp.EntityFlags);
        Assert.Equal((byte)0x82, (byte)simp.Physical.CollisionFlags);
        Assert.Equal((byte)0, simp.Physical.PFlags);

        // MakeSimpHosts skips already-created SIMPs while creating new ones.
        var model2 = new AssetMODL("second_prop.dff", []);
        var model2Host = Archive.CreateAssetHostForStorage(model2, archive.Game, archive.Platform);
        archive.AddNewAssetHost(model2Host, modelLayer);

        var secondSimpHosts = archive.Transformer.MakeSimpHosts([modelHost, model2Host], visible: true, solid: true, ledgeGrabSimps: false);
        var secondSimp = Assert.Single(secondSimpHosts);
        Assert.Equal("SIMP_SECOND_PROP", secondSimp.AssetName);
        Assert.True(archive.ContainsAsset(secondSimp.AssetID));
        Assert.True(secondSimp.IsEvilHopBacked);
        Assert.Equal(
            AssetService.AssetFlagsFromAssetType(secondSimp.AssetKind, archive.Game, archive.Platform),
            secondSimp.Flags);

        // MakeSimpHosts skips already-created SIMPs, returns the created EvilHop SimpleObjectAsset host,
        // and registers it in the archive.
        var model3 = new AssetMODL("third_prop.dff", []);
        var model3Host = Archive.CreateAssetHostForStorage(model3, archive.Game, archive.Platform);
        archive.AddNewAssetHost(model3Host, modelLayer);

        var makeSimpsResult = archive.Transformer.MakeSimpHosts([modelHost, model2Host, model3Host], visible: false, solid: false, ledgeGrabSimps: true);
        var returnedSimpHost = Assert.Single(makeSimpsResult);
        Assert.Equal("SIMP_THIRD_PROP", returnedSimpHost.AssetName);
        Assert.True(returnedSimpHost.IsEvilHopBacked);
        Assert.Null(returnedSimpHost.LegacyAsset);

        Assert.True(archive.TryGetHost(returnedSimpHost.AssetID, out var thirdSimpHost));
        Assert.Same(returnedSimpHost, thirdSimpHost);
        Assert.True(thirdSimpHost.IsEvilHopBacked);
        Assert.Null(thirdSimpHost.LegacyAsset);
        Assert.Equal(
            AssetService.AssetFlagsFromAssetType(thirdSimpHost.AssetKind, archive.Game, archive.Platform),
            thirdSimpHost.Flags);

        var thirdEvilSimp = Assert.IsType<EvilHop.Assets.SimpleObjectAsset>(thirdSimpHost.EvilHopAsset);
        Assert.Equal(model3.assetID, thirdEvilSimp.Physical.ModelId.Value);
        Assert.Equal((byte)0, (byte)thirdEvilSimp.EntityFlags);
        Assert.Equal((byte)0x82, (byte)thirdEvilSimp.Physical.CollisionFlags);
        Assert.Equal((byte)0, thirdEvilSimp.Physical.PFlags);
    }

    [Fact]
    public void ExecuteTextureImport_WithArchiveImportAssetHosts_PreservesEvilHopBackedHosts()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        archive.AddLayer(LayerType.Default);

        // Use an opted-in EvilHop asset record to verify ExecuteTextureImport + ImportAssetHosts
        // retains EvilHop-backed hosts without dropping them like legacy ImportAssets would.
        var envHost = AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB,
            Platform.GameCube,
            archive.ContainsAsset,
            AssetTemplate.Environment,
            "imported_env_test",
            Vector3.Zero,
            true)[0];
        var record = envHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube);

        var comboBoxItems = new List<string> { archive.LayerToString(0) };

        var (hosts, layerIndex, newLayerCreated) = ArchiveEditorLayerAndImportHelper.ExecuteTextureImport(
            autoLayers: false,
            selectedLayerIndex: 0,
            layerCount: archive.LayerCount,
            getLayerType: archive.GetLayerTypeGeneric,
            createNewTextureLayer: archive.CreateNewTextureLayer,
            beginTransactionScope: () => new TransactionScope(() => { }, () => { }),
            importAssetHosts: targetLayer => archive.ImportAssetHosts([record], targetLayer, overwrite: true),
            populateLayerComboBox: () =>
            {
                comboBoxItems.Clear();
                for (int i = 0; i < archive.LayerCount; i++)
                    comboBoxItems.Add(archive.LayerToString(i));
            },
            getComboBoxItemCount: () => comboBoxItems.Count,
            updateLayerLabel: idx => comboBoxItems[idx] = archive.LayerToString(idx));

        Assert.True(newLayerCreated);
        Assert.Equal(0, layerIndex);
        Assert.Equal(LayerType.Texture, archive.GetLayerTypeGeneric(layerIndex));
        var host = Assert.Single(hosts);
        Assert.True(host.IsEvilHopBacked);
        Assert.Equal(envHost.AssetID, host.AssetID);
        Assert.Same(host, archive.GetHost(envHost.AssetID));
    }

    [Fact]
    public void Archive_ImportSoundHosts_ReturnsInsertedHostsAndHonorsOverwriteConfirmation()
    {
        var prompts = new RecordingPromptService { ConfirmResult = false };
        var archive = CreateArchive(GameVersion.BFBB, Platform.Xbox, host: new HeadlessArchiveHost(prompts: prompts));

        byte[] wav = BuildSyntheticXboxWav((short)XboxFormat.XboxADPCM, 22050, [0x01, 0x02, 0x03, 0x04]);
        var sound1 = new AssetSound("host_sfx_01", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, wav);

        var firstHosts = archive.ImportSoundHosts([sound1], forceOverwrite: false);
        var importedHost = Assert.Single(firstHosts);
        Assert.Equal(sound1.assetID, importedHost.AssetID);
        Assert.Same(importedHost, archive.GetHost(sound1.assetID));
        Assert.NotNull(archive.TableManager.GetSNDIHost(false));

        // Duplicate with ConfirmResult = false should be skipped.
        var sound2 = new AssetSound("host_sfx_01", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, wav);
        var skippedHosts = archive.ImportSoundHosts([sound2], forceOverwrite: false);
        Assert.Empty(skippedHosts);
        Assert.Single(prompts.ConfirmMessages);

        // Duplicate with forceOverwrite = true should replace and return the new host.
        var sound3 = new AssetSound("host_sfx_01", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, wav);
        var replacedHosts = archive.ImportSoundHosts([sound3], forceOverwrite: true);
        var replacedHost = Assert.Single(replacedHosts);
        Assert.Same(replacedHost, archive.GetHost(sound3.assetID));
        Assert.Same(sound3, replacedHost.LegacyAsset);
    }

    [Theory]
    [InlineData(GameVersion.N100F, Platform.GameCube, "GameCube DSP ")]
    [InlineData(GameVersion.N100F, Platform.PlayStation2, "PS2 VAG ")]
    [InlineData(GameVersion.N100F, Platform.Xbox, "Xbox WAV ")]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, "PS2 VAG ")]
    [InlineData(GameVersion.BFBB, Platform.Xbox, "Xbox WAV ")]
    [InlineData(GameVersion.TSSM, Platform.GameCube, "GameCube FSB3 ")]
    [InlineData(GameVersion.TSSM, Platform.PlayStation2, "PS2 VAG ")]
    [InlineData(GameVersion.TSSM, Platform.Xbox, "Xbox WAV ")]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, "GameCube FSB3 ")]
    [InlineData(GameVersion.Incredibles, Platform.PlayStation2, "PS2 VAG ")]
    [InlineData(GameVersion.Incredibles, Platform.Xbox, "Xbox WAV ")]
    [InlineData(GameVersion.ROTU, Platform.GameCube, "GameCube FSB3 ")]
    [InlineData(GameVersion.ROTU, Platform.PlayStation2, "PS2 VAG ")]
    [InlineData(GameVersion.ROTU, Platform.Xbox, "Xbox WAV ")]
    public void AssetSound_And_ImportSoundHosts_PreserveTargetGameAndFlags(
        GameVersion game,
        Platform platform,
        string expectedFileTypePrefix)
    {
        var prompts = new RecordingPromptService();
        var archive = CreateArchive(game, platform, host: new HeadlessArchiveHost(prompts: prompts));

        foreach (var assetType in new[] { AssetType.Sound, AssetType.StreamingSound })
        {
            byte[] rawSound = BuildSyntheticSoundForTarget(game, platform);
            var sound = new AssetSound($"target_{assetType}_{game}_{platform}", assetType, game, platform, rawSound);
            var expectedFlags = AssetService.AssetFlagsFromAssetType(new AssetKind(assetType), game, platform);

            Assert.Equal(game, sound.game);
            Assert.Equal(expectedFlags, sound.flags);
            Assert.StartsWith(expectedFileTypePrefix, sound.AssetInfo, StringComparison.Ordinal);
            Assert.Equal(rawSound, sound.Data);

            var importedHosts = archive.ImportSoundHosts([sound], forceOverwrite: true);
            var importedHost = Assert.Single(importedHosts);

            Assert.Empty(prompts.ShownMessages);
            Assert.Same(importedHost, archive.GetHost(sound.assetID));
            Assert.Equal(expectedFlags, importedHost.Flags);
            Assert.NotNull(importedHost.LegacyAsset);
            Assert.Equal(game, importedHost.LegacyAsset.game);
            Assert.Equal(expectedFlags, importedHost.LegacyAsset.flags);
        }
    }

    [Fact]
    public void LegacyAssetAndAssetWithDataConstructors_PreserveDefaultBfbbGameCubeGameAndFlags()
    {
        foreach (var assetType in new[] { AssetType.Sound, AssetType.StreamingSound, AssetType.BSP, AssetType.Texture })
        {
            var expectedDefaultFlags = AssetService.AssetFlagsFromAssetType(
                new AssetKind(assetType),
                GameVersion.BFBB,
                Platform.GameCube);

            var legacyAsset = new LegacyDefaultAsset($"legacy_asset_{assetType}", assetType);
            Assert.Equal(GameVersion.BFBB, legacyAsset.game);
            Assert.Equal(expectedDefaultFlags, legacyAsset.flags);

            byte[] payload = [0x10, 0x20, 0x30, 0x40];
            var legacyWithData = new AssetWithData($"legacy_data_{assetType}", assetType, payload);
            Assert.Equal(GameVersion.BFBB, legacyWithData.game);
            Assert.Equal(expectedDefaultFlags, legacyWithData.flags);
            Assert.Equal(payload, legacyWithData.Data);
        }

        byte[] customPayload = [0xAA, 0xBB, 0xCC, 0xDD];
        var targetedWithData = new AssetWithData(
            "targeted_data_sound",
            AssetType.Sound,
            GameVersion.Incredibles,
            Platform.PlayStation2,
            customPayload);
        Assert.Equal(GameVersion.Incredibles, targetedWithData.game);
        Assert.Equal(
            AssetService.AssetFlagsFromAssetType(new AssetKind(AssetType.Sound), GameVersion.Incredibles, Platform.PlayStation2),
            targetedWithData.flags);
        Assert.Equal(customPayload, targetedWithData.Data);
    }

    [Fact]
    public void ArchiveModelTransformer_ApplyBakeScaleLocal_HostOverload_ScalesEvilHopModelInfoAssetAndSkipsDuplicates()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int defaultLayer = archive.AddLayer(LayerType.Default);

        var minf = new ModelInfoAsset { Id = new AssetId(BKDRHash.Calculate("hero_minf")), Name = "hero_minf" };
        var minfHost = AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube);
        archive.AddNewAssetHost(minfHost, defaultLayer);

        var scale = new Vector3(2f, 3f, 4f);
        uint scaledId = ArchiveModelTransformer.ApplyBakeScaleLocal(archive, minfHost, scale);

        Assert.True(archive.TryGetHost(scaledId, out var scaledHost));
        Assert.True(scaledHost.IsEvilHopBacked);
        Assert.Null(scaledHost.LegacyAsset);
        Assert.True(scaledHost.TryGetEvilHopAsset(out ModelInfoAsset evilMinf));

        var scaleParam = Assert.Single(evilMinf.Parameters, p => (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
        Assert.Equal("{ 2.0, 3.0, 4.0 }", scaleParam.Value);

        int countAfterFirstBake = archive.AssetCount;

        // Re-running with the same scale returns the existing asset ID without duplicating or rescaling.
        uint duplicateId = ArchiveModelTransformer.ApplyBakeScaleLocal(archive, minfHost, scale);
        Assert.Equal(scaledId, duplicateId);
        Assert.Equal(countAfterFirstBake, archive.AssetCount);
        Assert.Equal("{ 2.0, 3.0, 4.0 }", scaleParam.Value);

        // Existing ScaleModel parameter is multiplied rather than overwritten.
        var prescaledMinf = new ModelInfoAsset { Id = new AssetId(BKDRHash.Calculate("prescaled_minf")), Name = "prescaled_minf" };
        prescaledMinf.Parameters.Add(new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = "{ 2.0, 0.5, 4.0 }"
        });
        var prescaledHost = AssetHost.FromEvilHop(prescaledMinf, GameVersion.BFBB, Platform.GameCube);
        archive.AddNewAssetHost(prescaledHost, defaultLayer);

        uint multipliedId = ArchiveModelTransformer.ApplyBakeScaleLocal(archive, prescaledHost, new Vector3(1.5f, 4f, 0.25f));
        Assert.True(archive.TryGetHost(multipliedId, out var multipliedHost));
        Assert.True(multipliedHost.IsEvilHopBacked);
        Assert.True(multipliedHost.TryGetEvilHopAsset(out ModelInfoAsset multipliedEvilMinf));

        var multipliedParam = Assert.Single(multipliedEvilMinf.Parameters, p => (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
        Assert.Equal("{ 3.0, 2.0, 1.0 }", multipliedParam.Value);
    }

    [Fact]
    public void ArchiveSubscriber_TpikGlobalEntries_AreScopedPerHostAcrossArchivesAndRemoveStaleHashes()
    {
        const uint hashA1 = 0x7A010001u;
        const uint hashA2 = 0x7A010002u;
        const uint hashA3 = 0x7A010003u;
        const uint hashB1 = 0x7A020001u;
        const uint modelA1 = 0x11110001u;
        const uint modelA1Updated = 0x11110099u;
        const uint modelA2 = 0x11110002u;
        const uint modelA3 = 0x11110003u;
        const uint modelB1 = 0x22220001u;

        AssetHost hostA = null;
        AssetHost hostB = null;
        try
        {
            var archiveA = CreateArchive(GameVersion.Incredibles, Platform.GameCube, subscriptions: true);
            int layerA = archiveA.AddLayer(LayerType.Default);

            var archiveB = CreateArchive(GameVersion.Incredibles, Platform.GameCube, subscriptions: true);
            int layerB = archiveB.AddLayer(LayerType.Default);

            var tpikA = new PickupTypesAsset
            {
                Id = new AssetId(new AssetID("MULTI_ARCHIVE_TPIK_A")),
                Name = "MULTI_ARCHIVE_TPIK_A"
            };
            tpikA.Entries.Add(new PickupTypesAsset.Entry { TypeHash = new AssetId(hashA1), ModelId = new AssetId(modelA1) });
            tpikA.Entries.Add(new PickupTypesAsset.Entry { TypeHash = new AssetId(hashA2), ModelId = new AssetId(modelA2) });

            hostA = AssetHost.FromEvilHop(tpikA, GameVersion.Incredibles, Platform.GameCube);
            archiveA.AddNewAssetHost(hostA, layerA);

            var tpikB = new PickupTypesAsset
            {
                Id = new AssetId(new AssetID("MULTI_ARCHIVE_TPIK_B")),
                Name = "MULTI_ARCHIVE_TPIK_B"
            };
            tpikB.Entries.Add(new PickupTypesAsset.Entry { TypeHash = new AssetId(hashB1), ModelId = new AssetId(modelB1) });

            hostB = AssetHost.FromEvilHop(tpikB, GameVersion.Incredibles, Platform.GameCube);
            archiveB.AddNewAssetHost(hostB, layerB);

            // Adding Archive B's TPIK must not clear Archive A's entries.
            Assert.True(SceneStateService.Default.TryGetPickupType(hashA1, out PickupTypeRenderEntry entryA1));
            Assert.Equal(modelA1, entryA1.ModelAssetId);
            Assert.True(SceneStateService.Default.TryGetPickupType(hashA2, out PickupTypeRenderEntry entryA2));
            Assert.Equal(modelA2, entryA2.ModelAssetId);
            Assert.True(SceneStateService.Default.TryGetPickupType(hashB1, out PickupTypeRenderEntry entryB1));
            Assert.Equal(modelB1, entryB1.ModelAssetId);

            // Mutating Archive A's TPIK removes stale hashA2, updates hashA1, adds hashA3, and preserves Archive B's hashB1.
            tpikA.Entries[0].ModelId = new AssetId(modelA1Updated);
            tpikA.Entries[1] = new PickupTypesAsset.Entry { TypeHash = new AssetId(hashA3), ModelId = new AssetId(modelA3) };
            hostA.NotifyAssetChanged(false);

            Assert.False(SceneStateService.Default.ContainsPickupTypeEntry(hashA2));
            Assert.True(SceneStateService.Default.TryGetPickupType(hashA1, out entryA1));
            Assert.Equal(modelA1Updated, entryA1.ModelAssetId);
            Assert.True(SceneStateService.Default.TryGetPickupType(hashA3, out PickupTypeRenderEntry entryA3));
            Assert.Equal(modelA3, entryA3.ModelAssetId);
            Assert.True(SceneStateService.Default.TryGetPickupType(hashB1, out entryB1));
            Assert.Equal(modelB1, entryB1.ModelAssetId);

            // Emptying Archive A's TPIK removes only Archive A's hashes and leaves Archive B's entries intact.
            tpikA.Entries.Clear();
            hostA.NotifyAssetChanged(false);

            Assert.False(SceneStateService.Default.ContainsPickupTypeEntry(hashA1));
            Assert.False(SceneStateService.Default.ContainsPickupTypeEntry(hashA3));
            Assert.True(SceneStateService.Default.TryGetPickupType(hashB1, out entryB1));
            Assert.Equal(modelB1, entryB1.ModelAssetId);

            archiveB.RemoveAsset(hostB.AssetID);
            Assert.False(SceneStateService.Default.ContainsPickupTypeEntry(hashB1));
        }
        finally
        {
            SceneStateService.Default.UnregisterPickupTypeEntries(hostA);
            SceneStateService.Default.UnregisterPickupTypeEntries(hostB);
        }
    }

    [Fact]
    public void ArchiveSubscriber_TpikHandlerReRegistration_UnsubscribesPreviousHandler()
    {
        const uint initialHash = 0x7A030001u;
        const uint leakedCheckHash = 0x7A030002u;

        AssetHost tpikHost = null;
        try
        {
            var archive = CreateArchive(GameVersion.Incredibles, Platform.GameCube);
            var session = new ArchiveSession(Platform.GameCube, GameVersion.Incredibles, DateTime.UnixEpoch, "Thu Jan 01 00:00:00 1970");
            var assetRepository = new AssetRepository(Platform.GameCube);
            var layerRepository = new LayerRepository();
            var subscriber = new ArchiveSubscriber(archive, session, assetRepository, layerRepository, HeadlessArchiveHost.Instance);
            subscriber.RegisterPreAssetsSubscriptions();

            var tpik = new PickupTypesAsset
            {
                Id = new AssetId(new AssetID("REREGISTER_TPIK")),
                Name = "REREGISTER_TPIK"
            };
            tpik.Entries.Add(new PickupTypesAsset.Entry { TypeHash = new AssetId(initialHash), ModelId = new AssetId(0x33330001u) });

            tpikHost = AssetHost.FromEvilHop(tpik, GameVersion.Incredibles, Platform.GameCube);
            assetRepository.AddHost(tpikHost);
            Assert.True(SceneStateService.Default.ContainsPickupTypeEntry(initialHash));

            // Fire HostAdded a second time for the same host without removing it first.
            assetRepository.ReplayExisting();
            Assert.True(SceneStateService.Default.ContainsPickupTypeEntry(initialHash));

            // Removing the host must unsubscribe the single active handler with no leaked previousHandler remaining.
            assetRepository.Remove(tpikHost.AssetID);
            Assert.False(SceneStateService.Default.ContainsPickupTypeEntry(initialHash));

            tpik.Entries.Add(new PickupTypesAsset.Entry { TypeHash = new AssetId(leakedCheckHash), ModelId = new AssetId(0x33330002u) });
            tpikHost.NotifyAssetChanged(false);

            Assert.False(SceneStateService.Default.ContainsPickupTypeEntry(initialHash));
            Assert.False(SceneStateService.Default.ContainsPickupTypeEntry(leakedCheckHash));
        }
        finally
        {
            SceneStateService.Default.UnregisterPickupTypeEntries(tpikHost);
        }
    }
}

[Collection("Template naming")]
public class AssetFactoryTemplateFormattingAndCursorTests : IDisposable
{
    private readonly TemplateNameCase originalTemplateCase = AssetFactory.TemplateCase;

    public void Dispose() => AssetFactory.TemplateCase = originalTemplateCase;

    [Theory]
    [InlineData(TemplateNameCase.ScreamingSnake, "SHINY_RED_01", "CHECKPOINT_TRIG_01")]
    [InlineData(TemplateNameCase.Snake, "shiny_red_01", "checkpoint_trig_01")]
    [InlineData(TemplateNameCase.Camel, "shinyRed01", "checkpointTrig01")]
    [InlineData(TemplateNameCase.Pascal, "ShinyRed01", "CheckpointTrig01")]
    [InlineData(TemplateNameCase.TitleSnake, "Shiny_Red_01", "Checkpoint_Trig_01")]
    public void GenerateTemplateHosts_RepeatedCallsAcrossAllTemplateCases_ProduceConsistentMemoizedNamesAndIds(
        TemplateNameCase templateCase,
        string expectedShinyRedName,
        string expectedCheckpointTrigName)
    {
        AssetFactory.TemplateCase = templateCase;

        for (int i = 0; i < 5; i++)
        {
            AssetHost shinyRed = Assert.Single(AssetFactory.GenerateTemplateHosts(
                GameVersion.BFBB,
                Platform.GameCube,
                _ => false,
                AssetTemplate.Shiny_Red));
            Assert.Equal(expectedShinyRedName, shinyRed.AssetName);
            Assert.Equal((uint)new AssetID(expectedShinyRedName), shinyRed.AssetID);

            List<AssetHost> checkpointHosts = AssetFactory.GenerateTemplateHosts(
                GameVersion.BFBB,
                Platform.GameCube,
                _ => false,
                AssetTemplate.Checkpoint_Set);
            AssetHost primaryTrigger = Assert.Single(checkpointHosts, h => h.AssetType == AssetType.Trigger);
            Assert.Equal(expectedCheckpointTrigName, primaryTrigger.AssetName);
            Assert.Equal((uint)new AssetID(expectedCheckpointTrigName), primaryTrigger.AssetID);
        }
    }

    [Fact]
    public void GenerateTemplateHosts_TssmCheckpointSetBatch_UsesLinearProbingForPrimaryAndChildHosts()
    {
        AssetFactory.TemplateCase = TemplateNameCase.Pascal;
        const int count = 100;
        var positions = Enumerable.Range(0, count).Select(i => new Vector3(i * 4f, 0f, 0f)).ToList();

        int existsCalls = 0;
        var coordinator = new AssetClipboardAndTemplateCoordinator(() => string.Empty, _ => { });
        TemplateHostPlacementResult result = coordinator.PrepareTemplatePlacementHostsBatch(
            AssetTemplate.Checkpoint_Set,
            positions,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.TSSM,
            Platform.GameCube,
            _ =>
            {
                existsCalls++;
                return false;
            });

        Assert.True(result.Succeeded);
        // Each TSSM Checkpoint_Set creates: 1 shared CHECKPOINT_DISP (first call only) + 5 hosts per placement
        // (trigger, pointer, script, sfx, simp). All IDs must be unique and probes must stay linear in K.
        Assert.Equal(1 + count * 5, result.Hosts.Count);
        Assert.Equal(result.Hosts.Count, result.Hosts.Select(h => h.AssetID).Distinct().Count());
        // With cursor threading, probes per placement are O(1) (~15 per placement) instead of O(K^2) (~15,000+).
        Assert.True(existsCalls <= 20 * count, $"Expected linear exists probes (<= {20 * count}) for K={count}, got {existsCalls}.");
    }
}
