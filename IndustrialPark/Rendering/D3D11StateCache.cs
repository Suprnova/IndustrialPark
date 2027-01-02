using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using Device11 = SharpDX.Direct3D11.Device;

namespace IndustrialPark.Rendering;

/// <summary>
/// Owns D3D11 state-object caches (blend, rasterizer, overlay rasterizer, and sampler states)
/// along with their creation factories and disposal lifecycle.
/// </summary>
public sealed class D3D11StateCache : IDisposable
{
    private const int SamplerAddressModeCount = 5;

    private readonly Dictionary<(bool SelectionMask, bool Enabled, BlendOperation Operation, BlendOption Source, BlendOption Destination, BlendOperation AlphaOperation, BlendOption SourceAlpha, BlendOption DestinationAlpha, ColorWriteMaskFlags WriteMask), BlendState> _blendStates = new();
    private readonly Dictionary<(CullMode Cull, FillMode Fill, bool GraphicsMode), RasterizerState> _rasterStates = new();
    private readonly Dictionary<(RasterizerState BaseState, bool GraphicsMode, bool Wireframe), RasterizerState> _overlayRasterStates = new();
    private readonly Dictionary<(SharpDevice.SamplerSettings Settings, bool Anisotropic, int MaximumAnisotropy), SamplerState> _samplerStates = new();
    private readonly SamplerState[] _activeSamplerTable = new SamplerState[SamplerAddressModeCount * SamplerAddressModeCount];
    private bool _hasActiveSamplerConfig;
    private bool _activeSamplerAnisotropic;
    private int _activeSamplerMaxAnisotropy;

    private readonly Func<BlendStateDescription, bool, BlendState> _blendStateFactory;

    public D3D11StateCache(Func<BlendStateDescription, bool, BlendState> blendStateFactory = null)
    {
        _blendStateFactory = blendStateFactory;
    }

    internal int CachedBlendStateCount => _blendStates.Count;
    internal int CachedRasterStateCount => _rasterStates.Count;
    internal int CachedOverlayRasterStateCount => _overlayRasterStates.Count;
    internal int CachedSamplerStateCount => _samplerStates.Count;
    internal int SamplerDictionaryLookupCount { get; private set; }

    private static bool TryGetSamplerTableIndex(SharpDevice.SamplerSettings settings, out int index)
    {
        int u = (int)settings.AddressU - 1;
        int v = (int)settings.AddressV - 1;
        if ((uint)u < SamplerAddressModeCount && (uint)v < SamplerAddressModeCount)
        {
            index = u * SamplerAddressModeCount + v;
            return true;
        }

        index = -1;
        return false;
    }

    internal void RegisterCachedRasterState(CullMode cull, FillMode fill, bool graphicsMode, RasterizerState state)
    {
        _rasterStates[(cull, fill, graphicsMode)] = state;
    }

    internal void RegisterCachedOverlayRasterState(RasterizerState baseState, bool graphicsMode, bool wireframe, RasterizerState overlayState)
    {
        _overlayRasterStates[(baseState, graphicsMode, wireframe)] = overlayState;
    }

    internal void RegisterCachedSamplerState(SharpDevice.SamplerSettings settings, bool anisotropic, int maximumAnisotropy, SamplerState state)
    {
        _samplerStates[(settings, anisotropic, maximumAnisotropy)] = state;
        if (_hasActiveSamplerConfig &&
            _activeSamplerAnisotropic == anisotropic &&
            _activeSamplerMaxAnisotropy == maximumAnisotropy &&
            TryGetSamplerTableIndex(settings, out int tableIndex))
        {
            _activeSamplerTable[tableIndex] = state;
        }
    }

    public BlendState CreateBlendState(Device11 device, BlendStateDescription description, bool selectionMaskMode)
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

