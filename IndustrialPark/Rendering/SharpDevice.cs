using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using Buffer11 = SharpDX.Direct3D11.Buffer;
using Device11 = SharpDX.Direct3D11.Device;

namespace IndustrialPark.Rendering;

public partial class SharpDevice : IDisposable
{
    private Device11 _device;
    private DeviceContext _deviceContext;
    private SwapChain _swapchain;

    private RenderTargetView _backbufferView;
    private DepthStencilView _zbufferView;

    private RenderTargetView _selectionMaskView;
    private ShaderResourceView _selectionMaskResourceView;

    private RasterizerState _rasterState;
    private BlendState _blendState;
    private DepthStencilState _depthState;
    private SamplerState _samplerState;
    private bool _disposed;
    private readonly bool _debug;

    private DepthStencilState _defaultDepthState;
    private DepthStencilState _noDepthState;
    private DepthStencilState _readOnlyDepthState;
    private DepthStencilState _dualPassDepthState;

    private BlendState _defaultBlendState;
    private BlendState _alphaBlendState;
    private BlendState _additiveBlendState;
    private BlendState _defaultSelectionMaskBlendState;
    private BlendState _alphaSelectionMaskBlendState;
    private BlendState _additiveSelectionMaskBlendState;

    private PipelineStateCache _stateCache = PipelineStateCache.CreateInitial();
    private readonly IPipelineStateBinder _testBinder;
    private readonly D3D11StateCache _d3d11StateCache;
    private readonly Action<EventHandler> _subscribeResize;
    private readonly Action<EventHandler> _unsubscribeResize;
    private int _viewportWidth;
    private int _viewportHeight;

    internal Action<SharpMesh, int> TestDrawCallback { get; set; }
    internal Action<int, int> TestDrawNonIndexedCallback { get; set; }
    internal Func<System.Drawing.Size> TestClientSizeProvider { get; set; }
    internal Func<DxgiDeviceLossKind> TestResizeOverride { get; set; }
    internal Action<Color4> TestClearCallback { get; set; }
    internal bool IsDisposed => _disposed;

    public readonly record struct SamplerSettings(TextureAddressMode AddressU, TextureAddressMode AddressV);

    /// <summary>
    /// Device
    /// </summary>
    public Device11 Device => _device;

    /// <summary>
    /// Device Context
    /// </summary>
    public DeviceContext DeviceContext => _deviceContext;

    /// <summary>
    /// Swapchain
    /// </summary>
    public SwapChain SwapChain => _swapchain;

    /// <summary>
    /// Rendering Form
    /// </summary>
    public System.Windows.Forms.Control Control { get; private set; }

    /// <summary>
    /// Indicate that device must be resized
    /// </summary>
    public bool MustResize { get; private set; }

    /// <summary>
    /// Indicates whether the device currently has valid backbuffer and depth-stencil views for rendering.
    /// </summary>
    public bool HasValidRenderTargets => _backbufferView != null && _zbufferView != null;

    /// <summary>
    /// View to BackBuffer
    /// </summary>
    public RenderTargetView BackBufferView => _backbufferView;

    /// <summary>
    /// View to Depth Buffer
    /// </summary>
    public DepthStencilView ZBufferView => _zbufferView;

    /// <summary>
    /// Texture provider associated with this rendering device.
    /// </summary>
    public ITextureProvider TextureProvider { get; set; }

    /// <summary>
    /// Mesh registry owned by the renderer for tracking active <see cref="SharpMesh"/> instances.
    /// </summary>
    internal ISet<SharpMesh> MeshRegistry { get; set; }

    /// <summary>
    /// Default white fallback texture used when textures are disabled or missing.
    /// </summary>
    public ShaderResourceView WhiteDefault { get; set; }

    /// <summary>
    /// Offscreen mask that selected assets are drawn into for the selection outline
    /// </summary>
    public ShaderResourceView SelectionMaskResourceView => _selectionMaskResourceView;

    private static FeatureLevel featureLevel = FeatureLevel.Level_11_0;

    /// <summary>
    /// Font batch
    /// </summary>
#if DEBUG
    public Sharp2D Font { get; private set; }
#endif

    /// <summary>
    /// Init all object to start rendering
    /// </summary>
    /// <param name="control">Rendering control</param>
    /// <param name="debug">Active the debug mode</param>
    public SharpDevice(System.Windows.Forms.Control control, bool debug = false)
        : this(
            control ?? throw new ArgumentNullException(nameof(control)),
            debug,
            static device => device.InitializeDeviceResources())
    {
    }

    internal SharpDevice(
        System.Windows.Forms.Control control,
        bool debug,
        Action<SharpDevice> initializeDeviceResources,
        Action<EventHandler> subscribeResize = null,
        Action<EventHandler> unsubscribeResize = null)
    {
        if (control == null && subscribeResize == null)
            throw new ArgumentNullException(nameof(control));
        ArgumentNullException.ThrowIfNull(initializeDeviceResources);

        Control = control;
        _debug = debug;
        _d3d11StateCache = new D3D11StateCache();
        _subscribeResize = subscribeResize ?? (handler => Control.Resize += handler);
        _unsubscribeResize = unsubscribeResize ?? (handler => Control.Resize -= handler);

        try
        {
            initializeDeviceResources(this);
        }
        catch
        {
            ReleaseDeviceResources();
            throw;
        }

        // Setup handler on resize form only after device initialization succeeds.
        _subscribeResize(OnControlResize);
    }

