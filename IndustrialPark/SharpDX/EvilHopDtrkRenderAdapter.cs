using EvilHop.Assets;
using IndustrialPark.Archives;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using Color = SharpDX.Color;

namespace IndustrialPark;

public sealed class EvilHopDtrkRenderAdapter : EvilHopMeshRenderAdapterBase
{
    private readonly DashTrackAsset dtrk;
    private List<Vector3> vertices;
    private List<Triangle> triangles;

    public EvilHopDtrkRenderAdapter(AssetHost host, DashTrackAsset dtrk, GpuResourceRegistry gpuResources = null)
        : base(host, gpuResources)
    {
        this.dtrk = dtrk ?? throw new ArgumentNullException(nameof(dtrk));
    }

    internal static (List<VertexColoredTextured> Vertices, List<Triangle> Triangles, BoundingBox BoundingBox) BuildGeometry(
        IReadOnlyList<System.Numerics.Vector3> sourceVertices,
        IReadOnlyList<DashTrackAsset.Triangle> sourceTriangles)
    {
        BoundingBox builtBoundingBox;
        if (sourceVertices == null || sourceVertices.Count == 0)
            builtBoundingBox = new BoundingBox();
        else
        {
            var first = sourceVertices[0];
            builtBoundingBox = new BoundingBox(new Vector3(first.X, first.Y, first.Z), new Vector3(first.X, first.Y, first.Z));
        }

        var verticesCT = new List<VertexColoredTextured>(sourceVertices?.Count ?? 0);
        if (sourceVertices != null)
        {
            foreach (var v in sourceVertices)
            {
                if (v.X > builtBoundingBox.Maximum.X) builtBoundingBox.Maximum.X = v.X;
                if (v.Y > builtBoundingBox.Maximum.Y) builtBoundingBox.Maximum.Y = v.Y;
                if (v.Z > builtBoundingBox.Maximum.Z) builtBoundingBox.Maximum.Z = v.Z;
                if (v.X < builtBoundingBox.Minimum.X) builtBoundingBox.Minimum.X = v.X;
                if (v.Y < builtBoundingBox.Minimum.Y) builtBoundingBox.Minimum.Y = v.Y;
                if (v.Z < builtBoundingBox.Minimum.Z) builtBoundingBox.Minimum.Z = v.Z;

                verticesCT.Add(new VertexColoredTextured(new Vector3(v.X, v.Y, v.Z), Vector2.Zero, new Color(255, 255, 255, 0)));
            }
        }

        int initialVertexCount = verticesCT.Count;
        var builtTriangles = new List<Triangle>(sourceTriangles?.Count ?? 0);
        if (sourceTriangles != null)
        {
            foreach (var tri in sourceTriangles)
            {
                if (!MeshRenderAdapterHelpers.IsTriangleInRange(tri.VertexA, tri.VertexB, tri.VertexC, initialVertexCount))
                    continue;

                var t = new Triangle
                {
                    vertex1 = MeshRenderAdapterHelpers.ResolveDtrkCornerVertex(verticesCT, tri.VertexA, tri.U.X, tri.V.X),
                    vertex2 = MeshRenderAdapterHelpers.ResolveDtrkCornerVertex(verticesCT, tri.VertexB, tri.U.Y, tri.V.Y),
                    vertex3 = MeshRenderAdapterHelpers.ResolveDtrkCornerVertex(verticesCT, tri.VertexC, tri.U.Z, tri.V.Z)
                };

                builtTriangles.Add(t);
            }
        }

        return (verticesCT, builtTriangles, builtBoundingBox);
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var (verticesCT, builtTriangles, builtBoundingBox) = BuildGeometry(dtrk.Vertices, dtrk.Triangles);
        triangles = builtTriangles;
        boundingBox = builtBoundingBox;
        vertices = verticesCT.Select(v => (Vector3)v.Position).ToList();

        MeshRenderAdapterHelpers.UploadOrReleaseTriangleListMesh(
            renderer,
            ref gpuResources,
            ref registeredMesh,
            host.AssetID,
            verticesCT,
            triangles,
            renderer?.arrowDefault);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWithFrustum(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var mesh = renderer?.GpuResources?.GetMesh(host.AssetID);
        if (mesh == null)
            return;

        MeshRenderAdapterHelpers.DrawTintedTransparentMesh(
            renderer,
            mesh,
            host.IsSelected,
            alphaOverride: 0.5f);
    }

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, triangles, vertices, Matrix.Identity);
        return null;
    }
}
