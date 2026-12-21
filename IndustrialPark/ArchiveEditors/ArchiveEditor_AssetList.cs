using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    public void PopulateAssetListAndComboBox()
    {
        listViewBatchAdapter.RunUiMutation(() =>
        {
            PopulateAssetTypeComboBox(true);
            PopulateAssetList();
        });
    }

    private void PopulateAssetTypeComboBox(bool selectAllOption)
    {
        comboBoxAssetTypes.BeginUpdate();
        try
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
        finally
        {
            comboBoxAssetTypes.EndUpdate();
        }
    }

    private void PopulateAssetList(AssetKind? type = null, IEnumerable<AssetHost> hosts = null, bool select = false, IEnumerable<AssetHost> selectionHosts = null, bool preserveSearchState = false)
    {
        curSelectedType = type;
        if (!preserveSearchState)
            ResetSearchFilterState(SelectedLayerIndex);
        CancelPendingSelectionUpdate();

        listViewBatchAdapter.RunBatchedUiMutation(() =>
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
                ListView.SelectedIndexCollection selectedIndices = listViewAssets.SelectedIndices;
                int ensureVisible = ArchiveListViewBatchAdapter.GetLastSelectedIndex(
                    selectedIndices,
                    selectedIndices.Count,
                    static (indices, index) => indices[index]);
                if (ensureVisible != -1)
                    listViewAssets.EnsureVisible(ensureVisible);

                IEnumerable<AssetHost> selectedToApply = selectionSet ?? Enumerable.Empty<AssetHost>();
                selectionManager.SetSelected(selectedToApply);
                Program.EditorManager?.OpenAutoDockedEditors(selectedToApply, this);
            }
        });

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

    internal static (string AssetInfo, string AssetInfoLinks) FormatHostListInfo(AssetHost host) =>
        ArchiveListViewBatchAdapter.FormatHostListInfo(host);

    public void ClearListItems(IEnumerable<uint> assetIDs)
    {
        bool cleared = listViewBatchAdapter.ClearItems(
            assetIDs,
            listViewItemsByAssetId,
            removeSingleItem: item => listViewAssets.Items.Remove(item),
            rebuildWithoutIds: ids =>
            {
                var remaining = new List<ListViewItem>(Math.Max(0, listViewAssets.Items.Count - ids.Count));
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
            });

        if (!cleared)
            return;

        toolStripStatusLabelSelectionCount.Text = ArchiveEditorMenuStateCoordinator.FormatSelectionCountLabel(listViewAssets.SelectedItems.Count, listViewAssets.Items.Count);
        SetMenuItemsEnabled();
    }

    public void UpdateListView(AssetHost host)
    {
        if (host == null)
            return;

        UiThreadMarshaler.Post(this, () =>
        {
            if (listViewItemsByAssetId.TryGetValue(host.AssetID, out ListViewItem item))
            {
                var (assetInfo, assetInfoLinks) = FormatHostListInfo(host);
                item.SubItems[3].Text = assetInfo;
                item.SubItems[4].Text = assetInfoLinks;
            }
        });
    }

    public void UpdateListView(Asset asset) =>
        UpdateListView(ArchiveSelectionCoordinator.ResolveLegacyHost(archive, asset));

    public void UpdateListView(IEnumerable<AssetHost> hosts)
    {
        if (hosts == null)
            return;

        IReadOnlyCollection<AssetHost> materializedHosts = hosts as IReadOnlyCollection<AssetHost> ?? hosts.ToList();
        if (materializedHosts.Count == 0)
            return;

        UiThreadMarshaler.Post(this, () =>
            listViewBatchAdapter.UpdateBatch(
                materializedHosts,
                static host => host.AssetID,
                listViewItemsByAssetId,
                static (item, host) =>
                {
                    var (assetInfo, assetInfoLinks) = FormatHostListInfo(host);
                    item.SubItems[3].Text = assetInfo;
                    item.SubItems[4].Text = assetInfoLinks;
                }));
    }

    public void UpdateListView(IEnumerable<Asset> assets) =>
        UpdateListView(ArchiveSelectionCoordinator.ResolveAnyLegacyHosts(archive, assets));

    private bool IsActiveSearchFilter() =>
        assetListController.IsSearchActive;

    private bool RefreshAssetMutations(IEnumerable<uint> addedAssetIDs, IEnumerable<uint> removedAssetIDs)
    {
        if (RefreshAssetTypeComboBoxIfNeeded())
            return true;

        var currentlyListedIds = new ListedAssetIdSet<ListViewItem>(listViewItemsByAssetId);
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
            AddHostRows(diff.HostsToAdd, SelectedAssetIDs.ToHashSet());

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

        listViewBatchAdapter.RunUiMutation(() =>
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
        });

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
        List<AssetHost> hostList = ArchiveSelectionCoordinator.ResolveAnyLegacyHosts(archive, assets);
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
        int added = listViewBatchAdapter.AddMissingHostItems(
            hosts,
            selectedIDs,
            listViewItemsByAssetId,
            ListViewItemFromHost,
            itemsToAdd =>
            {
                AddHostRowsCallCount++;
                listViewAssets.ListViewItemSorter = null;
                listViewAssets.Items.AddRange(itemsToAdd);
                ApplyActiveSortAndSyncColumnHeaders();
            });
        _ = added;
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
        if (programIsChangingStuff)
            return;

        if (!CanMutateSynchronously())
        {
            e.NewValue = e.CurrentValue;
            return;
        }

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
        if (IsBusyOrClosing)
            return;

        if (e.Button == MouseButtons.Right)
            contextMenuStrip_ListBoxAssets.Show(listViewAssets.PointToScreen(e.Location));
    }
}