    internal SharpDevice(
        IPipelineStateBinder testBinder,
        BlendState defaultBlendState,
        BlendState alphaBlendState,
        BlendState additiveBlendState,
        BlendState defaultSelectionMaskBlendState,
        BlendState alphaSelectionMaskBlendState,
        BlendState additiveSelectionMaskBlendState,
        DepthStencilState defaultDepthState,
        DepthStencilState noDepthState,
        DepthStencilState readOnlyDepthState,
        DepthStencilState dualPassDepthState,
        Func<BlendStateDescription, bool, BlendState> blendStateFactory = null)
    {
        _testBinder = testBinder;
        _d3d11StateCache = new D3D11StateCache(blendStateFactory);

        _defaultBlendState = defaultBlendState;
        _alphaBlendState = alphaBlendState;
        _additiveBlendState = additiveBlendState;
        _defaultSelectionMaskBlendState = defaultSelectionMaskBlendState;
        _alphaSelectionMaskBlendState = alphaSelectionMaskBlendState;
        _additiveSelectionMaskBlendState = additiveSelectionMaskBlendState;

        _defaultDepthState = defaultDepthState;
        _noDepthState = noDepthState;
        _readOnlyDepthState = readOnlyDepthState;
        _dualPassDepthState = dualPassDepthState;

        _blendState = _defaultBlendState;
        _depthState = _defaultDepthState;
    }

    /// <summary>
    /// Dispose element
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_unsubscribeResize != null)
            _unsubscribeResize(OnControlResize);
        else if (Control != null)
            Control.Resize -= OnControlResize;

        ReleaseDeviceResources();
    }

    private void OnControlResize(object sender, EventArgs e) => MustResize = true;

    internal void SetTestRenderTargets(RenderTargetView backbufferView, DepthStencilView zbufferView)
    {
        _backbufferView = backbufferView;
        _zbufferView = zbufferView;
    }

    /// <summary>
    /// Clear backbuffer and zbuffer
    /// </summary>
    /// <param name="color">background color</param>
    public void Clear(Color4 color)
    {
        if (TestClearCallback != null)
        {
            TestClearCallback(color);
            return;
        }

        DeviceContext.ClearRenderTargetView(_backbufferView, color);
        DeviceContext.ClearDepthStencilView(_zbufferView, DepthStencilClearFlags.Depth, 1.0F, 0);
    }

    public void DrawOverlayMesh(SharpMesh mesh, bool wireframe)
    {
        var overlayState = _d3d11StateCache.GetOrCreateOverlayRasterState(Device, _rasterState, currentMode, wireframe);

        try
        {
            SetRasterizerState(overlayState);
            SetDepthStencilState(_readOnlyDepthState);
            mesh.Begin(this);
            mesh.Draw(this, 0);
        }
        finally
        {
            SetRasterizerState(_rasterState);
            SetDepthStencilState(_depthState);
        }
    }

    internal void DrawDualPass(BlendOption source, BlendOption destination, SharpMesh mesh, int subsetIndex)
    {
        var savedBlend = _blendState;
        var savedDepth = _depthState;
        try
        {
            SetBlend(BlendOperation.Add, source, destination, blendAlpha: true);
            _depthState = _dualPassDepthState;
            UpdateAllStates();
            mesh.Draw(this, subsetIndex);
        }
        finally
        {
            _blendState = savedBlend;
            _depthState = savedDepth;
            UpdateAllStates();
        }
    }

    /// <summary>
    /// Update constant buffer
    /// </summary>
    /// <typeparam name="T">Data Type</typeparam>
    /// <param name="buffer">Buffer to update</param>
    /// <param name="data">Data to write inside buffer</param>
    public void UpdateData<T>(Buffer11 buffer, T data) where T : struct
    {
        DeviceContext.UpdateSubresource(ref data, buffer);
    }

    /// <summary>
    /// DirectX11 Support Available
    /// </summary>
    /// <returns>Supported</returns>
    public static bool IsDirectX11Supported()
    {
#if DEBUG
        featureLevel = SharpDX.Direct3D11.Device.GetSupportedFeatureLevel();
#endif
        return Device11.GetSupportedFeatureLevel() >= FeatureLevel.Level_10_0;
    }

    public static FeatureLevel GetSupportedFeatureLevel()
    {
        return Device11.GetSupportedFeatureLevel();
    }

    public bool currentMode { get; private set; } = true;

    private int _vSync = 1;

    public bool VSync
    {
        get => _vSync == 1;
        set
        {
            if (value)
                _vSync = 1;
            else
                _vSync = 0;
        }
    }
}
