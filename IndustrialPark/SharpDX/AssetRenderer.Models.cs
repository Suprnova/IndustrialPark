using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark;

public partial class AssetRenderer
{
    public bool TryGetModelAdapter(uint assetID, out IModelResourceAdapter adapter) =>
        modelRegistry.TryGetModelAdapter(assetID, out adapter);

    public IModelResourceAdapter GetModelAdapter(uint assetID) =>
        modelRegistry.GetModelAdapter(assetID);

    public void AddModelAdapter(IModelResourceAdapter modelAdapter, bool registerNameAlias = false)
    {
        if (modelAdapter == null)
            return;

        uint distinctAliasId = modelRegistry.Add(modelAdapter, registerNameAlias);

        if (SceneState.TryGetEffectivePiptEntries(modelAdapter.AssetID, out IReadOnlyList<PipeInfo> effectivePiptEntries) ||
            (distinctAliasId != 0 && SceneState.TryGetEffectivePiptEntries(distinctAliasId, out effectivePiptEntries)))
        {
            modelAdapter.SetPipeline(effectivePiptEntries);
        }
        else if (modelAdapter is ModlModelResourceAdapter modlAdapter)
        {
            if (modlAdapter.HasPipelineState)
                modlAdapter.ResetPipeline();
        }
        else if (modelAdapter is not EvilHopMinfModelResourceAdapter and not DirectModelResourceBridge &&
            modelAdapter.SpecialBlendMode(null))
        {
            modelAdapter.ResetPipeline();
        }

        // Recalculate matrices of assets which use this model
        RecalculateModelDependents(modelAdapter.AssetID, distinctAliasId);
    }

    internal void RecalculateModelDependents(IModelResourceAdapter modelAdapter, bool includeNameAlias = false)
    {
        if (modelAdapter == null)
            return;

        uint distinctAliasId = 0u;
        if (includeNameAlias && modelAdapter.FileNameWithoutExtension != null)
        {
            uint aliasId = new AssetID(modelAdapter.FileNameWithoutExtension);
            if (aliasId != modelAdapter.AssetID)
                distinctAliasId = aliasId;
        }

        RecalculateModelDependents(modelAdapter.AssetID, distinctAliasId);
    }

    private void RecalculateModelDependents(uint modelId, uint distinctAliasId)
    {
        if (PauseMatrixRecalculation)
            return;

        if (hasCustomFindWhoTargets)
        {
            foreach (var user in findWhoTargets(modelId))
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
            RecalculateModelDependentAdapters(modelId, distinctAliasId);
        }
    }

    private void RecalculateModelDependentAdapters(uint modelId, uint aliasId)
    {
        int matchedCount = renderRegistry.RentDependentAdapters(modelId, aliasId, out var matched);
        if (matchedCount == 0)
            return;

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

    public void RemoveModelAdapter(IModelResourceAdapter modelAdapter) =>
        modelRegistry.Remove(modelAdapter);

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

    public void RemoveFromRenderingDictionary(IAssetWithModel withModel) =>
        modelRegistry.Remove(withModel);

    public IAssetWithModel GetFromRenderingDictionary(uint assetID) =>
        modelRegistry.GetFromRenderingDictionary(assetID);

    public RenderWareModelFile GetModelFromRenderingDictionary(uint assetID) =>
        GetModelFromRenderingDictionary(assetID, visited: null);

    internal RenderWareModelFile GetModelFromRenderingDictionary(uint assetID, HashSet<uint> visited) =>
        modelRegistry.GetModelFromRenderingDictionary(assetID, this, visited);

    internal void RegisterPiptEntries(object source, IReadOnlyDictionary<uint, List<PipeInfo>> blendModes)
    {
        PiptStateDiff diff = SceneState.RegisterPiptEntries(source, blendModes);
        modelRegistry.ApplyPiptDiff(diff);
    }

    internal void UnregisterPiptEntries(object source)
    {
        PiptStateDiff diff = SceneState.UnregisterPiptEntries(source);
        modelRegistry.ApplyPiptDiff(diff);
    }

    internal void UpdateModelBlendModes(IReadOnlyDictionary<uint, List<PipeInfo>> blendModes) =>
        modelRegistry.UpdateModelBlendModes(blendModes);

    internal void ResetModelBlendModes(IEnumerable<uint> assetIDs) =>
        modelRegistry.ResetModelBlendModes(assetIDs);

    private sealed class DirectRenderableBridge : IAssetRenderAdapter, IAssetPickAdapter, IModelDependentRenderAdapter, ITrackedGpuResourceOwner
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

        void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry)
        {
            if (renderable is ITrackedGpuResourceOwner trackedOwner)
                trackedOwner.TrackCurrentGpuResourceIfUnset(fallbackRegistry);
        }

        void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources()
        {
            if (renderable is ITrackedGpuResourceOwner trackedOwner)
                trackedOwner.ReleaseOwnedGpuResources();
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
