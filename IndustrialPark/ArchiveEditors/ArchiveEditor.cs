using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Gizmos;
using IndustrialPark.Models;
using IndustrialPark.SoundUtility;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor : OwnerFocusForm, IArchiveSession
{
    public static bool? CreateBackupWhenSaving = null;

    private readonly System.Drawing.Color defaultColor;
    private readonly AsyncOperationRunner operationRunner = new();
    private readonly ArchiveIoCoordinator ioCoordinator;
    private readonly AsyncProgressOperationHost asyncOperationHost;
    private readonly AssetListController assetListController = new();
    private readonly AssetClipboardAndTemplateCoordinator clipboardAndTemplateCoordinator;
    private readonly ArchiveEditorDockingController dockingController = new();
    private readonly ArchiveRefreshCoordinator refreshCoordinator;
    private readonly Dictionary<uint, ListViewItem> listViewItemsByAssetId = new();
    private bool programIsChangingStuff = false;
    private UiMutationScope BeginUiMutation() => UiMutationScope.Enter(ref programIsChangingStuff);
    private bool isClosingEditor = false;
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
    public event Action EditorUpdate;
    protected void OnEditorUpdate() => EditorUpdate?.Invoke();

    public ArchiveEditor(string filePath, Platform? scoobyPlatform)
    {
        InitializeComponent();
        ioCoordinator = new ArchiveIoCoordinator(
            setUiInteractive: enabled =>
            {
                if (!IsDisposed)
                    Enabled = enabled;
            },
            createProgressSession: (title, cancellable) => new WinFormsProgressSession(this, title, cancellable),
            sharedRunner: operationRunner);
        asyncOperationHost = new AsyncProgressOperationHost(
            setUiEnabled: enabled =>
            {
                if (!IsDisposed)
                    Enabled = enabled;
            },
            createProgressBar: (title, cancellable) => new WinFormsProgressBarAdapter(this, title, cancellable),
            sharedRunner: operationRunner,
            isExternalBusy: () => ioCoordinator.IsRunning);
        clipboardAndTemplateCoordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: Clipboard.GetText,
            setClipboardText: Clipboard.SetText,
            readFileText: File.ReadAllText,
            getUserTemplatesFolder: () => UserTemplateManager.UserTemplatesFolder,
            getCurrentUserTemplate: () => Program.MainForm.CurrentUserTemplate);
        refreshCoordinator = new ArchiveRefreshCoordinator(
            action => BeginInvoke(action),
            () => !IsDisposed && IsHandleCreated,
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

        if (AssetIconPackLoader.Shared.ImageList != null && AssetIconPackLoader.Shared.ImageList.Images.Count > 0)
            listViewAssets.SmallImageList = AssetIconPackLoader.Shared.ImageList;

        if (!string.IsNullOrWhiteSpace(filePath))
            OpenFile(filePath, scoobyPlatform);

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
            e.CloseReason == CloseReason.FormOwnerClosing)
        {
            base.OnFormClosing(e);
            return;
        }

        e.Cancel = true;
        Hide();
    }

    private HashSet<Keys> PressedKeys = new HashSet<Keys>();

    private void ArchiveEditor_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || textBoxFindAsset.Focused)
            return;

        if (!PressedKeys.Contains(e.KeyCode))
            PressedKeys.Add(e.KeyCode);

        SetCopyButtonText();

        if ((PressedKeys.Contains(Keys.Y) && PressedKeys.Contains(Keys.ControlKey)) ||
            (PressedKeys.Contains(Keys.Z) && PressedKeys.Contains(Keys.ControlKey) && PressedKeys.Contains(Keys.ShiftKey)))
        {
            e.Handled = true;
            Program.UndoBuffer.Redo();
        }
        else if (PressedKeys.Contains(Keys.Z) && PressedKeys.Contains(Keys.ControlKey))
        {
            e.Handled = true;
            Program.UndoBuffer.Undo();
        }

        if (PressedKeys.Contains(Keys.ControlKey))
        {
            if (PressedKeys.Contains(Keys.N))
            {
                e.Handled = true;
                newToolStripMenuItem_Click(sender, e);
            }
            else if (PressedKeys.Contains(Keys.O))
            {
                e.Handled = true;
                openToolStripMenuItem_Click(sender, e);
            }
            else if (PressedKeys.Contains(Keys.ControlKey) && PressedKeys.Contains(Keys.W))
            {
                e.Handled = true;
                closeToolStripMenuItem_Click(sender, e);
            }
        }

        if (archive == null)
            return;

        if (PressedKeys.Contains(Keys.Delete))
        {
            e.Handled = true;
            ButtonRemoveAsset_Click(sender, e);
        }

        if (PressedKeys.Contains(Keys.ControlKey))
        {
            if (PressedKeys.Contains(Keys.S))
            {
                e.Handled = true;
                Save();
            }
            else if (PressedKeys.Contains(Keys.I))
            {
                e.Handled = true;
                buttonImportAsset_Click(sender, e);
            }
            else if (PressedKeys.Contains(Keys.D))
            {
                e.Handled = true;
                buttonDuplicate_Click(sender, e);
            }
            else if (PressedKeys.Contains(Keys.C))
            {
                e.Handled = true;
                buttonCopy_Click(sender, e);
            }
            else if (PressedKeys.Contains(Keys.V))
            {
                e.Handled = true;
                PasteAssets();
            }
            else if (PressedKeys.Contains(Keys.G))
            {
                e.Handled = true;
                OpenInternalEditors();
            }
            else if (PressedKeys.Contains(Keys.H))
            {
                e.Handled = true;
                buttonEditHeader_Click(sender, e);
            }
            else if (PressedKeys.Contains(Keys.A))
            {
                e.Handled = true;
                var hosts = listViewAssets.Items.Cast<ListViewItem>().Select(i => (uint)i.Tag).Select(archive.GetHost).ToList();
                SetSelectedHosts(hosts, dontChangeType: true);
            }
            else if (PressedKeys.Contains(Keys.F))
            {
                e.Handled = true;
                textBoxFindAsset.Focus();
            }
        }
    }

    private void ArchiveEditor_KeyUp(object sender, KeyEventArgs e)
    {
        PressedKeys.Remove(e.KeyCode);

        SetCopyButtonText();
    }

    public void SetCopyButtonText()
    {
        buttonCopyAsset.Text = "Copy";
        if (PressedKeys.Contains(Keys.ShiftKey))
            buttonCopyAsset.Text += " + H.";

        toolStripMenuItem_Copy.Text = buttonCopyAsset.Text;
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
        PressedKeys.Clear();
        SetCopyButtonText();
        if (Program.MainForm?.TranslucentWhenOutOfFocus == true && CanFocus && !OwnedForms.Any())
            Opacity = 0.5f;
    }

    private void newToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (UnsavedChanges)
        {
            DialogResult result = MessageBox.Show("You have unsaved changes. Do you wish to save them before closing?", "Warning", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

            if (result == DialogResult.Cancel)
                return;
            if (result == DialogResult.Yes && !Save())
                return;
        }

        var getNewArchive = NewArchive.GetNewArchive();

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
            SetupAssetVisibilityButtons();
        }
    }

    private async void openToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (ioCoordinator.IsRunning)
            return;

        if (UnsavedChanges)
        {
            DialogResult result = MessageBox.Show("You have unsaved changes. Do you wish to save them before closing?", "Warning", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

            if (result == DialogResult.Cancel)
                return;
            if (result == DialogResult.Yes && !await SaveAsync())
                return;
        }

        using OpenFileDialog openFile = new OpenFileDialog()
        {
            Filter = "HIP/HOP Files|*.hip;*.hop",
            Title = "Please choose a HIP or HOP file"
        };
        if (openFile.ShowDialog(this) == DialogResult.OK)
        {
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

                    if (result != DialogResult.Yes)
                        shouldOpenFile = false;
                }
            }

            if (shouldOpenFile)
                await OpenFileAsync(openFile.FileName);
            if (!IsDisposed)
                _updateFilesizeStatusBarItem();
        }
    }

    private async void saveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await SaveAsync();
    }

    private async void saveAsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await SaveAsAsync();
    }

    private async void closeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (ioCoordinator.IsRunning)
            return;

        if (UnsavedChanges)
        {
            DialogResult result = MessageBox.Show("You have unsaved changes. Do you wish to save them before closing?", "Warning", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

            if (result == DialogResult.Cancel)
                return;
            if (result == DialogResult.Yes && !await SaveAsync())
                return;
        }

        if (IsDisposed)
            return;

        CloseArchiveEditor();
        Program.MainForm.Activate();
    }

    private void convertArchiveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        bool converted;
        IEnumerable<string> unconvertable;
        using (BeginTransactionScope())
        {
            converted = archive.Transformer.EditPack(out unconvertable);
        }

        if (converted)
        {
            OnEditorUpdate();

            if (unconvertable != null && unconvertable.Any())
            {
                var text = "The following asset types could not be converted. You might need to re-create them or replace them with the appropriate version on the game and/or platform.\n\n" + string.Join("\n", unconvertable.OrderBy(x => x));
                new ScrollableMessageBox($"[{Path.GetFileName(archive.CurrentFilePath)}] Unconvertable assets", text).Show(Program.MainForm);
            }
        }
    }

    private void autoLayersToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using (BeginTransactionScope())
        {
            archive.Transformer.SetAutoLayers(!autoLayersToolStripMenuItem.Checked);
        }
    }

    private void buildLayersToolStripMenuItem_Click(object sender, EventArgs e)
    {
        BuildLayersClick(false);
    }

    private void buildLegacyToolStripMenuItem_Click(object sender, EventArgs e)
    {
        BuildLayersClick(true);
    }

    private void renameLayerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (SelectedLayerIndex == -1)
            return;

        var index = SelectedLayerIndex;
        var renameLayer = new RenameLayer(archive.GetLayerName(index));
        if (renameLayer.ShowDialog() == DialogResult.OK)
        {
            var name = string.IsNullOrWhiteSpace(renameLayer.LayerName) ? null : renameLayer.LayerName;
            using (BeginTransactionScope())
            {
                archive.RenameLayer(index, name);
            }
        }
    }

    private void legacySaveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        bool isLegacy = ((ToolStripMenuItem)sender).Checked;
        archive.LegacySave = isLegacy;

        using (BeginTransactionScope())
        {
            if (isLegacy && archive.AutoLayers)
                archive.Transformer.SetAutoLayers(false);
        }

        autoLayersToolStripMenuItem.Enabled = !isLegacy;
        renameLayerToolStripMenuItem.Enabled = !isLegacy;
    }

    private async void importHIPArchiveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || archive == null)
            return;

        using OpenFileDialog openFile = new OpenFileDialog()
        {
            Filter = "All supported file types|*.hip;*.hop;*.ini|HIP archives|*.hip|HOP archives|*.hop|HipHopTool INI|*.ini",
            Multiselect = true
        };

        if (openFile.ShowDialog(this) != DialogResult.OK)
            return;

        string[] fileNames = openFile.FileNames;
        foreach (var fileName in fileNames)
        {
            if (!Archive.IsSupportedArchiveImportExtension(fileName))
            {
                MessageBox.Show("Invalid file: " + fileName);
                return;
            }
        }

        AsyncOperationOutcome<List<AssetKind>> inspectOutcome = await asyncOperationHost.RunWithProgressAsync(
            "Inspecting Archives",
            (progress, ct) =>
            {
                var types = new List<AssetKind>();
                for (int i = 0; i < fileNames.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    string fileName = fileNames[i];
                    progress.Report(OperationProgress.Create(i, fileNames.Length, Path.GetFileName(fileName)));
                    types.AddRange(Archive.InspectManifest(fileName).Select(entry => entry.AssetType));
                    progress.Report(OperationProgress.Create(i + 1, fileNames.Length, Path.GetFileName(fileName)));
                }
                return Task.FromResult(types);
            },
            cancellable: true,
            initialProgress: OperationProgress.Create(0, fileNames.Length, "Inspecting archives..."));

        if (!inspectOutcome.Executed || inspectOutcome.Canceled || IsDisposed || archive == null)
            return;

        if (inspectOutcome.Error != null)
        {
            MessageBox.Show($"Error inspecting archive: {inspectOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (!ConfirmAssetTypes(inspectOutcome.Result))
            return;

        bool overwrite = overwriteAssetsOnImportToolStripMenuItem.Checked;
        AsyncOperationOutcome<List<ArchiveContainer>> loadOutcome = await asyncOperationHost.RunWithProgressAsync(
            "Importing Archives",
            (progress, ct) => Task.FromResult(
                ArchiveEditorLayerAndImportHelper.LoadArchiveContainersForImport(
                    fileNames,
                    progress: progress,
                    cancellationToken: ct)),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, fileNames.Length, "Importing archives..."));

        if (!loadOutcome.Executed || loadOutcome.Canceled || IsDisposed || archive == null)
            return;

        if (loadOutcome.Error != null)
        {
            MessageBox.Show($"Error importing archive: {loadOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        try
        {
            using (BeginTransactionScope())
            {
                ArchiveEditorLayerAndImportHelper.ApplyImportedHipContainers(
                    loadOutcome.Result,
                    container => archive.Transformer.ImportHip(container, overwrite));
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                MessageBox.Show($"Error importing archive: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        if (!IsDisposed)
            OnEditorUpdate();
    }

    private async void exportAssetsIniToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (ioCoordinator.IsRunning || archive == null)
            return;

        using var openFile = new FolderBrowserDialog();
        if (openFile.ShowDialog(this) != DialogResult.OK)
            return;

        string outputPath = openFile.SelectedPath;
        ArchiveIoOutcome<bool> outcome = await ioCoordinator.RunAsync(
            "Export Assets (INI)",
            (_, _) =>
            {
                archive.ExportToIni(outputPath);
                return Task.CompletedTask;
            },
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate("Exporting assets to INI..."));

        if (outcome.Error != null && !IsDisposed)
            MessageBox.Show($"Error exporting INI: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private async void importTexturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || archive == null)
            return;

        await asyncOperationHost.RunGuardedAsync(async () =>
        {
            var (records, overwrite) = await ImportTextures.GetAssetsAsync(archive.Game, archive.Platform, this);

            if (records != null && !IsDisposed && archive != null)
            {
                var (assets, layerIndex, newLayerCreated) = ArchiveEditorLayerAndImportHelper.ExecuteTextureImport(
                    archive.AutoLayers,
                    SelectedLayerIndex,
                    archive.LayerCount,
                    archive.GetLayerTypeGeneric,
                    archive.CreateNewTextureLayer,
                    BeginTransactionScope,
                    targetLayerIndex => archive.ImportAssets(records, targetLayerIndex, overwrite),
                    PopulateLayerComboBox,
                    () => comboBoxLayers.Items.Count,
                    targetLayerIndex => comboBoxLayers.Items[targetLayerIndex] = archive.LayerToString(targetLayerIndex));

                if (!archive.AutoLayers &&
                    ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                        archive.AutoLayers,
                        layerIndex,
                        comboBoxLayers.Items.Count,
                        out int safeLayerIndex))
                {
                    refreshCoordinator.RequestedLayerIndex = safeLayerIndex;
                    SelectedLayerIndex = safeLayerIndex;
                }

                OnEditorUpdate();
                SetSelectedAssets(assets);
                if (newLayerCreated)
                    MessageBox.Show("Since your previously selected layer was not a texture layer, a new texture layer was created for the imported textures.", "New Layer Created", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        });
    }

    private async void exportAllTexturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning)
            return;

        using var saveFileDialog = new FolderBrowserDialog();
        if (saveFileDialog.ShowDialog(this) != DialogResult.OK)
            return;

        var textures = archive.Assets.OfType<AssetRWTX>().ToList();
        string outputFolder = saveFileDialog.SelectedPath;

        AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Export All Textures",
            (progress, ct) =>
            {
                TextureConverter.ExportTexturesAsPng(textures, outputFolder, progress, ct);
                return Task.CompletedTask;
            },
            cancellable: true,
            initialProgress: OperationProgress.Create(0, textures.Count, "Exporting textures..."));

        if (outcome.Error != null && !IsDisposed)
            MessageBox.Show($"Error exporting textures: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private async void exportTxdToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await ExportTXDAsync();
    }

    private async void importTxdToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await ImportTXDAsync();
    }

    private async void importAsSoundToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await ImportSoundsAsync(false, AssetType.Sound);
    }

    private async void importAsSoundStreamToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await ImportSoundsAsync(false, AssetType.StreamingSound);
    }

    private async void importRawSoundToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await ImportSoundsAsync(true, AssetType.Sound);
    }

    private async void importRawSoundStreamToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await ImportSoundsAsync(true, AssetType.StreamingSound);
    }

    private async void exportAllWavToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning)
            return;

        if (!archive.ContainsAssetWithType(AssetType.Sound) && !archive.ContainsAssetWithType(AssetType.StreamingSound))
            return;

        using var saveFileDialog = new FolderBrowserDialog();
        if (saveFileDialog.ShowDialog(this) != DialogResult.OK)
            return;

        if (!SoundService.ConfirmVgmstreamToolsOnUiThread())
            return;

        var soundsToExport = archive.Assets
            .OfType<AssetSound>()
            .Select(asset => (asset.assetID, asset.assetName, Data: archive.GetSoundData(asset.assetID, asset.Data)))
            .ToList();
        string outputFolder = saveFileDialog.SelectedPath;

        var errors = new List<string>();
        AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Export All (Wav)",
            async (progress, ct) =>
            {
                for (int i = 0; i < soundsToExport.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();

                    var item = soundsToExport[i];
                    progress.Report(OperationProgress.Create(i, soundsToExport.Count, item.assetName));

                    try
                    {
                        await SoundUtility_vgmstream.ExportToFileAsync(
                            item.Data,
                            Path.Combine(outputFolder, item.assetName + ".wav"),
                            progress,
                            ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Unable to export [{item.assetID:X8}] {item.assetName}: {ex.Message}");
                    }

                    progress.Report(OperationProgress.Create(i + 1, soundsToExport.Count, item.assetName));
                }
            },
            cancellable: true,
            initialProgress: OperationProgress.Create(0, soundsToExport.Count, "Exporting sounds..."));

        if (outcome.Error != null && !IsDisposed)
            MessageBox.Show($"Error exporting sounds: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        else if (outcome.Succeeded && errors.Count > 0 && !IsDisposed)
            MessageBox.Show(string.Join("\n", errors), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private async void exportAllRawToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (ioCoordinator.IsRunning || archive == null)
            return;

        if (!archive.ContainsAssetWithType(AssetType.Sound) && !archive.ContainsAssetWithType(AssetType.StreamingSound))
            return;

        using var saveFileDialog = new FolderBrowserDialog();
        if (saveFileDialog.ShowDialog(this) != DialogResult.OK)
            return;

        Platform platform = archive.Platform;
        string outputFolder = saveFileDialog.SelectedPath;
        var soundsToExport = archive.Assets
            .OfType<AssetWithData>()
            .Where(asset => asset.assetType == AssetType.Sound || asset.assetType == AssetType.StreamingSound)
            .Select(asset =>
            {
                string extension =
                    (platform == Platform.GameCube && asset.game < GameVersion.Incredibles) ? ".DSP" :
                    (platform == Platform.Xbox) ? ".WAV" :
                    (platform == Platform.PlayStation2) ? ".VAG" :
                    "";

                string filename = (extension != "" && asset.assetName.ToLower().Contains(extension.ToLower())) ?
                    asset.assetName :
                    asset.assetName + extension;

                return (DisplayName: asset.ToString(), FileName: filename, Data: archive.GetSoundData(asset.assetID, asset.Data));
            })
            .ToList();

        var errors = new List<string>();
        ArchiveIoOutcome<bool> outcome = await ioCoordinator.RunAsync(
            "Export All (Raw)",
            (progress, ct) =>
            {
                for (int i = 0; i < soundsToExport.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var item = soundsToExport[i];
                    progress.Report(OperationProgress.Create(i, soundsToExport.Count, item.FileName));
                    try
                    {
                        File.WriteAllBytes(Path.Combine(outputFolder, item.FileName), item.Data);
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Unable to export {item.DisplayName}: {ex.Message}");
                    }
                    progress.Report(OperationProgress.Create(i + 1, soundsToExport.Count, item.FileName));
                }
                return Task.CompletedTask;
            },
            cancellable: true,
            initialProgress: OperationProgress.Create(0, soundsToExport.Count, "Exporting raw sounds..."));

        if (outcome.Error != null && !IsDisposed)
            MessageBox.Show($"Error exporting raw sounds: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        else if (errors.Count > 0 && !IsDisposed)
            MessageBox.Show(string.Join("\n", errors), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private async void importModelsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || archive == null)
            return;

        await asyncOperationHost.RunGuardedAsync(async () =>
        {
            ImportModelResult result = await ImportModel.GetImportDataAsync(archive.Game, archive.Platform, this);

            if (result == null || IsDisposed || archive == null)
                return;

            List<Asset> assets;
            using (BeginTransactionScope())
            {
                if (result.AssetType == AssetType.JSP)
                {
                    if (archive.Game == GameVersion.BFBB)
                    {
                        var assetsToRemove = archive.Assets
                            .Where(a => a.assetType is AssetType.BSP or AssetType.JSP)
                            .Select(a => a.assetID);
                        RemoveAssets(assetsToRemove);
                        if (!archive.AutoLayers)
                        {
                            archive.RemoveLayerOfType(LayerType.BSP);
                            archive.RemoveLayerOfType(LayerType.JSPInfo);
                        }
                    }
                    assets = archive.Transformer.CreateJSPInfoAndBSPLayers(result.AssetCollections, result.Overwrite, archive.ContainsAsset);
                }
                else
                {
                    var layerIndex = SelectedLayerIndex;
                    var requiredType = result.AssetType == AssetType.Model ? LayerType.Model : LayerType.BSP;
                    if (!archive.AutoLayers && archive.GetLayerTypeGeneric(layerIndex) != requiredType)
                    {
                        MessageBox.Show($"You do not have a {requiredType} layer selected! Moving imported assets to a {requiredType} layer.");
                        layerIndex = archive.GetOrCreateLayerOfType(requiredType);
                    }

                    assets = archive.ImportAssets([.. result.AssetCollections.SelectMany(list => list)], layerIndex, result.Overwrite);

                    if (result.AssetType == AssetType.Model)
                    {
                        if (result.PiptVColors)
                            archive.Transformer.MakePiptVcolors(assets);
                        if (result.GenerateSimps)
                            assets.AddRange(archive.Transformer.MakeSimps(assets, result.VisibleSimps, result.SolidSimps, result.LedgeGrabSimps));
                    }
                }
            }

            SetSelectedAssets(assets);
            OnEditorUpdate();
        });
    }

    private void importMultipleAssetsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        (List<AssetRecord> records, bool overwrite) = ArchiveEditors.AddMultipleAssets.GetAssets(archive.Game, archive.Platform);

        if (records != null && ConfirmAssetTypes(records.Select(record => record.AssetKind)))
        {
            List<Asset> assets;
            using (BeginTransactionScope())
            {
                assets = archive.ImportAssets(records, SelectedLayerIndex, overwrite);
            }

            OnEditorUpdate();
            SetSelectedAssets(assets);
        }
    }

    private async void generateToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || archive == null)
            return;

        if (string.IsNullOrEmpty(archive.CurrentFilePath))
        {
            MessageBox.Show("No file is currently open.");
            return;
        }

        bool unsaved = UnsavedChanges;
        AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Generating Report",
            (_, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                ArchiveTransformer.GenerateReportTxt(archive, unsaved);
                return Task.FromResult(true);
            },
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Generating archive report..."));

        if (outcome.Error != null && !IsDisposed)
            MessageBox.Show($"Error generating report: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private async void verifyArchiveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning)
            return;

        if (verifyResult != null)
            if (!verifyResult.IsDisposed)
                verifyResult.Close();

        AsyncOperationOutcome<string> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Verify Archive",
            (progress, ct) => Task.FromResult(archive.Transformer.VerifyArchive(progress, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Verifying archive..."));

        if (outcome.Error != null && !IsDisposed)
            MessageBox.Show($"Error verifying archive: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        else if (outcome.Succeeded && !IsDisposed)
        {
            verifyResult = new ScrollableMessageBox("Verify results on " + Text, outcome.Result);
            verifyResult.Show(Program.MainForm);
        }
    }

    private void applyScaleToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var assetTypes = ArchiveModelTransformer.ScalableAssetTypesOnArchive(archive).Select(a => new AssetTypeContainer(a)).OrderBy(t => t.ToString());
        var applyScale = ApplyScale.GetScaleWithAssets(assetTypes);
        if (applyScale.HasValue)
        {
            using (BeginTransactionScope())
            {
                ArchiveModelTransformer.ApplyScale(archive, applyScale.Value.Item1, applyScale.Value.Item2, applyScale.Value.Item3, applyScale.Value.Item4);
            }
            Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);
        }
    }

    private void mergeSimilarAssetsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using (BeginTransactionScope())
        {
            archive.TableManager.MergeTableAssets();
        }
    }

    private async void BuildCollTree(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning)
            return;

        Enum.TryParse(((ToolStripMenuItem)sender).Tag.ToString(), out CollTreeVersion collVer);
        var models = archive.Assets
            .OfType<AssetMODL>()
            .Select(m => (Asset: m, Name: m.assetName, Data: m.Data, Game: m.game, IsNativeData: m.IsNativeData))
            .ToList();

        AsyncOperationOutcome<(List<(AssetMODL Asset, byte[] Data)> BuiltResults, List<string> Skipped)> outcome =
            await asyncOperationHost.RunWithProgressAsync(
                "Building Collision PLG...",
                (progress, ct) =>
                {
                    var results = new List<(AssetMODL Asset, byte[] Data)>(models.Count);
                    var skippedModels = new List<string>();

                    for (int i = 0; i < models.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();

                        var item = models[i];
                        progress.Report(OperationProgress.Create(i, models.Count, item.Name));

                        try
                        {
                            var (newData, _) = AssetRenderWareModel.BuildCollisionTreeData(item.Data, item.Game, item.IsNativeData, collVer, ct);
                            results.Add((item.Asset, newData));
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (NotSupportedException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            skippedModels.Add($"{item.Name} | Reason: {ex.Message}");
                        }

                        progress.Report(OperationProgress.Create(i + 1, models.Count, item.Name));
                    }

                    return Task.FromResult((results, skippedModels));
                },
                cancellable: true,
                initialProgress: OperationProgress.Create(0, models.Count, "Building collision trees..."));

        if (outcome.Error is NotSupportedException notSupportedEx && !IsDisposed)
        {
            MessageBox.Show(notSupportedEx.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
            return;
        }

        if (outcome.Error != null && !IsDisposed)
        {
            MessageBox.Show($"Error building collision tree: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (outcome.Succeeded && !IsDisposed && archive != null)
        {
            var (builtResults, skipped) = outcome.Result;
            using (BeginTransactionScope())
            {
                foreach (var (asset, newData) in builtResults)
                {
                    asset.Data = newData;
                    asset.InvokePropertyChanged(false);
                }
            }

            PopulateAssetListAndComboBox();
            if (skipped.Any())
                MessageBox.Show($"Following models were skipped:\n{string.Join("\n", skipped)}", $"{skipped.Count} models skipped", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
        }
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

        if (hideButtonsToolStripMenuItem.Checked)
        {
            listViewAssets.Size = new System.Drawing.Size(listViewAssets.Size.Width + 81, listViewAssets.Size.Height);
        }
        else
        {
            listViewAssets.Size = new System.Drawing.Size(listViewAssets.Size.Width - 81, listViewAssets.Size.Height);
        }
    }

    private void comboBoxLayers_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (programIsChangingStuff || archive.AutoLayers)
            return;

        findAssetDebounceTimer.Stop();

        bool prevChanging = programIsChangingStuff;
        programIsChangingStuff = true;
        try
        {
            if (SelectedLayerIndex == -1 && !archive.AutoLayers)
            {
                comboBoxLayerTypes.SelectedItem = null;

                comboBoxAssetTypes.Items.Clear();
                comboBoxAssetTypes.SelectedIndex = -1;
                PopulateAssetList();
            }
            else
            {
                ShowSelectedLayerType();
                PopulateAssetListAndComboBox();
            }
        }
        finally
        {
            programIsChangingStuff = prevChanging;
        }
    }

    private void comboBoxLayerTypes_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (programIsChangingStuff || SelectedLayerIndex == -1)
            return;

        using (BeginTransactionScope())
        {
            archive.SetLayerType(SelectedLayerIndex, (LayerType)comboBoxLayerTypes.SelectedItem);
            comboBoxLayers.Items[SelectedLayerIndex] = archive.LayerToString(SelectedLayerIndex);
        }
    }

    private void buttonAddLayer_Click(object sender, EventArgs e)
    {
        try
        {
            int index;
            using (BeginTransactionScope())
            {
                index = archive.AddLayer();
            }

            Invoke(() => SelectedLayerIndex = index);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Unable to add layer: " + ex.Message);
        }
    }

    private void buttonRemoveLayer_Click(object sender, EventArgs e)
    {
        if (SelectedLayerIndex < 0 || SelectedLayerIndex >= archive.LayerCount)
            return;

        int cnt = archive.GetLayerAssetIDs(SelectedLayerIndex).Count();
        if (cnt > 0 &&
            MessageBox.Show($"Are you sure you want to delete this layer with {cnt} assets?", "Warning",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.No)
            return;

        var index = SelectedLayerIndex;
        using (BeginTransactionScope())
        {
            archive.RemoveLayer(index);
        }

        int nextLayerIndex = ArchiveEditorLayerAndImportHelper.ClampLayerSelectionAfterRemoval(index, archive.LayerCount);
        refreshCoordinator.RequestedLayerIndex = nextLayerIndex;
        Invoke(() =>
        {
            if (nextLayerIndex == -1)
                SelectedLayerIndex = -1;
            else if (ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                archive.AutoLayers,
                nextLayerIndex,
                comboBoxLayers.Items.Count,
                out int safeLayerIndex))
                SelectedLayerIndex = safeLayerIndex;
        });
    }

    private void buttonArrowUp_Click(object sender, EventArgs e)
    {
        using (BeginTransactionScope())
        {
            var selected = SelectedLayerIndex;
            if (archive.MoveLayerUp(selected))
                Invoke(() => SelectedLayerIndex = selected - 1);
        }
    }

    private void buttonArrowDown_Click(object sender, EventArgs e)
    {
        using (BeginTransactionScope())
        {
            var selected = SelectedLayerIndex;
            if (archive.MoveLayerDown(selected))
                Invoke(() => SelectedLayerIndex = selected + 1);
        }
    }

    private void comboBoxAssetTypes_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (!programIsChangingStuff && comboBoxAssetTypes.SelectedIndex != -1)
            PopulateAssetList(((AssetTypeContainer)comboBoxAssetTypes.SelectedItem).assetType);
    }

    private void textBoxFindAsset_TextChanged(object sender, EventArgs e)
    {
        if (archive == null)
            return;

        findAssetDebounceTimer.Stop();
        findAssetDebounceTimer.Start();
    }

    private void FindAssetDebounceTimer_Tick(object sender, EventArgs e)
    {
        findAssetDebounceTimer.Stop();
        ApplyAssetSearchFilter();
    }

    private void ApplyAssetSearchFilter()
    {
        if (archive == null)
            return;

        AssetHostSearchResult searchResult = AssetListController.FilterHosts(
            textBoxFindAsset.Text,
            archive.Hosts,
            archive.ContainsAsset,
            archive.GetHost,
            GetAssetTypeDisplayName);

        if (searchResult.IsEmptyQuery)
        {
            textBoxFindAsset.BackColor = defaultColor;
            PopulateAssetList();
            return;
        }

        textBoxFindAsset.BackColor = searchResult.HasInvalidAssetId ? System.Drawing.Color.Red : defaultColor;

        bool prevChanging = programIsChangingStuff;
        programIsChangingStuff = true;
        try
        {
            if (!archive.AutoLayers && searchResult.Hosts.Count != 0)
                comboBoxLayers.SelectedIndex = -1;

            if (comboBoxAssetTypes.Items.Count > 0)
                comboBoxAssetTypes.SelectedIndex = 0;
        }
        finally
        {
            programIsChangingStuff = prevChanging;
        }

        PopulateAssetList(null, searchResult.Hosts);
    }

    private void checkBoxTemplateFocus_Click(object sender, EventArgs e)
    {
        SetTargetedOn();
    }

    private void checkBoxTemplateFocus_CheckedChanged(object sender, EventArgs e)
    {
        if (checkBoxTemplateFocus.Checked)
        {
            if (Program.IsDarkMode)
            {
                checkBoxTemplateFocus.BackColor = System.Drawing.Color.DarkGreen;
            }
            else
            {
                checkBoxTemplateFocus.BackColor = System.Drawing.Color.LightGreen;
            }
        }
        else
        {
            if (Program.IsDarkMode)
            {
                checkBoxTemplateFocus.BackColor = System.Drawing.SystemColors.Control;
            }
            else
            {
                checkBoxTemplateFocus.BackColor = System.Drawing.SystemColors.ActiveBorder;
            }
        }
    }

    private void buttonImportAsset_Click(object sender, EventArgs e)
    {
        if (!archive.AutoLayers && SelectedLayerIndex == -1)
            return;

        AssetRecord record = AssetHeader.GetAsset(archive.Game, archive.Platform);

        if (record != null)
        {
            while (archive.ContainsAsset(record.AssetID))
            {
                var result = MessageBox.Show($"Archive already contains asset with id [{record.AssetID:X8}]. Do you wish to overwrite it? Select 'No' to try again, or 'Cancel' to discard changes.", "Asset already exists", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (result == DialogResult.Yes)
                    break;
                else if (result == DialogResult.No)
                    record = AssetHeader.GetAsset(record.Game ?? archive.Game, record.Platform ?? archive.Platform, record);
                else if (result == DialogResult.Cancel)
                    return;
                if (record == null)
                    return;
            }

            if (!ConfirmAssetTypes([record.AssetKind]))
                return;

            var asset = AssetService.ConvertRecordToAsset(record, true, out _);

            using (BeginTransactionScope())
            {
                archive.AddNewAsset(asset, SelectedLayerIndex);
            }

            SetSelectedAsset(asset);
        }
    }

    private void buttonDuplicate_Click(object sender, EventArgs e)
    {
        if (selectionManager.SelectedAssetCount == 0)
            return;

        var duplicated = clipboardAndTemplateCoordinator.PrepareDuplicateAssets(
            selectionManager.SelectedAssets,
            archive.Platform,
            archive.GetLayerFromAssetID,
            archive.ContainsAsset,
            UpdateReferencesOnCopy);

        using (BeginTransactionScope())
        {
            foreach (var (asset, layerIndex) in duplicated)
                archive.AddNewAsset(asset, layerIndex);
        }
        SetSelectedAssets(duplicated.Select(d => d.asset));
    }

    private void buttonCopy_Click(object sender, EventArgs e)
    {
        if (!HasSelectedAssets)
            return;

        clipboardAndTemplateCoordinator.CopyAssetsToClipboard(
            selectionManager.SelectedAssets,
            PressedKeys.Contains(Keys.ShiftKey),
            archive.Platform,
            archive.GetSoundData);
    }

    private void buttonPaste_Click(object sender, EventArgs e)
    {
        PasteAssets();
    }

    private void ButtonRemoveAsset_Click(object sender, EventArgs e)
    {
        using (BeginTransactionScope())
        {
            RemoveAssets(selectionManager.SelectedAssetIDs);
        }
    }

    private int currentView = -1;

    private void buttonView_Click(object sender, EventArgs e)
    {
        var assets = selectionManager.SelectedAssets.OfType<IPositionableAsset>()
            .Where(asset => asset is not AssetSFX { PlayIn3D: false })
            .ToArray();
        if (assets.Length == 0)
            return;
        currentView++;
        if (currentView >= assets.Length)
            currentView = 0;
        Program.Renderer.Camera.ShowAssetOnViewport(assets[currentView], Program.Renderer.Assets);
    }

    private async void buttonExportRaw_Click(object sender, EventArgs e)
    {
        if (ioCoordinator.IsRunning || archive == null || listViewAssets.SelectedItems.Count == 0)
            return;

        var selected = selectionManager.SelectedHosts.ToList();
        if (selected.Count == 0)
            return;

        Platform platform = archive.Platform;
        if (selected.Count == 1)
        {
            var host = selected[0];
            var assetFileName = host.AssetName;

            // Check to see if the extension is '.anm' and use 'assetFileName'
            if (Path.GetExtension(host.AssetFileName).ToLower().Equals(".anm") && !string.IsNullOrWhiteSpace(host.AssetFileName))
                assetFileName = Path.GetFileName(host.AssetFileName);

            using SaveFileDialog saveFileDialog = new SaveFileDialog()
            {
                FileName = assetFileName
            };
            if (saveFileDialog.ShowDialog(this) != DialogResult.OK)
                return;

            string targetFileName = saveFileDialog.FileName;
            ArchiveIoOutcome<bool> outcome = await ioCoordinator.RunAsync(
                "Export Raw Asset",
                (_, _) =>
                {
                    var data = host.ToAssetRecord(archive.Game, platform).Data;
                    File.WriteAllBytes(targetFileName, data);
                    return Task.CompletedTask;
                },
                cancellable: false,
                initialProgress: OperationProgress.Indeterminate($"Exporting {assetFileName}..."));

            if (outcome.Error != null && !IsDisposed)
                MessageBox.Show("Unable to export asset raw data: " + outcome.Error.Message);
        }
        else
        {
            using FolderBrowserDialog folderBrowserDialog = new FolderBrowserDialog();
            if (folderBrowserDialog.ShowDialog(this) != DialogResult.OK)
                return;

            string outputFolder = folderBrowserDialog.SelectedPath;
            var exportItems = selected.Select(host =>
            {
                var assetFileName = host.AssetName;
                // Check to see if the extension is '.anm' and use 'assetFileName'
                if (Path.GetExtension(host.AssetFileName).ToLower().Equals(".anm") && !string.IsNullOrWhiteSpace(host.AssetFileName))
                    assetFileName = Path.GetFileName(host.AssetFileName);
                return (Host: host, FileName: assetFileName);
            }).ToList();

            var errors = new List<string>();
            ArchiveIoOutcome<bool> outcome = await ioCoordinator.RunAsync(
                "Export Raw Assets",
                (progress, ct) =>
                {
                    for (int i = 0; i < exportItems.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var item = exportItems[i];
                        progress.Report(OperationProgress.Create(i, exportItems.Count, item.FileName));
                        try
                        {
                            var data = item.Host.ToAssetRecord(archive.Game, platform).Data;
                            File.WriteAllBytes(Path.Combine(outputFolder, item.FileName), data);
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"Unable to export {item.FileName}: {ex.Message}");
                        }
                        progress.Report(OperationProgress.Create(i + 1, exportItems.Count, item.FileName));
                    }
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Create(0, exportItems.Count, "Exporting raw assets..."));

            if (outcome.Error != null && !IsDisposed)
                MessageBox.Show("Unable to export asset raw data: " + outcome.Error.Message);
            else if (errors.Count > 0 && !IsDisposed)
                MessageBox.Show(string.Join("\n", errors), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void buttonEditHeader_Click(object sender, EventArgs e)
    {
        var host = selectionManager.SelectedHosts.FirstOrDefault();
        if (host != null)
            EditHeader(host);
    }

    private void buttonEditData_Click(object sender, EventArgs e)
    {
        OpenInternalEditors();
    }

    private void buttonMultiEdit_Click(object sender, EventArgs e)
    {
        Program.EditorManager.OpenMultiAssetEditor(selectionManager.SelectedAssets, MousePosition);
    }

    private void CancelPendingSelectionUpdate()
    {
        selectionUpdatePending = false;
        pendingClearOtherEditors = true;
        selectionUpdateGeneration++;
    }

    private void listViewAssets_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (programIsChangingStuff)
            return;

        bool shouldClearOthers = !PressedKeys.Contains(Keys.ControlKey) && !PressedKeys.Contains(Keys.ShiftKey);
        if (!selectionUpdatePending)
        {
            selectionUpdatePending = true;
            pendingClearOtherEditors = shouldClearOthers;
            int generation = selectionUpdateGeneration;

            if (IsHandleCreated)
                BeginInvoke(() => ApplyListViewSelectionChanged(generation));
            else
                ApplyListViewSelectionChanged(generation);
        }
        else if (!shouldClearOthers)
        {
            pendingClearOtherEditors = false;
        }
    }

    private void ApplyListViewSelectionChanged(int generation)
    {
        if (generation != selectionUpdateGeneration)
            return;

        selectionUpdatePending = false;
        bool clearOtherEditors = pendingClearOtherEditors;
        pendingClearOtherEditors = true;

        if (IsDisposed || archive == null)
            return;

        toolStripStatusLabelSelectionCount.Text = $"{listViewAssets.SelectedItems.Count}/{listViewAssets.Items.Count} assets selected";

        if (clearOtherEditors)
            foreach (var ae in Program.ArchiveEditors.Where(ae => ae != this))
                ae.ClearSelectedAssets();

        selectionManager.SetSelected(listViewAssets.SelectedItems.Cast<ListViewItem>().Select(item => archive.GetHost((uint)item.Tag)));

        SetMenuItemsEnabled();
    }

    private void listViewAssets_ItemCheck(object sender, ItemCheckEventArgs e)
    {
        if (programIsChangingStuff)
            return;

        if (archive.TryGetHost((uint)listViewAssets.Items[e.Index].Tag, out AssetHost host))
            host.IsInvisible = e.NewValue != CheckState.Checked;
    }

    private void listViewAssets_ColumnClick(object sender, ColumnClickEventArgs e)
    {
        AssetSortState sortState = assetListController.ToggleSortColumn(e.Column);

        listViewAssets.ListViewItemSorter = new AssetListViewSorter(sortState.Column, sortState.ReverseSorting);
        listViewAssets.Sort();

        for (int i = 0; i < listViewAssets.Columns.Count; i++)
            listViewAssets.Columns[i].Text = AssetListController.FormatColumnHeader(listViewAssets.Columns[i].Text, i == sortState.Column, sortState.ReverseSorting);
    }

    private void listViewAssets_MouseDown(object sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            contextMenuStrip_ListBoxAssets.Show(listViewAssets.PointToScreen(e.Location));
        }
    }

    private void TemplateToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var template = (AssetTemplate)((ToolStripItem)sender).Tag;
        Vector3 Position = Program.Renderer.Camera.Position + 3 * Program.Renderer.Camera.Forward;
        PlaceTemplate(template, Position);
    }

    private void ToolStripMenuItem_CreateGroup_Click(object sender, EventArgs e)
    {
        AssetGRUP group;
        using (BeginTransactionScope())
        {
            var ids = selectionManager.SelectedAssetIDs.ToList();
            group = (AssetGRUP)AssetFactory.GenerateTemplate(archive.Game, archive.Platform, archive.ContainsAsset, AssetTemplate.Group, position: new Vector3())[0];
            group.AddItems([.. ids]);
            archive.AddNewAsset(group, SelectedLayerIndex);
        }
        SetSelectedAsset(group);
    }

    private void copyAssetNamesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var names = SelectedHosts.Select(h => h.AssetName);
        Clipboard.SetText($"\"{string.Join("\", \"", names)}\"");
    }


    public event Action TransactionBegin;
    public void BeginTransaction() => TransactionBegin?.Invoke();
    public event Action TransactionEnd;
    public void EndTransaction() => TransactionEnd?.Invoke();
    public TransactionScope BeginTransactionScope() => new(BeginTransaction, EndTransaction);

    internal event Action<ArchiveRefreshKind> ArchiveStateChanged;

    private void ArchiveSubscriptions()
    {
        var initialAutocomplete = new AutoCompleteStringCollection();
        initialAutocomplete.AddRange(archive.Hosts.Select(h => h.AssetName).ToArray());
        textBoxFindAsset.AutoCompleteCustomSource = initialAutocomplete;

        archive.Subscriber.SubscribeToArchiveHeaderSet((_, _, _, _) => NotifyArchiveStateChanged(ArchiveRefreshKind.None));
        archive.Subscriber.SubscribeToModDateSet((_) => NotifyArchiveStateChanged(ArchiveRefreshKind.None));

        archive.Subscriber.SubscribeToAutoLayersChanged((_) => NotifyArchiveStateChanged(ArchiveRefreshKind.Layout | ArchiveRefreshKind.Menus));
        archive.Subscriber.SubscribeToLayerAdded((_) => NotifyArchiveStateChanged(ArchiveRefreshKind.LayerList | ArchiveRefreshKind.Menus));
        archive.Subscriber.SubscribeToLayerRemoved((_) => NotifyArchiveStateChanged(ArchiveRefreshKind.LayerList | ArchiveRefreshKind.Menus));
        archive.Subscriber.SubscribeToLayerSwapped((_, _) => NotifyArchiveStateChanged(ArchiveRefreshKind.LayerList | ArchiveRefreshKind.Menus));
        archive.Subscriber.SubscribeToLayerTypeChanged((_, _) => NotifyArchiveStateChanged(ArchiveRefreshKind.LayerMetadata | ArchiveRefreshKind.Menus));
        archive.Subscriber.SubscribeToLayerRenamed((_, _) => NotifyArchiveStateChanged(ArchiveRefreshKind.LayerMetadata | ArchiveRefreshKind.Menus));
        archive.Subscriber.SubscribeToLayerIndicesSet((_) => NotifyArchiveStateChanged(ArchiveRefreshKind.LayerList | ArchiveRefreshKind.Menus));
        archive.Subscriber.SubscribeToLayerAssetAdded((_, assetID) => NotifyArchiveStateChanged(ArchiveRefreshKind.LayerMetadata, assetID, true));
        archive.Subscriber.SubscribeToLayerAssetRemoved((_, assetID) => NotifyArchiveStateChanged(ArchiveRefreshKind.LayerMetadata, assetID, false));

        archive.Subscriber.SubscribeToHostAdded((host) =>
        {
            NotifyArchiveStateChanged(ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete | ArchiveRefreshKind.Menus, host.AssetID, true, host.AssetName);
            if (host.LegacyAsset is Asset asset)
            {
                RunOnUiThreadIfNeeded(() => Program.EditorManager.TryRebindAssetEditor(archive, asset));
                historyManager.AddAsset(asset);
                if (asset is IPositionableAsset positionableAsset)
                    RefreshReferencedTransformMatrices(positionableAsset);
                asset.PropertyChanged += (hard) => AssetPropertyChanged(asset, hard);
            }
        });

        archive.Subscriber.SubscribeToHostRemoved((host, _) =>
        {
            NotifyArchiveStateChanged(ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete | ArchiveRefreshKind.Menus, host.AssetID, false, host.AssetName);
            selectionManager.Unselect(host);
            if (host.LegacyAsset is Asset asset)
            {
                historyManager.RemoveAsset(asset.assetID);
                if (asset is AssetRWTX rwtx)
                    Program.TextureManager.RemoveTexture(rwtx.Name, archive, rwtx.assetID);
                if (!Program.EditorManager.IsAssetDataSwap(archive, asset))
                    RunOnUiThreadIfNeeded(() => Program.EditorManager.CloseEditor(asset));
            }
        });

        foreach (var host in archive.Hosts)
            if (host.LegacyAsset is Asset asset)
                asset.PropertyChanged += (hard) => AssetPropertyChanged(asset, hard);

        TransactionBegin = null;
        TransactionEnd = null;
        TransactionBegin += () => Program.UndoBuffer.BeginTransaction(this);
        TransactionEnd += () => Program.UndoBuffer.EndTransaction(this);

        archive.Subscriber.SetupUndoBuffer(this, WinFormsArchiveHost.Instance.Undo);
        Program.ArchiveManager.NotifyAssetReferencesChanged();
    }

    private void RunOnUiThreadIfNeeded(Action action)
    {
        if (IsDisposed)
            return;

        if (InvokeRequired)
        {
            if (IsHandleCreated)
                BeginInvoke(action);
            return;
        }

        action();
    }

    private T InvokeOnUiThread<T>(Func<T> func)
    {
        if (!InvokeRequired)
            return func();

        return (T)Invoke(func);
    }

    internal void NotifyArchiveStateChanged(ArchiveRefreshKind refreshKind = ArchiveRefreshKind.Menus, uint? assetID = null, bool? added = null, string assetName = null)
    {
        refreshCoordinator.RecordAssetMutation(assetID, added, assetName);

        ArchiveStateChanged?.Invoke(refreshKind);
        LinkEditor.InvalidateAutocompleteCache();
        if (refreshKind.HasFlag(ArchiveRefreshKind.AssetMutations))
            Program.ArchiveManager.NotifyAssetReferencesChanged();
    }

    private void HandleArchiveStateChanged(ArchiveRefreshKind refreshKind)
    {
        if (InvokeRequired)
        {
            if (!IsDisposed)
                BeginInvoke(() => HandleArchiveStateChanged(refreshKind));
            return;
        }

        UnsavedChanges = true;
        refreshCoordinator.RequestRefresh(refreshKind);
    }

    private void RefreshArchiveView(
        ArchiveRefreshKind refreshKind,
        IReadOnlyList<uint> addedAssetIDs,
        IReadOnlyList<uint> removedAssetIDs,
        IReadOnlyList<string> addedAutocompleteNames,
        IReadOnlyList<string> removedAutocompleteNames)
    {
        if (archive == null || IsDisposed)
            return;

        if (refreshKind.HasFlag(ArchiveRefreshKind.Autocomplete))
            RefreshAutocompleteSource(addedAutocompleteNames, removedAutocompleteNames);

        bool refreshSelection = refreshKind.HasFlag(ArchiveRefreshKind.LayerList)
            || refreshKind.HasFlag(ArchiveRefreshKind.AssetMutations)
            || refreshKind.HasFlag(ArchiveRefreshKind.Layout);
        var selectedHosts = refreshSelection ? SelectedHosts.ToList() : null;
        int selectedLayer = refreshCoordinator.ConsumeRequestedLayerIndex(SelectedLayerIndex);
        bool layoutChanged = refreshKind.HasFlag(ArchiveRefreshKind.Layout)
            || autoLayersToolStripMenuItem.Checked != archive.AutoLayers;

        if (layoutChanged)
        {
            SetAutoLayers();
        }
        else if (!archive.AutoLayers && refreshKind.HasFlag(ArchiveRefreshKind.LayerList))
        {
            PopulateLayerComboBox();
            if (selectedLayer >= 0 && selectedLayer < comboBoxLayers.Items.Count)
                SelectedLayerIndex = selectedLayer;
            else
                SelectFirstLayer();
            if (SelectedLayerIndex >= 0)
                ShowSelectedLayerType();
        }

        if (!archive.AutoLayers && refreshKind.HasFlag(ArchiveRefreshKind.LayerMetadata))
            RefreshLayerLabels();

        if (!archive.AutoLayers && refreshKind.HasFlag(ArchiveRefreshKind.AssetMutations) && !refreshKind.HasFlag(ArchiveRefreshKind.LayerList))
            RefreshLayerLabels();

        if (!layoutChanged && refreshKind.HasFlag(ArchiveRefreshKind.LayerList))
            PopulateAssetListAndComboBox();
        else if (!layoutChanged && refreshKind.HasFlag(ArchiveRefreshKind.AssetMutations))
            RefreshAssetMutations(addedAssetIDs, removedAssetIDs);

        if (refreshSelection && !refreshCoordinator.ConsumeSkipNextSelectionRefresh())
            SetSelectedHosts(selectedHosts);
        else
            refreshCoordinator.SkipNextSelectionRefresh = false;
        if (refreshSelection || refreshKind.HasFlag(ArchiveRefreshKind.Layout))
            SetupAssetVisibilityButtons();
        if (refreshKind.HasFlag(ArchiveRefreshKind.Menus) || refreshSelection || refreshKind.HasFlag(ArchiveRefreshKind.Layout))
            SetMenuItemsEnabled();
    }

    private void RefreshAutocompleteSource(
        IReadOnlyList<string> addedAutocompleteNames,
        IReadOnlyList<string> removedAutocompleteNames)
    {
        if (addedAutocompleteNames.Count == 0 && removedAutocompleteNames.Count == 0)
            return;

        if (removedAutocompleteNames.Count == 0)
        {
            textBoxFindAsset.AutoCompleteCustomSource.AddRange(addedAutocompleteNames.ToArray());
            return;
        }

        var updatedSource = new AutoCompleteStringCollection();
        updatedSource.AddRange(archive.Hosts.Select(h => h.AssetName).ToArray());
        textBoxFindAsset.AutoCompleteCustomSource = updatedSource;
    }

    private bool suppressAssetPropertyChanged = false;

    public void AssetPropertyChanged(Asset asset, bool hard)
    {
        if (suppressAssetPropertyChanged)
            return;

        historyManager.FlushChangesToUndoBuffer(this, asset, hard);
        if (asset is AssetRWTX rwtx)
            TextureConverter.EnableTextureForDisplay(rwtx);
        if (asset is IPositionableAsset positionableAsset)
            RefreshReferencedTransformMatrices(positionableAsset);
        UpdateListView(asset);
        NotifyArchiveStateChanged();
    }

    internal void CommitAssetPropertyChanges(IEnumerable<Asset> assets, bool hard = false)
    {
        if (archive == null || assets == null)
            return;

        var hosts = new List<AssetHost>();
        foreach (var asset in assets)
        {
            if (asset == null || !archive.ContainsAsset(asset.assetID))
                continue;

            hosts.Add(archive.TryGetHost(asset.assetID, out var existingHost)
                ? existingHost
                : AssetHost.FromLegacy(asset, archive.Platform, asset.alignment));
        }

        CommitAssetPropertyChanges(hosts, hard);
    }

    internal void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard = false)
    {
        if (archive == null || hosts == null)
            return;

        var updatedHosts = new Dictionary<uint, AssetHost>();
        var movedAssetIDs = new HashSet<uint>();
        var movedMarkerIDs = new HashSet<uint>();

        foreach (var host in hosts)
        {
            if (host == null || !archive.ContainsAsset(host.AssetID))
                continue;

            if (updatedHosts.TryAdd(host.AssetID, host))
            {
                var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
                if (adapter != null && adapter.IsPositionable)
                {
                    movedAssetIDs.Add(host.AssetID);
                    if (adapter.IsMarker)
                        movedMarkerIDs.Add(host.AssetID);
                }
            }
        }

        if (updatedHosts.Count == 0)
            return;

        suppressAssetPropertyChanged = true;
        try
        {
            foreach (var host in updatedHosts.Values)
            {
                historyManager?.FlushChangesToUndoBuffer(this, host, hard);
                if (host.LegacyAsset is AssetRWTX rwtx)
                    TextureConverter.EnableTextureForDisplay(rwtx);
                host.NotifyAssetChanged(hard);
            }
        }
        finally
        {
            suppressAssetPropertyChanged = false;
        }

        if (movedAssetIDs.Count > 0)
            RefreshReferencedTransformMatrices(movedAssetIDs, movedMarkerIDs);

        UpdateListView(updatedHosts.Values);
        NotifyArchiveStateChanged();
    }

    internal void CollectReferencedTransformAssets(
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        ICollection<Asset> destination)
    {
        if (archive == null)
            return;

        GizmoTransformMath.CollectReferencedTransformAssets(archive.Assets, movedAssetIDs, movedMarkerIDs, destination);
    }

    internal void CollectReferencedTransformHosts(
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        ICollection<AssetHost> destination)
    {
        if (archive == null)
            return;

        GizmoTransformMath.CollectReferencedTransformHosts(archive.Hosts, movedAssetIDs, movedMarkerIDs, destination);
    }

    internal void RefreshReferencedTransformMatrices(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs)
    {
        if (archive == null || Program.Renderer == null || movedAssetIDs == null || movedAssetIDs.Count == 0)
            return;

        var dependents = new List<AssetHost>();
        GizmoTransformMath.CollectReferencedTransformHosts(archive.Hosts, movedAssetIDs, movedMarkerIDs, dependents);
        for (int i = 0; i < dependents.Count; i++)
            Program.Renderer.Assets.RecalculateTransformation(dependents[i].AssetID);
    }

    internal void RefreshReferencedTransformMatrices(IPositionableAsset asset)
    {
        if (archive == null || Program.Renderer == null || asset == null)
            return;

        foreach (var sfx in archive.Assets.OfType<AssetSFX>().Where(sfx => sfx.UseAttach && sfx.Attach == asset.assetID))
            Program.Renderer.Assets.RecalculateTransformation(sfx.assetID);

        if (asset is AssetMRKR marker)
            foreach (var teleport in archive.Assets.OfType<DynaGObjectTeleport>().Where(teleport => teleport.Marker == marker.assetID))
                Program.Renderer.Assets.RecalculateTransformation(teleport.assetID);
    }

    public void SubscribeToSelectionChanged(Action action) =>
        selectionManager.SelectionChanged += action;

    public void UnsubscribeFromSelectionChanged(Action action) =>
        selectionManager.SelectionChanged -= action;

    public void SubscribeToSelectedAssetsCollectionChanged(Action action) =>
        SubscribeToSelectionChanged(action);

    public void UnsubscribeFromSelectedAssetsCollectionChanged(Action action) =>
        UnsubscribeFromSelectionChanged(action);

    private static readonly HashSet<ErrorReason> errorsToIgnore = [ErrorReason.NoError, ErrorReason.NoData, ErrorReason.SkipBuildTesting];

    /// <summary>
    /// Opens a HIP file from the specified path.
    /// </summary>
    /// <param name="fileName">The HIP file to open</param>
    /// <param name="knownPlatform">The plataform which should be used in case one cannot be detected from the HIP file</param>
    private void OpenFile(string fileName, Platform? knownPlatform = null)
    {
        DisposeArchive(true);
        var progressBar = new ProgressBar("Opening " + Path.GetFileName(fileName));
        bool previousPause = Program.Renderer.Assets.PauseMatrixRecalculation;
        try
        {
            progressBar.Show(this);

            Program.Renderer.Assets.PauseMatrixRecalculation = true;

            var openResult = Archive.Open(fileName, new ArchiveOpenOptions
            {
                Subscriptions = true,
                KnownPlatform = knownPlatform,
                ResolveUnknownGame = ChooseGame.GetGame,
                ResolveUnknownPlatform = ChoosePlatformDialog.GetPlatform,
                ProgressBar = progressBar,
                Host = WinFormsArchiveHost.Instance
            });

            ApplyOpenResult(fileName, openResult);
        }
        catch (Exception e)
        {
            MessageBox.Show($"There was an error opening the archive: {e.Message}");
        }
        finally
        {
            Program.Renderer.Assets.PauseMatrixRecalculation = previousPause;
            OnEditorUpdate();
            progressBar.Close();
        }
    }

    public async Task<bool> OpenFileAsync(
        string fileName,
        Platform? knownPlatform = null,
        bool notifyEditorUpdate = true,
        bool showErrorDialog = true,
        CancellationToken cancellationToken = default)
    {
        if (ioCoordinator.IsRunning)
            return false;

        DisposeArchive(true);
        bool previousPause = Program.Renderer.Assets.PauseMatrixRecalculation;
        Program.Renderer.Assets.PauseMatrixRecalculation = true;

        try
        {
            string displayName = Path.GetFileName(fileName);
            ArchiveIoOutcome<ArchiveOpenResult> outcome = await ioCoordinator.RunAsync(
                "Opening " + displayName,
                (progress, ct) =>
                {
                    var progressAdapter = ArchiveIoCoordinator.CreateProgressBarAdapter(progress, ct, displayName);
                    var result = Archive.Open(fileName, new ArchiveOpenOptions
                    {
                        Subscriptions = true,
                        KnownPlatform = knownPlatform,
                        ResolveUnknownGame = () => InvokeOnUiThread(ChooseGame.GetGame),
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
                return false;

            if (outcome.Error != null)
            {
                if (showErrorDialog && !IsDisposed)
                    MessageBox.Show($"There was an error opening the archive: {outcome.Error.Message}");
                return false;
            }

            if (IsDisposed)
            {
                outcome.Result?.Archive?.Dispose();
                return false;
            }

            ApplyOpenResult(fileName, outcome.Result);
            return true;
        }
        finally
        {
            Program.Renderer.Assets.PauseMatrixRecalculation = previousPause;
            if (notifyEditorUpdate && !IsDisposed)
                OnEditorUpdate();
        }
    }

    private void ApplyOpenResult(string fileName, ArchiveOpenResult openResult)
    {
        if (openResult.VersionMismatchWarning is { } mismatch)
            MessageBox.Show($"Expected: {mismatch.ExpectedVersion}\nGot: {mismatch.ActualVersion}\nAdditional data will be skipped", "Newer HIPB version detected", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        archive = openResult.Archive;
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

    public bool Save()
    {
        SoundUtility_vgmstream.StopSound();

        if (archive.CurrentFilePath == null)
            return SaveAs();
        else
        {
            if (!SaveArchive())
                return false;

            UnsavedChanges = false;
            _updateFilesizeStatusBarItem();
        }

        return true;
    }

    public async Task<bool> SaveAsync(CancellationToken cancellationToken = default)
    {
        if (archive == null || ioCoordinator.IsRunning)
            return false;

        SoundUtility_vgmstream.StopSound();

        if (archive.CurrentFilePath == null)
            return await SaveAsAsync(cancellationToken);

        if (!await SaveArchiveAsync(cancellationToken: cancellationToken))
            return false;

        if (!IsDisposed)
        {
            UnsavedChanges = false;
            _updateFilesizeStatusBarItem();
        }

        return true;
    }

    private bool SaveAs()
    {
        using SaveFileDialog saveFileDialog = new SaveFileDialog()
        {
            FileName = archive.CurrentFilePath,
            Filter = "HIP/HOP Files|*.hip;*.hop",
            Title = "Please choose a HIP or HOP file to save as"
        };
        if (saveFileDialog.ShowDialog() == DialogResult.OK)
        {
            if (!SaveArchive(saveFileDialog.FileName))
                return false;

            ApplySaveAsUiUpdate(saveFileDialog.FileName);
            return true;
        }

        return false;
    }

    private async Task<bool> SaveAsAsync(CancellationToken cancellationToken = default)
    {
        if (archive == null || ioCoordinator.IsRunning)
            return false;

        using SaveFileDialog saveFileDialog = new SaveFileDialog()
        {
            FileName = archive.CurrentFilePath,
            Filter = "HIP/HOP Files|*.hip;*.hop",
            Title = "Please choose a HIP or HOP file to save as"
        };
        if (saveFileDialog.ShowDialog(this) != DialogResult.OK)
            return false;

        if (!await SaveArchiveAsync(saveFileDialog.FileName, cancellationToken))
            return false;

        if (!IsDisposed)
            ApplySaveAsUiUpdate(saveFileDialog.FileName);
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

        if (archive == null)
            return false;

        target = path ?? archive.CurrentFilePath;
        bool? shouldCreateBackup = CreateBackupWhenSaving;
        if (!File.Exists(target))
            shouldCreateBackup ??= false;

        if (!shouldCreateBackup.HasValue)
        {
            string localFileName = Path.GetFileName(target);
            var result = System.Windows.Forms.MessageBox.Show(this,
                $"Saving {localFileName}.\nWould you like to create a backup as {localFileName}.bak?\nYou can change the default behavior in Options.",
                "Create Backup", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
            if (result != DialogResult.Yes && result != DialogResult.No)
                return false;
            shouldCreateBackup = result == DialogResult.Yes;
        }

        createBackup = shouldCreateBackup.Value;
        return true;
    }

    private bool SaveArchive(string path = null)
    {
        if (!TryResolveSaveTargetAndBackup(path, out string target, out bool createBackup))
            return false;

        try
        {
            archive.Save(target, createBackup);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error saving archive: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private async Task<bool> SaveArchiveAsync(string path = null, CancellationToken cancellationToken = default)
    {
        if (!TryResolveSaveTargetAndBackup(path, out string target, out bool createBackup))
            return false;

        string fileName = Path.GetFileName(target);
        ArchiveIoOutcome<bool> outcome = await ioCoordinator.RunAsync(
            $"Saving {fileName}",
            (_, _) =>
            {
                archive.Save(target, createBackup);
                return Task.CompletedTask;
            },
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate($"Saving {fileName}..."),
            cancellationToken: cancellationToken);

        if (outcome.Error != null && !IsDisposed)
        {
            MessageBox.Show($"Error saving archive: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        return outcome.Succeeded;
    }

    public void DisposeArchive(bool showProgressBar = false)
    {
        findAssetDebounceTimer.Stop();
        CancelPendingSelectionUpdate();

        if (archive == null)
            return;
        ProgressBar progressBar = null;
        if (showProgressBar)
        {
            progressBar = new ProgressBar("Closing Archive");
            progressBar.SetProgressBar(0, archive.AssetCount, 1);
            progressBar.Show(this);
            archive.Subscriber.SubscribeToAssetRemoved((assetID, _) => progressBar.PerformStep());
        }

        refreshCoordinator.ClearPending();
        textBoxFindAsset.AutoCompleteCustomSource.Clear();

        Program.UndoBuffer.RemoveActionsOfArchive(this);

        var textureManager = Program.TextureManager;
        textureManager?.BeginTextureUpdates();
        try
        {
            archive.Dispose();
        }
        finally
        {
            textureManager?.EndTextureUpdates();
        }
        archive = null;
        historyManager?.Dispose();
        historyManager = null;
        UpdateFilePathStatus();
        Program.ArchiveManager.NotifyAssetReferencesChanged();
        progressBar?.Close();
    }

    public void CloseArchiveEditor()
    {
        asyncOperationHost.Cancel();
        asyncOperationHost.Dispose();
        ioCoordinator.Cancel();
        ioCoordinator.Dispose();
        operationRunner.Cancel();
        operationRunner.Dispose();

        if (AssetListDocked)
            Program.MainForm.UndockAssetList();

        if (verifyResult != null)
            if (!verifyResult.IsDisposed)
                verifyResult.Close();

        DisposeArchive(true);

        Program.MainForm?.CloseArchiveEditor(this);
        Program.MainForm?.UpdateTitleBar();
        isClosingEditor = true;
        try
        {
            Close();
        }
        finally
        {
            isClosingEditor = false;
        }
        OnEditorUpdate();
    }

    public string GetCurrentFilePath()
    {
        if (string.IsNullOrWhiteSpace(archive?.CurrentFilePath))
            return "Empty";
        return archive.CurrentFilePath;
    }

    /// <summary>
    /// Updates the status bar to display the archive's filsize.
    /// </summary>
    private void _updateFilesizeStatusBarItem()
    {
        if (GetCurrentFilePath() == "Empty")
            return;

        long filesizeBytes = new FileInfo(GetCurrentFilePath()).Length;

        toolStripStatusLabelFileSize.Text = ConvertSize(filesizeBytes);
    }

    public static string ConvertSize(int size) => ArchiveSizeFormatter.FormatSize(size);
    public static string ConvertSize(long size) => ArchiveSizeFormatter.FormatSize(size);

    internal void SetMenuItemsEnabled()
    {
        if (archive == null)
            return;

        legacySaveToolStripMenuItem.Enabled = true;
        saveToolStripMenuItem.Enabled = true;
        saveAsToolStripMenuItem.Enabled = true;
        convertArchiveToolStripMenuItem.Enabled = true;
        layersToolStripMenuItem.Enabled = true;
        autoLayersToolStripMenuItem.Enabled = true;
        buildLayersToolStripMenuItem.Enabled = true;
        buildLegacyToolStripMenuItem.Enabled = true;
        mergeSimilarAssetsToolStripMenuItem.Enabled = true;
        applyScaleToolStripMenuItem.Enabled = true;
        verifyArchiveToolStripMenuItem.Enabled = true;
        hipHopFileToolStripMenuItem.Enabled = true;
        importHipArchiveToolStripMenuItem.Enabled = true;
        exportAssetsIniToolStripMenuItem.Enabled = true;
        texturesToolStripMenuItem.Enabled = true;
        soundsToolStripMenuItem.Enabled = true;
        addLayerToolStripMenuItem.Enabled = buttonAddLayer.Enabled = true;
        importSoundsToolStripMenuItem.Enabled = true;
        importRawSoundsToolStripMenuItem.Enabled = true;
        checkBoxTemplateFocus.Enabled = true;

        var canImportAssetsToLayer = archive.AutoLayers || (SelectedLayerIndex != -1);
        importTexturesToolStripMenuItem.Enabled = canImportAssetsToLayer;
        importTxdToolStripMenuItem.Enabled = canImportAssetsToLayer;
        importModelsToolStripMenuItem.Enabled = canImportAssetsToLayer;
        importMultipleAssetsToolStripMenuItem.Enabled = canImportAssetsToLayer;

        toolStripMenuItem_Import.Enabled = buttonImportAsset.Enabled = canImportAssetsToLayer;
        toolStripMenuItem_Paste.Enabled = buttonPasteAssets.Enabled = canImportAssetsToLayer;
        addTemplateToolStripMenuItem.Enabled = canImportAssetsToLayer;

        var canExportTextures = archive.ContainsAssetWithType(AssetType.Texture);
        exportAllTexturesToolStripMenuItem.Enabled = canExportTextures;
        exportTxdToolStripMenuItem.Enabled = canExportTextures;

        var canExportSounds = archive.ContainsAssetWithType(AssetType.Sound) || archive.ContainsAssetWithType(AssetType.StreamingSound);
        exportAllSoundsToolStripMenuItem.Enabled = canExportSounds;
        exportAllSoundsRawToolStripMenuItem.Enabled = canExportSounds;

        removeLayerToolStripMenuItem.Enabled = buttonRemoveLayer.Enabled = !archive.AutoLayers && SelectedLayerIndex != -1;
        moveLayerUpToolStripMenuItem.Enabled = buttonArrowUp.Enabled = !archive.AutoLayers && archive.LayerCount > 1 && SelectedLayerIndex > 0;
        moveLayerDownToolStripMenuItem.Enabled = buttonArrowDown.Enabled = !archive.AutoLayers && archive.LayerCount > 1 && SelectedLayerIndex != -1 && SelectedLayerIndex < archive.LayerCount - 1;

        var canEditAsset = listViewAssets.SelectedItems.Count != 0;
        toolStripMenuItem_Duplicate.Enabled = buttonDuplicateAsset.Enabled = canEditAsset;
        toolStripMenuItem_Copy.Enabled = buttonCopyAsset.Enabled = canEditAsset;
        toolStripMenuItem_Remove.Enabled = buttonRemoveAsset.Enabled = canEditAsset;
        toolStripMenuItem_ExportRaw.Enabled = buttonExportRawAsset.Enabled = canEditAsset;
        toolStripMenuItem_EditData.Enabled = buttonEditDataAsset.Enabled = canEditAsset;
        toolStripMenuItem_MultiEdit.Enabled = buttonMultiEditAsset.Enabled = canEditAsset;
        toolStripMenuItem_CreateGroup.Enabled = canEditAsset;
        toolStripMenuItem_View.Enabled = buttonView.Enabled = canEditAsset && selectionManager.SelectedAssets.OfType<IPositionableAsset>().Any(asset => asset is not AssetSFX { PlayIn3D: false });

        var canEditSingleAsset = listViewAssets.SelectedItems.Count == 1;
        toolStripMenuItem_EditHeader.Enabled = buttonEditAsset.Enabled = canEditSingleAsset;

        buildCollisionTreeForAllModelsToolStripMenuItem.Enabled = archive.ContainsAssetWithType(AssetType.Model);
        coll36toolStripMenuItem.Enabled = archive.Game >= GameVersion.Incredibles;
        coll36sortTrianglesToolStripMenuItem.Enabled = archive.Game >= GameVersion.Incredibles;
    }

    private void SetupAssetVisibilityButtons()
    {
        Program.MainForm.SetupAssetVisibilityButtons();
    }

    internal static LayerType[] GetLayerTypesForGame(GameVersion game) =>
        game >= GameVersion.Incredibles
            ? Enum.GetValues<LayerType>()
            : Enum.GetValues<LayerType>().Where(lt => lt != LayerType.TextureStream).ToArray();

    private void PopulateLayerTypeComboBox()
    {
        if (archive.AutoLayers)
            return;

        using var _ = BeginUiMutation();
        comboBoxLayerTypes.Items.Clear();
        comboBoxLayerTypes.Items.AddRange(GetLayerTypesForGame(archive.Game).Cast<object>().ToArray());
    }

    public void PopulateLayerComboBox()
    {
        if (archive.AutoLayers)
            return;

        using var _ = BeginUiMutation();
        comboBoxLayers.BeginUpdate();
        try
        {
            comboBoxLayers.Items.Clear();
            for (int i = 0; i < archive.LayerCount; i++)
                comboBoxLayers.Items.Add(archive.LayerToString(i));
        }
        finally
        {
            comboBoxLayers.EndUpdate();
        }
    }

    private void RefreshLayerLabels()
    {
        if (archive.AutoLayers)
            return;

        using (BeginUiMutation())
        {
            comboBoxLayers.BeginUpdate();
            try
            {
                for (int i = 0; i < archive.LayerCount && i < comboBoxLayers.Items.Count; i++)
                    comboBoxLayers.Items[i] = archive.LayerToString(i);
            }
            finally
            {
                comboBoxLayers.EndUpdate();
            }
        }

        if (SelectedLayerIndex >= 0)
            ShowSelectedLayerType();
    }

    private void ShowSelectedLayerType()
    {
        comboBoxLayerTypes.SelectedItem = archive.GetLayerTypeGeneric(SelectedLayerIndex);
        if (!archive.LegacySave)
            renameLayerToolStripMenuItem.Enabled = true;
    }

    private void SelectFirstLayer()
    {
        comboBoxLayers.SelectedIndex = archive.GetFirstActiveLayerIndex();
    }

    public void PopulateAssetListAndComboBox()
    {
        using var _ = BeginUiMutation();
        PopulateAssetTypeComboBox(true);
        PopulateAssetList();
    }

    private void PopulateAssetTypeComboBox(bool selectAllOption)
    {
        comboBoxAssetTypes.Items.Clear();
        comboBoxAssetTypes.SelectedIndex = -1;
        if (archive.AutoLayers || SelectedLayerIndex != -1)
        {
            comboBoxAssetTypes.Items.Add(new AssetTypeContainer(null));
            comboBoxAssetTypes.Items.AddRange([.. archive.AssetTypesOnLayer(SelectedLayerIndex).Select(f => new AssetTypeContainer(f)).OrderBy(f => f.ToString())]);
            if (selectAllOption)
                comboBoxAssetTypes.SelectedIndex = 0;
        }
    }

    private void PopulateAssetList(AssetKind? type = null, IEnumerable<AssetHost> hosts = null, bool select = false, IEnumerable<AssetHost> selectionHosts = null)
    {
        curSelectedType = type;
        CancelPendingSelectionUpdate();

        bool prevChanging = programIsChangingStuff;
        programIsChangingStuff = true;
        listViewAssets.BeginUpdate();
        try
        {
            listViewAssets.ListViewItemSorter = null;
            listViewAssets.Items.Clear();
            listViewItemsByAssetId.Clear();

            var hostList = hosts != null
                ? (hosts as IReadOnlyCollection<AssetHost> ?? hosts.ToList())
                : (archive.AutoLayers || comboBoxLayers.SelectedItem != null)
                    ? archive.GetLayerAssetIDs(SelectedLayerIndex).Select(archive.GetHost).Where(host => type is null || host.AssetKind == type.Value).ToList()
                    : [];

            HashSet<AssetHost> selectionSet = select && selectionHosts != null
                ? (selectionHosts as HashSet<AssetHost> ?? selectionHosts.ToHashSet())
                : null;

            var items = new ListViewItem[hostList.Count];
            int k = 0;
            foreach (var host in hostList)
            {
                ListViewItem item = ListViewItemFromHost(host, selectionSet != null && selectionSet.Contains(host));
                items[k++] = item;
                listViewItemsByAssetId[host.AssetID] = item;
            }

            listViewAssets.Items.AddRange(items);

            if (select)
            {
                int ensureVisible = -1;
                for (int i = 0; i < listViewAssets.Items.Count; i++)
                    if (listViewAssets.Items[i].Selected)
                        ensureVisible = i;
                if (ensureVisible != -1)
                    listViewAssets.EnsureVisible(ensureVisible);

                IEnumerable<AssetHost> selectedToApply = selectionSet ?? Enumerable.Empty<AssetHost>();
                selectionManager.SetSelected(selectedToApply);
                Program.EditorManager.OpenAutoDockedEditors(
                    selectedToApply.Where(h => h.LegacyAsset != null).Select(h => h.LegacyAsset),
                    this);
            }
        }
        finally
        {
            listViewAssets.EndUpdate();
            programIsChangingStuff = prevChanging;
        }

        toolStripStatusLabelSelectionCount.Text = $"{listViewAssets.SelectedItems.Count}/{listViewAssets.Items.Count} assets selected";

        SetMenuItemsEnabled();
    }

    private ListViewItem ListViewItemFromHost(AssetHost host, bool selected)
    {
        ListViewItem item = new ListViewItem(host.AssetName)
        {
            Checked = !host.IsInvisible,
            Selected = selected,
            Tag = host.AssetID,
            ImageKey = ImageKey(host),
        };

        string typeString = host.LegacyAsset?.TypeString ?? AssetTypeContainer.AssetTypeToString(host.AssetKind);
        string assetInfo = host.LegacyAsset?.AssetInfo ?? "";
        string assetInfoLinks = host.LegacyAsset != null
            ? host.LegacyAsset.AssetInfoLinks
            : host.EvilHopAsset is EvilHop.Assets.BaseAsset evilBase
                ? evilBase.Links.Count.ToString()
                : "-";

        item.SubItems.AddRange(
        [
            new ListViewItem.ListViewSubItem(item, host.AssetID.ToString("X8")),
            new ListViewItem.ListViewSubItem(item, typeString),
            new ListViewItem.ListViewSubItem(item, TreatInfo(assetInfo)),
            new ListViewItem.ListViewSubItem(item, assetInfoLinks),
        ]);

        return item;
    }

    private string TreatInfo(string info) => AssetListController.TruncateInfo(info);

    public void ClearListItems(IEnumerable<uint> assetIDs)
    {
        var ids = assetIDs as HashSet<uint> ?? assetIDs.ToHashSet();
        if (ids.Count == 0)
            return;

        using (BeginUiMutation())
        {
            listViewAssets.BeginUpdate();
            try
            {
                for (int i = listViewAssets.Items.Count - 1; i >= 0; i--)
                {
                    uint id = (uint)listViewAssets.Items[i].Tag;
                    if (ids.Contains(id))
                    {
                        listViewAssets.Items.RemoveAt(i);
                        listViewItemsByAssetId.Remove(id);
                    }
                }
            }
            finally
            {
                listViewAssets.EndUpdate();
            }
        }

        toolStripStatusLabelSelectionCount.Text = $"{listViewAssets.SelectedItems.Count}/{listViewAssets.Items.Count} assets selected";
        SetMenuItemsEnabled();
    }

    public void UpdateListView(Asset asset)
    {
        if (asset == null)
            return;

        if (listViewItemsByAssetId.TryGetValue(asset.assetID, out ListViewItem item))
        {
            item.SubItems[3].Text = TreatInfo(asset.AssetInfo);
            item.SubItems[4].Text = asset.AssetInfoLinks;
        }
    }

    public void UpdateListView(IEnumerable<AssetHost> hosts)
    {
        if (hosts == null)
            return;

        var hostsByID = new Dictionary<uint, AssetHost>();
        foreach (var host in hosts)
        {
            if (host != null)
                hostsByID.TryAdd(host.AssetID, host);
        }

        if (hostsByID.Count == 0)
            return;

        listViewAssets.BeginUpdate();
        try
        {
            foreach (ListViewItem item in listViewAssets.Items)
            {
                uint id = (uint)item.Tag;
                if (hostsByID.TryGetValue(id, out var host) && host.LegacyAsset != null)
                {
                    item.SubItems[3].Text = TreatInfo(host.LegacyAsset.AssetInfo);
                    item.SubItems[4].Text = host.LegacyAsset.AssetInfoLinks;
                }
            }
        }
        finally
        {
            listViewAssets.EndUpdate();
        }
    }

    public void UpdateListView(IEnumerable<Asset> assets)
    {
        if (assets == null)
            return;

        var updates = new List<(ListViewItem Item, Asset Asset)>();
        var seen = new HashSet<uint>();
        foreach (var asset in assets)
        {
            if (asset != null && seen.Add(asset.assetID) && listViewItemsByAssetId.TryGetValue(asset.assetID, out ListViewItem item))
                updates.Add((item, asset));
        }

        if (updates.Count == 0)
            return;

        listViewAssets.BeginUpdate();
        try
        {
            foreach (var (item, asset) in updates)
            {
                item.SubItems[3].Text = TreatInfo(asset.AssetInfo);
                item.SubItems[4].Text = asset.AssetInfoLinks;
            }
        }
        finally
        {
            listViewAssets.EndUpdate();
        }
    }

    private class AssetListViewSorter : System.Collections.IComparer
    {
        public int Column { get; set; }
        public bool reverseSorting { get; set; }

        public AssetListViewSorter(int Column, bool reverseSorting)
        {
            this.Column = Column;
            this.reverseSorting = reverseSorting;
        }

        public int Compare(ListViewItem x, ListViewItem y)
        {
            var left = new AssetRowSortKey((uint)x.Tag, x.SubItems[Column].Text);
            var right = new AssetRowSortKey((uint)y.Tag, y.SubItems[Column].Text);
            return AssetListController.CompareRows(left, right, Column, reverseSorting);
        }

        public int Compare(object x, object y) => Compare((ListViewItem)x, (ListViewItem)y);
    }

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

    public static bool UpdateReferencesOnCopy = true;

    public static bool? ReplaceAssetsOnPaste = null;

    public void PasteAssets()
    {
        PastePreparationResult result = clipboardAndTemplateCoordinator.PreparePaste(
            archive.AutoLayers,
            SelectedLayerIndex,
            archive.Platform,
            archive.Game,
            UpdateReferencesOnCopy,
            ReplaceAssetsOnPaste,
            archive.ContainsAsset,
            () =>
            {
                var answer = System.Windows.Forms.MessageBox.Show(this,
                    "Some pasted assets already exist in this archive. Replace them?\n\nYes: replace existing assets.\nNo: paste copies with new names and IDs.\nCancel: cancel the paste.",
                    "Replace Assets on Paste", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
                return answer switch
                {
                    DialogResult.Yes => OverwritePromptChoice.Yes,
                    DialogResult.No => OverwritePromptChoice.No,
                    _ => OverwritePromptChoice.Cancel,
                };
            });

        if (result.Canceled)
            return;

        if (!result.Succeeded)
        {
            MessageBox.Show(result.ErrorMessage);
            return;
        }

        AddMultipleAssets(result.Assets, result.OverwriteExisting);
    }

    private bool ConfirmAssetTypes(IEnumerable<AssetKind> types)
    {
        var warning = GetAssetTypeWarning(archive.Game, types);
        return warning == null || System.Windows.Forms.MessageBox.Show(this, warning + "\n\nDo you want to proceed anyway?", "Asset type compatibility",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    }

    internal static string GetAssetTypeWarning(GameVersion game, IEnumerable<AssetKind> types)
    {
        var typeList = types.Distinct().ToList();
        if (typeList.Count == 0)
            return null;

        var unsupported = typeList.Where(type => AssetTypes.IsSupported(game, type) == false).OrderBy(type => type.ToString()).ToList();
        var warnings = new List<string>();

        if (unsupported.Count != 0)
        {
            var gameName = game.IsIncrediblesOrTssm() ? "SpongeBob Movie or The Incredibles" : game.ToString();
            warnings.Add($"The following asset types are not known to be supported by {gameName}:\n{string.Join(", ", unsupported)}");
        }

        //if (game == GameVersion.Incredibles)
        //{
        //    var movieOnly = typeList.Where(type => AssetTypes.MovieAssetTypes.Contains(type) && !AssetTypes.IncrediblesAssetTypes.Contains(type)).OrderBy(type => type.ToString()).ToList();
        //    var incrediblesOnly = typeList.Where(type => AssetTypes.IncrediblesAssetTypes.Contains(type) && !AssetTypes.MovieAssetTypes.Contains(type)).OrderBy(type => type.ToString()).ToList();
        //    if (movieOnly.Count != 0 || incrediblesOnly.Count != 0)
        //    {
        //        warnings.Add("The following asset types are title-specific:");
        //        if (movieOnly.Count != 0)
        //            warnings.Add($"Known only to SpongeBob Movie: {string.Join(", ", movieOnly)}");
        //        if (incrediblesOnly.Count != 0)
        //            warnings.Add($"Known only to The Incredibles: {string.Join(", ", incrediblesOnly)}");
        //    }
        //}

        return warnings.Count == 0 ? null : string.Join("\n\n", warnings);
    }

    private bool AddMultipleAssets(IEnumerable<Asset> assets, bool replaceExisting = false)
    {
        var assetList = assets.ToList();
        if (!ConfirmAssetTypes(assetList.Select(asset => asset.AssetKind)))
            return false;

        List<Asset> result;
        using (BeginTransactionScope())
        {
            result = archive.AddMultipleAssets(assetList, SelectedLayerIndex, replaceExisting);
        }

        SetSelectedAssets(result);
        refreshCoordinator.SkipNextSelectionRefresh = result.Count != 0;
        return true;
    }

    public void RemoveAssets(IEnumerable<uint> assetIDs)
    {
        if (archive == null || assetIDs == null)
            return;

        var ids = assetIDs as HashSet<uint> ?? assetIDs.ToHashSet();
        if (ids.Count == 0)
            return;

        using (BeginUiMutation())
        {
            archive.RemoveAssets(ids);

            if (!archive.AutoLayers && SelectedLayerIndex != -1)
                comboBoxLayers.Items[SelectedLayerIndex] = archive.LayerToString(SelectedLayerIndex);

            ClearListItems(ids);
        }
    }

    internal static AssetHost ApplyHeaderEditRecord(
        Archive archive,
        uint oldAssetID,
        int layerIndex,
        AssetRecord record,
        bool updateReferences = false,
        IEnumerable<Archive> referenceArchives = null)
    {
        archive.RemoveAsset(oldAssetID, false);

        var result = archive.AddNewAssetHost(record, layerIndex);

        if (updateReferences && oldAssetID != result.AssetID && referenceArchives != null)
            foreach (var targetArchive in referenceArchives)
                targetArchive?.Transformer.ReplaceReferences(oldAssetID, result.AssetID);

        return result;
    }

    public Asset EditHeader(Asset asset)
    {
        if (asset == null)
            return null;

        var host = archive.TryGetHost(asset.assetID, out var existingHost)
            ? existingHost
            : AssetHost.FromLegacy(asset, archive.Platform, asset.alignment);
        return EditHeader(host)?.LegacyAsset;
    }

    public AssetHost EditHeader(AssetHost host)
    {
        try
        {
            var oldLayer = archive.GetLayerFromAssetID(host.AssetID);
            var oldAssetID = host.AssetID;

            AssetRecord record = AssetHeader.GetAsset(archive.Game, archive.Platform, host.ToAssetRecord(archive.Game, archive.Platform));

            if (record == null)
                return null;

            while (oldAssetID != record.AssetID && archive.ContainsAsset(record.AssetID))
            {
                var dr = MessageBox.Show($"Archive already contains asset with id [{record.AssetID:X8}]: {archive.GetHost(record.AssetID).AssetName}. Do you wish to overwrite it? Select 'Yes' to overwrite, 'No' to return to the previous dialog, or 'Cancel' to discard the change.", "Asset already exists", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (dr == DialogResult.Yes)
                    break;
                else if (dr == DialogResult.No)
                    record = AssetHeader.GetAsset(archive.Game, archive.Platform, record);
                else if (dr == DialogResult.Cancel)
                    return null;
                if (record == null)
                    return null;
            }

            if (record.AssetKind != host.AssetKind && !ConfirmAssetTypes([record.AssetKind]))
                return null;

            AssetHost result;
            using (BeginTransactionScope())
            {
                result = ApplyHeaderEditRecord(
                    archive,
                    oldAssetID,
                    oldLayer,
                    record,
                    UpdateReferencesOnCopy,
                    Program.ArchiveEditors.Select(ae => ae.archive));
            }

            for (int i = 0; i < listViewAssets.Items.Count; i++)
                if ((uint)listViewAssets.Items[i].Tag == oldAssetID)
                {
                    listViewAssets.Items.RemoveAt(i);
                    listViewItemsByAssetId.Remove(oldAssetID);
                    break;
                }

            SetSelectedHost(result);

            return result;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Unable to edit asset: " + ex.Message);
        }

        return null;
    }

    public void OpenInternalEditors()
    {
        Program.EditorManager.OpenAssetEditors(selectionManager.SelectedAssets, false, MousePosition);
    }

    public void OpenInternalEditors(IEnumerable<Asset> assets, bool openAnyway)
    {
        Program.EditorManager.OpenAssetEditors(assets, openAnyway, MousePosition);
    }

    public void DeleteSelectedAssets()
    {
        ButtonRemoveAsset_Click(null, null);
        foreach (ListViewItem v in listViewAssets.Items)
            if (v.Selected)
                v.Selected = false;
    }

    public void ClearSelectedAssets()
    {
        CancelPendingSelectionUpdate();
        bool prevChanging = programIsChangingStuff;
        programIsChangingStuff = true;
        try
        {
            listViewAssets.SelectedIndices.Clear();
            selectionManager.UnselectAll();
        }
        finally
        {
            programIsChangingStuff = prevChanging;
        }
    }

    public bool HasSelectedAssets => selectionManager.SelectedAssetCount > 0;

    public void SetSelectedHost(AssetHost host, bool addToSelection = false, bool toggleSelection = false)
    {
        var selected = new List<AssetHost>();
        if (addToSelection || toggleSelection)
            selected.AddRange(selectionManager.SelectedHosts);
        if (host != null)
        {
            if (toggleSelection && selected.Contains(host))
                selected.Remove(host);
            else
                selected.Add(host);
        }
        SetSelectedHosts(selected);
    }

    public void SetSelectedAsset(Asset asset, bool addToSelection = false, bool toggleSelection = false)
    {
        AssetHost host = asset == null
            ? null
            : archive != null && archive.TryGetHost(asset.assetID, out var existingHost)
                ? existingHost
                : AssetHost.FromLegacy(asset, archive?.Platform ?? Platform.GameCube, asset.alignment);
        SetSelectedHost(host, addToSelection, toggleSelection);
    }

    public void RemoveFromSelection(uint? assetID)
    {
        if (!assetID.HasValue || !archive.ContainsAsset(assetID.Value))
            return;
        var hosts = selectionManager.SelectedHosts.ToList();
        if (hosts.RemoveAll(h => h.AssetID == assetID.Value) > 0)
            SetSelectedHosts(hosts);
    }

    private void RefreshAssetMutations(IEnumerable<uint> addedAssetIDs, IEnumerable<uint> removedAssetIDs)
    {
        RefreshAssetTypeComboBoxIfNeeded();

        var currentlyListedIds = new HashSet<uint>(listViewAssets.Items.Count);
        foreach (ListViewItem item in listViewAssets.Items)
            currentlyListedIds.Add((uint)item.Tag);

        AssetHostMutationDiff diff = AssetListController.ComputeHostMutationDiff(
            addedAssetIDs,
            removedAssetIDs,
            currentlyListedIds,
            archive.ContainsAsset,
            archive.GetHost,
            curSelectedType,
            archive.AutoLayers,
            SelectedLayerIndex,
            archive.GetLayerFromAssetID);

        if (diff.RemovedIds.Count != 0)
            ClearListItems(diff.RemovedIds);

        if (diff.HostsToAdd.Count != 0)
        {
            var selectedIDs = SelectedAssetIDs.ToHashSet();
            AddHostRows(diff.HostsToAdd, selectedIDs);
        }

        toolStripStatusLabelSelectionCount.Text = $"{listViewAssets.SelectedItems.Count}/{listViewAssets.Items.Count} assets selected";
        SetMenuItemsEnabled();
    }

    private bool IsAssetVisibleInCurrentList(AssetHost host) =>
        AssetListController.IsAssetVisible(host, curSelectedType, archive.AutoLayers, SelectedLayerIndex, archive.GetLayerFromAssetID);

    private void RefreshAssetTypeComboBoxIfNeeded()
    {
        var expectedTypes = archive.AssetTypesOnLayer(SelectedLayerIndex).ToHashSet();
        var currentTypes = comboBoxAssetTypes.Items
            .Cast<AssetTypeContainer>()
            .Select(container => container.assetType)
            .Where(type => type.HasValue)
            .Select(type => type.Value);

        if (!AssetListController.HasAssetTypesChanged(expectedTypes, currentTypes))
            return;

        var selectedType = curSelectedType;
        PopulateAssetTypeComboBox(false);

        AssetKind? nextType = AssetListController.ResolveSelectedTypeAfterRefresh(selectedType, expectedTypes);
        if (nextType.HasValue)
        {
            comboBoxAssetTypes.SelectedItem = comboBoxAssetTypes.Items
                .Cast<AssetTypeContainer>()
                .FirstOrDefault(container => container.assetType == nextType);
        }
        else if (selectedType.HasValue)
        {
            curSelectedType = null;
            comboBoxAssetTypes.SelectedIndex = 0;
            PopulateAssetList();
        }
    }

    public void AddToAssetList(Asset asset)
    {
        AddToAssetList([asset]);
    }

    public void AddToAssetList(IEnumerable<Asset> assets)
    {
        var hostList = assets
            .Where(a => a != null)
            .Select(a => archive != null && archive.TryGetHost(a.assetID, out var existingHost)
                ? existingHost
                : AssetHost.FromLegacy(a, archive?.Platform ?? Platform.GameCube, a.alignment))
            .ToList();
        AddHostRows(hostList, hostList.Select(host => host.AssetID).ToHashSet());
    }

    private void AddHostRows(IEnumerable<AssetHost> hosts, HashSet<uint> selectedIDs)
    {
        var itemsToAdd = new List<ListViewItem>();
        foreach (var host in hosts)
        {
            if (!listViewItemsByAssetId.ContainsKey(host.AssetID))
            {
                ListViewItem item = ListViewItemFromHost(host, selectedIDs.Contains(host.AssetID));
                listViewItemsByAssetId[host.AssetID] = item;
                itemsToAdd.Add(item);
            }
        }

        if (itemsToAdd.Count == 0)
            return;

        listViewAssets.BeginUpdate();
        try
        {
            listViewAssets.Items.AddRange(itemsToAdd.ToArray());
        }
        finally
        {
            listViewAssets.EndUpdate();
        }
    }

    public static bool AlwaysListAllAssets { get; internal set; }

    public void SetSelectedAssets(IEnumerable<Asset> assets, bool clearIfEmpty = true, bool dontChangeType = false)
    {
        var hosts = assets?
            .Where(a => a != null)
            .Select(a => archive != null && archive.TryGetHost(a.assetID, out var existingHost)
                ? existingHost
                : AssetHost.FromLegacy(a, archive?.Platform ?? Platform.GameCube, a.alignment));
        SetSelectedHosts(hosts, clearIfEmpty, dontChangeType);
    }

    public void SetSelectedHosts(IEnumerable<AssetHost> hosts, bool clearIfEmpty = true, bool dontChangeType = false)
    {
        var hostList = hosts?.ToList() ?? [];

        AssetSelectionTarget target = AssetListController.ResolveHostSelectionTarget(
            hostList,
            clearIfEmpty,
            dontChangeType,
            AlwaysListAllAssets,
            curSelectedType,
            archive.AutoLayers,
            SelectedLayerIndex,
            archive.ContainsAsset,
            archive.GetLayerFromAssetID);

        if (target.Action == AssetSelectionAction.ClearSelection)
        {
            listViewAssets.SelectedIndices.Clear();
            SetMenuItemsEnabled();
            return;
        }

        if (target.Action == AssetSelectionAction.NoOp)
            return;

        bool prevChanging = programIsChangingStuff;
        programIsChangingStuff = true;
        try
        {
            if (target.Action == AssetSelectionAction.SelectInCurrentList)
            {
                SelectListedHosts(hostList, addMissingAssets: true);
                return;
            }

            if (target.LayerChanged)
            {
                comboBoxLayers.SelectedIndex = target.TargetLayerIndex;
                ShowSelectedLayerType();
                PopulateAssetTypeComboBox(false);
            }

            comboBoxAssetTypes.SelectedItem = comboBoxAssetTypes.Items.Cast<AssetTypeContainer>().FirstOrDefault(atc => atc.assetType == target.TargetType);

            PopulateAssetList(target.TargetType, null, true, hostList);
            SetMenuItemsEnabled();
        }
        finally
        {
            programIsChangingStuff = prevChanging;
        }
    }

    /// <summary>
    /// Selects <paramref name="hosts"/> among the rows in the asset list.
    /// </summary>
    /// <param name="addMissingAssets">Adds rows for assets that are not currently listed before selecting them.</param>
    /// <returns>False, leaving the selection untouched, if any asset has no row in the list.</returns>
    private bool SelectListedHosts(IReadOnlyList<AssetHost> hosts, bool addMissingAssets = false)
    {
        var listedAssetIDs = listViewAssets.Items
            .Cast<ListViewItem>()
            .Select(item => (uint)item.Tag)
            .ToList();

        ListedSelectionPlan plan = AssetListController.PlanListedSelection(
            hosts.Select(host => host.AssetID).ToList(),
            listedAssetIDs,
            addMissingAssets);

        if (!plan.AllFound)
            return false;

        if (plan.MissingAssetIds.Count != 0)
        {
            var missingSet = plan.MissingAssetIds.ToHashSet();
            var missingHosts = hosts.Where(host => missingSet.Contains(host.AssetID)).ToList();
            AddHostRows(missingHosts, new HashSet<uint>());
        }

        CancelPendingSelectionUpdate();
        bool prevChanging = programIsChangingStuff;
        programIsChangingStuff = true;
        listViewAssets.BeginUpdate();
        try
        {
            listViewAssets.SelectedIndices.Clear();
            foreach (int i in plan.SelectedRowIndices)
                listViewAssets.SelectedIndices.Add(i);
        }
        finally
        {
            listViewAssets.EndUpdate();
            programIsChangingStuff = prevChanging;
        }
        listViewAssets.EnsureVisible(plan.SelectedRowIndices[0]);

        selectionManager.SetSelected(hosts);
        Program.EditorManager.OpenAutoDockedEditors(
            hosts.Where(h => h.LegacyAsset != null).Select(h => h.LegacyAsset),
            this);
        SetMenuItemsEnabled();

        return true;
    }

    private void BuildLayersClick(bool legacy)
    {
        if (archive.AutoLayers)
            return;

        bool built;
        using (BeginTransactionScope())
        {
            built = archive.Transformer.BuildLayers(legacy);
        }

        if (built)
        {
            PopulateLayerComboBox();
            SelectFirstLayer();
            PopulateAssetListAndComboBox();
        }
    }

    public List<Asset> PlaceTemplate(AssetTemplate template, Vector3 position)
    {
        TemplatePlacementResult placement = clipboardAndTemplateCoordinator.PrepareTemplatePlacement(
            template,
            position,
            archive.AutoLayers,
            comboBoxLayers.SelectedIndex,
            archive.Game,
            archive.Platform,
            archive.ContainsAsset);

        if (!placement.Succeeded)
        {
            if (!string.IsNullOrEmpty(placement.ErrorTitle))
                MessageBox.Show(placement.ErrorMessage, placement.ErrorTitle, MessageBoxButtons.OK);
            else if (!string.IsNullOrEmpty(placement.ErrorMessage))
                MessageBox.Show(placement.ErrorMessage);
            return null;
        }

        if (placement.Assets == null || !AddMultipleAssets(placement.Assets))
            return null;

        return placement.Assets;
    }

    public void SetTargetedOff()
    {
        checkBoxTemplateFocus.Checked = false;
    }

    public void SetTargetedOn()
    {
        Program.ArchiveManager.ClearTemplateFocus();
        checkBoxTemplateFocus.Checked = true;
        if (Program.MainForm.AutoDockArchiveEditors && Program.MainForm.ShowToolbar)
            Program.MainForm.DockAssetList(this);
    }

    private async Task ImportTXDAsync()
    {
        if (ioCoordinator.IsRunning || archive == null)
            return;

        using OpenFileDialog openTXD = new OpenFileDialog() { Filter = "TXD archives|*.txd" };
        if (openTXD.ShowDialog(this) != DialogResult.OK)
            return;

        string fileName = openTXD.FileName;
        GameVersion game = archive.Game;
        ArchiveIoOutcome<List<AssetRWTX>> outcome = await ioCoordinator.RunAsync(
            "Import TXD",
            (_, _) => Task.FromResult(TextureConverter.ImportTXD(fileName, game)),
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate($"Importing {Path.GetFileName(fileName)}..."));

        if (!outcome.Executed || outcome.Canceled || IsDisposed || archive == null)
            return;

        if (outcome.Error != null)
        {
            MessageBox.Show($"Error importing TXD: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using (BeginTransactionScope())
        {
            archive.AddMultipleAssets(outcome.Result, SelectedLayerIndex, true);
        }

        PopulateLayerComboBox();
        SelectFirstLayer();
        PopulateAssetListAndComboBox();
        OnEditorUpdate();
    }

    private async Task ExportTXDAsync()
    {
        if (ioCoordinator.IsRunning || archive == null)
            return;

        using SaveFileDialog saveTXD = new SaveFileDialog() { Filter = "TXD archives|*.txd" };
        if (saveTXD.ShowDialog(this) != DialogResult.OK)
            return;

        string fileName = saveTXD.FileName;
        var rwtxAssets = archive.Assets.OfType<AssetRWTX>().ToList();
        var promptCollector = new CollectingPromptService();

        ArchiveIoOutcome<bool> outcome = await ioCoordinator.RunAsync(
            "Export TXD",
            (_, _) =>
            {
                TextureConverter.ExportTXD(rwtxAssets, fileName, promptCollector);
                return Task.CompletedTask;
            },
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate($"Exporting {Path.GetFileName(fileName)}..."));

        if (outcome.Error != null && !IsDisposed)
            MessageBox.Show($"Error exporting TXD: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        else if (promptCollector.Messages.Count > 0 && !IsDisposed)
            MessageBox.Show(string.Join("\n", promptCollector.Messages), "Export TXD Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private sealed class CollectingPromptService : IArchivePromptService
    {
        public List<string> Messages { get; } = [];

        public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None)
        {
            if (!string.IsNullOrEmpty(message))
                Messages.Add(message);
        }

        public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question) => false;

        public ArchiveHeaderEditResult? PromptEditArchiveHeader(
            Platform currentPlatform,
            GameVersion currentGame,
            int currentCreatedDate,
            string currentCreatedDateString) => null;

        public byte[] PromptChangeRenderWareVersion(
            string assetName,
            byte[] data,
            ref RenderWareFile.RWVersion? targetVersion,
            ref bool rememberForAll) => data;
    }

    /// <summary>
    /// Given the filepath to a hip file, returns an integer representing the game the file is for, 
    /// based on the filename of the configuration ini.
    /// <para>
    /// This method checks the same directory, and then the parent directory. This assumes 
    /// the filename has not been changed. Note this cannot guarantee which game the file is for.
    /// </para>
    /// </summary>
    /// <param name="filepath">The filepath of the HIP file</param>
    /// <returns>0: Unknown, 1: Scooby, 2: BFBB , 3: TSSM, 4: Incredibles, 5: ROTU, 6: Ratatouille Prototype</returns>
    public static int GetGameFromGameConfigIni(string filepath) =>
        GameConfigIniDetector.DetectGameFromIni(filepath);

    private bool autoLayersForGroupBox = false;

    internal void SetAutoLayers()
    {
        if (archive.AutoLayers)
        {
            autoLayersToolStripMenuItem.Checked = true;
            renameLayerToolStripMenuItem.Enabled = false;

            groupBoxLayers.Visible = false;

            if (!autoLayersForGroupBox)
            {
                groupBoxAssets.Location = new System.Drawing.Point(groupBoxAssets.Location.X, groupBoxAssets.Location.Y - 53);
                groupBoxAssets.Size = new System.Drawing.Size(groupBoxAssets.Size.Width, groupBoxAssets.Size.Height + 53);
                autoLayersForGroupBox = true;
            }
        }
        else
        {
            autoLayersToolStripMenuItem.Checked = false;

            groupBoxLayers.Visible = true;

            if (autoLayersForGroupBox)
            {
                groupBoxAssets.Location = new System.Drawing.Point(groupBoxAssets.Location.X, groupBoxAssets.Location.Y + 53);
                groupBoxAssets.Size = new System.Drawing.Size(groupBoxAssets.Size.Width, groupBoxAssets.Size.Height - 53);
                autoLayersForGroupBox = false;
            }

            PopulateLayerTypeComboBox();
            PopulateLayerComboBox();
            SelectFirstLayer();
        }

        PopulateAssetListAndComboBox();
    }

    private async Task ImportSoundsAsync(bool raw, AssetType assetType)
    {
        if (asyncOperationHost.IsRunning)
            return;

        using OpenFileDialog openFile = new OpenFileDialog()
        {
            Filter = "Audio files|*",
            Multiselect = true
        };

        if (openFile.ShowDialog(this) != DialogResult.OK)
            return;

        if (!raw && !SoundService.ConfirmRequiredEncodeToolsOnUiThread(archive.Game, archive.Platform))
            return;

        string[] fileNames = openFile.FileNames;
        GameVersion game = archive.Game;
        Platform platform = archive.Platform;
        bool overwrite = overwriteSoundsOnImportToolStripMenuItem.Checked;

        AsyncOperationOutcome<List<AssetSound>> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Import Sounds",
            (progress, ct) => SoundService.CreateSoundsAsync(game, platform, assetType, raw, fileNames, progress, ct),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, fileNames.Length, "Importing sounds..."));

        if (outcome.Error != null && !IsDisposed)
        {
            MessageBox.Show($"Error importing sounds: {outcome.Error.Message}");
            return;
        }

        if (outcome.Succeeded && !IsDisposed && archive != null)
        {
            IEnumerable<Asset> assets;
            using (BeginTransactionScope())
            {
                assets = archive.ImportSounds(outcome.Result, overwrite);
            }

            if (assets.Any())
            {
                OnEditorUpdate();
                if (!archive.AutoLayers)
                {
                    int sramLayerIndex = archive.GetOrCreateLayerOfType(LayerType.SRAM);
                    if (comboBoxLayers.Items.Count != archive.LayerCount)
                        PopulateLayerComboBox();
                    if (ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                        archive.AutoLayers,
                        sramLayerIndex,
                        comboBoxLayers.Items.Count,
                        out int safeLayerIndex))
                    {
                        comboBoxLayers.SelectedIndex = safeLayerIndex;
                    }
                }
                SetSelectedAssets(assets);
            }
        }
    }

    private sealed class WinFormsProgressBarAdapter : IAsyncProgressBar
    {
        private readonly IWin32Window owner;
        private readonly ProgressBar progressBar;
        private bool closed;

        public WinFormsProgressBarAdapter(IWin32Window owner, string title, bool cancellable)
        {
            this.owner = owner;
            progressBar = new ProgressBar(title, cancellable);
            progressBar.CancelRequested += OnCancelRequested;
        }

        public event EventHandler CancelRequested;

        public CancellationToken CancellationToken => progressBar.CancellationToken;

        public IProgress<OperationProgress> CreateProgress() => progressBar.CreateProgress();

        public void SetProgressBar(int min, int max, int step)
        {
            if (!closed && !progressBar.IsDisposed)
                progressBar.SetProgressBar(min, max, step);
        }

        public void PerformStep(string label = "")
        {
            if (!closed && !progressBar.IsDisposed)
                progressBar.PerformStep(label);
        }

        public void ReportProgress(OperationProgress progress)
        {
            if (!closed && !progressBar.IsDisposed)
                progressBar.ReportProgress(progress);
        }

        public void Show()
        {
            if (closed || progressBar.IsDisposed)
                return;

            if (owner is Control ownerControl && !ownerControl.IsDisposed && ownerControl.IsHandleCreated)
                progressBar.Show(owner);
            else
                progressBar.Show();
        }

        public void Close()
        {
            if (closed)
                return;

            closed = true;
            if (!progressBar.IsDisposed)
                progressBar.Close();
        }

        public void Dispose()
        {
            progressBar.CancelRequested -= OnCancelRequested;
            Close();
            if (!progressBar.IsDisposed)
                progressBar.Dispose();
        }

        private void OnCancelRequested(object sender, EventArgs e) => CancelRequested?.Invoke(this, e);
    }

    public void HideAssets(HashSet<Asset> assets)
    {
        if (assets == null || assets.Count == 0 || listViewAssets.SelectedItems.Count == 0)
            return;

        var toHide = new List<ListViewItem>();
        foreach (ListViewItem item in listViewAssets.SelectedItems)
            if (item.Checked && archive.TryGetAsset((uint)item.Tag, out Asset asset) && assets.Contains(asset))
                toHide.Add(item);

        if (toHide.Count == 0)
            return;

        listViewAssets.BeginUpdate();
        try
        {
            foreach (var item in toHide)
            {
                item.Checked = false;
                item.Selected = false;
            }
        }
        finally
        {
            listViewAssets.EndUpdate();
        }
    }

    public void Unhide(HashSet<Asset> assets)
    {
        bool prevChanging = programIsChangingStuff;
        programIsChangingStuff = true;
        listViewAssets.BeginUpdate();
        try
        {
            foreach (ListViewItem item in listViewAssets.Items)
                if (!item.Checked)
                {
                    if (archive.TryGetAsset((uint)item.Tag, out Asset asset) && assets.Contains(asset))
                    {
                        item.Checked = true;
                        item.Selected = true;
                    }
                }
        }
        finally
        {
            listViewAssets.EndUpdate();
            programIsChangingStuff = prevChanging;
        }
    }

    public void HideAssets(IEnumerable<uint> assetIDs)
    {
        if (archive == null || assetIDs == null)
            return;

        HashSet<uint> hiddenIDs = null;
        foreach (var u in assetIDs)
        {
            if (archive.TryGetHost(u, out AssetHost host))
            {
                if (!host.IsInvisible)
                    host.IsInvisible = true;
                (hiddenIDs ??= []).Add(u);
            }
        }

        if (hiddenIDs == null || hiddenIDs.Count == 0)
            return;

        using var _ = BeginUiMutation();
        listViewAssets.BeginUpdate();
        try
        {
            foreach (ListViewItem item in listViewAssets.Items)
                if (item.Checked && hiddenIDs.Contains((uint)item.Tag))
                    item.Checked = false;
        }
        finally
        {
            listViewAssets.EndUpdate();
        }
    }

    public bool UnhideAllAssets()
    {
        bool unhid = false;
        foreach (var host in archive.Hosts)
            if (host.IsInvisible)
            {
                host.IsInvisible = false;
                unhid = true;
            }

        bool prevChanging = programIsChangingStuff;
        programIsChangingStuff = true;
        listViewAssets.BeginUpdate();
        try
        {
            foreach (ListViewItem item in listViewAssets.Items)
                if (!item.Checked)
                    item.Checked = true;
        }
        finally
        {
            listViewAssets.EndUpdate();
            programIsChangingStuff = prevChanging;
        }
        return unhid;
    }

    public void MoveAssetListToControl(Panel destination)
    {
        if (AssetListDocked || !dockingController.DockControls(destination, comboBoxAssetTypes, textBoxFindAsset, listViewAssets))
            return;

        listViewAssets.KeyDown += ArchiveEditor_KeyDown;
        listViewAssets.KeyUp += ArchiveEditor_KeyUp;
        listViewAssets.LostFocus += ArchiveEditor_Deactivate;

        AssetListDocked = true;
        Hide();
    }

    public void MoveAssetListBack(Control origin)
    {
        if (!AssetListDocked || !dockingController.UndockControls(origin, comboBoxAssetTypes, textBoxFindAsset, listViewAssets))
            return;

        listViewAssets.KeyDown -= ArchiveEditor_KeyDown;
        listViewAssets.KeyUp -= ArchiveEditor_KeyUp;
        listViewAssets.LostFocus -= ArchiveEditor_Deactivate;

        AssetListDocked = false;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool AssetListDocked
    {
        get;
        set
        {
            field = value;
            SetDockedMenuItemsVisibility(value);
        }
    } = false;

    private void SetDockedMenuItemsVisibility(bool value)
    {
        fileToolStripMenuItem1.Visible = value;
        editToolStripMenuItem1.Visible = value;
        toolsToolStripMenuItem1.Visible = value;
        toolStripSeparatorExtra1.Visible = value;

        addLayerToolStripMenuItem.Visible = value;
        removeLayerToolStripMenuItem.Visible = value;
        moveLayerUpToolStripMenuItem.Visible = value;
        moveLayerDownToolStripMenuItem.Visible = value;
        toolStripSeparatorLayerEditBox.Visible = value;
    }
}