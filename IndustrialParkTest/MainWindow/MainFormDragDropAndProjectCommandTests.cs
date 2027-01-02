using IndustrialPark;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class MainFormDragDropAndProjectCommandTests
{
    private sealed class DisposableTracker : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    [Fact]
    public async Task RunDroppedFilesImportAsync_ImportsFilesInsidePauseScopeAndRecalculatesOnce()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var pause = new DisposableTracker();
        var opened = new List<string>();
        int recalcCount = 0;

        DragDropImportOutcome outcome = await MainFormDragDropCoordinator.RunDroppedFilesImportAsync(
            lifecycle,
            new[] { @"C:\levels\a.hip", @"C:\levels\b.hop" },
            isIoCoordinatorRunning: () => false,
            beginPauseMatrixRecalculation: () => pause,
            openFileAsync: (path, _) => { opened.Add(path); return Task.CompletedTask; },
            recalculateMatricesAfterImport: () => recalcCount++);

        Assert.Equal(WorkspaceActionStatus.Completed, outcome.GateStatus);
        Assert.False(outcome.SkippedBecauseIoRunning);
        Assert.Equal(2, outcome.AttemptedCount);
        Assert.Equal(2, outcome.SucceededCount);
        Assert.Equal(0, outcome.FailedCount);
        Assert.Equal([@"C:\levels\a.hip", @"C:\levels\b.hop"], opened);
        Assert.Equal(1, pause.DisposeCount);
        Assert.Equal(1, recalcCount);
    }

    [Fact]
    public async Task RunDroppedFilesImportAsync_HandlesIoRunningPerFileErrorsAndCancellation()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();

        DragDropImportOutcome skippedOutcome = await MainFormDragDropCoordinator.RunDroppedFilesImportAsync(
            lifecycle,
            new[] { @"C:\levels\a.hip" },
            isIoCoordinatorRunning: () => true,
            beginPauseMatrixRecalculation: () => new DisposableTracker(),
            openFileAsync: (_, _) => Task.CompletedTask,
            recalculateMatricesAfterImport: () => { });
        Assert.True(skippedOutcome.SkippedBecauseIoRunning);
        Assert.Equal(0, skippedOutcome.AttemptedCount);

        var errorPause = new DisposableTracker();
        var errors = new List<string>();
        DragDropImportOutcome partialOutcome = await MainFormDragDropCoordinator.RunDroppedFilesImportAsync(
            lifecycle,
            new[] { "bad.hip", "good.hip" },
            isIoCoordinatorRunning: () => false,
            beginPauseMatrixRecalculation: () => errorPause,
            openFileAsync: (path, _) =>
                path == "bad.hip"
                    ? Task.FromException(new InvalidOperationException("corrupt"))
                    : Task.CompletedTask,
            recalculateMatricesAfterImport: () => { },
            onFileError: (path, ex) => errors.Add($"{path}:{ex.Message}"));

        Assert.Equal(2, partialOutcome.AttemptedCount);
        Assert.Equal(1, partialOutcome.SucceededCount);
        Assert.Equal(1, partialOutcome.FailedCount);
        Assert.Equal(["bad.hip:corrupt"], errors);
        Assert.Equal(1, errorPause.DisposeCount);

        var cancelPause = new DisposableTracker();
        DragDropImportOutcome cancelOutcome = await MainFormDragDropCoordinator.RunDroppedFilesImportAsync(
            lifecycle,
            new[] { "first.hip", "second.hip" },
            isIoCoordinatorRunning: () => false,
            beginPauseMatrixRecalculation: () => cancelPause,
            openFileAsync: (_, _) => Task.FromException(new OperationCanceledException()),
            recalculateMatricesAfterImport: () => { });
        Assert.Equal(1, cancelOutcome.AttemptedCount);
        Assert.Equal(0, cancelOutcome.SucceededCount);
        Assert.Equal(1, cancelPause.DisposeCount);
    }

    [Fact]
    public async Task ProjectCommandController_CloseAllEditors_RespectsPromptBatchingAndDispose()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var batch = new DisposableTracker();
        var closed = new List<string>();
        bool allClosedCalled = false;

        // Canceled prompt aborts without closing editors.
        await ProjectCommandController.RunCloseAllEditorsAsync(
            lifecycle,
            hasUnsavedChanges: () => true,
            promptUnsavedChanges: () => UnsavedChangesPromptChoice.CancelClose,
            saveAllChangesAsync: _ => Task.FromResult(true),
            snapshotEditors: () => new[] { "ed1" },
            beginWorkspaceBatch: () => batch,
            closeEditorAsync: (ed, _) => { closed.Add(ed); return Task.CompletedTask; },
            onAllClosed: () => allClosedCalled = true);
        Assert.Empty(closed);
        Assert.False(allClosedCalled);
        Assert.Equal(0, batch.DisposeCount);

        // Save-and-close succeeds and closes all editors inside batch.
        await ProjectCommandController.RunCloseAllEditorsAsync(
            lifecycle,
            hasUnsavedChanges: () => true,
            promptUnsavedChanges: () => UnsavedChangesPromptChoice.SaveAndClose,
            saveAllChangesAsync: _ => Task.FromResult(true),
            snapshotEditors: () => new[] { "ed1", "ed2" },
            beginWorkspaceBatch: () => batch,
            closeEditorAsync: (ed, _) => { closed.Add(ed); return Task.CompletedTask; },
            onAllClosed: () => allClosedCalled = true);
        Assert.Equal(["ed1", "ed2"], closed);
        Assert.True(allClosedCalled);
        Assert.Equal(1, batch.DisposeCount);
    }

    [Fact]
    public async Task ProjectCommandController_NewOpenAndSaveProject_FollowExpectedPaths()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var steps = new List<string>();

        await ProjectCommandController.RunNewProjectAsync(
            lifecycle,
            hasUnsavedChanges: () => false,
            promptUnsavedChanges: () => UnsavedChangesPromptChoice.CancelClose,
            saveAllChangesAsync: _ => Task.FromResult(true),
            setIdlePresence: () => steps.Add("idle"),
            clearCurrentProjectPath: () => steps.Add("clearPath"),
            applyEmptyProjectAsync: _ => { steps.Add("applyEmpty"); return Task.CompletedTask; },
            onCompleted: () => steps.Add("completed"));
        Assert.Equal(["idle", "clearPath", "applyEmpty", "completed"], steps);

        string openedPath = null;
        await ProjectCommandController.RunOpenProjectAsync(
            lifecycle,
            hasUnsavedChanges: () => false,
            promptUnsavedChanges: () => UnsavedChangesPromptChoice.CancelClose,
            saveAllChangesAsync: _ => Task.FromResult(true),
            setIdlePresence: () => { },
            selectProjectFilePath: () => @"C:\proj\level.json",
            applyProjectFromPathAsync: (path, _) => { openedPath = path; return Task.CompletedTask; });
        Assert.Equal(@"C:\proj\level.json", openedPath);

        string savedPath = null;
        Assert.True(ProjectCommandController.RunSaveProject(
            @"C:\proj\existing.json",
            path => { savedPath = path; return true; },
            () => @"C:\proj\other.json"));
        Assert.Equal(@"C:\proj\existing.json", savedPath);

        savedPath = null;
        Assert.True(ProjectCommandController.RunSaveProject(
            null,
            path => { savedPath = path; return true; },
            () => @"C:\proj\saveas.json"));
        Assert.Equal(@"C:\proj\saveas.json", savedPath);

        Assert.False(ProjectCommandController.RunSaveProjectAs(() => null, _ => true));
    }

    [Fact]
    public async Task ProjectCommandController_ConfirmAndSaveUnsavedChangesAsync_SkipsSaveWhenDisposedOrCanceledDuringPrompt()
    {
        // Case 1: UI becomes disposed while prompt is open.
        bool uiDisposed = false;
        int saveCalls = 0;
        bool disposedResult = await ProjectCommandController.ConfirmAndSaveUnsavedChangesAsync(
            hasUnsavedChanges: () => true,
            promptUnsavedChanges: () =>
            {
                uiDisposed = true;
                return UnsavedChangesPromptChoice.SaveAndClose;
            },
            saveAllChangesAsync: _ =>
            {
                saveCalls++;
                return Task.FromResult(true);
            },
            cancellationToken: CancellationToken.None,
            isUiDisposed: () => uiDisposed);

        Assert.False(disposedResult);
        Assert.Equal(0, saveCalls);

        // Case 2: CancellationToken is canceled while prompt is open.
        using var cts = new CancellationTokenSource();
        bool canceledResult = await ProjectCommandController.ConfirmAndSaveUnsavedChangesAsync(
            hasUnsavedChanges: () => true,
            promptUnsavedChanges: () =>
            {
                cts.Cancel();
                return UnsavedChangesPromptChoice.SaveAndClose;
            },
            saveAllChangesAsync: _ =>
            {
                saveCalls++;
                return Task.FromResult(true);
            },
            cancellationToken: cts.Token,
            isUiDisposed: () => false);

        Assert.False(canceledResult);
        Assert.Equal(0, saveCalls);

        // Case 3: RunCloseAllEditorsAsync, RunNewProjectAsync, and RunOpenProjectAsync forward isUiDisposed.
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        int downstreamCalls = 0;

        bool closeEditorsDisposed = false;
        await ProjectCommandController.RunCloseAllEditorsAsync(
            lifecycle,
            hasUnsavedChanges: () => true,
            promptUnsavedChanges: () =>
            {
                closeEditorsDisposed = true;
                return UnsavedChangesPromptChoice.SaveAndClose;
            },
            saveAllChangesAsync: _ =>
            {
                saveCalls++;
                return Task.FromResult(true);
            },
            snapshotEditors: () => new[] { "ed1" },
            beginWorkspaceBatch: () => new DisposableTracker(),
            closeEditorAsync: (_, _) =>
            {
                downstreamCalls++;
                return Task.CompletedTask;
            },
            onAllClosed: () => downstreamCalls++,
            isUiDisposed: () => closeEditorsDisposed);

        bool newProjectDisposed = false;
        await ProjectCommandController.RunNewProjectAsync(
            lifecycle,
            hasUnsavedChanges: () => true,
            promptUnsavedChanges: () =>
            {
                newProjectDisposed = true;
                return UnsavedChangesPromptChoice.SaveAndClose;
            },
            saveAllChangesAsync: _ =>
            {
                saveCalls++;
                return Task.FromResult(true);
            },
            setIdlePresence: () => downstreamCalls++,
            clearCurrentProjectPath: () => downstreamCalls++,
            applyEmptyProjectAsync: _ =>
            {
                downstreamCalls++;
                return Task.CompletedTask;
            },
            onCompleted: () => downstreamCalls++,
            isUiDisposed: () => newProjectDisposed);

        bool openProjectDisposed = false;
        await ProjectCommandController.RunOpenProjectAsync(
            lifecycle,
            hasUnsavedChanges: () => true,
            promptUnsavedChanges: () =>
            {
                openProjectDisposed = true;
                return UnsavedChangesPromptChoice.SaveAndClose;
            },
            saveAllChangesAsync: _ =>
            {
                saveCalls++;
                return Task.FromResult(true);
            },
            setIdlePresence: () => downstreamCalls++,
            selectProjectFilePath: () =>
            {
                downstreamCalls++;
                return @"C:\proj\level.json";
            },
            applyProjectFromPathAsync: (_, _) =>
            {
                downstreamCalls++;
                return Task.CompletedTask;
            },
            isUiDisposed: () => openProjectDisposed);

        Assert.Equal(0, saveCalls);
        Assert.Equal(0, downstreamCalls);
    }
}
