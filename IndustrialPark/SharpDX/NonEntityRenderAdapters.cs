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

public sealed class JspRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetJSP jsp;
    private GpuResourceRegistry gpuResources;
    private BoundingBox boundingBox;

    public JspRenderAdapter(AssetJSP jsp, GpuResourceRegistry gpuResources = null)
    {
        this.jsp = jsp ?? throw new ArgumentNullException(nameof(jsp));
        this.gpuResources = gpuResources;
    }

    public AssetJSP JspAsset => jsp;
    public uint AssetID => jsp.assetID;
    public object TargetAsset => jsp;
    public bool IsSelected => jsp.isSelected;
    public bool IsJsp => true;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => Matrix.Identity;

    public void Setup(SharpRenderer renderer)
    {
        if (renderer == null)
            return;

        gpuResources = renderer.GpuResources ?? gpuResources;
        byte[] currentData = jsp.Data;
        RWSection[] sections = jsp.ModelAsRWSections;
        if (renderer.device == null)
        {
            jsp.SetupAtomicFlagsForRender(sections, currentData, 0);
            return;
        }

        RenderWareModelFile modelFile = null;
        try
        {
            modelFile = new RenderWareModelFile(renderer.device, sections, renderer.TextureProvider, renderer.completeMeshList);
            jsp.SetNativeDataFlag(modelFile.isNativeData);
            jsp.SetupAtomicFlagsForRender(sections, currentData, modelFile.meshList?.Count ?? 0);
            renderer.GpuResources.SetModel(jsp.assetID, modelFile);
        }
        catch
        {
            modelFile?.Dispose();
            renderer.GpuResources.ReleaseModel(jsp.assetID);
            throw;
        }
    }

    public void ReleaseGpuResources()
    {
        gpuResources?.ReleaseModel(jsp.assetID);
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        Setup(renderer);
        CalculateTransformation(renderer);
    }

    public void CalculateTransformation(SharpRenderer renderer)
    {
        var model = renderer?.GpuResources?.GetModel(jsp.assetID);
        if (model != null)
            boundingBox = model.ComputeBoundingBox();
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (jsp.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(jsp.assetType) ?? false)
            return false;
        if (jsp.isInvisible)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
    {
        var model = renderer?.GpuResources?.GetModel(jsp.assetID);
        xJSPNodeInfo[] nodeInfos = renderer?.Assets?.GetFromJspNodeInfos(jsp.assetID);
        model?.RenderJsp(renderer, Matrix.Identity, jsp.isSelected, jsp.DontDrawMeshNumber, nodeInfos);
    }

    public void DrawNode(SharpRenderer renderer, int atomicIndex, xJSPNodeInfo[] nodeInfos)
    {
        var model = renderer?.GpuResources?.GetModel(jsp.assetID);
        model?.RenderJsp(renderer, Matrix.Identity, jsp.isSelected, jsp.DontDrawMeshNumber, nodeInfos, atomicIndex);
    }

    public RenderWareModelFile GetRenderWareModelFile(AssetRenderer assetRenderer) =>
        assetRenderer?.GpuResources?.GetModel(jsp.assetID);

    public bool SpecialBlendMode(SharpRenderer renderer) => false;
    public float GetDistanceFrom(Vector3 position) => 0f;
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        var model = renderer?.GpuResources?.GetModel(jsp.assetID);
        if (!ShouldDraw(renderer) || model == null)
            return null;

        return AssetJSP.RaycastAtomics(ray, ref boundingBox, model.vertexListG, model.triangleList, model.atomicBounds);
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class CamRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetCAM cam;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public CamRenderAdapter(AssetCAM cam)
    {
        this.cam = cam ?? throw new ArgumentNullException(nameof(cam));
    }

    public uint AssetID => cam.assetID;
    public object TargetAsset => cam;
    public bool IsSelected => cam.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        var left = new Vector3(cam.NormalizedLeftX, cam.NormalizedLeftY, cam.NormalizedLeftZ);
        left.Normalize();
        var up = new Vector3(cam.NormalizedUpX, cam.NormalizedUpY, cam.NormalizedUpZ);
        up.Normalize();
        var forward = new Vector3(cam.NormalizedForwardX, cam.NormalizedForwardY, cam.NormalizedForwardZ);
        forward.Normalize();

        var rotation = new Matrix(
            left.X, left.Y, left.Z, 0,
            up.X, up.Y, up.Z, 0,
            forward.X, forward.Y, forward.Z, 0,
            0, 0, 0, 1);

        world = Matrix.Translation(0f, 0f, -0.5f)
            * Matrix.Scaling(new Vector3(4f, 3f, 3f) / 8f)
            * rotation
            * Matrix.Translation(new Vector3(cam.PositionX, cam.PositionY, cam.PositionZ));

        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (cam.isSelected)
            return GetDistanceFrom(renderer.Camera.Position) > AssetCAM.CameraWidgetDrawMinDistance;
        if (renderer?.Visibility?.IsHidden(AssetType.Camera) ?? false)
            return false;
        if (cam.isInvisible)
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
        renderer.DrawPyramid(world, cam.isSelected, 1f, renderer.colors.camColor);
        var camBuffer = renderer.GpuResources?.GetSharedBuffer(GpuResourceRegistry.CameraLineBufferKey);
        if (camBuffer != null)
            renderer.DrawSpline(camBuffer, 2, world, cam.isSelected ? Vector4.One : renderer.colors.camColor, true);
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, new Vector3(cam.PositionX, cam.PositionY, cam.PositionZ));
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

