using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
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

namespace IndustrialParkTest;

public class TextureManagerSubsetIndexTests
{
    private sealed class FakeShaderResourceView : ShaderResourceView
    {
        private readonly Action _onDispose;

        public FakeShaderResourceView(int id, Action onDispose = null) : base(new IntPtr(id))
        {
            _onDispose = onDispose;
            GC.SuppressFinalize(this);
        }

        protected override void Dispose(bool disposing)
        {
            _onDispose?.Invoke();
            NativePointer = IntPtr.Zero;
        }
    }

    private sealed class RegistryRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
        public ModelMeshRegistry Registry { get; set; } = new();
        public ISet<SharpMesh> TrackedMeshes => Registry;
        public SceneFogState? ActiveFogState { get; set; }
        public SharpMesh Cone { get; set; }
        public SharpMesh Pyramid { get; set; }
        public SharpMesh Torus { get; set; }
        public SharpMesh Cube { get; set; }
        public List<Vector3> ConeVertices { get; set; }
        public List<Triangle> ConeTriangles { get; set; }
        public List<Vector3> PyramidVertices { get; set; }
        public List<Triangle> PyramidTriangles { get; set; }
        public List<Vector3> TorusVertices { get; set; }
        public List<Triangle> TorusTriangles { get; set; }
        public List<Vector3> CubeVertices { get; set; }
        public List<Triangle> CubeTriangles { get; set; }
        public void CalculateTransformation(IRenderableAsset asset) { }
        public void CalculateTransformation(IAssetRenderAdapter adapter) { }
        public void SetupAsset(ISetupableAsset asset) { }
        public void SetupAsset(Action<SharpRenderer> setupAction) { }
    }

    private static readonly PropertyInfo SubSetsProperty =
        typeof(SharpMesh).GetProperty(nameof(SharpMesh.SubSets), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

    private static SharpMesh CreateMesh(params SharpSubSet[] subsets)
    {
        var mesh = (SharpMesh)RuntimeHelpers.GetUninitializedObject(typeof(SharpMesh));
        SubSetsProperty.SetValue(mesh, new List<SharpSubSet>(subsets));
        return mesh;
    }

    private static MaterialEffectDualTextures CreateDualEffect(string textureName)
    {
        var effect = new MaterialEffectDualTextures();
        effect.Texture.DiffuseTextureName = textureName;
        return effect;
    }

    [Fact]
    public void ReplaceAndDisposeTexture_UpdatesAllFourTextureSlots_TouchingOnlyIndexedSubsets()
    {
        using var whiteDefault = new FakeShaderResourceView(100);
        using var diff1 = new FakeShaderResourceView(101);
        using var lm1 = new FakeShaderResourceView(103);
        using var lm2 = new FakeShaderResourceView(104);
        using var dual1 = new FakeShaderResourceView(105);
        using var dual2 = new FakeShaderResourceView(106);
        using var jspDual1 = new FakeShaderResourceView(107);
        using var jspDual2 = new FakeShaderResourceView(108);
        using var unrelatedTex = new FakeShaderResourceView(109);

        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var targetSub = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "slot_diff")
        {
            LightmapName = "slot_lm",
            DualTextureEffect = CreateDualEffect("slot_dual"),
            JspDualTextureEffect = CreateDualEffect("slot_jsp_dual")
        };

        bool reboundBeforeDispose = false;
        using var diff2 = new FakeShaderResourceView(102, () =>
        {
            reboundBeforeDispose = ReferenceEquals(targetSub.DiffuseMap, whiteDefault);
        });

        ctx.Registry.Track(CreateMesh(targetSub));
        for (int i = 0; i < 50; i++)
            ctx.Registry.Track(CreateMesh(new SharpSubSet(0, 3, unrelatedTex, Vector4.One, $"unrelated_{i}")));

        manager.ReplaceTexture("unrelated_0", unrelatedTex);
        int rebuildsBefore = manager.SubsetIndexRebuildCount;
        int touchedBefore = manager.IndexedSubsetsTouchedCount;

        // Initial binding across all 4 slots.
        manager.ReplaceTexture("slot_diff", diff1);
        manager.ReplaceTexture("slot_lm", lm1);
        manager.ReplaceTexture("slot_dual", dual1);
        manager.ReplaceTexture("slot_jsp_dual", jspDual1);

        Assert.Same(diff1, targetSub.DiffuseMap);
        Assert.Same(lm1, targetSub.Lightmap);
        Assert.Same(dual1, targetSub.DualTextureMap);
        Assert.Same(jspDual1, targetSub.JspDualTextureMap);
        Assert.Equal(rebuildsBefore, manager.SubsetIndexRebuildCount);
        Assert.Equal(touchedBefore + 4, manager.IndexedSubsetsTouchedCount);

        // Replacing each slot updates only the target subset and disposes old views.
        manager.ReplaceTexture("slot_diff", diff2);
        manager.ReplaceTexture("slot_lm", lm2);
        manager.ReplaceTexture("slot_dual", dual2);
        manager.ReplaceTexture("slot_jsp_dual", jspDual2);

        Assert.Same(diff2, targetSub.DiffuseMap);
        Assert.Same(lm2, targetSub.Lightmap);
        Assert.Same(dual2, targetSub.DualTextureMap);
        Assert.Same(jspDual2, targetSub.JspDualTextureMap);
        Assert.True(diff1.IsDisposed);
        Assert.True(lm1.IsDisposed);
        Assert.True(dual1.IsDisposed);
        Assert.True(jspDual1.IsDisposed);
        Assert.Equal(touchedBefore + 8, manager.IndexedSubsetsTouchedCount);

        // Unbatched DisposeTexture updates only indexed subsets without invoking ReapplyTextures.
        int reapplyBefore = manager.ReapplyTexturesCallCount;
        manager.DisposeTexture("slot_diff");
        Assert.True(reboundBeforeDispose);
        Assert.Same(whiteDefault, targetSub.DiffuseMap);
        Assert.True(diff2.IsDisposed);

        manager.DisposeTexture("slot_lm");
        manager.DisposeTexture("slot_dual");
        manager.DisposeTexture("slot_jsp_dual");

        Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
        Assert.Equal(touchedBefore + 12, manager.IndexedSubsetsTouchedCount);
        Assert.Same(whiteDefault, targetSub.Lightmap);
        Assert.Null(targetSub.DualTextureMap);
        Assert.Null(targetSub.JspDualTextureMap);
        Assert.True(lm2.IsDisposed);
        Assert.True(dual2.IsDisposed);
        Assert.True(jspDual2.IsDisposed);
        Assert.False(whiteDefault.IsDisposed);
    }

    [Fact]
    public void SetTextureForAnimation_SynchronizesAnimatedBucketWithoutFullRebuild_AndSupportsReplaceAndDispose()
    {
        using var whiteDefault = new FakeShaderResourceView(200);
        using var baseTex = new FakeShaderResourceView(201);
        using var frame1 = new FakeShaderResourceView(202);
        using var frame1Updated = new FakeShaderResourceView(203);
        using var frame2 = new FakeShaderResourceView(204);
        using var sharedLm = new FakeShaderResourceView(205);

        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var animatedSub = new SharpSubSet(0, 3, baseTex, Vector4.One, "base_tex")
        {
            LightmapName = "frame_1" // Same name as first animation frame to test multi-slot retention
        };
        var otherSub = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "other_tex");

        ctx.Registry.Track(CreateMesh(animatedSub, otherSub));

        manager.ReplaceTexture("base_tex", baseTex);
        manager.ReplaceTexture("frame_1", frame1);
        manager.ReplaceTexture("frame_2", frame2);

        int rebuildsAfterWarmup = manager.SubsetIndexRebuildCount;
        int touchedBefore = manager.IndexedSubsetsTouchedCount;

        // Animate base_tex -> frame_1 without rebuilding the index.
        manager.SetTextureForAnimation("base_tex", "frame_1");
        Assert.Equal(rebuildsAfterWarmup, manager.SubsetIndexRebuildCount);
        Assert.Equal(touchedBefore + 1, manager.IndexedSubsetsTouchedCount);
        Assert.Equal("frame_1", animatedSub.AnimatedTextureName);
        Assert.Same(frame1, animatedSub.DiffuseMap);

        // Replacing frame_1 updates both DiffuseMap (animated) and Lightmap.
        manager.ReplaceTexture("frame_1", frame1Updated);
        Assert.Same(frame1Updated, animatedSub.DiffuseMap);
        Assert.Same(frame1Updated, animatedSub.Lightmap);
        Assert.True(frame1.IsDisposed);

        // Switch animation from frame_1 -> frame_2; animatedSub must remain indexed under frame_1 due to LightmapName.
        manager.SetTextureForAnimation("base_tex", "frame_2");
        Assert.Equal(rebuildsAfterWarmup, manager.SubsetIndexRebuildCount);
        Assert.Equal("frame_2", animatedSub.AnimatedTextureName);
        Assert.Same(frame2, animatedSub.DiffuseMap);

        // Replacing frame_1 still updates animatedSub.Lightmap because LightmapName == "frame_1".
        manager.ReplaceTexture("frame_1", sharedLm);
        Assert.Same(sharedLm, animatedSub.Lightmap);
        Assert.Same(frame2, animatedSub.DiffuseMap);

        // Disposing frame_2 clears AnimatedTextureName and restores base_tex on DiffuseMap.
        manager.DisposeTexture("frame_2");
        Assert.Null(animatedSub.AnimatedTextureName);
        Assert.Same(baseTex, animatedSub.DiffuseMap);
        Assert.True(frame2.IsDisposed);

        // Animate again then verify ReapplyTextures clears AnimatedTextureName and marks index dirty for next lookup.
        manager.SetTextureForAnimation("base_tex", "frame_1");
        Assert.Equal("frame_1", animatedSub.AnimatedTextureName);
        manager.ReapplyTextures();
        Assert.Null(animatedSub.AnimatedTextureName);
        Assert.Same(baseTex, animatedSub.DiffuseMap);

        int rebuildsBeforeNextLookup = manager.SubsetIndexRebuildCount;
        manager.SetTextureForAnimation("base_tex", "base_tex");
        Assert.Equal(rebuildsBeforeNextLookup + 1, manager.SubsetIndexRebuildCount);
    }

    [Fact]
    public void SharedShaderResourceView_RefCountProtectsActiveHandleUntilAllNamesRemoved()
    {
        using var whiteDefault = new FakeShaderResourceView(300);
        using var sharedSrv = new FakeShaderResourceView(301);
        using var replacementSrv = new FakeShaderResourceView(302);

        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var subA = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "shared_a");
        var subB = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "shared_b");
        ctx.Registry.Track(CreateMesh(subA, subB));

        manager.ReplaceTexture("shared_a", sharedSrv);
        manager.ReplaceTexture("shared_b", sharedSrv);
        Assert.Same(sharedSrv, subA.DiffuseMap);
        Assert.Same(sharedSrv, subB.DiffuseMap);

        // Disposing shared_a decrements refcount from 2 to 1: sharedSrv must NOT be disposed, subB keeps sharedSrv.
        manager.DisposeTexture("shared_a");
        Assert.Same(whiteDefault, subA.DiffuseMap);
        Assert.Same(sharedSrv, subB.DiffuseMap);
        Assert.False(sharedSrv.IsDisposed);

        // Re-mapping shared_a to sharedSrv increments refcount back to 2.
        manager.ReplaceTexture("shared_a", sharedSrv);
        Assert.Same(sharedSrv, subA.DiffuseMap);
        Assert.False(sharedSrv.IsDisposed);

        // Replacing shared_a with replacementSrv while shared_b still references sharedSrv keeps sharedSrv alive
        // and leaves subB bound to sharedSrv.
        manager.ReplaceTexture("shared_a", replacementSrv);
        Assert.Same(replacementSrv, subA.DiffuseMap);
        Assert.Same(sharedSrv, subB.DiffuseMap);
        Assert.False(sharedSrv.IsDisposed);

        // Disposing shared_a after replacement disposes replacementSrv while subB keeps live sharedSrv.
        manager.DisposeTexture("shared_a");
        Assert.Same(whiteDefault, subA.DiffuseMap);
        Assert.True(replacementSrv.IsDisposed);
        Assert.Same(sharedSrv, subB.DiffuseMap);
        Assert.False(sharedSrv.IsDisposed);

        // Disposing shared_b drops refcount to 0 and disposes sharedSrv.
        manager.DisposeTexture("shared_b");
        Assert.Same(whiteDefault, subB.DiffuseMap);
        Assert.True(sharedSrv.IsDisposed);
        Assert.False(whiteDefault.IsDisposed);
    }

    [Fact]
    public void SharedShaderResourceView_ReplaceAndDispose_IsolatesSiblingAcrossAllFourSlots()
    {
        using var whiteDefault = new FakeShaderResourceView(310);
        using var sharedSrv = new FakeShaderResourceView(311);
        using var replacementDiff = new FakeShaderResourceView(312);
        using var replacementLm = new FakeShaderResourceView(313);
        using var replacementDual = new FakeShaderResourceView(314);
        using var replacementJspDual = new FakeShaderResourceView(315);

        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var subA = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "diff_a")
        {
            LightmapName = "lm_a",
            DualTextureEffect = CreateDualEffect("dual_a"),
            JspDualTextureEffect = CreateDualEffect("jsp_dual_a")
        };
        var subB = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "diff_b")
        {
            LightmapName = "lm_b",
            DualTextureEffect = CreateDualEffect("dual_b"),
            JspDualTextureEffect = CreateDualEffect("jsp_dual_b")
        };
        // Also place a shared name on a different slot of the same subset to verify UpdateSubsetForDispose guard.
        var mixedSub = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "diff_a")
        {
            LightmapName = "lm_b"
        };

        ctx.Registry.Track(CreateMesh(subA, subB, mixedSub));

        manager.ReplaceTexture("diff_a", sharedSrv);
        manager.ReplaceTexture("diff_b", sharedSrv);
        manager.ReplaceTexture("lm_a", sharedSrv);
        manager.ReplaceTexture("lm_b", sharedSrv);
        manager.ReplaceTexture("dual_a", sharedSrv);
        manager.ReplaceTexture("dual_b", sharedSrv);
        manager.ReplaceTexture("jsp_dual_a", sharedSrv);
        manager.ReplaceTexture("jsp_dual_b", sharedSrv);

        Assert.Same(sharedSrv, subA.DiffuseMap);
        Assert.Same(sharedSrv, subB.DiffuseMap);
        Assert.Same(sharedSrv, subA.Lightmap);
        Assert.Same(sharedSrv, subB.Lightmap);
        Assert.Same(sharedSrv, subA.DualTextureMap);
        Assert.Same(sharedSrv, subB.DualTextureMap);
        Assert.Same(sharedSrv, subA.JspDualTextureMap);
        Assert.Same(sharedSrv, subB.JspDualTextureMap);
        Assert.Same(sharedSrv, mixedSub.DiffuseMap);
        Assert.Same(sharedSrv, mixedSub.Lightmap);

        // Replace each *_a texture and verify all *_b slots remain bound to live sharedSrv.
        manager.ReplaceTexture("diff_a", replacementDiff);
        manager.ReplaceTexture("lm_a", replacementLm);
        manager.ReplaceTexture("dual_a", replacementDual);
        manager.ReplaceTexture("jsp_dual_a", replacementJspDual);

        Assert.Same(replacementDiff, subA.DiffuseMap);
        Assert.Same(replacementDiff, mixedSub.DiffuseMap);
        Assert.Same(replacementLm, subA.Lightmap);
        Assert.Same(replacementDual, subA.DualTextureMap);
        Assert.Same(replacementJspDual, subA.JspDualTextureMap);

        Assert.Same(sharedSrv, subB.DiffuseMap);
        Assert.Same(sharedSrv, subB.Lightmap);
        Assert.Same(sharedSrv, subB.DualTextureMap);
        Assert.Same(sharedSrv, subB.JspDualTextureMap);
        Assert.Same(sharedSrv, mixedSub.Lightmap);
        Assert.False(sharedSrv.IsDisposed);

        // Dispose each *_a texture: replacement SRVs dispose while *_b slots stay bound to live sharedSrv.
        manager.DisposeTexture("diff_a");
        manager.DisposeTexture("lm_a");
        manager.DisposeTexture("dual_a");
        manager.DisposeTexture("jsp_dual_a");

        Assert.Same(whiteDefault, subA.DiffuseMap);
        Assert.Same(whiteDefault, mixedSub.DiffuseMap);
        Assert.Same(whiteDefault, subA.Lightmap);
        Assert.Null(subA.DualTextureMap);
        Assert.Null(subA.JspDualTextureMap);

        Assert.True(replacementDiff.IsDisposed);
        Assert.True(replacementLm.IsDisposed);
        Assert.True(replacementDual.IsDisposed);
        Assert.True(replacementJspDual.IsDisposed);

        Assert.Same(sharedSrv, subB.DiffuseMap);
        Assert.Same(sharedSrv, subB.Lightmap);
        Assert.Same(sharedSrv, subB.DualTextureMap);
        Assert.Same(sharedSrv, subB.JspDualTextureMap);
        Assert.Same(sharedSrv, mixedSub.Lightmap);
        Assert.False(sharedSrv.IsDisposed);

        // Disposing remaining *_b names finally disposes sharedSrv.
        manager.DisposeTexture("diff_b");
        manager.DisposeTexture("lm_b");
        manager.DisposeTexture("dual_b");
        manager.DisposeTexture("jsp_dual_b");

        Assert.True(sharedSrv.IsDisposed);
        Assert.Same(whiteDefault, subB.DiffuseMap);
        Assert.Same(whiteDefault, subB.Lightmap);
        Assert.Same(whiteDefault, mixedSub.Lightmap);
        Assert.Null(subB.DualTextureMap);
        Assert.Null(subB.JspDualTextureMap);
    }

    [Fact]
    public void SharedShaderResourceView_AnimatedSubset_ReplaceAndDispose_MatchesActiveNameOnly()
    {
        using var whiteDefault = new FakeShaderResourceView(320);
        using var baseTex = new FakeShaderResourceView(321);
        using var baseReplacement = new FakeShaderResourceView(322);
        using var sharedFrame = new FakeShaderResourceView(323);
        using var frameAReplacement = new FakeShaderResourceView(324);

        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var subA = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "anim_base");
        var subB = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "frame_b");
        ctx.Registry.Track(CreateMesh(subA, subB));

        manager.ReplaceTexture("anim_base", baseTex);
        manager.ReplaceTexture("frame_a", sharedFrame);
        manager.ReplaceTexture("frame_b", sharedFrame);

        manager.SetTextureForAnimation("anim_base", "frame_a");
        Assert.Equal("frame_a", subA.AnimatedTextureName);
        Assert.Same(sharedFrame, subA.DiffuseMap);
        Assert.Same(sharedFrame, subB.DiffuseMap);

        // Replacing anim_base must not overwrite subA while AnimatedTextureName is frame_a.
        manager.ReplaceTexture("anim_base", baseReplacement);
        Assert.Same(sharedFrame, subA.DiffuseMap);
        Assert.Same(sharedFrame, subB.DiffuseMap);

        // Replacing frame_a updates subA only and leaves subB bound to sharedFrame.
        manager.ReplaceTexture("frame_a", frameAReplacement);
        Assert.Same(frameAReplacement, subA.DiffuseMap);
        Assert.Same(sharedFrame, subB.DiffuseMap);
        Assert.False(sharedFrame.IsDisposed);

        // Disposing frame_a disposes frameAReplacement, restores subA to baseReplacement, and keeps subB on live sharedFrame.
        manager.DisposeTexture("frame_a");
        Assert.Null(subA.AnimatedTextureName);
        Assert.Same(baseReplacement, subA.DiffuseMap);
        Assert.True(frameAReplacement.IsDisposed);
        Assert.Same(sharedFrame, subB.DiffuseMap);
        Assert.False(sharedFrame.IsDisposed);

        manager.DisposeTexture("frame_b");
        Assert.True(sharedFrame.IsDisposed);
        Assert.Same(whiteDefault, subB.DiffuseMap);
    }

    private sealed class RecordingPipelineStateBinder : IPipelineStateBinder
    {
        public ShaderResourceView LastPixelShaderResource0 { get; private set; }
        public int PixelShaderResource0Calls { get; private set; }

        public void SetRasterizerState(RasterizerState state) { }
        public void SetBlendState(BlendState state) { }
        public void SetDepthStencilState(DepthStencilState state) { }
        public void SetPixelSampler(int slot, SamplerState sampler) { }
        public void SetInputLayout(InputLayout layout) { }
        public void SetVertexShader(VertexShader shader) { }
        public void SetPixelShader(PixelShader shader) { }
        public void SetGeometryShader(GeometryShader shader) { }
        public void SetDomainShader(DomainShader shader) { }
        public void SetHullShader(HullShader shader) { }
        public void SetVertexConstantBuffer(int slot, Buffer11 buffer) { }
        public void SetPixelConstantBuffer(int slot, Buffer11 buffer) { }
        public void SetPixelShaderResource(int slot, ShaderResourceView resource)
        {
            if (slot == 0)
            {
                LastPixelShaderResource0 = resource;
                PixelShaderResource0Calls++;
            }
        }
        public void SetPrimitiveTopology(PrimitiveTopology topology) { }
        public void SetVertexBuffer(Buffer11 buffer, int stride, int offset) { }
        public void SetIndexBuffer(Buffer11 buffer, Format format, int offset) { }
    }

    [Fact]
    public void SharpMesh_Draw_FallsBackToDefaultTextureWhenDiffuseMapIsNullOrDisposed()
    {
        using var whiteDefault = new FakeShaderResourceView(330);
        using var customDefault = new FakeShaderResourceView(331);
        using var liveTexture = new FakeShaderResourceView(332);
        var disposedTexture = new FakeShaderResourceView(333);
        disposedTexture.Dispose();
        Assert.True(disposedTexture.IsDisposed);

        var binder = new RecordingPipelineStateBinder();
        using var device = new SharpDevice(binder, null, null, null, null, null, null, null, null, null, null)
        {
            WhiteDefault = whiteDefault,
            RenderTextures = true,
            TestDrawCallback = (_, _) => { }
        };

        var sub = new SharpSubSet(0, 3, liveTexture, Vector4.One, "draw_tex");
        var mesh = CreateMesh(sub);

        // Live DiffuseMap binds directly when RenderTextures is true.
        mesh.Draw(device, 0);
        Assert.Same(liveTexture, binder.LastPixelShaderResource0);

        // Disposed DiffuseMap falls back to explicit defaultTexture when provided.
        sub.DiffuseMap = disposedTexture;
        mesh.Draw(device, 0, customDefault);
        Assert.Same(customDefault, binder.LastPixelShaderResource0);

        // Disposed DiffuseMap falls back to Device.WhiteDefault when defaultTexture is null.
        mesh.Draw(device, 0);
        Assert.Same(whiteDefault, binder.LastPixelShaderResource0);

        // Null DiffuseMap falls back to defaultTexture ?? Device.WhiteDefault.
        sub.DiffuseMap = null;
        mesh.Draw(device, 0, customDefault);
        Assert.Same(customDefault, binder.LastPixelShaderResource0);

        mesh.Draw(device, 0);
        Assert.Same(whiteDefault, binder.LastPixelShaderResource0);
    }

    [Fact]
    public void RegistryVersionChangeAndContextSwap_RebuildsSecondaryIndexTransparentlyOnce()
    {
        using var whiteDefault = new FakeShaderResourceView(400);
        using var texA = new FakeShaderResourceView(401);
        using var texB = new FakeShaderResourceView(402);

        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var sub1 = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "ver_tex");
        var mesh1 = CreateMesh(sub1);
        ctx.Registry.Track(mesh1);

        Assert.Equal(0, manager.SubsetIndexRebuildCount);
        manager.ReplaceTexture("ver_tex", texA);
        Assert.Equal(1, manager.SubsetIndexRebuildCount);
        Assert.Same(texA, sub1.DiffuseMap);

        // Subsequent operations without registry mutation do not rebuild.
        manager.SetTextureForAnimation("ver_tex", "ver_tex");
        Assert.Equal(1, manager.SubsetIndexRebuildCount);

        // Adding a new mesh increments Version and rebuilds once on the next indexed lookup.
        var sub2 = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "ver_tex");
        var mesh2 = CreateMesh(sub2);
        ctx.Registry.Track(mesh2);
        manager.ReplaceTexture("ver_tex", texB);
        Assert.Equal(2, manager.SubsetIndexRebuildCount);
        Assert.Same(texB, sub1.DiffuseMap);
        Assert.Same(texB, sub2.DiffuseMap);

        // Removing a mesh increments Version and rebuilds once on next lookup.
        ctx.Registry.Untrack(mesh1);
        manager.DisposeTexture("ver_tex");
        Assert.Equal(3, manager.SubsetIndexRebuildCount);
        Assert.Same(whiteDefault, sub2.DiffuseMap);

        // Swapping to a new ModelMeshRegistry instance triggers a rebuild even when its Version starts at 1.
        var newRegistry = new ModelMeshRegistry();
        var sub3 = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "new_reg_tex");
        newRegistry.Track(CreateMesh(sub3));
        ctx.Registry = newRegistry;

        using var texC = new FakeShaderResourceView(403);
        manager.ReplaceTexture("new_reg_tex", texC);
        Assert.Equal(4, manager.SubsetIndexRebuildCount);
        Assert.Same(texC, sub3.DiffuseMap);
    }

    [Fact]
    public void IndexedOperations_AllocateZeroBytesAfterWarmup()
    {
        const int meshCount = 200;
        const int subsetsPerMesh = 4;
        const int textureCount = 100;
        const int ops = 25;

        using var whiteDefault = new FakeShaderResourceView(5000);
        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var names = new string[textureCount];
        var initialViews = new FakeShaderResourceView[textureCount];
        var replacementViews = new FakeShaderResourceView[ops];
        var warmupReplacement = new FakeShaderResourceView(5999);

        manager.BeginTextureUpdates();
        for (int i = 0; i < textureCount; i++)
        {
            names[i] = $"alloc_tex_{i:D3}";
            initialViews[i] = new FakeShaderResourceView(6000 + i);
            manager.ReplaceTexture(names[i], initialViews[i]);
        }
        manager.EndTextureUpdates();

        for (int i = 0; i < ops; i++)
            replacementViews[i] = new FakeShaderResourceView(7000 + i);

        for (int m = 0; m < meshCount; m++)
        {
            var subs = new SharpSubSet[subsetsPerMesh];
            for (int s = 0; s < subsetsPerMesh; s++)
            {
                int ti = (m * subsetsPerMesh + s) % textureCount;
                subs[s] = new SharpSubSet(0, 3, initialViews[ti], Vector4.One, names[ti]);
            }
            ctx.Registry.Track(CreateMesh(subs));
        }

        // Warmup index, animation buckets, and retiredScratch capacity.
        for (int i = 0; i < ops; i++)
            manager.SetTextureForAnimation(names[i], names[i + 1]);
        for (int i = 0; i < ops; i++)
            manager.SetTextureForAnimation(names[i], names[i]);
        manager.ReplaceTexture(names[textureCount - 1], warmupReplacement);

        // 1. SetTextureForAnimation must allocate 0 bytes.
        long animBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < ops; i++)
            manager.SetTextureForAnimation(names[i], names[i + 1]);
        long animAllocated = GC.GetAllocatedBytesForCurrentThread() - animBefore;
        Assert.Equal(0, animAllocated);

        // 2. Unbatched ReplaceTexture (including DisposeRetiredTextures) must allocate 0 bytes.
        long replaceBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < ops; i++)
            manager.ReplaceTexture(names[i], replacementViews[i]);
        long replaceAllocated = GC.GetAllocatedBytesForCurrentThread() - replaceBefore;
        Assert.Equal(0, replaceAllocated);

        // 3. Unbatched DisposeTexture (including DisposeRetiredTextures) must allocate 0 bytes.
        long disposeBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < ops; i++)
            manager.DisposeTexture(names[i]);
        long disposeAllocated = GC.GetAllocatedBytesForCurrentThread() - disposeBefore;
        Assert.Equal(0, disposeAllocated);

        for (int i = ops; i < textureCount; i++)
            initialViews[i].Dispose();
    }

    private sealed class PlainSetRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
        public HashSet<SharpMesh> Meshes { get; } = [];
        public ISet<SharpMesh> TrackedMeshes => Meshes;
        public SceneFogState? ActiveFogState { get; set; }
        public SharpMesh Cone { get; set; }
        public SharpMesh Pyramid { get; set; }
        public SharpMesh Torus { get; set; }
        public SharpMesh Cube { get; set; }
        public List<Vector3> ConeVertices { get; set; }
        public List<Triangle> ConeTriangles { get; set; }
        public List<Vector3> PyramidVertices { get; set; }
        public List<Triangle> PyramidTriangles { get; set; }
        public List<Vector3> TorusVertices { get; set; }
        public List<Triangle> TorusTriangles { get; set; }
        public List<Vector3> CubeVertices { get; set; }
        public List<Triangle> CubeTriangles { get; set; }
        public void CalculateTransformation(IRenderableAsset asset) { }
        public void CalculateTransformation(IAssetRenderAdapter adapter) { }
        public void SetupAsset(ISetupableAsset asset) { }
        public void SetupAsset(Action<SharpRenderer> setupAction) { }
    }

    [Fact]
    public void BatchedReplaceAndDispose_UsesSubsetIndexAcrossAllFourSlots_WithoutReapplyOrExtraRebuild()
    {
        using var whiteDefault = new FakeShaderResourceView(8000);
        using var diff1 = new FakeShaderResourceView(8001);
        using var lm1 = new FakeShaderResourceView(8002);
        using var lm2 = new FakeShaderResourceView(8003);
        using var dual1 = new FakeShaderResourceView(8004);
        using var dual2 = new FakeShaderResourceView(8005);
        using var jspDual1 = new FakeShaderResourceView(8006);
        using var jspDual2 = new FakeShaderResourceView(8007);
        using var unrelatedTex = new FakeShaderResourceView(8008);

        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var targetSub = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "b_diff")
        {
            LightmapName = "b_lm",
            DualTextureEffect = CreateDualEffect("b_dual"),
            JspDualTextureEffect = CreateDualEffect("b_jsp_dual")
        };

        bool reboundBeforeDispose = false;
        using var diff2 = new FakeShaderResourceView(8009, () =>
        {
            reboundBeforeDispose = ReferenceEquals(targetSub.DiffuseMap, whiteDefault);
        });

        ctx.Registry.Track(CreateMesh(targetSub));
        for (int i = 0; i < 40; i++)
            ctx.Registry.Track(CreateMesh(new SharpSubSet(0, 3, unrelatedTex, Vector4.One, $"b_unrelated_{i}")));

        // Warm up the index once.
        manager.ReplaceTexture("b_unrelated_0", unrelatedTex);
        int rebuildsBefore = manager.SubsetIndexRebuildCount;
        int reapplyBefore = manager.ReapplyTexturesCallCount;
        int touchedBefore = manager.IndexedSubsetsTouchedCount;

        // Batched initial bind across all four slots.
        manager.BeginTextureUpdates();
        manager.ReplaceTexture("b_diff", diff1);
        manager.ReplaceTexture("b_lm", lm1);
        manager.ReplaceTexture("b_dual", dual1);
        manager.ReplaceTexture("b_jsp_dual", jspDual1);
        Assert.Same(whiteDefault, targetSub.DiffuseMap);
        manager.EndTextureUpdates();

        Assert.Same(diff1, targetSub.DiffuseMap);
        Assert.Same(lm1, targetSub.Lightmap);
        Assert.Same(dual1, targetSub.DualTextureMap);
        Assert.Same(jspDual1, targetSub.JspDualTextureMap);
        Assert.Equal(rebuildsBefore, manager.SubsetIndexRebuildCount);
        Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
        Assert.Equal(touchedBefore + 4, manager.IndexedSubsetsTouchedCount);

        // Batched replacement disposes old views after rebinding.
        manager.BeginTextureUpdates();
        manager.ReplaceTexture("b_diff", diff2);
        manager.ReplaceTexture("b_lm", lm2);
        manager.ReplaceTexture("b_dual", dual2);
        manager.ReplaceTexture("b_jsp_dual", jspDual2);
        Assert.False(diff1.IsDisposed);
        manager.EndTextureUpdates();

        Assert.Same(diff2, targetSub.DiffuseMap);
        Assert.Same(lm2, targetSub.Lightmap);
        Assert.Same(dual2, targetSub.DualTextureMap);
        Assert.Same(jspDual2, targetSub.JspDualTextureMap);
        Assert.True(diff1.IsDisposed);
        Assert.True(lm1.IsDisposed);
        Assert.True(dual1.IsDisposed);
        Assert.True(jspDual1.IsDisposed);
        Assert.Equal(rebuildsBefore, manager.SubsetIndexRebuildCount);
        Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
        Assert.Equal(touchedBefore + 8, manager.IndexedSubsetsTouchedCount);

        // Batched disposal rebinds all four slots before disposing GPU views, with zero ReapplyTextures calls.
        manager.BeginTextureUpdates();
        manager.DisposeTexture("b_diff");
        manager.DisposeTexture("b_lm");
        manager.DisposeTexture("b_dual");
        manager.DisposeTexture("b_jsp_dual");
        Assert.False(diff2.IsDisposed);
        manager.EndTextureUpdates();

        Assert.True(reboundBeforeDispose);
        Assert.Same(whiteDefault, targetSub.DiffuseMap);
        Assert.Same(whiteDefault, targetSub.Lightmap);
        Assert.Null(targetSub.DualTextureMap);
        Assert.Null(targetSub.JspDualTextureMap);
        Assert.True(diff2.IsDisposed);
        Assert.True(lm2.IsDisposed);
        Assert.True(dual2.IsDisposed);
        Assert.True(jspDual2.IsDisposed);
        Assert.False(whiteDefault.IsDisposed);
        Assert.Equal(rebuildsBefore, manager.SubsetIndexRebuildCount);
        Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
        Assert.Equal(touchedBefore + 12, manager.IndexedSubsetsTouchedCount);
    }

    [Fact]
    public void BatchedMixedSameNameTransitions_ReconcileReplaceThenDisposeAndDisposeThenReplace()
    {
        using var whiteDefault = new FakeShaderResourceView(8100);
        using var initialA = new FakeShaderResourceView(8101);
        using var tempA = new FakeShaderResourceView(8102);
        using var initialB = new FakeShaderResourceView(8103);
        using var finalB = new FakeShaderResourceView(8104);

        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var subA = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "mix_a");
        var subB = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "mix_b");
        ctx.Registry.Track(CreateMesh(subA, subB));

        manager.ReplaceTexture("mix_a", initialA);
        manager.ReplaceTexture("mix_b", initialB);
        int reapplyBefore = manager.ReapplyTexturesCallCount;

        // Nested batch: mix_a is replaced then disposed; mix_b is disposed then replaced.
        manager.BeginTextureUpdates();
        manager.BeginTextureUpdates();
        manager.ReplaceTexture("mix_a", tempA);
        manager.DisposeTexture("mix_a");
        manager.DisposeTexture("mix_b");
        manager.ReplaceTexture("mix_b", finalB);
        manager.EndTextureUpdates();

        // Inner EndTextureUpdates must not flush yet.
        Assert.Same(initialA, subA.DiffuseMap);
        Assert.Same(initialB, subB.DiffuseMap);
        Assert.False(initialA.IsDisposed);
        Assert.False(tempA.IsDisposed);
        Assert.False(initialB.IsDisposed);

        manager.EndTextureUpdates();

        Assert.Same(whiteDefault, subA.DiffuseMap);
        Assert.True(initialA.IsDisposed);
        Assert.True(tempA.IsDisposed);
        Assert.Same(finalB, subB.DiffuseMap);
        Assert.True(initialB.IsDisposed);
        Assert.False(finalB.IsDisposed);
        Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
    }

    [Fact]
    public void BatchedRemovals_SharedShaderResourceView_EvaluatesRefCountAtFlushTime()
    {
        using var whiteDefault = new FakeShaderResourceView(8200);
        using var sharedSrv = new FakeShaderResourceView(8201);
        using var sharedSrv2 = new FakeShaderResourceView(8202);

        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var subA = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "bshared_a");
        var subB = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "bshared_b");
        var subC = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "bshared_c");
        var subD = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "bshared_d");
        ctx.Registry.Track(CreateMesh(subA, subB, subC, subD));

        manager.ReplaceTexture("bshared_a", sharedSrv);
        manager.ReplaceTexture("bshared_b", sharedSrv);
        manager.ReplaceTexture("bshared_c", sharedSrv2);
        manager.ReplaceTexture("bshared_d", sharedSrv2);

        // Removing only one of two names sharing sharedSrv keeps sharedSrv alive and subB bound.
        manager.BeginTextureUpdates();
        manager.DisposeTexture("bshared_a");
        manager.EndTextureUpdates();

        Assert.Same(whiteDefault, subA.DiffuseMap);
        Assert.Same(sharedSrv, subB.DiffuseMap);
        Assert.False(sharedSrv.IsDisposed);

        // Removing both names sharing sharedSrv2 in the same batch drops refcount to 0 at flush time.
        manager.BeginTextureUpdates();
        manager.DisposeTexture("bshared_c");
        manager.DisposeTexture("bshared_d");
        manager.EndTextureUpdates();

        Assert.Same(whiteDefault, subC.DiffuseMap);
        Assert.Same(whiteDefault, subD.DiffuseMap);
        Assert.True(sharedSrv2.IsDisposed);

        // Removing final name for sharedSrv disposes it.
        manager.BeginTextureUpdates();
        manager.DisposeTexture("bshared_b");
        manager.EndTextureUpdates();

        Assert.Same(whiteDefault, subB.DiffuseMap);
        Assert.True(sharedSrv.IsDisposed);
    }

    [Fact]
    public void BatchedRemovals_PreservesUnrelatedAnimatedSubsets_AndClearsRemovedAnimatedFrame()
    {
        using var whiteDefault = new FakeShaderResourceView(8300);
        using var baseKeep = new FakeShaderResourceView(8301);
        using var frameKeep = new FakeShaderResourceView(8302);
        using var baseReset = new FakeShaderResourceView(8303);
        using var frameRemove = new FakeShaderResourceView(8304);
        using var unrelatedRemove = new FakeShaderResourceView(8305);

        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var keepAnimSub = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "keep_base");
        var resetAnimSub = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "reset_base");
        var otherSub = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "other_remove");
        ctx.Registry.Track(CreateMesh(keepAnimSub, resetAnimSub, otherSub));

        manager.ReplaceTexture("keep_base", baseKeep);
        manager.ReplaceTexture("keep_frame", frameKeep);
        manager.ReplaceTexture("reset_base", baseReset);
        manager.ReplaceTexture("remove_frame", frameRemove);
        manager.ReplaceTexture("other_remove", unrelatedRemove);

        manager.SetTextureForAnimation("keep_base", "keep_frame");
        manager.SetTextureForAnimation("reset_base", "remove_frame");

        int rebuildsBefore = manager.SubsetIndexRebuildCount;
        int reapplyBefore = manager.ReapplyTexturesCallCount;

        manager.BeginTextureUpdates();
        manager.DisposeTexture("other_remove");
        manager.DisposeTexture("remove_frame");
        manager.EndTextureUpdates();

        // Unrelated animated subset must stay animated and bound to frameKeep.
        Assert.Equal("keep_frame", keepAnimSub.AnimatedTextureName);
        Assert.Same(frameKeep, keepAnimSub.DiffuseMap);

        // Subset animated to removed frame clears AnimatedTextureName and restores baseReset.
        Assert.Null(resetAnimSub.AnimatedTextureName);
        Assert.Same(baseReset, resetAnimSub.DiffuseMap);
        Assert.True(frameRemove.IsDisposed);

        Assert.Same(whiteDefault, otherSub.DiffuseMap);
        Assert.True(unrelatedRemove.IsDisposed);
        Assert.Equal(rebuildsBefore, manager.SubsetIndexRebuildCount);
        Assert.Equal(reapplyBefore, manager.ReapplyTexturesCallCount);
    }

    [Fact]
    public void BatchedUpdates_NonModelMeshRegistryFallback_UsesApplyPendingMeshesForReplacementsAndReapplyForRemovals()
    {
        using var whiteDefault = new FakeShaderResourceView(8400);
        using var texA1 = new FakeShaderResourceView(8401);
        using var texA2 = new FakeShaderResourceView(8402);
        using var texB1 = new FakeShaderResourceView(8403);

        var ctx = new PlainSetRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var subA = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "fb_a");
        var subB = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "fb_b");
        ctx.Meshes.Add(CreateMesh(subA, subB));

        // Replacements-only batch uses ApplyPendingMeshes without calling ReapplyTextures.
        manager.BeginTextureUpdates();
        manager.ReplaceTexture("fb_a", texA1);
        manager.ReplaceTexture("fb_b", texB1);
        manager.EndTextureUpdates();

        Assert.Same(texA1, subA.DiffuseMap);
        Assert.Same(texB1, subB.DiffuseMap);
        Assert.Equal(0, manager.ReapplyTexturesCallCount);

        // Mixed batch with a removal falls back to ReapplyTextures on non-ModelMeshRegistry.
        manager.BeginTextureUpdates();
        manager.ReplaceTexture("fb_a", texA2);
        manager.DisposeTexture("fb_b");
        manager.EndTextureUpdates();

        Assert.Same(texA2, subA.DiffuseMap);
        Assert.Same(whiteDefault, subB.DiffuseMap);
        Assert.True(texA1.IsDisposed);
        Assert.True(texB1.IsDisposed);
        Assert.Equal(1, manager.ReapplyTexturesCallCount);
    }

    [Fact]
    public void BatchedIndexedOperations_AllocateZeroBytesAfterWarmup()
    {
        const int meshCount = 200;
        const int subsetsPerMesh = 4;
        const int textureCount = 100;
        const int batchSize = 20;

        using var whiteDefault = new FakeShaderResourceView(9000);
        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var names = new string[textureCount];
        var initialViews = new FakeShaderResourceView[textureCount];
        var warmupReplaceViews = new FakeShaderResourceView[batchSize];
        var timedReplaceViews = new FakeShaderResourceView[batchSize];

        manager.BeginTextureUpdates();
        for (int i = 0; i < textureCount; i++)
        {
            names[i] = $"batch_alloc_tex_{i:D3}";
            initialViews[i] = new FakeShaderResourceView(9100 + i);
            manager.ReplaceTexture(names[i], initialViews[i]);
        }
        manager.EndTextureUpdates();

        for (int i = 0; i < batchSize; i++)
        {
            warmupReplaceViews[i] = new FakeShaderResourceView(9300 + i);
            timedReplaceViews[i] = new FakeShaderResourceView(9400 + i);
        }

        for (int m = 0; m < meshCount; m++)
        {
            var subs = new SharpSubSet[subsetsPerMesh];
            for (int s = 0; s < subsetsPerMesh; s++)
            {
                int ti = (m * subsetsPerMesh + s) % textureCount;
                subs[s] = new SharpSubSet(0, 3, initialViews[ti], Vector4.One, names[ti]);
            }
            ctx.Registry.Track(CreateMesh(subs));
        }

        // Warmup subset index, pending replacement/removal dictionaries, and retiredScratch capacity.
        manager.BeginTextureUpdates();
        for (int i = 0; i < batchSize; i++)
            manager.ReplaceTexture(names[i], warmupReplaceViews[i]);
        manager.EndTextureUpdates();

        manager.BeginTextureUpdates();
        for (int i = 0; i < batchSize; i++)
            manager.DisposeTexture(names[textureCount - 1 - i]);
        manager.EndTextureUpdates();

        // 1. Batched replace must allocate 0 bytes.
        long replaceBefore = GC.GetAllocatedBytesForCurrentThread();
        manager.BeginTextureUpdates();
        for (int i = 0; i < batchSize; i++)
            manager.ReplaceTexture(names[i], timedReplaceViews[i]);
        manager.EndTextureUpdates();
        long replaceAllocated = GC.GetAllocatedBytesForCurrentThread() - replaceBefore;
        Assert.Equal(0, replaceAllocated);

        // 2. Batched dispose must allocate 0 bytes.
        long disposeBefore = GC.GetAllocatedBytesForCurrentThread();
        manager.BeginTextureUpdates();
        for (int i = 0; i < batchSize; i++)
            manager.DisposeTexture(names[i]);
        manager.EndTextureUpdates();
        long disposeAllocated = GC.GetAllocatedBytesForCurrentThread() - disposeBefore;
        Assert.Equal(0, disposeAllocated);

        Assert.Equal(0, manager.ReapplyTexturesCallCount);

        for (int i = batchSize; i < textureCount - batchSize; i++)
            initialViews[i].Dispose();
    }

    [Fact]
    public void SetTextureForAnimation_SharedSubsets_TogglesReplacesAndDisposesBucketsCorrectly()
    {
        const int sharedSubsetCount = 64;
        const int lightmapOverlapCount = 8;

        using var whiteDefault = new FakeShaderResourceView(9500);
        using var baseTex = new FakeShaderResourceView(9501);
        using var frame1 = new FakeShaderResourceView(9502);
        using var frame1Updated = new FakeShaderResourceView(9503);
        using var frame2 = new FakeShaderResourceView(9504);
        using var frame2Updated = new FakeShaderResourceView(9505);
        using var frame2Readded = new FakeShaderResourceView(9506);
        using var frame3 = new FakeShaderResourceView(9507);

        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var sharedSubsets = new SharpSubSet[sharedSubsetCount];
        for (int i = 0; i < sharedSubsetCount; i++)
        {
            sharedSubsets[i] = new SharpSubSet(0, 3, baseTex, Vector4.One, "shared_anim_base")
            {
                LightmapName = i < lightmapOverlapCount ? "shared_anim_frame_1" : null
            };
        }
        ctx.Registry.Track(CreateMesh(sharedSubsets));

        manager.ReplaceTexture("shared_anim_base", baseTex);
        manager.ReplaceTexture("shared_anim_frame_1", frame1);
        manager.ReplaceTexture("shared_anim_frame_2", frame2);
        manager.ReplaceTexture("shared_anim_frame_3", frame3);

        int rebuildsAfterSetup = manager.SubsetIndexRebuildCount;

        // Toggle across multiple frames to exercise HashSet bucket removal and reuse across all shared subsets.
        manager.SetTextureForAnimation("shared_anim_base", "shared_anim_frame_1");
        manager.SetTextureForAnimation("shared_anim_base", "shared_anim_frame_2");
        manager.SetTextureForAnimation("shared_anim_base", "shared_anim_frame_1");
        manager.SetTextureForAnimation("shared_anim_base", "shared_anim_frame_2");

        Assert.Equal(rebuildsAfterSetup, manager.SubsetIndexRebuildCount);
        for (int i = 0; i < sharedSubsetCount; i++)
        {
            Assert.Equal("shared_anim_frame_2", sharedSubsets[i].AnimatedTextureName);
            Assert.Same(frame2, sharedSubsets[i].DiffuseMap);
        }

        // Replacing the active animated frame updates all shared subsets.
        int touchedBeforeReplace2 = manager.IndexedSubsetsTouchedCount;
        manager.ReplaceTexture("shared_anim_frame_2", frame2Updated);
        Assert.Equal(touchedBeforeReplace2 + sharedSubsetCount, manager.IndexedSubsetsTouchedCount);
        Assert.True(frame2.IsDisposed);
        for (int i = 0; i < sharedSubsetCount; i++)
            Assert.Same(frame2Updated, sharedSubsets[i].DiffuseMap);

        // Replacing the previous frame only touches subsets still referencing it via LightmapName.
        int touchedBeforeReplace1 = manager.IndexedSubsetsTouchedCount;
        manager.ReplaceTexture("shared_anim_frame_1", frame1Updated);
        Assert.Equal(touchedBeforeReplace1 + lightmapOverlapCount, manager.IndexedSubsetsTouchedCount);
        Assert.True(frame1.IsDisposed);
        for (int i = 0; i < sharedSubsetCount; i++)
        {
            Assert.Same(frame2Updated, sharedSubsets[i].DiffuseMap);
            if (i < lightmapOverlapCount)
                Assert.Same(frame1Updated, sharedSubsets[i].Lightmap);
            else
                Assert.Null(sharedSubsets[i].Lightmap);
        }

        // Disposing the active animated frame clears AnimatedTextureName, restores baseTex, and removes all
        // shared subsets from the frame_2 HashSet bucket during enumeration.
        int touchedBeforeDispose2 = manager.IndexedSubsetsTouchedCount;
        manager.DisposeTexture("shared_anim_frame_2");
        Assert.Equal(touchedBeforeDispose2 + sharedSubsetCount, manager.IndexedSubsetsTouchedCount);
        Assert.True(frame2Updated.IsDisposed);
        for (int i = 0; i < sharedSubsetCount; i++)
        {
            Assert.Null(sharedSubsets[i].AnimatedTextureName);
            Assert.Same(baseTex, sharedSubsets[i].DiffuseMap);
        }

        // Subsequent replace on the disposed frame touches 0 subsets because the bucket was emptied.
        int touchedBeforeReadd = manager.IndexedSubsetsTouchedCount;
        manager.ReplaceTexture("shared_anim_frame_2", frame2Readded);
        Assert.Equal(touchedBeforeReadd, manager.IndexedSubsetsTouchedCount);

        // Batched dispose after animation also clears all shared subsets without rebuilding or reapplying.
        manager.SetTextureForAnimation("shared_anim_base", "shared_anim_frame_3");
        int reapplyBeforeBatch = manager.ReapplyTexturesCallCount;
        int touchedBeforeBatchDispose = manager.IndexedSubsetsTouchedCount;
        manager.BeginTextureUpdates();
        manager.DisposeTexture("shared_anim_frame_3");
        manager.EndTextureUpdates();

        Assert.Equal(rebuildsAfterSetup, manager.SubsetIndexRebuildCount);
        Assert.Equal(reapplyBeforeBatch, manager.ReapplyTexturesCallCount);
        Assert.Equal(touchedBeforeBatchDispose + sharedSubsetCount, manager.IndexedSubsetsTouchedCount);
        Assert.True(frame3.IsDisposed);
        for (int i = 0; i < sharedSubsetCount; i++)
        {
            Assert.Null(sharedSubsets[i].AnimatedTextureName);
            Assert.Same(baseTex, sharedSubsets[i].DiffuseMap);
        }
    }

    [Fact]
    public void SharedSubsetAnimatedOperations_AllocateZeroBytesAfterWarmup()
    {
        const int sharedSubsetCount = 256;

        using var whiteDefault = new FakeShaderResourceView(9600);
        using var baseTex = new FakeShaderResourceView(9601);
        using var frameA = new FakeShaderResourceView(9602);
        using var frameB = new FakeShaderResourceView(9603);
        using var frameBWarmupReplace = new FakeShaderResourceView(9604);
        using var frameBTimedReplace = new FakeShaderResourceView(9605);
        using var warmupDisposeTex = new FakeShaderResourceView(9606);

        var ctx = new RegistryRenderContext { WhiteDefault = whiteDefault };
        var manager = new TextureManager(ctx, () => []);

        var sharedSubsets = new SharpSubSet[sharedSubsetCount];
        for (int i = 0; i < sharedSubsetCount; i++)
            sharedSubsets[i] = new SharpSubSet(0, 3, baseTex, Vector4.One, "zero_alloc_base");
        ctx.Registry.Track(CreateMesh(sharedSubsets));

        manager.ReplaceTexture("zero_alloc_base", baseTex);
        manager.ReplaceTexture("zero_alloc_frame_a", frameA);
        manager.ReplaceTexture("zero_alloc_frame_b", frameB);
        manager.ReplaceTexture("zero_alloc_warmup_dispose", warmupDisposeTex);

        // Warmup index, HashSet buckets for both animation frames, and retirement scratch capacity.
        manager.SetTextureForAnimation("zero_alloc_base", "zero_alloc_frame_a");
        manager.SetTextureForAnimation("zero_alloc_base", "zero_alloc_frame_b");
        manager.ReplaceTexture("zero_alloc_frame_b", frameBWarmupReplace);
        manager.DisposeTexture("zero_alloc_warmup_dispose");

        // 1. Alternating SetTextureForAnimation across shared subsets must allocate 0 bytes.
        long animBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
            manager.SetTextureForAnimation("zero_alloc_base", (i & 1) == 0 ? "zero_alloc_frame_a" : "zero_alloc_frame_b");
        long animAllocated = GC.GetAllocatedBytesForCurrentThread() - animBefore;
        Assert.Equal(0, animAllocated);

        // 2. ReplaceTexture on the active animated HashSet bucket must allocate 0 bytes.
        long replaceBefore = GC.GetAllocatedBytesForCurrentThread();
        manager.ReplaceTexture("zero_alloc_frame_b", frameBTimedReplace);
        long replaceAllocated = GC.GetAllocatedBytesForCurrentThread() - replaceBefore;
        Assert.Equal(0, replaceAllocated);

        // 3. DisposeTexture removing all shared subsets from the active animated HashSet bucket must allocate 0 bytes.
        long disposeBefore = GC.GetAllocatedBytesForCurrentThread();
        manager.DisposeTexture("zero_alloc_frame_b");
        long disposeAllocated = GC.GetAllocatedBytesForCurrentThread() - disposeBefore;
        Assert.Equal(0, disposeAllocated);

        for (int i = 0; i < sharedSubsetCount; i++)
        {
            Assert.Null(sharedSubsets[i].AnimatedTextureName);
            Assert.Same(baseTex, sharedSubsets[i].DiffuseMap);
        }
    }
}
