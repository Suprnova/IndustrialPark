using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.AssetEditors;

public class TextureEditorCoordinatorTests
{
    private sealed class FakeProgressHost : IAsyncProgressHost
    {
        public bool IsDisposed { get; set; }
        public void SetEnabled(bool enabled) { }
    }

    private sealed class FakeTextureAssetSource : ITextureEditorAssetSource
    {
        public string AssetName { get; set; } = "fake_tex.RW3";
        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public Endianness Endianness { get; set; } = Endianness.Big;
        public TextureNative_0015 Native { get; set; }
        public byte[] SerializedBytes { get; set; } = [0x10, 0x20, 0x30, 0x40];
        public Endianness? LastSerializeEndianness { get; private set; }
        public byte[] LastReplacedDictionary { get; private set; }

        public byte[] Serialize(Endianness endianness)
        {
            LastSerializeEndianness = endianness;
            return SerializedBytes;
        }

        public void ReplaceDictionary(byte[] data)
        {
            LastReplacedDictionary = data;
        }
    }

    [Fact]
    public async Task CaptureTextureNativeSnapshot_IsolatesBackgroundPreviewFromPostCaptureMutation()
    {
        Assert.Null(TextureEditorCoordinator.CaptureTextureNativeSnapshot(null));

        byte[] originalPixels = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150, 160];
        var liveTexture = CreatePcRgbaTexture("live_tex", 2, 2, (byte[])originalPixels.Clone());
        byte[] expectedFingerprint = TextureEditorCoordinator.ComputeTexturePixelFingerprint(liveTexture);

        TextureNative_0015 snapshot = TextureEditorCoordinator.CaptureTextureNativeSnapshot(liveTexture);
        Assert.NotNull(snapshot);
        Assert.NotSame(liveTexture, snapshot);

        // Mutate live texture aggressively after UI-thread snapshot capture.
        Array.Fill(liveTexture.textureNativeStruct.mipMaps[0].data, (byte)0xFF);
        liveTexture.textureNativeStruct.textureName = "mutated_tex";
        liveTexture.textureNativeStruct.width = 8;
        liveTexture.textureNativeStruct.height = 8;

