using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark;

public sealed class ModlModelResourceAdapter : IModelResourceAdapter, IGpuResourceOwner, ISetupableAdapter, ITrackedGpuResourceOwner
{
    private readonly AssetMODL modl;
    private GpuResourceRegistry gpuResources;
    private RenderWareModelFile registeredModel;
    private List<PipeInfo> rawPipeEntries;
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
            if (rawPipeEntries != null)
                RebuildPipeEntries();
            return;
        }

        RenderWareModelFile modelFile = null;
        try
        {
            modelFile = new RenderWareModelFile(renderer.device, sections, renderer.TextureProvider, renderer.completeMeshList);
            modl.SetNativeDataFlag(modelFile.isNativeData);
            modl.SetupAtomicFlagsForRender(sections, currentData, modelFile.meshList?.Count ?? 0);
            if (rawPipeEntries != null)
                RebuildPipeEntries();
            renderer.GpuResources.SetModel(modl.assetID, modelFile);
            Volatile.Write(ref registeredModel, modelFile);
        }
        catch
        {
            modelFile?.Dispose();
            ReleaseOwnedGpuResources();
            throw;
        }
    }

    internal void TrackCurrentModelIfUnset(GpuResourceRegistry fallbackRegistry = null)
    {
        gpuResources ??= fallbackRegistry;
        if (Volatile.Read(ref registeredModel) == null)
            Volatile.Write(ref registeredModel, gpuResources?.PeekModel(modl.assetID));
    }

    void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry) =>
        TrackCurrentModelIfUnset(fallbackRegistry);

    void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources() => ReleaseGpuResources();

    private void ReleaseOwnedGpuResources()
    {
        var ownedModel = Interlocked.Exchange(ref registeredModel, null);
        if (ownedModel != null)
            gpuResources?.ReleaseModelIfMatches(modl.assetID, ownedModel);
    }

    public void ReleaseGpuResources()
    {
        cachedModel = null;
        cachedModelRegistry = null;
        cachedModelVersion = -1;
        ReleaseOwnedGpuResources();
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        Setup(renderer);
    }

    internal bool HasPipelineState => rawPipeEntries != null || pipeEntries != null;
    internal IReadOnlyDictionary<uint, PipeInfo> PipeEntries => pipeEntries;

    public void SetPipeline(IEnumerable<PipeInfo> piptEntries)
    {
        if (piptEntries == null)
        {
            ResetPipeline();
            return;
        }

        rawPipeEntries = new List<PipeInfo>(piptEntries);
        RebuildPipeEntries();
    }

    public void ResetPipeline()
    {
        rawPipeEntries = null;
        specialBlendMode = false;
        pipeEntries = null;
    }

    private void RebuildPipeEntries()
    {
        if (rawPipeEntries == null)
        {
            pipeEntries = null;
            specialBlendMode = false;
            return;
        }

        var rebuilt = new Dictionary<uint, PipeInfo>();
        bool hasSpecialBlend = false;
        int lastAtomicIndex = modl.AtomicCount - 1;
        foreach (var p in rawPipeEntries)
        {
            if (p == null)
                continue;

            hasSpecialBlend |= p.SourceBlend != BlendFactorType.None || p.DestinationBlend != BlendFactorType.None;
            if (p.SubObjectBits.FlagValueInt == uint.MaxValue)
                rebuilt[uint.MaxValue] = p;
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
                            rebuilt[(uint)i] = p2;
                        }
                        else
                        {
                            rebuilt[(uint)i] = p;
                        }
                    }
                    subBits >>= 1;
                }
            }
        }

        pipeEntries = rebuilt;
        specialBlendMode = hasSpecialBlend;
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

        if (UsesPipt(renderer))
            model.RenderPipt(renderer, world, color, uvAnimOffset, isSelected || modl.isSelected, modl.DontDrawMeshNumber, pipeEntries);
        else if (renderer.IsDrawingPass(PassWithoutPipt))
            model.Render(renderer, world, color, uvAnimOffset, isSelected || modl.isSelected, modl.DontDrawMeshNumber);
    }

    public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
        ResolveModel(rendererA?.GpuResources);

    public bool SpecialBlendMode(SharpRenderer renderer) => specialBlendMode;

    private int PassWithoutPipt => specialBlendMode ? DrawPasses.Default : DrawPasses.Opaque;

    private bool UsesPipt(SharpRenderer renderer) =>
        pipeEntries != null && (renderer?.SceneState?.RenderBasedOnPipt ?? true);

    ulong IModelResourceAdapter.GetDrawPasses(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (!UsesPipt(renderer))
            return 1UL << PassWithoutPipt;

        // Parts without an entry of their own are opaque.
        ulong passes = pipeEntries.ContainsKey(uint.MaxValue) ? 0 : 1UL << DrawPasses.Opaque;
        foreach (PipeInfo entry in pipeEntries.Values)
            passes |= 1UL << entry.DrawPass;
        return passes;
    }

    public void ApplyScale(Vector3 factor) => modl.ApplyScale(factor);

    public AssetMODL ResolveExportableModl(AssetRenderer renderer) => modl;
}

