using IndustrialPark.Rendering.RenderData;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Rendering;

/// <summary>
/// Manages editor widget meshes, wireframe variants, detection sector caches, and widget draw helpers.
/// </summary>
public sealed class WidgetMeshRenderer : IDisposable
{
    public SharpMesh Cube { get; private set; }
    public SharpMesh Cylinder { get; private set; }
    public SharpMesh Pyramid { get; private set; }
    public SharpMesh Sphere { get; private set; }
    public SharpMesh Plane { get; private set; }
    public SharpMesh Torus { get; private set; }
    public SharpMesh Cone { get; private set; }
    public SharpDX.Direct3D11.Buffer GizmoVertexBuffer { get; private set; }
    public SharpDX.Direct3D11.Buffer CamVertexBuffer { get; private set; }

    private SharpMesh _cubeWireframe;
    private SharpMesh _cylinderWireframe;
    private SharpMesh _sphereWireframe;
    private readonly Dictionary<float, SharpMesh> _detectionSectors = new();

    internal bool DrawingWidgetWireframe { get; set; }

#if DEBUG
    public SharpMesh BoundingBox { get; private set; }
    public List<Vector3> BoundingBoxVertices;
#endif

    public List<Vector3> CubeVertices;
    public List<RenderWareFile.Triangle> CubeTriangles;
    public List<Vector3> CylinderVertices;
    public List<RenderWareFile.Triangle> CylinderTriangles;
    public List<Vector3> PyramidVertices;
    public List<RenderWareFile.Triangle> PyramidTriangles;
    public List<Vector3> SphereVertices;
    public List<RenderWareFile.Triangle> SphereTriangles;
    public List<Vector3> PlaneVertices;
    public List<RenderWareFile.Triangle> PlaneTriangles;
    public List<Vector3> TorusVertices;
    public List<RenderWareFile.Triangle> TorusTriangles;
    public List<Vector3> ConeVertices;
    public List<RenderWareFile.Triangle> ConeTriangles;

    private DefaultRenderData _renderData;
    private bool _inWidgetPass;
    private bool _widgetPassStateApplied;
    private bool _widgetPassWriteDepth;

    internal bool IsWidgetPassActive => _inWidgetPass;
    internal bool IsWidgetPassStateApplied => _widgetPassStateApplied;

    public void LoadModels(SharpDevice device, GpuResourceRegistry gpuResources = null)
    {
        DisposeModels(gpuResources);
        try
        {
            Cube = CreateShapeMesh(device, WidgetShapes.Box(), out CubeVertices, out CubeTriangles, out _cubeWireframe);
            Cylinder = CreateShapeMesh(device, WidgetShapes.Cylinder(), out CylinderVertices, out CylinderTriangles, out _cylinderWireframe);
            Pyramid = CreateShapeMesh(device, WidgetShapes.Pyramid(), out PyramidVertices, out PyramidTriangles, out _);
            Sphere = CreateShapeMesh(device, WidgetShapes.Sphere(0.5f, 32, 16), out SphereVertices, out SphereTriangles, out _, createWireframe: false);
            CreateShapeMesh(device, WidgetShapes.Sphere(0.5f, 12, 6), out _, out _, out _sphereWireframe, createSolid: false);
            Torus = CreateShapeMesh(device, WidgetShapes.Torus(), out TorusVertices, out TorusTriangles, out _);
            Cone = CreateShapeMesh(device, WidgetShapes.Cone(), out ConeVertices, out ConeTriangles, out _);

            CreatePlaneMesh(device);
#if DEBUG
            CreateBoundingBoxMesh(device);
#endif
            GizmoVertexBuffer = SharpDX.Direct3D11.Buffer.Create(device.Device, BindFlags.VertexBuffer, [Vector3.Zero, Vector3.ForwardLH]);
            var camBuffer = SharpDX.Direct3D11.Buffer.Create(device.Device, BindFlags.VertexBuffer, [Vector3.Zero, Vector3.Up * 0.8f]);
            if (gpuResources != null)
                gpuResources.SetSharedBuffer(GpuResourceRegistry.CameraLineBufferKey, camBuffer);
            else
                CamVertexBuffer = camBuffer;
        }
        catch
        {
            DisposeModels(gpuResources);
            throw;
        }
    }

