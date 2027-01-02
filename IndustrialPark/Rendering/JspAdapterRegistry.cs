using IndustrialPark.Assets;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark.Rendering;

internal sealed class JspAdapterRegistry
{
    private sealed class DerivedSnapshotCache(JspRenderAdapter[] source, AssetJSP[] values)
    {
        public JspRenderAdapter[] Source { get; } = source;
        public AssetJSP[] Values { get; } = values;
    }

    private readonly GpuResourceRegistry _gpuResources;
    private readonly Action _onVersionChanged;
    private readonly ConcurrentDictionary<uint, JspRenderAdapter> _jspRenderAdapters = new();
    private readonly LinkedList<AssetJSP> _renderableJSPs = new();
    private readonly Dictionary<AssetJSP, LinkedListNode<AssetJSP>> _renderableJspNodes = new();
    private volatile JspRenderAdapter[] _jspRenderAdaptersSnapshot;
    private volatile DerivedSnapshotCache _renderableJspsCache;
    private int _lookupCount;

    public int LookupCount => Volatile.Read(ref _lookupCount);
    public int RenderableJspsSnapshotRebuilds { get; private set; }
    public int AdaptersSnapshotRebuilds { get; private set; }

    public JspAdapterRegistry(GpuResourceRegistry gpuResources, Action onVersionChanged = null)
    {
        _gpuResources = gpuResources ?? throw new ArgumentNullException(nameof(gpuResources));
        _onVersionChanged = onVersionChanged;
        _jspRenderAdaptersSnapshot = Array.Empty<JspRenderAdapter>();
        _renderableJspsCache = new DerivedSnapshotCache(_jspRenderAdaptersSnapshot, Array.Empty<AssetJSP>());
    }

    public bool TryGetAdapter(uint assetId, out JspRenderAdapter adapter) =>
        _jspRenderAdapters.TryGetValue(assetId, out adapter);

    public JspRenderAdapter GetOrCreateAdapter(AssetJSP jsp)
    {
        if (jsp == null)
            return null;

        Interlocked.Increment(ref _lookupCount);
        if (_jspRenderAdapters.TryGetValue(jsp.assetID, out var adapter))
            return adapter;

        var created = new JspRenderAdapter(jsp, _gpuResources);
        if (_jspRenderAdapters.TryAdd(jsp.assetID, created))
        {
            created.TrackCurrentModelIfUnset(_gpuResources);
            lock (_renderableJSPs)
            {
                _jspRenderAdaptersSnapshot = null;
                _renderableJspsCache = null;
            }
            _onVersionChanged?.Invoke();
            return created;
        }

        return _jspRenderAdapters.TryGetValue(jsp.assetID, out adapter) ? adapter : created;
    }

    public void Add(AssetJSP jsp, JspRenderAdapter adapter)
    {
        if (jsp == null || adapter == null)
            return;

        JspRenderAdapter replaced = null;
        _jspRenderAdapters.AddOrUpdate(
            jsp.assetID,
            _ =>
            {
                replaced = null;
                return adapter;
            },
            (_, existing) =>
            {
                replaced = ReferenceEquals(existing, adapter) ? null : existing;
                return adapter;
            });
        _onVersionChanged?.Invoke();

        var replacedJsp = replaced?.JspAsset;
        lock (_renderableJSPs)
        {
            if (replacedJsp != null &&
                !ReferenceEquals(replacedJsp, jsp) &&
                _renderableJspNodes.Remove(replacedJsp, out LinkedListNode<AssetJSP> replacedNode))
            {
                _renderableJSPs.Remove(replacedNode);
            }

            if (_renderableJspNodes.TryGetValue(jsp, out LinkedListNode<AssetJSP> existingNode))
                _renderableJSPs.Remove(existingNode);
            _renderableJspNodes[jsp] = _renderableJSPs.AddFirst(jsp);
            _jspRenderAdaptersSnapshot = null;
            _renderableJspsCache = null;
        }

        replaced?.ReleaseOwnedGpuResources();
        adapter.TrackCurrentModelIfUnset(_gpuResources);
    }

    public void Remove(AssetJSP jsp)
    {
        if (jsp == null)
            return;

        JspRenderAdapter removedJspAdapter = null;
        if (_jspRenderAdapters.TryGetValue(jsp.assetID, out var currentAdapter) &&
            ReferenceEquals(currentAdapter.JspAsset, jsp) &&
            _jspRenderAdapters.TryRemove(new KeyValuePair<uint, JspRenderAdapter>(jsp.assetID, currentAdapter)))
        {
            removedJspAdapter = currentAdapter;
            _onVersionChanged?.Invoke();
        }

        lock (_renderableJSPs)
        {
            if (_renderableJspNodes.Remove(jsp, out LinkedListNode<AssetJSP> existingNode))
            {
                _renderableJSPs.Remove(existingNode);
                _jspRenderAdaptersSnapshot = null;
                _renderableJspsCache = null;
            }
            else if (removedJspAdapter != null)
            {
                _jspRenderAdaptersSnapshot = null;
                _renderableJspsCache = null;
            }
        }

        removedJspAdapter?.ReleaseOwnedGpuResources();
    }

    public JspRenderAdapter[] GetAdaptersArray()
    {
        var snapshot = _jspRenderAdaptersSnapshot;
        if (snapshot != null)
            return snapshot;

        lock (_renderableJSPs)
        {
            snapshot = _jspRenderAdaptersSnapshot;
            if (snapshot != null)
                return snapshot;

            if (_renderableJSPs.Count == 0)
            {
                snapshot = Array.Empty<JspRenderAdapter>();
            }
            else
            {
                snapshot = new JspRenderAdapter[_renderableJSPs.Count];
                int index = 0;
                for (var node = _renderableJSPs.First; node != null; node = node.Next)
                    snapshot[index++] = GetOrCreateAdapterForSnapshotLocked(node.Value);
            }

            _jspRenderAdaptersSnapshot = snapshot;
            AdaptersSnapshotRebuilds++;
            return snapshot;
        }
    }

    public AssetJSP[] GetRenderableJspsArray()
    {
        var adapters = GetAdaptersArray();
        var cached = _renderableJspsCache;
        if (cached != null && ReferenceEquals(cached.Source, adapters))
            return cached.Values;

        lock (_renderableJSPs)
        {
            adapters = GetAdaptersArray();
            cached = _renderableJspsCache;
            if (cached != null && ReferenceEquals(cached.Source, adapters))
                return cached.Values;

            AssetJSP[] projected;
            if (adapters.Length == 0)
            {
                projected = Array.Empty<AssetJSP>();
            }
            else
            {
                projected = new AssetJSP[adapters.Length];
                for (int i = 0; i < adapters.Length; i++)
                    projected[i] = adapters[i].JspAsset;
            }

            _renderableJspsCache = new DerivedSnapshotCache(adapters, projected);
            RenderableJspsSnapshotRebuilds++;
            return projected;
        }
    }

    private JspRenderAdapter GetOrCreateAdapterForSnapshotLocked(AssetJSP jsp)
    {
        if (_jspRenderAdapters.TryGetValue(jsp.assetID, out var adapter))
            return adapter;

        var created = new JspRenderAdapter(jsp, _gpuResources);
        if (_jspRenderAdapters.TryAdd(jsp.assetID, created))
        {
            created.TrackCurrentModelIfUnset(_gpuResources);
            _onVersionChanged?.Invoke();
            return created;
        }

        return _jspRenderAdapters.TryGetValue(jsp.assetID, out adapter) ? adapter : created;
    }
}
