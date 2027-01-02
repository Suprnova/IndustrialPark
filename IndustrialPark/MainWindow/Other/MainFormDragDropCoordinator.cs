using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Other;

internal readonly record struct DragDropImportOutcome(
    WorkspaceActionStatus GateStatus,
    bool SkippedBecauseIoRunning,
    int AttemptedCount,
    int SucceededCount,
    int FailedCount);

/// <summary>
/// Coordinates file-drop payload extraction and batched async archive import for <see cref="MainForm"/>.
/// </summary>
internal static class MainFormDragDropCoordinator
{
    internal static bool TryExtractDroppedFiles(IDataObject data, out string[] files)
    {
        files = null;
        if (data == null)
            return false;

        try
        {
            if (!data.GetDataPresent(DataFormats.FileDrop))
                return false;

            if (data.GetData(DataFormats.FileDrop) is not string[] droppedFiles || droppedFiles.Length == 0)
                return false;

            files = droppedFiles;
            return true;
        }
        catch (ExternalException)
        {
            files = null;
            return false;
        }
    }

    internal static DragDropEffects? ResolveDragEnterEffect(IDataObject data)
    {
        if (data == null)
            return null;

        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop))
                return DragDropEffects.Copy;
        }
        catch (ExternalException)
        {
        }

        return null;
    }

    internal static Task<DragDropImportOutcome> RunDroppedFilesImportAsync(
        MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
        IReadOnlyList<string> files,
        Func<bool> isIoCoordinatorRunning,
        Func<IDisposable> beginPauseMatrixRecalculation,
        Func<string, CancellationToken, Task> openFileAsync,
        Action recalculateMatricesAfterImport,
        Action<string, Exception> onFileError = null,
        Func<bool> isUiDisposed = null,
        Action<Exception> onGateError = null)
    {
        ArgumentNullException.ThrowIfNull(lifecycleCoordinator);

        return RunDroppedFilesImportAsync(
            runWorkspaceActionAsync: (action, err) => lifecycleCoordinator.RunWorkspaceActionAsync(
                action,
                isUiDisposed: isUiDisposed,
                onError: err),
            files: files,
            isIoCoordinatorRunning: isIoCoordinatorRunning,
            beginPauseMatrixRecalculation: beginPauseMatrixRecalculation,
            openFileAsync: openFileAsync,
            recalculateMatricesAfterImport: recalculateMatricesAfterImport,
            onFileError: onFileError,
            isUiDisposed: isUiDisposed,
            onGateError: onGateError);
    }

    internal static async Task<DragDropImportOutcome> RunDroppedFilesImportAsync(
        Func<Func<CancellationToken, Task>, Action<Exception>, Task<WorkspaceActionStatus>> runWorkspaceActionAsync,
        IReadOnlyList<string> files,
        Func<bool> isIoCoordinatorRunning,
        Func<IDisposable> beginPauseMatrixRecalculation,
        Func<string, CancellationToken, Task> openFileAsync,
        Action recalculateMatricesAfterImport,
        Action<string, Exception> onFileError = null,
        Func<bool> isUiDisposed = null,
        Action<Exception> onGateError = null)
    {
        ArgumentNullException.ThrowIfNull(runWorkspaceActionAsync);
        ArgumentNullException.ThrowIfNull(isIoCoordinatorRunning);
        ArgumentNullException.ThrowIfNull(openFileAsync);

        if (files == null || files.Count == 0)
            return new DragDropImportOutcome(WorkspaceActionStatus.Completed, false, 0, 0, 0);

        bool skippedBecauseIoRunning = false;
        int attemptedCount = 0;
        int succeededCount = 0;
        int failedCount = 0;

        WorkspaceActionStatus gateStatus = await runWorkspaceActionAsync(
            async ct =>
            {
                if (isIoCoordinatorRunning())
                {
                    skippedBecauseIoRunning = true;
                    return;
                }

                IDisposable pauseScope = beginPauseMatrixRecalculation?.Invoke();
                try
                {
                    foreach (string file in files)
                    {
                        if (isUiDisposed?.Invoke() == true || ct.IsCancellationRequested)
                            return;

                        attemptedCount++;
                        try
                        {
                            await openFileAsync(file, ct);
                            succeededCount++;
                        }
                        catch (OperationCanceledException)
                        {
                            return;
                        }
                        catch (ObjectDisposedException)
                        {
                            return;
                        }
                        catch (Exception ex)
                        {
                            failedCount++;
                            if (isUiDisposed?.Invoke() != true && !ct.IsCancellationRequested)
                                onFileError?.Invoke(file, ex);
                        }
                    }
                }
                finally
                {
                    pauseScope?.Dispose();
                    if (isUiDisposed?.Invoke() != true)
                        recalculateMatricesAfterImport?.Invoke();
                }
            },
            onGateError);

        return new DragDropImportOutcome(
            gateStatus,
            skippedBecauseIoRunning,
            attemptedCount,
            succeededCount,
            failedCount);
    }
}
