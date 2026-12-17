using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Buffer = SharpDX.Direct3D11.Buffer;
using Color = SharpDX.Color;

namespace IndustrialPark;

public sealed class EvilHopCamRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly CameraAsset cam;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public EvilHopCamRenderAdapter(AssetHost host, CameraAsset cam)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.cam = cam ?? throw new ArgumentNullException(nameof(cam));
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        var left = new Vector3(cam.Left.X, cam.Left.Y, cam.Left.Z);
        left.Normalize();
        var up = new Vector3(cam.Up.X, cam.Up.Y, cam.Up.Z);
        up.Normalize();
        var forward = new Vector3(cam.Forward.X, cam.Forward.Y, cam.Forward.Z);
        forward.Normalize();

        var rotation = new Matrix(
            left.X, left.Y, left.Z, 0,
            up.X, up.Y, up.Z, 0,
            forward.X, forward.Y, forward.Z, 0,
            0, 0, 0, 1);

        world = Matrix.Translation(0f, 0f, -0.5f)
            * Matrix.Scaling(new Vector3(4f, 3f, 3f) / 8f)
            * rotation
            * Matrix.Translation(new Vector3(cam.Position.X, cam.Position.Y, cam.Position.Z));

        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return GetDistanceFrom(renderer.Camera.Position) > AssetCAM.CameraWidgetDrawMinDistance;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;
        if (renderer.frustum.Intersects(ref boundingBox))
            return GetDistanceFrom(renderer.Camera.Position) > AssetCAM.CameraWidgetDrawMinDistance;

        return false;
    }

    public void Draw(SharpRenderer renderer)
    {
        renderer.DrawPyramid(world, host.IsSelected, 1f, renderer.colors.camColor);
        var camBuffer = renderer.GpuResources?.GetSharedBuffer(GpuResourceRegistry.CameraLineBufferKey);
        if (camBuffer != null)
            renderer.DrawSpline(camBuffer, 2, world, host.IsSelected ? Vector4.One : renderer.colors.camColor, true);
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, new Vector3(cam.Position.X, cam.Position.Y, cam.Position.Z));
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world);
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class EvilHopWireRenderAdapter : IAssetRenderAdapter, IGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly WireframeAsset wire;
    private GpuResourceRegistry gpuResources;

    public EvilHopWireRenderAdapter(AssetHost host, WireframeAsset wire, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.wire = wire ?? throw new ArgumentNullException(nameof(wire));
        this.gpuResources = gpuResources;
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public Matrix World => Matrix.Identity;

    public void Setup(SharpRenderer renderer)
    {
        if (renderer?.device == null)
            return;

        gpuResources = renderer.GpuResources ?? gpuResources;
        var lineList = new List<Vector3>();
        if (wire.Lines != null && wire.Vertices != null)
        {
            foreach (var l in wire.Lines)
            {
                if (l.Start < wire.Vertices.Count && l.End < wire.Vertices.Count)
                {
                    var v0 = wire.Vertices[l.Start];
                    var v1 = wire.Vertices[l.End];
                    lineList.Add(new Vector3(v0.X, v0.Y, v0.Z));
                    lineList.Add(new Vector3(v1.X, v1.Y, v1.Z));
                }
            }
        }

        if (lineList.Count == 0)
        {
            renderer.GpuResources.ReleaseVertexBuffer(host.AssetID);
            return;
        }

        var buffer = Buffer.Create(renderer.device.Device, BindFlags.VertexBuffer, lineList.ToArray());
        renderer.GpuResources.SetVertexBuffer(host.AssetID, buffer, lineList.Count);
    }

    public void ReleaseGpuResources() => gpuResources?.ReleaseVertexBuffer(host.AssetID);
    public void RebuildGpuResources(SharpRenderer renderer) => Setup(renderer);
    public void CalculateTransformation(SharpRenderer renderer) { }
    public bool ShouldDraw(SharpRenderer renderer) => host.IsSelected;

    public void Draw(SharpRenderer renderer)
    {
        if (renderer.GpuResources != null &&
            renderer.GpuResources.TryGetVertexBuffer(host.AssetID, out var vertexBuffer, out int vertexCount))
        {
            renderer.DrawSpline(vertexBuffer, vertexCount, Matrix.Identity, Color.YellowGreen.ToVector4(), true);
        }
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => false;
    public float GetDistanceFrom(Vector3 position) => position.Length();
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => GetDistanceFrom(cameraPosition);
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }
}

