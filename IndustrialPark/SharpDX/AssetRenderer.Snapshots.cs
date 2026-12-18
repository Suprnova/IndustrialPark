using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.InteropServices;

namespace IndustrialPark;

public partial class AssetRenderer
{
    private sealed class DerivedSnapshotCache<TSource, TValue>(TSource[] source, TValue[] values)
    {
        public TSource[] Source { get; } = source;
        public TValue[] Values { get; } = values;
    }

    private IAssetRenderAdapter[] GetRenderAdaptersArray()
    {
        var snapshot = renderAdaptersSnapshot;
        if (snapshot != null)
            return snapshot;

        lock (renderAdapters)
        {
            snapshot = renderAdaptersSnapshot;
            if (snapshot != null)
                return snapshot;

            snapshot = renderAdapters.Count == 0
                ? Array.Empty<IAssetRenderAdapter>()
                : renderAdapters.Values.ToArray();
            renderAdaptersSnapshot = snapshot;
            return snapshot;
        }
    }

    private IAssetPickAdapter[] GetPickAdaptersArray()
    {
        var snapshot = pickAdaptersSnapshot;
        if (snapshot != null)
            return snapshot;

        lock (pickAdapters)
        {
            snapshot = pickAdaptersSnapshot;
            if (snapshot != null)
                return snapshot;

            snapshot = pickAdapters.Count == 0
                ? Array.Empty<IAssetPickAdapter>()
                : pickAdapters.Values.ToArray();
            pickAdaptersSnapshot = snapshot;
            return snapshot;
        }
    }

    private IRenderableAsset[] GetRenderableAssetsArray()
    {
        var adapters = GetRenderAdaptersArray();
        var cached = renderableAssetsCache;
        if (cached != null && ReferenceEquals(cached.Source, adapters))
            return cached.Values;

        lock (renderAdapters)
        {
            adapters = GetRenderAdaptersArray();
            cached = renderableAssetsCache;
            if (cached != null && ReferenceEquals(cached.Source, adapters))
                return cached.Values;

            IRenderableAsset[] projected;
            int count = 0;
            for (int i = 0; i < adapters.Length; i++)
            {
                if (adapters[i]?.TargetAsset is IRenderableAsset)
                    count++;
            }

            if (count == 0)
            {
                projected = Array.Empty<IRenderableAsset>();
            }
            else
            {
                projected = new IRenderableAsset[count];
                int index = 0;
                for (int i = 0; i < adapters.Length; i++)
                {
                    if (adapters[i]?.TargetAsset is IRenderableAsset renderable)
                        projected[index++] = renderable;
                }
            }

            renderableAssetsCache = new DerivedSnapshotCache<IAssetRenderAdapter, IRenderableAsset>(adapters, projected);
            RenderableAssetsSnapshotRebuilds++;
            return projected;
        }
    }

    private AssetJSP[] GetRenderableJSPsArray()
    {
        var adapters = GetJspRenderAdaptersArray();
        var cached = renderableJspsCache;
        if (cached != null && ReferenceEquals(cached.Source, adapters))
            return cached.Values;

        lock (renderableJSPs)
        {
            adapters = GetJspRenderAdaptersArray();
            cached = renderableJspsCache;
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

            renderableJspsCache = new DerivedSnapshotCache<JspRenderAdapter, AssetJSP>(adapters, projected);
            RenderableJSPsSnapshotRebuilds++;
            return projected;
        }
    }

    private JspRenderAdapter[] GetJspRenderAdaptersArray()
    {
        var snapshot = jspRenderAdaptersSnapshot;
        if (snapshot != null)
            return snapshot;

        lock (renderableJSPs)
        {
            snapshot = jspRenderAdaptersSnapshot;
            if (snapshot != null)
                return snapshot;

            if (renderableJSPs.Count == 0)
                snapshot = Array.Empty<JspRenderAdapter>();
            else
            {
                snapshot = new JspRenderAdapter[renderableJSPs.Count];
                int index = 0;
                for (var node = renderableJSPs.First; node != null; node = node.Next)
                    snapshot[index++] = GetOrCreateJspRenderAdapterForSnapshotLocked(node.Value);
            }
            jspRenderAdaptersSnapshot = snapshot;
            JspRenderAdaptersSnapshotRebuilds++;
            return snapshot;
        }
    }

    public ImmutableArray<IAssetRenderAdapter> GetRenderAdaptersSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetRenderAdaptersArray());

    public ImmutableArray<JspRenderAdapter> GetJspRenderAdaptersSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetJspRenderAdaptersArray());

    public ImmutableArray<IAssetPickAdapter> GetPickAdaptersSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetPickAdaptersArray());

    public ImmutableArray<IRenderableAsset> GetRenderableAssetsSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetRenderableAssetsArray());

    public ImmutableArray<AssetJSP> GetRenderableJSPsSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetRenderableJSPsArray());

    public List<IRenderableAsset> GetRenderableAssets() =>
        new List<IRenderableAsset>(GetRenderableAssetsArray());

    public List<AssetJSP> GetRenderableJSPs() =>
        new List<AssetJSP>(GetRenderableJSPsArray());
}
