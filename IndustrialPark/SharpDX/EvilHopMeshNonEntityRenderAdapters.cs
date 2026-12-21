using EvilHop.Assets;
using IndustrialPark.Archives;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Color = SharpDX.Color;

namespace IndustrialPark;

public sealed class EvilHopNgmsRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner, ITrackedGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly NavigationMeshAsset ngms;
    private GpuResourceRegistry gpuResources;
    private SharpMesh registeredMesh;
    private Vector3[] vertices = Array.Empty<Vector3>();
    private int[] indices = Array.Empty<int>();
    private int indexCount;
    private bool hasBuiltGeometry;
    private GeometrySignature lastGeometrySignature;
    private bool lastBuiltWithDevice;
    private int buildCount;

    private readonly record struct GeometrySignature(
        int SubMeshCount,
        int TotalVertexCount,
        int TotalTriangleCount,
        ulong Hash1,
        ulong Hash2);

    public EvilHopNgmsRenderAdapter(AssetHost host, NavigationMeshAsset ngms, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.ngms = ngms ?? throw new ArgumentNullException(nameof(ngms));
        this.gpuResources = gpuResources;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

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
        ulong h1 = 14695981039346656037UL;
        ulong h2 = 0x9E3779B97F4A7C15UL;

        Mix(ref h1, ref h2, (uint)subMeshCount);

        for (int s = 0; s < subMeshCount; s++)
        {
            var subMesh = subMeshes[s];
            if (subMesh == null)
            {
                Mix(ref h1, ref h2, 0xFFFFFFFFu);
                continue;
            }

            var subVerts = subMesh.Vertices;
            int subVertCount = subVerts?.Count ?? -1;
            Mix(ref h1, ref h2, (uint)subVertCount);
            if (subVertCount > 0)
            {
                totalVertices = checked(totalVertices + subVertCount);
                for (int i = 0; i < subVertCount; i++)
                {
                    var v = subVerts[i];
                    Mix(ref h1, ref h2, (uint)BitConverter.SingleToInt32Bits(v.X));
                    Mix(ref h1, ref h2, (uint)BitConverter.SingleToInt32Bits(v.Y));
                    Mix(ref h1, ref h2, (uint)BitConverter.SingleToInt32Bits(v.Z));
                }
            }

            var subTris = subMesh.Triangles;
            int subTriCount = subTris?.Count ?? -1;
            Mix(ref h1, ref h2, (uint)subTriCount);
            if (subTriCount > 0)
            {
                totalTriangles = checked(totalTriangles + subTriCount);
                for (int i = 0; i < subTriCount; i++)
                {
                    var tri = subTris[i];
                    uint packed = (uint)tri.A | ((uint)tri.B << 10) | ((uint)tri.C << 20);
                    Mix(ref h1, ref h2, packed);
                }
            }
        }

        return new GeometrySignature(subMeshCount, totalVertices, totalTriangles, h1, h2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Mix(ref ulong h1, ref ulong h2, uint value)
    {
        unchecked
        {
            h1 ^= value;
            h1 *= 1099511628211UL;
            h2 = (h2 ^ (value + 0x9E3779B9u)) * 0xBF58476D1CE4E5B9UL;
            h2 ^= h2 >> 27;
        }
    }

    private void ClearGeometryCache()
    {
        hasBuiltGeometry = false;
        lastGeometrySignature = default;
        lastBuiltWithDevice = false;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        gpuResources = renderer?.GpuResources ?? gpuResources;
        bool hasDevice = renderer?.device != null;

        var signature = ComputeGeometrySignature(ngms.SubMeshes, out int totalVertices, out int totalTriangles);

        if (hasBuiltGeometry && signature == lastGeometrySignature)
        {
            bool hasValidGeometry = indexCount > 0 && vertices.Length > 0;
            if (!hasValidGeometry)
            {
                if (System.Threading.Volatile.Read(ref registeredMesh) == null)
                    return;
            }
            else if (!hasDevice)
            {
                return;
            }
            else if (lastBuiltWithDevice && MeshRenderAdapterHelpers.IsOwnedMeshRegistered(gpuResources, ref registeredMesh, host.AssetID))
            {
                return;
            }
        }

        buildCount++;

        if (totalVertices == 0)
        {
            vertices = Array.Empty<Vector3>();
            indices = Array.Empty<int>();
            indexCount = 0;
            boundingBox = new BoundingBox();
            MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, host.AssetID);
            hasBuiltGeometry = true;
            lastGeometrySignature = signature;
            lastBuiltWithDevice = hasDevice;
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

        hasBuiltGeometry = true;
        lastGeometrySignature = signature;
        lastBuiltWithDevice = hasDevice;
    }

    internal void TrackCurrentMeshIfUnset(GpuResourceRegistry fallbackRegistry = null) =>
        MeshRenderAdapterHelpers.TrackCurrentMeshIfUnset(ref gpuResources, ref registeredMesh, host.AssetID, fallbackRegistry);

    void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry) =>
        TrackCurrentMeshIfUnset(fallbackRegistry);

    void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources() => ReleaseGpuResources();

    public void ReleaseGpuResources()
    {
        ClearGeometryCache();
        MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, host.AssetID);
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        ClearGeometryCache();
        CalculateTransformation(renderer);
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

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, boundingBox.Center);

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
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

