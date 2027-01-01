using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public interface IRenderContext
{
    SharpDevice Device { get; }
    ShaderResourceView WhiteDefault { get; }
    ITextureProvider TextureProvider { get; }
    SceneStateService SceneState => null;
    AssetFOG Fog { get; set; }
    SceneFogState? ActiveFogState
    {
        get => Fog != null ? SceneFogState.FromLegacy(Fog) : null;
        set { }
    }

    SharpMesh Cone { get; }
    SharpMesh Pyramid { get; }
    SharpMesh Torus { get; }
    SharpMesh Cube { get; }

    ISet<SharpMesh> TrackedMeshes => null;
    SharpDX.Direct3D11.Buffer GizmoVertexBuffer => null;
    SharpDX.Direct3D11.Buffer CamVertexBuffer => null;

    List<Vector3> ConeVertices { get; }
    List<Triangle> ConeTriangles { get; }
    List<Vector3> PyramidVertices { get; }
    List<Triangle> PyramidTriangles { get; }
    List<Vector3> TorusVertices { get; }
    List<Triangle> TorusTriangles { get; }
    List<Vector3> CubeVertices { get; }
    List<Triangle> CubeTriangles { get; }

    void CalculateTransformation(IRenderableAsset asset);
    void SetupAsset(ISetupableAsset asset);

    void CalculateTransformation(IAssetRenderAdapter adapter)
    {
    }

    void CalculateTransformation(uint assetID)
    {
    }

    void CalculateTransformation(AssetHost host)
    {
        if (host == null)
            return;

        if (host.LegacyAsset != null)
            CalculateTransformation(host.LegacyAsset);
        else
            CalculateTransformation(host.AssetID);
    }

    void CalculateTransformation(Asset asset)
    {
        if (asset is IRenderableAsset renderable)
            CalculateTransformation(renderable);
    }

    void SetupAsset(Action<SharpRenderer> setupAction)
    {
    }
}
