using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors;

public sealed class ArchiveEventSyncAdapters
{
    public Action<string[]> InitializeAutocompleteNames { get; init; }
    public Action<ArchiveRefreshKind, uint?, bool?, string> NotifyArchiveStateChanged { get; init; }
    public Action<uint, bool> RecordTransformMutation { get; init; }
    public Action<Action> RunOnUiThread { get; init; }
    public Func<Archive, bool> IsArchiveActive { get; init; }
    public Action<Archive, AssetHost> TryRebindAssetEditor { get; init; }
    public Func<Archive, AssetHost, bool> IsAssetDataSwap { get; init; }
    public Action<AssetHost> CloseAssetEditor { get; init; }
    public Action<AssetHost> AddAssetToHistory { get; init; }
    public Action<uint> RemoveAssetFromHistory { get; init; }
    public Action<AssetHost> UnselectHost { get; init; }
    public Action<string, Archive, uint> RemoveTexture { get; init; }
    public Action<AssetHost, bool> OnHostPropertyChanged { get; init; }
    public Action ResetAndBindUndoTransactions { get; init; }
    public Action SetupArchiveUndoBuffer { get; init; }
    public Action NotifyAssetReferencesChanged { get; init; }
}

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

public sealed class ArchiveEventSyncCoordinator
{
    private readonly AssetPropertyChangeBatchCoordinator propertyChangeBatch = new();
    private bool suppressAssetPropertyChanged;

    public bool IsPropertyChangeBatchActive => propertyChangeBatch.IsBatchActive;

    public IDisposable BeginPropertyChangeBatch(
        Action<IReadOnlyCollection<AssetHost>, IReadOnlySet<uint>, IReadOnlySet<uint>> onFlush) =>
        propertyChangeBatch.BeginBatch(onFlush);

    public static Action WireHostPropertyChanged(AssetHost host, Action<AssetHost, bool> onChanged)
    {
        if (host == null || onChanged == null)
            return null;

        Action<bool> handler = hard => onChanged(host, hard);
        if (host.LegacyAsset is Asset asset)
        {
            asset.PropertyChanged += handler;
            return () => asset.PropertyChanged -= handler;
        }

        host.AssetPropertyChanged += handler;
        return () => host.AssetPropertyChanged -= handler;
    }

    public static void TrackHostPropertySubscription(
        Dictionary<AssetHost, Action> subscriptions,
        AssetHost host,
        Action<AssetHost, bool> onChanged)
    {
        if (subscriptions == null || host == null || onChanged == null)
            return;

        if (subscriptions.TryGetValue(host, out var existingUnsubscribe))
            existingUnsubscribe?.Invoke();

        var unsubscribe = WireHostPropertyChanged(host, onChanged);
        if (unsubscribe != null)
            subscriptions[host] = unsubscribe;
    }

    public static bool UntrackHostPropertySubscription(
        Dictionary<AssetHost, Action> subscriptions,
        AssetHost host)
    {
        if (subscriptions == null || host == null)
            return false;

        if (!subscriptions.Remove(host, out var unsubscribe))
            return false;

        unsubscribe?.Invoke();
        return true;
    }

    public static void ClearHostPropertySubscriptions(Dictionary<AssetHost, Action> subscriptions)
    {
        if (subscriptions == null || subscriptions.Count == 0)
            return;

        foreach (var unsubscribe in subscriptions.Values)
            unsubscribe?.Invoke();
        subscriptions.Clear();
    }

    public static void WireArchiveSubscriptions(
        Archive archive,
        Dictionary<AssetHost, Action> subscriptions,
        AssetAutocompleteTracker autocompleteTracker,
        ArchiveEventSyncAdapters adapters,
        ReferencedTransformIndex referencedTransformIndex = null)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(subscriptions);
        ArgumentNullException.ThrowIfNull(autocompleteTracker);
        ArgumentNullException.ThrowIfNull(adapters);

        ClearHostPropertySubscriptions(subscriptions);
        referencedTransformIndex?.Clear();

        string[] initialNames = autocompleteTracker.Reset(archive.Hosts.Select(h => h.AssetName));
        adapters.InitializeAutocompleteNames?.Invoke(initialNames);

        Action<ArchiveRefreshKind, uint?, bool?, string> notify =
            adapters.NotifyArchiveStateChanged ?? ((_, _, _, _) => { });

        Action<AssetHost, bool> onHostPropertyChanged = referencedTransformIndex == null
            ? adapters.OnHostPropertyChanged
            : (host, hard) =>
            {
                MarshalToUiThread(adapters.RunOnUiThread, () =>
                {
                    if (adapters.IsArchiveActive?.Invoke(archive) == false)
                        return;

                    referencedTransformIndex.UpdateHost(host);
                });
                adapters.OnHostPropertyChanged?.Invoke(host, hard);
            };

