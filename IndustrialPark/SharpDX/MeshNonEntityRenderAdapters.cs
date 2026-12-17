using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Color = SharpDX.Color;

namespace IndustrialPark;

public sealed class NgmsRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetNGMS ngms;
    private GpuResourceRegistry gpuResources;
    private List<WireVector> vertices = new();
    private List<int> indices = new();
    private RenderData.UvAnimRenderData renderData;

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
                int offset = newVertices.Count;
                foreach (var vertex in subMesh.Vertices)
                {
                    Vector3 position = vertex;
                    min = Vector3.Min(min, position);
                    max = Vector3.Max(max, position);
                    newVertices.Add(position);
                    coloredVertices.Add(new VertexColoredTextured(position, Vector2.Zero, Color.White));
                }
                foreach (var triangle in subMesh.Triangles)
                {
                    if (triangle.A >= subMesh.Vertices.Length || triangle.B >= subMesh.Vertices.Length ||
                        triangle.C >= subMesh.Vertices.Length)
                        throw new InvalidDataException("Navigation mesh triangle references a missing vertex.");
                    newIndices.Add(offset + triangle.A);
                    newIndices.Add(offset + triangle.B);
                    newIndices.Add(offset + triangle.C);
                }
            }
        }

        vertices = newVertices;
        indices = newIndices;
        boundingBox = vertices.Count == 0 ? new BoundingBox() : new BoundingBox(min, max);

        if (renderer?.device != null)
        {
            gpuResources = renderer.GpuResources ?? gpuResources;
            if (indices.Count != 0)
            {
                var mesh = SharpMesh.Create(renderer.device, coloredVertices.ToArray(), indices.ToArray(),
                    new List<SharpSubSet> { new SharpSubSet(0, indices.Count, renderer.whiteDefault) },
                    SharpDX.Direct3D.PrimitiveTopology.TriangleList);
                renderer.GpuResources.SetMesh(ngms.assetID, mesh);
            }
            else
            {
                renderer.GpuResources.ReleaseMesh(ngms.assetID);
            }
        }
    }

    public void ReleaseGpuResources() => gpuResources?.ReleaseMesh(ngms.assetID);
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

        renderData.worldViewProjection = renderer.viewProjection;
        renderData.UvAnimOffset = Vector4.Zero;
        renderData.Color = ngms.isSelected ? renderer.selectedObjectColor : Vector4.One;
        renderData.Color.W = 0.5f;
        renderer.tintedBuffer.UpdateValue(renderData);
        renderer.device.SetVertexShaderConstantBuffer(renderer.tintedBuffer.Buffer);
        renderer.tintedShader.Apply();
        renderer.device.SetBlendStateAlphaBlend();
        renderer.device.UpdateAllStates();
        renderer.device.DrawOverlayMesh(mesh, renderer.WireframeWidgets && !renderer.isDrawingSelectionMask && !ngms.isSelected);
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

