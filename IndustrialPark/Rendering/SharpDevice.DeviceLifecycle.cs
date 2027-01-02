using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using Device11 = SharpDX.Direct3D11.Device;

namespace IndustrialPark.Rendering;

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
        IgnoreDepth = false;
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
}
