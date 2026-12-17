using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using IndustrialPark.RenderData;
using SharpDX;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark;

public class SharpRenderer : IRenderContext, IDisposable
{
    public readonly record struct JspRenderNode(
        AssetJSP Asset,
        int AtomicIndex,
        xJSPNodeInfo[] NodeInfos,
        int Sequence,
        JspRenderAdapter Adapter = null,
        RenderWareModelFile Model = null);
    public readonly record struct TransparentRenderEntry(IRenderableAsset Asset, float Depth);
    public readonly record struct TransparentAdapterEntry(IAssetRenderAdapter Adapter, float Depth);
    private readonly record struct UiRenderEntry(IAssetRenderAdapter Adapter, float PositionZ, int Sequence);

    private static readonly IComparer<JspRenderNode> JspNodeComparer = Comparer<JspRenderNode>.Create(static (a, b) =>
    {
        ref readonly var nodeA = ref a.NodeInfos[a.AtomicIndex];
        ref readonly var nodeB = ref b.NodeInfos[b.AtomicIndex];
        int sortOrderComparison = nodeA.sortOrder.CompareTo(nodeB.sortOrder);
        if (sortOrderComparison != 0)
            return sortOrderComparison;
        int depthWriteComparison = nodeA.DisableZBufferWrite.CompareTo(nodeB.DisableZBufferWrite);
        if (depthWriteComparison != 0)
            return depthWriteComparison;
        return a.Sequence.CompareTo(b.Sequence);
    });

    private static readonly IComparer<TransparentRenderEntry> TransparentDepthComparer = Comparer<TransparentRenderEntry>.Create(static (a, b) =>
    {
        int depthComparison = b.Depth.CompareTo(a.Depth);
        if (depthComparison != 0)
            return depthComparison;
        return a.Asset.assetID.CompareTo(b.Asset.assetID);
    });

    private static readonly IComparer<TransparentAdapterEntry> TransparentAdapterDepthComparer = Comparer<TransparentAdapterEntry>.Create(static (a, b) =>
    {
        int depthComparison = b.Depth.CompareTo(a.Depth);
        if (depthComparison != 0)
            return depthComparison;
        return a.Adapter.AssetID.CompareTo(b.Adapter.AssetID);
    });

    private static readonly IComparer<UiRenderEntry> UiAssetComparer = Comparer<UiRenderEntry>.Create(static (a, b) =>
    {
        int zComparison = b.PositionZ.CompareTo(a.PositionZ);
        if (zComparison != 0)
            return zComparison;
        return a.Sequence.CompareTo(b.Sequence);
    });

    public static void SortJspNodes(List<JspRenderNode> nodes) => nodes.Sort(JspNodeComparer);

    public static bool ShouldDrawAtomic(
        ref BoundingFrustum frustum,
        IReadOnlyList<RenderWareModelFile.AtomicBounds> atomicBounds,
        int atomicIndex,
        bool isSelected)
    {
        if (isSelected)
            return true;
        if (atomicBounds == null || atomicIndex < 0 || atomicIndex >= atomicBounds.Count)
            return true;

        var bounds = atomicBounds[atomicIndex];
        if (!bounds.HasGeometry)
            return false;

        BoundingBox box = bounds.BoundingBox;
        return frustum.Intersects(ref box);
    }

    public static void SortTransparentEntries(List<TransparentRenderEntry> entries) => entries.Sort(TransparentDepthComparer);

    public static bool ShouldPauseRendering(FormWindowState? windowState, bool controlVisible, System.Drawing.Size clientSize) =>
        RenderLoopPolicy.ShouldPauseRendering(windowState, controlVisible, clientSize);

    public static bool ShouldPauseRendering(
        FormWindowState? windowState,
        bool controlVisible,
        System.Drawing.Size clientSize,
        bool isOccluded,
        bool isDeviceLost) =>
        RenderLoopPolicy.ShouldPauseRendering(windowState, controlVisible, clientSize, isOccluded, isDeviceLost);

    internal static float ComputeSafeAspectRatio(int width, int height, float fallback = 1.0f) =>
        width > 0 && height > 0 ? (float)width / height : fallback;

    private static bool IsWindowPaused(Control control)
    {
        if (control == null || control.IsDisposed)
            return true;

        Form form = control.FindForm();
        return ShouldPauseRendering(form?.WindowState, control.Visible, control.ClientSize);
    }

    private bool ShouldPauseRendering(Control control)
    {
        if (control == null || control.IsDisposed)
            return true;

        Form form = control.FindForm();
        return ShouldPauseRendering(form?.WindowState, control.Visible, control.ClientSize, IsOccluded, IsDeviceLost);
    }

    public static IOrderedEnumerable<(AssetJSP Asset, int AtomicIndex, xJSPNodeInfo[] NodeInfos)> OrderJspNodes(
        IEnumerable<(AssetJSP Asset, int AtomicIndex, xJSPNodeInfo[] NodeInfos)> nodes) =>
        nodes.OrderBy(n => n.NodeInfos[n.AtomicIndex].sortOrder)
            .ThenBy(n => n.NodeInfos[n.AtomicIndex].DisableZBufferWrite);

    private readonly List<JspRenderNode> _jspNodes = new();
    private readonly List<IAssetRenderAdapter> _visibleAssets = new();
    private readonly List<TransparentAdapterEntry> _transparentAssets = new();
    private readonly List<TransparentAdapterEntry> _widgetAssets = new();
    private readonly List<UiRenderEntry> _uiAssets = new();
    private readonly List<IAssetRenderAdapter> _selectedOutlineAssets = new();

