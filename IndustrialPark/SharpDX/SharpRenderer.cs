using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.RenderData;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class SharpRenderer : IRenderContext, IDisposable
{
    private readonly List<JspRenderNode> _jspNodes = new();
    private readonly List<JspRenderNode> _invisibleJspNodes = new();
    private readonly List<IAssetRenderAdapter> _visibleAssets = new();
    private readonly List<IAssetRenderAdapter> _skyDomes = new();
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

        InitializeDeviceAndResources(
            createDevice: () => new SharpDevice(control, false),
            clientSizeProvider: () => control.ClientSize,
            loadModels: LoadModels,
            setSharpShader: SetSharpShader,
            loadTexture: LoadTexture);
    }

    internal void InitializeDeviceAndResources(
        Func<SharpDevice> createDevice,
        Func<System.Drawing.Size> clientSizeProvider,
        Action loadModels,
        Action setSharpShader,
        Action loadTexture)
    {
        try
        {
            device = createDevice() ?? throw new InvalidOperationException("Direct3D 11 device creation returned null.");
            device.TextureProvider = textureProvider;
            device.MeshRegistry = completeMeshList;
            InitializePostDeviceResources(clientSizeProvider, loadModels, setSharpShader, loadTexture);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void InitializePostDeviceResources(
        Func<System.Drawing.Size> clientSizeProvider,
        Action loadModels,
        Action setSharpShader,
        Action loadTexture)
    {
        try
        {
            loadModels();

            sharpFPS = new SharpFPS();
            System.Drawing.Size clientSize = clientSizeProvider();
            Camera.AspectRatio = ComputeSafeAspectRatio(clientSize.Width, clientSize.Height);
            Camera.Reset();
            ResetColors();
            setSharpShader();
            loadTexture();
        }
        catch
        {
            Dispose();
            throw;
        }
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

    internal void UpdateBasicBuffer(in DefaultRenderData data) =>
        _shaderPipeline.UpdateBasicBuffer(in data);

    internal void UpdateTintedBuffer(in UvAnimRenderData data) =>
        _shaderPipeline.UpdateTintedBuffer(in data);

    internal void UpdateFogLightObjectBuffer(in FogLightObjectRenderData data) =>
        _shaderPipeline.UpdateFogLightObjectBuffer(in data);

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

    public ShaderResourceView whiteDefault;
    public ShaderResourceView arrowDefault;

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

    public void DrawSpline(SharpDX.Direct3D11.Buffer VertexBuffer, int vertexCount, Matrix world, Vector4 color, bool lineList) =>
        _widgetRenderer.DrawSpline(this, VertexBuffer, vertexCount, world, color, lineList);

    internal enum FlySessionMode
    {
        None,
        Playing,
        Recording,
    }

    private FlySessionMode flySessionMode = FlySessionMode.None;
    private InternalFlyEditor flyToPlay;

    internal FlySessionMode ActiveFlySessionMode => flySessionMode;
    internal InternalFlyEditor ActiveFlyEditor => flyToPlay;

    private static bool IsFlyEditorAlive(InternalFlyEditor editor) =>
        editor != null && !editor.IsDisposed && !editor.Disposing;

    private void BeginFlySession(InternalFlyEditor internalFlyEditor, FlySessionMode mode)
    {
        if (!IsFlyEditorAlive(internalFlyEditor))
            return;

        InternalFlyEditor previous = flyToPlay;
        flyToPlay = internalFlyEditor;
        flySessionMode = mode;

        if (previous != null && !ReferenceEquals(previous, internalFlyEditor))
            previous.StopFromRenderer();
    }

    public void PlayFly(InternalFlyEditor internalFlyEditor) =>
        BeginFlySession(internalFlyEditor, FlySessionMode.Playing);

    public void RecordFly(InternalFlyEditor internalFlyEditor) =>
        BeginFlySession(internalFlyEditor, FlySessionMode.Recording);

    public void StopFly()
    {
        flySessionMode = FlySessionMode.None;
        flyToPlay = null;
    }

    public void StopFly(InternalFlyEditor internalFlyEditor)
    {
        if (internalFlyEditor != null && ReferenceEquals(flyToPlay, internalFlyEditor))
            StopFly();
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
}
