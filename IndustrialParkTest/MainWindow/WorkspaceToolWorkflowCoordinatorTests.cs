using IndustrialPark;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class WorkspaceToolWorkflowCoordinatorTests
{
    private sealed class DisposableTracker : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    [Fact]
    public async Task RunSaveAllAndLaunchAsync_SavesDirtyArchivesAndLaunchesStage()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var saved = new List<string>();
        StageLaunchTarget? launched = null;
        var expectedTarget = new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, @"C:\levels\hb01.hip");

        SaveAllAndRunOutcome outcome = await WorkspaceToolWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            lifecycle,
            snapshotArchives: () => new[] { ("clean.hip", false), ("dirty.hip", true) },
            hasUnsavedChanges: a => a.Item2,
            saveArchiveAsync: (a, _) => { saved.Add(a.Item1); return Task.FromResult(true); },
            onArchiveSaveFailed: _ => Assert.Fail("Unexpected save failure"),
            captureLaunchTarget: () => expectedTarget,
            launchGameAsync: target => { launched = target; return Task.CompletedTask; });

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.True(outcome.AllSavesSucceeded);
        Assert.True(outcome.LaunchAttempted);
        Assert.False(outcome.MissingStageTarget);
        Assert.Equal(["dirty.hip"], saved);
        Assert.Equal(expectedTarget, launched);
    }

    [Fact]
    public async Task RunSaveAllAndLaunchAsync_FailedSaveOrMissingStage_DoesNotLaunch()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        string failedArchive = null;
        bool launched = false;

        SaveAllAndRunOutcome failedSaveOutcome = await WorkspaceToolWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            lifecycle,
            snapshotArchives: () => new[] { "dirty.hip" },
            hasUnsavedChanges: _ => true,
            saveArchiveAsync: (_, _) => Task.FromResult(false),
            onArchiveSaveFailed: a => failedArchive = a,
            captureLaunchTarget: () => new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, "hb01.hip"),
            launchGameAsync: _ => { launched = true; return Task.CompletedTask; });

        Assert.False(failedSaveOutcome.AllSavesSucceeded);
        Assert.False(failedSaveOutcome.LaunchAttempted);
        Assert.Equal("dirty.hip", failedArchive);
        Assert.False(launched);

        bool noStageCalled = false;
        SaveAllAndRunOutcome missingStageOutcome = await WorkspaceToolWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            lifecycle,
            snapshotArchives: () => Array.Empty<string>(),
            hasUnsavedChanges: _ => false,
            saveArchiveAsync: (_, _) => Task.FromResult(true),
            onArchiveSaveFailed: _ => { },
            captureLaunchTarget: () => null,
            launchGameAsync: _ => { launched = true; return Task.CompletedTask; },
            onNoStageFound: () => noStageCalled = true);

        Assert.True(missingStageOutcome.AllSavesSucceeded);
        Assert.False(missingStageOutcome.LaunchAttempted);
        Assert.True(missingStageOutcome.MissingStageTarget);
        Assert.True(noStageCalled);
        Assert.False(launched);
    }

    [Fact]
    public async Task RunSceneExportAsync_HandlesIoRunningSelectionCancelAndTextureChoice()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();

        SceneExportWorkflowOutcome ioRunningOutcome = await WorkspaceToolWorkflowCoordinator.RunSceneExportAsync(
            lifecycle,
            isIoCoordinatorRunning: () => true,
            selectFormatAndFolder: () => true,
            exportSceneAsync: _ => Task.FromResult(true),
            confirmExportTextures: () => true,
            exportTexturesAsync: _ => Task.FromResult(true));

        Assert.True(ioRunningOutcome.SkippedBecauseIoRunning);
        Assert.False(ioRunningOutcome.SceneExported);
        Assert.False(ioRunningOutcome.TexturesExported);

        SceneExportWorkflowOutcome canceledSelectOutcome = await WorkspaceToolWorkflowCoordinator.RunSceneExportAsync(
            lifecycle,
            isIoCoordinatorRunning: () => false,
            selectFormatAndFolder: () => false,
            exportSceneAsync: _ => Task.FromResult(true),
            confirmExportTextures: () => true,
            exportTexturesAsync: _ => Task.FromResult(true));

        Assert.False(canceledSelectOutcome.SkippedBecauseIoRunning);
        Assert.False(canceledSelectOutcome.SceneExported);

        SceneExportWorkflowOutcome fullOutcome = await WorkspaceToolWorkflowCoordinator.RunSceneExportAsync(
            lifecycle,
            isIoCoordinatorRunning: () => false,
            selectFormatAndFolder: () => true,
            exportSceneAsync: _ => Task.FromResult(true),
            confirmExportTextures: () => true,
            exportTexturesAsync: _ => Task.FromResult(true));

        Assert.Equal(WorkspaceActionStatus.Completed, fullOutcome.GateStatus);
        Assert.True(fullOutcome.SceneExported);
        Assert.True(fullOutcome.TexturesExported);
    }

    [Fact]
    public async Task RunArchiveSoakAsync_CompletesCancelsAndAlwaysRestoresMenuAndProgressScope()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var menuStates = new List<bool>();
        var progressScope = new DisposableTracker();
        string resultsText = null;

        ArchiveSoakWorkflowOutcome successOutcome = await WorkspaceToolWorkflowCoordinator.RunArchiveSoakAsync(
            lifecycle,
            selectPaths: () => new[] { @"C:\levels" },
            setMenuEnabled: enabled => menuStates.Add(enabled),
            beginProgress: _ => progressScope,
            runSoakAsync: (_, _) => Task.FromResult("ok"),
            onResults: text => resultsText = text);

        Assert.Equal(WorkspaceActionStatus.Completed, successOutcome.GateStatus);
        Assert.True(successOutcome.SoakCompleted);
        Assert.False(successOutcome.WasCanceled);
        Assert.Equal("ok", resultsText);
        Assert.Equal([false, true], menuStates);
        Assert.Equal(1, progressScope.DisposeCount);

        var cancelScope = new DisposableTracker();
        var cancelMenuStates = new List<bool>();
        ArchiveSoakWorkflowOutcome canceledOutcome = await WorkspaceToolWorkflowCoordinator.RunArchiveSoakAsync(
            lifecycle,
            selectPaths: () => new[] { @"C:\levels" },
            setMenuEnabled: enabled => cancelMenuStates.Add(enabled),
            beginProgress: cts =>
            {
                cts.Cancel();
                return cancelScope;
            },
            runSoakAsync: (_, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                return Task.FromResult("unreachable");
            },
            onResults: _ => Assert.Fail("Canceled soak must not show results"));

        Assert.Equal(WorkspaceActionStatus.Canceled, canceledOutcome.GateStatus);
        Assert.False(canceledOutcome.SoakCompleted);
        Assert.True(canceledOutcome.WasCanceled);
        Assert.Equal([false, true], cancelMenuStates);
        Assert.Equal(1, cancelScope.DisposeCount);
    }

    [Fact]
    public async Task RunSaveAllAndLaunchAsync_ActionEnableGating_TogglesAcrossSaveAndLaunchAndSkipsWhenUnavailable()
    {
        // Normal run disables before save, stays disabled through launch, and re-enables afterwards.
        using (var lifecycle = new MainFormAsyncLifecycleCoordinator())
        {
            var buttonStates = new List<bool>();
            bool disabledDuringSave = false;
            bool disabledDuringLaunch = false;

            SaveAllAndRunOutcome outcome = await WorkspaceToolWorkflowCoordinator.RunSaveAllAndLaunchAsync(
                lifecycle,
                snapshotArchives: () => new[] { "dirty.hip" },
                hasUnsavedChanges: _ => true,
                saveArchiveAsync: (_, _) =>
                {
                    disabledDuringSave = buttonStates.Count == 1 && !buttonStates[0];
                    return Task.FromResult(true);
                },
                onArchiveSaveFailed: _ => Assert.Fail("Unexpected save failure"),
                captureLaunchTarget: () => new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, "hb01.hip"),
                launchGameAsync: _ =>
                {
                    disabledDuringLaunch = buttonStates.Count == 1 && !buttonStates[0];
                    return Task.CompletedTask;
                },
                setActionEnabled: enabled => buttonStates.Add(enabled));

            Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
            Assert.True(disabledDuringSave);
            Assert.True(disabledDuringLaunch);
            Assert.Equal([false, true], buttonStates);
        }

        // Disposed or closing UI skips without mutating action enable state.
        using (var lifecycle = new MainFormAsyncLifecycleCoordinator())
        {
            var disposedStates = new List<bool>();
            SaveAllAndRunOutcome disposedOutcome = await WorkspaceToolWorkflowCoordinator.RunSaveAllAndLaunchAsync(
                lifecycle,
                snapshotArchives: () => Array.Empty<string>(),
                hasUnsavedChanges: _ => false,
                saveArchiveAsync: (_, _) => Task.FromResult(true),
                onArchiveSaveFailed: _ => { },
                captureLaunchTarget: () => null,
                launchGameAsync: _ => Task.CompletedTask,
                isUiDisposed: () => true,
                setActionEnabled: enabled => disposedStates.Add(enabled));

            Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, disposedOutcome.GateStatus);
            Assert.Empty(disposedStates);

            lifecycle.CancelShutdown();
            var closingStates = new List<bool>();
            SaveAllAndRunOutcome closingOutcome = await WorkspaceToolWorkflowCoordinator.RunSaveAllAndLaunchAsync(
                lifecycle,
                snapshotArchives: () => Array.Empty<string>(),
                hasUnsavedChanges: _ => false,
                saveArchiveAsync: (_, _) => Task.FromResult(true),
                onArchiveSaveFailed: _ => { },
                captureLaunchTarget: () => null,
                launchGameAsync: _ => Task.CompletedTask,
                setActionEnabled: enabled => closingStates.Add(enabled));

            Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, closingOutcome.GateStatus);
            Assert.Empty(closingStates);
        }

        // Busy gate rejects without toggling action enable state.
        using (var lifecycle = new MainFormAsyncLifecycleCoordinator())
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<WorkspaceActionStatus> active = lifecycle.RunWorkspaceActionAsync(async _ =>
            {
                entered.SetResult();
                await release.Task;
            });

            await entered.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            var busyStates = new List<bool>();
            SaveAllAndRunOutcome busyOutcome = await WorkspaceToolWorkflowCoordinator.RunSaveAllAndLaunchAsync(
                lifecycle,
                snapshotArchives: () => Array.Empty<string>(),
                hasUnsavedChanges: _ => false,
                saveArchiveAsync: (_, _) => Task.FromResult(true),
                onArchiveSaveFailed: _ => { },
                captureLaunchTarget: () => null,
                launchGameAsync: _ => Task.CompletedTask,
                setActionEnabled: enabled => busyStates.Add(enabled));

            Assert.Equal(WorkspaceActionStatus.RejectedBusy, busyOutcome.GateStatus);
            Assert.Empty(busyStates);

            release.SetResult();
            Assert.Equal(WorkspaceActionStatus.Completed, await active);
        }

        // Mid-run disposal suppresses re-enabling in finally; launch exception re-enables when live.
        using (var lifecycle = new MainFormAsyncLifecycleCoordinator())
        {
            bool uiDisposed = false;
            var midDisposeStates = new List<bool>();
            SaveAllAndRunOutcome midDisposeOutcome = await WorkspaceToolWorkflowCoordinator.RunSaveAllAndLaunchAsync(
                lifecycle,
                snapshotArchives: () => new[] { "dirty.hip" },
                hasUnsavedChanges: _ => true,
                saveArchiveAsync: (_, _) =>
                {
                    uiDisposed = true;
                    return Task.FromResult(true);
                },
                onArchiveSaveFailed: _ => { },
                captureLaunchTarget: () => new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, "hb01.hip"),
                launchGameAsync: _ => Task.CompletedTask,
                isUiDisposed: () => uiDisposed,
                setActionEnabled: enabled => midDisposeStates.Add(enabled));

            Assert.Equal(WorkspaceActionStatus.Completed, midDisposeOutcome.GateStatus);
            Assert.False(midDisposeOutcome.LaunchAttempted);
            Assert.Equal([false], midDisposeStates);

            var throwingStates = new List<bool>();
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                WorkspaceToolWorkflowCoordinator.RunSaveAllAndLaunchAsync(
                    lifecycle,
                    snapshotArchives: () => Array.Empty<string>(),
                    hasUnsavedChanges: _ => false,
                    saveArchiveAsync: (_, _) => Task.FromResult(true),
                    onArchiveSaveFailed: _ => { },
                    captureLaunchTarget: () => new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, "hb01.hip"),
                    launchGameAsync: _ => throw new InvalidOperationException("launch boom"),
                    setActionEnabled: enabled => throwingStates.Add(enabled)));

            Assert.Equal([false, true], throwingStates);
        }
    }

    [Fact]
    public void SoakProgressScope_Dispose_IsIdempotentAndHandlesNullCallback()
    {
        int disposeCalls = 0;
        var scope = new MainForm.SoakProgressScope(() => disposeCalls++);

        scope.Dispose();
        scope.Dispose();
        scope.Dispose();

        Assert.Equal(1, disposeCalls);

        var nullScope = new MainForm.SoakProgressScope(null);
        nullScope.Dispose();
        nullScope.Dispose();
    }

    [Fact]
    public void UndoBufferViewGuards_SkipReadingAndWritingWhenOwnerOrWindowNotLiveOrPresentationFails()
    {
        Assert.False(MainForm.CanUpdateUndoBufferView(isOwnerLive: false, isUndoBoxLive: true));
        Assert.False(MainForm.CanUpdateUndoBufferView(isOwnerLive: true, isUndoBoxLive: false));
        Assert.False(MainForm.CanUpdateUndoBufferView(isOwnerLive: false, isUndoBoxLive: false));
        Assert.True(MainForm.CanUpdateUndoBufferView(isOwnerLive: true, isUndoBoxLive: true));

        int readCalls = 0;
        string writtenText = null;

        Assert.False(MainForm.TrySyncUndoBufferText(
            isOwnerLive: false,
            isUndoBoxLive: true,
            presented: true,
            readUndoText: () => { readCalls++; return "undo"; },
            writeUndoText: text => writtenText = text));

        Assert.False(MainForm.TrySyncUndoBufferText(
            isOwnerLive: true,
            isUndoBoxLive: false,
            presented: true,
            readUndoText: () => { readCalls++; return "undo"; },
            writeUndoText: text => writtenText = text));

        Assert.False(MainForm.TrySyncUndoBufferText(
            isOwnerLive: true,
            isUndoBoxLive: true,
            presented: false,
            readUndoText: () => { readCalls++; return "undo"; },
            writeUndoText: text => writtenText = text));

        Assert.Equal(0, readCalls);
        Assert.Null(writtenText);

        Assert.True(MainForm.TrySyncUndoBufferText(
            isOwnerLive: true,
            isUndoBoxLive: true,
            presented: true,
            readUndoText: () => { readCalls++; return "Move Asset\nDelete Asset"; },
            writeUndoText: text => writtenText = text));

        Assert.Equal(1, readCalls);
        Assert.Equal("Move Asset\nDelete Asset", writtenText);
    }
}
