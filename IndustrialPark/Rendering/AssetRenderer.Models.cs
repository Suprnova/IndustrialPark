using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark.Rendering;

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
        else if (modelAdapter is not EvilHopMinfModelResourceAdapter &&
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
        }
    }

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
}
