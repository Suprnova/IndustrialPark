using EvilHop.Assets;
using HipHopFile;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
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
                renderer.ResetModelBlendModes(pipt.Entries.Select(e => (uint)e.Model));
            else
                renderer.UpdateModelBlendModes(pipt.GetEntryDictionary());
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

        if (isDisposing)
            renderer.ResetModelBlendModes(pipt.Entries.Select(e => (uint)e.Model));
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
            renderer.SceneState.ClearActiveLightKit();
            if (archive == null)
                return;

            if (archive.TryGetHost(lkitId, out AssetHost lkitHost))
            {
                if (lkitHost.IsEvilHopBacked && lkitHost.EvilHopAsset is LightKitAsset evilHopLkit)
                {
                    renderer.AddToRenderableLightKits(EvilHopLkitSceneDescriptor.CreateState(lkitHost.AssetID, evilHopLkit));
                    return;
                }

                if (lkitHost.LegacyAsset is AssetLKIT legacyLkit)
                {
                    renderer.AddToRenderableLightKits(legacyLkit);
                    return;
                }
            }

            if (archive.TryGetAsset(lkitId, out AssetLKIT lkit))
                renderer.AddToRenderableLightKits(lkit);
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
        renderer.SceneState.RegisterPickEntries(pick.Entries);
        propertyChangedHandler = _ => renderer.SceneState.RegisterPickEntries(pick.Entries);
        pick.PropertyChanged += propertyChangedHandler;
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            pick.PropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }
        renderer.SceneState.UnregisterPickEntries(pick.Entries);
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
        renderer.SceneState.RegisterLodEntries(lodt.Entries);
        propertyChangedHandler = _ => renderer.SceneState.RegisterLodEntries(lodt.Entries);
        lodt.PropertyChanged += propertyChangedHandler;
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            lodt.PropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }
        renderer.SceneState.UnregisterLodEntries(lodt.Entries);
    }
}

internal sealed class EvilHopPiptSceneDescriptor : ISceneDescriptor
{
    private readonly AssetHost host;
    private readonly PipeInfoTableAsset pipt;
    private Action<bool> propertyChangedHandler;
    private uint[] lastRegisteredModelIds = Array.Empty<uint>();

    public EvilHopPiptSceneDescriptor(AssetHost host, PipeInfoTableAsset pipt)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.pipt = pipt ?? throw new ArgumentNullException(nameof(pipt));
    }

    public uint AssetID => host.AssetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        Apply(renderer);
        propertyChangedHandler = _ => Apply(renderer);
        host.AssetPropertyChanged += propertyChangedHandler;
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            host.AssetPropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }

        if (isDisposing)
        {
            uint[] modelIds = lastRegisteredModelIds.Length > 0
                ? lastRegisteredModelIds
                : GetModelIds();
            renderer.ResetModelBlendModes(modelIds);
            lastRegisteredModelIds = Array.Empty<uint>();
        }
    }

    private void Apply(AssetRenderer renderer)
    {
        Dictionary<uint, List<PipeInfo>> entryDict = BuildEntryDictionary(pipt, host.Game);
        lastRegisteredModelIds = entryDict.Keys.ToArray();
        renderer.UpdateModelBlendModes(entryDict);
    }

    private uint[] GetModelIds() =>
        pipt.Entries == null
            ? Array.Empty<uint>()
            : pipt.Entries.Select(e => e.ModelId.Value).Distinct().ToArray();

    internal static Dictionary<uint, List<PipeInfo>> BuildEntryDictionary(PipeInfoTableAsset pipt, GameVersion game)
    {
        var dict = new Dictionary<uint, List<PipeInfo>>();
        if (pipt?.Entries == null)
            return dict;

        foreach (PipeInfoTableAsset.Entry entry in pipt.Entries)
        {
            PipeInfo pipeInfo = PipeInfo.Create(game);
            pipeInfo.Model = entry.ModelId.Value;
            pipeInfo.SubObjectBits.FlagValueInt = entry.SubObjectBits;
            pipeInfo.SourceBlend = (BlendFactorType)(int)entry.Flags.SourceBlend;
            pipeInfo.DestinationBlend = (BlendFactorType)(int)entry.Flags.DestinationBlend;
            pipeInfo.LightingMode = (LightingMode)(int)entry.Flags.LightingMode;
            pipeInfo.CullMode = (PiptCullMode)(int)entry.Flags.CullMode;
            pipeInfo.ZWriteMode = (ZWriteMode)(int)entry.Flags.ZWriteMode;
            pipeInfo.IgnoreFog = entry.Flags.IgnoreFog;
            pipeInfo.AlphaDiscard = game >= GameVersion.Incredibles ? entry.AlphaDiscard : entry.Flags.AlphaCompare;

            if (!dict.TryGetValue(pipeInfo.Model, out List<PipeInfo> list))
            {
                list = new List<PipeInfo>();
                dict[pipeInfo.Model] = list;
            }
            list.Add(pipeInfo);
        }

        return dict;
    }
}

internal sealed class EvilHopEnvSceneDescriptor : ISceneDescriptor
{
    private readonly AssetHost host;
    private readonly EnvironmentAsset env;
    private Action<bool> propertyChangedHandler;

