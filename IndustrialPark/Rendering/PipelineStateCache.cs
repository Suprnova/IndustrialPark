using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using Buffer11 = SharpDX.Direct3D11.Buffer;

namespace IndustrialPark.Rendering;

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
    void SetPixelShaderResource(int slot, ShaderResourceView resource);
    void SetPrimitiveTopology(PrimitiveTopology topology);
    void SetVertexBuffer(Buffer11 buffer, int stride, int offset);
    void SetIndexBuffer(Buffer11 buffer, Format format, int offset);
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

    private Buffer11 _vertexConstantBuffer1;
    private bool _vertexConstantBuffer1Known;

    private Buffer11 _vertexConstantBuffer2;
    private bool _vertexConstantBuffer2Known;

    private Buffer11 _pixelConstantBuffer0;
    private bool _pixelConstantBuffer0Known;

    private Buffer11 _pixelConstantBuffer1;
    private bool _pixelConstantBuffer1Known;

    private Buffer11 _pixelConstantBuffer2;
    private bool _pixelConstantBuffer2Known;

    private ShaderResourceView _pixelShaderResource0;
    private bool _pixelShaderResource0Known;

    private ShaderResourceView _pixelShaderResource1;
    private bool _pixelShaderResource1Known;

    private PrimitiveTopology _primitiveTopology;
    private bool _primitiveTopologyKnown;

    private Buffer11 _vertexBuffer;
    private int _vertexBufferStride;
    private int _vertexBufferOffset;
    private bool _vertexBufferKnown;

    private Buffer11 _indexBuffer;
    private Format _indexBufferFormat;
    private int _indexBufferOffset;
    private bool _indexBufferKnown;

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

    public bool TrySetVertexConstantBuffer0(Buffer11 buffer) => TrySetVertexConstantBuffer(0, buffer);

    public bool TrySetVertexConstantBuffer(int slot, Buffer11 buffer)
    {
        if (slot == 0)
        {
            if (_vertexConstantBuffer0Known && ReferenceEquals(_vertexConstantBuffer0, buffer))
                return false;

            _vertexConstantBuffer0 = buffer;
            _vertexConstantBuffer0Known = true;
            return true;
        }

        if (slot == 1)
        {
            if (_vertexConstantBuffer1Known && ReferenceEquals(_vertexConstantBuffer1, buffer))
                return false;

            _vertexConstantBuffer1 = buffer;
            _vertexConstantBuffer1Known = true;
            return true;
        }

        if (slot == 2)
        {
            if (_vertexConstantBuffer2Known && ReferenceEquals(_vertexConstantBuffer2, buffer))
                return false;

            _vertexConstantBuffer2 = buffer;
            _vertexConstantBuffer2Known = true;
            return true;
        }

        return true;
    }

    public bool TrySetPixelConstantBuffer0(Buffer11 buffer) => TrySetPixelConstantBuffer(0, buffer);

    public bool TrySetPixelConstantBuffer(int slot, Buffer11 buffer)
    {
        if (slot == 0)
        {
            if (_pixelConstantBuffer0Known && ReferenceEquals(_pixelConstantBuffer0, buffer))
                return false;

            _pixelConstantBuffer0 = buffer;
            _pixelConstantBuffer0Known = true;
            return true;
        }

        if (slot == 1)
        {
            if (_pixelConstantBuffer1Known && ReferenceEquals(_pixelConstantBuffer1, buffer))
                return false;

            _pixelConstantBuffer1 = buffer;
            _pixelConstantBuffer1Known = true;
            return true;
        }

        if (slot == 2)
        {
            if (_pixelConstantBuffer2Known && ReferenceEquals(_pixelConstantBuffer2, buffer))
                return false;

            _pixelConstantBuffer2 = buffer;
            _pixelConstantBuffer2Known = true;
            return true;
        }

        return true;
    }

    public bool TrySetPixelShaderResource(int slot, ShaderResourceView resource)
    {
        if (slot == 0)
        {
            if (_pixelShaderResource0Known && ReferenceEquals(_pixelShaderResource0, resource))
                return false;

            _pixelShaderResource0 = resource;
            _pixelShaderResource0Known = true;
            return true;
        }

        if (slot == 1)
        {
            if (_pixelShaderResource1Known && ReferenceEquals(_pixelShaderResource1, resource))
                return false;

            _pixelShaderResource1 = resource;
            _pixelShaderResource1Known = true;
            return true;
        }

        return true;
    }

    public void EvictPixelShaderResource(ShaderResourceView resource)
    {
        if (resource == null)
            return;

        if (_pixelShaderResource0Known && ReferenceEquals(_pixelShaderResource0, resource))
        {
            _pixelShaderResource0 = null;
            _pixelShaderResource0Known = false;
        }

        if (_pixelShaderResource1Known && ReferenceEquals(_pixelShaderResource1, resource))
        {
            _pixelShaderResource1 = null;
            _pixelShaderResource1Known = false;
        }
    }

    public bool TrySetPrimitiveTopology(PrimitiveTopology topology)
    {
        if (_primitiveTopologyKnown && _primitiveTopology == topology)
            return false;

        _primitiveTopology = topology;
        _primitiveTopologyKnown = true;
        return true;
    }

    public bool TrySetVertexBuffer(Buffer11 buffer, int stride, int offset)
    {
        if (_vertexBufferKnown && ReferenceEquals(_vertexBuffer, buffer) && _vertexBufferStride == stride && _vertexBufferOffset == offset)
            return false;

        _vertexBuffer = buffer;
        _vertexBufferStride = stride;
        _vertexBufferOffset = offset;
        _vertexBufferKnown = true;
        return true;
    }

    public bool TrySetIndexBuffer(Buffer11 buffer, Format format, int offset)
    {
        if (_indexBufferKnown && ReferenceEquals(_indexBuffer, buffer) && _indexBufferFormat == format && _indexBufferOffset == offset)
            return false;

        _indexBuffer = buffer;
        _indexBufferFormat = format;
        _indexBufferOffset = offset;
        _indexBufferKnown = true;
        return true;
    }
}
