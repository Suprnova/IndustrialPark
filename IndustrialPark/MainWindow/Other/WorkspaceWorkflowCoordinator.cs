using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// Compatibility facade forwarding workspace workflow calls to
/// <see cref="ArchiveSessionWorkflowCoordinator"/> and <see cref="WorkspaceToolWorkflowCoordinator"/>.
/// </summary>
internal static class WorkspaceWorkflowCoordinator
{
    internal static Task<TEditor> RunAddArchiveEditorAsync<TEditor>(
        string filePath,
        Func<TEditor> createEditor,
        Action<TEditor> registerEditor,
        Func<TEditor, string, CancellationToken, Task<bool>> openFileAsync,
        Func<TEditor, Task> rollbackEditorAsync,
        Action refreshAfterOpen = null,
        Func<bool> isUiDisposed = null,
        CancellationToken cancellationToken = default) =>
        ArchiveSessionWorkflowCoordinator.RunAddArchiveEditorAsync(
            filePath,
            createEditor,
            registerEditor,
            openFileAsync,
            rollbackEditorAsync,
            refreshAfterOpen,
            isUiDisposed,
            cancellationToken);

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
        Action<Exception> onSaveError = null,
        Action<bool> setActionEnabled = null) =>
        WorkspaceToolWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            lifecycleCoordinator,
            snapshotArchives,
            hasUnsavedChanges,
            saveArchiveAsync,
            onArchiveSaveFailed,
            captureLaunchTarget,
            launchGameAsync,
            onNoStageFound,
            isUiDisposed,
            onSaveError,
            setActionEnabled);

    internal static Task<SaveAllAndRunOutcome> RunSaveAllAndLaunchAsync<TArchive>(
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
        Action<Exception> onSaveError = null,
        Action<bool> setActionEnabled = null) =>
        WorkspaceToolWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            runWorkspaceActionAsync,
            isClosingOrShuttingDown,
            snapshotArchives,
            hasUnsavedChanges,
            saveArchiveAsync,
            onArchiveSaveFailed,
            captureLaunchTarget,
            launchGameAsync,
            onNoStageFound,
            isUiDisposed,
            onSaveError,
            setActionEnabled);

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
        Func<bool> isMainFormDisposed = null) =>
        ArchiveSessionWorkflowCoordinator.RunOpenLevelImportAsync(
            lifecycleCoordinator,
            entries,
            beginPauseMatrixRecalculation,
            addArchiveEditorAsync,
            updateCloseAllState,
            recalculateMatricesAfterImport,
            onEntryError,
            setDialogEnabled,
            isDialogOrMainFormDisposed,
            isMainFormDisposed);

    internal static Task<OpenLevelImportOutcome> RunOpenLevelImportAsync(
        Func<Func<CancellationToken, Task>, Action<Exception>, Task<WorkspaceActionStatus>> runWorkspaceActionAsync,
        IReadOnlyList<OpenLevelImportEntry> entries,
        Func<IDisposable> beginPauseMatrixRecalculation,
        Func<string, CancellationToken, Task<bool>> addArchiveEditorAsync,
        Action<bool> updateCloseAllState,
        Action recalculateMatricesAfterImport,
        Action<OpenLevelImportEntry, Exception> onEntryError = null,
        Action<bool> setDialogEnabled = null,
        Func<bool> isDialogOrMainFormDisposed = null) =>
        ArchiveSessionWorkflowCoordinator.RunOpenLevelImportAsync(
            runWorkspaceActionAsync,
            entries,
            beginPauseMatrixRecalculation,
            addArchiveEditorAsync,
            updateCloseAllState,
            recalculateMatricesAfterImport,
            onEntryError,
            setDialogEnabled,
            isDialogOrMainFormDisposed);

    internal static Task<SceneExportWorkflowOutcome> RunSceneExportAsync(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        Func<bool> isIoCoordinatorRunning,
        Func<bool> selectFormatAndFolder,
        Func<CancellationToken, Task<bool>> exportSceneAsync,
        Func<bool> confirmExportTextures,
        Func<CancellationToken, Task<bool>> exportTexturesAsync,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null) =>
        WorkspaceToolWorkflowCoordinator.RunSceneExportAsync(
            lifecycleCoordinator,
            isIoCoordinatorRunning,
            selectFormatAndFolder,
            exportSceneAsync,
            confirmExportTextures,
            exportTexturesAsync,
            isUiDisposed,
            onError);

    internal static Task<SceneExportWorkflowOutcome> RunSceneExportAsync(
        Func<Func<CancellationToken, Task>, Action<Exception>, Task<WorkspaceActionStatus>> runWorkspaceActionAsync,
        Func<bool> isIoCoordinatorRunning,
        Func<bool> selectFormatAndFolder,
        Func<CancellationToken, Task<bool>> exportSceneAsync,
        Func<bool> confirmExportTextures,
        Func<CancellationToken, Task<bool>> exportTexturesAsync,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null) =>
        WorkspaceToolWorkflowCoordinator.RunSceneExportAsync(
            runWorkspaceActionAsync,
            isIoCoordinatorRunning,
            selectFormatAndFolder,
            exportSceneAsync,
            confirmExportTextures,
            exportTexturesAsync,
            isUiDisposed,
            onError);

    internal static Task<WorkspaceActionStatus> RunStartupProjectLoadAsync(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        string projectPath,
        bool showEditors,
        Func<string, bool, CancellationToken, Task> applyProjectAsync,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null) =>
        ArchiveSessionWorkflowCoordinator.RunStartupProjectLoadAsync(
            lifecycleCoordinator,
            projectPath,
            showEditors,
            applyProjectAsync,
            isUiDisposed,
            onError);

    internal static Task<WorkspaceActionStatus> RunStartupArchiveLoadAsync(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        string archivePath,
        Func<string, CancellationToken, Task> openStartupArchiveAsync,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null) =>
        ArchiveSessionWorkflowCoordinator.RunStartupArchiveLoadAsync(
            lifecycleCoordinator,
            archivePath,
            openStartupArchiveAsync,
            isUiDisposed,
            onError);

    internal static Task<ArchiveSoakWorkflowOutcome> RunArchiveSoakAsync(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        Func<string[]> selectPaths,
        Action<bool> setMenuEnabled,
        Func<CancellationTokenSource, IDisposable> beginProgress,
        Func<string[], CancellationToken, Task<string>> runSoakAsync,
        Action<string> onResults,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null) =>
        WorkspaceToolWorkflowCoordinator.RunArchiveSoakAsync(
            lifecycleCoordinator,
            selectPaths,
            setMenuEnabled,
            beginProgress,
            runSoakAsync,
            onResults,
            isUiDisposed,
            onError);

    internal static Task<ArchiveSoakWorkflowOutcome> RunArchiveSoakAsync(
        Func<Func<CancellationToken, Task>, Action<Exception>, Task<WorkspaceActionStatus>> runWorkspaceActionAsync,
        Func<string[]> selectPaths,
        Action<bool> setMenuEnabled,
        Func<CancellationTokenSource, IDisposable> beginProgress,
        Func<string[], CancellationToken, Task<string>> runSoakAsync,
        Action<string> onResults,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null) =>
        WorkspaceToolWorkflowCoordinator.RunArchiveSoakAsync(
            runWorkspaceActionAsync,
            selectPaths,
            setMenuEnabled,
            beginProgress,
            runSoakAsync,
            onResults,
            isUiDisposed,
            onError);
}
