using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark;

public partial class AssetRenderer
{
    public bool TryGetModelAdapter(uint assetID, out IModelResourceAdapter adapter)
    {
        Interlocked.Increment(ref modelAdapterLookupCount);
        return modelAdapters.TryGetValue(assetID, out adapter);
    }

    public IModelResourceAdapter GetModelAdapter(uint assetID)
    {
        Interlocked.Increment(ref modelAdapterLookupCount);
        return modelAdapters.TryGetValue(assetID, out var adapter) ? adapter : null;
    }

    public void AddModelAdapter(IModelResourceAdapter modelAdapter, bool registerNameAlias = false)
    {
        if (modelAdapter == null)
            return;

        IModelResourceAdapter replacedPrimary = null;
        modelAdapters.AddOrUpdate(
            modelAdapter.AssetID,
            modelAdapter,
            (_, existing) =>
            {
                replacedPrimary = ReferenceEquals(existing, modelAdapter) ? null : existing;
                return modelAdapter;
            });

        IModelResourceAdapter replacedAlias = null;
        uint aliasId = 0;
        bool hasDistinctAlias = false;
        if (registerNameAlias && modelAdapter.FileNameWithoutExtension != null)
        {
            aliasId = new AssetID(modelAdapter.FileNameWithoutExtension);
            if (aliasId != modelAdapter.AssetID)
            {
                hasDistinctAlias = true;
                modelAdapters.AddOrUpdate(
                    aliasId,
                    modelAdapter,
                    (_, existing) =>
                    {
                        replacedAlias = ReferenceEquals(existing, modelAdapter) || ReferenceEquals(existing, replacedPrimary)
                            ? null
                            : existing;
                        return modelAdapter;
                    });
            }
        }
        Interlocked.Increment(ref modelAdaptersVersion);

        if (modelAdapter.TargetAsset is IAssetWithModel withModel)
        {
            renderingDictionary[withModel.assetID] = withModel;
            if (registerNameAlias && withModel.fileNameWithoutExtension != null)
                renderingDictionary[new AssetID(withModel.fileNameWithoutExtension)] = withModel;
        }

        if (replacedPrimary is IGpuResourceOwner replacedPrimaryGpuOwner)
            replacedPrimaryGpuOwner.ReleaseGpuResources();
        if (replacedAlias is IGpuResourceOwner replacedAliasGpuOwner)
            replacedAliasGpuOwner.ReleaseGpuResources();

        if (modelAdapter is ITrackedGpuResourceOwner trackedGpuOwner)
            trackedGpuOwner.TrackCurrentGpuResourceIfUnset(GpuResources);

        // Recalculate matrices of assets which use this model
        if (!PauseMatrixRecalculation)
        {
            if (hasCustomFindWhoTargets)
            {
                foreach (var user in findWhoTargets(modelAdapter.AssetID))
                {
                    if (user == null)
                        continue;

                    if (TryGetRenderAdapter(user.AssetID, out var userAdapter))
                        renderContext?.CalculateTransformation(userAdapter);
                    else if (user.LegacyAsset is IRenderableAsset ra)
                        renderContext?.CalculateTransformation(ra);
                }
            }
            else if (renderContext != null)
            {
                RecalculateModelDependentAdapters(modelAdapter.AssetID, hasDistinctAlias ? aliasId : 0u);
            }
        }
    }

    private void RecalculateModelDependentAdapters(uint modelId, uint aliasId)
    {
        IAssetRenderAdapter[] matched = null;
        int matchedCount = 0;

        lock (renderAdapters)
        {
            renderAdapterIdsByModelId.TryGetValue(modelId, out var primaryIds);
            HashSet<uint> aliasIds = null;
            if (aliasId != 0 && aliasId != modelId)
                renderAdapterIdsByModelId.TryGetValue(aliasId, out aliasIds);

            int capacity = (primaryIds?.Count ?? 0) + (aliasIds?.Count ?? 0);
            if (capacity == 0)
                return;

            matched = ArrayPool<IAssetRenderAdapter>.Shared.Rent(capacity);
            if (primaryIds != null)
            {
                foreach (uint adapterId in primaryIds)
                {
                    if (renderAdapters.TryGetValue(adapterId, out var userAdapter))
                        matched[matchedCount++] = userAdapter;
                }
            }

            if (aliasIds != null)
            {
                foreach (uint adapterId in aliasIds)
                {
                    if (primaryIds != null && primaryIds.Contains(adapterId))
                        continue;

                    if (renderAdapters.TryGetValue(adapterId, out var userAdapter))
                        matched[matchedCount++] = userAdapter;
                }
            }
        }

        try
        {
            for (int i = 0; i < matchedCount; i++)
                renderContext.CalculateTransformation(matched[i]);
        }
        finally
        {
            Array.Clear(matched, 0, matchedCount);
            ArrayPool<IAssetRenderAdapter>.Shared.Return(matched);
        }
    }