public sealed class WireRenderAdapter : IAssetRenderAdapter, IGpuResourceOwner
{
    private readonly AssetWIRE wire;
    private GpuResourceRegistry gpuResources;

    public WireRenderAdapter(AssetWIRE wire, GpuResourceRegistry gpuResources = null)
    {
        this.wire = wire ?? throw new ArgumentNullException(nameof(wire));
        this.gpuResources = gpuResources;
    }

    public uint AssetID => wire.assetID;
    public object TargetAsset => wire;
    public bool IsSelected => wire.isSelected;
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
        List<Vector3> lineList = new List<Vector3>();
        foreach (var l in wire.Lines)
        {
            lineList.Add(wire.Points[l.Vertex0]);
            lineList.Add(wire.Points[l.Vertex1]);
        }

        if (lineList.Count == 0)
        {
            renderer.GpuResources.ReleaseVertexBuffer(wire.assetID);
            return;
        }

        var buffer = Buffer.Create(renderer.device.Device, BindFlags.VertexBuffer, lineList.ToArray());
        renderer.GpuResources.SetVertexBuffer(wire.assetID, buffer, lineList.Count);
    }

    public void ReleaseGpuResources()
    {
        gpuResources?.ReleaseVertexBuffer(wire.assetID);
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        Setup(renderer);
    }

    public void CalculateTransformation(SharpRenderer renderer) { }
    public bool ShouldDraw(SharpRenderer renderer) => wire.isSelected;

    public void Draw(SharpRenderer renderer)
    {
        if (renderer.GpuResources != null &&
            renderer.GpuResources.TryGetVertexBuffer(wire.assetID, out var vertexBuffer, out int vertexCount))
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

public sealed class SplnRenderAdapter : IAssetRenderAdapter, IGpuResourceOwner
{
    private readonly AssetSPLN spln;
    private GpuResourceRegistry gpuResources;
    private BoundingBox boundingBox;

    public SplnRenderAdapter(AssetSPLN spln, GpuResourceRegistry gpuResources = null)
    {
        this.spln = spln ?? throw new ArgumentNullException(nameof(spln));
        this.gpuResources = gpuResources;
    }

    public uint AssetID => spln.assetID;
    public object TargetAsset => spln;
    public bool IsSelected => spln.isSelected;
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
        var points = spln.Points;
        if (points == null || points.Length == 0)
        {
            renderer.GpuResources.ReleaseVertexBuffer(spln.assetID);
            return;
        }

        var vertices = new Vector3[points.Length];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = points[i];

        var buffer = Buffer.Create(renderer.device.Device, BindFlags.VertexBuffer, vertices);
        renderer.GpuResources.SetVertexBuffer(spln.assetID, buffer, points.Length);
    }

    public void ReleaseGpuResources()
    {
        gpuResources?.ReleaseVertexBuffer(spln.assetID);
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        Setup(renderer);
        CalculateTransformation(renderer);
    }

    public void CalculateTransformation(SharpRenderer renderer)
    {
        var points = spln.Points;
        if (points == null || points.Length == 0)
        {
            boundingBox = new BoundingBox();
            return;
        }

        boundingBox = new BoundingBox(points[0], points[0]);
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
        if (spln.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(AssetType.Spline) ?? false)
            return false;
        if (spln.isInvisible)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
    {
        if (renderer.GpuResources != null &&
            renderer.GpuResources.TryGetVertexBuffer(spln.assetID, out var vertexBuffer, out int vertexCount))
        {
            renderer.DrawSpline(vertexBuffer, vertexCount, Matrix.Identity,
                spln.isSelected ? renderer.selectedObjectColor : Color.YellowGreen.ToVector4(), false);
        }
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => false;
    public float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, boundingBox.Center);
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => GetDistanceFrom(cameraPosition);
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }
}

