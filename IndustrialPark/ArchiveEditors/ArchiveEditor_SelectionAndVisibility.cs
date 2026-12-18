using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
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

        bool shouldClearOthers = ArchiveEditorShortcutRouter.ShouldClearOtherEditorsOnSelection(Control.ModifierKeys);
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

        toolStripStatusLabelSelectionCount.Text = ArchiveEditorMenuStateCoordinator.FormatSelectionCountLabel(listViewAssets.SelectedItems.Count, listViewAssets.Items.Count);

        if (clearOtherEditors)
            foreach (var ae in Program.ArchiveEditors.Where(ae => ae != this))
                ae.ClearSelectedAssets();

        selectionManager.SetSelected(listViewAssets.SelectedItems.Cast<ListViewItem>().Select(item => archive.GetHost((uint)item.Tag)));

        SetMenuItemsEnabled();
    }

    private void SyncSelectionMutation(
        Action mutateListView,
        IEnumerable<AssetHost> explicitSelection = null,
        bool clearSelection = false,
        bool useBeginUpdate = true)
    {
        CancelPendingSelectionUpdate();
        using (BeginUiMutation())
        {
            if (useBeginUpdate)
                listViewAssets.BeginUpdate();
            try
            {
                mutateListView?.Invoke();
            }
            finally
            {
                if (useBeginUpdate)
                    listViewAssets.EndUpdate();
            }
        }

        if (clearSelection)
            selectionManager.UnselectAll();
        else if (explicitSelection != null)
            selectionManager.SetSelected(explicitSelection);
        else if (archive != null)
            selectionManager.SetSelected(listViewAssets.SelectedItems.Cast<ListViewItem>().Select(item => archive.GetHost((uint)item.Tag)));

        toolStripStatusLabelSelectionCount.Text = ArchiveEditorMenuStateCoordinator.FormatSelectionCountLabel(listViewAssets.SelectedItems.Count, listViewAssets.Items.Count);
        SetMenuItemsEnabled();
    }

    public void ClearSelectedAssets()
    {
        SyncSelectionMutation(
            () => listViewAssets.SelectedIndices.Clear(),
            clearSelection: true,
            useBeginUpdate: false);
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

    internal static bool TryBuildSelectionWithoutAsset(
        Archive archive,
        uint? assetID,
        IEnumerable<AssetHost> selectedHosts,
        out List<AssetHost> updatedSelection)
    {
        updatedSelection = null;
        if (archive == null || !assetID.HasValue || !archive.ContainsAsset(assetID.Value))
            return false;

        var hosts = selectedHosts?.ToList() ?? [];
        if (hosts.RemoveAll(h => h != null && h.AssetID == assetID.Value) == 0)
            return false;

        updatedSelection = hosts;
        return true;
    }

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

        var hosts = new List<AssetHost>();
        if (assets != null)
        {
            foreach (Asset a in assets)
            {
                if (a != null && archive.TryGetHost(a.assetID, out var existingHost) && ReferenceEquals(existingHost.LegacyAsset, a))
                    hosts.Add(existingHost);
            }
        }

        SetSelectedHosts(hosts, clearIfEmpty, dontChangeType);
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
            currentlyListedIds: new ListedAssetIdSet(listViewItemsByAssetId));

        if (target.Action == AssetSelectionAction.ClearSelection)
        {
            SyncSelectionMutation(
                () => listViewAssets.SelectedIndices.Clear(),
                clearSelection: true,
                useBeginUpdate: false);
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

    /// <summary>
    /// Selects <paramref name="hosts"/> among the rows in the asset list.
    /// </summary>
    private bool SelectListedHosts(IReadOnlyList<AssetHost> hosts, bool addMissingAssets = false)
    {
        if (hosts == null || hosts.Count == 0)
            return false;

        var wantedIds = new uint[hosts.Count];
        for (int i = 0; i < hosts.Count; i++)
            wantedIds[i] = hosts[i].AssetID;

        ListedSelectionPlan plan = AssetListSelectionAndFilterPlanner.PlanListedSelection(
            wantedIds,
            listViewItemsByAssetId,
            static item => item.Index,
            addMissingAssets);

        if (!plan.AllFound)
            return false;

        if (plan.MissingAssetIds.Count != 0)
        {
            var missingSet = plan.MissingAssetIds.ToHashSet();
            var missingHosts = hosts.Where(host => missingSet.Contains(host.AssetID)).ToList();
            AddHostRows(missingHosts, new HashSet<uint>());
        }

        var targetItems = new List<ListViewItem>(hosts.Count);
        var seenIds = new HashSet<uint>();
        int firstRowIndex = int.MaxValue;
        foreach (AssetHost host in hosts)
        {
            if (seenIds.Add(host.AssetID) && listViewItemsByAssetId.TryGetValue(host.AssetID, out ListViewItem item))
            {
                targetItems.Add(item);
                int idx = item.Index;
                if (idx >= 0 && idx < firstRowIndex)
                    firstRowIndex = idx;
            }
        }

        SyncSelectionMutation(
            () =>
            {
                listViewAssets.SelectedIndices.Clear();
                foreach (ListViewItem item in targetItems)
                    item.Selected = true;
            },
            explicitSelection: hosts);

        if (firstRowIndex != int.MaxValue)
            listViewAssets.EnsureVisible(firstRowIndex);

        Program.EditorManager?.OpenAutoDockedEditors(hosts, this);

        return true;
    }

    private void checkBoxTemplateFocus_Click(object sender, EventArgs e) => SetTargetedOn();

    private void checkBoxTemplateFocus_CheckedChanged(object sender, EventArgs e)
    {
        if (checkBoxTemplateFocus.Checked)
            checkBoxTemplateFocus.BackColor = Program.IsDarkMode ? Color.DarkGreen : Color.LightGreen;
        else
            checkBoxTemplateFocus.BackColor = Program.IsDarkMode ? SystemColors.Control : SystemColors.ActiveBorder;
    }

    public void SetTargetedOff() => checkBoxTemplateFocus.Checked = false;

    public void SetTargetedOn()
    {
        if (archive == null)
            return;

        Program.ArchiveManager.ClearTemplateFocus();
        checkBoxTemplateFocus.Checked = true;
        if (Program.MainForm.AutoDockArchiveEditors && Program.MainForm.ShowToolbar)
            Program.MainForm.DockAssetList(this);
    }

    public void HideAssets(HashSet<AssetHost> hosts)
    {
        if (archive == null || hosts == null || hosts.Count == 0 || listViewAssets.SelectedItems.Count == 0)
            return;

        var toHide = new List<ListViewItem>();
        foreach (ListViewItem item in listViewAssets.SelectedItems)
            if (item.Checked && archive.TryGetHost((uint)item.Tag, out AssetHost host) && hosts.Contains(host))
                toHide.Add(item);

        if (toHide.Count == 0)
            return;

        SyncSelectionMutation(() =>
        {
            foreach (var item in toHide)
            {
                item.Checked = false;
                item.Selected = false;
            }
        });
    }

    public void HideAssets(HashSet<Asset> assets)
    {
        if (assets == null || assets.Count == 0 || archive == null)
            return;

        var hosts = new HashSet<AssetHost>();
        foreach (var asset in assets)
            if (asset != null && archive.TryGetHost(asset.assetID, out var host))
                hosts.Add(host);

        HideAssets(hosts);
    }

    public void Unhide(HashSet<AssetHost> hosts)
    {
        if (hosts == null || hosts.Count == 0 || archive == null)
            return;

        var toUnhide = new List<ListViewItem>();
        foreach (AssetHost host in hosts)
        {
            if (host != null
                && listViewItemsByAssetId.TryGetValue(host.AssetID, out ListViewItem item)
                && !item.Checked
                && archive.TryGetHost(host.AssetID, out AssetHost archiveHost)
                && hosts.Contains(archiveHost))
            {
                toUnhide.Add(item);
            }
        }

        if (toUnhide.Count == 0)
            return;

        SyncSelectionMutation(() =>
        {
            foreach (var item in toUnhide)
            {
                item.Checked = true;
                item.Selected = true;
            }
        });
    }

    public void Unhide(HashSet<Asset> assets)
    {
        if (assets == null || assets.Count == 0 || archive == null)
            return;

        var hosts = new HashSet<AssetHost>();
        foreach (var asset in assets)
            if (asset != null && archive.TryGetHost(asset.assetID, out var host))
                hosts.Add(host);

        Unhide(hosts);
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

        var itemsToUncheck = new List<ListViewItem>();
        foreach (uint id in hiddenIDs)
        {
            if (listViewItemsByAssetId.TryGetValue(id, out ListViewItem item) && item.Checked)
                itemsToUncheck.Add(item);
        }

        if (itemsToUncheck.Count == 0)
            return;

        using var _ = BeginUiMutation();
        listViewAssets.BeginUpdate();
        try
        {
            foreach (ListViewItem item in itemsToUncheck)
                item.Checked = false;
        }
        finally
        {
            listViewAssets.EndUpdate();
        }
    }

    public bool UnhideAllAssets()
    {
        if (archive == null)
            return false;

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
