using System;
using System.Drawing;

namespace IndustrialPark.ArchiveEditors;

internal enum UiPostStatus
{
    Posted,
    Rejected,
    TeardownException,
}

internal sealed class TexturePreviewUiDispatcher
{
    private readonly Func<Action, bool> postToUi;
    private readonly Action<Bitmap> applyPreviewImage;
    private readonly Action clearPreviewImage;

    public TexturePreviewUiDispatcher(
        Func<Action, bool> postToUi,
        Action<Bitmap> applyPreviewImage,
        Action clearPreviewImage)
    {
        this.postToUi = postToUi ?? throw new ArgumentNullException(nameof(postToUi));
        this.applyPreviewImage = applyPreviewImage ?? throw new ArgumentNullException(nameof(applyPreviewImage));
        this.clearPreviewImage = clearPreviewImage ?? throw new ArgumentNullException(nameof(clearPreviewImage));
    }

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

        if (!shouldApply())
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
                if (!shouldApply())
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
                    ownershipTransferred = cache.TryApplyDecodedBitmap(
                        bitmap,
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
                            bitmap?.Dispose();
                        }
                    }
                }

                previousBitmap?.Dispose();
            });
            return status;
        }
        finally
        {
            if (status != UiPostStatus.Posted && !delegateEntered)
                bitmap?.Dispose();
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
}
