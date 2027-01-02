using IndustrialPark.Archives;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;

namespace IndustrialPark.ArchiveEditors.Other;

/// <summary>
/// Tracks reentrant property-change batch scopes for an <see cref="ArchiveEditor"/>,
/// deduplicating mutated hosts and coalescing expensive transform scans, list updates,
/// and state notifications until the outermost scope disposes.
/// </summary>
internal sealed class AssetPropertyChangeBatchCoordinator
{
    private int batchDepth;
    private readonly Dictionary<uint, AssetHost> pendingHosts = new();
    private readonly HashSet<uint> movedAssetIDs = new();
    private readonly HashSet<uint> movedMarkerIDs = new();

    public bool IsBatchActive => batchDepth > 0;
    public int BatchDepth => batchDepth;

    public IDisposable BeginBatch(Action<IReadOnlyCollection<AssetHost>, IReadOnlySet<uint>, IReadOnlySet<uint>> onFlush)
    {
        ArgumentNullException.ThrowIfNull(onFlush);
        batchDepth++;
        return new BatchScope(this, onFlush);
    }

    public bool TryRecord(AssetHost host)
    {
        if (batchDepth <= 0)
            return false;

        if (host != null)
            RecordHost(host, pendingHosts, movedAssetIDs, movedMarkerIDs);

        return true;
    }

    public static void CollectBatch(
        IEnumerable<AssetHost> hosts,
        Func<uint, bool> containsAsset,
        Dictionary<uint, AssetHost> updatedHosts,
        HashSet<uint> movedAssetIDs,
        HashSet<uint> movedMarkerIDs)
    {
        ArgumentNullException.ThrowIfNull(updatedHosts);
        ArgumentNullException.ThrowIfNull(movedAssetIDs);
        ArgumentNullException.ThrowIfNull(movedMarkerIDs);

        if (hosts == null)
            return;

        foreach (var host in hosts)
        {
            if (host == null)
                continue;
            if (containsAsset != null && !containsAsset(host.AssetID))
                continue;

            RecordHost(host, updatedHosts, movedAssetIDs, movedMarkerIDs);
        }
    }

    private static void RecordHost(
        AssetHost host,
        Dictionary<uint, AssetHost> updatedHosts,
        HashSet<uint> movedAssetIDs,
        HashSet<uint> movedMarkerIDs)
    {
        if (updatedHosts.TryAdd(host.AssetID, host))
        {
            var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
            if (adapter != null && adapter.IsPositionable)
            {
                movedAssetIDs.Add(host.AssetID);
                if (adapter.IsMarker)
                    movedMarkerIDs.Add(host.AssetID);
            }
        }
        else
        {
            updatedHosts[host.AssetID] = host;
        }
    }

    private void EndBatch(Action<IReadOnlyCollection<AssetHost>, IReadOnlySet<uint>, IReadOnlySet<uint>> onFlush)
    {
        if (batchDepth <= 0)
            return;

        batchDepth--;
        if (batchDepth > 0 || pendingHosts.Count == 0)
            return;

        var hostsToFlush = new List<AssetHost>(pendingHosts.Values);
        var movedAssetsToFlush = new HashSet<uint>(movedAssetIDs);
        var movedMarkersToFlush = new HashSet<uint>(movedMarkerIDs);

        pendingHosts.Clear();
        movedAssetIDs.Clear();
        movedMarkerIDs.Clear();

        onFlush(hostsToFlush, movedAssetsToFlush, movedMarkersToFlush);
    }

    private sealed class BatchScope : IDisposable
    {
        private readonly AssetPropertyChangeBatchCoordinator coordinator;
        private readonly Action<IReadOnlyCollection<AssetHost>, IReadOnlySet<uint>, IReadOnlySet<uint>> onFlush;
        private bool disposed;

        public BatchScope(
            AssetPropertyChangeBatchCoordinator coordinator,
            Action<IReadOnlyCollection<AssetHost>, IReadOnlySet<uint>, IReadOnlySet<uint>> onFlush)
        {
            this.coordinator = coordinator;
            this.onFlush = onFlush;
        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            coordinator.EndBatch(onFlush);
        }
    }
}
