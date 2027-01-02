using IndustrialPark.ArchiveEditors;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.AssetEditors;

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

    [Fact]
    public async Task RequestRefreshAsync_CoalescedRefresh_CapturesSnapshotOnUiThread()
    {
        TextureNative_0015 tex1 = CreatePcRgbaTexture("tex1", 1, 1, [1, 2, 3, 4]);
        TextureNative_0015 tex2 = CreatePcRgbaTexture("tex2", 1, 1, [5, 6, 7, 8]);
        TextureNative_0015 tex3 = CreatePcRgbaTexture("tex3", 1, 1, [9, 10, 11, 12]);
        TextureNative_0015 currentTexture = tex1;

        using var onUiThread = new ThreadLocal<bool>(() => false);
        var uiQueue = new ConcurrentQueue<Action>();
        using var uiQueueSignal = new SemaphoreSlim(0);
        var getLatestNativeOnUiThread = new ConcurrentQueue<bool>();

        var firstDecodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstDecode = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Bitmap staleBitmap = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        Bitmap latestBitmap = new Bitmap(3, 3, PixelFormat.Format32bppArgb);
        var decodedNames = new ConcurrentQueue<string>();
        var appliedBitmaps = new List<Bitmap>();

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () =>
            {
                getLatestNativeOnUiThread.Enqueue(onUiThread.Value);
                return currentTexture;
            },
            postToUi: action =>
            {
                uiQueue.Enqueue(action);
                uiQueueSignal.Release();
                return true;
            },
            applyPreviewImage: bitmap => appliedBitmaps.Add(bitmap),
            clearPreviewImage: () => { },
            decodeAsync: async (native, _) =>
            {
                string name = native.textureNativeStruct.textureName;
                decodedNames.Enqueue(name);
                if (name == "tex1")
                {
                    firstDecodeStarted.TrySetResult();
                    await releaseFirstDecode.Task.ConfigureAwait(false);
                    return staleBitmap;
                }

                return await Task.Run(() => latestBitmap).ConfigureAwait(false);
            });

        Task RunOnSimulatedUiThread(Func<Task> work)
        {
            onUiThread.Value = true;
            try
            {
                return work();
            }
            finally
            {
                onUiThread.Value = false;
            }
        }

        void DrainUiQueueOnSimulatedUiThread()
        {
            while (uiQueue.TryDequeue(out Action action))
            {
                onUiThread.Value = true;
                try
                {
                    action();
                }
                finally
                {
                    onUiThread.Value = false;
                }
            }
        }

        Task firstRefresh = RunOnSimulatedUiThread(() => controller.RequestRefreshAsync());
        await firstDecodeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        currentTexture = tex2;
        await RunOnSimulatedUiThread(() => controller.RequestRefreshAsync());
        currentTexture = tex3;
        await RunOnSimulatedUiThread(() => controller.RequestRefreshAsync());

        releaseFirstDecode.TrySetResult();

        using var pumpTimeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        pumpTimeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!firstRefresh.IsCompleted)
        {
            Task waitSignal = uiQueueSignal.WaitAsync(pumpTimeout.Token);
            Task completed = await Task.WhenAny(firstRefresh, waitSignal);
            DrainUiQueueOnSimulatedUiThread();
            if (completed == firstRefresh)
                break;
        }

        await firstRefresh.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        DrainUiQueueOnSimulatedUiThread();

        Assert.True(getLatestNativeOnUiThread.Count >= 4);
        Assert.All(getLatestNativeOnUiThread, wasOnUiThread => Assert.True(wasOnUiThread));
        Assert.Equal(["tex1", "tex3"], decodedNames.ToArray());
        Assert.Single(appliedBitmaps);
        Assert.Same(latestBitmap, appliedBitmaps[0]);
        Assert.Equal(3, latestBitmap.Width);
        Assert.Throws<ArgumentException>(() => _ = staleBitmap.Width);
    }

    [Fact]
    public async Task RequestRefreshAsync_CoalescedRefresh_CancelsPendingSnapshotOnTeardownWhenPostToUiDropsDelegate()
    {
        TextureNative_0015 tex1 = CreatePcRgbaTexture("tex1", 1, 1, [1, 2, 3, 4]);
        TextureNative_0015 tex2 = CreatePcRgbaTexture("tex2", 1, 1, [5, 6, 7, 8]);
        TextureNative_0015 currentTexture = tex1;

        var firstDecodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstDecode = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var snapshotPosted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var decodedNames = new ConcurrentQueue<string>();
        Bitmap staleBitmap = new Bitmap(1, 1, PixelFormat.Format32bppArgb);

        var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => currentTexture,
            postToUi: _ =>
            {
                // Simulate UiThreadMarshaler.Post returning true for BeginInvoke,
                // then skipping execution because the control disposed before the message pumped.
                snapshotPosted.TrySetResult();
                return true;
            },
            applyPreviewImage: _ => { },
            clearPreviewImage: () => { },
            decodeAsync: async (native, _) =>
            {
                decodedNames.Enqueue(native.textureNativeStruct.textureName);
                firstDecodeStarted.TrySetResult();
                await releaseFirstDecode.Task.ConfigureAwait(false);
                return staleBitmap;
            });

        Task firstRefresh = controller.RequestRefreshAsync();
        await firstDecodeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        currentTexture = tex2;
        await controller.RequestRefreshAsync();

        releaseFirstDecode.TrySetResult();
        await snapshotPosted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        controller.Dispose();
        await firstRefresh.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(["tex1"], decodedNames.ToArray());
        Assert.False(controller.HasCachedBitmap);
        Assert.Throws<ArgumentException>(() => _ = staleBitmap.Width);
    }

    [Fact]
    public async Task RequestRefreshAsync_CoalescedRefresh_ExitsCleanlyWhenPostToUiReturnsFalse()
    {
        TextureNative_0015 tex1 = CreatePcRgbaTexture("tex1", 1, 1, [1, 2, 3, 4]);
        TextureNative_0015 tex2 = CreatePcRgbaTexture("tex2", 1, 1, [5, 6, 7, 8]);
        TextureNative_0015 currentTexture = tex1;

        var firstDecodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstDecode = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var decodedNames = new ConcurrentQueue<string>();
        Bitmap staleBitmap = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        Bitmap recoveredBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        bool allowPost = false;

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => currentTexture,
            postToUi: action =>
            {
                if (!allowPost)
                    return false;

                action();
                return true;
            },
            applyPreviewImage: _ => { },
            clearPreviewImage: () => { },
            decodeAsync: async (native, _) =>
            {
                string name = native.textureNativeStruct.textureName;
                decodedNames.Enqueue(name);
                if (name == "tex1")
                {
                    firstDecodeStarted.TrySetResult();
                    await releaseFirstDecode.Task.ConfigureAwait(false);
                    return staleBitmap;
                }

                return recoveredBitmap;
            });

        Task firstRefresh = controller.RequestRefreshAsync();
        await firstDecodeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        currentTexture = tex2;
        await controller.RequestRefreshAsync();

        releaseFirstDecode.TrySetResult();
        await firstRefresh.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(["tex1"], decodedNames.ToArray());
        Assert.Throws<ArgumentException>(() => _ = staleBitmap.Width);

        // Verify decodeLoopActive was reset so a subsequent refresh can run once UI posting works again.
        allowPost = true;
        await controller.RequestRefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(["tex1", "tex2"], decodedNames.ToArray());
        Assert.True(controller.HasCachedBitmap);
        Assert.Equal(2, recoveredBitmap.Width);
    }

    [Fact]
    public async Task RequestRefreshAsync_NewRefreshAfterInvalidateCancelsPendingSnapshot_SchedulesFreshCapture()
    {
        TextureNative_0015 tex1 = CreatePcRgbaTexture("tex1", 1, 1, [1, 2, 3, 4]);
        TextureNative_0015 tex2 = CreatePcRgbaTexture("tex2", 1, 1, [5, 6, 7, 8]);
        TextureNative_0015 tex3 = CreatePcRgbaTexture("tex3", 1, 1, [9, 10, 11, 12]);
        TextureNative_0015 currentTexture = tex1;

        var uiQueue = new ConcurrentQueue<Action>();
        using var uiQueueSignal = new SemaphoreSlim(0);
        var firstDecodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstDecode = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstSnapshotPosted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Bitmap staleBitmap = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        Bitmap freshBitmap = new Bitmap(3, 3, PixelFormat.Format32bppArgb);
        var decodedNames = new ConcurrentQueue<string>();
        var appliedBitmaps = new List<Bitmap>();

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => currentTexture,
            postToUi: action =>
            {
                uiQueue.Enqueue(action);
                uiQueueSignal.Release();
                firstSnapshotPosted.TrySetResult();
                return true;
            },
            applyPreviewImage: bitmap => appliedBitmaps.Add(bitmap),
            clearPreviewImage: () => { },
            decodeAsync: async (native, _) =>
            {
                string name = native.textureNativeStruct.textureName;
                decodedNames.Enqueue(name);
                if (name == "tex1")
                {
                    firstDecodeStarted.TrySetResult();
                    await releaseFirstDecode.Task.ConfigureAwait(false);
                    return staleBitmap;
                }

                return freshBitmap;
            });

        Task firstRefresh = controller.RequestRefreshAsync();
        await firstDecodeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        currentTexture = tex2;
        await controller.RequestRefreshAsync();

        releaseFirstDecode.TrySetResult();
        await firstSnapshotPosted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // Cancel the pending coalesced snapshot capture and immediately request a fresh refresh for tex3.
        controller.Invalidate();
        currentTexture = tex3;
        Task secondRefresh = controller.RequestRefreshAsync();

        Task allRefreshes = Task.WhenAll(firstRefresh, secondRefresh);
        using var pumpTimeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        pumpTimeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!allRefreshes.IsCompleted)
        {
            Task waitSignal = uiQueueSignal.WaitAsync(pumpTimeout.Token);
            Task completed = await Task.WhenAny(allRefreshes, waitSignal);
            while (uiQueue.TryDequeue(out Action action))
                action();
            if (completed == allRefreshes)
                break;
        }

        await allRefreshes.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        while (uiQueue.TryDequeue(out Action action))
            action();

        Assert.Equal(["tex1", "tex3"], decodedNames.ToArray());
        Assert.Single(appliedBitmaps);
        Assert.Same(freshBitmap, appliedBitmaps[0]);
        Assert.Equal(3, freshBitmap.Width);
        Assert.Throws<ArgumentException>(() => _ = staleBitmap.Width);
    }

    [Fact]
    public async Task ApplyDecodedPreview_InvalidationDuringApply_ClearsPreviewBeforeDisposingBitmap()
    {
        TextureNative_0015 tex = CreatePcRgbaTexture("apply_race_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        Bitmap decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        Bitmap displayedBitmap = null;
        var events = new List<string>();
        TexturePreviewController controller = null;

        controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => tex,
            postToUi: action => { action(); return true; },
            applyPreviewImage: bitmap =>
            {
                events.Add("apply");
                controller.Invalidate();
                displayedBitmap = bitmap;
            },
            clearPreviewImage: () =>
            {
                if (displayedBitmap != null)
                {
                    // Bitmap must still be alive when clearPreviewImage detaches it from the control.
                    _ = displayedBitmap.Width;
                    events.Add("clear-live-bitmap");
                }
                else
                {
                    events.Add("clear-empty");
                }

                displayedBitmap = null;
            },
            decodeAsync: (_, _) => Task.FromResult(decodedBitmap));

        using (controller)
        {
            await controller.RequestRefreshAsync();

            Assert.Null(displayedBitmap);
            Assert.False(controller.HasCachedBitmap);
            Assert.True(controller.IsPreviewDirty);
            Assert.Contains("clear-live-bitmap", events);
            Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);
        }
    }

    [Fact]
    public async Task ApplyDecodedPreview_WhenApplyThrows_ClearsPreviewAndDisposesBitmap()
    {
        TextureNative_0015 tex1 = CreatePcRgbaTexture("initial_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        TextureNative_0015 tex2 = CreatePcRgbaTexture("throwing_tex", 2, 2, [16, 15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1]);
        TextureNative_0015 currentTexture = tex1;

        Bitmap firstBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        Bitmap secondBitmap = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
        Bitmap displayedBitmap = null;
        var uiQueue = new Queue<Action>();
        bool queuePosts = false;
        bool shouldThrowOnApply = false;
        int clearCalls = 0;
        int decodeCalls = 0;

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => currentTexture,
            postToUi: action =>
            {
                if (queuePosts)
                {
                    uiQueue.Enqueue(action);
                    return true;
                }

                action();
                return true;
            },
            applyPreviewImage: bitmap =>
            {
                displayedBitmap = bitmap;
                if (shouldThrowOnApply)
                    throw new InvalidOperationException("Simulated preview apply failure");
            },
            clearPreviewImage: () =>
            {
                clearCalls++;
                if (displayedBitmap != null)
                {
                    // Bitmap must still be alive when clearPreviewImage runs.
                    _ = displayedBitmap.Width;
                }

                displayedBitmap = null;
            },
            decodeAsync: (_, _) => Task.FromResult(++decodeCalls == 1 ? firstBitmap : secondBitmap));

        await controller.RequestRefreshAsync();
        Assert.True(controller.HasCachedBitmap);
        Assert.Same(firstBitmap, displayedBitmap);

        queuePosts = true;
        shouldThrowOnApply = true;
        currentTexture = tex2;

        await controller.RequestRefreshAsync();
        Assert.Single(uiQueue);

        Assert.Throws<InvalidOperationException>(() => uiQueue.Dequeue()());

        Assert.Equal(1, clearCalls);
        Assert.Null(displayedBitmap);
        Assert.Throws<ArgumentException>(() => _ = secondBitmap.Width);
        // Previous cached bitmap was not prematurely disposed because cachedBitmap did not accept secondBitmap.
        Assert.Equal(2, firstBitmap.Width);
        Assert.True(controller.HasCachedBitmap);
    }

    [Theory]
    [InlineData("false")]
    [InlineData("ObjectDisposedException")]
    [InlineData("InvalidOperationException")]
    public async Task ClearDecodedPreview_WhenPostToUiFailsOrThrows_ClearsCacheAndDisposesBitmapWithoutCallingClearPreviewImage(string failureMode)
    {
        TextureNative_0015 currentTexture = CreatePcRgbaTexture("good_tex", 1, 1, [1, 2, 3, 4]);
        Bitmap firstBitmap = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        int clearCalls = 0;
        bool failDecode = false;
        bool failPost = false;

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => currentTexture,
            postToUi: action =>
            {
                if (failPost)
                    return SimulatePostToUiFailure(failureMode);

                action();
                return true;
            },
            applyPreviewImage: _ => { },
            clearPreviewImage: () => clearCalls++,
            decodeAsync: (_, _) =>
            {
                if (failDecode)
                    return Task.FromException<Bitmap>(new InvalidDataException("corrupt texture"));
                return Task.FromResult(firstBitmap);
            });

        await controller.RequestRefreshAsync();
        Assert.True(controller.HasCachedBitmap);
        Assert.False(controller.IsPreviewDirty);

        failDecode = true;
        failPost = true;
        currentTexture = CreatePcRgbaTexture("bad_tex", 1, 1, [9, 8, 7, 6]);

        await controller.RequestRefreshAsync();

        Assert.Equal(0, clearCalls);
        Assert.False(controller.HasCachedBitmap);
        Assert.True(controller.IsPreviewDirty);
        Assert.Throws<ArgumentException>(() => _ = firstBitmap.Width);
        Assert.False(controller.TryCloneForExport(currentTexture, out Bitmap copy, out Exception error));
        Assert.Null(copy);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("false")]
    [InlineData("ObjectDisposedException")]
    [InlineData("InvalidOperationException")]
    public async Task ApplyUnchangedPreviewMetadata_WhenPostToUiFailsOrThrows_SwallowsTeardownFailureCleanly(string failureMode)
    {
        byte[] pixels = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150, 160];
        TextureNative_0015 currentTexture = CreatePcRgbaTexture("orig_name", 2, 2, (byte[])pixels.Clone());
        Bitmap decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        int clearCalls = 0;
        bool failPost = false;

        var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => currentTexture,
            postToUi: action =>
            {
                if (failPost)
                    return SimulatePostToUiFailure(failureMode);

                action();
                return true;
            },
            applyPreviewImage: _ => { },
            clearPreviewImage: () => clearCalls++,
            decodeAsync: (_, _) => Task.FromResult(decodedBitmap));

        await controller.RequestRefreshAsync();
        Assert.True(controller.HasCachedBitmap);
        Assert.False(controller.IsPreviewDirty);

        // New instance with identical pixels skips decode and routes through ApplyUnchangedPreviewMetadata.
        failPost = true;
        currentTexture = CreatePcRgbaTexture("renamed_copy", 2, 2, (byte[])pixels.Clone());

        await controller.RequestRefreshAsync();

        Assert.Equal(0, clearCalls);
        Assert.False(controller.IsRunning);

        // Controller teardown completes cleanly and disposes cached bitmap.
        controller.Dispose();
        Assert.False(controller.HasCachedBitmap);
        Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);
    }

    [Theory]
    [InlineData("ObjectDisposedException")]
    [InlineData("InvalidOperationException")]
    public async Task ApplyDecodedPreview_WhenPostToUiThrowsTeardownException_DisposesBitmapWithoutEscaping(string failureMode)
    {
        TextureNative_0015 tex = CreatePcRgbaTexture("teardown_apply_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        Bitmap decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        int applyCalls = 0;
        int clearCalls = 0;

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => tex,
            postToUi: _ => SimulatePostToUiFailure(failureMode),
            applyPreviewImage: _ => applyCalls++,
            clearPreviewImage: () => clearCalls++,
            decodeAsync: (_, _) => Task.FromResult(decodedBitmap));

        await controller.RequestRefreshAsync();

        Assert.Equal(0, applyCalls);
        Assert.Equal(0, clearCalls);
        Assert.False(controller.HasCachedBitmap);
        Assert.True(controller.IsPreviewDirty);
        Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);
    }

    [Theory]
    [InlineData("HandleClose")]
    [InlineData("Dispose")]
    public async Task Teardown_DisposesInFlightQueuedBitmap_WhenPostToUiDropsDelegate(string teardownMode)
    {
        TextureNative_0015 tex = CreatePcRgbaTexture("dropped_teardown_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        Bitmap decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        int applyCalls = 0;
        int postCalls = 0;

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => tex,
            postToUi: _ =>
            {
                postCalls++;
                // Simulate UiThreadMarshaler.Post returning true after BeginInvoke and dropping the delegate on close/dispose.
                return true;
            },
            applyPreviewImage: _ => applyCalls++,
            clearPreviewImage: () => { },
            decodeAsync: (_, _) => Task.FromResult(decodedBitmap));

        await controller.RequestRefreshAsync();
        Assert.Equal(1, postCalls);
        Assert.Equal(2, decodedBitmap.Width);

        if (teardownMode == "HandleClose")
            controller.HandleClose();
        else
            controller.Dispose();

        Assert.Equal(0, applyCalls);
        Assert.False(controller.HasCachedBitmap);
        Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);
    }

    [Fact]
    public async Task Invalidate_DisposesInFlightQueuedBitmapImmediately_EvenIfDelegateNeverRuns()
    {
        TextureNative_0015 tex = CreatePcRgbaTexture("invalidate_dropped_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        Bitmap decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        var uiQueue = new Queue<Action>();
        int applyCalls = 0;
        int clearCalls = 0;

        using var controller = new TexturePreviewController(
            isClosed: () => false,
            isDisposed: () => false,
            isDisposing: () => false,
            getLatestNative: () => tex,
            postToUi: action =>
            {
                uiQueue.Enqueue(action);
                return true;
            },
            applyPreviewImage: _ => applyCalls++,
            clearPreviewImage: () => clearCalls++,
            decodeAsync: (_, _) => Task.FromResult(decodedBitmap));

        await controller.RequestRefreshAsync();
        Assert.Single(uiQueue);
        Assert.Equal(2, decodedBitmap.Width);

        // Invalidate must dispose the queued bitmap immediately before (or without) the queued delegate ever running.
        controller.Invalidate();

        Assert.Equal(1, clearCalls);
        Assert.Equal(0, applyCalls);
        Assert.False(controller.HasCachedBitmap);
        Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);

        // If the superseded delegate later executes, it must exit cleanly without applying or double-disposing.
        while (uiQueue.Count > 0)
            uiQueue.Dequeue()();

        Assert.Equal(0, applyCalls);
        Assert.False(controller.HasCachedBitmap);
    }

    [Fact]
    public async Task Dispose_RacingWithQueuedCallbackDelivery_DoesNotDoubleDisposeOrUseAfterDispose()
    {
        TextureNative_0015 tex = CreatePcRgbaTexture("controller_race_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);

        for (int i = 0; i < 64; i++)
        {
            Bitmap decodedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
            Action queuedDelegate = null;
            int applyCalls = 0;
            int observedWidth = 0;

            using var controller = new TexturePreviewController(
                isClosed: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                getLatestNative: () => tex,
                postToUi: action =>
                {
                    queuedDelegate = action;
                    return true;
                },
                applyPreviewImage: bmp =>
                {
                    // Accessing Width verifies the bitmap is not disposed while owned by applyPreviewImage.
                    observedWidth = bmp.Width;
                    Interlocked.Increment(ref applyCalls);
                },
                clearPreviewImage: () => { },
                decodeAsync: (_, _) => Task.FromResult(decodedBitmap));

            await controller.RequestRefreshAsync();
            Assert.NotNull(queuedDelegate);

            using var barrier = new Barrier(2);
            Task deliveryTask = Task.Run(() =>
            {
                barrier.SignalAndWait(TestContext.Current.CancellationToken);
                queuedDelegate();
            }, TestContext.Current.CancellationToken);

            Task disposeTask = Task.Run(() =>
            {
                barrier.SignalAndWait(TestContext.Current.CancellationToken);
                controller.Dispose();
            }, TestContext.Current.CancellationToken);

            await Task.WhenAll(deliveryTask, disposeTask).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.True(applyCalls is 0 or 1);
            if (applyCalls == 1)
                Assert.Equal(2, observedWidth);
            Assert.False(controller.HasCachedBitmap);
            Assert.Throws<ArgumentException>(() => _ = decodedBitmap.Width);
        }
    }

    private static bool SimulatePostToUiFailure(string failureMode) => failureMode switch
    {
        "false" => false,
        "ObjectDisposedException" => throw new ObjectDisposedException("InternalTextureEditor"),
        "InvalidOperationException" => throw new InvalidOperationException("Handle not created"),
        _ => throw new ArgumentOutOfRangeException(nameof(failureMode), failureMode, null),
    };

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
