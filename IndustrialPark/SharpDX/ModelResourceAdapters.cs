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

    public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected)
    {
        var model = renderer?.GpuResources?.GetModel(modl.assetID);
        if (model == null)
            return;

        bool usePipt = renderer.SceneState?.RenderBasedOnPipt ?? true;
        if (usePipt && pipeEntries != null)
            model.RenderPipt(renderer, world, color, uvAnimOffset, isSelected || modl.isSelected, modl.DontDrawMeshNumber, pipeEntries);
        else
            model.Render(renderer, world, color, uvAnimOffset, isSelected || modl.isSelected, modl.DontDrawMeshNumber);
    }

    public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
        rendererA?.GpuResources?.GetModel(modl.assetID);

    public bool SpecialBlendMode(SharpRenderer renderer) => specialBlendMode;

    public void ApplyScale(Vector3 factor) => modl.ApplyScale(factor);

    public AssetMODL ResolveExportableModl(AssetRenderer renderer) => modl;
}

public sealed class MinfModelResourceAdapter : IModelResourceAdapter
{
    private readonly AssetMINF minf;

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

    public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected)
    {
        bool noneDrawn = true;
        if (minf.References != null)
        {
            foreach (var reference in minf.References)
            {
                uint modelId = reference.Model;
                var modelAdapter = renderer?.Assets?.GetModelAdapter(modelId);
                if (modelAdapter != null)
                {
                    modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected || minf.isSelected);
                    noneDrawn = false;
                }
                if (AssetMINF.drawOnlyFirst)
                    break;
            }
        }
        if (noneDrawn)
            renderer?.DrawCube(world, isSelected || minf.isSelected);
    }

    public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
        PrimaryModelId != 0 ? rendererA?.GetModelFromRenderingDictionary(PrimaryModelId) : null;

    public bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = PrimaryModelId != 0 ? renderer?.Assets?.GetModelAdapter(PrimaryModelId) : null;
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }

    public void ApplyScale(Vector3 factor) => minf.ApplyScale(factor);

    public AssetMODL ResolveExportableModl(AssetRenderer renderer)
    {
        if (minf.References == null || minf.References.Length == 0)
            return null;

        var referencedAdapter = renderer?.GetModelAdapter(minf.References[0].Model);
        return referencedAdapter?.ResolveExportableModl(renderer);
    }
}

public sealed class EvilHopMinfModelResourceAdapter : IModelResourceAdapter
{
    private readonly AssetHost host;
    private readonly ModelInfoAsset minf;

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

    public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected)
    {
        bool noneDrawn = true;
        if (minf.ModelInstances != null)
        {
            foreach (var instance in minf.ModelInstances)
            {
                uint modelId = instance.ModelId.Value;
                var modelAdapter = renderer?.Assets?.GetModelAdapter(modelId);
                if (modelAdapter != null)
                {
                    modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected || host.IsSelected);
                    noneDrawn = false;
                }
                if (AssetMINF.drawOnlyFirst)
                    break;
            }
        }
        if (noneDrawn)
            renderer?.DrawCube(world, isSelected || host.IsSelected);
    }

    public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
        PrimaryModelId != 0 ? rendererA?.GetModelFromRenderingDictionary(PrimaryModelId) : null;

    public bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = PrimaryModelId != 0 ? renderer?.Assets?.GetModelAdapter(PrimaryModelId) : null;
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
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
