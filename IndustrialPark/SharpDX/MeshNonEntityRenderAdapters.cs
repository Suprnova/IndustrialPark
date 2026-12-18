using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using Color = SharpDX.Color;

namespace IndustrialPark;

public sealed class NgmsRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner, ITrackedGpuResourceOwner
{
    private readonly AssetNGMS ngms;
    private GpuResourceRegistry gpuResources;
    private SharpMesh registeredMesh;
    private List<WireVector> vertices = new();
    private List<int> indices = new();

    public NgmsRenderAdapter(AssetNGMS ngms, GpuResourceRegistry gpuResources = null)
    {
        this.ngms = ngms ?? throw new ArgumentNullException(nameof(ngms));
        this.gpuResources = gpuResources;
    }

    public override uint AssetID => ngms.assetID;
    public override object TargetAsset => ngms;
    public override bool IsSelected => ngms.isSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var coloredVertices = new List<VertexColoredTextured>();
        var newVertices = new List<WireVector>();
        var newIndices = new List<int>();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);

        if (ngms.SubMeshes != null)
        {
            foreach (var subMesh in ngms.SubMeshes)
            {
                if (subMesh == null)
                    continue;

                int offset = newVertices.Count;
                int subMeshVertexCount = subMesh.Vertices?.Length ?? 0;
                if (subMesh.Vertices != null)
                {
                    foreach (var vertex in subMesh.Vertices)
                    {
                        Vector3 position = vertex;
                        min = Vector3.Min(min, position);
                        max = Vector3.Max(max, position);
                        newVertices.Add(position);
                        coloredVertices.Add(new VertexColoredTextured(position, Vector2.Zero, Color.White));
                    }
                }
                if (subMesh.Triangles != null)
                {
                    foreach (var triangle in subMesh.Triangles)
                    {
                        MeshRenderAdapterHelpers.TryAppendTriangleIndices(
                            newIndices,
                            offset,
                            triangle.A,
                            triangle.B,
                            triangle.C,
                            subMeshVertexCount);
                    }
                }
            }
        }

        vertices = newVertices;
        indices = newIndices;
        boundingBox = vertices.Count == 0 ? new BoundingBox() : new BoundingBox(min, max);

        MeshRenderAdapterHelpers.UploadOrReleaseTriangleListMesh(
            renderer,
            ref gpuResources,
            ref registeredMesh,
            ngms.assetID,
            coloredVertices,
            indices,
            renderer?.whiteDefault);
    }

    internal void TrackCurrentMeshIfUnset(GpuResourceRegistry fallbackRegistry = null) =>
        MeshRenderAdapterHelpers.TrackCurrentMeshIfUnset(ref gpuResources, ref registeredMesh, ngms.assetID, fallbackRegistry);

    void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry) =>
        TrackCurrentMeshIfUnset(fallbackRegistry);

    void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources() => ReleaseGpuResources();

    public void ReleaseGpuResources() => MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, ngms.assetID);
    public void RebuildGpuResources(SharpRenderer renderer) => CalculateTransformation(renderer);

    public override bool ShouldDraw(SharpRenderer renderer)
    {
        bool hasMesh = renderer?.GpuResources?.GetMesh(ngms.assetID) != null;
        if (!hasMesh && renderer?.device != null)
            return false;
        if (!hasMesh && indices.Count == 0)
            return false;

        bool hidden = IsAssetHidden(renderer, AssetType.NavigationMesh);
        return (ngms.isSelected || (!hidden && !ngms.isInvisible)) && renderer.frustum.Intersects(ref boundingBox);
    }

    public override void Draw(SharpRenderer renderer)
    {
        var mesh = renderer?.GpuResources?.GetMesh(ngms.assetID);
        if (mesh == null)
            return;

        MeshRenderAdapterHelpers.DrawTintedTransparentMesh(
            renderer,
            mesh,
            ngms.isSelected,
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
        for (int i = 0; i < indices.Count; i += 3)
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

public sealed class GrsmRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner, ITrackedGpuResourceOwner
{
    private readonly AssetGRSM grsm;
    private GpuResourceRegistry gpuResources;
    private SharpMesh registeredMesh;
    private List<Vector3> vertices;
    private List<Triangle> triangles;

    public GrsmRenderAdapter(AssetGRSM grsm, GpuResourceRegistry gpuResources = null)
    {
        this.grsm = grsm ?? throw new ArgumentNullException(nameof(grsm));
        this.gpuResources = gpuResources;
    }

    public override uint AssetID => grsm.assetID;
    public override object TargetAsset => grsm;
    public override bool IsSelected => grsm.isSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        if (grsm.Vertices == null || grsm.Vertices.Length == 0)
            boundingBox = new BoundingBox();
        else
            boundingBox = new BoundingBox(
                new Vector3(grsm.Vertices[0].X, grsm.Vertices[0].Y, grsm.Vertices[0].Z),
                new Vector3(grsm.Vertices[0].X, grsm.Vertices[0].Y, grsm.Vertices[0].Z));

        var verticesCT = new List<VertexColoredTextured>(grsm.Vertices?.Length ?? 0);
        if (grsm.Vertices != null)
        {
            foreach (var v in grsm.Vertices)
            {
                if (v.X > boundingBox.Maximum.X) boundingBox.Maximum.X = v.X;
                if (v.Y > boundingBox.Maximum.Y) boundingBox.Maximum.Y = v.Y;
                if (v.Z > boundingBox.Maximum.Z) boundingBox.Maximum.Z = v.Z;
                if (v.X < boundingBox.Minimum.X) boundingBox.Minimum.X = v.X;
                if (v.Y < boundingBox.Minimum.Y) boundingBox.Minimum.Y = v.Y;
                if (v.Z < boundingBox.Minimum.Z) boundingBox.Minimum.Z = v.Z;

                verticesCT.Add(new VertexColoredTextured(
                    new Vector3(v.X, v.Y, v.Z),
                    new Vector2(0, 0),
                    new Color(v.Color.R, v.Color.G, v.Color.B, v.Color.A)));
            }
        }

        triangles = new List<Triangle>(grsm.Triangles?.Length ?? 0);
        if (grsm.Triangles != null)
        {
            foreach (var t in grsm.Triangles)
            {
                if (!MeshRenderAdapterHelpers.IsTriangleInRange(t.Vertex1, t.Vertex2, t.Vertex3, verticesCT.Count))
                    continue;

                triangles.Add(new Triangle
                {
                    vertex1 = t.Vertex1,
                    vertex2 = t.Vertex2,
                    vertex3 = t.Vertex3,
                });
            }
        }

        vertices = new List<Vector3>(verticesCT.Count);
        foreach (var v in verticesCT)
            vertices.Add((Vector3)v.Position);

        MeshRenderAdapterHelpers.UploadOrReleaseTriangleListMesh(
            renderer,
            ref gpuResources,
            ref registeredMesh,
            grsm.assetID,
            verticesCT,
            triangles,
            renderer?.whiteDefault);
    }

    internal void TrackCurrentMeshIfUnset(GpuResourceRegistry fallbackRegistry = null) =>
        MeshRenderAdapterHelpers.TrackCurrentMeshIfUnset(ref gpuResources, ref registeredMesh, grsm.assetID, fallbackRegistry);

    void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry) =>
        TrackCurrentMeshIfUnset(fallbackRegistry);

    void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources() => ReleaseGpuResources();

    public void ReleaseGpuResources() => MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, grsm.assetID);
    public void RebuildGpuResources(SharpRenderer renderer) => CalculateTransformation(renderer);

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWithFrustum(renderer, grsm.isSelected, grsm.isInvisible, IsAssetHidden(renderer, AssetType.GrassMesh), ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var mesh = renderer?.GpuResources?.GetMesh(grsm.assetID);
        if (mesh == null)
            return;

        MeshRenderAdapterHelpers.DrawTintedTransparentMesh(
            renderer,
            mesh,
            grsm.isSelected);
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

public sealed class DtrkRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner, ITrackedGpuResourceOwner
{
    private readonly AssetDTRK dtrk;
    private GpuResourceRegistry gpuResources;
    private SharpMesh registeredMesh;
    private List<Vector3> vertices;
    private List<Triangle> triangles;

    public DtrkRenderAdapter(AssetDTRK dtrk, GpuResourceRegistry gpuResources = null)
    {
        this.dtrk = dtrk ?? throw new ArgumentNullException(nameof(dtrk));
        this.gpuResources = gpuResources;
    }

    public override uint AssetID => dtrk.assetID;
    public override object TargetAsset => dtrk;
    public override bool IsSelected => dtrk.isSelected;

    internal static (List<VertexColoredTextured> Vertices, List<Triangle> Triangles, BoundingBox BoundingBox) BuildGeometry(
        WireVector[] sourceVertices,
        DashTrackTriangle[] sourceTriangles)
    {
        BoundingBox boundingBox;
        if (sourceVertices == null || sourceVertices.Length == 0)
            boundingBox = new BoundingBox();
        else
            boundingBox = new BoundingBox(
                new Vector3(sourceVertices[0].X, sourceVertices[0].Y, sourceVertices[0].Z),
                new Vector3(sourceVertices[0].X, sourceVertices[0].Y, sourceVertices[0].Z));

        var verticesCT = new List<VertexColoredTextured>(sourceVertices?.Length ?? 0);
        if (sourceVertices != null)
        {
            foreach (var v in sourceVertices)
            {
                if (v.X > boundingBox.Maximum.X) boundingBox.Maximum.X = v.X;
                if (v.Y > boundingBox.Maximum.Y) boundingBox.Maximum.Y = v.Y;
                if (v.Z > boundingBox.Maximum.Z) boundingBox.Maximum.Z = v.Z;
                if (v.X < boundingBox.Minimum.X) boundingBox.Minimum.X = v.X;
                if (v.Y < boundingBox.Minimum.Y) boundingBox.Minimum.Y = v.Y;
                if (v.Z < boundingBox.Minimum.Z) boundingBox.Minimum.Z = v.Z;

                verticesCT.Add(new VertexColoredTextured(new Vector3(v.X, v.Y, v.Z), new Vector2(0, 0), new Color(255, 255, 255, 0)));
            }
        }

        int initialVertexCount = verticesCT.Count;
        var triangles = new List<Triangle>(sourceTriangles?.Length ?? 0);
        if (sourceTriangles != null)
        {
            foreach (var T in sourceTriangles)
            {
                if (!MeshRenderAdapterHelpers.IsTriangleInRange(T.Vertex1, T.Vertex2, T.Vertex3, initialVertexCount))
                    continue;

                var t = new Triangle
                {
                    vertex1 = MeshRenderAdapterHelpers.ResolveDtrkCornerVertex(verticesCT, T.Vertex1, T.U1, T.V1),
                    vertex2 = MeshRenderAdapterHelpers.ResolveDtrkCornerVertex(verticesCT, T.Vertex2, T.U2, T.V2),
                    vertex3 = MeshRenderAdapterHelpers.ResolveDtrkCornerVertex(verticesCT, T.Vertex3, T.U3, T.V3)
                };
                triangles.Add(t);
            }
        }

        return (verticesCT, triangles, boundingBox);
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
            dtrk.assetID,
            verticesCT,
            triangles,
            renderer?.arrowDefault);
    }

    internal void TrackCurrentMeshIfUnset(GpuResourceRegistry fallbackRegistry = null) =>
        MeshRenderAdapterHelpers.TrackCurrentMeshIfUnset(ref gpuResources, ref registeredMesh, dtrk.assetID, fallbackRegistry);

    void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry) =>
        TrackCurrentMeshIfUnset(fallbackRegistry);

    void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources() => ReleaseGpuResources();

    public void ReleaseGpuResources() => MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, dtrk.assetID);
    public void RebuildGpuResources(SharpRenderer renderer) => CalculateTransformation(renderer);

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWithFrustum(renderer, dtrk.isSelected, dtrk.isInvisible, IsAssetHidden(renderer, AssetType.DashTrack), ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var mesh = renderer?.GpuResources?.GetMesh(dtrk.assetID);
        if (mesh == null)
            return;

        MeshRenderAdapterHelpers.DrawTintedTransparentMesh(
            renderer,
            mesh,
            dtrk.isSelected,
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
