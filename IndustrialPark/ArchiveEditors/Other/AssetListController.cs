using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors.Other;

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
        AssetListSortHelper.FormatColumnHeader(columnHeader, HasActiveSort && columnIndex == SortColumn, ReverseSorting);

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
                resolvedType = AssetListSelectionAndFilterPlanner.ResolveSelectedTypeAfterRefresh(selectedType, layerTypes);
            }
        }

        return new AssetTypeSelectionPlan(
            ExitSearch: true,
            RestoreLayer: layerRestored,
            TargetLayerIndex: targetLayerIndex,
            RefreshAssetTypes: needsLayerRestore,
            TargetType: resolvedType);
    }
}
