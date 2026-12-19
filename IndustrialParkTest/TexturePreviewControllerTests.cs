using IndustrialPark.ArchiveEditors;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class TexturePreviewControllerTests
{
    [Fact]
    public async Task RequestRefreshAsync_DecodesAndAppliesBitmap_AndDisposesPreviousBitmapOnReplacement()
    {
        TextureNative_0015 currentTexture = CreatePcRgbaTexture("tex_a", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        Bitmap firstBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        Bitmap secondBitmap = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
        int decodeCalls = 0;
        var appliedBitmaps = new List<Bitmap>();

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => currentTexture,
            postToUi: action => { action(); return true; },
            applyPreviewImage: bitmap => appliedBitmaps.Add(bitmap),
            clearPreviewImage: () => { },
            decodeAsync: (_, _) => Task.FromResult(++decodeCalls == 1 ? firstBitmap : secondBitmap));

        await controller.RequestRefreshAsync();

        Assert.Equal(1, decodeCalls);
        Assert.Single(appliedBitmaps);
        Assert.Same(firstBitmap, appliedBitmaps[0]);
        Assert.True(controller.HasCachedBitmap);
        Assert.False(controller.IsPreviewDirty);
        Assert.Equal(2, firstBitmap.Width);

        // Replace texture pixels to force a second decode.
        currentTexture = CreatePcRgbaTexture("tex_b", 2, 2, [16, 15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1]);
        await controller.RequestRefreshAsync();

        Assert.Equal(2, decodeCalls);
        Assert.Equal(2, appliedBitmaps.Count);
        Assert.Same(secondBitmap, appliedBitmaps[1]);
        Assert.Equal(4, secondBitmap.Width);
        Assert.Throws<ArgumentException>(() => _ = firstBitmap.Width);
    }

    [Fact]
    public async Task RequestRefreshAsync_SkipsDecodeWhenFingerprintIsUnchanged()
    {
        byte[] pixels = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150, 160];
        TextureNative_0015 currentTexture = CreatePcRgbaTexture("orig_name", 2, 2, (byte[])pixels.Clone());
        Bitmap decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        int decodeCalls = 0;
        int applyCalls = 0;

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => currentTexture,
            postToUi: action => { action(); return true; },
            applyPreviewImage: _ => applyCalls++,
            clearPreviewImage: () => { },
            decodeAsync: (_, _) =>
            {
                decodeCalls++;
                return Task.FromResult(decodedBitmap);
            });

        await controller.RequestRefreshAsync();
        Assert.Equal(1, decodeCalls);
        Assert.Equal(1, applyCalls);

        // Identical quick key skips scheduling altogether.
        await controller.RequestRefreshAsync();
        Assert.Equal(1, decodeCalls);
        Assert.Equal(1, applyCalls);

        // New TextureNative_0015 instance with identical pixels triggers fingerprint comparison and skips decode.
        currentTexture = CreatePcRgbaTexture("renamed_copy", 2, 2, (byte[])pixels.Clone());
        await controller.RequestRefreshAsync();

        Assert.Equal(1, decodeCalls);
        Assert.Equal(1, applyCalls);
        Assert.False(controller.IsPreviewDirty);
        Assert.Equal(2, decodedBitmap.Width);

        // Quick key metadata was refreshed so export can reuse the cached bitmap for the new instance.
        Assert.True(controller.TryCloneForExport(currentTexture, out Bitmap exportCopy, out Exception cloneError));
        Assert.Null(cloneError);
        using (exportCopy)
        {
            Assert.NotNull(exportCopy);
            Assert.NotSame(decodedBitmap, exportCopy);
        }
    }

    [Fact]
    public async Task RequestRefreshAsync_CoalescesOverlappingRefreshes_AndDisposesSupersededBitmap()
    {
        TextureNative_0015 tex1 = CreatePcRgbaTexture("tex1", 1, 1, [1, 2, 3, 4]);
        TextureNative_0015 tex2 = CreatePcRgbaTexture("tex2", 1, 1, [5, 6, 7, 8]);
        TextureNative_0015 tex3 = CreatePcRgbaTexture("tex3", 1, 1, [9, 10, 11, 12]);
        TextureNative_0015 currentTexture = tex1;

        var firstDecodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstDecode = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool firstDecodeSawCancellation = false;

        Bitmap staleBitmap = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        Bitmap latestBitmap = new Bitmap(3, 3, PixelFormat.Format32bppArgb);
        var decodedNames = new List<string>();
        var appliedBitmaps = new List<Bitmap>();

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => currentTexture,
            postToUi: action => { action(); return true; },
            applyPreviewImage: bitmap => appliedBitmaps.Add(bitmap),
            clearPreviewImage: () => { },
            decodeAsync: async (native, ct) =>
            {
                string name = native.textureNativeStruct.textureName;
                decodedNames.Add(name);
                if (name == "tex1")
                {
                    using var _ = ct.Register(() => firstDecodeSawCancellation = true);
                    firstDecodeStarted.TrySetResult();
                    await releaseFirstDecode.Task.ConfigureAwait(false);
                    // Intentionally return a bitmap despite cancellation to verify stale disposal.
                    return staleBitmap;
                }

                return latestBitmap;
            });

        Task firstRefresh = controller.RequestRefreshAsync();
        await firstDecodeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // Two overlapping refreshes while tex1 is decoding should coalesce into a single follow-up for tex3.
        currentTexture = tex2;
        await controller.RequestRefreshAsync();
        currentTexture = tex3;
        await controller.RequestRefreshAsync();

        Assert.True(firstDecodeSawCancellation);

        releaseFirstDecode.TrySetResult();
        await firstRefresh.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(["tex1", "tex3"], decodedNames);
        Assert.Single(appliedBitmaps);
        Assert.Same(latestBitmap, appliedBitmaps[0]);
        Assert.Equal(3, latestBitmap.Width);
        Assert.Throws<ArgumentException>(() => _ = staleBitmap.Width);
    }

    [Fact]
    public async Task StaleOrClosedResults_SuppressApplyAndDisposeDecodedBitmap()
    {
        // Case 1: Invalidate() runs while UI callback is queued.
        {
            TextureNative_0015 tex = CreatePcRgbaTexture("queued_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
            Bitmap decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
            var uiQueue = new Queue<Action>();
            int applyCalls = 0;
            int clearCalls = 0;

            using var controller = new TexturePreviewController(
                isClosed: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                getLatestNative: () => tex,
                postToUi: action => { uiQueue.Enqueue(action); return true; },
                applyPreviewImage: _ => applyCalls++,
                clearPreviewImage: () => clearCalls++,
                decodeAsync: (_, _) => Task.FromResult(decodedBitmap));

            await controller.RequestRefreshAsync();
            Assert.Single(uiQueue);

            controller.Invalidate();
            Assert.Equal(1, clearCalls);

            while (uiQueue.Count > 0)
                uiQueue.Dequeue()();

            Assert.Equal(0, applyCalls);
            Assert.False(controller.HasCachedBitmap);
            Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);
        }

        // Case 2: Form closes mid-decode before decode completes.
        {
            TextureNative_0015 tex = CreatePcRgbaTexture("closing_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
            Bitmap decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
            bool closed = false;
            int postCalls = 0;
            int applyCalls = 0;
            var decodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseDecode = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            using var controller = new TexturePreviewController(
                isClosed: () => closed,
                isDisposed: () => false,
                isDisposing: () => false,
                getLatestNative: () => tex,
                postToUi: action => { postCalls++; action(); return true; },
                applyPreviewImage: _ => applyCalls++,
                clearPreviewImage: () => { },
                decodeAsync: async (_, _) =>
                {
                    decodeStarted.TrySetResult();
                    await releaseDecode.Task.ConfigureAwait(false);
                    return decodedBitmap;
                });

            Task refresh = controller.RequestRefreshAsync();
            await decodeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            closed = true;
            controller.HandleClose();
            releaseDecode.TrySetResult();

            await refresh.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.Equal(0, postCalls);
            Assert.Equal(0, applyCalls);
            Assert.False(controller.HasCachedBitmap);
            Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);
        }
    }

    [Fact]
    public async Task RequestRefreshAsync_DisposesBitmapImmediately_WhenPostToUiReturnsFalse()
    {
        TextureNative_0015 tex = CreatePcRgbaTexture("failed_post_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        Bitmap decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        int applyCalls = 0;

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => tex,
            postToUi: _ => false,
            applyPreviewImage: _ => applyCalls++,
            clearPreviewImage: () => { },
            decodeAsync: (_, _) => Task.FromResult(decodedBitmap));

        await controller.RequestRefreshAsync();

        Assert.Equal(0, applyCalls);
        Assert.False(controller.HasCachedBitmap);
        Assert.True(controller.IsPreviewDirty);
        Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);
    }

    [Fact]
    public async Task RequestRefreshAsync_ClearsCachedPreviewAndMarksDirty_WhenDecodeThrows()
    {
        TextureNative_0015 currentTexture = CreatePcRgbaTexture("good_tex", 1, 1, [1, 2, 3, 4]);
        Bitmap firstBitmap = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        int clearCalls = 0;
        bool shouldFail = false;

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => currentTexture,
            postToUi: action => { action(); return true; },
            applyPreviewImage: _ => { },
            clearPreviewImage: () => clearCalls++,
            decodeAsync: (_, _) =>
            {
                if (shouldFail)
                    return Task.FromException<Bitmap>(new InvalidDataException("corrupt texture"));
                return Task.FromResult(firstBitmap);
            });

        await controller.RequestRefreshAsync();
        Assert.True(controller.HasCachedBitmap);
        Assert.False(controller.IsPreviewDirty);

        shouldFail = true;
        currentTexture = CreatePcRgbaTexture("bad_tex", 1, 1, [9, 8, 7, 6]);
        await controller.RequestRefreshAsync();

        Assert.Equal(1, clearCalls);
        Assert.False(controller.HasCachedBitmap);
        Assert.True(controller.IsPreviewDirty);
        Assert.Throws<ArgumentException>(() => _ = firstBitmap.Width);
        Assert.False(controller.TryCloneForExport(currentTexture, out Bitmap copy, out Exception error));
        Assert.Null(copy);
        Assert.Null(error);
    }

    [Fact]
    public async Task Dispose_CancelsActiveDecode_DisposesCachedBitmap_AndIsIdempotent()
    {
        TextureNative_0015 currentTexture = CreatePcRgbaTexture("cached_tex", 1, 1, [1, 2, 3, 4]);
        Bitmap cachedBitmap = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        int decodeCalls = 0;
        var secondDecodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondDecodeCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => currentTexture,
            postToUi: action => { action(); return true; },
            applyPreviewImage: _ => { },
            clearPreviewImage: () => { },
            decodeAsync: async (_, ct) =>
            {
                int call = ++decodeCalls;
                if (call == 1)
                    return cachedBitmap;

                secondDecodeStarted.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    secondDecodeCanceled.TrySetResult();
                    throw;
                }

                return null;
            });

        await controller.RequestRefreshAsync();
        Assert.True(controller.HasCachedBitmap);

        currentTexture = CreatePcRgbaTexture("slow_tex", 1, 1, [9, 9, 9, 9]);
        Task inFlight = controller.RequestRefreshAsync();
        await secondDecodeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        controller.Dispose();
        controller.Dispose();

        await secondDecodeCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await inFlight.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Throws<ArgumentException>(() => _ = cachedBitmap.Width);
        Assert.False(controller.HasCachedBitmap);

        // Post-disposal refresh is a safe no-op.
        await controller.RequestRefreshAsync();
        Assert.Equal(2, decodeCalls);
    }

    [Fact]
    public async Task TryCloneForExport_EnforcesReuseGuards_AndPropagatesCloneErrors()
    {
        TextureNative_0015 tex1 = CreatePcRgbaTexture("export_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        TextureNative_0015 tex2 = CreatePcRgbaTexture("other_tex", 1, 1, [9, 8, 7, 6]);
        TextureNative_0015 currentTexture = tex1;
        Bitmap cachedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);

        var secondDecodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecondDecode = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int decodeCalls = 0;

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => currentTexture,
            postToUi: action => { action(); return true; },
            applyPreviewImage: _ => { },
            clearPreviewImage: () => { },
            decodeAsync: async (_, _) =>
            {
                if (++decodeCalls == 1)
                    return cachedBitmap;

                secondDecodeStarted.TrySetResult();
                await releaseSecondDecode.Task.ConfigureAwait(false);
                return new Bitmap(1, 1, PixelFormat.Format32bppArgb);
            });

        // 1. Before initial decode: ineligible (no error).
        Assert.False(controller.TryCloneForExport(tex1, out Bitmap beforeCopy, out Exception beforeError));
        Assert.Null(beforeCopy);
        Assert.Null(beforeError);

        // 2. After decode: eligible and returns independent clone.
        await controller.RequestRefreshAsync();
        Assert.True(controller.TryCloneForExport(tex1, out Bitmap exportCopy, out Exception exportError));
        Assert.Null(exportError);
        Assert.NotNull(exportCopy);
        Assert.NotSame(cachedBitmap, exportCopy);
        exportCopy.Dispose();
        Assert.Equal(2, cachedBitmap.Width);

        // 3. Mismatched texture: ineligible (no error).
        Assert.False(controller.TryCloneForExport(tex2, out Bitmap mismatchCopy, out Exception mismatchError));
        Assert.Null(mismatchCopy);
        Assert.Null(mismatchError);

        // 4. Clone failure on eligible cache: propagates cloneError.
        Assert.False(controller.TryCloneForExport(
            tex1,
            out Bitmap failedCopy,
            out Exception failedError,
            cloneBitmap: _ => throw new ExternalException("GDI+ generic error")));
        Assert.Null(failedCopy);
        var externalEx = Assert.IsType<ExternalException>(failedError);
        Assert.Equal("GDI+ generic error", externalEx.Message);

        // 5. While decode is running: ineligible (no error).
        currentTexture = tex2;
        Task secondRefresh = controller.RequestRefreshAsync();
        await secondDecodeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.False(controller.TryCloneForExport(tex1, out Bitmap runningCopy, out Exception runningError));
        Assert.Null(runningCopy);
        Assert.Null(runningError);

        releaseSecondDecode.TrySetResult();
        await secondRefresh.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // 6. After Invalidate(): ineligible (no error).
        controller.Invalidate();
        Assert.False(controller.TryCloneForExport(tex2, out Bitmap invalidatedCopy, out Exception invalidatedError));
        Assert.Null(invalidatedCopy);
        Assert.Null(invalidatedError);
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
