using IndustrialPark;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.Other.Updating;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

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

    [Fact]
    public async Task PendingUpdate_AfterDeferredSaveSucceeds_SurvivesSaveAndLaunchesOnFormClosed()
    {
        var deletedPaths = new System.Collections.Generic.List<string>();
        using var coordinator = new MainFormAsyncLifecycleCoordinator(deleteFile: path => deletedPaths.Add(path));
        const string releasePath = "pending-release.json";

        coordinator.StagePendingUpdate(releasePath);
        Assert.Equal(releasePath, coordinator.PendingUpdateReleasePath);

        CloseDecision firstDecision = coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () => UnsavedChangesPromptChoice.SaveAndClose);
        Assert.Equal(CloseDecision.CancelAndRunDeferredSave, firstDecision);
        Assert.Equal(ShutdownState.SavingBeforeClose, coordinator.State);
        Assert.Equal(releasePath, coordinator.PendingUpdateReleasePath);
        Assert.Empty(deletedPaths);

        int closeInvocations = 0;
        bool saved = await coordinator.CompleteDeferredCloseSaveAsync(
            _ => Task.FromResult(true),
            invokeClose: () => closeInvocations++);
        Assert.True(saved);
        Assert.Equal(1, closeInvocations);
        Assert.Equal(ShutdownState.ReadyToClose, coordinator.State);
        Assert.Equal(releasePath, coordinator.PendingUpdateReleasePath);
        Assert.Empty(deletedPaths);

        CloseDecision secondDecision = coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () => UnsavedChangesPromptChoice.CancelClose);
        Assert.Equal(CloseDecision.AllowCloseNow, secondDecision);
        Assert.Equal(ShutdownState.Closing, coordinator.State);
        Assert.Equal(releasePath, coordinator.PendingUpdateReleasePath);

        // Launch runs before Dispose, matching MainForm.OnFormClosed teardown ordering.
        string launchedPath = null;
        int launchCount = 0;
        bool launched = coordinator.TryLaunchPendingUpdate(path =>
        {
            launchCount++;
            launchedPath = path;
        });

        Assert.True(launched);
        Assert.Equal(1, launchCount);
        Assert.Equal(releasePath, launchedPath);
        Assert.Null(coordinator.PendingUpdateReleasePath);
        Assert.Empty(deletedPaths);

        // Second call is idempotent and does not relaunch.
        Assert.False(coordinator.TryLaunchPendingUpdate(_ => launchCount++));
        Assert.Equal(1, launchCount);

        coordinator.Dispose();
        Assert.Empty(deletedPaths);
    }

    [Fact]
    public void PendingUpdate_WhenUserCancelsClose_DeletesReleaseFileAndDoesNotLaunch()
    {
        var deletedPaths = new System.Collections.Generic.List<string>();
        using var coordinator = new MainFormAsyncLifecycleCoordinator(deleteFile: path => deletedPaths.Add(path));
        const string releasePath = "canceled-release.json";

        coordinator.StagePendingUpdate(releasePath);

        CloseDecision decision = coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () => UnsavedChangesPromptChoice.CancelClose);

        Assert.Equal(CloseDecision.CancelClose, decision);
        Assert.Equal(ShutdownState.Idle, coordinator.State);
        Assert.Null(coordinator.PendingUpdateReleasePath);
        Assert.Equal([releasePath], deletedPaths);

        int launchCount = 0;
        Assert.False(coordinator.TryLaunchPendingUpdate(_ => launchCount++));
        Assert.Equal(0, launchCount);
    }

    [Fact]
    public async Task PendingUpdate_WhenDeferredSaveFailsOrThrows_DeletesReleaseFileAndDoesNotLaunch()
    {
        var deletedPaths = new System.Collections.Generic.List<string>();
        using var coordinator = new MainFormAsyncLifecycleCoordinator(deleteFile: path => deletedPaths.Add(path));

        // Case 1: Deferred save returns false
        const string firstRelease = "failed-save-release.json";
        coordinator.StagePendingUpdate(firstRelease);
        Assert.Equal(
            CloseDecision.CancelAndRunDeferredSave,
            coordinator.EvaluateFormClosing(false, true, () => UnsavedChangesPromptChoice.SaveAndClose));

        Assert.False(await coordinator.CompleteDeferredCloseSaveAsync(_ => Task.FromResult(false), invokeClose: () => { }));
        Assert.Equal(ShutdownState.Idle, coordinator.State);
        Assert.Null(coordinator.PendingUpdateReleasePath);
        Assert.Equal([firstRelease], deletedPaths);
        Assert.False(coordinator.TryLaunchPendingUpdate(_ => Assert.Fail("Updater should not launch after failed save.")));

        // Case 2: Deferred save throws an exception
        const string secondRelease = "throwing-save-release.json";
        Exception capturedError = null;
        coordinator.StagePendingUpdate(secondRelease);
        Assert.Equal(
            CloseDecision.CancelAndRunDeferredSave,
            coordinator.EvaluateFormClosing(false, true, () => UnsavedChangesPromptChoice.SaveAndClose));

        Assert.False(await coordinator.CompleteDeferredCloseSaveAsync(
            _ => throw new InvalidOperationException("disk full"),
            invokeClose: () => { },
            onError: ex => capturedError = ex));
        Assert.IsType<InvalidOperationException>(capturedError);
        Assert.Equal(ShutdownState.Idle, coordinator.State);
        Assert.Null(coordinator.PendingUpdateReleasePath);
        Assert.Equal([firstRelease, secondRelease], deletedPaths);
        Assert.False(coordinator.TryLaunchPendingUpdate(_ => Assert.Fail("Updater should not launch after throwing save.")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PendingUpdate_CleanupFailure_CatchesIOExceptionAndUnauthorizedAccessException(bool throwUnauthorized)
    {
        int deleteAttempts = 0;
        using var coordinator = new MainFormAsyncLifecycleCoordinator(deleteFile: _ =>
        {
            deleteAttempts++;
            throw throwUnauthorized
                ? new System.UnauthorizedAccessException("access denied")
                : new System.IO.IOException("file locked");
        });

        coordinator.StagePendingUpdate("locked-release.json");

        CloseDecision decision = coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () => UnsavedChangesPromptChoice.CancelClose);

        Assert.Equal(CloseDecision.CancelClose, decision);
        Assert.Equal(ShutdownState.Idle, coordinator.State);
        Assert.Null(coordinator.PendingUpdateReleasePath);
        Assert.Equal(1, deleteAttempts);
    }

    [Fact]
    public async Task RunUpdateCheckAsync_RejectsOverlappingCatchesErrorsAndAlwaysResetsFlag()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<WorkspaceActionStatus> firstCheck = coordinator.RunUpdateCheckAsync(async _ =>
        {
            entered.SetResult();
            await release.Task;
        });

        await entered.Task;
        Assert.True(coordinator.IsCheckingForUpdates);

        WorkspaceActionStatus overlapping = await coordinator.RunUpdateCheckAsync(_ => Task.CompletedTask);
        Assert.Equal(WorkspaceActionStatus.RejectedBusy, overlapping);

        release.SetResult();
        Assert.Equal(WorkspaceActionStatus.Completed, await firstCheck);
        Assert.False(coordinator.IsCheckingForUpdates);

        Exception captured = null;
        WorkspaceActionStatus failed = await coordinator.RunUpdateCheckAsync(
            _ => throw new InvalidOperationException("unexpected updater error"),
            isUiDisposed: () => false,
            onError: ex => captured = ex);

        Assert.Equal(WorkspaceActionStatus.Failed, failed);
        Assert.IsType<InvalidOperationException>(captured);
        Assert.False(coordinator.IsCheckingForUpdates);

        // Subsequent check still succeeds after failure.
        WorkspaceActionStatus afterFailure = await coordinator.RunUpdateCheckAsync(_ => Task.CompletedTask);
        Assert.Equal(WorkspaceActionStatus.Completed, afterFailure);
        Assert.False(coordinator.IsCheckingForUpdates);
    }

    [Fact]
    public async Task DeferredClose_MovesStateOutOfIdle_PreservesPendingUpdate_AndLaunchesOnceBeforeDispose()
    {
        var deletedPaths = new System.Collections.Generic.List<string>();
        using var coordinator = new MainFormAsyncLifecycleCoordinator(deleteFile: path => deletedPaths.Add(path));
        const string releasePath = "deferred-randomizer-release.json";

        coordinator.StagePendingUpdate(releasePath);
        Assert.True(coordinator.BeginDeferredClose());
        Assert.Equal(ShutdownState.DeferringClose, coordinator.State);
        Assert.True(coordinator.IsDeferredClosePending);
        Assert.True(coordinator.IsClosingOrSaving);
        Assert.Equal(releasePath, coordinator.PendingUpdateReleasePath);
        Assert.Empty(deletedPaths);

        // Idempotent while already deferring close, and blocks new actions/update checks.
        Assert.True(coordinator.BeginDeferredClose());
        Assert.Equal(
            WorkspaceActionStatus.RejectedShuttingDown,
            await coordinator.RunWorkspaceActionAsync(_ => Task.CompletedTask));
        Assert.Equal(
            WorkspaceActionStatus.RejectedShuttingDown,
            await coordinator.RunUpdateCheckAsync(_ => Task.CompletedTask));

        int closeCalls = 0;
        bool completed = coordinator.CompleteDeferredClose(
            invokeClose: () =>
            {
                closeCalls++;
                coordinator.MarkClosing();
            },
            isUiDisposed: () => false);

        Assert.True(completed);
        Assert.Equal(1, closeCalls);
        Assert.Equal(ShutdownState.Closing, coordinator.State);
        Assert.False(coordinator.IsDeferredClosePending);
        Assert.Equal(releasePath, coordinator.PendingUpdateReleasePath);
        Assert.Empty(deletedPaths);

        string launchedPath = null;
        int launchCount = 0;
        Assert.True(coordinator.TryLaunchPendingUpdate(path =>
        {
            launchCount++;
            launchedPath = path;
        }));
        Assert.Equal(1, launchCount);
        Assert.Equal(releasePath, launchedPath);
        Assert.Null(coordinator.PendingUpdateReleasePath);
        Assert.Empty(deletedPaths);

        // Second launch attempt is a no-op.
        Assert.False(coordinator.TryLaunchPendingUpdate(_ => launchCount++));
        Assert.Equal(1, launchCount);

        coordinator.Dispose();
    }

    [Fact]
    public void CancelDeferredClose_ReturnsToIdle_AndDeletesPendingUpdateReleaseFile()
    {
        var deletedPaths = new System.Collections.Generic.List<string>();
        using var coordinator = new MainFormAsyncLifecycleCoordinator(deleteFile: path => deletedPaths.Add(path));
        const string releasePath = "canceled-deferred-release.json";

        coordinator.StagePendingUpdate(releasePath);
        Assert.True(coordinator.BeginDeferredClose());
        Assert.Equal(ShutdownState.DeferringClose, coordinator.State);

        coordinator.CancelDeferredClose();

        Assert.Equal(ShutdownState.Idle, coordinator.State);
        Assert.False(coordinator.IsDeferredClosePending);
        Assert.Null(coordinator.PendingUpdateReleasePath);
        Assert.Equal([releasePath], deletedPaths);
        Assert.False(coordinator.TryLaunchPendingUpdate(_ => Assert.Fail("Updater should not launch after CancelDeferredClose.")));
    }

    [Fact]
    public void CancelShutdown_AndDispose_AndOsShutdown_InvokeTokenCallbacksOutsideLocksWithoutDeadlock()
    {
        // Case 1: CancelShutdown callback reads coordinator state from another thread synchronously.
        using (var coordinator = new MainFormAsyncLifecycleCoordinator())
        {
            bool callbackRan = false;
            CancellationToken token = coordinator.GetShutdownToken();
            using var reg = token.Register(() =>
            {
                Task.Run(() =>
                {
                    Assert.True(coordinator.IsShutdownRequested);
                    Assert.Equal(ShutdownState.Idle, coordinator.State);
                    Assert.True(coordinator.GetShutdownToken().IsCancellationRequested);
                }).GetAwaiter().GetResult();
                callbackRan = true;
            });

            coordinator.CancelShutdown();
            Assert.True(callbackRan);
        }

        // Case 2: EvaluateFormClosing OS shutdown during deferred save invokes callback outside locks.
        using (var coordinator = new MainFormAsyncLifecycleCoordinator())
        {
            Assert.Equal(
                CloseDecision.CancelAndRunDeferredSave,
                coordinator.EvaluateFormClosing(false, true, () => UnsavedChangesPromptChoice.SaveAndClose));

            bool callbackRan = false;
            CancellationToken token = coordinator.GetShutdownToken();
            using var reg = token.Register(() =>
            {
                Task.Run(() =>
                {
                    Assert.True(coordinator.IsShutdownRequested);
                    Assert.Equal(ShutdownState.Closing, coordinator.State);
                }).GetAwaiter().GetResult();
                callbackRan = true;
            });

            Assert.Equal(CloseDecision.AllowCloseNow, coordinator.EvaluateFormClosing(isOsShutdown: true, hasUnsavedChanges: true));
            Assert.True(callbackRan);
        }

        // Case 3: Dispose invokes callback outside locks without deadlocking cross-thread reads.
        {
            var coordinator = new MainFormAsyncLifecycleCoordinator();
            bool callbackRan = false;
            CancellationToken token = coordinator.GetShutdownToken();
            using var reg = token.Register(() =>
            {
                Task.Run(() =>
                {
                    Assert.True(coordinator.IsShutdownRequested);
                    Assert.Equal(ShutdownState.Closing, coordinator.State);
                    Assert.True(coordinator.GetShutdownToken().IsCancellationRequested);
                }).GetAwaiter().GetResult();
                callbackRan = true;
            });

            coordinator.Dispose();
            Assert.True(callbackRan);
        }
    }

    [Fact]
    public void EvaluateFormClosing_EntersPromptingToClose_BlocksOverlappingWorkAndReentrantPrompts()
    {
        var deletedPaths = new System.Collections.Generic.List<string>();
        using var coordinator = new MainFormAsyncLifecycleCoordinator(deleteFile: deletedPaths.Add);
        coordinator.StagePendingUpdate("prompt-release.json");

        int promptCount = 0;
        WorkspaceActionStatus workspaceStatusDuringPrompt = WorkspaceActionStatus.Completed;
        WorkspaceActionStatus updateCheckStatusDuringPrompt = WorkspaceActionStatus.Completed;
        CloseDecision reentrantDecision = CloseDecision.AllowCloseNow;
        ShutdownState stateDuringPrompt = ShutdownState.Idle;
        bool closingOrSavingDuringPrompt = false;

        CloseDecision decision = coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () =>
            {
                promptCount++;
                stateDuringPrompt = coordinator.State;
                closingOrSavingDuringPrompt = coordinator.IsClosingOrSaving;

                workspaceStatusDuringPrompt = coordinator.RunWorkspaceActionAsync(_ => Task.CompletedTask).GetAwaiter().GetResult();
                updateCheckStatusDuringPrompt = coordinator.RunUpdateCheckAsync(_ => Task.CompletedTask).GetAwaiter().GetResult();
                reentrantDecision = coordinator.EvaluateFormClosing(
                    isOsShutdown: false,
                    hasUnsavedChanges: true,
                    promptUser: () =>
                    {
                        promptCount++;
                        return UnsavedChangesPromptChoice.CloseWithoutSaving;
                    });

                return UnsavedChangesPromptChoice.CancelClose;
            });

        Assert.Equal(1, promptCount);
        Assert.Equal(ShutdownState.PromptingToClose, stateDuringPrompt);
        Assert.True(closingOrSavingDuringPrompt);
        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, workspaceStatusDuringPrompt);
        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, updateCheckStatusDuringPrompt);
        Assert.Equal(CloseDecision.CancelClose, reentrantDecision);

        Assert.Equal(CloseDecision.CancelClose, decision);
        Assert.Equal(ShutdownState.Idle, coordinator.State);
        Assert.False(coordinator.IsClosingOrSaving);
        Assert.Null(coordinator.PendingUpdateReleasePath);
        Assert.Equal(["prompt-release.json"], deletedPaths);
    }

    [Fact]
    public void EvaluateFormClosing_WhenPromptUserThrows_RecoversToIdleAndDeletesPendingUpdate()
    {
        var deletedPaths = new System.Collections.Generic.List<string>();
        using var coordinator = new MainFormAsyncLifecycleCoordinator(deleteFile: deletedPaths.Add);
        coordinator.StagePendingUpdate("throwing-prompt-release.json");

        Assert.Throws<InvalidOperationException>(() =>
            coordinator.EvaluateFormClosing(
                isOsShutdown: false,
                hasUnsavedChanges: true,
                promptUser: () =>
                {
                    Assert.Equal(ShutdownState.PromptingToClose, coordinator.State);
                    throw new InvalidOperationException("dialog failed");
                }));

        Assert.Equal(ShutdownState.Idle, coordinator.State);
        Assert.False(coordinator.IsClosingOrSaving);
        Assert.Null(coordinator.PendingUpdateReleasePath);
        Assert.Equal(["throwing-prompt-release.json"], deletedPaths);
    }

    [Fact]
    public void CompleteDeferredClose_WhenUiDisposedRaceOrObjectDisposed_TransitionsToClosingAndReturnsFalse()
    {
        // Case 1: isUiDisposed turns true after transitioning to ReadyToClose.
        using (var coordinator = new MainFormAsyncLifecycleCoordinator())
        {
            Assert.True(coordinator.BeginDeferredClose());
            int checks = 0;
            int closeCalls = 0;

            bool completed = coordinator.CompleteDeferredClose(
                invokeClose: () => closeCalls++,
                isUiDisposed: () =>
                {
                    // Cross-thread read proves isUiDisposed is not called under internal lock.
                    _ = Task.Run(() => coordinator.State).GetAwaiter().GetResult();
                    return ++checks >= 2;
                });

            Assert.False(completed);
            Assert.Equal(0, closeCalls);
            Assert.Equal(ShutdownState.Closing, coordinator.State);
        }

        // Case 2: invokeClose throws ObjectDisposedException.
        using (var coordinator = new MainFormAsyncLifecycleCoordinator())
        {
            Assert.True(coordinator.BeginDeferredClose());

            bool completed = coordinator.CompleteDeferredClose(
                invokeClose: () => throw new ObjectDisposedException("MainForm"),
                isUiDisposed: () => false);

            Assert.False(completed);
            Assert.Equal(ShutdownState.Closing, coordinator.State);
        }
    }

    [Fact]
    public async Task CompleteDeferredCloseSaveAsync_WhenUiDisposedRaceOrObjectDisposed_TransitionsToClosingAndReturnsFalse()
    {
        // Case 1: isUiDisposed turns true after ReadyToClose transition.
        using (var coordinator = new MainFormAsyncLifecycleCoordinator())
        {
            Assert.Equal(
                CloseDecision.CancelAndRunDeferredSave,
                coordinator.EvaluateFormClosing(false, true, () => UnsavedChangesPromptChoice.SaveAndClose));

            int checks = 0;
            int closeCalls = 0;
            bool completed = await coordinator.CompleteDeferredCloseSaveAsync(
                _ => Task.FromResult(true),
                invokeClose: () => closeCalls++,
                isUiDisposed: () =>
                {
                    _ = Task.Run(() => coordinator.State).GetAwaiter().GetResult();
                    return ++checks >= 2;
                });

            Assert.False(completed);
            Assert.Equal(0, closeCalls);
            Assert.Equal(ShutdownState.Closing, coordinator.State);
        }

        // Case 2: invokeClose throws ObjectDisposedException.
        using (var coordinator = new MainFormAsyncLifecycleCoordinator())
        {
            Assert.Equal(
                CloseDecision.CancelAndRunDeferredSave,
                coordinator.EvaluateFormClosing(false, true, () => UnsavedChangesPromptChoice.SaveAndClose));

            bool completed = await coordinator.CompleteDeferredCloseSaveAsync(
                _ => Task.FromResult(true),
                invokeClose: () => throw new ObjectDisposedException("MainForm"),
                isUiDisposed: () => false);

            Assert.False(completed);
            Assert.Equal(ShutdownState.Closing, coordinator.State);
        }
    }

    [Fact]
    public void TryLaunchPendingUpdate_WhenLaunchThrows_DeletesReleaseFileAndInvokesOnError()
    {
        var deletedPaths = new System.Collections.Generic.List<string>();
        using var coordinator = new MainFormAsyncLifecycleCoordinator(deleteFile: deletedPaths.Add);
        const string releasePath = "launch-failure-release.json";
        coordinator.StagePendingUpdate(releasePath);

        Exception captured = null;
        bool launched = coordinator.TryLaunchPendingUpdate(
            _ => throw new InvalidOperationException("updater failed to start"),
            onError: ex => captured = ex);

        Assert.False(launched);
        Assert.IsType<InvalidOperationException>(captured);
        Assert.Null(coordinator.PendingUpdateReleasePath);
        Assert.Equal([releasePath], deletedPaths);
    }

    [Fact]
    public void Dispose_DeletesUnconsumedPendingUpdateReleaseFile()
    {
        var deletedPaths = new System.Collections.Generic.List<string>();
        var coordinator = new MainFormAsyncLifecycleCoordinator(deleteFile: deletedPaths.Add);
        const string releasePath = "unconsumed-dispose-release.json";
        coordinator.StagePendingUpdate(releasePath);

        coordinator.Dispose();
        coordinator.Dispose();

        Assert.Null(coordinator.PendingUpdateReleasePath);
        Assert.Equal([releasePath], deletedPaths);
        Assert.False(coordinator.TryLaunchPendingUpdate(_ => Assert.Fail("Should not launch after Dispose.")));
    }

    [Fact]
    public void CompleteFormClosedLifecycle_LaunchesPendingUpdateBeforeDisposingCoordinator()
    {
        var deletedPaths = new System.Collections.Generic.List<string>();
        var coordinator = new MainFormAsyncLifecycleCoordinator(deleteFile: deletedPaths.Add);
        const string releasePath = "onformclosed-release.json";
        coordinator.StagePendingUpdate(releasePath);

        bool wasShutdownBeforeLaunch = true;
        string launchedPath = null;

        MainForm.CompleteFormClosedLifecycle(
            coordinator,
            launchUpdater: path =>
            {
                wasShutdownBeforeLaunch = coordinator.IsShutdownRequested;
                launchedPath = path;
            });

        Assert.False(wasShutdownBeforeLaunch);
        Assert.Equal(releasePath, launchedPath);
        Assert.Empty(deletedPaths);
        Assert.True(coordinator.IsShutdownRequested);
        Assert.Equal(ShutdownState.Closing, coordinator.State);
    }

    [Fact]
    public async Task EvaluateFormClosing_WhenWorkspaceActionRunning_RejectsNonOsCloseWithoutPromptAndCancelsStagedUpdate()
    {
        var deletedPaths = new System.Collections.Generic.List<string>();
        using var coordinator = new MainFormAsyncLifecycleCoordinator(deleteFile: deletedPaths.Add);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<WorkspaceActionStatus> workspaceTask = coordinator.RunWorkspaceActionAsync(async _ =>
        {
            entered.SetResult();
            await release.Task;
        });

        await entered.Task;
        Assert.True(coordinator.IsWorkspaceActionRunning);

        int promptCalls = 0;
        CloseDecision dirtyDecision = coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () =>
            {
                promptCalls++;
                return UnsavedChangesPromptChoice.CloseWithoutSaving;
            });

        Assert.Equal(CloseDecision.CancelClose, dirtyDecision);
        Assert.Equal(0, promptCalls);
        Assert.Equal(ShutdownState.Idle, coordinator.State);

        CloseDecision cleanDecision = coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: false,
            promptUser: () =>
            {
                promptCalls++;
                return UnsavedChangesPromptChoice.CloseWithoutSaving;
            });

        Assert.Equal(CloseDecision.CancelClose, cleanDecision);
        Assert.Equal(0, promptCalls);
        Assert.Equal(ShutdownState.Idle, coordinator.State);

        // Staged update close during an active workspace action leaves State == Idle so
        // UpdateCloseCoordinator.CloseForUpdateWithLifecycle cancels the staged update.
        const string releasePath = "workspace-active-update.json";
        var processCoordinator = new AppUpdateProcessCoordinator();
        UpdateStatus checkStatus = await processCoordinator.CheckForUpdatesCoreAsync(
            throttle: false,
            updaterPath: "Updater.exe",
            fileExists: _ => true,
            startUpdater: _ => new StubUpdaterProcessHandle(exitCode: 0),
            checkEditorFilesAsync: _ => Task.FromResult(UpdateStatus.AlreadyUpToDate),
            prompts: new UpdatePromptCallbacks(),
            releasePath: releasePath,
            workingDirectory: ".",
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(UpdateStatus.Downloaded, checkStatus);

        var closeCoordinator = new UpdateCloseCoordinator(processCoordinator);
        CloseDecision updateCloseDecision = CloseDecision.AllowCloseNow;
        closeCoordinator.CloseForUpdateWithLifecycle(
            isFormUnavailable: () => false,
            closeForm: () =>
            {
                updateCloseDecision = coordinator.EvaluateFormClosing(
                    isOsShutdown: false,
                    hasUnsavedChanges: true,
                    promptUser: () =>
                    {
                        promptCalls++;
                        return UnsavedChangesPromptChoice.SaveAndClose;
                    });
            },
            lifecycleCoordinator: coordinator);

        Assert.Equal(CloseDecision.CancelClose, updateCloseDecision);
        Assert.Equal(0, promptCalls);
        Assert.Equal(ShutdownState.Idle, coordinator.State);
        Assert.Null(coordinator.PendingUpdateReleasePath);
        Assert.Equal([releasePath], deletedPaths);

        // Once the workspace action finishes, normal close prompting resumes.
        release.SetResult();
        Assert.Equal(WorkspaceActionStatus.Completed, await workspaceTask);
        Assert.False(coordinator.IsWorkspaceActionRunning);

        CloseDecision afterWorkspaceDecision = coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () =>
            {
                promptCalls++;
                return UnsavedChangesPromptChoice.CancelClose;
            });
        Assert.Equal(CloseDecision.CancelClose, afterWorkspaceDecision);
        Assert.Equal(1, promptCalls);
        Assert.Equal(ShutdownState.Idle, coordinator.State);
    }

    [Fact]
    public async Task EvaluateFormClosing_WhenWorkspaceActionRunning_OsShutdownCancelsShutdownAndAllowsCloseNow()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken workspaceToken = default;

        Task<WorkspaceActionStatus> workspaceTask = coordinator.RunWorkspaceActionAsync(async ct =>
        {
            workspaceToken = ct;
            entered.SetResult();
            await release.Task;
        });

        await entered.Task;
        Assert.True(coordinator.IsWorkspaceActionRunning);
        Assert.False(workspaceToken.IsCancellationRequested);

        bool tokenCallbackRan = false;
        using var reg = workspaceToken.Register(() =>
        {
            Task.Run(() =>
            {
                Assert.True(coordinator.IsShutdownRequested);
                Assert.Equal(ShutdownState.Closing, coordinator.State);
            }).GetAwaiter().GetResult();
            tokenCallbackRan = true;
        });

        int promptCalls = 0;
        CloseDecision decision = coordinator.EvaluateFormClosing(
            isOsShutdown: true,
            hasUnsavedChanges: true,
            promptUser: () =>
            {
                promptCalls++;
                return UnsavedChangesPromptChoice.CancelClose;
            });

        Assert.Equal(CloseDecision.AllowCloseNow, decision);
        Assert.Equal(0, promptCalls);
        Assert.Equal(ShutdownState.Closing, coordinator.State);
        Assert.True(coordinator.IsShutdownRequested);
        Assert.True(workspaceToken.IsCancellationRequested);
        Assert.True(tokenCallbackRan);

        release.SetResult();
        Assert.Equal(WorkspaceActionStatus.Completed, await workspaceTask);
    }

    private sealed class StubUpdaterProcessHandle(int exitCode) : AutomaticUpdater.IUpdaterProcessHandle
    {
        public int ExitCode { get; } = exitCode;
        public bool HasExited => true;
        public Task WaitForExitAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public void Kill(bool entireProcessTree) { }
        public void Dispose() { }
    }
}
