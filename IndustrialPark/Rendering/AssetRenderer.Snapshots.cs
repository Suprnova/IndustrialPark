using IndustrialPark.Assets;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace IndustrialPark.Rendering;

public partial class AssetRenderer
{
    private IAssetRenderAdapter[] GetRenderAdaptersArray() =>
        renderRegistry.GetRenderAdaptersArray();

    private IAssetPickAdapter[] GetPickAdaptersArray() =>
        renderRegistry.GetPickAdaptersArray();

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
