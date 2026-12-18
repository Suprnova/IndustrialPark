using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.RenderData;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using Buffer11 = SharpDX.Direct3D11.Buffer;
using DxTextureAddressMode = SharpDX.Direct3D11.TextureAddressMode;

namespace IndustrialParkTest;

public class TransparentMeshSplineAndRumblePipelineStateTests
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
        RasterizerState RasterFront,
        RasterizerState RasterNone,
        RasterizerState RasterNoneWireframe,
        RasterizerState OverlaySolidFromNone,
        RasterizerState OverlayWireframeFromNone,
        SamplerState SamplerWrap,
        SamplerState SamplerClamp,
        Buffer11 BasicBufferBacking,
        Buffer11 TintedBufferBacking,
        SharpShader BasicShader,
        SharpShader TintedShader);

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

    private static SharpMesh CreateStubMesh(ShaderResourceView texture = null)
    {
        var mesh = CreateStub<SharpMesh>();
        SetAutoProperty(mesh, nameof(SharpMesh.SubSets), new List<SharpSubSet> { new SharpSubSet(0, 3, texture ?? CreateStub<ShaderResourceView>()) });
        SetField(mesh, "VertexBuffer", CreateStub<Buffer11>());
        SetField(mesh, "IndexBuffer", CreateStub<Buffer11>());
        SetField(mesh, "VertexSize", 36);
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

        var rasterFront = CreateStub<RasterizerState>();
        var rasterNone = CreateStub<RasterizerState>();
        var rasterNoneWireframe = CreateStub<RasterizerState>();
        var overlaySolidFromNone = CreateStub<RasterizerState>();
        var overlayWireframeFromNone = CreateStub<RasterizerState>();
        var samplerWrap = CreateStub<SamplerState>();
        var samplerClamp = CreateStub<SamplerState>();

        var wrapSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Wrap, DxTextureAddressMode.Wrap);
        var clampSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Clamp, DxTextureAddressMode.Clamp);

        device.RegisterCachedRasterState(CullMode.Front, FillMode.Solid, true, rasterFront);
        device.RegisterCachedRasterState(CullMode.None, FillMode.Solid, true, rasterNone);
        device.RegisterCachedRasterState(CullMode.None, FillMode.Wireframe, true, rasterNoneWireframe);
        // Only register overlay rasterizer states derived from the deterministic CullMode.None base state.
        // If DrawOverlayMesh ever inherited the poisoned CullMode.Front base state, cache lookup would fail.
        device.RegisterCachedOverlayRasterState(rasterNone, true, false, overlaySolidFromNone);
        device.RegisterCachedOverlayRasterState(rasterNone, true, true, overlayWireframeFromNone);
        device.RegisterCachedSamplerState(wrapSettings, false, 1, samplerWrap);
        device.RegisterCachedSamplerState(clampSettings, false, 1, samplerClamp);

        var basicShader = CreateStubShader(device);
        var tintedShader = CreateStubShader(device);
        var basicBufferBacking = CreateStub<Buffer11>();
        var tintedBufferBacking = CreateStub<Buffer11>();

        var renderer = new SharpRenderer
        {
            device = device,
            basicShader = basicShader,
            tintedShader = tintedShader,
            basicBuffer = CreateStubConstantBuffer<DefaultRenderData>(basicBufferBacking),
            tintedBuffer = CreateStubConstantBuffer<UvAnimRenderData>(tintedBufferBacking),
            viewProjection = Matrix.Translation(1f, 2f, 3f)
        };
        renderer.colors.selectedObjectColor = new Vector4(0.9f, 0.2f, 0.1f, 0.8f);

        return new PipelineHarness(
            renderer,
            device,
            binder,
            defaultBlend,
            alphaBlend,
            additiveBlend,
            defaultDepth,
            readOnlyDepth,
            rasterFront,
            rasterNone,
            rasterNoneWireframe,
            overlaySolidFromNone,
            overlayWireframeFromNone,
            samplerWrap,
            samplerClamp,
            basicBufferBacking,
            tintedBufferBacking,
            basicShader,
            tintedShader);
    }

    private static void SeedPoisonedPipelineState(PipelineHarness harness)
    {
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

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void NgmsAdapters_RestorePoisonedStateBeforeOverlayDraw_AndPreserveTintAndWireframe(
        bool useEvilHop,
        bool wireframeWidgets,
        bool isSelected)
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;
        renderer.WireframeWidgets = wireframeWidgets;

        const uint assetId = 0x51000001u;
        var mesh = CreateStubMesh();
        renderer.GpuResources.SetMesh(assetId, mesh);

        UvAnimRenderData? uploaded = null;
        renderer._shaderPipeline.TintedUploadOverride = data => uploaded = data;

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

        SeedPoisonedPipelineState(harness);

        IAssetRenderAdapter adapter;
        if (useEvilHop)
        {
            var ngms = new NavigationMeshAsset { Id = new AssetId(assetId), Name = "EVIL_NGMS" };
            var host = AssetHost.FromEvilHop(ngms, GameVersion.BFBB, Platform.GameCube);
            host.IsSelected = isSelected;
            adapter = new EvilHopNgmsRenderAdapter(host, ngms, renderer.GpuResources);
        }
        else
        {
            var ngms = CreateStub<AssetNGMS>();
            ngms.assetID = assetId;
            ngms.isSelected = isSelected;
            adapter = new NgmsRenderAdapter(ngms, renderer.GpuResources);
        }

        adapter.Draw(renderer);

        Assert.Equal(1, drawCalls);
        bool expectedWireframe = wireframeWidgets && !isSelected;
        Assert.Same(expectedWireframe ? harness.OverlayWireframeFromNone : harness.OverlaySolidFromNone, rasterAtDraw);
        Assert.Same(harness.ReadOnlyDepth, depthAtDraw);
        Assert.Same(harness.AlphaBlend, blendAtDraw);
        Assert.Same(harness.SamplerWrap, samplerAtDraw);

        // After DrawOverlayMesh completes, base CullMode.None raster state and default depth state are restored.
        Assert.Same(harness.RasterNone, harness.Binder.LastRasterizerState);
        Assert.Same(harness.DefaultDepth, harness.Binder.LastDepthStencilState);
        Assert.Same(harness.RasterNone, harness.Device.CurrentRasterState);
        Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);

        Assert.NotNull(uploaded);
        var expectedColor = isSelected ? renderer.selectedObjectColor : Vector4.One;
        expectedColor.W = 0.5f;
        Assert.Equal(expectedColor, uploaded.Value.Color);
        Assert.Equal(renderer.viewProjection, uploaded.Value.worldViewProjection);
    }

    [Theory]
    [InlineData("LegacyGrsm", false)]
    [InlineData("LegacyGrsm", true)]
    [InlineData("EvilHopGrsm", false)]
    [InlineData("EvilHopGrsm", true)]
    [InlineData("LegacyDtrk", false)]
    [InlineData("LegacyDtrk", true)]
    [InlineData("EvilHopDtrk", false)]
    [InlineData("EvilHopDtrk", true)]
    public void GrsmAndDtrkAdapters_RestorePoisonedStateBeforeSingleSubsetDraw_AndPreserveTint(
        string adapterKind,
        bool isSelected)
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;

        const uint assetId = 0x51000002u;
        var mesh = CreateStubMesh();
        renderer.GpuResources.SetMesh(assetId, mesh);

        UvAnimRenderData? uploaded = null;
        renderer._shaderPipeline.TintedUploadOverride = data => uploaded = data;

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

        SeedPoisonedPipelineState(harness);

        IAssetRenderAdapter adapter = adapterKind switch
        {
            "LegacyGrsm" => CreateLegacyGrsmAdapter(assetId, isSelected, renderer.GpuResources),
            "EvilHopGrsm" => CreateEvilHopGrsmAdapter(assetId, isSelected, renderer.GpuResources),
            "LegacyDtrk" => CreateLegacyDtrkAdapter(assetId, isSelected, renderer.GpuResources),
            "EvilHopDtrk" => CreateEvilHopDtrkAdapter(assetId, isSelected, renderer.GpuResources),
            _ => throw new ArgumentOutOfRangeException(nameof(adapterKind))
        };

        adapter.Draw(renderer);

        Assert.Equal(1, drawCalls);
        Assert.Same(harness.RasterNone, rasterAtDraw);
        Assert.Same(harness.DefaultDepth, depthAtDraw);
        Assert.Same(harness.AlphaBlend, blendAtDraw);
        Assert.Same(harness.SamplerWrap, samplerAtDraw);

        Assert.NotNull(uploaded);
        var expectedColor = isSelected ? renderer.selectedObjectColor : Vector4.One;
        if (adapterKind.Contains("Dtrk", StringComparison.Ordinal))
            expectedColor.W = 0.5f;
        Assert.Equal(expectedColor, uploaded.Value.Color);
        Assert.Equal(renderer.viewProjection, uploaded.Value.worldViewProjection);
    }

    private static GrsmRenderAdapter CreateLegacyGrsmAdapter(uint assetId, bool isSelected, GpuResourceRegistry gpuResources)
    {
        var grsm = CreateStub<AssetGRSM>();
        grsm.assetID = assetId;
        grsm.isSelected = isSelected;
        return new GrsmRenderAdapter(grsm, gpuResources);
    }

    private static EvilHopGrsmRenderAdapter CreateEvilHopGrsmAdapter(uint assetId, bool isSelected, GpuResourceRegistry gpuResources)
    {
        var grsm = new GrassMeshAsset { Id = new AssetId(assetId), Name = "EVIL_GRSM" };
        var host = AssetHost.FromEvilHop(grsm, GameVersion.BFBB, Platform.GameCube);
        host.IsSelected = isSelected;
        return new EvilHopGrsmRenderAdapter(host, grsm, gpuResources);
    }

    private static DtrkRenderAdapter CreateLegacyDtrkAdapter(uint assetId, bool isSelected, GpuResourceRegistry gpuResources)
    {
        var dtrk = CreateStub<AssetDTRK>();
        dtrk.assetID = assetId;
        dtrk.isSelected = isSelected;
        return new DtrkRenderAdapter(dtrk, gpuResources);
    }

    private static EvilHopDtrkRenderAdapter CreateEvilHopDtrkAdapter(uint assetId, bool isSelected, GpuResourceRegistry gpuResources)
    {
        var dtrk = new DashTrackAsset { Id = new AssetId(assetId), Name = "EVIL_DTRK" };
        var host = AssetHost.FromEvilHop(dtrk, GameVersion.Incredibles, Platform.GameCube);
        host.IsSelected = isSelected;
        return new EvilHopDtrkRenderAdapter(host, dtrk, gpuResources);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DrawSpline_RestoresPoisonedPipelineStateBeforeDrawingLines(bool lineList)
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;

        DefaultRenderData? uploaded = null;
        renderer._shaderPipeline.BasicUploadOverride = data => uploaded = data;

        RasterizerState rasterAtDraw = null;
        DepthStencilState depthAtDraw = null;
        BlendState blendAtDraw = null;
        PrimitiveTopology topologyAtDraw = PrimitiveTopology.Undefined;
        (Buffer11 Buffer, int Stride, int Offset) vbAtDraw = default;
        int drawnVertexCount = -1;
        int drawCalls = 0;

        harness.Device.TestDrawNonIndexedCallback = (vertexCount, startVertex) =>
        {
            drawCalls++;
            drawnVertexCount = vertexCount;
            Assert.Equal(0, startVertex);
            rasterAtDraw = harness.Binder.LastRasterizerState;
            depthAtDraw = harness.Binder.LastDepthStencilState;
            blendAtDraw = harness.Binder.LastBlendState;
            topologyAtDraw = harness.Binder.PrimitiveTopologies[^1];
            vbAtDraw = harness.Binder.VertexBuffers[^1];
        };

        // Start in an active widget pass, then poison pipeline state.
        renderer._widgetRenderer.BeginWidgetPass(renderer, writeDepth: false);
        Assert.True(renderer._widgetRenderer.IsWidgetPassStateApplied);
        SeedPoisonedPipelineState(harness);

        var vertexBuffer = CreateStub<Buffer11>();
        var world = Matrix.Scaling(2f);
        var color = new Vector4(0.3f, 0.7f, 0.2f, 0.9f);

        renderer._widgetRenderer.DrawSpline(renderer, vertexBuffer, 8, world, color, lineList);

        Assert.Equal(1, drawCalls);
        Assert.Equal(8, drawnVertexCount);
        Assert.False(renderer._widgetRenderer.IsWidgetPassStateApplied);
        Assert.Same(harness.RasterNone, rasterAtDraw);
        Assert.Same(harness.AlphaBlend, blendAtDraw);
        Assert.Same(harness.DefaultDepth, depthAtDraw);
        Assert.Equal(lineList ? PrimitiveTopology.LineList : PrimitiveTopology.LineStrip, topologyAtDraw);
        Assert.Equal((vertexBuffer, 12, 0), vbAtDraw);
        Assert.Equal((0, harness.BasicBufferBacking), harness.Binder.VertexConstantBuffers[^1]);
        Assert.Same(harness.BasicShader.VertexShader, harness.Binder.VertexShaders[^1]);

        Assert.NotNull(uploaded);
        Assert.Equal(world * renderer.viewProjection, uploaded.Value.worldViewProjection);
        Assert.Equal(color, uploaded.Value.Color);
    }

    [Theory]
    [InlineData("LegacyWire", true)]
    [InlineData("EvilHopWire", true)]
    [InlineData("LegacySpln", false)]
    [InlineData("EvilHopSpln", false)]
    public void WireAndSplnAdapters_RestorePoisonedStateViaDrawSpline(string adapterKind, bool expectedLineList)
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;

        const uint assetId = 0x51000003u;
        var vb = CreateStub<Buffer11>();
        renderer.GpuResources.SetVertexBuffer(assetId, vb, 6);

        renderer._shaderPipeline.BasicUploadOverride = _ => { };

        RasterizerState rasterAtDraw = null;
        DepthStencilState depthAtDraw = null;
        BlendState blendAtDraw = null;
        PrimitiveTopology topologyAtDraw = PrimitiveTopology.Undefined;
        int drawCalls = 0;

        harness.Device.TestDrawNonIndexedCallback = (vertexCount, _) =>
        {
            drawCalls++;
            Assert.Equal(6, vertexCount);
            rasterAtDraw = harness.Binder.LastRasterizerState;
            depthAtDraw = harness.Binder.LastDepthStencilState;
            blendAtDraw = harness.Binder.LastBlendState;
            topologyAtDraw = harness.Binder.PrimitiveTopologies[^1];
        };

        SeedPoisonedPipelineState(harness);

        IAssetRenderAdapter adapter = adapterKind switch
        {
            "LegacyWire" => CreateLegacyWireAdapter(assetId, renderer.GpuResources),
            "EvilHopWire" => CreateEvilHopWireAdapter(assetId, renderer.GpuResources),
            "LegacySpln" => CreateLegacySplnAdapter(assetId, renderer.GpuResources),
            "EvilHopSpln" => CreateEvilHopSplnAdapter(assetId, renderer.GpuResources),
            _ => throw new ArgumentOutOfRangeException(nameof(adapterKind))
        };

        adapter.Draw(renderer);

        Assert.Equal(1, drawCalls);
        Assert.Same(harness.RasterNone, rasterAtDraw);
        Assert.Same(harness.AlphaBlend, blendAtDraw);
        Assert.Same(harness.DefaultDepth, depthAtDraw);
        Assert.Equal(expectedLineList ? PrimitiveTopology.LineList : PrimitiveTopology.LineStrip, topologyAtDraw);
    }

    private static WireRenderAdapter CreateLegacyWireAdapter(uint assetId, GpuResourceRegistry gpuResources)
    {
        var wire = CreateStub<AssetWIRE>();
        wire.assetID = assetId;
        wire.isSelected = true;
        return new WireRenderAdapter(wire, gpuResources);
    }

    private static EvilHopWireRenderAdapter CreateEvilHopWireAdapter(uint assetId, GpuResourceRegistry gpuResources)
    {
        var wire = new WireframeAsset { Id = new AssetId(assetId), Name = "EVIL_WIRE" };
        var host = AssetHost.FromEvilHop(wire, GameVersion.BFBB, Platform.GameCube);
        host.IsSelected = true;
        return new EvilHopWireRenderAdapter(host, wire, gpuResources);
    }

    private static SplnRenderAdapter CreateLegacySplnAdapter(uint assetId, GpuResourceRegistry gpuResources)
    {
        var spln = CreateStub<AssetSPLN>();
        spln.assetID = assetId;
        spln.isSelected = false;
        return new SplnRenderAdapter(spln, gpuResources);
    }

    private static EvilHopSplnRenderAdapter CreateEvilHopSplnAdapter(uint assetId, GpuResourceRegistry gpuResources)
    {
        var spln = new SplineAsset { Id = new AssetId(assetId), Name = "EVIL_SPLN" };
        var host = AssetHost.FromEvilHop(spln, GameVersion.BFBB, Platform.GameCube);
        host.IsSelected = false;
        return new EvilHopSplnRenderAdapter(host, spln, gpuResources);
    }

    [Fact]
    public void DynaRumbleSphereRenderAdapter_IsWidgetMatchesSiblingSphereAdapters()
    {
        var effectLight = new DynaEffectLight("EFFECT_LIGHT", Vector3.Zero) { Radius = 2f };
        var screenWarp = CreateStub<DynaEffectScreenWarp>();
        var rumbleSphere = CreateStub<DynaEffectRumbleSphere>();

        var lightAdapter = new DynaEffectLightRenderAdapter(effectLight);
        var screenWarpAdapter = new DynaScreenWarpRenderAdapter(screenWarp);
        var rumbleAdapter = new DynaRumbleSphereRenderAdapter(rumbleSphere);

        Assert.True(lightAdapter.IsWidget);
        Assert.True(screenWarpAdapter.IsWidget);
        Assert.True(rumbleAdapter.IsWidget);
    }

    [Fact]
    public void DynaRumbleSphereRenderAdapter_WhenRoutedThroughDrawWidgetAssets_RestoresDefaultDepthAfterPass()
    {
        var harness = CreateHarness();
        using var renderer = harness.Renderer;
        renderer.WireframeWidgets = true;

        var rumble = CreateStub<DynaEffectRumbleSphere>();
        rumble.Radius = 3f;
        rumble.isSelected = false;
        var rumbleAdapter = new DynaRumbleSphereRenderAdapter(rumble);
        Assert.True(rumbleAdapter.IsWidget);

        var widgets = new List<SharpRenderer.TransparentAdapterEntry>
        {
            new(new WidgetPassProbeAdapter(rumbleAdapter), 10f)
        };

        renderer.DrawWidgetAssets(widgets);

        Assert.Equal(0.9f, renderer.WidgetAlpha);
        Assert.Same(harness.RasterNoneWireframe, harness.Binder.RasterizerStates[^1]);
        Assert.False(renderer._widgetRenderer.IsWidgetPassActive);
        Assert.False(renderer._widgetRenderer.DrawingWidgetWireframe);
        Assert.Equal(FillMode.Solid, harness.Device.CurrentFillMode);
        Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
    }

    private sealed class WidgetPassProbeAdapter : IAssetRenderAdapter
    {
        private readonly DynaRumbleSphereRenderAdapter inner;

        public WidgetPassProbeAdapter(DynaRumbleSphereRenderAdapter inner) => this.inner = inner;

        public uint AssetID => inner.AssetID;
        public object TargetAsset => inner.TargetAsset;
        public bool IsSelected => inner.IsSelected;
        public bool IsJsp => inner.IsJsp;
        public bool IsWidget => inner.IsWidget;
        public bool IsUI => inner.IsUI;
        public float UiSortZ => inner.UiSortZ;
        public bool IsUIAsset => inner.IsUIAsset;
        public Matrix World => inner.World;

        public void CalculateTransformation(SharpRenderer renderer) => inner.CalculateTransformation(renderer);
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) => renderer._widgetRenderer.PrepareWidgetDraw(renderer);
        public bool SpecialBlendMode(SharpRenderer renderer) => inner.SpecialBlendMode(renderer);
        public float GetDistanceFrom(Vector3 position) => inner.GetDistanceFrom(position);
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => inner.GetCameraDepth(cameraPosition, cameraForward);
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
    }
}
