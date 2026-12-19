using IndustrialPark;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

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
}
