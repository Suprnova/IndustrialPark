using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using Device11 = SharpDX.Direct3D11.Device;

namespace IndustrialPark;

public partial class SharpDevice
{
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
        updateBackBufferDependents?.Invoke(backBuffer);
        return createBackBufferView(backBuffer);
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
            _backbufferView = PrepareAndResizeSwapChain(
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
                disposeViews: () =>
                {
                    // Dispose all previous allocated resources
                    Utilities.Dispose(ref _backbufferView);
                    Utilities.Dispose(ref _zbufferView);
                    Utilities.Dispose(ref _selectionMaskView);
                    Utilities.Dispose(ref _selectionMaskResourceView);
                },
                resizeBuffers: () => SwapChain.ResizeBuffers(1, Control.Width, Control.Height, Format.R8G8B8A8_UNorm, SwapChainFlags.None),
                acquireBackBuffer: () => SwapChain.GetBackBuffer<Texture2D>(0),
                updateBackBufferDependents:
#if DEBUG
                    backBuffer => Font?.UpdateResources(backBuffer),
#else
                    null,
#endif
                createBackBufferView: backBuffer => new RenderTargetView(Device, backBuffer));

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
            if (_rasterState != null)
                SetRasterizerState(_rasterState);
            UpdateAllStates();

            // End resize
            MustResize = false;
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
