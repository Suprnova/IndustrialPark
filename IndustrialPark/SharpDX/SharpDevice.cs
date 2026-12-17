using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using Buffer11 = SharpDX.Direct3D11.Buffer;
using Device11 = SharpDX.Direct3D11.Device;

namespace IndustrialPark;

public class SharpDevice : IDisposable
{
    //private 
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
    private readonly Func<BlendStateDescription, bool, BlendState> _blendStateFactory;

    private readonly Dictionary<(bool SelectionMask, bool Enabled, BlendOperation Operation, BlendOption Source, BlendOption Destination, BlendOperation AlphaOperation, BlendOption SourceAlpha, BlendOption DestinationAlpha, ColorWriteMaskFlags WriteMask), BlendState> _blendStates = new();

    private readonly Dictionary<(CullMode Cull, FillMode Fill, bool GraphicsMode), RasterizerState> _rasterStates = new();
    private readonly Dictionary<(RasterizerState BaseState, bool GraphicsMode, bool Wireframe), RasterizerState> _overlayRasterStates = new();

    public readonly record struct SamplerSettings(TextureAddressMode AddressU, TextureAddressMode AddressV);

    private readonly Dictionary<(SamplerSettings Settings, bool Anisotropic, int MaximumAnisotropy), SamplerState> _samplerStates = new();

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
    /// <param name="form">Rendering form</param>
    /// <param name="debug">Active the debug mode</param>
    public SharpDevice(System.Windows.Forms.Control control, bool debug = false)
    {
        Control = control ?? throw new ArgumentNullException(nameof(control));
        _debug = debug;

        // Setup handler on resize form once for the lifetime of this SharpDevice.
        Control.Resize += OnControlResize;

        InitializeDeviceResources();
    }

    private void InitializeDeviceResources()
    {
        int width = Math.Max(1, Control.ClientSize.Width);
        int height = Math.Max(1, Control.ClientSize.Height);

        // SwapChain description
        SwapChainDescription desc = new SwapChainDescription()
        {
            BufferCount = 1,
            ModeDescription = new ModeDescription(width, height, new Rational(60, 1), Format.R8G8B8A8_UNorm),
            IsWindowed = true,
            OutputHandle = Control.Handle,
            SampleDescription = new SampleDescription(1, 0),
            SwapEffect = SwapEffect.Discard,
            Usage = Usage.RenderTargetOutput,
        };

        FeatureLevel[] levels = new FeatureLevel[] { featureLevel };

        // Create device and swapchain
        DeviceCreationFlags flag = DeviceCreationFlags.BgraSupport;
        if (_debug)
            flag |= DeviceCreationFlags.Debug;

        try
        {
            Device11.CreateWithSwapChain(DriverType.Hardware, flag, levels, desc, out _device, out _swapchain);

            // Get context to device
            _deviceContext = Device.ImmediateContext;

            // Ignore all windows events
            using var factory = SwapChain.GetParent<Factory>();
            factory.MakeWindowAssociation(Control.Handle, WindowAssociationFlags.IgnoreAll);

            InitializeDepthStates();
            InitializeBlendStates();

            // Set Default State
            ApplyRasterState();
            SetDefaultDepthState();
            SetDefaultBlendState();

#if DEBUG
            Font = new Sharp2D(this);
#endif

            SetDefaultSamplerState();
            // Resize all items
            DxgiDeviceLossKind resizeLoss = Resize();
            if (resizeLoss != DxgiDeviceLossKind.None)
            {
                throw new SharpDXException(resizeLoss == DxgiDeviceLossKind.DeviceReset
                    ? SharpDX.DXGI.ResultCode.DeviceReset
                    : SharpDX.DXGI.ResultCode.DeviceRemoved);
            }
        }
        catch
        {
            ReleaseDeviceResources();
            throw;
        }
    }

