using IndustrialPark.Other.Async;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.MainWindow.Other;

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
    PromptingToClose,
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
/// Headless facade composing shutdown cancellation, exclusive async action gating,
/// pending-update staging, and two-phase deferred shutdown state transitions.
/// </summary>
public sealed class MainFormAsyncLifecycleCoordinator : IPendingUpdateLifecycle, IDisposable
{
    public static readonly TimeSpan DefaultDownloadDrainTimeout = TimeSpan.FromSeconds(2);

    private readonly ShutdownCancellationController cancellationController = new();
    private readonly AsyncOperationRunner downloadRunner = new();
    private readonly PendingUpdateStager pendingUpdateStager;
    private readonly FormShutdownStateMachine stateMachine;
    private readonly ExclusiveAsyncActionGate workspaceActionGate;
    private readonly ExclusiveAsyncActionGate updateCheckGate;

    public MainFormAsyncLifecycleCoordinator(Action<string> deleteFile = null)
    {
        stateMachine = new FormShutdownStateMachine(
            cancellationController,
            cancelPendingUpdate: () => pendingUpdateStager?.CancelPendingUpdate(),
            isWorkspaceActionRunning: () => workspaceActionGate?.IsRunning == true);

        pendingUpdateStager = new PendingUpdateStager(
            deleteFile: deleteFile,
            isShutdownRequested: () => cancellationController.IsShutdownRequested,
            getState: () => stateMachine.State);

        workspaceActionGate = new ExclusiveAsyncActionGate(
            isShutdownRequested: () => cancellationController.IsShutdownRequested,
            isClosingOrSaving: () => stateMachine.IsClosingOrSaving,
            getShutdownToken: cancellationController.GetShutdownToken);

        updateCheckGate = new ExclusiveAsyncActionGate(
            isShutdownRequested: () => cancellationController.IsShutdownRequested,
            isClosingOrSaving: () => stateMachine.IsClosingOrSaving,
            getShutdownToken: cancellationController.GetShutdownToken);
    }

    public bool IsWorkspaceActionRunning => workspaceActionGate.IsRunning;

    public bool IsCheckingForUpdates => updateCheckGate.IsRunning;

    public AsyncOperationRunner DownloadRunner => downloadRunner;

    public string PendingUpdateReleasePath => pendingUpdateStager.PendingUpdateReleasePath;

    public ShutdownState State => stateMachine.State;

    public bool IsShutdownRequested => cancellationController.IsShutdownRequested;

    public bool IsClosingOrSaving => stateMachine.IsClosingOrSaving;

    public bool IsDeferredClosePending => stateMachine.IsDeferredClosePending;

    /// <summary>
    /// Returns the active shutdown token, or a pre-canceled token once disposal begins.
    /// Never throws <see cref="ObjectDisposedException"/>.
    /// </summary>
    public CancellationToken GetShutdownToken() => cancellationController.GetShutdownToken();

    /// <summary>
    /// Cancels the shutdown token and any active tracked download if not yet disposed.
    /// Safe to call multiple times or after disposal.
    /// </summary>
    public void CancelShutdown()
    {
        cancellationController.Cancel();
        downloadRunner.Cancel();
    }