    private bool disposed;
    private long _lastOcclusionProbeTimestamp;
    private long _lastRecoveryAttemptTimestamp;
    private DeviceRecoverySnapshot _recoveryState;
    private List<IGpuResourceOwner> _additionalResourceOwners;

    internal Func<bool> RecoveryAttemptOverride { get; set; }

    public bool IsDisposed => disposed;
    public bool IsOccluded { get; private set; }
    public DeviceRecoverySnapshot RecoveryState => _recoveryState;
    public bool IsDeviceLost => _recoveryState.IsDeviceLost;
    public DxgiDeviceLossKind DeviceLossReason => _recoveryState.DeviceLossKind;

    public event Action<DxgiDeviceLossKind> DeviceLost;
    public event Action<DeviceRecoverySnapshot> RecoveryStateChanged;

    public void RegisterGpuResourceOwner(IGpuResourceOwner owner)
    {
        if (owner == null)
            return;

        _additionalResourceOwners ??= new List<IGpuResourceOwner>();
        if (!_additionalResourceOwners.Contains(owner))
            _additionalResourceOwners.Add(owner);
    }

    public void UnregisterGpuResourceOwner(IGpuResourceOwner owner)
    {
        if (owner == null || _additionalResourceOwners == null)
            return;

        _additionalResourceOwners.Remove(owner);
    }

    internal void HandleDeviceLoss(DxgiDeviceLossKind reason)
    {
        if (reason == DxgiDeviceLossKind.None || IsDeviceLost)
            return;

        _recoveryState = RenderLoopPolicy.BeginDeviceRecovery(_recoveryState, reason);
        _lastRecoveryAttemptTimestamp = Stopwatch.GetTimestamp();
        IsOccluded = false;
        if (stopwatch != null && stopwatch.IsRunning)
            stopwatch.Reset();

        DeviceLost?.Invoke(reason);
        RecoveryStateChanged?.Invoke(_recoveryState);
    }

    public void RequestManualDeviceReset()
    {
        if (disposed)
            return;

        _recoveryState = RenderLoopPolicy.RequestManualRecovery(_recoveryState);
        _lastRecoveryAttemptTimestamp = 0;
        IsOccluded = false;
        if (stopwatch != null && stopwatch.IsRunning)
            stopwatch.Reset();

        RecoveryStateChanged?.Invoke(_recoveryState);
    }

    public bool TryRecoverDevice()
    {
        if (disposed)
            return false;

        if (RecoveryAttemptOverride != null)
            return RecoveryAttemptOverride();

        if (device == null)
            return false;

        var textureOwner = textureProvider as IGpuResourceOwner;
        bool recovered = DeviceRecoveryCoordinator.TryRecover(
            renderer: this,
            releaseOwners: _additionalResourceOwners,
            releaseShaders: DisposeShaders,
            releaseDefaultTextures: DisposeDefaultTextures,
            releaseWidgetMeshes: DisposeModels,
            releaseTrackedBuffers: DisposeTrackedBuffers,
            recreateDevice: () =>
            {
                device.RecreateDevice();
                device.TextureProvider = textureProvider;
                device.MeshRegistry = completeMeshList;
            },
            rebuildDefaultTextures: LoadTexture,
            rebuildShaders: SetSharpShader,
            rebuildWidgetMeshes: LoadModels,
            textureOwner: textureOwner,
            assetOwner: Assets,
            additionalRebuildOwners: _additionalResourceOwners);

        if (recovered && device.Control != null && !device.Control.IsDisposed)
            Camera.AspectRatio = ComputeSafeAspectRatio(device.Control.ClientSize.Width, device.Control.ClientSize.Height);

        return recovered;
    }

    private void DisposeDefaultTextures()
    {
        Utilities.Dispose(ref arrowDefault);
        Utilities.Dispose(ref whiteDefault);
        if (device != null)
            device.WhiteDefault = null;
    }

    private void DisposeTrackedBuffers()
    {
        completeMeshList?.DisposeAll();

        if (completeVertexBufferList != null)
        {
            foreach (var buffer in completeVertexBufferList)
                buffer?.Dispose();
            completeVertexBufferList.Clear();
        }

        GpuResources?.DisposeAll();
    }

    private readonly ITextureProvider textureProvider;
    private readonly IViewportHost viewportHost;
    internal readonly ShaderPipelineManager _shaderPipeline = new();
    internal readonly SelectionOutlinePass _selectionOutlinePass = new();
    internal readonly WidgetMeshRenderer _widgetRenderer = new();

    public SharpDevice device;
    public SharpCamera Camera = new SharpCamera();
    public SharpFPS sharpFPS;

    public AssetVisibilityState Visibility { get; }
    public SceneStateService SceneState { get; }
    public GpuResourceRegistry GpuResources { get; }
    public AssetRenderer Assets;

    SharpDevice IRenderContext.Device => device;
    ShaderResourceView IRenderContext.WhiteDefault => whiteDefault;
    public ITextureProvider TextureProvider => textureProvider;
    AssetFOG IRenderContext.Fog { get => Fog; set => Fog = value; }
    SceneFogState? IRenderContext.ActiveFogState { get => ActiveFogState; set => ActiveFogState = value; }
    SharpMesh IRenderContext.Cone => Cone;
    SharpMesh IRenderContext.Pyramid => Pyramid;
    SharpMesh IRenderContext.Torus => Torus;
    SharpMesh IRenderContext.Cube => Cube;
    ISet<SharpMesh> IRenderContext.TrackedMeshes => completeMeshList;
    SharpDX.Direct3D11.Buffer IRenderContext.GizmoVertexBuffer => GizmoVertexBuffer;
    SharpDX.Direct3D11.Buffer IRenderContext.CamVertexBuffer => CamVertexBuffer;
    List<Vector3> IRenderContext.ConeVertices => coneVertices;
    List<RenderWareFile.Triangle> IRenderContext.ConeTriangles => coneTriangles;
    List<Vector3> IRenderContext.PyramidVertices => pyramidVertices;
    List<RenderWareFile.Triangle> IRenderContext.PyramidTriangles => pyramidTriangles;
    List<Vector3> IRenderContext.TorusVertices => torusVertices;
    List<RenderWareFile.Triangle> IRenderContext.TorusTriangles => torusTriangles;
    List<Vector3> IRenderContext.CubeVertices => cubeVertices;
    List<RenderWareFile.Triangle> IRenderContext.CubeTriangles => cubeTriangles;