    /// <summary>
    /// Releases all Direct3D 11 device, swap chain, render target, font, and pipeline state resources
    /// while preserving the <see cref="Control"/> binding and resize subscription for in-place recreation.
    /// </summary>
    public void ReleaseDeviceResources()
    {
#if DEBUG
        Font?.Dispose();
        Font = null;
#endif

        if (_blendStates != null)
        {
            foreach (var state in _blendStates.Values)
                state?.Dispose();
            _blendStates.Clear();
        }

        if (_samplerStates != null)
        {
            foreach (var state in _samplerStates.Values)
                state?.Dispose();
            _samplerStates.Clear();
        }

        if (_rasterStates != null)
        {
            foreach (var state in _rasterStates.Values)
                state?.Dispose();
            _rasterStates.Clear();
        }

        if (_overlayRasterStates != null)
        {
            foreach (var state in _overlayRasterStates.Values)
                state?.Dispose();
            _overlayRasterStates.Clear();
        }

        Utilities.Dispose(ref _defaultDepthState);
        Utilities.Dispose(ref _noDepthState);
        Utilities.Dispose(ref _readOnlyDepthState);
        Utilities.Dispose(ref _dualPassDepthState);

        Utilities.Dispose(ref _defaultBlendState);
        Utilities.Dispose(ref _alphaBlendState);
        Utilities.Dispose(ref _additiveBlendState);
        Utilities.Dispose(ref _defaultSelectionMaskBlendState);
        Utilities.Dispose(ref _alphaSelectionMaskBlendState);
        Utilities.Dispose(ref _additiveSelectionMaskBlendState);

        _rasterState = null;
        _blendState = null;
        _depthState = null;
        _samplerState = null;
        SelectionMaskMode = false;
        WhiteDefault = null;
        InvalidatePipelineStateCache();

        Utilities.Dispose(ref _backbufferView);
        Utilities.Dispose(ref _zbufferView);
        Utilities.Dispose(ref _selectionMaskView);
        Utilities.Dispose(ref _selectionMaskResourceView);
        Utilities.Dispose(ref _swapchain);
        Utilities.Dispose(ref _deviceContext);
        Utilities.Dispose(ref _device);
    }

