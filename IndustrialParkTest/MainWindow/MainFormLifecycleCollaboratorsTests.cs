using IndustrialPark;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class MainFormLifecycleCollaboratorsTests
{
    [Fact]
    public void ShutdownCancellationController_LockFreeCancelAndDispose_DoNotDeadlockCallbacks()
    {
        var controller = new ShutdownCancellationController();
        CancellationToken liveToken = controller.GetShutdownToken();
        Assert.False(liveToken.IsCancellationRequested);
        Assert.False(controller.IsShutdownRequested);
        Assert.False(controller.IsDisposed);

        bool cancelCallbackRan = false;
        using var reg = liveToken.Register(() =>
        {
            Task.Run(() =>
            {
                Assert.True(controller.IsShutdownRequested);
                Assert.True(controller.GetShutdownToken().IsCancellationRequested);
                controller.Cancel();
            }).GetAwaiter().GetResult();
            cancelCallbackRan = true;
        });

        controller.Cancel();
        Assert.True(cancelCallbackRan);
        Assert.True(liveToken.IsCancellationRequested);
        Assert.True(controller.IsShutdownRequested);
        Assert.False(controller.IsDisposed);

        controller.Dispose();
        controller.Dispose();
        controller.Cancel();

        Assert.True(controller.IsDisposed);
        Assert.True(controller.IsShutdownRequested);
        Assert.True(controller.GetShutdownToken().IsCancellationRequested);
    }

    [Fact]
    public void ShutdownCancellationController_DisposeWithoutPriorCancel_CancelsLiveTokenOutsideLock()
    {
        var controller = new ShutdownCancellationController();
        CancellationToken liveToken = controller.GetShutdownToken();
        bool callbackRan = false;

        using var reg = liveToken.Register(() =>
        {
            Task.Run(() =>
            {
                Assert.True(controller.IsDisposed);
                Assert.True(controller.IsShutdownRequested);
                Assert.True(controller.GetShutdownToken().IsCancellationRequested);
            }).GetAwaiter().GetResult();
            callbackRan = true;
        });

        controller.Dispose();
        Assert.True(callbackRan);
        Assert.True(liveToken.IsCancellationRequested);
    }

    [Fact]
    public async Task ExclusiveAsyncActionGate_EnforcesExclusivityGuardsAndErrorSuppression()
    {
        bool shutdown = false;
        bool closing = false;
        using var cts = new CancellationTokenSource();
        var gate = new ExclusiveAsyncActionGate(
            isShutdownRequested: () => shutdown,
            isClosingOrSaving: () => closing,
            getShutdownToken: () => cts.Token);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<WorkspaceActionStatus> first = gate.RunGuardedAsync(async ct =>
        {
            Assert.Equal(cts.Token, ct);
            entered.SetResult();
            await release.Task;
        });

        await entered.Task;
        Assert.True(gate.IsRunning);
        Assert.Equal(WorkspaceActionStatus.RejectedBusy, await gate.RunGuardedAsync(_ => Task.CompletedTask));

        release.SetResult();
        Assert.Equal(WorkspaceActionStatus.Completed, await first);
        Assert.False(gate.IsRunning);

        int errorCount = 0;
        Assert.Equal(
            WorkspaceActionStatus.Canceled,
            await gate.RunGuardedAsync(ct => throw new OperationCanceledException(ct), onError: _ => errorCount++));
        Assert.Equal(
            WorkspaceActionStatus.Disposed,
            await gate.RunGuardedAsync(_ => throw new ObjectDisposedException("test"), onError: _ => errorCount++));
        Assert.Equal(0, errorCount);

        Exception captured = null;
        Assert.Equal(
            WorkspaceActionStatus.Failed,
            await gate.RunGuardedAsync(_ => throw new InvalidOperationException("err"), onError: ex => captured = ex));
        Assert.IsType<InvalidOperationException>(captured);

        closing = true;
        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, await gate.RunGuardedAsync(_ => Task.CompletedTask));
        closing = false;

        shutdown = true;
        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, await gate.RunGuardedAsync(_ => Task.CompletedTask));
    }

    [Fact]
    public void PendingUpdateStager_StagesReplacesLaunchesOnceAndCleansUpOnFailureOrDispose()
    {
        var deleted = new List<string>();
        ShutdownState state = ShutdownState.Idle;
        var stager = new PendingUpdateStager(
            deleteFile: deleted.Add,
            isShutdownRequested: () => false,
            getState: () => state);

        Assert.Throws<ArgumentException>(() => stager.StagePendingUpdate("   "));

        stager.StagePendingUpdate("first.json");
        Assert.Equal("first.json", stager.PendingUpdateReleasePath);
        Assert.Empty(deleted);

        // Replacing with a different path deletes the old file.
        stager.StagePendingUpdate("second.json");
        Assert.Equal("second.json", stager.PendingUpdateReleasePath);
        Assert.Equal(["first.json"], deleted);

        // Replacing with the same path (case-insensitive) does not delete it.
        stager.StagePendingUpdate("SECOND.JSON");
        Assert.Equal(["first.json"], deleted);

        // Launch failure deletes the staged file and reports error.
        Exception launchError = null;
        bool launched = stager.TryLaunchPendingUpdate(
            _ => throw new IOException("spawn failed"),
            onError: ex => launchError = ex);
        Assert.False(launched);
        Assert.IsType<IOException>(launchError);
        Assert.Null(stager.PendingUpdateReleasePath);
        Assert.Equal(["first.json", "SECOND.JSON"], deleted);

        // Staging while Closing deletes immediately without storing.
        state = ShutdownState.Closing;
        stager.StagePendingUpdate("closing.json");
        Assert.Null(stager.PendingUpdateReleasePath);
        Assert.Equal(["first.json", "SECOND.JSON", "closing.json"], deleted);

        // Unconsumed staged file is deleted on Dispose().
        state = ShutdownState.Idle;
        stager.StagePendingUpdate("unconsumed.json");
        stager.Dispose();
        stager.Dispose();
        Assert.Null(stager.PendingUpdateReleasePath);
        Assert.Equal(["first.json", "SECOND.JSON", "closing.json", "unconsumed.json"], deleted);

        // Staging after Dispose() deletes immediately.
        stager.StagePendingUpdate("after-dispose.json");
        Assert.Null(stager.PendingUpdateReleasePath);
        Assert.Equal(["first.json", "SECOND.JSON", "closing.json", "unconsumed.json", "after-dispose.json"], deleted);
    }

    [Fact]
    public void FormShutdownStateMachine_OsShutdownDuringPromptingToClose_TransitionsToClosingAndCancelsOutsideLock()
    {
        using var cancellation = new ShutdownCancellationController();
        int pendingUpdateCancels = 0;
        var stateMachine = new FormShutdownStateMachine(
            cancellation,
            cancelPendingUpdate: () => pendingUpdateCancels++);

        bool tokenCallbackRan = false;
        using var reg = cancellation.GetShutdownToken().Register(() =>
        {
            Task.Run(() =>
            {
                Assert.Equal(ShutdownState.Closing, stateMachine.State);
                Assert.True(cancellation.IsShutdownRequested);
            }).GetAwaiter().GetResult();
            tokenCallbackRan = true;
        });

        CloseDecision outerDecision = stateMachine.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () =>
            {
                Assert.Equal(ShutdownState.PromptingToClose, stateMachine.State);
                Assert.True(stateMachine.IsClosingOrSaving);

                CloseDecision osDecision = stateMachine.EvaluateFormClosing(
                    isOsShutdown: true,
                    hasUnsavedChanges: true);
                Assert.Equal(CloseDecision.AllowCloseNow, osDecision);
                return UnsavedChangesPromptChoice.CancelClose;
            });

        Assert.Equal(CloseDecision.AllowCloseNow, outerDecision);
        Assert.True(tokenCallbackRan);
        Assert.Equal(ShutdownState.Closing, stateMachine.State);
        Assert.Equal(0, pendingUpdateCancels);
    }

    [Fact]
    public void FormShutdownStateMachine_WhenWorkspaceActionRunning_GatesNonOsCloseAndAllowsOsShutdownOutsideLock()
    {
        using var cancellation = new ShutdownCancellationController();
        bool workspaceRunning = true;
        int workspaceChecks = 0;
        FormShutdownStateMachine stateMachine = null;
        stateMachine = new FormShutdownStateMachine(
            cancellation,
            isWorkspaceActionRunning: () =>
            {
                workspaceChecks++;
                // Cross-thread read proves isWorkspaceActionRunning is evaluated outside syncRoot.
                _ = Task.Run(() => stateMachine.State).GetAwaiter().GetResult();
                return workspaceRunning;
            });

        int promptCalls = 0;
        CloseDecision blockedDecision = stateMachine.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () =>
            {
                promptCalls++;
                return UnsavedChangesPromptChoice.SaveAndClose;
            });

        Assert.Equal(CloseDecision.CancelClose, blockedDecision);
        Assert.Equal(0, promptCalls);
        Assert.Equal(1, workspaceChecks);
        Assert.Equal(ShutdownState.Idle, stateMachine.State);
        Assert.False(cancellation.IsShutdownRequested);

        bool tokenCallbackRan = false;
        using var reg = cancellation.GetShutdownToken().Register(() =>
        {
            Task.Run(() =>
            {
                Assert.Equal(ShutdownState.Closing, stateMachine.State);
                Assert.True(cancellation.IsShutdownRequested);
            }).GetAwaiter().GetResult();
            tokenCallbackRan = true;
        });

        CloseDecision osDecision = stateMachine.EvaluateFormClosing(
            isOsShutdown: true,
            hasUnsavedChanges: true,
            promptUser: () =>
            {
                promptCalls++;
                return UnsavedChangesPromptChoice.CancelClose;
            });

        Assert.Equal(CloseDecision.AllowCloseNow, osDecision);
        Assert.Equal(0, promptCalls);
        Assert.Equal(ShutdownState.Closing, stateMachine.State);
        Assert.True(cancellation.IsShutdownRequested);
        Assert.True(tokenCallbackRan);
    }

    [Fact]
    public void MessageBox_OverrideForTesting_ExplicitMainOwnerTakesPrecedenceOverActiveChildWindow()
    {
        var mainFormWindow = new StubWin32Window(new IntPtr(1001));
        var activeChildWindow = new StubWin32Window(new IntPtr(2002));
        var capturedOwners = new List<IWin32Window>();

        using (IndustrialPark.Other.MessageBox.OverrideForTesting(
            (resolvedOwner, _, _, _, _, _) =>
            {
                capturedOwners.Add(resolvedOwner);
                return DialogResult.Yes;
            },
            owner => ModalOwnerResolver.Resolve(owner, () => activeChildWindow, () => mainFormWindow)))
        {
            // Explicit owner (e.g. ModalOwnerResolver.Resolve(mainForm)) takes precedence over an active child window.
            IWin32Window explicitOwner = ModalOwnerResolver.Resolve(mainFormWindow, () => activeChildWindow, () => mainFormWindow);
            Assert.Same(mainFormWindow, explicitOwner);

            DialogResult explicitResult = IndustrialPark.Other.MessageBox.Show(
                explicitOwner,
                "Unsaved changes",
                "Warning",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Warning);
            Assert.Equal(DialogResult.Yes, explicitResult);

            // Ownerless calls still fall back to the active child window before MainForm.
            DialogResult ownerlessResult = IndustrialPark.Other.MessageBox.Show(
                "Ownerless prompt",
                "Warning",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Warning);
            Assert.Equal(DialogResult.Yes, ownerlessResult);
        }

        Assert.Equal(2, capturedOwners.Count);
        Assert.Same(mainFormWindow, capturedOwners[0]);
        Assert.Same(activeChildWindow, capturedOwners[1]);
    }

    [Fact]
    public async Task AutomaticUpdater_WorksWithCustomIPendingUpdateLifecycleImplementation()
    {
        var customLifecycle = new StubPendingUpdateLifecycle();
        string tempRelease = Path.Combine(Path.GetTempPath(), $"ip_stub_release_{Guid.NewGuid():N}.json");
        File.WriteAllText(tempRelease, "{\"TagName\":\"v1.0.0\"}");

        try
        {
            int closeCalls = 0;
            await AutomaticUpdater.CheckForUpdatesNowCoreAsync(
                checkForUpdatesAsync: _ => Task.FromResult(UpdateStatus.AlreadyUpToDate),
                isFormUnavailable: () => false,
                closeForUpdate: () => closeCalls++,
                lifecycleCoordinator: customLifecycle,
                prompts: new UpdatePromptCallbacks(),
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(0, closeCalls);
            Assert.Null(customLifecycle.PendingUpdateReleasePath);
        }
        finally
        {
            if (File.Exists(tempRelease))
                File.Delete(tempRelease);
        }
    }

    private sealed class StubPendingUpdateLifecycle : IPendingUpdateLifecycle
    {
        public bool IsShutdownRequested { get; set; }
        public ShutdownState State { get; set; } = ShutdownState.Idle;
        public string PendingUpdateReleasePath { get; private set; }
        public void StagePendingUpdate(string releasePath) => PendingUpdateReleasePath = releasePath;
        public void CancelPendingUpdate() => PendingUpdateReleasePath = null;
        public bool TryLaunchPendingUpdate(Action<string> launchUpdater, Action<Exception> onError = null) => false;
    }

    private sealed class StubWin32Window(IntPtr handle) : IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }
}
