using IndustrialPark;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using Buffer11 = SharpDX.Direct3D11.Buffer;

namespace IndustrialParkTest;

public class PipelineStateCacheTests
{
    private sealed class RecordingPipelineStateBinder : IPipelineStateBinder
    {
        public List<RasterizerState> RasterizerStates { get; } = new();
        public List<BlendState> BlendStates { get; } = new();
        public List<DepthStencilState> DepthStencilStates { get; } = new();
        public List<(int Slot, SamplerState Sampler)> PixelSamplers { get; } = new();
        public List<InputLayout> InputLayouts { get; } = new();
        public List<VertexShader> VertexShaders { get; } = new();
        public List<PixelShader> PixelShaders { get; } = new();
        public List<GeometryShader> GeometryShaders { get; } = new();
        public List<DomainShader> DomainShaders { get; } = new();
        public List<HullShader> HullShaders { get; } = new();
        public List<(int Slot, Buffer11 Buffer)> VertexConstantBuffers { get; } = new();
        public List<(int Slot, Buffer11 Buffer)> PixelConstantBuffers { get; } = new();
        public List<(int Slot, ShaderResourceView Resource)> PixelShaderResources { get; } = new();
        public List<PrimitiveTopology> PrimitiveTopologies { get; } = new();
        public List<(Buffer11 Buffer, int Stride, int Offset)> VertexBuffers { get; } = new();
        public List<(Buffer11 Buffer, Format Format, int Offset)> IndexBuffers { get; } = new();

        public void SetRasterizerState(RasterizerState state) => RasterizerStates.Add(state);
        public void SetBlendState(BlendState state) => BlendStates.Add(state);
        public void SetDepthStencilState(DepthStencilState state) => DepthStencilStates.Add(state);
        public void SetPixelSampler(int slot, SamplerState sampler) => PixelSamplers.Add((slot, sampler));
        public void SetInputLayout(InputLayout layout) => InputLayouts.Add(layout);
        public void SetVertexShader(VertexShader shader) => VertexShaders.Add(shader);
        public void SetPixelShader(PixelShader shader) => PixelShaders.Add(shader);
        public void SetGeometryShader(GeometryShader shader) => GeometryShaders.Add(shader);
        public void SetDomainShader(DomainShader shader) => DomainShaders.Add(shader);
        public void SetHullShader(HullShader shader) => HullShaders.Add(shader);
        public void SetVertexConstantBuffer(int slot, Buffer11 buffer) => VertexConstantBuffers.Add((slot, buffer));
        public void SetPixelConstantBuffer(int slot, Buffer11 buffer) => PixelConstantBuffers.Add((slot, buffer));
        public void SetPixelShaderResource(int slot, ShaderResourceView resource) => PixelShaderResources.Add((slot, resource));
        public void SetPrimitiveTopology(PrimitiveTopology topology) => PrimitiveTopologies.Add(topology);
        public void SetVertexBuffer(Buffer11 buffer, int stride, int offset) => VertexBuffers.Add((buffer, stride, offset));
        public void SetIndexBuffer(Buffer11 buffer, Format format, int offset) => IndexBuffers.Add((buffer, format, offset));
    }