    public void RemoveModelAdapter(IModelResourceAdapter modelAdapter)
    {
        if (modelAdapter == null)
            return;

        bool removedPrimary = modelAdapters.TryRemove(
            new KeyValuePair<uint, IModelResourceAdapter>(modelAdapter.AssetID, modelAdapter));
        bool removedAlias = false;
        uint aliasId = 0;
        if (modelAdapter.FileNameWithoutExtension != null)
        {
            aliasId = new AssetID(modelAdapter.FileNameWithoutExtension);
            if (aliasId != modelAdapter.AssetID)
            {
                removedAlias = modelAdapters.TryRemove(
                    new KeyValuePair<uint, IModelResourceAdapter>(aliasId, modelAdapter));
            }
        }

        if (removedPrimary || removedAlias)
            Interlocked.Increment(ref modelAdaptersVersion);

        if (modelAdapter.TargetAsset is IAssetWithModel withModel)
        {
            if (removedPrimary)
                renderingDictionary.TryRemove(new KeyValuePair<uint, IAssetWithModel>(modelAdapter.AssetID, withModel));
            if (removedAlias)
                renderingDictionary.TryRemove(new KeyValuePair<uint, IAssetWithModel>(aliasId, withModel));
        }

        if ((removedPrimary || removedAlias) && modelAdapter is IGpuResourceOwner gpuOwner)
            gpuOwner.ReleaseGpuResources();
    }

    public void AddToRenderingDictionary(object asset)
    {
        if (asset == null)
            return;

        if (asset is Asset concreteAsset)
        {
            var modelAdapter = adapterFactory.CreateModelAdapter(concreteAsset, this);
            if (modelAdapter != null)
                AddModelAdapter(modelAdapter, concreteAsset.game >= GameVersion.Incredibles);
            return;
        }

        if (asset is IAssetWithModel withModel)
            AddModelAdapter(new DirectModelResourceBridge(withModel), false);
    }

    public void RemoveFromRenderingDictionary(IAssetWithModel withModel)
    {
        if (withModel == null)
            return;

        IModelResourceAdapter removedPrimary = null;
        if (modelAdapters.TryGetValue(withModel.assetID, out var currentPrimary) &&
            ReferenceEquals(currentPrimary.TargetAsset, withModel) &&
            modelAdapters.TryRemove(new KeyValuePair<uint, IModelResourceAdapter>(withModel.assetID, currentPrimary)))
        {
            removedPrimary = currentPrimary;
        }
        renderingDictionary.TryRemove(new KeyValuePair<uint, IAssetWithModel>(withModel.assetID, withModel));

        IModelResourceAdapter removedAlias = null;
        if (withModel.fileNameWithoutExtension != null)
        {
            uint alias = new AssetID(withModel.fileNameWithoutExtension);
            if (alias != withModel.assetID)
            {
                if (modelAdapters.TryGetValue(alias, out var currentAlias) &&
                    ReferenceEquals(currentAlias.TargetAsset, withModel) &&
                    modelAdapters.TryRemove(new KeyValuePair<uint, IModelResourceAdapter>(alias, currentAlias)))
                {
                    removedAlias = currentAlias;
                }
                renderingDictionary.TryRemove(new KeyValuePair<uint, IAssetWithModel>(alias, withModel));
            }
        }

        if (removedPrimary != null || removedAlias != null)
            Interlocked.Increment(ref modelAdaptersVersion);

        if (removedPrimary is IGpuResourceOwner removedPrimaryGpuOwner)
            removedPrimaryGpuOwner.ReleaseGpuResources();
        if (removedAlias is IGpuResourceOwner removedAliasGpuOwner && !ReferenceEquals(removedAlias, removedPrimary))
            removedAliasGpuOwner.ReleaseGpuResources();
    }

    public IAssetWithModel GetFromRenderingDictionary(uint assetID) =>
        renderingDictionary.TryGetValue(assetID, out IAssetWithModel value) ? value : null;

    public RenderWareModelFile GetModelFromRenderingDictionary(uint assetID) =>
        GetModelFromRenderingDictionary(assetID, visited: null);

    internal RenderWareModelFile GetModelFromRenderingDictionary(uint assetID, HashSet<uint> visited)
    {
        if (visited != null && visited.Contains(assetID))
            return null;

        if (modelAdapters.TryGetValue(assetID, out IModelResourceAdapter adapter))
            return adapter.GetRenderWareModelFile(this, visited);

        return renderingDictionary.TryGetValue(assetID, out IAssetWithModel value)
            ? value.GetRenderWareModelFile(this)
            : null;
    }

