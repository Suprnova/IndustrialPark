using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Runtime.CompilerServices;

namespace IndustrialPark;

public partial class AssetRenderer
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
    public void SetupAssetById(Asset asset)
    {
        if (asset == null)
            return;

        var effectiveContext = archiveContext ?? AssetServices.ArchiveContext;
        var renderAdapter = TryGetRenderAdapter(asset.assetID, out var existingRender)
            ? existingRender
            : adapterFactory.CreateRenderAdapter(asset, this, effectiveContext);
        var modelAdapter = TryGetModelAdapter(asset.assetID, out var existingModel)
            ? existingModel
            : adapterFactory.CreateModelAdapter(asset, this);

        var setupAction = ResolveSetupAction(renderAdapter, modelAdapter, () => adapterFactory.CreateSetupAction(asset));
        if (setupAction == null)
            return;

        var pickAdapter = TryGetPickAdapter(asset.assetID, out var existingPick)
            ? existingPick
            : (renderAdapter != null ? adapterFactory.CreatePickAdapter(asset, renderAdapter) : null);

        SetupAssetAdapter(asset, setupAction, renderAdapter, pickAdapter, modelAdapter);
    }

    private static Action<SharpRenderer> ResolveSetupAction(
        IAssetRenderAdapter renderAdapter,
        IModelResourceAdapter modelAdapter,
        Func<Action<SharpRenderer>> fallbackFactory)
    {
        if (renderAdapter is ISetupableAdapter setupableRender)
            return setupableRender.Setup;
        if (modelAdapter is ISetupableAdapter setupableModel)
            return setupableModel.Setup;
        return fallbackFactory();
    }

    public void SetupAsset(ISetupableAsset setupable)
    {
        try
        {
            renderContext?.SetupAsset(setupable);
            if (setupable is IRenderableAsset renderable)
                AddToRenderableAssets(renderable);
            if (setupable is IAssetWithModel withModel)
                AddToRenderingDictionary(withModel);
        }
        catch
        {
            if (setupable is IRenderableAsset renderable)
                RemoveFromRenderableAssets(renderable);
            if (setupable is IAssetWithModel withModel)
                RemoveFromRenderingDictionary(withModel);
        }
    }

    private void SetupAssetAdapter(
        Asset asset,
        Action<SharpRenderer> setupAction,
        IAssetRenderAdapter renderAdapter,
        IAssetPickAdapter pickAdapter,
        IModelResourceAdapter modelAdapter)
    {
        try
        {
            renderContext?.SetupAsset(setupAction);
            if (renderAdapter != null)
                AddRenderAdapter(renderAdapter, pickAdapter);
            if (modelAdapter != null)
                AddModelAdapter(modelAdapter, asset.game >= GameVersion.Incredibles);
        }
        catch
        {
            if (asset is AssetJSP jsp)
                RemoveJsp(jsp);
            else if (renderAdapter != null)
                RemoveRenderAdapter(renderAdapter);
            if (modelAdapter != null)
                RemoveModelAdapter(modelAdapter);
        }
    }

    private void SetupHostAdapter(
        AssetHost host,
        Action<SharpRenderer> setupAction,
        IAssetRenderAdapter renderAdapter,
        IAssetPickAdapter pickAdapter,
        IModelResourceAdapter modelAdapter)
    {
        try
        {
            renderContext?.SetupAsset(setupAction);
            if (renderAdapter != null)
                AddRenderAdapter(renderAdapter, pickAdapter);
            if (modelAdapter != null)
                AddModelAdapter(modelAdapter, host.Game >= GameVersion.Incredibles);
        }
        catch
        {
            if (!host.IsEvilHopBacked && host.LegacyAsset is AssetJSP jsp)
                RemoveJsp(jsp);
            else if (renderAdapter != null)
                RemoveRenderAdapter(renderAdapter);
            if (modelAdapter != null)
                RemoveModelAdapter(modelAdapter);
        }
    }

    public void RegisterSubscriptions(Archive archive)
    {
        archive.Subscriber.SubscribeToHostAdded((host) =>
        {
            if (host == null)
                return;

            var key = new HostSubscriptionKey(archive, host);
            var effectiveContext = archiveContext ?? AssetServices.ArchiveContext;
            var renderAdapter = adapterFactory.CreateRenderAdapter(host, this, effectiveContext);
            var pickAdapter = renderAdapter != null ? adapterFactory.CreatePickAdapter(host, renderAdapter) : null;
            var modelAdapter = adapterFactory.CreateModelAdapter(host, this);
            var setupAction = ResolveSetupAction(renderAdapter, modelAdapter, () => adapterFactory.CreateSetupAction(host));
            var sceneDescriptor = adapterFactory.CreateSceneDescriptor(host);

            Action previousUnsubscribe = null;
            lock (subscriptionLock)
            {
                propertyUnsubscribers.Remove(key, out previousUnsubscribe);
                SyncActiveSubscriptionLocked(key);
            }
            previousUnsubscribe?.Invoke();

            Action<bool> propertyChangedHandler = null;
            if (renderAdapter != null || setupAction != null)
            {
                propertyChangedHandler = _ =>
                {
                    if (setupAction != null)
                    {
                        SetupHostAdapter(host, setupAction, renderAdapter, pickAdapter, modelAdapter);
                    }
                    else if (renderAdapter != null)
                    {
                        RefreshRenderAdapterModelIndex(renderAdapter);
                        renderContext?.CalculateTransformation(renderAdapter);
                    }
                };

                if (host.IsEvilHopBacked)
                {
                    host.AssetPropertyChanged += propertyChangedHandler;
                    lock (subscriptionLock)
                    {
                        propertyUnsubscribers[key] = () => host.AssetPropertyChanged -= propertyChangedHandler;
                        SyncActiveSubscriptionLocked(key);
                    }
                }
                else if (host.LegacyAsset != null)
                {
                    Asset legacyAsset = host.LegacyAsset;
                    legacyAsset.PropertyChanged += propertyChangedHandler;
                    lock (subscriptionLock)
                    {
                        propertyUnsubscribers[key] = () => legacyAsset.PropertyChanged -= propertyChangedHandler;
                        SyncActiveSubscriptionLocked(key);
                    }
                }
            }

            if (setupAction != null)
            {
                SetupHostAdapter(host, setupAction, renderAdapter, pickAdapter, modelAdapter);
            }
            else
            {
                if (modelAdapter != null)
                    AddModelAdapter(modelAdapter, host.Game >= GameVersion.Incredibles);
                if (renderAdapter != null)
                    AddRenderAdapter(renderAdapter, pickAdapter);
            }

            ISceneDescriptor previousDescriptor = null;
            lock (subscriptionLock)
            {
                sceneDescriptors.Remove(key, out previousDescriptor);
                if (sceneDescriptor != null)
                    sceneDescriptors[key] = sceneDescriptor;
                SyncActiveSubscriptionLocked(key);
            }
            previousDescriptor?.OnRemoved(this, isDisposing: false);
            sceneDescriptor?.OnAdded(this, archive);
        });

        archive.Subscriber.SubscribeToHostRemoved((host, isDisposing) =>
        {
            if (host == null)
                return;

            var key = new HostSubscriptionKey(archive, host);

            Action unsubscribe = null;
            lock (subscriptionLock)
            {
                propertyUnsubscribers.Remove(key, out unsubscribe);
                SyncActiveSubscriptionLocked(key);
            }
            unsubscribe?.Invoke();

            if (TryGetRenderAdapter(host.AssetID, out var currentAdapter) && IsAdapterOwnedByHost(currentAdapter.TargetAsset, host))
            {
                if (!host.IsEvilHopBacked && host.LegacyAsset is AssetJSP jsp)
                    RemoveJsp(jsp);
                else
                    RemoveRenderAdapter(currentAdapter);
            }

            if (modelAdapters.TryGetValue(host.AssetID, out var modelAdapter) && IsAdapterOwnedByHost(modelAdapter.TargetAsset, host))
                RemoveModelAdapter(modelAdapter);

            ISceneDescriptor descriptor = null;
            lock (subscriptionLock)
            {
                sceneDescriptors.Remove(key, out descriptor);
                SyncActiveSubscriptionLocked(key);
            }
            descriptor?.OnRemoved(this, isDisposing);

            if (!HasActiveSubscriptionForAssetId(host.AssetID))
                GpuResources.ReleaseAsset(host.AssetID);
        });
    }

    private static bool IsAdapterOwnedByHost(object targetAsset, AssetHost host) =>
        targetAsset == null ||
        ReferenceEquals(targetAsset, host) ||
        (!host.IsEvilHopBacked && ReferenceEquals(targetAsset, host.LegacyAsset));

    private void SyncActiveSubscriptionLocked(HostSubscriptionKey key)
    {
        bool isActive = propertyUnsubscribers.ContainsKey(key) || sceneDescriptors.ContainsKey(key);
        bool wasActive = activeSubscriptionAssetIds.TryGetValue(key, out uint trackedAssetId);

        if (isActive)
        {
            uint currentAssetId = key.Host.AssetID;
            if (!wasActive)
            {
                activeSubscriptionAssetIds[key] = currentAssetId;
                IncrementActiveSubscriptionCountLocked(currentAssetId);
            }
            else if (trackedAssetId != currentAssetId)
            {
                DecrementActiveSubscriptionCountLocked(trackedAssetId);
                activeSubscriptionAssetIds[key] = currentAssetId;
                IncrementActiveSubscriptionCountLocked(currentAssetId);
            }
        }
        else if (wasActive)
        {
            activeSubscriptionAssetIds.Remove(key);
            DecrementActiveSubscriptionCountLocked(trackedAssetId);
        }
    }

    private void IncrementActiveSubscriptionCountLocked(uint assetId)
    {
        activeSubscriptionCountsByAssetId.TryGetValue(assetId, out int count);
        activeSubscriptionCountsByAssetId[assetId] = count + 1;
    }

    private void DecrementActiveSubscriptionCountLocked(uint assetId)
    {
        if (!activeSubscriptionCountsByAssetId.TryGetValue(assetId, out int count))
            return;

        if (count <= 1)
            activeSubscriptionCountsByAssetId.Remove(assetId);
        else
            activeSubscriptionCountsByAssetId[assetId] = count - 1;
    }

    internal int GetActiveSubscriptionCount(uint assetId)
    {
        lock (subscriptionLock)
            return activeSubscriptionCountsByAssetId.TryGetValue(assetId, out int count) ? count : 0;
    }

    private bool HasActiveSubscriptionForAssetId(uint assetId)
    {
        lock (subscriptionLock)
            return activeSubscriptionCountsByAssetId.TryGetValue(assetId, out int count) && count > 0;
    }
}