public sealed class GrsmRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetGRSM grsm;
    private GpuResourceRegistry gpuResources;
    private List<Vector3> vertices;
    private List<Triangle> triangles;
    private RenderData.UvAnimRenderData renderData;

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

        if (renderer?.device != null)
        {
            gpuResources = renderer.GpuResources ?? gpuResources;
            if (triangles.Count > 0 && verticesCT.Count > 0)
            {
                var indices = new List<int>(triangles.Count * 3);
                foreach (var t in triangles)
                {
                    indices.Add(t.vertex1);
                    indices.Add(t.vertex2);
                    indices.Add(t.vertex3);
                }

                var mesh = SharpMesh.Create(renderer.device, verticesCT.ToArray(), indices.ToArray(),
                    new List<SharpSubSet> { new SharpSubSet(0, indices.Count, renderer.whiteDefault) },
                    SharpDX.Direct3D.PrimitiveTopology.TriangleList);
                renderer.GpuResources.SetMesh(grsm.assetID, mesh);
            }
            else
            {
                renderer.GpuResources.ReleaseMesh(grsm.assetID);
            }
        }
    }

    public void ReleaseGpuResources() => gpuResources?.ReleaseMesh(grsm.assetID);
    public void RebuildGpuResources(SharpRenderer renderer) => CalculateTransformation(renderer);

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWithFrustum(renderer, grsm.isSelected, grsm.isInvisible, IsAssetHidden(renderer, AssetType.GrassMesh), ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var mesh = renderer?.GpuResources?.GetMesh(grsm.assetID);
        if (mesh == null)
            return;

        renderData.worldViewProjection = renderer.viewProjection;
        renderData.UvAnimOffset = Vector4.Zero;
        renderData.Color = grsm.isSelected ? renderer.selectedObjectColor : Vector4.One;

        renderer.tintedBuffer.UpdateValue(renderData);
        renderer.device.SetVertexShaderConstantBuffer(renderer.tintedBuffer.Buffer);
        renderer.tintedShader.Apply();

        renderer.device.SetBlendStateAlphaBlend();
        renderer.device.UpdateAllStates();

        mesh.Draw(renderer.device);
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

public sealed class DtrkRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetDTRK dtrk;
    private GpuResourceRegistry gpuResources;
    private List<Vector3> vertices;
    private List<Triangle> triangles;
    private RenderData.UvAnimRenderData renderData;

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

        var triangles = new List<Triangle>(sourceTriangles?.Length ?? 0);
        if (sourceTriangles != null)
        {
            foreach (var T in sourceTriangles)
            {
                var t = new Triangle
                {
                    vertex1 = ResolveCornerVertex(verticesCT, T.Vertex1, T.U1, T.V1),
                    vertex2 = ResolveCornerVertex(verticesCT, T.Vertex2, T.U2, T.V2),
                    vertex3 = ResolveCornerVertex(verticesCT, T.Vertex3, T.U3, T.V3)
                };
                triangles.Add(t);
            }
        }

        return (verticesCT, triangles, boundingBox);
    }

    private static ushort ResolveCornerVertex(List<VertexColoredTextured> verticesCT, ushort vertexIndex, float u, float vCoord)
    {
        var v = verticesCT[vertexIndex];
        if (v.Color.A == 0)
        {
            v.TextureCoordinate.X = u;
            v.TextureCoordinate.Y = vCoord;
            v.Color.A = 255;
            verticesCT[vertexIndex] = v;
            return vertexIndex;
        }

        if (v.TextureCoordinate.X != u || v.TextureCoordinate.Y != vCoord)
        {
            v.TextureCoordinate.X = u;
            v.TextureCoordinate.Y = vCoord;
            ushort splitIndex = (ushort)verticesCT.Count;
            verticesCT.Add(v);
            return splitIndex;
        }

        return vertexIndex;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var (verticesCT, builtTriangles, builtBoundingBox) = BuildGeometry(dtrk.Vertices, dtrk.Triangles);
        triangles = builtTriangles;
        boundingBox = builtBoundingBox;
        vertices = verticesCT.Select(v => (Vector3)v.Position).ToList();

        if (renderer?.device != null)
        {
            gpuResources = renderer.GpuResources ?? gpuResources;
            if (triangles.Count > 0 && verticesCT.Count > 0)
            {
                var indices = new List<int>(triangles.Count * 3);
                foreach (var t in triangles)
                {
                    indices.Add(t.vertex1);
                    indices.Add(t.vertex2);
                    indices.Add(t.vertex3);
                }

                var mesh = SharpMesh.Create(renderer.device, verticesCT.ToArray(), indices.ToArray(),
                    new List<SharpSubSet> { new SharpSubSet(0, indices.Count, renderer.arrowDefault) },
                    SharpDX.Direct3D.PrimitiveTopology.TriangleList);
                renderer.GpuResources.SetMesh(dtrk.assetID, mesh);
            }
            else
            {
                renderer.GpuResources.ReleaseMesh(dtrk.assetID);
            }
        }
    }

    public void ReleaseGpuResources() => gpuResources?.ReleaseMesh(dtrk.assetID);
    public void RebuildGpuResources(SharpRenderer renderer) => CalculateTransformation(renderer);

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWithFrustum(renderer, dtrk.isSelected, dtrk.isInvisible, IsAssetHidden(renderer, AssetType.DashTrack), ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var mesh = renderer?.GpuResources?.GetMesh(dtrk.assetID);
        if (mesh == null)
            return;

        renderData.worldViewProjection = renderer.viewProjection;
        renderData.UvAnimOffset = Vector4.Zero;
        renderData.Color = dtrk.isSelected ? renderer.selectedObjectColor : Vector4.One;
        renderData.Color.W = 0.5f;

        renderer.tintedBuffer.UpdateValue(renderData);
        renderer.device.SetVertexShaderConstantBuffer(renderer.tintedBuffer.Buffer);
        renderer.tintedShader.Apply();

        renderer.device.SetBlendStateAlphaBlend();
        renderer.device.UpdateAllStates();

        mesh.Draw(renderer.device);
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
