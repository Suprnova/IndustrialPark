using System;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.Other.Async;

/// <summary>
/// Owns two-phase form shutdown, unsaved-changes prompt gating, and deferred close
/// state transitions without invoking external delegates or cancellation callbacks under locks.
/// </summary>
public sealed class FormShutdownStateMachine
{
    private readonly object syncRoot = new();
    private readonly ShutdownCancellationController cancellationController;
    private readonly Action cancelPendingUpdate;
    private readonly Func<bool> isWorkspaceActionRunning;
    private ShutdownState shutdownState = ShutdownState.Idle;
    private bool disposed;

    public FormShutdownStateMachine(
        ShutdownCancellationController cancellationController,
        Action cancelPendingUpdate = null,
        Func<bool> isWorkspaceActionRunning = null)
    {
        this.cancellationController = cancellationController ?? throw new ArgumentNullException(nameof(cancellationController));
        this.cancelPendingUpdate = cancelPendingUpdate;
        this.isWorkspaceActionRunning = isWorkspaceActionRunning;
    }

    public ShutdownState State
    {
        get
        {
            lock (syncRoot)
            {
                return shutdownState;
            }
        }
    }

    public bool IsClosingOrSaving
    {
        get
        {
            lock (syncRoot)
            {
                return disposed || shutdownState != ShutdownState.Idle;
            }
        }
    }

    public bool IsDeferredClosePending
    {
        get
        {
            lock (syncRoot)
            {
                return !disposed && shutdownState == ShutdownState.DeferringClose;
            }
        }
    }

    public bool BeginDeferredClose()
    {
        lock (syncRoot)
        {
            if (disposed || shutdownState == ShutdownState.Closing || shutdownState == ShutdownState.ReadyToClose)
                return false;

            if (shutdownState == ShutdownState.DeferringClose)
                return true;

            if (shutdownState != ShutdownState.Idle)
                return false;

            shutdownState = ShutdownState.DeferringClose;
            return true;
        }
    }

    public bool CompleteDeferredClose(Action invokeClose, Func<bool> isUiDisposed = null)
    {
        bool uiDisposedBefore = isUiDisposed?.Invoke() == true;
        bool shutdownRequested = cancellationController.IsShutdownRequested;

        lock (syncRoot)
        {
            if (disposed || shutdownState != ShutdownState.DeferringClose)
                return false;

            if (uiDisposedBefore)
            {
                shutdownState = ShutdownState.Closing;
                return false;
            }

            if (shutdownRequested)
                return false;

            shutdownState = ShutdownState.ReadyToClose;
        }

        if (isUiDisposed?.Invoke() == true)
        {
            TransitionReadyToCloseToClosing();
            return false;
        }

        try
        {
            invokeClose?.Invoke();
        }
        catch (ObjectDisposedException)
        {
            TransitionReadyToCloseToClosing();
            return false;
        }

        return true;
    }

    public void CancelDeferredClose()
    {
        bool shouldCancelPendingUpdate = false;
        lock (syncRoot)
        {
            if (disposed || shutdownState != ShutdownState.DeferringClose)
                return;

            shutdownState = ShutdownState.Idle;
            shouldCancelPendingUpdate = true;
        }

        if (shouldCancelPendingUpdate)
            cancelPendingUpdate?.Invoke();
    }

    public void MarkClosing()
    {
        lock (syncRoot)
        {
            if (disposed)
                return;

            shutdownState = ShutdownState.Closing;
        }
    }

    public void MarkDisposed()
    {
        lock (syncRoot)
        {
            if (disposed)
                return;

            disposed = true;
            shutdownState = ShutdownState.Closing;
        }
    }

