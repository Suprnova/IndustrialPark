using EvilHop.Assets;
using IndustrialPark.Archives;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Color = SharpDX.Color;

namespace IndustrialPark;

public sealed class EvilHopNgmsRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly NavigationMeshAsset ngms;
    private GpuResourceRegistry gpuResources;
    private List<Vector3> vertices = new();
    private List<int> indices = new();
    private RenderData.UvAnimRenderData renderData;

    public EvilHopNgmsRenderAdapter(AssetHost host, NavigationMeshAsset ngms, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.ngms = ngms ?? throw new ArgumentNullException(nameof(ngms));
        this.gpuResources = gpuResources;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var coloredVertices = new List<VertexColoredTextured>();
        var newVertices = new List<Vector3>();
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
                    var position = new Vector3(vertex.X, vertex.Y, vertex.Z);
                    min = Vector3.Min(min, position);
                    max = Vector3.Max(max, position);
                    newVertices.Add(position);
                    coloredVertices.Add(new VertexColoredTextured(position, Vector2.Zero, Color.White));
                }

                foreach (var triangle in subMesh.Triangles)
                {
                    if (triangle.A >= subMesh.Vertices.Count || triangle.B >= subMesh.Vertices.Count ||
                        triangle.C >= subMesh.Vertices.Count)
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
                renderer.GpuResources.SetMesh(host.AssetID, mesh);
            }
            else
            {
                renderer.GpuResources.ReleaseMesh(host.AssetID);
            }
        }
    }

    public void ReleaseGpuResources() => gpuResources?.ReleaseMesh(host.AssetID);
    public void RebuildGpuResources(SharpRenderer renderer) => CalculateTransformation(renderer);

    public override bool ShouldDraw(SharpRenderer renderer)
    {
        bool hasMesh = renderer?.GpuResources?.GetMesh(host.AssetID) != null;
        if (!hasMesh && renderer?.device != null)
            return false;
        if (!hasMesh && indices.Count == 0)
            return false;

        bool hidden = IsAssetHidden(renderer, host);
        return (host.IsSelected || (!hidden && !host.IsInvisible)) && renderer.frustum.Intersects(ref boundingBox);
    }

    public override void Draw(SharpRenderer renderer)
    {
        var mesh = renderer?.GpuResources?.GetMesh(host.AssetID);
        if (mesh == null)
            return;

        renderData.worldViewProjection = renderer.viewProjection;
        renderData.UvAnimOffset = Vector4.Zero;
        renderData.Color = host.IsSelected ? renderer.selectedObjectColor : Vector4.One;
        renderData.Color.W = 0.5f;
        renderer.tintedBuffer.UpdateValue(renderData);
        renderer.device.SetVertexShaderConstantBuffer(renderer.tintedBuffer.Buffer);
        renderer.tintedShader.Apply();
        renderer.device.SetBlendStateAlphaBlend();
        renderer.device.UpdateAllStates();
        renderer.device.DrawOverlayMesh(mesh, renderer.WireframeWidgets && !renderer.isDrawingSelectionMask && !host.IsSelected);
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

public sealed class EvilHopGrsmRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly GrassMeshAsset grsm;
    private GpuResourceRegistry gpuResources;
    private List<Vector3> vertices;
    private List<Triangle> triangles;
    private RenderData.UvAnimRenderData renderData;

    public EvilHopGrsmRenderAdapter(AssetHost host, GrassMeshAsset grsm, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.grsm = grsm ?? throw new ArgumentNullException(nameof(grsm));
        this.gpuResources = gpuResources;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        if (grsm.Vertices == null || grsm.Vertices.Count == 0)
            boundingBox = new BoundingBox();
        else
        {
            var first = grsm.Vertices[0].Position;
            boundingBox = new BoundingBox(new Vector3(first.X, first.Y, first.Z), new Vector3(first.X, first.Y, first.Z));
        }

        var verticesCT = new List<VertexColoredTextured>(grsm.Vertices?.Count ?? 0);
        if (grsm.Vertices != null)
        {
            foreach (var v in grsm.Vertices)
            {
                var p = v.Position;
                if (p.X > boundingBox.Maximum.X) boundingBox.Maximum.X = p.X;
                if (p.Y > boundingBox.Maximum.Y) boundingBox.Maximum.Y = p.Y;
                if (p.Z > boundingBox.Maximum.Z) boundingBox.Maximum.Z = p.Z;
                if (p.X < boundingBox.Minimum.X) boundingBox.Minimum.X = p.X;
                if (p.Y < boundingBox.Minimum.Y) boundingBox.Minimum.Y = p.Y;
                if (p.Z < boundingBox.Minimum.Z) boundingBox.Minimum.Z = p.Z;

                verticesCT.Add(new VertexColoredTextured(
                    new Vector3(p.X, p.Y, p.Z),
                    Vector2.Zero,
                    new Color(v.Color.R, v.Color.G, v.Color.B, v.Color.A)));
            }
        }

        triangles = new List<Triangle>(grsm.Faces?.Count ?? 0);
        if (grsm.Faces != null)
        {
            foreach (var f in grsm.Faces)
            {
                triangles.Add(new Triangle
                {
                    vertex1 = f.VertexA,
                    vertex2 = f.VertexB,
                    vertex3 = f.VertexC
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
                renderer.GpuResources.SetMesh(host.AssetID, mesh);
            }
            else
            {
                renderer.GpuResources.ReleaseMesh(host.AssetID);
            }
        }
    }

    public void ReleaseGpuResources() => gpuResources?.ReleaseMesh(host.AssetID);
    public void RebuildGpuResources(SharpRenderer renderer) => CalculateTransformation(renderer);

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWithFrustum(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var mesh = renderer?.GpuResources?.GetMesh(host.AssetID);
        if (mesh == null)
            return;

        renderData.worldViewProjection = renderer.viewProjection;
        renderData.UvAnimOffset = Vector4.Zero;
        renderData.Color = host.IsSelected ? renderer.selectedObjectColor : Vector4.One;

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

public sealed class EvilHopDtrkRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly DashTrackAsset dtrk;
    private GpuResourceRegistry gpuResources;
    private List<Vector3> vertices;
    private List<Triangle> triangles;
    private RenderData.UvAnimRenderData renderData;

    public EvilHopDtrkRenderAdapter(AssetHost host, DashTrackAsset dtrk, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.dtrk = dtrk ?? throw new ArgumentNullException(nameof(dtrk));
        this.gpuResources = gpuResources;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        if (dtrk.Vertices == null || dtrk.Vertices.Count == 0)
            boundingBox = new BoundingBox();
        else
        {
            var first = dtrk.Vertices[0];
            boundingBox = new BoundingBox(new Vector3(first.X, first.Y, first.Z), new Vector3(first.X, first.Y, first.Z));
        }

        var verticesCT = new List<VertexColoredTextured>(dtrk.Vertices?.Count ?? 0);
        if (dtrk.Vertices != null)
        {
            foreach (var v in dtrk.Vertices)
            {
                if (v.X > boundingBox.Maximum.X) boundingBox.Maximum.X = v.X;
                if (v.Y > boundingBox.Maximum.Y) boundingBox.Maximum.Y = v.Y;
                if (v.Z > boundingBox.Maximum.Z) boundingBox.Maximum.Z = v.Z;
                if (v.X < boundingBox.Minimum.X) boundingBox.Minimum.X = v.X;
                if (v.Y < boundingBox.Minimum.Y) boundingBox.Minimum.Y = v.Y;
                if (v.Z < boundingBox.Minimum.Z) boundingBox.Minimum.Z = v.Z;

                verticesCT.Add(new VertexColoredTextured(new Vector3(v.X, v.Y, v.Z), Vector2.Zero, new Color(255, 255, 255, 0)));
            }
        }

        triangles = new List<Triangle>(dtrk.Triangles?.Count ?? 0);
        if (dtrk.Triangles != null)
        {
            foreach (var tri in dtrk.Triangles)
            {
                if (tri.VertexA >= verticesCT.Count || tri.VertexB >= verticesCT.Count || tri.VertexC >= verticesCT.Count)
                    continue;

                var t = new Triangle
                {
                    vertex1 = tri.VertexA,
                    vertex2 = tri.VertexB,
                    vertex3 = tri.VertexC
                };

                AssignUv(verticesCT, tri.VertexA, tri.U.X, tri.V.X);
                AssignUv(verticesCT, tri.VertexB, tri.U.Y, tri.V.Y);
                AssignUv(verticesCT, tri.VertexC, tri.U.Z, tri.V.Z);

                triangles.Add(t);
            }
        }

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
                renderer.GpuResources.SetMesh(host.AssetID, mesh);
            }
            else
            {
                renderer.GpuResources.ReleaseMesh(host.AssetID);
            }
        }
    }

    private static void AssignUv(List<VertexColoredTextured> verticesCT, ushort index, float u, float v)
    {
        var vert = verticesCT[index];
        if (vert.Color.A == 0)
        {
            vert.TextureCoordinate = new Vector2(u, v);
            vert.Color.A = 255;
            verticesCT[index] = vert;
        }
    }

    public void ReleaseGpuResources() => gpuResources?.ReleaseMesh(host.AssetID);
    public void RebuildGpuResources(SharpRenderer renderer) => CalculateTransformation(renderer);

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWithFrustum(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var mesh = renderer?.GpuResources?.GetMesh(host.AssetID);
        if (mesh == null)
            return;

        renderData.worldViewProjection = renderer.viewProjection;
        renderData.UvAnimOffset = Vector4.Zero;
        renderData.Color = host.IsSelected ? renderer.selectedObjectColor : Vector4.One;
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
