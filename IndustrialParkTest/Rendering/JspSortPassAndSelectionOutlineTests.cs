using IndustrialPark;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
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
using RwBlendFactorType = RenderWareFile.Sections.BlendFactorType;

namespace IndustrialParkTest.Rendering;

public class JspSortPassAndSelectionOutlineTests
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

    private sealed class RecordingOutlineBackend : SelectionOutlinePass.IOutlineBackend
    {
        public bool SelectionMaskMode { get; set; }
        public int SetSelectionMaskTargetCalls { get; private set; }
        public int SetDefaultTargetsCalls { get; private set; }
        public int ClearOutlineShaderResourceCalls { get; private set; }
        public int DrawFullscreenOutlineCalls { get; private set; }
        public Action OnDrawFullscreenOutline { get; set; }

        public void SetSelectionMaskTarget() => SetSelectionMaskTargetCalls++;
        public void SetDefaultTargets() => SetDefaultTargetsCalls++;
        public void SetFillModeSolid() { }
        public void SetFillModeDefault() { }
        public void SetCullModeDefault() { }
        public void SetCullModeNone() { }
        public void ApplyRasterState() { }
        public void SetDefaultDepthState() { }
        public void SetDepthStateNone() { }
        public void SetBlendStateAlphaBlend() { }
        public void UpdateAllStates() { }
        public void ClearOutlineShaderResource() => ClearOutlineShaderResourceCalls++;

        public void DrawFullscreenOutline(int thickness)
        {
            DrawFullscreenOutlineCalls++;
            OnDrawFullscreenOutline?.Invoke();
        }
    }

    private sealed class DummyOutlineAssetAdapter(uint id) : IAssetRenderAdapter
    {
        public uint AssetID => id;
        public object TargetAsset => null;
        public bool IsSelected => true;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public bool IsUIAsset => false;
        public Matrix World => Matrix.Identity;
        public void CalculateTransformation(SharpRenderer renderer) { }
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
    }

    private sealed class TestViewportHost(bool mutatesUntrackedState) : IViewportHost
    {
        public int RenderOverlaysCalls { get; private set; }
        public string ResourcesFolder => string.Empty;
        public bool OverlaysMutateUntrackedPipelineState => mutatesUntrackedState;
        public void ProcessKeyboardInput() { }
        public void RenderOverlays(SharpRenderer renderer) => RenderOverlaysCalls++;
    }

    private sealed class DefaultViewportHost : IViewportHost
    {
        public int RenderOverlaysCalls { get; private set; }
        public string ResourcesFolder => string.Empty;
        public void ProcessKeyboardInput() { }
        public void RenderOverlays(SharpRenderer renderer) => RenderOverlaysCalls++;
    }

    private sealed class HeadlessLineGizmo : GizmoBase
    {
        public int MeshDrawCalls { get; private set; }
        public int AxisLineDrawCalls { get; private set; }
        public Action<SharpRenderer> OnDrawMesh { get; init; }
        public Action<SharpRenderer> OnDrawAxisLine { get; init; }

        public HeadlessLineGizmo() : base(GizmoType.X) { }
        protected override SharpMesh GetMesh(IRenderContext context) => null;
        protected override bool drawLine => true;
        public override void DrawMesh(SharpRenderer renderer, bool isMoving)
        {
            MeshDrawCalls++;
            OnDrawMesh?.Invoke(renderer);
        }
        public override void DrawAxisLine(SharpRenderer renderer, bool isMoving)
        {
            AxisLineDrawCalls++;
            OnDrawAxisLine?.Invoke(renderer);
        }
    }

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

    private static SharpShader CreateStubShader(
        SharpDevice device,
        InputLayout layout,
        VertexShader vs,
        PixelShader ps)
    {
        var shader = CreateStub<SharpShader>();
        SetAutoProperty(shader, nameof(SharpShader.Device), device);
        SetAutoProperty(shader, nameof(SharpShader.Layout), layout);
        SetAutoProperty(shader, nameof(SharpShader.VertexShader), vs);
        SetAutoProperty(shader, nameof(SharpShader.PixelShader), ps);
        return shader;
    }

    private static SharpMesh CreateStubMesh(List<SharpSubSet> subsets, Buffer11 vb, Buffer11 ib = null)
    {
        var mesh = CreateStub<SharpMesh>();
        SetAutoProperty(mesh, nameof(SharpMesh.SubSets), subsets);
        SetField(mesh, "VertexBuffer", vb);
        SetField(mesh, "IndexBuffer", ib);
        SetField(mesh, "VertexSize", 48);
        SetField(mesh, "primitiveTopology", PrimitiveTopology.TriangleList);
        return mesh;
    }

    private static (
        SharpDevice Device,
        RecordingPipelineStateBinder Binder,
        BlendState AlphaBlend,
        DepthStencilState DefaultDepth,
        DepthStencilState ReadOnlyDepth,
        DepthStencilState DualPassDepth,
        RasterizerState RasterBack,
        RasterizerState RasterNone,
        SamplerState SamplerWrap,
        SamplerState SamplerClamp) CreateTestDevice()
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
        var rasterNone = CreateStub<RasterizerState>();
        var samplerWrap = CreateStub<SamplerState>();
        var samplerClamp = CreateStub<SamplerState>();

        var wrapSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Wrap, DxTextureAddressMode.Wrap);
        var clampSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Clamp, DxTextureAddressMode.Clamp);

        device.RegisterCachedRasterState(CullMode.Back, FillMode.Solid, true, rasterBack);
        device.RegisterCachedRasterState(CullMode.None, FillMode.Solid, true, rasterNone);
        device.RegisterCachedSamplerState(wrapSettings, false, 1, samplerWrap);
        device.RegisterCachedSamplerState(clampSettings, false, 1, samplerClamp);

        return (device, binder, alphaBlend, defaultDepth, readOnlyDepth, dualPassDepth, rasterBack, rasterNone, samplerWrap, samplerClamp);
    }

    [Fact]
    public void DrawJspSortPass_HoistsPassSetupAcrossMultipleAtomics_DeduplicatesFlags_AndRestoresDualShader()
    {
        var ctx = CreateTestDevice();
        var renderer = new SharpRenderer();
        renderer.device = ctx.Device;
        renderer.viewProjection = Matrix.Translation(1f, 2f, 3f);

        var frameBuf = CreateStub<Buffer11>();
        var jspObjBuf = CreateStub<Buffer11>();
        var jspSubBuf = CreateStub<Buffer11>();
        renderer.frameBuffer = new ConstantBuffer<FrameRenderData>(frameBuf);
        renderer.jspObjectBuffer = new ConstantBuffer<JspObjectRenderData>(jspObjBuf);
        renderer.jspSubsetBuffer = new ConstantBuffer<JspSubsetRenderData>(jspSubBuf);

        var jspVs = CreateStub<VertexShader>();
        var jspPs = CreateStub<PixelShader>();
        var jspLayout = CreateStub<InputLayout>();
        renderer.jspShader = CreateStubShader(ctx.Device, jspLayout, jspVs, jspPs);

        var dualPs = CreateStub<PixelShader>();
        renderer.jspDualShader = CreateStubShader(ctx.Device, jspLayout, jspVs, dualPs);

        var objectUploads = new List<JspObjectRenderData>();
        var subsetUploads = new List<JspSubsetRenderData>();
        var drawCalls = new List<(SharpMesh Mesh, int Subset)>();
        renderer._shaderPipeline.JspObjectUploadOverride = objectUploads.Add;
        renderer._shaderPipeline.JspSubsetUploadOverride = subsetUploads.Add;
        ctx.Device.TestDrawCallback = (mesh, subset) => drawCalls.Add((mesh, subset));

        var wrapSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Wrap, DxTextureAddressMode.Wrap);
        var clampSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Clamp, DxTextureAddressMode.Clamp);
        var diffuseWrapTex = CreateStub<ShaderResourceView>();
        diffuseWrapTex.Tag = wrapSettings;
        var diffuseClampTex = CreateStub<ShaderResourceView>();
        diffuseClampTex.Tag = clampSettings;
        var lightmapTex = CreateStub<ShaderResourceView>();
        lightmapTex.Tag = wrapSettings;
        var dualTex = CreateStub<ShaderResourceView>();
        dualTex.Tag = clampSettings;

        // Atomic 0: 2 subsets with different samplers (Wrap then Clamp), same flags as Atomic 1
        var mesh0 = CreateStubMesh(
            [
                new SharpSubSet(0, 3, diffuseWrapTex, Vector4.One, "diff0"),
                new SharpSubSet(3, 3, diffuseClampTex, Vector4.One, "diff1")
            ],
            CreateStub<Buffer11>());

        // Atomic 1: same depth/cull flags as Atomic 0, with a lightmap
        var mesh1 = CreateStubMesh(
            [
                new SharpSubSet(0, 3, diffuseClampTex, Vector4.One, "diff2")
                {
                    LightmapName = "lm1",
                    Lightmap = lightmapTex
                }
            ],
            CreateStub<Buffer11>());

        // Atomic 2: DisableZBufferWrite = true, DisableBackFaceCulling = false, with dual-texture pass
        var dualEffect = new MaterialEffectDualTextures
        {
            SourceBlendMode = RwBlendFactorType.SourceAlpha,
            DestBlendMode = RwBlendFactorType.InverseSourceAlpha
        };
        var mesh2 = CreateStubMesh(
            [
                new SharpSubSet(0, 3, diffuseWrapTex, Vector4.One, "diff3")
                {
                    JspDualTextureEffect = dualEffect,
                    JspDualTextureMap = dualTex
                }
            ],
            CreateStub<Buffer11>());

        // Atomic 3: DisableZBufferWrite = true (unchanged), DisableBackFaceCulling = true (changed)
        var mesh3 = CreateStubMesh(
            [
                new SharpSubSet(0, 3, diffuseWrapTex, Vector4.One, "diff4")
            ],
            CreateStub<Buffer11>());

        var model = new RenderWareModelFile(null, Array.Empty<RenderWareFile.RWSection>());
        model.AddToMeshList(mesh0);
        model.AddToMeshList(mesh1);
        model.AddToMeshList(mesh2);
        model.AddToMeshList(mesh3);

        var nodeInfos = new[]
        {
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 1 << 14 }, // AlphaDiscard = 100
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0 },
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0b0010 }, // DisableZBufferWrite
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0b0110 }, // DisableZBufferWrite | DisableBackFaceCulling
        };

        var jsp = CreateStub<AssetJSP>();
        jsp.assetID = 0x5001u;
        jsp.assetType = AssetType.JSP;
        var adapter = new JspRenderAdapter(jsp, renderer.GpuResources);

        var nodes = new List<SharpRenderer.JspRenderNode>
        {
            new(jsp, 0, nodeInfos, 0, adapter, model),
            new(jsp, 1, nodeInfos, 1, adapter, model),
            new(jsp, 2, nodeInfos, 2, adapter, model),
            new(jsp, 3, nodeInfos, 3, adapter, model),
        };

        // Pass 2 has no matching nodes (all have sortOrder == 0): must do zero pass setup.
        renderer.DrawJspSortPass(nodes, secondPass: true);
        Assert.Empty(objectUploads);
        Assert.Empty(ctx.Binder.VertexConstantBuffers);
        Assert.Empty(ctx.Binder.PixelShaders);

        // Pass 1 renders all 4 atomics (5 base subsets + 1 dual-texture subset = 6 draws).
        renderer.DrawJspSortPass(nodes, secondPass: false);

        // Pass-level setup occurred once for the entire pass (4 atomics):
        Assert.Single(objectUploads);
        Assert.Equal(renderer.viewProjection, objectUploads[0].worldViewProjection);
        Assert.Equal(3, ctx.Binder.VertexConstantBuffers.Count); // slots 0, 1, 2 once
        Assert.Equal(2, ctx.Binder.PixelConstantBuffers.Count);  // slots 0, 2 once

        // Shader transitions: jspShader once at pass start, jspDualShader for dual pass, jspShader restored afterward.
        Assert.Equal(3, ctx.Binder.PixelShaders.Count);
        Assert.Same(jspPs, ctx.Binder.PixelShaders[0]);
        Assert.Same(dualPs, ctx.Binder.PixelShaders[1]);
        Assert.Same(jspPs, ctx.Binder.PixelShaders[2]);
        Assert.Single(ctx.Binder.VertexShaders); // VS identical for jspShader and jspDualShader

        // Depth transitions: DefaultDepth (atomic 0), ReadOnlyDepth (atomic 2), DualPassDepth (dual pass), ReadOnlyDepth (restored after dual pass), DefaultDepth (EndJspPass).
        // Atomic 1 and Atomic 3 had unchanged depth flags so they issued zero depth binds!
        Assert.Equal(5, ctx.Binder.DepthStencilStates.Count);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[0]);
        Assert.Same(ctx.ReadOnlyDepth, ctx.Binder.DepthStencilStates[1]);
        Assert.Same(ctx.DualPassDepth, ctx.Binder.DepthStencilStates[2]);
        Assert.Same(ctx.ReadOnlyDepth, ctx.Binder.DepthStencilStates[3]);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[4]);

        // Rasterizer transitions: RasterBack (atomic 0), RasterNone (atomic 3), RasterBack (EndJspPass). Atomics 1 and 2 issued zero raster binds!
        Assert.Equal(3, ctx.Binder.RasterizerStates.Count);
        Assert.Same(ctx.RasterBack, ctx.Binder.RasterizerStates[0]);
        Assert.Same(ctx.RasterNone, ctx.Binder.RasterizerStates[1]);
        Assert.Same(ctx.RasterBack, ctx.Binder.RasterizerStates[2]);

        // Blend transitions: AlphaBlend (pass start), custom dual blend (dual pass), AlphaBlend (restored after dual pass).
        Assert.Equal(3, ctx.Binder.BlendStates.Count);
        Assert.Same(ctx.AlphaBlend, ctx.Binder.BlendStates[0]);
        Assert.Same(ctx.AlphaBlend, ctx.Binder.BlendStates[2]);

        // Draws: 5 base draws + 1 dual pass draw = 6 total.
        Assert.Equal(6, drawCalls.Count);
        Assert.Equal((mesh2, 0), drawCalls[3]);
        Assert.Equal((mesh2, 0), drawCalls[4]); // dual pass draw

        // AlphaDiscard and LightmapEnable preserved on subset uploads (with identical consecutive subsets deduplicated).
        Assert.Equal(3, subsetUploads.Count);
        Assert.Equal(100f / 255f, subsetUploads[0].AlphaDiscard, precision: 5);
        Assert.True(subsetUploads[1].LightmapEnable);
        Assert.Equal(0f, subsetUploads[2].AlphaDiscard, precision: 5);
        Assert.False(subsetUploads[2].LightmapEnable);

        // Slot 1 SRV bound lightmap, then dualTex, then cleared to null.
        Assert.Contains((1, lightmapTex), ctx.Binder.PixelShaderResources);
        Assert.Contains((1, dualTex), ctx.Binder.PixelShaderResources);
        Assert.Equal((1, (ShaderResourceView)null), ctx.Binder.PixelShaderResources[^1]);
    }

    [Fact]
    public void SelectionOutlinePass_NormalPath_RestoresDefaultTargetsOnceAndClearsOutlineShaderResource()
    {
        var pass = new SelectionOutlinePass { SelectionOutlineThickness = 3 };
        var backend = new RecordingOutlineBackend();
        IAssetRenderAdapter[] assets = [new DummyOutlineAssetAdapter(0x1001u)];
        bool sawMaskActiveDuringDraw = false;

        pass.Draw(backend, assets, _ =>
        {
            sawMaskActiveDuringDraw = pass.IsDrawingSelectionMask && backend.SelectionMaskMode;
        });

        Assert.True(sawMaskActiveDuringDraw);
        Assert.False(pass.IsDrawingSelectionMask);
        Assert.False(backend.SelectionMaskMode);
        Assert.Equal(1, backend.SetSelectionMaskTargetCalls);
        Assert.Equal(1, backend.SetDefaultTargetsCalls);
        Assert.Equal(1, backend.DrawFullscreenOutlineCalls);
        Assert.Equal(1, backend.ClearOutlineShaderResourceCalls);
    }

    [Fact]
    public void SelectionOutlinePass_ExceptionDuringAssetDraw_RestoresDefaultTargetsInFinallyAndResetsState()
    {
        var pass = new SelectionOutlinePass();
        var backend = new RecordingOutlineBackend();
        IAssetRenderAdapter[] assets = [new DummyOutlineAssetAdapter(0x1002u)];

        Assert.Throws<InvalidOperationException>((Action)(() =>
            pass.Draw(backend, assets, _ => throw new InvalidOperationException("draw failed"))));

        Assert.False(pass.IsDrawingSelectionMask);
        Assert.False(backend.SelectionMaskMode);
        Assert.Equal(1, backend.SetSelectionMaskTargetCalls);
        Assert.Equal(1, backend.SetDefaultTargetsCalls);
        Assert.Equal(0, backend.DrawFullscreenOutlineCalls);
        Assert.Equal(1, backend.ClearOutlineShaderResourceCalls);
    }

    [Fact]
    public void SelectionOutlinePass_ExceptionDuringFullscreenOutline_DoesNotRestoreDefaultTargetsTwice()
    {
        var pass = new SelectionOutlinePass();
        var backend = new RecordingOutlineBackend
        {
            OnDrawFullscreenOutline = () => throw new InvalidOperationException("outline failed")
        };
        IAssetRenderAdapter[] assets = [new DummyOutlineAssetAdapter(0x1003u)];

        Assert.Throws<InvalidOperationException>((Action)(() =>
            pass.Draw(backend, assets, _ => { })));

        Assert.False(pass.IsDrawingSelectionMask);
        Assert.False(backend.SelectionMaskMode);
        Assert.Equal(1, backend.SetDefaultTargetsCalls);
        Assert.Equal(1, backend.ClearOutlineShaderResourceCalls);
    }

    [Fact]
    public void SelectionOutlinePass_BindFullscreenOutlineState_RoutesThroughSharpDeviceCacheAndPreservesUnrelatedSlots()
    {
        var ctx = CreateTestDevice();
        var device = ctx.Device;
        var binder = ctx.Binder;

        var initialLayout = CreateStub<InputLayout>();
        var initialVs = CreateStub<VertexShader>();
        var initialPs = CreateStub<PixelShader>();
        var initialShader = CreateStubShader(device, initialLayout, initialVs, initialPs);
        var initialVb = CreateStub<Buffer11>();
        var initialIb = CreateStub<Buffer11>();
        var initialVcb = CreateStub<Buffer11>();
        var initialPcb = CreateStub<Buffer11>();
        var initialSrv = CreateStub<ShaderResourceView>();
        var wrapSettings = new SharpDevice.SamplerSettings(DxTextureAddressMode.Wrap, DxTextureAddressMode.Wrap);

        // Seed cached pipeline state with prior draw bindings and unrelated slots.
        device.ApplyShader(initialShader);
        device.SetPrimitiveTopology(PrimitiveTopology.LineList);
        device.SetVertexBuffer(initialVb, 32, 0);
        device.SetIndexBuffer(initialIb, Format.R32_UInt, 0);
        device.SetVertexShaderConstantBuffer(0, initialVcb);
        device.SetPixelShaderConstantBuffer(0, initialPcb);
        device.SetPixelShaderResource(0, initialSrv);
        device.SetSamplerState(0, wrapSettings);

        int samplerBindsBefore = binder.PixelSamplers.Count;
        int vbBindsBefore = binder.VertexBuffers.Count;
        int ibBindsBefore = binder.IndexBuffers.Count;
        int vcbBindsBefore = binder.VertexConstantBuffers.Count;

        // GS, DS, HS start known-null in PipelineStateCache.CreateInitial() so ApplyShader skipped them.
        Assert.Empty(binder.GeometryShaders);
        Assert.Empty(binder.DomainShaders);
        Assert.Empty(binder.HullShaders);

        var outlineVs = CreateStub<VertexShader>();
        var outlinePs = CreateStub<PixelShader>();
        var outlineCb = CreateStub<Buffer11>();
        var maskSrv = CreateStub<ShaderResourceView>();

        SelectionOutlinePass.BindFullscreenOutlineState(device, outlineVs, outlinePs, outlineCb, maskSrv);

        // InputLayout, PrimitiveTopology, VS, PS, PS CB0, and PS SRV0 were bound through SharpDevice.
        Assert.Equal(2, binder.InputLayouts.Count);
        Assert.Null(binder.InputLayouts[^1]);
        Assert.Equal(2, binder.PrimitiveTopologies.Count);
        Assert.Equal(PrimitiveTopology.TriangleList, binder.PrimitiveTopologies[^1]);
        Assert.Equal(2, binder.VertexShaders.Count);
        Assert.Same(outlineVs, binder.VertexShaders[^1]);
        Assert.Equal(2, binder.PixelShaders.Count);
        Assert.Same(outlinePs, binder.PixelShaders[^1]);
        Assert.Equal(2, binder.PixelConstantBuffers.Count);
        Assert.Equal((0, outlineCb), binder.PixelConstantBuffers[^1]);
        Assert.Equal(2, binder.PixelShaderResources.Count);
        Assert.Equal((0, maskSrv), binder.PixelShaderResources[^1]);

        // Known-null GS, DS, HS stages were skipped without redundant binds.
        Assert.Empty(binder.GeometryShaders);
        Assert.Empty(binder.DomainShaders);
        Assert.Empty(binder.HullShaders);

        // ClearOutlineShaderResource unbinds slot 0 SRV to null, and repeated calls are deduplicated.
        SelectionOutlinePass.ClearOutlineShaderResource(device);
        Assert.Equal(3, binder.PixelShaderResources.Count);
        Assert.Equal((0, (ShaderResourceView)null), binder.PixelShaderResources[^1]);

        SelectionOutlinePass.ClearOutlineShaderResource(device);
        Assert.Equal(3, binder.PixelShaderResources.Count);

        // Unrelated cached slots (samplers, vertex/index buffers, vertex constant buffers) remain cached.
        device.SetSamplerState(0, wrapSettings);
        device.SetVertexBuffer(initialVb, 32, 0);
        device.SetIndexBuffer(initialIb, Format.R32_UInt, 0);
        device.SetVertexShaderConstantBuffer(0, initialVcb);
        Assert.Equal(samplerBindsBefore, binder.PixelSamplers.Count);
        Assert.Equal(vbBindsBefore, binder.VertexBuffers.Count);
        Assert.Equal(ibBindsBefore, binder.IndexBuffers.Count);
        Assert.Equal(vcbBindsBefore, binder.VertexConstantBuffers.Count);

        // When GS, DS, HS are non-null, BindFullscreenOutlineState routes all 3 null clears through SharpDevice.
        var nonNullGs = CreateStub<GeometryShader>();
        var nonNullDs = CreateStub<DomainShader>();
        var nonNullHs = CreateStub<HullShader>();
        device.SetGeometryShader(nonNullGs);
        device.SetDomainShader(nonNullDs);
        device.SetHullShader(nonNullHs);

        SelectionOutlinePass.BindFullscreenOutlineState(device, outlineVs, outlinePs, outlineCb, maskSrv);

        Assert.Equal(2, binder.GeometryShaders.Count);
        Assert.Null(binder.GeometryShaders[^1]);
        Assert.Equal(2, binder.DomainShaders.Count);
        Assert.Null(binder.DomainShaders[^1]);
        Assert.Equal(2, binder.HullShaders.Count);
        Assert.Null(binder.HullShaders[^1]);

        // Unchanged outline slots (InputLayout, Topology, VS, PS, PS CB0) were deduplicated on the second bind,
        // while PS SRV0 transitioned from null back to maskSrv.
        Assert.Equal(2, binder.InputLayouts.Count);
        Assert.Equal(2, binder.PrimitiveTopologies.Count);
        Assert.Equal(2, binder.VertexShaders.Count);
        Assert.Equal(2, binder.PixelShaders.Count);
        Assert.Equal(2, binder.PixelConstantBuffers.Count);
        Assert.Equal(4, binder.PixelShaderResources.Count);
        Assert.Equal((0, maskSrv), binder.PixelShaderResources[^1]);
    }

    [Fact]
    public void SharpDevice_ResolveDefaultViewportDimensions_UsesCachedDimensionsAndFallsBackWhenUninitialized()
    {
        var ctx = CreateTestDevice();
        int fallbackQueries = 0;

        // Uninitialized: falls back to client-size provider and clamps <= 0 to 1.
        var clamped = ctx.Device.ResolveDefaultViewportDimensions(() =>
        {
            fallbackQueries++;
            return new System.Drawing.Size(0, -5);
        });
        Assert.Equal((1, 1), clamped);
        Assert.Equal(1, fallbackQueries);

        var uninitialized = ctx.Device.ResolveDefaultViewportDimensions(() =>
        {
            fallbackQueries++;
            return new System.Drawing.Size(1280, 720);
        });
        Assert.Equal((1280, 720), uninitialized);
        Assert.Equal(2, fallbackQueries);

        // After Resize caches dimensions, repeated lookups must not query Control.ClientSize.
        ctx.Device.SetCachedViewportDimensions(1920, 1080);
        var cached1 = ctx.Device.ResolveDefaultViewportDimensions(() =>
        {
            fallbackQueries++;
            throw new InvalidOperationException("Fallback must not be queried when cached dimensions are set.");
        });
        var cached2 = ctx.Device.ResolveDefaultViewportDimensions(() =>
        {
            fallbackQueries++;
            throw new InvalidOperationException("Fallback must not be queried when cached dimensions are set.");
        });

        Assert.Equal((1920, 1080), cached1);
        Assert.Equal((1920, 1080), cached2);
        Assert.Equal(2, fallbackQueries);

        // After ReleaseDeviceResources, cached dimensions are cleared and fallback is used again.
        ctx.Device.ReleaseDeviceResources();
        var afterRelease = ctx.Device.ResolveDefaultViewportDimensions(() =>
        {
            fallbackQueries++;
            return new System.Drawing.Size(800, 600);
        });
        Assert.Equal((800, 600), afterRelease);
        Assert.Equal(3, fallbackQueries);
    }

    [Fact]
    public void RenderViewportOverlays_InvalidatesPipelineStateCacheOnlyWhenHostReportsUntrackedStateChanges()
    {
        // 1. No overlay host attached: cache stays intact.
        var ctx1 = CreateTestDevice();
        var vb = CreateStub<Buffer11>();
        ctx1.Device.SetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx1.Device.SetVertexBuffer(vb, 12, 0);
        Assert.Single(ctx1.Binder.PrimitiveTopologies);
        Assert.Single(ctx1.Binder.VertexBuffers);

        var rendererNoHost = new SharpRenderer(assets: null, viewportHost: null) { device = ctx1.Device };
        rendererNoHost.RenderViewportOverlays();

        ctx1.Device.SetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx1.Device.SetVertexBuffer(vb, 12, 0);
        Assert.Single(ctx1.Binder.PrimitiveTopologies);
        Assert.Single(ctx1.Binder.VertexBuffers);

        // 2. Host using tracked SharpDevice methods (default OverlaysMutateUntrackedPipelineState == false): cache stays intact.
        var trackedHost = new DefaultViewportHost();
        var rendererTracked = new SharpRenderer(assets: null, viewportHost: trackedHost) { device = ctx1.Device };
        rendererTracked.RenderViewportOverlays();
        Assert.Equal(1, trackedHost.RenderOverlaysCalls);

        ctx1.Device.SetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx1.Device.SetVertexBuffer(vb, 12, 0);
        Assert.Single(ctx1.Binder.PrimitiveTopologies);
        Assert.Single(ctx1.Binder.VertexBuffers);

        // 3. Host reporting untracked D3D11 state mutations: cache is invalidated once.
        var untrackedHost = new TestViewportHost(mutatesUntrackedState: true);
        var rendererUntracked = new SharpRenderer(assets: null, viewportHost: untrackedHost) { device = ctx1.Device };
        rendererUntracked.RenderViewportOverlays();
        Assert.Equal(1, untrackedHost.RenderOverlaysCalls);

        ctx1.Device.SetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx1.Device.SetVertexBuffer(vb, 12, 0);
        Assert.Equal(2, ctx1.Binder.PrimitiveTopologies.Count);
        Assert.Equal(2, ctx1.Binder.VertexBuffers.Count);
    }

    [Fact]
    public void GizmoBatchRenderer_RoutesLineInputAssemblerBindingsThroughSharpDevice()
    {
        var ctx = CreateTestDevice();
        var renderer = new SharpRenderer { device = ctx.Device };
        var basicBuf = CreateStub<Buffer11>();
        var gizmoVb = CreateStub<Buffer11>();
        renderer.basicBuffer = new ConstantBuffer<DefaultRenderData>(basicBuf);
        renderer.basicShader = CreateStubShader(ctx.Device, CreateStub<InputLayout>(), CreateStub<VertexShader>(), CreateStub<PixelShader>());
        SetAutoProperty(renderer._widgetRenderer, nameof(WidgetMeshRenderer.GizmoVertexBuffer), gizmoVb);

        var batchRenderer = new GizmoBatchRenderer();
        var gizmo = new HeadlessLineGizmo();

        batchRenderer.RenderGizmoBatch(renderer, [gizmo], sortByCameraDistance: false, isMovingGizmo: false);

        Assert.Equal(1, gizmo.MeshDrawCalls);
        Assert.Equal(1, gizmo.AxisLineDrawCalls);
        Assert.Contains(PrimitiveTopology.LineList, ctx.Binder.PrimitiveTopologies);
        Assert.Contains((gizmoVb, 12, 0), ctx.Binder.VertexBuffers);
    }

    [Fact]
    public void GizmoBatchRenderer_RestoresWireframeFillModeAndRasterState_OnNormalExit()
    {
        var ctx = CreateTestDevice();
        var rasterNoneWireframe = CreateStub<RasterizerState>();
        var rasterBackWireframe = CreateStub<RasterizerState>();
        ctx.Device.RegisterCachedRasterState(CullMode.None, FillMode.Wireframe, true, rasterNoneWireframe);
        ctx.Device.RegisterCachedRasterState(CullMode.Back, FillMode.Wireframe, true, rasterBackWireframe);

        ctx.Device.SetNormalFillMode(FillMode.Wireframe);
        ctx.Device.SetFillModeDefault();
        ctx.Device.ApplyRasterState();

        var renderer = new SharpRenderer { device = ctx.Device };
        var basicBuf = CreateStub<Buffer11>();
        var gizmoVb = CreateStub<Buffer11>();
        renderer.basicBuffer = new ConstantBuffer<DefaultRenderData>(basicBuf);
        renderer.basicShader = CreateStubShader(ctx.Device, CreateStub<InputLayout>(), CreateStub<VertexShader>(), CreateStub<PixelShader>());
        SetAutoProperty(renderer._widgetRenderer, nameof(WidgetMeshRenderer.GizmoVertexBuffer), gizmoVb);

        FillMode? meshFillMode = null;
        RasterizerState meshRasterState = null;
        FillMode? lineFillMode = null;
        RasterizerState lineRasterState = null;

        var gizmo = new HeadlessLineGizmo
        {
            OnDrawMesh = r =>
            {
                meshFillMode = r.device.CurrentFillMode;
                meshRasterState = r.device.CurrentRasterState;
            },
            OnDrawAxisLine = r =>
            {
                lineFillMode = r.device.CurrentFillMode;
                lineRasterState = r.device.CurrentRasterState;
            }
        };

        var batchRenderer = new GizmoBatchRenderer();
        batchRenderer.RenderGizmoBatch(renderer, [gizmo], sortByCameraDistance: false, isMovingGizmo: false);

        Assert.Equal(FillMode.Solid, meshFillMode);
        Assert.Same(ctx.RasterNone, meshRasterState);
        Assert.Equal(FillMode.Solid, lineFillMode);
        Assert.Same(ctx.RasterNone, lineRasterState);

        Assert.Equal(FillMode.Wireframe, ctx.Device.CurrentFillMode);
        Assert.Same(rasterNoneWireframe, ctx.Device.CurrentRasterState);
        Assert.Same(rasterNoneWireframe, ctx.Binder.RasterizerStates[^1]);
        Assert.Same(ctx.DefaultDepth, ctx.Device.CurrentDepthState);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[^1]);
    }

    [Fact]
    public void GizmoBatchRenderer_RestoresWireframeFillModeAndRasterState_WhenDrawThrows()
    {
        var ctx = CreateTestDevice();
        var rasterNoneWireframe = CreateStub<RasterizerState>();
        var rasterBackWireframe = CreateStub<RasterizerState>();
        ctx.Device.RegisterCachedRasterState(CullMode.None, FillMode.Wireframe, true, rasterNoneWireframe);
        ctx.Device.RegisterCachedRasterState(CullMode.Back, FillMode.Wireframe, true, rasterBackWireframe);

        ctx.Device.SetNormalFillMode(FillMode.Wireframe);
        ctx.Device.SetFillModeDefault();
        ctx.Device.ApplyRasterState();

        var renderer = new SharpRenderer { device = ctx.Device };
        var basicBuf = CreateStub<Buffer11>();
        renderer.basicBuffer = new ConstantBuffer<DefaultRenderData>(basicBuf);
        renderer.basicShader = CreateStubShader(ctx.Device, CreateStub<InputLayout>(), CreateStub<VertexShader>(), CreateStub<PixelShader>());

        FillMode? meshFillMode = null;
        RasterizerState meshRasterState = null;

        var gizmo = new HeadlessLineGizmo
        {
            OnDrawMesh = r =>
            {
                meshFillMode = r.device.CurrentFillMode;
                meshRasterState = r.device.CurrentRasterState;
                throw new InvalidOperationException("Simulated gizmo draw failure");
            }
        };

        var batchRenderer = new GizmoBatchRenderer();
        Assert.Throws<InvalidOperationException>((Action)(() =>
            batchRenderer.RenderGizmoBatch(renderer, [gizmo], sortByCameraDistance: false, isMovingGizmo: false)));

        Assert.Equal(FillMode.Solid, meshFillMode);
        Assert.Same(ctx.RasterNone, meshRasterState);

        Assert.Equal(FillMode.Wireframe, ctx.Device.CurrentFillMode);
        Assert.Same(rasterNoneWireframe, ctx.Device.CurrentRasterState);
        Assert.Same(rasterNoneWireframe, ctx.Binder.RasterizerStates[^1]);
        Assert.Same(ctx.DefaultDepth, ctx.Device.CurrentDepthState);
        Assert.Same(ctx.DefaultDepth, ctx.Binder.DepthStencilStates[^1]);
    }

    [Fact]
    public void SharpCamera_CachesViewAndProjectionMatrices_AndInvalidatesOnTransformOrLensMutations()
    {
        var camera = new SharpCamera
        {
            FieldOfView = MathUtil.DegreesToRadians(60f),
            AspectRatio = 16f / 9f,
            NearPlane = 0.1f,
            FarPlane = 5000f
        };

        // First reads compute once each.
        Matrix view1 = camera.ViewMatrix;
        Matrix proj1 = camera.ProjectionMatrix;
        Matrix bigProj1 = camera.BiggerFovProjectionMatrix;
        Assert.Equal(1, camera.ViewMatrixComputeCount);
        Assert.Equal(1, camera.ProjectionMatrixComputeCount);
        Assert.Equal(1, camera.BiggerFovProjectionMatrixComputeCount);

        // Repeated reads reuse cached matrices without recomputing.
        Assert.Equal(view1, camera.ViewMatrix);
        Assert.Equal(proj1, camera.ProjectionMatrix);
        Assert.Equal(bigProj1, camera.BiggerFovProjectionMatrix);
        Assert.Equal(1, camera.ViewMatrixComputeCount);
        Assert.Equal(1, camera.ProjectionMatrixComputeCount);
        Assert.Equal(1, camera.BiggerFovProjectionMatrixComputeCount);

        // Equal lens assignments (e.g., per-frame fog FarPlane write) do not invalidate caches.
        camera.FieldOfView = MathUtil.DegreesToRadians(60f);
        camera.AspectRatio = 16f / 9f;
        camera.NearPlane = 0.1f;
        camera.FarPlane = 5000f;
        _ = camera.ProjectionMatrix;
        _ = camera.BiggerFovProjectionMatrix;
        Assert.Equal(1, camera.ProjectionMatrixComputeCount);
        Assert.Equal(1, camera.BiggerFovProjectionMatrixComputeCount);

        // Transform mutation invalidates ONLY ViewMatrix.
        camera.SetPosition(new Vector3(10f, 20f, 30f));
        Matrix view2 = camera.ViewMatrix;
        Assert.NotEqual(view1, view2);
        Assert.Equal(2, camera.ViewMatrixComputeCount);
        _ = camera.ProjectionMatrix;
        _ = camera.BiggerFovProjectionMatrix;
        Assert.Equal(1, camera.ProjectionMatrixComputeCount);
        Assert.Equal(1, camera.BiggerFovProjectionMatrixComputeCount);

        // Rotation mutation invalidates ONLY ViewMatrix.
        camera.Yaw = 45f;
        Matrix view3 = camera.ViewMatrix;
        Assert.NotEqual(view2, view3);
        Assert.Equal(3, camera.ViewMatrixComputeCount);
        Assert.Equal(1, camera.ProjectionMatrixComputeCount);

        // Deferred AddPitch + Update invalidates ViewMatrix upon Update.
        camera.AddPitch(30f);
        camera.Update();
        Matrix view4 = camera.ViewMatrix;
        Assert.NotEqual(view3, view4);
        Assert.Equal(4, camera.ViewMatrixComputeCount);

        // Lens mutation invalidates ONLY ProjectionMatrix and BiggerFovProjectionMatrix (not ViewMatrix).
        camera.FarPlane = 2000f;
        Matrix proj2 = camera.ProjectionMatrix;
        Matrix bigProj2 = camera.BiggerFovProjectionMatrix;
        Assert.NotEqual(proj1, proj2);
        Assert.NotEqual(bigProj1, bigProj2);
        Assert.Equal(2, camera.ProjectionMatrixComputeCount);
        Assert.Equal(2, camera.BiggerFovProjectionMatrixComputeCount);
        _ = camera.ViewMatrix;
        Assert.Equal(4, camera.ViewMatrixComputeCount);

        camera.AspectRatio = 4f / 3f;
        Assert.NotEqual(proj2, camera.ProjectionMatrix);
        Assert.NotEqual(bigProj2, camera.BiggerFovProjectionMatrix);
        Assert.Equal(3, camera.ProjectionMatrixComputeCount);
        Assert.Equal(3, camera.BiggerFovProjectionMatrixComputeCount);

        camera.FieldOfView = MathUtil.DegreesToRadians(75f);
        _ = camera.ProjectionMatrix;
        _ = camera.BiggerFovProjectionMatrix;
        Assert.Equal(4, camera.ProjectionMatrixComputeCount);
        Assert.Equal(4, camera.BiggerFovProjectionMatrixComputeCount);

        camera.NearPlane = 0.5f;
        _ = camera.ProjectionMatrix;
        _ = camera.BiggerFovProjectionMatrix;
        Assert.Equal(5, camera.ProjectionMatrixComputeCount);
        Assert.Equal(5, camera.BiggerFovProjectionMatrixComputeCount);
    }

    [Fact]
    public void AssetRenderer_GetJspRenderAdaptersSnapshot_PreservesLinkedListOrder_ReusesSnapshot_AndAvoidsSteadyStateLookups()
    {
        var assetRenderer = new AssetRenderer();

        Assert.Empty(assetRenderer.GetJspRenderAdaptersSnapshot());
        Assert.Equal(0, assetRenderer.JspRenderAdaptersSnapshotRebuilds);
        Assert.Equal(0, assetRenderer.JspRenderAdapterLookupCount);

        var jsp1 = CreateStub<AssetJSP>();
        jsp1.assetID = 0x6001u;
        var jsp2 = CreateStub<AssetJSP>();
        jsp2.assetID = 0x6002u;
        var jsp3 = CreateStub<AssetJSP>();
        jsp3.assetID = 0x6003u;

        assetRenderer.AddToRenderableAssets(jsp1);
        assetRenderer.AddToRenderableAssets(jsp2);
        assetRenderer.AddToRenderableAssets(jsp3);

        var snapshot1 = assetRenderer.GetJspRenderAdaptersSnapshot();
        Assert.Equal(1, assetRenderer.JspRenderAdaptersSnapshotRebuilds);
        Assert.Equal(0, assetRenderer.JspRenderAdapterLookupCount);
        Assert.Equal([jsp3, jsp2, jsp1], snapshot1.Select(static a => a.JspAsset).ToArray());
        Assert.Equal(assetRenderer.GetRenderableJSPsSnapshot().ToArray(), snapshot1.Select(static a => a.JspAsset).ToArray());

        // Steady-state calls reuse the cached snapshot with zero rebuilds and zero dictionary lookups.
        for (int i = 0; i < 5; i++)
        {
            var repeated = assetRenderer.GetJspRenderAdaptersSnapshot();
            Assert.Equal(snapshot1.Length, repeated.Length);
            for (int j = 0; j < snapshot1.Length; j++)
                Assert.Same(snapshot1[j], repeated[j]);
        }
        Assert.Equal(1, assetRenderer.JspRenderAdaptersSnapshotRebuilds);
        Assert.Equal(0, assetRenderer.JspRenderAdapterLookupCount);

        // Hot callers (RecalculateAllMatrices, picking) iterate the cached snapshot with zero adapter lookups.
        assetRenderer.RecalculateAllMatrices(null);
        Assert.Equal(0, assetRenderer.JspRenderAdapterLookupCount);

        // Re-inserting jsp1 moves it to the head of the LinkedList and invalidates the snapshot.
        assetRenderer.AddToRenderableAssets(jsp1);
        var snapshot2 = assetRenderer.GetJspRenderAdaptersSnapshot();
        Assert.Equal(2, assetRenderer.JspRenderAdaptersSnapshotRebuilds);
        Assert.Equal([jsp1, jsp3, jsp2], snapshot2.Select(static a => a.JspAsset).ToArray());
        Assert.Equal(assetRenderer.GetRenderableJSPsSnapshot().ToArray(), snapshot2.Select(static a => a.JspAsset).ToArray());

        // Removing jsp3 invalidates and preserves remaining order.
        assetRenderer.RemoveFromRenderableAssets(jsp3);
        var snapshot3 = assetRenderer.GetJspRenderAdaptersSnapshot();
        Assert.Equal(3, assetRenderer.JspRenderAdaptersSnapshotRebuilds);
        Assert.Equal([jsp1, jsp2], snapshot3.Select(static a => a.JspAsset).ToArray());

        // GetJspRenderAdapter still works for external callers and returns the same registered adapter instance.
        var lookedUp = assetRenderer.GetJspRenderAdapter(jsp1);
        Assert.Same(snapshot3[0], lookedUp);
        Assert.Equal(1, assetRenderer.JspRenderAdapterLookupCount);
        Assert.Equal(3, assetRenderer.JspRenderAdaptersSnapshotRebuilds);

        // Creating a brand-new adapter via GetJspRenderAdapter marks the snapshot dirty.
        var unregisteredJsp = CreateStub<AssetJSP>();
        unregisteredJsp.assetID = 0x6099u;
        var created = assetRenderer.GetJspRenderAdapter(unregisteredJsp);
        Assert.NotNull(created);
        Assert.Same(unregisteredJsp, created.JspAsset);
        _ = assetRenderer.GetJspRenderAdaptersSnapshot();
        Assert.Equal(4, assetRenderer.JspRenderAdaptersSnapshotRebuilds);
    }

    [Fact]
    public void JspRenderAdapter_CachesModelAndNodeInfos_InvalidatesOnVersionChangesAndInstanceSwaps()
    {
        var jsp = CreateStub<AssetJSP>();
        jsp.assetID = 0x7001u;
        jsp.assetType = AssetType.JSP;

        var registry1 = new GpuResourceRegistry();
        var registry2 = new GpuResourceRegistry();
        var assets1 = new AssetRenderer(gpuResources: registry1);
        var assets2 = new AssetRenderer(gpuResources: registry2);
        var adapter = new JspRenderAdapter(jsp, registry1);

        var model1 = new RenderWareModelFile(null, Array.Empty<RenderWareFile.RWSection>());
        var model2 = new RenderWareModelFile(null, Array.Empty<RenderWareFile.RWSection>());
        var modelOther = new RenderWareModelFile(null, Array.Empty<RenderWareFile.RWSection>());
        registry1.SetModel(jsp.assetID, model1);
        registry2.SetModel(jsp.assetID, modelOther);

        // Null inputs return null safely.
        Assert.Null(adapter.ResolveModel(null));
        Assert.Null(adapter.ResolveNodeInfos(null));

        // First model resolve queries registry1 once; steady-state calls hit cache with zero lookups.
        Assert.Same(model1, adapter.ResolveModel(registry1));
        Assert.Equal(1, registry1.ModelLookupCount);
        for (int i = 0; i < 5; i++)
        {
            Assert.Same(model1, adapter.ResolveModel(registry1));
            Assert.Same(model1, adapter.GetRenderWareModelFile(assets1));
        }
        Assert.Equal(1, registry1.ModelLookupCount);

        // Updating the model increments ModelVersion and invalidates the cache.
        registry1.SetModel(jsp.assetID, model2);
        Assert.Same(model2, adapter.ResolveModel(registry1));
        Assert.Equal(2, registry1.ModelLookupCount);
        Assert.Same(model2, adapter.ResolveModel(registry1));
        Assert.Equal(2, registry1.ModelLookupCount);

        // Swapping to a different GpuResourceRegistry instance invalidates even if ModelVersion matches.
        Assert.Same(modelOther, adapter.ResolveModel(registry2));
        Assert.Equal(1, registry2.ModelLookupCount);
        Assert.Same(modelOther, adapter.ResolveModel(registry2));
        Assert.Equal(1, registry2.ModelLookupCount);

        // Swapping back to registry1 re-queries registry1 and caches again.
        Assert.Same(model2, adapter.ResolveModel(registry1));
        Assert.Equal(3, registry1.ModelLookupCount);

        // Releasing the model increments ModelVersion and caches null on subsequent hits.
        registry1.ReleaseModel(jsp.assetID);
        Assert.Null(adapter.ResolveModel(registry1));
        Assert.Equal(4, registry1.ModelLookupCount);
        Assert.Null(adapter.ResolveModel(registry1));
        Assert.Equal(4, registry1.ModelLookupCount);

        // Node-info caching: first resolve queries once; steady-state calls hit cache with zero lookups.
        var nodeInfos1 = new[] { new xJSPNodeInfo { sortOrder = 0 } };
        var nodeInfos2 = new[] { new xJSPNodeInfo { sortOrder = 2 } };
        var nodeInfosOther = new[] { new xJSPNodeInfo { sortOrder = 1 } };

        int initialVersion = assets1.JspNodeInfosVersion;
        assets1.AddToJspNodeInfos(jsp.assetID, nodeInfos1);
        Assert.Equal(initialVersion + 1, assets1.JspNodeInfosVersion);
        assets2.AddToJspNodeInfos(jsp.assetID, nodeInfosOther);

        Assert.Same(nodeInfos1, adapter.ResolveNodeInfos(assets1));
        Assert.Equal(1, assets1.JspNodeInfoLookupCount);
        for (int i = 0; i < 5; i++)
            Assert.Same(nodeInfos1, adapter.ResolveNodeInfos(assets1));
        Assert.Equal(1, assets1.JspNodeInfoLookupCount);

        // Replacing node info increments JspNodeInfosVersion and invalidates the cache.
        assets1.AddToJspNodeInfos(jsp.assetID, nodeInfos2);
        Assert.Equal(initialVersion + 2, assets1.JspNodeInfosVersion);
        Assert.Same(nodeInfos2, adapter.ResolveNodeInfos(assets1));
        Assert.Equal(2, assets1.JspNodeInfoLookupCount);
        Assert.Same(nodeInfos2, adapter.ResolveNodeInfos(assets1));
        Assert.Equal(2, assets1.JspNodeInfoLookupCount);

        // Swapping AssetRenderer instance invalidates node-info cache.
        Assert.Same(nodeInfosOther, adapter.ResolveNodeInfos(assets2));
        Assert.Equal(1, assets2.JspNodeInfoLookupCount);
        Assert.Same(nodeInfosOther, adapter.ResolveNodeInfos(assets2));
        Assert.Equal(1, assets2.JspNodeInfoLookupCount);

        // Removing node info increments JspNodeInfosVersion and caches null on steady-state reads.
        assets1.RemoveFromJspNodeInfos(jsp.assetID);
        Assert.Equal(initialVersion + 3, assets1.JspNodeInfosVersion);
        Assert.Null(adapter.ResolveNodeInfos(assets1));
        Assert.Equal(3, assets1.JspNodeInfoLookupCount);
        Assert.Null(adapter.ResolveNodeInfos(assets1));
        Assert.Equal(3, assets1.JspNodeInfoLookupCount);

        // ReleaseGpuResources clears the adapter's cached model slot.
        registry2.SetModel(jsp.assetID, new RenderWareModelFile(null, Array.Empty<RenderWareFile.RWSection>()));
        _ = adapter.ResolveModel(registry2);
        int lookupsBeforeRelease = registry2.ModelLookupCount;
        adapter.ReleaseGpuResources();
        _ = adapter.ResolveModel(registry2);
        Assert.Equal(lookupsBeforeRelease + 1, registry2.ModelLookupCount);
    }

    [Fact]
    public void SharpCamera_CachesViewProjectionAndFrustum_AndInvalidatesOnTransformLensOrFarPlaneChanges()
    {
        float fov = MathUtil.DegreesToRadians(60f);
        float aspect = 16f / 9f;
        float nearPlane = 0.1f;
        float farPlane = 5000f;

        var camera = new SharpCamera
        {
            FieldOfView = fov,
            AspectRatio = aspect,
            NearPlane = nearPlane,
            FarPlane = farPlane
        };

        // First call computes ViewProjection and Frustum once each and matches manual multiplication.
        camera.GetViewProjectionAndFrustum(farPlane, out Matrix vp1, out BoundingFrustum frustum1);
        Assert.Equal(1, camera.ViewProjectionComputeCount);
        Assert.Equal(1, camera.FrustumComputeCount);
        Assert.Equal(camera.ViewMatrix * camera.GetProjectionMatrix(farPlane), vp1);
        Assert.Equal(new BoundingFrustum(camera.ViewMatrix * camera.GetBiggerFovProjectionMatrix(farPlane)), frustum1);

        // Repeated stationary reads reuse cached values with zero recomputations.
        for (int i = 0; i < 5; i++)
        {
            camera.GetViewProjectionAndFrustum(farPlane, out Matrix vpRepeat, out BoundingFrustum frustumRepeat);
            Assert.Equal(vp1, vpRepeat);
            Assert.Equal(frustum1, frustumRepeat);
        }
        Assert.Equal(1, camera.ViewProjectionComputeCount);
        Assert.Equal(1, camera.FrustumComputeCount);

        // Equal lens writes do not invalidate cached ViewProjection or Frustum.
        camera.FieldOfView = fov;
        camera.AspectRatio = aspect;
        camera.NearPlane = nearPlane;
        camera.FarPlane = farPlane;
        camera.GetViewProjectionAndFrustum(farPlane, out Matrix vpAfterNoOp, out BoundingFrustum frustumAfterNoOp);
        Assert.Equal(vp1, vpAfterNoOp);
        Assert.Equal(frustum1, frustumAfterNoOp);
        Assert.Equal(1, camera.ViewProjectionComputeCount);
        Assert.Equal(1, camera.FrustumComputeCount);

        // Simulating UI frame overwriting SharpRenderer.viewProjection with an orthographic matrix:
        // next 3D frame reads cached 3D transforms from SharpCamera with zero recomputations.
        var renderer = new SharpRenderer { Camera = camera };
        renderer.viewProjection = Matrix.OrthoOffCenterRH(0, 640, -480, 0, -camera.FarPlane, camera.FarPlane);
        Assert.NotEqual(vp1, renderer.viewProjection);
        camera.GetViewProjectionAndFrustum(farPlane, out renderer.viewProjection, out renderer.frustum);
        Assert.Equal(vp1, renderer.viewProjection);
        Assert.Equal(frustum1, renderer.frustum);
        Assert.Equal(1, camera.ViewProjectionComputeCount);
        Assert.Equal(1, camera.FrustumComputeCount);

        // Transform mutations invalidate both ViewProjection and Frustum.
        camera.SetPosition(new Vector3(15f, -5f, 25f));
        camera.GetViewProjectionAndFrustum(farPlane, out Matrix vpPos, out BoundingFrustum frustumPos);
        Assert.NotEqual(vp1, vpPos);
        Assert.NotEqual(frustum1, frustumPos);
        Assert.Equal(2, camera.ViewProjectionComputeCount);
        Assert.Equal(2, camera.FrustumComputeCount);

        camera.Yaw = 35f;
        camera.GetViewProjectionAndFrustum(farPlane, out Matrix vpYaw, out BoundingFrustum frustumYaw);
        Assert.NotEqual(vpPos, vpYaw);
        Assert.NotEqual(frustumPos, frustumYaw);
        Assert.Equal(3, camera.ViewProjectionComputeCount);
        Assert.Equal(3, camera.FrustumComputeCount);

        camera.AddPitch(20f);
        camera.Update();
        camera.GetViewProjectionAndFrustum(farPlane, out Matrix vpPitch, out BoundingFrustum frustumPitch);
        Assert.NotEqual(vpYaw, vpPitch);
        Assert.NotEqual(frustumYaw, frustumPitch);
        Assert.Equal(4, camera.ViewProjectionComputeCount);
        Assert.Equal(4, camera.FrustumComputeCount);

        // Fog-clamped effectiveFarPlane switch recomputes once and caches the override far plane.
        float fogFarPlane = 750f;
        camera.GetViewProjectionAndFrustum(fogFarPlane, out Matrix vpFog, out BoundingFrustum frustumFog);
        Assert.NotEqual(vpPitch, vpFog);
        Assert.Equal(camera.ViewMatrix * camera.GetProjectionMatrix(fogFarPlane), vpFog);
        Assert.Equal(new BoundingFrustum(camera.ViewMatrix * camera.GetBiggerFovProjectionMatrix(fogFarPlane)), frustumFog);
        Assert.Equal(5, camera.ViewProjectionComputeCount);
        Assert.Equal(5, camera.FrustumComputeCount);

        camera.GetViewProjectionAndFrustum(fogFarPlane, out Matrix vpFogRepeat, out BoundingFrustum frustumFogRepeat);
        Assert.Equal(vpFog, vpFogRepeat);
        Assert.Equal(frustumFog, frustumFogRepeat);
        Assert.Equal(5, camera.ViewProjectionComputeCount);
        Assert.Equal(5, camera.FrustumComputeCount);

        // Lens mutations invalidate both ViewProjection and Frustum.
        camera.FieldOfView = MathUtil.DegreesToRadians(75f);
        camera.GetViewProjectionAndFrustum(fogFarPlane, out _, out _);
        Assert.Equal(6, camera.ViewProjectionComputeCount);
        Assert.Equal(6, camera.FrustumComputeCount);

        camera.AspectRatio = 4f / 3f;
        camera.GetViewProjectionAndFrustum(fogFarPlane, out _, out _);
        Assert.Equal(7, camera.ViewProjectionComputeCount);
        Assert.Equal(7, camera.FrustumComputeCount);

        camera.NearPlane = 0.5f;
        camera.GetViewProjectionAndFrustum(fogFarPlane, out _, out _);
        Assert.Equal(8, camera.ViewProjectionComputeCount);
        Assert.Equal(8, camera.FrustumComputeCount);

        camera.FarPlane = 8000f;
        camera.GetViewProjectionAndFrustum(fogFarPlane, out _, out _);
        Assert.Equal(9, camera.ViewProjectionComputeCount);
        Assert.Equal(9, camera.FrustumComputeCount);
    }

    [Theory]
    [InlineData(10f, 10f)]
    [InlineData(10f, 0f)]
    [InlineData(10f, -50f)]
    [InlineData(10f, float.NaN)]
    [InlineData(10f, float.PositiveInfinity)]
    [InlineData(10f, float.NegativeInfinity)]
    public void SharpCamera_GetViewProjectionAndFrustum_InvalidOrNonFiniteFarPlane_CachesFiniteFallback(
        float nearPlane, float invalidFarPlane)
    {
        float fov = MathUtil.DegreesToRadians(60f);
        float aspect = 16f / 9f;
        float cameraFarPlane = 50000f;

        var camera = new SharpCamera
        {
            FieldOfView = fov,
            AspectRatio = aspect,
            NearPlane = nearPlane,
            FarPlane = cameraFarPlane
        };

        float expectedSafeFar = MathF.Max(SharpCamera.DEFAULT_FAR_PLANE, nearPlane + 1f);
        Matrix expectedVp = camera.ViewMatrix * Matrix.PerspectiveFovRH(fov, aspect, nearPlane, expectedSafeFar);
        var expectedFrustum = new BoundingFrustum(camera.ViewMatrix * Matrix.PerspectiveFovRH(1.3f * fov, aspect, nearPlane, expectedSafeFar));

        camera.GetViewProjectionAndFrustum(invalidFarPlane, out Matrix vp1, out BoundingFrustum frustum1);
        camera.GetViewProjectionAndFrustum(invalidFarPlane, out Matrix vp2, out BoundingFrustum frustum2);

        Assert.Equal(expectedVp, vp1);
        Assert.Equal(expectedFrustum, frustum1);
        Assert.Equal(vp1, vp2);
        Assert.Equal(frustum1, frustum2);
        Assert.Equal(1, camera.ViewProjectionComputeCount);
        Assert.Equal(1, camera.FrustumComputeCount);
        Assert.Equal(cameraFarPlane, camera.FarPlane);

        for (int r = 0; r < 4; r++)
            for (int c = 0; c < 4; c++)
                Assert.True(float.IsFinite(vp1[r, c]));

        Plane[] planes = [frustum1.Left, frustum1.Right, frustum1.Top, frustum1.Bottom, frustum1.Near, frustum1.Far];
        foreach (Plane p in planes)
        {
            Assert.True(float.IsFinite(p.Normal.X));
            Assert.True(float.IsFinite(p.Normal.Y));
            Assert.True(float.IsFinite(p.Normal.Z));
            Assert.True(float.IsFinite(p.D));
        }
    }
}
