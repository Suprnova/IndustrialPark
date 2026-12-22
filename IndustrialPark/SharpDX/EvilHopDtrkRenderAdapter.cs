using EvilHop.Assets;
using IndustrialPark.Archives;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Color = SharpDX.Color;

namespace IndustrialPark;

public sealed class EvilHopDtrkRenderAdapter : EvilHopMeshRenderAdapterBase
{
    private readonly DashTrackAsset dtrk;
    private List<Vector3> vertices;
    private List<Triangle> triangles;
    private int buildCount;

    public EvilHopDtrkRenderAdapter(AssetHost host, DashTrackAsset dtrk, GpuResourceRegistry gpuResources = null)
        : base(host, gpuResources)
    {
        this.dtrk = dtrk ?? throw new ArgumentNullException(nameof(dtrk));
    }

    internal int BuildCount => buildCount;
    internal IReadOnlyList<Vector3> BuiltVertices => vertices;
    internal IReadOnlyList<Triangle> BuiltTriangles => triangles;

    private static GeometrySignature ComputeGeometrySignature(
        IReadOnlyList<System.Numerics.Vector3> sourceVertices,
        IReadOnlyList<DashTrackAsset.Triangle> sourceTriangles)
    {
        int vertexCount = sourceVertices?.Count ?? -1;
        int triangleCount = sourceTriangles?.Count ?? -1;

        var hasher = EvilHopGeometryHasher.Create();
        hasher.Mix((uint)vertexCount);
        hasher.Mix((uint)triangleCount);

        if (vertexCount > 0)
        {
            if (sourceVertices is List<System.Numerics.Vector3> vertList)
            {
                var vertSpan = CollectionsMarshal.AsSpan(vertList);
                for (int i = 0; i < vertSpan.Length; i++)
                {
                    ref readonly var v = ref vertSpan[i];
                    hasher.MixSingle(v.X);
                    hasher.MixSingle(v.Y);
                    hasher.MixSingle(v.Z);
                }
            }
            else
            {
                for (int i = 0; i < vertexCount; i++)
                {
                    var v = sourceVertices[i];
                    hasher.MixSingle(v.X);
                    hasher.MixSingle(v.Y);
                    hasher.MixSingle(v.Z);
                }
            }
        }

        if (triangleCount > 0)
        {
            if (sourceTriangles is List<DashTrackAsset.Triangle> triList)
            {
                var triSpan = CollectionsMarshal.AsSpan(triList);
                for (int i = 0; i < triSpan.Length; i++)
                {
                    ref readonly var tri = ref triSpan[i];
                    hasher.Mix((uint)tri.VertexA | ((uint)tri.VertexB << 16));
                    hasher.Mix(tri.VertexC);
                    hasher.MixSingle(tri.U.X);
                    hasher.MixSingle(tri.U.Y);
                    hasher.MixSingle(tri.U.Z);
                    hasher.MixSingle(tri.V.X);
                    hasher.MixSingle(tri.V.Y);
                    hasher.MixSingle(tri.V.Z);
                }
            }
            else
            {
                for (int i = 0; i < triangleCount; i++)
                {
                    var tri = sourceTriangles[i];
                    hasher.Mix((uint)tri.VertexA | ((uint)tri.VertexB << 16));
                    hasher.Mix(tri.VertexC);
                    hasher.MixSingle(tri.U.X);
                    hasher.MixSingle(tri.U.Y);
                    hasher.MixSingle(tri.U.Z);
                    hasher.MixSingle(tri.V.X);
                    hasher.MixSingle(tri.V.Y);
                    hasher.MixSingle(tri.V.Z);
                }
            }
        }

        return new GeometrySignature(vertexCount, triangleCount, 0, hasher.Hash1, hasher.Hash2);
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
            int sourceVertexCount = sourceVertices.Count;
            for (int i = 0; i < sourceVertexCount; i++)
            {
                var v = sourceVertices[i];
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
            int sourceTriangleCount = sourceTriangles.Count;
            for (int i = 0; i < sourceTriangleCount; i++)
            {
                var tri = sourceTriangles[i];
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
        gpuResources = renderer?.GpuResources ?? gpuResources;
        bool hasDevice = renderer?.device != null;

        var dtrkVertices = dtrk.Vertices;
        var dtrkTriangles = dtrk.Triangles;
        var signature = ComputeGeometrySignature(dtrkVertices, dtrkTriangles);

        bool hasValidGeometry = triangles != null && triangles.Count > 0 && vertices != null && vertices.Count > 0;
        if (CanReuseCachedGeometry(in signature, hasValidGeometry, hasDevice))
            return;

        buildCount++;

        int vertexCount = dtrkVertices?.Count ?? 0;
        if (vertexCount == 0)
        {
            boundingBox = new BoundingBox();
            vertices = new List<Vector3>(0);
            triangles = new List<Triangle>(0);
            MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, host.AssetID);
            RecordBuiltGeometry(in signature, hasDevice);
            return;
        }

        var (verticesCT, builtTriangles, builtBoundingBox) = BuildGeometry(dtrkVertices, dtrkTriangles);
        triangles = builtTriangles;
        boundingBox = builtBoundingBox;

        var builtVertices = new List<Vector3>(verticesCT.Count);
        for (int i = 0; i < verticesCT.Count; i++)
            builtVertices.Add((Vector3)verticesCT[i].Position);
        vertices = builtVertices;

        if (triangles.Count == 0)
        {
            MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, host.AssetID);
        }
        else if (hasDevice)
        {
            MeshRenderAdapterHelpers.UploadOrReleaseTriangleListMesh(
                renderer,
                ref gpuResources,
                ref registeredMesh,
                host.AssetID,
                verticesCT,
                triangles,
                renderer?.arrowDefault);
        }

        RecordBuiltGeometry(in signature, hasDevice);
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
