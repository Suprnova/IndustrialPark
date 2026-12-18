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

internal sealed class PiptSceneDescriptor : ISceneDescriptor
{
    private readonly AssetPIPT pipt;
    private Action<bool> handler;

    public PiptSceneDescriptor(AssetPIPT pipt)
    {
        this.pipt = pipt ?? throw new ArgumentNullException(nameof(pipt));
    }

    public uint AssetID => pipt.assetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        handler = isDisposing =>
        {
            if (isDisposing)
                renderer.UnregisterPiptEntries(this);
            else
                renderer.RegisterPiptEntries(this, pipt.GetEntryDictionary());
        };
        pipt.PipeInfoUpdate += handler;
        handler(false);
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (handler != null)
        {
            pipt.PipeInfoUpdate -= handler;
            handler = null;
        }

        renderer.UnregisterPiptEntries(this);
    }
}

internal sealed class EnvSceneDescriptor : ISceneDescriptor
{
    private readonly AssetENV env;
    private Action<AssetID> handler;

    public EnvSceneDescriptor(AssetENV env)
    {
        this.env = env ?? throw new ArgumentNullException(nameof(env));
    }

    public uint AssetID => env.assetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        handler = lkitId =>
        {
            if (archive != null && lkitId != 0)
            {
                if (archive.TryGetHost(lkitId, out AssetHost lkitHost))
                {
                    if (lkitHost.IsEvilHopBacked && lkitHost.EvilHopAsset is LightKitAsset evilHopLkit)
                    {
                        renderer.SceneState.SetEnvironmentLightKit(this, EvilHopLkitSceneDescriptor.CreateState(lkitHost.AssetID, evilHopLkit));
                        return;
                    }

                    if (lkitHost.LegacyAsset is AssetLKIT legacyLkit)
                    {
                        renderer.SceneState.SetEnvironmentLightKit(this, legacyLkit);
                        return;
                    }
                }

                if (archive.TryGetAsset(lkitId, out AssetLKIT lkit))
                {
                    renderer.SceneState.SetEnvironmentLightKit(this, lkit);
                    return;
                }
            }

            renderer.SceneState.SetEnvironmentLightKit(this, (SceneLightKitState)null);
        };
        env.UpdateLightKit += handler;
        handler(env.Object_LightKit);
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (handler != null)
        {
            env.UpdateLightKit -= handler;
            handler = null;
        }

        renderer.SceneState.RemoveEnvironmentLightKit(this);
    }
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
        if (fog.Links.Any(l => l.EventSendBFBB == EventBFBB.On))
            renderer.AddToRenderableFOGs(fog);
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        renderer.RemoveFromRenderableFOGs(fog);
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

internal sealed class PickSceneDescriptor : ISceneDescriptor
{
    private readonly AssetPICK pick;
    private Action<bool> propertyChangedHandler;

    public PickSceneDescriptor(AssetPICK pick)
    {
        this.pick = pick ?? throw new ArgumentNullException(nameof(pick));
    }

    public uint AssetID => pick.assetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        renderer.SceneState.RegisterPickEntries(this, pick.Entries);
        propertyChangedHandler = _ => renderer.SceneState.RegisterPickEntries(this, pick.Entries);
        pick.PropertyChanged += propertyChangedHandler;
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            pick.PropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }
        renderer.SceneState.UnregisterPickEntries(this);
    }
}

internal sealed class LodtSceneDescriptor : ISceneDescriptor
{
    private readonly AssetLODT lodt;
    private Action<bool> propertyChangedHandler;

    public LodtSceneDescriptor(AssetLODT lodt)
    {
        this.lodt = lodt ?? throw new ArgumentNullException(nameof(lodt));
    }

    public uint AssetID => lodt.assetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        renderer.SceneState.RegisterLodEntries(this, lodt.Entries);
        propertyChangedHandler = _ => renderer.SceneState.RegisterLodEntries(this, lodt.Entries);
        lodt.PropertyChanged += propertyChangedHandler;
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            lodt.PropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }
        renderer.SceneState.UnregisterLodEntries(this);
    }
}

internal sealed class RingControlSceneDescriptor : ISceneDescriptor
{
    private readonly DynaGObjectRingControl ringControl;
    private Action<bool> propertyChangedHandler;

    public RingControlSceneDescriptor(DynaGObjectRingControl ringControl)
    {
        this.ringControl = ringControl ?? throw new ArgumentNullException(nameof(ringControl));
    }

    public uint AssetID => ringControl.assetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        renderer.SceneState.RegisterRingModel(this, ringControl.RingModel);
        propertyChangedHandler = _ => renderer.SceneState.RegisterRingModel(this, ringControl.RingModel);
        ringControl.PropertyChanged += propertyChangedHandler;
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            ringControl.PropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }
        renderer.SceneState.UnregisterRingModel(this);
    }
}

public static class SceneDescriptorFactory
{
    public static ISceneDescriptor Create(Asset asset) =>
        asset switch
        {
            AssetPIPT pipt => new PiptSceneDescriptor(pipt),
            AssetENV env => new EnvSceneDescriptor(env),
            AssetFOG fog => new FogSceneDescriptor(fog),
            AssetLKIT lkit => new LkitSceneDescriptor(lkit),
            AssetJSP_INFO jspInfo => new JspInfoSceneDescriptor(jspInfo),
            AssetPICK pick => new PickSceneDescriptor(pick),
            AssetLODT lodt => new LodtSceneDescriptor(lodt),
            DynaGObjectRingControl ringControl => new RingControlSceneDescriptor(ringControl),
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