public sealed class NgmsRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetNGMS ngms;
    private GpuResourceRegistry gpuResources;
    private BoundingBox boundingBox;
    private List<WireVector> vertices = new();
    private List<int> indices = new();
    private RenderData.UvAnimRenderData renderData;

    public NgmsRenderAdapter(AssetNGMS ngms, GpuResourceRegistry gpuResources = null)
    {
        this.ngms = ngms ?? throw new ArgumentNullException(nameof(ngms));
        this.gpuResources = gpuResources;
    }

    public uint AssetID => ngms.assetID;
    public object TargetAsset => ngms;
    public bool IsSelected => ngms.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => Matrix.Identity;

    public void CalculateTransformation(SharpRenderer renderer)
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

    public void ReleaseGpuResources()
    {
        gpuResources?.ReleaseMesh(ngms.assetID);
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        CalculateTransformation(renderer);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        bool hasMesh = renderer?.GpuResources?.GetMesh(ngms.assetID) != null;
        if (!hasMesh && renderer?.device != null)
            return false;
        if (!hasMesh && indices.Count == 0)
            return false;

        bool hidden = renderer?.Visibility?.IsHidden(AssetType.NavigationMesh) ?? false;
        return (ngms.isSelected || (!hidden && !ngms.isInvisible)) && renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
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

public sealed class GrsmRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetGRSM grsm;
    private GpuResourceRegistry gpuResources;
    private BoundingBox boundingBox;
    private List<Vector3> vertices;
    private List<Triangle> triangles;
    private RenderData.UvAnimRenderData renderData;

    public GrsmRenderAdapter(AssetGRSM grsm, GpuResourceRegistry gpuResources = null)
    {
        this.grsm = grsm ?? throw new ArgumentNullException(nameof(grsm));
        this.gpuResources = gpuResources;
    }

    public uint AssetID => grsm.assetID;
    public object TargetAsset => grsm;
    public bool IsSelected => grsm.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => Matrix.Identity;

    public void CalculateTransformation(SharpRenderer renderer)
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

    public void ReleaseGpuResources()
    {
        gpuResources?.ReleaseMesh(grsm.assetID);
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        CalculateTransformation(renderer);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (grsm.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(AssetType.GrassMesh) ?? false)
            return false;
        if (grsm.isInvisible)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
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

public sealed class DtrkRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter, IGpuResourceOwner
{
    private readonly AssetDTRK dtrk;
    private GpuResourceRegistry gpuResources;
    private BoundingBox boundingBox;
    private List<Vector3> vertices;
    private List<Triangle> triangles;
    private RenderData.UvAnimRenderData renderData;

    public DtrkRenderAdapter(AssetDTRK dtrk, GpuResourceRegistry gpuResources = null)
    {
        this.dtrk = dtrk ?? throw new ArgumentNullException(nameof(dtrk));
        this.gpuResources = gpuResources;
    }

    public uint AssetID => dtrk.assetID;
    public object TargetAsset => dtrk;
    public bool IsSelected => dtrk.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => Matrix.Identity;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        if (dtrk.Vertices == null || dtrk.Vertices.Length == 0)
            boundingBox = new BoundingBox();
        else
            boundingBox = new BoundingBox(
                new Vector3(dtrk.Vertices[0].X, dtrk.Vertices[0].Y, dtrk.Vertices[0].Z),
                new Vector3(dtrk.Vertices[0].X, dtrk.Vertices[0].Y, dtrk.Vertices[0].Z));

        var verticesCT = new List<VertexColoredTextured>(dtrk.Vertices?.Length ?? 0);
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

                verticesCT.Add(new VertexColoredTextured(new Vector3(v.X, v.Y, v.Z), new Vector2(0, 0), new Color(255, 255, 255, 0)));
            }
        }

        triangles = new List<Triangle>(dtrk.Triangles?.Length ?? 0);
        if (dtrk.Triangles != null)
        {
            foreach (var T in dtrk.Triangles)
            {
                var t = new Triangle();

                t.vertex1 = T.Vertex1;
                if (verticesCT[T.Vertex1].Color.A == 0)
                {
                    var v = verticesCT[T.Vertex1];
                    v.TextureCoordinate.X = T.U1;
                    v.TextureCoordinate.Y = T.V1;
                    v.Color.A = 255;
                    verticesCT[T.Vertex1] = v;
                }
                else
                {
                    var v = verticesCT[T.Vertex1];
                    if ((v.TextureCoordinate.X != verticesCT[T.Vertex1].TextureCoordinate.X) || (v.TextureCoordinate.Y != verticesCT[T.Vertex1].TextureCoordinate.Y))
                    {
                        v.TextureCoordinate.X = T.U1;
                        v.TextureCoordinate.Y = T.V1;
                        t.vertex1 = (ushort)verticesCT.Count;
                        verticesCT.Add(v);
                    }
                }

                t.vertex2 = T.Vertex2;
                if (verticesCT[T.Vertex2].Color.A == 0)
                {
                    var v = verticesCT[T.Vertex2];
                    v.TextureCoordinate.X = T.U2;
                    v.TextureCoordinate.Y = T.V2;
                    v.Color.A = 255;
                    verticesCT[T.Vertex2] = v;
                }
                else
                {
                    var v = verticesCT[T.Vertex2];
                    if ((v.TextureCoordinate.X != verticesCT[T.Vertex2].TextureCoordinate.X) || (v.TextureCoordinate.Y != verticesCT[T.Vertex2].TextureCoordinate.Y))
                    {
                        v.TextureCoordinate.X = T.U2;
                        v.TextureCoordinate.Y = T.V2;
                        t.vertex2 = (ushort)verticesCT.Count;
                        verticesCT.Add(v);
                    }
                }

                t.vertex3 = T.Vertex3;
                if (verticesCT[T.Vertex3].Color.A == 0)
                {
                    var v = verticesCT[T.Vertex3];
                    v.TextureCoordinate.X = T.U3;
                    v.TextureCoordinate.Y = T.V3;
                    v.Color.A = 255;
                    verticesCT[T.Vertex3] = v;
                }
                else
                {
                    var v = verticesCT[T.Vertex3];
                    if ((v.TextureCoordinate.X != verticesCT[T.Vertex3].TextureCoordinate.X) || (v.TextureCoordinate.Y != verticesCT[T.Vertex3].TextureCoordinate.Y))
                    {
                        v.TextureCoordinate.X = T.U3;
                        v.TextureCoordinate.Y = T.V3;
                        t.vertex3 = (ushort)verticesCT.Count;
                        verticesCT.Add(v);
                    }
                }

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
                renderer.GpuResources.SetMesh(dtrk.assetID, mesh);
            }
            else
            {
                renderer.GpuResources.ReleaseMesh(dtrk.assetID);
            }
        }
    }

    public void ReleaseGpuResources()
    {
        gpuResources?.ReleaseMesh(dtrk.assetID);
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        CalculateTransformation(renderer);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (dtrk.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(AssetType.DashTrack) ?? false)
            return false;
        if (dtrk.isInvisible)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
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

public sealed class MvptRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetMVPT mvpt;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;
    private BoundingSphere boundingSphere;

    public MvptRenderAdapter(AssetMVPT mvpt)
    {
        this.mvpt = mvpt ?? throw new ArgumentNullException(nameof(mvpt));
    }

    public uint AssetID => mvpt.assetID;
    public object TargetAsset => mvpt;
    public bool IsSelected => mvpt.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => !mvpt.DrawAsPoint;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = new Vector3(mvpt.PositionX, mvpt.PositionY, mvpt.PositionZ);
        if (mvpt.DrawAsPoint)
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
        if (mvpt.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(AssetType.MovePoint) ?? false)
            return false;
        if (mvpt.isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
    {
        if (mvpt.DrawAsPoint)
            renderer.DrawPyramid(world, mvpt.isSelected, 1f, renderer.mvptColor);
        else
            renderer.DrawSphere(boundingSphere, mvpt.isSelected, renderer.mvptColor);
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(mvpt.PositionX, mvpt.PositionY, mvpt.PositionZ)) - Math.Max(0f, mvpt.ArenaRadius);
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
            return mvpt.DrawAsPoint
                ? RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world)
                : RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        }
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class MrkrRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetMRKR mrkr;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public MrkrRenderAdapter(AssetMRKR mrkr)
    {
        this.mrkr = mrkr ?? throw new ArgumentNullException(nameof(mrkr));
    }

    public uint AssetID => mrkr.assetID;
    public object TargetAsset => mrkr;
    public bool IsSelected => mrkr.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = new Vector3(mrkr.PositionX, mrkr.PositionY, mrkr.PositionZ);
        world = Matrix.RotationX(MathUtil.PiOverTwo) * Matrix.Translation(position + new Vector3(0f, 0.5f, 0f));
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (mrkr.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(AssetType.Marker) ?? false)
            return false;
        if (mrkr.isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer) => renderer.DrawPyramid(world, mrkr.isSelected, 1f);

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(mrkr.PositionX, mrkr.PositionY, mrkr.PositionZ));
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

