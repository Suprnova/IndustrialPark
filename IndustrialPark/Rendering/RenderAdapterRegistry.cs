using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace IndustrialPark.Rendering;

internal sealed class RenderAdapterRegistry
{
    private readonly GpuResourceRegistry _gpuResources;
    private readonly Dictionary<uint, IAssetRenderAdapter> _renderAdapters = new();
    private readonly Dictionary<uint, IAssetPickAdapter> _pickAdapters = new();
    private readonly RenderAdapterModelIndex _modelIndex = new();
    private volatile IAssetRenderAdapter[] _renderAdaptersSnapshot;
    private volatile IAssetPickAdapter[] _pickAdaptersSnapshot;
    private int _version;
    private int _lookupCount;

    public int Version => Volatile.Read(ref _version);
    public int LookupCount => Volatile.Read(ref _lookupCount);

    public RenderAdapterRegistry(GpuResourceRegistry gpuResources)
    {
        _gpuResources = gpuResources ?? throw new ArgumentNullException(nameof(gpuResources));
        _renderAdaptersSnapshot = Array.Empty<IAssetRenderAdapter>();
        _pickAdaptersSnapshot = Array.Empty<IAssetPickAdapter>();
    }

    public void IncrementVersion() =>
        Interlocked.Increment(ref _version);

    public void Add(IAssetRenderAdapter adapter, IAssetPickAdapter pickAdapter = null, AssetRenderer renderer = null)
    {
        if (adapter == null)
            return;

        IAssetRenderAdapter replaced = null;
        lock (_renderAdapters)
        {
            if (_renderAdapters.TryGetValue(adapter.AssetID, out var existing) && !ReferenceEquals(existing, adapter))
                replaced = existing;
            _renderAdapters[adapter.AssetID] = adapter;
            _modelIndex.Update(adapter.AssetID, adapter, renderer);
            _renderAdaptersSnapshot = null;
            Interlocked.Increment(ref _version);
        }

        lock (_pickAdapters)
        {
            if (pickAdapter != null)
            {
                _pickAdapters[pickAdapter.AssetID] = pickAdapter;
                _pickAdaptersSnapshot = null;
            }
            else if (_pickAdapters.Remove(adapter.AssetID))
            {
                _pickAdaptersSnapshot = null;
            }
        }

        ReleaseAdapterGpuResources(replaced);

        if (adapter is ITrackedGpuResourceOwner trackedGpuOwner)
            trackedGpuOwner.TrackCurrentGpuResourceIfUnset(_gpuResources);
    }

    public void Remove(uint assetID)
    {
        IAssetRenderAdapter removed = null;
        lock (_renderAdapters)
        {
            if (_renderAdapters.Remove(assetID, out removed))
            {
                _modelIndex.Remove(assetID);
                _renderAdaptersSnapshot = null;
                Interlocked.Increment(ref _version);
            }
        }

        lock (_pickAdapters)
        {
            if (_pickAdapters.Remove(assetID))
                _pickAdaptersSnapshot = null;
        }

        ReleaseAdapterGpuResources(removed);
    }

    public void Remove(IAssetRenderAdapter adapter)
    {
        if (adapter == null)
            return;

        IAssetRenderAdapter removed = null;
        lock (_renderAdapters)
        {
            if (_renderAdapters.TryGetValue(adapter.AssetID, out var current) && ReferenceEquals(current, adapter))
            {
                _renderAdapters.Remove(adapter.AssetID);
                _modelIndex.Remove(adapter.AssetID);
                removed = current;
                _renderAdaptersSnapshot = null;
                Interlocked.Increment(ref _version);
            }
        }

        if (removed == null)
            return;

        lock (_pickAdapters)
        {
            if (_pickAdapters.Remove(adapter.AssetID))
                _pickAdaptersSnapshot = null;
        }

        ReleaseAdapterGpuResources(removed);
    }

    public bool TryGetRenderAdapter(uint assetID, out IAssetRenderAdapter adapter)
    {
        lock (_renderAdapters)
        {
            Interlocked.Increment(ref _lookupCount);
            return _renderAdapters.TryGetValue(assetID, out adapter);
        }
    }

    public bool TryGetPickAdapter(uint assetID, out IAssetPickAdapter adapter)
    {
        lock (_pickAdapters)
            return _pickAdapters.TryGetValue(assetID, out adapter);
    }

    public IAssetRenderAdapter[] GetRenderAdaptersArray()
    {
        var snapshot = _renderAdaptersSnapshot;
        if (snapshot != null)
            return snapshot;

        lock (_renderAdapters)
        {
            snapshot = _renderAdaptersSnapshot;
            if (snapshot != null)
                return snapshot;

            snapshot = _renderAdapters.Count == 0
                ? Array.Empty<IAssetRenderAdapter>()
                : _renderAdapters.Values.ToArray();
            _renderAdaptersSnapshot = snapshot;
            return snapshot;
        }
    }

    public IAssetPickAdapter[] GetPickAdaptersArray()
    {
        var snapshot = _pickAdaptersSnapshot;
        if (snapshot != null)
            return snapshot;

        lock (_pickAdapters)
        {
            snapshot = _pickAdaptersSnapshot;
            if (snapshot != null)
                return snapshot;

            snapshot = _pickAdapters.Count == 0
                ? Array.Empty<IAssetPickAdapter>()
                : _pickAdapters.Values.ToArray();
            _pickAdaptersSnapshot = snapshot;
            return snapshot;
        }
    }

    public void RefreshModelIndex(IAssetRenderAdapter adapter, AssetRenderer renderer = null)
    {
        if (adapter == null)
            return;

        lock (_renderAdapters)
        {
            if (_renderAdapters.TryGetValue(adapter.AssetID, out var current) && ReferenceEquals(current, adapter))
                _modelIndex.Update(adapter.AssetID, adapter, renderer);
        }
    }

    public int RentDependentAdapters(uint modelId, uint aliasId, out IAssetRenderAdapter[] rentedAdapters)
    {
        lock (_renderAdapters)
            return _modelIndex.RentDependentAdapters(modelId, aliasId, _renderAdapters, out rentedAdapters);
    }

    private static void ReleaseAdapterGpuResources(IAssetRenderAdapter adapter)
    {
        if (adapter is ITrackedGpuResourceOwner trackedOwner)
            trackedOwner.ReleaseOwnedGpuResources();
        else if (adapter is IGpuResourceOwner gpuOwner)
            gpuOwner.ReleaseGpuResources();
    }
}