public sealed class EvilHopSplnRenderAdapter : IAssetRenderAdapter, IGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly SplineAsset spln;
    private GpuResourceRegistry gpuResources;
    private BoundingBox boundingBox;

    public EvilHopSplnRenderAdapter(AssetHost host, SplineAsset spln, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.spln = spln ?? throw new ArgumentNullException(nameof(spln));
        this.gpuResources = gpuResources;
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public Matrix World => Matrix.Identity;

    public void Setup(SharpRenderer renderer)
    {
        if (renderer?.device == null)
            return;

        gpuResources = renderer.GpuResources ?? gpuResources;
        var points = spln.ControlPoints;
        if (points == null || points.Count == 0)
        {
            renderer.GpuResources.ReleaseVertexBuffer(host.AssetID);
            return;
        }

        var vertices = new Vector3[points.Count];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new Vector3(points[i].X, points[i].Y, points[i].Z);

        var buffer = Buffer.Create(renderer.device.Device, BindFlags.VertexBuffer, vertices);
        renderer.GpuResources.SetVertexBuffer(host.AssetID, buffer, points.Count);
    }

    public void ReleaseGpuResources() => gpuResources?.ReleaseVertexBuffer(host.AssetID);

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        Setup(renderer);
        CalculateTransformation(renderer);
    }

    public void CalculateTransformation(SharpRenderer renderer)
    {
        var points = spln.ControlPoints;
        if (points == null || points.Count == 0)
        {
            boundingBox = new BoundingBox();
            return;
        }

        var first = new Vector3(points[0].X, points[0].Y, points[0].Z);
        boundingBox = new BoundingBox(first, first);
        foreach (var v in points)
        {
            if (v.X > boundingBox.Maximum.X) boundingBox.Maximum.X = v.X;
            if (v.Y > boundingBox.Maximum.Y) boundingBox.Maximum.Y = v.Y;
            if (v.Z > boundingBox.Maximum.Z) boundingBox.Maximum.Z = v.Z;
            if (v.X < boundingBox.Minimum.X) boundingBox.Minimum.X = v.X;
            if (v.Y < boundingBox.Minimum.Y) boundingBox.Minimum.Y = v.Y;
            if (v.Z < boundingBox.Minimum.Z) boundingBox.Minimum.Z = v.Z;
        }
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
    {
        if (renderer.GpuResources != null &&
            renderer.GpuResources.TryGetVertexBuffer(host.AssetID, out var vertexBuffer, out int vertexCount))
        {
            renderer.DrawSpline(vertexBuffer, vertexCount, Matrix.Identity,
                host.IsSelected ? renderer.selectedObjectColor : Color.YellowGreen.ToVector4(), false);
        }
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => false;
    public float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, boundingBox.Center);
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => GetDistanceFrom(cameraPosition);
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }
}

