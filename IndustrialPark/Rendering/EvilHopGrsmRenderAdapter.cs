using EvilHop.Assets;
using IndustrialPark.Archives;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Color = SharpDX.Color;

namespace IndustrialPark.Rendering;

public sealed class EvilHopGrsmRenderAdapter : EvilHopMeshRenderAdapterBase
{
    private readonly GrassMeshAsset grsm;
    private List<Vector3> vertices;
    private List<Triangle> triangles;
    private int buildCount;

    public EvilHopGrsmRenderAdapter(AssetHost host, GrassMeshAsset grsm, GpuResourceRegistry gpuResources = null)
        : base(host, gpuResources)
    {
        this.grsm = grsm ?? throw new ArgumentNullException(nameof(grsm));
    }

    internal int BuildCount => buildCount;
    internal IReadOnlyList<Vector3> BuiltVertices => vertices;
    internal IReadOnlyList<Triangle> BuiltTriangles => triangles;

    private static GeometrySignature ComputeGeometrySignature(
        IList<GrassMeshAsset.Vertex> grsmVertices,
        IList<GrassMeshAsset.Face> grsmFaces)
    {
        int vertexCount = grsmVertices?.Count ?? -1;
        int faceCount = grsmFaces?.Count ?? -1;

        var hasher = EvilHopGeometryHasher.Create();
        hasher.Mix((uint)vertexCount);
        hasher.Mix((uint)faceCount);

        if (vertexCount > 0)
        {
            if (grsmVertices is List<GrassMeshAsset.Vertex> vertList)
            {
                var vertSpan = CollectionsMarshal.AsSpan(vertList);
                for (int i = 0; i < vertSpan.Length; i++)
                {
                    ref readonly var v = ref vertSpan[i];
                    var p = v.Position;
                    hasher.MixSingle(p.X);
                    hasher.MixSingle(p.Y);
                    hasher.MixSingle(p.Z);
                    uint rgba = (uint)v.Color.R | ((uint)v.Color.G << 8) | ((uint)v.Color.B << 16) | ((uint)v.Color.A << 24);
                    hasher.Mix(rgba);
                }
            }
            else
            {
                for (int i = 0; i < vertexCount; i++)
                {
                    var v = grsmVertices[i];
                    var p = v.Position;
                    hasher.MixSingle(p.X);
                    hasher.MixSingle(p.Y);
                    hasher.MixSingle(p.Z);
                    uint rgba = (uint)v.Color.R | ((uint)v.Color.G << 8) | ((uint)v.Color.B << 16) | ((uint)v.Color.A << 24);
                    hasher.Mix(rgba);
                }
            }
        }

        if (faceCount > 0)
        {
            if (grsmFaces is List<GrassMeshAsset.Face> faceList)
            {
                var faceSpan = CollectionsMarshal.AsSpan(faceList);
                for (int i = 0; i < faceSpan.Length; i++)
                {
                    ref readonly var f = ref faceSpan[i];
                    hasher.Mix((uint)f.VertexA | ((uint)f.VertexB << 16));
                    hasher.Mix(f.VertexC);
                }
            }
            else
            {
                for (int i = 0; i < faceCount; i++)
                {
                    var f = grsmFaces[i];
                    hasher.Mix((uint)f.VertexA | ((uint)f.VertexB << 16));
                    hasher.Mix(f.VertexC);
                }
            }
        }

        return new GeometrySignature(vertexCount, faceCount, 0, hasher.Hash1, hasher.Hash2);
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        gpuResources = renderer?.GpuResources ?? gpuResources;
        bool hasDevice = renderer?.device != null;

        var grsmVertices = grsm.Vertices;
        var grsmFaces = grsm.Faces;
        var signature = ComputeGeometrySignature(grsmVertices, grsmFaces);

        bool hasValidGeometry = triangles != null && triangles.Count > 0 && vertices != null && vertices.Count > 0;
        if (CanReuseCachedGeometry(in signature, hasValidGeometry, hasDevice))
            return;

        buildCount++;

        int vertexCount = grsmVertices?.Count ?? 0;
        int faceCount = grsmFaces?.Count ?? 0;

        if (vertexCount == 0)
        {
            boundingBox = new BoundingBox();
            vertices = new List<Vector3>(0);
            triangles = new List<Triangle>(0);
            MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, host.AssetID);
            RecordBuiltGeometry(in signature, hasDevice);
            return;
        }

        var first = grsmVertices[0].Position;
        var min = new Vector3(first.X, first.Y, first.Z);
        var max = min;

        var newVertices = new List<Vector3>(vertexCount);
        var verticesCT = hasDevice ? new VertexColoredTextured[vertexCount] : null;

        for (int i = 0; i < vertexCount; i++)
        {
            var v = grsmVertices[i];
            var p = v.Position;
            var position = new Vector3(p.X, p.Y, p.Z);
            if (position.X > max.X) max.X = position.X;
            if (position.Y > max.Y) max.Y = position.Y;
            if (position.Z > max.Z) max.Z = position.Z;
            if (position.X < min.X) min.X = position.X;
            if (position.Y < min.Y) min.Y = position.Y;
            if (position.Z < min.Z) min.Z = position.Z;

            newVertices.Add(position);
            if (verticesCT != null)
            {
                verticesCT[i] = new VertexColoredTextured(
                    position,
                    Vector2.Zero,
                    new Color(v.Color.R, v.Color.G, v.Color.B, v.Color.A));
            }
        }

        boundingBox = new BoundingBox(min, max);
        vertices = newVertices;

        var newTriangles = new List<Triangle>(faceCount);
        if (grsmFaces != null)
        {
            for (int i = 0; i < faceCount; i++)
            {
                var f = grsmFaces[i];
                if (!MeshRenderAdapterHelpers.IsTriangleInRange(f.VertexA, f.VertexB, f.VertexC, vertexCount))
                    continue;

                newTriangles.Add(new Triangle
                {
                    vertex1 = f.VertexA,
                    vertex2 = f.VertexB,
                    vertex3 = f.VertexC
                });
            }
        }

        triangles = newTriangles;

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
                renderer?.whiteDefault);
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
            host.IsSelected);
    }

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, triangles, vertices, Matrix.Identity);
        return null;
    }
}
