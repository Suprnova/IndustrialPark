using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed class AssetPropertyChangeCoordinator
{
    private readonly AssetPropertyChangeBatchCoordinator propertyChangeBatch = new();
    private bool suppressAssetPropertyChanged;

    public bool IsPropertyChangeBatchActive => propertyChangeBatch.IsBatchActive;

    public IDisposable BeginPropertyChangeBatch(
        Action<IReadOnlyCollection<AssetHost>, IReadOnlySet<uint>, IReadOnlySet<uint>> onFlush) =>
        propertyChangeBatch.BeginBatch(onFlush);

    public void HandleAssetPropertyChanged(
        AssetHost host,
        bool hard,
        Action<AssetHost, bool> flushHistory,
        Action<AssetRWTX> enableTextureDisplay,
        Action<AssetHost> refreshReferencedTransforms,
        Action<AssetHost> updateListView,
        Action notifyStateChanged,
        Action<Action> runOnUiThread = null,
        ReferencedTransformIndex referencedTransformIndex = null,
        Func<bool> canContinue = null)
    {
        if (host == null || suppressAssetPropertyChanged || canContinue?.Invoke() == false)
            return;

        MarshalToUiThread(runOnUiThread, () =>
        {
            if (suppressAssetPropertyChanged || canContinue?.Invoke() == false)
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

    public void CommitAssetPropertyChanges(
        Archive archive,
        IEnumerable<AssetHost> hosts,
        bool hard,
        Action<AssetHost, bool> flushHistory,
        Action<AssetRWTX> enableTextureDisplay,
        Action<IReadOnlyCollection<AssetHost>, IReadOnlySet<uint>, IReadOnlySet<uint>> flushCoalesced,
        ReferencedTransformIndex referencedTransformIndex = null,
        Func<bool> canContinue = null)
    {
        if (archive == null || hosts == null || canContinue?.Invoke() == false)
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
                if (canContinue?.Invoke() == false)
                    return;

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

        if (canContinue?.Invoke() == false)
            return;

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

    private static void MarshalToUiThread(Action<Action> runOnUiThread, Action action)
    {
        if (runOnUiThread != null)
            runOnUiThread(action);
        else
            action();
    }
}
