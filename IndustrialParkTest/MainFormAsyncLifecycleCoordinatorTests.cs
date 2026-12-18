using IndustrialPark;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class MainFormAsyncLifecycleCoordinatorTests
{
    [Fact]
    public async Task RunWorkspaceActionAsync_RejectsOverlappingActionsUntilFirstCompletes()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFirstExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int executionCount = 0;

        Task<WorkspaceActionStatus> firstTask = coordinator.RunWorkspaceActionAsync(async _ =>
        {
            Interlocked.Increment(ref executionCount);
            firstEntered.SetResult();
            await allowFirstExit.Task;
        });

        await firstEntered.Task;
        Assert.True(coordinator.IsWorkspaceActionRunning);

        WorkspaceActionStatus overlappingStatus = await coordinator.RunWorkspaceActionAsync(_ =>
        {
            Interlocked.Increment(ref executionCount);
            return Task.CompletedTask;
        });

        Assert.Equal(WorkspaceActionStatus.RejectedBusy, overlappingStatus);
        Assert.Equal(1, Volatile.Read(ref executionCount));

        allowFirstExit.SetResult();
        Assert.Equal(WorkspaceActionStatus.Completed, await firstTask);
        Assert.False(coordinator.IsWorkspaceActionRunning);

        WorkspaceActionStatus subsequentStatus = await coordinator.RunWorkspaceActionAsync(_ =>
        {
            Interlocked.Increment(ref executionCount);
            return Task.CompletedTask;
        });

        Assert.Equal(WorkspaceActionStatus.Completed, subsequentStatus);
        Assert.Equal(2, Volatile.Read(ref executionCount));
    }

    [Fact]
    public async Task RunWorkspaceActionAsync_SuppressesOperationCanceledAndObjectDisposedWithoutErrorCallback()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        int errorCallbacks = 0;

        WorkspaceActionStatus canceledStatus = await coordinator.RunWorkspaceActionAsync(
            ct => throw new OperationCanceledException(ct),
            onError: _ => errorCallbacks++);

        WorkspaceActionStatus disposedStatus = await coordinator.RunWorkspaceActionAsync(
            _ => throw new ObjectDisposedException("MainForm"),
            onError: _ => errorCallbacks++);

        Assert.Equal(WorkspaceActionStatus.Canceled, canceledStatus);
        Assert.Equal(WorkspaceActionStatus.Disposed, disposedStatus);
        Assert.Equal(0, errorCallbacks);
    }

    [Fact]
    public async Task RunWorkspaceActionAsync_InvokesErrorCallbackOnlyWhenUiIsAliveAndNotShuttingDown()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        Exception captured = null;

        WorkspaceActionStatus liveFailure = await coordinator.RunWorkspaceActionAsync(
            _ => throw new InvalidOperationException("boom"),
            isUiDisposed: () => false,
            onError: ex => captured = ex);

        Assert.Equal(WorkspaceActionStatus.Failed, liveFailure);
        Assert.IsType<InvalidOperationException>(captured);

        bool uiDisposed = false;
        int suppressedErrors = 0;
        WorkspaceActionStatus disposedFailure = await coordinator.RunWorkspaceActionAsync(
            _ =>
            {
                uiDisposed = true;
                throw new InvalidOperationException("after dispose");
            },
            isUiDisposed: () => uiDisposed,
            onError: _ => suppressedErrors++);

        Assert.Equal(WorkspaceActionStatus.Failed, disposedFailure);
        Assert.Equal(0, suppressedErrors);

        WorkspaceActionStatus shutdownFailure = await coordinator.RunWorkspaceActionAsync(
            _ =>
            {
                coordinator.CancelShutdown();
                throw new InvalidOperationException("during shutdown");
            },
            isUiDisposed: () => false,
            onError: _ => suppressedErrors++);

        Assert.Equal(WorkspaceActionStatus.Failed, shutdownFailure);
        Assert.Equal(0, suppressedErrors);
    }

    [Fact]
    public async Task GetShutdownToken_AfterDispose_ReturnsCanceledTokenWithoutThrowing()
    {
        var coordinator = new MainFormAsyncLifecycleCoordinator();
        CancellationToken liveToken = coordinator.GetShutdownToken();
        Assert.False(liveToken.IsCancellationRequested);
        Assert.False(coordinator.IsShutdownRequested);

        coordinator.Dispose();
        coordinator.Dispose(); // idempotent
        coordinator.CancelShutdown(); // safe after dispose

        Assert.True(liveToken.IsCancellationRequested);
        Assert.True(coordinator.IsShutdownRequested);

        CancellationToken postDisposeToken = coordinator.GetShutdownToken();
        Assert.True(postDisposeToken.IsCancellationRequested);

        WorkspaceActionStatus statusAfterDispose = await coordinator.RunWorkspaceActionAsync(_ => Task.CompletedTask);
        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, statusAfterDispose);
    }

    [Fact]
    public void EvaluateFormClosing_CleanOrNoSaveOrCancel_TransitionsAsExpected()
    {
        using var cleanCoordinator = new MainFormAsyncLifecycleCoordinator();
        int promptCalls = 0;
        Assert.Equal(
            CloseDecision.AllowCloseNow,
            cleanCoordinator.EvaluateFormClosing(
                isOsShutdown: false,
                hasUnsavedChanges: false,
                promptUser: () =>
                {
                    promptCalls++;
                    return UnsavedChangesPromptChoice.CancelClose;
                }));
        Assert.Equal(0, promptCalls);
        Assert.Equal(ShutdownState.Closing, cleanCoordinator.State);

        using var cancelCoordinator = new MainFormAsyncLifecycleCoordinator();
        Assert.Equal(
            CloseDecision.CancelClose,
            cancelCoordinator.EvaluateFormClosing(
                isOsShutdown: false,
                hasUnsavedChanges: true,
                promptUser: () => UnsavedChangesPromptChoice.CancelClose));
        Assert.Equal(ShutdownState.Idle, cancelCoordinator.State);

        using var discardCoordinator = new MainFormAsyncLifecycleCoordinator();
        Assert.Equal(
            CloseDecision.AllowCloseNow,
            discardCoordinator.EvaluateFormClosing(
                isOsShutdown: false,
                hasUnsavedChanges: true,
                promptUser: () => UnsavedChangesPromptChoice.CloseWithoutSaving));
        Assert.Equal(ShutdownState.Closing, discardCoordinator.State);
    }

    [Fact]
    public async Task TwoPhaseShutdown_WhenDeferredSaveSucceeds_ReinvokesCloseAndAllowsSecondFormClosing()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var saveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowSaveComplete = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int promptCalls = 0;
        int closeInvocations = 0;

        CloseDecision firstDecision = coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () =>
            {
                promptCalls++;
                return UnsavedChangesPromptChoice.SaveAndClose;
            });

        Assert.Equal(CloseDecision.CancelAndRunDeferredSave, firstDecision);
        Assert.Equal(ShutdownState.SavingBeforeClose, coordinator.State);
        Assert.Equal(1, promptCalls);

        // While deferred save is running, new workspace actions are rejected and duplicate user close waits.
        Assert.Equal(
            WorkspaceActionStatus.RejectedShuttingDown,
            await coordinator.RunWorkspaceActionAsync(_ => Task.CompletedTask));
        Assert.Equal(
            CloseDecision.CancelAndWaitForPendingSave,
            coordinator.EvaluateFormClosing(isOsShutdown: false, hasUnsavedChanges: true, promptUser: () =>
            {
                promptCalls++;
                return UnsavedChangesPromptChoice.SaveAndClose;
            }));
        Assert.Equal(1, promptCalls);

        Task<bool> deferredSaveTask = coordinator.CompleteDeferredCloseSaveAsync(
            async ct =>
            {
                Assert.False(ct.IsCancellationRequested);
                saveStarted.SetResult();
                return await allowSaveComplete.Task;
            },
            invokeClose: () => closeInvocations++);

        await saveStarted.Task;
        allowSaveComplete.SetResult(true);

        Assert.True(await deferredSaveTask);
        Assert.Equal(ShutdownState.ReadyToClose, coordinator.State);
        Assert.Equal(1, closeInvocations);

        // Re-invoked Close() must be allowed immediately without prompting again.
        CloseDecision secondDecision = coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () =>
            {
                promptCalls++;
                return UnsavedChangesPromptChoice.CancelClose;
            });

        Assert.Equal(CloseDecision.AllowCloseNow, secondDecision);
        Assert.Equal(ShutdownState.Closing, coordinator.State);
        Assert.Equal(1, promptCalls);
    }

    [Fact]
    public async Task TwoPhaseShutdown_WhenDeferredSaveFailsOrCancels_ResetsToIdleAndRemainsOpen()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        int closeInvocations = 0;

        Assert.Equal(
            CloseDecision.CancelAndRunDeferredSave,
            coordinator.EvaluateFormClosing(
                isOsShutdown: false,
                hasUnsavedChanges: true,
                promptUser: () => UnsavedChangesPromptChoice.SaveAndClose));

        bool failedResult = await coordinator.CompleteDeferredCloseSaveAsync(
            _ => Task.FromResult(false),
            invokeClose: () => closeInvocations++);

        Assert.False(failedResult);
        Assert.Equal(ShutdownState.Idle, coordinator.State);
        Assert.Equal(0, closeInvocations);

        // Next close attempt should prompt again and recover cleanly from OperationCanceledException too.
        Assert.Equal(
            CloseDecision.CancelAndRunDeferredSave,
            coordinator.EvaluateFormClosing(
                isOsShutdown: false,
                hasUnsavedChanges: true,
                promptUser: () => UnsavedChangesPromptChoice.SaveAndClose));

        bool canceledResult = await coordinator.CompleteDeferredCloseSaveAsync(
            ct => throw new OperationCanceledException(ct),
            invokeClose: () => closeInvocations++);

        Assert.False(canceledResult);
        Assert.Equal(ShutdownState.Idle, coordinator.State);
        Assert.Equal(0, closeInvocations);
    }

    [Fact]
    public async Task EvaluateFormClosing_WindowsShutDown_AllowsImmediateCloseEvenDuringPendingSave()
    {
        using var idleCoordinator = new MainFormAsyncLifecycleCoordinator();
        int promptCalls = 0;

        Assert.Equal(
            CloseDecision.AllowCloseNow,
            idleCoordinator.EvaluateFormClosing(
                isOsShutdown: true,
                hasUnsavedChanges: true,
                promptUser: () =>
                {
                    promptCalls++;
                    return UnsavedChangesPromptChoice.CancelClose;
                }));
        Assert.Equal(0, promptCalls);
        Assert.Equal(ShutdownState.Closing, idleCoordinator.State);

        using var savingCoordinator = new MainFormAsyncLifecycleCoordinator();
        Assert.Equal(
            CloseDecision.CancelAndRunDeferredSave,
            savingCoordinator.EvaluateFormClosing(
                isOsShutdown: false,
                hasUnsavedChanges: true,
                promptUser: () => UnsavedChangesPromptChoice.SaveAndClose));

        CancellationToken saveToken = savingCoordinator.GetShutdownToken();
        Assert.False(saveToken.IsCancellationRequested);

        Assert.Equal(
            CloseDecision.AllowCloseNow,
            savingCoordinator.EvaluateFormClosing(
                isOsShutdown: true,
                hasUnsavedChanges: true,
                promptUser: () => UnsavedChangesPromptChoice.CancelClose));
        Assert.Equal(ShutdownState.Closing, savingCoordinator.State);
        Assert.True(saveToken.IsCancellationRequested);

        int closeInvocations = 0;
        bool deferredResult = await savingCoordinator.CompleteDeferredCloseSaveAsync(
            _ => Task.FromResult(true),
            invokeClose: () => closeInvocations++);
        Assert.False(deferredResult);
        Assert.Equal(0, closeInvocations);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void OpenLevelHelper_MatrixRecalculationGuard_SkipsWhenMainFormOrRendererIsNullOrDisposed(
        bool mainFormIsNullOrDisposed,
        bool rendererIsNullOrDisposed,
        bool expectedShouldRun)
    {
        Assert.Equal(
            expectedShouldRun,
            OpenLevelHelper.ShouldRecalculateMatricesAfterImport(mainFormIsNullOrDisposed, rendererIsNullOrDisposed));

        int invocations = 0;
        bool executed = OpenLevelHelper.TryRecalculateMatricesAfterImport(
            mainFormIsNullOrDisposed,
            rendererIsNullOrDisposed,
            () => invocations++);

        Assert.Equal(expectedShouldRun, executed);
        Assert.Equal(expectedShouldRun ? 1 : 0, invocations);
    }
}
