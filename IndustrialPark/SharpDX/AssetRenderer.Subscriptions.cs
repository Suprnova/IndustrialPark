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

    public void RegisterSubscriptions(Archive archive) =>
        subscriptionCoordinator.Register(archive);

    public void UnregisterSubscriptions(Archive archive) =>
        subscriptionCoordinator.Unregister(archive);

    internal int GetActiveSubscriptionCount(uint assetId) =>
        subscriptionCoordinator.GetActiveSubscriptionCount(assetId);

    internal int RegisteredArchiveSubscriptionCount =>
        subscriptionCoordinator.RegisteredArchiveCount;

    internal bool IsArchiveRegistered(Archive archive) =>
        subscriptionCoordinator.IsArchiveRegistered(archive);

    internal void CreateHostSubscriptionComponents(
        AssetHost host,
        out IAssetRenderAdapter renderAdapter,
        out IAssetPickAdapter pickAdapter,
        out IModelResourceAdapter modelAdapter,
        out Action<SharpRenderer> setupAction,
        out ISceneDescriptor sceneDescriptor)
    {
        var effectiveContext = archiveContext ?? AssetServices.ArchiveContext;
        renderAdapter = adapterFactory.CreateRenderAdapter(host, this, effectiveContext);
        pickAdapter = renderAdapter != null ? adapterFactory.CreatePickAdapter(host, renderAdapter) : null;
        modelAdapter = adapterFactory.CreateModelAdapter(host, this);
        setupAction = ResolveSetupAction(renderAdapter, modelAdapter, () => adapterFactory.CreateSetupAction(host));
        sceneDescriptor = adapterFactory.CreateSceneDescriptor(host);
    }

    internal void OnHostPropertyChanged(
        AssetHost host,
        Action<SharpRenderer> setupAction,
        IAssetRenderAdapter renderAdapter,
        IAssetPickAdapter pickAdapter,
        IModelResourceAdapter modelAdapter)
    {
        if (setupAction != null)
        {
            SetupHostAdapter(host, setupAction, renderAdapter, pickAdapter, modelAdapter);
        }
        else
        {
            if (renderAdapter != null)
            {
                RefreshRenderAdapterModelIndex(renderAdapter);
                renderContext?.CalculateTransformation(renderAdapter);
            }
            if (modelAdapter != null)
            {
                RecalculateModelDependents(modelAdapter, host != null && host.Game >= GameVersion.Incredibles);
            }
        }
    }

    internal void RegisterHostAdapters(
        AssetHost host,
        Action<SharpRenderer> setupAction,
        IAssetRenderAdapter renderAdapter,
        IAssetPickAdapter pickAdapter,
        IModelResourceAdapter modelAdapter)
    {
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
    }

    internal void RemoveHostAdapters(AssetHost host)
    {
        if (TryGetRenderAdapter(host.AssetID, out var currentAdapter) && IsAdapterOwnedByHost(currentAdapter.TargetAsset, host))
        {
            if (!host.IsEvilHopBacked && host.LegacyAsset is AssetJSP jsp)
                RemoveJsp(jsp);
            else
                RemoveRenderAdapter(currentAdapter);
        }

        if (modelRegistry.TryPeekModelAdapter(host.AssetID, out var modelAdapter) && IsAdapterOwnedByHost(modelAdapter.TargetAsset, host))
            RemoveModelAdapter(modelAdapter);
    }

    private static bool IsAdapterOwnedByHost(object targetAsset, AssetHost host) =>
        targetAsset == null ||
        ReferenceEquals(targetAsset, host) ||
        (!host.IsEvilHopBacked && ReferenceEquals(targetAsset, host.LegacyAsset));
}
