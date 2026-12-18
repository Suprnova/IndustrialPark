using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.InteropServices;

namespace IndustrialPark;

public partial class AssetRenderer
{
    private IAssetRenderAdapter[] GetRenderAdaptersArray()
    {
        if (renderAdaptersDirty)
        {
            lock (renderAdapters)
            {
                if (renderAdaptersDirty)
                {
                    renderAdaptersSnapshot = renderAdapters.Count == 0
                        ? Array.Empty<IAssetRenderAdapter>()
                        : renderAdapters.Values.ToArray();
                    renderAdaptersDirty = false;
                }
            }
        }
        return renderAdaptersSnapshot;
    }

    private IAssetPickAdapter[] GetPickAdaptersArray()
    {
        if (pickAdaptersDirty)
        {
            lock (pickAdapters)
            {
                if (pickAdaptersDirty)
                {
                    pickAdaptersSnapshot = pickAdapters.Count == 0
                        ? Array.Empty<IAssetPickAdapter>()
                        : pickAdapters.Values.ToArray();
                    pickAdaptersDirty = false;
                }
            }
        }
        return pickAdaptersSnapshot;
    }

    private IRenderableAsset[] GetRenderableAssetsArray()
    {
        if (renderableAssetsDirty)
        {
            lock (renderableAssets)
            {
                if (renderableAssetsDirty)
                {
                    renderableAssetsSnapshot = renderableAssets.Count == 0
                        ? Array.Empty<IRenderableAsset>()
                        : renderableAssets.ToArray();
                    renderableAssetsDirty = false;
                    RenderableAssetsSnapshotRebuilds++;
                }
            }
        }
        return renderableAssetsSnapshot;
    }

    private AssetJSP[] GetRenderableJSPsArray()
    {
        if (renderableJSPsDirty)
        {
            lock (renderableJSPs)
            {
                if (renderableJSPsDirty)
                {
                    if (renderableJSPs.Count == 0)
                        renderableJSPsSnapshot = Array.Empty<AssetJSP>();
                    else
                    {
                        var snapshot = new AssetJSP[renderableJSPs.Count];
                        renderableJSPs.CopyTo(snapshot, 0);
                        renderableJSPsSnapshot = snapshot;
                    }
                    renderableJSPsDirty = false;
                    RenderableJSPsSnapshotRebuilds++;
                }
            }
        }
        return renderableJSPsSnapshot;
    }

    private JspRenderAdapter[] GetJspRenderAdaptersArray()
    {
        if (jspRenderAdaptersDirty)
        {
            lock (renderableJSPs)
            {
                if (jspRenderAdaptersDirty)
                {
                    if (renderableJSPs.Count == 0)
                        jspRenderAdaptersSnapshot = Array.Empty<JspRenderAdapter>();
                    else
                    {
                        var snapshot = new JspRenderAdapter[renderableJSPs.Count];
                        int index = 0;
                        for (var node = renderableJSPs.First; node != null; node = node.Next)
                            snapshot[index++] = GetOrCreateJspRenderAdapterForSnapshotLocked(node.Value);
                        jspRenderAdaptersSnapshot = snapshot;
                    }
                    jspRenderAdaptersDirty = false;
                    JspRenderAdaptersSnapshotRebuilds++;
                }
            }
        }
        return jspRenderAdaptersSnapshot;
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
