using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// Headless command controller for Close All Editors and Project New / Open / Save / Save As workflows.
/// </summary>
internal static class ProjectCommandController
{
    internal static async Task<bool> ConfirmAndSaveUnsavedChangesAsync(
        Func<bool> hasUnsavedChanges,
        Func<UnsavedChangesPromptChoice> promptUnsavedChanges,
        Func<CancellationToken, Task<bool>> saveAllChangesAsync,
        CancellationToken cancellationToken,
        Func<bool> isUiDisposed = null)
    {
        ArgumentNullException.ThrowIfNull(hasUnsavedChanges);
        ArgumentNullException.ThrowIfNull(promptUnsavedChanges);
        ArgumentNullException.ThrowIfNull(saveAllChangesAsync);

        if (!hasUnsavedChanges())
            return true;

        UnsavedChangesPromptChoice choice = promptUnsavedChanges();
        if (choice == UnsavedChangesPromptChoice.CancelClose)
            return false;

        if (isUiDisposed?.Invoke() == true || cancellationToken.IsCancellationRequested)
            return false;

        if (choice == UnsavedChangesPromptChoice.SaveAndClose)
            return await saveAllChangesAsync(cancellationToken);

        return true;
    }

    internal static Task<WorkspaceActionStatus> RunCloseAllEditorsAsync<TEditor>(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        Func<bool> hasUnsavedChanges,
        Func<UnsavedChangesPromptChoice> promptUnsavedChanges,
        Func<CancellationToken, Task<bool>> saveAllChangesAsync,
        Func<IReadOnlyList<TEditor>> snapshotEditors,
        Func<IDisposable> beginWorkspaceBatch,
        Func<TEditor, CancellationToken, Task> closeEditorAsync,
        Action onAllClosed,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(lifecycleCoordinator);
        ArgumentNullException.ThrowIfNull(snapshotEditors);
        ArgumentNullException.ThrowIfNull(closeEditorAsync);

        return lifecycleCoordinator.RunWorkspaceActionAsync(
            async ct =>
            {
                if (!await ConfirmAndSaveUnsavedChangesAsync(hasUnsavedChanges, promptUnsavedChanges, saveAllChangesAsync, ct, isUiDisposed))
                    return;

                if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested)
                    return;

                IReadOnlyList<TEditor> editorsToClose = snapshotEditors() ?? Array.Empty<TEditor>();
                using (beginWorkspaceBatch?.Invoke())
                {
                    foreach (TEditor editor in editorsToClose)
                    {
                        if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested)
                            return;

                        await closeEditorAsync(editor, ct);
                    }
                }

                if (isUiDisposed?.Invoke() == true)
                    return;

                onAllClosed?.Invoke();
            },
            isUiDisposed: isUiDisposed,
            onError: onError);
    }

    internal static Task<WorkspaceActionStatus> RunNewProjectAsync(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        Func<bool> hasUnsavedChanges,
        Func<UnsavedChangesPromptChoice> promptUnsavedChanges,
        Func<CancellationToken, Task<bool>> saveAllChangesAsync,
        Action setIdlePresence,
        Action clearCurrentProjectPath,
        Func<CancellationToken, Task> applyEmptyProjectAsync,
        Action onCompleted,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(lifecycleCoordinator);
        ArgumentNullException.ThrowIfNull(applyEmptyProjectAsync);

        return lifecycleCoordinator.RunWorkspaceActionAsync(
            async ct =>
            {
                if (!await ConfirmAndSaveUnsavedChangesAsync(hasUnsavedChanges, promptUnsavedChanges, saveAllChangesAsync, ct, isUiDisposed))
                    return;

                if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested)
                    return;

                setIdlePresence?.Invoke();
                clearCurrentProjectPath?.Invoke();
                await applyEmptyProjectAsync(ct);

                if (isUiDisposed?.Invoke() != true)
                    onCompleted?.Invoke();
            },
            isUiDisposed: isUiDisposed,
            onError: onError);
    }

    internal static Task<WorkspaceActionStatus> RunOpenProjectAsync(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        Func<bool> hasUnsavedChanges,
        Func<UnsavedChangesPromptChoice> promptUnsavedChanges,
        Func<CancellationToken, Task<bool>> saveAllChangesAsync,
        Action setIdlePresence,
        Func<string> selectProjectFilePath,
        Func<string, CancellationToken, Task> applyProjectFromPathAsync,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(lifecycleCoordinator);
        ArgumentNullException.ThrowIfNull(selectProjectFilePath);
        ArgumentNullException.ThrowIfNull(applyProjectFromPathAsync);

        return lifecycleCoordinator.RunWorkspaceActionAsync(
            async ct =>
            {
                if (!await ConfirmAndSaveUnsavedChangesAsync(hasUnsavedChanges, promptUnsavedChanges, saveAllChangesAsync, ct, isUiDisposed))
                    return;

                if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested)
                    return;

                setIdlePresence?.Invoke();

                string selectedPath = selectProjectFilePath();
                if (!string.IsNullOrWhiteSpace(selectedPath) && isUiDisposed?.Invoke() != true && !ct.IsCancellationRequested)
                    await applyProjectFromPathAsync(selectedPath, ct);
            },
            isUiDisposed: isUiDisposed,
            onError: onError);
    }

    internal static bool RunSaveProject(
        string currentProjectPath,
        Func<string, bool> saveProjectInteractive,
        Func<string> selectSaveAsPath)
    {
        ArgumentNullException.ThrowIfNull(saveProjectInteractive);

        if (!string.IsNullOrWhiteSpace(currentProjectPath))
            return saveProjectInteractive(currentProjectPath);

        return RunSaveProjectAs(selectSaveAsPath, saveProjectInteractive);
    }

    internal static bool RunSaveProjectAs(
        Func<string> selectSaveAsPath,
        Func<string, bool> saveProjectInteractive)
    {
        ArgumentNullException.ThrowIfNull(selectSaveAsPath);
        ArgumentNullException.ThrowIfNull(saveProjectInteractive);

        string fileName = selectSaveAsPath();
        if (string.IsNullOrWhiteSpace(fileName))
            return false;

        return saveProjectInteractive(fileName);
    }
}
