using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace IndustrialPark.Rendering;

internal sealed class AssetSubscriptionCoordinator : IDisposable
{
    private readonly struct HostSubscriptionKey : IEquatable<HostSubscriptionKey>
    {
        public Archive Archive { get; }
        public AssetHost Host { get; }

        public HostSubscriptionKey(Archive archive, AssetHost host)
        {
            Archive = archive;
            Host = host;
        }

        public bool Equals(HostSubscriptionKey other) =>
            ReferenceEquals(Archive, other.Archive) && ReferenceEquals(Host, other.Host);

        public override bool Equals(object obj) => obj is HostSubscriptionKey other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(Archive), RuntimeHelpers.GetHashCode(Host));
    }

    private sealed record ArchiveSubscriptionHandlers(
        Action<AssetHost> HostAdded,
        AssetRepository.HostRemovedHandler HostRemoved);

    private readonly AssetRenderer _owner;
    private readonly object _subscriptionLock = new();
    private readonly Dictionary<Archive, ArchiveSubscriptionHandlers> _archiveSubscriptions =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Archive, HashSet<HostSubscriptionKey>> _keysByArchive =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<HostSubscriptionKey, ISceneDescriptor> _sceneDescriptors = new();
    private readonly Dictionary<HostSubscriptionKey, Action> _propertyUnsubscribers = new();
    private readonly Dictionary<HostSubscriptionKey, uint> _activeSubscriptionAssetIds = new();
    private readonly Dictionary<uint, int> _activeSubscriptionCountsByAssetId = new();
    private bool _disposed;

    public AssetSubscriptionCoordinator(AssetRenderer owner)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
    }

    public void Register(Archive archive)
    {
        if (archive == null)
            return;

        Action<AssetHost> hostAddedHandler;
        AssetRepository.HostRemovedHandler hostRemovedHandler;
        lock (_subscriptionLock)
        {
            if (_disposed || _archiveSubscriptions.ContainsKey(archive))
                return;

            hostAddedHandler = host => HandleHostAdded(archive, host);
            hostRemovedHandler = (host, isDisposing) => HandleHostRemoved(archive, host, isDisposing);
            _archiveSubscriptions[archive] = new ArchiveSubscriptionHandlers(hostAddedHandler, hostRemovedHandler);
        }

        archive.Subscriber.SubscribeToHostAdded(hostAddedHandler);
        archive.Subscriber.SubscribeToHostRemoved(hostRemovedHandler);
    }

    public void Unregister(Archive archive)
    {
        if (archive == null)
            return;

        ArchiveSubscriptionHandlers handlers;
        List<Action> unsubscribersToInvoke = null;
        List<ISceneDescriptor> descriptorsToRemove = null;

        lock (_subscriptionLock)
        {
            _archiveSubscriptions.Remove(archive, out handlers);

            if (_keysByArchive.Remove(archive, out var archiveKeys))
            {
                foreach (var key in archiveKeys)
                {
                    if (_propertyUnsubscribers.Remove(key, out var unsubscribe))
                    {
                        unsubscribersToInvoke ??= new List<Action>(archiveKeys.Count);
                        unsubscribersToInvoke.Add(unsubscribe);
                    }

                    if (_sceneDescriptors.Remove(key, out var descriptor))
                    {
                        descriptorsToRemove ??= new List<ISceneDescriptor>();
                        descriptorsToRemove.Add(descriptor);
                    }

                    SyncActiveSubscriptionLocked(key);
                }
            }
        }

        if (handlers != null)
        {
            archive.Subscriber.UnsubscribeFromHostAdded(handlers.HostAdded);
            archive.Subscriber.UnsubscribeFromHostRemoved(handlers.HostRemoved);
        }

        if (unsubscribersToInvoke != null)
        {
            for (int i = 0; i < unsubscribersToInvoke.Count; i++)
                unsubscribersToInvoke[i]?.Invoke();
        }

        if (descriptorsToRemove != null)
        {
            for (int i = 0; i < descriptorsToRemove.Count; i++)
                descriptorsToRemove[i]?.OnRemoved(_owner, isDisposing: true);
        }
    }

    public void Dispose()
    {
        KeyValuePair<Archive, ArchiveSubscriptionHandlers>[] archivesToUnsubscribe;
        Action[] unsubscribersToInvoke;
        ISceneDescriptor[] descriptorsToRemove;

        lock (_subscriptionLock)
        {
            if (_disposed)
                return;
            _disposed = true;

            archivesToUnsubscribe = _archiveSubscriptions.Count == 0
                ? Array.Empty<KeyValuePair<Archive, ArchiveSubscriptionHandlers>>()
                : new KeyValuePair<Archive, ArchiveSubscriptionHandlers>[_archiveSubscriptions.Count];
            if (archivesToUnsubscribe.Length > 0)
            {
                int i = 0;
                foreach (var pair in _archiveSubscriptions)
                    archivesToUnsubscribe[i++] = pair;
                _archiveSubscriptions.Clear();
            }

            unsubscribersToInvoke = _propertyUnsubscribers.Count == 0
                ? Array.Empty<Action>()
                : new Action[_propertyUnsubscribers.Count];
            if (unsubscribersToInvoke.Length > 0)
            {
                _propertyUnsubscribers.Values.CopyTo(unsubscribersToInvoke, 0);
                _propertyUnsubscribers.Clear();
            }

            descriptorsToRemove = _sceneDescriptors.Count == 0
                ? Array.Empty<ISceneDescriptor>()
                : new ISceneDescriptor[_sceneDescriptors.Count];
            if (descriptorsToRemove.Length > 0)
            {
                _sceneDescriptors.Values.CopyTo(descriptorsToRemove, 0);
                _sceneDescriptors.Clear();
            }

            _keysByArchive.Clear();
            _activeSubscriptionAssetIds.Clear();
            _activeSubscriptionCountsByAssetId.Clear();
        }

        for (int i = 0; i < archivesToUnsubscribe.Length; i++)
        {
            var archive = archivesToUnsubscribe[i].Key;
            var handlers = archivesToUnsubscribe[i].Value;
            archive.Subscriber.UnsubscribeFromHostAdded(handlers.HostAdded);
            archive.Subscriber.UnsubscribeFromHostRemoved(handlers.HostRemoved);
        }

        for (int i = 0; i < unsubscribersToInvoke.Length; i++)
            unsubscribersToInvoke[i]?.Invoke();

        for (int i = 0; i < descriptorsToRemove.Length; i++)
            descriptorsToRemove[i]?.OnRemoved(_owner, isDisposing: true);
    }

    public int GetActiveSubscriptionCount(uint assetId)
    {
        lock (_subscriptionLock)
            return _activeSubscriptionCountsByAssetId.TryGetValue(assetId, out int count) ? count : 0;
    }

    public int RegisteredArchiveCount
    {
        get
        {
            lock (_subscriptionLock)
                return _archiveSubscriptions.Count;
        }
    }

    public bool IsArchiveRegistered(Archive archive)
    {
        if (archive == null)
            return false;

        lock (_subscriptionLock)
            return _archiveSubscriptions.ContainsKey(archive);
    }

    public bool HasActiveSubscriptionForAssetId(uint assetId)
    {
        lock (_subscriptionLock)
            return _activeSubscriptionCountsByAssetId.TryGetValue(assetId, out int count) && count > 0;
    }

    private void HandleHostAdded(Archive archive, AssetHost host)
    {
        if (host == null)
            return;

        lock (_subscriptionLock)
        {
            if (_disposed || !_archiveSubscriptions.ContainsKey(archive))
                return;
        }

        var key = new HostSubscriptionKey(archive, host);
        _owner.CreateHostSubscriptionComponents(
            host,
            out var renderAdapter,
            out var pickAdapter,
            out var modelAdapter,
            out var setupAction,
            out var sceneDescriptor);

        Action previousUnsubscribe = null;
        lock (_subscriptionLock)
        {
            if (_disposed || !_archiveSubscriptions.ContainsKey(archive))
                return;

            _propertyUnsubscribers.Remove(key, out previousUnsubscribe);
            SyncActiveSubscriptionLocked(key);
        }
        previousUnsubscribe?.Invoke();

        Action<bool> propertyChangedHandler = null;
        if (renderAdapter != null || setupAction != null || modelAdapter != null)
        {
            propertyChangedHandler = _ => _owner.OnHostPropertyChanged(host, setupAction, renderAdapter, pickAdapter, modelAdapter);

            if (host.IsEvilHopBacked)
            {
                host.AssetPropertyChanged += propertyChangedHandler;
                Action detach = () => host.AssetPropertyChanged -= propertyChangedHandler;
                bool detachedImmediately = false;
                lock (_subscriptionLock)
                {
                    if (_disposed || !_archiveSubscriptions.ContainsKey(archive))
                    {
                        detachedImmediately = true;
                    }
                    else
                    {
                        _propertyUnsubscribers[key] = detach;
                        SyncActiveSubscriptionLocked(key);
                    }
                }
                if (detachedImmediately)
                {
                    detach();
                    return;
                }
            }
            else if (host.LegacyAsset != null)
            {
                Asset legacyAsset = host.LegacyAsset;
                legacyAsset.PropertyChanged += propertyChangedHandler;
                Action detach = () => legacyAsset.PropertyChanged -= propertyChangedHandler;
                bool detachedImmediately = false;
                lock (_subscriptionLock)
                {
                    if (_disposed || !_archiveSubscriptions.ContainsKey(archive))
                    {
                        detachedImmediately = true;
                    }
                    else
                    {
                        _propertyUnsubscribers[key] = detach;
                        SyncActiveSubscriptionLocked(key);
                    }
                }
                if (detachedImmediately)
                {
                    detach();
                    return;
                }
            }
        }

        _owner.RegisterHostAdapters(host, setupAction, renderAdapter, pickAdapter, modelAdapter);

        ISceneDescriptor previousDescriptor = null;
        bool shouldAddDescriptor = false;
        lock (_subscriptionLock)
        {
            if (!_disposed && _archiveSubscriptions.ContainsKey(archive))
            {
                _sceneDescriptors.Remove(key, out previousDescriptor);
                if (sceneDescriptor != null)
                {
                    _sceneDescriptors[key] = sceneDescriptor;
                    shouldAddDescriptor = true;
                }
                SyncActiveSubscriptionLocked(key);
            }
        }
        previousDescriptor?.OnRemoved(_owner, isDisposing: false);
        if (shouldAddDescriptor)
            sceneDescriptor.OnAdded(_owner, archive);
    }

    private void HandleHostRemoved(Archive archive, AssetHost host, bool isDisposing)
    {
        if (host == null)
            return;

        var key = new HostSubscriptionKey(archive, host);

        Action unsubscribe = null;
        lock (_subscriptionLock)
        {
            _propertyUnsubscribers.Remove(key, out unsubscribe);
            SyncActiveSubscriptionLocked(key);
        }
        unsubscribe?.Invoke();

        _owner.RemoveHostAdapters(host);

        ISceneDescriptor descriptor = null;
        lock (_subscriptionLock)
        {
            _sceneDescriptors.Remove(key, out descriptor);
            SyncActiveSubscriptionLocked(key);
        }
        descriptor?.OnRemoved(_owner, isDisposing);

        if (!HasActiveSubscriptionForAssetId(host.AssetID))
            _owner.GpuResources.ReleaseAsset(host.AssetID);
    }

    private void SyncActiveSubscriptionLocked(HostSubscriptionKey key)
    {
        bool isActive = _propertyUnsubscribers.ContainsKey(key) || _sceneDescriptors.ContainsKey(key);
        bool wasActive = _activeSubscriptionAssetIds.TryGetValue(key, out uint trackedAssetId);

        if (isActive)
        {
            uint currentAssetId = key.Host.AssetID;
            if (!wasActive)
            {
                _activeSubscriptionAssetIds[key] = currentAssetId;
                IncrementActiveSubscriptionCountLocked(currentAssetId);

                if (!_keysByArchive.TryGetValue(key.Archive, out var archiveKeys))
                {
                    archiveKeys = new HashSet<HostSubscriptionKey>();
                    _keysByArchive[key.Archive] = archiveKeys;
                }
                archiveKeys.Add(key);
            }
            else if (trackedAssetId != currentAssetId)
            {
                DecrementActiveSubscriptionCountLocked(trackedAssetId);
                _activeSubscriptionAssetIds[key] = currentAssetId;
                IncrementActiveSubscriptionCountLocked(currentAssetId);
            }
        }
        else if (wasActive)
        {
            _activeSubscriptionAssetIds.Remove(key);
            DecrementActiveSubscriptionCountLocked(trackedAssetId);

            if (_keysByArchive.TryGetValue(key.Archive, out var archiveKeys))
            {
                archiveKeys.Remove(key);
                if (archiveKeys.Count == 0)
                    _keysByArchive.Remove(key.Archive);
            }
        }
    }

    private void IncrementActiveSubscriptionCountLocked(uint assetId)
    {
        _activeSubscriptionCountsByAssetId.TryGetValue(assetId, out int count);
        _activeSubscriptionCountsByAssetId[assetId] = count + 1;
    }

    private void DecrementActiveSubscriptionCountLocked(uint assetId)
    {
        if (!_activeSubscriptionCountsByAssetId.TryGetValue(assetId, out int count))
            return;

        if (count <= 1)
            _activeSubscriptionCountsByAssetId.Remove(assetId);
        else
            _activeSubscriptionCountsByAssetId[assetId] = count - 1;
    }
}