    private static T CreateStub<T>() where T : class =>
        (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static SharpShader CreateStubShader(
        SharpDevice device,
        InputLayout layout,
        VertexShader vs,
        PixelShader ps,
        GeometryShader gs = null,
        DomainShader ds = null,
        HullShader hs = null)
    {
        var shader = CreateStub<SharpShader>();
        SetAutoProperty(shader, nameof(SharpShader.Device), device);
        SetAutoProperty(shader, nameof(SharpShader.Layout), layout);
        SetAutoProperty(shader, nameof(SharpShader.VertexShader), vs);
        SetAutoProperty(shader, nameof(SharpShader.PixelShader), ps);
        SetAutoProperty(shader, nameof(SharpShader.GeometryShader), gs);
        SetAutoProperty(shader, nameof(SharpShader.DomainShader), ds);
        SetAutoProperty(shader, nameof(SharpShader.HullShader), hs);
        return shader;
    }

    private static void SetAutoProperty<T>(object target, string propertyName, T value)
    {
        var prop = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(prop);
        prop.SetValue(target, value);
    }

    private static (
        SharpDevice Device,
        RecordingPipelineStateBinder Binder,
        BlendState DefaultBlend,
        BlendState AlphaBlend,
        BlendState AdditiveBlend,
        BlendState DefaultMaskBlend,
        BlendState AlphaMaskBlend,
        BlendState AdditiveMaskBlend,
        DepthStencilState DefaultDepth,
        DepthStencilState NoDepth,
        DepthStencilState ReadOnlyDepth,
        DepthStencilState DualPassDepth) CreateTestDevice(Func<BlendStateDescription, bool, BlendState> blendStateFactory = null)
    {
        var binder = new RecordingPipelineStateBinder();
        var defaultBlend = CreateStub<BlendState>();
        var alphaBlend = CreateStub<BlendState>();
        var additiveBlend = CreateStub<BlendState>();
        var defaultMaskBlend = CreateStub<BlendState>();
        var alphaMaskBlend = CreateStub<BlendState>();
        var additiveMaskBlend = CreateStub<BlendState>();
        var defaultDepth = CreateStub<DepthStencilState>();
        var noDepth = CreateStub<DepthStencilState>();
        var readOnlyDepth = CreateStub<DepthStencilState>();
        var dualPassDepth = CreateStub<DepthStencilState>();

        var device = new SharpDevice(
            binder,
            defaultBlend,
            alphaBlend,
            additiveBlend,
            defaultMaskBlend,
            alphaMaskBlend,
            additiveMaskBlend,
            defaultDepth,
            noDepth,
            readOnlyDepth,
            dualPassDepth,
            blendStateFactory);

        return (
            device,
            binder,
            defaultBlend,
            alphaBlend,
            additiveBlend,
            defaultMaskBlend,
            alphaMaskBlend,
            additiveMaskBlend,
            defaultDepth,
            noDepth,
            readOnlyDepth,
            dualPassDepth);
    }

    [Fact]
    public void BlendPresetSetters_UsePreallocatedStatesForBothSelectionMaskModes_WithoutDictionaryLookups()
    {
        var ctx = CreateTestDevice((_, _) => throw new InvalidOperationException("Factory must not be called for preset blend states."));

        ctx.Device.SelectionMaskMode = false;
        ctx.Device.SetDefaultBlendState();
        Assert.Same(ctx.DefaultBlend, ctx.Device.CurrentBlendState);

        ctx.Device.SetBlendStateAlphaBlend();
        Assert.Same(ctx.AlphaBlend, ctx.Device.CurrentBlendState);

        ctx.Device.SetBlendStateAdditive();
        Assert.Same(ctx.AdditiveBlend, ctx.Device.CurrentBlendState);

        ctx.Device.SelectionMaskMode = true;
        ctx.Device.SetDefaultBlendState();
        Assert.Same(ctx.DefaultMaskBlend, ctx.Device.CurrentBlendState);

        ctx.Device.SetBlendStateAlphaBlend();
        Assert.Same(ctx.AlphaMaskBlend, ctx.Device.CurrentBlendState);

        ctx.Device.SetBlendStateAdditive();
        Assert.Same(ctx.AdditiveMaskBlend, ctx.Device.CurrentBlendState);

        Assert.Equal(0, ctx.Device.CachedBlendStateCount);
    }

    [Fact]
    public void SetBlend_CachesByKeyBeforeAllocatingDescription_AndPreservesSelectionMaskMode()
    {
        var createdDescriptions = new List<(BlendStateDescription Description, bool SelectionMaskMode, BlendState State)>();
        var ctx = CreateTestDevice((desc, maskMode) =>
        {
            var state = CreateStub<BlendState>();
            createdDescriptions.Add((desc, maskMode, state));
            return state;
        });

        ctx.Device.SelectionMaskMode = false;
        ctx.Device.SetBlend(BlendOperation.Add, BlendOption.SourceColor, BlendOption.InverseSourceColor, blendAlpha: false);
        var first = ctx.Device.CurrentBlendState;
        Assert.Single(createdDescriptions);
        Assert.Equal(BlendOption.One, createdDescriptions[0].Description.RenderTarget[0].SourceAlphaBlend);
        Assert.Equal(BlendOption.Zero, createdDescriptions[0].Description.RenderTarget[0].DestinationAlphaBlend);

        // Cache hit: factory must not be called again
        ctx.Device.SetBlend(BlendOperation.Add, BlendOption.SourceColor, BlendOption.InverseSourceColor, blendAlpha: false);
        Assert.Same(first, ctx.Device.CurrentBlendState);
        Assert.Single(createdDescriptions);

        // blendAlpha: true creates distinct entry with mapped alpha blend options
        ctx.Device.SetBlend(BlendOperation.Add, BlendOption.SourceColor, BlendOption.InverseSourceColor, blendAlpha: true);
        var withAlpha = ctx.Device.CurrentBlendState;
        Assert.NotSame(first, withAlpha);
        Assert.Equal(2, createdDescriptions.Count);
        Assert.Equal(BlendOption.SourceAlpha, createdDescriptions[1].Description.RenderTarget[0].SourceAlphaBlend);
        Assert.Equal(BlendOption.InverseSourceAlpha, createdDescriptions[1].Description.RenderTarget[0].DestinationAlphaBlend);

        // SelectionMaskMode: true creates distinct entry converted for mask accumulation
        ctx.Device.SelectionMaskMode = true;
        ctx.Device.SetBlend(BlendOperation.Add, BlendOption.SourceAlpha, BlendOption.InverseSourceAlpha, blendAlpha: false);
        Assert.Equal(3, createdDescriptions.Count);
        Assert.True(createdDescriptions[2].SelectionMaskMode);
        var maskTarget = createdDescriptions[2].Description.RenderTarget[0];
        Assert.True(maskTarget.IsBlendEnabled);
        Assert.Equal(BlendOption.SourceAlpha, maskTarget.SourceBlend);
        Assert.Equal(BlendOption.One, maskTarget.SourceAlphaBlend);
        Assert.Equal(BlendOption.One, maskTarget.DestinationBlend);
        Assert.Equal(BlendOption.One, maskTarget.DestinationAlphaBlend);
    }

    [Fact]
    public void ApplyRasterState_UpdateAllStates_AndSetSamplerState_SkipRedundantBinds()
    {
        var ctx = CreateTestDevice();
        var rasterBack = CreateStub<RasterizerState>();
        var rasterNone = CreateStub<RasterizerState>();
        var samplerWrap = CreateStub<SamplerState>();
        var samplerClamp = CreateStub<SamplerState>();

        var wrapSettings = new SharpDevice.SamplerSettings(TextureAddressMode.Wrap, TextureAddressMode.Wrap);
        var clampSettings = new SharpDevice.SamplerSettings(TextureAddressMode.Clamp, TextureAddressMode.Clamp);

        ctx.Device.RegisterCachedRasterState(CullMode.Back, FillMode.Solid, true, rasterBack);
        ctx.Device.RegisterCachedRasterState(CullMode.None, FillMode.Solid, true, rasterNone);
        ctx.Device.RegisterCachedSamplerState(wrapSettings, false, 1, samplerWrap);
        ctx.Device.RegisterCachedSamplerState(clampSettings, false, 1, samplerClamp);

        // Rasterizer state: hit then miss then hit
        ctx.Device.SetCullModeNormal();
        ctx.Device.SetFillModeSolid();
        ctx.Device.ApplyRasterState();
        ctx.Device.ApplyRasterState();
        Assert.Single(ctx.Binder.RasterizerStates);
        Assert.Same(rasterBack, ctx.Binder.RasterizerStates[0]);

        ctx.Device.SetCullModeNone();
        ctx.Device.ApplyRasterState();
        ctx.Device.ApplyRasterState();
        Assert.Equal(2, ctx.Binder.RasterizerStates.Count);
        Assert.Same(rasterNone, ctx.Binder.RasterizerStates[1]);

        // OutputMerger + Sampler slot 0 via UpdateAllStates
        ctx.Device.SetDefaultBlendState();
        ctx.Device.SetDefaultDepthState();
        ctx.Device.SetSamplerState(wrapSettings);
        ctx.Device.UpdateAllStates();
        ctx.Device.UpdateAllStates();

        Assert.Single(ctx.Binder.BlendStates);
        Assert.Single(ctx.Binder.DepthStencilStates);
        Assert.Single(ctx.Binder.PixelSamplers);
        Assert.Equal((0, samplerWrap), ctx.Binder.PixelSamplers[0]);

        // Changing only blend state must not rebind depth or sampler
        ctx.Device.SetBlendStateAlphaBlend();
        ctx.Device.UpdateAllStates();
        Assert.Equal(2, ctx.Binder.BlendStates.Count);
        Assert.Single(ctx.Binder.DepthStencilStates);
        Assert.Single(ctx.Binder.PixelSamplers);

        // Sampler slot 1 tracked independently from slot 0
        ctx.Device.SetSamplerState(1, clampSettings);
        ctx.Device.SetSamplerState(1, clampSettings);
        Assert.Equal(2, ctx.Binder.PixelSamplers.Count);
        Assert.Equal((1, samplerClamp), ctx.Binder.PixelSamplers[1]);

        ctx.Device.SetSamplerState(1, wrapSettings);
        Assert.Equal(3, ctx.Binder.PixelSamplers.Count);
        Assert.Equal((1, samplerWrap), ctx.Binder.PixelSamplers[2]);
    }

    [Fact]
    public void SharpShader_ApplyAndClear_TrackStagesAndSkipNullOptionalStages()
    {
        var ctx = CreateTestDevice();
        var layout1 = CreateStub<InputLayout>();
        var vs1 = CreateStub<VertexShader>();
        var ps1 = CreateStub<PixelShader>();
        var shader1 = CreateStubShader(ctx.Device, layout1, vs1, ps1);

        var layout2 = CreateStub<InputLayout>();
        var vs2 = CreateStub<VertexShader>();
        var ps2 = CreateStub<PixelShader>();
        var shader2 = CreateStubShader(ctx.Device, layout2, vs2, ps2);

        var gs = CreateStub<GeometryShader>();
        var ds = CreateStub<DomainShader>();
        var hs = CreateStub<HullShader>();
        var shaderWithOptional = CreateStubShader(ctx.Device, layout2, vs2, ps2, gs, ds, hs);

        // First apply: binds layout, VS, PS; skips null GS, DS, HS
        shader1.Apply();
        Assert.Single(ctx.Binder.InputLayouts);
        Assert.Single(ctx.Binder.VertexShaders);
        Assert.Single(ctx.Binder.PixelShaders);
        Assert.Empty(ctx.Binder.GeometryShaders);
        Assert.Empty(ctx.Binder.DomainShaders);
        Assert.Empty(ctx.Binder.HullShaders);

        // Second apply of same shader: zero DeviceContext calls
        shader1.Apply();
        Assert.Single(ctx.Binder.InputLayouts);
        Assert.Single(ctx.Binder.VertexShaders);
        Assert.Single(ctx.Binder.PixelShaders);
        Assert.Empty(ctx.Binder.GeometryShaders);
        Assert.Empty(ctx.Binder.DomainShaders);
        Assert.Empty(ctx.Binder.HullShaders);

        // Switch to another shader with null optional stages: GS/DS/HS still skipped
        shader2.Apply();
        Assert.Equal(2, ctx.Binder.InputLayouts.Count);
        Assert.Equal(2, ctx.Binder.VertexShaders.Count);
        Assert.Equal(2, ctx.Binder.PixelShaders.Count);
        Assert.Empty(ctx.Binder.GeometryShaders);
        Assert.Empty(ctx.Binder.DomainShaders);
        Assert.Empty(ctx.Binder.HullShaders);

        // Apply shader with non-null GS/DS/HS (same layout/VS/PS as shader2)
        shaderWithOptional.Apply();
        Assert.Equal(2, ctx.Binder.InputLayouts.Count);
        Assert.Equal(2, ctx.Binder.VertexShaders.Count);
        Assert.Equal(2, ctx.Binder.PixelShaders.Count);
        Assert.Single(ctx.Binder.GeometryShaders);
        Assert.Single(ctx.Binder.DomainShaders);
        Assert.Single(ctx.Binder.HullShaders);

        // Transition back to null GS/DS/HS binds null once, then skips again
        shader1.Apply();
        Assert.Equal(2, ctx.Binder.GeometryShaders.Count);
        Assert.Null(ctx.Binder.GeometryShaders[1]);
        Assert.Equal(2, ctx.Binder.DomainShaders.Count);
        Assert.Null(ctx.Binder.DomainShaders[1]);
        Assert.Equal(2, ctx.Binder.HullShaders.Count);
        Assert.Null(ctx.Binder.HullShaders[1]);

        shader2.Apply();
        Assert.Equal(2, ctx.Binder.GeometryShaders.Count);
        Assert.Equal(2, ctx.Binder.DomainShaders.Count);
        Assert.Equal(2, ctx.Binder.HullShaders.Count);

        // Clear unbinds VS/PS once and does not touch already-null GS/DS/HS
        shader2.Clear();
        Assert.Equal(5, ctx.Binder.VertexShaders.Count);
        Assert.Null(ctx.Binder.VertexShaders[^1]);
        Assert.Equal(5, ctx.Binder.PixelShaders.Count);
        Assert.Null(ctx.Binder.PixelShaders[^1]);
        Assert.Equal(2, ctx.Binder.GeometryShaders.Count);

        shader2.Clear();
        Assert.Equal(5, ctx.Binder.VertexShaders.Count);
        Assert.Equal(5, ctx.Binder.PixelShaders.Count);
    }

    [Fact]
    public void ConstantBuffers_Slot0_SkipRedundantBinds_AndInvalidateForcesRebind()
    {
        var ctx = CreateTestDevice();
        var buf1 = CreateStub<Buffer11>();
        var buf2 = CreateStub<Buffer11>();
        var raster = CreateStub<RasterizerState>();
        var sampler = CreateStub<SamplerState>();
        var wrapSettings = new SharpDevice.SamplerSettings(TextureAddressMode.Wrap, TextureAddressMode.Wrap);
        var shader = CreateStubShader(ctx.Device, CreateStub<InputLayout>(), CreateStub<VertexShader>(), CreateStub<PixelShader>());

        ctx.Device.RegisterCachedRasterState(CullMode.Back, FillMode.Solid, true, raster);
        ctx.Device.RegisterCachedSamplerState(wrapSettings, false, 1, sampler);

        ctx.Device.SetVertexShaderConstantBuffer(buf1);
        ctx.Device.SetVertexShaderConstantBuffer(buf1);
        ctx.Device.SetPixelShaderConstantBuffer(buf1);
        ctx.Device.SetPixelShaderConstantBuffer(buf1);
        Assert.Single(ctx.Binder.VertexConstantBuffers);
        Assert.Single(ctx.Binder.PixelConstantBuffers);

        ctx.Device.SetVertexShaderConstantBuffer(buf2);
        ctx.Device.SetPixelShaderConstantBuffer(buf2);
        Assert.Equal(2, ctx.Binder.VertexConstantBuffers.Count);
        Assert.Equal(2, ctx.Binder.PixelConstantBuffers.Count);

        ctx.Device.ApplyRasterState();
        ctx.Device.SetSamplerState(wrapSettings);
        ctx.Device.UpdateAllStates();
        ctx.Device.SetSamplerState(1, wrapSettings);
        shader.Apply();

        // Invalidate cache and verify all states re-bind once, then hit cache again
        ctx.Device.InvalidatePipelineStateCache();

        ctx.Device.ApplyRasterState();
        ctx.Device.UpdateAllStates();
        ctx.Device.SetSamplerState(1, wrapSettings);
        ctx.Device.SetVertexShaderConstantBuffer(buf2);
        ctx.Device.SetPixelShaderConstantBuffer(buf2);
        shader.Apply();

        Assert.Equal(2, ctx.Binder.RasterizerStates.Count);
        Assert.Equal(2, ctx.Binder.BlendStates.Count);
        Assert.Equal(2, ctx.Binder.DepthStencilStates.Count);
        Assert.Equal(4, ctx.Binder.PixelSamplers.Count);
        Assert.Equal(3, ctx.Binder.VertexConstantBuffers.Count);
        Assert.Equal(3, ctx.Binder.PixelConstantBuffers.Count);
        Assert.Equal(2, ctx.Binder.InputLayouts.Count);
        Assert.Equal(2, ctx.Binder.VertexShaders.Count);
        Assert.Equal(2, ctx.Binder.PixelShaders.Count);
        // After invalidation, null optional stages are bound once to clear any external state
        Assert.Single(ctx.Binder.GeometryShaders);
        Assert.Single(ctx.Binder.DomainShaders);
        Assert.Single(ctx.Binder.HullShaders);

        // Subsequent calls with unchanged state hit cache again
        ctx.Device.ApplyRasterState();
        ctx.Device.UpdateAllStates();
        ctx.Device.SetSamplerState(1, wrapSettings);
        ctx.Device.SetVertexShaderConstantBuffer(buf2);
        ctx.Device.SetPixelShaderConstantBuffer(buf2);
        shader.Apply();

        Assert.Equal(2, ctx.Binder.RasterizerStates.Count);
        Assert.Equal(2, ctx.Binder.BlendStates.Count);
        Assert.Equal(2, ctx.Binder.DepthStencilStates.Count);
        Assert.Equal(4, ctx.Binder.PixelSamplers.Count);
        Assert.Equal(3, ctx.Binder.VertexConstantBuffers.Count);
        Assert.Equal(3, ctx.Binder.PixelConstantBuffers.Count);
        Assert.Equal(2, ctx.Binder.InputLayouts.Count);
        Assert.Equal(2, ctx.Binder.VertexShaders.Count);
        Assert.Equal(2, ctx.Binder.PixelShaders.Count);
        Assert.Single(ctx.Binder.GeometryShaders);
        Assert.Single(ctx.Binder.DomainShaders);
        Assert.Single(ctx.Binder.HullShaders);
    }

    [Fact]
    public void DrawOverlayMesh_KeepsTrackedRasterAndDepthStatesSynchronized()
    {
        var ctx = CreateTestDevice();
        var baseRaster = CreateStub<RasterizerState>();
        var overlayRaster = CreateStub<RasterizerState>();
        var sampler = CreateStub<SamplerState>();
        var wrapSettings = new SharpDevice.SamplerSettings(TextureAddressMode.Wrap, TextureAddressMode.Wrap);

        ctx.Device.RegisterCachedRasterState(CullMode.Back, FillMode.Solid, true, baseRaster);
        ctx.Device.RegisterCachedOverlayRasterState(baseRaster, true, false, overlayRaster);
        ctx.Device.RegisterCachedSamplerState(wrapSettings, false, 1, sampler);

        ctx.Device.ApplyRasterState();
        ctx.Device.SetDefaultDepthState();
        ctx.Device.SetSamplerState(wrapSettings);
        ctx.Device.UpdateAllStates();

        // mesh is null, so mesh.Begin throws inside try while finally restores tracked states
        Assert.Throws<NullReferenceException>(() => ctx.Device.DrawOverlayMesh(null, wireframe: false));

        Assert.Equal(3, ctx.Binder.RasterizerStates.Count);
        Assert.Same(baseRaster, ctx.Binder.RasterizerStates[0]);
        Assert.Same(overlayRaster, ctx.Binder.RasterizerStates[1]);
        Assert.Same(baseRaster, ctx.Binder.RasterizerStates[2]);

        Assert.Equal(3, ctx.Binder.DepthStencilStates.Count);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[0]);
        Assert.Same(ctx.ReadOnlyDepth, ctx.Binder.DepthStencilStates[1]);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[2]);

