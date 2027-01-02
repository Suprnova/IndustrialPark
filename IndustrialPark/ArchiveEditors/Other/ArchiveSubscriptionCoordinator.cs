using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors.Other;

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
    public Func<AssetHost, bool> IsHostSelected { get; init; }
    public Action<AssetHost> SelectHost { get; init; }
    public Action<AssetHost> UnselectHost { get; init; }
    public Action<string, Archive, uint> RemoveTexture { get; init; }
    public Action<AssetHost, bool> OnHostPropertyChanged { get; init; }
    public Action ResetAndBindUndoTransactions { get; init; }
    public Action SetupArchiveUndoBuffer { get; init; }
    public Action NotifyAssetReferencesChanged { get; init; }
}

public static class ArchiveSubscriptionCoordinator
{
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
        archive.Subscriber.SubscribeToLayerAssetReplaced((_, _, newAssetID) => notify(ArchiveRefreshKind.LayerMetadata, newAssetID, true, null));

        var pendingSwappedSelectedAssetIds = new HashSet<uint>();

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

                if (pendingSwappedSelectedAssetIds.Remove(host.AssetID))
                    adapters.SelectHost?.Invoke(host);

                notify(refreshKind, host.AssetID, true, host.AssetName);
                adapters.TryRebindAssetEditor?.Invoke(archive, host);
                adapters.AddAssetToHistory?.Invoke(host);
                TrackHostPropertySubscription(subscriptions, host, adapters.OnHostPropertyChanged);
            }));

        archive.Subscriber.SubscribeToHostRemoved((host, _) =>
            MarshalToUiThread(adapters.RunOnUiThread, () =>
            {
                if (adapters.IsArchiveActive?.Invoke(archive) == false)
                    return;

                bool isDataSwap = adapters.IsAssetDataSwap?.Invoke(archive, host) == true;
                if (isDataSwap && adapters.IsHostSelected?.Invoke(host) == true)
                    pendingSwappedSelectedAssetIds.Add(host.AssetID);
                else
                    pendingSwappedSelectedAssetIds.Remove(host.AssetID);

                referencedTransformIndex?.UntrackHost(host);
                UntrackHostPropertySubscription(subscriptions, host);
                notify(ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete | ArchiveRefreshKind.Menus, host.AssetID, false, host.AssetName);
                adapters.UnselectHost?.Invoke(host);
                adapters.RemoveAssetFromHistory?.Invoke(host.AssetID);
                if (host.LegacyAsset is AssetRWTX rwtx)
                    adapters.RemoveTexture?.Invoke(rwtx.Name, archive, rwtx.assetID);
                if (!isDataSwap)
                    adapters.CloseAssetEditor?.Invoke(host);
            }));

        foreach (var host in archive.Hosts)
        {
            referencedTransformIndex?.TrackHost(host);
            TrackHostPropertySubscription(subscriptions, host, adapters.OnHostPropertyChanged);
        }

        adapters.ResetAndBindUndoTransactions?.Invoke();
        adapters.SetupArchiveUndoBuffer?.Invoke();
        adapters.NotifyAssetReferencesChanged?.Invoke();
    }

    private static void MarshalToUiThread(Action<Action> runOnUiThread, Action action)
    {
        if (runOnUiThread != null)
            runOnUiThread(action);
        else
            action();
    }
}
