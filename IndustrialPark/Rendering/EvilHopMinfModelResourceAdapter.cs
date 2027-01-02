using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

public sealed class EvilHopMinfModelResourceAdapter : IModelResourceAdapter
{
    private static readonly Func<IList<ModelInfoAsset.Instance>, int, uint> GetInstanceModelId =
        static (instances, index) => instances[index].ModelId.Value;

    private readonly AssetHost host;
    private readonly ModelInfoAsset minf;
    private readonly MinfModelAdapterCache cache = new();
    private bool hasCachedTransform;
    private string cachedScaleValue;
    private Matrix cachedTransformMatrix;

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
    public Matrix TransformMatrix
    {
        get
        {
            string currentScaleValue = FindScaleParameterValue();
            if (hasCachedTransform)
            {
                if (ReferenceEquals(currentScaleValue, cachedScaleValue))
                    return cachedTransformMatrix;

                if (string.Equals(currentScaleValue, cachedScaleValue, StringComparison.Ordinal))
                {
                    cachedScaleValue = currentScaleValue;
                    return cachedTransformMatrix;
                }
            }

            Vector3 scale = MinfScaleParameterCodec.ParseScaleVector(currentScaleValue);
            Matrix transform = Matrix.Scaling(scale);
            cachedScaleValue = currentScaleValue;
            cachedTransformMatrix = transform;
            hasCachedTransform = true;
            return transform;
        }
    }

    private uint PrimaryModelId => minf.ModelInstances != null && minf.ModelInstances.Count > 0
        ? minf.ModelInstances[0].ModelId.Value
        : 0;

    public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected) =>
        Draw(renderer, world, color, uvAnimOffset, isSelected, visited: null);

    void IModelResourceAdapter.Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected, HashSet<uint> visited) =>
        Draw(renderer, world, color, uvAnimOffset, isSelected, visited);

    internal void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected, HashSet<uint> visited)
    {
        var instances = minf.ModelInstances;
        cache.Draw(
            AssetID,
            host.IsSelected,
            renderer,
            world,
            color,
            uvAnimOffset,
            isSelected,
            visited,
            instances,
            instances?.Count ?? 0,
            GetInstanceModelId);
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
        cache.GetDrawPasses(AssetID, renderer, visited, minf.ModelInstances, minf.ModelInstances?.Count ?? 0, GetInstanceModelId);

    public void ApplyScale(Vector3 factor)
    {
        var parameters = minf.Parameters;
        if (parameters == null)
            return;

        uint scaleHash = (uint)EMinfParamType.ScaleModel;
        for (int i = 0; i < parameters.Count; i++)
        {
            var param = parameters[i];
            if (param != null && (uint)param.HashId == scaleHash)
            {
                Vector3 prev = MinfScaleParameterCodec.ParseScaleVector(param.Value);
                Vector3 next = new Vector3(prev.X * factor.X, prev.Y * factor.Y, prev.Z * factor.Z);
                string formatted = MinfScaleParameterCodec.FormatScaleVector(next);
                param.Value = formatted;
                UpdateCachedTransform(formatted, next);
                return;
            }
        }

        string newFormatted = MinfScaleParameterCodec.FormatScaleVector(factor);
        parameters.Add(new ModelInfoParameter
        {
            HashId = scaleHash,
            Value = newFormatted
        });
        UpdateCachedTransform(newFormatted, factor);
    }

    public AssetMODL ResolveExportableModl(AssetRenderer renderer) =>
        ResolveExportableModl(renderer, visited: null);

    AssetMODL IModelResourceAdapter.ResolveExportableModl(AssetRenderer renderer, HashSet<uint> visited) =>
        ResolveExportableModl(renderer, visited);

    internal AssetMODL ResolveExportableModl(AssetRenderer renderer, HashSet<uint> visited) =>
        cache.ResolveExportableModl(AssetID, PrimaryModelId, renderer, visited);

    private void UpdateCachedTransform(string scaleValue, Vector3 scale)
    {
        if (!MinfScaleParameterCodec.IsFiniteVector(scale))
            scale = Vector3.One;

        cachedScaleValue = scaleValue;
        cachedTransformMatrix = Matrix.Scaling(scale);
        hasCachedTransform = true;
    }

    private string FindScaleParameterValue()
    {
        var parameters = minf.Parameters;
        if (parameters == null)
            return null;

        uint scaleHash = (uint)EMinfParamType.ScaleModel;
        for (int i = 0; i < parameters.Count; i++)
        {
            var param = parameters[i];
            if (param != null && (uint)param.HashId == scaleHash)
                return param.Value;
        }

        return null;
    }
}
