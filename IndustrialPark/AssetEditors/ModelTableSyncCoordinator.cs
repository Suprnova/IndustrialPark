using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialPark.ArchiveEditors;

/// <summary>
/// Headless coordinator that subscribes to archive lifecycle and property-change events
/// for model table hosts (PIPT, LODT, COLL, SHDW) and notifies listeners when a tracked
/// table changes, with support for suppressing self-initiated mutations.
/// </summary>
public sealed class ModelTableSyncCoordinator : IDisposable
{
    private readonly Archive archive;
    private readonly Action<AssetType> onTableChanged;
    private readonly Dictionary<AssetHost, Action> hostSubscriptions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AssetType, int> suppressedTypeCounts = [];
    private int globalSuppressionDepth;
    private bool disposed;

    public ModelTableSyncCoordinator(Archive archive, Action<AssetType> onTableChanged)
    {
        this.archive = archive ?? throw new ArgumentNullException(nameof(archive));
        this.onTableChanged = onTableChanged ?? throw new ArgumentNullException(nameof(onTableChanged));

        archive.Subscriber.SubscribeToHostAdded(OnHostAdded);
        archive.Subscriber.SubscribeToHostRemoved(OnHostRemoved);

        foreach (AssetHost host in archive.Hosts)
        {
            if (host != null && IsTrackedTableType(host.AssetType))
                TrackHost(host);
        }
    }

    public static bool IsTrackedTableType(AssetType assetType) => assetType is
        AssetType.PipeInfoTable or
        AssetType.LODTable or
        AssetType.CollisionTable or
        AssetType.SimpleShadowTable;

    internal int TrackedHostCount => hostSubscriptions.Count;

    public IDisposable SuppressNotifications(AssetType? tableType = null)
    {
        if (disposed)
            return NoOpDisposable.Instance;

        if (tableType.HasValue)
        {
            AssetType type = tableType.Value;
            suppressedTypeCounts[type] = suppressedTypeCounts.TryGetValue(type, out int count) ? count + 1 : 1;
            return new SuppressionScope(this, type);
        }

        globalSuppressionDepth++;
        return new SuppressionScope(this, null);
    }

    private bool IsSuppressed(AssetType tableType) =>
        globalSuppressionDepth > 0 || (suppressedTypeCounts.TryGetValue(tableType, out int count) && count > 0);

    private void EndSuppression(AssetType? tableType)
    {
        if (disposed)
            return;

        if (tableType.HasValue)
        {
            AssetType type = tableType.Value;
            if (!suppressedTypeCounts.TryGetValue(type, out int count))
                return;

            if (count <= 1)
                suppressedTypeCounts.Remove(type);
            else
                suppressedTypeCounts[type] = count - 1;
            return;
        }

        if (globalSuppressionDepth > 0)
            globalSuppressionDepth--;
    }

    private void OnHostAdded(AssetHost host)
    {
        if (disposed || host == null || !IsTrackedTableType(host.AssetType))
            return;

        TrackHost(host);
        NotifyTableChanged(host.AssetType);
    }

    private void OnHostRemoved(AssetHost host, bool isDisposingArchive)
    {
        if (disposed || host == null || !IsTrackedTableType(host.AssetType))
            return;

        UntrackHost(host);
        if (!isDisposingArchive)
            NotifyTableChanged(host.AssetType);
    }

    private void TrackHost(AssetHost host)
    {
        if (hostSubscriptions.TryGetValue(host, out Action existingUnsubscribe))
            existingUnsubscribe?.Invoke();

        AssetType tableType = host.AssetType;
        Action<bool> handler = _ => NotifyTableChanged(tableType);

        if (host.LegacyAsset is Asset legacyAsset)
        {
            legacyAsset.PropertyChanged += handler;
            hostSubscriptions[host] = () => legacyAsset.PropertyChanged -= handler;
        }
        else
        {
            host.AssetPropertyChanged += handler;
            hostSubscriptions[host] = () => host.AssetPropertyChanged -= handler;
        }
    }

    private void UntrackHost(AssetHost host)
    {
        if (hostSubscriptions.Remove(host, out Action unsubscribe))
            unsubscribe?.Invoke();
    }

    private void NotifyTableChanged(AssetType tableType)
    {
        if (disposed || IsSuppressed(tableType))
            return;

        onTableChanged(tableType);
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        archive.Subscriber.UnsubscribeFromHostAdded(OnHostAdded);
        archive.Subscriber.UnsubscribeFromHostRemoved(OnHostRemoved);

        foreach (Action unsubscribe in hostSubscriptions.Values)
            unsubscribe?.Invoke();
        hostSubscriptions.Clear();
        suppressedTypeCounts.Clear();
        globalSuppressionDepth = 0;
    }

    private sealed class SuppressionScope : IDisposable
    {
        private readonly ModelTableSyncCoordinator owner;
        private readonly AssetType? tableType;
        private bool scopeDisposed;

        public SuppressionScope(ModelTableSyncCoordinator owner, AssetType? tableType)
        {
            this.owner = owner;
            this.tableType = tableType;
        }

        public void Dispose()
        {
            if (scopeDisposed)
                return;

            scopeDisposed = true;
            owner.EndSuppression(tableType);
        }
    }

    private sealed class NoOpDisposable : IDisposable
    {
        public static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }
}
