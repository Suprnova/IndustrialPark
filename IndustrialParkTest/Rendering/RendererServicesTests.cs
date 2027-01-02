using Assimp;
using IndustrialPark;
using IndustrialPark.Assets;
using IndustrialPark.Rendering.RenderData;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

public class RendererServicesTests
{
    private sealed class TrackingDisposableBlendState : BlendState
    {
        public bool WasDisposed { get; private set; }
        public BlendStateDescription CapturedDescription { get; }

        public TrackingDisposableBlendState(BlendStateDescription description)
            : base(IntPtr.Zero)
        {
            CapturedDescription = description;
        }

        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
        }
    }

    [Fact]
    public void ShaderPipelineManager_DeduplicatesSubsetAndObjectUploadsUntilReset()
    {
        using var pipeline = new ShaderPipelineManager();
        var subset1 = new FogLightSubsetRenderData
        {
            MaterialColor = new Vector4(1f, 0.5f, 0.25f, 1f),
            DiffuseMult = 1f,
            AmbientMult = 0.5f,
            AlphaDiscard = 0.1f,
            VertexColorEnable = true,
        };
        var subset2 = subset1;
        subset2.AlphaDiscard = 0.2f;

        var subsetUploads = new List<FogLightSubsetRenderData>();
        Assert.True(pipeline.TryUpdateFogLightSubsetBuffer(in subset1, subsetUploads.Add));
        Assert.False(pipeline.TryUpdateFogLightSubsetBuffer(in subset1, subsetUploads.Add));
        Assert.Single(subsetUploads);

        Assert.True(pipeline.TryUpdateFogLightSubsetBuffer(in subset2, subsetUploads.Add));
        Assert.Equal(2, subsetUploads.Count);

        pipeline.ResetSubsetBufferCaches();
        Assert.True(pipeline.TryUpdateFogLightSubsetBuffer(in subset2, subsetUploads.Add));
        Assert.Equal(3, subsetUploads.Count);

        var jspObj = new JspObjectRenderData { worldViewProjection = Matrix.Identity };
        var jspUploads = new List<JspObjectRenderData>();
        Assert.True(pipeline.TryUpdateJspObjectBuffer(in jspObj, jspUploads.Add));
        Assert.False(pipeline.TryUpdateJspObjectBuffer(in jspObj, jspUploads.Add));
        pipeline.ResetJspObjectBufferCache();
        Assert.True(pipeline.TryUpdateJspObjectBuffer(in jspObj, jspUploads.Add));
        Assert.Equal(2, jspUploads.Count);
    }

    [Fact]
    public void ModelMeshRegistry_TracksUntracksAndDisposesCleanly()
    {
        using var registry = new ModelMeshRegistry();
        var mesh1 = (SharpMesh)RuntimeHelpers.GetUninitializedObject(typeof(SharpMesh));
        var mesh2 = (SharpMesh)RuntimeHelpers.GetUninitializedObject(typeof(SharpMesh));

        Assert.True(registry.Track(mesh1));
        Assert.False(registry.Track(mesh1));
        Assert.True(registry.Track(mesh2));
        Assert.Equal(2, registry.Count);
        Assert.Contains(mesh1, registry);

        Assert.True(registry.Untrack(mesh1));
        Assert.False(registry.Untrack(mesh1));
        Assert.Single(registry);

        registry.DisposeAll();
        Assert.Empty(registry);

        // Idempotent second disposal
        registry.Dispose();
        Assert.Empty(registry);
    }

    [Fact]
    public void D3D11StateCache_CachesBlendStatesAndTransformsSelectionMaskMode()
    {
        int factoryCalls = 0;
        var created = new List<TrackingDisposableBlendState>();
        using var cache = new D3D11StateCache((desc, _) =>
        {
            factoryCalls++;
            var state = new TrackingDisposableBlendState(desc);
            created.Add(state);
            return state;
        });

        BlendState normal1 = cache.GetOrCreateBlendState(
            device: null,
            selectionMaskMode: false,
            BlendOperation.Add,
            BlendOption.SourceAlpha,
            BlendOption.InverseSourceAlpha);
        BlendState normal2 = cache.GetOrCreateBlendState(
            device: null,
            selectionMaskMode: false,
            BlendOperation.Add,
            BlendOption.SourceAlpha,
            BlendOption.InverseSourceAlpha);

        Assert.Same(normal1, normal2);
        Assert.Equal(1, factoryCalls);

        BlendState maskState = cache.GetOrCreateBlendState(
            device: null,
            selectionMaskMode: true,
            BlendOperation.Add,
            BlendOption.SourceAlpha,
            BlendOption.InverseSourceAlpha);

        Assert.NotSame(normal1, maskState);
        Assert.Equal(2, factoryCalls);
        Assert.Equal(2, cache.CachedBlendStateCount);

        var captured = Assert.IsType<TrackingDisposableBlendState>(maskState).CapturedDescription.RenderTarget[0];
        Assert.True(captured.IsBlendEnabled);
        Assert.Equal(BlendOption.SourceAlpha, captured.SourceBlend);
        Assert.Equal(BlendOption.One, captured.DestinationBlend);
        Assert.Equal(BlendOption.One, captured.SourceAlphaBlend);
        Assert.Equal(BlendOption.One, captured.DestinationAlphaBlend);

        cache.Dispose();
        Assert.Equal(0, cache.CachedBlendStateCount);
        Assert.All(created, s => Assert.True(s.WasDisposed));
    }

    [Fact]
    public void D3D11StateCache_CachesColorWriteDisabledBlendStateWithoutSelectionMaskOverride()
    {
        int factoryCalls = 0;
        bool lastSelectionMaskMode = true;
        var created = new List<TrackingDisposableBlendState>();
        using var cache = new D3D11StateCache((desc, selectionMaskMode) =>
        {
            factoryCalls++;
            lastSelectionMaskMode = selectionMaskMode;
            var state = new TrackingDisposableBlendState(desc);
            created.Add(state);
            return state;
        });

        BlendState first = cache.GetOrCreateColorWriteDisabledBlendState(device: null);
        BlendState second = cache.GetOrCreateColorWriteDisabledBlendState(device: null);

        Assert.Same(first, second);
        Assert.Equal(1, factoryCalls);
        Assert.False(lastSelectionMaskMode);
        Assert.Equal(1, cache.CachedBlendStateCount);

        var captured = Assert.IsType<TrackingDisposableBlendState>(first).CapturedDescription.RenderTarget[0];
        Assert.False(captured.IsBlendEnabled);
        Assert.Equal((ColorWriteMaskFlags)0, captured.RenderTargetWriteMask);

        cache.Dispose();
        Assert.Equal(0, cache.CachedBlendStateCount);
        Assert.All(created, s => Assert.True(s.WasDisposed));
    }

    [Fact]
    public void AssetRenderer_AddToRenderableLightKits_NormalizesCopyWithoutMutatingAsset()
    {
        var assetRenderer = new AssetRenderer();
        var lkit = new EvilHop.Assets.LightKitAsset
        {
            Id = new EvilHop.Common.AssetId(0x9001u),
            Name = "TEST_LKIT",
            Lights =
            {
                new EvilHop.Assets.LightKitAsset.Light
                {
                    Type = EvilHop.Assets.LightKitAsset.Light.Shape.Directional,
                    Color = new EvilHop.Primitives.Rgba(2.0f, 1.0f, 0.5f, 1.0f),
                    At = new System.Numerics.Vector3(0f, -1f, 0f),
                },
                new EvilHop.Assets.LightKitAsset.Light
                {
                    Type = EvilHop.Assets.LightKitAsset.Light.Shape.Ambient,
                    Color = new EvilHop.Primitives.Rgba(4.0f, 2.0f, 0.0f, 0.5f),
                },
            },
        };
        var lkitState = EvilHopLkitSceneDescriptor.CreateState(lkit.Id.Value, lkit);

        assetRenderer.AddToRenderableLightKits(lkitState);
        Assert.NotNull(assetRenderer.SceneState.ActiveLightKitState);
        Assert.Equal(lkit.Id.Value, assetRenderer.SceneState.ActiveLightKitState.AssetID);

        // Original asset data must remain untouched!
        Assert.Equal(2.0f, lkit.Lights[0].Color.R, precision: 5);
        Assert.Equal(1.0f, lkit.Lights[0].Color.G, precision: 5);
        Assert.Equal(0.5f, lkit.Lights[0].Color.B, precision: 5);
        Assert.Equal(4.0f, lkit.Lights[1].Color.R, precision: 5);
        Assert.Equal(2.0f, lkit.Lights[1].Color.G, precision: 5);

        // LightKitSceneStore normalizes light directions into a copy without mutating LightKitAsset;
        // FrameLightingData.Create normalizes RGB into [0, 1] without mutating LightKitAsset.
        var storedLights = assetRenderer.SceneState.ActiveLightKitState.Lights;
        Assert.Equal(2, storedLights.Length);
        Assert.Equal(new Vector3(0f, -1f, 0f), storedLights[0].Direction);

        FrameLightingData frameLighting = FrameLightingData.Create(null, fogDontRender: true, assetRenderer.SceneState.ActiveLightKitState, lightKitDontRender: false);
        Assert.Equal(1, frameLighting.DirectionalLightCount);
        Assert.Equal(1.0f, frameLighting.DirectionalLights[0].Color.X, precision: 4);
        Assert.Equal(127f / 255f, frameLighting.DirectionalLights[0].Color.Y, precision: 4);
        Assert.Equal(63f / 255f, frameLighting.DirectionalLights[0].Color.Z, precision: 4);
        Assert.Equal(0.5f, frameLighting.AmbientColor.X, precision: 4);
        Assert.Equal(0.25f, frameLighting.AmbientColor.Y, precision: 4);
        Assert.Equal(0.0f, frameLighting.AmbientColor.Z, precision: 4);
        Assert.Equal(4.0f, lkit.Lights[1].Color.R, precision: 5);

        assetRenderer.RemoveFromRenderableLightKits(lkit.Id.Value);
        Assert.Null(assetRenderer.SceneState.ActiveLightKitState);
    }

    [Fact]
    public void AssetRenderer_ExportScene_ReturnsStructuredResultWithoutUiDialogs()
    {
        var assetRenderer = new AssetRenderer();

        SceneExportResult result = assetRenderer.ExportScene(
            folderName: System.IO.Path.GetTempPath(),
            format: null,
            textureExtension: ".png",
            out string[] textureNames);

        Assert.NotNull(result);
        Assert.Empty(result.TextureNames);
        Assert.Empty(result.FailedAssets);
        Assert.Empty(result.SkippedAssets);
        Assert.Empty(result.Warnings);
        Assert.Same(result.TextureNames, textureNames);
    }

    [Fact]
    public void SharpRenderer_HeadlessConstructor_InitializesCollaboratorsAndDisposesSafely()
    {
        var renderer = new SharpRenderer();

        Assert.NotNull(renderer.Assets);
        Assert.NotNull(renderer.Camera);
        Assert.NotNull(renderer._shaderPipeline);
        Assert.NotNull(renderer._selectionOutlinePass);
        Assert.NotNull(renderer._widgetRenderer);
        Assert.NotNull(renderer.completeMeshList);

        renderer.SetSelectionColor(System.Drawing.Color.FromArgb(255, 10, 20, 30));
        Assert.Equal(10 / 255f, renderer.selectedColor.X, precision: 5);

        renderer.Dispose();
        renderer.Dispose();
    }
}
