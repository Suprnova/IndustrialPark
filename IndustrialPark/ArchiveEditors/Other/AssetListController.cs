using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors;

public readonly record struct AssetRowSortKey(uint AssetID, string ColumnText);

public readonly record struct AssetSortState(int Column, bool ReverseSorting);

public sealed record AssetSearchResult(
    bool IsEmptyQuery,
    bool HasInvalidAssetId,
    uint ParsedAssetId,
    IReadOnlyList<Asset> Assets);

public sealed record AssetHostSearchResult(
    bool IsEmptyQuery,
    bool HasInvalidAssetId,
    uint ParsedAssetId,
    IReadOnlyList<AssetHost> Hosts);

public sealed record AssetMutationDiff(
    IReadOnlySet<uint> RemovedIds,
    IReadOnlyList<Asset> AssetsToAdd);

public sealed record AssetHostMutationDiff(
    IReadOnlySet<uint> RemovedIds,
    IReadOnlyList<AssetHost> HostsToAdd);

public enum AssetSelectionAction
{
    NoOp,
    ClearSelection,
    SelectInCurrentList,
    ReloadList,
}

public sealed record AssetSelectionTarget(
    AssetSelectionAction Action,
    AssetKind? TargetType,
    int TargetLayerIndex,
    bool LayerChanged,
    bool PreserveSearchState = false,
    bool ExitSearch = false);

public sealed record AssetTypeSelectionPlan(
    bool ExitSearch,
    bool RestoreLayer,
    int TargetLayerIndex,
    bool RefreshAssetTypes,
    AssetKind? TargetType);

public sealed record ListedSelectionPlan(
    bool AllFound,
    IReadOnlyList<uint> MissingAssetIds,
    IReadOnlyList<int> SelectedRowIndices);

public sealed record AssetTypeFilterRefreshResult(
    bool TypesChanged,
    AssetKind? NextSelectedType,
    bool SelectAllOption,
    bool RequiresFullListRebuild);

public sealed class AssetListController
{
    public int SortColumn { get; private set; } = -1;
    public bool ReverseSorting { get; private set; }
    public bool HasActiveSort => SortColumn >= 0;

    public string ActiveSearchQuery { get; private set; } = string.Empty;
    public bool IsSearchActive { get; private set; }
    public int PreSearchLayerIndex { get; private set; } = -1;

    public AssetSortState ToggleSortColumn(int column)
    {
        ReverseSorting = (column == SortColumn) && !ReverseSorting;
        SortColumn = column;
        return new AssetSortState(SortColumn, ReverseSorting);
    }

    public void ResetSort()
    {
        SortColumn = -1;
        ReverseSorting = false;
    }

    public string FormatColumnHeader(string columnHeader, int columnIndex) =>
        FormatColumnHeader(columnHeader, HasActiveSort && columnIndex == SortColumn, ReverseSorting);

    public void BeginSearch(string query, int currentLayerIndex, bool autoLayers)
    {
        if (string.IsNullOrEmpty(query))
        {
            ActiveSearchQuery = string.Empty;
            IsSearchActive = false;
            PreSearchLayerIndex = -1;
            return;
        }

        if (!IsSearchActive)
            PreSearchLayerIndex = (!autoLayers && currentLayerIndex >= 0) ? currentLayerIndex : -1;
        else if (PreSearchLayerIndex == -1 && !autoLayers && currentLayerIndex >= 0)
            PreSearchLayerIndex = currentLayerIndex;

        ActiveSearchQuery = query;
        IsSearchActive = true;
    }

    public void UpdateSearch(string query, int currentLayerIndex = -1, bool autoLayers = false)
    {
        if (string.IsNullOrEmpty(query))
        {
            ActiveSearchQuery = string.Empty;
            IsSearchActive = false;
            return;
        }

        if (!IsSearchActive)
        {
            BeginSearch(query, currentLayerIndex, autoLayers);
            return;
        }

        ActiveSearchQuery = query;
    }

