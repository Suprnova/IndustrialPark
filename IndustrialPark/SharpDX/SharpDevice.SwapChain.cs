using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using Device11 = SharpDX.Direct3D11.Device;

namespace IndustrialPark;

public partial class SharpDevice
{
    internal static (int Width, int Height) ResolveClientDimensions(System.Drawing.Size clientSize) =>
        (Math.Max(1, clientSize.Width), Math.Max(1, clientSize.Height));

    private void InitializeDeviceResources()
    {
        (int width, int height) = ResolveClientDimensions(Control.ClientSize);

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

        _d3d11StateCache?.Dispose();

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
        _viewportWidth = 0;
        _viewportHeight = 0;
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

    internal static TView PrepareAndResizeSwapChain<TBackBuffer, TView>(
        Action releaseFont,
        Action resetRenderTargets,
        Action clearPipelineState,
        Action flushContext,
        Action invalidateStateCache,
        Action disposeViews,
        Action resizeBuffers,
        Func<TBackBuffer> acquireBackBuffer,
        Action<TBackBuffer> updateBackBufferDependents,
        Func<TBackBuffer, TView> createBackBufferView)
        where TBackBuffer : IDisposable
    {
        ArgumentNullException.ThrowIfNull(resizeBuffers);
        ArgumentNullException.ThrowIfNull(acquireBackBuffer);
        ArgumentNullException.ThrowIfNull(createBackBufferView);

        releaseFont?.Invoke();

        // Unbind RTVs, DSV, SRVs, and clear pipeline state before releasing views and resizing swapchain buffers.
        resetRenderTargets?.Invoke();
        clearPipelineState?.Invoke();
        flushContext?.Invoke();
        invalidateStateCache?.Invoke();

        disposeViews?.Invoke();
        resizeBuffers();

        using TBackBuffer backBuffer = acquireBackBuffer();
        try
        {
            updateBackBufferDependents?.Invoke(backBuffer);
            return createBackBufferView(backBuffer);
        }
        catch
        {
            InvokeQuietly(releaseFont, "releasing backbuffer dependents");
            throw;
        }
    }

    internal readonly record struct ResizeViews<TBackBufferView, TDepthView, TSelectionMaskView, TSelectionMaskResourceView>(
        TBackBufferView BackBufferView,
        TDepthView DepthView,
        TSelectionMaskView SelectionMaskView,
        TSelectionMaskResourceView SelectionMaskResourceView);

    internal static ResizeViews<TBackBufferView, TDepthView, TSelectionMaskView, TSelectionMaskResourceView>
        CreateResizeViews<TBackBufferView, TDepthTexture, TDepthView, TSelectionMaskTexture, TSelectionMaskView, TSelectionMaskResourceView>(
            Func<TBackBufferView> createBackBufferView,
            Func<TDepthTexture> createDepthTexture,
            Func<TDepthTexture, TDepthView> createDepthView,
            Func<TSelectionMaskTexture> createSelectionMaskTexture,
            Func<TSelectionMaskTexture, TSelectionMaskView> createSelectionMaskView,
            Func<TSelectionMaskTexture, TSelectionMaskResourceView> createSelectionMaskResourceView,
            Action releaseBackBufferDependents = null)
        where TBackBufferView : class, IDisposable
        where TDepthTexture : IDisposable
        where TDepthView : class, IDisposable
        where TSelectionMaskTexture : IDisposable
        where TSelectionMaskView : class, IDisposable
        where TSelectionMaskResourceView : class, IDisposable
    {
        ArgumentNullException.ThrowIfNull(createBackBufferView);
        ArgumentNullException.ThrowIfNull(createDepthTexture);
        ArgumentNullException.ThrowIfNull(createDepthView);
        ArgumentNullException.ThrowIfNull(createSelectionMaskTexture);
        ArgumentNullException.ThrowIfNull(createSelectionMaskView);
        ArgumentNullException.ThrowIfNull(createSelectionMaskResourceView);

        TBackBufferView backBufferView = null;
        TDepthView depthView = null;
        TSelectionMaskView selectionMaskView = null;
        TSelectionMaskResourceView selectionMaskResourceView = null;

        try
        {
            backBufferView = createBackBufferView();

            using (TDepthTexture depthTexture = createDepthTexture())
            {
                depthView = createDepthView(depthTexture);
            }

            using (TSelectionMaskTexture selectionMaskTexture = createSelectionMaskTexture())
            {
                selectionMaskView = createSelectionMaskView(selectionMaskTexture);
                selectionMaskResourceView = createSelectionMaskResourceView(selectionMaskTexture);
            }

            return new ResizeViews<TBackBufferView, TDepthView, TSelectionMaskView, TSelectionMaskResourceView>(
                backBufferView,
                depthView,
                selectionMaskView,
                selectionMaskResourceView);
        }
        catch
        {
            DisposeQuietly(selectionMaskResourceView);
            DisposeQuietly(selectionMaskView);
            DisposeQuietly(depthView);
            DisposeQuietly(backBufferView);
            InvokeQuietly(releaseBackBufferDependents, "releasing backbuffer dependents");
            throw;
        }
    }

    private static void InvokeQuietly(Action action, string operation)
    {
        if (action == null)
            return;

        try
        {
            action();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"Ignoring exception while {operation}: {ex.Message}");
        }
    }

