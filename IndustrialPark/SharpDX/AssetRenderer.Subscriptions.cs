using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;

namespace IndustrialPark;

public partial class AssetRenderer
{
    public void SetupAssetById(Asset asset)
    {
        if (asset == null)
            return;

        var setupAction = adapterFactory.CreateSetupAction(asset);
        if (setupAction == null)
            return;

        var effectiveContext = archiveContext ?? AssetServices.ArchiveContext;
        var renderAdapter = TryGetRenderAdapter(asset.assetID, out var existingRender)
            ? existingRender
            : adapterFactory.CreateRenderAdapter(asset, this, effectiveContext);
        var pickAdapter = TryGetPickAdapter(asset.assetID, out var existingPick)
            ? existingPick
            : (renderAdapter != null ? adapterFactory.CreatePickAdapter(asset, renderAdapter) : null);
        var modelAdapter = TryGetModelAdapter(asset.assetID, out var existingModel)
            ? existingModel
            : adapterFactory.CreateModelAdapter(asset);

        SetupAssetAdapter(asset, setupAction, renderAdapter, pickAdapter, modelAdapter);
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
                RemoveRenderAdapter(renderAdapter.AssetID);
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
                RemoveRenderAdapter(renderAdapter.AssetID);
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
            var modelAdapter = adapterFactory.CreateModelAdapter(host);
            var setupAction = adapterFactory.CreateSetupAction(host);
            var sceneDescriptor = adapterFactory.CreateSceneDescriptor(host);

            Action previousUnsubscribe = null;
            lock (propertyUnsubscribers)
                propertyUnsubscribers.Remove(key, out previousUnsubscribe);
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
                        renderContext?.CalculateTransformation(renderAdapter);
                    }
                };

                if (host.IsEvilHopBacked)
                {
                    host.AssetPropertyChanged += propertyChangedHandler;
                    lock (propertyUnsubscribers)
                        propertyUnsubscribers[key] = () => host.AssetPropertyChanged -= propertyChangedHandler;
                }
                else if (host.LegacyAsset != null)
                {
                    Asset legacyAsset = host.LegacyAsset;
                    legacyAsset.PropertyChanged += propertyChangedHandler;
                    lock (propertyUnsubscribers)
                        propertyUnsubscribers[key] = () => legacyAsset.PropertyChanged -= propertyChangedHandler;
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
            lock (sceneDescriptors)
            {
                sceneDescriptors.Remove(key, out previousDescriptor);
                if (sceneDescriptor != null)
                    sceneDescriptors[key] = sceneDescriptor;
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
            lock (propertyUnsubscribers)
                propertyUnsubscribers.Remove(key, out unsubscribe);
            unsubscribe?.Invoke();

            if (!host.IsEvilHopBacked && host.LegacyAsset is AssetJSP jsp)
                RemoveJsp(jsp);
            else if (TryGetRenderAdapter(host.AssetID, out var currentAdapter) && IsAdapterOwnedByHost(currentAdapter.TargetAsset, host))
                RemoveRenderAdapter(host.AssetID);

            if (modelAdapters.TryGetValue(host.AssetID, out var modelAdapter) && IsAdapterOwnedByHost(modelAdapter.TargetAsset, host))
                RemoveModelAdapter(modelAdapter);

            ISceneDescriptor descriptor = null;
            lock (sceneDescriptors)
                sceneDescriptors.Remove(key, out descriptor);
            descriptor?.OnRemoved(this, isDisposing);

            if (!HasActiveSubscriptionForAssetId(host.AssetID))
                GpuResources.ReleaseAsset(host.AssetID);
        });
    }

    private static bool IsAdapterOwnedByHost(object targetAsset, AssetHost host) =>
        targetAsset == null ||
        ReferenceEquals(targetAsset, host) ||
        (!host.IsEvilHopBacked && ReferenceEquals(targetAsset, host.LegacyAsset));

    private bool HasActiveSubscriptionForAssetId(uint assetId)
    {
        lock (propertyUnsubscribers)
        {
            foreach (HostSubscriptionKey key in propertyUnsubscribers.Keys)
            {
                if (key.Host.AssetID == assetId)
                    return true;
            }
        }

        lock (sceneDescriptors)
        {
            foreach (HostSubscriptionKey key in sceneDescriptors.Keys)
            {
                if (key.Host.AssetID == assetId)
                    return true;
            }
        }

        return false;
    }
}
