using IndustrialPark.Assets;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark;

internal sealed class ModelAdapterRegistry
{
    private readonly GpuResourceRegistry _gpuResources;
    private readonly ConcurrentDictionary<uint, IModelResourceAdapter> _modelAdapters = new();
    private readonly ConcurrentDictionary<uint, IAssetWithModel> _renderingDictionary = new();
    private int _version;
    private int _lookupCount;

    public int Version => Volatile.Read(ref _version);
    public int LookupCount => Volatile.Read(ref _lookupCount);
    public ICollection<IModelResourceAdapter> Values => _modelAdapters.Values;
    public ConcurrentDictionary<uint, IModelResourceAdapter> Adapters => _modelAdapters;
    public ConcurrentDictionary<uint, IAssetWithModel> RenderingDictionary => _renderingDictionary;

    public ModelAdapterRegistry(GpuResourceRegistry gpuResources)
    {
        _gpuResources = gpuResources ?? throw new ArgumentNullException(nameof(gpuResources));
    }

    public bool TryGetModelAdapter(uint assetID, out IModelResourceAdapter adapter)
    {
        Interlocked.Increment(ref _lookupCount);
        return _modelAdapters.TryGetValue(assetID, out adapter);
    }

    public bool TryPeekModelAdapter(uint assetID, out IModelResourceAdapter adapter) =>
        _modelAdapters.TryGetValue(assetID, out adapter);

    public IModelResourceAdapter GetModelAdapter(uint assetID)
    {
        Interlocked.Increment(ref _lookupCount);
        return _modelAdapters.TryGetValue(assetID, out var adapter) ? adapter : null;
    }

