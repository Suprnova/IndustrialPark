using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using RenderWareFile.Sections;
using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors;

public sealed class TexturePreviewController : IDisposable
{
    private readonly AsyncOperationRunner previewRunner = new();
    private readonly object stateLock = new();
    private readonly TexturePreviewCache cache = new();
    private readonly TexturePreviewUiDispatcher uiDispatcher;
    private readonly TexturePreviewSnapshotCapturer snapshotCapturer;
    private readonly Func<bool> isClosed;
    private readonly Func<bool> isDisposed;
    private readonly Func<bool> isDisposing;
    private readonly Func<TextureNative_0015> getLatestNative;
    private readonly Func<TextureNative_0015, CancellationToken, Task<Bitmap>> decodeAsync;

    private int previewRequestVersion;
    private bool previewRefreshPending;
    private bool decodeLoopActive;
    private bool disposed;

    public TexturePreviewController(
        Func<bool> isClosed,
        Func<bool> isDisposed,
        Func<bool> isDisposing,
        Func<TextureNative_0015> getLatestNative,
        Func<Action, bool> postToUi,
        Action<Bitmap> applyPreviewImage,
        Action clearPreviewImage,
        Func<TextureNative_0015, CancellationToken, Task<Bitmap>> decodeAsync = null)
    {
        this.isClosed = isClosed ?? throw new ArgumentNullException(nameof(isClosed));
        this.isDisposed = isDisposed ?? throw new ArgumentNullException(nameof(isDisposed));
        this.isDisposing = isDisposing ?? throw new ArgumentNullException(nameof(isDisposing));
        this.getLatestNative = getLatestNative ?? throw new ArgumentNullException(nameof(getLatestNative));
        uiDispatcher = new TexturePreviewUiDispatcher(postToUi, applyPreviewImage, clearPreviewImage);
        snapshotCapturer = new TexturePreviewSnapshotCapturer(uiDispatcher);
        this.decodeAsync = decodeAsync ?? TextureConverter.GetTextureAsBitmapAsync;
    }

    public bool IsRunning => previewRunner.IsRunning;
    internal bool IsPreviewDirty => cache.IsPreviewDirty;
    internal bool HasCachedBitmap => cache.HasCachedBitmap;
    internal TexturePreviewQuickKey? LastDecodedQuickKey => cache.LastDecodedQuickKey;
    internal int RequestVersion => Volatile.Read(ref previewRequestVersion);

    public Task RequestRefreshAsync()
    {
        if (!CanStartDecode())
            return Task.CompletedTask;

        TextureNative_0015 native = getLatestNative();
        TexturePreviewQuickKey currentQuickKey = TextureEditorCoordinator.CapturePreviewQuickKey(native);

        bool shouldCancelActive = false;
        lock (stateLock)
        {
            if (disposed || !CanStartDecode())
                return Task.CompletedTask;

            if (decodeLoopActive || previewRunner.IsRunning)
            {
                Interlocked.Increment(ref previewRequestVersion);
                cache.MarkDirty();
                previewRefreshPending = true;
                shouldCancelActive = true;
            }
            else
            {
                if (!cache.ShouldScheduleRefresh(currentQuickKey))
                    return Task.CompletedTask;

                decodeLoopActive = true;
            }
        }

        if (shouldCancelActive)
        {
            previewRunner.Cancel();
            return Task.CompletedTask;
        }

        return RunDecodeLoopAsync(native, currentQuickKey);
    }

    public void Invalidate()
    {
        Interlocked.Increment(ref previewRequestVersion);
        bool isControllerDisposed;
        lock (stateLock)
        {
            isControllerDisposed = disposed;
            previewRefreshPending = false;
        }

        snapshotCapturer.CancelPending();
        uiDispatcher.CancelPendingBitmaps();
        Bitmap bitmapToDispose = cache.ClearAndTakeBitmap();
        previewRunner.Cancel();
        if (!isControllerDisposed)
            uiDispatcher.ClearPreviewDirect();
        bitmapToDispose?.Dispose();
    }

    public void HandleClose() => Invalidate();

    public bool TryCloneForExport(
        TextureNative_0015 native,
        out Bitmap bitmapCopy,
        out Exception cloneError,
        Func<Bitmap, Bitmap> cloneBitmap = null)
    {
        bool isDecodeRunning;
        lock (stateLock)
        {
            if (disposed)
            {
                bitmapCopy = null;
                cloneError = null;
                return false;
            }

            isDecodeRunning = decodeLoopActive || previewRunner.IsRunning;
        }

        return cache.TryCloneForExport(native, isDecodeRunning, out bitmapCopy, out cloneError, cloneBitmap);
    }

