using System;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.Randomizer
{
    public sealed class RandomizerUpdateCoordinator
    {
        private readonly MainFormAsyncLifecycleCoordinator lifecycleCoordinator;

        public RandomizerUpdateCoordinator(MainFormAsyncLifecycleCoordinator lifecycleCoordinator)
        {
            ArgumentNullException.ThrowIfNull(lifecycleCoordinator);
            this.lifecycleCoordinator = lifecycleCoordinator;
        }

        public Task<WorkspaceActionStatus> CheckForUpdatesOnStartupAsync(
            Func<CancellationToken, Task<UpdateStatus>> checkForUpdatesAsync,
            Action discardPendingRelease,
            Action closeForUpdate,
            Func<bool> isUiDisposed = null,
            Action<Exception> onError = null)
        {
            ArgumentNullException.ThrowIfNull(checkForUpdatesAsync);
            ArgumentNullException.ThrowIfNull(discardPendingRelease);
            ArgumentNullException.ThrowIfNull(closeForUpdate);

            return lifecycleCoordinator.RunUpdateCheckAsync(
                async ct =>
                {
                    UpdateStatus status = await checkForUpdatesAsync(ct);
                    if (status != UpdateStatus.Downloaded)
                        return;

                    if (ct.IsCancellationRequested || isUiDisposed?.Invoke() == true || lifecycleCoordinator.IsShutdownRequested)
                    {
                        discardPendingRelease();
                        return;
                    }

                    closeForUpdate();
                },
                isUiDisposed: isUiDisposed,
                onError: onError);
        }

        public Task<WorkspaceActionStatus> CheckForUpdatesNowAsync(
            Func<CancellationToken, Task> checkForUpdatesNowAsync,
            Func<bool> isUiDisposed = null,
            Action<RandomizerDialogMessage> showDialog = null)
        {
            ArgumentNullException.ThrowIfNull(checkForUpdatesNowAsync);

            return lifecycleCoordinator.RunUpdateCheckAsync(
                checkForUpdatesNowAsync,
                isUiDisposed: isUiDisposed,
                onError: ex => showDialog?.Invoke(new RandomizerDialogMessage(
                    "Error",
                    $"Failed to check for updates: {ex.Message}",
                    RandomizerNoticeKind.Error)));
        }

        public Task<WorkspaceActionStatus> CheckForUpdatesOnEditorFilesAsync(
            Func<CancellationToken, Task<UpdateStatus>> checkForUpdatesOnEditorFilesAsync,
            Func<bool> isUiDisposed = null,
            Action<RandomizerDialogMessage> showDialog = null)
        {
            ArgumentNullException.ThrowIfNull(checkForUpdatesOnEditorFilesAsync);

            return lifecycleCoordinator.RunUpdateCheckAsync(
                async ct =>
                {
                    UpdateStatus result = await checkForUpdatesOnEditorFilesAsync(ct);
                    if (ct.IsCancellationRequested || isUiDisposed?.Invoke() == true || lifecycleCoordinator.IsShutdownRequested)
                        return;

                    RandomizerDialogMessage dialog = RandomizerMenuStatePresenter.CreateEditorFilesUpdateDialog(result);
                    if (dialog != null)
                        showDialog?.Invoke(dialog);
                },
                isUiDisposed: isUiDisposed,
                onError: ex => showDialog?.Invoke(new RandomizerDialogMessage(
                    "Error",
                    $"Failed to download or update editor files: {ex.Message}",
                    RandomizerNoticeKind.Error)));
        }
    }
}
