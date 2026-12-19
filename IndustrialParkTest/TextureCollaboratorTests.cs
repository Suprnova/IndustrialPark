using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using RwColor = RenderWareFile.Color;

namespace IndustrialParkTest;

public class TextureCollaboratorTests
{
    private static readonly RWVersion Rw3500 = new(3, 5, 0, 0);

    private sealed class FakeExternalTxdConverter : IExternalTxdConverter
    {
        public string TxdGenFolder => string.Empty;
        public string TempGcTxdsDir => string.Empty;
        public string TempPcTxdsDir => string.Empty;
        public string PathToGcTxd => string.Empty;
        public string PathToPcTxd => string.Empty;

        public List<(bool Compress, bool Mipmaps, string CustomOutput, bool InputIsPcDir, int ByteLength)> Calls { get; } = [];
        public Func<byte[], byte[]> Transform { get; set; } = bytes => bytes;

        public void Convert(bool compress = false, bool generateMipmaps = false, string customOutput = null, int waitMilliseconds = 300000) { }
        public void Decode() { }
        public Task ConvertAsync(bool compress = false, bool generateMipmaps = false, string customOutput = null, int waitMilliseconds = 300000, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DecodeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Initialize() { }
        public void Close() { }
        public void CheckProcessState() { }

        public byte[] ConvertTxdBytes(byte[] inputTxd, bool compress, bool generateMipmaps, string customOutput, bool inputIsPcDir, int waitMilliseconds = 300000)
        {
            Calls.Add((compress, generateMipmaps, customOutput, inputIsPcDir, inputTxd?.Length ?? 0));
            return Transform(inputTxd);
        }

        public Task<byte[]> ConvertTxdBytesAsync(byte[] inputTxd, bool compress, bool generateMipmaps, string customOutput, bool inputIsPcDir, int waitMilliseconds = 300000, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add((compress, generateMipmaps, customOutput, inputIsPcDir, inputTxd?.Length ?? 0));
            return Task.FromResult(Transform(inputTxd));
        }
    }

    private sealed class RecordingDisplaySink : IArchiveDisplaySink
    {
        public int BeginCount { get; private set; }
        public int EndCount { get; private set; }
        public List<(string Name, int Width, int Height, int MipCount)> Uploaded { get; } = [];

        public void BeginTextureUpdates() => BeginCount++;
        public void EndTextureUpdates() => EndCount++;
        public void AddTextureMipmaps(string textureName, TextureNativeStruct_0001 textureNativeStruct, int width, int height, byte[][] mipmaps)
            => Uploaded.Add((textureName, width, height, mipmaps?.Length ?? 0));
        public void AddToJspNodeInfos(uint jspAssetID, xJSPNodeInfo[] nodeInfo) { }
        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    private sealed class RecordingPromptService : IArchivePromptService
    {
        public List<(string Message, string Title, ArchivePromptIcon Icon)> Messages { get; } = [];

        public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None)
            => Messages.Add((message, title, icon));
        public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question) => true;
        public ArchiveHeaderEditResult? PromptEditArchiveHeader(Platform currentPlatform, GameVersion currentGame, int currentCreatedDate, string currentCreatedDateString) => null;
        public byte[] PromptChangeRenderWareVersion(string assetName, byte[] data, ref RWVersion? targetVersion, ref bool rememberForAll) => data;
    }