    public int ClearSearch(int layerCount, int firstActiveLayerIndex, bool autoLayers)
    {
        int priorLayer = PreSearchLayerIndex;
        ActiveSearchQuery = string.Empty;
        IsSearchActive = false;
        PreSearchLayerIndex = -1;

        if (autoLayers || layerCount <= 0)
            return -1;

        if (priorLayer >= 0 && priorLayer < layerCount)
            return priorLayer;

        if (firstActiveLayerIndex >= 0 && firstActiveLayerIndex < layerCount)
            return firstActiveLayerIndex;

        if (priorLayer >= layerCount)
            return layerCount - 1;

        return -1;
    }

    public void SwitchLayerManually(int layerIndex)
    {
        ActiveSearchQuery = string.Empty;
        IsSearchActive = false;
        PreSearchLayerIndex = -1;
    }

    public AssetTypeSelectionPlan ResolveTypeSelection(
        AssetKind? selectedType,
        bool autoLayers,
        int currentLayerIndex,
        int layerCount,
        int firstActiveLayerIndex,
        Func<int, IEnumerable<AssetKind>> getAssetTypesOnLayer = null)
    {
        if (!IsSearchActive)
        {
            return new AssetTypeSelectionPlan(
                ExitSearch: false,
                RestoreLayer: false,
                TargetLayerIndex: currentLayerIndex,
                RefreshAssetTypes: false,
                TargetType: selectedType);
        }

        int restoredLayerIndex = ClearSearch(layerCount, firstActiveLayerIndex, autoLayers);

        if (autoLayers)
        {
            return new AssetTypeSelectionPlan(
                ExitSearch: true,
                RestoreLayer: false,
                TargetLayerIndex: -1,
                RefreshAssetTypes: false,
                TargetType: selectedType);
        }

        bool needsLayerRestore = currentLayerIndex == -1;
        int targetLayerIndex = needsLayerRestore ? restoredLayerIndex : currentLayerIndex;
        bool layerRestored = needsLayerRestore && targetLayerIndex >= 0;

        AssetKind? resolvedType = selectedType;
        if (needsLayerRestore)
        {
            if (targetLayerIndex < 0)
            {
                resolvedType = null;
            }
            else if (selectedType.HasValue && getAssetTypesOnLayer != null)
            {
                var layerTypes = getAssetTypesOnLayer(targetLayerIndex)?.ToHashSet() ?? [];
                resolvedType = ResolveSelectedTypeAfterRefresh(selectedType, layerTypes);
            }
        }

        return new AssetTypeSelectionPlan(
            ExitSearch: true,
            RestoreLayer: layerRestored,
            TargetLayerIndex: targetLayerIndex,
            RefreshAssetTypes: needsLayerRestore,
            TargetType: resolvedType);
    }

    public static string StripSortIndicator(string columnHeader)
    {
        if (string.IsNullOrEmpty(columnHeader))
            return columnHeader ?? string.Empty;

        if (columnHeader.EndsWith("▲", StringComparison.Ordinal) || columnHeader.EndsWith("▼", StringComparison.Ordinal))
            return columnHeader.Length >= 2 ? columnHeader.Substring(0, columnHeader.Length - 2) : string.Empty;

        return columnHeader;
    }

    public static string FormatColumnHeader(string columnHeader, bool isSortedColumn, bool reverseSorting)
    {
        string stripped = StripSortIndicator(columnHeader);
        if (!isSortedColumn)
            return stripped;

        return stripped + (reverseSorting ? " ▼" : " ▲");
    }

    public static string TruncateInfo(string info)
    {
        if (string.IsNullOrEmpty(info))
            return info ?? string.Empty;

        if (info.Length > 50)
            return info.Substring(0, 47) + "...";

        return info;
    }

