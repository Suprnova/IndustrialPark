using IndustrialPark;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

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
                coordinator.EvaluateFormClosing(
                    isOsShutdown: false,
                    hasUnsavedChanges: false);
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
}
