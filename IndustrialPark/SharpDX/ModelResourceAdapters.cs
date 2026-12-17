using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace IndustrialPark;

public sealed class ModlModelResourceAdapter : IModelResourceAdapter, IGpuResourceOwner
{
    private readonly AssetMODL modl;
    private GpuResourceRegistry gpuResources;
    private Dictionary<uint, PipeInfo> pipeEntries;
    private bool specialBlendMode;
    private GpuResourceRegistry cachedModelRegistry;
    private int cachedModelVersion = -1;
    private RenderWareModelFile cachedModel;

    public ModlModelResourceAdapter(AssetMODL modl, GpuResourceRegistry gpuResources = null)
    {
        this.modl = modl ?? throw new ArgumentNullException(nameof(modl));
        this.gpuResources = gpuResources;
    }

    public AssetMODL ModelAsset => modl;
    public uint AssetID => modl.assetID;
    public object TargetAsset => modl;
    public string FileNameWithoutExtension => modl.fileNameWithoutExtension;
    public Matrix TransformMatrix => Matrix.Identity;

    public void Setup(SharpRenderer renderer)
    {
        if (renderer == null)
            return;

        gpuResources = renderer.GpuResources ?? gpuResources;
        byte[] currentData = modl.Data;
        RWSection[] sections = modl.ModelAsRWSections;
        if (renderer.device == null)
        {
            modl.SetupAtomicFlagsForRender(sections, currentData, 0);
            return;
        }

        RenderWareModelFile modelFile = null;
        try
        {
            modelFile = new RenderWareModelFile(renderer.device, sections, renderer.TextureProvider, renderer.completeMeshList);
            modl.SetNativeDataFlag(modelFile.isNativeData);
            modl.SetupAtomicFlagsForRender(sections, currentData, modelFile.meshList?.Count ?? 0);
            renderer.GpuResources.SetModel(modl.assetID, modelFile);
        }
        catch
        {
            modelFile?.Dispose();
            renderer.GpuResources.ReleaseModel(modl.assetID);
            throw;
        }
    }

    public void ReleaseGpuResources()
    {
        cachedModel = null;
        cachedModelRegistry = null;
        cachedModelVersion = -1;
        gpuResources?.ReleaseModel(modl.assetID);
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        Setup(renderer);
    }

    public void SetPipeline(IEnumerable<PipeInfo> piptEntries)
    {
        pipeEntries = new Dictionary<uint, PipeInfo>();
        specialBlendMode = false;
        int lastAtomicIndex = modl.AtomicCount - 1;
        foreach (var p in piptEntries)
        {
            specialBlendMode |= p.SourceBlend != BlendFactorType.None || p.DestinationBlend != BlendFactorType.None;
            if (p.SubObjectBits.FlagValueInt == uint.MaxValue)
                pipeEntries[uint.MaxValue] = p;
            else
            {
                uint subBits = p.SubObjectBits.FlagValueInt;
                for (int i = lastAtomicIndex; i >= 0; i--)
                {
                    if ((subBits & 1) != 0)
                    {
                        if (modl.assetName == "test_ring")
                        {
                            var p2 = p.Clone();
                            p2.LightingMode = LightingMode.Prelight;
                            pipeEntries[(uint)i] = p2;
                        }
                        else
                        {
                            pipeEntries[(uint)i] = p;
                        }
                    }
                    subBits >>= 1;
                }
            }
        }
    }

    public void ResetPipeline()
    {
        specialBlendMode = false;
        pipeEntries = null;
    }

    private RenderWareModelFile ResolveModel(GpuResourceRegistry registry)
    {
        if (registry == null)
            return null;

        int version = registry.ModelVersion;
        if (ReferenceEquals(cachedModelRegistry, registry) && cachedModelVersion == version)
            return cachedModel;

        cachedModel = registry.GetModel(modl.assetID);
        cachedModelRegistry = registry;
        cachedModelVersion = version;
        return cachedModel;
    }

