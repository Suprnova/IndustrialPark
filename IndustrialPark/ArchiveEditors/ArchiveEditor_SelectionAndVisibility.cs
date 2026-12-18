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

        toolStripStatusLabelSelectionCount.Text = ArchiveEditorMenuStateCoordinator.FormatSelectionCountLabel(listViewAssets.SelectedItems.Count, listViewAssets.Items.Count);

        if (clearOtherEditors)
            foreach (var ae in Program.ArchiveEditors.Where(ae => ae != this))
                ae.ClearSelectedAssets();

        selectionManager.SetSelected(listViewAssets.SelectedItems.Cast<ListViewItem>().Select(item => archive.GetHost((uint)item.Tag)));

        SetMenuItemsEnabled();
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
        Program.EditorManager.OpenAutoDockedEditors(hosts, this);
        SetMenuItemsEnabled();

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
        Program.ArchiveManager.ClearTemplateFocus();
        checkBoxTemplateFocus.Checked = true;
        if (Program.MainForm.AutoDockArchiveEditors && Program.MainForm.ShowToolbar)
            Program.MainForm.DockAssetList(this);
    }

    public void HideAssets(HashSet<AssetHost> hosts)
    {
        if (hosts == null || hosts.Count == 0 || listViewAssets.SelectedItems.Count == 0)
            return;

        var toHide = new List<ListViewItem>();
        foreach (ListViewItem item in listViewAssets.SelectedItems)
            if (item.Checked && archive.TryGetHost((uint)item.Tag, out AssetHost host) && hosts.Contains(host))
                toHide.Add(item);

        if (toHide.Count == 0)
            return;

        CancelPendingSelectionUpdate();
        using (BeginUiMutation())
        {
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

        selectionManager.SetSelected(listViewAssets.SelectedItems.Cast<ListViewItem>().Select(item => archive.GetHost((uint)item.Tag)));
        toolStripStatusLabelSelectionCount.Text = ArchiveEditorMenuStateCoordinator.FormatSelectionCountLabel(listViewAssets.SelectedItems.Count, listViewAssets.Items.Count);
        SetMenuItemsEnabled();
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
        if (hosts == null || hosts.Count == 0)
            return;

        bool prevChanging = programIsChangingStuff;
        programIsChangingStuff = true;
        listViewAssets.BeginUpdate();
        try
        {
            foreach (ListViewItem item in listViewAssets.Items)
                if (!item.Checked)
                {
                    if (archive.TryGetHost((uint)item.Tag, out AssetHost host) && hosts.Contains(host))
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