public sealed class ZlinRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetZLIN zlin;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public ZlinRenderAdapter(AssetZLIN zlin)
    {
        this.zlin = zlin ?? throw new ArgumentNullException(nameof(zlin));
    }

    public uint AssetID => zlin.assetID;
    public object TargetAsset => zlin;
    public bool IsSelected => zlin.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(new Vector3(zlin.PositionX, zlin.PositionY, zlin.PositionZ));
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, 0.5f);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (zlin.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(zlin.assetType) ?? false)
            return false;
        if (zlin.isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer) => renderer.DrawCube(world, zlin.isSelected);

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(zlin.PositionX, zlin.PositionY, zlin.PositionZ));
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

public sealed class VoluRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetVOLU volu;

    public VoluRenderAdapter(AssetVOLU volu)
    {
        this.volu = volu ?? throw new ArgumentNullException(nameof(volu));
    }

    public uint AssetID => volu.assetID;
    public object TargetAsset => volu;
    public bool IsSelected => volu.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => true;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => Matrix.Identity;

    public void CalculateTransformation(SharpRenderer renderer) => volu.VolumeShape.CalculateTransformation(renderer);

    public bool ShouldDraw(SharpRenderer renderer)
    {
        bool hidden = renderer?.Visibility?.IsHidden(AssetType.Volume) ?? false;
        return volu.VolumeShape.ShouldDraw(renderer, volu.isSelected, hidden, volu.isInvisible);
    }

    public void Draw(SharpRenderer renderer) => volu.VolumeShape.Draw(renderer, volu.isSelected);

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) => volu.VolumeShape.GetDistanceFrom(position);
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        BoundingBox box = volu.VolumeShape.GetBoundingBox();
        if (box.Minimum != box.Maximum)
        {
            Vector3 center = (box.Minimum + box.Maximum) * 0.5f;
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
        return volu.VolumeShape.GetIntersectionPosition(renderer, ray);
    }

    public BoundingBox GetBoundingBox() => volu.VolumeShape.GetBoundingBox();
}

