using System;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark;

public enum WorkspaceActionStatus
{
    Completed,
    RejectedBusy,
    RejectedShuttingDown,
    Canceled,
    Disposed,
    Failed
}

public enum ShutdownState
{
    Idle,
    SavingBeforeClose,
    ReadyToClose,
    Closing
}

public enum UnsavedChangesPromptChoice
{
    SaveAndClose,
    CloseWithoutSaving,
    CancelClose
}

public enum CloseDecision
{
    AllowCloseNow,
    CancelAndWaitForPendingSave,
    CancelAndRunDeferredSave,
    CancelClose
}

/// <summary>
/// Headless coordinator for MainForm async workspace action gating,
/// disposal-safe shutdown token access, and two-phase deferred shutdown.
/// </summary>
public sealed class MainFormAsyncLifecycleCoordinator : IDisposable
{
    private readonly object syncRoot = new();
    private readonly CancellationTokenSource shutdownCts = new();
    private int workspaceActionGate;
    private ShutdownState shutdownState = ShutdownState.Idle;
    private bool disposed;

    public bool IsWorkspaceActionRunning => Volatile.Read(ref workspaceActionGate) != 0;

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

    public bool IsShutdownRequested
    {
        get
        {
            lock (syncRoot)
            {
                return disposed || shutdownCts.IsCancellationRequested;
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

    /// <summary>
    /// Returns the active shutdown token, or a pre-canceled token once disposal begins.
    /// Never throws <see cref="ObjectDisposedException"/>.
    /// </summary>
    public CancellationToken GetShutdownToken()
    {
        lock (syncRoot)
        {
            if (disposed)
                return new CancellationToken(canceled: true);

            return shutdownCts.Token;
        }
    }

    /// <summary>
    /// Cancels the shutdown token if not yet disposed. Safe to call multiple times or after disposal.
    /// </summary>
    public void CancelShutdown()
    {
        lock (syncRoot)
        {
            if (disposed || shutdownCts.IsCancellationRequested)
                return;

            shutdownCts.Cancel();
        }
    }

    /// <summary>
    /// Runs an exclusive workspace async action, rejecting overlapping calls and cleanly
    /// suppressing <see cref="OperationCanceledException"/> and <see cref="ObjectDisposedException"/>.
    /// </summary>
    public async Task<WorkspaceActionStatus> RunWorkspaceActionAsync(
        Func<CancellationToken, Task> action,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (IsShutdownRequested || IsClosingOrSaving || isUiDisposed?.Invoke() == true)
            return WorkspaceActionStatus.RejectedShuttingDown;

        if (Interlocked.CompareExchange(ref workspaceActionGate, 1, 0) != 0)
            return WorkspaceActionStatus.RejectedBusy;

        try
        {
            if (IsShutdownRequested || IsClosingOrSaving || isUiDisposed?.Invoke() == true)
                return WorkspaceActionStatus.RejectedShuttingDown;

            CancellationToken token = GetShutdownToken();
            await action(token);
            return WorkspaceActionStatus.Completed;
        }
        catch (OperationCanceledException)
        {
            return WorkspaceActionStatus.Canceled;
        }
        catch (ObjectDisposedException)
        {
            return WorkspaceActionStatus.Disposed;
        }
        catch (Exception ex)
        {
            if (!IsShutdownRequested && isUiDisposed?.Invoke() != true)
                onError?.Invoke(ex);

            return WorkspaceActionStatus.Failed;
        }
        finally
        {
            Volatile.Write(ref workspaceActionGate, 0);
        }
    }

    /// <summary>
    /// Evaluates a FormClosing event through the two-phase shutdown state machine.
    /// </summary>
    public CloseDecision EvaluateFormClosing(
        bool isOsShutdown,
        bool hasUnsavedChanges,
        Func<UnsavedChangesPromptChoice> promptUser = null)
    {
        lock (syncRoot)
        {
            if (disposed || shutdownState == ShutdownState.ReadyToClose || shutdownState == ShutdownState.Closing)
            {
                shutdownState = ShutdownState.Closing;
                return CloseDecision.AllowCloseNow;
            }

            if (shutdownState == ShutdownState.SavingBeforeClose)
            {
                if (isOsShutdown)
                {
                    if (!shutdownCts.IsCancellationRequested)
                        shutdownCts.Cancel();
                    shutdownState = ShutdownState.Closing;
                    return CloseDecision.AllowCloseNow;
                }

                return CloseDecision.CancelAndWaitForPendingSave;
            }

            // State == ShutdownState.Idle
            if (isOsShutdown || !hasUnsavedChanges)
            {
                shutdownState = ShutdownState.Closing;
                return CloseDecision.AllowCloseNow;
            }
        }

        // Prompt outside the lock so modal UI never holds syncRoot.
        UnsavedChangesPromptChoice choice = promptUser?.Invoke() ?? UnsavedChangesPromptChoice.CancelClose;

        lock (syncRoot)
        {
            if (disposed || shutdownState == ShutdownState.ReadyToClose || shutdownState == ShutdownState.Closing)
            {
                shutdownState = ShutdownState.Closing;
                return CloseDecision.AllowCloseNow;
            }

            if (shutdownState == ShutdownState.SavingBeforeClose)
                return CloseDecision.CancelAndWaitForPendingSave;

            switch (choice)
            {
                case UnsavedChangesPromptChoice.SaveAndClose:
                    shutdownState = ShutdownState.SavingBeforeClose;
                    return CloseDecision.CancelAndRunDeferredSave;

                case UnsavedChangesPromptChoice.CloseWithoutSaving:
                    shutdownState = ShutdownState.Closing;
                    return CloseDecision.AllowCloseNow;

                case UnsavedChangesPromptChoice.CancelClose:
                default:
                    shutdownState = ShutdownState.Idle;
                    return CloseDecision.CancelClose;
            }
        }
    }

    /// <summary>
    /// Executes the deferred async exit save after <see cref="CloseDecision.CancelAndRunDeferredSave"/>.
    /// Transitions to <see cref="ShutdownState.ReadyToClose"/> and invokes <paramref name="invokeClose"/>
    /// on success, or resets to <see cref="ShutdownState.Idle"/> if saving fails or cancels.
    /// </summary>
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
            CancellationToken token = GetShutdownToken();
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
            if (!IsShutdownRequested && isUiDisposed?.Invoke() != true)
                onError?.Invoke(ex);
        }

        bool shouldInvokeClose = false;
        lock (syncRoot)
        {
            if (disposed || shutdownState != ShutdownState.SavingBeforeClose)
                return false;

            if (saved && !shutdownCts.IsCancellationRequested && isUiDisposed?.Invoke() != true)
            {
                shutdownState = ShutdownState.ReadyToClose;
                shouldInvokeClose = true;
            }
            else
            {
                shutdownState = ShutdownState.Idle;
                return false;
            }
        }

        if (shouldInvokeClose && isUiDisposed?.Invoke() != true)
        {
            try
            {
                invokeClose?.Invoke();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        return true;
    }

    public void Dispose()
    {
        lock (syncRoot)
        {
            if (disposed)
                return;

            disposed = true;
            shutdownState = ShutdownState.Closing;
            try
            {
                if (!shutdownCts.IsCancellationRequested)
                    shutdownCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            shutdownCts.Dispose();
        }
    }
}