    public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected)
    {
        var model = ResolveModel(renderer?.GpuResources);
        if (model == null)
            return;

        bool usePipt = renderer.SceneState?.RenderBasedOnPipt ?? true;
        if (usePipt && pipeEntries != null)
            model.RenderPipt(renderer, world, color, uvAnimOffset, isSelected || modl.isSelected, modl.DontDrawMeshNumber, pipeEntries);
        else
            model.Render(renderer, world, color, uvAnimOffset, isSelected || modl.isSelected, modl.DontDrawMeshNumber);
    }

    public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
        ResolveModel(rendererA?.GpuResources);

    public bool SpecialBlendMode(SharpRenderer renderer) => specialBlendMode;

    public void ApplyScale(Vector3 factor) => modl.ApplyScale(factor);

    public AssetMODL ResolveExportableModl(AssetRenderer renderer) => modl;
}

public sealed class MinfModelResourceAdapter : IModelResourceAdapter
{
    private readonly AssetMINF minf;
    private AssetRenderer cachedAssets;
    private int cachedModelAdaptersVersion = -1;
    private uint cachedPrimaryModelId;
    private IModelResourceAdapter cachedPrimaryModelAdapter;
    private AssetRenderer cachedAllAssets;
    private int cachedAllModelAdaptersVersion = -1;
    private uint[] cachedAllModelIds;
    private IModelResourceAdapter[] cachedAllModelAdapters;

    public MinfModelResourceAdapter(AssetMINF minf)
    {
        this.minf = minf ?? throw new ArgumentNullException(nameof(minf));
    }

    public AssetMINF ModelInfoAsset => minf;
    public uint AssetID => minf.assetID;
    public object TargetAsset => minf;
    public string FileNameWithoutExtension => minf.fileNameWithoutExtension;
    public Matrix TransformMatrix => minf.TransformMatrix;

    private uint PrimaryModelId => minf.References != null && minf.References.Length > 0 ? minf.References[0].Model : 0;

    private IModelResourceAdapter ResolvePrimaryModelAdapter(AssetRenderer assets)
    {
        uint primaryId = PrimaryModelId;
        if (assets == null || primaryId == 0)
            return null;

        int version = assets.ModelAdaptersVersion;
        if (ReferenceEquals(cachedAssets, assets) &&
            cachedModelAdaptersVersion == version &&
            cachedPrimaryModelId == primaryId)
        {
            return cachedPrimaryModelAdapter;
        }

        cachedPrimaryModelAdapter = assets.GetModelAdapter(primaryId);
        cachedAssets = assets;
        cachedModelAdaptersVersion = version;
        cachedPrimaryModelId = primaryId;
        return cachedPrimaryModelAdapter;
    }

    private IModelResourceAdapter[] ResolveAllModelAdapters(AssetRenderer assets)
    {
        var references = minf.References;
        if (assets == null || references == null || references.Length == 0)
            return Array.Empty<IModelResourceAdapter>();

        int version = assets.ModelAdaptersVersion;
        if (ReferenceEquals(cachedAllAssets, assets) &&
            cachedAllModelAdaptersVersion == version &&
            cachedAllModelIds != null &&
            cachedAllModelIds.Length == references.Length)
        {
            bool match = true;
            for (int i = 0; i < references.Length; i++)
            {
                if (cachedAllModelIds[i] != references[i].Model)
                {
                    match = false;
                    break;
                }
            }

            if (match)
                return cachedAllModelAdapters;
        }

        var ids = new uint[references.Length];
        var adapters = new IModelResourceAdapter[references.Length];
        for (int i = 0; i < references.Length; i++)
        {
            uint modelId = references[i].Model;
            ids[i] = modelId;
            adapters[i] = modelId != 0 ? assets.GetModelAdapter(modelId) : null;
        }

        cachedAllAssets = assets;
        cachedAllModelAdaptersVersion = version;
        cachedAllModelIds = ids;
        cachedAllModelAdapters = adapters;
        return adapters;
    }

