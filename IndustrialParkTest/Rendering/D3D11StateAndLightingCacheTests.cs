using IndustrialPark;
using IndustrialPark.Rendering.RenderData;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.Rendering;
using Buffer11 = SharpDX.Direct3D11.Buffer;
using DxTextureAddressMode = SharpDX.Direct3D11.TextureAddressMode;

namespace IndustrialParkTest.Rendering;

public class D3D11StateAndLightingCacheTests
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

    private sealed class TrackingDisposableSamplerState : SamplerState
    {
        public bool WasDisposed { get; private set; }

        public TrackingDisposableSamplerState()
            : base(IntPtr.Zero)
        {
        }

        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
        }
    }

    private sealed class TestWidgetAdapter : IAssetRenderAdapter
    {
        private readonly Action<SharpRenderer> _onDraw;

        public TestWidgetAdapter(uint id, bool isSelected, Action<SharpRenderer> onDraw)
        {
            AssetID = id;
            IsSelected = isSelected;
            _onDraw = onDraw;
        }

        public uint AssetID { get; }
        public object TargetAsset => null;
        public bool IsSelected { get; }
        public bool IsJsp => false;
        public bool IsWidget => true;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public bool IsUIAsset => false;
        public Matrix World => Matrix.Identity;

        public void CalculateTransformation(SharpRenderer renderer) { }
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) => _onDraw(renderer);
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
    }

    private static T CreateStub<T>() where T : class =>
        (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static ShaderResourceView CreateTaggedSrv(SharpDevice.SamplerSettings? settings)
    {
        var srv = CreateStub<ShaderResourceView>();
        if (settings.HasValue)
            srv.Tag = settings.Value;
        return srv;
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

    private static ConstantBuffer<T> CreateStubConstantBuffer<T>(Buffer11 backingBuffer) where T : unmanaged
    {
        var cb = CreateStub<ConstantBuffer<T>>();
        var bufferField = typeof(ConstantBuffer<T>).GetField("_buffer", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(bufferField);
        bufferField.SetValue(cb, backingBuffer);
        return cb;
    }

    private static void SetAutoProperty<T>(object target, string propertyName, T value)
    {
        var prop = target.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(prop);
        prop.SetValue(target, value);
    }

    private static (
        SharpRenderer Renderer,
        SharpDevice Device,
        RecordingPipelineStateBinder Binder,
        RasterizerState SolidRaster,
        RasterizerState WireframeRaster,
        DepthStencilState DefaultDepth,
        DepthStencilState ReadOnlyDepth,
        Buffer11 BasicBufferBacking,
        Buffer11 TintedBufferBacking,
        SharpShader BasicShader,
        SharpShader TintedShader) CreateWidgetTestHarness()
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

        var solidRaster = CreateStub<RasterizerState>();
        var wireframeRaster = CreateStub<RasterizerState>();
        var wrapSampler = CreateStub<SamplerState>();
        device.RegisterCachedRasterState(CullMode.None, FillMode.Solid, true, solidRaster);
        device.RegisterCachedRasterState(CullMode.None, FillMode.Wireframe, true, wireframeRaster);
        device.RegisterCachedSamplerState(
            new SharpDevice.SamplerSettings(DxTextureAddressMode.Wrap, DxTextureAddressMode.Wrap),
            anisotropic: false,
            maximumAnisotropy: 1,
            wrapSampler);

        var basicShader = CreateStubShader(device, CreateStub<InputLayout>(), CreateStub<VertexShader>(), CreateStub<PixelShader>());
        var tintedShader = CreateStubShader(device, CreateStub<InputLayout>(), CreateStub<VertexShader>(), CreateStub<PixelShader>());
        var basicBufferBacking = CreateStub<Buffer11>();
        var tintedBufferBacking = CreateStub<Buffer11>();

        var renderer = new SharpRenderer
        {
            device = device,
            basicShader = basicShader,
            tintedShader = tintedShader,
            basicBuffer = CreateStubConstantBuffer<DefaultRenderData>(basicBufferBacking),
            tintedBuffer = CreateStubConstantBuffer<UvAnimRenderData>(tintedBufferBacking),
            viewProjection = Matrix.Identity
        };

        return (
            renderer,
            device,
            binder,
            solidRaster,
            wireframeRaster,
            defaultDepth,
            readOnlyDepth,
            basicBufferBacking,
            tintedBufferBacking,
            basicShader,
            tintedShader);
    }

    [Fact]
    public void ShaderPipelineManager_FrameLightingCache_SkipsCreateAndUploadWhenUnchanged_AndResetsOnChangeOrReset()
    {
        using var pipeline = new ShaderPipelineManager();
        var fog1 = new SceneFogState(0x100u, new Vector4(0.2f, 0.3f, 0.4f, 1f), Vector4.One, 10f, 500f);
        var fog2 = fog1 with { EndDistance = 750f };
        var lightKit1 = new SceneLightKitState(0x200u, [new SceneLightEntry(2, 1f, 0.8f, 0.6f, 1f, new Vector3(0f, -1f, 0f))]);
        var lightKit2 = new SceneLightKitState(0x201u, [new SceneLightEntry(1, 0.4f, 0.4f, 0.4f, 1f, Vector3.Zero)]);

        int createCount = 0;
        var uploads = new List<FrameRenderData>();

        FrameLightingData CreateCounting(SceneFogState? fog, bool fogHidden, SceneLightKitState lkit, bool lkitHidden)
        {
            createCount++;
            return FrameLightingData.Create(fog, fogHidden, lkit, lkitHidden);
        }

        // Initial miss populates cache and uploads once.
        Assert.True(pipeline.TryUpdateFrameLighting(fog1, fogHidden: false, lightKit1, lightKitHidden: false, out var first, uploads.Add, CreateCounting));
        Assert.Equal(1, createCount);
        Assert.Single(uploads);
        Assert.True(first.FogEnable);
        Assert.True(first.LightingAllowed);

        // Identical key hits cache: zero Create calls and zero uploads.
        Assert.False(pipeline.TryUpdateFrameLighting(fog1, fogHidden: false, lightKit1, lightKitHidden: false, out var cached, uploads.Add, CreateCounting));
        Assert.Equal(1, createCount);
        Assert.Single(uploads);
        Assert.Equal(first.FogEnd, cached.FogEnd);
        Assert.Equal(first.DirectionalLightCount, cached.DirectionalLightCount);

        // Changing fog value misses cache.
        Assert.True(pipeline.TryUpdateFrameLighting(fog2, fogHidden: false, lightKit1, lightKitHidden: false, out var afterFogChange, uploads.Add, CreateCounting));
        Assert.Equal(2, createCount);
        Assert.Equal(2, uploads.Count);
        Assert.Equal(750f, afterFogChange.FogEnd);

        // Changing fogHidden misses cache.
        Assert.True(pipeline.TryUpdateFrameLighting(fog2, fogHidden: true, lightKit1, lightKitHidden: false, out var afterFogHidden, uploads.Add, CreateCounting));
        Assert.Equal(3, createCount);
        Assert.Equal(3, uploads.Count);
        Assert.False(afterFogHidden.FogEnable);

        // Changing lightKit misses cache.
        Assert.True(pipeline.TryUpdateFrameLighting(fog2, fogHidden: true, lightKit2, lightKitHidden: false, out _, uploads.Add, CreateCounting));
        Assert.Equal(4, createCount);
        Assert.Equal(4, uploads.Count);

        // Changing lightKitHidden misses cache.
        Assert.True(pipeline.TryUpdateFrameLighting(fog2, fogHidden: true, lightKit2, lightKitHidden: true, out var afterLkitHidden, uploads.Add, CreateCounting));
        Assert.Equal(5, createCount);
        Assert.Equal(5, uploads.Count);
        Assert.False(afterLkitHidden.LightingAllowed);

        // ResetSubsetBufferCaches forces re-upload on identical state.
        pipeline.ResetSubsetBufferCaches();
        Assert.True(pipeline.TryUpdateFrameLighting(fog2, fogHidden: true, lightKit2, lightKitHidden: true, out _, uploads.Add, CreateCounting));
        Assert.Equal(6, createCount);
        Assert.Equal(6, uploads.Count);

        // Dispose also clears the frame-lighting cache.
        pipeline.Dispose();
        Assert.True(pipeline.TryUpdateFrameLighting(fog2, fogHidden: true, lightKit2, lightKitHidden: true, out _, uploads.Add, CreateCounting));
        Assert.Equal(7, createCount);
        Assert.Equal(7, uploads.Count);
    }

    [Fact]
    public void SharpRenderer_HandleDeviceLoss_ClearsFrameLightingCache()
    {
        using var renderer = new SharpRenderer();
        var fog = new SceneFogState(0x300u, Vector4.One, Vector4.Zero, 5f, 100f);
        int uploadCount = 0;

        Assert.True(renderer._shaderPipeline.TryUpdateFrameLighting(fog, false, null, false, out _, _ => uploadCount++));
        Assert.False(renderer._shaderPipeline.TryUpdateFrameLighting(fog, false, null, false, out _, _ => uploadCount++));
        Assert.Equal(1, uploadCount);

        renderer.HandleDeviceLoss(DxgiDeviceLossKind.DeviceReset);

        Assert.True(renderer._shaderPipeline.TryUpdateFrameLighting(fog, false, null, false, out _, _ => uploadCount++));
        Assert.Equal(2, uploadCount);
    }

    [Fact]
    public void SharpSubSet_CachesResolvedSamplerSettingsOnTextureAssignment()
    {
        var defaultSettings = new SharpDevice.SamplerSettings(TextureAddressMode.Wrap, TextureAddressMode.Wrap);
        var clampMirror = new SharpDevice.SamplerSettings(TextureAddressMode.Clamp, TextureAddressMode.Mirror);
        var mirrorBorder = new SharpDevice.SamplerSettings(TextureAddressMode.Mirror, TextureAddressMode.Border);
        var borderClamp = new SharpDevice.SamplerSettings(TextureAddressMode.Border, TextureAddressMode.Clamp);
        var clampClamp = new SharpDevice.SamplerSettings(TextureAddressMode.Clamp, TextureAddressMode.Clamp);

        var diffuseSrv = CreateTaggedSrv(clampMirror);
        var subset = new SharpSubSet(0, 3, diffuseSrv);

        Assert.Equal(clampMirror, subset.DiffuseSamplerSettings);
        Assert.Equal(defaultSettings, subset.LightmapSamplerSettings);
        Assert.Equal(defaultSettings, subset.DualTextureSamplerSettings);
        Assert.Equal(defaultSettings, subset.JspDualTextureSamplerSettings);

        subset.Lightmap = CreateTaggedSrv(mirrorBorder);
        subset.DualTextureMap = CreateTaggedSrv(borderClamp);
        subset.JspDualTextureMap = CreateTaggedSrv(clampClamp);

        Assert.Equal(mirrorBorder, subset.LightmapSamplerSettings);
        Assert.Equal(borderClamp, subset.DualTextureSamplerSettings);
        Assert.Equal(clampClamp, subset.JspDualTextureSamplerSettings);

        // Clearing or assigning an untagged SRV resets cached settings to Wrap/Wrap.
        subset.DiffuseMap = null;
        subset.Lightmap = CreateTaggedSrv(null);
        subset.DualTextureMap = null;
        subset.JspDualTextureMap = CreateTaggedSrv(null);

        Assert.Equal(defaultSettings, subset.DiffuseSamplerSettings);
        Assert.Equal(defaultSettings, subset.LightmapSamplerSettings);
        Assert.Equal(defaultSettings, subset.DualTextureSamplerSettings);
        Assert.Equal(defaultSettings, subset.JspDualTextureSamplerSettings);

        // ResolveSamplerSettings remains backward compatible for fallback textures.
        Assert.Equal(clampMirror, RenderWareModelFile.ResolveSamplerSettings(diffuseSrv));
        Assert.Equal(defaultSettings, RenderWareModelFile.ResolveSamplerSettings(null));
    }

    [Fact]
    public void D3D11StateCache_FlatSamplerTable_ServesActiveHitsWithoutDictionaryProbes_AndHandlesAnisotropySwitchAndDispose()
    {
        using var cache = new D3D11StateCache();
        var wrap = new SharpDevice.SamplerSettings(TextureAddressMode.Wrap, TextureAddressMode.Wrap);
        var clamp = new SharpDevice.SamplerSettings(TextureAddressMode.Clamp, TextureAddressMode.Clamp);

        var linearWrap = new TrackingDisposableSamplerState();
        var linearClamp = new TrackingDisposableSamplerState();
        var anisoWrap = new TrackingDisposableSamplerState();
        var replacementAnisoWrap = new TrackingDisposableSamplerState();

        cache.RegisterCachedSamplerState(wrap, anisotropic: false, maximumAnisotropy: 1, linearWrap);
        cache.RegisterCachedSamplerState(clamp, anisotropic: false, maximumAnisotropy: 1, linearClamp);
        cache.RegisterCachedSamplerState(wrap, anisotropic: true, maximumAnisotropy: 8, anisoWrap);

        // First lookup populates the flat table from _samplerStates.
        Assert.Same(linearWrap, cache.GetOrCreateSamplerState(null, wrap, anisotropic: false, maximumAnisotropy: 1));
        Assert.Equal(1, cache.SamplerDictionaryLookupCount);

        // Repeated lookups for active (false, 1) hit flat table with zero additional dictionary probes.
        for (int i = 0; i < 10; i++)
            Assert.Same(linearWrap, cache.GetOrCreateSamplerState(null, wrap, anisotropic: false, maximumAnisotropy: 1));
        Assert.Equal(1, cache.SamplerDictionaryLookupCount);

        // Second address mode under same active anisotropy probes once, then hits flat table.
        Assert.Same(linearClamp, cache.GetOrCreateSamplerState(null, clamp, anisotropic: false, maximumAnisotropy: 1));
        Assert.Equal(2, cache.SamplerDictionaryLookupCount);
        Assert.Same(linearClamp, cache.GetOrCreateSamplerState(null, clamp, anisotropic: false, maximumAnisotropy: 1));
        Assert.Equal(2, cache.SamplerDictionaryLookupCount);

        // Switching anisotropy clears flat table and probes dictionary for the new active config.
        Assert.Same(anisoWrap, cache.GetOrCreateSamplerState(null, wrap, anisotropic: true, maximumAnisotropy: 8));
        Assert.Equal(3, cache.SamplerDictionaryLookupCount);
        Assert.Same(anisoWrap, cache.GetOrCreateSamplerState(null, wrap, anisotropic: true, maximumAnisotropy: 8));
        Assert.Equal(3, cache.SamplerDictionaryLookupCount);

        // RegisterCachedSamplerState keeps the active flat table synchronized on overwrite.
        cache.RegisterCachedSamplerState(wrap, anisotropic: true, maximumAnisotropy: 8, replacementAnisoWrap);
        Assert.Same(replacementAnisoWrap, cache.GetOrCreateSamplerState(null, wrap, anisotropic: true, maximumAnisotropy: 8));
        Assert.Equal(3, cache.SamplerDictionaryLookupCount);

        // Switching back to (false, 1) re-populates flat table from _samplerStates without stale entries.
        Assert.Same(linearWrap, cache.GetOrCreateSamplerState(null, wrap, anisotropic: false, maximumAnisotropy: 1));
        Assert.Equal(4, cache.SamplerDictionaryLookupCount);

        // Dispose releases cached states and resets both dictionary and flat table.
        cache.Dispose();
        Assert.Equal(0, cache.CachedSamplerStateCount);
        Assert.True(linearWrap.WasDisposed);
        Assert.True(linearClamp.WasDisposed);
        Assert.True(replacementAnisoWrap.WasDisposed);
    }

    [Fact]
    public void SharpDevice_SetDefaultSamplerState_HonorsAnisotropicFilteringWithoutCacheThrashing_AndFallsBackToLinear()
    {
        var harness = CreateWidgetTestHarness();
        using var renderer = harness.Renderer;
        var device = harness.Device;
        var wrap = new SharpDevice.SamplerSettings(TextureAddressMode.Wrap, TextureAddressMode.Wrap);
        var clamp = new SharpDevice.SamplerSettings(TextureAddressMode.Clamp, TextureAddressMode.Clamp);

        var anisoWrap = new TrackingDisposableSamplerState();
        var anisoClamp = new TrackingDisposableSamplerState();
        var linearWrap = new TrackingDisposableSamplerState();
        var linearClamp = new TrackingDisposableSamplerState();

        device.RegisterCachedSamplerState(wrap, anisotropic: true, maximumAnisotropy: 8, anisoWrap);
        device.RegisterCachedSamplerState(clamp, anisotropic: true, maximumAnisotropy: 8, anisoClamp);
        device.RegisterCachedSamplerState(wrap, anisotropic: false, maximumAnisotropy: 1, linearWrap);
        device.RegisterCachedSamplerState(clamp, anisotropic: false, maximumAnisotropy: 1, linearClamp);

        device.AnisotropicFiltering = 8;

        // Warm the active (true, 8) flat sampler table for Wrap and Clamp.
        device.SetSamplerState(wrap);
        Assert.Same(anisoWrap, device.CurrentSamplerState);
        device.SetSamplerState(clamp);
        Assert.Same(anisoClamp, device.CurrentSamplerState);
        int lookupsAfterWarmup = device.SamplerDictionaryLookupCount;
        Assert.Equal(2, lookupsAfterWarmup);

        // Interleaving SetDefaultSamplerState and SetSamplerState stays on the active anisotropic flat table
        // with zero extra dictionary probes.
        for (int i = 0; i < 5; i++)
        {
            device.SetDefaultSamplerState();
            Assert.Same(anisoWrap, device.CurrentSamplerState);
            device.UpdateAllStates();
            Assert.Same(anisoWrap, harness.Binder.PixelSamplers[^1].Sampler);

            device.SetSamplerState(clamp);
            Assert.Same(anisoClamp, device.CurrentSamplerState);
            device.UpdateAllStates();
            Assert.Same(anisoClamp, harness.Binder.PixelSamplers[^1].Sampler);

            device.SetSamplerState(0, wrap);
            Assert.Same(anisoWrap, device.CurrentSamplerState);
            Assert.Same(anisoWrap, harness.Binder.PixelSamplers[^1].Sampler);
        }

        Assert.Equal(lookupsAfterWarmup, device.SamplerDictionaryLookupCount);

        // Falling back to AnisotropicFiltering <= 1 selects the linear (false, 1) Wrap sampler.
        device.AnisotropicFiltering = 1;
        device.SetDefaultSamplerState();
        Assert.Same(linearWrap, device.CurrentSamplerState);
        int lookupsAfterLinearSwitch = device.SamplerDictionaryLookupCount;
        Assert.Equal(lookupsAfterWarmup + 1, lookupsAfterLinearSwitch);

        // Zero and negative values also clamp to linear (false, 1) without extra dictionary probes.
        device.AnisotropicFiltering = 0;
        device.SetDefaultSamplerState();
        Assert.Same(linearWrap, device.CurrentSamplerState);

        device.AnisotropicFiltering = -4;
        device.SetDefaultSamplerState();
        Assert.Same(linearWrap, device.CurrentSamplerState);

        device.SetSamplerState(wrap);
        Assert.Same(linearWrap, device.CurrentSamplerState);
        Assert.Equal(lookupsAfterLinearSwitch, device.SamplerDictionaryLookupCount);

        device.SetSamplerState(clamp);
        Assert.Same(linearClamp, device.CurrentSamplerState);
        Assert.Equal(lookupsAfterLinearSwitch + 1, device.SamplerDictionaryLookupCount);
    }

    [Fact]
    public void DrawWidgetAssets_WireframeWidgets_BatchesIntoSolidAndWireframePassesWithAtMostOneFillModeSwitchEach()
    {
        var harness = CreateWidgetTestHarness();
        using var renderer = harness.Renderer;
        renderer.WireframeWidgets = true;

        var drawLog = new List<(uint Id, float Alpha, bool WireframeFlag, bool PassActive)>();
        void RecordWidgetDraw(uint id, SharpRenderer r)
        {
            r._widgetRenderer.PrepareWidgetDraw(r, writeDepth: false);
            drawLog.Add((id, r.WidgetAlpha, r._widgetRenderer.DrawingWidgetWireframe, r._widgetRenderer.IsWidgetPassActive));
        }

        var widgets = new List<SharpRenderer.TransparentAdapterEntry>
        {
            new(new TestWidgetAdapter(1, isSelected: true, r => RecordWidgetDraw(1, r)), 30f),
            new(new TestWidgetAdapter(2, isSelected: false, r => RecordWidgetDraw(2, r)), 20f),
            new(new TestWidgetAdapter(3, isSelected: true, r => RecordWidgetDraw(3, r)), 10f),
            new(new TestWidgetAdapter(4, isSelected: true, r => RecordWidgetDraw(4, r)), 5f),
        };

        renderer.DrawWidgetAssets(widgets);

        // Pass 1: 3 selected widgets (solid, alpha 0.4). Pass 2: all 4 widgets (wireframe, alpha 0.9).
        Assert.Equal(7, drawLog.Count);
        Assert.Equal((1u, 0.4f, false, true), drawLog[0]);
        Assert.Equal((3u, 0.4f, false, true), drawLog[1]);
        Assert.Equal((4u, 0.4f, false, true), drawLog[2]);
        Assert.Equal((1u, 0.9f, true, true), drawLog[3]);
        Assert.Equal((2u, 0.9f, true, true), drawLog[4]);
        Assert.Equal((3u, 0.9f, true, true), drawLog[5]);
        Assert.Equal((4u, 0.9f, true, true), drawLog[6]);

        // Exactly 1 solid rasterizer bind + 1 wireframe rasterizer bind across all 7 draws.
        Assert.Equal(2, harness.Binder.RasterizerStates.Count);
        Assert.Same(harness.SolidRaster, harness.Binder.RasterizerStates[0]);
        Assert.Same(harness.WireframeRaster, harness.Binder.RasterizerStates[1]);

        // Pass state, wireframe flag, fill mode, and depth state are cleanly reset after DrawWidgetAssets.
        Assert.False(renderer._widgetRenderer.IsWidgetPassActive);
        Assert.False(renderer._widgetRenderer.DrawingWidgetWireframe);
        Assert.Equal(FillMode.Solid, harness.Device.CurrentFillMode);
        Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
    }

    [Fact]
    public void DrawWidgetAssets_WireframeWidgets_NoSelectedWidgets_SkipsSolidPass()
    {
        var harness = CreateWidgetTestHarness();
        using var renderer = harness.Renderer;
        renderer.WireframeWidgets = true;

        int drawCount = 0;
        var widgets = new List<SharpRenderer.TransparentAdapterEntry>
        {
            new(new TestWidgetAdapter(1, isSelected: false, r =>
            {
                r._widgetRenderer.PrepareWidgetDraw(r);
                drawCount++;
            }), 10f),
            new(new TestWidgetAdapter(2, isSelected: false, r =>
            {
                r._widgetRenderer.PrepareWidgetDraw(r);
                drawCount++;
            }), 5f),
        };

        renderer.DrawWidgetAssets(widgets);

        Assert.Equal(2, drawCount);
        Assert.Single(harness.Binder.RasterizerStates);
        Assert.Same(harness.WireframeRaster, harness.Binder.RasterizerStates[0]);
        Assert.False(renderer._widgetRenderer.IsWidgetPassActive);
        Assert.False(renderer._widgetRenderer.DrawingWidgetWireframe);
        Assert.Equal(FillMode.Solid, harness.Device.CurrentFillMode);
        Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
    }

    [Fact]
    public void DrawWidgetAssets_NonWireframe_RestoresDefaultFillModeAndDepthState()
    {
        var harness = CreateWidgetTestHarness();
        using var renderer = harness.Renderer;
        renderer.WireframeWidgets = false;

        int drawCount = 0;
        DepthStencilState depthDuringDraw = null;
        var widgets = new List<SharpRenderer.TransparentAdapterEntry>
        {
            new(new TestWidgetAdapter(1, isSelected: true, r =>
            {
                r._widgetRenderer.PrepareWidgetDraw(r);
                depthDuringDraw = r.device.CurrentDepthState;
                drawCount++;
            }), 10f),
            new(new TestWidgetAdapter(2, isSelected: false, r =>
            {
                r._widgetRenderer.PrepareWidgetDraw(r);
                drawCount++;
            }), 5f),
        };

        renderer.DrawWidgetAssets(widgets);

        Assert.Equal(2, drawCount);
        Assert.Equal(0.3f, renderer.WidgetAlpha);
        Assert.Same(harness.ReadOnlyDepth, depthDuringDraw);
        Assert.Single(harness.Binder.RasterizerStates);
        Assert.Same(harness.SolidRaster, harness.Binder.RasterizerStates[0]);
        Assert.False(renderer._widgetRenderer.IsWidgetPassActive);
        Assert.False(renderer._widgetRenderer.DrawingWidgetWireframe);
        Assert.Equal(FillMode.Solid, harness.Device.CurrentFillMode);
        Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
    }

    [Fact]
    public void DrawWidgetAssets_WhenDrawThrows_RestoresDefaultFillModeDepthStateAndWidgetPassFlags()
    {
        // Exception during selected solid pass (WireframeWidgets = true).
        {
            var harness = CreateWidgetTestHarness();
            using var renderer = harness.Renderer;
            renderer.WireframeWidgets = true;
            harness.Device.SetNormalFillMode(FillMode.Wireframe);
            harness.Device.SetFillModeDefault();

            var widgets = new List<SharpRenderer.TransparentAdapterEntry>
            {
                new(new TestWidgetAdapter(1, isSelected: true, _ => throw new InvalidOperationException("selected pass boom")), 10f),
            };

            Assert.Throws<InvalidOperationException>(() => renderer.DrawWidgetAssets(widgets));
            Assert.False(renderer._widgetRenderer.IsWidgetPassActive);
            Assert.False(renderer._widgetRenderer.DrawingWidgetWireframe);
            Assert.Equal(FillMode.Wireframe, harness.Device.CurrentFillMode);
            Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
        }

        // Exception during wireframe pass (WireframeWidgets = true).
        {
            var harness = CreateWidgetTestHarness();
            using var renderer = harness.Renderer;
            renderer.WireframeWidgets = true;

            var widgets = new List<SharpRenderer.TransparentAdapterEntry>
            {
                new(new TestWidgetAdapter(1, isSelected: false, _ => throw new InvalidOperationException("wireframe pass boom")), 10f),
            };

            Assert.Throws<InvalidOperationException>(() => renderer.DrawWidgetAssets(widgets));
            Assert.False(renderer._widgetRenderer.IsWidgetPassActive);
            Assert.False(renderer._widgetRenderer.DrawingWidgetWireframe);
            Assert.Equal(FillMode.Solid, harness.Device.CurrentFillMode);
            Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
        }

        // Exception during non-wireframe pass (WireframeWidgets = false).
        {
            var harness = CreateWidgetTestHarness();
            using var renderer = harness.Renderer;
            renderer.WireframeWidgets = false;

            var widgets = new List<SharpRenderer.TransparentAdapterEntry>
            {
                new(new TestWidgetAdapter(1, isSelected: false, _ => throw new InvalidOperationException("non-wireframe pass boom")), 10f),
            };

            Assert.Throws<InvalidOperationException>(() => renderer.DrawWidgetAssets(widgets));
            Assert.False(renderer._widgetRenderer.IsWidgetPassActive);
            Assert.False(renderer._widgetRenderer.DrawingWidgetWireframe);
            Assert.Equal(FillMode.Solid, harness.Device.CurrentFillMode);
            Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
        }
    }

    [Fact]
    public void DrawWidgetAssets_GlobalWireframeMode_RestoresWireframeFillModeAndDefaultDepthState()
    {
        var harness = CreateWidgetTestHarness();
        using var renderer = harness.Renderer;
        renderer.WireframeWidgets = true;
        harness.Device.SetNormalFillMode(FillMode.Wireframe);
        harness.Device.SetFillModeDefault();

        var widgets = new List<SharpRenderer.TransparentAdapterEntry>
        {
            new(new TestWidgetAdapter(1, isSelected: true, r => r._widgetRenderer.PrepareWidgetDraw(r)), 10f),
            new(new TestWidgetAdapter(2, isSelected: false, r => r._widgetRenderer.PrepareWidgetDraw(r)), 5f),
        };

        renderer.DrawWidgetAssets(widgets);

        Assert.Equal(2, harness.Binder.RasterizerStates.Count);
        Assert.Same(harness.SolidRaster, harness.Binder.RasterizerStates[0]);
        Assert.Same(harness.WireframeRaster, harness.Binder.RasterizerStates[1]);
        Assert.False(renderer._widgetRenderer.IsWidgetPassActive);
        Assert.False(renderer._widgetRenderer.DrawingWidgetWireframe);
        Assert.Equal(FillMode.Wireframe, harness.Device.CurrentFillMode);
        Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
    }

    [Fact]
    public void PrepareUiFrameState_ResetsLeakedWireframeAndReadOnlyDepthToDefaultStates()
    {
        var harness = CreateWidgetTestHarness();
        using var renderer = harness.Renderer;

        harness.Device.SetBlendStateAlphaBlend();
        var expectedAlphaBlend = harness.Device.CurrentBlendState;

        // Simulate leaked wireframe fill mode, read-only depth state, and non-alpha blend state.
        harness.Device.SetFillModeWireframe();
        harness.Device.SetCullModeNone();
        harness.Device.ApplyRasterState();
        harness.Device.DisableDepthBufferWrite();
        harness.Device.SetDefaultBlendState();
        harness.Device.UpdateAllStates();

        Assert.Equal(FillMode.Wireframe, harness.Device.CurrentFillMode);
        Assert.Same(harness.WireframeRaster, harness.Device.CurrentRasterState);
        Assert.Same(harness.ReadOnlyDepth, harness.Device.CurrentDepthState);

        renderer.PrepareUiFrameState();

        Assert.Equal(FillMode.Solid, harness.Device.CurrentFillMode);
        Assert.Same(harness.SolidRaster, harness.Device.CurrentRasterState);
        Assert.Same(harness.SolidRaster, harness.Binder.RasterizerStates[^1]);
        Assert.Same(harness.DefaultDepth, harness.Device.CurrentDepthState);
        Assert.Same(harness.DefaultDepth, harness.Binder.DepthStencilStates[^1]);
        Assert.Same(expectedAlphaBlend, harness.Device.CurrentBlendState);
        Assert.Same(expectedAlphaBlend, harness.Binder.BlendStates[^1]);
    }

    [Fact]
    public void WidgetMeshRenderer_PassBatching_ReappliesOnlyOnWriteDepthChangeOrAfterMixedShaderDraws()
    {
        var harness = CreateWidgetTestHarness();
        using var renderer = harness.Renderer;
        var widgetRenderer = renderer._widgetRenderer;

        harness.Device.SetFillModeSolid();
        widgetRenderer.BeginWidgetPass(renderer, writeDepth: false);

        // Initial BeginWidgetPass binds rasterizer, blend, depth, CB, and basicShader once.
        Assert.Single(harness.Binder.RasterizerStates);
        Assert.Single(harness.Binder.BlendStates);
        Assert.Single(harness.Binder.DepthStencilStates);
        Assert.Same(harness.ReadOnlyDepth, harness.Binder.DepthStencilStates[0]);
        Assert.Single(harness.Binder.VertexConstantBuffers);
        Assert.Equal((0, harness.BasicBufferBacking), harness.Binder.VertexConstantBuffers[0]);
        Assert.Single(harness.Binder.VertexShaders);
        Assert.Single(harness.Binder.PixelShaders);

        // Consecutive standard widget draws with unchanged writeDepth issue zero extra state binds.
        widgetRenderer.PrepareWidgetDraw(renderer, writeDepth: false);
        widgetRenderer.PrepareWidgetDraw(renderer, writeDepth: false);
        Assert.Single(harness.Binder.RasterizerStates);
        Assert.Single(harness.Binder.BlendStates);
        Assert.Single(harness.Binder.DepthStencilStates);
        Assert.Single(harness.Binder.VertexConstantBuffers);
        Assert.Single(harness.Binder.VertexShaders);

        // Changing writeDepth rebinds only depth state.
        widgetRenderer.PrepareWidgetDraw(renderer, writeDepth: true);
        Assert.Single(harness.Binder.RasterizerStates);
        Assert.Equal(2, harness.Binder.DepthStencilStates.Count);
        Assert.Same(harness.DefaultDepth, harness.Binder.DepthStencilStates[1]);
        Assert.Single(harness.Binder.VertexConstantBuffers);
        Assert.Single(harness.Binder.VertexShaders);

        // Switching back to writeDepth: false rebinds depth state back to read-only.
        widgetRenderer.PrepareWidgetDraw(renderer, writeDepth: false);
        Assert.Equal(3, harness.Binder.DepthStencilStates.Count);
        Assert.Same(harness.ReadOnlyDepth, harness.Binder.DepthStencilStates[2]);

        // DrawPlane invalidates pass state even if GPU upload fails in headless mode.
        Assert.True(widgetRenderer.IsWidgetPassStateApplied);
        Assert.Throws<NullReferenceException>(() =>
            widgetRenderer.DrawPlane(renderer, Matrix.Identity, isSelected: false, textureAssetID: 0, uvAnimOffset: Vector3.Zero));
        Assert.False(widgetRenderer.IsWidgetPassStateApplied);

        // Simulate mixed shader draw altering bound CB and shader, then verify next widget draw restores basicShader + basicBuffer.
        harness.Device.SetVertexShaderConstantBuffer(harness.TintedBufferBacking);
        harness.TintedShader.Apply();
        Assert.Equal(2, harness.Binder.VertexConstantBuffers.Count);
        Assert.Equal(2, harness.Binder.VertexShaders.Count);

        widgetRenderer.PrepareWidgetDraw(renderer, writeDepth: false);
        Assert.True(widgetRenderer.IsWidgetPassStateApplied);
        Assert.Equal(3, harness.Binder.VertexConstantBuffers.Count);
        Assert.Equal((0, harness.BasicBufferBacking), harness.Binder.VertexConstantBuffers[^1]);
        Assert.Equal(3, harness.Binder.VertexShaders.Count);
        Assert.Same(harness.BasicShader.VertexShader, harness.Binder.VertexShaders[^1]);

        // DrawPlaneText also invalidates widget pass state.
        Assert.Throws<NullReferenceException>(() =>
            widgetRenderer.DrawPlaneText(renderer, Matrix.Identity, isSelected: false, uvAnimOffset: Vector3.Zero));
        Assert.False(widgetRenderer.IsWidgetPassStateApplied);

        widgetRenderer.PrepareWidgetDraw(renderer, writeDepth: false);
        Assert.True(widgetRenderer.IsWidgetPassStateApplied);

        // DrawSpline also invalidates widget pass state.
        Assert.Throws<NullReferenceException>(() =>
            widgetRenderer.DrawSpline(renderer, null, 0, Matrix.Identity, Vector4.One, lineList: true));
        Assert.False(widgetRenderer.IsWidgetPassStateApplied);

        widgetRenderer.EndWidgetPass();
        Assert.False(widgetRenderer.IsWidgetPassActive);
        Assert.False(widgetRenderer.IsWidgetPassStateApplied);
    }

    [Fact]
    public void ConstantBuffer_CachesImmediateContextField_AndThrowsObjectDisposedExceptionWhenDisposed()
    {
        var contextField = typeof(ConstantBuffer<FrameRenderData>).GetField(
            "_immediateContext",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(contextField);
        Assert.Equal(typeof(DeviceContext), contextField.FieldType);
        Assert.True(contextField.IsInitOnly);

        var cb = CreateStub<ConstantBuffer<FrameRenderData>>();
        var data = default(FrameRenderData);
        Assert.Throws<ObjectDisposedException>(() => cb.UpdateValue(in data));

        cb.Dispose();
        Assert.Throws<ObjectDisposedException>(() => cb.UpdateValue(in data));
    }
}