    private static SharpMesh CreateShapeMesh(
        SharpDevice device,
        ShapeGeometry shape,
        out List<Vector3> vertices,
        out List<RenderWareFile.Triangle> triangles,
        out SharpMesh wireframe,
        bool createSolid = true,
        bool createWireframe = true)
    {
        vertices = shape.Vertices;
        triangles = shape.Triangles;
        var vertexData = vertices.Select(v => new Vertex(v)).ToArray();
        wireframe = createWireframe && shape.WireframeIndices.Count != 0
            ? SharpMesh.Create(device, vertexData, shape.WireframeIndices.ToArray(), SharpDX.Direct3D.PrimitiveTopology.LineList)
            : null;
        try
        {
            if (!createSolid)
                return null;
            var indices = triangles.SelectMany(t => new[] { (int)t.vertex1, t.vertex2, t.vertex3 }).ToArray();
            return SharpMesh.Create(device, vertexData, indices);
        }
        catch
        {
            wireframe?.Dispose();
            wireframe = null;
            throw;
        }
    }

    public void CreatePlaneMesh(SharpDevice device)
    {
        VertexColoredTextured[] vertexList =
        [
            new(new Vector3(0f, 0f, 0), new Vector2(0, -1), new Color(255, 255, 255, 255)),
            new(new Vector3(0f, -1, 0), new Vector2(0, 0), new Color(255, 255, 255, 255)),
            new(new Vector3(1f, 0f, 0), new Vector2(1, -1), new Color(255, 255, 255, 255)),
            new(new Vector3(1f, -1f, 0), new Vector2(1, 0), new Color(255, 255, 255, 255))
        ];

        PlaneVertices = [.. vertexList.Select(v => (Vector3)v.Position)];
        PlaneTriangles = [new(0, 0, 1, 2), new(0, 3, 2, 1)];

        var plane = SharpMesh.Create(device, vertexList, new[] { 0, 1, 2, 3, 2, 1 });
        Plane?.Dispose();
        Plane = plane;
    }

#if DEBUG
    private void CreateBoundingBoxMesh(SharpDevice device)
    {
        BoundingBoxVertices =
        [
            new(-0.5f, 0.5f, -0.5f), new(-0.5f, 0.5f, 0.5f), new(0.5f, 0.5f, 0.5f), new(0.5f, 0.5f, -0.5f),
            new(-0.5f, -0.5f, -0.5f), new(-0.5f, -0.5f, 0.5f), new(0.5f, -0.5f, 0.5f), new(0.5f, -0.5f, -0.5f),
        ];

        int[] bboxLines = [0, 1, 1, 2, 2, 3, 3, 0, 0, 4, 4, 5, 5, 6, 6, 7, 7, 4, 1, 5, 2, 6, 3, 7];
        BoundingBox = SharpMesh.Create(
            device,
            BoundingBoxVertices.Select(v => new Vertex(v)).ToArray(),
            bboxLines,
            SharpDX.Direct3D.PrimitiveTopology.LineList);
    }
#endif

    internal interface IWidgetPassCallbacks
    {
        bool WireframeWidgets { get; }
        void SetWidgetAlpha(float alpha);
        void SetFillModeSolid();
        void SetFillModeWireframe();
        void SetFillModeDefault();
        void SetDefaultDepthState();
        void BeginWidgetPass();
        void EndWidgetPass();
        void DrawWidget(IAssetRenderAdapter adapter);
    }

    private readonly struct RendererWidgetPassCallbacks : IWidgetPassCallbacks
    {
        private readonly SharpRenderer _renderer;
        private readonly WidgetMeshRenderer _widgetRenderer;

        public RendererWidgetPassCallbacks(SharpRenderer renderer, WidgetMeshRenderer widgetRenderer)
        {
            _renderer = renderer;
            _widgetRenderer = widgetRenderer;
        }

        public bool WireframeWidgets => _renderer.WireframeWidgets;
        public void SetWidgetAlpha(float alpha) => _renderer.WidgetAlpha = alpha;
        public void SetFillModeSolid() => _renderer.device.SetFillModeSolid();
        public void SetFillModeWireframe() => _renderer.device.SetFillModeWireframe();
        public void SetFillModeDefault() => _renderer.device.SetFillModeDefault();
        public void SetDefaultDepthState() => _renderer.device.SetDefaultDepthState();
        public void BeginWidgetPass() => _widgetRenderer.BeginWidgetPass(_renderer);
        public void EndWidgetPass() => _widgetRenderer.EndWidgetPass();
        public void DrawWidget(IAssetRenderAdapter adapter) => adapter.Draw(_renderer);
    }

