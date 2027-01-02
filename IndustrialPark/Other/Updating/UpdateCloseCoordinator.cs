using IndustrialPark.Other.Async;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.Other.Updating
{
    /// <summary>
    /// Coordinates form-close and manual check-for-updates workflows, routing WinForms
    /// <see cref="Form"/> state checks and <see cref="Form.Close"/> calls through
    /// <see cref="UiThreadMarshaler"/> while keeping core orchestration headless.
    /// </summary>
    internal sealed class UpdateCloseCoordinator
    {
        private readonly AppUpdateProcessCoordinator processCoordinator;

        internal static UpdateCloseCoordinator Default { get; } = new(AppUpdateProcessCoordinator.Default);

        internal UpdateCloseCoordinator(AppUpdateProcessCoordinator processCoordinator)
        {
            this.processCoordinator = processCoordinator ?? throw new ArgumentNullException(nameof(processCoordinator));
        }

        internal void CloseForUpdate(
            Form form,
            IPendingUpdateLifecycle lifecycleCoordinator,
            IWin32Window owner,
            UpdatePromptCallbacks prompts,
            Action<string> startApplyUpdateProcess)
        {
            ArgumentNullException.ThrowIfNull(startApplyUpdateProcess);

            if (form == null)
            {
                if (lifecycleCoordinator != null)
                {
                    CloseForUpdateWithLifecycle(
                        isFormUnavailable: () => true,
                        closeForm: null,
                        lifecycleCoordinator: lifecycleCoordinator);
                }
                else
                {
                    processCoordinator.DiscardPendingRelease();
                }

                return;
            }

            bool invoked = UiThreadMarshaler.Invoke(form, () =>
            {
                if (lifecycleCoordinator != null)
                {
                    CloseForUpdateWithLifecycle(
                        isFormUnavailable: () => form.IsDisposed || form.Disposing,
                        closeForm: () => form.Close(),
                        lifecycleCoordinator: lifecycleCoordinator);
                    return;
                }

                if (form.IsDisposed || form.Disposing)
                {
                    processCoordinator.DiscardPendingRelease();
                    return;
                }

                string releasePath = processCoordinator.TakePendingReleasePath();
                if (releasePath == null)
                    throw new InvalidOperationException("No update has been selected.");

                UpdatePromptCallbacks effectivePrompts = prompts ?? WinFormsUpdatePromptAdapter.CreateWinForms(owner ?? form);
                FormClosedEventHandler onClosed = (_, _) =>
                {
                    try
                    {
                        startApplyUpdateProcess(releasePath);
                    }
                    catch (Exception ex)
                    {
                        effectivePrompts.ShowError?.Invoke("Failed to start the update: " + ex.Message);
                    }
                };
                form.FormClosed += onClosed;
                form.Close();
                if (!form.IsDisposed)
                {
                    form.FormClosed -= onClosed;
                    AppUpdateProcessCoordinator.TryDeleteFile(releasePath);
                }
            });

            if (!invoked)
                processCoordinator.DiscardPendingRelease();
        }

        internal void CloseForUpdateWithLifecycle(
            Func<bool> isFormUnavailable,
            Action closeForm,
            IPendingUpdateLifecycle lifecycleCoordinator,
            Action<string> deleteTempFile = null)
        {
            ArgumentNullException.ThrowIfNull(lifecycleCoordinator);

            if (isFormUnavailable?.Invoke() == true || lifecycleCoordinator.IsShutdownRequested)
            {
                processCoordinator.DiscardPendingRelease(deleteTempFile);
                return;
            }

            string releasePath = processCoordinator.TakePendingReleasePath();
            if (releasePath == null)
                throw new InvalidOperationException("No update has been selected.");

            lifecycleCoordinator.StagePendingUpdate(releasePath);
            closeForm?.Invoke();
            if (lifecycleCoordinator.State == ShutdownState.Idle)
                lifecycleCoordinator.CancelPendingUpdate();
        }

        internal Task CheckForUpdatesNowAsync(
            Form form,
            Func<CancellationToken, Task<UpdateStatus>> checkForUpdatesAsync,
            IPendingUpdateLifecycle lifecycleCoordinator,
            IWin32Window owner,
            UpdatePromptCallbacks prompts,
            Action<string> startApplyUpdateProcess,
            CancellationToken cancellationToken = default)
        {
            IWin32Window effectiveOwner = owner ?? form;
            UpdatePromptCallbacks effectivePrompts = prompts ?? WinFormsUpdatePromptAdapter.CreateWinForms(effectiveOwner);

            return CheckForUpdatesNowCoreAsync(
                checkForUpdatesAsync: checkForUpdatesAsync,
                isFormUnavailable: () => IsFormUnavailableMarshaled(form),
                closeForUpdate: () => CloseForUpdate(form, lifecycleCoordinator, effectiveOwner, effectivePrompts, startApplyUpdateProcess),
                lifecycleCoordinator: lifecycleCoordinator,
                prompts: effectivePrompts,
                deleteTempFile: null,
                cancellationToken: cancellationToken);
        }

        internal async Task CheckForUpdatesNowCoreAsync(
            Func<CancellationToken, Task<UpdateStatus>> checkForUpdatesAsync,
            Func<bool> isFormUnavailable,
            Action closeForUpdate,
            IPendingUpdateLifecycle lifecycleCoordinator = null,
            UpdatePromptCallbacks prompts = null,
            Action<string> deleteTempFile = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(checkForUpdatesAsync);

            UpdateStatus status = await checkForUpdatesAsync(cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested ||
                lifecycleCoordinator?.IsShutdownRequested == true ||
                isFormUnavailable?.Invoke() == true)
            {
                if (status == UpdateStatus.Downloaded)
                    processCoordinator.DiscardPendingRelease(deleteTempFile);
                return;
            }

            HandleCheckForUpdatesNowStatus(
                status,
                prompts,
                closeForUpdate);
        }

        internal static void HandleCheckForUpdatesNowStatus(
            UpdateStatus status,
            UpdatePromptCallbacks prompts,
            Action closeForUpdate)
        {
            switch (status)
            {
                case UpdateStatus.AlreadyUpToDate:
                    prompts?.ShowInfo?.Invoke("No update found.");
                    break;
                case UpdateStatus.Error:
                    prompts?.ShowError?.Invoke("There was an error checking for updates.");
                    break;
                case UpdateStatus.Downloaded:
                    closeForUpdate?.Invoke();
                    break;
            }
        }

        private static bool IsFormUnavailableMarshaled(Form form)
        {
            if (form == null)
                return true;

            return UiThreadMarshaler.InvokeOrDefault(
                form,
                () => form.IsDisposed || form.Disposing,
                defaultValue: true);
        }
    }
}
