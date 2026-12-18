using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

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
        IArchiveHost host = null) =>
        new(
            platform,
            game,
            DateTime.UnixEpoch,
            "Thu Jan 01 00:00:00 1970",
            autoLayers,
            addDefaultAssets,
            subscriptions: false,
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

    [Fact]
    public void GenerateDefaultAssets_N100F_GameCube_StampsUpperFlagBitOnEmptyBspAndAllDefaultAssets()
    {
        const AssetFlags n100fGameCubeBit = (AssetFlags)0x80000000u;

        var (_, assetsEnumerable) = AssetFactory.GenerateDefaultAssets(GameVersion.N100F, Platform.GameCube);
        var assets = assetsEnumerable.ToList();

        Assert.NotEmpty(assets);

        var emptyBsp = Assert.Single(assets, a => a.assetName == "empty_bsp");
        Assert.Equal(AssetType.BSP, emptyBsp.assetType);
        Assert.Equal(
            AssetService.AssetFlagsFromAssetType(emptyBsp.AssetKind, GameVersion.N100F, Platform.GameCube),
            emptyBsp.flags);
        Assert.NotEqual(AssetFlags.None, emptyBsp.flags & n100fGameCubeBit);

        foreach (var asset in assets)
        {
            Assert.Equal(
                AssetService.AssetFlagsFromAssetType(asset.AssetKind, GameVersion.N100F, Platform.GameCube),
                asset.flags);
        }
    }

    [Theory]
    [InlineData(GameVersion.N100F, Platform.GameCube)]
    [InlineData(GameVersion.N100F, Platform.PlayStation2)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.BFBB, Platform.Xbox)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube)]
    [InlineData(GameVersion.Incredibles, Platform.PlayStation2)]
    public void GenerateDefaultAssets_And_GenerateTemplate_StampTargetGameAndPlatformFlags(
        GameVersion game,
        Platform platform)
    {
        var (_, defaultAssets) = AssetFactory.GenerateDefaultAssets(game, platform);
        foreach (var asset in defaultAssets)
        {
            Assert.Equal(
                AssetService.AssetFlagsFromAssetType(asset.AssetKind, game, platform),
                asset.flags);
        }

        var generatedTemplates = new[]
        {
            AssetFactory.GenerateTemplate(game, platform, _ => false, AssetTemplate.Simple_Object, "test_simp", Vector3.Zero, true)[0],
            AssetFactory.GenerateTemplate(game, platform, _ => false, AssetTemplate.Group, "test_grup", Vector3.Zero, true)[0],
            AssetFactory.GenerateTemplate(game, platform, _ => false, AssetTemplate.Counter, "test_cntr", Vector3.Zero, true)[0],
        };

        foreach (var asset in generatedTemplates)
        {
            Assert.Equal(
                AssetService.AssetFlagsFromAssetType(asset.AssetKind, game, platform),
                asset.flags);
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

        var counter = (AssetCNTR)AssetFactory.GenerateTemplate(
            GameVersion.BFBB,
            Platform.GameCube,
            archive.ContainsAsset,
            AssetTemplate.Counter,
            "promoted_counter",
            Vector3.Zero,
            true)[0];

        Asset returned = archive.AddNewAsset(counter, defaultLayer);

        Assert.Same(counter, returned);
        Assert.True(archive.TryGetHost(counter.assetID, out var storedHost));
        Assert.True(storedHost.IsEvilHopBacked);
        Assert.Equal(counter.assetID, storedHost.AssetID);
        Assert.Equal(AssetType.Counter, storedHost.AssetType);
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
    }

    [Fact]
    public void ExecuteTextureImport_WithArchiveImportAssetHosts_PreservesEvilHopBackedHosts()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        archive.AddLayer(LayerType.Default);

        // Use an opted-in EvilHop asset record to verify ExecuteTextureImport + ImportAssetHosts
        // retains EvilHop-backed hosts without dropping them like legacy ImportAssets would.
        var envAsset = (AssetENV)AssetFactory.GenerateTemplate(
            GameVersion.BFBB,
            Platform.GameCube,
            archive.ContainsAsset,
            AssetTemplate.Environment,
            "imported_env_test",
            Vector3.Zero,
            true)[0];
        var record = AssetService.BuildAssetRecord(envAsset, Platform.GameCube);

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
        Assert.Equal(envAsset.assetID, host.AssetID);
        Assert.Same(host, archive.GetHost(envAsset.assetID));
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
}