    public void BeginWidgetPass(SharpRenderer renderer, bool writeDepth = false)
    {
        _inWidgetPass = true;
        ApplyWidgetPipelineState(renderer, writeDepth);
    }

    public void EndWidgetPass()
    {
        _inWidgetPass = false;
        _widgetPassStateApplied = false;
        _widgetPassWriteDepth = false;
    }

    internal void DrawWidgetAssets(SharpRenderer renderer, List<SharpRenderer.TransparentAdapterEntry> widgetAssets)
    {
        var callbacks = new RendererWidgetPassCallbacks(renderer, this);
        DrawWidgetAssets(in callbacks, widgetAssets);
    }

    internal void DrawWidgetAssets<TCallbacks>(
        in TCallbacks callbacks,
        List<SharpRenderer.TransparentAdapterEntry> widgetAssets)
        where TCallbacks : struct, IWidgetPassCallbacks
    {
        if (widgetAssets == null || widgetAssets.Count == 0)
            return;

        if (callbacks.WireframeWidgets)
        {
            bool hasSelected = false;
            for (int i = 0; i < widgetAssets.Count; i++)
            {
                if (widgetAssets[i].Adapter.IsSelected)
                {
                    hasSelected = true;
                    break;
                }
            }

            if (hasSelected)
                DrawWidgetSubPass(in callbacks, widgetAssets, alpha: 0.4f, fillModeOverride: 1, selectedOnly: true, wireframe: false);

            DrawWidgetSubPass(in callbacks, widgetAssets, alpha: 0.9f, fillModeOverride: 2, selectedOnly: false, wireframe: true);
        }
        else
        {
            DrawWidgetSubPass(in callbacks, widgetAssets, alpha: 0.3f, fillModeOverride: 0, selectedOnly: false, wireframe: false);
        }
    }

    private void DrawWidgetSubPass<TCallbacks>(
        in TCallbacks callbacks,
        List<SharpRenderer.TransparentAdapterEntry> widgetAssets,
        float alpha,
        int fillModeOverride,
        bool selectedOnly,
        bool wireframe)
        where TCallbacks : struct, IWidgetPassCallbacks
    {
        callbacks.SetWidgetAlpha(alpha);
        if (fillModeOverride == 1)
            callbacks.SetFillModeSolid();
        else if (fillModeOverride == 2)
            callbacks.SetFillModeWireframe();
        if (wireframe)
            DrawingWidgetWireframe = true;

        callbacks.BeginWidgetPass();
        try
        {
            for (int i = 0; i < widgetAssets.Count; i++)
            {
                IAssetRenderAdapter adapter = widgetAssets[i].Adapter;
                if (!selectedOnly || adapter.IsSelected)
                    callbacks.DrawWidget(adapter);
            }
        }
        finally
        {
            callbacks.EndWidgetPass();
            if (wireframe)
                DrawingWidgetWireframe = false;
            callbacks.SetFillModeDefault();
            callbacks.SetDefaultDepthState();
        }
    }

    internal void InvalidateWidgetPassState()
    {
        _widgetPassStateApplied = false;
    }

    private void ApplyWidgetPipelineState(SharpRenderer renderer, bool writeDepth)
    {
        var device = renderer.device;
        device.SetCullModeNone();
        device.ApplyRasterState();
        device.SetBlendStateAlphaBlend();
        if (writeDepth)
            device.SetDefaultDepthState();
        else
            device.DisableDepthBufferWrite();
        device.UpdateAllStates();

        if (renderer.basicBuffer != null)
            device.SetVertexShaderConstantBuffer(renderer.basicBuffer.Buffer);
        renderer.basicShader?.Apply();

        _widgetPassStateApplied = true;
        _widgetPassWriteDepth = writeDepth;
    }

