using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor : OwnerFocusForm, IArchiveSession
{
    public static bool? CreateBackupWhenSaving = null;
    public static bool UpdateReferencesOnCopy = true;
    public static bool? ReplaceAssetsOnPaste = null;
    public static bool AlwaysListAllAssets { get; internal set; }

    private readonly Color defaultColor;
    private readonly AsyncOperationRunner operationRunner = new();
    private readonly AsyncProgressOperationHost asyncOperationHost;
    private readonly ArchiveEditorBulkTransformCoordinator bulkTransformCoordinator;
    private readonly AssetListController assetListController = new();
    private readonly AssetAutocompleteTracker autocompleteTracker = new();
    private readonly AssetClipboardAndTemplateCoordinator clipboardAndTemplateCoordinator;
    private readonly ArchiveEditorDockingController dockingController = new();
    private readonly ArchiveEditorTeardownCoordinator teardownCoordinator;
    private readonly ArchiveRefreshCoordinator refreshCoordinator;
    private readonly IArchiveFileMetadataReader fileMetadataReader = FileSystemArchiveFileMetadataReader.Instance;
    private readonly IArchiveDisposalCoordinator disposalCoordinator = ArchiveDisposalCoordinator.Instance;
    private int filesizeUpdateGeneration = 0;
    private readonly Dictionary<uint, ListViewItem> listViewItemsByAssetId = new();
    private bool programIsChangingStuff = false;
    private UiMutationScope BeginUiMutation() => UiMutationScope.Enter(ref programIsChangingStuff);
    private bool isClosingEditor = false;
    private Task activeCloseTask;
    public bool Targeted => checkBoxTemplateFocus.Checked;

    [Obsolete("Use IArchiveSession via ArchiveEditor.Session instead.", DiagnosticId = "IP0001")]
    public Archive archive;

    public IArchiveSession Session => this;

    public bool HasArchive => archive != null;
    public string CurrentFilePath => GetCurrentFilePath();
    public string LevelName => archive?.LevelName;
    public GameVersion Game => archive?.Game ?? default;
    public Platform Platform => archive?.Platform ?? default;
    public bool AutoLayers => archive?.AutoLayers ?? false;
    public IEnumerable<Asset> Assets => archive?.Assets ?? Enumerable.Empty<Asset>();
    public IEnumerable<AssetHost> Hosts => archive?.Hosts ?? Enumerable.Empty<AssetHost>();
    IEnumerable<AssetType> IArchiveSession.AssetTypes => archive?.AssetTypes ?? Enumerable.Empty<AssetType>();

    public bool ContainsAsset(uint assetID) => archive?.ContainsAsset(assetID) ?? false;
    public bool ContainsAsset(Asset asset) => archive?.ContainsAsset(asset) ?? false;
    public bool IsSameArchive(Archive other) => ReferenceEquals(archive, other);
    IDisposable IArchiveSession.BeginTransactionScope() => BeginTransactionScope();
    void IArchiveSession.CommitAssetPropertyChanges(IEnumerable<Asset> assets, bool hard) => CommitAssetPropertyChanges(assets, hard);
    void IArchiveSession.CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard) => CommitAssetPropertyChanges(hosts, hard);
    void IArchiveSession.CollectReferencedTransformAssets(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs, ICollection<Asset> destination) =>
        CollectReferencedTransformAssets(movedAssetIDs, movedMarkerIDs, destination);
    void IArchiveSession.CollectReferencedTransformHosts(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs, ICollection<AssetHost> destination) =>
        CollectReferencedTransformHosts(movedAssetIDs, movedMarkerIDs, destination);

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool UnsavedChanges
    {
        get;
        set
        {
            field = value;
            ChangesMade?.Invoke();
        }
    }

    public event Action ChangesMade;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedLayerIndex
    {
        get => comboBoxLayers.SelectedIndex;
        set => comboBoxLayers.SelectedIndex = value;
    }

    private static readonly Dictionary<AssetType, string> assetTypeDisplayNames =
        Enum.GetValues<AssetType>().ToDictionary(t => t, t => t.ToString());

    internal static string GetAssetTypeDisplayName(AssetType assetType) =>
        assetTypeDisplayNames.TryGetValue(assetType, out string name) ? name : assetType.ToString();

    public static string ConvertSize(int size) => ArchiveSizeFormatter.FormatSize(size);
    public static string ConvertSize(long size) => ArchiveSizeFormatter.FormatSize(size);

    internal static LayerType[] GetLayerTypesForGame(GameVersion game) =>
        ArchiveEditorMenuStateCoordinator.GetLayerTypesForGame(game);

    internal static string GetAssetTypeWarning(GameVersion game, IEnumerable<AssetKind> types) =>
        ArchiveEditorMenuStateCoordinator.GetAssetTypeWarning(game, types);

    public static void InitializeAssetIcons()
    {
        var path = Path.Combine(Program.ResourcesFolder, "Icons", "Assets");
        AssetIconPackLoader.Shared.LoadFromDirectory(path, Program.IsDarkMode);
    }

    private static string ImageKey(AssetHost host) => AssetIconPackLoader.Shared.GetImageKey(host);

    internal static string ResolveImageKey(
        AssetKind assetKind,
        string subtype,
        IReadOnlyDictionary<AssetKind, string> customImageKeys,
        IReadOnlyDictionary<(AssetKind, string), string> subtypeImageKeys,
        Func<string, bool> hasImageKey) =>
        AssetIconPackLoader.ResolveImageKey(assetKind, subtype, customImageKeys, subtypeImageKeys, hasImageKey);

    public static string IconPackTitle => AssetIconPackLoader.Shared.IconPackTitle;

    internal static (Dictionary<AssetKind, string> CustomImageKeys, Dictionary<(AssetKind, string), string> SubtypeImageKeys, string IconPackTitle) ParseCustomImageKeys(
        IEnumerable<string> strings,
        Func<string, bool> hasImageKey) =>
        AssetIconPackLoader.ParseCustomImageKeys(strings, hasImageKey);

    public static int GetGameFromGameConfigIni(string filepath) =>
        GameConfigIniDetector.DetectGameFromIni(filepath);

    private AssetKind? curSelectedType = null;

    protected AssetSelectionManager selectionManager;
    public IEnumerable<AssetHost> SelectedHosts => selectionManager.SelectedHosts;
    public IEnumerable<Asset> SelectedAssets => selectionManager.SelectedAssets;
    public IEnumerable<uint> SelectedAssetIDs => selectionManager.SelectedAssetIDs;
    private AssetHistoryManager historyManager;
    private ScrollableMessageBox verifyResult;
    private readonly System.Windows.Forms.Timer findAssetDebounceTimer;
    private bool selectionUpdatePending = false;
    private bool pendingClearOtherEditors = true;
    private int selectionUpdateGeneration = 0;
    public IEnumerable<string> LayerNames => comboBoxLayers.Items.Cast<object>().Select(o => o.ToString());

    public event Action<ArchiveEditor> ToolbarStateChanged;
    public event Action<EditorUpdateKind> EditorUpdate;
    protected void OnEditorUpdate(EditorUpdateKind updateKind = EditorUpdateKind.All) => EditorUpdate?.Invoke(updateKind);

    public ArchiveEditor() : this(null, null)
    {
    }

    public ArchiveEditor(string filePath, Platform? scoobyPlatform)
    {
        if (!string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Synchronous archive opening in the ArchiveEditor constructor is not supported. Use OpenFileAsync or MainForm.AddArchiveEditorAsync instead.", nameof(filePath));

        InitializeComponent();
        teardownCoordinator = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => HasActiveAsyncOperation,
            cancelOperations: CancelAllAsyncOperations,
            cancelAndDrainAsync: CancelAndDrainAllAsyncOperationsAsync,
            disposeUiResources: DisposeEditorUiResources,
            disposeArchiveAndSubscriptions: DisposeArchiveAndResidualSubscriptions,
            disposeCoordinators: DisposeAsyncCoordinators);
        asyncOperationHost = new AsyncProgressOperationHost(
            setUiEnabled: enabled =>
            {
                if (!IsDisposed && !teardownCoordinator.IsClosing)
                    Enabled = enabled;
            },
            createProgressBar: (title, cancellable) => new WinFormsProgressBarAdapter(this, title, cancellable),
            sharedRunner: operationRunner,
            isExternalBusy: () => teardownCoordinator.IsClosing,
            onError: ReportAsyncOperationError);
        bulkTransformCoordinator = new ArchiveEditorBulkTransformCoordinator(
            asyncOperationHost: asyncOperationHost,
            isIoRunning: null,
            isDisposed: () => IsDisposed,
            isDisposing: () => Disposing,
            isClosing: () => teardownCoordinator?.IsClosing ?? false,
            getCurrentArchive: () => archive,
            beginTransactionScope: BeginTransactionScope);
        clipboardAndTemplateCoordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: Clipboard.GetText,
            setClipboardText: Clipboard.SetText,
            readFileText: File.ReadAllText,
            getUserTemplatesFolder: () => UserTemplateManager.UserTemplatesFolder,
            getCurrentUserTemplate: () => Program.MainForm.CurrentUserTemplate);
        refreshCoordinator = new ArchiveRefreshCoordinator(
            action => UiThreadMarshaler.PostDeferred(this, action),
            () => !IsDisposed && !Disposing && IsHandleCreated,
            RefreshArchiveView);
        statusStrip1.LayoutCompleted += (sender, e) => UpdateFilePathStatus();
        UpdateFilePathStatus();

        ArchiveStateChanged += HandleArchiveStateChanged;

        defaultColor = textBoxFindAsset.BackColor;

        TemplateMenuBuilder.PopulateTemplateMenusAt(addTemplateToolStripMenuItem, TemplateToolStripMenuItem_Click, false);

        comboBoxLayers.SelectedIndexChanged += (s, e) => ToolbarStateChanged?.Invoke(this);
        checkBoxTemplateFocus.CheckedChanged += (s, e) => ToolbarStateChanged?.Invoke(this);

        textBoxFindAsset.AutoCompleteMode = AutoCompleteMode.Suggest;
        textBoxFindAsset.AutoCompleteSource = AutoCompleteSource.CustomSource;
        textBoxFindAsset.AutoCompleteCustomSource = new AutoCompleteStringCollection();

        findAssetDebounceTimer = new System.Windows.Forms.Timer(components) { Interval = 150 };
        findAssetDebounceTimer.Tick += FindAssetDebounceTimer_Tick;

        selectionManager = new AssetSelectionManager();

        AssetIconPackLoader.Shared.ImageListChanged += HandleAssetIconImageListChanged;
        ApplyAssetIconImageList(AssetIconPackLoader.Shared.ImageList);

        _updateFilesizeStatusBarItem();
        checkBoxTemplateFocus_CheckedChanged(null, null);

        fileToolStripMenuItem1.DropDown = fileToolStripMenuItem.DropDown;
        editToolStripMenuItem1.DropDown = editToolStripMenuItem.DropDown;
        toolsToolStripMenuItem1.DropDown = toolsToolStripMenuItem.DropDown;

        SetDockedMenuItemsVisibility(false);
    }

    private void UpdateFilePathStatus() =>
        StatusPathText.Set(toolStripStatusLabelCurrentFilename, "File: ", archive?.CurrentFilePath);

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (isClosingEditor ||
            e.CloseReason == CloseReason.WindowsShutDown ||
            e.CloseReason == CloseReason.FormOwnerClosing ||
            e.CloseReason == CloseReason.ApplicationExitCall)
        {
            teardownCoordinator.BeginClosing();
            CancelAllAsyncOperations();
            base.OnFormClosing(e);
            return;
        }

        e.Cancel = true;
        Hide();
    }

    private void ArchiveEditor_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || textBoxFindAsset.Focused)
            return;

        SetCopyButtonText();

        ArchiveEditorShortcutAction action = ArchiveEditorShortcutRouter.Resolve(
            e.KeyCode,
            e.Modifiers,
            hasArchive: archive != null,
            isSearchBoxFocused: textBoxFindAsset.Focused,
            isHandled: e.Handled);

        if (action == ArchiveEditorShortcutAction.None)
            return;

        e.Handled = true;
        DispatchShortcutAction(action, sender, e);
    }

    private void DispatchShortcutAction(ArchiveEditorShortcutAction action, object sender, KeyEventArgs e)
    {
        switch (action)
        {
            case ArchiveEditorShortcutAction.Redo:
                Program.UndoBuffer.Redo();
                break;
            case ArchiveEditorShortcutAction.Undo:
                Program.UndoBuffer.Undo();
                break;
            case ArchiveEditorShortcutAction.NewArchive:
                newToolStripMenuItem_Click(sender, e);
                break;
            case ArchiveEditorShortcutAction.OpenArchive:
                openToolStripMenuItem_Click(sender, e);
                break;
            case ArchiveEditorShortcutAction.CloseArchive:
                closeToolStripMenuItem_Click(sender, e);
                break;
            case ArchiveEditorShortcutAction.RemoveSelectedAssets:
                ButtonRemoveAsset_Click(sender, e);
                break;
            case ArchiveEditorShortcutAction.SaveArchive:
                _ = SaveArchiveFromShortcutAsync();
                break;
            case ArchiveEditorShortcutAction.ImportAsset:
                buttonImportAsset_Click(sender, e);
                break;
            case ArchiveEditorShortcutAction.DuplicateSelectedAssets:
                buttonDuplicate_Click(sender, e);
                break;
            case ArchiveEditorShortcutAction.CopySelectedAssets:
                buttonCopy_Click(sender, e);
                break;
            case ArchiveEditorShortcutAction.PasteAssets:
                PasteAssets();
                break;
            case ArchiveEditorShortcutAction.OpenInternalEditors:
                OpenInternalEditors();
                break;
            case ArchiveEditorShortcutAction.EditHeader:
                buttonEditHeader_Click(sender, e);
                break;
            case ArchiveEditorShortcutAction.SelectAllAssets:
                if (archive != null)
                {
                    var hosts = listViewAssets.Items.Cast<ListViewItem>().Select(i => (uint)i.Tag).Select(archive.GetHost).ToList();
                    SetSelectedHosts(hosts, dontChangeType: true);
                }
                break;
            case ArchiveEditorShortcutAction.FocusFindAsset:
                textBoxFindAsset.Focus();
                break;
        }
    }

    private Task<bool> SaveArchiveFromShortcutAsync() =>
        ArchiveEditorShortcutRouter.ExecuteGuardedSaveAsync(
            canContinue: () => CanContinueAsyncOperation(requireArchive: true),
            isIoRunning: () => asyncOperationHost.IsRunning,
            saveAsync: () => SaveAsync(),
            onError: ex => Program.Logger?.Log(this, $"Unexpected error saving archive: {ex.Message}", true));

    private void ArchiveEditor_KeyUp(object sender, KeyEventArgs e)
    {
        SetCopyButtonText();
    }

    public void SetCopyButtonText()
    {
        string copyText = ArchiveEditorShortcutRouter.FormatCopyButtonText(Control.ModifierKeys);
        buttonCopyAsset.Text = copyText;
        toolStripMenuItem_Copy.Text = copyText;
    }

    private void ArchiveEditor_Activated(object sender, EventArgs e)
    {
        Opacity = 1f;
        foreach (var child in OwnedForms)
            child.SendToBack();
        SetCopyButtonText();
        BringToFront();
    }

    private void ArchiveEditor_Deactivate(object sender, EventArgs e)
    {
        SetCopyButtonText();
        if (Program.MainForm?.TranslucentWhenOutOfFocus == true && CanFocus && !OwnedForms.Any())
            Opacity = 0.5f;
    }

    private void hideButtonsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        hideButtonsToolStripMenuItem.Checked = !hideButtonsToolStripMenuItem.Checked;

        buttonImportAsset.Visible = !hideButtonsToolStripMenuItem.Checked;
        buttonDuplicateAsset.Visible = !hideButtonsToolStripMenuItem.Checked;
        buttonCopyAsset.Visible = !hideButtonsToolStripMenuItem.Checked;
        buttonPasteAssets.Visible = !hideButtonsToolStripMenuItem.Checked;
        buttonRemoveAsset.Visible = !hideButtonsToolStripMenuItem.Checked;
        buttonView.Visible = !hideButtonsToolStripMenuItem.Checked;
        buttonEditAsset.Visible = !hideButtonsToolStripMenuItem.Checked;
        buttonExportRawAsset.Visible = !hideButtonsToolStripMenuItem.Checked;
        buttonEditDataAsset.Visible = !hideButtonsToolStripMenuItem.Checked;
        buttonMultiEditAsset.Visible = !hideButtonsToolStripMenuItem.Checked;

        int delta = hideButtonsToolStripMenuItem.Checked ? 81 : -81;
        listViewAssets.Size = new Size(listViewAssets.Size.Width + delta, listViewAssets.Size.Height);
    }

    private bool HasActiveAsyncOperation =>
        operationRunner.HasActiveOperation || (asyncOperationHost?.HasActiveGuardedOperation ?? false);

    private Task CancelAndDrainAllAsyncOperationsAsync(CancellationToken cancellationToken)
    {
        Task runnerDrain = operationRunner.CancelAndDrainAsync(cancellationToken);
        Task hostDrain = asyncOperationHost?.CancelAndDrainAsync(cancellationToken) ?? Task.CompletedTask;
        return Task.WhenAll(runnerDrain, hostDrain);
    }

    public void CloseArchiveEditor()
    {
        if (!HasActiveAsyncOperation)
        {
            teardownCoordinator.CompleteCloseSynchronously(showProgressBar: true);
            FinalizeFormClose();
            return;
        }

        _ = CloseArchiveEditorAsync();
    }

    public Task CloseArchiveEditorAsync(CancellationToken cancellationToken = default)
    {
        if (activeCloseTask != null)
            return activeCloseTask;

        activeCloseTask = ExecuteCloseArchiveEditorAsync(cancellationToken);
        return activeCloseTask;
    }

    private async Task ExecuteCloseArchiveEditorAsync(CancellationToken cancellationToken)
    {
        teardownCoordinator.BeginClosing();
        if (!IsDisposed && !Disposing)
            Enabled = false;

        await teardownCoordinator.CloseAsync(showProgressBar: true, cancellationToken);
        FinalizeFormClose();
    }

    private void FinalizeFormClose()
    {
        Program.MainForm?.CloseArchiveEditor(this);
        Program.MainForm?.UpdateTitleBar();
        if (!IsDisposed && !Disposing)
        {
            isClosingEditor = true;
            try
            {
                Close();
            }
            finally
            {
                isClosingEditor = false;
            }
        }
    }

    private void DisposeManagedResources()
    {
        teardownCoordinator?.DisposeSynchronously();
    }

    private void ReportAsyncOperationError(string operationName, Exception error)
    {
        if (error == null || !CanContinueAsyncOperation())
            return;

        string message = string.IsNullOrWhiteSpace(operationName)
            ? $"Operation failed: {error.Message}"
            : $"Error during {operationName}: {error.Message}";
        MessageBox.Show(message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private Task<bool> RunGuardedAsyncHandlerAsync(
        string operationName,
        Func<Task> action,
        bool requireArchive = false) =>
        ArchiveEditorAsyncGuard.RunGuardedHandlerAsync(
            isBusy: () => asyncOperationHost.IsRunning,
            canContinue: () => CanContinueAsyncOperation(requireArchive: requireArchive),
            action: action,
            onError: ex =>
            {
                Program.Logger?.Log(this, $"Unexpected error during {operationName}: {ex.Message}", true);
                ReportAsyncOperationError(operationName, ex);
            },
            isClosingOrDisposed: () => !CanContinueAsyncOperation());

    private void CancelAllAsyncOperations()
    {
        asyncOperationHost?.Cancel();
        operationRunner?.Cancel();
    }

    private void HandleAssetIconImageListChanged(ImageList imageList)
    {
        if (IsDisposed || Disposing)
            return;

        if (InvokeRequired)
        {
            try
            {
                Invoke((Action)(() => ApplyAssetIconImageList(imageList)));
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            return;
        }

        ApplyAssetIconImageList(imageList);
    }

    private void ApplyAssetIconImageList(ImageList imageList)
    {
        if (IsDisposed || Disposing || listViewAssets == null || listViewAssets.IsDisposed)
            return;

        listViewAssets.SmallImageList = imageList != null && imageList.Images.Count > 0
            ? imageList
            : null;
    }

    private void DisposeEditorUiResources()
    {
        AssetIconPackLoader.Shared.ImageListChanged -= HandleAssetIconImageListChanged;

        if (listViewAssets != null && !listViewAssets.IsDisposed)
            listViewAssets.SmallImageList = null;

        if (AssetListDocked)
            Program.MainForm?.UndockAssetList();

        if (verifyResult != null)
        {
            var verifyBox = verifyResult;
            verifyResult = null;
            if (!verifyBox.IsDisposed)
                verifyBox.Close();
            if (!verifyBox.IsDisposed)
                verifyBox.Dispose();
        }

        dockingController.Dispose();
    }

    private void DisposeArchiveAndResidualSubscriptions(bool showProgressBar)
    {
        DisposeArchive(showProgressBar && !IsDisposed && !Disposing);
        historyManager?.Dispose();
        historyManager = null;
        ClearHostPropertySubscriptions(hostPropertySubscriptions);
    }

    private void DisposeAsyncCoordinators()
    {
        asyncOperationHost?.Cancel();
        asyncOperationHost?.Dispose();
        operationRunner?.Cancel();
        operationRunner?.Dispose();
    }

    public string GetCurrentFilePath()
    {
        if (string.IsNullOrWhiteSpace(archive?.CurrentFilePath))
            return "Empty";
        return archive.CurrentFilePath;
    }

    /// <summary>
    /// Updates the status bar to display the archive's filesize.
    /// </summary>
    private void _updateFilesizeStatusBarItem()
    {
        _ = UpdateFilesizeStatusBarItemAsync();
    }

    private async Task UpdateFilesizeStatusBarItemAsync()
    {
        int generation = Interlocked.Increment(ref filesizeUpdateGeneration);
        string currentPath = GetCurrentFilePath();
        if (currentPath == "Empty")
        {
            if (!IsDisposed && !Disposing)
                toolStripStatusLabelFileSize.Text = string.Empty;
            return;
        }

        try
        {
            string formattedSize = await ArchiveFilesizeStatusHelper.FormatFilesizeStatusAsync(
                currentPath,
                fileMetadataReader);

            if (IsDisposed || Disposing)
                return;

            if (generation != Volatile.Read(ref filesizeUpdateGeneration))
                return;

            if (!string.Equals(GetCurrentFilePath(), currentPath, StringComparison.Ordinal))
                return;

            toolStripStatusLabelFileSize.Text = formattedSize;
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (!IsDisposed && !Disposing && generation == Volatile.Read(ref filesizeUpdateGeneration))
                toolStripStatusLabelFileSize.Text = ArchiveFilesizeStatusHelper.DefaultUnavailableText;
        }
    }
}
