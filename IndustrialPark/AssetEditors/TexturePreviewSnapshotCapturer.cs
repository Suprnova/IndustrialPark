using RenderWareFile.Sections;
using System;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors;

internal readonly record struct TexturePreviewSnapshot(
    TexturePreviewQuickKey QuickKey,
    byte[] NativeBytes,
    int RequestVersion,
    bool HasExistingBitmap,
    byte[] PreviousFingerprint);

internal enum SnapshotCaptureStatus
{
    Captured,
    Canceled,
    PostFailed,
}

internal readonly record struct SnapshotCaptureResult(
    SnapshotCaptureStatus Status,
    TexturePreviewSnapshot Snapshot = default);

internal sealed class TexturePreviewSnapshotCapturer
{
    private readonly object captureLock = new();
    private readonly TexturePreviewUiDispatcher uiDispatcher;

    private TaskCompletionSource<TexturePreviewSnapshot> pendingSnapshotCapture;

    public TexturePreviewSnapshotCapturer(TexturePreviewUiDispatcher uiDispatcher)
    {
        this.uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
    }

    public void CancelPending()
    {
        TaskCompletionSource<TexturePreviewSnapshot> captureToCancel;
        lock (captureLock)
        {
            captureToCancel = pendingSnapshotCapture;
            pendingSnapshotCapture = null;
        }

        captureToCancel?.TrySetCanceled();
    }

    public bool TryCaptureDirect(
        TextureNative_0015 nativeToCapture,
        TexturePreviewQuickKey quickKey,
        int requestVersion,
        Func<(bool HasExistingBitmap, byte[] PreviousFingerprint)> captureDecodeContext,
        Action<int> onCaptureError,
        out TexturePreviewSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(captureDecodeContext);
        ArgumentNullException.ThrowIfNull(onCaptureError);

        snapshot = default;
        var (hasExistingBitmap, previousFingerprint) = captureDecodeContext();
        try
        {
            byte[] nativeSnapshotBytes = TextureEditorCoordinator.CaptureTextureNativeBytes(nativeToCapture);
            snapshot = new TexturePreviewSnapshot(
                quickKey,
                nativeSnapshotBytes,
                requestVersion,
                hasExistingBitmap,
                previousFingerprint);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch
        {
            onCaptureError(requestVersion);
            return false;
        }
    }

    public async Task<SnapshotCaptureResult> CaptureOnUiThreadAsync(
        Func<bool> canStartDecode,
        Func<bool> isDisposed,
        Func<(bool Accepted, int RequestVersion)> tryBeginCapture,
        Func<TextureNative_0015> getLatestNative,
        Func<int, bool> shouldApplyResult,
        Func<(bool HasExistingBitmap, byte[] PreviousFingerprint)> captureDecodeContext,
        Action<int> onCaptureError)
    {
        ArgumentNullException.ThrowIfNull(canStartDecode);
        ArgumentNullException.ThrowIfNull(isDisposed);
        ArgumentNullException.ThrowIfNull(tryBeginCapture);
        ArgumentNullException.ThrowIfNull(getLatestNative);
        ArgumentNullException.ThrowIfNull(shouldApplyResult);
        ArgumentNullException.ThrowIfNull(captureDecodeContext);
        ArgumentNullException.ThrowIfNull(onCaptureError);

        var captureTcs = new TaskCompletionSource<TexturePreviewSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (captureLock)
        {
            if (isDisposed() || !canStartDecode())
                return new SnapshotCaptureResult(SnapshotCaptureStatus.Canceled);

            pendingSnapshotCapture = captureTcs;
        }

        UiPostStatus postStatus;
        try
        {
            postStatus = uiDispatcher.TryPost(() =>
            {
                int snapshotRequestVersion = 0;
                try
                {
                    if (!canStartDecode() || !IsPendingCapture(captureTcs))
                    {
                        captureTcs.TrySetCanceled();
                        return;
                    }

                    var (accepted, version) = tryBeginCapture();
                    if (!accepted || !IsPendingCapture(captureTcs))
                    {
                        captureTcs.TrySetCanceled();
                        return;
                    }

                    snapshotRequestVersion = version;

                    TextureNative_0015 latestNative = getLatestNative();
                    TexturePreviewQuickKey latestQuickKey = TextureEditorCoordinator.CapturePreviewQuickKey(latestNative);
                    byte[] latestNativeBytes = TextureEditorCoordinator.CaptureTextureNativeBytes(latestNative);

                    if (isDisposed() || !IsPendingCapture(captureTcs) || !shouldApplyResult(snapshotRequestVersion))
                    {
                        captureTcs.TrySetCanceled();
                        return;
                    }

                    var (hasExistingBitmap, previousFingerprint) = captureDecodeContext();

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
                        onCaptureError(snapshotRequestVersion);
                    captureTcs.TrySetCanceled();
                }
            });
        }
        catch
        {
            ClearPendingSnapshotCapture(captureTcs);
            captureTcs.TrySetCanceled();
            throw;
        }

        if (postStatus != UiPostStatus.Posted)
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

    private bool IsPendingCapture(TaskCompletionSource<TexturePreviewSnapshot> captureTcs)
    {
        lock (captureLock)
            return ReferenceEquals(pendingSnapshotCapture, captureTcs);
    }

    private void ClearPendingSnapshotCapture(TaskCompletionSource<TexturePreviewSnapshot> captureTcs)
    {
        lock (captureLock)
        {
            if (ReferenceEquals(pendingSnapshotCapture, captureTcs))
                pendingSnapshotCapture = null;
        }
    }
}
