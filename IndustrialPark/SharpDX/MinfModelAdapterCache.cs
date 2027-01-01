using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

/// <summary>
/// Shared versioned model-adapter cache and cycle-guarded traversal helper used by both
/// <see cref="MinfModelResourceAdapter"/> and <see cref="EvilHopMinfModelResourceAdapter"/>.
/// </summary>
internal sealed class MinfModelAdapterCache
{
    private AssetRenderer cachedAssets;
    private int cachedModelAdaptersVersion = -1;
    private uint cachedPrimaryModelId;
    private IModelResourceAdapter cachedPrimaryModelAdapter;
    private AssetRenderer cachedAllAssets;
    private int cachedAllModelAdaptersVersion = -1;
    private uint[] cachedAllModelIds;
    private IModelResourceAdapter[] cachedAllModelAdapters;

    public IModelResourceAdapter ResolvePrimary(AssetRenderer assets, uint primaryModelId)
    {
        if (assets == null || primaryModelId == 0)
            return null;

        int version = assets.ModelAdaptersVersion;
        if (ReferenceEquals(cachedAssets, assets) &&
            cachedModelAdaptersVersion == version &&
            cachedPrimaryModelId == primaryModelId)
        {
            return cachedPrimaryModelAdapter;
        }

        cachedPrimaryModelAdapter = assets.GetModelAdapter(primaryModelId);
        cachedAssets = assets;
        cachedModelAdaptersVersion = version;
        cachedPrimaryModelId = primaryModelId;
        return cachedPrimaryModelAdapter;
    }

    public IModelResourceAdapter[] ResolveAll<TSource>(
        AssetRenderer assets,
        TSource source,
        int count,
        Func<TSource, int, uint> getModelId)
    {
        if (assets == null || source == null || count <= 0)
            return Array.Empty<IModelResourceAdapter>();

        int version = assets.ModelAdaptersVersion;
        if (ReferenceEquals(cachedAllAssets, assets) &&
            cachedAllModelAdaptersVersion == version &&
            cachedAllModelIds != null &&
            cachedAllModelIds.Length == count)
        {
            bool match = true;
            for (int i = 0; i < count; i++)
            {
                if (cachedAllModelIds[i] != getModelId(source, i))
                {
                    match = false;
                    break;
                }
            }

            if (match)
                return cachedAllModelAdapters;
        }

        var ids = new uint[count];
        var adapters = new IModelResourceAdapter[count];
        for (int i = 0; i < count; i++)
        {
            uint modelId = getModelId(source, i);
            ids[i] = modelId;
            adapters[i] = modelId != 0 ? assets.GetModelAdapter(modelId) : null;
        }

        cachedAllAssets = assets;
        cachedAllModelAdaptersVersion = version;
        cachedAllModelIds = ids;
        cachedAllModelAdapters = adapters;
        return adapters;
    }

    public void Draw<TSource>(
        uint ownerAssetId,
        bool ownerIsSelected,
        SharpRenderer renderer,
        Matrix world,
        Vector4 color,
        Vector3 uvAnimOffset,
        bool isSelected,
        HashSet<uint> visited,
        TSource references,
        int referenceCount,
        Func<TSource, int, uint> getModelId)
    {
        bool ownsVisited = visited == null;
        visited ??= EntityRenderAdapterHelpers.RentMinfVisited();
        bool added = false;

        try
        {
            added = visited.Add(ownerAssetId);
            if (!added)
                return;

            bool noneDrawn = true;
            if (references != null && referenceCount > 0)
            {
                if ((renderer?.SceneState ?? SceneStateService.Default).DrawOnlyFirstMinf || referenceCount == 1)
                {
                    var modelAdapter = ResolvePrimary(renderer?.Assets, getModelId(references, 0));
                    if (modelAdapter != null && !visited.Contains(modelAdapter.AssetID))
                    {
                        modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected || ownerIsSelected, visited);
                        noneDrawn = false;
                    }
                }
                else
                {
                    var adapters = ResolveAll(renderer?.Assets, references, referenceCount, getModelId);
                    for (int i = 0; i < adapters.Length; i++)
                    {
                        var modelAdapter = adapters[i];
                        if (modelAdapter != null && !visited.Contains(modelAdapter.AssetID))
                        {
                            modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected || ownerIsSelected, visited);
                            noneDrawn = false;
                        }
                    }
                }
            }

