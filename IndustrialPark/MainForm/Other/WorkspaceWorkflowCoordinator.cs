using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark;

internal readonly record struct StageLaunchTarget(
    GameVersion Game,
    Platform Platform,
    string FilePath);

internal readonly record struct SaveAllAndRunOutcome(
    WorkspaceActionStatus GateStatus,
    bool AllSavesSucceeded,
    bool LaunchAttempted,
    bool MissingStageTarget);

internal readonly record struct OpenLevelImportEntry(
    string FilePath,
    string Label,
    bool UpdateCloseAll);

internal readonly record struct OpenLevelImportOutcome(
    WorkspaceActionStatus GateStatus,
    bool ImportSucceeded,
    bool ShouldCloseDialog);

internal readonly record struct SceneExportWorkflowOutcome(
    WorkspaceActionStatus GateStatus,
    bool SkippedBecauseIoRunning,
    bool SceneExported,
    bool TexturesExported);

internal readonly record struct ArchiveSoakWorkflowOutcome(
    WorkspaceActionStatus GateStatus,
    bool SoakCompleted,
    bool WasCanceled);

/// <summary>
/// Headless workflow helpers that coordinate archive-editor open rollback and route
/// Save &amp; Run, OpenLevel import, Scene Export, startup autoloads, and Archive Soak through
/// <see cref="MainFormAsyncLifecycleCoordinator.RunWorkspaceActionAsync"/>.
/// </summary>
internal static class WorkspaceWorkflowCoordinator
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

    internal static Task<SaveAllAndRunOutcome> RunSaveAllAndLaunchAsync<TArchive>(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        Func<IReadOnlyList<TArchive>> snapshotArchives,
        Func<TArchive, bool> hasUnsavedChanges,
        Func<TArchive, CancellationToken, Task<bool>> saveArchiveAsync,
        Action<TArchive> onArchiveSaveFailed,
        Func<StageLaunchTarget?> captureLaunchTarget,
        Func<StageLaunchTarget, Task> launchGameAsync,
        Action onNoStageFound = null,
        Func<bool> isUiDisposed = null,
        Action<Exception> onSaveError = null)
    {
        ArgumentNullException.ThrowIfNull(lifecycleCoordinator);

        return RunSaveAllAndLaunchAsync(
            runWorkspaceActionAsync: (action, onError) => lifecycleCoordinator.RunWorkspaceActionAsync(
                action,
                isUiDisposed: isUiDisposed,
                onError: onError),
            isClosingOrShuttingDown: () => lifecycleCoordinator.IsClosingOrSaving || lifecycleCoordinator.IsShutdownRequested,
            snapshotArchives: snapshotArchives,
            hasUnsavedChanges: hasUnsavedChanges,
            saveArchiveAsync: saveArchiveAsync,
            onArchiveSaveFailed: onArchiveSaveFailed,
            captureLaunchTarget: captureLaunchTarget,
            launchGameAsync: launchGameAsync,
            onNoStageFound: onNoStageFound,
            isUiDisposed: isUiDisposed,
            onSaveError: onSaveError);
    }

    internal static async Task<SaveAllAndRunOutcome> RunSaveAllAndLaunchAsync<TArchive>(
        Func<Func<CancellationToken, Task>, Action<Exception>, Task<WorkspaceActionStatus>> runWorkspaceActionAsync,
        Func<bool> isClosingOrShuttingDown,
        Func<IReadOnlyList<TArchive>> snapshotArchives,
        Func<TArchive, bool> hasUnsavedChanges,
        Func<TArchive, CancellationToken, Task<bool>> saveArchiveAsync,
        Action<TArchive> onArchiveSaveFailed,
        Func<StageLaunchTarget?> captureLaunchTarget,
        Func<StageLaunchTarget, Task> launchGameAsync,
        Action onNoStageFound = null,
        Func<bool> isUiDisposed = null,
        Action<Exception> onSaveError = null)
    {
        ArgumentNullException.ThrowIfNull(runWorkspaceActionAsync);
        ArgumentNullException.ThrowIfNull(isClosingOrShuttingDown);
        ArgumentNullException.ThrowIfNull(snapshotArchives);
        ArgumentNullException.ThrowIfNull(hasUnsavedChanges);
        ArgumentNullException.ThrowIfNull(saveArchiveAsync);
        ArgumentNullException.ThrowIfNull(captureLaunchTarget);
        ArgumentNullException.ThrowIfNull(launchGameAsync);

        bool allSavesSucceeded = false;
        StageLaunchTarget? launchTarget = null;

        WorkspaceActionStatus gateStatus = await runWorkspaceActionAsync(
            async ct =>
            {
                IReadOnlyList<TArchive> archives = snapshotArchives() ?? Array.Empty<TArchive>();
                foreach (var archive in archives)
                {
                    if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested || isClosingOrShuttingDown())
                        return;

                    if (hasUnsavedChanges(archive))
                    {
                        bool saved = await saveArchiveAsync(archive, ct);
                        if (!saved)
                        {
                            if (isUiDisposed?.Invoke() != true && !ct.IsCancellationRequested && !isClosingOrShuttingDown())
                                onArchiveSaveFailed?.Invoke(archive);
                            return;
                        }
                    }
                }

                if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested || isClosingOrShuttingDown())
                    return;

                launchTarget = captureLaunchTarget();
                allSavesSucceeded = true;
            },
            onSaveError);

        if (gateStatus != WorkspaceActionStatus.Completed || !allSavesSucceeded)
            return new SaveAllAndRunOutcome(gateStatus, allSavesSucceeded, LaunchAttempted: false, MissingStageTarget: false);

        if (isUiDisposed?.Invoke() == true || isClosingOrShuttingDown())
            return new SaveAllAndRunOutcome(gateStatus, AllSavesSucceeded: true, LaunchAttempted: false, MissingStageTarget: false);

        if (!launchTarget.HasValue)
        {
            onNoStageFound?.Invoke();
            return new SaveAllAndRunOutcome(gateStatus, AllSavesSucceeded: true, LaunchAttempted: false, MissingStageTarget: true);
        }

        await launchGameAsync(launchTarget.Value);
        return new SaveAllAndRunOutcome(gateStatus, AllSavesSucceeded: true, LaunchAttempted: true, MissingStageTarget: false);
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

    internal static Task<SceneExportWorkflowOutcome> RunSceneExportAsync(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        Func<bool> isIoCoordinatorRunning,
        Func<bool> selectFormatAndFolder,
        Func<CancellationToken, Task<bool>> exportSceneAsync,
        Func<bool> confirmExportTextures,
        Func<CancellationToken, Task<bool>> exportTexturesAsync,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(lifecycleCoordinator);

        return RunSceneExportAsync(
            runWorkspaceActionAsync: (action, err) => lifecycleCoordinator.RunWorkspaceActionAsync(
                action,
                isUiDisposed: isUiDisposed,
                onError: err),
            isIoCoordinatorRunning: isIoCoordinatorRunning,
            selectFormatAndFolder: selectFormatAndFolder,
            exportSceneAsync: exportSceneAsync,
            confirmExportTextures: confirmExportTextures,
            exportTexturesAsync: exportTexturesAsync,
            isUiDisposed: isUiDisposed,
            onError: onError);
    }

    internal static async Task<SceneExportWorkflowOutcome> RunSceneExportAsync(
        Func<Func<CancellationToken, Task>, Action<Exception>, Task<WorkspaceActionStatus>> runWorkspaceActionAsync,
        Func<bool> isIoCoordinatorRunning,
        Func<bool> selectFormatAndFolder,
        Func<CancellationToken, Task<bool>> exportSceneAsync,
        Func<bool> confirmExportTextures,
        Func<CancellationToken, Task<bool>> exportTexturesAsync,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(runWorkspaceActionAsync);
        ArgumentNullException.ThrowIfNull(isIoCoordinatorRunning);
        ArgumentNullException.ThrowIfNull(selectFormatAndFolder);
        ArgumentNullException.ThrowIfNull(exportSceneAsync);
        ArgumentNullException.ThrowIfNull(confirmExportTextures);
        ArgumentNullException.ThrowIfNull(exportTexturesAsync);

        bool skippedBecauseIoRunning = false;
        bool sceneExported = false;
        bool texturesExported = false;

        WorkspaceActionStatus gateStatus = await runWorkspaceActionAsync(
            async ct =>
            {
                if (isIoCoordinatorRunning())
                {
                    skippedBecauseIoRunning = true;
                    return;
                }

                if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested)
                    return;

                if (!selectFormatAndFolder())
                    return;

                if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested)
                    return;

                bool sceneSucceeded = await exportSceneAsync(ct);
                if (!sceneSucceeded || isUiDisposed?.Invoke() == true || ct.IsCancellationRequested)
                    return;

                sceneExported = true;

                if (confirmExportTextures())
                {
                    if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested)
                        return;

                    texturesExported = await exportTexturesAsync(ct);
                }
            },
            onError);

        return new SceneExportWorkflowOutcome(
            gateStatus,
            skippedBecauseIoRunning,
            sceneExported,
            texturesExported);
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

    internal static Task<ArchiveSoakWorkflowOutcome> RunArchiveSoakAsync(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        Func<string[]> selectPaths,
        Action<bool> setMenuEnabled,
        Func<CancellationTokenSource, IDisposable> beginProgress,
        Func<string[], CancellationToken, Task<string>> runSoakAsync,
        Action<string> onResults,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(lifecycleCoordinator);

        return RunArchiveSoakAsync(
            runWorkspaceActionAsync: (action, err) => lifecycleCoordinator.RunWorkspaceActionAsync(
                action,
                isUiDisposed: isUiDisposed,
                onError: err),
            selectPaths: selectPaths,
            setMenuEnabled: setMenuEnabled,
            beginProgress: beginProgress,
            runSoakAsync: runSoakAsync,
            onResults: onResults,
            isUiDisposed: isUiDisposed,
            onError: onError);
    }

    internal static async Task<ArchiveSoakWorkflowOutcome> RunArchiveSoakAsync(
        Func<Func<CancellationToken, Task>, Action<Exception>, Task<WorkspaceActionStatus>> runWorkspaceActionAsync,
        Func<string[]> selectPaths,
        Action<bool> setMenuEnabled,
        Func<CancellationTokenSource, IDisposable> beginProgress,
        Func<string[], CancellationToken, Task<string>> runSoakAsync,
        Action<string> onResults,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(runWorkspaceActionAsync);
        ArgumentNullException.ThrowIfNull(selectPaths);
        ArgumentNullException.ThrowIfNull(runSoakAsync);

        bool soakCompleted = false;
        bool wasCanceled = false;

        WorkspaceActionStatus gateStatus = await runWorkspaceActionAsync(
            async ct =>
            {
                if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested)
                {
                    wasCanceled = ct.IsCancellationRequested;
                    ct.ThrowIfCancellationRequested();
                    return;
                }

                string[] selectedPaths = selectPaths();
                if (selectedPaths == null || selectedPaths.Length == 0)
                    return;

                if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested)
                {
                    wasCanceled = ct.IsCancellationRequested;
                    ct.ThrowIfCancellationRequested();
                    return;
                }

                using var userCts = new CancellationTokenSource();
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, userCts.Token);

                IDisposable progressScope = null;
                setMenuEnabled?.Invoke(false);
                try
                {
                    progressScope = beginProgress?.Invoke(linkedCts);
                    string result = await runSoakAsync(selectedPaths, linkedCts.Token);

                    if (linkedCts.IsCancellationRequested || ct.IsCancellationRequested)
                    {
                        wasCanceled = true;
                        linkedCts.Token.ThrowIfCancellationRequested();
                    }

                    progressScope?.Dispose();
                    progressScope = null;

                    if (isUiDisposed?.Invoke() != true)
                    {
                        onResults?.Invoke(result);
                        soakCompleted = true;
                    }
                }
                catch (OperationCanceledException)
                {
                    wasCanceled = true;
                    throw;
                }
                finally
                {
                    progressScope?.Dispose();
                    if (isUiDisposed?.Invoke() != true)
                        setMenuEnabled?.Invoke(true);
                }
            },
            onError);

        if (gateStatus == WorkspaceActionStatus.Canceled)
            wasCanceled = true;

        return new ArchiveSoakWorkflowOutcome(gateStatus, soakCompleted, wasCanceled);
    }
}