        archive.Subscriber.SubscribeToArchiveHeaderSet((_, _, _, _) => notify(ArchiveRefreshKind.None, null, null, null));
        archive.Subscriber.SubscribeToModDateSet(_ => notify(ArchiveRefreshKind.None, null, null, null));

        archive.Subscriber.SubscribeToAutoLayersChanged(_ => notify(ArchiveRefreshKind.Layout | ArchiveRefreshKind.Menus, null, null, null));
        archive.Subscriber.SubscribeToLayerAdded(_ => notify(ArchiveRefreshKind.LayerList | ArchiveRefreshKind.Menus, null, null, null));
        archive.Subscriber.SubscribeToLayerRemoved(_ => notify(ArchiveRefreshKind.LayerList | ArchiveRefreshKind.Menus, null, null, null));
        archive.Subscriber.SubscribeToLayerSwapped((_, _) => notify(ArchiveRefreshKind.LayerList | ArchiveRefreshKind.Menus, null, null, null));
        archive.Subscriber.SubscribeToLayerTypeChanged((_, _) => notify(ArchiveRefreshKind.LayerMetadata | ArchiveRefreshKind.Menus, null, null, null));
        archive.Subscriber.SubscribeToLayerRenamed((_, _) => notify(ArchiveRefreshKind.LayerMetadata | ArchiveRefreshKind.Menus, null, null, null));
        archive.Subscriber.SubscribeToLayerIndicesSet(_ => notify(ArchiveRefreshKind.LayerList | ArchiveRefreshKind.Menus, null, null, null));
        archive.Subscriber.SubscribeToLayerAssetAdded((_, assetID) => notify(ArchiveRefreshKind.LayerMetadata, assetID, true, null));
        archive.Subscriber.SubscribeToLayerAssetRemoved((_, assetID) => notify(ArchiveRefreshKind.LayerMetadata, assetID, false, null));

        archive.Subscriber.SubscribeToHostAdded(host =>
            MarshalToUiThread(adapters.RunOnUiThread, () =>
            {
                if (adapters.IsArchiveActive?.Invoke(archive) == false)
                    return;

                referencedTransformIndex?.TrackHost(host);

                var refreshKind = ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete | ArchiveRefreshKind.Menus;
                var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
                if (adapter != null && adapter.IsPositionable)
                {
                    adapters.RecordTransformMutation?.Invoke(host.AssetID, adapter.IsMarker);
                    refreshKind |= ArchiveRefreshKind.ReferencedTransforms;
                }

                notify(refreshKind, host.AssetID, true, host.AssetName);
                adapters.TryRebindAssetEditor?.Invoke(archive, host);
                adapters.AddAssetToHistory?.Invoke(host);
                TrackHostPropertySubscription(subscriptions, host, onHostPropertyChanged);
            }));

        archive.Subscriber.SubscribeToHostRemoved((host, _) =>
            MarshalToUiThread(adapters.RunOnUiThread, () =>
            {
                if (adapters.IsArchiveActive?.Invoke(archive) == false)
                    return;

                referencedTransformIndex?.UntrackHost(host);
                UntrackHostPropertySubscription(subscriptions, host);
                notify(ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete | ArchiveRefreshKind.Menus, host.AssetID, false, host.AssetName);
                adapters.UnselectHost?.Invoke(host);
                adapters.RemoveAssetFromHistory?.Invoke(host.AssetID);
                if (host.LegacyAsset is AssetRWTX rwtx)
                    adapters.RemoveTexture?.Invoke(rwtx.Name, archive, rwtx.assetID);
                if (adapters.IsAssetDataSwap?.Invoke(archive, host) != true)
                    adapters.CloseAssetEditor?.Invoke(host);
            }));

        foreach (var host in archive.Hosts)
        {
            referencedTransformIndex?.TrackHost(host);
            TrackHostPropertySubscription(subscriptions, host, onHostPropertyChanged);
        }

