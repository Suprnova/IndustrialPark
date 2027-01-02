using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Dialogs;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.MainWindow.Forms;
using ProgressBar = IndustrialPark.MainWindow.Forms.ProgressBar;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    private async void soakToolStripMenuItem_Click(object sender, EventArgs e)
    {
        ProgressBar progressBar = null;

        await WorkspaceWorkflowCoordinator.RunArchiveSoakAsync(
            lifecycleCoordinator,
            selectPaths: () =>
            {
                using var openFolder = new FolderBrowserDialog() { Multiselect = true };
                return openFolder.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK ? openFolder.SelectedPaths : null;
            },
            setMenuEnabled: enabled =>
            {
                if (LiveFormGuard.IsLive(this))
                    soakToolStripMenuItem.Enabled = enabled;
            },
            beginProgress: linkedCts =>
            {
                progressBar = ToolWindowPresenter.TryShowNewOwned(
                    this,
                    () => new ProgressBar("Soaking archives...", linkedCts));
                return new SoakProgressScope(() =>
                {
                    var current = Interlocked.Exchange(ref progressBar, null);
                    if (current != null)
                    {
                        if (LiveFormGuard.IsLive(current))
                            current.CompleteAndClose();
                        if (!current.IsDisposed)
                            current.Dispose();
                    }
                });
            },
            runSoakAsync: (selectedPaths, ct) =>
            {
                var currentBar = progressBar;
                var progress = new Progress<ArchiveSoakProgress>(report =>
                {
                    if (!LiveFormGuard.IsLive(currentBar))
                        return;

                    if (report.Completed == 0)
                    {
                        if (report.Total > 0)
                            currentBar.SetProgressBar(0, report.Total, 1);
                    }
                    else if (report.Total > 0)
                    {
                        currentBar.PerformStep(report.Message);
                    }
                });

                Func<IReadOnlyList<GameVersion>, GameVersion?> selectGame =
                    candidates => UiThreadMarshaler.InvokeOrDefault(this, () => ChooseGame.GetGame(candidates, this), ct);
                Func<Platform?> selectPlatform = () => UiThreadMarshaler.InvokeOrDefault(this, () => ChoosePlatformDialog.GetPlatform(this), ct);

                return Task.Run(() => ArchiveSoak.Run(progress, selectedPaths, selectGame, selectPlatform, ct), ct);
            },
            onResults: result =>
            {
                if (!LiveFormGuard.IsLive(this) || IsShutdownRequested)
                    return;

                if (soakResultsBox != null)
                {
                    if (!soakResultsBox.IsDisposed)
                        soakResultsBox.Dispose();
                    soakResultsBox = null;
                }

                soakResultsBox = ToolWindowPresenter.TryShowNewOwned(
                    this,
                    () => new ScrollableMessageBox("Soak Results", result));
            },
            isUiDisposed: () => !LiveFormGuard.IsLive(this),
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Soak failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    internal sealed class SoakProgressScope(Action onDispose) : IDisposable
    {
        private Action onDispose = onDispose;

        public void Dispose() => Interlocked.Exchange(ref onDispose, null)?.Invoke();
    }
}
