using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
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

    private void PopulateAssetList(AssetKind? type = null, IEnumerable<AssetHost> hosts = null, bool select = false, IEnumerable<AssetHost> selectionHosts = null, bool preserveSearchState = false)
    {
        curSelectedType = type;
        if (!preserveSearchState)
            ResetSearchFilterState(SelectedLayerIndex);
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

            ApplyActiveSortAndSyncColumnHeaders();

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
                Program.EditorManager?.OpenAutoDockedEditors(selectedToApply, this);
            }
        }
        finally
        {
            listViewAssets.EndUpdate();
            programIsChangingStuff = prevChanging;
        }

        toolStripStatusLabelSelectionCount.Text = ArchiveEditorMenuStateCoordinator.FormatSelectionCountLabel(listViewAssets.SelectedItems.Count, listViewAssets.Items.Count);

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
        var (assetInfo, assetInfoLinks) = FormatHostListInfo(host);

        item.SubItems.AddRange(
        [
            new ListViewItem.ListViewSubItem(item, host.AssetID.ToString("X8")),
            new ListViewItem.ListViewSubItem(item, typeString),
            new ListViewItem.ListViewSubItem(item, assetInfo),
            new ListViewItem.ListViewSubItem(item, assetInfoLinks),
        ]);

        return item;
    }

    internal static (string AssetInfo, string AssetInfoLinks) FormatHostListInfo(AssetHost host)
    {
        if (host == null)
            return (string.Empty, "-");

        string assetInfo = AssetHostDisplayMetadata.FormatInfo(host, id => HexUIntTypeConverter.StringFromAssetID(id));
        string assetInfoLinks = AssetHostDisplayMetadata.FormatLinkCount(host);

        return (AssetListSortHelper.TruncateInfo(assetInfo), assetInfoLinks);
    }

    private string TreatInfo(string info) => AssetListSortHelper.TruncateInfo(info);

    public void ClearListItems(IEnumerable<uint> assetIDs)
    {
        if (assetIDs == null)
            return;

        var ids = assetIDs as HashSet<uint> ?? assetIDs.ToHashSet();
        if (ids.Count == 0)
            return;

        int presentCount = 0;
        uint singlePresentId = 0;
        ListViewItem singlePresentItem = null;
        foreach (uint id in ids)
        {
            if (listViewItemsByAssetId.TryGetValue(id, out ListViewItem item))
            {
                presentCount++;
                if (presentCount == 1)
                {
                    singlePresentId = id;
                    singlePresentItem = item;
                }
                else
                {
                    break;
                }
            }
        }

        if (presentCount == 0)
            return;

        using (BeginUiMutation())
        {
            listViewAssets.BeginUpdate();
            try
            {
                if (presentCount == 1)
                {
                    listViewAssets.Items.Remove(singlePresentItem);
                    listViewItemsByAssetId.Remove(singlePresentId);
                }
                else
                {
                    var remaining = new List<ListViewItem>(Math.Max(0, listViewAssets.Items.Count - presentCount));
                    for (int i = 0; i < listViewAssets.Items.Count; i++)
                    {
                        ListViewItem item = listViewAssets.Items[i];
                        uint id = (uint)item.Tag;
                        if (ids.Contains(id))
                            listViewItemsByAssetId.Remove(id);
                        else
                            remaining.Add(item);
                    }

                    listViewAssets.ListViewItemSorter = null;
                    listViewAssets.Items.Clear();
                    if (remaining.Count > 0)
                        listViewAssets.Items.AddRange(remaining.ToArray());
                    ApplyActiveSortAndSyncColumnHeaders();
                }
            }
            finally
            {
                listViewAssets.EndUpdate();
            }
        }

        toolStripStatusLabelSelectionCount.Text = ArchiveEditorMenuStateCoordinator.FormatSelectionCountLabel(listViewAssets.SelectedItems.Count, listViewAssets.Items.Count);
        SetMenuItemsEnabled();
    }

    public void UpdateListView(AssetHost host)
    {
        if (host == null)
            return;

        if (listViewItemsByAssetId.TryGetValue(host.AssetID, out ListViewItem item))
        {
            var (assetInfo, assetInfoLinks) = FormatHostListInfo(host);
            item.SubItems[3].Text = assetInfo;
            item.SubItems[4].Text = assetInfoLinks;
        }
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

        var updates = new List<(ListViewItem Item, AssetHost Host)>();
        var seen = new HashSet<uint>();
        foreach (var host in hosts)
        {
            if (host != null && seen.Add(host.AssetID) && listViewItemsByAssetId.TryGetValue(host.AssetID, out ListViewItem item))
                updates.Add((item, host));
        }

        if (updates.Count == 0)
            return;

        listViewAssets.BeginUpdate();
        try
        {
            foreach (var (item, host) in updates)
            {
                var (assetInfo, assetInfoLinks) = FormatHostListInfo(host);
                item.SubItems[3].Text = assetInfo;
                item.SubItems[4].Text = assetInfoLinks;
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

    private sealed class ListedAssetIdSet(Dictionary<uint, ListViewItem> itemsByAssetId) : IReadOnlySet<uint>
    {
        public int Count => itemsByAssetId.Count;
        public bool Contains(uint item) => itemsByAssetId.ContainsKey(item);
        public IEnumerator<uint> GetEnumerator() => itemsByAssetId.Keys.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public bool IsProperSubsetOf(IEnumerable<uint> other) => itemsByAssetId.Keys.ToHashSet().IsProperSubsetOf(other);
        public bool IsProperSupersetOf(IEnumerable<uint> other) => itemsByAssetId.Keys.ToHashSet().IsProperSupersetOf(other);
        public bool IsSubsetOf(IEnumerable<uint> other) => itemsByAssetId.Keys.ToHashSet().IsSubsetOf(other);
        public bool IsSupersetOf(IEnumerable<uint> other) => itemsByAssetId.Keys.ToHashSet().IsSupersetOf(other);
        public bool Overlaps(IEnumerable<uint> other) => other.Any(itemsByAssetId.ContainsKey);
        public bool SetEquals(IEnumerable<uint> other) => itemsByAssetId.Keys.ToHashSet().SetEquals(other);
    }

    private bool IsActiveSearchFilter() =>
        assetListController.IsSearchActive;

    private bool RefreshAssetMutations(IEnumerable<uint> addedAssetIDs, IEnumerable<uint> removedAssetIDs)
    {
        if (RefreshAssetTypeComboBoxIfNeeded())
            return true;

        var currentlyListedIds = new ListedAssetIdSet(listViewItemsByAssetId);
        bool searchActive = IsActiveSearchFilter();

        AssetHostMutationDiff diff = AssetHostSearchAndDiffHelper.ComputeHostMutationDiff(
            addedAssetIDs,
            removedAssetIDs,
            currentlyListedIds,
            archive.ContainsAsset,
            archive.GetHost,
            curSelectedType,
            archive.AutoLayers,
            SelectedLayerIndex,
            archive.GetLayerFromAssetID,
            isSearchActive: searchActive,
            searchQuery: searchActive ? assetListController.ActiveSearchQuery : null,
            getTypeDisplayName: GetAssetTypeDisplayName);

        if (diff.RemovedIds.Count != 0)
            ClearListItems(diff.RemovedIds);

        if (diff.HostsToAdd.Count != 0)
        {
            var selectedIDs = SelectedAssetIDs.ToHashSet();
            AddHostRows(diff.HostsToAdd, selectedIDs);
        }

        if (diff.RemovedIds.Count != 0 || diff.HostsToAdd.Count != 0)
        {
            toolStripStatusLabelSelectionCount.Text = ArchiveEditorMenuStateCoordinator.FormatSelectionCountLabel(listViewAssets.SelectedItems.Count, listViewAssets.Items.Count);
            SetMenuItemsEnabled();
        }

        return false;
    }

    private bool IsAssetVisibleInCurrentList(AssetHost host) =>
        AssetListSelectionAndFilterPlanner.IsAssetVisible(host, curSelectedType, archive.AutoLayers, SelectedLayerIndex, archive.GetLayerFromAssetID);

    private bool RefreshAssetTypeComboBoxIfNeeded()
    {
        bool searchActive = IsActiveSearchFilter();
        if (searchActive && !archive.AutoLayers)
            return false;

        var expectedTypes = archive.AssetTypesOnLayer(SelectedLayerIndex).ToHashSet();
        var currentTypes = comboBoxAssetTypes.Items
            .Cast<AssetTypeContainer>()
            .Select(container => container.assetType)
            .Where(type => type.HasValue)
            .Select(type => type.Value);

        AssetTypeFilterRefreshResult refreshResult = AssetListSelectionAndFilterPlanner.ResolveTypeFilterRefresh(
            curSelectedType,
            expectedTypes,
            currentTypes);

        if (!refreshResult.TypesChanged)
            return false;

        using (BeginUiMutation())
        {
            PopulateAssetTypeComboBox(false);

            if (refreshResult.NextSelectedType.HasValue)
            {
                comboBoxAssetTypes.SelectedItem = comboBoxAssetTypes.Items
                    .Cast<AssetTypeContainer>()
                    .FirstOrDefault(container => container.assetType == refreshResult.NextSelectedType);
            }
            else
            {
                curSelectedType = null;
                if (refreshResult.SelectAllOption && comboBoxAssetTypes.Items.Count > 0)
                    comboBoxAssetTypes.SelectedIndex = 0;
            }
        }

        if (refreshResult.RequiresFullListRebuild && !searchActive)
        {
            PopulateAssetList();
            return true;
        }

        return false;
    }

    public void AddToAssetList(Asset asset) => AddToAssetList([asset]);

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

    internal int AddHostRowsCallCount { get; private set; }
    internal int AssetListSortCallCount { get; private set; }

    internal void ResetUiBatchCounters()
    {
        AddHostRowsCallCount = 0;
        AssetListSortCallCount = 0;
        SetSelectedHostsCallCount = 0;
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

        AddHostRowsCallCount++;

        using var _ = BeginUiMutation();
        listViewAssets.BeginUpdate();
        try
        {
            listViewAssets.ListViewItemSorter = null;
            listViewAssets.Items.AddRange(itemsToAdd.ToArray());
            ApplyActiveSortAndSyncColumnHeaders();
        }
        finally
        {
            listViewAssets.EndUpdate();
        }
    }

    private void ApplyActiveSortAndSyncColumnHeaders()
    {
        if (assetListController.HasActiveSort)
        {
            listViewAssets.ListViewItemSorter = new AssetListViewSorter(assetListController.SortColumn, assetListController.ReverseSorting);
            AssetListSortCallCount++;
            listViewAssets.Sort();
        }
        else
        {
            listViewAssets.ListViewItemSorter = null;
        }

        SyncAssetListColumnHeaders();
    }

    private void SyncAssetListColumnHeaders()
    {
        for (int i = 0; i < listViewAssets.Columns.Count; i++)
            listViewAssets.Columns[i].Text = AssetListSortHelper.FormatColumnHeader(
                listViewAssets.Columns[i].Text,
                assetListController.HasActiveSort && i == assetListController.SortColumn,
                assetListController.ReverseSorting);
    }

    private void listViewAssets_ItemCheck(object sender, ItemCheckEventArgs e)
    {
        if (programIsChangingStuff || archive == null)
            return;

        if (archive.TryGetHost((uint)listViewAssets.Items[e.Index].Tag, out AssetHost host))
            host.IsInvisible = e.NewValue != CheckState.Checked;
    }

    private void listViewAssets_ColumnClick(object sender, ColumnClickEventArgs e)
    {
        assetListController.ToggleSortColumn(e.Column);
        ApplyActiveSortAndSyncColumnHeaders();
    }

    private void listViewAssets_MouseDown(object sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
            contextMenuStrip_ListBoxAssets.Show(listViewAssets.PointToScreen(e.Location));
    }
}
