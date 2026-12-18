using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Gizmos;
using IndustrialPark.Scripting;
using IndustrialPark.SoundUtility;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class MainForm
{
    private bool isLaunchingGame;

    private async void saveAllOpenHIPsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await SaveAllChangesAsync();
    }

    private async void launchGameToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (isLaunchingGame || IsDisposed || Disposing)
            return;

        var ae = ArchiveEditors.FirstOrDefault(editor => MainFormWorkspaceCoordinator.IsLaunchableStageLevelName(editor.archive?.LevelName));
        if (ae == null)
        {
            MessageBox.Show("Failed to run game:\nNo Archive Editor containing a stage found.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var game = ae.archive.Game;
        var platform = ae.archive.Platform;
        var filePath = ae.GetCurrentFilePath();

        isLaunchingGame = true;
        try
        {
            await Task.Run(() => RemoteControl.RunGameAsync(game, platform, filePath));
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

    private void buildAndRunPS2ISOToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.BuildISO ??= new BuildISO();
        if (!Program.BuildISO.Visible)
            Program.BuildISO.Show(this);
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
        if (ioCoordinator.IsRunning)
            return;

        Assimp.ExportFormatDescription format = null;

        string textureExtension = null;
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
            return;

        using FolderBrowserDialog a = new FolderBrowserDialog();
        if (a.ShowDialog(this) != DialogResult.OK)
            return;

        string outputFolder = a.SelectedPath;
        SceneExportSnapshot sceneSnapshot = Program.Renderer.Assets.CaptureSceneExportSnapshot();
        ArchiveIoOutcome<SceneExportResult> sceneOutcome = await ioCoordinator.RunAsync(
            "Export Scene",
            (progress, ct) => Task.FromResult(
                SceneExportService.ExportScene(sceneSnapshot, outputFolder, format, textureExtension, progress, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Exporting scene..."),
            cancellationToken: formClosingCts.Token);

        if (!sceneOutcome.Executed || sceneOutcome.Canceled || IsDisposed)
            return;

        if (sceneOutcome.Error != null)
        {
            MessageBox.Show($"Error exporting scene: {sceneOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (sceneOutcome.Result.Warnings.Count > 0)
            MessageBox.Show(string.Join("\n\n", sceneOutcome.Result.Warnings), "Export Scene Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        if (MessageBox.Show("Do you also wish to export textures?", "Export Textures", MessageBoxButtons.YesNo) == DialogResult.Yes)
        {
            var archivesSnapshot = ArchiveEditors.Where(ae => ae.archive != null).Select(ae => ae.archive).ToList();
            string[] textureNames = sceneOutcome.Result.TextureNames;
            TexturePngExportSnapshot textureSnapshot = TextureConverter.CapturePngExportSnapshot(archivesSnapshot, textureNames);

            ArchiveIoOutcome<bool> textureOutcome = await ioCoordinator.RunAsync(
                "Export Scene Textures",
                (progress, ct) =>
                {
                    TextureConverter.ExportTexturesAsPng(textureSnapshot, outputFolder, progress, ct);
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate("Exporting scene textures..."),
                cancellationToken: formClosingCts.Token);

            if (textureOutcome.Error != null && !IsDisposed)
                MessageBox.Show($"Error exporting textures: {textureOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else if (textureOutcome.Succeeded && textureSnapshot.Warnings.Count > 0 && !IsDisposed)
                MessageBox.Show(string.Join("\n", textureSnapshot.Warnings), "Export Texture Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void archiveComparerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var comparer = new ArchiveComparerForm(Program.ArchiveManager);
        comparer.ShowDialog();
    }

    private async void CheckForUpdatesNowToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (isCheckingForUpdates)
            return;

        isCheckingForUpdates = true;
        try
        {
            await AutomaticUpdater.CheckForUpdatesNowAsync(this, formClosingCts.Token);
        }
        finally
        {
            isCheckingForUpdates = false;
        }
    }

    private async void downloadOrUpdateEditorFilesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (isCheckingForUpdates)
            return;

        isCheckingForUpdates = true;
        try
        {
            var result = await AutomaticUpdater.CheckForUpdatesOnEditorFilesAsync(true, formClosingCts.Token);
            if (IsDisposed || Disposing || formClosingCts.IsCancellationRequested)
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
        }
        finally
        {
            isCheckingForUpdates = false;
        }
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
            cancellationToken: formClosingCts.Token,
            onSuccess: () => MessageBox.Show("Downloaded vgmstream successfully.", "vgmstream", MessageBoxButtons.OK, MessageBoxIcon.Information),
            onError: ex => MessageBox.Show($"Failed to download vgmstream:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private void ensureAssociationsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (DialogResult.OK == MessageBox.Show(
            "Will set Industrial Park as default application for HIP, HOP and BNR (GameCube banner) file formats on registry.",
            "Associate HIP/HOP files",
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Information))
            FileAssociations.FileAssociations.EnsureAssociationsSet();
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
        if (Program.ViewControls.WindowState == FormWindowState.Minimized)
            Program.ViewControls.WindowState = FormWindowState.Normal;

        if (!Program.ViewControls.Visible)
            Program.ViewControls.Show(this);
        Program.ViewControls.Activate();
    }

    private void aboutToolStripMenuItem_Click(object sender, EventArgs e)
    {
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
        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(() =>
                {
                    if (!IsDisposed && !Disposing && undoBox != null && !undoBox.IsDisposed)
                        undoBox.richTextBox1.Text = text;
                });
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            return;
        }

        undoBox.richTextBox1.Text = text;
    }

    private void assetIDGeneratorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.AssetIDGenerator ??= new AssetIDGenerator();
        if (!Program.AssetIDGenerator.Visible)
            Program.AssetIDGenerator.Show(this);
    }

    private async void soakToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var openFolder = new FolderBrowserDialog() { Multiselect = true };
        if (openFolder.ShowDialog() != DialogResult.OK)
            return;

        string[] selectedPaths = openFolder.SelectedPaths;
        soakToolStripMenuItem.Enabled = false;
        using var progressBar = new ProgressBar("Soaking archives...");
        progressBar.Show(this);

        var progress = new Progress<ArchiveSoakProgress>(report =>
        {
            if (progressBar.IsDisposed)
                return;

            if (report.Completed == 0)
            {
                if (report.Total > 0)
                    progressBar.SetProgressBar(0, report.Total, 1);
            }
            else if (report.Total > 0)
            {
                progressBar.PerformStep(report.Message);
            }
        });

        Func<GameVersion?> selectGame = () => UiThreadMarshaler.InvokeOrDefault(this, ChooseGame.GetGame, formClosingCts.Token);
        Func<Platform?> selectPlatform = () => UiThreadMarshaler.InvokeOrDefault(this, ChoosePlatformDialog.GetPlatform, formClosingCts.Token);

        try
        {
            string result = await Task.Run(() => ArchiveSoak.Run(progress, selectedPaths, selectGame, selectPlatform, formClosingCts.Token));
            if (!progressBar.IsDisposed)
                progressBar.Close();
            if (!IsDisposed && !Disposing && !formClosingCts.IsCancellationRequested)
            {
                if (soakResultsBox != null && !soakResultsBox.IsDisposed)
                    soakResultsBox.Dispose();
                soakResultsBox = new ScrollableMessageBox("Soak Results", result);
                soakResultsBox.Show(this);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
                MessageBox.Show($"Soak failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (!progressBar.IsDisposed)
                progressBar.Close();
            if (!IsDisposed && !Disposing)
                soakToolStripMenuItem.Enabled = true;
        }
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
        if (markerConnector.SetupConnectMarkers())
        {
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
            // Save asynchronously before launching the game so all files are written first without blocking the UI
            foreach (var ae in ArchiveEditors.ToList())
            {
                if (IsDisposed || Disposing || formClosingCts.IsCancellationRequested)
                    return;

                if (ae.UnsavedChanges && !await ae.SaveAsync(formClosingCts.Token))
                {
                    if (!IsDisposed && !Disposing)
                        MessageBox.Show($"{Path.GetFileName(ae.GetCurrentFilePath())} was not saved, so the game was not started.",
                            "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            if (!IsDisposed && !Disposing)
                launchGameToolStripMenuItem_Click(sender, e);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
                MessageBox.Show($"Failed to save archives before running game: {ex.Message}",
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (!IsDisposed && !Disposing)
                toolStripButtonSaveAllAndRun.Enabled = true;
        }
    }
}
