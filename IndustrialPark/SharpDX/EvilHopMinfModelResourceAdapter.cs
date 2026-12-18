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

    public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected) =>
        Draw(renderer, world, color, uvAnimOffset, isSelected, visited: null);

    void IModelResourceAdapter.Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected, HashSet<uint> visited) =>
        Draw(renderer, world, color, uvAnimOffset, isSelected, visited);

    internal void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected, HashSet<uint> visited)
    {
        bool ownsVisited = visited == null;
        visited ??= EntityRenderAdapterHelpers.RentMinfVisited();
        bool added = false;

        try
        {
            added = visited.Add(AssetID);
            if (!added)
                return;

            bool noneDrawn = true;
            var instances = minf.ModelInstances;
            if (instances != null && instances.Count > 0)
            {
                if (AssetMINF.drawOnlyFirst || instances.Count == 1)
                {
                    var modelAdapter = ResolvePrimaryModelAdapter(renderer?.Assets);
                    if (modelAdapter != null && !visited.Contains(modelAdapter.AssetID))
                    {
                        modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected || host.IsSelected, visited);
                        noneDrawn = false;
                    }
                }
                else
                {
                    var adapters = ResolveAllModelAdapters(renderer?.Assets);
                    for (int i = 0; i < adapters.Length; i++)
                    {
                        var modelAdapter = adapters[i];
                        if (modelAdapter != null && !visited.Contains(modelAdapter.AssetID))
                        {
                            modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected || host.IsSelected, visited);
                            noneDrawn = false;
                        }
                    }
                }
            }
            if (noneDrawn && renderer?.device != null)
                renderer.DrawCube(world, isSelected || host.IsSelected);
        }
        finally
        {
            if (ownsVisited)
                EntityRenderAdapterHelpers.ReturnMinfVisited(visited);
            else if (added)
                visited.Remove(AssetID);
        }
    }

    public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
        GetRenderWareModelFile(rendererA, visited: null);

    RenderWareModelFile IModelResourceAdapter.GetRenderWareModelFile(AssetRenderer rendererA, HashSet<uint> visited) =>
        GetRenderWareModelFile(rendererA, visited);

    internal RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA, HashSet<uint> visited)
    {
        if (rendererA == null)
            return null;

        bool ownsVisited = visited == null;
        visited ??= EntityRenderAdapterHelpers.RentMinfVisited();
        bool added = false;

        try
        {
            added = visited.Add(AssetID);
            if (!added)
                return null;

            var modelAdapter = ResolvePrimaryModelAdapter(rendererA);
            return modelAdapter != null
                ? modelAdapter.GetRenderWareModelFile(rendererA, visited)
                : null;
        }
        finally
        {
            if (ownsVisited)
                EntityRenderAdapterHelpers.ReturnMinfVisited(visited);
            else if (added)
                visited.Remove(AssetID);
        }
    }

    public bool SpecialBlendMode(SharpRenderer renderer) =>
        SpecialBlendMode(renderer, visited: null);

    bool IModelResourceAdapter.SpecialBlendMode(SharpRenderer renderer, HashSet<uint> visited) =>
        SpecialBlendMode(renderer, visited);

    internal bool SpecialBlendMode(SharpRenderer renderer, HashSet<uint> visited)
    {
        bool ownsVisited = visited == null;
        visited ??= EntityRenderAdapterHelpers.RentMinfVisited();
        bool added = false;

        try
        {
            added = visited.Add(AssetID);
            if (!added)
                return true;

            var modelAdapter = ResolvePrimaryModelAdapter(renderer?.Assets);
            return modelAdapter != null && modelAdapter.SpecialBlendMode(renderer, visited);
        }
        finally
        {
            if (ownsVisited)
                EntityRenderAdapterHelpers.ReturnMinfVisited(visited);
            else if (added)
                visited.Remove(AssetID);
        }
    }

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

    internal AssetMODL ResolveExportableModl(AssetRenderer renderer, HashSet<uint> visited)
    {
        if (renderer == null)
            return null;

        bool ownsVisited = visited == null;
        visited ??= EntityRenderAdapterHelpers.RentMinfVisited();
        bool added = false;

        try
        {
            added = visited.Add(AssetID);
            if (!added)
                return null;

            var referencedAdapter = ResolvePrimaryModelAdapter(renderer);
            return referencedAdapter?.ResolveExportableModl(renderer, visited);
        }
        finally
        {
            if (ownsVisited)
                EntityRenderAdapterHelpers.ReturnMinfVisited(visited);
            else if (added)
                visited.Remove(AssetID);
        }
    }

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