    /// <summary>
    /// Releases existing GPU resources and recreates the Direct3D 11 device, swap chain,
    /// render targets, debug font, and state caches in place.
    /// </summary>
    public void RecreateDevice()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(SharpDevice));

        if (Control == null || Control.IsDisposed)
            throw new InvalidOperationException("Cannot recreate Direct3D 11 device without a valid host control.");

        ReleaseDeviceResources();
        InitializeDeviceResources();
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
        _blendStateFactory = blendStateFactory;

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

    internal BlendState CurrentBlendState => _blendState;
    internal DepthStencilState CurrentDepthState => _depthState;
    internal RasterizerState CurrentRasterState => _rasterState;
    internal int CachedBlendStateCount => _blendStates.Count;

    internal void RegisterCachedRasterState(CullMode cull, FillMode fill, bool graphicsMode, RasterizerState state)
    {
        _rasterStates[(cull, fill, graphicsMode)] = state;
    }

    internal void RegisterCachedOverlayRasterState(RasterizerState baseState, bool graphicsMode, bool wireframe, RasterizerState overlayState)
    {
        _overlayRasterStates[(baseState, graphicsMode, wireframe)] = overlayState;
    }

    internal void RegisterCachedSamplerState(SamplerSettings settings, bool anisotropic, int maximumAnisotropy, SamplerState state)
    {
        _samplerStates[(settings, anisotropic, maximumAnisotropy)] = state;
    }

    private void InitializeDepthStates()
    {
        _defaultDepthState = new DepthStencilState(Device, DepthStencilStateDescription.Default());

        var noDepthDescription = DepthStencilStateDescription.Default();
        noDepthDescription.IsDepthEnabled = false;

        _noDepthState = new DepthStencilState(Device, noDepthDescription);

        var readOnlyDescription = DepthStencilStateDescription.Default();
        readOnlyDescription.DepthWriteMask = DepthWriteMask.Zero;

        _readOnlyDepthState = new DepthStencilState(Device, readOnlyDescription);
        readOnlyDescription.DepthComparison = Comparison.LessEqual;
        _dualPassDepthState = new DepthStencilState(Device, readOnlyDescription);

        _depthState = _defaultDepthState;
    }

    private void InitializeBlendStates()
    {
        var defaultDescription = BlendStateDescription.Default();
        _defaultBlendState = CreateBlendState(defaultDescription, selectionMaskMode: false);
        _defaultSelectionMaskBlendState = CreateBlendState(defaultDescription, selectionMaskMode: true);

        var alphaDescription = BlendStateDescription.Default();
        var alphaTarget = alphaDescription.RenderTarget[0];

        alphaTarget.IsBlendEnabled = true;
        alphaTarget.BlendOperation = BlendOperation.Add;
        alphaTarget.SourceBlend = BlendOption.SourceAlpha;
        alphaTarget.DestinationBlend = BlendOption.InverseSourceAlpha;
        alphaTarget.SourceAlphaBlend = BlendOption.One;
        alphaTarget.DestinationAlphaBlend = BlendOption.InverseSourceAlpha;

        alphaDescription.RenderTarget[0] = alphaTarget;
        _alphaBlendState = CreateBlendState(alphaDescription, selectionMaskMode: false);
        _alphaSelectionMaskBlendState = CreateBlendState(alphaDescription, selectionMaskMode: true);

        var additiveDescription = BlendStateDescription.Default();
        var additiveTarget = additiveDescription.RenderTarget[0];

        additiveTarget.IsBlendEnabled = true;
        additiveTarget.BlendOperation = BlendOperation.Add;
        additiveTarget.SourceBlend = BlendOption.SourceAlpha;
        additiveTarget.SourceAlphaBlend = BlendOption.SourceAlpha;
        additiveTarget.DestinationBlend = BlendOption.One;
        additiveTarget.DestinationAlphaBlend = BlendOption.One;

        additiveDescription.RenderTarget[0] = additiveTarget;
        _additiveBlendState = CreateBlendState(additiveDescription, selectionMaskMode: false);
        _additiveSelectionMaskBlendState = CreateBlendState(additiveDescription, selectionMaskMode: true);

        _blendState = _defaultBlendState;
    }

    /// <summary>
    /// Create and Resize all items
    /// </summary>
    public DxgiDeviceLossKind Resize()
    {
        if (Control.Width <= 0 || Control.Height <= 0)
            return DxgiDeviceLossKind.None;

        try
        {
#if DEBUG
            Font.Release();
#endif
            // Dispose all previous allocated resources
            Utilities.Dispose(ref _backbufferView);
            Utilities.Dispose(ref _zbufferView);
            Utilities.Dispose(ref _selectionMaskView);
            Utilities.Dispose(ref _selectionMaskResourceView);

            // Resize the backbuffer
            SwapChain.ResizeBuffers(1, Control.Width, Control.Height, Format.R8G8B8A8_UNorm, SwapChainFlags.None);

            // Get the backbuffer from the swapchain
            var _backBufferTexture = SwapChain.GetBackBuffer<Texture2D>(0);

            // update font
#if DEBUG
            Font.UpdateResources(_backBufferTexture);
#endif

            // Backbuffer
            _backbufferView = new RenderTargetView(Device, _backBufferTexture);
            _backBufferTexture.Dispose();

            // Depth buffer

            // Create a descriptor for the depth/stencil buffer.
            // Allocate a 2-D surface as the depth/stencil buffer.
            // Create a DepthStencil view on this surface to use on bind.
            using (var depthBuffer = new Texture2D(Device, new Texture2DDescription
            {
                Format = currentMode ? Format.D32_Float : Format.D16_UNorm,
                ArraySize = 1,
                MipLevels = 1,
                Width = Control.Width,
                Height = Control.Height,
                SampleDescription = new SampleDescription(1, 0),
                BindFlags = BindFlags.DepthStencil
            }))
            {
                // Create the view for binding to the device.
                _zbufferView = new DepthStencilView(Device, depthBuffer,
                    new DepthStencilViewDescription()
                    {
                        Format = currentMode ? Format.D32_Float : Format.D16_UNorm,
                        Dimension = DepthStencilViewDimension.Texture2D
                    });
            }

            // Selection mask
            using (var selectionMaskTexture = new Texture2D(Device, new Texture2DDescription
            {
                Format = Format.R8G8B8A8_UNorm,
                ArraySize = 1,
                MipLevels = 1,
                Width = Control.Width,
                Height = Control.Height,
                SampleDescription = new SampleDescription(1, 0),
                BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource
            }))
            {
                _selectionMaskView = new RenderTargetView(Device, selectionMaskTexture);
                _selectionMaskResourceView = new ShaderResourceView(Device, selectionMaskTexture);
            }

            SetDefaultTargers();

            // End resize
            MustResize = false;
            InvalidatePipelineStateCache();
            return DxgiDeviceLossKind.None;
        }
        catch (SharpDXException ex)
        {
            DxgiDeviceLossKind loss = RenderLoopPolicy.ClassifyDeviceLoss(ex);
            if (loss != DxgiDeviceLossKind.None)
                return loss;

            throw;
        }
    }

    /// <summary>
    /// Set default render and depth buffer inside device context
    /// </summary>
    public void SetDefaultTargers()
    {
        // Setup targets and viewport for rendering
        DeviceContext.Rasterizer.SetViewport(0, 0, Control.Width, Control.Height);
        DeviceContext.OutputMerger.SetTargets(_zbufferView, _backbufferView);
    }

    /// <summary>
    /// Clear the selection mask and set it as the only render target (no depth buffer)
    /// </summary>
    public void SetSelectionMaskTarget()
    {
        SetPixelShaderResource(0, null);
        DeviceContext.OutputMerger.SetTargets((DepthStencilView)null, _selectionMaskView);
        DeviceContext.ClearRenderTargetView(_selectionMaskView, new Color4(0, 0, 0, 0));
    }

    /// <summary>
    /// Dispose element
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (Control != null)
            Control.Resize -= OnControlResize;

        ReleaseDeviceResources();
    }

    private void OnControlResize(object sender, EventArgs e) => MustResize = true;

    /// <summary>
    /// Clear backbuffer and zbuffer
    /// </summary>
    /// <param name="color">background color</param>
    public void Clear(Color4 color)
    {
        DeviceContext.ClearRenderTargetView(_backbufferView, color);
        DeviceContext.ClearDepthStencilView(_zbufferView, DepthStencilClearFlags.Depth, 1.0F, 0);
    }

    /// <summary>
    /// Present scene to screen
    /// </summary>
    public PresentOutcome Present() => PresentInternal(_vSync, PresentFlags.None);

    /// <summary>
    /// Probe whether an occluded swap chain can resume presenting without rendering a frame.
    /// </summary>
    public PresentOutcome TestPresent() => PresentInternal(0, PresentFlags.Test);

    private PresentOutcome PresentInternal(int syncInterval, PresentFlags flags)
    {
        if (_disposed || _swapchain == null)
            return PresentOutcome.Error;

        try
        {
            Result result = _swapchain.TryPresent(syncInterval, flags);
            return RenderLoopPolicy.ClassifyPresentResult(result);
        }
        catch (SharpDXException ex)
        {
            PresentOutcome outcome = RenderLoopPolicy.ClassifyPresentException(ex);
            if (outcome == PresentOutcome.DeviceRemoved || outcome == PresentOutcome.DeviceReset)
                return outcome;

            throw;
        }
    }

    /// <summary>
    /// Set current rasterizer state to default
    /// </summary>
    public void ApplyRasterState()
    {
        var key = (currentCullMode, currentFillMode, currentMode);

        if (!_rasterStates.TryGetValue(key, out var state))
        {
            state = new RasterizerState(Device, new RasterizerStateDescription()
            {
                CullMode = currentCullMode,
                FillMode = currentFillMode,
                IsFrontCounterClockwise = true,
                DepthBias = 0,
                DepthBiasClamp = 0,
                IsAntialiasedLineEnabled = currentMode,
                SlopeScaledDepthBias = 0,
                IsDepthClipEnabled = currentMode,
                IsScissorEnabled = false,
                IsMultisampleEnabled = currentMode
            });

            _rasterStates.Add(key, state);
        }

        _rasterState = state;
        SetRasterizerState(_rasterState);
    }

    public void DrawOverlayMesh(SharpMesh mesh, bool wireframe)
    {
        var key = (_rasterState, currentMode, wireframe);
        if (!_overlayRasterStates.TryGetValue(key, out var overlayState))
        {
            var description = _rasterState.Description;
            if (wireframe)
                description.FillMode = FillMode.Wireframe;
            description.DepthBias = -8;
            description.SlopeScaledDepthBias = -0.1f;
            description.DepthBiasClamp = -0.0001f;
            overlayState = new RasterizerState(Device, description);
            _overlayRasterStates.Add(key, overlayState);
        }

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

    private CullMode currentCullMode = CullMode.Back;
    private FillMode currentFillMode = FillMode.Solid;

    private CullMode normalCullMode = CullMode.Back;
    private FillMode normalFillMode = FillMode.Solid;

    public bool RenderTextures = true;

    public void SetNormalCullMode(CullMode cullMode)
    {
        normalCullMode = cullMode;
    }

    public void SetCullModeDefault()
    {
        currentCullMode = normalCullMode;
    }

    public void SetCullModeNormal()
    {
        currentCullMode = CullMode.Back;
    }

    public void SetCullModeReverse()
    {
        currentCullMode = CullMode.Front;
    }

    public void SetCullModeNone()
    {
        currentCullMode = CullMode.None;
    }

    public void SetNormalFillMode(FillMode fillMode)
    {
        normalFillMode = fillMode;
    }

    public void SetFillModeDefault()
    {
        currentFillMode = normalFillMode;
    }

    public void SetFillModeSolid()
    {
        currentFillMode = FillMode.Solid;
    }

    public void SetFillModeWireframe()
    {
        currentFillMode = FillMode.Wireframe;
    }

    public FillMode GetFillMode()
    {
        return normalFillMode;
    }

    /// <summary>
    /// Set current blending state to default
    /// </summary>
    /// <summary>
    /// While true, blend states are converted so every visible pixel of the selection mask has a non-zero channel. See <see cref="CreateBlendState"/>.
    /// </summary>
    public bool SelectionMaskMode { get; set; }

    private BlendState CreateBlendState(BlendStateDescription description, bool selectionMaskMode)
    {
        if (selectionMaskMode)
        {
            // A mask pixel counts as selected if any channel is non-zero, and it must mean "this pixel is visible", which depends on the blend mode:
            // an opaque or additive blend shows the pixel even if its texture alpha is 0 (some models use alpha for other data).
            // Shaders discard pixels where all channels are zero, so accumulating the raw output marks every drawn pixel,
            // while alpha-driven blends only add colour weighted by alpha, so fully transparent texels stay out of the mask.
            var target = description.RenderTarget[0];
            var source = target.IsBlendEnabled ? target.SourceBlend : BlendOption.One;
            bool usesSourceAlpha = source == BlendOption.SourceAlpha || source == BlendOption.SourceAlphaSaturate;

            target.IsBlendEnabled = true;
            target.BlendOperation = BlendOperation.Add;
            target.AlphaBlendOperation = BlendOperation.Add;
            target.SourceBlend = source == BlendOption.Zero ? BlendOption.Zero : usesSourceAlpha ? BlendOption.SourceAlpha : BlendOption.One;
            target.SourceAlphaBlend = source == BlendOption.Zero ? BlendOption.Zero : BlendOption.One;
            target.DestinationBlend = BlendOption.One;
            target.DestinationAlphaBlend = BlendOption.One;
            target.RenderTargetWriteMask = ColorWriteMaskFlags.All;
            description.RenderTarget[0] = target;
        }

        if (_blendStateFactory != null)
            return _blendStateFactory(description, selectionMaskMode);

        return new BlendState(Device, description);
    }

    public void SetDefaultBlendState()
    {
        _blendState = SelectionMaskMode ? _defaultSelectionMaskBlendState : _defaultBlendState;
    }

    public void SetBlend(BlendOperation operation, BlendOption source, BlendOption destination, bool blendAlpha = false)
    {
        var sourceAlpha = blendAlpha ? AlphaBlendOption(source) : BlendOption.One;
        var destinationAlpha = blendAlpha ? AlphaBlendOption(destination) : BlendOption.Zero;

        var key = (
            SelectionMaskMode,
            true,
            operation,
            source,
            destination,
            BlendOperation.Add,
            sourceAlpha,
            destinationAlpha,
            ColorWriteMaskFlags.All
        );

        if (!_blendStates.TryGetValue(key, out var state))
        {
            var description = BlendStateDescription.Default();
            var target = description.RenderTarget[0];

            target.BlendOperation = operation;
            target.SourceBlend = source;
            target.DestinationBlend = destination;
            target.IsBlendEnabled = true;
            target.SourceAlphaBlend = sourceAlpha;
            target.DestinationAlphaBlend = destinationAlpha;

            description.RenderTarget[0] = target;

            state = CreateBlendState(description, SelectionMaskMode);
            _blendStates.Add(key, state);
        }

        _blendState = state;
    }

    private static BlendOption AlphaBlendOption(BlendOption option) => option switch
    {
        BlendOption.SourceColor => BlendOption.SourceAlpha,
        BlendOption.InverseSourceColor => BlendOption.InverseSourceAlpha,
        BlendOption.DestinationColor => BlendOption.DestinationAlpha,
        BlendOption.InverseDestinationColor => BlendOption.InverseDestinationAlpha,
        BlendOption.SourceAlphaSaturate => BlendOption.One,
        _ => option
    };

    public void SetBlendStateAlphaBlend()
    {
        _blendState = SelectionMaskMode ? _alphaSelectionMaskBlendState : _alphaBlendState;
    }

    public void SetBlendStateAdditive()
    {
        _blendState = SelectionMaskMode ? _additiveSelectionMaskBlendState : _additiveBlendState;
    }

    public void SetDefaultDepthState()
    {
        _depthState = _defaultDepthState;
    }

    public void SetDepthStateNone()
    {
        _depthState = _noDepthState;
    }

    public void DisableDepthBufferWrite()
    {
        _depthState = _readOnlyDepthState;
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
    /// Set current sampler state to default
    /// </summary>
    public void SetDefaultSamplerState()
    {
        _samplerState = GetOrCreateSamplerState(new SamplerSettings(TextureAddressMode.Wrap, TextureAddressMode.Wrap), false, 1);
    }

    public int AnisotropicFiltering { get; set; } = 1;

    public void SetSamplerState(SamplerSettings settings)
    {
        bool anisotropic = AnisotropicFiltering > 1;
        _samplerState = GetOrCreateSamplerState(settings, anisotropic, anisotropic ? AnisotropicFiltering : 1);
    }

    public void SetSamplerState(int slot, SamplerSettings settings)
    {
        bool anisotropic = AnisotropicFiltering > 1;
        var sampler = GetOrCreateSamplerState(settings, anisotropic, anisotropic ? AnisotropicFiltering : 1);
        SetPixelSampler(slot, sampler);
    }

    private SamplerState GetOrCreateSamplerState(SamplerSettings settings, bool anisotropic, int maximumAnisotropy)
    {
        var key = (settings, anisotropic, maximumAnisotropy);
        if (!_samplerStates.TryGetValue(key, out SamplerState sampler))
        {
            var description = new SamplerStateDescription()
            {
                Filter = anisotropic ? Filter.Anisotropic : Filter.MinMagMipLinear,
                AddressU = settings.AddressU,
                AddressV = settings.AddressV,
                AddressW = TextureAddressMode.Wrap,
                MipLodBias = 0,
                MaximumAnisotropy = maximumAnisotropy,
                ComparisonFunction = Comparison.Never,
                BorderColor = Color4.Black,
                MinimumLod = 0,
                MaximumLod = float.MaxValue
            };

            sampler = new SamplerState(Device, description);
            _samplerStates.Add(key, sampler);
        }

        return sampler;
    }

    /// <summary>
    /// Set current states inside context
    /// </summary>
    public void UpdateAllStates()
    {
        SetBlendState(_blendState);
        SetDepthStencilState(_depthState);
        SetPixelSampler(0, _samplerState);
    }

    public void InvalidatePipelineStateCache()
    {
        _stateCache.Invalidate();
    }

    public void SetVertexShaderConstantBuffer(Buffer11 buffer) => SetVertexShaderConstantBuffer(0, buffer);

    public void SetVertexShaderConstantBuffer(int slot, Buffer11 buffer)
    {
        if (!_stateCache.TrySetVertexConstantBuffer(slot, buffer))
            return;

        if (_testBinder != null)
            _testBinder.SetVertexConstantBuffer(slot, buffer);
        else
            DeviceContext.VertexShader.SetConstantBuffer(slot, buffer);
    }

    public void SetPixelShaderConstantBuffer(Buffer11 buffer) => SetPixelShaderConstantBuffer(0, buffer);

    public void SetPixelShaderConstantBuffer(int slot, Buffer11 buffer)
    {
        if (!_stateCache.TrySetPixelConstantBuffer(slot, buffer))
            return;

        if (_testBinder != null)
            _testBinder.SetPixelConstantBuffer(slot, buffer);
        else
            DeviceContext.PixelShader.SetConstantBuffer(slot, buffer);
    }

    public void SetPixelShaderResource(int slot, ShaderResourceView resource)
    {
        if (!_stateCache.TrySetPixelShaderResource(slot, resource))
            return;

        if (_testBinder != null)
            _testBinder.SetPixelShaderResource(slot, resource);
        else
            DeviceContext.PixelShader.SetShaderResource(slot, resource);
    }

    public void SetPrimitiveTopology(PrimitiveTopology topology)
    {
        if (!_stateCache.TrySetPrimitiveTopology(topology))
            return;

        if (_testBinder != null)
            _testBinder.SetPrimitiveTopology(topology);
        else
            DeviceContext.InputAssembler.PrimitiveTopology = topology;
    }

    public void SetVertexBuffer(Buffer11 buffer, int stride, int offset = 0)
    {
        if (!_stateCache.TrySetVertexBuffer(buffer, stride, offset))
            return;

        if (_testBinder != null)
            _testBinder.SetVertexBuffer(buffer, stride, offset);
        else
            DeviceContext.InputAssembler.SetVertexBuffers(0, new VertexBufferBinding(buffer, stride, offset));
    }

    public void SetIndexBuffer(Buffer11 buffer, Format format = Format.R32_UInt, int offset = 0)
    {
        if (!_stateCache.TrySetIndexBuffer(buffer, format, offset))
            return;

        if (_testBinder != null)
            _testBinder.SetIndexBuffer(buffer, format, offset);
        else
            DeviceContext.InputAssembler.SetIndexBuffer(buffer, format, offset);
    }

    internal void ApplyShader(SharpShader shader)
    {
        SetInputLayout(shader.Layout);
        SetVertexShader(shader.VertexShader);
        SetPixelShader(shader.PixelShader);
        SetGeometryShader(shader.GeometryShader);
        SetDomainShader(shader.DomainShader);
        SetHullShader(shader.HullShader);
    }

    internal void ClearShader()
    {
        SetVertexShader(null);
        SetPixelShader(null);
        SetGeometryShader(null);
        SetDomainShader(null);
        SetHullShader(null);
    }

    private void SetRasterizerState(RasterizerState state)
    {
        if (!_stateCache.TrySetRasterizerState(state))
            return;

        if (_testBinder != null)
            _testBinder.SetRasterizerState(state);
        else
            DeviceContext.Rasterizer.State = state;
    }

    private void SetBlendState(BlendState state)
    {
        if (!_stateCache.TrySetBlendState(state))
            return;

        if (_testBinder != null)
            _testBinder.SetBlendState(state);
        else
            DeviceContext.OutputMerger.SetBlendState(state);
    }

    private void SetDepthStencilState(DepthStencilState state)
    {
        if (!_stateCache.TrySetDepthStencilState(state))
            return;

        if (_testBinder != null)
            _testBinder.SetDepthStencilState(state);
        else
            DeviceContext.OutputMerger.SetDepthStencilState(state);
    }

    private void SetPixelSampler(int slot, SamplerState sampler)
    {
        if (!_stateCache.TrySetPixelSampler(slot, sampler))
            return;

        if (_testBinder != null)
            _testBinder.SetPixelSampler(slot, sampler);
        else
            DeviceContext.PixelShader.SetSampler(slot, sampler);
    }

    private void SetInputLayout(InputLayout layout)
    {
        if (!_stateCache.TrySetInputLayout(layout))
            return;

        if (_testBinder != null)
            _testBinder.SetInputLayout(layout);
        else
            DeviceContext.InputAssembler.InputLayout = layout;
    }

    private void SetVertexShader(VertexShader shader)
    {
        if (!_stateCache.TrySetVertexShader(shader))
            return;

        if (_testBinder != null)
            _testBinder.SetVertexShader(shader);
        else
            DeviceContext.VertexShader.Set(shader);
    }

    private void SetPixelShader(PixelShader shader)
    {
        if (!_stateCache.TrySetPixelShader(shader))
            return;

        if (_testBinder != null)
            _testBinder.SetPixelShader(shader);
        else
            DeviceContext.PixelShader.Set(shader);
    }

    private void SetGeometryShader(GeometryShader shader)
    {
        if (!_stateCache.TrySetGeometryShader(shader))
            return;

        if (_testBinder != null)
            _testBinder.SetGeometryShader(shader);
        else
            DeviceContext.GeometryShader.Set(shader);
    }

    private void SetDomainShader(DomainShader shader)
    {
        if (!_stateCache.TrySetDomainShader(shader))
            return;

        if (_testBinder != null)
            _testBinder.SetDomainShader(shader);
        else
            DeviceContext.DomainShader.Set(shader);
    }

    private void SetHullShader(HullShader shader)
    {
        if (!_stateCache.TrySetHullShader(shader))
            return;

        if (_testBinder != null)
            _testBinder.SetHullShader(shader);
        else
            DeviceContext.HullShader.Set(shader);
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
    /// DirectX11 Support Avaiable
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

    public DxgiDeviceLossKind SetGraphicsMode(bool value)
    {
        currentMode = value;
        return Resize();
    }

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