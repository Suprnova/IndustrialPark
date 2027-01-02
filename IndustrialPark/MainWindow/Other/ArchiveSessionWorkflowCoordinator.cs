using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.MainWindow.Other;

internal readonly record struct OpenLevelImportEntry(
    string FilePath,
    string Label,
    bool UpdateCloseAll);

internal readonly record struct OpenLevelImportOutcome(
    WorkspaceActionStatus GateStatus,
    bool ImportSucceeded,
    bool ShouldCloseDialog);

/// <summary>
/// Coordinates archive-editor open rollback, Open Level batch imports, and startup autoloads.
/// </summary>
internal static class ArchiveSessionWorkflowCoordinator
{
    internal static async Task<TEditor> RunAddArchiveEditorAsync<TEditor>(
        string filePath,
        Func<TEditor> createEditor,
        Action<TEditor> registerEditor,
        Func<TEditor, string, CancellationToken, Task<bool>> openFileAsync,
        Func<TEditor, Task> rollbackEditorAsync,
        Action refreshAfterOpen = null,
        Func<bool> isUiDisposed = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(createEditor);
        ArgumentNullException.ThrowIfNull(registerEditor);
        ArgumentNullException.ThrowIfNull(openFileAsync);
        ArgumentNullException.ThrowIfNull(rollbackEditorAsync);

        TEditor editor = createEditor();
        registerEditor(editor);

        if (!string.IsNullOrWhiteSpace(filePath))
        {
            bool opened;
            try
            {
                opened = await openFileAsync(editor, filePath, cancellationToken);
            }
            catch
            {
                if (isUiDisposed?.Invoke() != true)
                    await rollbackEditorAsync(editor);
                throw;
            }

            if (!opened)
            {
                if (isUiDisposed?.Invoke() != true)
                    await rollbackEditorAsync(editor);
                return default;
            }
        }

        if (isUiDisposed?.Invoke() != true)
            refreshAfterOpen?.Invoke();

        return editor;
    }

    internal static Task<OpenLevelImportOutcome> RunOpenLevelImportAsync(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        IReadOnlyList<OpenLevelImportEntry> entries,
        Func<IDisposable> beginPauseMatrixRecalculation,
        Func<string, CancellationToken, Task<bool>> addArchiveEditorAsync,
        Action<bool> updateCloseAllState,
        Action recalculateMatricesAfterImport,
        Action<OpenLevelImportEntry, Exception> onEntryError = null,
        Action<bool> setDialogEnabled = null,
        Func<bool> isDialogOrMainFormDisposed = null,
        Func<bool> isMainFormDisposed = null)
    {
        ArgumentNullException.ThrowIfNull(lifecycleCoordinator);

        return RunOpenLevelImportAsync(
            runWorkspaceActionAsync: (action, onError) => lifecycleCoordinator.RunWorkspaceActionAsync(
                action,
                isUiDisposed: isMainFormDisposed ?? isDialogOrMainFormDisposed,
                onError: onError),
            entries: entries,
            beginPauseMatrixRecalculation: beginPauseMatrixRecalculation,
            addArchiveEditorAsync: addArchiveEditorAsync,
            updateCloseAllState: updateCloseAllState,
            recalculateMatricesAfterImport: recalculateMatricesAfterImport,
            onEntryError: onEntryError,
            setDialogEnabled: setDialogEnabled,
            isDialogOrMainFormDisposed: isDialogOrMainFormDisposed);
    }

    internal static async Task<OpenLevelImportOutcome> RunOpenLevelImportAsync(
        Func<Func<CancellationToken, Task>, Action<Exception>, Task<WorkspaceActionStatus>> runWorkspaceActionAsync,
        IReadOnlyList<OpenLevelImportEntry> entries,
        Func<IDisposable> beginPauseMatrixRecalculation,
        Func<string, CancellationToken, Task<bool>> addArchiveEditorAsync,
        Action<bool> updateCloseAllState,
        Action recalculateMatricesAfterImport,
        Action<OpenLevelImportEntry, Exception> onEntryError = null,
        Action<bool> setDialogEnabled = null,
        Func<bool> isDialogOrMainFormDisposed = null)
    {
        ArgumentNullException.ThrowIfNull(runWorkspaceActionAsync);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(addArchiveEditorAsync);

        bool importSuccessful = true;
        setDialogEnabled?.Invoke(false);

        WorkspaceActionStatus gateStatus;
        try
        {
            gateStatus = await runWorkspaceActionAsync(
                async ct =>
                {
                    IDisposable pauseScope = beginPauseMatrixRecalculation?.Invoke();
                    try
                    {
                        foreach (var entry in entries)
                        {
                            if (isDialogOrMainFormDisposed?.Invoke() == true || ct.IsCancellationRequested)
                            {
                                importSuccessful = false;
                                return;
                            }

                            try
                            {
                                bool opened = await addArchiveEditorAsync(entry.FilePath, ct);
                                if (!opened)
                                    importSuccessful = false;
                            }
                            catch (OperationCanceledException)
                            {
                                importSuccessful = false;
                                return;
                            }
                            catch (ObjectDisposedException)
                            {
                                importSuccessful = false;
                                return;
                            }
                            catch (Exception ex)
                            {
                                importSuccessful = false;
                                if (isDialogOrMainFormDisposed?.Invoke() != true && !ct.IsCancellationRequested)
                                    onEntryError?.Invoke(entry, ex);
                            }

                            if (entry.UpdateCloseAll)
                                updateCloseAllState?.Invoke(importSuccessful);
                        }

                        if (entries.All(e => !e.UpdateCloseAll))
                            updateCloseAllState?.Invoke(importSuccessful);
                    }
                    finally
                    {
                        pauseScope?.Dispose();
                        recalculateMatricesAfterImport?.Invoke();
                    }
                },
                null);
        }
        finally
        {
            setDialogEnabled?.Invoke(true);
        }

        bool succeeded = gateStatus == WorkspaceActionStatus.Completed && importSuccessful;
        return new OpenLevelImportOutcome(gateStatus, succeeded, ShouldCloseDialog: succeeded);
    }

    internal static Task<WorkspaceActionStatus> RunStartupProjectLoadAsync(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        string projectPath,
        bool showEditors,
        Func<string, bool, CancellationToken, Task> applyProjectAsync,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(lifecycleCoordinator);
        ArgumentNullException.ThrowIfNull(applyProjectAsync);

        return lifecycleCoordinator.RunWorkspaceActionAsync(
            ct => applyProjectAsync(projectPath, showEditors, ct),
            isUiDisposed: isUiDisposed,
            onError: onError);
    }

    internal static Task<WorkspaceActionStatus> RunStartupArchiveLoadAsync(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        string archivePath,
        Func<string, CancellationToken, Task> openStartupArchiveAsync,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(lifecycleCoordinator);
        ArgumentNullException.ThrowIfNull(openStartupArchiveAsync);

        return lifecycleCoordinator.RunWorkspaceActionAsync(
            ct => openStartupArchiveAsync(archivePath, ct),
            isUiDisposed: isUiDisposed,
            onError: onError);
    }
}
