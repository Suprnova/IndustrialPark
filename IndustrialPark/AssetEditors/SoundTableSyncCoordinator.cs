using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialPark.ArchiveEditors;

/// <summary>
/// Headless coordinator that subscribes to archive lifecycle and property-change events
/// for sound info table hosts (SNDI) and notifies listeners when a tracked SNDI host
/// changes, with support for suppressing self-initiated mutations.
/// </summary>
public sealed class SoundTableSyncCoordinator : IDisposable
{
    private readonly Archive archive;
    private readonly Action onSoundTableChanged;
    private readonly Dictionary<AssetHost, Action> hostSubscriptions = new(ReferenceEqualityComparer.Instance);
    private int suppressionDepth;
    private bool disposed;

    public SoundTableSyncCoordinator(Archive archive, Action onSoundTableChanged)
    {
        this.archive = archive ?? throw new ArgumentNullException(nameof(archive));
        this.onSoundTableChanged = onSoundTableChanged ?? throw new ArgumentNullException(nameof(onSoundTableChanged));

        archive.Subscriber.SubscribeToHostAdded(OnHostAdded);
        archive.Subscriber.SubscribeToHostRemoved(OnHostRemoved);

        foreach (AssetHost host in archive.Hosts)
        {
            if (host != null && IsTrackedTableType(host.AssetType))
                TrackHost(host);
        }
    }

    public static bool IsTrackedTableType(AssetType assetType) =>
        assetType == AssetType.SoundInfo;

    internal int TrackedHostCount => hostSubscriptions.Count;

    public IDisposable SuppressNotifications()
    {
        if (disposed)
            return NoOpDisposable.Instance;

        suppressionDepth++;
        return new SuppressionScope(this);
    }

    private void EndSuppression()
    {
        if (disposed)
            return;

        if (suppressionDepth > 0)
            suppressionDepth--;
    }

    private void OnHostAdded(AssetHost host)
    {
        if (disposed || host == null || !IsTrackedTableType(host.AssetType))
            return;

        TrackHost(host);
        NotifySoundTableChanged();
    }

    private void OnHostRemoved(AssetHost host, bool isDisposingArchive)
    {
        if (disposed || host == null || !IsTrackedTableType(host.AssetType))
            return;

        UntrackHost(host);
        if (!isDisposingArchive)
            NotifySoundTableChanged();
    }

    private void TrackHost(AssetHost host)
    {
        if (hostSubscriptions.TryGetValue(host, out Action existingUnsubscribe))
            existingUnsubscribe?.Invoke();

        Action<bool> handler = _ => NotifySoundTableChanged();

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

    private void NotifySoundTableChanged()
    {
        if (disposed || suppressionDepth > 0)
            return;

        onSoundTableChanged();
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
        suppressionDepth = 0;
    }

    private sealed class SuppressionScope : IDisposable
    {
        private readonly SoundTableSyncCoordinator owner;
        private bool scopeDisposed;

        public SuppressionScope(SoundTableSyncCoordinator owner)
        {
            this.owner = owner;
        }

        public void Dispose()
        {
            if (scopeDisposed)
                return;

            scopeDisposed = true;
            owner.EndSuppression();
        }
    }

    private sealed class NoOpDisposable : IDisposable
    {
        public static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }
}