    internal void RegisterPiptEntries(object source, IReadOnlyDictionary<uint, List<PipeInfo>> blendModes)
    {
        PiptStateDiff diff = SceneState.RegisterPiptEntries(source, blendModes);
        ApplyPiptDiff(diff);
    }

    internal void UnregisterPiptEntries(object source)
    {
        PiptStateDiff diff = SceneState.UnregisterPiptEntries(source);
        ApplyPiptDiff(diff);
    }

    private void ApplyPiptDiff(PiptStateDiff diff)
    {
        if (diff.ResetModelIds.Count > 0)
            ResetModelBlendModes(diff.ResetModelIds);
        if (diff.ApplyModelEntries.Count > 0)
            UpdateModelBlendModes(diff.ApplyModelEntries);
    }

    internal void UpdateModelBlendModes(IReadOnlyDictionary<uint, List<PipeInfo>> blendModes)
    {
        if (blendModes == null)
            return;

        foreach (var pair in blendModes)
            if (modelAdapters.TryGetValue(pair.Key, out var modelAdapter))
                modelAdapter.SetPipeline(pair.Value);
    }

    internal void ResetModelBlendModes(IEnumerable<uint> assetIDs)
    {
        if (assetIDs == null)
            return;

        foreach (uint assetID in assetIDs)
            if (modelAdapters.TryGetValue(assetID, out var modelAdapter))
                modelAdapter.ResetPipeline();
    }

    private sealed class DirectRenderableBridge : IAssetRenderAdapter, IAssetPickAdapter, IModelDependentRenderAdapter
    {
        private readonly IRenderableAsset renderable;
        private readonly IClickableAsset clickable;
        private readonly Asset asset;

        public DirectRenderableBridge(IRenderableAsset renderable)
        {
            this.renderable = renderable;
            clickable = renderable as IClickableAsset;
            asset = renderable as Asset;
        }

        public uint AssetID => renderable.assetID;
        public object TargetAsset => renderable;
        public bool IsSelected => asset?.isSelected ?? clickable?.isSelected ?? false;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public bool IsUIAsset => asset != null && asset.assetType is AssetType.UI or AssetType.UIFont;
        public Matrix World => Matrix.Identity;
        public bool IsClickable => clickable != null;

        public void CalculateTransformation(SharpRenderer renderer) => renderable.CalculateTransformation(renderer);
        public bool ShouldDraw(SharpRenderer renderer) => renderable.ShouldDraw(renderer);
        public void Draw(SharpRenderer renderer) => renderable.Draw(renderer);
        public bool SpecialBlendMode(SharpRenderer renderer) => renderable.SpecialBlendMode(renderer);
        public float GetDistanceFrom(Vector3 position) => renderable.GetDistanceFrom(position);
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => renderable.GetDistanceFrom(cameraPosition);
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => renderable.GetIntersectionPosition(renderer, ray);
        public BoundingBox GetBoundingBox() => clickable != null ? clickable.GetBoundingBox() : default;

        public void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds)
        {
            uint modelId = 0;
            if (renderable is AssetPKUP pkup)
            {
                IPickupTableLookup lookup = renderer?.SceneState ?? SceneStateService.Default;
                lookup.TryGetPickupModel(pkup.PickReferenceID, out modelId);
            }
            else if (renderable is EntityAsset entity && entity is not AssetTRIG)
            {
                modelId = entity.Model;
            }
            else if (renderable is DynaEnemy enemy)
            {
                modelId = enemy.Model;
            }

            if (modelId != 0)
                modelIds.Add(modelId);
        }
    }

    private sealed class DirectModelResourceBridge : IModelResourceAdapter
    {
        private readonly IAssetWithModel modelAsset;

        public DirectModelResourceBridge(IAssetWithModel modelAsset)
        {
            this.modelAsset = modelAsset;
        }

        public uint AssetID => modelAsset.assetID;
        public object TargetAsset => modelAsset;
        public string FileNameWithoutExtension => modelAsset.fileNameWithoutExtension;
        public Matrix TransformMatrix => modelAsset.TransformMatrix;

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) =>
            modelAsset.Draw(renderer, worldViewProjection, color, uvAnimOffset, isSelected);

        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
            modelAsset.GetRenderWareModelFile(rendererA);

        public bool SpecialBlendMode(SharpRenderer renderer) =>
            modelAsset.SpecialBlendMode(renderer);

        public void ApplyScale(Vector3 factor) =>
            modelAsset.ApplyScale(factor);
    }
}