    public static int CompareRows(AssetRowSortKey x, AssetRowSortKey y, int column, bool reverseSorting)
    {
        int comp;
        if (column == 1)
        {
            comp = x.AssetID.CompareTo(y.AssetID);
        }
        else if (column == 4)
        {
            int links1 = x.ColumnText == "-" ? -1 : Convert.ToInt32(x.ColumnText);
            int links2 = y.ColumnText == "-" ? -1 : Convert.ToInt32(y.ColumnText);
            comp = links1.CompareTo(links2);
        }
        else
        {
            comp = string.Compare(x.ColumnText, y.ColumnText, StringComparison.CurrentCulture);
        }

        return reverseSorting ? -comp : comp;
    }

    public static AssetSearchResult FilterAssets(
        string query,
        IEnumerable<Asset> assets,
        Func<uint, bool> containsAsset,
        Func<uint, Asset> getAsset,
        Func<AssetType, string> getTypeDisplayName,
        Func<string, uint> parseAssetId = null)
    {
        if (string.IsNullOrEmpty(query))
            return new AssetSearchResult(IsEmptyQuery: true, HasInvalidAssetId: false, ParsedAssetId: 0, Assets: []);

        uint assetID = 0;
        bool hasInvalidAssetId = false;
        try
        {
            assetID = parseAssetId != null
                ? parseAssetId(query)
                : HexUIntTypeConverter.AssetIDFromString(query);
        }
        catch
        {
            hasInvalidAssetId = true;
        }

        var matched = new List<Asset>();
        bool foundAssetID = false;

        if (assets != null)
        {
            foreach (Asset a in assets)
            {
                if ((a.assetName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (getTypeDisplayName(a.assetType)?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    matched.Add(a);
                    if (assetID != 0 && a.assetID == assetID)
                        foundAssetID = true;
                }
            }
        }

        if (assetID != 0 && !foundAssetID && containsAsset != null && containsAsset(assetID))
        {
            Asset byId = getAsset?.Invoke(assetID);
            if (byId != null)
                matched.Add(byId);
        }

        return new AssetSearchResult(
            IsEmptyQuery: false,
            HasInvalidAssetId: hasInvalidAssetId,
            ParsedAssetId: assetID,
            Assets: matched);
    }

    private static bool TryParseSearchAssetId(string query, Func<string, uint> parseAssetId, out uint assetId)
    {
        assetId = 0;
        try
        {
            assetId = parseAssetId != null
                ? parseAssetId(query)
                : HexUIntTypeConverter.AssetIDFromString(query);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool MatchesSearchQuery(
        AssetHost host,
        string query,
        uint parsedAssetId,
        Func<AssetType, string> getTypeDisplayName)
    {
        if (host == null || string.IsNullOrEmpty(query))
            return false;

        if (host.AssetName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
            return true;

        if (getTypeDisplayName != null && (getTypeDisplayName(host.AssetType)?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            return true;

        return parsedAssetId != 0 && host.AssetID == parsedAssetId;
    }

    public static AssetHostSearchResult FilterHosts(
        string query,
        IEnumerable<AssetHost> hosts,
        Func<uint, bool> containsAsset,
        Func<uint, AssetHost> getHost,
        Func<AssetType, string> getTypeDisplayName,
        Func<string, uint> parseAssetId = null)
    {
        if (string.IsNullOrEmpty(query))
            return new AssetHostSearchResult(IsEmptyQuery: true, HasInvalidAssetId: false, ParsedAssetId: 0, Hosts: []);

        bool hasInvalidAssetId = !TryParseSearchAssetId(query, parseAssetId, out uint assetID);

        var matched = new List<AssetHost>();
        bool foundAssetID = false;

        if (hosts != null)
        {
            foreach (AssetHost h in hosts)
            {
                if ((h.AssetName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (getTypeDisplayName(h.AssetType)?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    matched.Add(h);
                    if (assetID != 0 && h.AssetID == assetID)
                        foundAssetID = true;
                }
            }
        }

        if (assetID != 0 && !foundAssetID && containsAsset != null && containsAsset(assetID))
        {
            AssetHost byId = getHost?.Invoke(assetID);
            if (byId != null)
                matched.Add(byId);
        }

        return new AssetHostSearchResult(
            IsEmptyQuery: false,
            HasInvalidAssetId: hasInvalidAssetId,
            ParsedAssetId: assetID,
            Hosts: matched);
    }

    public static bool IsAssetVisible(
        Asset asset,
        AssetKind? selectedType,
        bool autoLayers,
        int selectedLayerIndex,
        Func<uint, int> getLayerFromAssetId)
    {
        if (asset == null)
            return false;

        return IsAssetVisible(asset.AssetKind, asset.assetID, selectedType, autoLayers, selectedLayerIndex, getLayerFromAssetId);
    }

    public static bool IsAssetVisible(
        AssetHost host,
        AssetKind? selectedType,
        bool autoLayers,
        int selectedLayerIndex,
        Func<uint, int> getLayerFromAssetId)
    {
        if (host == null)
            return false;

        return IsAssetVisible(host.AssetKind, host.AssetID, selectedType, autoLayers, selectedLayerIndex, getLayerFromAssetId);
    }

    public static bool IsAssetVisible(
        AssetKind assetKind,
        uint assetId,
        AssetKind? selectedType,
        bool autoLayers,
        int selectedLayerIndex,
        Func<uint, int> getLayerFromAssetId)
    {
        if (selectedType.HasValue && assetKind != selectedType.Value)
            return false;

        if (autoLayers)
            return true;

        if (selectedLayerIndex == -1)
            return false;

        return getLayerFromAssetId != null && getLayerFromAssetId(assetId) == selectedLayerIndex;
    }

    public static AssetMutationDiff ComputeMutationDiff(
        IEnumerable<uint> addedAssetIds,
        IEnumerable<uint> removedAssetIds,
        IReadOnlySet<uint> currentlyListedIds,
        Func<uint, bool> containsAsset,
        Func<uint, Asset> getAsset,
        AssetKind? selectedType,
        bool autoLayers,
        int selectedLayerIndex,
        Func<uint, int> getLayerFromAssetId)
    {
        var removedSet = new HashSet<uint>();
        if (removedAssetIds != null)
        {
            foreach (uint id in removedAssetIds)
            {
                if (currentlyListedIds == null || currentlyListedIds.Contains(id))
                    removedSet.Add(id);
            }
        }
        var assetsToAdd = new List<Asset>();

        if (addedAssetIds != null && containsAsset != null && getAsset != null)
        {
            var seenAdded = new HashSet<uint>();
            foreach (uint id in addedAssetIds)
            {
                if (!seenAdded.Add(id))
                    continue;

                if (currentlyListedIds != null && currentlyListedIds.Contains(id) && !removedSet.Contains(id))
                    continue;

                if (!containsAsset(id))
                    continue;

                Asset asset = getAsset(id);
                if (IsAssetVisible(asset, selectedType, autoLayers, selectedLayerIndex, getLayerFromAssetId))
                    assetsToAdd.Add(asset);
            }
        }

        return new AssetMutationDiff(removedSet, assetsToAdd);
    }

    public static AssetHostMutationDiff ComputeHostMutationDiff(
        IEnumerable<uint> addedAssetIds,
        IEnumerable<uint> removedAssetIds,
        IReadOnlySet<uint> currentlyListedIds,
        Func<uint, bool> containsAsset,
        Func<uint, AssetHost> getHost,
        AssetKind? selectedType,
        bool autoLayers,
        int selectedLayerIndex,
        Func<uint, int> getLayerFromAssetId,
        bool isSearchActive = false,
        string searchQuery = null,
        Func<AssetType, string> getTypeDisplayName = null,
        Func<string, uint> parseAssetId = null)
    {
        var removedSet = new HashSet<uint>();
        if (removedAssetIds != null)
        {
            foreach (uint id in removedAssetIds)
            {
                if (currentlyListedIds == null || currentlyListedIds.Contains(id))
                    removedSet.Add(id);
            }
        }
        var hostsToAdd = new List<AssetHost>();

        if (addedAssetIds != null && containsAsset != null && getHost != null)
        {
            bool useSearchFilter = isSearchActive && !string.IsNullOrEmpty(searchQuery);
            uint parsedSearchAssetId = 0;
            if (useSearchFilter)
                TryParseSearchAssetId(searchQuery, parseAssetId, out parsedSearchAssetId);

            var seenAdded = new HashSet<uint>();
            foreach (uint id in addedAssetIds)
            {
                if (!seenAdded.Add(id))
                    continue;

                if (currentlyListedIds != null && currentlyListedIds.Contains(id) && !removedSet.Contains(id))
                    continue;

                if (!containsAsset(id))
                    continue;

                AssetHost host = getHost(id);
                bool shouldInclude = useSearchFilter
                    ? MatchesSearchQuery(host, searchQuery, parsedSearchAssetId, getTypeDisplayName)
                    : IsAssetVisible(host, selectedType, autoLayers, selectedLayerIndex, getLayerFromAssetId);
                if (shouldInclude)
                    hostsToAdd.Add(host);
            }
        }

        return new AssetHostMutationDiff(removedSet, hostsToAdd);
    }

    public static bool HasAssetTypesChanged(IEnumerable<AssetKind> expectedTypes, IEnumerable<AssetKind> currentTypes)
    {
        var expected = expectedTypes?.ToHashSet() ?? [];
        var current = currentTypes?.ToHashSet() ?? [];
        return !expected.SetEquals(current);
    }

    public static AssetKind? ResolveSelectedTypeAfterRefresh(AssetKind? currentSelectedType, IReadOnlySet<AssetKind> expectedTypes)
    {
        if (!currentSelectedType.HasValue)
            return null;

        return expectedTypes != null && expectedTypes.Contains(currentSelectedType.Value)
            ? currentSelectedType
            : null;
    }

    public static AssetTypeFilterRefreshResult ResolveTypeFilterRefresh(
        AssetKind? currentSelectedType,
        IEnumerable<AssetKind> expectedTypes,
        IEnumerable<AssetKind> currentTypes)
    {
        var expected = expectedTypes?.ToHashSet() ?? [];
        if (!HasAssetTypesChanged(expected, currentTypes))
        {
            return new AssetTypeFilterRefreshResult(
                TypesChanged: false,
                NextSelectedType: currentSelectedType,
                SelectAllOption: false,
                RequiresFullListRebuild: false);
        }

        AssetKind? nextType = ResolveSelectedTypeAfterRefresh(currentSelectedType, expected);
        bool fallbackToAll = currentSelectedType.HasValue && !nextType.HasValue;
        return new AssetTypeFilterRefreshResult(
            TypesChanged: true,
            NextSelectedType: nextType,
            SelectAllOption: !nextType.HasValue,
            RequiresFullListRebuild: fallbackToAll);
    }

    public static AssetSelectionTarget ResolveSelectionTarget(
        IReadOnlyList<Asset> assets,
        bool clearIfEmpty,
        bool dontChangeType,
        bool alwaysListAllAssets,
        AssetKind? currentSelectedType,
        bool autoLayers,
        int currentLayerIndex,
        Func<uint, bool> containsAsset,
        Func<uint, int> getLayerFromAssetId)
    {
        if (clearIfEmpty && (assets == null || assets.Count == 0 || (containsAsset != null && assets.Any(a => !containsAsset(a.assetID)))))
            return new AssetSelectionTarget(AssetSelectionAction.ClearSelection, currentSelectedType, currentLayerIndex, LayerChanged: false);

        if (assets == null || assets.Count == 0)
            return new AssetSelectionTarget(AssetSelectionAction.NoOp, currentSelectedType, currentLayerIndex, LayerChanged: false);

        AssetKind? assetType = null;
        Asset first = assets[0];

        if (dontChangeType)
            assetType = currentSelectedType;
        else if (!alwaysListAllAssets && assets.All(a => a.AssetKind == first.AssetKind))
            assetType = first.AssetKind;

        int layerIndex = autoLayers ? -1 : getLayerFromAssetId(first.assetID);
        bool layerChanged = !autoLayers && layerIndex != currentLayerIndex;

        if (!layerChanged && currentSelectedType == assetType)
            return new AssetSelectionTarget(AssetSelectionAction.SelectInCurrentList, assetType, layerIndex, LayerChanged: false);

        return new AssetSelectionTarget(AssetSelectionAction.ReloadList, assetType, layerIndex, LayerChanged: layerChanged);
    }

    public static AssetSelectionTarget ResolveHostSelectionTarget(
        IReadOnlyList<AssetHost> hosts,
        bool clearIfEmpty,
        bool dontChangeType,
        bool alwaysListAllAssets,
        AssetKind? currentSelectedType,
        bool autoLayers,
        int currentLayerIndex,
        Func<uint, bool> containsAsset,
        Func<uint, int> getLayerFromAssetId,
        bool isSearchActive = false,
        IReadOnlySet<uint> currentlyListedIds = null)
    {
        return ResolveHostSelectionTarget(
            hosts,
            clearIfEmpty,
            dontChangeType,
            alwaysListAllAssets,
            currentSelectedType,
            autoLayers,
            currentLayerIndex,
            containsHost: containsAsset == null ? null : host => host != null && containsAsset(host.AssetID),
            getLayerFromAssetId,
            isSearchActive,
            currentlyListedIds);
    }

    public static AssetSelectionTarget ResolveHostSelectionTarget(
        IReadOnlyList<AssetHost> hosts,
        bool clearIfEmpty,
        bool dontChangeType,
        bool alwaysListAllAssets,
        AssetKind? currentSelectedType,
        bool autoLayers,
        int currentLayerIndex,
        Func<AssetHost, bool> containsHost,
        Func<uint, int> getLayerFromAssetId,
        bool isSearchActive = false,
        IReadOnlySet<uint> currentlyListedIds = null)
    {
        bool invalidOrEmpty = hosts == null
            || hosts.Count == 0
            || hosts.Any(h => h == null || (containsHost != null && !containsHost(h)));

        if (invalidOrEmpty)
        {
            return new AssetSelectionTarget(
                clearIfEmpty ? AssetSelectionAction.ClearSelection : AssetSelectionAction.NoOp,
                currentSelectedType,
                currentLayerIndex,
                LayerChanged: false,
                PreserveSearchState: isSearchActive,
                ExitSearch: false);
        }

        if (isSearchActive && currentlyListedIds != null && hosts.All(h => h != null && currentlyListedIds.Contains(h.AssetID)))
            return new AssetSelectionTarget(AssetSelectionAction.SelectInCurrentList, currentSelectedType, currentLayerIndex, LayerChanged: false, PreserveSearchState: true, ExitSearch: false);

        AssetKind? assetType = null;
        AssetHost first = hosts[0];

        if (dontChangeType)
            assetType = currentSelectedType;
        else if (!alwaysListAllAssets && hosts.All(h => h.AssetKind == first.AssetKind))
            assetType = first.AssetKind;

        int layerIndex = autoLayers ? -1 : getLayerFromAssetId(first.AssetID);
        bool layerChanged = !autoLayers && layerIndex != currentLayerIndex;

        if (isSearchActive)
            return new AssetSelectionTarget(AssetSelectionAction.ReloadList, assetType, layerIndex, LayerChanged: layerChanged, PreserveSearchState: false, ExitSearch: true);

        if (!layerChanged && currentSelectedType == assetType)
            return new AssetSelectionTarget(AssetSelectionAction.SelectInCurrentList, assetType, layerIndex, LayerChanged: false);

        return new AssetSelectionTarget(AssetSelectionAction.ReloadList, assetType, layerIndex, LayerChanged: layerChanged);
    }

    public static ListedSelectionPlan PlanListedSelection(
        IReadOnlyList<uint> wantedAssetIds,
        IReadOnlyList<uint> listedAssetIds,
        bool addMissingAssets)
    {
        var wanted = wantedAssetIds?.ToHashSet() ?? [];
        var listed = listedAssetIds ?? [];

        var missing = new List<uint>();
        if (addMissingAssets && wantedAssetIds != null)
        {
            var listedSet = listed.ToHashSet();
            var addedMissing = new HashSet<uint>();
            foreach (uint id in wantedAssetIds)
            {
                if (!listedSet.Contains(id) && addedMissing.Add(id))
                    missing.Add(id);
            }
        }

        int totalRows = listed.Count + missing.Count;
        var indices = new List<int>(wanted.Count);
        for (int i = 0; i < listed.Count; i++)
        {
            if (wanted.Contains(listed[i]))
                indices.Add(i);
        }

        for (int i = 0; i < missing.Count; i++)
        {
            if (wanted.Contains(missing[i]))
                indices.Add(listed.Count + i);
        }

        bool allFound = indices.Count == wanted.Count && wanted.Count > 0 && indices[0] < totalRows;
        return new ListedSelectionPlan(allFound, missing, indices);
    }

    public static ListedSelectionPlan PlanListedSelection(
        IReadOnlyList<uint> wantedAssetIds,
        IReadOnlyDictionary<uint, int> listedRowIndicesByAssetId,
        bool addMissingAssets) =>
        PlanListedSelection(wantedAssetIds, listedRowIndicesByAssetId, static index => index, addMissingAssets);

    public static ListedSelectionPlan PlanListedSelection<TItem>(
        IReadOnlyList<uint> wantedAssetIds,
        IReadOnlyDictionary<uint, TItem> listedItemsByAssetId,
        Func<TItem, int> getRowIndex,
        bool addMissingAssets)
    {
        ArgumentNullException.ThrowIfNull(getRowIndex);

        var seenWanted = new HashSet<uint>();
        var missing = new List<uint>();
        var indices = new List<int>();
        int listedCount = listedItemsByAssetId?.Count ?? 0;

        if (wantedAssetIds != null)
        {
            for (int i = 0; i < wantedAssetIds.Count; i++)
            {
                uint id = wantedAssetIds[i];
                if (!seenWanted.Add(id))
                    continue;

                if (listedItemsByAssetId != null && listedItemsByAssetId.TryGetValue(id, out TItem item))
                {
                    int rowIndex = getRowIndex(item);
                    if (rowIndex >= 0)
                        indices.Add(rowIndex);
                }
                else if (addMissingAssets)
                {
                    indices.Add(listedCount + missing.Count);
                    missing.Add(id);
                }
            }
        }

        indices.Sort();
        int totalRows = listedCount + missing.Count;
        bool allFound = seenWanted.Count > 0 && indices.Count == seenWanted.Count && indices[0] < totalRows;
        return new ListedSelectionPlan(allFound, missing, indices);
    }

    public static bool MatchesListedAssetIds<TItem>(
        IReadOnlyList<AssetHost> hosts,
        IReadOnlyDictionary<uint, TItem> listedItemsByAssetId)
    {
        int hostCount = hosts?.Count ?? 0;
        int listedCount = listedItemsByAssetId?.Count ?? 0;
        if (hostCount != listedCount)
            return false;

        if (hostCount == 0)
            return true;

        var seen = new HashSet<uint>(hostCount);
        for (int i = 0; i < hostCount; i++)
        {
            AssetHost host = hosts[i];
            if (host == null || !seen.Add(host.AssetID) || !listedItemsByAssetId.ContainsKey(host.AssetID))
                return false;
        }

        return true;
    }
}