    internal void PrepareWidgetDraw(SharpRenderer renderer, bool writeDepth = false)
    {
        var device = renderer.device;
        if (!_inWidgetPass || !_widgetPassStateApplied)
        {
            ApplyWidgetPipelineState(renderer, writeDepth);
        }
        else if (_widgetPassWriteDepth != writeDepth)
        {
            if (writeDepth)
                device.SetDefaultDepthState();
            else
                device.DisableDepthBufferWrite();
            device.UpdateAllStates();
            _widgetPassWriteDepth = writeDepth;
        }
    }

    private void DrawWidgetMesh(SharpRenderer renderer, SharpMesh mesh, Matrix worldViewProjection, Vector4 color, bool writeDepth = false)
    {
        _renderData.worldViewProjection = worldViewProjection;
        _renderData.Color = color;

        PrepareWidgetDraw(renderer, writeDepth);

        renderer.basicBuffer.UpdateValue(_renderData);

        mesh.Draw(renderer.device);
    }

#if DEBUG
    public void DrawBoundingBox(SharpRenderer renderer, BoundingBox bbox)
    {
        float height = bbox.Maximum.Y - bbox.Minimum.Y;
        float width = bbox.Maximum.X - bbox.Minimum.X;
        float depth = bbox.Maximum.Z - bbox.Minimum.Z;

        DrawWidgetMesh(
            renderer,
            BoundingBox,
            Matrix.Scaling(width, height, depth) * Matrix.Translation(bbox.Center) * renderer.viewProjection,
            new Vector4(1f, 0f, 0f, 1f),
            writeDepth: true);
    }
#endif

    internal static Vector4 ResolveWidgetColor(Vector4 selectedColor, Vector4 normalColor, float widgetAlpha, bool isSelected, Vector4? color = null)
    {
        var widgetColor = isSelected ? selectedColor : (color ?? normalColor);
        widgetColor.W = widgetAlpha - (isSelected ? 0.1f : 0);
        return widgetColor;
    }

    public void DrawCube(SharpRenderer renderer, Matrix world, bool isSelected, float multiplier = 0.5f, Vector4? color = null) =>
        DrawWidgetMesh(renderer, DrawingWidgetWireframe ? _cubeWireframe : Cube, Matrix.Scaling(multiplier) * world * renderer.viewProjection,
            ResolveWidgetColor(renderer.selectedColor, renderer.normalColor, renderer.WidgetAlpha, isSelected, color));

    public void DrawPyramid(SharpRenderer renderer, Matrix world, bool isSelected, float multiplier = 0.5f, Vector4? color = null) =>
        DrawWidgetMesh(renderer, Pyramid, Matrix.Scaling(multiplier) * world * renderer.viewProjection,
            ResolveWidgetColor(renderer.selectedColor, renderer.normalColor, renderer.WidgetAlpha, isSelected, color));

    public void DrawSphere(SharpRenderer renderer, Matrix world, bool isSelected, Vector4 normalColor) =>
        DrawWidgetMesh(renderer, DrawingWidgetWireframe ? _sphereWireframe : Sphere, world * renderer.viewProjection,
            ResolveWidgetColor(renderer.selectedColor, normalColor, renderer.WidgetAlpha, isSelected));

    public void DrawDetectionSector(SharpRenderer renderer, Matrix world, float fov)
    {
        if (!_detectionSectors.TryGetValue(fov, out var mesh))
        {
            mesh = CreateShapeMesh(renderer.device, WidgetShapes.CylindricalSector(fov), out _, out _, out _, createWireframe: false);
            if (_detectionSectors.Count >= 32)
            {
                var entry = _detectionSectors.First();
                entry.Value.Dispose();
                _detectionSectors.Remove(entry.Key);
            }
            _detectionSectors.Add(fov, mesh);
        }

        var widgetColor = renderer.mvptColor;
        widgetColor.W = renderer.WidgetAlpha;
        DrawWidgetMesh(renderer, mesh, world * renderer.viewProjection, widgetColor);
    }

    public void DrawSphere(SharpRenderer renderer, BoundingSphere sphere, bool isSelected, Vector4 normalColor) =>
        DrawSphere(renderer, Matrix.Scaling(sphere.Radius * 2f) * Matrix.Translation(sphere.Center), isSelected, normalColor);

