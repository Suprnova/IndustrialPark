using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using Buffer11 = SharpDX.Direct3D11.Buffer;

namespace IndustrialPark.Rendering;

public partial class SharpDevice
{
    private CullMode currentCullMode = CullMode.Back;
    private FillMode currentFillMode = FillMode.Solid;

    private CullMode normalCullMode = CullMode.Back;
    private FillMode normalFillMode = FillMode.Solid;

    public bool RenderTextures = true;

    internal BlendState CurrentBlendState => _blendState;
    internal DepthStencilState CurrentDepthState => _depthState;
    internal RasterizerState CurrentRasterState => _rasterState;
    internal SamplerState CurrentSamplerState => _samplerState;
    internal FillMode CurrentFillMode => currentFillMode;
    internal int CachedBlendStateCount => _d3d11StateCache.CachedBlendStateCount;
    internal int SamplerDictionaryLookupCount => _d3d11StateCache.SamplerDictionaryLookupCount;

    internal void RegisterCachedRasterState(CullMode cull, FillMode fill, bool graphicsMode, RasterizerState state) =>
        _d3d11StateCache.RegisterCachedRasterState(cull, fill, graphicsMode, state);

    internal void RegisterCachedOverlayRasterState(RasterizerState baseState, bool graphicsMode, bool wireframe, RasterizerState overlayState) =>
        _d3d11StateCache.RegisterCachedOverlayRasterState(baseState, graphicsMode, wireframe, overlayState);

    internal void RegisterCachedSamplerState(SamplerSettings settings, bool anisotropic, int maximumAnisotropy, SamplerState state) =>
        _d3d11StateCache.RegisterCachedSamplerState(settings, anisotropic, maximumAnisotropy, state);

    /// <summary>
    /// Set current rasterizer state to default
    /// </summary>
    public void ApplyRasterState()
    {
        _rasterState = _d3d11StateCache.GetOrCreateRasterState(Device, currentCullMode, currentFillMode, currentMode);
        SetRasterizerState(_rasterState);
    }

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
    /// While true, blend states are converted so every visible pixel of the selection mask has a non-zero channel. See <see cref="CreateBlendState"/>.
    /// </summary>
    public bool SelectionMaskMode { get; set; }

    /// <summary>
    /// While <see langword="true"/>, nothing drawn tests or writes depth, whichever depth state is set.
    /// </summary>
    public bool IgnoreDepth { get; set; }

    private BlendState CreateBlendState(BlendStateDescription description, bool selectionMaskMode) =>
        _d3d11StateCache.CreateBlendState(Device, description, selectionMaskMode);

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

    public void SetDefaultBlendState()
    {
        _blendState = SelectionMaskMode ? _defaultSelectionMaskBlendState : _defaultBlendState;
    }

    public void SetBlend(BlendOperation operation, BlendOption source, BlendOption destination, bool blendAlpha = false)
    {
        _blendState = _d3d11StateCache.GetOrCreateBlendState(Device, SelectionMaskMode, operation, source, destination, blendAlpha);
    }

    public void SetBlendStateAlphaBlend()
    {
        _blendState = SelectionMaskMode ? _alphaSelectionMaskBlendState : _alphaBlendState;
    }

    public void SetBlendStateAdditive()
    {
        _blendState = SelectionMaskMode ? _additiveSelectionMaskBlendState : _additiveBlendState;
    }

    public void SetBlendStateNoColorWrite()
    {
        _blendState = _d3d11StateCache.GetOrCreateColorWriteDisabledBlendState(Device);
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

    public void SetDualPassDepthState()
    {
        _depthState = _dualPassDepthState;
    }

    /// <summary>
    /// Set current sampler state to default
    /// </summary>
    public void SetDefaultSamplerState()
    {
        SetSamplerState(new SamplerSettings(TextureAddressMode.Wrap, TextureAddressMode.Wrap));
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
        if (slot == 0)
            _samplerState = sampler;
        SetPixelSampler(slot, sampler);
    }

    private SamplerState GetOrCreateSamplerState(SamplerSettings settings, bool anisotropic, int maximumAnisotropy) =>
        _d3d11StateCache.GetOrCreateSamplerState(Device, settings, anisotropic, maximumAnisotropy);

    internal void ApplyBlendState() => SetBlendState(_blendState);

    internal void ApplyDepthState() => SetDepthStencilState(_depthState);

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

    public void EvictPixelShaderResource(ShaderResourceView resource)
    {
        _stateCache.EvictPixelShaderResource(resource);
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
        if (IgnoreDepth)
            state = _noDepthState;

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

    internal void SetInputLayout(InputLayout layout)
    {
        if (!_stateCache.TrySetInputLayout(layout))
            return;

        if (_testBinder != null)
            _testBinder.SetInputLayout(layout);
        else
            DeviceContext.InputAssembler.InputLayout = layout;
    }

    internal void SetVertexShader(VertexShader shader)
    {
        if (!_stateCache.TrySetVertexShader(shader))
            return;

        if (_testBinder != null)
            _testBinder.SetVertexShader(shader);
        else
            DeviceContext.VertexShader.Set(shader);
    }

    internal void SetPixelShader(PixelShader shader)
    {
        if (!_stateCache.TrySetPixelShader(shader))
            return;

        if (_testBinder != null)
            _testBinder.SetPixelShader(shader);
        else
            DeviceContext.PixelShader.Set(shader);
    }

    internal void SetGeometryShader(GeometryShader shader)
    {
        if (!_stateCache.TrySetGeometryShader(shader))
            return;

        if (_testBinder != null)
            _testBinder.SetGeometryShader(shader);
        else
            DeviceContext.GeometryShader.Set(shader);
    }

    internal void SetDomainShader(DomainShader shader)
    {
        if (!_stateCache.TrySetDomainShader(shader))
            return;

        if (_testBinder != null)
            _testBinder.SetDomainShader(shader);
        else
            DeviceContext.DomainShader.Set(shader);
    }

    internal void SetHullShader(HullShader shader)
    {
        if (!_stateCache.TrySetHullShader(shader))
            return;

        if (_testBinder != null)
            _testBinder.SetHullShader(shader);
        else
            DeviceContext.HullShader.Set(shader);
    }
}
