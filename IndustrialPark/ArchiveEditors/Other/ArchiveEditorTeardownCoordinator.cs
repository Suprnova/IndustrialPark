using System;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed class ArchiveEditorTeardownCoordinator
{
    private readonly object gate = new();
    private readonly Func<bool> hasActiveOperation;
    private readonly Action cancelOperations;
    private readonly Func<CancellationToken, Task> cancelAndDrainAsync;
    private readonly Action disposeUiResources;
    private readonly Action<bool> disposeArchiveAndSubscriptions;
    private readonly Action disposeCoordinators;
    private readonly Func<Action, bool> tryPostToUiThread;
    private readonly Action onDeferredArchiveDisposalSkipped;
    private readonly Action unregisterArchiveSubscriptions;

    private bool isClosing;
    private bool uiResourcesDisposed;
    private bool archiveDisposed;
    private bool coordinatorsDisposed;
    private bool deferredArchiveDisposalSkipped;
    private bool deferredDrainAttached;
    private Task activeCloseTask;

    public ArchiveEditorTeardownCoordinator(
        Func<bool> hasActiveOperation,
        Action cancelOperations,
        Func<CancellationToken, Task> cancelAndDrainAsync,
        Action disposeUiResources,
        Action<bool> disposeArchiveAndSubscriptions,
        Action disposeCoordinators,
        Func<Action, bool> tryPostToUiThread = null,
        Action onDeferredArchiveDisposalSkipped = null,
        Action unregisterArchiveSubscriptions = null)
    {
        this.hasActiveOperation = hasActiveOperation ?? (() => false);
        this.cancelOperations = cancelOperations;
        this.cancelAndDrainAsync = cancelAndDrainAsync ?? (_ => Task.CompletedTask);
        this.disposeUiResources = disposeUiResources;
        this.disposeArchiveAndSubscriptions = disposeArchiveAndSubscriptions;
        this.disposeCoordinators = disposeCoordinators;
        this.tryPostToUiThread = tryPostToUiThread;
        this.onDeferredArchiveDisposalSkipped = onDeferredArchiveDisposalSkipped;
        this.unregisterArchiveSubscriptions = unregisterArchiveSubscriptions;
    }

    public bool IsClosing
    {
        get
        {
            lock (gate)
                return isClosing;
        }
    }

    public bool IsTeardownComplete
    {
        get
        {
            lock (gate)
                return uiResourcesDisposed && archiveDisposed && coordinatorsDisposed;
        }
    }

    public bool DeferredArchiveDisposalSkipped
    {
        get
        {
            lock (gate)
                return deferredArchiveDisposalSkipped;
        }
    }

    public void BeginClosing()
    {
        lock (gate)
            isClosing = true;
    }

    public Task CloseAsync(bool showProgressBar, CancellationToken cancellationToken = default)
    {
        Task existingTask;
        lock (gate)
        {
            isClosing = true;
            if (uiResourcesDisposed && archiveDisposed && coordinatorsDisposed)
                return Task.CompletedTask;

            if (activeCloseTask != null)
            {
                existingTask = activeCloseTask;
            }
            else
            {
                activeCloseTask = ExecuteCloseAsync(showProgressBar);
                existingTask = activeCloseTask;
            }
        }

        return cancellationToken.CanBeCanceled
            ? existingTask.WaitAsync(cancellationToken)
            : existingTask;
    }

    public void CompleteCloseSynchronously(bool showProgressBar)
    {
        BeginClosing();
        cancelOperations?.Invoke();
        DisposeUiResourcesOnce();
        DisposeArchiveAndCoordinatorsOnce(showProgressBar);
    }

    public void DisposeSynchronously()
    {
        BeginClosing();
        DisposeUiResourcesOnce();

        lock (gate)
        {
            if ((archiveDisposed && coordinatorsDisposed) || deferredDrainAttached)
                return;
        }

        if (!hasActiveOperation())
        {
            cancelOperations?.Invoke();
            DisposeArchiveAndCoordinatorsOnce(showProgressBar: false);
            return;
        }

        Task drainTask = cancelAndDrainAsync(CancellationToken.None);
        if (drainTask.IsCompleted)
        {
            _ = drainTask.Exception;
            DisposeArchiveAndCoordinatorsOnce(showProgressBar: false);
            return;
        }

        lock (gate)
        {
            if ((archiveDisposed && coordinatorsDisposed) || deferredDrainAttached)
                return;
            deferredDrainAttached = true;
        }

        _ = drainTask.ContinueWith(static (completedTask, state) =>
        {
            _ = completedTask.Exception;
            ((ArchiveEditorTeardownCoordinator)state).CompleteDeferredDisposalAfterDrain();
        }, this, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private async Task ExecuteCloseAsync(bool showProgressBar)
    {
        try
        {
            await cancelAndDrainAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"ArchiveEditorTeardownCoordinator drain failed during close: {ex}");
        }
        finally
        {
            try
            {
                DisposeUiResourcesOnce();
            }
            finally
            {
                DisposeArchiveAndCoordinatorsOnce(showProgressBar);
            }
        }
    }

    private void CompleteDeferredDisposalAfterDrain()
    {
        bool shouldPostArchiveDisposal;
        lock (gate)
        {
            shouldPostArchiveDisposal = !archiveDisposed;
        }

        try
        {
            if (shouldPostArchiveDisposal && !TryPostDeferredArchiveDisposal())
            {
                MarkDeferredArchiveDisposalSkipped();
            }
        }
        finally
        {
            DisposeCoordinatorsOnce();
        }
    }

    private bool TryPostDeferredArchiveDisposal()
    {
        if (tryPostToUiThread == null)
            return false;

        try
        {
            return tryPostToUiThread(() => DisposeArchiveOnce(showProgressBar: false));
        }
        catch
        {
            return false;
        }
    }

    private void MarkDeferredArchiveDisposalSkipped()
    {
        bool shouldNotify = false;
        lock (gate)
        {
            if (!archiveDisposed && !deferredArchiveDisposalSkipped)
            {
                deferredArchiveDisposalSkipped = true;
                shouldNotify = true;
            }
        }

        if (shouldNotify)
        {
            try
            {
                onDeferredArchiveDisposalSkipped?.Invoke();
            }
            catch
            {
            }
        }
    }

    private void DisposeUiResourcesOnce()
    {
        lock (gate)
        {
            if (uiResourcesDisposed)
                return;
            uiResourcesDisposed = true;
        }

        disposeUiResources?.Invoke();
    }

    private void DisposeArchiveAndCoordinatorsOnce(bool showProgressBar)
    {
        try
        {
            DisposeArchiveOnce(showProgressBar);
        }
        finally
        {
            DisposeCoordinatorsOnce();
        }
    }

    private void DisposeArchiveOnce(bool showProgressBar)
    {
        lock (gate)
        {
            if (archiveDisposed)
                return;
            archiveDisposed = true;
        }

        try
        {
            disposeArchiveAndSubscriptions?.Invoke(showProgressBar);
        }
        finally
        {
            unregisterArchiveSubscriptions?.Invoke();
        }
    }

    private void DisposeCoordinatorsOnce()
    {
        lock (gate)
        {
            if (coordinatorsDisposed)
                return;
            coordinatorsDisposed = true;
        }

        disposeCoordinators?.Invoke();
    }
}
