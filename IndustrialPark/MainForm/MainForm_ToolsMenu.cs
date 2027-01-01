using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Async;
using IndustrialPark.Gizmos;
using IndustrialPark.Scripting;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class MainForm
{
    private GameLaunchCoordinator gameLaunchCoordinator;

    private GameLaunchCoordinator GetGameLaunchCoordinator() =>
        gameLaunchCoordinator ??= new GameLaunchCoordinator();

    private async void saveAllOpenHIPsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await lifecycleCoordinator.RunWorkspaceActionAsync(
            async ct => await SaveAllChangesAsync(ct),
            isUiDisposed: () => IsDisposed || Disposing,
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
            isBlockedOrShuttingDown: () => IsDisposed || Disposing || IsClosingOrSaving || IsShutdownRequested,
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), "Failed to run game:\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
            cancellationToken: cancellationToken);

    private async void launchGameToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await GetGameLaunchCoordinator().TryLaunchFromTargetAsync(
            TryCaptureLaunchableStageTarget,
            (launchTarget, ct) => Task.Run(() => RemoteControl.RunGameAsync(launchTarget.Game, launchTarget.Platform, launchTarget.FilePath, ct), ct),
            isBlockedOrShuttingDown: () => IsDisposed || Disposing || IsClosingOrSaving || IsShutdownRequested,
            onNoStageFound: () => MessageBox.Show(ModalOwnerResolver.Resolve(this), "Failed to run game:\nNo Archive Editor containing a stage found.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), "Failed to run game:\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
            cancellationToken: GetShutdownToken());
    }

    private void buildAndRunPS2ISOToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.BuildISO = ToolWindowPresenter.ShowOrActivateSingleton(Program.BuildISO, () => new BuildISO(), this);
    }

    private void createGameCubeBannerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var bannerCreator = new CreateGameCubeBanner();
        bannerCreator.Show(this);
    }

    private void scriptEditorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        ToolWindowPresenter.TryShowNewOwned(this, () => new ScriptEditorForm());
    }

    private void stopSoundToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SoundUtility_vgmstream.StopSound();
    }

    private async void exportSceneToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Assimp.ExportFormatDescription format = null;
        string textureExtension = null;
        string outputFolder = null;
        string[] textureNames = null;

        await WorkspaceWorkflowCoordinator.RunSceneExportAsync(
            RunWorkspaceActionAsync,
            isIoCoordinatorRunning: () => ioCoordinator.IsRunning,
            selectFormatAndFolder: () =>
            {
                while (format == null)
                {
                    bool ok;
                    (ok, format, textureExtension) = Models.ChooseTarget.GetTarget(this);

                    if (!ok)
                    {
                        format = null;
                        break;
                    }

                    if (format == null || textureExtension == null)
                        MessageBox.Show(ModalOwnerResolver.Resolve(this), "Unsupported format for exporting scene");
                }

                if (format == null)
                    return false;

                using FolderBrowserDialog a = new FolderBrowserDialog();
                if (a.ShowDialog(ModalOwnerResolver.Resolve(this)) != DialogResult.OK)
                    return false;

                outputFolder = a.SelectedPath;
                return true;
            },
            exportSceneAsync: async ct =>
            {
                if (!TryGetLiveRendererAssets(out SharpRenderer activeRenderer))
                    return false;

                SceneExportReferenceSnapshot sceneSnapshot = activeRenderer.Assets.CaptureSceneExportReferenceSnapshot();
                ArchiveIoOutcome<SceneExportResult> sceneOutcome = await ioCoordinator.RunAsync(
                    "Export Scene",
                    (progress, token) => Task.FromResult(
                        SceneExportService.ExportScene(sceneSnapshot, outputFolder, format, textureExtension, progress, token)),
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate("Exporting scene..."),
                    cancellationToken: ct);

                if (!sceneOutcome.Executed || sceneOutcome.Canceled || IsDisposed || Disposing)
                    return false;

                if (sceneOutcome.Error != null)
                {
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error exporting scene: {sceneOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }

                if (sceneOutcome.Result.Warnings.Count > 0)
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), string.Join("\n\n", sceneOutcome.Result.Warnings), "Export Scene Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);

                textureNames = sceneOutcome.Result.TextureNames;
                return true;
            },
            confirmExportTextures: () =>
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Do you also wish to export textures?", "Export Textures", MessageBoxButtons.YesNo) == DialogResult.Yes,
            exportTexturesAsync: async ct =>
            {
                var archivesSnapshot = ArchiveEditors.Where(ae => ae.archive != null).Select(ae => ae.archive).ToList();
                TextureArchiveReferenceSnapshot archiveTextures = TextureConverter.CaptureArchiveTextureReferences(archivesSnapshot);

                ArchiveIoOutcome<IReadOnlyList<string>> textureOutcome = await ioCoordinator.RunAsync(
                    "Export Scene Textures",
                    (progress, token) =>
                    {
                        TexturePngExportSnapshot textureSnapshot = TextureConverter.CapturePngExportSnapshot(archiveTextures, textureNames, token);
                        TextureConverter.ExportTexturesAsPng(textureSnapshot, outputFolder, progress, token);
                        return Task.FromResult(textureSnapshot.Warnings);
                    },
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate("Exporting scene textures..."),
                    cancellationToken: ct);

                if (textureOutcome.Error != null && !IsDisposed && !Disposing)
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error exporting textures: {textureOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                else if (textureOutcome.Succeeded && textureOutcome.Result is { Count: > 0 } && !IsDisposed && !Disposing)
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), string.Join("\n", textureOutcome.Result), "Export Texture Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);

                return textureOutcome.Succeeded;
            },
            isUiDisposed: () => IsDisposed || Disposing,
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error exporting scene: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private void archiveComparerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var comparer = new ArchiveComparerForm(Program.ArchiveManager);
        comparer.ShowDialog(ModalOwnerResolver.Resolve(this));
    }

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

    internal static bool IsOsInvocationException(Exception ex) =>
        OsActionHelper.IsOsInvocationException(ex);

    internal static bool TryRunOsAction(Action action, Action<Exception> onError = null) =>
        OsActionHelper.TryRunOsAction(action, onError);

    private void ensureAssociationsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (DialogResult.OK == MessageBox.Show(
            ModalOwnerResolver.Resolve(this),
            "Will set Industrial Park as default application for HIP, HOP and BNR (GameCube banner) file formats on registry.",
            "Associate HIP/HOP files",
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Information))
        {
            TryRunOsAction(
                () => FileAssociations.FileAssociations.EnsureAssociationsSet(),
                ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Failed to set file associations:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }
    }

    private void setDolphinPathToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var openFile = new OpenFileDialog()
        {
            Filter = "Executables|*.exe",
            Title = "Please select your Dolphin executable or a shortcut"
        };

        if (openFile.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
        {
            RemoteControl.DolphinPath = openFile.FileName;
            MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Dolphin path set successfully:\n{RemoteControl.DolphinPath}", "Dolphin path set", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void viewControlsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.ViewControls = ToolWindowPresenter.ShowOrActivateSingleton(Program.ViewControls, () => new ViewControls(), this);
    }

    private void aboutToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.AboutBox = ToolWindowPresenter.ShowOrActivateSingleton(Program.AboutBox, () => new AboutBox(), this);
    }

    private void viewLogToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (loggerBox != null && !loggerBox.IsDisposed && !loggerBox.Disposing)
        {
            loggerSyncCoordinator?.SetVisible(true);
            FlushLoggerBox();
        }
        ToolWindowPresenter.ShowOrActivateExisting(loggerBox, this, restoreIfMinimized: false);
    }

    private void viewUndoBufferToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (undoBox == null || undoBox.IsDisposed)
        {
            undoBox = new ScrollableMessageBox("Undo Buffer", Program.UndoBuffer.ToString(), true);
            if (undoBoxChangedHandler != null)
                Program.UndoBuffer.Changed -= undoBoxChangedHandler;
            undoBoxChangedHandler = OnUndoBufferChanged;
            Program.UndoBuffer.Changed += undoBoxChangedHandler;
        }
        ToolWindowPresenter.ShowOrActivateExisting(undoBox, this, restoreIfMinimized: false);
        undoBox.richTextBox1.Text = Program.UndoBuffer.ToString();
    }

    private void OnUndoBufferChanged()
    {
        if (IsDisposed || Disposing || undoBox == null || undoBox.IsDisposed)
            return;

        string text = Program.UndoBuffer.ToString();
        UiThreadMarshaler.Post(this, () =>
        {
            if (undoBox != null && !undoBox.IsDisposed && !undoBox.Disposing)
                undoBox.richTextBox1.Text = text;
        });
    }

    private void assetIDGeneratorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.AssetIDGenerator = ToolWindowPresenter.ShowOrActivateSingleton(Program.AssetIDGenerator, () => new AssetIDGenerator(), this);
    }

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
                if (!IsDisposed && !Disposing)
                    soakToolStripMenuItem.Enabled = enabled;
            },
            beginProgress: linkedCts =>
            {
                progressBar = new ProgressBar("Soaking archives...", linkedCts);
                progressBar.Show(this);
                return new SoakProgressScope(() =>
                {
                    var current = Interlocked.Exchange(ref progressBar, null);
                    if (current != null)
                    {
                        if (!current.IsDisposed)
                            current.CompleteAndClose();
                        current.Dispose();
                    }
                });
            },
            runSoakAsync: (selectedPaths, ct) =>
            {
                var currentBar = progressBar;
                var progress = new Progress<ArchiveSoakProgress>(report =>
                {
                    if (currentBar == null || currentBar.IsDisposed)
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
                if (!IsDisposed && !Disposing && !IsShutdownRequested)
                {
                    if (soakResultsBox != null && !soakResultsBox.IsDisposed)
                        soakResultsBox.Dispose();
                    soakResultsBox = new ScrollableMessageBox("Soak Results", result);
                    soakResultsBox.Show(this);
                }
            },
            isUiDisposed: () => IsDisposed || Disposing,
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Soak failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private sealed class SoakProgressScope(Action onDispose) : IDisposable
    {
        private Action onDispose = onDispose;

        public void Dispose() => Interlocked.Exchange(ref onDispose, null)?.Invoke();
    }

    private void toolStripStatusLabel1_Click(object sender, EventArgs e)
    {
        viewConfigToolStripMenuItem.PerformClick();
    }

    private void positionToolStripMenuItem_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.Position);

    private void rotationToolStripMenuItem_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.Rotation);

    private void scaleToolStripMenuItem_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.Scale);

    private void positionLocalToolStripMenuItem_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.PositionLocal);

    private void noneToolStripMenuItem_Click(object sender, EventArgs e) => SetGizmoMode(GizmoMode.None);

    private void contextUndoToolStripMenuItem_Click(object sender, EventArgs e) => Program.UndoBuffer.Undo();

    private void contextRedoToolStripMenuItem_Click(object sender, EventArgs e) => Program.UndoBuffer.Redo();

    private void hideToolStripMenuItem_Click(object sender, EventArgs e) => HandleAction(KeyboardAction.HideSelectedAssets);

    private void copyToolStripMenuItem_Click(object sender, EventArgs e) => HandleAction(KeyboardAction.Copy);

    private void pasteToolStripMenuItem_Click(object sender, EventArgs e) => HandleAction(KeyboardAction.Paste);

    private void contextEditToolStripMenuItem_Click(object sender, EventArgs e) => HandleAction(KeyboardAction.OpenInternalEditors);

    private void removeToolStripMenuItem_Click(object sender, EventArgs e) => HandleAction(KeyboardAction.Delete);

    private void connectMarkersToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (markerConnector == null || markerConnector.IsDisposed || markerConnector.Disposing)
            markerConnector = new ConnectMarkers(() => ArchiveEditors.SelectMany(ae => ae.SelectedHosts).Where(h => Archives.EvilHopHostLookups.TryExtractMarkerPosition(h, out _)));

        if (markerConnector.SetupConnectMarkers())
        {
            ToolWindowPresenter.ShowOrActivateExisting(markerConnector, this);
        }
        else
        {
            MessageBox.Show(ModalOwnerResolver.Resolve(this), "You must have exactly 2 markers selected to use Connect Markers.");
            markerConnector.Hide();
        }
    }

    private async void toolStripButtonSaveAllAndRun_Click(object sender, EventArgs e)
    {
        toolStripButtonSaveAllAndRun.Enabled = false;
        try
        {
            // Save asynchronously inside the workspace gate before launching the game outside the gate
            await WorkspaceWorkflowCoordinator.RunSaveAllAndLaunchAsync(
                RunWorkspaceActionAsync,
                isClosingOrShuttingDown: () => IsClosingOrSaving || IsShutdownRequested,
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
                    if (!IsDisposed && !Disposing)
                        MessageBox.Show(ModalOwnerResolver.Resolve(this), "Failed to run game:\nNo Archive Editor containing a stage found.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                },
                isUiDisposed: () => IsDisposed || Disposing,
                onSaveError: ex => MessageBox.Show(
                    ModalOwnerResolver.Resolve(this),
                    $"Failed to save archives before running game: {ex.Message}",
                    "Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error));
        }
        finally
        {
            if (!IsDisposed && !Disposing)
                toolStripButtonSaveAllAndRun.Enabled = true;
        }
    }
}
