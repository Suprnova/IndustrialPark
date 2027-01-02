using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed class ArchiveViewRefreshAdapters
{
    public Func<bool> IsDisposed { get; init; }
    public Action<IReadOnlySet<uint>, IReadOnlySet<uint>> RefreshReferencedTransformMatrices { get; init; }
    public Func<bool> NotifyAssetReferencesChanged { get; init; }
    public Func<bool> IsLinkAutocompleteSubscribedToArchiveManager { get; init; }
    public Action InvalidateLinkAutocompleteCache { get; init; }
    public Action<IReadOnlyList<string>, IReadOnlyList<string>> RefreshAutocompleteSource { get; init; }
    public Func<IEnumerable<AssetHost>> GetSelectedHosts { get; init; }
    public Func<int> GetSelectedLayerIndex { get; init; }
    public Action<int> SetSelectedLayerIndex { get; init; }
    public Func<int> GetLayerComboItemCount { get; init; }
    public Func<bool> GetAutoLayersMenuChecked { get; init; }
    public Action SetAutoLayers { get; init; }
    public Action PopulateLayerComboBox { get; init; }
    public Action<Action> RunInUiMutation { get; init; }
    public Action SelectFirstLayer { get; init; }
    public Action ShowSelectedLayerType { get; init; }
    public Action RefreshLayerLabels { get; init; }
    public Action PopulateAssetListAndComboBox { get; init; }
    public Func<IEnumerable<uint>, IEnumerable<uint>, bool> RefreshAssetMutations { get; init; }
    public Action<IReadOnlyList<AssetHost>> SetSelectedHosts { get; init; }
    public Action SetupAssetVisibilityButtons { get; init; }
    public Action SetMenuItemsEnabled { get; init; }
}

public static class ArchiveViewRefreshCoordinator
{
    public static void RecordStateChange(
        ArchiveRefreshCoordinator refreshCoordinator,
        ArchiveRefreshKind refreshKind,
        uint? assetID,
        bool? added,
        string assetName,
        Action<ArchiveRefreshKind> raiseArchiveStateChanged)
    {
        ArgumentNullException.ThrowIfNull(refreshCoordinator);

        refreshCoordinator.RecordAssetMutation(assetID, added, assetName);

        bool invalidateAssetReferences = refreshKind.HasFlag(ArchiveRefreshKind.AssetMutations)
            || refreshKind.HasFlag(ArchiveRefreshKind.AssetReferences);
        bool invalidateLinkAutocomplete = refreshKind != ArchiveRefreshKind.None
            || refreshKind.HasFlag(ArchiveRefreshKind.LinkAutocomplete);
        if (invalidateAssetReferences || invalidateLinkAutocomplete)
            refreshCoordinator.RecordReferenceInvalidation(invalidateAssetReferences, invalidateLinkAutocomplete);

        raiseArchiveStateChanged?.Invoke(refreshKind);
    }