    public void CalculateTransformation(IRenderableAsset asset) => asset?.CalculateTransformation(this);
    public void SetupAsset(ISetupableAsset asset) => asset?.Setup(this);
    public void CalculateTransformation(IAssetRenderAdapter adapter) => adapter?.CalculateTransformation(this);
    public void CalculateTransformation(uint assetID) => Assets?.RecalculateTransformation(assetID);
    public void CalculateTransformation(AssetHost host)
    {
        if (host != null)
            Assets?.RecalculateTransformation(host.AssetID);
    }
    public void CalculateTransformation(Asset asset)
    {
        if (asset != null)
            Assets?.RecalculateTransformation(asset.assetID);
    }
    public void SetupAsset(Action<SharpRenderer> setupAction) => setupAction?.Invoke(this);

    /// <summary>
    /// Creates a headless <see cref="SharpRenderer"/> without initializing Direct3D 11 resources,
    /// intended for unit testing without a GPU adapter.
    /// </summary>
    internal SharpRenderer()
        : this(assets: null, textureProvider: null, viewportHost: null)
    {
    }

    internal SharpRenderer(
        AssetRenderer assets,
        ITextureProvider textureProvider = null,
        IViewportHost viewportHost = null,
        AssetVisibilityState visibility = null,
        SceneStateService sceneState = null,
        GpuResourceRegistry gpuResources = null)
    {
        this.textureProvider = textureProvider;
        this.viewportHost = viewportHost;
        Visibility = visibility ?? assets?.Visibility ?? AssetVisibilityState.Default;
        SceneState = sceneState ?? assets?.SceneState ?? SceneStateService.Default;
        GpuResources = gpuResources ?? assets?.GpuResources ?? new GpuResourceRegistry();
        Assets = assets ?? new AssetRenderer(this, Visibility, SceneState, GpuResources);
        sharpFPS = new SharpFPS();
        Camera.Reset();
        ResetColors();
    }

    public SharpRenderer(
        Control control,
        ITextureProvider textureProvider = null,
        IViewportHost viewportHost = null,
        AssetVisibilityState visibility = null,
        SceneStateService sceneState = null,
        GpuResourceRegistry gpuResources = null)
    {
        this.textureProvider = textureProvider;
        this.viewportHost = viewportHost;
        Visibility = visibility ?? AssetVisibilityState.Default;
        SceneState = sceneState ?? SceneStateService.Default;
        GpuResources = gpuResources ?? new GpuResourceRegistry();
        Assets = new AssetRenderer(this, Visibility, SceneState, GpuResources);

#if !DEBUG
        try
        {
#endif
            device = new SharpDevice(control, false);
            device.TextureProvider = textureProvider;
            device.MeshRegistry = completeMeshList;
#if !DEBUG
    }
        catch (Exception e)
        {
            MessageBox.Show("Error setting up DirectX11 renderer: " + e.Message);
            return;
        }
#endif

        LoadModels();

        sharpFPS = new SharpFPS();
        Camera.AspectRatio = ComputeSafeAspectRatio(control.ClientSize.Width, control.ClientSize.Height);
        Camera.Reset();
        ResetColors();
        SetSharpShader();
        LoadTexture();
    }

    public SharpShader basicShader { get => _shaderPipeline.BasicShader; set => _shaderPipeline.BasicShader = value; }
    public ConstantBuffer<DefaultRenderData> basicBuffer { get => _shaderPipeline.BasicBuffer; set => _shaderPipeline.BasicBuffer = value; }

    public SharpShader tintedShader { get => _shaderPipeline.TintedShader; set => _shaderPipeline.TintedShader = value; }
    public ConstantBuffer<UvAnimRenderData> tintedBuffer { get => _shaderPipeline.TintedBuffer; set => _shaderPipeline.TintedBuffer = value; }

    public ConstantBuffer<FrameRenderData> frameBuffer { get => _shaderPipeline.FrameBuffer; set => _shaderPipeline.FrameBuffer = value; }

    public SharpShader fogLightShader { get => _shaderPipeline.FogLightShader; set => _shaderPipeline.FogLightShader = value; }
    public SharpShader fogLightDualShader { get => _shaderPipeline.FogLightDualShader; set => _shaderPipeline.FogLightDualShader = value; }
    public ConstantBuffer<FogLightObjectRenderData> fogLightObjectBuffer { get => _shaderPipeline.FogLightObjectBuffer; set => _shaderPipeline.FogLightObjectBuffer = value; }
    public ConstantBuffer<FogLightSubsetRenderData> fogLightSubsetBuffer { get => _shaderPipeline.FogLightSubsetBuffer; set => _shaderPipeline.FogLightSubsetBuffer = value; }
    public FrameLightingData frameLighting;

