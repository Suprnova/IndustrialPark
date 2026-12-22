using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Enums;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class ArchiveHostInjectionTests
{
    [Fact]
    public void OpenHipContainingJspInfoWithSubscriptionsFalseDoesNotRequireRendererOrTextureManager()
    {
        var previousRenderer = Program.Renderer;
        var previousTextureManager = Program.TextureManager;
        var tempFile = Path.Combine(Path.GetTempPath(), $"ip_jsp_info_test_{Guid.NewGuid():N}.hip");

        try
        {
            Program.Renderer = null;
            Program.TextureManager = null;

            var source = new Archive(
                Platform.GameCube,
                GameVersion.BFBB,
                DateTime.UnixEpoch,
                "1970-01-01",
                autoLayers: false,
                addDefaultAssets: false,
                subscriptions: false,
                host: HeadlessArchiveHost.Instance);

            var jspInfoLayer = source.AddLayer(LayerType.JSPInfo);
            var jspInfo = new AssetJSP_INFO("TEST_JSP_INFO", GameVersion.BFBB, Platform.GameCube)
            {
                JSP_AssetIDs = []
            };
            source.AddNewAsset(jspInfo, jspInfoLayer);
            source.Save(tempFile);

            var openResult = Archive.Open(tempFile, new ArchiveOpenOptions
            {
                Subscriptions = false,
                KnownPlatform = Platform.GameCube,
                ResolveUnknownGame = _ => GameVersion.BFBB
            });

            Assert.NotNull(openResult.Archive);
            Assert.Contains(openResult.Archive.Assets, a => a is AssetJSP_INFO && a.assetName == "TEST_JSP_INFO");
            Assert.Null(Program.Renderer);
            Assert.Null(Program.TextureManager);
        }
        finally
        {
            Program.Renderer = previousRenderer;
            Program.TextureManager = previousTextureManager;
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public void ArchiveImportAssetsReportsErrorsThroughInjectedPromptService()
    {
        var prompts = new RecordingPromptService();
        var host = new HeadlessArchiveHost(prompts: prompts);
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "1970-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: host);

        var layerIndex = archive.AddLayer(LayerType.SRAM);
        var validSound = new AssetSound("VALID_SFX", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, CreateTestPs2VagData(bigEndianHeader: true));
        var validRecord = AssetService.BuildAssetRecord(validSound, Platform.PlayStation2);

        var imported = archive.ImportAssetHosts([validRecord], layerIndex, overwrite: true);
        Assert.Single(imported);
        Assert.Empty(prompts.Messages);

        // A truncated PS2 sound fails in SoundManager.AddToSoundInfo and reports via Host.Prompts.ShowMessage.
        var badRecord = validRecord with
        {
            AssetName = "BAD_IMPORT_SFX",
            AssetID = AssetRecord.BKDRHash("BAD_IMPORT_SFX"),
            Data = [1, 2]
        };
        var failed = archive.ImportAssetHosts([badRecord], layerIndex, overwrite: true);
        Assert.Empty(failed);
        Assert.Single(prompts.Messages);
        Assert.Contains("Unable to import asset", prompts.Messages[0].Message);
    }

    [Fact]
    public void ArchiveAddMultipleAssetsPromptsForCrossGameJspInfoConversion()
    {
        var prompts = new RecordingPromptService(confirmResult: true);
        var host = new HeadlessArchiveHost(prompts: prompts);
        var targetArchive = new Archive(
            Platform.GameCube,
            GameVersion.Incredibles,
            DateTime.UnixEpoch,
            "1970-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: host);

        var layerIndex = targetArchive.AddLayer(LayerType.JSPInfo);
        var bfbbJspInfo = new AssetJSP_INFO("CROSS_GAME_JSP_INFO", GameVersion.BFBB, Platform.GameCube)
        {
            JSP_AssetIDs = [0x12345678]
        };

        var added = targetArchive.AddMultipleAssets([bfbbJspInfo], layerIndex, overwrite: true);

        Assert.Single(added);
        Assert.Single(prompts.Confirmations);
        Assert.Contains("JSPINFO: Convert to Newer Format", prompts.Confirmations[0].Title);
        // Because the referenced JSP asset is missing from targetArchive, a warning message is emitted.
        Assert.Single(prompts.Messages);
        Assert.Equal("JSPINFO: Cannot find JSP assets", prompts.Messages[0].Title);
        Assert.Equal(ArchivePromptIcon.Warning, prompts.Messages[0].Icon);
    }

    [Fact]
    public void ArchiveImportSoundsUsesPromptServiceForOverwriteAndErrors()
    {
        var prompts = new RecordingPromptService(confirmResult: false);
        var host = new HeadlessArchiveHost(prompts: prompts);
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "1970-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: host);

        var vagBytes = CreateTestPs2VagData(bigEndianHeader: true);
        var sound1 = new AssetSound("TEST_SFX", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, (byte[])vagBytes.Clone());

        var firstImport = archive.ImportSounds([sound1], forceOverwrite: false).ToList();
        Assert.Single(firstImport);
        Assert.Empty(prompts.Confirmations);

        // Second import of same sound with confirmResult=false should ask and skip overwrite.
        var sound2 = new AssetSound("TEST_SFX", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, (byte[])vagBytes.Clone());
        var secondImport = archive.ImportSounds([sound2], forceOverwrite: false).ToList();
        Assert.Empty(secondImport);
        Assert.Single(prompts.Confirmations);
        Assert.Contains("already present in archive", prompts.Confirmations[0].Message);

        // Now confirmResult=true should overwrite cleanly.
        prompts.ConfirmResult = true;
        var sound3 = new AssetSound("TEST_SFX", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, (byte[])vagBytes.Clone());
        var thirdImport = archive.ImportSounds([sound3], forceOverwrite: false).ToList();
        Assert.Single(thirdImport);
    }

    [Fact]
    public void ArchiveTransformerImportHipRespectsInjectedOverwritePrompt()
    {
        var prompts = new RecordingPromptService(confirmResult: false);
        var host = new HeadlessArchiveHost(prompts: prompts);
        var targetArchive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "1970-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: host);

        var layerIndex = targetArchive.AddLayer(LayerType.Default);
        var existing = new AssetMVPT("SHARED_MVPT", new Vector3(1f, 2f, 3f), GameVersion.BFBB, AssetTemplate.MovePoint);
        targetArchive.AddNewAsset(existing, layerIndex);

        var incomingRecord = AssetService.BuildAssetRecord(
            new AssetMVPT("SHARED_MVPT", new Vector3(9f, 9f, 9f), GameVersion.BFBB, AssetTemplate.MovePoint),
            Platform.GameCube);

        var container = new ArchiveContainer(
            game: GameVersion.BFBB,
            platform: Platform.GameCube,
            package: new ArchivePackageMetadata(),
            assets: [incomingRecord],
            layers:
            [
                new ArchiveLayerEntry
                {
                    Type = LayerType.Default,
                    AssetIds = [incomingRecord.AssetID]
                }
            ]);

        // Declining overwrite keeps the original asset.
        var importedDeclined = targetArchive.Transformer.ImportHip(container, forceOverwrite: false).ToList();
        Assert.Empty(importedDeclined);
        Assert.Single(prompts.Confirmations);
        Assert.Equal(1f, Assert.IsType<EvilHop.Assets.MovePointAsset>(targetArchive.GetHost(existing.assetID).EvilHopAsset).Position.X);

        // Accepting overwrite replaces the asset.
        prompts.ConfirmResult = true;
        container.Layers[0].AssetIds.Add(incomingRecord.AssetID);
        var importedAccepted = targetArchive.Transformer.ImportHip(container, forceOverwrite: false).ToList();
        Assert.Single(importedAccepted);
        Assert.Equal(9f, Assert.IsType<EvilHop.Assets.MovePointAsset>(targetArchive.GetHost(existing.assetID).EvilHopAsset).Position.X);
    }

    [Fact]
    public void ArchiveModelTransformerApplyBakeScaleUsesInjectedWorkspaceAndPrompts()
    {
        var prompts = new RecordingPromptService();
        var workspace = new FakeWorkspaceHost();
        var host = new HeadlessArchiveHost(prompts: prompts, workspace: workspace);

        // 1) Identity scale (1, 1, 1) reports via prompt and returns original ID.
        var identityId = ArchiveModelTransformer.ApplyBakeScale("TEST_ASSET", 0xAABBCCDD, Vector3.One, host);
        Assert.Equal(0xAABBCCDDu, identityId);
        Assert.Single(prompts.Messages);
        Assert.Contains("(1, 1, 1)", prompts.Messages[0].Message);

        // 2) Missing model in open archives reports via prompt and returns original ID.
        prompts.Messages.Clear();
        var missingId = ArchiveModelTransformer.ApplyBakeScale("TEST_ASSET", 0xAABBCCDD, new Vector3(2f, 2f, 2f), host);
        Assert.Equal(0xAABBCCDDu, missingId);
        Assert.Single(prompts.Messages);
        Assert.Contains("not found in open archives", prompts.Messages[0].Message);

        // 3) Duplicate model across two open archives reports via prompt and returns original ID.
        prompts.Messages.Clear();
        var archive1 = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UnixEpoch, "1970-01-01", false, false, false, host);
        var archive2 = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UnixEpoch, "1970-01-01", false, false, false, host);
        var layer1 = archive1.AddLayer(LayerType.Default);
        var layer2 = archive2.AddLayer(LayerType.Default);
        var model1 = new AssetMODL("DUP_MODEL", []);
        var model2 = new AssetMODL("DUP_MODEL", []);
        archive1.AddNewAsset(model1, layer1);
        archive2.AddNewAsset(model2, layer2);
        workspace.Archives.Add(archive1);
        workspace.Archives.Add(archive2);

        var dupId = ArchiveModelTransformer.ApplyBakeScale("TEST_ASSET", model1.assetID, new Vector3(2f, 2f, 2f), host);
        Assert.Equal(model1.assetID, dupId);
        Assert.Single(prompts.Messages);
        Assert.Contains("found in more than one open archive", prompts.Messages[0].Message);
    }

    [Fact]
    public void SoundManagerAddToSoundInfoConvertsPs2VagHeaderHeadlessly()
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "1970-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

        var sramLayer = archive.AddLayer(LayerType.SRAM);
        var vagData = CreateTestPs2VagData(bigEndianHeader: true);
        var sound = new AssetSound("PS2_VAG_TEST", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, vagData);
        archive.AddNewAsset(sound, sramLayer);

        archive.SoundManager.AddToSoundInfo(sound);

        var sndiHost = Assert.Single(archive.Hosts, h => h.AssetType == AssetType.SoundInfo);
        Assert.IsType<EvilHop.Assets.SoundInfoAsset>(sndiHost.EvilHopAsset);
        Assert.True(sndiHost.HasReference(sound.assetID));
        Assert.Equal(32, sound.Data.Length); // 16 null padding bytes + 16 payload bytes
    }

    [Fact]
    public void TextureConverterEnableTextureForDisplayRoutesToInjectedSinkAndPrompts()
    {
        var sink = new RecordingDisplaySink();
        var prompts = new RecordingPromptService();

        var validTexData = ReadFileMethods.ExportRenderWareFile(
            new TextureDictionary_0016(new TextureNative_0015
            {
                textureNativeStruct = new TextureNativeStruct_0001
                {
                    platformType = TexturePlatformID.PCD3D8,
                    textureName = "GOOD_TEX",
                    alphaName = "",
                    width = 1,
                    height = 1,
                    bitDepth = 32,
                    mipMapCount = 1,
                    type = 4,
                    rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                    mipMaps = [new MipMapEntry(4, [1, 2, 3, 255])]
                },
                textureNativeExtension = new Extension_0003()
            }),
            new RWVersion(3, 5, 0, 0));

        var goodTexture = new AssetRWTX("GOOD_TEX.RW3", validTexData);

        var badTexture = (AssetRWTX)RuntimeHelpers.GetUninitializedObject(typeof(AssetRWTX));
        badTexture.assetName = "BAD_TEX";

        TextureConverter.SetupTextureDisplay([goodTexture, badTexture], sink, prompts);

        Assert.Equal(1, sink.BeginCount);
        Assert.Equal(1, sink.EndCount);
        Assert.Equal(["GOOD_TEX"], sink.AddedTextures);
        Assert.Single(prompts.Messages);
        Assert.Contains("Unable to add BAD_TEX to texture display", prompts.Messages[0].Message);
    }

    [Fact]
    public void PureHelpersFormatSizeConvertVagEndiannessAndBuildTemplateTree()
    {
        Assert.Equal("512 B", ArchiveSizeFormatter.FormatSize(512));
        Assert.Equal("1024 B", ArchiveSizeFormatter.FormatSize(1024));
        Assert.Equal("2 KiB", ArchiveSizeFormatter.FormatSize(2048));

        var vag = CreateTestPs2VagData(bigEndianHeader: true);
        VagUtility.VagHeaderToLittleEndian(ref vag);
        Assert.Equal(3, BitConverter.ToInt32(vag, 4));
        Assert.Equal(0x100, BitConverter.ToInt32(vag, 12));
        Assert.Equal(22050, BitConverter.ToInt32(vag, 16));

        var editorTree = AssetFactoryService.GetTemplateMenuTree(pasteClipboard: false);
        var contextTree = AssetFactoryService.GetTemplateMenuTree(pasteClipboard: true);
        Assert.NotEmpty(editorTree);
        Assert.True(contextTree.Count > editorTree.Count);
    }

    private static byte[] CreateTestPs2VagData(bool bigEndianHeader)
    {
        // 48-byte VAG header + 16-byte sample block
        var data = new byte[48 + 16];
        data[0] = (byte)'V';
        data[1] = (byte)'A';
        data[2] = (byte)'G';
        data[3] = (byte)'p';

        void WriteInt(int offset, int value)
        {
            var bytes = BitConverter.GetBytes(value);
            if (bigEndianHeader)
                Array.Reverse(bytes);
            Buffer.BlockCopy(bytes, 0, data, offset, 4);
        }

        WriteInt(4, 3);       // version = 3 (> 32 when read as little-endian if big-endian)
        WriteInt(12, 0x100);  // data size
        WriteInt(16, 22050);  // sample rate

        // Non-zero sample payload so padding logic exercises cleanly
        for (int i = 48; i < data.Length; i++)
            data[i] = 0x11;

        return data;
    }

    private sealed class RecordingPromptService(bool confirmResult = false) : IArchivePromptService
    {
        public bool ConfirmResult { get; set; } = confirmResult;
        public List<ArchivePromptMessage> Messages { get; } = [];
        public List<ArchivePromptMessage> Confirmations { get; } = [];

        public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None) =>
            Messages.Add(new ArchivePromptMessage(message, title, icon));

        public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question)
        {
            Confirmations.Add(new ArchivePromptMessage(message, title, icon));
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

    private sealed class FakeWorkspaceHost : IArchiveWorkspaceHost
    {
        public List<Archive> Archives { get; } = [];
        public IEnumerable<Archive> OpenArchives => Archives;
        public Archive FindArchiveContainingAsset(uint assetID) => Archives.FirstOrDefault(a => a.ContainsAsset(assetID));
        public Archive FindArchiveContainingAsset(Asset asset) => Archives.FirstOrDefault(a => a.Assets.Contains(asset));
        public void CloseAssetEditor(Asset asset) { }
        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    private sealed class RecordingDisplaySink : IArchiveDisplaySink
    {
        public int BeginCount { get; private set; }
        public int EndCount { get; private set; }
        public List<string> AddedTextures { get; } = [];

        public void BeginTextureUpdates() => BeginCount++;
        public void EndTextureUpdates() => EndCount++;
        public void AddTextureMipmaps(string textureName, TextureNativeStruct_0001 textureNativeStruct, int width, int height, byte[][] mipmaps) =>
            AddedTextures.Add(textureName);
        public void AddToJspNodeInfos(uint jspAssetID, xJSPNodeInfo[] nodeInfo) { }
        public void RegisterArchiveSubscriptions(Archive archive) { }
    }
}
