using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    public event Action TransactionBegin;
    public void BeginTransaction() => TransactionBegin?.Invoke();
    public event Action TransactionEnd;
    public void EndTransaction() => TransactionEnd?.Invoke();
    public TransactionScope BeginTransactionScope() => new(BeginTransaction, EndTransaction);

    internal event Action<ArchiveRefreshKind> ArchiveStateChanged;

    private static readonly Action<uint> RecalculateRendererTransformation = static id => Program.Renderer?.Assets.RecalculateTransformation(id);

    private readonly AssetPropertyChangeCoordinator propertyChangeCoordinator = new();
    private readonly Dictionary<AssetHost, Action> hostPropertySubscriptions = new(ReferenceEqualityComparer.Instance);
    private readonly ReferencedTransformIndex referencedTransformIndex = new();

    public IDisposable BeginPropertyChangeBatch() =>
        propertyChangeCoordinator.BeginPropertyChangeBatch(FlushCoalescedPropertyChanges);

    private void ArchiveSubscriptions()
    {
        ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
            archive,
            hostPropertySubscriptions,
            autocompleteTracker,
            new ArchiveEventSyncAdapters
            {
                InitializeAutocompleteNames = initialNames =>
                {
                    var initialAutocomplete = new AutoCompleteStringCollection();
                    if (initialNames.Length > 0)
                        initialAutocomplete.AddRange(initialNames);
                    textBoxFindAsset.AutoCompleteCustomSource = initialAutocomplete;
                },
                NotifyArchiveStateChanged = NotifyArchiveStateChanged,
                RecordTransformMutation = (assetID, isMarker) => refreshCoordinator.RecordTransformMutation(assetID, isMarker),
                RunOnUiThread = RunOnUiThreadIfNeeded,
                IsArchiveActive = subscribedArchive => CanContinueAsyncOperation(subscribedArchive),
                TryRebindAssetEditor = (arch, host) => Program.EditorManager?.TryRebindAssetEditor(arch, host),
                IsAssetDataSwap = (arch, host) => Program.EditorManager?.IsAssetDataSwap(arch, host) == true,
                CloseAssetEditor = host => Program.EditorManager?.CloseEditor(host),
                AddAssetToHistory = host => historyManager?.AddAsset(host),
                RemoveAssetFromHistory = assetID => historyManager?.RemoveAsset(assetID),
                IsHostSelected = host => selectionManager?.IsSelected(host) == true,
                SelectHost = host => selectionManager?.Select(host),
                UnselectHost = host => selectionManager?.Unselect(host),
                RemoveTexture = (name, arch, assetID) => Program.TextureManager.RemoveTexture(name, arch, assetID),
                OnHostPropertyChanged = AssetPropertyChanged,
                ResetAndBindUndoTransactions = () =>
                {
                    TransactionBegin = null;
                    TransactionEnd = null;
                    TransactionBegin += () => Program.UndoBuffer.BeginTransaction(this);
                    TransactionEnd += () => Program.UndoBuffer.EndTransaction(this);
                },
                SetupArchiveUndoBuffer = () => archive.Subscriber.SetupUndoBuffer(this, WinFormsArchiveHost.Instance.Undo),
                NotifyAssetReferencesChanged = () => Program.ArchiveManager.NotifyAssetReferencesChanged()
            },
            referencedTransformIndex);
    }

    private void RunOnUiThreadIfNeeded(Action action) =>
        UiThreadMarshaler.Post(this, action);

    private T InvokeOnUiThread<T>(Func<T> func) =>
        UiThreadMarshaler.InvokeOrDefault(this, func);

    internal void NotifyArchiveStateChanged(ArchiveRefreshKind refreshKind = ArchiveRefreshKind.Menus, uint? assetID = null, bool? added = null, string assetName = null) =>
        ArchiveViewRefreshCoordinator.RecordStateChange(
            refreshCoordinator,
            refreshKind,
            assetID,
            added,
            assetName,
            kind => ArchiveStateChanged?.Invoke(kind));

    private void HandleArchiveStateChanged(ArchiveRefreshKind refreshKind)
    {
        UiThreadMarshaler.Post(this, () =>
        {
            MarkArchiveChanged();
            refreshCoordinator.RequestRefresh(refreshKind);
        });
    }

    private void RefreshArchiveView(ArchiveRefreshBatch batch)
    {
        ArchiveViewRefreshCoordinator.RefreshArchiveView(
            archive,
            refreshCoordinator,
            batch,
            new ArchiveViewRefreshAdapters
            {
                IsDisposed = () => IsDisposed,
                RefreshReferencedTransformMatrices = RefreshReferencedTransformMatrices,
                NotifyAssetReferencesChanged = () =>
                {
                    Program.ArchiveManager?.NotifyAssetReferencesChanged();
                    return Program.ArchiveManager != null;
                },
                IsLinkAutocompleteSubscribedToArchiveManager = () => LinkEditorAutocompleteCache.IsSubscribedTo(Program.ArchiveManager),
                InvalidateLinkAutocompleteCache = LinkEditor.InvalidateAutocompleteCache,
                RefreshAutocompleteSource = RefreshAutocompleteSource,
                GetSelectedHosts = () => SelectedHosts,
                GetSelectedLayerIndex = () => SelectedLayerIndex,
                SetSelectedLayerIndex = index => SelectedLayerIndex = index,
                GetLayerComboItemCount = () => comboBoxLayers.Items.Count,
                GetAutoLayersMenuChecked = () => autoLayersToolStripMenuItem.Checked,
                SetAutoLayers = SetAutoLayers,
                PopulateLayerComboBox = PopulateLayerComboBox,
                RunInUiMutation = action =>
                {
                    using (BeginUiMutation())
                        action();
                },
                SelectFirstLayer = SelectFirstLayer,
                ShowSelectedLayerType = ShowSelectedLayerType,
                RefreshLayerLabels = RefreshLayerLabels,
                PopulateAssetListAndComboBox = PopulateAssetListAndComboBox,
                RefreshAssetMutations = RefreshAssetMutations,
                SetSelectedHosts = hosts => SetSelectedHosts(hosts),
                SetupAssetVisibilityButtons = SetupAssetVisibilityButtons,
                SetMenuItemsEnabled = SetMenuItemsEnabled
            });
    }

    private void RefreshAutocompleteSource(
        IReadOnlyList<string> addedAutocompleteNames,
        IReadOnlyList<string> removedAutocompleteNames)
    {
        if (addedAutocompleteNames.Count == 0 && removedAutocompleteNames.Count == 0)
            return;

        AssetAutocompleteDiff diff = autocompleteTracker.ApplyChanges(addedAutocompleteNames, removedAutocompleteNames);
        if (diff.ShouldRebuild)
        {
            var updatedSource = new AutoCompleteStringCollection();
            if (diff.FullRebuildNames.Length > 0)
                updatedSource.AddRange(diff.FullRebuildNames);
            textBoxFindAsset.AutoCompleteCustomSource = updatedSource;
            return;
        }

        if (diff.NamesToRemove.Count > 0)
        {
            AutoCompleteStringCollection source = textBoxFindAsset.AutoCompleteCustomSource;
            for (int i = 0; i < diff.NamesToRemove.Count; i++)
                source.Remove(diff.NamesToRemove[i]);
        }

        if (diff.NamesToAdd.Count > 0)
            textBoxFindAsset.AutoCompleteCustomSource.AddRange(diff.NamesToAdd.ToArray());
    }

    internal static Action WireHostPropertyChanged(AssetHost host, Action<AssetHost, bool> onChanged) =>
        ArchiveSubscriptionCoordinator.WireHostPropertyChanged(host, onChanged);

    internal static void TrackHostPropertySubscription(
        Dictionary<AssetHost, Action> subscriptions,
        AssetHost host,
        Action<AssetHost, bool> onChanged) =>
        ArchiveSubscriptionCoordinator.TrackHostPropertySubscription(subscriptions, host, onChanged);

    internal static bool UntrackHostPropertySubscription(
        Dictionary<AssetHost, Action> subscriptions,
        AssetHost host) =>
        ArchiveSubscriptionCoordinator.UntrackHostPropertySubscription(subscriptions, host);

    internal static void ClearHostPropertySubscriptions(Dictionary<AssetHost, Action> subscriptions) =>
        ArchiveSubscriptionCoordinator.ClearHostPropertySubscriptions(subscriptions);

    public void AssetPropertyChanged(Asset asset, bool hard)
    {
        if (asset == null)
            return;

        AssetPropertyChanged(ArchiveSelectionCoordinator.ResolveLegacyHost(archive, asset), hard);
    }

    public void AssetPropertyChanged(AssetHost host, bool hard)
    {
        Archive targetArchive = archive;
        propertyChangeCoordinator.HandleAssetPropertyChanged(
            host,
            hard,
            flushHistory: (h, isHard) => historyManager?.FlushChangesToUndoBuffer(this, h, isHard),
            enableTextureDisplay: rwtx => TextureConverter.EnableTextureForDisplay(rwtx),
            refreshReferencedTransforms: RefreshReferencedTransformMatrices,
            updateListView: UpdateListView,
            notifyStateChanged: () => NotifyArchiveStateChanged(),
            runOnUiThread: RunOnUiThreadIfNeeded,
            referencedTransformIndex: referencedTransformIndex,
            canContinue: () => CanContinueAsyncOperation(targetArchive));
    }

    internal void CommitAssetPropertyChanges(IEnumerable<Asset> assets, bool hard = false)
    {
        if (archive == null || assets == null)
            return;

        CommitAssetPropertyChanges(ArchiveSelectionCoordinator.ResolveContainedLegacyHosts(archive, assets), hard);
    }

    internal void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard = false)
    {
        Archive targetArchive = archive;
        propertyChangeCoordinator.CommitAssetPropertyChanges(
            targetArchive,
            hosts,
            hard,
            flushHistory: (h, isHard) => historyManager?.FlushChangesToUndoBuffer(this, h, isHard),
            enableTextureDisplay: rwtx => TextureConverter.EnableTextureForDisplay(rwtx),
            flushCoalesced: FlushCoalescedPropertyChanges,
            referencedTransformIndex: referencedTransformIndex,
            canContinue: () => CanContinueAsyncOperation(targetArchive));
    }

    private void FlushCoalescedPropertyChanges(
        IReadOnlyCollection<AssetHost> updatedHosts,
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs) =>
        AssetPropertyChangeCoordinator.FlushCoalescedPropertyChanges(
            IsDisposed,
            updatedHosts,
            movedAssetIDs,
            movedMarkerIDs,
            RefreshReferencedTransformMatrices,
            UpdateListView,
            () => NotifyArchiveStateChanged());

    internal void CollectReferencedTransformAssets(
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        ICollection<Asset> destination)
    {
        if (archive != null)
            GizmoTransformMath.CollectReferencedTransformAssets(archive.Assets, movedAssetIDs, movedMarkerIDs, destination);
    }

    internal void CollectReferencedTransformHosts(
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        ICollection<AssetHost> destination)
    {
        if (archive != null)
            referencedTransformIndex.CollectReferencedTransformHosts(movedAssetIDs, movedMarkerIDs, destination);
    }

    internal void RefreshReferencedTransformMatrices(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs)
    {
        if (archive == null || Program.Renderer == null)
            return;

        ReferencedTransformRefreshCoordinator.RefreshReferencedTransformMatrices(
            referencedTransformIndex,
            movedAssetIDs,
            movedMarkerIDs,
            RecalculateRendererTransformation);
    }

    internal void RefreshReferencedTransformMatrices(AssetHost host)
    {
        if (archive == null || Program.Renderer == null || host == null)
            return;

        var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
        if (adapter == null || !adapter.IsPositionable)
            return;

        ReferencedTransformRefreshCoordinator.RefreshReferencedTransformMatrices(
            referencedTransformIndex,
            host.AssetID,
            adapter.IsMarker,
            RecalculateRendererTransformation);
    }

    internal void RefreshReferencedTransformMatrices(IPositionableAsset asset)
    {
        if (archive == null || Program.Renderer == null || asset == null)
            return;

        ReferencedTransformRefreshCoordinator.RefreshReferencedTransformMatrices(
            referencedTransformIndex,
            asset.assetID,
            asset is AssetMRKR,
            RecalculateRendererTransformation);
    }

    public void SubscribeToSelectionChanged(Action action) => selectionManager.SelectionChanged += action;
    public void UnsubscribeFromSelectionChanged(Action action) => selectionManager.SelectionChanged -= action;
    public void SubscribeToSelectedAssetsCollectionChanged(Action action) => SubscribeToSelectionChanged(action);
    public void UnsubscribeFromSelectedAssetsCollectionChanged(Action action) => UnsubscribeFromSelectionChanged(action);

    internal void SetMenuItemsEnabled()
    {
        if (IsDisposed || Disposing)
            return;

        var state = archive == null
            ? ArchiveEditorMenuStateCoordinator.ComputeEmptyMenuState()
            : ArchiveEditorMenuStateCoordinator.ComputeMenuState(new ArchiveEditorMenuStateInput(
                AutoLayers: archive.AutoLayers,
                SelectedLayerIndex: SelectedLayerIndex,
                LayerCount: archive.LayerCount,
                SelectedItemCount: listViewAssets.SelectedRowCount,
                HasPositionableSelection: selectionManager.SelectedHosts.Any(IsViewablePositionableHost),
                HasTextures: archive.ContainsAssetWithType(AssetType.Texture),
                HasSounds: archive.ContainsAssetWithType(AssetType.Sound) || archive.ContainsAssetWithType(AssetType.StreamingSound),
                HasModels: archive.ContainsAssetWithType(AssetType.Model),
                Game: archive.Game,
                HasArchive: true,
                LegacySave: archive.LegacySave));

        newToolStripMenuItem.Enabled = state.CanCreateNewArchive;
        openToolStripMenuItem.Enabled = state.CanOpenArchive;
        closeToolStripMenuItem.Enabled = state.CanCloseArchive;

        bool hasArchive = state.HasArchive;
        legacySaveToolStripMenuItem.Enabled = hasArchive;
        legacySaveToolStripMenuItem.Checked = hasArchive && archive.LegacySave;
        saveToolStripMenuItem.Enabled = hasArchive;
        saveAsToolStripMenuItem.Enabled = hasArchive;
        convertArchiveToolStripMenuItem.Enabled = hasArchive;
        layersToolStripMenuItem.Enabled = hasArchive;
        autoLayersToolStripMenuItem.Enabled = state.AutoLayersEnabled;
        renameLayerToolStripMenuItem.Enabled = state.CanRenameLayer;
        buildLayersToolStripMenuItem.Enabled = hasArchive;
        buildLegacyToolStripMenuItem.Enabled = hasArchive;
        mergeSimilarAssetsToolStripMenuItem.Enabled = hasArchive;
        applyScaleToolStripMenuItem.Enabled = hasArchive;
        verifyArchiveToolStripMenuItem.Enabled = hasArchive;
        hipHopFileToolStripMenuItem.Enabled = hasArchive;
        importHipArchiveToolStripMenuItem.Enabled = hasArchive;
        exportAssetsIniToolStripMenuItem.Enabled = hasArchive;
        texturesToolStripMenuItem.Enabled = hasArchive;
        soundsToolStripMenuItem.Enabled = hasArchive;
        addLayerToolStripMenuItem.Enabled = buttonAddLayer.Enabled = hasArchive;
        importSoundsToolStripMenuItem.Enabled = hasArchive;
        importRawSoundsToolStripMenuItem.Enabled = hasArchive;
        checkBoxTemplateFocus.Enabled = hasArchive;

        if (!hasArchive)
        {
            legacySaveToolStripMenuItem.Checked = false;
            autoLayersToolStripMenuItem.Checked = false;
            checkBoxTemplateFocus.Checked = false;
        }

        importTexturesToolStripMenuItem.Enabled = state.CanImportAssetsToLayer;
        importTxdToolStripMenuItem.Enabled = state.CanImportAssetsToLayer;
        importModelsToolStripMenuItem.Enabled = state.CanImportAssetsToLayer;
        importMultipleAssetsToolStripMenuItem.Enabled = state.CanImportAssetsToLayer;
        toolStripMenuItem_Import.Enabled = buttonImportAsset.Enabled = state.CanImportAssetsToLayer;
        toolStripMenuItem_Paste.Enabled = buttonPasteAssets.Enabled = state.CanImportAssetsToLayer;
        addTemplateToolStripMenuItem.Enabled = state.CanImportAssetsToLayer;

        exportAllTexturesToolStripMenuItem.Enabled = state.CanExportTextures;
        exportTxdToolStripMenuItem.Enabled = state.CanExportTextures;
        exportAllSoundsToolStripMenuItem.Enabled = state.CanExportSounds;
        exportAllSoundsRawToolStripMenuItem.Enabled = state.CanExportSounds;

        removeLayerToolStripMenuItem.Enabled = buttonRemoveLayer.Enabled = state.CanRemoveLayer;
        moveLayerUpToolStripMenuItem.Enabled = buttonArrowUp.Enabled = state.CanMoveLayerUp;
        moveLayerDownToolStripMenuItem.Enabled = buttonArrowDown.Enabled = state.CanMoveLayerDown;

        toolStripMenuItem_Duplicate.Enabled = buttonDuplicateAsset.Enabled = state.CanEditAsset;
        toolStripMenuItem_Copy.Enabled = buttonCopyAsset.Enabled = state.CanEditAsset;
        toolStripMenuItem_Remove.Enabled = buttonRemoveAsset.Enabled = state.CanEditAsset;
        toolStripMenuItem_ExportRaw.Enabled = buttonExportRawAsset.Enabled = state.CanEditAsset;
        toolStripMenuItem_EditData.Enabled = buttonEditDataAsset.Enabled = state.CanEditAsset;
        toolStripMenuItem_MultiEdit.Enabled = buttonMultiEditAsset.Enabled = state.CanEditAsset;
        toolStripMenuItem_CreateGroup.Enabled = state.CanEditAsset;
        toolStripMenuItem_View.Enabled = buttonView.Enabled = state.CanViewSelectedAsset;
        toolStripMenuItem_EditHeader.Enabled = buttonEditAsset.Enabled = state.CanEditSingleAsset;

        buildCollisionTreeForAllModelsToolStripMenuItem.Enabled = state.CanBuildCollisionTree;
        coll36toolStripMenuItem.Enabled = state.CanUseColl36;
        coll36sortTrianglesToolStripMenuItem.Enabled = state.CanUseColl36;
    }

    private void SetupAssetVisibilityButtons() => Program.MainForm?.SetupAssetVisibilityButtons();
}
