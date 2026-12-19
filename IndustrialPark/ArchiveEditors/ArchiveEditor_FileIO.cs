using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    private static readonly HashSet<ErrorReason> errorsToIgnore = [ErrorReason.NoError, ErrorReason.NoData, ErrorReason.SkipBuildTesting];

    private async void newToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || !CanContinueAsyncOperation())
            return;

        try
        {
            if (UnsavedChanges)
            {
                DialogResult result = MessageBox.Show("You have unsaved changes. Do you wish to save them before closing?", "Warning", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

                if (result == DialogResult.Cancel)
                    return;
                if (result == DialogResult.Yes && !await SaveAsync())
                    return;
            }

            if (!CanContinueAsyncOperation())
                return;

            var getNewArchive = NewArchive.GetNewArchive();

            if (!CanContinueAsyncOperation())
                return;

            if (getNewArchive.HasValue)
            {
                DisposeArchive(true);

                archive = new Archive(
                    getNewArchive.Value.platform,
                    getNewArchive.Value.game,
                    getNewArchive.Value.fileDate,
                    getNewArchive.Value.dateString,
                    getNewArchive.Value.autoLayers,
                    getNewArchive.Value.addDefaultAssets,
                    host: WinFormsArchiveHost.Instance
                );

                historyManager?.Dispose();
                historyManager = new AssetHistoryManager(archive);
                foreach (var (assetID, data) in archive.Hosts.Select(h => (h.AssetID, h.ToAssetRecord(archive.Game, archive.Platform).Data)))
                    historyManager.AddAsset(assetID, data);

                ArchiveSubscriptions();
                SetMenuItemsEnabled();
                SetAutoLayers();
                ResetEditorMetadata();
            }
        }
        catch (Exception ex)
        {
            Program.Logger?.Log(this, $"Unexpected error creating new archive: {ex.Message}", true);
            if (CanContinueAsyncOperation())
                MessageBox.Show($"Error creating new archive: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool CanContinueAsyncOperation(bool requireArchive = false) =>
        ArchiveEditorAsyncGuard.CanContinue(
            IsDisposed,
            Disposing,
            teardownCoordinator?.IsClosing ?? false,
            requireArchive,
            archive);

    private bool CanContinueAsyncOperation(Archive expectedArchive) =>
        ArchiveEditorAsyncGuard.CanContinue(
            IsDisposed,
            Disposing,
            teardownCoordinator?.IsClosing ?? false,
            requireArchive: true,
            archive: archive,
            expectedArchive: expectedArchive);

    private bool TryPromptWithArchiveGuard<TResult>(
        Func<Archive, (bool Confirmed, TResult Value)> showDialog,
        out Archive targetArchive,
        out TResult dialogResult) =>
        ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => asyncOperationHost.IsRunning,
            isDisposed: () => IsDisposed,
            isDisposing: () => Disposing,
            isClosing: () => teardownCoordinator?.IsClosing ?? false,
            getCurrentArchive: () => archive,
            showDialog: showDialog,
            out targetArchive,
            out dialogResult);

    private bool TryPromptWithArchiveGuard<TResult>(
        Func<Archive, (bool Confirmed, TResult Value)> showDialog,
        Func<Archive, TResult, bool> confirmStep,
        out Archive targetArchive,
        out TResult dialogResult) =>
        ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => asyncOperationHost.IsRunning,
            isDisposed: () => IsDisposed,
            isDisposing: () => Disposing,
            isClosing: () => teardownCoordinator?.IsClosing ?? false,
            getCurrentArchive: () => archive,
            showDialog: showDialog,
            confirmStep: confirmStep,
            out targetArchive,
            out dialogResult);

    private async void openToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Open Archive", async () =>
        {
            if (UnsavedChanges)
            {
                DialogResult result = MessageBox.Show("You have unsaved changes. Do you wish to save them before closing?", "Warning", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

                if (result == DialogResult.Cancel)
                    return;
                if (result == DialogResult.Yes && !await SaveAsync())
                    return;
            }

            if (!CanContinueAsyncOperation())
                return;

            using OpenFileDialog openFile = new OpenFileDialog()
            {
                Filter = "HIP/HOP Files|*.hip;*.hop",
                Title = "Please choose a HIP or HOP file"
            };
            if (openFile.ShowDialog(this) == DialogResult.OK)
            {
                if (!CanContinueAsyncOperation())
                    return;

                bool shouldOpenFile = true;

                foreach (var archiveEditor in Program.ArchiveEditors)
                {
                    if (Path.GetFileName(archiveEditor.GetCurrentFilePath()) ==
                        Path.GetFileName(openFile.FileName))
                    {
                        var result = MessageBox.Show(
                                        $"A file named {Path.GetFileName(openFile.FileName)} is already open. Would you still like to open it?",
                                        "Duplicate file detected",
                                        MessageBoxButtons.YesNo,
                                        MessageBoxIcon.Warning);

                        if (!CanContinueAsyncOperation())
                            return;

                        if (result != DialogResult.Yes)
                            shouldOpenFile = false;
                    }
                }

                if (shouldOpenFile)
                    await OpenFileAsync(openFile.FileName);
                if (CanContinueAsyncOperation())
                    _updateFilesizeStatusBarItem();
            }
        });
    }

    private Task<bool> SaveArchiveAsGuardedAsync() =>
        ArchiveEditorShortcutRouter.ExecuteGuardedSaveAsync(
            canContinue: () => CanContinueAsyncOperation(requireArchive: true),
            isIoRunning: () => asyncOperationHost.IsRunning,
            saveAsync: () => SaveAsAsync(),
            onError: ex => Program.Logger?.Log(this, $"Unexpected error saving archive: {ex.Message}", true));

    private async void saveToolStripMenuItem_Click(object sender, EventArgs e) => await SaveArchiveFromShortcutAsync();

    private async void saveAsToolStripMenuItem_Click(object sender, EventArgs e) => await SaveArchiveAsGuardedAsync();

    private async void closeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Close Archive", async () =>
        {
            if (UnsavedChanges)
            {
                DialogResult result = MessageBox.Show("You have unsaved changes. Do you wish to save them before closing?", "Warning", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

                if (result == DialogResult.Cancel)
                    return;
                if (result == DialogResult.Yes && !await SaveAsync())
                    return;
            }

            if (!CanContinueAsyncOperation())
                return;

            await CloseArchiveEditorAsync();
            if (Program.MainForm != null && !Program.MainForm.IsDisposed)
                Program.MainForm.Activate();
        });
    }

    public async Task<bool> OpenFileAsync(
        string fileName,
        Platform? knownPlatform = null,
        bool notifyEditorUpdate = true,
        bool showErrorDialog = true,
        CancellationToken cancellationToken = default)
    {
        if (asyncOperationHost.IsRunning || !CanContinueAsyncOperation())
            return false;

        DisposeArchive(true);
        var pauseScope = Program.Renderer?.Assets.BeginPauseMatrixRecalculation();

        try
        {
            string displayName = Path.GetFileName(fileName);
            AsyncOperationOutcome<ArchiveOpenResult> outcome = await asyncOperationHost.RunWithProgressAsync(
                "Opening " + displayName,
                (progress, ct) =>
                {
                    var progressAdapter = ArchiveIoCoordinator.CreateProgressBarAdapter(progress, ct, displayName);
                    var result = Archive.Open(fileName, new ArchiveOpenOptions
                    {
                        Subscriptions = false,
                        PreDecodeTextures = true,
                        KnownPlatform = knownPlatform,
                        ResolveUnknownGame = candidates => InvokeOnUiThread(() => ChooseGame.GetGame(candidates)),
                        ResolveUnknownPlatform = () => InvokeOnUiThread(ChoosePlatformDialog.GetPlatform),
                        ProgressBar = progressAdapter,
                        Host = WinFormsArchiveHost.Instance
                    });
                    return Task.FromResult(result);
                },
                cancellable: false,
                initialProgress: OperationProgress.Indeterminate($"Opening {displayName}..."),
                cancellationToken: cancellationToken);

            if (!outcome.Executed || outcome.Canceled)
            {
                outcome.Result?.PreDecodedTextures?.ReleaseBuffers();
                outcome.Result?.Archive?.Dispose();
                return false;
            }

            if (outcome.Error != null)
            {
                outcome.Result?.PreDecodedTextures?.ReleaseBuffers();
                outcome.Result?.Archive?.Dispose();
                if (showErrorDialog && CanContinueAsyncOperation())
                    MessageBox.Show($"There was an error opening the archive: {outcome.Error.Message}");
                return false;
            }

            if (!CanContinueAsyncOperation())
            {
                outcome.Result?.PreDecodedTextures?.ReleaseBuffers();
                outcome.Result?.Archive?.Dispose();
                return false;
            }

            ApplyOpenResult(fileName, outcome.Result);
            return true;
        }
        finally
        {
            pauseScope?.Dispose();
            if (notifyEditorUpdate && CanContinueAsyncOperation())
                OnEditorUpdate(EditorUpdateKind.All);
        }
    }

    private void ApplyOpenResult(string fileName, ArchiveOpenResult openResult)
    {
        if (openResult.VersionMismatchWarning is { } mismatch)
            MessageBox.Show($"Expected: {mismatch.ExpectedVersion}\nGot: {mismatch.ActualVersion}\nAdditional data will be skipped", "Newer HIPB version detected", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        archive = openResult.Archive;
        archive.AttachSubscriptionsAndDisplay(openResult.PreDecodedTextures);

        var textureErrors = openResult.PreDecodedTextures?.Errors;
        if (textureErrors is { Count: > 0 })
        {
            string message = textureErrors.Count == 1
                ? textureErrors[0].Message
                : $"{textureErrors.Count} texture(s) could not be added to texture display:\n{string.Join("\n", textureErrors.Select(e => e.Message))}";
            archive.Host.Prompts.ShowMessage(message, "Texture Display Error", ArchivePromptIcon.Warning);
        }

        var errors = openResult.Errors.Where(e => !errorsToIgnore.Contains(e.reason)).ToList();

        if (errors.Count != 0)
            Program.Logger?.Log(this,
                $"{errors.Count} asset(s) could not be fully interpreted. You can still edit the archive; these assets use a generic editor for binary data instead of a dedicated property editor.\n{string.Join("\n", errors)}",
                true);

        historyManager?.Dispose();
        historyManager = new AssetHistoryManager(archive);
        foreach (var (assetID, data) in openResult.InitialAssetBytes)
            historyManager.AddAsset(assetID, data);

        ArchiveSubscriptions();

        UpdateFilePathStatus();
        Text = Path.GetFileName(fileName);

        SetMenuItemsEnabled();
        SetAutoLayers();
        SelectFirstLayer();
        _updateFilesizeStatusBarItem();

        Program.MainForm.SetToolStripItemName(this, Text);
        Program.MainForm.SetRecentOpenedArchives(fileName);
    }

    public async Task<bool> SaveAsync(CancellationToken cancellationToken = default)
    {
        if (asyncOperationHost.IsRunning || !CanContinueAsyncOperation(requireArchive: true))
            return false;

        Archive targetArchive = archive;
        SoundUtility_vgmstream.StopSound();

        if (targetArchive.CurrentFilePath == null)
            return await SaveAsAsync(cancellationToken);

        if (!await SaveArchiveAsync(cancellationToken: cancellationToken))
            return false;

        if (CanContinueAsyncOperation(targetArchive))
        {
            UnsavedChanges = false;
            _updateFilesizeStatusBarItem();
        }

        return true;
    }

    private async Task<bool> SaveAsAsync(CancellationToken cancellationToken = default)
    {
        if (!TryPromptWithArchiveGuard(
                currentArchive =>
                {
                    using SaveFileDialog saveFileDialog = new SaveFileDialog()
                    {
                        FileName = currentArchive.CurrentFilePath,
                        Filter = "HIP/HOP Files|*.hip;*.hop",
                        Title = "Please choose a HIP or HOP file to save as"
                    };
                    return saveFileDialog.ShowDialog(this) == DialogResult.OK
                        ? (true, saveFileDialog.FileName)
                        : (false, (string)null);
                },
                out Archive targetArchive,
                out string fileName))
            return false;

        if (!await SaveArchiveAsync(fileName, cancellationToken))
            return false;

        if (CanContinueAsyncOperation(targetArchive))
            ApplySaveAsUiUpdate(fileName);
        return true;
    }

    private void ApplySaveAsUiUpdate(string fileName)
    {
        UnsavedChanges = false;
        Text = Path.GetFileName(fileName);
        Program.MainForm.SetToolStripItemName(this, Text);
        Program.MainForm.SetRecentOpenedArchives(fileName);
        UpdateFilePathStatus();
        _updateFilesizeStatusBarItem();
    }

    private bool TryResolveSaveTargetAndBackup(string path, out string target, out bool createBackup)
    {
        target = null;
        createBackup = false;

        if (!CanContinueAsyncOperation(requireArchive: true))
            return false;

        Archive targetArchive = archive;
        target = path ?? targetArchive.CurrentFilePath;
        bool? shouldCreateBackup = CreateBackupWhenSaving;
        if (!File.Exists(target))
            shouldCreateBackup ??= false;

        if (!shouldCreateBackup.HasValue)
        {
            string localFileName = Path.GetFileName(target);
            var result = System.Windows.Forms.MessageBox.Show(this,
                $"Saving {localFileName}.\nWould you like to create a backup as {localFileName}.bak?\nYou can change the default behavior in Options.",
                "Create Backup", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
            if (!CanContinueAsyncOperation(targetArchive))
                return false;
            if (result != DialogResult.Yes && result != DialogResult.No)
                return false;
            shouldCreateBackup = result == DialogResult.Yes;
        }

        createBackup = shouldCreateBackup.Value;
        return true;
    }

    private async Task<bool> SaveArchiveAsync(string path = null, CancellationToken cancellationToken = default)
    {
        if (!TryResolveSaveTargetAndBackup(path, out string target, out bool createBackup))
            return false;

        Archive targetArchive = archive;
        if (!CanContinueAsyncOperation(targetArchive))
            return false;

        ArchiveSaveSnapshot saveSnapshot;
        try
        {
            saveSnapshot = targetArchive.CaptureSaveSnapshot(target, createBackup);
        }
        catch (Exception ex)
        {
            if (CanContinueAsyncOperation(targetArchive))
                MessageBox.Show($"Error saving archive: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        string fileName = Path.GetFileName(target);
        AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
            $"Saving {fileName}",
            (_, _) =>
            {
                Archive.WriteSaveSnapshot(saveSnapshot);
                return Task.CompletedTask;
            },
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate($"Saving {fileName}..."),
            cancellationToken: cancellationToken);

        if (outcome.Error != null)
        {
            if (CanContinueAsyncOperation(targetArchive))
                MessageBox.Show($"Error saving archive: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        if (outcome.Succeeded && CanContinueAsyncOperation(targetArchive))
            targetArchive.ApplySavedSnapshot(saveSnapshot);

        return outcome.Succeeded;
    }

    public void DisposeArchive(bool showProgressBar = false)
    {
        if (!IsDisposed && !Disposing)
            findAssetDebounceTimer?.Stop();
        CancelPendingSelectionUpdate();
        Interlocked.Increment(ref filesizeUpdateGeneration);

        var archiveToDispose = archive;
        if (archiveToDispose == null)
            return;

        var textureManager = Program.TextureManager;
        bool canShowProgressBar = showProgressBar && !IsDisposed && !Disposing;
        disposalCoordinator.Dispose(new ArchiveDisposalContext
        {
            ShowProgressBar = canShowProgressBar,
            AssetCount = archiveToDispose.AssetCount,
            CreateProgress = () => new WinFormsArchiveDisposalProgress(this, "Closing Archive"),
            SubscribeToAssetRemoved = onAssetRemoved =>
                archiveToDispose.Subscriber.SubscribeToAssetRemoved((_, _) => onAssetRemoved()),
            BeforeDispose = () =>
            {
                refreshCoordinator.ClearPending();
                autocompleteTracker.Clear();
                ResetSearchFilterState();
                if (!IsDisposed && !Disposing && textBoxFindAsset != null && !textBoxFindAsset.IsDisposed)
                    textBoxFindAsset.AutoCompleteCustomSource.Clear();
                ClearHostPropertySubscriptions(hostPropertySubscriptions);
                Program.UndoBuffer?.RemoveActionsOfArchive(this);
            },
            BeginTextureUpdates = textureManager != null ? textureManager.BeginTextureUpdates : null,
            DisposeArchive = () => archiveToDispose.Dispose(),
            EndTextureUpdates = textureManager != null ? textureManager.EndTextureUpdates : null,
            AfterDisposeCleanup = () =>
            {
                archive = null;
                historyManager?.Dispose();
                historyManager = null;
                if (!IsDisposed && !Disposing)
                    ResetUiToEmptyState();
                Program.ArchiveManager?.NotifyAssetReferencesChanged();
            }
        });
    }

    private ArchiveEditorMetadataResetContext CreateMetadataResetContext() =>
        new()
        {
            IsUiDisposed = IsDisposed || Disposing,
            SetTitle = title => Text = title,
            SetMainFormToolStripItemName = title => Program.MainForm?.SetToolStripItemName(this, title),
            SetUnsavedChanges = unsaved => UnsavedChanges = unsaved,
            UpdateFilePathStatus = UpdateFilePathStatus,
            SetFileSizeStatus = text => toolStripStatusLabelFileSize.Text = text,
            RefreshToolbarState = () => ToolbarStateChanged?.Invoke(this),
            RefreshVisibilityButtons = SetupAssetVisibilityButtons
        };

    private void ResetEditorMetadata() =>
        ArchiveEditorEmptyStateCoordinator.ApplyMetadataReset(CreateMetadataResetContext());

    private void ResetUiToEmptyState()
    {
        ArchiveEditorEmptyStateCoordinator.ResetToEmptyState(new ArchiveEditorEmptyStateResetContext
        {
            IsUiDisposed = IsDisposed || Disposing,
            CancelPendingSelectionUpdate = CancelPendingSelectionUpdate,
            RunInUiMutation = action =>
            {
                using (BeginUiMutation())
                    action();
            },
            ClearAssetList = () =>
            {
                listViewAssets.BeginUpdate();
                try
                {
                    listViewAssets.ListViewItemSorter = null;
                    listViewAssets.Items.Clear();
                }
                finally
                {
                    listViewAssets.EndUpdate();
                }

                listViewItemsByAssetId.Clear();
            },
            ClearLayerControls = () =>
            {
                comboBoxLayers.Items.Clear();
                comboBoxLayers.SelectedIndex = -1;
                comboBoxLayers.Text = string.Empty;

                comboBoxLayerTypes.Items.Clear();
                comboBoxLayerTypes.SelectedIndex = -1;
                comboBoxLayerTypes.Text = string.Empty;
            },
            ClearAssetTypeFilter = () =>
            {
                comboBoxAssetTypes.Items.Clear();
                comboBoxAssetTypes.SelectedIndex = -1;
                comboBoxAssetTypes.Text = string.Empty;
                curSelectedType = null;
            },
            ClearSelection = () => selectionManager.UnselectAll(),
            ClearSearchState = () => ResetSearchFilterState(),
            SetSelectionCountStatus = label => toolStripStatusLabelSelectionCount.Text = label,
            ClearTargetFocus = SetTargetedOff,
            DisableMenuItems = SetMenuItemsEnabled,
            MetadataReset = CreateMetadataResetContext()
        });
    }

    private sealed class WinFormsArchiveDisposalProgress(IWin32Window owner, string title) : IArchiveDisposalProgress
    {
        private readonly ProgressBar progressBar = new(title);

        public void Initialize(int totalSteps) => progressBar.SetProgressBar(0, totalSteps, 1);
        public void Show() => progressBar.Show(owner);
        public void PerformStep() => progressBar.PerformStep();
        public void Close()
        {
            if (!progressBar.IsDisposed)
                progressBar.Close();
        }

        public void Dispose()
        {
            if (!progressBar.IsDisposed)
                progressBar.Dispose();
        }
    }
}
