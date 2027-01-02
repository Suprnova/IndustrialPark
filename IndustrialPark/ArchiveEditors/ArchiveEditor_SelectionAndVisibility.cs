using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    private void CancelPendingSelectionUpdate() =>
        selectionCoordinator.CancelPendingSelectionUpdate();

    private void listViewAssets_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (programIsChangingStuff || IsDisposed || Disposing || listViewAssets.IsDisposed)
            return;

        bool shouldClearOthers = ArchiveEditorShortcutRouter.ShouldClearOtherEditorsOnSelection(Control.ModifierKeys);
        selectionCoordinator.QueueSelectionChanged(
            shouldClearOthers,
            scheduleDeferred: IsHandleCreated ? action => UiThreadMarshaler.PostDeferred(this, action) : null,
            applySelectionChanged: ApplyListViewSelectionChanged);
    }

    private void ApplyListViewSelectionChanged(int generation)
    {
        if (!selectionCoordinator.TryConsumePendingSelectionUpdate(generation, out bool clearOtherEditors))
            return;

        if (IsDisposed || Disposing || listViewAssets.IsDisposed || archive == null)
            return;

        UpdateSelectionCountLabel();

        if (clearOtherEditors)
            foreach (var ae in Program.ArchiveEditors.Where(ae => ae != this))
                ae.ClearSelectedAssets();

        selectionManager.SetSelected(listViewAssets.SelectedRows.Select(row => archive.GetHost(row.AssetID)));
        SetMenuItemsEnabled();
    }

    private void SyncSelectionMutation(
        Action mutateListView,
        IEnumerable<AssetHost> explicitSelection = null,
        bool clearSelection = false,
        bool useBeginUpdate = true)
    {
        CancelPendingSelectionUpdate();
        listViewBatchAdapter.RunBatchedUiMutation(
            () => mutateListView?.Invoke(),
            useBeginUpdate: useBeginUpdate);

        if (clearSelection)
            selectionManager.UnselectAll();
        else if (explicitSelection != null)
            selectionManager.SetSelected(explicitSelection);
        else if (archive != null)
            selectionManager.SetSelected(listViewAssets.SelectedRows.Select(row => archive.GetHost(row.AssetID)));

        UpdateSelectionCountLabel();
        SetMenuItemsEnabled();
    }

    public void ClearSelectedAssets() =>
        SyncSelectionMutation(
            () => listViewAssets.SelectRows([]),
            clearSelection: true);

    public bool HasSelectedAssets => selectionManager.SelectedAssetCount > 0;

    public void SetSelectedHost(AssetHost host, bool addToSelection = false, bool toggleSelection = false) =>
        SetSelectedHosts(ArchiveSelectionCoordinator.BuildUpdatedSelection(
            selectionManager.SelectedHosts,
            host,
            addToSelection,
            toggleSelection));

    public void SetSelectedAsset(Asset asset, bool addToSelection = false, bool toggleSelection = false) =>
        SetSelectedHost(
            ArchiveSelectionCoordinator.ResolveLegacyHost(archive, asset),
            addToSelection,
            toggleSelection);

    internal static bool TryBuildSelectionWithoutAsset(
        Archive archive,
        uint? assetID,
        IEnumerable<AssetHost> selectedHosts,
        out List<AssetHost> updatedSelection) =>
        ArchiveSelectionCoordinator.TryBuildSelectionWithoutAsset(archive, assetID, selectedHosts, out updatedSelection);

    public void RemoveFromSelection(uint? assetID)
    {
        if (TryBuildSelectionWithoutAsset(archive, assetID, selectionManager.SelectedHosts, out List<AssetHost> hosts))
            SetSelectedHosts(hosts);
    }

    public void SetSelectedAssets(IEnumerable<Asset> assets, bool clearIfEmpty = true, bool dontChangeType = false)
    {
        if (archive == null)
        {
            SetSelectedHosts(null, clearIfEmpty, dontChangeType);
            return;
        }

        SetSelectedHosts(
            ArchiveSelectionCoordinator.ResolveOwnedLegacyHosts(archive, assets),
            clearIfEmpty,
            dontChangeType);
    }

    internal int SetSelectedHostsCallCount { get; private set; }

    public void SetSelectedHosts(IEnumerable<AssetHost> hosts, bool clearIfEmpty = true, bool dontChangeType = false)
    {
        SetSelectedHostsCallCount++;

        if (archive == null)
        {
            if (clearIfEmpty)
                ClearSelectedAssets();
            return;
        }

        var hostList = hosts?.ToList() ?? [];

        AssetSelectionTarget target = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            hostList,
            clearIfEmpty,
            dontChangeType,
            AlwaysListAllAssets,
            curSelectedType,
            archive.AutoLayers,
            SelectedLayerIndex,
            host => archive.TryGetHost(host.AssetID, out var existingHost) && ReferenceEquals(existingHost, host),
            archive.GetLayerFromAssetID,
            isSearchActive: assetListController.IsSearchActive,
            currentlyListedIds: new ListedAssetIdSet<AssetListRow>(listViewAssets.RowsByAssetID));

        if (target.Action == AssetSelectionAction.ClearSelection)
        {
            ClearSelectedAssets();
            return;
        }

        if (target.Action == AssetSelectionAction.NoOp)
            return;

        using var _ = BeginUiMutation();
        if (target.Action == AssetSelectionAction.SelectInCurrentList)
        {
            SelectListedHosts(hostList, addMissingAssets: !target.PreserveSearchState);
            return;
        }

        if (target.ExitSearch)
            ResetSearchFilterState(target.TargetLayerIndex);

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

    private bool SelectListedHosts(IReadOnlyList<AssetHost> hosts, bool addMissingAssets = false)
    {
        if (hosts == null || hosts.Count == 0)
            return false;

        var wantedIds = new uint[hosts.Count];
        for (int i = 0; i < hosts.Count; i++)
            wantedIds[i] = hosts[i].AssetID;

        ListedSelectionPlan plan = AssetListSelectionAndFilterPlanner.PlanListedSelection(
            wantedIds,
            listViewAssets.RowsByAssetID,
            static row => row.Index,
            addMissingAssets);

        if (!plan.AllFound)
            return false;

        if (plan.MissingAssetIds.Count != 0)
        {
            var missingSet = plan.MissingAssetIds.ToHashSet();
            var missingHosts = hosts.Where(host => missingSet.Contains(host.AssetID)).ToList();
            AddHostRows(missingHosts, new HashSet<uint>());
        }

        SyncSelectionMutation(
            () => listViewAssets.SelectRows(wantedIds),
            explicitSelection: hosts);

        if (listViewAssets.SelectedRows.FirstOrDefault() is { } firstSelected)
            listViewAssets.EnsureVisible(firstSelected.Index);

        Program.EditorManager?.OpenAutoDockedEditors(hosts, this);
        return true;
    }

    private void checkBoxTemplateFocus_Click(object sender, EventArgs e) => SetTargetedOn();

    private void checkBoxTemplateFocus_CheckedChanged(object sender, EventArgs e)
    {
        checkBoxTemplateFocus.BackColor = checkBoxTemplateFocus.Checked
            ? (Program.IsDarkMode ? Color.DarkGreen : Color.LightGreen)
            : (Program.IsDarkMode ? SystemColors.Control : SystemColors.ActiveBorder);
    }

    public void SetTargetedOff() => checkBoxTemplateFocus.Checked = false;

    public void SetTargetedOn()
    {
        if (archive == null || !LiveFormGuard.IsLive(this))
            return;

        Program.ArchiveManager?.ClearTemplateFocus();
        if (LiveFormGuard.IsLive(checkBoxTemplateFocus))
            checkBoxTemplateFocus.Checked = true;

        if (LiveFormGuard.TryGetLiveMainForm(out MainForm mainForm) &&
            mainForm.AutoDockArchiveEditors &&
            mainForm.ShowToolbar)
        {
            mainForm.DockAssetList(this);
        }
    }

    public void HideAssets(HashSet<AssetHost> hosts)
    {
        if (!CanMutateSynchronously() || hosts == null || hosts.Count == 0)
            return;

        List<AssetListRow> selected = listViewAssets.SelectedRows.ToList();
        List<uint> remaining = selected
            .Select(row => row.AssetID)
            .Where(id => !archive.TryGetHost(id, out AssetHost host) || !hosts.Contains(host))
            .ToList();
        if (remaining.Count != selected.Count)
            SyncSelectionMutation(() => listViewAssets.SelectRows(remaining));
        listViewAssets.Invalidate();
    }

    public void HideAssets(HashSet<Asset> assets) =>
        HideAssets(ArchiveSelectionCoordinator.ResolveLegacyHostSet(archive, assets));

    public void Unhide(HashSet<AssetHost> hosts)
    {
        if (hosts == null || hosts.Count == 0 || !CanMutateSynchronously())
            return;

        List<uint> toSelect = hosts
            .Where(host => host != null
                && listViewAssets.RowsByAssetID.ContainsKey(host.AssetID)
                && archive.TryGetHost(host.AssetID, out AssetHost archiveHost)
                && hosts.Contains(archiveHost))
            .Select(host => host.AssetID)
            .ToList();
        if (toSelect.Count == 0)
            return;

        SyncSelectionMutation(() => listViewAssets.SelectRows([.. listViewAssets.SelectedRows.Select(row => row.AssetID), .. toSelect]));
        listViewAssets.Invalidate();
    }

    public void Unhide(HashSet<Asset> assets) =>
        Unhide(ArchiveSelectionCoordinator.ResolveLegacyHostSet(archive, assets));

    public void HideAssets(IEnumerable<uint> assetIDs)
    {
        if (!CanMutateSynchronously())
            return;

        ArchiveSelectionCoordinator.HideArchiveHostsById(archive, assetIDs);
        listViewAssets.Invalidate();
    }

    public bool UnhideAllAssets()
    {
        if (!CanMutateSynchronously())
            return false;

        bool unhid = ArchiveSelectionCoordinator.UnhideAllArchiveHosts(archive);
        listViewAssets.Invalidate();
        return unhid;
    }

    public void MoveAssetListToControl(Panel destination)
    {
        if (AssetListDocked ||
            !LiveFormGuard.IsLive(this) ||
            !LiveFormGuard.IsLive(destination) ||
            dockingController == null ||
            !LiveFormGuard.IsLive(comboBoxAssetTypes) ||
            !LiveFormGuard.IsLive(textBoxFindAsset) ||
            !LiveFormGuard.IsLive(listViewAssets))
        {
            return;
        }

        bool shouldEnable = !IsBusyOrClosing;
        if (!dockingController.DockControls(destination, comboBoxAssetTypes, textBoxFindAsset, listViewAssets, isEnabled: shouldEnable))
            return;

        listViewAssets.KeyDown += ArchiveEditor_KeyDown;
        listViewAssets.KeyUp += ArchiveEditor_KeyUp;
        listViewAssets.LostFocus += ArchiveEditor_Deactivate;

        AssetListDocked = true;
        SyncEditorUiEnabled(shouldEnable);
        if (LiveFormGuard.IsLive(this))
            Hide();
    }

    public void MoveAssetListBack(Control origin)
    {
        if (!AssetListDocked)
            return;

        bool shouldEnable = !IsBusyOrClosing;
        if (dockingController != null)
        {
            bool undocked = dockingController.UndockControls(
                origin,
                comboBoxAssetTypes,
                textBoxFindAsset,
                listViewAssets,
                isEnabled: shouldEnable);
            if (!undocked && dockingController.IsDocked)
                return;
        }

        if (LiveFormGuard.IsLive(listViewAssets))
        {
            listViewAssets.KeyDown -= ArchiveEditor_KeyDown;
            listViewAssets.KeyUp -= ArchiveEditor_KeyUp;
            listViewAssets.LostFocus -= ArchiveEditor_Deactivate;
        }

        AssetListDocked = false;
        SyncEditorUiEnabled(shouldEnable);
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
        if (!LiveFormGuard.IsLive(this))
            return;

        SetToolStripItemVisible(fileToolStripMenuItem1, value);
        SetToolStripItemVisible(editToolStripMenuItem1, value);
        SetToolStripItemVisible(toolsToolStripMenuItem1, value);
        SetToolStripItemVisible(toolStripSeparatorExtra1, value);

        SetToolStripItemVisible(addLayerToolStripMenuItem, value);
        SetToolStripItemVisible(removeLayerToolStripMenuItem, value);
        SetToolStripItemVisible(moveLayerUpToolStripMenuItem, value);
        SetToolStripItemVisible(moveLayerDownToolStripMenuItem, value);
        SetToolStripItemVisible(toolStripSeparatorLayerEditBox, value);
    }

    private static void SetToolStripItemVisible(ToolStripItem item, bool visible)
    {
        if (item != null && !item.IsDisposed)
            item.Visible = visible;
    }
}
