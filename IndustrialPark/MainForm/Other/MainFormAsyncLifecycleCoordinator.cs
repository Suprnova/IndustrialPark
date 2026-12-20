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
    DeferringClose,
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
    private sealed class AsyncGate
    {
        private int state;

        public bool IsRunning => Volatile.Read(ref state) != 0;
        public bool TryEnter() => Interlocked.CompareExchange(ref state, 1, 0) == 0;
        public void Exit() => Volatile.Write(ref state, 0);
    }

    private readonly object syncRoot = new();
    private readonly CancellationTokenSource shutdownCts = new();
    private readonly Action<string> deleteFile;
    private readonly AsyncGate workspaceActionGate = new();
    private readonly AsyncGate updateCheckGate = new();
    private ShutdownState shutdownState = ShutdownState.Idle;
    private string pendingUpdateReleasePath;
    private bool disposed;

    public MainFormAsyncLifecycleCoordinator(Action<string> deleteFile = null)
    {
        this.deleteFile = deleteFile;
    }

    public bool IsWorkspaceActionRunning => workspaceActionGate.IsRunning;

    public bool IsCheckingForUpdates => updateCheckGate.IsRunning;

    public string PendingUpdateReleasePath
    {
        get
        {
            lock (syncRoot)
            {
                return pendingUpdateReleasePath;
            }
        }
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
    public Task<WorkspaceActionStatus> RunWorkspaceActionAsync(
        Func<CancellationToken, Task> action,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        return RunGuardedAsync(workspaceActionGate, action, isUiDisposed, onError);
    }

    /// <summary>
    /// Runs an exclusive update check action behind a shared async error boundary, rejecting
    /// overlapping checks, catching unexpected exceptions, and always resetting <see cref="IsCheckingForUpdates"/>.
    /// </summary>
    public Task<WorkspaceActionStatus> RunUpdateCheckAsync(
        Func<CancellationToken, Task> action,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        return RunGuardedAsync(updateCheckGate, action, isUiDisposed, onError);
    }

    private async Task<WorkspaceActionStatus> RunGuardedAsync(
        AsyncGate gate,
        Func<CancellationToken, Task> action,
        Func<bool> isUiDisposed,
        Action<Exception> onError)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (IsShutdownRequested || IsClosingOrSaving || isUiDisposed?.Invoke() == true)
            return WorkspaceActionStatus.RejectedShuttingDown;

        if (!gate.TryEnter())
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
            gate.Exit();
        }
    }

    /// <summary>
    /// Stages a downloaded update release file to be launched when the form actually closes.
    /// The staged path survives deferred saves and is deleted only if close is canceled or deferred save fails.
    /// </summary>
    public void StagePendingUpdate(string releasePath)
    {
        if (string.IsNullOrWhiteSpace(releasePath))
            throw new ArgumentException("Release path must not be null or whitespace.", nameof(releasePath));

        string fileToDelete = null;
        lock (syncRoot)
        {
            if (disposed || shutdownState == ShutdownState.Closing)
            {
                fileToDelete = releasePath;
            }
            else
            {
                if (!string.IsNullOrEmpty(pendingUpdateReleasePath) &&
                    !string.Equals(pendingUpdateReleasePath, releasePath, StringComparison.OrdinalIgnoreCase))
                {
                    fileToDelete = pendingUpdateReleasePath;
                }

                pendingUpdateReleasePath = releasePath;
            }
        }

        TryDeletePendingReleaseFile(fileToDelete);
    }

    /// <summary>
    /// Clears any staged pending update release path and safely deletes the temporary release file.
    /// </summary>
    public void CancelPendingUpdate()
    {
        string releasePath;
        lock (syncRoot)
        {
            releasePath = pendingUpdateReleasePath;
            pendingUpdateReleasePath = null;
        }

        TryDeletePendingReleaseFile(releasePath);
    }

    /// <summary>
    /// Consumes any staged pending update release path and launches the updater installer.
    /// Safe to call multiple times; launches at most once per staged update.
    /// </summary>
    public bool TryLaunchPendingUpdate(Action<string> launchUpdater, Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(launchUpdater);

        string releasePath;
        lock (syncRoot)
        {
            releasePath = pendingUpdateReleasePath;
            pendingUpdateReleasePath = null;
        }

        if (string.IsNullOrEmpty(releasePath))
            return false;

        try
        {
            launchUpdater(releasePath);
            return true;
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex);
            return false;
        }
    }

    private void TryDeletePendingReleaseFile(string releasePath)
    {
        AutomaticUpdater.TryDeleteFile(releasePath, deleteFile);
    }

    /// <summary>
    /// Transitions from <see cref="ShutdownState.Idle"/> to <see cref="ShutdownState.DeferringClose"/>
    /// so an active background workflow can cancel and clean up before closing while preserving
    /// any staged <see cref="PendingUpdateReleasePath"/>.
    /// </summary>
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

    /// <summary>
    /// Completes a deferred close initiated by <see cref="BeginDeferredClose"/> by transitioning
    /// to <see cref="ShutdownState.ReadyToClose"/> and invoking <paramref name="invokeClose"/>
    /// while preserving any staged <see cref="PendingUpdateReleasePath"/>.
    /// </summary>
    public bool CompleteDeferredClose(Action invokeClose, Func<bool> isUiDisposed = null)
    {
        bool shouldInvokeClose = false;
        lock (syncRoot)
        {
            if (disposed || shutdownState != ShutdownState.DeferringClose)
                return false;

            if (!shutdownCts.IsCancellationRequested && isUiDisposed?.Invoke() != true)
            {
                shutdownState = ShutdownState.ReadyToClose;
                shouldInvokeClose = true;
            }
        }

        if (!shouldInvokeClose)
            return false;

        if (isUiDisposed?.Invoke() != true)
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

    /// <summary>
    /// Cancels a pending deferred close, returning to <see cref="ShutdownState.Idle"/>
    /// and deleting any staged pending update release file.
    /// </summary>
    public void CancelDeferredClose()
    {
        string canceledReleasePath = null;
        lock (syncRoot)
        {
            if (disposed || shutdownState != ShutdownState.DeferringClose)
                return;

            shutdownState = ShutdownState.Idle;
            canceledReleasePath = pendingUpdateReleasePath;
            pendingUpdateReleasePath = null;
        }

        TryDeletePendingReleaseFile(canceledReleasePath);
    }

    /// <summary>
    /// Marks the coordinator as actively closing, preserving any staged
    /// <see cref="PendingUpdateReleasePath"/> until <see cref="TryLaunchPendingUpdate"/> runs.
    /// </summary>
    public void MarkClosing()
    {
        lock (syncRoot)
        {
            if (disposed)
                return;

            shutdownState = ShutdownState.Closing;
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

            if (shutdownState == ShutdownState.SavingBeforeClose || shutdownState == ShutdownState.DeferringClose)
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

        string canceledReleasePath = null;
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
                    canceledReleasePath = pendingUpdateReleasePath;
                    pendingUpdateReleasePath = null;
                    decision = CloseDecision.CancelClose;
                    break;
            }
        }

        if (canceledReleasePath != null)
            TryDeletePendingReleaseFile(canceledReleasePath);

        return decision;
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
        string canceledReleasePath = null;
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
                canceledReleasePath = pendingUpdateReleasePath;
                pendingUpdateReleasePath = null;
            }
        }

        if (!shouldInvokeClose)
        {
            TryDeletePendingReleaseFile(canceledReleasePath);
            return false;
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
