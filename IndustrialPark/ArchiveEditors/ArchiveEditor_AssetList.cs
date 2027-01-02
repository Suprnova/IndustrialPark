using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.ArchiveEditors.Other;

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
            IEnumerable<AssetHost> hostList = hosts
                ?? (archive.AutoLayers || comboBoxLayers.SelectedItem != null
                    ? archive.GetLayerAssetIDs(SelectedLayerIndex).Select(archive.GetHost).Where(host => type is null || host.AssetKind == type.Value)
                    : []);

            HashSet<AssetHost> selectionSet = select ? selectionHosts?.ToHashSet() ?? [] : [];

            listViewAssets.SetRows(
                hostList.Select(CreateRow),
                selectionSet.Select(host => host.AssetID).ToHashSet(),
                CreateActiveSorter());
            SyncAssetListColumnHeaders();

            if (select)
            {
                if (listViewAssets.SelectedRows.LastOrDefault() is { } lastSelected)
                    listViewAssets.EnsureVisible(lastSelected.Index);

                selectionManager.SetSelected(selectionSet);
                Program.EditorManager?.OpenAutoDockedEditors(selectionSet, this);
            }
        });

        UpdateSelectionCountLabel();
        SetMenuItemsEnabled();
    }

    private void UpdateSelectionCountLabel() =>
        toolStripStatusLabelSelectionCount.Text = ArchiveEditorMenuStateCoordinator.FormatSelectionCountLabel(listViewAssets.SelectedRowCount, listViewAssets.Rows.Count);

    private static AssetListRow CreateRow(AssetHost host)
    {
        var (info, links) = FormatHostListInfo(host);
        return new AssetListRow(
            host.AssetID,
            ImageKey(host),
            host.AssetName,
            host.LegacyAsset?.TypeString ?? AssetTypeContainer.AssetTypeToString(host.AssetKind),
            info,
            links);
    }

    private bool IsAssetShown(uint assetID) =>
        archive?.TryGetHost(assetID, out AssetHost host) != true || !host.IsInvisible;

    internal static (string AssetInfo, string AssetInfoLinks) FormatHostListInfo(AssetHost host) =>
        ArchiveListViewBatchAdapter.FormatHostListInfo(host);

    public void ClearListItems(IEnumerable<uint> assetIDs)
    {
        if (assetIDs == null)
            return;

        bool cleared = false;
        listViewBatchAdapter.RunBatchedUiMutation(() => cleared = listViewAssets.RemoveRows(assetIDs.ToHashSet()));
        if (!cleared)
            return;

        UpdateSelectionCountLabel();
        SetMenuItemsEnabled();
    }

    public void UpdateListView(AssetHost host)
    {
        if (host != null)
            UpdateListView([host]);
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
        {
            foreach (AssetHost host in materializedHosts)
            {
                if (host != null && listViewAssets.RowsByAssetID.TryGetValue(host.AssetID, out AssetListRow row))
                {
                    var (info, links) = FormatHostListInfo(host);
                    row.SetInfo(info, links);
                }
            }

            listViewAssets.Invalidate();
        });
    }

    public void UpdateListView(IEnumerable<Asset> assets) =>
        UpdateListView(ArchiveSelectionCoordinator.ResolveAnyLegacyHosts(archive, assets));

    private bool IsActiveSearchFilter() =>
        assetListController.IsSearchActive;

    private bool RefreshAssetMutations(IEnumerable<uint> addedAssetIDs, IEnumerable<uint> removedAssetIDs)
    {
        if (RefreshAssetTypeComboBoxIfNeeded())
            return true;

        var currentlyListedIds = new ListedAssetIdSet<AssetListRow>(listViewAssets.RowsByAssetID);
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
            UpdateSelectionCountLabel();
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
        List<AssetListRow> rowsToAdd = hosts
            .Where(host => host != null && !listViewAssets.RowsByAssetID.ContainsKey(host.AssetID))
            .DistinctBy(host => host.AssetID)
            .Select(CreateRow)
            .ToList();
        if (rowsToAdd.Count == 0)
            return;

        AddHostRowsCallCount++;
        listViewBatchAdapter.RunBatchedUiMutation(() => listViewAssets.AddRows(rowsToAdd, selectedIDs, CreateActiveSorter()));
    }

    private AssetListViewSorter CreateActiveSorter()
    {
        if (!assetListController.HasActiveSort)
            return null;

        AssetListSortCallCount++;
        return new AssetListViewSorter(assetListController.SortColumn, assetListController.ReverseSorting);
    }

    private void SyncAssetListColumnHeaders()
    {
        for (int i = 0; i < listViewAssets.Columns.Count; i++)
            listViewAssets.Columns[i].Text = AssetListSortHelper.FormatColumnHeader(
                listViewAssets.Columns[i].Text,
                assetListController.HasActiveSort && i == assetListController.SortColumn,
                assetListController.ReverseSorting);
    }

    private void listViewAssets_CheckRequested(IReadOnlyList<AssetListRow> rows, bool isChecked)
    {
        if (!CanMutateSynchronously())
            return;

        foreach (AssetListRow row in rows)
            if (archive.TryGetHost(row.AssetID, out AssetHost host))
                host.IsInvisible = !isChecked;
    }

    private void listViewAssets_ColumnClick(object sender, ColumnClickEventArgs e)
    {
        assetListController.ToggleSortColumn(e.Column);
        listViewBatchAdapter.RunBatchedUiMutation(() =>
        {
            listViewAssets.SortRows(CreateActiveSorter());
            SyncAssetListColumnHeaders();
        });
    }

    private void listViewAssets_MouseDown(object sender, MouseEventArgs e)
    {
        if (IsBusyOrClosing)
            return;

        if (e.Button == MouseButtons.Right)
            contextMenuStrip_ListBoxAssets.Show(listViewAssets.PointToScreen(e.Location));
    }
}