            if (noneDrawn && renderer?.device != null)
                renderer.DrawCube(world, isSelected || ownerIsSelected);
        }
        finally
        {
            if (ownsVisited)
                EntityRenderAdapterHelpers.ReturnMinfVisited(visited);
            else if (added)
                visited.Remove(ownerAssetId);
        }
    }

    public RenderWareModelFile GetRenderWareModelFile(
        uint ownerAssetId,
        uint primaryModelId,
        AssetRenderer rendererA,
        HashSet<uint> visited)
    {
        if (rendererA == null)
            return null;

        bool ownsVisited = visited == null;
        visited ??= EntityRenderAdapterHelpers.RentMinfVisited();
        bool added = false;

        try
        {
            added = visited.Add(ownerAssetId);
            if (!added)
                return null;

            var modelAdapter = ResolvePrimary(rendererA, primaryModelId);
            return modelAdapter != null
                ? modelAdapter.GetRenderWareModelFile(rendererA, visited)
                : null;
        }
        finally
        {
            if (ownsVisited)
                EntityRenderAdapterHelpers.ReturnMinfVisited(visited);
            else if (added)
                visited.Remove(ownerAssetId);
        }
    }

    public bool SpecialBlendMode(
        uint ownerAssetId,
        uint primaryModelId,
        SharpRenderer renderer,
        HashSet<uint> visited)
    {
        bool ownsVisited = visited == null;
        visited ??= EntityRenderAdapterHelpers.RentMinfVisited();
        bool added = false;

        try
        {
            added = visited.Add(ownerAssetId);
            if (!added)
                return true;

            var modelAdapter = ResolvePrimary(renderer?.Assets, primaryModelId);
            return modelAdapter != null && modelAdapter.SpecialBlendMode(renderer, visited);
        }
        finally
        {
            if (ownsVisited)
                EntityRenderAdapterHelpers.ReturnMinfVisited(visited);
            else if (added)
                visited.Remove(ownerAssetId);
        }
    }

    public ulong GetDrawPasses<TSource>(
        uint ownerAssetId,
        SharpRenderer renderer,
        HashSet<uint> visited,
        TSource references,
        int referenceCount,
        Func<TSource, int, uint> getModelId)
    {
        if (references == null || referenceCount == 0)
            return 0;

        bool ownsVisited = visited == null;
        visited ??= EntityRenderAdapterHelpers.RentMinfVisited();
        bool added = false;

        try
        {
            added = visited.Add(ownerAssetId);
            if (!added)
                return 0;

            if ((renderer?.SceneState ?? SceneStateService.Default).DrawOnlyFirstMinf || referenceCount == 1)
                return ResolvePrimary(renderer?.Assets, getModelId(references, 0))?.GetDrawPasses(renderer, visited) ?? 0;

            ulong passes = 0;
            foreach (var modelAdapter in ResolveAll(renderer?.Assets, references, referenceCount, getModelId))
                passes |= modelAdapter?.GetDrawPasses(renderer, visited) ?? 0;
            return passes;
        }
        finally
        {
            if (ownsVisited)
                EntityRenderAdapterHelpers.ReturnMinfVisited(visited);
            else if (added)
                visited.Remove(ownerAssetId);
        }
    }

    public AssetMODL ResolveExportableModl(
        uint ownerAssetId,
        uint primaryModelId,
        AssetRenderer renderer,
        HashSet<uint> visited)
    {
        if (renderer == null)
            return null;

        bool ownsVisited = visited == null;
        visited ??= EntityRenderAdapterHelpers.RentMinfVisited();
        bool added = false;

        try
        {
            added = visited.Add(ownerAssetId);
            if (!added)
                return null;

            var referencedAdapter = ResolvePrimary(renderer, primaryModelId);
            return referencedAdapter?.ResolveExportableModl(renderer, visited);
        }
        finally
        {
            if (ownsVisited)
                EntityRenderAdapterHelpers.ReturnMinfVisited(visited);
            else if (added)
                visited.Remove(ownerAssetId);
        }
    }
}
