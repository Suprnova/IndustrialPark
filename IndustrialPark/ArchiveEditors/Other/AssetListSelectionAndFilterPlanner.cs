using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors.Other;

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

public static class AssetListSelectionAndFilterPlanner
{
    public static bool IsAssetVisible(
        AssetHost host,
        AssetKind? selectedType,
        bool autoLayers,
        int selectedLayerIndex,
        Func<uint, int> getLayerFromAssetId) =>
        host != null && IsAssetVisible(host.AssetKind, host.AssetID, selectedType, autoLayers, selectedLayerIndex, getLayerFromAssetId);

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
            return new AssetTypeFilterRefreshResult(false, currentSelectedType, false, false);

        AssetKind? nextType = ResolveSelectedTypeAfterRefresh(currentSelectedType, expected);
        bool fallbackToAll = currentSelectedType.HasValue && !nextType.HasValue;
        return new AssetTypeFilterRefreshResult(true, nextType, !nextType.HasValue, fallbackToAll);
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
        IReadOnlySet<uint> currentlyListedIds = null) =>
        ResolveHostSelectionTarget(
            hosts, clearIfEmpty, dontChangeType, alwaysListAllAssets, currentSelectedType, autoLayers, currentLayerIndex,
            containsHost: containsAsset == null ? null : host => host != null && containsAsset(host.AssetID),
            getLayerFromAssetId, isSearchActive, currentlyListedIds);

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