public sealed class EvilHopNgmsRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly NavigationMeshAsset ngms;
    private GpuResourceRegistry gpuResources;
    private BoundingBox boundingBox;
    private List<Vector3> vertices = new();
    private List<int> indices = new();
    private RenderData.UvAnimRenderData renderData;

    public EvilHopNgmsRenderAdapter(AssetHost host, NavigationMeshAsset ngms, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.ngms = ngms ?? throw new ArgumentNullException(nameof(ngms));
        this.gpuResources = gpuResources;
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => Matrix.Identity;

    public void CalculateTransformation(SharpRenderer renderer)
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

    public bool ShouldDraw(SharpRenderer renderer)
    {
        bool hasMesh = renderer?.GpuResources?.GetMesh(host.AssetID) != null;
        if (!hasMesh && renderer?.device != null)
            return false;
        if (!hasMesh && indices.Count == 0)
            return false;

        bool hidden = renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host);
        return (host.IsSelected || (!hidden && !host.IsInvisible)) && renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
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

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, boundingBox.Center);
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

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

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class EvilHopGrsmRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly GrassMeshAsset grsm;
    private GpuResourceRegistry gpuResources;
    private BoundingBox boundingBox;
    private List<Vector3> vertices;
    private List<Triangle> triangles;
    private RenderData.UvAnimRenderData renderData;

    public EvilHopGrsmRenderAdapter(AssetHost host, GrassMeshAsset grsm, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.grsm = grsm ?? throw new ArgumentNullException(nameof(grsm));
        this.gpuResources = gpuResources;
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => Matrix.Identity;

    public void CalculateTransformation(SharpRenderer renderer)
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

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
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

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, boundingBox.Center);
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, triangles, vertices, Matrix.Identity);
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class EvilHopDtrkRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly DashTrackAsset dtrk;
    private GpuResourceRegistry gpuResources;
    private BoundingBox boundingBox;
    private List<Vector3> vertices;
    private List<Triangle> triangles;
    private RenderData.UvAnimRenderData renderData;

    public EvilHopDtrkRenderAdapter(AssetHost host, DashTrackAsset dtrk, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.dtrk = dtrk ?? throw new ArgumentNullException(nameof(dtrk));
        this.gpuResources = gpuResources;
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => Matrix.Identity;

    public void CalculateTransformation(SharpRenderer renderer)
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

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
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

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, boundingBox.Center);
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, triangles, vertices, Matrix.Identity);
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class EvilHopMvptRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly MovePointAsset mvpt;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;
    private BoundingSphere boundingSphere;

    public EvilHopMvptRenderAdapter(AssetHost host, MovePointAsset mvpt)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.mvpt = mvpt ?? throw new ArgumentNullException(nameof(mvpt));
    }

    private bool DrawAsPoint => AssetMVPT.DrawAllAsPoints || mvpt.ArenaRadius <= 0f;

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => !DrawAsPoint;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        var position = new Vector3(mvpt.Position.X, mvpt.Position.Y, mvpt.Position.Z);
        if (DrawAsPoint)
        {
            world = Matrix.RotationX(MathUtil.PiOverTwo) * Matrix.Translation(position + new Vector3(0f, 0.5f, 0f));
            boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
            boundingSphere = BoundingSphere.FromBox(boundingBox);
        }
        else
        {
            world = Matrix.Scaling(mvpt.ArenaRadius * 2f) * Matrix.Translation(position);
            boundingSphere = new BoundingSphere(position, mvpt.ArenaRadius);
            boundingBox = BoundingBox.FromSphere(boundingSphere);
        }
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
    {
        if (DrawAsPoint)
            renderer.DrawPyramid(world, host.IsSelected, 1f, renderer.mvptColor);
        else
            renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.mvptColor);
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(mvpt.Position.X, mvpt.Position.Y, mvpt.Position.Z)) - Math.Max(0f, mvpt.ArenaRadius);
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingSphere))
        {
            return DrawAsPoint
                ? RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world)
                : RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        }
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class EvilHopMrkrRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly MarkerAsset mrkr;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public EvilHopMrkrRenderAdapter(AssetHost host, MarkerAsset mrkr)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.mrkr = mrkr ?? throw new ArgumentNullException(nameof(mrkr));
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        var position = new Vector3(mrkr.Position.X, mrkr.Position.Y, mrkr.Position.Z);
        world = Matrix.RotationX(MathUtil.PiOverTwo) * Matrix.Translation(position + new Vector3(0f, 0.5f, 0f));
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer) => renderer.DrawPyramid(world, host.IsSelected, 1f);
    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(mrkr.Position.X, mrkr.Position.Y, mrkr.Position.Z));
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world);
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class EvilHopZlinRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly ZipLineAsset zlin;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public EvilHopZlinRenderAdapter(AssetHost host, ZipLineAsset zlin)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.zlin = zlin ?? throw new ArgumentNullException(nameof(zlin));
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(new Vector3(zlin.Position.X, zlin.Position.Y, zlin.Position.Z));
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, 0.5f);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer) => renderer.DrawCube(world, host.IsSelected);
    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(zlin.Position.X, zlin.Position.Y, zlin.Position.Z));
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world);
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class EvilHopVoluRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly VolumeAsset volu;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;
    private BoundingSphere boundingSphere;

    public EvilHopVoluRenderAdapter(AssetHost host, VolumeAsset volu)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.volu = volu ?? throw new ArgumentNullException(nameof(volu));
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => true;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        switch (volu.Shape)
        {
            case VolumeAsset.Bound.Sphere sphere:
            {
                var center = new Vector3(sphere.Center.X, sphere.Center.Y, sphere.Center.Z);
                world = Matrix.Scaling(sphere.Radius * 2f) * Matrix.Translation(center);
                boundingSphere = new BoundingSphere(center, sphere.Radius);
                boundingBox = BoundingBox.FromSphere(boundingSphere);
                break;
            }
            case VolumeAsset.Bound.Cylinder cylinder:
            {
                var center = new Vector3(cylinder.Center.X, cylinder.Center.Y, cylinder.Center.Z);
                world = Matrix.Scaling(cylinder.Radius * 2f, cylinder.Height * 2f, cylinder.Radius * 2f) * Matrix.Translation(center);
                boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cylinderVertices, world);
                boundingSphere = BoundingSphere.FromBox(boundingBox);
                break;
            }
            case VolumeAsset.Bound.Box box:
            {
                var lower = new Vector3(box.Lower.X, box.Lower.Y, box.Lower.Z);
                var upper = new Vector3(box.Upper.X, box.Upper.Y, box.Upper.Z);
                var min = Vector3.Min(lower, upper);
                var max = Vector3.Max(lower, upper);
                Vector3 size = max - min;
                Vector3 mid = (min + max) * 0.5f;
                world = Matrix.Scaling(size) * Matrix.Translation(mid);
                boundingBox = new BoundingBox(min, max);
                boundingSphere = BoundingSphere.FromBox(boundingBox);
                break;
            }
            default:
                world = Matrix.Identity;
                boundingBox = new BoundingBox();
                boundingSphere = new BoundingSphere();
                break;
        }
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return volu.Shape is VolumeAsset.Bound.Sphere
            ? renderer.frustum.Intersects(ref boundingSphere)
            : renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
    {
        switch (volu.Shape)
        {
            case VolumeAsset.Bound.Sphere:
                renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.trigColor);
                break;
            case VolumeAsset.Bound.Cylinder:
                renderer.DrawCylinder(world, host.IsSelected, renderer.trigColor);
                break;
            default:
                renderer.DrawCube(world, host.IsSelected, 1f);
                break;
        }
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => true;

    public float GetDistanceFrom(Vector3 position)
    {
        if (volu.Shape is VolumeAsset.Bound.Sphere)
            return Vector3.Distance(position, boundingSphere.Center) - boundingSphere.Radius;

        return Vector3.Distance(position, boundingBox.Center);
    }

    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }

    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        return volu.Shape switch
        {
            VolumeAsset.Bound.Sphere when ray.Intersects(ref boundingSphere) =>
                RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world),
            VolumeAsset.Bound.Cylinder when ray.Intersects(ref boundingBox) =>
                RenderGeometryMath.TriangleIntersection(ray, renderer?.cylinderTriangles, renderer?.cylinderVertices, world),
            VolumeAsset.Bound.Box when ray.Intersects(ref boundingBox) =>
                RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world),
            _ => null
        };
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class EvilHopSfxRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly SoundFXAsset sfx;
    private Matrix world = Matrix.Identity;
    private BoundingSphere boundingSphere;
    private BoundingSphere boundingSphere2;
    private BoundingBox boundingBox;

    public EvilHopSfxRenderAdapter(AssetHost host, SoundFXAsset sfx)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.sfx = sfx ?? throw new ArgumentNullException(nameof(sfx));
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => true;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        if (sfx.Positional)
        {
            Vector3 position = sfx.PlayFromEntity &&
                EvilHopHostLookups.TryGetAttachPosition(host, sfx.AttachId.Value, out var attachedPos)
                ? new Vector3(attachedPos.X, attachedPos.Y, attachedPos.Z)
                : new Vector3(sfx.Position.X, sfx.Position.Y, sfx.Position.Z);

            world = Matrix.Scaling(sfx.InnerRadius * 2f) * Matrix.Translation(position);
            boundingSphere = new BoundingSphere(position, sfx.InnerRadius);
            boundingSphere2 = new BoundingSphere(position, sfx.OuterRadius);
            boundingBox = BoundingBox.FromSphere(boundingSphere);
        }
        else
        {
            world = Matrix.Identity;
            boundingSphere = new BoundingSphere();
            boundingSphere2 = new BoundingSphere();
            boundingBox = new BoundingBox();
        }
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if (!sfx.Positional)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingSphere);
    }

    public void Draw(SharpRenderer renderer)
    {
        renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.sfxColor);
        if (host.IsSelected && host.Game != GameVersion.N100F)
            renderer.DrawSphere(boundingSphere2, false, renderer.sfxColor);
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(sfx.Position.X, sfx.Position.Y, sfx.Position.Z)) - sfx.InnerRadius;
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingSphere))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class EvilHopLiteRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly LightAsset lite;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public EvilHopLiteRenderAdapter(AssetHost host, LightAsset lite)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.lite = lite ?? throw new ArgumentNullException(nameof(lite));
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(new Vector3(lite.Position.X, lite.Position.Y, lite.Position.Z));
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, 0.5f);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer) => renderer.DrawCube(world, host.IsSelected);
    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(lite.Position.X, lite.Position.Y, lite.Position.Z));
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world);
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class EvilHopSdfxRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly SoundEffectAsset sdfx;
    private Matrix world = Matrix.Identity;
    private BoundingSphere boundingSphere;
    private BoundingSphere outerBoundingSphere;
    private BoundingBox boundingBox;
    private float innerRadius = 1f;
    private float outerRadius = 1f;

    public EvilHopSdfxRenderAdapter(AssetHost host, SoundEffectAsset sdfx)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.sdfx = sdfx ?? throw new ArgumentNullException(nameof(sdfx));
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => true;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    private (float InnerRadius, float OuterRadius) ResolveRadii() =>
        EvilHopHostLookups.TryGetSoundGroupRadii(host, sdfx.SoundGroupId.Value, out float inner, out float outer)
            ? (inner, outer)
            : (1f, 1f);

    public void CalculateTransformation(SharpRenderer renderer)
    {
        var position = new Vector3(sdfx.Position.X, sdfx.Position.Y, sdfx.Position.Z);
        (innerRadius, outerRadius) = ResolveRadii();
        world = Matrix.Scaling(innerRadius * 2f) * Matrix.Translation(position);
        boundingSphere = new BoundingSphere(position, innerRadius);
        outerBoundingSphere = new BoundingSphere(position, outerRadius);
        boundingBox = BoundingBox.FromSphere(boundingSphere);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingSphere);
    }

    public void Draw(SharpRenderer renderer)
    {
        renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.sfxColor);
        if (host.IsSelected)
            renderer.DrawSphere(outerBoundingSphere, false, renderer.sfxColor);
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(sdfx.Position.X, sdfx.Position.Y, sdfx.Position.Z)) - innerRadius;
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingSphere))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class EvilHopDupcRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly DuplicatorAsset dupc;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public EvilHopDupcRenderAdapter(AssetHost host, DuplicatorAsset dupc)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.dupc = dupc ?? throw new ArgumentNullException(nameof(dupc));
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    private uint ModelAssetId => dupc.Template.Physical.ModelId.Value;
    private Vector3 PositionVector => new(dupc.Template.Position.X, dupc.Template.Position.Y, dupc.Template.Position.Z);
    private Vector3 ScaleVector => new(dupc.Template.Scale.X, dupc.Template.Scale.Y, dupc.Template.Scale.Z);
    private Vector4 ColorVector => new(
        dupc.Template.ColorMultiplier.R,
        dupc.Template.ColorMultiplier.G,
        dupc.Template.ColorMultiplier.B,
        dupc.Template.ColorMultiplier.A);

    public void CalculateTransformation(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ModelAssetId);
        world = (modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity)
            * Matrix.Scaling(ScaleVector)
            * Matrix.RotationYawPitchRoll(dupc.Template.Angle.X, dupc.Template.Angle.Y, dupc.Template.Angle.Z)
            * Matrix.Translation(PositionVector);

        var model = renderer?.Assets?.GetModelFromRenderingDictionary(ModelAssetId);
        boundingBox = RenderGeometryMath.CreateBoundingBox(
            model?.vertexListG ?? renderer?.cubeVertices,
            world,
            model != null ? 1f : 0.5f);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;

        var sceneState = renderer?.SceneState;
        if (sceneState != null && sceneState.RenderBasedOnLodt && GetDistanceFrom(renderer.Camera.Position) > sceneState.GetMaxDistance(ModelAssetId))
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
    {
        var modelAdapter = renderer.Assets.GetModelAdapter(ModelAssetId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, ColorVector, Vector3.Zero, host.IsSelected);
        else
            renderer.DrawCube(world, host.IsSelected);
    }

    public bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ModelAssetId);
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }

    public float GetDistanceFrom(Vector3 position) =>
        BoundingBoxMath.DistanceToBoundingBoxOrOrigin(position, in boundingBox, PositionVector);

    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
        return Vector3.Dot(center - cameraPosition, cameraForward);
    }

    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
        {
            var model = renderer?.Assets?.GetModelFromRenderingDictionary(ModelAssetId);
            if (model != null)
            {
                return PickingMath.RaycastTransformedAtomics(
                    ray,
                    world,
                    model.vertexListG,
                    model.triangleList,
                    model.atomicBounds);
            }

            return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world);
        }
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}