        // Cache must already reflect the restored states, so re-applying issues zero calls
        ctx.Device.ApplyRasterState();
        ctx.Device.UpdateAllStates();
        Assert.Equal(3, ctx.Binder.RasterizerStates.Count);
        Assert.Equal(3, ctx.Binder.DepthStencilStates.Count);
    }

    [Fact]
    public void ConstantBuffers_Slots0Through2_SkipRedundantBinds_AndInvalidateForcesRebind()
    {
        var ctx = CreateTestDevice();
        var frameBuf = CreateStub<Buffer11>();
        var objBuf1 = CreateStub<Buffer11>();
        var objBuf2 = CreateStub<Buffer11>();
        var subBuf = CreateStub<Buffer11>();

        ctx.Device.SetVertexShaderConstantBuffer(0, frameBuf);
        ctx.Device.SetVertexShaderConstantBuffer(1, objBuf1);
        ctx.Device.SetVertexShaderConstantBuffer(2, subBuf);
        ctx.Device.SetPixelShaderConstantBuffer(0, frameBuf);
        ctx.Device.SetPixelShaderConstantBuffer(1, objBuf1);
        ctx.Device.SetPixelShaderConstantBuffer(2, subBuf);

        // Redundant binds across slots 0..2 are suppressed
        ctx.Device.SetVertexShaderConstantBuffer(0, frameBuf);
        ctx.Device.SetVertexShaderConstantBuffer(1, objBuf1);
        ctx.Device.SetVertexShaderConstantBuffer(2, subBuf);
        ctx.Device.SetPixelShaderConstantBuffer(0, frameBuf);
        ctx.Device.SetPixelShaderConstantBuffer(1, objBuf1);
        ctx.Device.SetPixelShaderConstantBuffer(2, subBuf);
        Assert.Equal(3, ctx.Binder.VertexConstantBuffers.Count);
        Assert.Equal(3, ctx.Binder.PixelConstantBuffers.Count);

        // Changing slot 1 does not affect slots 0 or 2
        ctx.Device.SetVertexShaderConstantBuffer(1, objBuf2);
        ctx.Device.SetPixelShaderConstantBuffer(1, objBuf2);
        Assert.Equal(4, ctx.Binder.VertexConstantBuffers.Count);
        Assert.Equal(4, ctx.Binder.PixelConstantBuffers.Count);
        Assert.Equal((1, objBuf2), ctx.Binder.VertexConstantBuffers[^1]);
        Assert.Equal((1, objBuf2), ctx.Binder.PixelConstantBuffers[^1]);

        ctx.Device.InvalidatePipelineStateCache();
        ctx.Device.SetVertexShaderConstantBuffer(0, frameBuf);
        ctx.Device.SetVertexShaderConstantBuffer(1, objBuf2);
        ctx.Device.SetVertexShaderConstantBuffer(2, subBuf);
        ctx.Device.SetPixelShaderConstantBuffer(0, frameBuf);
        ctx.Device.SetPixelShaderConstantBuffer(1, objBuf2);
        ctx.Device.SetPixelShaderConstantBuffer(2, subBuf);
        Assert.Equal(7, ctx.Binder.VertexConstantBuffers.Count);
        Assert.Equal(7, ctx.Binder.PixelConstantBuffers.Count);
    }

    [Fact]
    public void PixelShaderResources_Slots0And1_SkipRedundantBinds_AndTrackNullClears()
    {
        var ctx = CreateTestDevice();
        var srv0 = CreateStub<ShaderResourceView>();
        var srv1 = CreateStub<ShaderResourceView>();

        ctx.Device.SetPixelShaderResource(0, srv0);
        ctx.Device.SetPixelShaderResource(0, srv0);
        ctx.Device.SetPixelShaderResource(1, srv1);
        ctx.Device.SetPixelShaderResource(1, srv1);
        Assert.Equal(2, ctx.Binder.PixelShaderResources.Count);
        Assert.Equal((0, srv0), ctx.Binder.PixelShaderResources[0]);
        Assert.Equal((1, srv1), ctx.Binder.PixelShaderResources[1]);

        // Clearing slot 1 binds null once, then deduplicates subsequent null clears
        ctx.Device.SetPixelShaderResource(1, null);
        ctx.Device.SetPixelShaderResource(1, null);
        Assert.Equal(3, ctx.Binder.PixelShaderResources.Count);
        Assert.Equal((1, (ShaderResourceView)null), ctx.Binder.PixelShaderResources[2]);

        ctx.Device.InvalidatePipelineStateCache();
        ctx.Device.SetPixelShaderResource(0, srv0);
        ctx.Device.SetPixelShaderResource(1, null);
        Assert.Equal(5, ctx.Binder.PixelShaderResources.Count);
    }

    private sealed class FakeDisposableShaderResourceView : ShaderResourceView
    {
        public FakeDisposableShaderResourceView(int id) : base(new IntPtr(id))
        {
            GC.SuppressFinalize(this);
        }

        protected override void Dispose(bool disposing)
        {
            NativePointer = IntPtr.Zero;
        }
    }

    private sealed class DeviceOnlyRenderContext(SharpDevice device, ShaderResourceView whiteDefault) : IRenderContext
    {
        public SharpDevice Device { get; } = device;
        public ShaderResourceView WhiteDefault { get; } = whiteDefault;
        public ITextureProvider TextureProvider => null;
        public ISet<SharpMesh> TrackedMeshes { get; } = new HashSet<SharpMesh>();
        public IndustrialPark.Assets.AssetFOG Fog { get; set; }
        public SharpMesh Cone => null;
        public SharpMesh Pyramid => null;
        public SharpMesh Torus => null;
        public SharpMesh Cube => null;
        public List<SharpDX.Vector3> ConeVertices => null;
        public List<RenderWareFile.Triangle> ConeTriangles => null;
        public List<SharpDX.Vector3> PyramidVertices => null;
        public List<RenderWareFile.Triangle> PyramidTriangles => null;
        public List<SharpDX.Vector3> TorusVertices => null;
        public List<RenderWareFile.Triangle> TorusTriangles => null;
        public List<SharpDX.Vector3> CubeVertices => null;
        public List<RenderWareFile.Triangle> CubeTriangles => null;
        public void CalculateTransformation(IndustrialPark.Assets.IRenderableAsset asset) { }
        public void CalculateTransformation(IAssetRenderAdapter adapter) { }
        public void SetupAsset(IndustrialPark.Assets.ISetupableAsset asset) { }
        public void SetupAsset(Action<SharpRenderer> setupAction) { }
    }

    [Fact]
    public void PixelShaderResources_EvictPixelShaderResource_ClearsMatchingSlotsOnlyAndForcesRebind()
    {
        var ctx = CreateTestDevice();
        var srv0 = CreateStub<ShaderResourceView>();
        var srv1 = CreateStub<ShaderResourceView>();
        var srvShared = CreateStub<ShaderResourceView>();

        ctx.Device.SetPixelShaderResource(0, srv0);
        ctx.Device.SetPixelShaderResource(1, srv1);
        Assert.Equal(2, ctx.Binder.PixelShaderResources.Count);

        // Evicting slot 0 clears slot 0 only; slot 1 stays cached and deduplicated.
        ctx.Device.EvictPixelShaderResource(srv0);
        ctx.Device.SetPixelShaderResource(1, srv1);
        Assert.Equal(2, ctx.Binder.PixelShaderResources.Count);
        ctx.Device.SetPixelShaderResource(0, srv0);
        Assert.Equal(3, ctx.Binder.PixelShaderResources.Count);
        Assert.Equal((0, srv0), ctx.Binder.PixelShaderResources[^1]);

        // Evicting slot 1 clears slot 1 only; slot 0 stays cached and deduplicated.
        ctx.Device.EvictPixelShaderResource(srv1);
        ctx.Device.SetPixelShaderResource(0, srv0);
        Assert.Equal(3, ctx.Binder.PixelShaderResources.Count);
        ctx.Device.SetPixelShaderResource(1, srv1);
        Assert.Equal(4, ctx.Binder.PixelShaderResources.Count);
        Assert.Equal((1, srv1), ctx.Binder.PixelShaderResources[^1]);

        // Evicting a view cached in both slots clears both slots.
        ctx.Device.SetPixelShaderResource(0, srvShared);
        ctx.Device.SetPixelShaderResource(1, srvShared);
        Assert.Equal(6, ctx.Binder.PixelShaderResources.Count);

        ctx.Device.EvictPixelShaderResource(srvShared);
        ctx.Device.SetPixelShaderResource(0, srvShared);
        ctx.Device.SetPixelShaderResource(1, srvShared);
        Assert.Equal(8, ctx.Binder.PixelShaderResources.Count);
        Assert.Equal((0, srvShared), ctx.Binder.PixelShaderResources[^2]);
        Assert.Equal((1, srvShared), ctx.Binder.PixelShaderResources[^1]);

        // Evicting null must not disturb cached null slots.
        ctx.Device.SetPixelShaderResource(0, null);
        ctx.Device.SetPixelShaderResource(1, null);
        Assert.Equal(10, ctx.Binder.PixelShaderResources.Count);

        ctx.Device.EvictPixelShaderResource(null);
        ctx.Device.SetPixelShaderResource(0, null);
        ctx.Device.SetPixelShaderResource(1, null);
        Assert.Equal(10, ctx.Binder.PixelShaderResources.Count);
    }

    [Fact]
    public void TextureManager_DisposeTexture_EvictsDisposedViewFromPipelineStateCache()
    {
        var ctx = CreateTestDevice();
        using var whiteDefault = new FakeDisposableShaderResourceView(800);
        using var disposedTex = new FakeDisposableShaderResourceView(801);
        using var untouchedTex = new FakeDisposableShaderResourceView(802);

        var renderContext = new DeviceOnlyRenderContext(ctx.Device, whiteDefault);
        var manager = new TextureManager(renderContext, () => []);

        manager.ReplaceTexture("evict_me", disposedTex);
        manager.ReplaceTexture("keep_me", untouchedTex);

        ctx.Device.SetPixelShaderResource(0, disposedTex);
        ctx.Device.SetPixelShaderResource(1, untouchedTex);
        Assert.Equal(2, ctx.Binder.PixelShaderResources.Count);

        manager.DisposeTexture("evict_me");
        Assert.True(disposedTex.IsDisposed);
        Assert.False(untouchedTex.IsDisposed);

        // Slot 1 remains cached; slot 0 was evicted so rebinding forces a new bind.
        ctx.Device.SetPixelShaderResource(1, untouchedTex);
        Assert.Equal(2, ctx.Binder.PixelShaderResources.Count);

        ctx.Device.SetPixelShaderResource(0, disposedTex);
        Assert.Equal(3, ctx.Binder.PixelShaderResources.Count);
        Assert.Equal((0, (ShaderResourceView)disposedTex), ctx.Binder.PixelShaderResources[^1]);
    }

    [Fact]
    public void InputAssembler_TopologyVertexAndIndexBuffers_SkipRedundantBinds_AndInvalidateForcesRebind()
    {
        var ctx = CreateTestDevice();
        var vb1 = CreateStub<Buffer11>();
        var vb2 = CreateStub<Buffer11>();
        var ib1 = CreateStub<Buffer11>();
        var ib2 = CreateStub<Buffer11>();

        ctx.Device.SetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        ctx.Device.SetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        Assert.Single(ctx.Binder.PrimitiveTopologies);

        ctx.Device.SetPrimitiveTopology(PrimitiveTopology.TriangleList);
        Assert.Equal(2, ctx.Binder.PrimitiveTopologies.Count);

        ctx.Device.SetVertexBuffer(vb1, 48, 0);
        ctx.Device.SetVertexBuffer(vb1, 48, 0);
        Assert.Single(ctx.Binder.VertexBuffers);

        // Changing stride or offset or buffer triggers a rebind
        ctx.Device.SetVertexBuffer(vb1, 32, 0);
        ctx.Device.SetVertexBuffer(vb1, 32, 16);
        ctx.Device.SetVertexBuffer(vb2, 32, 16);
        Assert.Equal(4, ctx.Binder.VertexBuffers.Count);

        ctx.Device.SetIndexBuffer(ib1, Format.R32_UInt, 0);
        ctx.Device.SetIndexBuffer(ib1, Format.R32_UInt, 0);
        Assert.Single(ctx.Binder.IndexBuffers);

        // Null index buffer (for unindexed triangle strips) is tracked and deduplicated
        ctx.Device.SetIndexBuffer(null, Format.R32_UInt, 0);
        ctx.Device.SetIndexBuffer(null, Format.R32_UInt, 0);
        Assert.Equal(2, ctx.Binder.IndexBuffers.Count);

        ctx.Device.SetIndexBuffer(ib2, Format.R16_UInt, 4);
        Assert.Equal(3, ctx.Binder.IndexBuffers.Count);

        ctx.Device.InvalidatePipelineStateCache();
        ctx.Device.SetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.Device.SetVertexBuffer(vb2, 32, 16);
        ctx.Device.SetIndexBuffer(ib2, Format.R16_UInt, 4);
        Assert.Equal(3, ctx.Binder.PrimitiveTopologies.Count);
        Assert.Equal(5, ctx.Binder.VertexBuffers.Count);
        Assert.Equal(4, ctx.Binder.IndexBuffers.Count);
    }
}
