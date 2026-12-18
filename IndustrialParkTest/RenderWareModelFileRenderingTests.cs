using IndustrialPark;
using IndustrialPark.Assets;
using IndustrialPark.RenderData;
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
using Buffer11 = SharpDX.Direct3D11.Buffer;
using DxTextureAddressMode = SharpDX.Direct3D11.TextureAddressMode;

namespace IndustrialParkTest;

public class RenderWareModelFileRenderingTests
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

    private sealed record TestDeviceContext(
        SharpDevice Device,
        RecordingPipelineStateBinder Binder,
        BlendState DefaultBlend,
        BlendState AlphaBlend,
        DepthStencilState DefaultDepth,
        DepthStencilState ReadOnlyDepth,
        RasterizerState RasterBack,
        RasterizerState RasterFront,
        RasterizerState RasterNone,
        SamplerState SamplerWrap);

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

    private static SharpMesh CreateStubMesh(List<SharpSubSet> subsets)
    {
        var mesh = CreateStub<SharpMesh>();
        SetAutoProperty(mesh, nameof(SharpMesh.SubSets), subsets);
        SetField(mesh, "VertexBuffer", CreateStub<Buffer11>());
        SetField<Buffer11>(mesh, "IndexBuffer", null);
        SetField(mesh, "VertexSize", 48);
        SetField(mesh, "primitiveTopology", PrimitiveTopology.TriangleList);
        return mesh;
    }

    private static TestDeviceContext CreateTestDevice()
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
            blendStateFactory: (_, _) => CreateStub<BlendState>());

        var rasterBack = CreateStub<RasterizerState>();
        var rasterFront = CreateStub<RasterizerState>();
        var rasterNone = CreateStub<RasterizerState>();
        var samplerWrap = CreateStub<SamplerState>();
        var wrapSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Wrap, DxTextureAddressMode.Wrap);

        device.RegisterCachedRasterState(CullMode.Back, FillMode.Solid, true, rasterBack);
        device.RegisterCachedRasterState(CullMode.Front, FillMode.Solid, true, rasterFront);
        device.RegisterCachedRasterState(CullMode.None, FillMode.Solid, true, rasterNone);
        device.RegisterCachedSamplerState(wrapSettings, false, 1, samplerWrap);

        return new TestDeviceContext(
            device,
            binder,
            defaultBlend,
            alphaBlend,
            defaultDepth,
            readOnlyDepth,
            rasterBack,
            rasterFront,
            rasterNone,
            samplerWrap);
    }

    private static SharpRenderer CreateJspTestRenderer(TestDeviceContext ctx)
    {
        var renderer = new SharpRenderer
        {
            device = ctx.Device,
            viewProjection = Matrix.Identity,
            frameBuffer = new ConstantBuffer<FrameRenderData>(CreateStub<Buffer11>()),
            jspObjectBuffer = new ConstantBuffer<JspObjectRenderData>(CreateStub<Buffer11>()),
            jspSubsetBuffer = new ConstantBuffer<JspSubsetRenderData>(CreateStub<Buffer11>()),
            jspShader = CreateStubShader(ctx.Device),
            jspDualShader = CreateStubShader(ctx.Device),
        };
        renderer._shaderPipeline.JspObjectUploadOverride = _ => { };
        renderer._shaderPipeline.JspSubsetUploadOverride = _ => { };
        return renderer;
    }

    private static SharpRenderer CreatePiptTestRenderer(TestDeviceContext ctx)
    {
        var renderer = new SharpRenderer
        {
            device = ctx.Device,
            viewProjection = Matrix.Identity,
            frameBuffer = new ConstantBuffer<FrameRenderData>(CreateStub<Buffer11>()),
            fogLightObjectBuffer = new ConstantBuffer<FogLightObjectRenderData>(CreateStub<Buffer11>()),
            fogLightSubsetBuffer = new ConstantBuffer<FogLightSubsetRenderData>(CreateStub<Buffer11>()),
            fogLightShader = CreateStubShader(ctx.Device),
            fogLightDualShader = CreateStubShader(ctx.Device),
        };
        renderer._shaderPipeline.FogLightObjectUploadOverride = _ => { };
        renderer._shaderPipeline.FogLightSubsetUploadOverride = _ => { };
        return renderer;
    }

    private static (RenderWareModelFile Model, ShaderResourceView LightmapTex) CreateLightmapJspModel()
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

    private static RenderWareModelFile CreateSingleSubsetModel()
    {
        var wrapSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Wrap, DxTextureAddressMode.Wrap);
        var diffuseTex = CreateStub<ShaderResourceView>();
        diffuseTex.Tag = wrapSettings;

        var mesh = CreateStubMesh([new SharpSubSet(0, 3, diffuseTex, Vector4.One, "diff0")]);
        var model = new RenderWareModelFile(null, Array.Empty<RenderWareFile.RWSection>());
        model.AddToMeshList(mesh);
        return model;
    }

    [Fact]
    public void RenderJsp_UnbindsPixelShaderSlot1_OnNormalCompletion()
    {
        var ctx = CreateTestDevice();
        var renderer = CreateJspTestRenderer(ctx);
        var (model, lightmapTex) = CreateLightmapJspModel();

        int drawCount = 0;
        ctx.Device.TestDrawCallback = (_, _) => drawCount++;

        model.RenderJsp(renderer, Matrix.Identity, isSelected: true, atomicFlags: null, nodeinfos: null);

        Assert.Equal(1, drawCount);
        var slot1Resources = ctx.Binder.PixelShaderResources.Where(r => r.Slot == 1).ToList();
        Assert.Equal(2, slot1Resources.Count);
        Assert.Same(lightmapTex, slot1Resources[0].Resource);
        Assert.Null(slot1Resources[1].Resource);
    }

    [Fact]
    public void RenderJsp_UnbindsPixelShaderSlot1_OnExceptionExit()
    {
        var ctx = CreateTestDevice();
        var renderer = CreateJspTestRenderer(ctx);
        var (model, lightmapTex) = CreateLightmapJspModel();

        ctx.Device.TestDrawCallback = (_, _) => throw new InvalidOperationException("Simulated draw failure");

        Assert.Throws<InvalidOperationException>((Action)(() =>
            model.RenderJsp(renderer, Matrix.Identity, isSelected: true, atomicFlags: null, nodeinfos: null)));

        var slot1Resources = ctx.Binder.PixelShaderResources.Where(r => r.Slot == 1).ToList();
        Assert.Equal(2, slot1Resources.Count);
        Assert.Same(lightmapTex, slot1Resources[0].Resource);
        Assert.Null(slot1Resources[1].Resource);
    }

    [Fact]
    public void DrawJspSortPass_UnbindsPixelShaderSlot1_OnExceptionExit()
    {
        var ctx = CreateTestDevice();
        var renderer = CreateJspTestRenderer(ctx);
        var (model, lightmapTex) = CreateLightmapJspModel();

        ctx.Device.TestDrawCallback = (_, _) => throw new InvalidOperationException("Simulated sorted JSP draw failure");

        var nodeInfos = new[] { new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0 } };
        var jsp = CreateStub<AssetJSP>();
        jsp.assetID = 0x6001u;
        jsp.assetType = AssetType.JSP;
        var adapter = new JspRenderAdapter(jsp, renderer.GpuResources);
        var nodes = new List<SharpRenderer.JspRenderNode>
        {
            new(jsp, 0, nodeInfos, 0, adapter, model)
        };

        Assert.Throws<InvalidOperationException>((Action)(() =>
            renderer.DrawJspSortPass(nodes, secondPass: false)));

        var slot1Resources = ctx.Binder.PixelShaderResources.Where(r => r.Slot == 1).ToList();
        Assert.Equal(2, slot1Resources.Count);
        Assert.Same(lightmapTex, slot1Resources[0].Resource);
        Assert.Null(slot1Resources[1].Resource);
    }

    [Fact]
    public void RenderPipt_StandardEntry_ExecutesSinglePassWithExpectedStates()
    {
        var ctx = CreateTestDevice();
        var renderer = CreatePiptTestRenderer(ctx);
        var model = CreateSingleSubsetModel();

        var pipe = new PipeInfoBFBB(GameVersion.BFBB)
        {
            CullMode = PiptCullMode.Back,
            ZWriteMode = ZWriteMode.Enabled
        };
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = pipe };

        var draws = new List<(RasterizerState Raster, DepthStencilState Depth)>();
        ctx.Device.TestDrawCallback = (_, _) =>
            draws.Add((ctx.Device.CurrentRasterState, ctx.Device.CurrentDepthState));

        model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries);

        Assert.Single(draws);
        Assert.Same(ctx.RasterBack, draws[0].Raster);
        Assert.Same(ctx.DefaultDepth, draws[0].Depth);
        Assert.DoesNotContain(ctx.RasterFront, ctx.Binder.RasterizerStates);
        Assert.DoesNotContain(ctx.ReadOnlyDepth, ctx.Binder.DepthStencilStates);
    }

    [Fact]
    public void RenderPipt_BackThenFront_ExecutesTwoPassesWithReverseCull()
    {
        var ctx = CreateTestDevice();
        var renderer = CreatePiptTestRenderer(ctx);
        var model = CreateSingleSubsetModel();

        var pipe = new PipeInfoBFBB(GameVersion.BFBB)
        {
            CullMode = PiptCullMode.BackThenFront,
            ZWriteMode = ZWriteMode.Enabled
        };
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = pipe };

        var draws = new List<(RasterizerState Raster, DepthStencilState Depth)>();
        ctx.Device.TestDrawCallback = (_, _) =>
            draws.Add((ctx.Device.CurrentRasterState, ctx.Device.CurrentDepthState));

        model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries);

        Assert.Equal(2, draws.Count);
        Assert.Same(ctx.RasterBack, draws[0].Raster);
        Assert.Same(ctx.DefaultDepth, draws[0].Depth);
        Assert.Same(ctx.RasterFront, draws[1].Raster);
        Assert.Same(ctx.DefaultDepth, draws[1].Depth);

        Assert.Equal(2, ctx.Binder.RasterizerStates.Count);
        Assert.Same(ctx.RasterBack, ctx.Binder.RasterizerStates[0]);
        Assert.Same(ctx.RasterFront, ctx.Binder.RasterizerStates[1]);
    }

    [Fact]
    public void RenderPipt_ZFirst_ExecutesTwoPassesAndRestoresDefaultDepth()
    {
        var ctx = CreateTestDevice();
        var renderer = CreatePiptTestRenderer(ctx);
        var model = CreateSingleSubsetModel();

        var pipe = new PipeInfoBFBB(GameVersion.BFBB)
        {
            CullMode = PiptCullMode.None,
            ZWriteMode = ZWriteMode.ZFirst
        };
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = pipe };

        var draws = new List<(RasterizerState Raster, DepthStencilState Depth)>();
        ctx.Device.TestDrawCallback = (_, _) =>
            draws.Add((ctx.Device.CurrentRasterState, ctx.Device.CurrentDepthState));

        model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries);

        Assert.Equal(2, draws.Count);
        Assert.Same(ctx.RasterNone, draws[0].Raster);
        Assert.Same(ctx.ReadOnlyDepth, draws[0].Depth);
        Assert.Same(ctx.RasterNone, draws[1].Raster);
        Assert.Same(ctx.DefaultDepth, draws[1].Depth);

        Assert.Equal(2, ctx.Binder.DepthStencilStates.Count);
        Assert.Same(ctx.ReadOnlyDepth, ctx.Binder.DepthStencilStates[0]);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[1]);
    }

    [Fact]
    public void RenderPipt_BackThenFrontAndZFirst_ExecutesTwoPassesWithBothTransitions()
    {
        var ctx = CreateTestDevice();
        var renderer = CreatePiptTestRenderer(ctx);
        var model = CreateSingleSubsetModel();

        var pipe = new PipeInfoBFBB(GameVersion.BFBB)
        {
            CullMode = PiptCullMode.BackThenFront,
            ZWriteMode = ZWriteMode.ZFirst
        };
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = pipe };

        var draws = new List<(RasterizerState Raster, DepthStencilState Depth)>();
        ctx.Device.TestDrawCallback = (_, _) =>
            draws.Add((ctx.Device.CurrentRasterState, ctx.Device.CurrentDepthState));

        model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries);

        Assert.Equal(2, draws.Count);
        Assert.Same(ctx.RasterBack, draws[0].Raster);
        Assert.Same(ctx.ReadOnlyDepth, draws[0].Depth);
        Assert.Same(ctx.RasterFront, draws[1].Raster);
        Assert.Same(ctx.DefaultDepth, draws[1].Depth);

        Assert.Equal(2, ctx.Binder.RasterizerStates.Count);
        Assert.Same(ctx.RasterBack, ctx.Binder.RasterizerStates[0]);
        Assert.Same(ctx.RasterFront, ctx.Binder.RasterizerStates[1]);
        Assert.Equal(2, ctx.Binder.DepthStencilStates.Count);
        Assert.Same(ctx.ReadOnlyDepth, ctx.Binder.DepthStencilStates[0]);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[1]);
    }
}
