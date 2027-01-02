using System;

namespace IndustrialPark.AssetEditors;

internal sealed class AssetReferenceGridWindowLifecycleCoordinator : IDisposable
{
    private readonly Func<bool> isOwnerAlive;
    private readonly Func<bool> isViewAlive;
    private readonly Func<IntPtr> getViewHandle;
    private readonly Action<IntPtr> assignHandle;
    private readonly Action releaseHandle;
    private readonly Action unsubscribeEvents;
    private readonly Action disposeResources;
    private bool isDisposed;
    private bool isAttached;
    private IntPtr attachedHandle;

    public AssetReferenceGridWindowLifecycleCoordinator(
        Func<bool> isOwnerAlive,
        Func<bool> isViewAlive,
        Func<IntPtr> getViewHandle,
        Action<IntPtr> assignHandle,
        Action releaseHandle,
        Action unsubscribeEvents,
        Action disposeResources)
    {
        this.isOwnerAlive = isOwnerAlive ?? throw new ArgumentNullException(nameof(isOwnerAlive));
        this.isViewAlive = isViewAlive ?? throw new ArgumentNullException(nameof(isViewAlive));
        this.getViewHandle = getViewHandle ?? throw new ArgumentNullException(nameof(getViewHandle));
        this.assignHandle = assignHandle ?? throw new ArgumentNullException(nameof(assignHandle));
        this.releaseHandle = releaseHandle ?? throw new ArgumentNullException(nameof(releaseHandle));
        this.unsubscribeEvents = unsubscribeEvents ?? throw new ArgumentNullException(nameof(unsubscribeEvents));
        this.disposeResources = disposeResources ?? throw new ArgumentNullException(nameof(disposeResources));
    }

    public bool IsDisposed => isDisposed;

    public bool IsAttached => isAttached;

    public IntPtr AttachedHandle => attachedHandle;

    public bool CanInteract => !isDisposed && isAttached && isOwnerAlive() && isViewAlive();

    public bool OnViewHandleCreated()
    {
        if (isDisposed || !isOwnerAlive() || !isViewAlive())
            return false;

        IntPtr handle = getViewHandle();
        if (handle == IntPtr.Zero)
            return false;

        if (isAttached)
        {
            if (attachedHandle == handle)
                return false;

            DetachCore();
        }

        assignHandle(handle);
        isAttached = true;
        attachedHandle = handle;
        return true;
    }

    public bool OnViewHandleDestroyed()
    {
        if (isDisposed || !isAttached)
            return false;

        DetachCore();
        return true;
    }

    public void Dispose()
    {
        if (isDisposed)
            return;

        isDisposed = true;
        bool wasAttached = isAttached;
        isAttached = false;
        attachedHandle = IntPtr.Zero;

        try
        {
            unsubscribeEvents();
        }
        finally
        {
            try
            {
                disposeResources();
            }
            finally
            {
                if (wasAttached)
                    releaseHandle();
            }
        }
    }

    private void DetachCore()
    {
        isAttached = false;
        attachedHandle = IntPtr.Zero;
        releaseHandle();
    }
}
