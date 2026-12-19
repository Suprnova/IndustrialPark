using IndustrialPark.Archives;
using IndustrialPark.Async;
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
    private readonly Func<bool> isClosed;
    private readonly Func<bool> isDisposed;
    private readonly Func<bool> isDisposing;
    private readonly Func<TextureNative_0015> getLatestNative;
    private readonly Func<Action, bool> postToUi;
    private readonly Action<Bitmap> applyPreviewImage;
    private readonly Action clearPreviewImage;
    private readonly Func<TextureNative_0015, CancellationToken, Task<Bitmap>> decodeAsync;

    private readonly record struct TexturePreviewSnapshot(
        TexturePreviewQuickKey QuickKey,
        byte[] NativeBytes,
        int RequestVersion,
        bool HasExistingBitmap,
        byte[] PreviousFingerprint);

    private enum SnapshotCaptureStatus
    {
        Captured,
        Canceled,
        PostFailed,
    }

    private readonly record struct SnapshotCaptureResult(
        SnapshotCaptureStatus Status,
        TexturePreviewSnapshot Snapshot = default);

    private Bitmap cachedBitmap;
    private byte[] lastDecodedFingerprint;
    private TexturePreviewQuickKey? lastDecodedQuickKey;
    private bool previewDirty = true;
    private int previewRequestVersion;
    private bool previewRefreshPending;
    private bool decodeLoopActive;
    private TaskCompletionSource<TexturePreviewSnapshot> pendingSnapshotCapture;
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
        this.postToUi = postToUi ?? throw new ArgumentNullException(nameof(postToUi));
        this.applyPreviewImage = applyPreviewImage ?? throw new ArgumentNullException(nameof(applyPreviewImage));
        this.clearPreviewImage = clearPreviewImage ?? throw new ArgumentNullException(nameof(clearPreviewImage));
        this.decodeAsync = decodeAsync ?? TextureConverter.GetTextureAsBitmapAsync;
    }

    public bool IsRunning => previewRunner.IsRunning;

    internal bool IsPreviewDirty
    {
        get
        {
            lock (stateLock)
                return previewDirty;
        }
    }

    internal bool HasCachedBitmap
    {
        get
        {
            lock (stateLock)
                return cachedBitmap != null;
        }
    }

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
                previewDirty = true;
                previewRefreshPending = true;
                shouldCancelActive = true;
            }
            else
            {
                if (!TextureEditorCoordinator.ShouldSchedulePreviewRefresh(
                    cachedBitmap != null,
                    lastDecodedFingerprint,
                    lastDecodedQuickKey,
                    currentQuickKey,
                    previewDirty))
                {
                    return Task.CompletedTask;
                }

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
        Bitmap bitmapToDispose;
        TaskCompletionSource<TexturePreviewSnapshot> snapshotCaptureToCancel;
        bool isControllerDisposed;
        lock (stateLock)
        {
            isControllerDisposed = disposed;
            previewRefreshPending = false;
            snapshotCaptureToCancel = pendingSnapshotCapture;
            pendingSnapshotCapture = null;
            bitmapToDispose = cachedBitmap;
            cachedBitmap = null;
            lastDecodedFingerprint = null;
            lastDecodedQuickKey = null;
            previewDirty = true;
        }

        snapshotCaptureToCancel?.TrySetCanceled();
        previewRunner.Cancel();
        if (!isControllerDisposed)
            clearPreviewImage();
        bitmapToDispose?.Dispose();
    }

    public void HandleClose()
    {
        Invalidate();
    }

    public bool TryCloneForExport(
        TextureNative_0015 native,
        out Bitmap bitmapCopy,
        out Exception cloneError,
        Func<Bitmap, Bitmap> cloneBitmap = null)
    {
        bitmapCopy = null;
        cloneError = null;

        TexturePreviewQuickKey currentQuickKey = TextureEditorCoordinator.CapturePreviewQuickKey(native);
        Bitmap sourceBitmap;
        lock (stateLock)
        {
            if (disposed ||
                !TextureEditorCoordinator.CanReusePreviewBitmapForExport(
                    cachedBitmap != null,
                    previewDirty,
                    decodeLoopActive || previewRunner.IsRunning,
                    lastDecodedQuickKey,
                    currentQuickKey))
            {
                return false;
            }

            sourceBitmap = cachedBitmap;
        }

        return TextureEditorCoordinator.TryClonePreviewBitmap(
            sourceBitmap,
            out bitmapCopy,
            out cloneError,
            cloneBitmap);
    }

    public void Dispose()
    {
        Bitmap bitmapToDispose;
        TaskCompletionSource<TexturePreviewSnapshot> snapshotCaptureToCancel;
        lock (stateLock)
        {
            if (disposed)
                return;

            disposed = true;
            previewRefreshPending = false;
            Interlocked.Increment(ref previewRequestVersion);
            snapshotCaptureToCancel = pendingSnapshotCapture;
            pendingSnapshotCapture = null;
            bitmapToDispose = cachedBitmap;
            cachedBitmap = null;
            lastDecodedFingerprint = null;
            lastDecodedQuickKey = null;
            previewDirty = true;
        }

        snapshotCaptureToCancel?.TrySetCanceled();
        previewRunner.Cancel();
        previewRunner.Dispose();
        bitmapToDispose?.Dispose();
    }

    private bool CanStartDecode() =>
        !Volatile.Read(ref disposed) &&
        TextureEditorCoordinator.CanStartPreviewDecode(isClosed(), isDisposed(), isDisposing());

    private bool ShouldApplyResult(int requestVersion) =>
        !Volatile.Read(ref disposed) &&
        TextureEditorCoordinator.ShouldApplyPreviewResult(
            isClosed(),
            isDisposed(),
            isDisposing(),
            requestVersion,
            Volatile.Read(ref previewRequestVersion));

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
                    bool hasExistingBitmap;
                    byte[] previousFingerprint;
                    lock (stateLock)
                    {
                        previewRefreshPending = false;
                        hasExistingBitmap = cachedBitmap != null;
                        previousFingerprint = lastDecodedFingerprint;
                    }

                    try
                    {
                        byte[] nativeSnapshotBytes = TextureEditorCoordinator.CaptureTextureNativeBytes(nativeToCapture);
                        snapshot = new TexturePreviewSnapshot(
                            initialQuickKey,
                            nativeSnapshotBytes,
                            requestVersion,
                            hasExistingBitmap,
                            previousFingerprint);
                        hasSnapshot = true;
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                    catch
                    {
                        ClearDecodedPreview(requestVersion);
                    }
                }
                else
                {
                    SnapshotCaptureResult captureResult = await CaptureSnapshotOnUiThreadAsync().ConfigureAwait(false);
                    if (captureResult.Status == SnapshotCaptureStatus.PostFailed)
                        return;

                    if (captureResult.Status == SnapshotCaptureStatus.Captured)
                    {
                        snapshot = captureResult.Snapshot;
                        hasSnapshot = true;
                    }
                }

                if (hasSnapshot && ShouldApplyResult(snapshot.RequestVersion))
                {
                    try
                    {
                        TexturePreviewDecodeResult result = await previewRunner.RunAsync(
                            (_, ct) => TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
                                snapshot.NativeBytes,
                                snapshot.HasExistingBitmap,
                                snapshot.PreviousFingerprint,
                                decodeAsync,
                                ct)).ConfigureAwait(false);

                        if (result.SkippedDecode)
                        {
                            ApplyUnchangedPreviewMetadata(snapshot.RequestVersion, result.Fingerprint, snapshot.QuickKey);
                        }
                        else
                        {
                            ApplyDecodedPreview(result.Bitmap, snapshot.RequestVersion, result.Fingerprint, snapshot.QuickKey);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                    catch
                    {
                        ClearDecodedPreview(snapshot.RequestVersion);
                    }
                }

                bool shouldContinue;
                lock (stateLock)
                {
                    shouldContinue = previewRefreshPending && !disposed && CanStartDecode();
                    if (shouldContinue)
                    {
                        previewRefreshPending = false;
                    }
                    else
                    {
                        previewRefreshPending = false;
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

    private async Task<SnapshotCaptureResult> CaptureSnapshotOnUiThreadAsync()
    {
        var captureTcs = new TaskCompletionSource<TexturePreviewSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (stateLock)
        {
            if (disposed || !CanStartDecode())
                return new SnapshotCaptureResult(SnapshotCaptureStatus.Canceled);

            pendingSnapshotCapture = captureTcs;
        }

        bool posted;
        try
        {
            posted = postToUi(() =>
            {
                int snapshotRequestVersion = 0;
                try
                {
                    if (!CanStartDecode())
                    {
                        captureTcs.TrySetCanceled();
                        return;
                    }

                    lock (stateLock)
                    {
                        if (disposed || !ReferenceEquals(pendingSnapshotCapture, captureTcs))
                        {
                            captureTcs.TrySetCanceled();
                            return;
                        }

                        snapshotRequestVersion = Interlocked.Increment(ref previewRequestVersion);
                        previewRefreshPending = false;
                    }

                    TextureNative_0015 latestNative = getLatestNative();
                    TexturePreviewQuickKey latestQuickKey = TextureEditorCoordinator.CapturePreviewQuickKey(latestNative);
                    byte[] latestNativeBytes = TextureEditorCoordinator.CaptureTextureNativeBytes(latestNative);

                    bool hasExistingBitmap;
                    byte[] previousFingerprint;
                    lock (stateLock)
                    {
                        if (disposed ||
                            !ReferenceEquals(pendingSnapshotCapture, captureTcs) ||
                            !ShouldApplyResult(snapshotRequestVersion))
                        {
                            captureTcs.TrySetCanceled();
                            return;
                        }

                        hasExistingBitmap = cachedBitmap != null;
                        previousFingerprint = lastDecodedFingerprint;
                    }

                    captureTcs.TrySetResult(new TexturePreviewSnapshot(
                        latestQuickKey,
                        latestNativeBytes,
                        snapshotRequestVersion,
                        hasExistingBitmap,
                        previousFingerprint));
                }
                catch (OperationCanceledException)
                {
                    captureTcs.TrySetCanceled();
                }
                catch (ObjectDisposedException)
                {
                    captureTcs.TrySetCanceled();
                }
                catch
                {
                    if (snapshotRequestVersion != 0)
                        ClearDecodedPreview(snapshotRequestVersion);
                    captureTcs.TrySetCanceled();
                }
            });
        }
        catch (ObjectDisposedException)
        {
            ClearPendingSnapshotCapture(captureTcs);
            captureTcs.TrySetCanceled();
            return new SnapshotCaptureResult(SnapshotCaptureStatus.PostFailed);
        }
        catch (InvalidOperationException)
        {
            ClearPendingSnapshotCapture(captureTcs);
            captureTcs.TrySetCanceled();
            return new SnapshotCaptureResult(SnapshotCaptureStatus.PostFailed);
        }
        catch
        {
            ClearPendingSnapshotCapture(captureTcs);
            captureTcs.TrySetCanceled();
            throw;
        }

        if (!posted)
        {
            ClearPendingSnapshotCapture(captureTcs);
            captureTcs.TrySetCanceled();
            return new SnapshotCaptureResult(SnapshotCaptureStatus.PostFailed);
        }

        try
        {
            TexturePreviewSnapshot snapshot = await captureTcs.Task.ConfigureAwait(false);
            return new SnapshotCaptureResult(SnapshotCaptureStatus.Captured, snapshot);
        }
        catch (OperationCanceledException)
        {
            return new SnapshotCaptureResult(SnapshotCaptureStatus.Canceled);
        }
        finally
        {
            ClearPendingSnapshotCapture(captureTcs);
        }
    }

    private void ClearPendingSnapshotCapture(TaskCompletionSource<TexturePreviewSnapshot> captureTcs)
    {
        lock (stateLock)
        {
            if (ReferenceEquals(pendingSnapshotCapture, captureTcs))
                pendingSnapshotCapture = null;
        }
    }

    private void ApplyUnchangedPreviewMetadata(int requestVersion, byte[] fingerprint, TexturePreviewQuickKey quickKey)
    {
        if (!ShouldApplyResult(requestVersion))
            return;

        postToUi(() =>
        {
            if (!ShouldApplyResult(requestVersion))
                return;

            lock (stateLock)
            {
                if (!ShouldApplyResult(requestVersion))
                    return;

                lastDecodedFingerprint = fingerprint;
                lastDecodedQuickKey = quickKey;
                previewDirty = false;
            }
        });
    }

    private void ApplyDecodedPreview(Bitmap bitmap, int requestVersion, byte[] fingerprint, TexturePreviewQuickKey quickKey)
    {
        if (!ShouldApplyResult(requestVersion))
        {
            bitmap?.Dispose();
            return;
        }

        bool delegateEntered = false;
        bool posted = false;
        try
        {
            posted = postToUi(() =>
            {
                delegateEntered = true;
                if (!ShouldApplyResult(requestVersion))
                {
                    bitmap?.Dispose();
                    return;
                }

                bool applyInvoked = false;
                bool ownershipTransferred = false;
                Bitmap previousBitmap = null;
                try
                {
                    applyInvoked = true;
                    applyPreviewImage(bitmap);

                    lock (stateLock)
                    {
                        if (!ShouldApplyResult(requestVersion))
                            return;

                        previousBitmap = cachedBitmap;
                        cachedBitmap = bitmap;
                        lastDecodedFingerprint = fingerprint;
                        lastDecodedQuickKey = quickKey;
                        previewDirty = false;
                        ownershipTransferred = true;
                    }
                }
                finally
                {
                    if (!ownershipTransferred)
                    {
                        try
                        {
                            if (applyInvoked && !Volatile.Read(ref disposed) && !isDisposed() && !isDisposing())
                                clearPreviewImage();
                        }
                        catch
                        {
                        }
                        finally
                        {
                            bitmap?.Dispose();
                        }
                    }
                }

                previousBitmap?.Dispose();
            });
        }
        finally
        {
            if (!posted && !delegateEntered)
                bitmap?.Dispose();
        }
    }

    private void ClearDecodedPreview(int requestVersion)
    {
        if (!ShouldApplyResult(requestVersion))
            return;

        postToUi(() =>
        {
            if (!ShouldApplyResult(requestVersion))
                return;

            clearPreviewImage();
            Bitmap previousBitmap;
            lock (stateLock)
            {
                if (!ShouldApplyResult(requestVersion))
                    return;

                previousBitmap = cachedBitmap;
                cachedBitmap = null;
                lastDecodedFingerprint = null;
                lastDecodedQuickKey = null;
                previewDirty = true;
            }

            previousBitmap?.Dispose();
        });
    }
}