    public EvilHopEnvSceneDescriptor(AssetHost host, EnvironmentAsset env)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.env = env ?? throw new ArgumentNullException(nameof(env));
    }

    public uint AssetID => host.AssetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        void Apply()
        {
            renderer.SceneState.ClearActiveLightKit();
            uint lkitId = env.ObjectLightKitId.Value;
            if (archive == null || lkitId == 0)
                return;

            if (archive.TryGetHost(lkitId, out AssetHost lkitHost))
            {
                if (lkitHost.IsEvilHopBacked && lkitHost.EvilHopAsset is LightKitAsset evilHopLkit)
                {
                    renderer.AddToRenderableLightKits(EvilHopLkitSceneDescriptor.CreateState(lkitHost.AssetID, evilHopLkit));
                    return;
                }

                if (lkitHost.LegacyAsset is AssetLKIT legacyLkit)
                {
                    renderer.AddToRenderableLightKits(legacyLkit);
                    return;
                }
            }

            if (archive.TryGetAsset(lkitId, out AssetLKIT lkit))
                renderer.AddToRenderableLightKits(lkit);
        }

        propertyChangedHandler = _ => Apply();
        host.AssetPropertyChanged += propertyChangedHandler;
        Apply();
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            host.AssetPropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }
    }
}

internal sealed class EvilHopFogSceneDescriptor : ISceneDescriptor
{
    private readonly AssetHost host;
    private readonly FogAsset fog;
    private Action<bool> propertyChangedHandler;

    public EvilHopFogSceneDescriptor(AssetHost host, FogAsset fog)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.fog = fog ?? throw new ArgumentNullException(nameof(fog));
    }

    public uint AssetID => host.AssetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        void Apply()
        {
            if (HasOnLink(fog))
                renderer.AddToRenderableFOGs(CreateState(host.AssetID, fog));
            else
                renderer.RemoveFromRenderableFOGs(host.AssetID);
        }

        propertyChangedHandler = _ => Apply();
        host.AssetPropertyChanged += propertyChangedHandler;
        Apply();
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            host.AssetPropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }

        renderer.RemoveFromRenderableFOGs(host.AssetID);
    }

    private static bool HasOnLink(FogAsset fog) =>
        fog.Links != null && fog.Links.Any(l => l.DestinationEvent == (ushort)EventBFBB.On);

    internal static SceneFogState CreateState(uint assetId, FogAsset fog) =>
        new(
            assetId,
            new Vector4(fog.Color.R, fog.Color.G, fog.Color.B, fog.Color.A),
            new Vector4(fog.BackgroundColor.R, fog.BackgroundColor.G, fog.BackgroundColor.B, fog.BackgroundColor.A),
            fog.StartDistance,
            fog.StopDistance);
}

internal sealed class EvilHopLkitSceneDescriptor : ISceneDescriptor
{
    private readonly AssetHost host;
    private readonly LightKitAsset lkit;
    private Action<bool> propertyChangedHandler;

    public EvilHopLkitSceneDescriptor(AssetHost host, LightKitAsset lkit)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.lkit = lkit ?? throw new ArgumentNullException(nameof(lkit));
    }

    public uint AssetID => host.AssetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        void Apply() => renderer.AddToRenderableLightKits(CreateState(host.AssetID, lkit));
        propertyChangedHandler = _ => Apply();
        host.AssetPropertyChanged += propertyChangedHandler;
        Apply();
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            host.AssetPropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }

        renderer.RemoveFromRenderableLightKits(host.AssetID);
    }

    internal static SceneLightKitState CreateState(uint assetId, LightKitAsset lkit)
    {
        if (lkit?.Lights == null || lkit.Lights.Count == 0)
            return new SceneLightKitState(assetId, Array.Empty<SceneLightEntry>());

        var entries = new SceneLightEntry[lkit.Lights.Count];
        for (int i = 0; i < lkit.Lights.Count; i++)
        {
            LightKitAsset.Light light = lkit.Lights[i];
            int type = light.Type == LightKitAsset.Light.Shape.Directional ? 2 : 1;
            entries[i] = new SceneLightEntry(
                type,
                light.Color.R,
                light.Color.G,
                light.Color.B,
                light.Color.A,
                new Vector3(light.At.X, light.At.Y, light.At.Z));
        }

        return new SceneLightKitState(assetId, entries);
    }
}

internal sealed class EvilHopPickSceneDescriptor : ISceneDescriptor
{
    private readonly AssetHost host;
    private readonly PickupTableAsset pick;
    private Action<bool> propertyChangedHandler;

    public EvilHopPickSceneDescriptor(AssetHost host, PickupTableAsset pick)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.pick = pick ?? throw new ArgumentNullException(nameof(pick));
    }

    public uint AssetID => host.AssetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        renderer.SceneState.RegisterPickEntries(ArchiveSubscriber.ToPickupTableEntries(pick));
        propertyChangedHandler = _ => renderer.SceneState.RegisterPickEntries(ArchiveSubscriber.ToPickupTableEntries(pick));
        host.AssetPropertyChanged += propertyChangedHandler;
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            host.AssetPropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }

        renderer.SceneState.UnregisterPickEntries(ArchiveSubscriber.ToPickupTableEntries(pick));
    }
}

internal sealed class EvilHopLodtSceneDescriptor : ISceneDescriptor
{
    private readonly AssetHost host;
    private readonly LODTableAsset lodt;
    private Action<bool> propertyChangedHandler;

    public EvilHopLodtSceneDescriptor(AssetHost host, LODTableAsset lodt)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.lodt = lodt ?? throw new ArgumentNullException(nameof(lodt));
    }

    public uint AssetID => host.AssetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        renderer.SceneState.RegisterLodEntries(ArchiveSubscriber.ToLodTableEntries(lodt));
        propertyChangedHandler = _ => renderer.SceneState.RegisterLodEntries(ArchiveSubscriber.ToLodTableEntries(lodt));
        host.AssetPropertyChanged += propertyChangedHandler;
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            host.AssetPropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }

        renderer.SceneState.UnregisterLodEntries(ArchiveSubscriber.ToLodTableEntries(lodt));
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
            _ => null
        };
    }
}