    public VertexShader outlineVertexShader { get => _shaderPipeline.OutlineVertexShader; set => _shaderPipeline.OutlineVertexShader = value; }
    public PixelShader outlinePixelShader { get => _shaderPipeline.OutlinePixelShader; set => _shaderPipeline.OutlinePixelShader = value; }
    public ConstantBuffer<OutlineRenderData> outlineBuffer { get => _shaderPipeline.OutlineBuffer; set => _shaderPipeline.OutlineBuffer = value; }

    public bool showSelectionOutline
    {
        get => _selectionOutlinePass.ShowSelectionOutline;
        set => _selectionOutlinePass.ShowSelectionOutline = value;
    }

    /// <summary>
    /// True while selected assets are being drawn into the selection mask, so they can skip drawing extras (e.g. debug bounding boxes) that shouldn't be outlined
    /// </summary>
    public bool isDrawingSelectionMask => _selectionOutlinePass.IsDrawingSelectionMask;

    public int selectionOutlineThickness
    {
        get => _selectionOutlinePass.SelectionOutlineThickness;
        set => _selectionOutlinePass.SelectionOutlineThickness = value;
    }

    public SharpShader jspShader { get => _shaderPipeline.JspShader; set => _shaderPipeline.JspShader = value; }
    public SharpShader jspDualShader { get => _shaderPipeline.JspDualShader; set => _shaderPipeline.JspDualShader = value; }
    public ConstantBuffer<JspObjectRenderData> jspObjectBuffer { get => _shaderPipeline.JspObjectBuffer; set => _shaderPipeline.JspObjectBuffer = value; }
    public ConstantBuffer<JspSubsetRenderData> jspSubsetBuffer { get => _shaderPipeline.JspSubsetBuffer; set => _shaderPipeline.JspSubsetBuffer = value; }

    internal void UpdateFogLightSubsetBuffer(in FogLightSubsetRenderData data) =>
        _shaderPipeline.UpdateFogLightSubsetBuffer(in data);

    internal void UpdateJspObjectBuffer(in JspObjectRenderData data) =>
        _shaderPipeline.UpdateJspObjectBuffer(in data);

    internal bool TryUpdateJspObjectBuffer(in JspObjectRenderData data, Action<JspObjectRenderData> upload) =>
        _shaderPipeline.TryUpdateJspObjectBuffer(in data, upload);

    internal void ResetJspObjectBufferCache() =>
        _shaderPipeline.ResetJspObjectBufferCache();

    internal void UpdateJspSubsetBuffer(in JspSubsetRenderData data) =>
        _shaderPipeline.UpdateJspSubsetBuffer(in data);

    private void DisposeShaders() => _shaderPipeline.Dispose();

    public void SetSharpShader()
    {
        string resourcesFolder = viewportHost?.ResourcesFolder ?? Path.Combine(Application.StartupPath, "Resources");
        _shaderPipeline.LoadShaders(device, resourcesFolder);
    }

    /// <summary>
    /// Draws the selected assets into an offscreen mask, then draws an outline around the mask onto the back buffer.
    /// </summary>
    private void DrawSelectionOutline(List<IAssetRenderAdapter> assets) =>
        _selectionOutlinePass.Draw(this, assets);

    public ShaderResourceView whiteDefault;
    public ShaderResourceView arrowDefault;

    public void LoadTexture()
    {
        if (whiteDefault == null || (whiteDefault != null && whiteDefault.IsDisposed))
            whiteDefault = TextureRenderer.CreateWhiteDefault(device.Device);
        if (device != null)
            device.WhiteDefault = whiteDefault;
        if (arrowDefault == null || (arrowDefault != null && arrowDefault.IsDisposed))
            arrowDefault = TextureRenderer.CreateArrowDefault(device.Device);
    }

    public SharpMesh Cube => _widgetRenderer.Cube;
    public SharpMesh Cylinder => _widgetRenderer.Cylinder;
    public SharpMesh Pyramid => _widgetRenderer.Pyramid;
    public SharpMesh Sphere => _widgetRenderer.Sphere;
    public SharpMesh Plane => _widgetRenderer.Plane;
    public SharpMesh Torus => _widgetRenderer.Torus;
    public SharpMesh Cone => _widgetRenderer.Cone;
    public SharpDX.Direct3D11.Buffer GizmoVertexBuffer => _widgetRenderer.GizmoVertexBuffer;
    public SharpDX.Direct3D11.Buffer CamVertexBuffer => GpuResources?.GetSharedBuffer(GpuResourceRegistry.CameraLineBufferKey);
    public ModelMeshRegistry completeMeshList { get; } = new();
#if DEBUG
    public SharpMesh BoundingBox => _widgetRenderer.BoundingBox;
    public List<Vector3> boundingBoxVertices { get => _widgetRenderer.BoundingBoxVertices; set => _widgetRenderer.BoundingBoxVertices = value; }
#endif

