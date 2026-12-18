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

            Vector3 scale = ParseScaleVector(currentScaleValue);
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
                Vector3 next = new Vector3(prev.X * factor.X, prev.Y * factor.Y, prev.Z * factor.Z);
                string formatted = VectorToParam(next);
                param.Value = formatted;
                UpdateCachedTransform(formatted, next);
                return;
            }
        }

        string newFormatted = VectorToParam(factor);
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
        if (!float.IsFinite(scale.X) || !float.IsFinite(scale.Y) || !float.IsFinite(scale.Z))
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

    internal static Vector3 ParseScaleVector(string paramValue)
    {
        if (string.IsNullOrWhiteSpace(paramValue))
            return Vector3.One;

        ReadOnlySpan<char> span = paramValue.AsSpan().Trim().Trim("{}");
        int firstComma = span.IndexOf(',');
        if (firstComma < 0)
            return Vector3.One;

        ReadOnlySpan<char> firstToken = span.Slice(0, firstComma);
        ReadOnlySpan<char> rest = span.Slice(firstComma + 1);
        int secondComma = rest.IndexOf(',');
        if (secondComma < 0)
            return Vector3.One;

        ReadOnlySpan<char> secondToken = rest.Slice(0, secondComma);
        ReadOnlySpan<char> afterSecond = rest.Slice(secondComma + 1);
        int thirdComma = afterSecond.IndexOf(',');
        ReadOnlySpan<char> thirdToken = thirdComma >= 0 ? afterSecond.Slice(0, thirdComma) : afterSecond;

        if (!TryParseFiniteFloat(firstToken, out float x) ||
            !TryParseFiniteFloat(secondToken, out float y) ||
            !TryParseFiniteFloat(thirdToken, out float z))
        {
            return Vector3.One;
        }

        return new Vector3(x, y, z);
    }

    private static bool TryParseFiniteFloat(ReadOnlySpan<char> token, out float value) =>
        float.TryParse(token.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        float.IsFinite(value);
}
