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

    private AssetJSP[] GetRenderableJSPsArray() =>
        jspRegistry.GetRenderableJspsArray();

    private JspRenderAdapter[] GetJspRenderAdaptersArray() =>
        jspRegistry.GetAdaptersArray();

    public ImmutableArray<IAssetRenderAdapter> GetRenderAdaptersSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetRenderAdaptersArray());

    public ImmutableArray<JspRenderAdapter> GetJspRenderAdaptersSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetJspRenderAdaptersArray());

    public ImmutableArray<IAssetPickAdapter> GetPickAdaptersSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetPickAdaptersArray());

    public ImmutableArray<AssetJSP> GetRenderableJSPsSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetRenderableJSPsArray());

    public List<AssetJSP> GetRenderableJSPs() =>
        new List<AssetJSP>(GetRenderableJSPsArray());
}