    public CloseDecision EvaluateFormClosing(
        bool isOsShutdown,
        bool hasUnsavedChanges,
        Func<UnsavedChangesPromptChoice> promptUser = null)
    {
        bool workspaceActionRunning = isWorkspaceActionRunning?.Invoke() == true;
        bool shouldCancelShutdown = false;
        lock (syncRoot)
        {
            if (disposed || shutdownState == ShutdownState.ReadyToClose || shutdownState == ShutdownState.Closing)
            {
                shutdownState = ShutdownState.Closing;
                return CloseDecision.AllowCloseNow;
            }

            if (shutdownState == ShutdownState.SavingBeforeClose ||
                shutdownState == ShutdownState.DeferringClose ||
                shutdownState == ShutdownState.PromptingToClose)
            {
                if (isOsShutdown)
                {
                    shutdownState = ShutdownState.Closing;
                    shouldCancelShutdown = true;
                }
                else
                {
                    return shutdownState == ShutdownState.PromptingToClose
                        ? CloseDecision.CancelClose
                        : CloseDecision.CancelAndWaitForPendingSave;
                }
            }
            else if (isOsShutdown)
            {
                shutdownState = ShutdownState.Closing;
                shouldCancelShutdown = true;
            }
            else if (workspaceActionRunning)
            {
                return CloseDecision.CancelClose;
            }
            else if (!hasUnsavedChanges)
            {
                shutdownState = ShutdownState.Closing;
                return CloseDecision.AllowCloseNow;
            }
            else
            {
                shutdownState = ShutdownState.PromptingToClose;
            }
        }

        if (shouldCancelShutdown)
        {
            cancellationController.Cancel();
            return CloseDecision.AllowCloseNow;
        }

        bool promptCompleted = false;
        UnsavedChangesPromptChoice choice = UnsavedChangesPromptChoice.CancelClose;
        try
        {
            choice = promptUser?.Invoke() ?? UnsavedChangesPromptChoice.CancelClose;
            promptCompleted = true;
        }
        finally
        {
            if (!promptCompleted)
            {
                bool recoveredToIdle = false;
                lock (syncRoot)
                {
                    if (!disposed && shutdownState == ShutdownState.PromptingToClose)
                    {
                        shutdownState = ShutdownState.Idle;
                        recoveredToIdle = true;
                    }
                }

                if (recoveredToIdle)
                    cancelPendingUpdate?.Invoke();
            }
        }

        bool shouldCancelPendingUpdate = false;
        CloseDecision decision;
        lock (syncRoot)
        {
            if (disposed || shutdownState == ShutdownState.ReadyToClose || shutdownState == ShutdownState.Closing)
            {
                shutdownState = ShutdownState.Closing;
                return CloseDecision.AllowCloseNow;
            }

            if (shutdownState == ShutdownState.SavingBeforeClose || shutdownState == ShutdownState.DeferringClose)
                return CloseDecision.CancelAndWaitForPendingSave;

            switch (choice)
            {
                case UnsavedChangesPromptChoice.SaveAndClose:
                    shutdownState = ShutdownState.SavingBeforeClose;
                    decision = CloseDecision.CancelAndRunDeferredSave;
                    break;

                case UnsavedChangesPromptChoice.CloseWithoutSaving:
                    shutdownState = ShutdownState.Closing;
                    decision = CloseDecision.AllowCloseNow;
                    break;

                case UnsavedChangesPromptChoice.CancelClose:
                default:
                    shutdownState = ShutdownState.Idle;
                    shouldCancelPendingUpdate = true;
                    decision = CloseDecision.CancelClose;
                    break;
            }
        }

        if (shouldCancelPendingUpdate)
            cancelPendingUpdate?.Invoke();

        return decision;
    }

    public async Task<bool> CompleteDeferredCloseSaveAsync(
        Func<CancellationToken, Task<bool>> saveAllChangesAsync,
        Action invokeClose,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(saveAllChangesAsync);

        bool saved = false;
        try
        {
            CancellationToken token = cancellationController.GetShutdownToken();
            saved = await saveAllChangesAsync(token);
        }
        catch (OperationCanceledException)
        {
            saved = false;
        }
        catch (ObjectDisposedException)
        {
            saved = false;
        }
        catch (Exception ex)
        {
            saved = false;
            if (!cancellationController.IsShutdownRequested && isUiDisposed?.Invoke() != true)
                onError?.Invoke(ex);
        }

        bool uiDisposedBefore = isUiDisposed?.Invoke() == true;
        bool shutdownRequested = cancellationController.IsShutdownRequested;
        bool shouldInvokeClose = false;
        bool shouldCancelPendingUpdate = false;

        lock (syncRoot)
        {
            if (disposed || shutdownState != ShutdownState.SavingBeforeClose)
                return false;

            if (saved && !shutdownRequested && !uiDisposedBefore)
            {
                shutdownState = ShutdownState.ReadyToClose;
                shouldInvokeClose = true;
            }
            else if (uiDisposedBefore)
            {
                shutdownState = ShutdownState.Closing;
                shouldCancelPendingUpdate = true;
            }
            else
            {
                shutdownState = ShutdownState.Idle;
                shouldCancelPendingUpdate = true;
            }
        }

        if (!shouldInvokeClose)
        {
            if (shouldCancelPendingUpdate)
                cancelPendingUpdate?.Invoke();
            return false;
        }

        if (isUiDisposed?.Invoke() == true)
        {
            TransitionReadyToCloseToClosing();
            return false;
        }

        try
        {
            invokeClose?.Invoke();
        }
        catch (ObjectDisposedException)
        {
            TransitionReadyToCloseToClosing();
            return false;
        }

        return true;
    }

    private void TransitionReadyToCloseToClosing()
    {
        lock (syncRoot)
        {
            if (!disposed && shutdownState == ShutdownState.ReadyToClose)
                shutdownState = ShutdownState.Closing;
        }
    }
}
