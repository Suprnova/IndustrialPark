using IndustrialPark;
using IndustrialPark.Assets;
using IndustrialPark.Rendering.RenderData;
using RenderWareFile.Sections;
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
using PiptBlendFactorType = IndustrialPark.Assets.BlendFactorType;
using RwBlendFactorType = RenderWareFile.Sections.BlendFactorType;

namespace IndustrialParkTest.Rendering;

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
        BlendState DefaultMaskBlend,
        BlendState AlphaBlend,
        DepthStencilState DefaultDepth,
        DepthStencilState NoDepth,
        DepthStencilState ReadOnlyDepth,
        DepthStencilState DualPassDepth,
        RasterizerState RasterBack,
        RasterizerState RasterFront,
        RasterizerState RasterNone,
        SamplerState SamplerWrap,
        Dictionary<BlendState, (BlendStateDescription Description, bool SelectionMaskMode)> BlendDescriptions);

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

        var blendDescriptions = new Dictionary<BlendState, (BlendStateDescription Description, bool SelectionMaskMode)>();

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
            blendStateFactory: (description, selectionMaskMode) =>
            {
                var state = CreateStub<BlendState>();
                blendDescriptions[state] = (description, selectionMaskMode);
                return state;
            });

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
            defaultMaskBlend,
            alphaBlend,
            defaultDepth,
            noDepth,
            readOnlyDepth,
            dualPassDepth,
            rasterBack,
            rasterFront,
            rasterNone,
            samplerWrap,
            blendDescriptions);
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

    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 0.3f)]
    public void RenderJsp_OfAnInvisiblePart_DrawsItSeeThroughWithoutWritingDepth(bool isInvisible, float expectedAlpha)
    {
        var ctx = CreateTestDevice();
        var renderer = CreateJspTestRenderer(ctx);
        var model = CreateSingleSubsetModel();
        var uploads = new List<JspSubsetRenderData>();
        renderer._shaderPipeline.JspSubsetUploadOverride = uploads.Add;
        DepthStencilState depth = null;
        ctx.Device.TestDrawCallback = (_, _) => depth = ctx.Device.CurrentDepthState;
        ctx.Device.DisableDepthBufferWrite();
        var readOnlyDepth = ctx.Device.CurrentDepthState;

        model.RenderJsp(renderer, Matrix.Identity, isSelected: false, atomicFlags: [isInvisible], nodeinfos: null, atomicIndex: 0);

        Assert.Equal(expectedAlpha, Assert.Single(uploads).MaterialColor.W);
        Assert.Equal(isInvisible, ReferenceEquals(readOnlyDepth, depth));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(null, 2)]
    public void DrawJspSortPass_DrawsTheNodesOfThePass(bool? secondPass, int expectedDraws)
    {
        var ctx = CreateTestDevice();
        var renderer = CreateJspTestRenderer(ctx);
        var model = CreateSingleSubsetModel();
        model.AddToMeshList(CreateSingleSubsetModel().meshList[0]);
        var nodeInfos = new[] { new xJSPNodeInfo { sortOrder = 0 }, new xJSPNodeInfo { sortOrder = 2 } };
        var jsp = CreateStub<AssetJSP>();
        var adapter = new JspRenderAdapter(jsp, renderer.GpuResources);
        int draws = 0;
        ctx.Device.TestDrawCallback = (_, _) => draws++;

        renderer.DrawJspSortPass([new(jsp, 0, nodeInfos, 0, adapter, model), new(jsp, 1, nodeInfos, 1, adapter, model)], secondPass);

        Assert.Equal(expectedDraws, draws);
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

    [Theory]
    [InlineData(ZWriteMode.Enabled)]
    [InlineData(ZWriteMode.Disabled)]
    [InlineData(ZWriteMode.ZFirst)]
    public void DrawSkyDomes_WhateverTheModelsZWriteMode_IgnoresDepthOnlyForTheDome(ZWriteMode zWriteMode)
    {
        var ctx = CreateTestDevice();
        var renderer = CreatePiptTestRenderer(ctx);
        var model = CreateSingleSubsetModel();
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = new PipeInfoMovie(GameVersion.TSSM) { ZWriteMode = zWriteMode } };
        var dome = new SkyDomeAdapter(() =>
            model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries));

        ctx.Device.TestDrawCallback = (_, _) => { };

        renderer.DrawSkyDomes([dome]);

        Assert.Equal([ctx.NoDepth, ctx.DefaultDepth], ctx.Binder.DepthStencilStates);
    }

    [Theory]
    [InlineData(null, 3)]
    [InlineData(DrawPasses.Opaque, 1)]
    [InlineData(24, 1)]
    [InlineData(26, 1)]
    [InlineData(28, 0)]
    public void RenderPipt_WhileDrawingOnePass_DrawsOnlyTheAtomicsInIt(int? pass, int expectedDraws)
    {
        var ctx = CreateTestDevice();
        var renderer = CreatePiptTestRenderer(ctx);
        var model = CreateSingleSubsetModel();
        model.AddToMeshList(CreateSingleSubsetModel().meshList[0]);
        model.AddToMeshList(CreateSingleSubsetModel().meshList[0]);
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = MakeBlended(PIPTLayerType.PREFX), [1u] = MakeBlended(PIPTLayerType.POSTFX) };
        int draws = 0;
        ctx.Device.TestDrawCallback = (_, _) => draws++;
        var adapter = new SkyDomeAdapter(() =>
            model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries));

        renderer.DrawInPass(adapter, pass);

        Assert.Equal(expectedDraws, draws);

        static PipeInfoMovie MakeBlended(PIPTLayerType layer) =>
            new(GameVersion.TSSM) { SourceBlend = PiptBlendFactorType.SourceAlpha, Layer = layer };
    }

    private sealed class SkyDomeAdapter(Action draw) : AssetRenderAdapterBase
    {
        public override uint AssetID => 0x1234;
        public override object TargetAsset => null;
        public override bool IsSelected => false;
        public override int? SkyDomeOrder => 0;
        public override void CalculateTransformation(SharpRenderer renderer) { }
        public override bool ShouldDraw(SharpRenderer renderer) => true;
        public override void Draw(SharpRenderer renderer) => draw();
        public override float GetDistanceFrom(Vector3 position) => 0f;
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
        Assert.Same(ctx.RasterFront, draws[0].Raster);
        Assert.Same(ctx.DefaultDepth, draws[0].Depth);
        Assert.Same(ctx.RasterBack, draws[1].Raster);
        Assert.Same(ctx.DefaultDepth, draws[1].Depth);

        Assert.Equal(2, ctx.Binder.RasterizerStates.Count);
        Assert.Same(ctx.RasterFront, ctx.Binder.RasterizerStates[0]);
        Assert.Same(ctx.RasterBack, ctx.Binder.RasterizerStates[1]);
        Assert.Same(ctx.RasterBack, ctx.Device.CurrentRasterState);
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
            ZWriteMode = ZWriteMode.ZFirst,
            SourceBlend = PiptBlendFactorType.SourceAlpha,
            DestinationBlend = PiptBlendFactorType.InverseSourceAlpha
        };
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = pipe };

        var draws = new List<(RasterizerState Raster, DepthStencilState Depth, BlendState Blend)>();
        ctx.Device.TestDrawCallback = (_, _) =>
            draws.Add((ctx.Device.CurrentRasterState, ctx.Device.CurrentDepthState, ctx.Device.CurrentBlendState));

        model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries);

        Assert.Equal(2, draws.Count);

        // Pass 0: depth-only prepass
        Assert.Same(ctx.RasterNone, draws[0].Raster);
        Assert.Same(ctx.DefaultDepth, draws[0].Depth);
        Assert.True(ctx.BlendDescriptions.TryGetValue(draws[0].Blend, out var prepassBlend));
        Assert.Equal((ColorWriteMaskFlags)0, prepassBlend.Description.RenderTarget[0].RenderTargetWriteMask);
        Assert.False(prepassBlend.SelectionMaskMode);

        // Pass 1: color pass with read-only LessEqual depth test and PIPT blend
        Assert.Same(ctx.RasterNone, draws[1].Raster);
        Assert.Same(ctx.DualPassDepth, draws[1].Depth);
        Assert.True(ctx.BlendDescriptions.TryGetValue(draws[1].Blend, out var colorBlend));
        Assert.Equal(ColorWriteMaskFlags.All, colorBlend.Description.RenderTarget[0].RenderTargetWriteMask);
        Assert.True(colorBlend.Description.RenderTarget[0].IsBlendEnabled);
        Assert.Equal(BlendOption.SourceAlpha, colorBlend.Description.RenderTarget[0].SourceBlend);
        Assert.Equal(BlendOption.InverseSourceAlpha, colorBlend.Description.RenderTarget[0].DestinationBlend);

        Assert.Equal(3, ctx.Binder.DepthStencilStates.Count);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[0]);
        Assert.Same(ctx.DualPassDepth, ctx.Binder.DepthStencilStates[1]);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[2]);

        Assert.Same(ctx.DefaultBlend, ctx.Device.CurrentBlendState);
        Assert.Same(ctx.DefaultDepth, ctx.Device.CurrentDepthState);
        Assert.Same(ctx.RasterBack, ctx.Device.CurrentRasterState);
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
            ZWriteMode = ZWriteMode.ZFirst,
            SourceBlend = PiptBlendFactorType.SourceAlpha,
            DestinationBlend = PiptBlendFactorType.InverseSourceAlpha
        };
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = pipe };

        var draws = new List<(RasterizerState Raster, DepthStencilState Depth, BlendState Blend)>();
        ctx.Device.TestDrawCallback = (_, _) =>
            draws.Add((ctx.Device.CurrentRasterState, ctx.Device.CurrentDepthState, ctx.Device.CurrentBlendState));

        model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries);

        Assert.Equal(4, draws.Count);

        // Cull pass 0 (Back faces): depth prepass then color pass
        Assert.Same(ctx.RasterFront, draws[0].Raster);
        Assert.Same(ctx.DefaultDepth, draws[0].Depth);
        Assert.Equal((ColorWriteMaskFlags)0, ctx.BlendDescriptions[draws[0].Blend].Description.RenderTarget[0].RenderTargetWriteMask);

        Assert.Same(ctx.RasterFront, draws[1].Raster);
        Assert.Same(ctx.DualPassDepth, draws[1].Depth);
        Assert.Equal(ColorWriteMaskFlags.All, ctx.BlendDescriptions[draws[1].Blend].Description.RenderTarget[0].RenderTargetWriteMask);

        // Cull pass 1 (Front faces): depth prepass then color pass
        Assert.Same(ctx.RasterBack, draws[2].Raster);
        Assert.Same(ctx.DefaultDepth, draws[2].Depth);
        Assert.Same(draws[0].Blend, draws[2].Blend);

        Assert.Same(ctx.RasterBack, draws[3].Raster);
        Assert.Same(ctx.DualPassDepth, draws[3].Depth);
        Assert.Same(draws[1].Blend, draws[3].Blend);

        Assert.Equal(2, ctx.Binder.RasterizerStates.Count);
        Assert.Same(ctx.RasterFront, ctx.Binder.RasterizerStates[0]);
        Assert.Same(ctx.RasterBack, ctx.Binder.RasterizerStates[1]);

        Assert.Equal(5, ctx.Binder.DepthStencilStates.Count);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[0]);
        Assert.Same(ctx.DualPassDepth, ctx.Binder.DepthStencilStates[1]);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[2]);
        Assert.Same(ctx.DualPassDepth, ctx.Binder.DepthStencilStates[3]);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[4]);

        Assert.Same(ctx.DefaultBlend, ctx.Device.CurrentBlendState);
        Assert.Same(ctx.DefaultDepth, ctx.Device.CurrentDepthState);
        Assert.Same(ctx.RasterBack, ctx.Device.CurrentRasterState);
    }

    [Fact]
    public void RenderPipt_ZFirst_SkipsDualTexturePassDuringDepthPrepassAndUploadsAlphaDiscard()
    {
        var ctx = CreateTestDevice();
        var renderer = CreatePiptTestRenderer(ctx);

        var wrapSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Wrap, DxTextureAddressMode.Wrap);
        var diffuseTex = CreateStub<ShaderResourceView>();
        diffuseTex.Tag = wrapSettings;
        var dualTex = CreateStub<ShaderResourceView>();
        dualTex.Tag = wrapSettings;
        var dualEffect = new MaterialEffectDualTextures
        {
            SourceBlendMode = RwBlendFactorType.SourceAlpha,
            DestBlendMode = RwBlendFactorType.InverseSourceAlpha
        };

        var mesh = CreateStubMesh(
        [
            new SharpSubSet(0, 3, diffuseTex, Vector4.One, "diff0")
            {
                DualTextureEffect = dualEffect,
                DualTextureMap = dualTex
            }
        ]);
        var model = new RenderWareModelFile(null, Array.Empty<RenderWareFile.RWSection>());
        model.AddToMeshList(mesh);

        var uploadedSubsets = new List<FogLightSubsetRenderData>();
        renderer._shaderPipeline.FogLightSubsetUploadOverride = data => uploadedSubsets.Add(data);

        var pipe = new PipeInfoBFBB(GameVersion.BFBB)
        {
            CullMode = PiptCullMode.Back,
            ZWriteMode = ZWriteMode.ZFirst,
            AlphaDiscard = 128
        };
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = pipe };

        var draws = new List<(DepthStencilState Depth, BlendState Blend, PixelShader PixelShader, int UploadCountAtDraw)>();
        ctx.Device.TestDrawCallback = (_, _) =>
            draws.Add((ctx.Device.CurrentDepthState, ctx.Device.CurrentBlendState, ctx.Binder.PixelShaders[^1], uploadedSubsets.Count));

        model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries);

        // Expect 3 draws: depth prepass (base shader), color pass (base shader), dual-texture pass (dual shader)
        Assert.Equal(3, draws.Count);
        Assert.Same(ctx.DefaultDepth, draws[0].Depth);
        Assert.Equal((ColorWriteMaskFlags)0, ctx.BlendDescriptions[draws[0].Blend].Description.RenderTarget[0].RenderTargetWriteMask);
        Assert.Same(renderer.fogLightShader.PixelShader, draws[0].PixelShader);
        Assert.Equal(1, draws[0].UploadCountAtDraw);

        Assert.Same(ctx.DualPassDepth, draws[1].Depth);
        Assert.Same(ctx.DefaultBlend, draws[1].Blend);
        Assert.Same(renderer.fogLightShader.PixelShader, draws[1].PixelShader);

        Assert.Same(ctx.DualPassDepth, draws[2].Depth);
        Assert.Same(renderer.fogLightDualShader.PixelShader, draws[2].PixelShader);

        // AlphaDiscard must be uploaded before the depth prepass draw (deduplicated on identical color pass)
        var uploaded = Assert.Single(uploadedSubsets);
        Assert.Equal(128 / 255f, uploaded.AlphaDiscard, precision: 5);
    }

    [Theory]
    [InlineData((byte)0, 0f)]
    [InlineData((byte)128, 128 / 255f)]
    [InlineData((byte)255, 1f)]
    public void RenderPipt_UploadsExpectedAlphaDiscard_ForNonZFirstAndDualTextureDraws(byte alphaDiscardByte, float expectedAlphaDiscard)
    {
        var ctx = CreateTestDevice();
        var renderer = CreatePiptTestRenderer(ctx);

        var wrapSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Wrap, DxTextureAddressMode.Wrap);
        var diffuseTex = CreateStub<ShaderResourceView>();
        diffuseTex.Tag = wrapSettings;
        var dualTex = CreateStub<ShaderResourceView>();
        dualTex.Tag = wrapSettings;
        var dualEffect = new MaterialEffectDualTextures
        {
            SourceBlendMode = RwBlendFactorType.SourceAlpha,
            DestBlendMode = RwBlendFactorType.InverseSourceAlpha
        };

        var mesh = CreateStubMesh(
        [
            new SharpSubSet(0, 3, diffuseTex, Vector4.One, "diff0")
            {
                DualTextureEffect = dualEffect,
                DualTextureMap = dualTex
            }
        ]);
        var model = new RenderWareModelFile(null, Array.Empty<RenderWareFile.RWSection>());
        model.AddToMeshList(mesh);

        var uploadedSubsets = new List<FogLightSubsetRenderData>();
        renderer._shaderPipeline.FogLightSubsetUploadOverride = data => uploadedSubsets.Add(data);

        var pipe = new PipeInfoBFBB(GameVersion.BFBB)
        {
            CullMode = PiptCullMode.Back,
            ZWriteMode = ZWriteMode.Enabled,
            AlphaDiscard = alphaDiscardByte
        };
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = pipe };

        var draws = new List<(PixelShader PixelShader, int UploadCountAtDraw)>();
        ctx.Device.TestDrawCallback = (_, _) =>
            draws.Add((ctx.Binder.PixelShaders[^1], uploadedSubsets.Count));

        model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries);

        // Expect 2 draws: base pass (fogLightShader) and dual-texture pass (fogLightDualShader)
        Assert.Equal(2, draws.Count);
        Assert.Same(renderer.fogLightShader.PixelShader, draws[0].PixelShader);
        Assert.Equal(1, draws[0].UploadCountAtDraw);
        Assert.Same(renderer.fogLightDualShader.PixelShader, draws[1].PixelShader);
        Assert.Equal(1, draws[1].UploadCountAtDraw);

        Assert.Contains(ctx.Binder.PixelConstantBuffers, cb => cb.Slot == 2 && ReferenceEquals(cb.Buffer, renderer.fogLightSubsetBuffer.Buffer));

        var uploaded = Assert.Single(uploadedSubsets);
        Assert.Equal(expectedAlphaDiscard, uploaded.AlphaDiscard, precision: 5);
    }

    [Fact]
    public void RenderPipt_ZFirst_SelectionMaskMode_KeepsColorWriteMaskNoneDuringDepthPrepass()
    {
        var ctx = CreateTestDevice();
        ctx.Device.SelectionMaskMode = true;
        var renderer = CreatePiptTestRenderer(ctx);
        var model = CreateSingleSubsetModel();

        var pipe = new PipeInfoBFBB(GameVersion.BFBB)
        {
            CullMode = PiptCullMode.None,
            ZWriteMode = ZWriteMode.ZFirst,
            SourceBlend = PiptBlendFactorType.SourceAlpha,
            DestinationBlend = PiptBlendFactorType.InverseSourceAlpha
        };
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = pipe };

        var draws = new List<(DepthStencilState Depth, BlendState Blend)>();
        ctx.Device.TestDrawCallback = (_, _) =>
            draws.Add((ctx.Device.CurrentDepthState, ctx.Device.CurrentBlendState));

        model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries);

        Assert.Equal(2, draws.Count);

        // Depth prepass must still have zero color write mask and selectionMaskMode == false
        var prepassBlend = ctx.BlendDescriptions[draws[0].Blend];
        Assert.Same(ctx.DefaultDepth, draws[0].Depth);
        Assert.Equal((ColorWriteMaskFlags)0, prepassBlend.Description.RenderTarget[0].RenderTargetWriteMask);
        Assert.False(prepassBlend.SelectionMaskMode);

        // Color pass uses selectionMaskMode == true with full write mask
        var colorBlend = ctx.BlendDescriptions[draws[1].Blend];
        Assert.Same(ctx.DualPassDepth, draws[1].Depth);
        Assert.Equal(ColorWriteMaskFlags.All, colorBlend.Description.RenderTarget[0].RenderTargetWriteMask);
        Assert.True(colorBlend.SelectionMaskMode);

        // Restored default blend respects SelectionMaskMode
        Assert.Same(ctx.DefaultMaskBlend, ctx.Device.CurrentBlendState);
        Assert.Same(ctx.DefaultMaskBlend, ctx.Binder.BlendStates[^1]);
        Assert.Same(ctx.DefaultDepth, ctx.Device.CurrentDepthState);
        Assert.Same(ctx.RasterBack, ctx.Device.CurrentRasterState);
    }

    [Fact]
    public void RenderPipt_RestoresDefaultStates_OnNormalCompletion()
    {
        var ctx = CreateTestDevice();
        var renderer = CreatePiptTestRenderer(ctx);
        var model = CreateSingleSubsetModel();

        var pipe = new PipeInfoBFBB(GameVersion.BFBB)
        {
            CullMode = PiptCullMode.None,
            ZWriteMode = ZWriteMode.Disabled,
            SourceBlend = PiptBlendFactorType.SourceAlpha,
            DestinationBlend = PiptBlendFactorType.InverseSourceAlpha
        };
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = pipe };

        int drawCount = 0;
        ctx.Device.TestDrawCallback = (_, _) => drawCount++;

        model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries);

        Assert.Equal(1, drawCount);
        Assert.Same(ctx.DefaultBlend, ctx.Device.CurrentBlendState);
        Assert.Same(ctx.DefaultBlend, ctx.Binder.BlendStates[^1]);
        Assert.Same(ctx.DefaultDepth, ctx.Device.CurrentDepthState);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[^1]);
        Assert.Same(ctx.RasterBack, ctx.Device.CurrentRasterState);
        Assert.Same(ctx.RasterBack, ctx.Binder.RasterizerStates[^1]);
    }

    [Fact]
    public void RenderPipt_RestoresDefaultStates_OnExceptionExit()
    {
        var ctx = CreateTestDevice();
        var renderer = CreatePiptTestRenderer(ctx);
        var model = CreateSingleSubsetModel();

        var pipe = new PipeInfoBFBB(GameVersion.BFBB)
        {
            CullMode = PiptCullMode.None,
            ZWriteMode = ZWriteMode.Disabled,
            SourceBlend = PiptBlendFactorType.SourceAlpha,
            DestinationBlend = PiptBlendFactorType.InverseSourceAlpha
        };
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = pipe };

        ctx.Device.TestDrawCallback = (_, _) => throw new InvalidOperationException("Simulated PIPT draw failure");

        Assert.Throws<InvalidOperationException>((Action)(() =>
            model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries)));

        Assert.Same(ctx.DefaultBlend, ctx.Device.CurrentBlendState);
        Assert.Same(ctx.DefaultBlend, ctx.Binder.BlendStates[^1]);
        Assert.Same(ctx.DefaultDepth, ctx.Device.CurrentDepthState);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[^1]);
        Assert.Same(ctx.RasterBack, ctx.Device.CurrentRasterState);
        Assert.Same(ctx.RasterBack, ctx.Binder.RasterizerStates[^1]);
    }

    [Fact]
    public void RenderPipt_BackThenFrontWithDisabledZWriteAndAlphaBlend_DrawsBackFacesBeforeFrontFaces()
    {
        var ctx = CreateTestDevice();
        var renderer = CreatePiptTestRenderer(ctx);
        var model = CreateSingleSubsetModel();

        var pipe = new PipeInfoBFBB(GameVersion.BFBB)
        {
            CullMode = PiptCullMode.BackThenFront,
            ZWriteMode = ZWriteMode.Disabled,
            SourceBlend = PiptBlendFactorType.SourceAlpha,
            DestinationBlend = PiptBlendFactorType.InverseSourceAlpha
        };
        var pipeEntries = new Dictionary<uint, PipeInfo> { [0u] = pipe };

        var draws = new List<(RasterizerState Raster, DepthStencilState Depth, BlendState Blend)>();
        ctx.Device.TestDrawCallback = (_, _) =>
            draws.Add((ctx.Device.CurrentRasterState, ctx.Device.CurrentDepthState, ctx.Device.CurrentBlendState));

        model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries);

        Assert.Equal(2, draws.Count);

        // Pass 0: back faces with read-only depth and alpha blending
        Assert.Same(ctx.RasterFront, draws[0].Raster);
        Assert.Same(ctx.ReadOnlyDepth, draws[0].Depth);
        Assert.True(ctx.BlendDescriptions.TryGetValue(draws[0].Blend, out var blendInfo));
        Assert.True(blendInfo.Description.RenderTarget[0].IsBlendEnabled);
        Assert.Equal(BlendOption.SourceAlpha, blendInfo.Description.RenderTarget[0].SourceBlend);
        Assert.Equal(BlendOption.InverseSourceAlpha, blendInfo.Description.RenderTarget[0].DestinationBlend);

        // Pass 1: front faces with read-only depth and identical alpha blend state
        Assert.Same(ctx.RasterBack, draws[1].Raster);
        Assert.Same(ctx.ReadOnlyDepth, draws[1].Depth);
        Assert.Same(draws[0].Blend, draws[1].Blend);

        Assert.Equal(2, ctx.Binder.RasterizerStates.Count);
        Assert.Same(ctx.RasterFront, ctx.Binder.RasterizerStates[0]);
        Assert.Same(ctx.RasterBack, ctx.Binder.RasterizerStates[1]);

        Assert.Same(ctx.DefaultBlend, ctx.Device.CurrentBlendState);
        Assert.Same(ctx.DefaultDepth, ctx.Device.CurrentDepthState);
        Assert.Same(ctx.RasterBack, ctx.Device.CurrentRasterState);
    }

    [Fact]
    public void RenderPipt_BackThenFront_RestoresDefaultRasterState_WhenPass0Throws()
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

        RasterizerState rasterAtThrow = null;
        ctx.Device.TestDrawCallback = (_, _) =>
        {
            rasterAtThrow = ctx.Device.CurrentRasterState;
            throw new InvalidOperationException("Simulated pass 0 failure");
        };

        Assert.Throws<InvalidOperationException>((Action)(() =>
            model.RenderPipt(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false, atomicFlags: null, pipeEntries)));

        Assert.Same(ctx.RasterFront, rasterAtThrow);
        Assert.Equal(2, ctx.Binder.RasterizerStates.Count);
        Assert.Same(ctx.RasterFront, ctx.Binder.RasterizerStates[0]);
        Assert.Same(ctx.RasterBack, ctx.Binder.RasterizerStates[1]);
        Assert.Same(ctx.RasterBack, ctx.Device.CurrentRasterState);
        Assert.Same(ctx.DefaultBlend, ctx.Device.CurrentBlendState);
        Assert.Same(ctx.DefaultDepth, ctx.Device.CurrentDepthState);
    }
}
