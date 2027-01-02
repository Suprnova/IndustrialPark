using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.SoundUtility;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    private UnsavedChangesChoice PromptUnsavedChangesDialog() =>
        MapYesNoCancel(MessageBox.Show(
            this,
            "You have unsaved changes. Do you wish to save them before closing?",
            "Warning",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Warning));

    private static UnsavedChangesChoice MapYesNoCancel(DialogResult result) => result switch
    {
        DialogResult.Yes => UnsavedChangesChoice.Save,
        DialogResult.No => UnsavedChangesChoice.Discard,
        _ => UnsavedChangesChoice.Cancel
    };

    private async void newToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("New Archive", () =>
            fileLifecycleCoordinator.NewArchiveAsync(
                hasUnsavedChanges: () => UnsavedChanges,
                promptUnsavedChanges: PromptUnsavedChangesDialog,
                saveAsync: () => SaveAsync(),
                promptNewArchive: () =>
                {
                    var result = NewArchive.GetNewArchive(this);
                    return result.HasValue
                        ? new NewArchiveSpec(result.Value.platform, result.Value.game, result.Value.fileDate, result.Value.dateString, result.Value.autoLayers, result.Value.addDefaultAssets)
                        : null;
                },
                disposeArchive: DisposeArchive,
                createArchive: spec => new Archive(
                    spec.Platform,
                    spec.Game,
                    spec.FileDate,
                    spec.DateString,
                    spec.AutoLayers,
                    spec.AddDefaultAssets,
                    host: WinFormsArchiveHost.Instance),
                initializeNewArchive: created =>
                {
                    historyManager?.Dispose();
                    historyManager = new AssetHistoryManager(created);
                    foreach (var (assetID, data) in created.Hosts.Select(h => (h.AssetID, h.ToAssetRecord(created.Game, created.Platform).Data)))
                        historyManager.AddAsset(assetID, data);

                    ArchiveSubscriptions();
                    SetMenuItemsEnabled();
                    SetAutoLayers();
                    ResetEditorMetadata();
                },
                onError: ex =>
                {
                    Program.Logger?.Log(this, $"Unexpected error creating new archive: {ex.Message}", true);
                    if (CanContinueAsyncOperation())
                        MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error creating new archive: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }));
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

    private async void openToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Open Archive", () =>
            fileLifecycleCoordinator.OpenArchiveFlowAsync(
                hasUnsavedChanges: () => UnsavedChanges,
                promptUnsavedChanges: PromptUnsavedChangesDialog,
                saveAsync: () => SaveAsync(),
                selectFileToOpen: () =>
                {
                    using OpenFileDialog openFile = new OpenFileDialog()
                    {
                        Filter = "HIP/HOP Files|*.hip;*.hop",
                        Title = "Please choose a HIP or HOP file"
                    };
                    return openFile.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK ? openFile.FileName : null;
                },
                getOpenArchiveFilePaths: () => Program.ArchiveEditors.Select(ae => ae.GetCurrentFilePath()),
                confirmDuplicateFile: fileName => MessageBox.Show(
                    this,
                    $"A file named {fileName} is already open. Would you still like to open it?",
                    "Duplicate file detected",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning) == DialogResult.Yes,
                openFileAsync: fileName => OpenFileAsync(fileName),
                updateFilesizeStatus: _updateFilesizeStatusBarItem));
    }

    private Task<bool> SaveArchiveAsGuardedAsync() =>
        ArchiveEditorShortcutRouter.ExecuteGuardedSaveAsync(
            canContinue: () => CanContinueAsyncOperation(requireArchive: true),
            isIoRunning: () => IsBusyOrClosing,
            saveAsync: () => SaveAsAsync(),
            onError: ex => Program.Logger?.Log(this, $"Unexpected error saving archive: {ex.Message}", true));

    private async void saveToolStripMenuItem_Click(object sender, EventArgs e) => await SaveArchiveFromShortcutAsync();

    private async void saveAsToolStripMenuItem_Click(object sender, EventArgs e) => await SaveArchiveAsGuardedAsync();

    private async void closeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Close Archive", () =>
            fileLifecycleCoordinator.CloseArchiveFlowAsync(
                hasUnsavedChanges: () => UnsavedChanges,
                promptUnsavedChanges: PromptUnsavedChangesDialog,
                saveAsync: () => SaveAsync(),
                closeArchiveEditorAsync: () => CloseArchiveEditorAsync(),
                activateMainForm: () =>
                {
                    if (Program.MainForm != null && !Program.MainForm.IsDisposed)
                        Program.MainForm.Activate();
                }));
    }

    public Task<bool> OpenFileAsync(
        string fileName,
        Platform? knownPlatform = null,
        bool notifyEditorUpdate = true,
        bool showErrorDialog = true,
        CancellationToken cancellationToken = default) =>
        fileLifecycleCoordinator.OpenFileAsync(
            new ArchiveOpenFileRequest
            {
                FileName = fileName,
                NotifyEditorUpdate = notifyEditorUpdate,
                ShowErrorDialog = showErrorDialog,
                DisposeArchive = DisposeArchive,
                BeginPauseMatrixRecalculation = () => Program.Renderer?.Assets.BeginPauseMatrixRecalculation(),
                OpenArchive = (path, progress, ct) =>
                {
                    string displayName = Path.GetFileName(path);
                    var progressAdapter = ArchiveIoCoordinator.CreateProgressBarAdapter(progress, ct, displayName);
                    return Archive.Open(path, new ArchiveOpenOptions
                    {
                        Subscriptions = false,
                        PreDecodeTextures = true,
                        KnownPlatform = knownPlatform,
                        ResolveUnknownGame = candidates => InvokeOnUiThread(() =>
                            ArchiveWorkspaceCoordinator.FindSharedGame(
                                Program.ArchiveManager.ArchiveEditors.Where(ae => ae.HasArchive).Select(ae => ae.Game), candidates)
                            ?? ChooseGame.GetGame(candidates, this)),
                        ResolveUnknownPlatform = () => InvokeOnUiThread(() => ChoosePlatformDialog.GetPlatform(this)),
                        ProgressBar = progressAdapter,
                        Host = WinFormsArchiveHost.Instance
                    });
                },
                ApplyOpenResult = ApplyOpenResult,
                ShowOpenError = message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message),
                OnEditorUpdate = OnEditorUpdate,
                ShowVersionMismatchWarning = ShowVersionMismatchWarning,
                ShowTextureDisplayWarning = ShowTextureDisplayWarning
            },
            cancellationToken);

    private void ApplyOpenResult(string fileName, ArchiveOpenResult openResult)
    {
        archive = openResult.Archive;
        archive.AttachSubscriptionsAndDisplay(openResult.PreDecodedTextures);

        var errors = ArchiveFileLifecycleCoordinator.FilterSignificantOpenErrors(openResult.Errors);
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

    private void ShowVersionMismatchWarning(ArchiveVersionMismatch mismatch)
    {
        if (!IsDisposed && !Disposing)
            MessageBox.Show(
                this,
                $"Expected: {mismatch.ExpectedVersion}\nGot: {mismatch.ActualVersion}\nAdditional data will be skipped",
                "Newer HIPB version detected",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
    }

    private void ShowTextureDisplayWarning(string textureErrorMessage)
    {
        if (!IsDisposed && !Disposing)
            MessageBox.Show(
                this,
                textureErrorMessage,
                "Texture Display Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
    }

    public Task<bool> SaveAsync(CancellationToken cancellationToken = default) =>
        fileLifecycleCoordinator.SaveAsync(
            stopSound: SoundUtility_vgmstream.StopSound,
            saveAsAsync: SaveAsAsync,
            saveArchiveAsync: SaveArchiveAsync,
            onSaved: () =>
            {
                UnsavedChanges = false;
                _updateFilesizeStatusBarItem();
            },
            cancellationToken: cancellationToken);

    private Task<bool> SaveAsAsync(CancellationToken cancellationToken = default) =>
        fileLifecycleCoordinator.SaveAsAsync(
            selectSavePath: currentArchive =>
            {
                using SaveFileDialog saveFileDialog = new SaveFileDialog()
                {
                    FileName = currentArchive.CurrentFilePath,
                    Filter = "HIP/HOP Files|*.hip;*.hop",
                    Title = "Please choose a HIP or HOP file to save as"
                };
                return saveFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                    ? (true, saveFileDialog.FileName)
                    : (false, (string)null);
            },
            saveArchiveAsync: SaveArchiveAsync,
            applySaveAsUiUpdate: ApplySaveAsUiUpdate,
            cancellationToken: cancellationToken);

    private void ApplySaveAsUiUpdate(string fileName)
    {
        UnsavedChanges = false;
        Text = Path.GetFileName(fileName);
        Program.MainForm.SetToolStripItemName(this, Text);
        Program.MainForm.SetRecentOpenedArchives(fileName);
        UpdateFilePathStatus();
        _updateFilesizeStatusBarItem();
    }

    private Task<bool> SaveArchiveAsync(string path = null, CancellationToken cancellationToken = default) =>
        fileLifecycleCoordinator.SaveArchiveAsync(
            new ArchiveSaveRequest
            {
                Path = path,
                CreateBackupSetting = CreateBackupWhenSaving,
                FileExists = File.Exists,
                PromptBackupChoice = localFileName => MapYesNoCancel(MessageBox.Show(
                    this,
                    $"Saving {localFileName}.\nWould you like to create a backup as {localFileName}.bak?\nYou can change the default behavior in Options.",
                    "Create Backup",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button3)),
                ShowError = message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
            },
            cancellationToken);

    public void DisposeArchive(bool showProgressBar = false)
    {
        var textureManager = Program.TextureManager;
        Archive archiveToDispose = archive;
        try
        {
            fileLifecycleCoordinator.DisposeArchive(
                showProgressBar: showProgressBar,
                stopPendingUiWork: () =>
                {
                    if (!IsDisposed && !Disposing)
                        findAssetDebounceTimer?.Stop();
                    CancelPendingSelectionUpdate();
                    filesizeStatusUpdater.Invalidate();
                },
                createProgress: () => new WinFormsArchiveDisposalProgress(this, "Closing Archive"),
                beforeDispose: () =>
                {
                    refreshCoordinator.ClearPending();
                    autocompleteTracker.Clear();
                    ResetSearchFilterState();
                    if (!IsDisposed && !Disposing && textBoxFindAsset != null && !textBoxFindAsset.IsDisposed)
                        textBoxFindAsset.AutoCompleteCustomSource.Clear();
                    ClearHostPropertySubscriptions(hostPropertySubscriptions);
                    referencedTransformIndex.Clear();
                    Program.UndoBuffer?.RemoveActionsOfArchive(this);
                },
                beginTextureUpdates: textureManager != null ? textureManager.BeginTextureUpdates : null,
                endTextureUpdates: textureManager != null ? textureManager.EndTextureUpdates : null,
                afterDisposeCleanup: () =>
                {
                    ArchiveDisposalCoordinator.UnregisterArchiveSubscriptions(archiveToDispose);
                    historyManager?.Dispose();
                    historyManager = null;
                    if (!IsDisposed && !Disposing)
                        ResetUiToEmptyState();
                    Program.ArchiveManager?.NotifyAssetReferencesChanged();
                });
        }
        finally
        {
            ArchiveDisposalCoordinator.UnregisterArchiveSubscriptions(archiveToDispose);
        }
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
            ClearAssetList = () => listViewAssets.SetRows([]),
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
        private readonly WinFormsProgressBarAdapter progressBar = new(owner, title, cancellable: false);

        public void Initialize(int totalSteps) => progressBar.SetProgressBar(0, totalSteps, 1);
        public void Show() => progressBar.Show();
        public void PerformStep()
        {
            progressBar.PerformStep();
            progressBar.ShowIfDue();
        }

        public void Close() => progressBar.Close();
        public void Dispose() => progressBar.Dispose();
    }
}
