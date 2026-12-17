using EvilHop.Assets;
using IndustrialPark.Archives;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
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
                if (subMesh == null)
                    continue;

                int offset = newVertices.Count;
                int subMeshVertexCount = subMesh.Vertices?.Count ?? 0;
                if (subMesh.Vertices != null)
                {
                    foreach (var vertex in subMesh.Vertices)
                    {
                        var position = new Vector3(vertex.X, vertex.Y, vertex.Z);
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
                        if (triangle.A >= subMeshVertexCount || triangle.B >= subMeshVertexCount ||
                            triangle.C >= subMeshVertexCount)
                            continue;

                        newIndices.Add(offset + triangle.A);
                        newIndices.Add(offset + triangle.B);
                        newIndices.Add(offset + triangle.C);
                    }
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
                if (f.VertexA >= verticesCT.Count || f.VertexB >= verticesCT.Count || f.VertexC >= verticesCT.Count)
                    continue;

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
                if (tri.VertexA >= initialVertexCount || tri.VertexB >= initialVertexCount || tri.VertexC >= initialVertexCount)
                    continue;

                var t = new Triangle
                {
                    vertex1 = ResolveCornerVertex(verticesCT, tri.VertexA, tri.U.X, tri.V.X),
                    vertex2 = ResolveCornerVertex(verticesCT, tri.VertexB, tri.U.Y, tri.V.Y),
                    vertex3 = ResolveCornerVertex(verticesCT, tri.VertexC, tri.U.Z, tri.V.Z)
                };

                builtTriangles.Add(t);
            }
        }

        return (verticesCT, builtTriangles, builtBoundingBox);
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
