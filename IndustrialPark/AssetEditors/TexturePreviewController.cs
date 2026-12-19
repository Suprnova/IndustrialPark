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

    private Bitmap cachedBitmap;
    private byte[] lastDecodedFingerprint;
    private TexturePreviewQuickKey? lastDecodedQuickKey;
    private bool previewDirty = true;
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
        bool isControllerDisposed;
        lock (stateLock)
        {
            isControllerDisposed = disposed;
            previewRefreshPending = false;
            bitmapToDispose = cachedBitmap;
            cachedBitmap = null;
            lastDecodedFingerprint = null;
            lastDecodedQuickKey = null;
            previewDirty = true;
        }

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
        lock (stateLock)
        {
            if (disposed)
                return;

            disposed = true;
            previewRefreshPending = false;
            Interlocked.Increment(ref previewRequestVersion);
            bitmapToDispose = cachedBitmap;
            cachedBitmap = null;
            lastDecodedFingerprint = null;
            lastDecodedQuickKey = null;
            previewDirty = true;
        }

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

    private async Task RunDecodeLoopAsync(TextureNative_0015 native, TexturePreviewQuickKey quickKey)
    {
        bool loopExitedCleanly = false;
        try
        {
            while (true)
            {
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
                    byte[] nativeSnapshotBytes = TextureEditorCoordinator.CaptureTextureNativeBytes(native);
                    TexturePreviewDecodeResult result = await previewRunner.RunAsync(
                        (_, ct) => TextureEditorCoordinator.EvaluateAndDecodePreviewAsync(
                            nativeSnapshotBytes,
                            hasExistingBitmap,
                            previousFingerprint,
                            decodeAsync,
                            ct)).ConfigureAwait(false);

                    if (result.SkippedDecode)
                    {
                        ApplyUnchangedPreviewMetadata(requestVersion, result.Fingerprint, quickKey);
                    }
                    else
                    {
                        ApplyDecodedPreview(result.Bitmap, requestVersion, result.Fingerprint, quickKey);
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
                    ClearDecodedPreview(requestVersion);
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

                native = getLatestNative();
                quickKey = TextureEditorCoordinator.CapturePreviewQuickKey(native);
            }
        }
        finally
        {
            if (!loopExitedCleanly)
            {
                lock (stateLock)
                {
                    decodeLoopActive = false;
                }
            }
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

        bool posted = postToUi(() =>
        {
            if (!ShouldApplyResult(requestVersion))
            {
                bitmap?.Dispose();
                return;
            }

            applyPreviewImage(bitmap);
            Bitmap previousBitmap;
            lock (stateLock)
            {
                if (!ShouldApplyResult(requestVersion))
                {
                    bitmap?.Dispose();
                    return;
                }

                previousBitmap = cachedBitmap;
                cachedBitmap = bitmap;
                lastDecodedFingerprint = fingerprint;
                lastDecodedQuickKey = quickKey;
                previewDirty = false;
            }

            previousBitmap?.Dispose();
        });

        if (!posted)
            bitmap?.Dispose();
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