    private static TextureNative_0015 CreatePcTexture(string name, int width = 4, int height = 4, byte seed = 10)
    {
        byte[] data = new byte[width * height * 4];
        for (int i = 0; i < data.Length; i += 4)
        {
            data[i] = (byte)((seed + i) & 0xFF);
            data[i + 1] = (byte)((seed + i + 1) & 0xFF);
            data[i + 2] = (byte)((seed + i + 2) & 0xFF);
            data[i + 3] = 255;
        }

        var native = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.PCD3D8,
                filterMode = TextureFilterMode.FILTERLINEAR,
                addressModeU = TextureAddressMode.TEXTUREADDRESSWRAP,
                addressModeV = TextureAddressMode.TEXTUREADDRESSWRAP,
                textureName = name,
                alphaName = string.Empty,
                rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                hasAlpha = true,
                d3dFormat = 1u,
                width = (short)width,
                height = (short)height,
                bitDepth = 32,
                mipMapCount = 1,
                type = 4,
                compression = 0,
                mipMaps = [new MipMapEntry(data.Length, data)]
            },
            textureNativeExtension = new Extension_0003()
        };

        byte[] txdBytes = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(native), Rw3500);
        var dict = Assert.IsType<TextureDictionary_0016>(Assert.Single(ReadFileMethods.ReadRenderWareFile(txdBytes)));
        return Assert.Single(dict.textureNativeList);
    }

    private static AssetRWTX CreateRwtxAsset(string assetName, TextureNative_0015 native)
    {
        byte[] data = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(native), Rw3500);
        return new AssetRWTX(assetName, data);
    }

    private static string CreateTempPng(int width, int height)
    {
        string shortName = "t" + Guid.NewGuid().ToString("N")[..8];
        string path = Path.Combine(Path.GetTempPath(), $"{shortName}.png");
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                bmp.SetPixel(x, y, System.Drawing.Color.FromArgb(255, (x * 40) & 255, (y * 50) & 255, 128));
        bmp.Save(path, ImageFormat.Png);
        return path;
    }

    [Fact]
    public void RenderWareTextureVersionHelper_ReturnsExpectedVersionsAndFixesScooby()
    {
        Assert.Equal(new RWVersion(3, 4, 0, 3), RenderWareTextureVersionHelper.GetTextureVersion(GameVersion.BFBB, Platform.GameCube));
        Assert.Equal(new RWVersion(3, 5, 0, 0), RenderWareTextureVersionHelper.GetTextureVersion(GameVersion.Incredibles, Platform.PlayStation2));
        Assert.Equal(new RWVersion(3, 1, 0, 0), RenderWareTextureVersionHelper.GetTextureVersion(GameVersion.N100F, Platform.PlayStation2));
        Assert.Equal("Gamecube", RenderWareTextureVersionHelper.GetTargetPlatformName(Platform.GameCube));

        byte[] data = new byte[0x90];
        RenderWareTextureVersionHelper.FixTextureForScooby(ref data);
        for (int j = 0x6D; j < 0x8C; j++)
            Assert.Equal(0xCD, data[j]);
        Assert.Equal(0x00, data[0x6C]);
        Assert.Equal(0x00, data[0x8C]);
    }

    [Fact]
    public async Task BitmapToRwtxImporter_SyncAndAsyncProduceIdenticalRecords_AndApplyTransFix()
    {
        string pngPath = CreateTempPng(4, 4);
        try
        {
            var fakeConverter = new FakeExternalTxdConverter();
            var importer = new BitmapToRwtxImporter(fakeConverter);

            var syncRecords = importer.CreateFromBitmaps(
                GameVersion.BFBB,
                Platform.GameCube,
                [pngPath],
                appendRW3: true,
                flip: false,
                mipmaps: false,
                compress: true,
                transFix: true);

            var progressReports = new List<OperationProgress>();
            var progress = new Progress<OperationProgress>(p => progressReports.Add(p));

            var asyncRecords = await importer.CreateFromBitmapsAsync(
                GameVersion.BFBB,
                Platform.GameCube,
                [pngPath],
                appendRW3: true,
                flip: false,
                mipmaps: false,
                compress: true,
                transFix: true,
                progress: progress,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Single(syncRecords);
            Assert.Single(asyncRecords);
            Assert.Equal(syncRecords[0].AssetName, asyncRecords[0].AssetName);
            Assert.EndsWith(".RW3", syncRecords[0].AssetName);
            Assert.Equal(syncRecords[0].Data, asyncRecords[0].Data);

            // transFix forces compress=false and sets byte 0x9B = 0x01 for GameCube.
            Assert.Equal(2, fakeConverter.Calls.Count);
            Assert.All(fakeConverter.Calls, call =>
            {
                Assert.False(call.Compress);
                Assert.True(call.InputIsPcDir);
                Assert.Contains("Gamecube", call.CustomOutput);
            });
            Assert.True(syncRecords[0].Data.Length > 0x9B);
            Assert.Equal(0x01, syncRecords[0].Data[0x9B]);
        }
        finally
        {
            if (File.Exists(pngPath))
                File.Delete(pngPath);
        }
    }

    [Fact]
    public async Task BitmapToRwtxImporter_RespectsCancellationToken()
    {
        string pngPath = CreateTempPng(4, 4);
        try
        {
            var importer = new BitmapToRwtxImporter(new FakeExternalTxdConverter());
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                importer.CreateFromBitmapsAsync(
                    GameVersion.BFBB,
                    Platform.GameCube,
                    [pngPath],
                    appendRW3: false,
                    flip: false,
                    mipmaps: false,
                    compress: false,
                    transFix: false,
                    cancellationToken: cts.Token));
        }
        finally
        {
            if (File.Exists(pngPath))
                File.Delete(pngPath);
        }
    }

    [Fact]
    public void TextureBitmapDecoder_DecodesNativePcTextureWithoutCallingExternalConverter()
    {
        var fakeConverter = new FakeExternalTxdConverter();
        var decoder = new TextureBitmapDecoder(fakeConverter);
        var native = CreatePcTexture("DIRECT_TEX", 4, 4);

        using Bitmap bmp = decoder.GetTextureAsBitmap(native);
        Assert.Equal(4, bmp.Width);
        Assert.Equal(4, bmp.Height);
        Assert.Empty(fakeConverter.Calls);
    }

    [Fact]
    public void TextureDisplayService_PreDecodesAndUploadsToInjectedSink()
    {
        var decoder = new TextureBitmapDecoder(new FakeExternalTxdConverter());
        var displayService = new TextureDisplayService(decoder);
        var sink = new RecordingDisplaySink();
        var prompts = new RecordingPromptService();

        var rwtx = CreateRwtxAsset("MY_TEX.RW3", CreatePcTexture("MY_TEX", 4, 4));
        var batch = displayService.PreDecodeTexturesForDisplay([rwtx], TestContext.Current.CancellationToken);

        Assert.Single(batch.Textures);
        Assert.Empty(batch.Errors);
        Assert.Equal("MY_TEX", batch.Textures[0].TextureName);

        displayService.UploadPreDecodedTextures(batch, sink);
        batch.ReleaseBuffers();
        Assert.Equal(1, sink.BeginCount);
        Assert.Equal(1, sink.EndCount);
        Assert.Single(sink.Uploaded);
        Assert.Equal("MY_TEX", sink.Uploaded[0].Name);
        Assert.Empty(prompts.Messages);
    }

    [Fact]
    public void TextureTxdArchiveService_ExportsAndReimportsTxdRoundTrip()
    {
        string txdPath = Path.Combine(Path.GetTempPath(), $"ip_txd_test_{Guid.NewGuid():N}.txd");
        try
        {
            var service = new TextureTxdArchiveService();
            var prompts = new RecordingPromptService();
            var rwtxA = CreateRwtxAsset("B_TEX.RW3", CreatePcTexture("B_TEX", 4, 4, seed: 20));
            var rwtxB = CreateRwtxAsset("A_TEX", CreatePcTexture("A_TEX", 4, 4, seed: 40));

            service.ExportTxd([rwtxA, rwtxB], txdPath, prompts);
            Assert.True(File.Exists(txdPath));
            Assert.Empty(prompts.Messages);

            List<AssetRWTX> imported = service.ImportTxd(txdPath, GameVersion.BFBB);
            Assert.Equal(2, imported.Count);
            Assert.Equal("A_TEX", imported[0].assetName);
            Assert.Equal("B_TEX.RW3", imported[1].assetName);
        }
        finally
        {
            if (File.Exists(txdPath))
                File.Delete(txdPath);
        }
    }

    [Fact]
    public void TexturePngBatchExporter_CapturesSnapshotAndWritesPngFiles()
    {
        string outDir = Path.Combine(Path.GetTempPath(), $"ip_png_out_{Guid.NewGuid():N}");
        Directory.CreateDirectory(outDir);
        try
        {
            var decoder = new TextureBitmapDecoder(new FakeExternalTxdConverter());
            var exporter = new TexturePngBatchExporter(decoder);
            var rwtx = CreateRwtxAsset("EXPORT_TEX", CreatePcTexture("EXPORT_TEX", 4, 4));

            var snapshot = exporter.CapturePngExportSnapshot([rwtx]);
            Assert.Equal(1, snapshot.Count);
            Assert.Empty(snapshot.Warnings);

            exporter.ExportTexturesAsPng(snapshot, outDir, progress: null, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(File.Exists(Path.Combine(outDir, "EXPORT_TEX.png")));
        }
        finally
        {
            if (Directory.Exists(outDir))
                Directory.Delete(outDir, recursive: true);
        }
    }
}
