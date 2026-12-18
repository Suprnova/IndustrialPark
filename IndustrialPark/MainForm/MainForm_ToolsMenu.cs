using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Gizmos;
using IndustrialPark.Scripting;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class MainForm
{
    private bool isLaunchingGame;

    private async void saveAllOpenHIPsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await lifecycleCoordinator.RunWorkspaceActionAsync(
            async ct => await SaveAllChangesAsync(ct),
            isUiDisposed: () => IsDisposed || Disposing,
            onError: ex => MessageBox.Show($"Error saving archives: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private StageLaunchTarget? TryCaptureLaunchableStageTarget()
    {
        var ae = ArchiveEditors.FirstOrDefault(editor => MainFormWorkspaceCoordinator.IsLaunchableStageLevelName(editor.archive?.LevelName));
        if (ae?.archive == null)
            return null;

        return new StageLaunchTarget(
            ae.archive.Game,
            ae.archive.Platform,
            ae.GetCurrentFilePath());
    }

    private async Task LaunchGameAsync(StageLaunchTarget target, CancellationToken cancellationToken)
    {
        if (isLaunchingGame || IsDisposed || Disposing || IsClosingOrSaving || IsShutdownRequested)
            return;

        isLaunchingGame = true;
        try
        {
            await Task.Run(() => RemoteControl.RunGameAsync(target.Game, target.Platform, target.FilePath, cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
                MessageBox.Show("Failed to run game:\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            isLaunchingGame = false;
        }
    }

    private async void launchGameToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (isLaunchingGame || IsDisposed || Disposing || IsClosingOrSaving || IsShutdownRequested)
            return;

        StageLaunchTarget? target = TryCaptureLaunchableStageTarget();
        if (!target.HasValue)
        {
            MessageBox.Show("Failed to run game:\nNo Archive Editor containing a stage found.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        await LaunchGameAsync(target.Value, GetShutdownToken());
    }

    private void buildAndRunPS2ISOToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (Program.BuildISO == null || Program.BuildISO.IsDisposed || Program.BuildISO.Disposing)
            Program.BuildISO = new BuildISO();

        if (Program.BuildISO.WindowState == FormWindowState.Minimized)
            Program.BuildISO.WindowState = FormWindowState.Normal;

        if (!Program.BuildISO.Visible)
            Program.BuildISO.Show(this);

        Program.BuildISO.Activate();
    }

    private void createGameCubeBannerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var bannerCreator = new CreateGameCubeBanner();
        bannerCreator.Show(this);
    }

    private void scriptEditorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        new ScriptEditorForm().Show(this);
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
                    (ok, format, textureExtension) = Models.ChooseTarget.GetTarget();

                    if (!ok)
                    {
                        format = null;
                        break;
                    }

                    if (format == null || textureExtension == null)
                        MessageBox.Show("Unsupported format for exporting scene");
                }

                if (format == null)
                    return false;

                using FolderBrowserDialog a = new FolderBrowserDialog();
                if (a.ShowDialog(this) != DialogResult.OK)
                    return false;

                outputFolder = a.SelectedPath;
                return true;
            },
            exportSceneAsync: async ct =>
            {
                SceneExportSnapshot sceneSnapshot = Program.Renderer.Assets.CaptureSceneExportSnapshot();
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
                    MessageBox.Show($"Error exporting scene: {sceneOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }

                if (sceneOutcome.Result.Warnings.Count > 0)
                    MessageBox.Show(string.Join("\n\n", sceneOutcome.Result.Warnings), "Export Scene Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);

                textureNames = sceneOutcome.Result.TextureNames;
                return true;
            },
            confirmExportTextures: () =>
                MessageBox.Show("Do you also wish to export textures?", "Export Textures", MessageBoxButtons.YesNo) == DialogResult.Yes,
            exportTexturesAsync: async ct =>
            {
                var archivesSnapshot = ArchiveEditors.Where(ae => ae.archive != null).Select(ae => ae.archive).ToList();
                TexturePngExportSnapshot textureSnapshot = TextureConverter.CapturePngExportSnapshot(archivesSnapshot, textureNames);

                ArchiveIoOutcome<bool> textureOutcome = await ioCoordinator.RunAsync(
                    "Export Scene Textures",
                    (progress, token) =>
                    {
                        TextureConverter.ExportTexturesAsPng(textureSnapshot, outputFolder, progress, token);
                        return Task.CompletedTask;
                    },
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate("Exporting scene textures..."),
                    cancellationToken: ct);

                if (textureOutcome.Error != null && !IsDisposed && !Disposing)
                    MessageBox.Show($"Error exporting textures: {textureOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                else if (textureOutcome.Succeeded && textureSnapshot.Warnings.Count > 0 && !IsDisposed && !Disposing)
                    MessageBox.Show(string.Join("\n", textureSnapshot.Warnings), "Export Texture Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);

                return textureOutcome.Succeeded;
            },
            isUiDisposed: () => IsDisposed || Disposing,
            onError: ex => MessageBox.Show($"Error exporting scene: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private void archiveComparerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var comparer = new ArchiveComparerForm(Program.ArchiveManager);
        comparer.ShowDialog();
    }

    private async void CheckForUpdatesNowToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunUpdateCheckAsync(
            ct => AutomaticUpdater.CheckForUpdatesNowAsync(this, ct, lifecycleCoordinator),
            onError: ex => MessageBox.Show($"Failed to check for updates: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private async void downloadOrUpdateEditorFilesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunUpdateCheckAsync(
            async ct =>
            {
                var result = await AutomaticUpdater.CheckForUpdatesOnEditorFilesAsync(true, ct);
                if (IsDisposed || Disposing || IsShutdownRequested)
                    return;

                switch (result)
                {
                    case UpdateStatus.AlreadyUpToDate:
                        MessageBox.Show("Editor files are already up to date.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        break;
                    case UpdateStatus.Error:
                        MessageBox.Show("Failed to download or update editor files.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        break;
                }
            },
            onError: ex => MessageBox.Show($"Failed to download or update editor files: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private async void downloadVgmstreamToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var coordinator = WinFormsAsyncProgress.CreateCoordinator(
            this,
            setEnabled: enabled => downloadVgmstreamToolStripMenuItem.Enabled = enabled);

        await coordinator.RunAsync(
            "Downloading vgmstream",
            async (p, ct) => await SoundUtility_vgmstream.DownloadVgmstreamAsync(p, ct).ConfigureAwait(false),
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Downloading vgmstream..."),
            cancellationToken: GetShutdownToken(),
            onSuccess: () => MessageBox.Show("Downloaded vgmstream successfully.", "vgmstream", MessageBoxButtons.OK, MessageBoxIcon.Information),
            onError: ex => MessageBox.Show($"Failed to download vgmstream:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    internal static bool IsOsInvocationException(Exception ex) =>
        ex is UnauthorizedAccessException
            or SecurityException
            or Win32Exception
            or IOException;

    internal static bool TryRunOsAction(Action action, Action<Exception> onError = null)
    {
        if (action == null)
            return false;

        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (IsOsInvocationException(ex))
        {
            onError?.Invoke(ex);
            return false;
        }
    }

    private void ensureAssociationsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (DialogResult.OK == MessageBox.Show(
            "Will set Industrial Park as default application for HIP, HOP and BNR (GameCube banner) file formats on registry.",
            "Associate HIP/HOP files",
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Information))
        {
            TryRunOsAction(
                () => FileAssociations.FileAssociations.EnsureAssociationsSet(),
                ex => MessageBox.Show($"Failed to set file associations:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }
    }

    private void setDolphinPathToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var openFile = new OpenFileDialog()
        {
            Filter = "Executables|*.exe",
            Title = "Please select your Dolphin executable or a shortcut"
        };

        if (openFile.ShowDialog() == DialogResult.OK)
        {
            RemoteControl.DolphinPath = openFile.FileName;
            MessageBox.Show($"Dolphin path set successfully:\n{RemoteControl.DolphinPath}", "Dolphin path set", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void viewControlsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (Program.ViewControls == null || Program.ViewControls.IsDisposed || Program.ViewControls.Disposing)
            Program.ViewControls = new ViewControls();

        if (Program.ViewControls.WindowState == FormWindowState.Minimized)
            Program.ViewControls.WindowState = FormWindowState.Normal;

        if (!Program.ViewControls.Visible)
            Program.ViewControls.Show(this);
        Program.ViewControls.Activate();
    }

    private void aboutToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (Program.AboutBox == null || Program.AboutBox.IsDisposed || Program.AboutBox.Disposing)
            Program.AboutBox = new AboutBox();

        if (Program.AboutBox.WindowState == FormWindowState.Minimized)
            Program.AboutBox.WindowState = FormWindowState.Normal;

        if (!Program.AboutBox.Visible)
            Program.AboutBox.Show(this);
        Program.AboutBox.Activate();
    }

    private void viewLogToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (loggerBox == null || loggerBox.IsDisposed)
            return;

        if (!loggerBox.Visible)
            loggerBox.Show(this);
        loggerBox.Activate();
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
        if (!undoBox.Visible)
            undoBox.Show(this);
        undoBox.Activate();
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
        if (Program.AssetIDGenerator == null || Program.AssetIDGenerator.IsDisposed || Program.AssetIDGenerator.Disposing)
            Program.AssetIDGenerator = new AssetIDGenerator();

        if (Program.AssetIDGenerator.WindowState == FormWindowState.Minimized)
            Program.AssetIDGenerator.WindowState = FormWindowState.Normal;

        if (!Program.AssetIDGenerator.Visible)
            Program.AssetIDGenerator.Show(this);
        Program.AssetIDGenerator.Activate();
    }

    private async void soakToolStripMenuItem_Click(object sender, EventArgs e)
    {
        ProgressBar progressBar = null;

        await WorkspaceWorkflowCoordinator.RunArchiveSoakAsync(
            lifecycleCoordinator,
            selectPaths: () =>
            {
                using var openFolder = new FolderBrowserDialog() { Multiselect = true };
                return openFolder.ShowDialog() == DialogResult.OK ? openFolder.SelectedPaths : null;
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
                            current.Close();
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
                    candidates => UiThreadMarshaler.InvokeOrDefault(this, () => ChooseGame.GetGame(candidates), ct);
                Func<Platform?> selectPlatform = () => UiThreadMarshaler.InvokeOrDefault(this, ChoosePlatformDialog.GetPlatform, ct);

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
            onError: ex => MessageBox.Show($"Soak failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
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

    private void userTemplateToolStripMenuItem_Click(object sender, EventArgs e) => UpdateUserTemplateComboBox();

    private void toolStripComboBoxUserTemplate_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (toolStripComboBoxUserTemplate.SelectedIndex != -1)
        {
            UnselectTemplateButtons();
            CurrentAssetTemplate = AssetTemplate.User_Template;
            CurrentUserTemplate = toolStripComboBoxUserTemplate.SelectedItem.ToString();
            toolStripStatusLabelTemplate.Text = $"Template: {toolStripComboBoxUserTemplate.SelectedItem} (User)";
        }
    }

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
            if (markerConnector.WindowState == FormWindowState.Minimized)
                markerConnector.WindowState = FormWindowState.Normal;

            if (!markerConnector.Visible)
                markerConnector.Show(this);
            markerConnector.Activate();
        }
        else
        {
            MessageBox.Show("You must have exactly 2 markers selected to use Connect Markers.");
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
                    $"{Path.GetFileName(ae.GetCurrentFilePath())} was not saved, so the game was not started.",
                    "Warning",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning),
                captureLaunchTarget: TryCaptureLaunchableStageTarget,
                launchGameAsync: target => LaunchGameAsync(target, GetShutdownToken()),
                onNoStageFound: () =>
                {
                    if (!IsDisposed && !Disposing)
                        MessageBox.Show("Failed to run game:\nNo Archive Editor containing a stage found.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                },
                isUiDisposed: () => IsDisposed || Disposing,
                onSaveError: ex => MessageBox.Show(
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