    /// <summary>
    /// Cancels any active tracked download and awaits its background completion up to <paramref name="timeout"/>.
    /// Returns <see langword="true"/> if drained before the timeout, or <see langword="false"/> if the wait timed out or was canceled.
    /// </summary>
    public async Task<bool> CancelAndDrainDownloadsAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        TimeSpan effectiveTimeout = timeout ?? DefaultDownloadDrainTimeout;
        if (effectiveTimeout < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout), "Drain timeout cannot be negative.");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(effectiveTimeout);

        try
        {
            await downloadRunner.CancelAndDrainAsync(timeoutCts.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    /// <summary>
    /// Synchronously cancels any active tracked download and waits up to <paramref name="timeout"/>
    /// for its thread-pool completion task without requiring the UI synchronization context.
    /// </summary>
    public bool CancelAndDrainDownloads(TimeSpan? timeout = null) =>
        CancelAndDrainDownloadsAsync(timeout).GetAwaiter().GetResult();

    /// <summary>
    /// Runs an exclusive workspace async action, rejecting overlapping calls and cleanly
    /// suppressing <see cref="OperationCanceledException"/> and <see cref="ObjectDisposedException"/>.
    /// </summary>
    public Task<WorkspaceActionStatus> RunWorkspaceActionAsync(
        Func<CancellationToken, Task> action,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null) =>
        workspaceActionGate.RunGuardedAsync(action, isUiDisposed, onError);

    /// <summary>
    /// Runs an exclusive update check action behind a shared async error boundary, rejecting
    /// overlapping checks, catching unexpected exceptions, and always resetting <see cref="IsCheckingForUpdates"/>.
    /// </summary>
    public Task<WorkspaceActionStatus> RunUpdateCheckAsync(
        Func<CancellationToken, Task> action,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null) =>
        updateCheckGate.RunGuardedAsync(action, isUiDisposed, onError);

    /// <summary>
    /// Stages a downloaded update release file to be launched when the form actually closes.
    /// The staged path survives deferred saves and is deleted only if close is canceled or deferred save fails.
    /// </summary>
    public void StagePendingUpdate(string releasePath) =>
        pendingUpdateStager.StagePendingUpdate(releasePath);

    /// <summary>
    /// Clears any staged pending update release path and safely deletes the temporary release file.
    /// </summary>
    public void CancelPendingUpdate() =>
        pendingUpdateStager.CancelPendingUpdate();

    /// <summary>
    /// Consumes any staged pending update release path and launches the updater installer.
    /// Safe to call multiple times; launches at most once per staged update.
    /// </summary>
    public bool TryLaunchPendingUpdate(Action<string> launchUpdater, Action<Exception> onError = null) =>
        pendingUpdateStager.TryLaunchPendingUpdate(launchUpdater, onError);

    /// <summary>
    /// Transitions from <see cref="ShutdownState.Idle"/> to <see cref="ShutdownState.DeferringClose"/>
    /// so an active background workflow can cancel and clean up before closing while preserving
    /// any staged <see cref="PendingUpdateReleasePath"/>.
    /// </summary>
    public bool BeginDeferredClose() => stateMachine.BeginDeferredClose();

    /// <summary>
    /// Completes a deferred close initiated by <see cref="BeginDeferredClose"/> by transitioning
    /// to <see cref="ShutdownState.ReadyToClose"/> and invoking <paramref name="invokeClose"/>
    /// while preserving any staged <see cref="PendingUpdateReleasePath"/>.
    /// </summary>
    public bool CompleteDeferredClose(Action invokeClose, Func<bool> isUiDisposed = null) =>
        stateMachine.CompleteDeferredClose(invokeClose, isUiDisposed);

    /// <summary>
    /// Cancels a pending deferred close, returning to <see cref="ShutdownState.Idle"/>
    /// and deleting any staged pending update release file.
    /// </summary>
    public void CancelDeferredClose() => stateMachine.CancelDeferredClose();

    /// <summary>
    /// Marks the coordinator as actively closing, preserving any staged
    /// <see cref="PendingUpdateReleasePath"/> until <see cref="TryLaunchPendingUpdate"/> runs.
    /// </summary>
    public void MarkClosing() => stateMachine.MarkClosing();

    /// <summary>
    /// Evaluates a FormClosing event through the two-phase shutdown state machine.
    /// </summary>
    public CloseDecision EvaluateFormClosing(
        bool isOsShutdown,
        bool hasUnsavedChanges,
        Func<UnsavedChangesPromptChoice> promptUser = null) =>
        stateMachine.EvaluateFormClosing(isOsShutdown, hasUnsavedChanges, promptUser);

    /// <summary>
    /// Executes the deferred async exit save after <see cref="CloseDecision.CancelAndRunDeferredSave"/>.
    /// Transitions to <see cref="ShutdownState.ReadyToClose"/> and invokes <paramref name="invokeClose"/>
    /// on success, or resets to <see cref="ShutdownState.Idle"/> if saving fails or cancels.
    /// </summary>
    public Task<bool> CompleteDeferredCloseSaveAsync(
        Func<CancellationToken, Task<bool>> saveAllChangesAsync,
        Action invokeClose,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null) =>
        stateMachine.CompleteDeferredCloseSaveAsync(saveAllChangesAsync, invokeClose, isUiDisposed, onError);

    public void Dispose()
    {
        stateMachine.MarkDisposed();
        cancellationController.Dispose();
        downloadRunner.Dispose();
        pendingUpdateStager.Dispose();
    }
}