    public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected)
    {
        bool noneDrawn = true;
        var references = minf.References;
        if (references != null && references.Length > 0)
        {
            if (AssetMINF.drawOnlyFirst || references.Length == 1)
            {
                var modelAdapter = ResolvePrimaryModelAdapter(renderer?.Assets);
                if (modelAdapter != null)
                {
                    modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected || minf.isSelected);
                    noneDrawn = false;
                }
            }
            else
            {
                var adapters = ResolveAllModelAdapters(renderer?.Assets);
                for (int i = 0; i < adapters.Length; i++)
                {
                    var modelAdapter = adapters[i];
                    if (modelAdapter != null)
                    {
                        modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected || minf.isSelected);
                        noneDrawn = false;
                    }
                }
            }
        }
        if (noneDrawn)
            renderer?.DrawCube(world, isSelected || minf.isSelected);
    }

    public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
        ResolvePrimaryModelAdapter(rendererA)?.GetRenderWareModelFile(rendererA);

    public bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = ResolvePrimaryModelAdapter(renderer?.Assets);
        return modelAdapter != null && modelAdapter.SpecialBlendMode(renderer);
    }

    public void ApplyScale(Vector3 factor) => minf.ApplyScale(factor);

    public AssetMODL ResolveExportableModl(AssetRenderer renderer)
    {
        var referencedAdapter = ResolvePrimaryModelAdapter(renderer);
        return referencedAdapter?.ResolveExportableModl(renderer);
    }
}

public sealed class EvilHopMinfModelResourceAdapter : IModelResourceAdapter
{
    private readonly AssetHost host;
    private readonly ModelInfoAsset minf;
    private AssetRenderer cachedAssets;
    private int cachedModelAdaptersVersion = -1;
    private uint cachedPrimaryModelId;
    private IModelResourceAdapter cachedPrimaryModelAdapter;
    private AssetRenderer cachedAllAssets;
    private int cachedAllModelAdaptersVersion = -1;
    private uint[] cachedAllModelIds;
    private IModelResourceAdapter[] cachedAllModelAdapters;

