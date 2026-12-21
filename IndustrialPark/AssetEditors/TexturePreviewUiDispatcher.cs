using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;

namespace IndustrialPark.ArchiveEditors;

internal enum UiPostStatus
{
    Posted,
    Rejected,
    TeardownException,
}

internal sealed class TexturePreviewUiDispatcher : IDisposable
{
    private sealed class PendingBitmapLease(Bitmap bitmap)
    {
        private Bitmap bitmap = bitmap;

        public Bitmap TryClaim() => Interlocked.Exchange(ref bitmap, null);
    }

    private readonly Func<Action, bool> postToUi;
    private readonly Action<Bitmap> applyPreviewImage;
    private readonly Action clearPreviewImage;
    private readonly object pendingBitmapsLock = new();
    private readonly HashSet<PendingBitmapLease> pendingBitmaps = new();

    private bool disposed;

    public TexturePreviewUiDispatcher(
        Func<Action, bool> postToUi,
        Action<Bitmap> applyPreviewImage,
        Action clearPreviewImage)
    {
        this.postToUi = postToUi ?? throw new ArgumentNullException(nameof(postToUi));
        this.applyPreviewImage = applyPreviewImage ?? throw new ArgumentNullException(nameof(applyPreviewImage));
        this.clearPreviewImage = clearPreviewImage ?? throw new ArgumentNullException(nameof(clearPreviewImage));
    }

    public void CancelPendingBitmaps() => DisposeTrackedBitmaps(markDisposed: false);

    public void Dispose() => DisposeTrackedBitmaps(markDisposed: true);

    public UiPostStatus TryPost(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        bool entered = false;
        try
        {
            bool posted = postToUi(() =>
            {
                entered = true;
                action();
            });
            return posted ? UiPostStatus.Posted : UiPostStatus.Rejected;
        }
        catch (ObjectDisposedException) when (!entered)
        {
            return UiPostStatus.TeardownException;
        }
        catch (InvalidOperationException) when (!entered)
        {
            return UiPostStatus.TeardownException;
        }
    }

    public void ClearPreviewDirect() => clearPreviewImage();

    public UiPostStatus PostApplyUnchangedMetadata(
        TexturePreviewCache cache,
        byte[] fingerprint,
        TexturePreviewQuickKey quickKey,
        Func<bool> shouldApply)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(shouldApply);

        if (!shouldApply())
            return UiPostStatus.Rejected;

        return TryPost(() =>
        {
            if (!shouldApply())
                return;

            cache.TryApplyUnchangedMetadata(fingerprint, quickKey, shouldApply);
        });
    }

    public UiPostStatus PostApplyDecodedPreview(
        TexturePreviewCache cache,
        Bitmap bitmap,
        byte[] fingerprint,
        TexturePreviewQuickKey quickKey,
        Func<bool> shouldApply,
        Func<bool> canClearOnRollback)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(shouldApply);
        ArgumentNullException.ThrowIfNull(canClearOnRollback);

        if (Volatile.Read(ref disposed) || !shouldApply())
        {
            bitmap?.Dispose();
            return UiPostStatus.Rejected;
        }

        PendingBitmapLease lease = null;
        bool isDisposed;
        lock (pendingBitmapsLock)
        {
            isDisposed = disposed;
            if (!isDisposed && bitmap != null)
            {
                lease = new PendingBitmapLease(bitmap);
                pendingBitmaps.Add(lease);
            }
        }

        if (isDisposed)
        {
            bitmap?.Dispose();
            return UiPostStatus.Rejected;
        }

        bool delegateEntered = false;
        UiPostStatus status = UiPostStatus.Rejected;
        try
        {
            status = TryPost(() =>
            {
                delegateEntered = true;

                Bitmap claimedBitmap = null;
                if (lease != null)
                {
                    claimedBitmap = TryClaimAndUntrack(lease);
                    if (claimedBitmap == null)
                        return;
                }

                if (!shouldApply())
                {
                    claimedBitmap?.Dispose();
                    return;
                }

                bool applyInvoked = false;
                bool ownershipTransferred = false;
                Bitmap previousBitmap = null;
                try
                {
                    applyInvoked = true;
                    applyPreviewImage(claimedBitmap);
                    ownershipTransferred = cache.TryApplyDecodedBitmap(
                        claimedBitmap,
                        fingerprint,
                        quickKey,
                        shouldApply,
                        out previousBitmap);
                }
                finally
                {
                    if (!ownershipTransferred)
                    {
                        try
                        {
                            if (applyInvoked && canClearOnRollback())
                                clearPreviewImage();
                        }
                        catch
                        {
                        }
                        finally
                        {
                            claimedBitmap?.Dispose();
                        }
                    }
                }

                previousBitmap?.Dispose();
            });
            return status;
        }
        finally
        {
            if (lease != null && status != UiPostStatus.Posted && !delegateEntered)
                TryClaimAndUntrack(lease)?.Dispose();
        }
    }

    public UiPostStatus PostClearDecodedPreview(
        TexturePreviewCache cache,
        Func<bool> shouldApply)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(shouldApply);

        if (!shouldApply())
            return UiPostStatus.Rejected;

        UiPostStatus status = TryPost(() =>
        {
            if (!shouldApply())
                return;

            clearPreviewImage();
            if (cache.TryClearAndTakeBitmap(shouldApply, out Bitmap previousBitmap))
                previousBitmap?.Dispose();
        });

        if (status != UiPostStatus.Posted)
            cache.ClearAndTakeBitmap()?.Dispose();

        return status;
    }

    private Bitmap TryClaimAndUntrack(PendingBitmapLease lease)
    {
        Bitmap claimed = lease.TryClaim();
        lock (pendingBitmapsLock)
            pendingBitmaps.Remove(lease);
        return claimed;
    }

    private void DisposeTrackedBitmaps(bool markDisposed)
    {
        PendingBitmapLease[] leasesToDispose;
        lock (pendingBitmapsLock)
        {
            if (markDisposed)
                disposed = true;

            if (pendingBitmaps.Count == 0)
                return;

            leasesToDispose = new PendingBitmapLease[pendingBitmaps.Count];
            pendingBitmaps.CopyTo(leasesToDispose);
            pendingBitmaps.Clear();
        }

        foreach (PendingBitmapLease lease in leasesToDispose)
            lease.TryClaim()?.Dispose();
    }
}