public sealed class MinfModelResourceAdapter : IModelResourceAdapter
{
    private static readonly Func<MinfReference[], int, uint> GetReferenceModelId =
        static (references, index) => references[index].Model;

    private readonly AssetMINF minf;
    private readonly MinfModelAdapterCache cache = new();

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

    public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected) =>
        Draw(renderer, world, color, uvAnimOffset, isSelected, visited: null);

    void IModelResourceAdapter.Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected, HashSet<uint> visited) =>
        Draw(renderer, world, color, uvAnimOffset, isSelected, visited);

    internal void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected, HashSet<uint> visited)
    {
        var references = minf.References;
        cache.Draw(
            AssetID,
            minf.isSelected,
            renderer,
            world,
            color,
            uvAnimOffset,
            isSelected,
            visited,
            references,
            references?.Length ?? 0,
            GetReferenceModelId);
    }

    public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
        GetRenderWareModelFile(rendererA, visited: null);

    RenderWareModelFile IModelResourceAdapter.GetRenderWareModelFile(AssetRenderer rendererA, HashSet<uint> visited) =>
        GetRenderWareModelFile(rendererA, visited);

    internal RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA, HashSet<uint> visited) =>
        cache.GetRenderWareModelFile(AssetID, PrimaryModelId, rendererA, visited);

    public bool SpecialBlendMode(SharpRenderer renderer) =>
        SpecialBlendMode(renderer, visited: null);

    bool IModelResourceAdapter.SpecialBlendMode(SharpRenderer renderer, HashSet<uint> visited) =>
        SpecialBlendMode(renderer, visited);

    internal bool SpecialBlendMode(SharpRenderer renderer, HashSet<uint> visited) =>
        cache.SpecialBlendMode(AssetID, PrimaryModelId, renderer, visited);

    ulong IModelResourceAdapter.GetDrawPasses(SharpRenderer renderer, HashSet<uint> visited) =>
        cache.GetDrawPasses(AssetID, renderer, visited, minf.References, minf.References?.Length ?? 0, GetReferenceModelId);

    public void ApplyScale(Vector3 factor) => minf.ApplyScale(factor);

    public AssetMODL ResolveExportableModl(AssetRenderer renderer) =>
        ResolveExportableModl(renderer, visited: null);

    AssetMODL IModelResourceAdapter.ResolveExportableModl(AssetRenderer renderer, HashSet<uint> visited) =>
        ResolveExportableModl(renderer, visited);

    internal AssetMODL ResolveExportableModl(AssetRenderer renderer, HashSet<uint> visited) =>
        cache.ResolveExportableModl(AssetID, PrimaryModelId, renderer, visited);
}
