using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.MainWindow.Other;

internal readonly record struct StageLaunchTarget(
    GameVersion Game,
    Platform Platform,
    string FilePath);

internal readonly record struct SaveAllAndRunOutcome(
    WorkspaceActionStatus GateStatus,
    bool AllSavesSucceeded,
    bool LaunchAttempted,
    bool MissingStageTarget);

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
/// Coordinates gated tool workflows: Save &amp; Run, Scene Export, and Archive Soak.
/// </summary>
internal static class WorkspaceToolWorkflowCoordinator
{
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
        Action<bool> setActionEnabled = null)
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
            onSaveError: onSaveError,
            setActionEnabled: setActionEnabled);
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
        Action<Exception> onSaveError = null,
        Action<bool> setActionEnabled = null)
    {
        ArgumentNullException.ThrowIfNull(runWorkspaceActionAsync);
        ArgumentNullException.ThrowIfNull(isClosingOrShuttingDown);
        ArgumentNullException.ThrowIfNull(snapshotArchives);
        ArgumentNullException.ThrowIfNull(hasUnsavedChanges);
        ArgumentNullException.ThrowIfNull(saveArchiveAsync);
        ArgumentNullException.ThrowIfNull(captureLaunchTarget);
        ArgumentNullException.ThrowIfNull(launchGameAsync);

        if (isUiDisposed?.Invoke() == true || isClosingOrShuttingDown())
            return new SaveAllAndRunOutcome(
                WorkspaceActionStatus.RejectedShuttingDown,
                AllSavesSucceeded: false,
                LaunchAttempted: false,
                MissingStageTarget: false);

        bool allSavesSucceeded = false;
        StageLaunchTarget? launchTarget = null;
        bool actionDisabled = false;

        try
        {
            WorkspaceActionStatus gateStatus = await runWorkspaceActionAsync(
                async ct =>
                {
                    if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested || isClosingOrShuttingDown())
                        return;

                    setActionEnabled?.Invoke(false);
                    actionDisabled = true;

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
        finally
        {
            if (actionDisabled && isUiDisposed?.Invoke() != true)
                setActionEnabled?.Invoke(true);
        }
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
