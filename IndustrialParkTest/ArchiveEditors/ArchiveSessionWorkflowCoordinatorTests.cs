using IndustrialPark;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class ArchiveSessionWorkflowCoordinatorTests
{
    private sealed class DisposableTracker : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    [Fact]
    public async Task RunAddArchiveEditorAsync_OpenSucceeds_RefreshesAndReturnsEditor()
    {
        var steps = new List<string>();
        var editor = new object();

        object result = await ArchiveSessionWorkflowCoordinator.RunAddArchiveEditorAsync(
            filePath: @"C:\levels\hb01.hip",
            createEditor: () => { steps.Add("create"); return editor; },
            registerEditor: _ => steps.Add("register"),
            openFileAsync: (_, path, _) => { steps.Add($"open:{path}"); return Task.FromResult(true); },
            rollbackEditorAsync: _ => { steps.Add("rollback"); return Task.CompletedTask; },
            refreshAfterOpen: () => steps.Add("refresh"),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Same(editor, result);
        Assert.Equal(["create", "register", @"open:C:\levels\hb01.hip", "refresh"], steps);
    }

    [Fact]
    public async Task RunAddArchiveEditorAsync_EmptyPath_SkipsOpenAndRefreshes()
    {
        bool openCalled = false;
        bool refreshed = false;
        var editor = new object();

        object result = await ArchiveSessionWorkflowCoordinator.RunAddArchiveEditorAsync(
            filePath: "   ",
            createEditor: () => editor,
            registerEditor: _ => { },
            openFileAsync: (_, _, _) => { openCalled = true; return Task.FromResult(true); },
            rollbackEditorAsync: _ => Task.CompletedTask,
            refreshAfterOpen: () => refreshed = true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Same(editor, result);
        Assert.False(openCalled);
        Assert.True(refreshed);
    }

    [Fact]
    public async Task RunAddArchiveEditorAsync_OpenReturnsFalse_RollsBackAndReturnsDefault()
    {
        bool rolledBack = false;
        bool refreshed = false;

        object result = await ArchiveSessionWorkflowCoordinator.RunAddArchiveEditorAsync(
            filePath: @"C:\levels\bad.hip",
            createEditor: () => new object(),
            registerEditor: _ => { },
            openFileAsync: (_, _, _) => Task.FromResult(false),
            rollbackEditorAsync: _ => { rolledBack = true; return Task.CompletedTask; },
            refreshAfterOpen: () => refreshed = true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(result);
        Assert.True(rolledBack);
        Assert.False(refreshed);
    }

    [Fact]
    public async Task RunAddArchiveEditorAsync_OpenThrows_RollsBackAndRethrowsUnlessDisposed()
    {
        bool rolledBack = false;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ArchiveSessionWorkflowCoordinator.RunAddArchiveEditorAsync(
                filePath: @"C:\levels\boom.hip",
                createEditor: () => new object(),
                registerEditor: _ => { },
                openFileAsync: (_, _, _) => Task.FromException<bool>(new InvalidOperationException("corrupt")),
                rollbackEditorAsync: _ => { rolledBack = true; return Task.CompletedTask; },
                isUiDisposed: () => false,
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(rolledBack);

        bool disposedRollback = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ArchiveSessionWorkflowCoordinator.RunAddArchiveEditorAsync(
                filePath: @"C:\levels\boom.hip",
                createEditor: () => new object(),
                registerEditor: _ => { },
                openFileAsync: (_, _, _) => Task.FromException<bool>(new InvalidOperationException("corrupt")),
                rollbackEditorAsync: _ => { disposedRollback = true; return Task.CompletedTask; },
                isUiDisposed: () => true,
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.False(disposedRollback);
    }

    [Fact]
    public async Task RunOpenLevelImportAsync_AllEntriesSucceed_DisposesPauseScopeAndClosesDialog()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var pause = new DisposableTracker();
        var enabledStates = new List<bool>();
        var closeAllUpdates = new List<bool>();
        int recalcCount = 0;

        var entries = new[]
        {
            new OpenLevelImportEntry(@"C:\levels\hb01.hip", "HIP", UpdateCloseAll: true),
            new OpenLevelImportEntry(@"C:\levels\hb01.hop", "HOP", UpdateCloseAll: false),
        };

        OpenLevelImportOutcome outcome = await ArchiveSessionWorkflowCoordinator.RunOpenLevelImportAsync(
            lifecycle,
            entries,
            beginPauseMatrixRecalculation: () => pause,
            addArchiveEditorAsync: (_, _) => Task.FromResult(true),
            updateCloseAllState: state => closeAllUpdates.Add(state),
            recalculateMatricesAfterImport: () => recalcCount++,
            setDialogEnabled: enabled => enabledStates.Add(enabled));

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.True(outcome.ImportSucceeded);
        Assert.True(outcome.ShouldCloseDialog);
        Assert.Equal(1, pause.DisposeCount);
        Assert.Equal(1, recalcCount);
        Assert.Equal([false, true], enabledStates);
        Assert.Equal([true], closeAllUpdates);
    }

    [Fact]
    public async Task RunOpenLevelImportAsync_EntryErrorAndCancellation_DisposesPauseScopeAndKeepsDialogOpen()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var pause = new DisposableTracker();
        var errors = new List<string>();
        int recalcCount = 0;

        var entries = new[]
        {
            new OpenLevelImportEntry(@"C:\levels\a.hip", "HIP", UpdateCloseAll: false),
            new OpenLevelImportEntry(@"C:\levels\b.hop", "HOP", UpdateCloseAll: false),
        };

        OpenLevelImportOutcome errorOutcome = await ArchiveSessionWorkflowCoordinator.RunOpenLevelImportAsync(
            lifecycle,
            entries,
            beginPauseMatrixRecalculation: () => pause,
            addArchiveEditorAsync: (path, _) =>
                path.EndsWith("a.hip")
                    ? Task.FromException<bool>(new InvalidOperationException("bad file"))
                    : Task.FromResult(true),
            updateCloseAllState: _ => { },
            recalculateMatricesAfterImport: () => recalcCount++,
            onEntryError: (entry, ex) => errors.Add($"{entry.Label}:{ex.Message}"));

        Assert.Equal(WorkspaceActionStatus.Completed, errorOutcome.GateStatus);
        Assert.False(errorOutcome.ImportSucceeded);
        Assert.False(errorOutcome.ShouldCloseDialog);
        Assert.Equal(["HIP:bad file"], errors);
        Assert.Equal(1, pause.DisposeCount);
        Assert.Equal(1, recalcCount);

        var cancelPause = new DisposableTracker();
        OpenLevelImportOutcome canceledOutcome = await ArchiveSessionWorkflowCoordinator.RunOpenLevelImportAsync(
            lifecycle,
            entries,
            beginPauseMatrixRecalculation: () => cancelPause,
            addArchiveEditorAsync: (_, _) => Task.FromException<bool>(new OperationCanceledException()),
            updateCloseAllState: _ => { },
            recalculateMatricesAfterImport: () => { });

        Assert.False(canceledOutcome.ImportSucceeded);
        Assert.False(canceledOutcome.ShouldCloseDialog);
        Assert.Equal(1, cancelPause.DisposeCount);
    }

    [Fact]
    public async Task RunStartupLoads_ForwardThroughLifecycleCoordinatorAndRejectWhenShuttingDown()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        string loadedProject = null;
        bool loadedShowEditors = false;
        string loadedArchive = null;

        WorkspaceActionStatus projectStatus = await ArchiveSessionWorkflowCoordinator.RunStartupProjectLoadAsync(
            lifecycle,
            @"C:\proj\default.json",
            showEditors: true,
            applyProjectAsync: (path, show, _) =>
            {
                loadedProject = path;
                loadedShowEditors = show;
                return Task.CompletedTask;
            });

        WorkspaceActionStatus archiveStatus = await ArchiveSessionWorkflowCoordinator.RunStartupArchiveLoadAsync(
            lifecycle,
            @"C:\levels\hb01.hip",
            openStartupArchiveAsync: (path, _) =>
            {
                loadedArchive = path;
                return Task.CompletedTask;
            });

        Assert.Equal(WorkspaceActionStatus.Completed, projectStatus);
        Assert.Equal(@"C:\proj\default.json", loadedProject);
        Assert.True(loadedShowEditors);
        Assert.Equal(WorkspaceActionStatus.Completed, archiveStatus);
        Assert.Equal(@"C:\levels\hb01.hip", loadedArchive);

        lifecycle.CancelShutdown();
        Assert.Equal(
            WorkspaceActionStatus.RejectedShuttingDown,
            await ArchiveSessionWorkflowCoordinator.RunStartupArchiveLoadAsync(
                lifecycle,
                @"C:\levels\hb02.hip",
                (_, _) => Task.CompletedTask));
    }
}
