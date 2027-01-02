using IndustrialPark.ArchiveEditors;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.AssetEditors;

public class TexturePreviewCollaboratorTests
{
    [Fact]
    public void TexturePreviewCache_ManagesBitmapLifecycle_Metadata_AndExportGuards()
    {
        TextureNative_0015 tex1 = CreatePcRgbaTexture("cache_tex_1", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        TextureNative_0015 tex2 = CreatePcRgbaTexture("cache_tex_2", 1, 1, [9, 8, 7, 6]);
        TexturePreviewQuickKey key1 = TextureEditorCoordinator.CapturePreviewQuickKey(tex1);
        TexturePreviewQuickKey key2 = TextureEditorCoordinator.CapturePreviewQuickKey(tex2);
        byte[] fp1 = [1, 2, 3];
        byte[] fp2 = [4, 5, 6];

        var firstBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        var secondBitmap = new Bitmap(1, 1, PixelFormat.Format32bppArgb);

        using var cache = new TexturePreviewCache();
        Assert.True(cache.IsPreviewDirty);
        Assert.False(cache.HasCachedBitmap);
        Assert.True(cache.ShouldScheduleRefresh(key1));

        // Rejected apply leaves cache unchanged.
        Assert.False(cache.TryApplyDecodedBitmap(firstBitmap, fp1, key1, () => false, out Bitmap rejectedPrev));
        Assert.Null(rejectedPrev);
        Assert.False(cache.HasCachedBitmap);
        Assert.True(cache.IsPreviewDirty);

        // Accepted apply stores bitmap & metadata and clears dirty flag.
        Assert.True(cache.TryApplyDecodedBitmap(firstBitmap, fp1, key1, () => true, out Bitmap initialPrev));
        Assert.Null(initialPrev);
        Assert.True(cache.HasCachedBitmap);
        Assert.False(cache.IsPreviewDirty);
        Assert.Equal(key1, cache.LastDecodedQuickKey);
        Assert.False(cache.ShouldScheduleRefresh(key1));
        Assert.True(cache.ShouldScheduleRefresh(key2));

        // CaptureDecodeContext reflects current state.
        var (hasExisting, prevFp) = cache.CaptureDecodeContext();
        Assert.True(hasExisting);
        Assert.Same(fp1, prevFp);

        // TryCloneForExport succeeds when idle and quick key matches, fails when running or mismatched.
        Assert.False(cache.TryCloneForExport(tex1, isDecodeRunning: true, out Bitmap runningCopy, out Exception runningErr));
        Assert.Null(runningCopy);
        Assert.Null(runningErr);

        Assert.True(cache.TryCloneForExport(tex1, isDecodeRunning: false, out Bitmap exportCopy, out Exception exportErr));
        Assert.Null(exportErr);
        using (exportCopy)
        {
            Assert.NotNull(exportCopy);
            Assert.NotSame(firstBitmap, exportCopy);
        }

        Assert.False(cache.TryCloneForExport(
            tex1,
            isDecodeRunning: false,
            out Bitmap failedCopy,
            out Exception failedErr,
            cloneBitmap: _ => throw new ExternalException("clone failed")));
        Assert.Null(failedCopy);
        Assert.IsType<ExternalException>(failedErr);

        // TryApplyUnchangedMetadata updates quick key and clears dirty flag.
        cache.MarkDirty();
        Assert.True(cache.IsPreviewDirty);
        Assert.True(cache.TryApplyUnchangedMetadata(fp1, key2, () => true));
        Assert.False(cache.IsPreviewDirty);
        Assert.Equal(key2, cache.LastDecodedQuickKey);

        // Replacing bitmap returns the previous bitmap for caller disposal.
        Assert.True(cache.TryApplyDecodedBitmap(secondBitmap, fp2, key2, () => true, out Bitmap replacedPrev));
        Assert.Same(firstBitmap, replacedPrev);
        replacedPrev.Dispose();
        Assert.Throws<ArgumentException>(() => _ = firstBitmap.Width);

        // TryClearAndTakeBitmap respects shouldClear and clears state when allowed.
        Assert.False(cache.TryClearAndTakeBitmap(() => false, out Bitmap skippedClear));
        Assert.Null(skippedClear);
        Assert.True(cache.HasCachedBitmap);

        Assert.True(cache.TryClearAndTakeBitmap(() => true, out Bitmap clearedBitmap));
        Assert.Same(secondBitmap, clearedBitmap);
        clearedBitmap.Dispose();
        Assert.False(cache.HasCachedBitmap);
        Assert.True(cache.IsPreviewDirty);
        Assert.Null(cache.LastDecodedQuickKey);

        // Dispose is idempotent and prevents further applies.
        cache.Dispose();
        cache.Dispose();
        Assert.False(cache.ShouldScheduleRefresh(key1));
        Assert.False(cache.TryApplyUnchangedMetadata(fp1, key1, () => true));
    }

    [Fact]
    public void TexturePreviewUiDispatcher_TryPost_HandlesSuccessRejectionTeardownAndDelegateExceptions()
    {
        int executed = 0;
        var okDispatcher = new TexturePreviewUiDispatcher(
            postToUi: action => { action(); return true; },
            applyPreviewImage: _ => { },
            clearPreviewImage: () => { });
        Assert.Equal(UiPostStatus.Posted, okDispatcher.TryPost(() => executed++));
        Assert.Equal(1, executed);

        var rejectedDispatcher = new TexturePreviewUiDispatcher(
            postToUi: _ => false,
            applyPreviewImage: _ => { },
            clearPreviewImage: () => { });
        Assert.Equal(UiPostStatus.Rejected, rejectedDispatcher.TryPost(() => executed++));
        Assert.Equal(1, executed);

        var disposedDispatcher = new TexturePreviewUiDispatcher(
            postToUi: _ => throw new ObjectDisposedException("Form"),
            applyPreviewImage: _ => { },
            clearPreviewImage: () => { });
        Assert.Equal(UiPostStatus.TeardownException, disposedDispatcher.TryPost(() => executed++));

        var invalidOpDispatcher = new TexturePreviewUiDispatcher(
            postToUi: _ => throw new InvalidOperationException("No handle"),
            applyPreviewImage: _ => { },
            clearPreviewImage: () => { });
        Assert.Equal(UiPostStatus.TeardownException, invalidOpDispatcher.TryPost(() => executed++));

        var unexpectedDispatcher = new TexturePreviewUiDispatcher(
            postToUi: _ => throw new InvalidDataException("unexpected"),
            applyPreviewImage: _ => { },
            clearPreviewImage: () => { });
        Assert.Throws<InvalidDataException>(() => unexpectedDispatcher.TryPost(() => executed++));

        // Exceptions thrown inside a synchronously executed action are NOT misclassified as postToUi teardown exceptions.
        Assert.Throws<InvalidOperationException>(() =>
            okDispatcher.TryPost(() => throw new InvalidOperationException("inner delegate failure")));
    }

    [Theory]
    [InlineData("false", false)]
    [InlineData("ObjectDisposedException", true)]
    [InlineData("InvalidOperationException", true)]
    public void TexturePreviewUiDispatcher_PostClearDecodedPreview_ClearsCacheWithoutCallingClearPreviewImageOnFailure(
        string failureMode,
        bool expectTeardownException)
    {
        TextureNative_0015 tex = CreatePcRgbaTexture("disp_clear", 1, 1, [1, 2, 3, 4]);
        TexturePreviewQuickKey key = TextureEditorCoordinator.CapturePreviewQuickKey(tex);
        var bitmap = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        using var cache = new TexturePreviewCache();
        Assert.True(cache.TryApplyDecodedBitmap(bitmap, [1], key, () => true, out _));

        int clearCalls = 0;
        var dispatcher = new TexturePreviewUiDispatcher(
            postToUi: _ => SimulatePostFailure(failureMode),
            applyPreviewImage: _ => { },
            clearPreviewImage: () => clearCalls++);

        UiPostStatus status = dispatcher.PostClearDecodedPreview(cache, () => true);

        Assert.Equal(expectTeardownException ? UiPostStatus.TeardownException : UiPostStatus.Rejected, status);
        Assert.Equal(0, clearCalls);
        Assert.False(cache.HasCachedBitmap);
        Assert.True(cache.IsPreviewDirty);
        Assert.Throws<ArgumentException>(() => _ = bitmap.Width);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TexturePreviewUiDispatcher_PendingCleanupAndDispose_DisposesDroppedQueuedBitmap(bool terminalDispose)
    {
        TextureNative_0015 tex = CreatePcRgbaTexture("dropped_disp_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        TexturePreviewQuickKey key = TextureEditorCoordinator.CapturePreviewQuickKey(tex);
        var queuedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        using var cache = new TexturePreviewCache();

        int postCalls = 0;
        int applyCalls = 0;
        using var dispatcher = new TexturePreviewUiDispatcher(
            postToUi: _ =>
            {
                postCalls++;
                // Simulate UiThreadMarshaler.Post returning true and never executing the delegate.
                return true;
            },
            applyPreviewImage: _ => applyCalls++,
            clearPreviewImage: () => { });

        UiPostStatus status = dispatcher.PostApplyDecodedPreview(
            cache,
            queuedBitmap,
            [1, 2, 3],
            key,
            shouldApply: () => true,
            canClearOnRollback: () => true);

        Assert.Equal(UiPostStatus.Posted, status);
        Assert.Equal(1, postCalls);
        Assert.Equal(2, queuedBitmap.Width);

        if (terminalDispose)
            dispatcher.Dispose();
        else
            dispatcher.CancelPendingBitmaps();

        Assert.Equal(0, applyCalls);
        Assert.False(cache.HasCachedBitmap);
        Assert.Throws<ArgumentException>(() => _ = queuedBitmap.Width);

        // Post after terminal Dispose immediately disposes incoming bitmap and returns Rejected without calling postToUi.
        // Post after non-terminal CancelPendingBitmaps still accepts new work.
        var subsequentBitmap = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        UiPostStatus subsequentStatus = dispatcher.PostApplyDecodedPreview(
            cache,
            subsequentBitmap,
            [4, 5, 6],
            key,
            shouldApply: () => true,
            canClearOnRollback: () => true);

        if (terminalDispose)
        {
            Assert.Equal(UiPostStatus.Rejected, subsequentStatus);
            Assert.Equal(1, postCalls);
            Assert.Throws<ArgumentException>(() => _ = subsequentBitmap.Width);
        }
        else
        {
            Assert.Equal(UiPostStatus.Posted, subsequentStatus);
            Assert.Equal(2, postCalls);
            Assert.Equal(1, subsequentBitmap.Width);
            dispatcher.Dispose();
            Assert.Throws<ArgumentException>(() => _ = subsequentBitmap.Width);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TexturePreviewUiDispatcher_QueuedDelegateAfterCleanup_ExitsCleanlyWithoutApplyOrDoubleDispose(bool terminalDispose)
    {
        TextureNative_0015 tex = CreatePcRgbaTexture("late_delegate_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        TexturePreviewQuickKey key = TextureEditorCoordinator.CapturePreviewQuickKey(tex);
        var queuedBitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        using var cache = new TexturePreviewCache();

        Action queuedDelegate = null;
        int applyCalls = 0;
        int clearCalls = 0;
        using var dispatcher = new TexturePreviewUiDispatcher(
            postToUi: action =>
            {
                queuedDelegate = action;
                return true;
            },
            applyPreviewImage: _ => applyCalls++,
            clearPreviewImage: () => clearCalls++);

        UiPostStatus status = dispatcher.PostApplyDecodedPreview(
            cache,
            queuedBitmap,
            [1, 2, 3],
            key,
            shouldApply: () => true,
            canClearOnRollback: () => true);

        Assert.Equal(UiPostStatus.Posted, status);
        Assert.NotNull(queuedDelegate);

        if (terminalDispose)
            dispatcher.Dispose();
        else
            dispatcher.CancelPendingBitmaps();

        Assert.Throws<ArgumentException>(() => _ = queuedBitmap.Width);

        // Late execution of the queued delegate must exit cleanly without touching the UI or throwing.
        queuedDelegate();

        Assert.Equal(0, applyCalls);
        Assert.Equal(0, clearCalls);
        Assert.False(cache.HasCachedBitmap);
    }

    [Fact]
    public async Task TexturePreviewUiDispatcher_ConcurrentDisposeAndCallbackDelivery_MaintainsSingleOwnership()
    {
        TextureNative_0015 tex = CreatePcRgbaTexture("race_disp_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        TexturePreviewQuickKey key = TextureEditorCoordinator.CapturePreviewQuickKey(tex);

        for (int i = 0; i < 64; i++)
        {
            var bitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
            using var cache = new TexturePreviewCache();
            Action queuedDelegate = null;
            int applyCalls = 0;
            int observedWidth = 0;

            using var dispatcher = new TexturePreviewUiDispatcher(
                postToUi: action =>
                {
                    queuedDelegate = action;
                    return true;
                },
                applyPreviewImage: bmp =>
                {
                    // Accessing Width proves the bitmap was not concurrently disposed while owned by applyPreviewImage.
                    observedWidth = bmp.Width;
                    Interlocked.Increment(ref applyCalls);
                },
                clearPreviewImage: () => { });

            UiPostStatus status = dispatcher.PostApplyDecodedPreview(
                cache,
                bitmap,
                [1, 2, 3],
                key,
                shouldApply: () => true,
                canClearOnRollback: () => true);

            Assert.Equal(UiPostStatus.Posted, status);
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
                if ((i & 1) == 0)
                    dispatcher.Dispose();
                else
                    dispatcher.CancelPendingBitmaps();
            }, TestContext.Current.CancellationToken);

            await Task.WhenAll(deliveryTask, disposeTask).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            if (applyCalls == 1)
            {
                Assert.Equal(2, observedWidth);
                Assert.True(cache.HasCachedBitmap);
                Assert.Equal(2, bitmap.Width);
                cache.Dispose();
            }
            else
            {
                Assert.Equal(0, applyCalls);
                Assert.False(cache.HasCachedBitmap);
            }

            Assert.Throws<ArgumentException>(() => _ = bitmap.Width);
        }
    }

    [Theory]
    [InlineData("false")]
    [InlineData("ObjectDisposedException")]
    [InlineData("InvalidOperationException")]
    public async Task TexturePreviewSnapshotCapturer_ReturnsPostFailed_WhenPostToUiFailsOrThrows(string failureMode)
    {
        var dispatcher = new TexturePreviewUiDispatcher(
            postToUi: _ => SimulatePostFailure(failureMode),
            applyPreviewImage: _ => { },
            clearPreviewImage: () => { });
        var capturer = new TexturePreviewSnapshotCapturer(dispatcher);

        SnapshotCaptureResult result = await capturer.CaptureOnUiThreadAsync(
            canStartDecode: () => true,
            isDisposed: () => false,
            tryBeginCapture: () => (true, 1),
            getLatestNative: () => null,
            shouldApplyResult: _ => true,
            captureDecodeContext: () => (false, null),
            onCaptureError: _ => { });

        Assert.Equal(SnapshotCaptureStatus.PostFailed, result.Status);
    }

    [Fact]
    public async Task TexturePreviewSnapshotCapturer_CapturesSnapshot_AndSupportsCancelPending()
    {
        TextureNative_0015 tex = CreatePcRgbaTexture("snap_tex", 2, 2, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
        byte[] prevFp = [7, 8, 9];

        // 1. Successful UI-thread snapshot capture.
        var syncDispatcher = new TexturePreviewUiDispatcher(
            postToUi: action => { action(); return true; },
            applyPreviewImage: _ => { },
            clearPreviewImage: () => { });
        var capturer = new TexturePreviewSnapshotCapturer(syncDispatcher);

        SnapshotCaptureResult captured = await capturer.CaptureOnUiThreadAsync(
            canStartDecode: () => true,
            isDisposed: () => false,
            tryBeginCapture: () => (true, 42),
            getLatestNative: () => tex,
            shouldApplyResult: v => v == 42,
            captureDecodeContext: () => (true, prevFp),
            onCaptureError: _ => { });

        Assert.Equal(SnapshotCaptureStatus.Captured, captured.Status);
        Assert.Equal(42, captured.Snapshot.RequestVersion);
        Assert.True(captured.Snapshot.HasExistingBitmap);
        Assert.Same(prevFp, captured.Snapshot.PreviousFingerprint);
        Assert.NotNull(captured.Snapshot.NativeBytes);

        // 2. CancelPending cancels an in-flight capture whose UI delegate has not executed.
        var postedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deferredDispatcher = new TexturePreviewUiDispatcher(
            postToUi: _ =>
            {
                postedTcs.TrySetResult();
                return true;
            },
            applyPreviewImage: _ => { },
            clearPreviewImage: () => { });
        var deferredCapturer = new TexturePreviewSnapshotCapturer(deferredDispatcher);

        Task<SnapshotCaptureResult> pendingTask = deferredCapturer.CaptureOnUiThreadAsync(
            canStartDecode: () => true,
            isDisposed: () => false,
            tryBeginCapture: () => (true, 43),
            getLatestNative: () => tex,
            shouldApplyResult: _ => true,
            captureDecodeContext: () => (false, null),
            onCaptureError: _ => { });

        await postedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        deferredCapturer.CancelPending();

        SnapshotCaptureResult canceled = await pendingTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(SnapshotCaptureStatus.Canceled, canceled.Status);
    }

    private static bool SimulatePostFailure(string failureMode) => failureMode switch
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
