using IndustrialPark.Other.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Threading;
using System.Windows.Forms;
using IndustrialPark.Other;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    private async void CheckForUpdatesNowToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunUpdateCheckAsync(
            ct => AutomaticUpdater.CheckForUpdatesNowAsync(this, ct, lifecycleCoordinator),
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Failed to check for updates: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private async void downloadOrUpdateEditorFilesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunUpdateCheckAsync(
            async ct =>
            {
                var result = await AutomaticUpdater.CheckForUpdatesOnEditorFilesAsync(true, ct, owner: this);
                if (IsDisposed || Disposing || IsShutdownRequested)
                    return;

                switch (result)
                {
                    case UpdateStatus.AlreadyUpToDate:
                        MessageBox.Show(ModalOwnerResolver.Resolve(this), "Editor files are already up to date.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        break;
                    case UpdateStatus.Error:
                        MessageBox.Show(ModalOwnerResolver.Resolve(this), "Failed to download or update editor files.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        break;
                }
            },
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Failed to download or update editor files: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    internal static bool CanUpdateDownloadUi(bool isDisposed, bool isDisposing, bool isShutdownRequested, CancellationToken cancellationToken) =>
        !isDisposed && !isDisposing && !isShutdownRequested && !cancellationToken.IsCancellationRequested;

    private async void downloadVgmstreamToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunUpdateCheckAsync(
            async ct =>
            {
                bool CanUpdateUi() => CanUpdateDownloadUi(IsDisposed, Disposing, IsShutdownRequested, ct);

                using var coordinator = WinFormsAsyncProgress.CreateCoordinator(
                    this,
                    sharedRunner: lifecycleCoordinator.DownloadRunner,
                    setEnabled: enabled =>
                    {
                        if (CanUpdateUi())
                            downloadVgmstreamToolStripMenuItem.Enabled = enabled;
                    });

                await coordinator.RunAsync(
                    "Downloading vgmstream",
                    async (p, downloadCt) => await SoundUtility_vgmstream.DownloadVgmstreamAsync(p, downloadCt).ConfigureAwait(false),
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate("Downloading vgmstream..."),
                    cancellationToken: ct,
                    onSuccess: () =>
                    {
                        if (CanUpdateUi())
                            MessageBox.Show(ModalOwnerResolver.Resolve(this), "Downloaded vgmstream successfully.", "vgmstream", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    },
                    onError: ex =>
                    {
                        if (CanUpdateUi())
                            MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Failed to download vgmstream:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
            },
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Failed to download vgmstream:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }
}
