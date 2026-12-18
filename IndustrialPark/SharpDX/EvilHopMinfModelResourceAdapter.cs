using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace IndustrialPark;

public sealed class EvilHopMinfModelResourceAdapter : IModelResourceAdapter
{
    private static readonly Func<IList<ModelInfoAsset.Instance>, int, uint> GetInstanceModelId =
        static (instances, index) => instances[index].ModelId.Value;

    private readonly AssetHost host;
    private readonly ModelInfoAsset minf;
    private readonly MinfModelAdapterCache cache = new();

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

    public void ApplyScale(Vector3 factor)
    {
        var parameters = minf.Parameters;
        if (parameters == null)
            return;

        static string VectorToParam(Vector3 v) =>
            string.Format(CultureInfo.InvariantCulture, "{{ {0:.0###########}, {1:.0###########}, {2:.0###########} }}", v.X, v.Y, v.Z);

        uint scaleHash = (uint)EMinfParamType.ScaleModel;
        for (int i = 0; i < parameters.Count; i++)
        {
            var param = parameters[i];
            if (param != null && (uint)param.HashId == scaleHash)
            {
                Vector3 prev = ParseScaleVector(param.Value);
                param.Value = VectorToParam(new Vector3(prev.X * factor.X, prev.Y * factor.Y, prev.Z * factor.Z));
                return;
            }
        }

        parameters.Add(new ModelInfoParameter
        {
            HashId = scaleHash,
            Value = VectorToParam(factor)
        });
    }

    public AssetMODL ResolveExportableModl(AssetRenderer renderer) =>
        ResolveExportableModl(renderer, visited: null);

    AssetMODL IModelResourceAdapter.ResolveExportableModl(AssetRenderer renderer, HashSet<uint> visited) =>
        ResolveExportableModl(renderer, visited);

    internal AssetMODL ResolveExportableModl(AssetRenderer renderer, HashSet<uint> visited) =>
        cache.ResolveExportableModl(AssetID, PrimaryModelId, renderer, visited);

    private Vector3 GetScaleParameter()
    {
        var parameters = minf.Parameters;
        if (parameters == null)
            return Vector3.One;

        uint scaleHash = (uint)EMinfParamType.ScaleModel;
        foreach (var param in parameters)
        {
            if (param != null && (uint)param.HashId == scaleHash)
                return ParseScaleVector(param.Value);
        }

        return Vector3.One;
    }

    internal static Vector3 ParseScaleVector(string paramValue)
    {
        if (string.IsNullOrWhiteSpace(paramValue))
            return Vector3.One;

        string[] tokens = paramValue.Trim().Trim('{', '}').Split(',');
        if (tokens.Length < 3)
            return Vector3.One;

        if (!TryParseFiniteFloat(tokens[0], out float x) ||
            !TryParseFiniteFloat(tokens[1], out float y) ||
            !TryParseFiniteFloat(tokens[2], out float z))
        {
            return Vector3.One;
        }

        return new Vector3(x, y, z);
    }

    private static bool TryParseFiniteFloat(string token, out float value) =>
        float.TryParse(token.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        float.IsFinite(value);
}
