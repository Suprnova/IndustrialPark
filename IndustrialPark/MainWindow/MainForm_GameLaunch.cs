using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    private GameLaunchCoordinator gameLaunchCoordinator;

    private GameLaunchCoordinator GetGameLaunchCoordinator() =>
        gameLaunchCoordinator ??= new GameLaunchCoordinator();

    private async void saveAllOpenHIPsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await lifecycleCoordinator.RunWorkspaceActionAsync(
            async ct => await SaveAllChangesAsync(ct),
            isUiDisposed: () => !LiveFormGuard.IsLive(this),
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error saving archives: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private StageLaunchTarget? TryCaptureLaunchableStageTarget() =>
        GameLaunchCoordinator.TryCaptureLaunchableStageTarget(
            ArchiveEditors,
            editor => editor?.archive?.LevelName,
            editor => editor?.archive == null
                ? null
                : new StageLaunchTarget(editor.archive.Game, editor.archive.Platform, editor.GetCurrentFilePath()));

    private Task LaunchGameAsync(StageLaunchTarget target, CancellationToken cancellationToken) =>
        GetGameLaunchCoordinator().LaunchAsync(
            target,
            (launchTarget, ct) => Task.Run(() => RemoteControl.RunGameAsync(launchTarget.Game, launchTarget.Platform, launchTarget.FilePath, ct), ct),
            isBlockedOrShuttingDown: () => !LiveFormGuard.IsLive(this) || IsClosingOrShuttingDown,
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), "Failed to run game:\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
            cancellationToken: cancellationToken);

    private async void launchGameToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await GetGameLaunchCoordinator().TryLaunchFromTargetAsync(
            TryCaptureLaunchableStageTarget,
            (launchTarget, ct) => Task.Run(() => RemoteControl.RunGameAsync(launchTarget.Game, launchTarget.Platform, launchTarget.FilePath, ct), ct),
            isBlockedOrShuttingDown: () => !LiveFormGuard.IsLive(this) || IsClosingOrShuttingDown,
            onNoStageFound: () => MessageBox.Show(ModalOwnerResolver.Resolve(this), "Failed to run game:\nNo Archive Editor containing a stage found.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), "Failed to run game:\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
            cancellationToken: GetShutdownToken());
    }

    private async void toolStripButtonSaveAllAndRun_Click(object sender, EventArgs e)
    {
        if (!LiveFormGuard.IsLive(this) || IsClosingOrShuttingDown)
            return;

        // Save asynchronously inside the workspace gate before launching the game outside the gate
        await WorkspaceWorkflowCoordinator.RunSaveAllAndLaunchAsync(
            RunWorkspaceActionAsync,
            isClosingOrShuttingDown: () => IsClosingOrShuttingDown,
            snapshotArchives: () => ArchiveEditors.ToList(),
            hasUnsavedChanges: ae => ae.UnsavedChanges,
            saveArchiveAsync: (ae, ct) => ae.SaveAsync(ct),
            onArchiveSaveFailed: ae => MessageBox.Show(
                ModalOwnerResolver.Resolve(this),
                $"{Path.GetFileName(ae.GetCurrentFilePath())} was not saved, so the game was not started.",
                "Warning",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning),
            captureLaunchTarget: TryCaptureLaunchableStageTarget,
            launchGameAsync: target => LaunchGameAsync(target, GetShutdownToken()),
            onNoStageFound: () =>
            {
                if (LiveFormGuard.IsLive(this))
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), "Failed to run game:\nNo Archive Editor containing a stage found.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            },
            isUiDisposed: () => !LiveFormGuard.IsLive(this),
            onSaveError: ex => MessageBox.Show(
                ModalOwnerResolver.Resolve(this),
                $"Failed to save archives before running game: {ex.Message}",
                "Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error),
            setActionEnabled: enabled =>
            {
                if (LiveFormGuard.IsLive(this) && toolStripButtonSaveAllAndRun != null && !toolStripButtonSaveAllAndRun.IsDisposed)
                    toolStripButtonSaveAllAndRun.Enabled = enabled;
            });
    }
}
