using RenderWareFile.Sections;
using System;
using System.Drawing;

namespace IndustrialPark.ArchiveEditors;

internal sealed class TexturePreviewCache : IDisposable
{
    private readonly object cacheLock = new();

    private Bitmap cachedBitmap;
    private byte[] lastDecodedFingerprint;
    private TexturePreviewQuickKey? lastDecodedQuickKey;
    private bool previewDirty = true;
    private bool disposed;

    public bool IsPreviewDirty
    {
        get
        {
            lock (cacheLock)
                return previewDirty;
        }
    }

    public bool HasCachedBitmap
    {
        get
        {
            lock (cacheLock)
                return cachedBitmap != null;
        }
    }

    public TexturePreviewQuickKey? LastDecodedQuickKey
    {
        get
        {
            lock (cacheLock)
                return lastDecodedQuickKey;
        }
    }

    public bool ShouldScheduleRefresh(TexturePreviewQuickKey currentQuickKey)
    {
        lock (cacheLock)
        {
            if (disposed)
                return false;

            return TextureEditorCoordinator.ShouldSchedulePreviewRefresh(
                cachedBitmap != null,
                lastDecodedFingerprint,
                lastDecodedQuickKey,
                currentQuickKey,
                previewDirty);
        }
    }

    public void MarkDirty()
    {
        lock (cacheLock)
            previewDirty = true;
    }

    public (bool HasExistingBitmap, byte[] PreviousFingerprint) CaptureDecodeContext()
    {
        lock (cacheLock)
            return (cachedBitmap != null, lastDecodedFingerprint);
    }

    public bool TryApplyDecodedBitmap(
        Bitmap bitmap,
        byte[] fingerprint,
        TexturePreviewQuickKey quickKey,
        Func<bool> shouldApply,
        out Bitmap previousBitmap)
    {
        ArgumentNullException.ThrowIfNull(shouldApply);

        lock (cacheLock)
        {
            if (disposed || !shouldApply())
            {
                previousBitmap = null;
                return false;
            }

            previousBitmap = cachedBitmap;
            cachedBitmap = bitmap;
            lastDecodedFingerprint = fingerprint;
            lastDecodedQuickKey = quickKey;
            previewDirty = false;
            return true;
        }
    }

    public bool TryApplyUnchangedMetadata(
        byte[] fingerprint,
        TexturePreviewQuickKey quickKey,
        Func<bool> shouldApply)
    {
        ArgumentNullException.ThrowIfNull(shouldApply);

        lock (cacheLock)
        {
            if (disposed || !shouldApply())
                return false;

            lastDecodedFingerprint = fingerprint;
            lastDecodedQuickKey = quickKey;
            previewDirty = false;
            return true;
        }
    }

    public Bitmap ClearAndTakeBitmap()
    {
        lock (cacheLock)
        {
            Bitmap previousBitmap = cachedBitmap;
            cachedBitmap = null;
            lastDecodedFingerprint = null;
            lastDecodedQuickKey = null;
            previewDirty = true;
            return previousBitmap;
        }
    }

    public bool TryClearAndTakeBitmap(Func<bool> shouldClear, out Bitmap previousBitmap)
    {
        lock (cacheLock)
        {
            if (shouldClear != null && !shouldClear())
            {
                previousBitmap = null;
                return false;
            }

            previousBitmap = cachedBitmap;
            cachedBitmap = null;
            lastDecodedFingerprint = null;
            lastDecodedQuickKey = null;
            previewDirty = true;
            return true;
        }
    }

    public bool TryCloneForExport(
        TextureNative_0015 native,
        bool isDecodeRunning,
        out Bitmap bitmapCopy,
        out Exception cloneError,
        Func<Bitmap, Bitmap> cloneBitmap = null)
    {
        bitmapCopy = null;
        cloneError = null;

        TexturePreviewQuickKey currentQuickKey = TextureEditorCoordinator.CapturePreviewQuickKey(native);
        Bitmap sourceBitmap;
        lock (cacheLock)
        {
            if (disposed ||
                !TextureEditorCoordinator.CanReusePreviewBitmapForExport(
                    cachedBitmap != null,
                    previewDirty,
                    isDecodeRunning,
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
        lock (cacheLock)
        {
            if (disposed)
                return;

            disposed = true;
            bitmapToDispose = cachedBitmap;
            cachedBitmap = null;
            lastDecodedFingerprint = null;
            lastDecodedQuickKey = null;
            previewDirty = true;
        }

        bitmapToDispose?.Dispose();
    }
}
