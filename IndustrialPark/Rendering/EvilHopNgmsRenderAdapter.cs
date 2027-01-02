using EvilHop.Assets;
using IndustrialPark.Archives;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Color = SharpDX.Color;

namespace IndustrialPark.Rendering;

public sealed class EvilHopNgmsRenderAdapter : EvilHopMeshRenderAdapterBase
{
    private readonly NavigationMeshAsset ngms;
    private Vector3[] vertices = Array.Empty<Vector3>();
    private int[] indices = Array.Empty<int>();
    private int indexCount;
    private int buildCount;

    public EvilHopNgmsRenderAdapter(AssetHost host, NavigationMeshAsset ngms, GpuResourceRegistry gpuResources = null)
        : base(host, gpuResources)
    {
        this.ngms = ngms ?? throw new ArgumentNullException(nameof(ngms));
    }

    internal int BuildCount => buildCount;
    internal ReadOnlySpan<Vector3> BuiltVertices => vertices;
    internal ReadOnlySpan<int> BuiltIndices => indices.AsSpan(0, indexCount);

    private static GeometrySignature ComputeGeometrySignature(
        IList<NavigationMeshAsset.SubMesh> subMeshes,
        out int totalVertices,
        out int totalTriangles)
    {
        totalVertices = 0;
        totalTriangles = 0;

        if (subMeshes == null)
            return new GeometrySignature(-1, 0, 0, 0UL, 0UL);

        int subMeshCount = subMeshes.Count;
        var hasher = EvilHopGeometryHasher.Create();
        hasher.Mix((uint)subMeshCount);

        for (int s = 0; s < subMeshCount; s++)
        {
            var subMesh = subMeshes[s];
            if (subMesh == null)
            {
                hasher.Mix(0xFFFFFFFFu);
                continue;
            }

            var subVerts = subMesh.Vertices;
            int subVertCount = subVerts?.Count ?? -1;
            hasher.Mix((uint)subVertCount);
            if (subVertCount > 0)
            {
                totalVertices = checked(totalVertices + subVertCount);
                for (int i = 0; i < subVertCount; i++)
                {
                    var v = subVerts[i];
                    hasher.MixSingle(v.X);
                    hasher.MixSingle(v.Y);
                    hasher.MixSingle(v.Z);
                }
            }

            var subTris = subMesh.Triangles;
            int subTriCount = subTris?.Count ?? -1;
            hasher.Mix((uint)subTriCount);
            if (subTriCount > 0)
            {
                totalTriangles = checked(totalTriangles + subTriCount);
                for (int i = 0; i < subTriCount; i++)
                {
                    var tri = subTris[i];
                    MixTriangleIndices(ref hasher, tri.A, tri.B, tri.C);
                }
            }
        }

        return new GeometrySignature(subMeshCount, totalVertices, totalTriangles, hasher.Hash1, hasher.Hash2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void MixTriangleIndices(ref EvilHopGeometryHasher hasher, int a, int b, int c)
    {
        hasher.Mix((uint)a);
        hasher.Mix((uint)b);
        hasher.Mix((uint)c);
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        gpuResources = renderer?.GpuResources ?? gpuResources;
        bool hasDevice = renderer?.device != null;

        var signature = ComputeGeometrySignature(ngms.SubMeshes, out int totalVertices, out int totalTriangles);
        bool hasValidGeometry = indexCount > 0 && vertices.Length > 0;
        if (CanReuseCachedGeometry(in signature, hasValidGeometry, hasDevice))
            return;

        buildCount++;

        if (totalVertices == 0)
        {
            vertices = Array.Empty<Vector3>();
            indices = Array.Empty<int>();
            indexCount = 0;
            boundingBox = new BoundingBox();
            MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, host.AssetID);
            RecordBuiltGeometry(in signature, hasDevice);
            return;
        }

        var newVertices = new Vector3[totalVertices];
        var coloredVertices = hasDevice ? new VertexColoredTextured[totalVertices] : null;
        var newIndices = totalTriangles > 0 ? new int[checked(totalTriangles * 3)] : Array.Empty<int>();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);

        int vertexWrite = 0;
        int indexWrite = 0;

        var subMeshes = ngms.SubMeshes;
        for (int s = 0; s < subMeshes.Count; s++)
        {
            var subMesh = subMeshes[s];
            if (subMesh == null)
                continue;

            int offset = vertexWrite;
            var subVerts = subMesh.Vertices;
            int subMeshVertexCount = subVerts?.Count ?? 0;
            if (subVerts != null)
            {
                for (int i = 0; i < subMeshVertexCount; i++)
                {
                    var vertex = subVerts[i];
                    var position = new Vector3(vertex.X, vertex.Y, vertex.Z);
                    min = Vector3.Min(min, position);
                    max = Vector3.Max(max, position);
                    newVertices[vertexWrite] = position;
                    if (coloredVertices != null)
                        coloredVertices[vertexWrite] = new VertexColoredTextured(position, Vector2.Zero, Color.White);
                    vertexWrite++;
                }
            }

            var subTris = subMesh.Triangles;
            if (subTris != null)
            {
                int subTriCount = subTris.Count;
                for (int i = 0; i < subTriCount; i++)
                {
                    var triangle = subTris[i];
                    if (MeshRenderAdapterHelpers.IsTriangleInRange(triangle.A, triangle.B, triangle.C, subMeshVertexCount))
                    {
                        newIndices[indexWrite++] = offset + triangle.A;
                        newIndices[indexWrite++] = offset + triangle.B;
                        newIndices[indexWrite++] = offset + triangle.C;
                    }
                }
            }
        }

        vertices = newVertices;
        indices = newIndices;
        indexCount = indexWrite;
        boundingBox = new BoundingBox(min, max);

        if (indexCount == 0)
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
                coloredVertices.AsSpan(0, vertexWrite),
                newIndices.AsSpan(0, indexCount),
                renderer?.whiteDefault);
        }

        RecordBuiltGeometry(in signature, hasDevice);
    }

    public override bool ShouldDraw(SharpRenderer renderer)
    {
        bool hasMesh = renderer?.GpuResources?.GetMesh(host.AssetID) != null;
        if (!hasMesh && renderer?.device != null)
            return false;
        if (!hasMesh && indexCount == 0)
            return false;

        bool hidden = IsAssetHidden(renderer, host);
        return (host.IsSelected || (!hidden && !host.IsInvisible)) && renderer.frustum.Intersects(ref boundingBox);
    }

    public override void Draw(SharpRenderer renderer)
    {
        var mesh = renderer?.GpuResources?.GetMesh(host.AssetID);
        if (mesh == null)
            return;

        MeshRenderAdapterHelpers.DrawTintedTransparentMesh(
            renderer,
            mesh,
            host.IsSelected,
            alphaOverride: 0.5f,
            useOverlay: true);
    }

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer) || !ray.Intersects(ref boundingBox))
            return null;

        float? closest = null;
        for (int i = 0; i < indexCount; i += 3)
        {
            Vector3 a = vertices[indices[i]];
            Vector3 b = vertices[indices[i + 1]];
            Vector3 c = vertices[indices[i + 2]];
            if (ray.Intersects(ref a, ref b, ref c, out float distance) && (closest == null || distance < closest))
                closest = distance;
        }
        return closest;
    }
}
