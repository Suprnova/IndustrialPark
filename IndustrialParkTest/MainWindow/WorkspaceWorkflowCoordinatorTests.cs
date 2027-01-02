using IndustrialPark;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class WorkspaceWorkflowCoordinatorTests
{
    private sealed class DisposableTracker : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    private sealed class FakeArchiveEditor
    {
        public string Name { get; }
        public FakeArchiveEditor(string name) => Name = name;
    }

    #region Add Archive Editor

    [Fact]
    public async Task AddArchiveEditor_OpenReturnsFalse_RollsBackSkipsRefreshAndReturnsNull()
    {
        var events = new List<string>();
        var createdEditor = new FakeArchiveEditor("editor-1");

        FakeArchiveEditor result = await WorkspaceWorkflowCoordinator.RunAddArchiveEditorAsync(
            filePath: "hb01.hip",
            createEditor: () =>
            {
                events.Add("create");
                return createdEditor;
            },
            registerEditor: editor => events.Add($"register:{editor.Name}"),
            openFileAsync: (editor, path, _) =>
            {
                events.Add($"open:{editor.Name}:{path}");
                return Task.FromResult(false);
            },
            rollbackEditorAsync: editor =>
            {
                events.Add($"rollback:{editor.Name}");
                return Task.CompletedTask;
            },
            refreshAfterOpen: () => events.Add("refresh"),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(result);
        Assert.Equal(
            ["create", "register:editor-1", "open:editor-1:hb01.hip", "rollback:editor-1"],
            events);
    }

    [Fact]
    public async Task AddArchiveEditor_OpenThrowsException_RollsBackSkipsRefreshAndRethrows()
    {
        var events = new List<string>();
        var createdEditor = new FakeArchiveEditor("editor-2");

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            WorkspaceWorkflowCoordinator.RunAddArchiveEditorAsync(
                filePath: "corrupt.hip",
                createEditor: () =>
                {
                    events.Add("create");
                    return createdEditor;
                },
                registerEditor: editor => events.Add($"register:{editor.Name}"),
                openFileAsync: (editor, path, _) =>
                {
                    events.Add($"open:{editor.Name}:{path}");
                    return Task.FromException<bool>(new InvalidOperationException("corrupt archive"));
                },
                rollbackEditorAsync: editor =>
                {
                    events.Add($"rollback:{editor.Name}");
                    return Task.CompletedTask;
                },
                refreshAfterOpen: () => events.Add("refresh"),
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("corrupt archive", ex.Message);
        Assert.Equal(
            ["create", "register:editor-2", "open:editor-2:corrupt.hip", "rollback:editor-2"],
            events);
    }

    [Fact]
    public async Task AddArchiveEditor_OpenSucceeds_RefreshesAndReturnsEditorWithoutRollback()
    {
        var events = new List<string>();
        var createdEditor = new FakeArchiveEditor("editor-3");

        FakeArchiveEditor result = await WorkspaceWorkflowCoordinator.RunAddArchiveEditorAsync(
            filePath: "hb01.hip",
            createEditor: () =>
            {
                events.Add("create");
                return createdEditor;
            },
            registerEditor: editor => events.Add($"register:{editor.Name}"),
            openFileAsync: (editor, path, _) =>
            {
                events.Add($"open:{editor.Name}:{path}");
                return Task.FromResult(true);
            },
            rollbackEditorAsync: editor =>
            {
                events.Add($"rollback:{editor.Name}");
                return Task.CompletedTask;
            },
            refreshAfterOpen: () => events.Add("refresh"),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Same(createdEditor, result);
        Assert.Equal(
            ["create", "register:editor-3", "open:editor-3:hb01.hip", "refresh"],
            events);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AddArchiveEditor_BlankOrNullFilePath_SkipsOpenRunsRefreshAndReturnsEditor(string filePath)
    {
        var events = new List<string>();
        var createdEditor = new FakeArchiveEditor("empty-editor");

        FakeArchiveEditor result = await WorkspaceWorkflowCoordinator.RunAddArchiveEditorAsync(
            filePath: filePath,
            createEditor: () =>
            {
                events.Add("create");
                return createdEditor;
            },
            registerEditor: editor => events.Add($"register:{editor.Name}"),
            openFileAsync: (editor, path, _) =>
            {
                events.Add($"open:{editor.Name}:{path}");
                return Task.FromResult(true);
            },
            rollbackEditorAsync: editor =>
            {
                events.Add($"rollback:{editor.Name}");
                return Task.CompletedTask;
            },
            refreshAfterOpen: () => events.Add("refresh"),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Same(createdEditor, result);
        Assert.Equal(
            ["create", "register:empty-editor", "refresh"],
            events);
    }

    [Fact]
    public async Task AddArchiveEditor_DisposedDuringFailedOpen_SkipsRollbackAndRefresh()
    {
        var events = new List<string>();
        var createdEditor = new FakeArchiveEditor("editor-4");
        bool disposed = false;

        FakeArchiveEditor result = await WorkspaceWorkflowCoordinator.RunAddArchiveEditorAsync(
            filePath: "hb01.hip",
            createEditor: () =>
            {
                events.Add("create");
                return createdEditor;
            },
            registerEditor: editor => events.Add($"register:{editor.Name}"),
            openFileAsync: (editor, path, _) =>
            {
                events.Add($"open:{editor.Name}:{path}");
                disposed = true;
                return Task.FromResult(false);
            },
            rollbackEditorAsync: editor =>
            {
                events.Add($"rollback:{editor.Name}");
                return Task.CompletedTask;
            },
            refreshAfterOpen: () => events.Add("refresh"),
            isUiDisposed: () => disposed,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(result);
        Assert.Equal(
            ["create", "register:editor-4", "open:editor-4:hb01.hip"],
            events);
    }

    #endregion

    #region Save & Run

    [Fact]
    public async Task SaveAllAndRun_NormalCompletion_SavesInsideGateAndLaunchesOutsideGate()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var archives = new[]
        {
            (Name: "boot.hip", Unsaved: false),
            (Name: "hb01.hip", Unsaved: true),
            (Name: "hb01.hop", Unsaved: true),
        };

        var savedNames = new List<string>();
        bool gateHeldDuringSave = false;
        bool gateHeldDuringCapture = false;
        bool gateHeldDuringLaunch = true;
        StageLaunchTarget? launchedTarget = null;
        int warnings = 0;

        SaveAllAndRunOutcome outcome = await WorkspaceWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            coordinator,
            snapshotArchives: () => archives,
            hasUnsavedChanges: a => a.Unsaved,
            saveArchiveAsync: (a, _) =>
            {
                gateHeldDuringSave = coordinator.IsWorkspaceActionRunning;
                savedNames.Add(a.Name);
                return Task.FromResult(true);
            },
            onArchiveSaveFailed: _ => warnings++,
            captureLaunchTarget: () =>
            {
                gateHeldDuringCapture = coordinator.IsWorkspaceActionRunning;
                return new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, "hb01.hip");
            },
            launchGameAsync: target =>
            {
                gateHeldDuringLaunch = coordinator.IsWorkspaceActionRunning;
                launchedTarget = target;
                return Task.CompletedTask;
            });

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.True(outcome.AllSavesSucceeded);
        Assert.True(outcome.LaunchAttempted);
        Assert.False(outcome.MissingStageTarget);
        Assert.Equal(["hb01.hip", "hb01.hop"], savedNames);
        Assert.True(gateHeldDuringSave);
        Assert.True(gateHeldDuringCapture);
        Assert.False(gateHeldDuringLaunch);
        Assert.Equal(new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, "hb01.hip"), launchedTarget);
        Assert.Equal(0, warnings);
        Assert.False(coordinator.IsWorkspaceActionRunning);
    }

    [Fact]
    public async Task SaveAllAndRun_SaveReturnsFalseInsideAcceptedRun_ShowsWarningAndSkipsLaunch()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var archives = new[] { "hb01.hip", "hb01.hop" };
        var failedWarnings = new List<string>();
        int launchCalls = 0;

        SaveAllAndRunOutcome outcome = await WorkspaceWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            coordinator,
            snapshotArchives: () => archives,
            hasUnsavedChanges: _ => true,
            saveArchiveAsync: (name, _) => Task.FromResult(name != "hb01.hip"),
            onArchiveSaveFailed: name => failedWarnings.Add(name),
            captureLaunchTarget: () => new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, "hb01.hip"),
            launchGameAsync: _ =>
            {
                launchCalls++;
                return Task.CompletedTask;
            });

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.False(outcome.AllSavesSucceeded);
        Assert.False(outcome.LaunchAttempted);
        Assert.Equal(["hb01.hip"], failedWarnings);
        Assert.Equal(0, launchCalls);
    }

    [Fact]
    public async Task SaveAllAndRun_BusyOverlap_ReturnsRejectedBusyWithoutSavingWarningOrLaunching()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<WorkspaceActionStatus> activeAction = coordinator.RunWorkspaceActionAsync(async _ =>
        {
            entered.SetResult();
            await release.Task;
        });

        await entered.Task;

        int saveCalls = 0;
        int warnings = 0;
        int launchCalls = 0;

        SaveAllAndRunOutcome outcome = await WorkspaceWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            coordinator,
            snapshotArchives: () => new[] { "hb01.hip" },
            hasUnsavedChanges: _ => true,
            saveArchiveAsync: (_, _) =>
            {
                saveCalls++;
                return Task.FromResult(false);
            },
            onArchiveSaveFailed: _ => warnings++,
            captureLaunchTarget: () => new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, "hb01.hip"),
            launchGameAsync: _ =>
            {
                launchCalls++;
                return Task.CompletedTask;
            });

        Assert.Equal(WorkspaceActionStatus.RejectedBusy, outcome.GateStatus);
        Assert.False(outcome.AllSavesSucceeded);
        Assert.False(outcome.LaunchAttempted);
        Assert.Equal(0, saveCalls);
        Assert.Equal(0, warnings);
        Assert.Equal(0, launchCalls);

        release.SetResult();
        Assert.Equal(WorkspaceActionStatus.Completed, await activeAction);
    }

    [Fact]
    public async Task SaveAllAndRun_DuringSavingBeforeClose_ReturnsRejectedShuttingDownWithoutWarningOrLaunch()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        CloseDecision decision = coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () => UnsavedChangesPromptChoice.SaveAndClose);
        Assert.Equal(CloseDecision.CancelAndRunDeferredSave, decision);
        Assert.Equal(ShutdownState.SavingBeforeClose, coordinator.State);

        int saveCalls = 0;
        int warnings = 0;
        int launchCalls = 0;

        SaveAllAndRunOutcome outcome = await WorkspaceWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            coordinator,
            snapshotArchives: () => new[] { "hb01.hip" },
            hasUnsavedChanges: _ => true,
            saveArchiveAsync: (_, _) =>
            {
                saveCalls++;
                return Task.FromResult(false);
            },
            onArchiveSaveFailed: _ => warnings++,
            captureLaunchTarget: () => new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, "hb01.hip"),
            launchGameAsync: _ =>
            {
                launchCalls++;
                return Task.CompletedTask;
            });

        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, outcome.GateStatus);
        Assert.False(outcome.AllSavesSucceeded);
        Assert.False(outcome.LaunchAttempted);
        Assert.Equal(0, saveCalls);
        Assert.Equal(0, warnings);
        Assert.Equal(0, launchCalls);
    }

    [Fact]
    public async Task SaveAllAndRun_CanceledMidSave_SkipsWarningAndLaunch()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        int warnings = 0;
        int launchCalls = 0;
        int errors = 0;

        SaveAllAndRunOutcome outcome = await WorkspaceWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            coordinator,
            snapshotArchives: () => new[] { "hb01.hip" },
            hasUnsavedChanges: _ => true,
            saveArchiveAsync: (_, ct) =>
            {
                coordinator.CancelShutdown();
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(true);
            },
            onArchiveSaveFailed: _ => warnings++,
            captureLaunchTarget: () => new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, "hb01.hip"),
            launchGameAsync: _ =>
            {
                launchCalls++;
                return Task.CompletedTask;
            },
            onSaveError: _ => errors++);

        Assert.Equal(WorkspaceActionStatus.Canceled, outcome.GateStatus);
        Assert.False(outcome.AllSavesSucceeded);
        Assert.False(outcome.LaunchAttempted);
        Assert.Equal(0, warnings);
        Assert.Equal(0, launchCalls);
        Assert.Equal(0, errors);
    }

    [Fact]
    public async Task SaveAllAndRun_MissingStageTarget_InvokesNoStageCallbackWithoutLaunching()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        int noStageCalls = 0;
        int launchCalls = 0;

        SaveAllAndRunOutcome outcome = await WorkspaceWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            coordinator,
            snapshotArchives: () => new[] { "boot.hip" },
            hasUnsavedChanges: _ => true,
            saveArchiveAsync: (_, _) => Task.FromResult(true),
            onArchiveSaveFailed: _ => { },
            captureLaunchTarget: () => null,
            launchGameAsync: _ =>
            {
                launchCalls++;
                return Task.CompletedTask;
            },
            onNoStageFound: () => noStageCalls++);

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.True(outcome.AllSavesSucceeded);
        Assert.False(outcome.LaunchAttempted);
        Assert.True(outcome.MissingStageTarget);
        Assert.Equal(1, noStageCalls);
        Assert.Equal(0, launchCalls);
    }

    [Fact]
    public async Task SaveAllAndRun_ShutdownBeginsBeforeLaunch_SkipsGameLaunch()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        int launchCalls = 0;

        SaveAllAndRunOutcome outcome = await WorkspaceWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            coordinator,
            snapshotArchives: () => new[] { "hb01.hip" },
            hasUnsavedChanges: _ => true,
            saveArchiveAsync: (_, _) => Task.FromResult(true),
            onArchiveSaveFailed: _ => { },
            captureLaunchTarget: () =>
            {
                CloseDecision closeDecision = coordinator.EvaluateFormClosing(
                    isOsShutdown: true,
                    hasUnsavedChanges: false);
                Assert.Equal(CloseDecision.AllowCloseNow, closeDecision);
                return new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, "hb01.hip");
            },
            launchGameAsync: _ =>
            {
                launchCalls++;
                return Task.CompletedTask;
            });

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.True(outcome.AllSavesSucceeded);
        Assert.False(outcome.LaunchAttempted);
        Assert.Equal(0, launchCalls);
    }

    #endregion

    #region OpenLevel Import

    [Fact]
    public async Task OpenLevelImport_NormalCompletion_BlocksOverlappingWorkspaceActionsAndDisposesPauseScope()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entries = new[]
        {
            new OpenLevelImportEntry("hb01.hip", "HIP", UpdateCloseAll: true),
            new OpenLevelImportEntry("hb01.hop", "HOP", UpdateCloseAll: false),
        };

        var pauseScope = new DisposableTracker();
        var enteredFirstImport = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFirstImportFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var openedFiles = new List<string>();
        var enabledStates = new List<bool>();
        int recalcCalls = 0;
        int closeAllUpdates = 0;

        Task<OpenLevelImportOutcome> importTask = WorkspaceWorkflowCoordinator.RunOpenLevelImportAsync(
            coordinator,
            entries: entries,
            beginPauseMatrixRecalculation: () => pauseScope,
            addArchiveEditorAsync: async (path, _) =>
            {
                openedFiles.Add(path);
                if (path == "hb01.hip")
                {
                    enteredFirstImport.SetResult();
                    await allowFirstImportFinish.Task;
                }
                return true;
            },
            updateCloseAllState: _ => closeAllUpdates++,
            recalculateMatricesAfterImport: () => recalcCalls++,
            setDialogEnabled: enabled => enabledStates.Add(enabled));

        await enteredFirstImport.Task;
        Assert.True(coordinator.IsWorkspaceActionRunning);

        // Concurrent CloseAll / ProjectOpen must be rejected while OpenLevel import holds the gate.
        WorkspaceActionStatus concurrentCloseAll = await coordinator.RunWorkspaceActionAsync(_ => Task.CompletedTask);
        Assert.Equal(WorkspaceActionStatus.RejectedBusy, concurrentCloseAll);

        allowFirstImportFinish.SetResult();
        OpenLevelImportOutcome outcome = await importTask;

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.True(outcome.ImportSucceeded);
        Assert.True(outcome.ShouldCloseDialog);
        Assert.Equal(["hb01.hip", "hb01.hop"], openedFiles);
        Assert.Equal(1, pauseScope.DisposeCount);
        Assert.Equal(1, recalcCalls);
        Assert.Equal(1, closeAllUpdates);
        Assert.Equal([false, true], enabledStates);
        Assert.False(coordinator.IsWorkspaceActionRunning);
    }

    [Fact]
    public async Task OpenLevelImport_BusyOverlap_ReenablesDialogAndKeepsItOpen()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<WorkspaceActionStatus> activeAction = coordinator.RunWorkspaceActionAsync(async _ =>
        {
            entered.SetResult();
            await release.Task;
        });

        await entered.Task;

        int pauseStarts = 0;
        int importCalls = 0;
        int recalcCalls = 0;
        var enabledStates = new List<bool>();

        OpenLevelImportOutcome outcome = await WorkspaceWorkflowCoordinator.RunOpenLevelImportAsync(
            coordinator,
            entries: new[] { new OpenLevelImportEntry("hb01.hip", "HIP", UpdateCloseAll: true) },
            beginPauseMatrixRecalculation: () =>
            {
                pauseStarts++;
                return new DisposableTracker();
            },
            addArchiveEditorAsync: (_, _) =>
            {
                importCalls++;
                return Task.FromResult(true);
            },
            updateCloseAllState: _ => { },
            recalculateMatricesAfterImport: () => recalcCalls++,
            setDialogEnabled: enabled => enabledStates.Add(enabled));

        Assert.Equal(WorkspaceActionStatus.RejectedBusy, outcome.GateStatus);
        Assert.False(outcome.ImportSucceeded);
        Assert.False(outcome.ShouldCloseDialog);
        Assert.Equal(0, pauseStarts);
        Assert.Equal(0, importCalls);
        Assert.Equal(0, recalcCalls);
        Assert.Equal([false, true], enabledStates);

        release.SetResult();
        Assert.Equal(WorkspaceActionStatus.Completed, await activeAction);
    }

    [Fact]
    public async Task OpenLevelImport_DuringSavingBeforeClose_ReturnsRejectedShuttingDownWithoutImporting()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () => UnsavedChangesPromptChoice.SaveAndClose);
        Assert.Equal(ShutdownState.SavingBeforeClose, coordinator.State);

        int importCalls = 0;
        var enabledStates = new List<bool>();

        OpenLevelImportOutcome outcome = await WorkspaceWorkflowCoordinator.RunOpenLevelImportAsync(
            coordinator,
            entries: new[] { new OpenLevelImportEntry("hb01.hip", "HIP", UpdateCloseAll: true) },
            beginPauseMatrixRecalculation: () => new DisposableTracker(),
            addArchiveEditorAsync: (_, _) =>
            {
                importCalls++;
                return Task.FromResult(true);
            },
            updateCloseAllState: _ => { },
            recalculateMatricesAfterImport: () => { },
            setDialogEnabled: enabled => enabledStates.Add(enabled));

        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, outcome.GateStatus);
        Assert.False(outcome.ImportSucceeded);
        Assert.False(outcome.ShouldCloseDialog);
        Assert.Equal(0, importCalls);
        Assert.Equal([false, true], enabledStates);
    }

    [Fact]
    public async Task OpenLevelImport_CanceledMidImport_DisposesPauseScopeReenablesAndKeepsDialogOpen()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var pauseScope = new DisposableTracker();
        int recalcCalls = 0;
        int errorCallbacks = 0;
        var enabledStates = new List<bool>();

        OpenLevelImportOutcome outcome = await WorkspaceWorkflowCoordinator.RunOpenLevelImportAsync(
            coordinator,
            entries: new[]
            {
                new OpenLevelImportEntry("hb01.hip", "HIP", UpdateCloseAll: true),
                new OpenLevelImportEntry("hb01.hop", "HOP", UpdateCloseAll: false),
            },
            beginPauseMatrixRecalculation: () => pauseScope,
            addArchiveEditorAsync: (_, ct) =>
            {
                coordinator.CancelShutdown();
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(true);
            },
            updateCloseAllState: _ => { },
            recalculateMatricesAfterImport: () => recalcCalls++,
            onEntryError: (_, _) => errorCallbacks++,
            setDialogEnabled: enabled => enabledStates.Add(enabled));

        Assert.False(outcome.ImportSucceeded);
        Assert.False(outcome.ShouldCloseDialog);
        Assert.Equal(1, pauseScope.DisposeCount);
        Assert.Equal(1, recalcCalls);
        Assert.Equal(0, errorCallbacks);
        Assert.Equal([false, true], enabledStates);
        Assert.False(coordinator.IsWorkspaceActionRunning);
    }

    [Fact]
    public async Task OpenLevelImport_EntryThrowsException_ReportsErrorDisposesPauseScopeAndKeepsDialogOpen()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var pauseScope = new DisposableTracker();
        var openedFiles = new List<string>();
        var errorEntries = new List<string>();
        var enabledStates = new List<bool>();
        int recalcCalls = 0;

        OpenLevelImportOutcome outcome = await WorkspaceWorkflowCoordinator.RunOpenLevelImportAsync(
            coordinator,
            entries: new[]
            {
                new OpenLevelImportEntry("hb01.hip", "HIP", UpdateCloseAll: true),
                new OpenLevelImportEntry("hb01.hop", "HOP", UpdateCloseAll: false),
            },
            beginPauseMatrixRecalculation: () => pauseScope,
            addArchiveEditorAsync: (path, _) =>
            {
                if (path == "hb01.hip")
                    throw new InvalidOperationException("corrupt hip");
                openedFiles.Add(path);
                return Task.FromResult(true);
            },
            updateCloseAllState: _ => { },
            recalculateMatricesAfterImport: () => recalcCalls++,
            onEntryError: (entry, _) => errorEntries.Add(entry.Label),
            setDialogEnabled: enabled => enabledStates.Add(enabled));

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.False(outcome.ImportSucceeded);
        Assert.False(outcome.ShouldCloseDialog);
        Assert.Equal(["HIP"], errorEntries);
        Assert.Equal(["hb01.hop"], openedFiles);
        Assert.Equal(1, pauseScope.DisposeCount);
        Assert.Equal(1, recalcCalls);
        Assert.Equal([false, true], enabledStates);
    }

    [Fact]
    public async Task OpenLevelImport_EntryReturnsFalse_MarksFailureAndKeepsDialogOpenWithoutCallingOnEntryError()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var pauseScope = new DisposableTracker();
        var openedFiles = new List<string>();
        var errorEntries = new List<string>();
        var closeAllStates = new List<bool>();
        var enabledStates = new List<bool>();
        int recalcCalls = 0;

        OpenLevelImportOutcome outcome = await WorkspaceWorkflowCoordinator.RunOpenLevelImportAsync(
            coordinator,
            entries: new[]
            {
                new OpenLevelImportEntry("hb01.hip", "HIP", UpdateCloseAll: true),
                new OpenLevelImportEntry("hb01.hop", "HOP", UpdateCloseAll: false),
            },
            beginPauseMatrixRecalculation: () => pauseScope,
            addArchiveEditorAsync: (path, _) =>
            {
                openedFiles.Add(path);
                return Task.FromResult(path != "hb01.hip");
            },
            updateCloseAllState: succeeded => closeAllStates.Add(succeeded),
            recalculateMatricesAfterImport: () => recalcCalls++,
            onEntryError: (entry, _) => errorEntries.Add(entry.Label),
            setDialogEnabled: enabled => enabledStates.Add(enabled));

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.False(outcome.ImportSucceeded);
        Assert.False(outcome.ShouldCloseDialog);
        Assert.Empty(errorEntries);
        Assert.Equal(["hb01.hip", "hb01.hop"], openedFiles);
        Assert.Equal([false], closeAllStates);
        Assert.Equal(1, pauseScope.DisposeCount);
        Assert.Equal(1, recalcCalls);
        Assert.Equal([false, true], enabledStates);
    }

    #endregion

    #region Scene Export

    [Fact]
    public async Task SceneExport_NormalCompletionWithTextures_HoldsGateAcrossFormatSceneConfirmAndTextures()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var sceneStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowSceneFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var texturesStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowTexturesFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        bool gateHeldDuringFormat = false;
        bool gateHeldDuringConfirm = false;

        Task<SceneExportWorkflowOutcome> exportTask = WorkspaceWorkflowCoordinator.RunSceneExportAsync(
            coordinator,
            isIoCoordinatorRunning: () => false,
            selectFormatAndFolder: () =>
            {
                gateHeldDuringFormat = coordinator.IsWorkspaceActionRunning;
                return true;
            },
            exportSceneAsync: async _ =>
            {
                sceneStarted.SetResult();
                await allowSceneFinish.Task;
                return true;
            },
            confirmExportTextures: () =>
            {
                gateHeldDuringConfirm = coordinator.IsWorkspaceActionRunning;
                return true;
            },
            exportTexturesAsync: async _ =>
            {
                texturesStarted.SetResult();
                await allowTexturesFinish.Task;
                return true;
            });

        await sceneStarted.Task;
        Assert.Equal(
            WorkspaceActionStatus.RejectedBusy,
            await coordinator.RunWorkspaceActionAsync(_ => Task.CompletedTask));

        allowSceneFinish.SetResult();
        await texturesStarted.Task;

        // Gate must still be held during texture snapshot & export so CloseAll cannot dispose archives.
        Assert.Equal(
            WorkspaceActionStatus.RejectedBusy,
            await coordinator.RunWorkspaceActionAsync(_ => Task.CompletedTask));

        allowTexturesFinish.SetResult();
        SceneExportWorkflowOutcome outcome = await exportTask;

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.False(outcome.SkippedBecauseIoRunning);
        Assert.True(outcome.SceneExported);
        Assert.True(outcome.TexturesExported);
        Assert.True(gateHeldDuringFormat);
        Assert.True(gateHeldDuringConfirm);
        Assert.False(coordinator.IsWorkspaceActionRunning);
    }

    [Fact]
    public async Task SceneExport_IoCoordinatorRunningInsideGate_SkipsWithoutPrompting()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        bool gateHeldDuringIoCheck = false;
        int formatPrompts = 0;

        SceneExportWorkflowOutcome outcome = await WorkspaceWorkflowCoordinator.RunSceneExportAsync(
            coordinator,
            isIoCoordinatorRunning: () =>
            {
                gateHeldDuringIoCheck = coordinator.IsWorkspaceActionRunning;
                return true;
            },
            selectFormatAndFolder: () =>
            {
                formatPrompts++;
                return true;
            },
            exportSceneAsync: _ => Task.FromResult(true),
            confirmExportTextures: () => true,
            exportTexturesAsync: _ => Task.FromResult(true));

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.True(outcome.SkippedBecauseIoRunning);
        Assert.False(outcome.SceneExported);
        Assert.False(outcome.TexturesExported);
        Assert.True(gateHeldDuringIoCheck);
        Assert.Equal(0, formatPrompts);
    }

    [Fact]
    public async Task SceneExport_BusyOverlap_ReturnsRejectedBusyBeforePrompting()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<WorkspaceActionStatus> activeAction = coordinator.RunWorkspaceActionAsync(async _ =>
        {
            entered.SetResult();
            await release.Task;
        });

        await entered.Task;

        int ioChecks = 0;
        int formatPrompts = 0;

        SceneExportWorkflowOutcome outcome = await WorkspaceWorkflowCoordinator.RunSceneExportAsync(
            coordinator,
            isIoCoordinatorRunning: () =>
            {
                ioChecks++;
                return false;
            },
            selectFormatAndFolder: () =>
            {
                formatPrompts++;
                return true;
            },
            exportSceneAsync: _ => Task.FromResult(true),
            confirmExportTextures: () => true,
            exportTexturesAsync: _ => Task.FromResult(true));

        Assert.Equal(WorkspaceActionStatus.RejectedBusy, outcome.GateStatus);
        Assert.Equal(0, ioChecks);
        Assert.Equal(0, formatPrompts);

        release.SetResult();
        Assert.Equal(WorkspaceActionStatus.Completed, await activeAction);
    }

    [Fact]
    public async Task SceneExport_DuringSavingBeforeClose_ReturnsRejectedShuttingDown()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        coordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () => UnsavedChangesPromptChoice.SaveAndClose);
        Assert.Equal(ShutdownState.SavingBeforeClose, coordinator.State);

        int formatPrompts = 0;

        SceneExportWorkflowOutcome outcome = await WorkspaceWorkflowCoordinator.RunSceneExportAsync(
            coordinator,
            isIoCoordinatorRunning: () => false,
            selectFormatAndFolder: () =>
            {
                formatPrompts++;
                return true;
            },
            exportSceneAsync: _ => Task.FromResult(true),
            confirmExportTextures: () => true,
            exportTexturesAsync: _ => Task.FromResult(true));

        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, outcome.GateStatus);
        Assert.False(outcome.SceneExported);
        Assert.False(outcome.TexturesExported);
        Assert.Equal(0, formatPrompts);
    }

    [Fact]
    public async Task SceneExport_CanceledDuringSceneExport_SkipsTexturePromptAndReleasesGate()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        int texturePrompts = 0;
        int textureExports = 0;

        SceneExportWorkflowOutcome outcome = await WorkspaceWorkflowCoordinator.RunSceneExportAsync(
            coordinator,
            isIoCoordinatorRunning: () => false,
            selectFormatAndFolder: () => true,
            exportSceneAsync: ct =>
            {
                coordinator.CancelShutdown();
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(true);
            },
            confirmExportTextures: () =>
            {
                texturePrompts++;
                return true;
            },
            exportTexturesAsync: _ =>
            {
                textureExports++;
                return Task.FromResult(true);
            });

        Assert.Equal(WorkspaceActionStatus.Canceled, outcome.GateStatus);
        Assert.False(outcome.SceneExported);
        Assert.False(outcome.TexturesExported);
        Assert.Equal(0, texturePrompts);
        Assert.Equal(0, textureExports);
        Assert.False(coordinator.IsWorkspaceActionRunning);
    }

    [Fact]
    public async Task SceneExport_UserDeclinesTextures_ExportsSceneOnlyAndReleasesGate()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        int textureExports = 0;

        SceneExportWorkflowOutcome outcome = await WorkspaceWorkflowCoordinator.RunSceneExportAsync(
            coordinator,
            isIoCoordinatorRunning: () => false,
            selectFormatAndFolder: () => true,
            exportSceneAsync: _ => Task.FromResult(true),
            confirmExportTextures: () => false,
            exportTexturesAsync: _ =>
            {
                textureExports++;
                return Task.FromResult(true);
            });

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.False(outcome.SkippedBecauseIoRunning);
        Assert.True(outcome.SceneExported);
        Assert.False(outcome.TexturesExported);
        Assert.Equal(0, textureExports);
        Assert.False(coordinator.IsWorkspaceActionRunning);
    }

    #endregion

    #region Startup Project & Archive Loads

    [Fact]
    public async Task StartupProjectLoad_HoldsWorkspaceGate_RejectsOverlappingActionsAndPropagatesShutdownToken()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        string observedPath = null;
        bool observedShowEditors = false;
        CancellationToken observedToken = default;

        Task<WorkspaceActionStatus> loadTask = WorkspaceWorkflowCoordinator.RunStartupProjectLoadAsync(
            coordinator,
            projectPath: "/projects/startup.json",
            showEditors: false,
            applyProjectAsync: async (path, showEditors, ct) =>
            {
                observedPath = path;
                observedShowEditors = showEditors;
                observedToken = ct;
                entered.SetResult();
                await release.Task;
            });

        await entered.Task;
        Assert.True(coordinator.IsWorkspaceActionRunning);
        Assert.Equal(
            WorkspaceActionStatus.RejectedBusy,
            await coordinator.RunWorkspaceActionAsync(_ => Task.CompletedTask));

        release.SetResult();
        WorkspaceActionStatus status = await loadTask;

        Assert.Equal(WorkspaceActionStatus.Completed, status);
        Assert.Equal("/projects/startup.json", observedPath);
        Assert.False(observedShowEditors);
        Assert.Equal(coordinator.GetShutdownToken(), observedToken);
        Assert.False(coordinator.IsWorkspaceActionRunning);
    }

    [Fact]
    public async Task StartupProjectLoad_BusyOrShuttingDown_ReturnsRejectedStatusWithoutInvokingApply()
    {
        using var busyCoordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<WorkspaceActionStatus> activeAction = busyCoordinator.RunWorkspaceActionAsync(async _ =>
        {
            entered.SetResult();
            await release.Task;
        });

        await entered.Task;

        int applyCalls = 0;
        WorkspaceActionStatus busyStatus = await WorkspaceWorkflowCoordinator.RunStartupProjectLoadAsync(
            busyCoordinator,
            projectPath: "/projects/startup.json",
            showEditors: true,
            applyProjectAsync: (_, _, _) =>
            {
                applyCalls++;
                return Task.CompletedTask;
            });

        Assert.Equal(WorkspaceActionStatus.RejectedBusy, busyStatus);
        Assert.Equal(0, applyCalls);

        release.SetResult();
        Assert.Equal(WorkspaceActionStatus.Completed, await activeAction);

        using var closingCoordinator = new MainFormAsyncLifecycleCoordinator();
        closingCoordinator.EvaluateFormClosing(
            isOsShutdown: false,
            hasUnsavedChanges: true,
            promptUser: () => UnsavedChangesPromptChoice.SaveAndClose);

        WorkspaceActionStatus closingStatus = await WorkspaceWorkflowCoordinator.RunStartupProjectLoadAsync(
            closingCoordinator,
            projectPath: "/projects/startup.json",
            showEditors: true,
            applyProjectAsync: (_, _, _) =>
            {
                applyCalls++;
                return Task.CompletedTask;
            });

        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, closingStatus);
        Assert.Equal(0, applyCalls);
    }

    [Fact]
    public async Task StartupArchiveLoad_HoldsWorkspaceGate_RejectsOverlappingActionsAndPropagatesShutdownToken()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        string observedPath = null;
        CancellationToken observedToken = default;

        Task<WorkspaceActionStatus> loadTask = WorkspaceWorkflowCoordinator.RunStartupArchiveLoadAsync(
            coordinator,
            archivePath: "/levels/hb01.hip",
            openStartupArchiveAsync: async (path, ct) =>
            {
                observedPath = path;
                observedToken = ct;
                entered.SetResult();
                await release.Task;
            });

        await entered.Task;
        Assert.True(coordinator.IsWorkspaceActionRunning);
        Assert.Equal(
            WorkspaceActionStatus.RejectedBusy,
            await coordinator.RunWorkspaceActionAsync(_ => Task.CompletedTask));

        release.SetResult();
        WorkspaceActionStatus status = await loadTask;

        Assert.Equal(WorkspaceActionStatus.Completed, status);
        Assert.Equal("/levels/hb01.hip", observedPath);
        Assert.Equal(coordinator.GetShutdownToken(), observedToken);
        Assert.False(coordinator.IsWorkspaceActionRunning);
    }

    [Fact]
    public async Task StartupArchiveLoad_BusyOrShuttingDown_ReturnsRejectedStatusWithoutInvokingOpen()
    {
        using var busyCoordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<WorkspaceActionStatus> activeAction = busyCoordinator.RunWorkspaceActionAsync(async _ =>
        {
            entered.SetResult();
            await release.Task;
        });

        await entered.Task;

        int openCalls = 0;
        WorkspaceActionStatus busyStatus = await WorkspaceWorkflowCoordinator.RunStartupArchiveLoadAsync(
            busyCoordinator,
            archivePath: "/levels/hb01.hop",
            openStartupArchiveAsync: (_, _) =>
            {
                openCalls++;
                return Task.CompletedTask;
            });

        Assert.Equal(WorkspaceActionStatus.RejectedBusy, busyStatus);
        Assert.Equal(0, openCalls);

        release.SetResult();
        Assert.Equal(WorkspaceActionStatus.Completed, await activeAction);

        using var closingCoordinator = new MainFormAsyncLifecycleCoordinator();
        closingCoordinator.CancelShutdown();

        WorkspaceActionStatus closingStatus = await WorkspaceWorkflowCoordinator.RunStartupArchiveLoadAsync(
            closingCoordinator,
            archivePath: "/levels/hb01.hop",
            openStartupArchiveAsync: (_, _) =>
            {
                openCalls++;
                return Task.CompletedTask;
            });

        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, closingStatus);
        Assert.Equal(0, openCalls);
    }

    #endregion

    #region Archive Soak

    [Fact]
    public async Task ArchiveSoak_NormalCompletion_HoldsGateDisposesProgressReenablesMenuAndShowsResults()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var soakStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowSoakFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var progressScope = new DisposableTracker();
        var enabledStates = new List<bool>();
        string shownResults = null;
        int progressDisposedAtResults = -1;

        Task<ArchiveSoakWorkflowOutcome> soakTask = WorkspaceWorkflowCoordinator.RunArchiveSoakAsync(
            coordinator,
            selectPaths: () => ["/levels/dirA"],
            setMenuEnabled: enabled => enabledStates.Add(enabled),
            beginProgress: _ => progressScope,
            runSoakAsync: async (paths, _) =>
            {
                soakStarted.SetResult();
                await allowSoakFinish.Task;
                return $"Soaked {paths.Length} path";
            },
            onResults: results =>
            {
                progressDisposedAtResults = progressScope.DisposeCount;
                shownResults = results;
            });

        await soakStarted.Task;
        Assert.True(coordinator.IsWorkspaceActionRunning);
        Assert.Equal(
            WorkspaceActionStatus.RejectedBusy,
            await coordinator.RunWorkspaceActionAsync(_ => Task.CompletedTask));

        allowSoakFinish.SetResult();
        ArchiveSoakWorkflowOutcome outcome = await soakTask;

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.True(outcome.SoakCompleted);
        Assert.False(outcome.WasCanceled);
        Assert.Equal("Soaked 1 path", shownResults);
        Assert.Equal(1, progressDisposedAtResults);
        Assert.Equal(1, progressScope.DisposeCount);
        Assert.Equal([false, true], enabledStates);
        Assert.False(coordinator.IsWorkspaceActionRunning);
    }

    [Fact]
    public async Task ArchiveSoak_BusyOverlap_ReturnsRejectedBusyBeforePromptingOrDisablingMenu()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<WorkspaceActionStatus> activeAction = coordinator.RunWorkspaceActionAsync(async _ =>
        {
            entered.SetResult();
            await release.Task;
        });

        await entered.Task;

        int promptCalls = 0;
        int menuCalls = 0;
        int soakCalls = 0;

        ArchiveSoakWorkflowOutcome outcome = await WorkspaceWorkflowCoordinator.RunArchiveSoakAsync(
            coordinator,
            selectPaths: () =>
            {
                promptCalls++;
                return ["/levels/dirA"];
            },
            setMenuEnabled: _ => menuCalls++,
            beginProgress: _ => new DisposableTracker(),
            runSoakAsync: (_, _) =>
            {
                soakCalls++;
                return Task.FromResult("ok");
            },
            onResults: _ => { });

        Assert.Equal(WorkspaceActionStatus.RejectedBusy, outcome.GateStatus);
        Assert.False(outcome.SoakCompleted);
        Assert.False(outcome.WasCanceled);
        Assert.Equal(0, promptCalls);
        Assert.Equal(0, menuCalls);
        Assert.Equal(0, soakCalls);

        release.SetResult();
        Assert.Equal(WorkspaceActionStatus.Completed, await activeAction);
    }

    [Fact]
    public async Task ArchiveSoak_UserCancelsLinkedToken_ExitsCleanlyWithoutResultsOrErrorAndDisposesProgress()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var progressScope = new DisposableTracker();
        var enabledStates = new List<bool>();
        CancellationTokenSource progressCts = null;
        int resultCalls = 0;
        int errorCalls = 0;

        ArchiveSoakWorkflowOutcome outcome = await WorkspaceWorkflowCoordinator.RunArchiveSoakAsync(
            coordinator,
            selectPaths: () => ["/levels/dirA"],
            setMenuEnabled: enabled => enabledStates.Add(enabled),
            beginProgress: linkedCts =>
            {
                progressCts = linkedCts;
                return progressScope;
            },
            runSoakAsync: (_, ct) =>
            {
                Assert.NotNull(progressCts);
                progressCts.Cancel();
                Assert.True(ct.IsCancellationRequested);
                // Simulate ArchiveSoak.Run breaking out of its loop and returning a partial report.
                return Task.FromResult("partial soak output");
            },
            onResults: _ => resultCalls++,
            onError: _ => errorCalls++);

        Assert.Equal(WorkspaceActionStatus.Canceled, outcome.GateStatus);
        Assert.False(outcome.SoakCompleted);
        Assert.True(outcome.WasCanceled);
        Assert.Equal(0, resultCalls);
        Assert.Equal(0, errorCalls);
        Assert.Equal(1, progressScope.DisposeCount);
        Assert.Equal([false, true], enabledStates);
        Assert.False(coordinator.IsWorkspaceActionRunning);
    }

    [Fact]
    public async Task ArchiveSoak_ShutdownCancelsLinkedToken_ExitsCleanlyWithoutResultsOrError()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var progressScope = new DisposableTracker();
        var enabledStates = new List<bool>();
        int resultCalls = 0;
        int errorCalls = 0;

        ArchiveSoakWorkflowOutcome outcome = await WorkspaceWorkflowCoordinator.RunArchiveSoakAsync(
            coordinator,
            selectPaths: () => ["/levels/dirA"],
            setMenuEnabled: enabled => enabledStates.Add(enabled),
            beginProgress: _ => progressScope,
            runSoakAsync: (_, ct) =>
            {
                coordinator.CancelShutdown();
                ct.ThrowIfCancellationRequested();
                return Task.FromResult("unexpected");
            },
            onResults: _ => resultCalls++,
            onError: _ => errorCalls++);

        Assert.Equal(WorkspaceActionStatus.Canceled, outcome.GateStatus);
        Assert.False(outcome.SoakCompleted);
        Assert.True(outcome.WasCanceled);
        Assert.Equal(0, resultCalls);
        Assert.Equal(0, errorCalls);
        Assert.Equal(1, progressScope.DisposeCount);
        Assert.Equal([false, true], enabledStates);
        Assert.False(coordinator.IsWorkspaceActionRunning);
    }

    [Fact]
    public async Task ArchiveSoak_RunThrowsException_DisposesProgressReenablesMenuAndReportsError()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var progressScope = new DisposableTracker();
        var enabledStates = new List<bool>();
        int resultCalls = 0;
        Exception reportedError = null;

        ArchiveSoakWorkflowOutcome outcome = await WorkspaceWorkflowCoordinator.RunArchiveSoakAsync(
            coordinator,
            selectPaths: () => ["/levels/dirA"],
            setMenuEnabled: enabled => enabledStates.Add(enabled),
            beginProgress: _ => progressScope,
            runSoakAsync: (_, _) => Task.FromException<string>(new InvalidOperationException("soak failure")),
            onResults: _ => resultCalls++,
            onError: ex => reportedError = ex);

        Assert.Equal(WorkspaceActionStatus.Failed, outcome.GateStatus);
        Assert.False(outcome.SoakCompleted);
        Assert.False(outcome.WasCanceled);
        Assert.Equal(0, resultCalls);
        Assert.IsType<InvalidOperationException>(reportedError);
        Assert.Equal(1, progressScope.DisposeCount);
        Assert.Equal([false, true], enabledStates);
        Assert.False(coordinator.IsWorkspaceActionRunning);
    }

    #endregion
}
