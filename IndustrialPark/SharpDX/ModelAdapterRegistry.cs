using IndustrialPark.Assets;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark;

internal interface IReadOnlyModelAdapterRegistry
{
    bool TryPeekModelAdapter(uint assetID, out IModelResourceAdapter adapter);
}

internal sealed class ModelAdapterRegistry : IReadOnlyModelAdapterRegistry
{
    private readonly struct AliasRegistration
    {
        public uint? AdapterAliasId { get; }
        public IModelResourceAdapter Adapter { get; }
        public uint? RenderingAliasId { get; }
        public IAssetWithModel RenderingAsset { get; }

        public AliasRegistration(
            uint? adapterAliasId,
            IModelResourceAdapter adapter,
            uint? renderingAliasId,
            IAssetWithModel renderingAsset)
        {
            AdapterAliasId = adapterAliasId;
            Adapter = adapter;
            RenderingAliasId = renderingAliasId;
            RenderingAsset = renderingAsset;
        }
    }

    private readonly GpuResourceRegistry _gpuResources;
    private readonly object _mutationLock = new();
    private readonly ConcurrentDictionary<uint, IModelResourceAdapter> _primaryAdapters = new();
    private readonly ConcurrentDictionary<uint, IModelResourceAdapter> _aliasAdapters = new();
    private readonly ConcurrentDictionary<uint, IAssetWithModel> _primaryRenderingDictionary = new();
    private readonly ConcurrentDictionary<uint, IAssetWithModel> _aliasRenderingDictionary = new();
    private readonly Dictionary<uint, AliasRegistration> _primaryRegisteredAliases = new();
    private int _version;
    private int _lookupCount;

    public int Version => Volatile.Read(ref _version);
    public int LookupCount => Volatile.Read(ref _lookupCount);
    public ICollection<IModelResourceAdapter> Values => _primaryAdapters.Values;
    public ConcurrentDictionary<uint, IAssetWithModel> RenderingDictionary => _primaryRenderingDictionary;

    public ModelAdapterRegistry(GpuResourceRegistry gpuResources)
    {
        _gpuResources = gpuResources ?? throw new ArgumentNullException(nameof(gpuResources));
    }

    public bool TryGetModelAdapter(uint assetID, out IModelResourceAdapter adapter)
    {
        Interlocked.Increment(ref _lookupCount);
        return TryPeekModelAdapter(assetID, out adapter);
    }

    public bool TryPeekModelAdapter(uint assetID, out IModelResourceAdapter adapter) =>
        _primaryAdapters.TryGetValue(assetID, out adapter) ||
        _aliasAdapters.TryGetValue(assetID, out adapter);

    public IModelResourceAdapter GetModelAdapter(uint assetID)
    {
        Interlocked.Increment(ref _lookupCount);
        return TryPeekModelAdapter(assetID, out var adapter) ? adapter : null;
    }

    public uint Add(IModelResourceAdapter modelAdapter, bool registerNameAlias = false)
    {
        if (modelAdapter == null)
            return 0u;

        uint primaryId = modelAdapter.AssetID;
        IModelResourceAdapter replacedPrimary = null;
        uint? newAdapterAliasId = null;

        lock (_mutationLock)
        {
            if (_primaryAdapters.TryGetValue(primaryId, out var existingPrimary) &&
                !ReferenceEquals(existingPrimary, modelAdapter))
            {
                replacedPrimary = existingPrimary;
            }

            _primaryAdapters[primaryId] = modelAdapter;

            if (registerNameAlias && modelAdapter.FileNameWithoutExtension != null)
            {
                uint candidateAliasId = new AssetID(modelAdapter.FileNameWithoutExtension);
                if (candidateAliasId != primaryId)
                {
                    newAdapterAliasId = candidateAliasId;
                    _aliasAdapters[candidateAliasId] = modelAdapter;
                }
            }

            uint? newRenderingAliasId = null;
            IAssetWithModel withModel = modelAdapter.TargetAsset as IAssetWithModel;

            if (replacedPrimary != null &&
                replacedPrimary.TargetAsset is IAssetWithModel replacedWithModel &&
                (withModel == null || replacedWithModel.assetID != withModel.assetID))
            {
                _primaryRenderingDictionary.TryRemove(
                    new KeyValuePair<uint, IAssetWithModel>(replacedWithModel.assetID, replacedWithModel));
            }

            if (withModel != null)
            {
                _primaryRenderingDictionary[withModel.assetID] = withModel;
                if (registerNameAlias && withModel.fileNameWithoutExtension != null)
                {
                    uint candidateRenderingAliasId = new AssetID(withModel.fileNameWithoutExtension);
                    if (candidateRenderingAliasId != withModel.assetID)
                    {
                        newRenderingAliasId = candidateRenderingAliasId;
                        _aliasRenderingDictionary[candidateRenderingAliasId] = withModel;
                    }
                }
            }

            if (_primaryRegisteredAliases.TryGetValue(primaryId, out var previousAlias))
            {
                if (previousAlias.AdapterAliasId.HasValue &&
                    previousAlias.AdapterAliasId != newAdapterAliasId)
                {
                    _aliasAdapters.TryRemove(
                        new KeyValuePair<uint, IModelResourceAdapter>(previousAlias.AdapterAliasId.Value, previousAlias.Adapter));
                }

                if (previousAlias.RenderingAliasId.HasValue &&
                    previousAlias.RenderingAsset != null &&
                    previousAlias.RenderingAliasId != newRenderingAliasId)
                {
                    _aliasRenderingDictionary.TryRemove(
                        new KeyValuePair<uint, IAssetWithModel>(previousAlias.RenderingAliasId.Value, previousAlias.RenderingAsset));
                }
            }

            if (newAdapterAliasId.HasValue || (newRenderingAliasId.HasValue && withModel != null))
            {
                _primaryRegisteredAliases[primaryId] = new AliasRegistration(
                    newAdapterAliasId,
                    modelAdapter,
                    newRenderingAliasId,
                    withModel);
            }
            else
            {
                _primaryRegisteredAliases.Remove(primaryId);
            }

            Interlocked.Increment(ref _version);
        }

        if (replacedPrimary is IGpuResourceOwner replacedPrimaryGpuOwner)
            replacedPrimaryGpuOwner.ReleaseGpuResources();

        if (modelAdapter is ITrackedGpuResourceOwner trackedGpuOwner)
            trackedGpuOwner.TrackCurrentGpuResourceIfUnset(_gpuResources);

        return newAdapterAliasId ?? 0u;
    }