    public void Dispose()
    {
        lock (stateLock)
        {
            if (disposed)
                return;

            disposed = true;
            previewRefreshPending = false;
            Interlocked.Increment(ref previewRequestVersion);
        }

        snapshotCapturer.CancelPending();
        uiDispatcher.Dispose();
        previewRunner.Cancel();
        previewRunner.Dispose();
        cache.Dispose();
    }

    private bool CanStartDecode() =>
        !Volatile.Read(ref disposed) &&
        TextureEditorCoordinator.CanStartPreviewDecode(isClosed(), isDisposed(), isDisposing());

    private bool CanClearOnRollback() =>
        !Volatile.Read(ref disposed) && !isDisposed() && !isDisposing();

    private bool ShouldApplyResult(int requestVersion) =>
        !Volatile.Read(ref disposed) &&
        TextureEditorCoordinator.ShouldApplyPreviewResult(isClosed(), isDisposed(), isDisposing(), requestVersion, Volatile.Read(ref previewRequestVersion));

    private (bool Accepted, int RequestVersion) TryBeginSnapshotCapture()
    {
        lock (stateLock)
        {
            if (disposed)
                return (false, 0);

            int version = Interlocked.Increment(ref previewRequestVersion);
            previewRefreshPending = false;
            return (true, version);
        }
    }

    private async Task RunDecodeLoopAsync(TextureNative_0015 initialNative, TexturePreviewQuickKey initialQuickKey)
    {
        bool loopExitedCleanly = false;
        bool isInitialIteration = true;
        try
        {
            while (true)
            {
                bool hasSnapshot = false;
                TexturePreviewSnapshot snapshot = default;

                if (isInitialIteration)
                {
                    isInitialIteration = false;
                    TextureNative_0015 nativeToCapture = initialNative;
                    initialNative = null;
                    if (!CanStartDecode())
                        return;

                    int requestVersion = Interlocked.Increment(ref previewRequestVersion);
                    lock (stateLock)
                        previewRefreshPending = false;

                    hasSnapshot = snapshotCapturer.TryCaptureDirect(
                        nativeToCapture, initialQuickKey, requestVersion,
                        cache.CaptureDecodeContext, ClearDecodedPreview, out snapshot);
                }
                else
                {
                    SnapshotCaptureResult captureResult = await snapshotCapturer.CaptureOnUiThreadAsync(
                        CanStartDecode, () => Volatile.Read(ref disposed), TryBeginSnapshotCapture,
                        getLatestNative, ShouldApplyResult, cache.CaptureDecodeContext, ClearDecodedPreview).ConfigureAwait(false);

                    if (captureResult.Status == SnapshotCaptureStatus.PostFailed)
                        return;

                    if (captureResult.Status == SnapshotCaptureStatus.Captured)
                    {
                        snapshot = captureResult.Snapshot;
                        hasSnapshot = true;
                    }
                }

                if (hasSnapshot && ShouldApplyResult(snapshot.RequestVersion))
                    await DecodeAndDispatchAsync(snapshot).ConfigureAwait(false);

                bool shouldContinue;
                lock (stateLock)
                {
                    shouldContinue = previewRefreshPending && !disposed && CanStartDecode();
                    previewRefreshPending = false;
                    if (!shouldContinue)
                    {
                        decodeLoopActive = false;
                        loopExitedCleanly = true;
                    }
                }

                if (!shouldContinue)
                    return;
            }
        }
        finally
        {
            if (!loopExitedCleanly)
            {
                lock (stateLock)
                {
                    previewRefreshPending = false;
                    decodeLoopActive = false;
                }
            }
        }
    }

    private async Task DecodeAndDispatchAsync(TexturePreviewSnapshot snapshot)
    {
        try
        {
            TexturePreviewDecodeResult result = await previewRunner.RunAsync(
                (_, ct) => TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
                    snapshot.NativeBytes, snapshot.HasExistingBitmap, snapshot.PreviousFingerprint, decodeAsync, ct)).ConfigureAwait(false);

            Func<bool> shouldApply = () => ShouldApplyResult(snapshot.RequestVersion);
            if (result.SkippedDecode)
                uiDispatcher.PostApplyUnchangedMetadata(cache, result.Fingerprint, snapshot.QuickKey, shouldApply);
            else
                uiDispatcher.PostApplyDecodedPreview(cache, result.Bitmap, result.Fingerprint, snapshot.QuickKey, shouldApply, CanClearOnRollback);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
        }
        catch
        {
            ClearDecodedPreview(snapshot.RequestVersion);
        }
    }

    private void ClearDecodedPreview(int requestVersion) =>
        uiDispatcher.PostClearDecodedPreview(cache, () => ShouldApplyResult(requestVersion));
}