public sealed class SfxRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetSFX sfx;
    private Matrix world = Matrix.Identity;
    private BoundingSphere boundingSphere;
    private BoundingSphere boundingSphere2;
    private BoundingBox boundingBox;

    public SfxRenderAdapter(AssetSFX sfx)
    {
        this.sfx = sfx ?? throw new ArgumentNullException(nameof(sfx));
    }

    public uint AssetID => sfx.assetID;
    public object TargetAsset => sfx;
    public bool IsSelected => sfx.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => true;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        if (sfx.PlayIn3D)
        {
            var position = (sfx.UseAttach && sfx.GetAttach?.Invoke(sfx.Attach) is IPositionableAsset ipa)
                ? new Vector3(ipa.PositionX, ipa.PositionY, ipa.PositionZ)
                : new Vector3(sfx.PositionX, sfx.PositionY, sfx.PositionZ);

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
        if (sfx.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(AssetType.SoundFX) ?? false)
            return false;
        if (sfx.isInvisible)
            return false;
        if (!sfx.PlayIn3D)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingSphere);
    }

    public void Draw(SharpRenderer renderer)
    {
        renderer.DrawSphere(boundingSphere, sfx.isSelected, renderer.sfxColor);
        if (sfx.isSelected && sfx.game != GameVersion.N100F)
            renderer.DrawSphere(boundingSphere2, false, renderer.sfxColor);
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(sfx.PositionX, sfx.PositionY, sfx.PositionZ)) - sfx.InnerRadius;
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