        adapters.ResetAndBindUndoTransactions?.Invoke();
        adapters.SetupArchiveUndoBuffer?.Invoke();
        adapters.NotifyAssetReferencesChanged?.Invoke();
    }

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

    public void HandleAssetPropertyChanged(
        AssetHost host,
        bool hard,
        Action<AssetHost, bool> flushHistory,
        Action<AssetRWTX> enableTextureDisplay,
        Action<AssetHost> refreshReferencedTransforms,
        Action<AssetHost> updateListView,
        Action notifyStateChanged,
        Action<Action> runOnUiThread = null,
        ReferencedTransformIndex referencedTransformIndex = null)
    {
        if (host == null)
            return;

        MarshalToUiThread(runOnUiThread, () =>
        {
            if (suppressAssetPropertyChanged)
                return;

            referencedTransformIndex?.UpdateHost(host);
            flushHistory?.Invoke(host, hard);
            if (host.LegacyAsset is AssetRWTX rwtx)
                enableTextureDisplay?.Invoke(rwtx);

            if (propertyChangeBatch.TryRecord(host))
                return;

            refreshReferencedTransforms?.Invoke(host);
            updateListView?.Invoke(host);
            notifyStateChanged?.Invoke();
        });
    }

    private static void MarshalToUiThread(Action<Action> runOnUiThread, Action action)
    {
        if (runOnUiThread != null)
            runOnUiThread(action);
        else
            action();
    }

    public void CommitAssetPropertyChanges(
        Archive archive,
        IEnumerable<AssetHost> hosts,
        bool hard,
        Action<AssetHost, bool> flushHistory,
        Action<AssetRWTX> enableTextureDisplay,
        Action<IReadOnlyCollection<AssetHost>, IReadOnlySet<uint>, IReadOnlySet<uint>> flushCoalesced,
        ReferencedTransformIndex referencedTransformIndex = null)
    {
        if (archive == null || hosts == null)
            return;

        var updatedHosts = new Dictionary<uint, AssetHost>();
        var movedAssetIDs = new HashSet<uint>();
        var movedMarkerIDs = new HashSet<uint>();

        AssetPropertyChangeBatchCoordinator.CollectBatch(
            hosts,
            archive.ContainsAsset,
            updatedHosts,
            movedAssetIDs,
            movedMarkerIDs);

        if (updatedHosts.Count == 0)
            return;

        bool previousSuppress = suppressAssetPropertyChanged;
        suppressAssetPropertyChanged = true;
        try
        {
            foreach (var host in updatedHosts.Values)
            {
                referencedTransformIndex?.UpdateHost(host);
                flushHistory?.Invoke(host, hard);
                if (host.LegacyAsset is AssetRWTX rwtx)
                    enableTextureDisplay?.Invoke(rwtx);
                host.NotifyAssetChanged(hard);
            }
        }
        finally
        {
            suppressAssetPropertyChanged = previousSuppress;
        }

        if (propertyChangeBatch.IsBatchActive)
        {
            foreach (var host in updatedHosts.Values)
                propertyChangeBatch.TryRecord(host);
            return;
        }

        flushCoalesced?.Invoke(updatedHosts.Values, movedAssetIDs, movedMarkerIDs);
    }

    public static void FlushCoalescedPropertyChanges(
        bool isDisposed,
        IReadOnlyCollection<AssetHost> updatedHosts,
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        Action<IReadOnlySet<uint>, IReadOnlySet<uint>> refreshReferencedTransforms,
        Action<IEnumerable<AssetHost>> updateListView,
        Action notifyStateChanged)
    {
        if (isDisposed || updatedHosts == null || updatedHosts.Count == 0)
            return;

        if (movedAssetIDs != null && movedAssetIDs.Count > 0)
            refreshReferencedTransforms?.Invoke(movedAssetIDs, movedMarkerIDs);

        updateListView?.Invoke(updatedHosts);
        notifyStateChanged?.Invoke();
    }

    public static void RefreshReferencedTransformMatrices(
        ReferencedTransformIndex referencedTransformIndex,
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        Action<uint> recalculateTransformation)
    {
        if (referencedTransformIndex == null || recalculateTransformation == null || movedAssetIDs == null || movedAssetIDs.Count == 0)
            return;

        referencedTransformIndex.ForEachDependent(
            movedAssetIDs,
            movedMarkerIDs,
            recalculateTransformation,
            static (host, callback) => callback(host.AssetID));
    }

    public static void RefreshReferencedTransformMatrices(
        ReferencedTransformIndex referencedTransformIndex,
        uint movedAssetID,
        bool isMarker,
        Action<uint> recalculateTransformation)
    {
        if (referencedTransformIndex == null || recalculateTransformation == null)
            return;

        referencedTransformIndex.ForEachDependent(
            movedAssetID,
            isMarker,
            recalculateTransformation,
            static (host, callback) => callback(host.AssetID));
    }

    public static void RefreshReferencedTransformMatrices(
        Archive archive,
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        Action<uint> recalculateTransformation,
        ReferencedTransformIndex referencedTransformIndex = null)
    {
        if (archive == null || recalculateTransformation == null || movedAssetIDs == null || movedAssetIDs.Count == 0)
            return;

        if (referencedTransformIndex != null)
        {
            RefreshReferencedTransformMatrices(referencedTransformIndex, movedAssetIDs, movedMarkerIDs, recalculateTransformation);
            return;
        }

        var dependents = new List<AssetHost>();
        GizmoTransformMath.CollectReferencedTransformHosts(archive.Hosts, movedAssetIDs, movedMarkerIDs, dependents);
        for (int i = 0; i < dependents.Count; i++)
            recalculateTransformation(dependents[i].AssetID);
    }
}
