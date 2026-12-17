using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using IndustrialPark.RenderData;
using IndustrialPark.SoundUtility;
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
    public readonly record struct JspRenderNode(AssetJSP Asset, int AtomicIndex, xJSPNodeInfo[] NodeInfos, int Sequence);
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
        if (completeMeshList != null)
        {
            foreach (SharpMesh mesh in completeMeshList)
                mesh?.Dispose();
            completeMeshList.Clear();
        }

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
    public void CalculateTransformation(Asset asset)
    {
        if (asset != null)
            Assets?.RecalculateTransformation(asset.assetID);
    }
    public void SetupAsset(Action<SharpRenderer> setupAction) => setupAction?.Invoke(this);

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

    public SharpShader basicShader;
    public ConstantBuffer<DefaultRenderData> basicBuffer;

    public SharpShader tintedShader;
    public ConstantBuffer<UvAnimRenderData> tintedBuffer;

    public ConstantBuffer<FrameRenderData> frameBuffer;

    public SharpShader fogLightShader;
    public SharpShader fogLightDualShader;
    public ConstantBuffer<FogLightObjectRenderData> fogLightObjectBuffer;
    public ConstantBuffer<FogLightSubsetRenderData> fogLightSubsetBuffer;
    private FogLightSubsetRenderData _lastFogLightSubsetData;
    private bool _hasFogLightSubsetData;
    public FrameLightingData frameLighting;

    public VertexShader outlineVertexShader;
    public PixelShader outlinePixelShader;
    public ConstantBuffer<OutlineRenderData> outlineBuffer;

    public bool showSelectionOutline = true;
    /// <summary>
    /// True while selected assets are being drawn into the selection mask, so they can skip drawing extras (e.g. debug bounding boxes) that shouldn't be outlined
    /// </summary>
    public bool isDrawingSelectionMask { get; private set; }
    public int selectionOutlineThickness = 2;

    public SharpShader jspShader;
    public SharpShader jspDualShader;
    public ConstantBuffer<JspObjectRenderData> jspObjectBuffer;
    public ConstantBuffer<JspSubsetRenderData> jspSubsetBuffer;
    private JspObjectRenderData _lastJspObjectData;
    private bool _hasJspObjectData;
    private JspSubsetRenderData _lastJspSubsetData;
    private bool _hasJspSubsetData;

    internal void UpdateFogLightSubsetBuffer(in FogLightSubsetRenderData data)
    {
        if (_hasFogLightSubsetData && _lastFogLightSubsetData.Equals(data))
            return;

        fogLightSubsetBuffer.UpdateValue(in data);
        _lastFogLightSubsetData = data;
        _hasFogLightSubsetData = true;
    }

    internal void UpdateJspObjectBuffer(in JspObjectRenderData data)
    {
        if (_hasJspObjectData && _lastJspObjectData.Equals(data))
            return;

        jspObjectBuffer.UpdateValue(in data);
        _lastJspObjectData = data;
        _hasJspObjectData = true;
    }

    internal bool TryUpdateJspObjectBuffer(in JspObjectRenderData data, Action<JspObjectRenderData> upload)
    {
        if (_hasJspObjectData && _lastJspObjectData.Equals(data))
            return false;

        upload(data);
        _lastJspObjectData = data;
        _hasJspObjectData = true;
        return true;
    }

    internal void ResetJspObjectBufferCache()
    {
        _hasJspObjectData = false;
    }

    internal void UpdateJspSubsetBuffer(in JspSubsetRenderData data)
    {
        if (_hasJspSubsetData && _lastJspSubsetData.Equals(data))
            return;

        jspSubsetBuffer.UpdateValue(in data);
        _lastJspSubsetData = data;
        _hasJspSubsetData = true;
    }

    private void DisposeShaders()
    {
        Utilities.Dispose(ref basicBuffer);
        Utilities.Dispose(ref basicShader);
        Utilities.Dispose(ref tintedBuffer);
        Utilities.Dispose(ref tintedShader);
        Utilities.Dispose(ref frameBuffer);
        Utilities.Dispose(ref fogLightObjectBuffer);
        Utilities.Dispose(ref fogLightSubsetBuffer);
        Utilities.Dispose(ref fogLightShader);
        Utilities.Dispose(ref fogLightDualShader);
        Utilities.Dispose(ref jspObjectBuffer);
        Utilities.Dispose(ref jspSubsetBuffer);
        Utilities.Dispose(ref jspShader);
        Utilities.Dispose(ref jspDualShader);
        Utilities.Dispose(ref outlineBuffer);
        Utilities.Dispose(ref outlineVertexShader);
        Utilities.Dispose(ref outlinePixelShader);
        _hasFogLightSubsetData = false;
        _hasJspObjectData = false;
        _hasJspSubsetData = false;
    }

    public void SetSharpShader()
    {
        DisposeShaders();
        string resourcesFolder = viewportHost?.ResourcesFolder ?? Path.Combine(Application.StartupPath, "Resources");
        try
        {
            basicShader = new SharpShader(device, Path.Combine(resourcesFolder, "SharpDX", "Shader_Basic.hlsl"),
                new SharpShaderDescription() { VertexShaderFunction = "VS", PixelShaderFunction = "PS" },
                new InputElement[] {
                        new InputElement("POSITION", 0, Format.R32G32B32_Float, 0, 0)
                });

            basicBuffer = new ConstantBuffer<DefaultRenderData>(device.Device);

            tintedShader = new SharpShader(device, Path.Combine(resourcesFolder, "SharpDX", "Shader_Tinted.hlsl"),
                new SharpShaderDescription() { VertexShaderFunction = "VS", PixelShaderFunction = "PS" },
                new InputElement[] {
                        new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                        new InputElement("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0),
                        new InputElement("TEXCOORD", 0, Format.R32G32_Float, 20, 0)
                });

            tintedBuffer = new ConstantBuffer<UvAnimRenderData>(device.Device);

            frameBuffer = new ConstantBuffer<FrameRenderData>(device.Device);

            fogLightShader = new SharpShader(device, Path.Combine(resourcesFolder, "SharpDX", "Shader_FogLight.hlsl"),
                new SharpShaderDescription() { VertexShaderFunction = "VS", PixelShaderFunction = "PS" },
                new InputElement[] {
                        new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                        new InputElement("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0),
                        new InputElement("TEXCOORD", 0, Format.R32G32_Float, 20, 0),
                        new InputElement("NORMAL", 0, Format.R32G32B32_Float, 28, 0)
                });
            fogLightObjectBuffer = new ConstantBuffer<FogLightObjectRenderData>(device.Device);
            fogLightSubsetBuffer = new ConstantBuffer<FogLightSubsetRenderData>(device.Device);

            fogLightDualShader = new SharpShader(device, Path.Combine(resourcesFolder, "SharpDX", "Shader_FogLight.hlsl"),
                new SharpShaderDescription() { VertexShaderFunction = "VS_Dual", PixelShaderFunction = "PS_Dual" },
                new InputElement[] {
                        new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                        new InputElement("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0),
                        new InputElement("TEXCOORD", 0, Format.R32G32_Float, 20, 0),
                        new InputElement("NORMAL", 0, Format.R32G32B32_Float, 28, 0),
                        new InputElement("TEXCOORD", 1, Format.R32G32_Float, 40, 0)
                });

            jspShader = new SharpShader(device, Path.Combine(resourcesFolder, "SharpDX", "Shader_JSP.hlsl"),
                new SharpShaderDescription() { VertexShaderFunction = "VS", PixelShaderFunction = "PS" },
                new InputElement[] {
                        new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                        new InputElement("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0),
                        new InputElement("TEXCOORD", 0, Format.R32G32_Float, 20, 0),
                        new InputElement("TEXCOORD", 1, Format.R32G32_Float, 40, 0),
                });
            jspObjectBuffer = new ConstantBuffer<JspObjectRenderData>(device.Device);
            jspSubsetBuffer = new ConstantBuffer<JspSubsetRenderData>(device.Device);

            jspDualShader = new SharpShader(device, Path.Combine(resourcesFolder, "SharpDX", "Shader_JSP.hlsl"),
                new SharpShaderDescription() { VertexShaderFunction = "VS", PixelShaderFunction = "PS_Dual" },
                new InputElement[] {
                        new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                        new InputElement("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0),
                        new InputElement("TEXCOORD", 0, Format.R32G32_Float, 20, 0),
                        new InputElement("TEXCOORD", 1, Format.R32G32_Float, 40, 0),
                });

            // The outline is a fullscreen pass with no vertex input, so it doesn't use SharpShader (which needs an input layout)
            string outlinePath = Path.Combine(resourcesFolder, "SharpDX", "Shader_Outline.hlsl");
            using (var vsByteCode = SharpDX.D3DCompiler.ShaderBytecode.CompileFromFile(outlinePath, "VS", "vs_5_0"))
                outlineVertexShader = new VertexShader(device.Device, vsByteCode);
            using (var psByteCode = SharpDX.D3DCompiler.ShaderBytecode.CompileFromFile(outlinePath, "PS", "ps_5_0"))
                outlinePixelShader = new PixelShader(device.Device, psByteCode);
            outlineBuffer = new ConstantBuffer<OutlineRenderData>(device.Device);
        }
        catch
        {
            DisposeShaders();
            throw;
        }
    }

    /// <summary>
    /// Draws the selected assets into an offscreen mask, then draws an outline around the mask onto the back buffer.
    /// </summary>
    private void DrawSelectionOutline(List<IAssetRenderAdapter> assets)
    {
        if (assets.Count == 0)
            return;

        var context = device.DeviceContext;
        try
        {
            device.SetSelectionMaskTarget();
            device.SelectionMaskMode = true;

            device.SetFillModeSolid();
            device.SetCullModeDefault();
            device.ApplyRasterState();
            device.SetDefaultDepthState();
            device.SetBlendStateAlphaBlend();
            device.UpdateAllStates();

            isDrawingSelectionMask = true;
            for (int i = 0; i < assets.Count; i++)
                assets[i].Draw(this);
            isDrawingSelectionMask = false;
            device.SelectionMaskMode = false;

            device.SetDefaultTargers();

            device.SetCullModeNone();
            device.SetFillModeDefault();
            device.ApplyRasterState();
            device.SetDepthStateNone();
            device.SetBlendStateAlphaBlend();
            device.UpdateAllStates();

            outlineBuffer.UpdateValue(new OutlineRenderData()
            {
                Color = new Vector4(selectedColor.X, selectedColor.Y, selectedColor.Z, 1f),
                Settings = new Vector4(selectionOutlineThickness, 0, 0, 0)
            });

            device.InvalidatePipelineStateCache();
            context.InputAssembler.InputLayout = null;
            context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.TriangleList;
            context.VertexShader.Set(outlineVertexShader);
            context.PixelShader.Set(outlinePixelShader);
            context.GeometryShader.Set(null);
            context.DomainShader.Set(null);
            context.HullShader.Set(null);
            context.PixelShader.SetConstantBuffer(0, outlineBuffer.Buffer);
            context.PixelShader.SetShaderResource(0, device.SelectionMaskResourceView);

            context.Draw(3, 0);
        }
        finally
        {
            isDrawingSelectionMask = false;
            device.SelectionMaskMode = false;
            device.InvalidatePipelineStateCache();
            device.SetPixelShaderResource(0, null);
            device.SetDefaultTargers();
            device.SetCullModeNone();
            device.SetFillModeDefault();
            device.ApplyRasterState();
            device.SetDefaultDepthState();
            device.SetBlendStateAlphaBlend();
            device.UpdateAllStates();
        }
    }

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

    public SharpMesh Cube { get; private set; }
    public SharpMesh Cylinder { get; private set; }
    public SharpMesh Pyramid { get; private set; }
    public SharpMesh Sphere { get; private set; }
    public SharpMesh Plane { get; private set; }
    public SharpMesh Torus { get; private set; }
    public SharpMesh Cone { get; private set; }
    public SharpDX.Direct3D11.Buffer GizmoVertexBuffer { get; private set; }
    public SharpDX.Direct3D11.Buffer CamVertexBuffer => GpuResources?.GetSharedBuffer(GpuResourceRegistry.CameraLineBufferKey);
    public HashSet<SharpMesh> completeMeshList { get; } = new HashSet<SharpMesh>();
    private SharpMesh cubeWireframe;
    private SharpMesh cylinderWireframe;
    private SharpMesh sphereWireframe;
    private bool drawingWidgetWireframe;
    private readonly Dictionary<float, SharpMesh> detectionSectors = new();
#if DEBUG
    public SharpMesh BoundingBox { get; private set; }
    public List<Vector3> boundingBoxVertices;
#endif

    public List<Vector3> cubeVertices;
    public List<RenderWareFile.Triangle> cubeTriangles;
    public List<Vector3> cylinderVertices;
    public List<RenderWareFile.Triangle> cylinderTriangles;
    public List<Vector3> pyramidVertices;
    public List<RenderWareFile.Triangle> pyramidTriangles;
    public List<Vector3> sphereVertices;
    public List<RenderWareFile.Triangle> sphereTriangles;
    public List<Vector3> planeVertices;
    public List<RenderWareFile.Triangle> planeTriangles;
    public List<Vector3> torusVertices;
    public List<RenderWareFile.Triangle> torusTriangles;
    public List<Vector3> coneVertices;
    public List<RenderWareFile.Triangle> coneTriangles;

    public void LoadModels()
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(SharpRenderer));

        DisposeModels();
        try
        {
            Cube = CreateShapeMesh(WidgetShapes.Box(), out cubeVertices, out cubeTriangles, out cubeWireframe);
            Cylinder = CreateShapeMesh(WidgetShapes.Cylinder(), out cylinderVertices, out cylinderTriangles, out cylinderWireframe);
            Pyramid = CreateShapeMesh(WidgetShapes.Pyramid(), out pyramidVertices, out pyramidTriangles, out _);
            Sphere = CreateShapeMesh(WidgetShapes.Sphere(0.5f, 32, 16), out sphereVertices, out sphereTriangles, out _, createWireframe: false);
            CreateShapeMesh(WidgetShapes.Sphere(0.5f, 12, 6), out _, out _, out sphereWireframe, createSolid: false);
            Torus = CreateShapeMesh(WidgetShapes.Torus(), out torusVertices, out torusTriangles, out _);
            Cone = CreateShapeMesh(WidgetShapes.Cone(), out coneVertices, out coneTriangles, out _);

            CreatePlaneMesh();
#if DEBUG
            CreateBoundingBoxMesh();
#endif
            GizmoVertexBuffer = SharpDX.Direct3D11.Buffer.Create(device.Device, BindFlags.VertexBuffer, [Vector3.Zero, Vector3.ForwardLH]);
            GpuResources.SetSharedBuffer(
                GpuResourceRegistry.CameraLineBufferKey,
                SharpDX.Direct3D11.Buffer.Create(device.Device, BindFlags.VertexBuffer, [Vector3.Zero, Vector3.Up * 0.8f]));
        }
        catch
        {
            DisposeModels();
            throw;
        }
    }

    private SharpMesh CreateShapeMesh(ShapeGeometry shape, out List<Vector3> vertices,
        out List<RenderWareFile.Triangle> triangles, out SharpMesh wireframe,
        bool createSolid = true, bool createWireframe = true)
    {
        vertices = shape.Vertices;
        triangles = shape.Triangles;
        var vertexData = vertices.Select(v => new Vertex(v)).ToArray();
        wireframe = createWireframe && shape.WireframeIndices.Count != 0 ? SharpMesh.Create(device, vertexData,
            shape.WireframeIndices.ToArray(), SharpDX.Direct3D.PrimitiveTopology.LineList) : null;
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

    public void CreatePlaneMesh()
    {
        planeVertices = [];
        planeTriangles = [];

        List<VertexColoredTextured> vertexList = new List<VertexColoredTextured>
        {
            new VertexColoredTextured(new Vector3(0f, 0f, 0), new Vector2(0, -1), new Color(255, 255, 255, 255)),
            new VertexColoredTextured(new Vector3(0f, -1, 0), new Vector2(0, 0), new Color(255, 255, 255, 255)),
            new VertexColoredTextured(new Vector3(1f, 0f, 0), new Vector2(1, -1), new Color(255, 255, 255, 255)),
            new VertexColoredTextured(new Vector3(1f, -1f, 0), new Vector2(1, 0), new Color(255, 255, 255, 255))
        };

        foreach (VertexColoredTextured v in vertexList)
            planeVertices.Add((Vector3)v.Position);

        List<int> indexList = new List<int>
        {
            0, 1, 2, 3, 2, 1
        };

        planeTriangles.Add(new RenderWareFile.Triangle(0, 0, 1, 2));
        planeTriangles.Add(new RenderWareFile.Triangle(0, 3, 2, 1));

        var plane = SharpMesh.Create(device, vertexList.ToArray(), indexList.ToArray());
        Plane?.Dispose();
        Plane = plane;
    }

#if DEBUG
    private void CreateBoundingBoxMesh()
    {
        boundingBoxVertices = new()
        {
            new Vector3(-0.5f, 0.5f, -0.5f),
            new Vector3(-0.5f, 0.5f, 0.5f),
            new Vector3(0.5f, 0.5f, 0.5f),
            new Vector3(0.5f, 0.5f, -0.5f),
            new Vector3(-0.5f, -0.5f, -0.5f),
            new Vector3(-0.5f, -0.5f, 0.5f),
            new Vector3(0.5f, -0.5f, 0.5f),
            new Vector3(0.5f, -0.5f, -0.5f),
        };

        List<int> bboxLines = new()
        {
           0, 1, 1, 2, 2, 3, 3, 0, 0, 4, 4, 5, 5, 6, 6, 7, 7, 4, 1, 5, 2, 6, 3, 7
        };

        BoundingBox = SharpMesh.Create(device, boundingBoxVertices.Select(v => new Vertex(v)).ToArray(), bboxLines.ToArray(), SharpDX.Direct3D.PrimitiveTopology.LineList);
    }
#endif

    public void SetSelectionColor(System.Drawing.Color color)
    {
        colors.selectedColor = new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, selectedColor.W);
        colors.selectedObjectColor = new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, selectedObjectColor.W);
    }

    public void SetWidgetColor(System.Drawing.Color color)
    {
        SetWidgetColor(new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, normalColor.W));
    }

    public void SetWidgetColor(Vector4 widgetColor)
    {
        widgetColor.W = normalColor.W;
        colors.normalColor = widgetColor;
    }

    public void SetTrigColor(System.Drawing.Color color)
    {
        SetTrigColor(new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, trigColor.W));
    }

    public void SetTrigColor(Vector4 widgetColor)
    {
        widgetColor.W = trigColor.W;
        colors.trigColor = widgetColor;
    }

    public void SetMvptColor(System.Drawing.Color color)
    {
        SetMvptColor(new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, mvptColor.W));
    }

    public void SetMvptColor(Vector4 widgetColor)
    {
        widgetColor.W = mvptColor.W;
        colors.mvptColor = widgetColor;
    }

    public void SetSfxColor(System.Drawing.Color color)
    {
        SetSfxColor(new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, sfxColor.W));
    }

    public void SetSfxColor(Vector4 widgetColor)
    {
        widgetColor.W = sfxColor.W;
        colors.sfxColor = widgetColor;
    }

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

    DefaultRenderData renderData;

    private void DrawWidgetMesh(SharpMesh mesh, Matrix worldViewProjection, Vector4 color, bool writeDepth = false)
    {
        renderData.worldViewProjection = worldViewProjection;
        renderData.Color = color;

        device.SetCullModeNone();
        device.ApplyRasterState();
        device.SetBlendStateAlphaBlend();
        if (writeDepth)
            device.SetDefaultDepthState();
        else
            device.DisableDepthBufferWrite();
        device.UpdateAllStates();

        basicBuffer.UpdateValue(renderData);
        device.SetVertexShaderConstantBuffer(basicBuffer.Buffer);
        basicShader.Apply();

        mesh.Draw(device);
    }

