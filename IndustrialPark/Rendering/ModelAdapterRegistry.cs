using IndustrialPark.Assets;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark.Rendering;

internal interface IReadOnlyModelAdapterRegistry
{
    bool TryPeekModelAdapter(uint assetID, out IModelResourceAdapter adapter);
}

internal sealed class ModelAdapterRegistry : IReadOnlyModelAdapterRegistry
{
    private readonly struct AliasRegistration
    {
        public uint AdapterAliasId { get; }
        public IModelResourceAdapter Adapter { get; }

        public AliasRegistration(
            uint adapterAliasId,
            IModelResourceAdapter adapter)
        {
            AdapterAliasId = adapterAliasId;
            Adapter = adapter;
        }
    }

    private readonly GpuResourceRegistry _gpuResources;
    private readonly object _mutationLock = new();
    private readonly ConcurrentDictionary<uint, IModelResourceAdapter> _primaryAdapters = new();
    private readonly ConcurrentDictionary<uint, IModelResourceAdapter> _aliasAdapters = new();
    private readonly Dictionary<uint, AliasRegistration> _primaryRegisteredAliases = new();
    private int _version;
    private int _lookupCount;

    public int Version => Volatile.Read(ref _version);
    public int LookupCount => Volatile.Read(ref _lookupCount);
    public ICollection<IModelResourceAdapter> Values => _primaryAdapters.Values;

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

            if (_primaryRegisteredAliases.TryGetValue(primaryId, out var previousAlias) &&
                previousAlias.AdapterAliasId != newAdapterAliasId)
            {
                _aliasAdapters.TryRemove(
                    new KeyValuePair<uint, IModelResourceAdapter>(previousAlias.AdapterAliasId, previousAlias.Adapter));
            }

            if (newAdapterAliasId.HasValue)
            {
                _primaryRegisteredAliases[primaryId] = new AliasRegistration(
                    newAdapterAliasId.Value,
                    modelAdapter);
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
                Interlocked.Increment(ref _version);
            }
        }

        if (removedPrimary && modelAdapter is IGpuResourceOwner gpuOwner)
            gpuOwner.ReleaseGpuResources();
    }

    private void EvictTrackedAliasLocked(uint primaryId)
    {
        if (!_primaryRegisteredAliases.Remove(primaryId, out var previousAlias))
            return;

        _aliasAdapters.TryRemove(
            new KeyValuePair<uint, IModelResourceAdapter>(previousAlias.AdapterAliasId, previousAlias.Adapter));
    }

    public RenderWareModelFile GetModelFromRenderingDictionary(uint assetID, AssetRenderer renderer, HashSet<uint> visited)
    {
        if (visited != null && visited.Contains(assetID))
            return null;

        return TryPeekModelAdapter(assetID, out IModelResourceAdapter adapter)
            ? adapter.GetRenderWareModelFile(renderer, visited)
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