public sealed class EvilHopGrsmRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner, ITrackedGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly GrassMeshAsset grsm;
    private GpuResourceRegistry gpuResources;
    private SharpMesh registeredMesh;
    private List<Vector3> vertices;
    private List<Triangle> triangles;
    private bool hasBuiltGeometry;
    private GeometrySignature lastGeometrySignature;
    private bool lastBuiltWithDevice;
    private int buildCount;

    private readonly record struct GeometrySignature(
        int VertexCount,
        int FaceCount,
        ulong Hash1,
        ulong Hash2);

    public EvilHopGrsmRenderAdapter(AssetHost host, GrassMeshAsset grsm, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.grsm = grsm ?? throw new ArgumentNullException(nameof(grsm));
        this.gpuResources = gpuResources;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    internal int BuildCount => buildCount;
    internal IReadOnlyList<Vector3> BuiltVertices => vertices;
    internal IReadOnlyList<Triangle> BuiltTriangles => triangles;

    private static GeometrySignature ComputeGeometrySignature(
        IList<GrassMeshAsset.Vertex> grsmVertices,
        IList<GrassMeshAsset.Face> grsmFaces)
    {
        int vertexCount = grsmVertices?.Count ?? -1;
        int faceCount = grsmFaces?.Count ?? -1;

        ulong h1 = 14695981039346656037UL;
        ulong h2 = 0x9E3779B97F4A7C15UL;

        Mix(ref h1, ref h2, (uint)vertexCount);
        Mix(ref h1, ref h2, (uint)faceCount);

        if (vertexCount > 0)
        {
            if (grsmVertices is List<GrassMeshAsset.Vertex> vertList)
            {
                var vertSpan = CollectionsMarshal.AsSpan(vertList);
                for (int i = 0; i < vertSpan.Length; i++)
                {
                    ref readonly var v = ref vertSpan[i];
                    var p = v.Position;
                    Mix(ref h1, ref h2, (uint)BitConverter.SingleToInt32Bits(p.X));
                    Mix(ref h1, ref h2, (uint)BitConverter.SingleToInt32Bits(p.Y));
                    Mix(ref h1, ref h2, (uint)BitConverter.SingleToInt32Bits(p.Z));
                    uint rgba = (uint)v.Color.R | ((uint)v.Color.G << 8) | ((uint)v.Color.B << 16) | ((uint)v.Color.A << 24);
                    Mix(ref h1, ref h2, rgba);
                }
            }
            else
            {
                for (int i = 0; i < vertexCount; i++)
                {
                    var v = grsmVertices[i];
                    var p = v.Position;
                    Mix(ref h1, ref h2, (uint)BitConverter.SingleToInt32Bits(p.X));
                    Mix(ref h1, ref h2, (uint)BitConverter.SingleToInt32Bits(p.Y));
                    Mix(ref h1, ref h2, (uint)BitConverter.SingleToInt32Bits(p.Z));
                    uint rgba = (uint)v.Color.R | ((uint)v.Color.G << 8) | ((uint)v.Color.B << 16) | ((uint)v.Color.A << 24);
                    Mix(ref h1, ref h2, rgba);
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
                    Mix(ref h1, ref h2, (uint)f.VertexA | ((uint)f.VertexB << 16));
                    Mix(ref h1, ref h2, f.VertexC);
                }
            }
            else
            {
                for (int i = 0; i < faceCount; i++)
                {
                    var f = grsmFaces[i];
                    Mix(ref h1, ref h2, (uint)f.VertexA | ((uint)f.VertexB << 16));
                    Mix(ref h1, ref h2, f.VertexC);
                }
            }
        }

        return new GeometrySignature(vertexCount, faceCount, h1, h2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Mix(ref ulong h1, ref ulong h2, uint value)
    {
        unchecked
        {
            h1 ^= value;
            h1 *= 1099511628211UL;
            h2 = (h2 ^ (value + 0x9E3779B9u)) * 0xBF58476D1CE4E5B9UL;
            h2 ^= h2 >> 27;
        }
    }

    private void ClearGeometryCache()
    {
        hasBuiltGeometry = false;
        lastGeometrySignature = default;
        lastBuiltWithDevice = false;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        gpuResources = renderer?.GpuResources ?? gpuResources;
        bool hasDevice = renderer?.device != null;

        var grsmVertices = grsm.Vertices;
        var grsmFaces = grsm.Faces;
        var signature = ComputeGeometrySignature(grsmVertices, grsmFaces);

        if (hasBuiltGeometry && signature == lastGeometrySignature)
        {
            bool hasValidGeometry = triangles != null && triangles.Count > 0 && vertices != null && vertices.Count > 0;
            if (!hasValidGeometry)
            {
                if (System.Threading.Volatile.Read(ref registeredMesh) == null)
                    return;
            }
            else if (!hasDevice)
            {
                return;
            }
            else if (lastBuiltWithDevice && MeshRenderAdapterHelpers.IsOwnedMeshRegistered(gpuResources, ref registeredMesh, host.AssetID))
            {
                return;
            }
        }

        buildCount++;

        int vertexCount = grsmVertices?.Count ?? 0;
        int faceCount = grsmFaces?.Count ?? 0;

        if (vertexCount == 0)
        {
            boundingBox = new BoundingBox();
            vertices = new List<Vector3>(0);
            triangles = new List<Triangle>(0);
            MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, host.AssetID);
            hasBuiltGeometry = true;
            lastGeometrySignature = signature;
            lastBuiltWithDevice = hasDevice;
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

        hasBuiltGeometry = true;
        lastGeometrySignature = signature;
        lastBuiltWithDevice = hasDevice;
    }

    internal void TrackCurrentMeshIfUnset(GpuResourceRegistry fallbackRegistry = null) =>
        MeshRenderAdapterHelpers.TrackCurrentMeshIfUnset(ref gpuResources, ref registeredMesh, host.AssetID, fallbackRegistry);

    void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry) =>
        TrackCurrentMeshIfUnset(fallbackRegistry);

    void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources() => ReleaseGpuResources();

    public void ReleaseGpuResources()
    {
        ClearGeometryCache();
        MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, host.AssetID);
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        ClearGeometryCache();
        CalculateTransformation(renderer);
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

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, boundingBox.Center);

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, triangles, vertices, Matrix.Identity);
        return null;
    }
}

public sealed class EvilHopDtrkRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner, ITrackedGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly DashTrackAsset dtrk;
    private GpuResourceRegistry gpuResources;
    private SharpMesh registeredMesh;
    private List<Vector3> vertices;
    private List<Triangle> triangles;

    public EvilHopDtrkRenderAdapter(AssetHost host, DashTrackAsset dtrk, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.dtrk = dtrk ?? throw new ArgumentNullException(nameof(dtrk));
        this.gpuResources = gpuResources;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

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

    internal void TrackCurrentMeshIfUnset(GpuResourceRegistry fallbackRegistry = null) =>
        MeshRenderAdapterHelpers.TrackCurrentMeshIfUnset(ref gpuResources, ref registeredMesh, host.AssetID, fallbackRegistry);

    void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry) =>
        TrackCurrentMeshIfUnset(fallbackRegistry);

    void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources() => ReleaseGpuResources();

    public void ReleaseGpuResources() => MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, host.AssetID);
    public void RebuildGpuResources(SharpRenderer renderer) => CalculateTransformation(renderer);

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

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, boundingBox.Center);

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, triangles, vertices, Matrix.Identity);
        return null;
    }
}