public sealed class LiteRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetLITE lite;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public LiteRenderAdapter(AssetLITE lite)
    {
        this.lite = lite ?? throw new ArgumentNullException(nameof(lite));
    }

    public uint AssetID => lite.assetID;
    public object TargetAsset => lite;
    public bool IsSelected => lite.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(new Vector3(lite.PositionX, lite.PositionY, lite.PositionZ));
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, 0.5f);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (lite.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(AssetType.Light) ?? false)
            return false;
        if (lite.isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer) => renderer.DrawCube(world, lite.isSelected);

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(lite.PositionX, lite.PositionY, lite.PositionZ));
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

public sealed class SdfxRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetSDFX sdfx;
    private Matrix world = Matrix.Identity;
    private BoundingSphere boundingSphere;
    private BoundingBox boundingBox;

    public SdfxRenderAdapter(AssetSDFX sdfx)
    {
        this.sdfx = sdfx ?? throw new ArgumentNullException(nameof(sdfx));
    }

    public uint AssetID => sdfx.assetID;
    public object TargetAsset => sdfx;
    public bool IsSelected => sdfx.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => true;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    private float InnerRadius
    {
        get
        {
            var soundGroup = sdfx.GetSGRP?.Invoke(sdfx.SoundGroup);
            return soundGroup == null ? 1f : (float)soundGroup.InnerRadius;
        }
    }

    private float OuterRadius
    {
        get
        {
            var soundGroup = sdfx.GetSGRP?.Invoke(sdfx.SoundGroup);
            return soundGroup == null ? 1f : (float)soundGroup.OuterRadius;
        }
    }

    public void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = new Vector3(sdfx.PositionX, sdfx.PositionY, sdfx.PositionZ);
        float radius = InnerRadius;
        world = Matrix.Scaling(radius * 2f) * Matrix.Translation(position);
        boundingSphere = new BoundingSphere(position, radius);
        boundingBox = BoundingBox.FromSphere(boundingSphere);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (sdfx.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(AssetType.SoundEffect) ?? false)
            return false;
        if (sdfx.isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingSphere);
    }

    public void Draw(SharpRenderer renderer)
    {
        renderer.DrawSphere(boundingSphere, sdfx.isSelected, renderer.sfxColor);
        if (sdfx.isSelected)
        {
            Vector3 position = new Vector3(sdfx.PositionX, sdfx.PositionY, sdfx.PositionZ);
            renderer.DrawSphere(new BoundingSphere(position, OuterRadius), false, renderer.sfxColor);
        }
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(sdfx.PositionX, sdfx.PositionY, sdfx.PositionZ)) - InnerRadius;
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
