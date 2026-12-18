using System;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors;

public sealed class ArchiveEditorTeardownCoordinator
{
    private readonly object gate = new();
    private readonly Func<bool> hasActiveOperation;
    private readonly Action cancelOperations;
    private readonly Func<CancellationToken, Task> cancelAndDrainAsync;
    private readonly Action disposeUiResources;
    private readonly Action<bool> disposeArchiveAndSubscriptions;
    private readonly Action disposeCoordinators;

    private bool isClosing;
    private bool uiResourcesDisposed;
    private bool archiveAndCoordinatorsDisposed;
    private Task activeCloseTask;

    public ArchiveEditorTeardownCoordinator(
        Func<bool> hasActiveOperation,
        Action cancelOperations,
        Func<CancellationToken, Task> cancelAndDrainAsync,
        Action disposeUiResources,
        Action<bool> disposeArchiveAndSubscriptions,
        Action disposeCoordinators)
    {
        this.hasActiveOperation = hasActiveOperation ?? (() => false);
        this.cancelOperations = cancelOperations;
        this.cancelAndDrainAsync = cancelAndDrainAsync ?? (_ => Task.CompletedTask);
        this.disposeUiResources = disposeUiResources;
        this.disposeArchiveAndSubscriptions = disposeArchiveAndSubscriptions;
        this.disposeCoordinators = disposeCoordinators;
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
                return uiResourcesDisposed && archiveAndCoordinatorsDisposed;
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
            if (uiResourcesDisposed && archiveAndCoordinatorsDisposed)
                return Task.CompletedTask;

            if (activeCloseTask != null)
            {
                existingTask = activeCloseTask;
            }
            else
            {
                activeCloseTask = ExecuteCloseAsync(showProgressBar, cancellationToken);
                existingTask = activeCloseTask;
            }
        }

        return existingTask;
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

        if (!hasActiveOperation())
        {
            cancelOperations?.Invoke();
            DisposeArchiveAndCoordinatorsOnce(showProgressBar: false);
            return;
        }

        var syncContext = SynchronizationContext.Current;
        Task drainTask = cancelAndDrainAsync(CancellationToken.None);
        if (drainTask.IsCompleted)
        {
            DisposeArchiveAndCoordinatorsOnce(showProgressBar: false);
            return;
        }

        _ = drainTask.ContinueWith(_ =>
        {
            if (syncContext != null)
            {
                try
                {
                    syncContext.Post(
                        static state => ((ArchiveEditorTeardownCoordinator)state).DisposeArchiveAndCoordinatorsOnce(showProgressBar: false),
                        this);
                    return;
                }
                catch
                {
                }
            }

            DisposeArchiveAndCoordinatorsOnce(showProgressBar: false);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private async Task ExecuteCloseAsync(bool showProgressBar, CancellationToken cancellationToken)
    {
        try
        {
            await cancelAndDrainAsync(cancellationToken);
        }
        finally
        {
            DisposeUiResourcesOnce();
            DisposeArchiveAndCoordinatorsOnce(showProgressBar);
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
        lock (gate)
        {
            if (archiveAndCoordinatorsDisposed)
                return;
            archiveAndCoordinatorsDisposed = true;
        }

        try
        {
            disposeArchiveAndSubscriptions?.Invoke(showProgressBar);
        }
        finally
        {
            disposeCoordinators?.Invoke();
        }
    }
}