    public List<Vector3> cubeVertices { get => _widgetRenderer.CubeVertices; set => _widgetRenderer.CubeVertices = value; }
    public List<RenderWareFile.Triangle> cubeTriangles { get => _widgetRenderer.CubeTriangles; set => _widgetRenderer.CubeTriangles = value; }
    public List<Vector3> cylinderVertices { get => _widgetRenderer.CylinderVertices; set => _widgetRenderer.CylinderVertices = value; }
    public List<RenderWareFile.Triangle> cylinderTriangles { get => _widgetRenderer.CylinderTriangles; set => _widgetRenderer.CylinderTriangles = value; }
    public List<Vector3> pyramidVertices { get => _widgetRenderer.PyramidVertices; set => _widgetRenderer.PyramidVertices = value; }
    public List<RenderWareFile.Triangle> pyramidTriangles { get => _widgetRenderer.PyramidTriangles; set => _widgetRenderer.PyramidTriangles = value; }
    public List<Vector3> sphereVertices { get => _widgetRenderer.SphereVertices; set => _widgetRenderer.SphereVertices = value; }
    public List<RenderWareFile.Triangle> sphereTriangles { get => _widgetRenderer.SphereTriangles; set => _widgetRenderer.SphereTriangles = value; }
    public List<Vector3> planeVertices { get => _widgetRenderer.PlaneVertices; set => _widgetRenderer.PlaneVertices = value; }
    public List<RenderWareFile.Triangle> planeTriangles { get => _widgetRenderer.PlaneTriangles; set => _widgetRenderer.PlaneTriangles = value; }
    public List<Vector3> torusVertices { get => _widgetRenderer.TorusVertices; set => _widgetRenderer.TorusVertices = value; }
    public List<RenderWareFile.Triangle> torusTriangles { get => _widgetRenderer.TorusTriangles; set => _widgetRenderer.TorusTriangles = value; }
    public List<Vector3> coneVertices { get => _widgetRenderer.ConeVertices; set => _widgetRenderer.ConeVertices = value; }
    public List<RenderWareFile.Triangle> coneTriangles { get => _widgetRenderer.ConeTriangles; set => _widgetRenderer.ConeTriangles = value; }

    public void LoadModels()
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(SharpRenderer));

        _widgetRenderer.LoadModels(device, GpuResources);
    }

    public void CreatePlaneMesh() => _widgetRenderer.CreatePlaneMesh(device);

    public void SetSelectionColor(System.Drawing.Color color) => colors.SetSelectionColor(color);

    public void SetWidgetColor(System.Drawing.Color color) => colors.SetWidgetColor(color);

    public void SetWidgetColor(Vector4 widgetColor) => colors.SetWidgetColor(widgetColor);

    public void SetTrigColor(System.Drawing.Color color) => colors.SetTrigColor(color);

    public void SetTrigColor(Vector4 widgetColor) => colors.SetTrigColor(widgetColor);

    public void SetMvptColor(System.Drawing.Color color) => colors.SetMvptColor(color);

    public void SetMvptColor(Vector4 widgetColor) => colors.SetMvptColor(widgetColor);

    public void SetSfxColor(System.Drawing.Color color) => colors.SetSfxColor(color);

    public void SetSfxColor(Vector4 widgetColor) => colors.SetSfxColor(widgetColor);

    public void ResetColors()
    {
        backgroundColor = defaultBackgroundColor;
        colors = RendererColors.Default;
    }

    public RendererColors colors;
    public Vector4 normalColor => colors.normalColor;
    public Vector4 trigColor => colors.trigColor;
    public Vector4 mvptColor => colors.mvptColor;
    public Vector4 sfxColor => colors.sfxColor;
    public Vector4 selectedColor => colors.selectedColor;
    public Vector4 selectedObjectColor => colors.selectedObjectColor;

#if DEBUG
    public void DrawBoundingBox(BoundingBox bbox) => _widgetRenderer.DrawBoundingBox(this, bbox);
#endif

    public void DrawCube(Matrix world, bool isSelected, float multiplier = 0.5f, Vector4? color = null) =>
        _widgetRenderer.DrawCube(this, world, isSelected, multiplier, color);

    public void DrawPyramid(Matrix world, bool isSelected, float multiplier = 0.5f, Vector4? color = null) =>
        _widgetRenderer.DrawPyramid(this, world, isSelected, multiplier, color);

    public void DrawSphere(Matrix world, bool isSelected, Vector4 normalColor) =>
        _widgetRenderer.DrawSphere(this, world, isSelected, normalColor);

    public void DrawDetectionSector(Matrix world, float fov) =>
        _widgetRenderer.DrawDetectionSector(this, world, fov);

    public void DrawSphere(BoundingSphere sphere, bool isSelected, Vector4 normalColor) =>
        _widgetRenderer.DrawSphere(this, sphere, isSelected, normalColor);

    public void DrawCylinder(Matrix world, bool isSelected, Vector4 normalColor) =>
        _widgetRenderer.DrawCylinder(this, world, isSelected, normalColor);

    public void DrawPlane(Matrix world, bool isSelected, uint textureAssetID, Vector3 uvAnimOffset) =>
        _widgetRenderer.DrawPlane(this, world, isSelected, textureAssetID, uvAnimOffset);

    public void DrawPlaneText(Matrix world, bool isSelected, Vector3 uvAnimOffset, ShaderResourceView texture = null) =>
        _widgetRenderer.DrawPlaneText(this, world, isSelected, uvAnimOffset, texture);

    public List<SharpDX.Direct3D11.Buffer> completeVertexBufferList = new List<SharpDX.Direct3D11.Buffer>();

    public void DrawSpline(SharpDX.Direct3D11.Buffer VertexBuffer, int vertexCount, Matrix world, Vector4 color, bool lineList) =>
        _widgetRenderer.DrawSpline(this, VertexBuffer, vertexCount, world, color, lineList);

    private bool playingFly = false;
    private bool recordingFly = false;
    private InternalFlyEditor flyToPlay;

    public void PlayFly(InternalFlyEditor internalFlyEditor)
    {
        playingFly = true;
        flyToPlay = internalFlyEditor;
    }

    public void RecordFly(InternalFlyEditor internalFlyEditor)
    {
        recordingFly = true;
        flyToPlay = internalFlyEditor;
    }

    public void StopFly()
    {
        playingFly = false;
        recordingFly = false;
        flyToPlay = null;
    }

    public Matrix viewProjection;
    public Color4 backgroundColor;
    public static Color4 defaultBackgroundColor => new Color4(0.05f, 0.05f, 0.15f, 1f);

    public BoundingFrustum frustum;

    public bool isDrawingUI = false;
    public const float DefaultLODTDistance = 10000f;
    public bool RenderVertexColors = true;
    public bool WireframeWidgets = false;
    public float WidgetAlpha;

    private AssetFOG _fog;
    private SceneFogState? _activeFogState;

    public AssetFOG Fog
    {
        get => _fog;
        set
        {
            _fog = value;
            _activeFogState = value != null ? SceneFogState.FromLegacy(value) : null;
            if (value != null)
                backgroundColor = new Color4(value.BackgroundColor.ToVector4());
            else
                backgroundColor = defaultBackgroundColor;
        }
    }

    public SceneFogState? ActiveFogState
    {
        get => _activeFogState;
        set
        {
            _activeFogState = value;
            if (!value.HasValue)
            {
                _fog = null;
                backgroundColor = defaultBackgroundColor;
            }
            else
            {
                if (_fog != null && _fog.assetID != value.Value.AssetID)
                    _fog = null;
                backgroundColor = new Color4(value.Value.BackgroundColor);
            }
        }
    }

    private Stopwatch stopwatch = new Stopwatch();
    private const float TARGET_FRAME_TIME = 1.0f / 60.0f;
    private const float MAX_MOVEMENT_PREVIEW_STEP = 0.25f;