    public void DrawCylinder(SharpRenderer renderer, Matrix world, bool isSelected, Vector4 normalColor) =>
        DrawWidgetMesh(renderer, DrawingWidgetWireframe ? _cylinderWireframe : Cylinder, world * renderer.viewProjection,
            ResolveWidgetColor(renderer.selectedColor, normalColor, renderer.WidgetAlpha, isSelected));

    public void DrawPlane(SharpRenderer renderer, Matrix world, bool isSelected, uint textureAssetID, Vector3 uvAnimOffset) =>
        DrawTexturedPlane(renderer, world, isSelected, uvAnimOffset, renderer.TextureProvider?.GetTextureFromDictionary(textureAssetID) ?? renderer.whiteDefault);

    public void DrawPlaneText(SharpRenderer renderer, Matrix world, bool isSelected, Vector3 uvAnimOffset, ShaderResourceView texture = null) =>
        DrawTexturedPlane(renderer, world, isSelected, uvAnimOffset, texture ?? renderer.whiteDefault);

    private void DrawTexturedPlane(SharpRenderer renderer, Matrix world, bool isSelected, Vector3 uvAnimOffset, ShaderResourceView texture)
    {
        InvalidateWidgetPassState();
        renderer.PrepareUiFrameState();

        UvAnimRenderData renderData;
        renderData.worldViewProjection = world * renderer.viewProjection;
        renderData.Color = isSelected ? renderer.selectedColor : Vector4.One;
        renderData.UvAnimOffset = (Vector4)uvAnimOffset;

        renderer.UpdateTintedBuffer(in renderData);
        renderer.device.SetVertexShaderConstantBuffer(renderer.tintedBuffer.Buffer);
        renderer.tintedShader.Apply();
        renderer.device.SetPixelShaderResource(0, texture);

        Plane.Draw(renderer.device);
    }

    public void DrawSpline(SharpRenderer renderer, SharpDX.Direct3D11.Buffer vertexBuffer, int vertexCount, Matrix world, Vector4 color, bool lineList)
    {
        InvalidateWidgetPassState();

        _renderData.worldViewProjection = world * renderer.viewProjection;
        _renderData.Color = color;

        renderer.UpdateBasicBuffer(in _renderData);
        renderer.device.SetVertexShaderConstantBuffer(renderer.basicBuffer.Buffer);
        renderer.basicShader.Apply();

        renderer.device.SetCullModeNone();
        renderer.device.ApplyRasterState();
        renderer.device.SetBlendStateAlphaBlend();
        renderer.device.SetDefaultDepthState();
        renderer.device.UpdateAllStates();

        renderer.device.SetPrimitiveTopology(lineList ? SharpDX.Direct3D.PrimitiveTopology.LineList : SharpDX.Direct3D.PrimitiveTopology.LineStrip);
        renderer.device.SetVertexBuffer(vertexBuffer, 12, 0);
        if (renderer.device.TestDrawNonIndexedCallback != null)
            renderer.device.TestDrawNonIndexedCallback(vertexCount, 0);
        else
            renderer.device.DeviceContext.Draw(vertexCount, 0);
    }

    public void DisposeModels(GpuResourceRegistry gpuResources = null)
    {
        EndWidgetPass();
        GizmoVertexBuffer?.Dispose();
        GizmoVertexBuffer = null;
        gpuResources?.ReleaseSharedBuffer(GpuResourceRegistry.CameraLineBufferKey);
        CamVertexBuffer?.Dispose();
        CamVertexBuffer = null;

        Cube?.Dispose(); Cube = null;
        Cylinder?.Dispose(); Cylinder = null;
        Pyramid?.Dispose(); Pyramid = null;
        Sphere?.Dispose(); Sphere = null;
        Plane?.Dispose(); Plane = null;
        Torus?.Dispose(); Torus = null;
        Cone?.Dispose(); Cone = null;
        Utilities.Dispose(ref _cubeWireframe);
        Utilities.Dispose(ref _cylinderWireframe);
        Utilities.Dispose(ref _sphereWireframe);
        foreach (var mesh in _detectionSectors.Values)
            mesh.Dispose();
        _detectionSectors.Clear();
#if DEBUG
        BoundingBox?.Dispose(); BoundingBox = null;
#endif
    }

    public void Dispose() => DisposeModels();
}
