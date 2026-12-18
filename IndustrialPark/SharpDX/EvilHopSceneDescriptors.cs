using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark;

internal sealed class EvilHopPiptSceneDescriptor : ISceneDescriptor
{
    private readonly AssetHost host;
    private readonly PipeInfoTableAsset pipt;
    private Action<bool> propertyChangedHandler;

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

        renderer.UnregisterPiptEntries(this);
    }

    private void Apply(AssetRenderer renderer)
    {
        Dictionary<uint, List<PipeInfo>> entryDict = BuildEntryDictionary(pipt, host.Game);
        renderer.RegisterPiptEntries(this, entryDict);
    }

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
            uint lkitId = env.ObjectLightKitId.Value;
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

        renderer.SceneState.RemoveEnvironmentLightKit(this);
    }
}

internal sealed class EvilHopFogSceneDescriptor : ISceneDescriptor
{
    private readonly AssetHost host;
    private readonly FogAsset fog;
    private Action<bool> propertyChangedHandler;
    private bool isRegisteredRenderable;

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
            SceneFogState state = CreateState(host.AssetID, fog);
            if (HasOnLink(fog))
            {
                isRegisteredRenderable = true;
                renderer.AddToRenderableFOGs(state);
            }
            else if (isRegisteredRenderable)
            {
                isRegisteredRenderable = false;
                renderer.RemoveFromRenderableFOGs(host.AssetID);
            }
            else
            {
                renderer.RefreshPreviewedFog(state);
            }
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

        if (isRegisteredRenderable)
        {
            isRegisteredRenderable = false;
            renderer.RemoveFromRenderableFOGs(host.AssetID);
        }
        else
        {
            renderer.ClearPreviewedFog(host.AssetID);
        }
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
        renderer.SceneState.RegisterPickEntries(this, ArchiveSubscriber.ToPickupTableEntries(pick));
        propertyChangedHandler = _ => renderer.SceneState.RegisterPickEntries(this, ArchiveSubscriber.ToPickupTableEntries(pick));
        host.AssetPropertyChanged += propertyChangedHandler;
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            host.AssetPropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }

        renderer.SceneState.UnregisterPickEntries(this);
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
        renderer.SceneState.RegisterLodEntries(this, ArchiveSubscriber.ToLodTableEntries(lodt));
        propertyChangedHandler = _ => renderer.SceneState.RegisterLodEntries(this, ArchiveSubscriber.ToLodTableEntries(lodt));
        host.AssetPropertyChanged += propertyChangedHandler;
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            host.AssetPropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }

        renderer.SceneState.UnregisterLodEntries(this);
    }
}

internal sealed class EvilHopRingControlSceneDescriptor : ISceneDescriptor
{
    private readonly AssetHost host;
    private readonly RingControlDynamicAsset ringControl;
    private Action<bool> propertyChangedHandler;

    public EvilHopRingControlSceneDescriptor(AssetHost host, RingControlDynamicAsset ringControl)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.ringControl = ringControl ?? throw new ArgumentNullException(nameof(ringControl));
    }

    public uint AssetID => host.AssetID;

    public void OnAdded(AssetRenderer renderer, Archive archive)
    {
        renderer.SceneState.RegisterRingModel(this, ringControl.Physical.ModelForRings.Value);
        propertyChangedHandler = _ => renderer.SceneState.RegisterRingModel(this, ringControl.Physical.ModelForRings.Value);
        host.AssetPropertyChanged += propertyChangedHandler;
    }

    public void OnRemoved(AssetRenderer renderer, bool isDisposing)
    {
        if (propertyChangedHandler != null)
        {
            host.AssetPropertyChanged -= propertyChangedHandler;
            propertyChangedHandler = null;
        }

        renderer.SceneState.UnregisterRingModel(this);
    }
}
