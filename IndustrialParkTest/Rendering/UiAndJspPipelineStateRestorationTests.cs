using IndustrialPark;
using IndustrialPark.Assets;
using IndustrialPark.Rendering.RenderData;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.Rendering;
using Buffer11 = SharpDX.Direct3D11.Buffer;
using DxTextureAddressMode = SharpDX.Direct3D11.TextureAddressMode;

namespace IndustrialParkTest.Rendering;

public class UiAndJspPipelineStateRestorationTests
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

        public RasterizerState LastRasterizerState => RasterizerStates.Count > 0 ? RasterizerStates[^1] : null;
        public BlendState LastBlendState => BlendStates.Count > 0 ? BlendStates[^1] : null;
        public DepthStencilState LastDepthStencilState => DepthStencilStates.Count > 0 ? DepthStencilStates[^1] : null;
        public SamplerState LastPixelSamplerSlot0
        {
            get
            {
                for (int i = PixelSamplers.Count - 1; i >= 0; i--)
                {
                    if (PixelSamplers[i].Slot == 0)
                        return PixelSamplers[i].Sampler;
                }
                return null;
            }
        }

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

    private sealed record PipelineHarness(
        SharpRenderer Renderer,
        SharpDevice Device,
        RecordingPipelineStateBinder Binder,
        BlendState DefaultBlend,
        BlendState AlphaBlend,
        BlendState AdditiveBlend,
        DepthStencilState DefaultDepth,
        DepthStencilState ReadOnlyDepth,
        RasterizerState RasterBack,
        RasterizerState RasterFront,
        RasterizerState RasterNone,
        RasterizerState RasterNoneWireframe,
        SamplerState SamplerWrap,
        SamplerState SamplerClamp,
        ShaderResourceView WhiteDefault);

    private static T CreateStub<T>() where T : class =>
        (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static void SetAutoProperty<T>(object target, string propertyName, T value)
    {
        var prop = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(prop);
        prop.SetValue(target, value);
    }

    private static void SetField<T>(object target, string fieldName, T value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(target, value);
    }

    private static SharpShader CreateStubShader(SharpDevice device)
    {
        var shader = CreateStub<SharpShader>();
        SetAutoProperty(shader, nameof(SharpShader.Device), device);
        SetAutoProperty(shader, nameof(SharpShader.Layout), CreateStub<InputLayout>());
        SetAutoProperty(shader, nameof(SharpShader.VertexShader), CreateStub<VertexShader>());
        SetAutoProperty(shader, nameof(SharpShader.PixelShader), CreateStub<PixelShader>());
        return shader;
    }

    private static ConstantBuffer<T> CreateStubConstantBuffer<T>(Buffer11 backingBuffer) where T : unmanaged
    {
        var cb = CreateStub<ConstantBuffer<T>>();
        SetField(cb, "_buffer", backingBuffer);
        return cb;
    }

    private static SharpMesh CreateStubMesh(List<SharpSubSet> subsets = null)
    {
        var mesh = CreateStub<SharpMesh>();
        SetAutoProperty(mesh, nameof(SharpMesh.SubSets), subsets);
        SetField(mesh, "VertexBuffer", CreateStub<Buffer11>());
        SetField(mesh, "IndexBuffer", CreateStub<Buffer11>());
        SetField(mesh, "VertexSize", 36);
        SetField(mesh, "IndexCount", 6);
        SetField(mesh, "primitiveTopology", PrimitiveTopology.TriangleList);
        return mesh;
    }

    private static PipelineHarness CreateHarness()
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
            dualPassDepth);

        var rasterBack = CreateStub<RasterizerState>();
        var rasterFront = CreateStub<RasterizerState>();
        var rasterNone = CreateStub<RasterizerState>();
        var rasterNoneWireframe = CreateStub<RasterizerState>();
        var samplerWrap = CreateStub<SamplerState>();
        var samplerClamp = CreateStub<SamplerState>();
        var whiteDefault = CreateStub<ShaderResourceView>();

        var wrapSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Wrap, DxTextureAddressMode.Wrap);
        var clampSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Clamp, DxTextureAddressMode.Clamp);

        device.RegisterCachedRasterState(CullMode.Back, FillMode.Solid, true, rasterBack);
        device.RegisterCachedRasterState(CullMode.Front, FillMode.Solid, true, rasterFront);
        device.RegisterCachedRasterState(CullMode.None, FillMode.Solid, true, rasterNone);
        device.RegisterCachedRasterState(CullMode.None, FillMode.Wireframe, true, rasterNoneWireframe);
        device.RegisterCachedSamplerState(wrapSettings, false, 1, samplerWrap);
        device.RegisterCachedSamplerState(clampSettings, false, 1, samplerClamp);

        var renderer = new SharpRenderer
        {
            device = device,
            basicShader = CreateStubShader(device),
            tintedShader = CreateStubShader(device),
            jspShader = CreateStubShader(device),
            jspDualShader = CreateStubShader(device),
            basicBuffer = CreateStubConstantBuffer<DefaultRenderData>(CreateStub<Buffer11>()),
            tintedBuffer = CreateStubConstantBuffer<UvAnimRenderData>(CreateStub<Buffer11>()),
            frameBuffer = CreateStubConstantBuffer<FrameRenderData>(CreateStub<Buffer11>()),
            jspObjectBuffer = CreateStubConstantBuffer<JspObjectRenderData>(CreateStub<Buffer11>()),
            jspSubsetBuffer = CreateStubConstantBuffer<JspSubsetRenderData>(CreateStub<Buffer11>()),
            whiteDefault = whiteDefault,
            viewProjection = Matrix.Translation(1f, 2f, 3f)
        };
        renderer._shaderPipeline.TintedUploadOverride = _ => { };
        renderer._shaderPipeline.JspObjectUploadOverride = _ => { };
        renderer._shaderPipeline.JspSubsetUploadOverride = _ => { };

        SetAutoProperty(renderer._widgetRenderer, nameof(WidgetMeshRenderer.Plane), CreateStubMesh());

        return new PipelineHarness(
            renderer,
            device,
            binder,
            defaultBlend,
            alphaBlend,
            additiveBlend,
            defaultDepth,
            readOnlyDepth,
            rasterBack,
            rasterFront,
            rasterNone,
            rasterNoneWireframe,
            samplerWrap,
            samplerClamp,
            whiteDefault);
    }

    private static void SeedMutatedPipelineState(PipelineHarness harness)
    {
        harness.Device.SetFillModeWireframe();
        harness.Device.SetCullModeNone();
        harness.Device.ApplyRasterState();
        harness.Device.SetFillModeSolid();
        harness.Device.SetCullModeReverse();
        harness.Device.ApplyRasterState();
        harness.Device.DisableDepthBufferWrite();
        harness.Device.SetBlendStateAdditive();
        harness.Device.SetSamplerState(new SharpDevice.SamplerSettings(DxTextureAddressMode.Clamp, DxTextureAddressMode.Clamp));
        harness.Device.UpdateAllStates();

        Assert.Same(harness.RasterFront, harness.Binder.LastRasterizerState);
        Assert.Same(harness.ReadOnlyDepth, harness.Binder.LastDepthStencilState);
        Assert.Same(harness.AdditiveBlend, harness.Binder.LastBlendState);
        Assert.Same(harness.SamplerClamp, harness.Binder.LastPixelSamplerSlot0);
    }

    private static (RenderWareModelFile Model, ShaderResourceView LightmapTex) CreateMutatingJspModel()
    {
        var wrapSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Wrap, DxTextureAddressMode.Wrap);
        var diffuseTex = CreateStub<ShaderResourceView>();
        diffuseTex.Tag = wrapSettings;
        var lightmapTex = CreateStub<ShaderResourceView>();
        lightmapTex.Tag = wrapSettings;

        var mesh = CreateStubMesh(
        [
            new SharpSubSet(0, 3, diffuseTex, Vector4.One, "diff0")
            {
                LightmapName = "lm0",
                Lightmap = lightmapTex
            }
        ]);

        var model = new RenderWareModelFile(null, Array.Empty<RenderWareFile.RWSection>());
        model.AddToMeshList(mesh);
        return (model, lightmapTex);
    }

    [Fact]
    public void PrepareUiFrameState_RestoresDefaultWrapSamplerAfterNonDefaultSampler()
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;

        SeedMutatedPipelineState(harness);

        renderer.PrepareUiFrameState();

        Assert.Same(harness.RasterNone, harness.Binder.LastRasterizerState);
        Assert.Same(harness.DefaultDepth, harness.Binder.LastDepthStencilState);
        Assert.Same(harness.AlphaBlend, harness.Binder.LastBlendState);
        Assert.Same(harness.SamplerWrap, harness.Binder.LastPixelSamplerSlot0);
        Assert.Same(harness.SamplerWrap, harness.Device.CurrentSamplerState);
    }

    [Fact]
    public void DrawPlane_RestoresCullDepthAlphaBlendAndDefaultWrapSamplerAfterMutatedState()
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;

        RasterizerState rasterAtDraw = null;
        DepthStencilState depthAtDraw = null;
        BlendState blendAtDraw = null;
        SamplerState samplerAtDraw = null;
        int drawCalls = 0;

        harness.Device.TestDrawCallback = (_, _) =>
        {
            drawCalls++;
            rasterAtDraw = harness.Binder.LastRasterizerState;
            depthAtDraw = harness.Binder.LastDepthStencilState;
            blendAtDraw = harness.Binder.LastBlendState;
            samplerAtDraw = harness.Binder.LastPixelSamplerSlot0;
        };

        renderer._widgetRenderer.BeginWidgetPass(renderer, writeDepth: false);
        Assert.True(renderer._widgetRenderer.IsWidgetPassStateApplied);
        SeedMutatedPipelineState(harness);

        renderer._widgetRenderer.DrawPlane(renderer, Matrix.Identity, isSelected: false, textureAssetID: 0, uvAnimOffset: Vector3.Zero);

        Assert.Equal(1, drawCalls);
        Assert.False(renderer._widgetRenderer.IsWidgetPassStateApplied);
        Assert.Same(harness.RasterNone, rasterAtDraw);
        Assert.Same(harness.DefaultDepth, depthAtDraw);
        Assert.Same(harness.AlphaBlend, blendAtDraw);
        Assert.Same(harness.SamplerWrap, samplerAtDraw);
        Assert.Equal((0, harness.WhiteDefault), harness.Binder.PixelShaderResources[^1]);
    }

    [Fact]
    public void DrawPlaneText_RestoresCullDepthAlphaBlendAndDefaultWrapSamplerAfterMutatedState()
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;
        var textTexture = CreateStub<ShaderResourceView>();

        RasterizerState rasterAtDraw = null;
        DepthStencilState depthAtDraw = null;
        BlendState blendAtDraw = null;
        SamplerState samplerAtDraw = null;
        int drawCalls = 0;

        harness.Device.TestDrawCallback = (_, _) =>
        {
            drawCalls++;
            rasterAtDraw = harness.Binder.LastRasterizerState;
            depthAtDraw = harness.Binder.LastDepthStencilState;
            blendAtDraw = harness.Binder.LastBlendState;
            samplerAtDraw = harness.Binder.LastPixelSamplerSlot0;
        };

        renderer._widgetRenderer.BeginWidgetPass(renderer, writeDepth: false);
        Assert.True(renderer._widgetRenderer.IsWidgetPassStateApplied);
        SeedMutatedPipelineState(harness);

        renderer._widgetRenderer.DrawPlaneText(renderer, Matrix.Identity, isSelected: true, uvAnimOffset: Vector3.Zero, texture: textTexture);

        Assert.Equal(1, drawCalls);
        Assert.False(renderer._widgetRenderer.IsWidgetPassStateApplied);
        Assert.Same(harness.RasterNone, rasterAtDraw);
        Assert.Same(harness.DefaultDepth, depthAtDraw);
        Assert.Same(harness.AlphaBlend, blendAtDraw);
        Assert.Same(harness.SamplerWrap, samplerAtDraw);
        Assert.Equal((0, textTexture), harness.Binder.PixelShaderResources[^1]);
    }

    [Fact]
    public void Consecutive2DPlaneAndTextDraws_DoNotEmitRedundantPipelineStateBindings()
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;

        int drawCalls = 0;
        harness.Device.TestDrawCallback = (_, _) => drawCalls++;

        // First draw establishes UI pipeline state.
        renderer._widgetRenderer.DrawPlane(renderer, Matrix.Identity, isSelected: false, textureAssetID: 0, uvAnimOffset: Vector3.Zero);

        int rasterCountAfterFirst = harness.Binder.RasterizerStates.Count;
        int depthCountAfterFirst = harness.Binder.DepthStencilStates.Count;
        int blendCountAfterFirst = harness.Binder.BlendStates.Count;
        int samplerCountAfterFirst = harness.Binder.PixelSamplers.Count;

        // Consecutive 2D draws with no intervening state mutation must emit zero extra state bindings.
        renderer._widgetRenderer.DrawPlane(renderer, Matrix.Translation(10f, 0f, 0f), isSelected: false, textureAssetID: 0, uvAnimOffset: Vector3.Zero);
        renderer._widgetRenderer.DrawPlaneText(renderer, Matrix.Translation(20f, 0f, 0f), isSelected: false, uvAnimOffset: Vector3.Zero, texture: harness.WhiteDefault);

        Assert.Equal(3, drawCalls);
        Assert.Equal(rasterCountAfterFirst, harness.Binder.RasterizerStates.Count);
        Assert.Equal(depthCountAfterFirst, harness.Binder.DepthStencilStates.Count);
        Assert.Equal(blendCountAfterFirst, harness.Binder.BlendStates.Count);
        Assert.Equal(samplerCountAfterFirst, harness.Binder.PixelSamplers.Count);
    }

    [Fact]
    public void DrawJspSortPass_RestoresDefaultDepthAndCullOnNormalExit()
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;
        var (model, lightmapTex) = CreateMutatingJspModel();

        DepthStencilState depthDuringDraw = null;
        RasterizerState rasterDuringDraw = null;
        int drawCalls = 0;
        harness.Device.TestDrawCallback = (_, _) =>
        {
            drawCalls++;
            depthDuringDraw = harness.Binder.LastDepthStencilState;
            rasterDuringDraw = harness.Binder.LastRasterizerState;
        };

        var nodeInfos = new[] { new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0b0110 } }; // DisableZBufferWrite | DisableBackFaceCulling
        var jsp = CreateStub<AssetJSP>();
        jsp.assetID = 0x7001u;
        jsp.assetType = AssetType.JSP;
        var adapter = new JspRenderAdapter(jsp, renderer.GpuResources);
        var nodes = new List<SharpRenderer.JspRenderNode> { new(jsp, 0, nodeInfos, 0, adapter, model) };

        renderer.DrawJspSortPass(nodes, secondPass: false);

        Assert.Equal(1, drawCalls);
        Assert.Same(harness.ReadOnlyDepth, depthDuringDraw);
        Assert.Same(harness.RasterNone, rasterDuringDraw);

        Assert.Same(harness.DefaultDepth, harness.Binder.LastDepthStencilState);
        Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
        Assert.Same(harness.RasterBack, harness.Binder.LastRasterizerState);
        Assert.Same(harness.RasterBack, harness.Device.CurrentRasterState);

        var slot1Resources = harness.Binder.PixelShaderResources.Where(r => r.Slot == 1).ToList();
        Assert.Equal(2, slot1Resources.Count);
        Assert.Same(lightmapTex, slot1Resources[0].Resource);
        Assert.Null(slot1Resources[1].Resource);
    }

    [Fact]
    public void DrawJspSortPass_RestoresDefaultDepthAndCullOnExceptionExit()
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;
        var (model, lightmapTex) = CreateMutatingJspModel();

        harness.Device.TestDrawCallback = (_, _) => throw new InvalidOperationException("Simulated JSP draw failure");

        var nodeInfos = new[] { new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0b0110 } }; // DisableZBufferWrite | DisableBackFaceCulling
        var jsp = CreateStub<AssetJSP>();
        jsp.assetID = 0x7002u;
        jsp.assetType = AssetType.JSP;
        var adapter = new JspRenderAdapter(jsp, renderer.GpuResources);
        var nodes = new List<SharpRenderer.JspRenderNode> { new(jsp, 0, nodeInfos, 0, adapter, model) };

        Assert.Throws<InvalidOperationException>((Action)(() =>
            renderer.DrawJspSortPass(nodes, secondPass: false)));

        Assert.Same(harness.DefaultDepth, harness.Binder.LastDepthStencilState);
        Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
        Assert.Same(harness.RasterBack, harness.Binder.LastRasterizerState);
        Assert.Same(harness.RasterBack, harness.Device.CurrentRasterState);

        var slot1Resources = harness.Binder.PixelShaderResources.Where(r => r.Slot == 1).ToList();
        Assert.Equal(2, slot1Resources.Count);
        Assert.Same(lightmapTex, slot1Resources[0].Resource);
        Assert.Null(slot1Resources[1].Resource);
    }

    [Fact]
    public void DrawJspSortPass_SkipsTeardownWhenNoNodesMatchPass()
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;
        var (model, _) = CreateMutatingJspModel();

        var nodeInfos = new[] { new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0b0110 } };
        var jsp = CreateStub<AssetJSP>();
        jsp.assetID = 0x7003u;
        jsp.assetType = AssetType.JSP;
        var adapter = new JspRenderAdapter(jsp, renderer.GpuResources);
        var nodes = new List<SharpRenderer.JspRenderNode> { new(jsp, 0, nodeInfos, 0, adapter, model) };

        // secondPass: true requires sortOrder >= 2, so passStarted remains false.
        renderer.DrawJspSortPass(nodes, secondPass: true);

        Assert.Empty(harness.Binder.DepthStencilStates);
        Assert.Empty(harness.Binder.RasterizerStates);
        Assert.Empty(harness.Binder.BlendStates);
        Assert.Empty(harness.Binder.PixelShaderResources);
    }

    [Fact]
    public void RenderJsp_RestoresDefaultDepthAndCullOnNormalExit()
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;
        var (model, lightmapTex) = CreateMutatingJspModel();

        DepthStencilState depthDuringDraw = null;
        RasterizerState rasterDuringDraw = null;
        int drawCalls = 0;
        harness.Device.TestDrawCallback = (_, _) =>
        {
            drawCalls++;
            depthDuringDraw = harness.Binder.LastDepthStencilState;
            rasterDuringDraw = harness.Binder.LastRasterizerState;
        };

        var nodeInfos = new[] { new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0b0110 } }; // DisableZBufferWrite | DisableBackFaceCulling

        model.RenderJsp(renderer, Matrix.Identity, isSelected: true, atomicFlags: null, nodeinfos: nodeInfos);

        Assert.Equal(1, drawCalls);
        Assert.Same(harness.ReadOnlyDepth, depthDuringDraw);
        Assert.Same(harness.RasterNone, rasterDuringDraw);

        Assert.Same(harness.DefaultDepth, harness.Binder.LastDepthStencilState);
        Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
        Assert.Same(harness.RasterBack, harness.Binder.LastRasterizerState);
        Assert.Same(harness.RasterBack, harness.Device.CurrentRasterState);

        var slot1Resources = harness.Binder.PixelShaderResources.Where(r => r.Slot == 1).ToList();
        Assert.Equal(2, slot1Resources.Count);
        Assert.Same(lightmapTex, slot1Resources[0].Resource);
        Assert.Null(slot1Resources[1].Resource);
    }

    [Fact]
    public void RenderJsp_RestoresDefaultDepthAndCullOnExceptionExit()
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;
        var (model, lightmapTex) = CreateMutatingJspModel();

        harness.Device.TestDrawCallback = (_, _) => throw new InvalidOperationException("Simulated RenderJsp failure");

        var nodeInfos = new[] { new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0b0110 } }; // DisableZBufferWrite | DisableBackFaceCulling

        Assert.Throws<InvalidOperationException>((Action)(() =>
            model.RenderJsp(renderer, Matrix.Identity, isSelected: true, atomicFlags: null, nodeinfos: nodeInfos)));

        Assert.Same(harness.DefaultDepth, harness.Binder.LastDepthStencilState);
        Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
        Assert.Same(harness.RasterBack, harness.Binder.LastRasterizerState);
        Assert.Same(harness.RasterBack, harness.Device.CurrentRasterState);

        var slot1Resources = harness.Binder.PixelShaderResources.Where(r => r.Slot == 1).ToList();
        Assert.Equal(2, slot1Resources.Count);
        Assert.Same(lightmapTex, slot1Resources[0].Resource);
        Assert.Null(slot1Resources[1].Resource);
    }
}
