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

    private bool suppressAssetPropertyChanged = false;
    private readonly AssetPropertyChangeBatchCoordinator propertyChangeBatch = new();
    private readonly Dictionary<AssetHost, Action> hostPropertySubscriptions = new(ReferenceEqualityComparer.Instance);

    public IDisposable BeginPropertyChangeBatch() =>
        propertyChangeBatch.BeginBatch(FlushCoalescedPropertyChanges);

    private void ArchiveSubscriptions()
    {
        ClearHostPropertySubscriptions(hostPropertySubscriptions);

        var initialAutocomplete = new AutoCompleteStringCollection();
        string[] initialNames = autocompleteTracker.Reset(archive.Hosts.Select(h => h.AssetName));
        if (initialNames.Length > 0)
            initialAutocomplete.AddRange(initialNames);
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
            var refreshKind = ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete | ArchiveRefreshKind.Menus;
            var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
            if (adapter != null && adapter.IsPositionable)
            {
                refreshCoordinator.RecordTransformMutation(host.AssetID, adapter.IsMarker);
                refreshKind |= ArchiveRefreshKind.ReferencedTransforms;
            }

            NotifyArchiveStateChanged(refreshKind, host.AssetID, true, host.AssetName);
            RunOnUiThreadIfNeeded(() => Program.EditorManager?.TryRebindAssetEditor(archive, host));
            historyManager.AddAsset(host);
            TrackHostPropertySubscription(hostPropertySubscriptions, host, AssetPropertyChanged);
        });

        archive.Subscriber.SubscribeToHostRemoved((host, _) =>
        {
            UntrackHostPropertySubscription(hostPropertySubscriptions, host);
            NotifyArchiveStateChanged(ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete | ArchiveRefreshKind.Menus, host.AssetID, false, host.AssetName);
            selectionManager.Unselect(host);
            historyManager.RemoveAsset(host.AssetID);
            if (host.LegacyAsset is AssetRWTX rwtx)
                Program.TextureManager.RemoveTexture(rwtx.Name, archive, rwtx.assetID);
            if (Program.EditorManager?.IsAssetDataSwap(archive, host) != true)
                RunOnUiThreadIfNeeded(() => Program.EditorManager?.CloseEditor(host));
        });

        foreach (var host in archive.Hosts)
            TrackHostPropertySubscription(hostPropertySubscriptions, host, AssetPropertyChanged);

        TransactionBegin = null;
        TransactionEnd = null;
        TransactionBegin += () => Program.UndoBuffer.BeginTransaction(this);
        TransactionEnd += () => Program.UndoBuffer.EndTransaction(this);

        archive.Subscriber.SetupUndoBuffer(this, WinFormsArchiveHost.Instance.Undo);
        Program.ArchiveManager.NotifyAssetReferencesChanged();
    }

    private void RunOnUiThreadIfNeeded(Action action) =>
        UiThreadMarshaler.Post(this, action);

    private T InvokeOnUiThread<T>(Func<T> func) =>
        UiThreadMarshaler.InvokeOrDefault(this, func);

    internal void NotifyArchiveStateChanged(ArchiveRefreshKind refreshKind = ArchiveRefreshKind.Menus, uint? assetID = null, bool? added = null, string assetName = null)
    {
        refreshCoordinator.RecordAssetMutation(assetID, added, assetName);

        bool invalidateAssetReferences = refreshKind.HasFlag(ArchiveRefreshKind.AssetMutations)
            || refreshKind.HasFlag(ArchiveRefreshKind.AssetReferences);
        bool invalidateLinkAutocomplete = refreshKind != ArchiveRefreshKind.None
            || refreshKind.HasFlag(ArchiveRefreshKind.LinkAutocomplete);
        if (invalidateAssetReferences || invalidateLinkAutocomplete)
            refreshCoordinator.RecordReferenceInvalidation(invalidateAssetReferences, invalidateLinkAutocomplete);

        ArchiveStateChanged?.Invoke(refreshKind);
    }

    private void HandleArchiveStateChanged(ArchiveRefreshKind refreshKind)
    {
        UiThreadMarshaler.Post(this, () =>
        {
            UnsavedChanges = true;
            refreshCoordinator.RequestRefresh(refreshKind);
        });
    }

    private void RefreshArchiveView(ArchiveRefreshBatch batch)
    {
        if (archive == null || IsDisposed)
            return;

        ArchiveRefreshKind refreshKind = batch.Kind;

        if (batch.MovedAssetIDs.Count > 0)
            RefreshReferencedTransformMatrices(batch.MovedAssetIDs, batch.MovedMarkerIDs);

        bool notifiedAssetReferences = false;
        if (batch.InvalidateAssetReferences)
        {
            Program.ArchiveManager?.NotifyAssetReferencesChanged();
            notifiedAssetReferences = Program.ArchiveManager != null;
        }

        if (batch.InvalidateLinkAutocomplete
            && (!notifiedAssetReferences || !LinkEditorAutocompleteCache.IsSubscribedTo(Program.ArchiveManager)))
        {
            LinkEditor.InvalidateAutocompleteCache();
        }

        if (refreshKind.HasFlag(ArchiveRefreshKind.Autocomplete))
            RefreshAutocompleteSource(batch.AddedAutocompleteNames, batch.RemovedAutocompleteNames);

        bool refreshSelection = refreshKind.HasFlag(ArchiveRefreshKind.LayerList)
            || refreshKind.HasFlag(ArchiveRefreshKind.AssetMutations)
            || refreshKind.HasFlag(ArchiveRefreshKind.Layout);
        IReadOnlyList<uint> requestedSelectionIds = refreshCoordinator.ConsumeRequestedSelectionAssetIDs();
        var selectedHosts = requestedSelectionIds != null
            ? requestedSelectionIds.Where(archive.ContainsAsset).Select(archive.GetHost).ToList()
            : refreshSelection ? SelectedHosts.ToList() : null;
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
            using (BeginUiMutation())
            {
                if (selectedLayer >= 0 && selectedLayer < comboBoxLayers.Items.Count)
                    SelectedLayerIndex = selectedLayer;
                else
                    SelectFirstLayer();
                if (SelectedLayerIndex >= 0)
                    ShowSelectedLayerType();
            }
        }

        if (!archive.AutoLayers && refreshKind.HasFlag(ArchiveRefreshKind.LayerMetadata))
            RefreshLayerLabels();

        if (!archive.AutoLayers && refreshKind.HasFlag(ArchiveRefreshKind.AssetMutations) && !refreshKind.HasFlag(ArchiveRefreshKind.LayerList))
            RefreshLayerLabels();

        bool listRebuilt = layoutChanged;
        if (!layoutChanged && refreshKind.HasFlag(ArchiveRefreshKind.LayerList))
        {
            PopulateAssetListAndComboBox();
            listRebuilt = true;
        }
        else if (!layoutChanged && refreshKind.HasFlag(ArchiveRefreshKind.AssetMutations))
        {
            listRebuilt = RefreshAssetMutations(batch.AddedAssetIDs, batch.RemovedAssetIDs);
        }

        bool skipSelection = refreshCoordinator.ConsumeSkipNextSelectionRefresh();
        if (requestedSelectionIds != null || (refreshSelection && (listRebuilt || !skipSelection)))
            SetSelectedHosts(selectedHosts);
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

    internal static Action WireHostPropertyChanged(AssetHost host, Action<AssetHost, bool> onChanged)
    {
        if (host == null || onChanged == null)
            return null;

        Action<bool> handler = hard => onChanged(host, hard);
        if (host.LegacyAsset is Asset asset)
        {
            asset.PropertyChanged += handler;
            return () => asset.PropertyChanged -= handler;
        }

        host.AssetPropertyChanged += handler;
        return () => host.AssetPropertyChanged -= handler;
    }

    internal static void TrackHostPropertySubscription(
        Dictionary<AssetHost, Action> subscriptions,
        AssetHost host,
        Action<AssetHost, bool> onChanged)
    {
        if (subscriptions == null || host == null || onChanged == null)
            return;

        if (subscriptions.TryGetValue(host, out var existingUnsubscribe))
            existingUnsubscribe?.Invoke();

        var unsubscribe = WireHostPropertyChanged(host, onChanged);
        if (unsubscribe != null)
            subscriptions[host] = unsubscribe;
    }

    internal static bool UntrackHostPropertySubscription(
        Dictionary<AssetHost, Action> subscriptions,
        AssetHost host)
    {
        if (subscriptions == null || host == null)
            return false;

        if (!subscriptions.Remove(host, out var unsubscribe))
            return false;

        unsubscribe?.Invoke();
        return true;
    }

    internal static void ClearHostPropertySubscriptions(Dictionary<AssetHost, Action> subscriptions)
    {
        if (subscriptions == null || subscriptions.Count == 0)
            return;

        foreach (var unsubscribe in subscriptions.Values)
            unsubscribe?.Invoke();
        subscriptions.Clear();
    }

    public void AssetPropertyChanged(Asset asset, bool hard)
    {
        if (asset == null)
            return;

        var host = archive != null && archive.TryGetHost(asset.assetID, out var existingHost)
            ? existingHost
            : AssetHost.FromLegacy(asset, archive?.Platform ?? Platform.GameCube, asset.alignment);
        AssetPropertyChanged(host, hard);
    }

    public void AssetPropertyChanged(AssetHost host, bool hard)
    {
        if (suppressAssetPropertyChanged || host == null)
            return;

        historyManager?.FlushChangesToUndoBuffer(this, host, hard);
        if (host.LegacyAsset is AssetRWTX rwtx)
            TextureConverter.EnableTextureForDisplay(rwtx);

        if (propertyChangeBatch.TryRecord(host))
            return;

        RefreshReferencedTransformMatrices(host);
        UpdateListView(host);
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

        AssetPropertyChangeBatchCoordinator.CollectBatch(
            hosts,
            archive.ContainsAsset,
            updatedHosts,
            movedAssetIDs,
            movedMarkerIDs);

        if (updatedHosts.Count == 0)
            return;

        bool previousSuppress = suppressAssetPropertyChanged;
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
            suppressAssetPropertyChanged = previousSuppress;
        }

        if (propertyChangeBatch.IsBatchActive)
        {
            foreach (var host in updatedHosts.Values)
                propertyChangeBatch.TryRecord(host);
            return;
        }

        FlushCoalescedPropertyChanges(updatedHosts.Values, movedAssetIDs, movedMarkerIDs);
    }

    private void FlushCoalescedPropertyChanges(
        IReadOnlyCollection<AssetHost> updatedHosts,
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs)
    {
        if (IsDisposed || updatedHosts == null || updatedHosts.Count == 0)
            return;

        if (movedAssetIDs != null && movedAssetIDs.Count > 0)
            RefreshReferencedTransformMatrices(movedAssetIDs, movedMarkerIDs);

        UpdateListView(updatedHosts);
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

    internal void RefreshReferencedTransformMatrices(AssetHost host)
    {
        if (archive == null || Program.Renderer == null || host == null)
            return;

        var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
        if (adapter == null || !adapter.IsPositionable)
            return;

        var movedAssetIDs = new HashSet<uint> { host.AssetID };
        var movedMarkerIDs = adapter.IsMarker ? new HashSet<uint> { host.AssetID } : new HashSet<uint>();
        RefreshReferencedTransformMatrices(movedAssetIDs, movedMarkerIDs);
    }

    internal void RefreshReferencedTransformMatrices(IPositionableAsset asset)
    {
        if (archive == null || Program.Renderer == null || asset == null)
            return;

        var movedAssetIDs = new HashSet<uint> { asset.assetID };
        var movedMarkerIDs = asset is AssetMRKR ? new HashSet<uint> { asset.assetID } : new HashSet<uint>();
        RefreshReferencedTransformMatrices(movedAssetIDs, movedMarkerIDs);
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
                SelectedItemCount: listViewAssets.SelectedItems.Count,
                HasPositionableSelection: selectionManager.SelectedHosts.Any(IsViewablePositionableHost),
                HasTextures: archive.ContainsAssetWithType(AssetType.Texture),
                HasSounds: archive.ContainsAssetWithType(AssetType.Sound) || archive.ContainsAssetWithType(AssetType.StreamingSound),
                HasModels: archive.ContainsAssetWithType(AssetType.Model),
                Game: archive.Game,
                HasArchive: true));

        newToolStripMenuItem.Enabled = state.CanCreateNewArchive;
        openToolStripMenuItem.Enabled = state.CanOpenArchive;
        closeToolStripMenuItem.Enabled = state.CanCloseArchive;

        bool hasArchive = state.HasArchive;
        legacySaveToolStripMenuItem.Enabled = hasArchive;
        saveToolStripMenuItem.Enabled = hasArchive;
        saveAsToolStripMenuItem.Enabled = hasArchive;
        convertArchiveToolStripMenuItem.Enabled = hasArchive;
        layersToolStripMenuItem.Enabled = hasArchive;
        autoLayersToolStripMenuItem.Enabled = hasArchive;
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
            renameLayerToolStripMenuItem.Enabled = false;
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
