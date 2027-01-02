using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Linq;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialPark;

public interface ISceneDescriptor
{
    uint AssetID { get; }
    void OnAdded(AssetRenderer renderer, Archive archive);
    void OnRemoved(AssetRenderer renderer, bool isDisposing);
}

internal sealed class FogSceneDescriptor : ISceneDescriptor
{
    private readonly AssetFOG fog;

    public FogSceneDescriptor(AssetFOG fog)
    {
        this.fog = fog ?? throw new ArgumentNullException(nameof(fog));
    }

    public uint AssetID => fog.assetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        if (fog.Links.Any(l => l.EventSendBFBB == BFBBEvent.On))
            renderer.AddToRenderableFOGs(SceneFogState.FromLegacy(fog));
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        renderer.RemoveFromRenderableFOGs(fog.assetID);
    }
}

internal sealed class LkitSceneDescriptor : ISceneDescriptor
{
    private readonly AssetLKIT lkit;

    public LkitSceneDescriptor(AssetLKIT lkit)
    {
        this.lkit = lkit ?? throw new ArgumentNullException(nameof(lkit));
    }

    public uint AssetID => lkit.assetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        renderer.AddToRenderableLightKits(lkit);
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        renderer.RemoveFromRenderableLightKits(lkit);
    }
}

internal sealed class JspInfoSceneDescriptor : ISceneDescriptor
{
    private readonly AssetJSP_INFO jspInfo;

    public JspInfoSceneDescriptor(AssetJSP_INFO jspInfo)
    {
        this.jspInfo = jspInfo ?? throw new ArgumentNullException(nameof(jspInfo));
    }

    public uint AssetID => jspInfo.assetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        renderer.RemoveFromJspNodeInfos(jspInfo.assetID);
    }
}

public static class SceneDescriptorFactory
{
    public static ISceneDescriptor Create(Asset asset) =>
        asset switch
        {
            AssetFOG fog => new FogSceneDescriptor(fog),
            AssetLKIT lkit => new LkitSceneDescriptor(lkit),
            AssetJSP_INFO jspInfo => new JspInfoSceneDescriptor(jspInfo),
            _ => null
        };

    public static ISceneDescriptor Create(AssetHost host)
    {
        if (host == null)
            return null;

        if (!host.IsEvilHopBacked)
            return Create(host.LegacyAsset);

        return host.EvilHopAsset switch
        {
            PipeInfoTableAsset pipt => new EvilHopPiptSceneDescriptor(host, pipt),
            EnvironmentAsset env => new EvilHopEnvSceneDescriptor(host, env),
            FogAsset fog => new EvilHopFogSceneDescriptor(host, fog),
            LightKitAsset lkit => new EvilHopLkitSceneDescriptor(host, lkit),
            PickupTableAsset pick => new EvilHopPickSceneDescriptor(host, pick),
            LODTableAsset lodt => new EvilHopLodtSceneDescriptor(host, lodt),
            RingControlDynamicAsset ringControl => new EvilHopRingControlSceneDescriptor(host, ringControl),
            _ => null
        };
    }
}
