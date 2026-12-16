using SharpDX.Direct3D11;
using Buffer11 = SharpDX.Direct3D11.Buffer;

namespace IndustrialPark;

internal interface IPipelineStateBinder
{
    void SetRasterizerState(RasterizerState state);
    void SetBlendState(BlendState state);
    void SetDepthStencilState(DepthStencilState state);
    void SetPixelSampler(int slot, SamplerState sampler);
    void SetInputLayout(InputLayout layout);
    void SetVertexShader(VertexShader shader);
    void SetPixelShader(PixelShader shader);
    void SetGeometryShader(GeometryShader shader);
    void SetDomainShader(DomainShader shader);
    void SetHullShader(HullShader shader);
    void SetVertexConstantBuffer(int slot, Buffer11 buffer);
    void SetPixelConstantBuffer(int slot, Buffer11 buffer);
}

internal struct PipelineStateCache
{
    private RasterizerState _rasterizerState;
    private bool _rasterizerStateKnown;

    private BlendState _blendState;
    private bool _blendStateKnown;

    private DepthStencilState _depthStencilState;
    private bool _depthStencilStateKnown;

    private SamplerState _pixelSampler0;
    private bool _pixelSampler0Known;

    private SamplerState _pixelSampler1;
    private bool _pixelSampler1Known;

    private InputLayout _inputLayout;
    private bool _inputLayoutKnown;

    private VertexShader _vertexShader;
    private bool _vertexShaderKnown;

    private PixelShader _pixelShader;
    private bool _pixelShaderKnown;

    private GeometryShader _geometryShader;
    private bool _geometryShaderKnown;

    private DomainShader _domainShader;
    private bool _domainShaderKnown;

    private HullShader _hullShader;
    private bool _hullShaderKnown;

    private Buffer11 _vertexConstantBuffer0;
    private bool _vertexConstantBuffer0Known;

    private Buffer11 _pixelConstantBuffer0;
    private bool _pixelConstantBuffer0Known;

    public static PipelineStateCache CreateInitial() => new()
    {
        _geometryShaderKnown = true,
        _domainShaderKnown = true,
        _hullShaderKnown = true,
    };

    public void Invalidate()
    {
        this = default;
    }

    public bool TrySetRasterizerState(RasterizerState state)
    {
        if (_rasterizerStateKnown && ReferenceEquals(_rasterizerState, state))
            return false;

        _rasterizerState = state;
        _rasterizerStateKnown = true;
        return true;
    }

    public bool TrySetBlendState(BlendState state)
    {
        if (_blendStateKnown && ReferenceEquals(_blendState, state))
            return false;

        _blendState = state;
        _blendStateKnown = true;
        return true;
    }

    public bool TrySetDepthStencilState(DepthStencilState state)
    {
        if (_depthStencilStateKnown && ReferenceEquals(_depthStencilState, state))
            return false;

        _depthStencilState = state;
        _depthStencilStateKnown = true;
        return true;
    }

    public bool TrySetPixelSampler(int slot, SamplerState sampler)
    {
        if (slot == 0)
        {
            if (_pixelSampler0Known && ReferenceEquals(_pixelSampler0, sampler))
                return false;

            _pixelSampler0 = sampler;
            _pixelSampler0Known = true;
            return true;
        }

        if (slot == 1)
        {
            if (_pixelSampler1Known && ReferenceEquals(_pixelSampler1, sampler))
                return false;

            _pixelSampler1 = sampler;
            _pixelSampler1Known = true;
            return true;
        }

        return true;
    }

    public bool TrySetInputLayout(InputLayout layout)
    {
        if (_inputLayoutKnown && ReferenceEquals(_inputLayout, layout))
            return false;

        _inputLayout = layout;
        _inputLayoutKnown = true;
        return true;
    }

    public bool TrySetVertexShader(VertexShader shader)
    {
        if (_vertexShaderKnown && ReferenceEquals(_vertexShader, shader))
            return false;

        _vertexShader = shader;
        _vertexShaderKnown = true;
        return true;
    }

    public bool TrySetPixelShader(PixelShader shader)
    {
        if (_pixelShaderKnown && ReferenceEquals(_pixelShader, shader))
            return false;

        _pixelShader = shader;
        _pixelShaderKnown = true;
        return true;
    }

    public bool TrySetGeometryShader(GeometryShader shader)
    {
        if (_geometryShaderKnown && ReferenceEquals(_geometryShader, shader))
            return false;

        _geometryShader = shader;
        _geometryShaderKnown = true;
        return true;
    }

    public bool TrySetDomainShader(DomainShader shader)
    {
        if (_domainShaderKnown && ReferenceEquals(_domainShader, shader))
            return false;

        _domainShader = shader;
        _domainShaderKnown = true;
        return true;
    }

    public bool TrySetHullShader(HullShader shader)
    {
        if (_hullShaderKnown && ReferenceEquals(_hullShader, shader))
            return false;

        _hullShader = shader;
        _hullShaderKnown = true;
        return true;
    }

    public bool TrySetVertexConstantBuffer0(Buffer11 buffer)
    {
        if (_vertexConstantBuffer0Known && ReferenceEquals(_vertexConstantBuffer0, buffer))
            return false;

        _vertexConstantBuffer0 = buffer;
        _vertexConstantBuffer0Known = true;
        return true;
    }

    public bool TrySetPixelConstantBuffer0(Buffer11 buffer)
    {
        if (_pixelConstantBuffer0Known && ReferenceEquals(_pixelConstantBuffer0, buffer))
            return false;

        _pixelConstantBuffer0 = buffer;
        _pixelConstantBuffer0Known = true;
        return true;
    }
}