#if DEBUG
    public static int TotalDrawCalls = 0;
    public static int TotalVerticesDrawn = 0;
    public static int TotalObjectsDrawn = 0;
    public static int TotalAtomicsDrawn = 0;
    public List<string> debugSelectedObjects = new();
#endif

    public float TransformScaleFactor { get; private set; } = 1.0f;

    private PresentOutcome MainLoop(System.Drawing.Size controlSize)
    {
        if (controlSize.Width <= 0 || controlSize.Height <= 0)
        {
            if (stopwatch.IsRunning)
                stopwatch.Reset();
            return PresentOutcome.Presented;
        }

        if (!stopwatch.IsRunning)
        {
            stopwatch.Start(); // Start the stopwatch for the first frame
        }

        //Resizing
        if (device.MustResize)
        {
            DxgiDeviceLossKind resizeLoss = device.Resize();
            if (resizeLoss != DxgiDeviceLossKind.None)
            {
                HandleDeviceLoss(resizeLoss);
                return resizeLoss == DxgiDeviceLossKind.DeviceReset
                    ? PresentOutcome.DeviceReset
                    : PresentOutcome.DeviceRemoved;
            }
            Camera.AspectRatio = ComputeSafeAspectRatio(controlSize.Width, controlSize.Height);
        }

        // Calculate the time elapsed since the last frame
        float elapsedSeconds = Convert.ToSingle(stopwatch.Elapsed.TotalSeconds);
        stopwatch.Restart(); // Restart the stopwatch for the next frame

        // Calculate the scaling factor
        TransformScaleFactor = elapsedSeconds / TARGET_FRAME_TIME;

        // Movement preview advances by real time, measured in 60 fps frames. Long pauses (e.g. a dialog box) are capped so objects don't jump ahead.
        double movementPreviewFrames = Math.Min(elapsedSeconds, MAX_MOVEMENT_PREVIEW_STEP) / TARGET_FRAME_TIME;

        viewportHost?.ProcessKeyboardInput();
        Camera.Update();

        sharpFPS.Update();

        device.Clear(backgroundColor);
#if DEBUG
        TotalDrawCalls = 0;
        TotalVerticesDrawn = 0;
        TotalObjectsDrawn = 0;
        TotalAtomicsDrawn = 0;
        debugSelectedObjects.Clear();
#endif

        SceneFogState? activeFog = ActiveFogState ?? SceneState.ActiveFogState;
        if (!Visibility.FogHidden && activeFog.HasValue)
            Camera.FarPlane = SharpCamera.ClampFarPlane(activeFog.Value.EndDistance);

        frameLighting = FrameLightingData.Create(activeFog, Visibility.FogHidden, SceneState.ActiveLightKitState, Visibility.LightKitHidden);
        frameBuffer.UpdateValue(frameLighting.ToFrameRenderData());

        try
        {
            if (isDrawingUI)
            {
                viewProjection = Matrix.OrthoOffCenterRH(0, 640, -480, 0, -Camera.FarPlane, Camera.FarPlane);

                _uiAssets.Clear();
                foreach (IAssetRenderAdapter a in Assets.GetRenderAdaptersSnapshot())
                    if (a.IsUI && a.ShouldDraw(this))
                        _uiAssets.Add(new UiRenderEntry(a, a.UiSortZ, _uiAssets.Count));

                _uiAssets.Sort(UiAssetComparer);
                for (int i = 0; i < _uiAssets.Count; i++)
                    _uiAssets[i].Adapter.Draw(this);
            }
            else
            {
                if (recordingFly)
                    flyToPlay.Record();
                else if (playingFly)
                    flyToPlay.Play();

                Matrix view = Camera.ViewMatrix;
                viewProjection = view * Camera.ProjectionMatrix;
                frustum = new BoundingFrustum(view * Camera.BiggerFovProjectionMatrix);

                device.SetFillModeDefault();
                WidgetAlpha = 0.5f;

                _jspNodes.Clear();
                var jspSnapshot = Assets.GetRenderableJSPsSnapshot();
                foreach (var a in jspSnapshot)
                {
                    var jspAdapter = Assets.GetJspRenderAdapter(a);
                    if (!jspAdapter.ShouldDraw(this))
                        continue;

                    var model = GpuResources.GetModel(a.assetID);
                    var nodeInfos = Assets.GetFromJspNodeInfos(a.assetID);
                    if (a.assetType == AssetType.JSP &&
                        model != null && nodeInfos != null && nodeInfos.Length == model.meshList.Count)
                    {
#if DEBUG
                        TotalObjectsDrawn++;
#endif
                        for (int i = model.meshList.Count - 1; i >= 0; i--)
                        {
                            if (model.meshList[i] == null)
                                continue;
                            if (!ShouldDrawAtomic(ref frustum, model.atomicBounds, i, a.isSelected))
                                continue;
                            _jspNodes.Add(new JspRenderNode(a, i, nodeInfos, _jspNodes.Count, jspAdapter, model));
                        }
                    }
                    else
                        jspAdapter.Draw(this);
                }

                SortJspNodes(_jspNodes);
                for (int i = 0; i < _jspNodes.Count; i++)
                {
                    var node = _jspNodes[i];
                    if (node.NodeInfos[node.AtomicIndex].sortOrder < 2)
                        node.Adapter.DrawNode(this, node.Model, node.AtomicIndex, node.NodeInfos);
                }
                device.SetPixelShaderResource(1, null);

                _visibleAssets.Clear();
                foreach (IAssetRenderAdapter a in Assets.GetRenderAdaptersSnapshot())
                {
                    if (a.ShouldDraw(this))
                        _visibleAssets.Add(a);
                    if (EntityRenderAdapter.MovementPreview)
                        a.UpdateMovementPreview(movementPreviewFrames);
                }

                _transparentAssets.Clear();
                _widgetAssets.Clear();

                for (int i = 0; i < _visibleAssets.Count; i++)
                {
                    IAssetRenderAdapter a = _visibleAssets[i];
                    if (a.IsWidget)
                        _widgetAssets.Add(new TransparentAdapterEntry(a, a.GetCameraDepth(Camera.Position, Camera.Forward)));
                    else if (a.SpecialBlendMode(this))
                        _transparentAssets.Add(new TransparentAdapterEntry(a, a.GetCameraDepth(Camera.Position, Camera.Forward)));
                    else
                        a.Draw(this);
                }

                for (int i = 0; i < _jspNodes.Count; i++)
                {
                    var node = _jspNodes[i];
                    if (node.NodeInfos[node.AtomicIndex].sortOrder >= 2)
                        node.Adapter.DrawNode(this, node.Model, node.AtomicIndex, node.NodeInfos);
                }
                device.SetPixelShaderResource(1, null);

                _transparentAssets.Sort(TransparentAdapterDepthComparer);
                for (int i = 0; i < _transparentAssets.Count; i++)
                    _transparentAssets[i].Adapter.Draw(this);

                _widgetAssets.Sort(TransparentAdapterDepthComparer);
                if (WireframeWidgets)
                {
                    for (int i = 0; i < _widgetAssets.Count; i++)
                    {
                        IAssetRenderAdapter a = _widgetAssets[i].Adapter;
                        if (a.IsSelected)
                        {
                            WidgetAlpha = 0.4f;
                            device.SetFillModeSolid();
                            a.Draw(this);
                        }
                        WidgetAlpha = 0.9f;
                        device.SetFillModeWireframe();
                        _widgetRenderer.DrawingWidgetWireframe = true;
                        try
                        {
                            a.Draw(this);
                        }
                        finally
                        {
                            _widgetRenderer.DrawingWidgetWireframe = false;
                        }
                    }
                }
                else
                {
                    WidgetAlpha = 0.3f;
                    for (int i = 0; i < _widgetAssets.Count; i++)
                        _widgetAssets[i].Adapter.Draw(this);
                }

                if (showSelectionOutline)
                {
                    _selectedOutlineAssets.Clear();
                    foreach (var jsp in jspSnapshot)
                        if (jsp.isSelected)
                            _selectedOutlineAssets.Add(Assets.GetJspRenderAdapter(jsp));
                    for (int i = 0; i < _visibleAssets.Count; i++)
                        if (_visibleAssets[i].IsSelected)
                            _selectedOutlineAssets.Add(_visibleAssets[i]);
                    if (_selectedOutlineAssets.Count > 0)
                        DrawSelectionOutline(_selectedOutlineAssets);
                }
            }
        }
        finally
        {
            _jspNodes.Clear();
            _visibleAssets.Clear();
            _transparentAssets.Clear();
            _widgetAssets.Clear();
            _uiAssets.Clear();
            _selectedOutlineAssets.Clear();
        }
#if DEBUG
        device.Font.Begin();
        device.Font.DrawString($"Draw Calls: {TotalDrawCalls}", 0, 0);
        device.Font.DrawString($"Vertices: {TotalVerticesDrawn}", 0, 20);
        device.Font.DrawString($"Frame Time (ms): {elapsedSeconds * 1000}", 0, 40);
        device.Font.DrawString($"Objects: {TotalObjectsDrawn}", 0, 60);
        device.Font.DrawString($"Atomics: {TotalAtomicsDrawn}", 0, 80);
        for (int i = 0; i < debugSelectedObjects.Count; i++)
            device.Font.DrawString(debugSelectedObjects[i], 1000, i * 15);
        device.Font.End();
#endif
        device.SetCullModeNone();
        device.ApplyRasterState();
        device.SetBlendStateAlphaBlend();
        device.UpdateAllStates();

        viewportHost?.RenderOverlays(this);
        device.InvalidatePipelineStateCache();

        return device.Present();
    }

    /// <summary>
    /// Advances rendering by at most one frame when invoked from WinForms Application.Idle.
    /// Returns null when rendering is permanently stopped (disposed or device lost),
    /// 0 when ready to render again immediately on the next idle iteration, or a positive
    /// millisecond delay to schedule the wakeup timer without busy-waiting.
    /// </summary>
    public int? StepFrame(Control control)
    {
        if (disposed || (device == null && RecoveryAttemptOverride == null))
        {
            if (stopwatch != null && stopwatch.IsRunning)
                stopwatch.Reset();
            return null;
        }

        if (_recoveryState.State == DeviceRecoveryState.RecoveryFailed)
        {
            if (stopwatch != null && stopwatch.IsRunning)
                stopwatch.Reset();
            return null;
        }

        if (IsWindowPaused(control))
        {
            if (stopwatch != null && stopwatch.IsRunning)
                stopwatch.Reset();
            return RenderLoopPolicy.PausedPollIntervalMs;
        }

        long now = Stopwatch.GetTimestamp();

        if (_recoveryState.State == DeviceRecoveryState.Recovering)
        {
            double elapsedSinceAttemptMs = _lastRecoveryAttemptTimestamp == 0
                ? (_recoveryState.NextRetryDelayMs ?? 0)
                : Stopwatch.GetElapsedTime(_lastRecoveryAttemptTimestamp, now).TotalMilliseconds;

            if (!RenderLoopPolicy.ShouldAttemptRecovery(_recoveryState, isWindowPaused: false, elapsedSinceAttemptMs))
            {
                return RenderLoopPolicy.ComputeNextWakeupDelayMs(
                    _recoveryState,
                    isWindowPaused: false,
                    isOccluded: false,
                    elapsedSinceLastEventMs: elapsedSinceAttemptMs);
            }

            _lastRecoveryAttemptTimestamp = now;
            bool recovered = TryRecoverDevice();
            _recoveryState = RenderLoopPolicy.ApplyRecoveryAttemptResult(_recoveryState, recovered);
            RecoveryStateChanged?.Invoke(_recoveryState);

            if (recovered)
                return 0;

            if (stopwatch != null && stopwatch.IsRunning)
                stopwatch.Reset();
            return _recoveryState.NextRetryDelayMs;
        }

        if (IsOccluded)
        {
            double elapsedSinceProbeMs = _lastOcclusionProbeTimestamp == 0
                ? RenderLoopPolicy.OcclusionProbeIntervalMs
                : Stopwatch.GetElapsedTime(_lastOcclusionProbeTimestamp, now).TotalMilliseconds;

            if (!RenderLoopPolicy.ShouldProbeOcclusion(IsOccluded, IsDeviceLost, isWindowPaused: false, elapsedSinceProbeMs))
            {
                return RenderLoopPolicy.ComputeNextWakeupDelayMs(
                    isDeviceLost: false,
                    isWindowPaused: false,
                    isOccluded: true,
                    elapsedSinceLastProbeMs: elapsedSinceProbeMs);
            }

            _lastOcclusionProbeTimestamp = now;
            PresentOutcome probeOutcome = device.TestPresent();
            var probeTransition = RenderLoopPolicy.ApplyPresentOutcome(IsOccluded, probeOutcome);
            if (probeTransition.IsDeviceLost)
            {
                HandleDeviceLoss(probeTransition.DeviceLossKind);
                return _recoveryState.NextRetryDelayMs;
            }

            IsOccluded = probeTransition.IsOccluded;
            if (IsOccluded)
            {
                if (stopwatch.IsRunning)
                    stopwatch.Reset();
                return RenderLoopPolicy.OcclusionProbeIntervalMs;
            }
        }

        PresentOutcome presentOutcome;
        try
        {
            presentOutcome = MainLoop(control.ClientSize);
        }
        catch (SharpDXException ex)
        {
            DxgiDeviceLossKind loss = RenderLoopPolicy.ClassifyDeviceLoss(ex);
            if (loss != DxgiDeviceLossKind.None)
            {
                HandleDeviceLoss(loss);
                return _recoveryState.NextRetryDelayMs;
            }
            throw;
        }

        long afterPresent = Stopwatch.GetTimestamp();

        var transition = RenderLoopPolicy.ApplyPresentOutcome(IsOccluded, presentOutcome);
        if (transition.IsDeviceLost)
        {
            HandleDeviceLoss(transition.DeviceLossKind);
            return _recoveryState.NextRetryDelayMs;
        }

        if (transition.IsOccluded)
        {
            IsOccluded = true;
            _lastOcclusionProbeTimestamp = afterPresent;
            if (stopwatch.IsRunning)
                stopwatch.Reset();
            return RenderLoopPolicy.OcclusionProbeIntervalMs;
        }

        IsOccluded = false;
        return 0;
    }

    private void DisposeModels() => _widgetRenderer.DisposeModels(GpuResources);

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;

        if (_additionalResourceOwners != null)
        {
            var ownersSnapshot = _additionalResourceOwners.ToArray();
            _additionalResourceOwners.Clear();
            foreach (var owner in ownersSnapshot)
            {
                if (owner == null || ReferenceEquals(owner, Assets) || ReferenceEquals(owner, textureProvider))
                    continue;
                try
                {
                    owner.ReleaseGpuResources();
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning($"Ignoring exception while releasing GPU resource owner during dispose: {ex.Message}");
                }
            }
        }

        Assets?.ReleaseGpuResources();
        if (textureProvider is IGpuResourceOwner textureOwner)
            textureOwner.ReleaseGpuResources();
        else
            textureProvider?.DisposeTextures();

        DisposeDefaultTextures();
        DisposeModels();
        DisposeShaders();
        DisposeTrackedBuffers();

        GpuResources.Dispose();
        device?.Dispose();
    }
}