        return new BlendState(device, description);
    }

    public BlendState GetOrCreateBlendState(
        Device11 device,
        bool selectionMaskMode,
        BlendOperation operation,
        BlendOption source,
        BlendOption destination,
        bool blendAlpha = false)
    {
        var sourceAlpha = blendAlpha ? AlphaBlendOption(source) : BlendOption.One;
        var destinationAlpha = blendAlpha ? AlphaBlendOption(destination) : BlendOption.Zero;

        var key = (
            selectionMaskMode,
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

            state = CreateBlendState(device, description, selectionMaskMode);
            _blendStates.Add(key, state);
        }

        return state;
    }

    public BlendState GetOrCreateColorWriteDisabledBlendState(Device11 device)
    {
        const ColorWriteMaskFlags noColorWriteMask = 0;

        var key = (
            false,
            false,
            BlendOperation.Add,
            BlendOption.One,
            BlendOption.Zero,
            BlendOperation.Add,
            BlendOption.One,
            BlendOption.Zero,
            noColorWriteMask
        );

        if (!_blendStates.TryGetValue(key, out var state))
        {
            var description = BlendStateDescription.Default();
            var target = description.RenderTarget[0];
            target.RenderTargetWriteMask = noColorWriteMask;
            description.RenderTarget[0] = target;

            state = CreateBlendState(device, description, selectionMaskMode: false);
            _blendStates.Add(key, state);
        }

        return state;
    }

    public RasterizerState GetOrCreateRasterState(Device11 device, CullMode cullMode, FillMode fillMode, bool graphicsMode)
    {
        var key = (cullMode, fillMode, graphicsMode);

        if (!_rasterStates.TryGetValue(key, out var state))
        {
            state = new RasterizerState(device, new RasterizerStateDescription()
            {
                CullMode = cullMode,
                FillMode = fillMode,
                IsFrontCounterClockwise = true,
                DepthBias = 0,
                DepthBiasClamp = 0,
                IsAntialiasedLineEnabled = graphicsMode,
                SlopeScaledDepthBias = 0,
                IsDepthClipEnabled = graphicsMode,
                IsScissorEnabled = false,
                IsMultisampleEnabled = graphicsMode
            });

            _rasterStates.Add(key, state);
        }

        return state;
    }

    public RasterizerState GetOrCreateOverlayRasterState(Device11 device, RasterizerState baseState, bool graphicsMode, bool wireframe)
    {
        var key = (baseState, graphicsMode, wireframe);
        if (!_overlayRasterStates.TryGetValue(key, out var overlayState))
        {
            var description = baseState.Description;
            if (wireframe)
                description.FillMode = FillMode.Wireframe;
            description.DepthBias = -8;
            description.SlopeScaledDepthBias = -0.1f;
            description.DepthBiasClamp = -0.0001f;
            overlayState = new RasterizerState(device, description);
            _overlayRasterStates.Add(key, overlayState);
        }

        return overlayState;
    }

    public SamplerState GetOrCreateSamplerState(Device11 device, SharpDevice.SamplerSettings settings, bool anisotropic, int maximumAnisotropy)
    {
        bool hasTableIndex = TryGetSamplerTableIndex(settings, out int tableIndex);
        if (hasTableIndex)
        {
            if (_hasActiveSamplerConfig &&
                _activeSamplerAnisotropic == anisotropic &&
                _activeSamplerMaxAnisotropy == maximumAnisotropy)
            {
                SamplerState cached = _activeSamplerTable[tableIndex];
                if (cached != null)
                    return cached;
            }
            else
            {
                Array.Clear(_activeSamplerTable);
                _activeSamplerAnisotropic = anisotropic;
                _activeSamplerMaxAnisotropy = maximumAnisotropy;
                _hasActiveSamplerConfig = true;
            }
        }

        SamplerDictionaryLookupCount++;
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

            sampler = new SamplerState(device, description);
            _samplerStates.Add(key, sampler);
        }

        if (hasTableIndex)
            _activeSamplerTable[tableIndex] = sampler;

        return sampler;
    }

    internal static BlendOption AlphaBlendOption(BlendOption option) => option switch
    {
        BlendOption.SourceColor => BlendOption.SourceAlpha,
        BlendOption.InverseSourceColor => BlendOption.InverseSourceAlpha,
        BlendOption.DestinationColor => BlendOption.DestinationAlpha,
        BlendOption.InverseDestinationColor => BlendOption.InverseDestinationAlpha,
        BlendOption.SourceAlphaSaturate => BlendOption.One,
        _ => option
    };

    public void Dispose()
    {
        foreach (var state in _blendStates.Values)
            state?.Dispose();
        _blendStates.Clear();

        foreach (var state in _samplerStates.Values)
            state?.Dispose();
        _samplerStates.Clear();
        Array.Clear(_activeSamplerTable);
        _hasActiveSamplerConfig = false;
        _activeSamplerAnisotropic = false;
        _activeSamplerMaxAnisotropy = 0;

        foreach (var state in _rasterStates.Values)
            state?.Dispose();
        _rasterStates.Clear();

        foreach (var state in _overlayRasterStates.Values)
            state?.Dispose();
        _overlayRasterStates.Clear();
    }
}