    public EvilHopMinfModelResourceAdapter(AssetHost host, ModelInfoAsset minf)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.minf = minf ?? throw new ArgumentNullException(nameof(minf));
    }

    public AssetHost Host => host;
    public ModelInfoAsset ModelInfoAsset => minf;
    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public string FileNameWithoutExtension => (host.AssetName ?? string.Empty).Replace(".MINF", "");
    public Matrix TransformMatrix => Matrix.Scaling(GetScaleParameter());

    private uint PrimaryModelId => minf.ModelInstances != null && minf.ModelInstances.Count > 0
        ? minf.ModelInstances[0].ModelId.Value
        : 0;

    private IModelResourceAdapter ResolvePrimaryModelAdapter(AssetRenderer assets)
    {
        uint primaryId = PrimaryModelId;
        if (assets == null || primaryId == 0)
            return null;

        int version = assets.ModelAdaptersVersion;
        if (ReferenceEquals(cachedAssets, assets) &&
            cachedModelAdaptersVersion == version &&
            cachedPrimaryModelId == primaryId)
        {
            return cachedPrimaryModelAdapter;
        }

        cachedPrimaryModelAdapter = assets.GetModelAdapter(primaryId);
        cachedAssets = assets;
        cachedModelAdaptersVersion = version;
        cachedPrimaryModelId = primaryId;
        return cachedPrimaryModelAdapter;
    }

    private IModelResourceAdapter[] ResolveAllModelAdapters(AssetRenderer assets)
    {
        var instances = minf.ModelInstances;
        if (assets == null || instances == null || instances.Count == 0)
            return Array.Empty<IModelResourceAdapter>();

        int version = assets.ModelAdaptersVersion;
        if (ReferenceEquals(cachedAllAssets, assets) &&
            cachedAllModelAdaptersVersion == version &&
            cachedAllModelIds != null &&
            cachedAllModelIds.Length == instances.Count)
        {
            bool match = true;
            for (int i = 0; i < instances.Count; i++)
            {
                if (cachedAllModelIds[i] != instances[i].ModelId.Value)
                {
                    match = false;
                    break;
                }
            }

            if (match)
                return cachedAllModelAdapters;
        }

        var ids = new uint[instances.Count];
        var adapters = new IModelResourceAdapter[instances.Count];
        for (int i = 0; i < instances.Count; i++)
        {
            uint modelId = instances[i].ModelId.Value;
            ids[i] = modelId;
            adapters[i] = modelId != 0 ? assets.GetModelAdapter(modelId) : null;
        }

        cachedAllAssets = assets;
        cachedAllModelAdaptersVersion = version;
        cachedAllModelIds = ids;
        cachedAllModelAdapters = adapters;
        return adapters;
    }

    public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected)
    {
        bool noneDrawn = true;
        var instances = minf.ModelInstances;
        if (instances != null && instances.Count > 0)
        {
            if (AssetMINF.drawOnlyFirst || instances.Count == 1)
            {
                var modelAdapter = ResolvePrimaryModelAdapter(renderer?.Assets);
                if (modelAdapter != null)
                {
                    modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected || host.IsSelected);
                    noneDrawn = false;
                }
            }
            else
            {
                var adapters = ResolveAllModelAdapters(renderer?.Assets);
                for (int i = 0; i < adapters.Length; i++)
                {
                    var modelAdapter = adapters[i];
                    if (modelAdapter != null)
                    {
                        modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected || host.IsSelected);
                        noneDrawn = false;
                    }
                }
            }
        }
        if (noneDrawn)
            renderer?.DrawCube(world, isSelected || host.IsSelected);
    }

    public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
        ResolvePrimaryModelAdapter(rendererA)?.GetRenderWareModelFile(rendererA);

    public bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = ResolvePrimaryModelAdapter(renderer?.Assets);
        return modelAdapter != null && modelAdapter.SpecialBlendMode(renderer);
    }

    public void ApplyScale(Vector3 factor)
    {
        static string VectorToParam(Vector3 v) =>
            string.Format(CultureInfo.InvariantCulture, "{{ {0:.0###########}, {1:.0###########}, {2:.0###########} }}", v.X, v.Y, v.Z);

        uint scaleHash = (uint)EMinfParamType.ScaleModel;
        for (int i = 0; i < minf.Parameters.Count; i++)
        {
            if ((uint)minf.Parameters[i].HashId == scaleHash)
            {
                Vector3 prev = ParseScaleVector(minf.Parameters[i].Value);
                minf.Parameters[i].Value = VectorToParam(new Vector3(prev.X * factor.X, prev.Y * factor.Y, prev.Z * factor.Z));
                return;
            }
        }

        minf.Parameters.Add(new ModelInfoParameter
        {
            HashId = scaleHash,
            Value = VectorToParam(factor)
        });
    }

    public AssetMODL ResolveExportableModl(AssetRenderer renderer)
    {
        if (PrimaryModelId == 0)
            return null;

        var referencedAdapter = renderer?.GetModelAdapter(PrimaryModelId);
        return referencedAdapter?.ResolveExportableModl(renderer);
    }

    private Vector3 GetScaleParameter()
    {
        if (minf.Parameters == null)
            return Vector3.One;

        uint scaleHash = (uint)EMinfParamType.ScaleModel;
        foreach (var param in minf.Parameters)
        {
            if ((uint)param.HashId == scaleHash)
                return ParseScaleVector(param.Value);
        }

        return Vector3.One;
    }

    private static Vector3 ParseScaleVector(string paramValue)
    {
        if (string.IsNullOrWhiteSpace(paramValue))
            return Vector3.One;

        string[] tokens = paramValue.Trim('{', '}', ' ').Replace(" ", "").Split(',');
        if (tokens.Length < 3)
            return Vector3.One;

        return new Vector3(
            Convert.ToSingle(tokens[0], CultureInfo.InvariantCulture),
            Convert.ToSingle(tokens[1], CultureInfo.InvariantCulture),
            Convert.ToSingle(tokens[2], CultureInfo.InvariantCulture));
    }
}