    public void Remove(IModelResourceAdapter modelAdapter)
    {
        if (modelAdapter == null)
            return;

        bool removedPrimary;
        lock (_mutationLock)
        {
            removedPrimary = _primaryAdapters.TryRemove(
                new KeyValuePair<uint, IModelResourceAdapter>(modelAdapter.AssetID, modelAdapter));

            if (removedPrimary)
            {
                EvictTrackedAliasLocked(modelAdapter.AssetID);

                if (modelAdapter.TargetAsset is IAssetWithModel withModel)
                {
                    _primaryRenderingDictionary.TryRemove(
                        new KeyValuePair<uint, IAssetWithModel>(withModel.assetID, withModel));
                }

                Interlocked.Increment(ref _version);
            }
        }

        if (removedPrimary && modelAdapter is IGpuResourceOwner gpuOwner)
            gpuOwner.ReleaseGpuResources();
    }

    public void Remove(IAssetWithModel withModel)
    {
        if (withModel == null)
            return;

        IModelResourceAdapter removedPrimary = null;
        lock (_mutationLock)
        {
            if (_primaryAdapters.TryGetValue(withModel.assetID, out var currentPrimary) &&
                ReferenceEquals(currentPrimary.TargetAsset, withModel) &&
                _primaryAdapters.TryRemove(new KeyValuePair<uint, IModelResourceAdapter>(withModel.assetID, currentPrimary)))
            {
                removedPrimary = currentPrimary;
                EvictTrackedAliasLocked(withModel.assetID);
            }

            bool removedRendering = _primaryRenderingDictionary.TryRemove(
                new KeyValuePair<uint, IAssetWithModel>(withModel.assetID, withModel));

            if (removedPrimary != null || removedRendering)
                Interlocked.Increment(ref _version);
        }

        if (removedPrimary is IGpuResourceOwner removedPrimaryGpuOwner)
            removedPrimaryGpuOwner.ReleaseGpuResources();
    }

    private void EvictTrackedAliasLocked(uint primaryId)
    {
        if (!_primaryRegisteredAliases.Remove(primaryId, out var previousAlias))
            return;

        if (previousAlias.AdapterAliasId.HasValue)
        {
            _aliasAdapters.TryRemove(
                new KeyValuePair<uint, IModelResourceAdapter>(previousAlias.AdapterAliasId.Value, previousAlias.Adapter));
        }

        if (previousAlias.RenderingAliasId.HasValue && previousAlias.RenderingAsset != null)
        {
            _aliasRenderingDictionary.TryRemove(
                new KeyValuePair<uint, IAssetWithModel>(previousAlias.RenderingAliasId.Value, previousAlias.RenderingAsset));
        }
    }

    public IAssetWithModel GetFromRenderingDictionary(uint assetID) =>
        _primaryRenderingDictionary.TryGetValue(assetID, out IAssetWithModel value) ||
        _aliasRenderingDictionary.TryGetValue(assetID, out value)
            ? value
            : null;

    public RenderWareModelFile GetModelFromRenderingDictionary(uint assetID, AssetRenderer renderer, HashSet<uint> visited)
    {
        if (visited != null && visited.Contains(assetID))
            return null;

        if (TryPeekModelAdapter(assetID, out IModelResourceAdapter adapter))
            return adapter.GetRenderWareModelFile(renderer, visited);

        IAssetWithModel value = GetFromRenderingDictionary(assetID);
        return value != null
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
            if (TryPeekModelAdapter(pair.Key, out var modelAdapter))
                modelAdapter.SetPipeline(pair.Value);
    }

    public void ResetModelBlendModes(IEnumerable<uint> assetIDs)
    {
        if (assetIDs == null)
            return;

        foreach (uint assetID in assetIDs)
            if (TryPeekModelAdapter(assetID, out var modelAdapter))
                modelAdapter.ResetPipeline();
    }
}