        byte[] observedDecodedPixels = null;
        TexturePreviewDecodeResult result = await TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
            snapshot,
            hasExistingBitmap: false,
            previousFingerprint: null,
            decodeAsync: (tex, _) =>
            {
                observedDecodedPixels = (byte[])tex.textureNativeStruct.mipMaps[0].data.Clone();
                return Task.FromResult<Bitmap>(null);
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.SkippedDecode);
        Assert.Equal(expectedFingerprint, result.Fingerprint);
        Assert.NotEqual(TextureEditorCoordinator.ComputeTexturePixelFingerprint(liveTexture), result.Fingerprint);
        Assert.Equal(originalPixels, observedDecodedPixels);
        Assert.Equal((short)2, snapshot.textureNativeStruct.width);
        Assert.Equal((short)2, snapshot.textureNativeStruct.height);
        Assert.Equal("live_tex", snapshot.textureNativeStruct.textureName);
    }

    [Fact]
    public async Task EvaluateAndDecodePreviewAsync_ValidatesArgumentsAndHonorsCancellation()
    {
        var tex = CreatePcRgbaTexture("cancel_tex", 1, 1, [1, 2, 3, 4]);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
                tex,
                hasExistingBitmap: false,
                previousFingerprint: null,
                decodeAsync: null,
                cancellationToken: TestContext.Current.CancellationToken));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        int decodeCalls = 0;
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
                tex,
                hasExistingBitmap: false,
                previousFingerprint: null,
                decodeAsync: (_, _) =>
                {
                    decodeCalls++;
                    return Task.FromResult<Bitmap>(null);
                },
                cancellationToken: cts.Token));

        Assert.Equal(0, decodeCalls);
    }

    [Fact]
    public void ComputeTexturePixelFingerprint_NullNative_ReturnsDeterministicSha256()
    {
        byte[] fp1 = TextureEditorCoordinator.ComputeTexturePixelFingerprint(null);
        byte[] fp2 = TextureEditorCoordinator.ComputeTexturePixelFingerprint(null);

        Assert.Equal(32, fp1.Length);
        Assert.Equal(fp1, fp2);
    }

    [Fact]
    public void ResolveImageFormat_MapsAllSupportedExtensionsCaseInsensitively_IncludingTurkishCulture()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");

            Assert.Equal(ImageFormat.Png, TextureEditorCoordinator.ResolveImageFormat(".png"));
            Assert.Equal(ImageFormat.Png, TextureEditorCoordinator.ResolveImageFormat(".PNG"));
            Assert.Equal(ImageFormat.Bmp, TextureEditorCoordinator.ResolveImageFormat(".bmp"));
            Assert.Equal(ImageFormat.Gif, TextureEditorCoordinator.ResolveImageFormat(".GIF"));
            Assert.Equal(ImageFormat.Jpeg, TextureEditorCoordinator.ResolveImageFormat(".jpg"));
            Assert.Equal(ImageFormat.Jpeg, TextureEditorCoordinator.ResolveImageFormat(".JPEG"));
            Assert.Equal(ImageFormat.Tiff, TextureEditorCoordinator.ResolveImageFormat(".tiff"));
            Assert.Equal(ImageFormat.Tiff, TextureEditorCoordinator.ResolveImageFormat(".TIFF"));

            Assert.Null(TextureEditorCoordinator.ResolveImageFormat(".txd"));
            Assert.Null(TextureEditorCoordinator.ResolveImageFormat(".rwtex"));
            Assert.Null(TextureEditorCoordinator.ResolveImageFormat(".webp"));
            Assert.Null(TextureEditorCoordinator.ResolveImageFormat(""));
            Assert.Null(TextureEditorCoordinator.ResolveImageFormat(null));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void CaptureTextureExportPayload_ViaAssetSource_HandlesTxdRwtexUnsupportedAndMissingNative()
    {
        var native = CreatePcRgbaTexture("src_tex", 1, 1, [11, 22, 33, 44]);
        byte[] expectedRwtex = native.GetBytes(native.renderWareVersion);
        var source = new FakeTextureAssetSource
        {
            Native = native,
            Endianness = Endianness.Big,
            SerializedBytes = [0xAA, 0xBB, 0xCC]
        };

        byte[] txd = TextureEditorCoordinator.CaptureTextureExportPayload(source, ".TXD");
        Assert.Equal([0xAA, 0xBB, 0xCC], txd);
        Assert.Equal(Endianness.Big, source.LastSerializeEndianness);

        byte[] rwtex = TextureEditorCoordinator.CaptureTextureExportPayload(source, ".RWTEX");
        Assert.Equal(expectedRwtex, rwtex);

        Assert.Null(TextureEditorCoordinator.CaptureTextureExportPayload(source, ".png"));

        source.Native = null;
        Assert.Throws<InvalidDataException>(() =>
            TextureEditorCoordinator.CaptureTextureExportPayload(source, ".rwtex"));
    }

    [Fact]
    public async Task RunTextureExportAsync_WritesSerializedPayloadToFile()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "ip_tex_coord_txd_" + Guid.NewGuid().ToString("N") + ".txd");
        byte[] expected = [0x16, 0x00, 0x00, 0x00, 0xDE, 0xAD, 0xBE, 0xEF];
        try
        {
            using var coordinator = new AsyncProgressCoordinator(new FakeProgressHost());
            AsyncProgressResult<bool> result = await TextureEditorCoordinator.RunTextureExportAsync(
                coordinator,
                "payload_tex",
                tempFile,
                serializedPayload: expected,
                bitmapCopy: null,
                imageFormat: null,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(result.Succeeded);
            Assert.True(File.Exists(tempFile));
            Assert.Equal(expected, await File.ReadAllBytesAsync(tempFile, TestContext.Current.CancellationToken));
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task RunTextureExportAsync_WhenBitmapCopyAndSnapshotAreNull_ReportsError()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "ip_tex_coord_null_" + Guid.NewGuid().ToString("N") + ".png");
        Exception capturedError = null;

        using var coordinator = new AsyncProgressCoordinator(new FakeProgressHost());
        AsyncProgressResult<bool> result = await TextureEditorCoordinator.RunTextureExportAsync(
            coordinator,
            "missing_tex",
            tempFile,
            serializedPayload: null,
            bitmapCopy: null,
            imageFormat: ImageFormat.Png,
            nativeSnapshot: null,
            onError: ex => capturedError = ex,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.IsType<InvalidDataException>(capturedError);
        Assert.False(File.Exists(tempFile));
    }

    [Fact]
    public async Task RunTextureExportAsync_WhenBitmapCopyIsNull_InvokesOnDemandDecoderWithIsolatedSnapshot()
    {
        byte[] originalPixels = [0x12, 0x34, 0x56, 0x78];
        var liveTexture = CreatePcRgbaTexture("ondemand_null_bmp", 1, 1, (byte[])originalPixels.Clone());
        TextureNative_0015 snapshot = TextureEditorCoordinator.CaptureTextureNativeSnapshot(liveTexture);

        // Mutate live texture before background export runs.
        Array.Fill(liveTexture.textureNativeStruct.mipMaps[0].data, (byte)0x00);

        byte[] observedPixels = null;
        Exception capturedError = null;
        using var coordinator = new AsyncProgressCoordinator(new FakeProgressHost());
        AsyncProgressResult<bool> result = await TextureEditorCoordinator.RunTextureExportAsync(
            coordinator,
            "ondemand_null_bmp",
            Path.Combine(Path.GetTempPath(), "ip_tex_coord_unused_" + Guid.NewGuid().ToString("N") + ".png"),
            serializedPayload: null,
            bitmapCopy: null,
            imageFormat: ImageFormat.Png,
            nativeSnapshot: snapshot,
            decodeAsync: (tex, _) =>
            {
                observedPixels = (byte[])tex.textureNativeStruct.mipMaps[0].data.Clone();
                return Task.FromResult<Bitmap>(null);
            },
            onError: ex => capturedError = ex,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(originalPixels, observedPixels);
        Assert.False(result.Succeeded);
        Assert.IsType<InvalidDataException>(capturedError);
    }

    [Fact]
    public async Task RunTextureExportAsync_WhenBitmapCopyIsNull_DecodesFromSnapshotSavesAndDisposesBitmap()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "ip_tex_coord_ondemand_" + Guid.NewGuid().ToString("N") + ".png");
        byte[] originalPixels = [0xAA, 0xBB, 0xCC, 0xDD];
        var liveTexture = CreatePcRgbaTexture("ondemand_ok", 1, 1, (byte[])originalPixels.Clone());
        TextureNative_0015 snapshot = TextureEditorCoordinator.CaptureTextureNativeSnapshot(liveTexture);

        // Mutate live texture after snapshot capture.
        Array.Fill(liveTexture.textureNativeStruct.mipMaps[0].data, (byte)0x00);

        Bitmap decodedBitmap = null;
        byte[] observedPixels = null;
        try
        {
            using var coordinator = new AsyncProgressCoordinator(new FakeProgressHost());
            AsyncProgressResult<bool> result = await TextureEditorCoordinator.RunTextureExportAsync(
                coordinator,
                "ondemand_ok",
                tempFile,
                serializedPayload: null,
                bitmapCopy: null,
                imageFormat: ImageFormat.Png,
                nativeSnapshot: snapshot,
                decodeAsync: (tex, _) =>
                {
                    observedPixels = (byte[])tex.textureNativeStruct.mipMaps[0].data.Clone();
                    decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
                    return Task.FromResult(decodedBitmap);
                },
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(result.Succeeded);
            Assert.Equal(originalPixels, observedPixels);
            Assert.True(File.Exists(tempFile));
            Assert.NotNull(decodedBitmap);
            Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task RunTextureExportAsync_DisposesOnDemandDecodedBitmapWhenSaveFails()
    {
        string existingDirectory = Path.Combine(Path.GetTempPath(), "ip_tex_coord_dir_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(existingDirectory);
        var snapshot = TextureEditorCoordinator.CaptureTextureNativeSnapshot(
            CreatePcRgbaTexture("ondemand_err", 1, 1, [1, 2, 3, 4]));

        Bitmap decodedBitmap = null;
        Exception capturedError = null;
        try
        {
            using var coordinator = new AsyncProgressCoordinator(new FakeProgressHost());
            AsyncProgressResult<bool> result = await TextureEditorCoordinator.RunTextureExportAsync(
                coordinator,
                "ondemand_err",
                existingDirectory,
                serializedPayload: null,
                bitmapCopy: null,
                imageFormat: ImageFormat.Png,
                nativeSnapshot: snapshot,
                decodeAsync: (_, _) =>
                {
                    decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
                    return Task.FromResult(decodedBitmap);
                },
                onError: ex => capturedError = ex,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.False(result.Succeeded);
            Assert.NotNull(capturedError);
            Assert.NotNull(decodedBitmap);
            Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);
        }
        finally
        {
            if (Directory.Exists(existingDirectory))
                Directory.Delete(existingDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ImportTextureAsync_RwtexPath_WrapsInTextureDictionary_AndAppliesScoobyFixConditionally()
    {
        var native = CreatePcRgbaTexture("imported_rwtex", 1, 1, [0x11, 0x22, 0x33, 0x44]);
        byte[] rawRwtex = native.GetBytes(new RWVersion(3, 5, 0, 0));
        var reportedProgress = new List<OperationProgress>();
        var progress = new SynchronousProgress<OperationProgress>(reportedProgress.Add);

        int scoobyCalls = 0;
        byte[] nonScooby = await TextureEditorCoordinator.ImportTextureAsync(
            filePath: @"C:\textures\wall.RWTEX",
            game: GameVersion.BFBB,
            platform: Platform.GameCube,
            flip: false,
            mipmaps: false,
            compress: false,
            transFix: false,
            isScooby: false,
            progress: progress,
            cancellationToken: TestContext.Current.CancellationToken,
            readFileBytesAsync: (path, _) =>
            {
                Assert.Equal(@"C:\textures\wall.RWTEX", path);
                return Task.FromResult(rawRwtex);
            },
            fixForScooby: data =>
            {
                scoobyCalls++;
                return data;
            });

        Assert.Equal(0, scoobyCalls);
        Assert.NotEmpty(reportedProgress);
        RWSection[] sections = ReadFileMethods.ReadRenderWareFile(nonScooby);
        var dictionary = Assert.IsType<TextureDictionary_0016>(Assert.Single(sections));
        var parsedNative = Assert.Single(dictionary.textureNativeList);
        Assert.Equal("imported_rwtex", parsedNative.textureNativeStruct.textureName);
        Assert.Equal([0x11, 0x22, 0x33, 0x44], parsedNative.textureNativeStruct.mipMaps[0].data);

        byte[] scoobyMarker = [0x99, 0x88, 0x77];
        byte[] scoobyResult = await TextureEditorCoordinator.ImportTextureAsync(
            filePath: @"C:\textures\scooby_wall.rwtex",
            game: GameVersion.N100F,
            platform: Platform.GameCube,
            flip: false,
            mipmaps: false,
            compress: false,
            transFix: false,
            isScooby: true,
            cancellationToken: TestContext.Current.CancellationToken,
            readFileBytesAsync: (_, _) => Task.FromResult(rawRwtex),
            fixForScooby: data =>
            {
                scoobyCalls++;
                Assert.NotNull(data);
                Assert.NotEmpty(data);
                return scoobyMarker;
            });

        Assert.Equal(1, scoobyCalls);
        Assert.Equal(scoobyMarker, scoobyResult);
    }

    [Fact]
    public async Task ImportTextureAsync_BitmapPath_ForwardsOptionsAndAppliesScoobyFix()
    {
        GameVersion observedGame = default;
        Platform observedPlatform = default;
        string observedPath = null;
        bool observedFlip = false;
        bool observedMipmaps = false;
        bool observedCompress = false;
        bool observedTransFix = false;
        int scoobyCalls = 0;

        byte[] convertedBytes = [0x01, 0x02, 0x03];
        byte[] fixedBytes = [0x01, 0x02, 0x03, 0xFF];

        byte[] result = await TextureEditorCoordinator.ImportTextureAsync(
            filePath: @"C:\textures\hero.png",
            game: GameVersion.N100F,
            platform: Platform.PlayStation2,
            flip: true,
            mipmaps: true,
            compress: false,
            transFix: true,
            isScooby: true,
            cancellationToken: TestContext.Current.CancellationToken,
            importBitmapAsync: (g, p, path, flip, mipmaps, compress, transFix, _, _) =>
            {
                observedGame = g;
                observedPlatform = p;
                observedPath = path;
                observedFlip = flip;
                observedMipmaps = mipmaps;
                observedCompress = compress;
                observedTransFix = transFix;
                return Task.FromResult(convertedBytes);
            },
            fixForScooby: data =>
            {
                scoobyCalls++;
                Assert.Equal(convertedBytes, data);
                return fixedBytes;
            });

        Assert.Equal(GameVersion.N100F, observedGame);
        Assert.Equal(Platform.PlayStation2, observedPlatform);
        Assert.Equal(@"C:\textures\hero.png", observedPath);
        Assert.True(observedFlip);
        Assert.True(observedMipmaps);
        Assert.False(observedCompress);
        Assert.True(observedTransFix);
        Assert.Equal(1, scoobyCalls);
        Assert.Equal(fixedBytes, result);
    }

    [Fact]
    public async Task ImportTextureAsync_ValidatesFilePathAndHonorsCancellation()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            TextureEditorCoordinator.ImportTextureAsync(
                filePath: "   ",
                game: GameVersion.BFBB,
                platform: Platform.GameCube,
                flip: false,
                mipmaps: false,
                compress: false,
                transFix: false,
                isScooby: false,
                cancellationToken: TestContext.Current.CancellationToken));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            TextureEditorCoordinator.ImportTextureAsync(
                filePath: @"C:\textures\wall.rwtex",
                game: GameVersion.BFBB,
                platform: Platform.GameCube,
                flip: false,
                mipmaps: false,
                compress: false,
                transFix: false,
                isScooby: false,
                cancellationToken: cts.Token));
    }

    [Fact]
    public void CanReusePreviewBitmapForExport_RequiresFreshMatchingIdleCache()
    {
        var tex = CreatePcRgbaTexture("cache_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        TexturePreviewQuickKey key = TextureEditorCoordinator.CapturePreviewQuickKey(tex);

        // Fresh, idle cache hit.
        Assert.True(TextureEditorCoordinator.CanReusePreviewBitmapForExport(
            hasPreviewBitmap: true,
            previewDirty: false,
            isDecodeRunning: false,
            lastDecodedQuickKey: key,
            currentQuickKey: key));

        // Metadata-only edit preserves quick key so cache remains reusable.
        tex.textureNativeStruct.textureName = "renamed_cache_tex";
        TexturePreviewQuickKey metadataOnlyKey = TextureEditorCoordinator.CapturePreviewQuickKey(tex);
        Assert.True(TextureEditorCoordinator.CanReusePreviewBitmapForExport(
            hasPreviewBitmap: true,
            previewDirty: false,
            isDecodeRunning: false,
            lastDecodedQuickKey: key,
            currentQuickKey: metadataOnlyKey));

        // Missing cached bitmap.
        Assert.False(TextureEditorCoordinator.CanReusePreviewBitmapForExport(
            hasPreviewBitmap: false,
            previewDirty: false,
            isDecodeRunning: false,
            lastDecodedQuickKey: key,
            currentQuickKey: key));

        // Dirty preview.
        Assert.False(TextureEditorCoordinator.CanReusePreviewBitmapForExport(
            hasPreviewBitmap: true,
            previewDirty: true,
            isDecodeRunning: false,
            lastDecodedQuickKey: key,
            currentQuickKey: key));

        // Decode in flight.
        Assert.False(TextureEditorCoordinator.CanReusePreviewBitmapForExport(
            hasPreviewBitmap: true,
            previewDirty: false,
            isDecodeRunning: true,
            lastDecodedQuickKey: key,
            currentQuickKey: key));

        // Missing previous key.
        Assert.False(TextureEditorCoordinator.CanReusePreviewBitmapForExport(
            hasPreviewBitmap: true,
            previewDirty: false,
            isDecodeRunning: false,
            lastDecodedQuickKey: null,
            currentQuickKey: key));

        // Key mismatch after texture replacement or pixel/dimension change.
        var replaced = CreatePcRgbaTexture("replaced_tex", 1, 1, [9, 8, 7, 6]);
        TexturePreviewQuickKey replacedKey = TextureEditorCoordinator.CapturePreviewQuickKey(replaced);
        Assert.False(TextureEditorCoordinator.CanReusePreviewBitmapForExport(
            hasPreviewBitmap: true,
            previewDirty: false,
            isDecodeRunning: false,
            lastDecodedQuickKey: key,
            currentQuickKey: replacedKey));
    }

    [Fact]
    public void CanStartPreviewDecode_And_ShouldApplyPreviewResult_EnforceLifecycleAndRequestVersion()
    {
        Assert.True(TextureEditorCoordinator.CanStartPreviewDecode(isClosed: false, isDisposed: false, disposing: false));
        Assert.False(TextureEditorCoordinator.CanStartPreviewDecode(isClosed: true, isDisposed: false, disposing: false));
        Assert.False(TextureEditorCoordinator.CanStartPreviewDecode(isClosed: false, isDisposed: true, disposing: false));
        Assert.False(TextureEditorCoordinator.CanStartPreviewDecode(isClosed: false, isDisposed: false, disposing: true));

        Assert.True(TextureEditorCoordinator.ShouldApplyPreviewResult(
            isClosed: false,
            isDisposed: false,
            disposing: false,
            requestVersion: 3,
            currentRequestVersion: 3));
        Assert.False(TextureEditorCoordinator.ShouldApplyPreviewResult(
            isClosed: true,
            isDisposed: false,
            disposing: false,
            requestVersion: 3,
            currentRequestVersion: 3));
        Assert.False(TextureEditorCoordinator.ShouldApplyPreviewResult(
            isClosed: false,
            isDisposed: true,
            disposing: false,
            requestVersion: 3,
            currentRequestVersion: 3));
        Assert.False(TextureEditorCoordinator.ShouldApplyPreviewResult(
            isClosed: false,
            isDisposed: false,
            disposing: true,
            requestVersion: 3,
            currentRequestVersion: 3));
        Assert.False(TextureEditorCoordinator.ShouldApplyPreviewResult(
            isClosed: false,
            isDisposed: false,
            disposing: false,
            requestVersion: 2,
            currentRequestVersion: 3));
    }

    [Fact]
    public async Task CaptureTextureNativeBytes_IsolatesBackgroundPreviewFromPostCaptureMutationAndHandlesNull()
    {
        Assert.Null(TextureEditorCoordinator.CaptureTextureNativeBytes(null));

        byte[] originalPixels = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150, 160];
        var liveTexture = CreatePcRgbaTexture("live_bytes_tex", 2, 2, (byte[])originalPixels.Clone());
        byte[] expectedFingerprint = TextureEditorCoordinator.ComputeTexturePixelFingerprint(liveTexture);

        byte[] nativeBytes = TextureEditorCoordinator.CaptureTextureNativeBytes(liveTexture);
        Assert.NotNull(nativeBytes);
        Assert.NotEmpty(nativeBytes);

        // Mutate live texture aggressively after UI-thread byte capture.
        Array.Fill(liveTexture.textureNativeStruct.mipMaps[0].data, (byte)0xEE);
        liveTexture.textureNativeStruct.textureName = "mutated_bytes_tex";
        liveTexture.textureNativeStruct.width = 4;
        liveTexture.textureNativeStruct.height = 4;

        byte[] observedDecodedPixels = null;
        string observedName = null;
        TexturePreviewDecodeResult result = await TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
            nativeBytes,
            hasExistingBitmap: false,
            previousFingerprint: null,
            decodeAsync: (tex, _) =>
            {
                observedDecodedPixels = (byte[])tex.textureNativeStruct.mipMaps[0].data.Clone();
                observedName = tex.textureNativeStruct.textureName;
                return Task.FromResult<Bitmap>(null);
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.SkippedDecode);
        Assert.Equal(expectedFingerprint, result.Fingerprint);
        Assert.NotEqual(TextureEditorCoordinator.ComputeTexturePixelFingerprint(liveTexture), result.Fingerprint);
        Assert.Equal(originalPixels, observedDecodedPixels);
        Assert.Equal("live_bytes_tex", observedName);

        // Fingerprint cache hit skips decoding.
        int decodeCalls = 0;
        TexturePreviewDecodeResult skipped = await TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
            nativeBytes,
            hasExistingBitmap: true,
            previousFingerprint: expectedFingerprint,
            decodeAsync: (_, _) =>
            {
                decodeCalls++;
                return Task.FromResult<Bitmap>(null);
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(skipped.SkippedDecode);
        Assert.Null(skipped.Bitmap);
        Assert.Equal(0, decodeCalls);

        // Null nativeSnapshotBytes passes null to decoder and computes deterministic null fingerprint.
        TextureNative_0015 observedNullNative = liveTexture;
        TexturePreviewDecodeResult nullResult = await TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
            (byte[])null,
            hasExistingBitmap: false,
            previousFingerprint: null,
            decodeAsync: (tex, _) =>
            {
                observedNullNative = tex;
                return Task.FromResult<Bitmap>(null);
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(nullResult.SkippedDecode);
        Assert.Null(observedNullNative);
        Assert.Equal(TextureEditorCoordinator.ComputeTexturePixelFingerprint(null), nullResult.Fingerprint);
    }

    [Fact]
    public async Task EvaluateAndDecodePreviewAsync_BytesOverload_ValidatesArgumentsAndHonorsCancellationBeforeParsing()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
                nativeSnapshotBytes: [0x01, 0x02],
                hasExistingBitmap: false,
                previousFingerprint: null,
                decodeAsync: null,
                cancellationToken: TestContext.Current.CancellationToken));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        int decodeCalls = 0;
        // Invalid RenderWare bytes would throw if parsed; cancellation must short-circuit before parsing.
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
                nativeSnapshotBytes: [0xFF, 0xFF, 0xFF],
                hasExistingBitmap: false,
                previousFingerprint: null,
                decodeAsync: (_, _) =>
                {
                    decodeCalls++;
                    return Task.FromResult<Bitmap>(null);
                },
                cancellationToken: cts.Token));

        Assert.Equal(0, decodeCalls);
    }

    [Fact]
    public async Task RunTextureExportAsync_WithNativeSnapshotBytes_DecodesIsolatedBytesSavesAndDisposesBitmap()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "ip_tex_coord_bytes_" + Guid.NewGuid().ToString("N") + ".png");
        byte[] originalPixels = [0x21, 0x43, 0x65, 0x87];
        var liveTexture = CreatePcRgbaTexture("ondemand_bytes_ok", 1, 1, (byte[])originalPixels.Clone());
        byte[] snapshotBytes = TextureEditorCoordinator.CaptureTextureNativeBytes(liveTexture);

        // Mutate live texture after byte capture.
        Array.Fill(liveTexture.textureNativeStruct.mipMaps[0].data, (byte)0x00);

        Bitmap decodedBitmap = null;
        byte[] observedPixels = null;
        try
        {
            using var coordinator = new AsyncProgressCoordinator(new FakeProgressHost());
            AsyncProgressResult<bool> result = await TextureEditorCoordinator.RunTextureExportAsync(
                coordinator,
                "ondemand_bytes_ok",
                tempFile,
                serializedPayload: null,
                bitmapCopy: null,
                imageFormat: ImageFormat.Png,
                nativeSnapshotBytes: snapshotBytes,
                decodeAsync: (tex, _) =>
                {
                    observedPixels = (byte[])tex.textureNativeStruct.mipMaps[0].data.Clone();
                    decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
                    return Task.FromResult(decodedBitmap);
                },
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(result.Succeeded);
            Assert.Equal(originalPixels, observedPixels);
            Assert.True(File.Exists(tempFile));
            Assert.NotNull(decodedBitmap);
            Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task RunTextureExportAsync_WithNativeSnapshotBytes_HonorsCancellationBeforeParsing()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "ip_tex_coord_bytes_cancel_" + Guid.NewGuid().ToString("N") + ".png");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        int decodeCalls = 0;
        Exception capturedError = null;
        using var coordinator = new AsyncProgressCoordinator(new FakeProgressHost());
        AsyncProgressResult<bool> result = await TextureEditorCoordinator.RunTextureExportAsync(
            coordinator,
            "ondemand_bytes_cancel",
            tempFile,
            serializedPayload: null,
            bitmapCopy: null,
            imageFormat: ImageFormat.Png,
            nativeSnapshotBytes: [0xFF, 0xFF, 0xFF],
            decodeAsync: (_, _) =>
            {
                decodeCalls++;
                return Task.FromResult<Bitmap>(null);
            },
            onError: ex => capturedError = ex,
            cancellationToken: cts.Token);

        Assert.False(result.Succeeded);
        Assert.Equal(0, decodeCalls);
        Assert.Null(capturedError);
        Assert.False(File.Exists(tempFile));
    }

    [Fact]
    public async Task ExportTextureAsync_WritesPayload_ValidatesImageFormat_HandlesNullSnapshot_AndHonorsCancellation()
    {
        var ct = TestContext.Current.CancellationToken;
        string tempFile = Path.Combine(Path.GetTempPath(), "ip_tex_export_direct_" + Guid.NewGuid().ToString("N") + ".txd");
        byte[] expected = [0x16, 0x00, 0x00, 0x00, 0xCA, 0xFE, 0xBA, 0xBE];
        try
        {
            await TextureEditorCoordinator.ExportTextureAsync(
                tempFile,
                serializedPayload: expected,
                bitmapCopy: null,
                imageFormat: null,
                cancellationToken: ct);

            Assert.True(File.Exists(tempFile));
            Assert.Equal(expected, await File.ReadAllBytesAsync(tempFile, ct));
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            TextureEditorCoordinator.ExportTextureAsync(
                tempFile,
                serializedPayload: null,
                bitmapCopy: null,
                imageFormat: null,
                cancellationToken: ct));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            TextureEditorCoordinator.ExportTextureAsync(
                tempFile,
                serializedPayload: null,
                bitmapCopy: null,
                imageFormat: ImageFormat.Png,
                cancellationToken: ct));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        int decodeCalls = 0;
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            TextureEditorCoordinator.ExportTextureAsync(
                tempFile,
                serializedPayload: null,
                bitmapCopy: null,
                imageFormat: ImageFormat.Png,
                decodeAsync: (_, _) =>
                {
                    decodeCalls++;
                    return Task.FromResult<Bitmap>(null);
                },
                cancellationToken: cts.Token,
                nativeSnapshotBytes: [0xFF, 0xFF, 0xFF]));

        Assert.Equal(0, decodeCalls);
    }

    [Fact]
    public async Task ExportTextureAsync_SavesBitmapCopy_AndDecodesNativeSnapshotBytes()
    {
        var ct = TestContext.Current.CancellationToken;
        string bmpFile = Path.Combine(Path.GetTempPath(), "ip_tex_export_bmp_" + Guid.NewGuid().ToString("N") + ".png");
        string decodedFile = Path.Combine(Path.GetTempPath(), "ip_tex_export_dec_" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bitmapCopy = new Bitmap(2, 2, PixelFormat.Format32bppArgb))
            {
                await TextureEditorCoordinator.ExportTextureAsync(
                    bmpFile,
                    serializedPayload: null,
                    bitmapCopy: bitmapCopy,
                    imageFormat: ImageFormat.Png,
                    cancellationToken: ct);

                Assert.True(File.Exists(bmpFile));
                // ExportTextureAsync does not dispose caller-owned bitmapCopy.
                Assert.Equal(2, bitmapCopy.Width);
            }

            byte[] snapshotBytes = TextureEditorCoordinator.CaptureTextureNativeBytes(
                CreatePcRgbaTexture("direct_bytes", 1, 1, [0x10, 0x20, 0x30, 0x40]));
            Bitmap decodedBitmap = null;

            await TextureEditorCoordinator.ExportTextureAsync(
                decodedFile,
                serializedPayload: null,
                bitmapCopy: null,
                imageFormat: ImageFormat.Png,
                decodeAsync: (_, _) =>
                {
                    decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
                    return Task.FromResult(decodedBitmap);
                },
                cancellationToken: ct,
                nativeSnapshotBytes: snapshotBytes);

            Assert.True(File.Exists(decodedFile));
            Assert.NotNull(decodedBitmap);
            Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);
        }
        finally
        {
            if (File.Exists(bmpFile))
                File.Delete(bmpFile);
            if (File.Exists(decodedFile))
                File.Delete(decodedFile);
        }
    }

    [Fact]
    public async Task RunTextureExportAsync_DisposesBitmapCopyOnFailureAndCancellation()
    {
        string existingDirectory = Path.Combine(Path.GetTempPath(), "ip_tex_coord_fail_dir_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(existingDirectory);
        try
        {
            // Failure path: saving to a directory path fails and still disposes bitmapCopy.
            using (var coordinator = new AsyncProgressCoordinator(new FakeProgressHost()))
            {
                var bitmapCopy = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
                Exception capturedError = null;
                AsyncProgressResult<bool> result = await TextureEditorCoordinator.RunTextureExportAsync(
                    coordinator,
                    "fail_bmp",
                    existingDirectory,
                    serializedPayload: null,
                    bitmapCopy: bitmapCopy,
                    imageFormat: ImageFormat.Png,
                    onError: ex => capturedError = ex,
                    cancellationToken: TestContext.Current.CancellationToken);

                Assert.False(result.Succeeded);
                Assert.NotNull(capturedError);
                Assert.Throws<ArgumentException>(() => _ = bitmapCopy.Width);
            }

            // Cancellation path: pre-canceled token cancels work without reporting error and disposes bitmapCopy.
            using (var coordinator = new AsyncProgressCoordinator(new FakeProgressHost()))
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                var bitmapCopy = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
                Exception capturedError = null;
                AsyncProgressResult<bool> result = await TextureEditorCoordinator.RunTextureExportAsync(
                    coordinator,
                    "cancel_bmp",
                    Path.Combine(existingDirectory, "out.png"),
                    serializedPayload: null,
                    bitmapCopy: bitmapCopy,
                    imageFormat: ImageFormat.Png,
                    onError: ex => capturedError = ex,
                    cancellationToken: cts.Token);

                Assert.True(result.Canceled);
                Assert.Null(capturedError);
                Assert.Throws<ArgumentException>(() => _ = bitmapCopy.Width);
            }
        }
        finally
        {
            if (Directory.Exists(existingDirectory))
                Directory.Delete(existingDirectory, recursive: true);
        }
    }

    [Fact]
    public void TryClonePreviewBitmap_ReturnsCloneOnSuccess_AndCapturesExceptionsWithoutThrowing()
    {
        var source = (Bitmap)RuntimeHelpers.GetUninitializedObject(typeof(Bitmap));
        var cloned = (Bitmap)RuntimeHelpers.GetUninitializedObject(typeof(Bitmap));

        bool ok = TextureEditorCoordinator.TryClonePreviewBitmap(
            source,
            out Bitmap actual,
            out Exception error,
            cloneBitmap: input =>
            {
                Assert.Same(source, input);
                return cloned;
            });

        Assert.True(ok);
        Assert.Same(cloned, actual);
        Assert.Null(error);

        bool failed = TextureEditorCoordinator.TryClonePreviewBitmap(
            source,
            out Bitmap failedCopy,
            out Exception failedError,
            cloneBitmap: _ => throw new ExternalException("GDI+ generic error"));

        Assert.False(failed);
        Assert.Null(failedCopy);
        var externalEx = Assert.IsType<ExternalException>(failedError);
        Assert.Equal("GDI+ generic error", externalEx.Message);

        bool nullSource = TextureEditorCoordinator.TryClonePreviewBitmap(
            null,
            out Bitmap nullSourceCopy,
            out Exception nullSourceError);

        Assert.False(nullSource);
        Assert.Null(nullSourceCopy);
        Assert.IsType<InvalidOperationException>(nullSourceError);

        bool nullClone = TextureEditorCoordinator.TryClonePreviewBitmap(
            source,
            out Bitmap nullCloneCopy,
            out Exception nullCloneError,
            cloneBitmap: _ => null);

        Assert.False(nullClone);
        Assert.Null(nullCloneCopy);
        Assert.IsType<InvalidOperationException>(nullCloneError);
    }

    [Fact]
    public void AssetRwtxEditorSource_NullArchiveEditorOrNullArchive_ThrowsInvalidOperationInsteadOfNullReference()
    {
        var rwtx = (IndustrialPark.Assets.AssetRWTX)RuntimeHelpers.GetUninitializedObject(typeof(IndustrialPark.Assets.AssetRWTX));
        rwtx.assetName = "detached_tex.RW3";

        Assert.Throws<ArgumentNullException>(() => new InternalTextureEditor.AssetRwtxEditorSource(null, null));

        var nullEditorSource = new InternalTextureEditor.AssetRwtxEditorSource(rwtx, archiveEditor: null);
        Assert.Equal("detached_tex.RW3", nullEditorSource.AssetName);
        Assert.Throws<InvalidOperationException>(() => _ = nullEditorSource.Game);
        Assert.Throws<InvalidOperationException>(() => _ = nullEditorSource.Platform);
        Assert.Throws<InvalidOperationException>(() => _ = nullEditorSource.Endianness);
        Assert.Throws<InvalidOperationException>(() =>
            TextureEditorCoordinator.CaptureTextureExportPayload(nullEditorSource, ".txd"));

        var editorWithNullArchive = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
        editorWithNullArchive.archive = null;

        var nullArchiveSource = new InternalTextureEditor.AssetRwtxEditorSource(rwtx, editorWithNullArchive);
        Assert.Equal("detached_tex.RW3", nullArchiveSource.AssetName);
        Assert.Throws<InvalidOperationException>(() => _ = nullArchiveSource.Game);
        Assert.Throws<InvalidOperationException>(() => _ = nullArchiveSource.Platform);
        Assert.Throws<InvalidOperationException>(() => _ = nullArchiveSource.Endianness);
        Assert.Throws<InvalidOperationException>(() =>
            TextureEditorCoordinator.CaptureTextureExportPayload(nullArchiveSource, ".txd"));
    }

    [Fact]
    public void AssetRwtxEditorSource_ValidArchiveEditor_ReturnsArchiveMetadata()
    {
        var rwtx = (IndustrialPark.Assets.AssetRWTX)RuntimeHelpers.GetUninitializedObject(typeof(IndustrialPark.Assets.AssetRWTX));
        rwtx.assetName = "live_tex.RW3";

        var archive = new IndustrialPark.Archives.Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        try
        {
            var editor = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
            editor.archive = archive;

            var source = new InternalTextureEditor.AssetRwtxEditorSource(rwtx, editor);
            Assert.Equal("live_tex.RW3", source.AssetName);
            Assert.Equal(GameVersion.BFBB, source.Game);
            Assert.Equal(Platform.GameCube, source.Platform);
            Assert.Equal(Endianness.Big, source.Endianness);
        }
        finally
        {
            archive.Dispose();
        }
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    private static TextureNative_0015 CreatePcRgbaTexture(string name, short width, short height, byte[] rgba)
    {
        var raw = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.PCD3D8,
                textureName = name,
                alphaName = string.Empty,
                width = width,
                height = height,
                bitDepth = 32,
                mipMapCount = 1,
                type = 4,
                compression = 0,
                rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                hasAlpha = true,
                mipMaps = [new MipMapEntry(rgba.Length, rgba)],
            },
            textureNativeExtension = new Extension_0003()
        };
        return new TextureNative_0015(raw.GetBytes(new RWVersion(3, 5, 0, 0)));
    }
}