    public static void RefreshArchiveView(
        Archive archive,
        ArchiveRefreshCoordinator refreshCoordinator,
        ArchiveRefreshBatch batch,
        ArchiveViewRefreshAdapters adapters)
    {
        ArgumentNullException.ThrowIfNull(refreshCoordinator);
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(adapters);

        if (archive == null || (adapters.IsDisposed?.Invoke() ?? false))
            return;

        ArchiveRefreshKind refreshKind = batch.Kind;

        if (batch.MovedAssetIDs.Count > 0)
            adapters.RefreshReferencedTransformMatrices?.Invoke(batch.MovedAssetIDs, batch.MovedMarkerIDs);

        bool notifiedAssetReferences = false;
        if (batch.InvalidateAssetReferences)
            notifiedAssetReferences = adapters.NotifyAssetReferencesChanged?.Invoke() ?? false;

        if (batch.InvalidateLinkAutocomplete
            && (!notifiedAssetReferences || !(adapters.IsLinkAutocompleteSubscribedToArchiveManager?.Invoke() ?? false)))
        {
            adapters.InvalidateLinkAutocompleteCache?.Invoke();
        }

        if (refreshKind.HasFlag(ArchiveRefreshKind.Autocomplete))
            adapters.RefreshAutocompleteSource?.Invoke(batch.AddedAutocompleteNames, batch.RemovedAutocompleteNames);

        bool refreshSelection = refreshKind.HasFlag(ArchiveRefreshKind.LayerList)
            || refreshKind.HasFlag(ArchiveRefreshKind.AssetMutations)
            || refreshKind.HasFlag(ArchiveRefreshKind.Layout);
        IReadOnlyList<uint> requestedSelectionIds = refreshCoordinator.ConsumeRequestedSelectionAssetIDs();
        List<AssetHost> selectedHosts = requestedSelectionIds != null
            ? requestedSelectionIds.Where(archive.ContainsAsset).Select(archive.GetHost).ToList()
            : refreshSelection ? adapters.GetSelectedHosts?.Invoke()?.ToList() : null;
        int currentSelectedLayer = adapters.GetSelectedLayerIndex?.Invoke() ?? -1;
        int selectedLayer = refreshCoordinator.ConsumeRequestedLayerIndex(currentSelectedLayer);
        bool layoutChanged = refreshKind.HasFlag(ArchiveRefreshKind.Layout)
            || (adapters.GetAutoLayersMenuChecked?.Invoke() ?? archive.AutoLayers) != archive.AutoLayers;

        if (layoutChanged)
        {
            adapters.SetAutoLayers?.Invoke();
        }
        else if (!archive.AutoLayers && refreshKind.HasFlag(ArchiveRefreshKind.LayerList))
        {
            adapters.PopulateLayerComboBox?.Invoke();
            Action applyLayerSelection = () =>
            {
                int layerCount = adapters.GetLayerComboItemCount?.Invoke() ?? 0;
                if (selectedLayer >= 0 && selectedLayer < layerCount)
                    adapters.SetSelectedLayerIndex?.Invoke(selectedLayer);
                else
                    adapters.SelectFirstLayer?.Invoke();
                if ((adapters.GetSelectedLayerIndex?.Invoke() ?? -1) >= 0)
                    adapters.ShowSelectedLayerType?.Invoke();
            };

            if (adapters.RunInUiMutation != null)
                adapters.RunInUiMutation(applyLayerSelection);
            else
                applyLayerSelection();
        }

        if (!archive.AutoLayers && refreshKind.HasFlag(ArchiveRefreshKind.LayerMetadata))
            adapters.RefreshLayerLabels?.Invoke();

        if (!archive.AutoLayers && refreshKind.HasFlag(ArchiveRefreshKind.AssetMutations) && !refreshKind.HasFlag(ArchiveRefreshKind.LayerList))
            adapters.RefreshLayerLabels?.Invoke();

        bool listRebuilt = layoutChanged;
        if (!layoutChanged && refreshKind.HasFlag(ArchiveRefreshKind.LayerList))
        {
            adapters.PopulateAssetListAndComboBox?.Invoke();
            listRebuilt = true;
        }
        else if (!layoutChanged && refreshKind.HasFlag(ArchiveRefreshKind.AssetMutations))
        {
            listRebuilt = adapters.RefreshAssetMutations?.Invoke(batch.AddedAssetIDs, batch.RemovedAssetIDs) ?? false;
        }

        bool skipSelection = refreshCoordinator.ConsumeSkipNextSelectionRefresh();
        if (requestedSelectionIds != null || (refreshSelection && (listRebuilt || !skipSelection)))
            adapters.SetSelectedHosts?.Invoke(selectedHosts);
        if (refreshSelection || refreshKind.HasFlag(ArchiveRefreshKind.Layout))
            adapters.SetupAssetVisibilityButtons?.Invoke();
        if (refreshKind.HasFlag(ArchiveRefreshKind.Menus) || refreshSelection || refreshKind.HasFlag(ArchiveRefreshKind.Layout))
            adapters.SetMenuItemsEnabled?.Invoke();
    }
}