#if DEBUG
    public void DrawBoundingBox(BoundingBox bbox)
    {
        float height = bbox.Maximum.Y - bbox.Minimum.Y;
        float width = bbox.Maximum.X - bbox.Minimum.X;
        float depth = bbox.Maximum.Z - bbox.Minimum.Z;

        DrawWidgetMesh(
            BoundingBox,
            Matrix.Scaling(width, height, depth) * Matrix.Translation(bbox.Center) * viewProjection,
            new Vector4(1f, 0f, 0f, 1f),
            writeDepth: true);
    }
#endif

    public void DrawCube(Matrix world, bool isSelected, float multiplier = 0.5f, Vector4? color = null)
    {
        var widgetColor = color ?? (isSelected ? selectedColor : normalColor);
        widgetColor.W = WidgetAlpha - (isSelected ? 0.1f : 0);

        DrawWidgetMesh(
            drawingWidgetWireframe ? cubeWireframe : Cube,
            Matrix.Scaling(multiplier) * world * viewProjection,
            widgetColor);
    }

    public void DrawPyramid(Matrix world, bool isSelected, float multiplier = 0.5f, Vector4? color = null)
    {
        var widgetColor = isSelected ? selectedColor : (color ?? normalColor);
        widgetColor.W = WidgetAlpha - (isSelected ? 0.1f : 0);

        DrawWidgetMesh(
            Pyramid,
            Matrix.Scaling(multiplier) * world * viewProjection,
            widgetColor);
    }

    public void DrawSphere(Matrix world, bool isSelected, Vector4 normalColor)
    {
        var widgetColor = isSelected ? selectedColor : normalColor;
        widgetColor.W = WidgetAlpha - (isSelected ? 0.1f : 0);

        DrawWidgetMesh(
            drawingWidgetWireframe ? sphereWireframe : Sphere,
            world * viewProjection,
            widgetColor);
    }

    public void DrawDetectionSector(Matrix world, float fov)
    {
        if (!detectionSectors.TryGetValue(fov, out var mesh))
        {
            mesh = CreateShapeMesh(WidgetShapes.CylindricalSector(fov), out _, out _, out _, createWireframe: false);
            if (detectionSectors.Count >= 32)
            {
                var entry = detectionSectors.First();
                entry.Value.Dispose();
                detectionSectors.Remove(entry.Key);
            }
            detectionSectors.Add(fov, mesh);
        }

        var widgetColor = mvptColor;
        widgetColor.W = WidgetAlpha;

        DrawWidgetMesh(mesh, world * viewProjection, widgetColor);
    }

    public void DrawSphere(BoundingSphere sphere, bool isSelected, Vector4 normalColor)
    {
        var world = Matrix.Scaling(sphere.Radius * 2f) * Matrix.Translation(sphere.Center);
        var widgetColor = isSelected ? selectedColor : normalColor;
        widgetColor.W = WidgetAlpha - (isSelected ? 0.1f : 0);

        DrawWidgetMesh(
            drawingWidgetWireframe ? sphereWireframe : Sphere,
            world * viewProjection,
            widgetColor);
    }

    public void DrawCylinder(Matrix world, bool isSelected, Vector4 normalColor)
    {
        var widgetColor = isSelected ? selectedColor : normalColor;
        widgetColor.W = WidgetAlpha - (isSelected ? 0.1f : 0);

        DrawWidgetMesh(
            drawingWidgetWireframe ? cylinderWireframe : Cylinder,
            world * viewProjection,
            widgetColor);
    }

    public void DrawPlane(Matrix world, bool isSelected, uint textureAssetID, Vector3 uvAnimOffset)
    {
        UvAnimRenderData renderData;
        renderData.worldViewProjection = world * viewProjection;
        renderData.Color = isSelected ? selectedColor : Vector4.One;
        renderData.UvAnimOffset = (Vector4)uvAnimOffset;

        tintedBuffer.UpdateValue(renderData);
        device.SetVertexShaderConstantBuffer(tintedBuffer.Buffer);
        tintedShader.Apply();

        device.SetPixelShaderResource(0, textureProvider?.GetTextureFromDictionary(textureAssetID) ?? whiteDefault);

        Plane.Draw(device);
    }

    public void DrawPlaneText(Matrix world, bool isSelected, Vector3 uvAnimOffset, ShaderResourceView texture = null)
    {
        UvAnimRenderData renderData;
        renderData.worldViewProjection = world * viewProjection;
        renderData.Color = isSelected ? selectedColor : Vector4.One;
        renderData.UvAnimOffset = (Vector4)uvAnimOffset;

        tintedBuffer.UpdateValue(renderData);
        device.SetVertexShaderConstantBuffer(tintedBuffer.Buffer);
        tintedShader.Apply();

        texture ??= whiteDefault;

        device.SetPixelShaderResource(0, texture);

        Plane.Draw(device);
    }

    public List<SharpDX.Direct3D11.Buffer> completeVertexBufferList = new List<SharpDX.Direct3D11.Buffer>();

    public void DrawSpline(SharpDX.Direct3D11.Buffer VertexBuffer, int vertexCount, Matrix world, Vector4 color, bool lineList)
    {
        renderData.worldViewProjection = world * viewProjection;
        renderData.Color = color;

        basicBuffer.UpdateValue(renderData);
        device.SetVertexShaderConstantBuffer(basicBuffer.Buffer);
        basicShader.Apply();

        device.SetPrimitiveTopology(lineList ? SharpDX.Direct3D.PrimitiveTopology.LineList : SharpDX.Direct3D.PrimitiveTopology.LineStrip);
        device.SetVertexBuffer(VertexBuffer, 12, 0);
        device.DeviceContext.Draw(vertexCount, 0);
    }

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
    public AssetFOG Fog
    {
        get => _fog;
        set
        {
            _fog = value;
            if (value != null)
                backgroundColor = new Color4(value.BackgroundColor.ToVector4());
            else
                backgroundColor = defaultBackgroundColor;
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

        AssetFOG activeFog = Fog ?? SceneState.ActiveFog;
        if (!Visibility.FogHidden && activeFog != null)
            Camera.FarPlane = SharpCamera.ClampFarPlane((float)activeFog.EndDistance);

        frameLighting = FrameLightingData.Create(activeFog, Visibility.FogHidden, SceneState.SceneLightKit, Visibility.LightKitHidden);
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
                            _jspNodes.Add(new JspRenderNode(a, i, nodeInfos, _jspNodes.Count));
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
                        Assets.GetJspRenderAdapter(node.Asset).DrawNode(this, node.AtomicIndex, node.NodeInfos);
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
                        Assets.GetJspRenderAdapter(node.Asset).DrawNode(this, node.AtomicIndex, node.NodeInfos);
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
                        drawingWidgetWireframe = true;
                        try
                        {
                            a.Draw(this);
                        }
                        finally
                        {
                            drawingWidgetWireframe = false;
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

    private void DisposeModels()
    {
        GizmoVertexBuffer?.Dispose();
        GizmoVertexBuffer = null;
        GpuResources?.ReleaseSharedBuffer(GpuResourceRegistry.CameraLineBufferKey);

        Cube?.Dispose();
        Cube = null;
        Cylinder?.Dispose();
        Cylinder = null;
        Pyramid?.Dispose();
        Pyramid = null;
        Sphere?.Dispose();
        Sphere = null;
        Plane?.Dispose();
        Plane = null;
        Torus?.Dispose();
        Torus = null;
        Cone?.Dispose();
        Cone = null;
        Utilities.Dispose(ref cubeWireframe);
        Utilities.Dispose(ref cylinderWireframe);
        Utilities.Dispose(ref sphereWireframe);
        if (detectionSectors != null)
        {
            foreach (var mesh in detectionSectors.Values)
                mesh.Dispose();
            detectionSectors.Clear();
        }
#if DEBUG
        BoundingBox?.Dispose();
        BoundingBox = null;
#endif
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;

        SoundUtility_vgmstream.Dispose();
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