    public uint Add(IModelResourceAdapter modelAdapter, bool registerNameAlias = false)
    {
        if (modelAdapter == null)
            return 0u;

        IModelResourceAdapter replacedPrimary = null;
        _modelAdapters.AddOrUpdate(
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
                _modelAdapters.AddOrUpdate(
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
        Interlocked.Increment(ref _version);

        if (modelAdapter.TargetAsset is IAssetWithModel withModel)
        {
            _renderingDictionary[withModel.assetID] = withModel;
            if (registerNameAlias && withModel.fileNameWithoutExtension != null)
                _renderingDictionary[new AssetID(withModel.fileNameWithoutExtension)] = withModel;
        }

        if (replacedPrimary is IGpuResourceOwner replacedPrimaryGpuOwner)
            replacedPrimaryGpuOwner.ReleaseGpuResources();
        if (replacedAlias is IGpuResourceOwner replacedAliasGpuOwner)
            replacedAliasGpuOwner.ReleaseGpuResources();

        if (modelAdapter is ITrackedGpuResourceOwner trackedGpuOwner)
            trackedGpuOwner.TrackCurrentGpuResourceIfUnset(_gpuResources);

        return hasDistinctAlias ? aliasId : 0u;
    }

    public void Remove(IModelResourceAdapter modelAdapter)
    {
        if (modelAdapter == null)
            return;

        bool removedPrimary = _modelAdapters.TryRemove(
            new KeyValuePair<uint, IModelResourceAdapter>(modelAdapter.AssetID, modelAdapter));
        bool removedAlias = false;
        uint aliasId = 0;
        if (modelAdapter.FileNameWithoutExtension != null)
        {
            aliasId = new AssetID(modelAdapter.FileNameWithoutExtension);
            if (aliasId != modelAdapter.AssetID)
            {
                removedAlias = _modelAdapters.TryRemove(
                    new KeyValuePair<uint, IModelResourceAdapter>(aliasId, modelAdapter));
            }
        }

        if (removedPrimary || removedAlias)
            Interlocked.Increment(ref _version);

        if (modelAdapter.TargetAsset is IAssetWithModel withModel)
        {
            if (removedPrimary)
                _renderingDictionary.TryRemove(new KeyValuePair<uint, IAssetWithModel>(modelAdapter.AssetID, withModel));
            if (removedAlias)
                _renderingDictionary.TryRemove(new KeyValuePair<uint, IAssetWithModel>(aliasId, withModel));
        }

        if ((removedPrimary || removedAlias) && modelAdapter is IGpuResourceOwner gpuOwner)
            gpuOwner.ReleaseGpuResources();
    }

    public void Remove(IAssetWithModel withModel)
    {
        if (withModel == null)
            return;

        IModelResourceAdapter removedPrimary = null;
        if (_modelAdapters.TryGetValue(withModel.assetID, out var currentPrimary) &&
            ReferenceEquals(currentPrimary.TargetAsset, withModel) &&
            _modelAdapters.TryRemove(new KeyValuePair<uint, IModelResourceAdapter>(withModel.assetID, currentPrimary)))
        {
            removedPrimary = currentPrimary;
        }
        _renderingDictionary.TryRemove(new KeyValuePair<uint, IAssetWithModel>(withModel.assetID, withModel));

        IModelResourceAdapter removedAlias = null;
        if (withModel.fileNameWithoutExtension != null)
        {
            uint alias = new AssetID(withModel.fileNameWithoutExtension);
            if (alias != withModel.assetID)
            {
                if (_modelAdapters.TryGetValue(alias, out var currentAlias) &&
                    ReferenceEquals(currentAlias.TargetAsset, withModel) &&
                    _modelAdapters.TryRemove(new KeyValuePair<uint, IModelResourceAdapter>(alias, currentAlias)))
                {
                    removedAlias = currentAlias;
                }
                _renderingDictionary.TryRemove(new KeyValuePair<uint, IAssetWithModel>(alias, withModel));
            }
        }

        if (removedPrimary != null || removedAlias != null)
            Interlocked.Increment(ref _version);

        if (removedPrimary is IGpuResourceOwner removedPrimaryGpuOwner)
            removedPrimaryGpuOwner.ReleaseGpuResources();
        if (removedAlias is IGpuResourceOwner removedAliasGpuOwner && !ReferenceEquals(removedAlias, removedPrimary))
            removedAliasGpuOwner.ReleaseGpuResources();
    }

    public IAssetWithModel GetFromRenderingDictionary(uint assetID) =>
        _renderingDictionary.TryGetValue(assetID, out IAssetWithModel value) ? value : null;

    public RenderWareModelFile GetModelFromRenderingDictionary(uint assetID, AssetRenderer renderer, HashSet<uint> visited)
    {
        if (visited != null && visited.Contains(assetID))
            return null;

        if (_modelAdapters.TryGetValue(assetID, out IModelResourceAdapter adapter))
            return adapter.GetRenderWareModelFile(renderer, visited);

        return _renderingDictionary.TryGetValue(assetID, out IAssetWithModel value)
            ? value.GetRenderWareModelFile(renderer)
            : null;
    }

    public void ApplyPiptDiff(PiptStateDiff diff)
    {
        if (diff.ResetModelIds.Count > 0)
            ResetModelBlendModes(diff.ResetModelIds);
        if (diff.ApplyModelEntries.Count > 0)
            UpdateModelBlendModes(diff.ApplyModelEntries);
    }

    public void UpdateModelBlendModes(IReadOnlyDictionary<uint, List<PipeInfo>> blendModes)
    {
        if (blendModes == null)
            return;

        foreach (var pair in blendModes)
            if (_modelAdapters.TryGetValue(pair.Key, out var modelAdapter))
                modelAdapter.SetPipeline(pair.Value);
    }

    public void ResetModelBlendModes(IEnumerable<uint> assetIDs)
    {
        if (assetIDs == null)
            return;

        foreach (uint assetID in assetIDs)
            if (_modelAdapters.TryGetValue(assetID, out var modelAdapter))
                modelAdapter.ResetPipeline();
    }
}