    private static void DisposeQuietly(IDisposable resource)
    {
        if (resource == null)
            return;

        try
        {
            resource.Dispose();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"Ignoring exception while disposing partial resize view: {ex.Message}");
        }
    }

    private void DisposeResizeViews()
    {
        _viewportWidth = 0;
        _viewportHeight = 0;
#if DEBUG
        if (Font != null)
            InvokeQuietly(Font.Release, "releasing debug overlay font");
#endif
        Utilities.Dispose(ref _backbufferView);
        Utilities.Dispose(ref _zbufferView);
        Utilities.Dispose(ref _selectionMaskView);
        Utilities.Dispose(ref _selectionMaskResourceView);
    }

    /// <summary>
    /// Create and Resize all items
    /// </summary>
    public DxgiDeviceLossKind Resize()
    {
        if (TestResizeOverride != null)
            return TestResizeOverride();

        System.Drawing.Size clientSize = TestClientSizeProvider != null
            ? TestClientSizeProvider()
            : Control.ClientSize;
        if (clientSize.Width <= 0 || clientSize.Height <= 0)
        {
            MustResize = true;
            return DxgiDeviceLossKind.None;
        }

        (int width, int height) = ResolveClientDimensions(clientSize);

        try
        {
            var views = CreateResizeViews(
                createBackBufferView: () => PrepareAndResizeSwapChain(
                    releaseFont:
#if DEBUG
                        () => Font?.Release(),
#else
                        null,
#endif
                    resetRenderTargets: () => DeviceContext?.OutputMerger.ResetTargets(),
                    clearPipelineState: () => DeviceContext?.ClearState(),
                    flushContext: () => DeviceContext?.Flush(),
                    invalidateStateCache: InvalidatePipelineStateCache,
                    disposeViews: DisposeResizeViews,
                    resizeBuffers: () => SwapChain.ResizeBuffers(1, width, height, Format.R8G8B8A8_UNorm, SwapChainFlags.None),
                    acquireBackBuffer: () => SwapChain.GetBackBuffer<Texture2D>(0),
                    updateBackBufferDependents:
#if DEBUG
                        backBuffer => Font?.UpdateResources(backBuffer),
#else
                        null,
#endif
                    createBackBufferView: backBuffer => new RenderTargetView(Device, backBuffer)),
                // Depth buffer: allocate a 2-D surface as the depth/stencil buffer and create its view.
                createDepthTexture: () => new Texture2D(Device, new Texture2DDescription
                {
                    Format = currentMode ? Format.D32_Float : Format.D16_UNorm,
                    ArraySize = 1,
                    MipLevels = 1,
                    Width = width,
                    Height = height,
                    SampleDescription = new SampleDescription(1, 0),
                    BindFlags = BindFlags.DepthStencil
                }),
                createDepthView: depthBuffer => new DepthStencilView(Device, depthBuffer,
                    new DepthStencilViewDescription()
                    {
                        Format = currentMode ? Format.D32_Float : Format.D16_UNorm,
                        Dimension = DepthStencilViewDimension.Texture2D
                    }),
                // Selection mask
                createSelectionMaskTexture: () => new Texture2D(Device, new Texture2DDescription
                {
                    Format = Format.R8G8B8A8_UNorm,
                    ArraySize = 1,
                    MipLevels = 1,
                    Width = width,
                    Height = height,
                    SampleDescription = new SampleDescription(1, 0),
                    BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource
                }),
                createSelectionMaskView: selectionMaskTexture => new RenderTargetView(Device, selectionMaskTexture),
                createSelectionMaskResourceView: selectionMaskTexture => new ShaderResourceView(Device, selectionMaskTexture),
                releaseBackBufferDependents:
#if DEBUG
                    () => Font?.Release()
#else
                    null
#endif
                );

            _backbufferView = views.BackBufferView;
            _zbufferView = views.DepthView;
            _selectionMaskView = views.SelectionMaskView;
            _selectionMaskResourceView = views.SelectionMaskResourceView;
            _viewportWidth = width;
            _viewportHeight = height;

            SetDefaultTargers();
            if (_rasterState != null)
                SetRasterizerState(_rasterState);
            UpdateAllStates();

            // End resize
            MustResize = false;
            return DxgiDeviceLossKind.None;
        }
        catch (SharpDXException ex)
        {
            DisposeResizeViews();
            DxgiDeviceLossKind loss = RenderLoopPolicy.ClassifyDeviceLoss(ex);
            if (loss != DxgiDeviceLossKind.None)
                return loss;

            throw;
        }
        catch
        {
            DisposeResizeViews();
            throw;
        }
    }

    internal void SetCachedViewportDimensions(int width, int height)
    {
        _viewportWidth = width;
        _viewportHeight = height;
    }

    internal (int Width, int Height) ResolveDefaultViewportDimensions(Func<System.Drawing.Size> fallbackClientSizeProvider = null)
    {
        if (_viewportWidth > 0 && _viewportHeight > 0)
            return (_viewportWidth, _viewportHeight);

        System.Drawing.Size clientSize = fallbackClientSizeProvider != null
            ? fallbackClientSizeProvider()
            : Control.ClientSize;
        return ResolveClientDimensions(clientSize);
    }

    /// <summary>
    /// Set default render and depth buffer inside device context
    /// </summary>
    public void SetDefaultTargers()
    {
        (int width, int height) = ResolveDefaultViewportDimensions();
        // Setup targets and viewport for rendering
        DeviceContext.Rasterizer.SetViewport(0, 0, width, height);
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

    public DxgiDeviceLossKind SetGraphicsMode(bool value)
    {
        currentMode = value;
        return Resize();
    }
}
