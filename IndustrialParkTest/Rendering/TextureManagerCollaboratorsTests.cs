using IndustrialPark;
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
using IndustrialPark.Rendering;
using Buffer11 = SharpDX.Direct3D11.Buffer;

namespace IndustrialParkTest.Rendering;

public class TextureManagerCollaboratorsTests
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

    private sealed class RecordingPipelineStateBinder : IPipelineStateBinder
    {
        public List<(int Slot, ShaderResourceView Resource)> PixelShaderResources { get; } = [];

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
        public void SetPixelShaderResource(int slot, ShaderResourceView resource) =>
            PixelShaderResources.Add((slot, resource));
        public void SetPrimitiveTopology(PrimitiveTopology topology) { }
        public void SetVertexBuffer(Buffer11 buffer, int stride, int offset) { }
        public void SetIndexBuffer(Buffer11 buffer, Format format, int offset) { }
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

    // -------------------------------------------------------------------------
    // TextureCatalog
    // -------------------------------------------------------------------------

    [Fact]
    public void TextureCatalog_HashCollisions_ResolvesLiveEntrySkipsDisposedAndSurvivesPartialRemoval()
    {
        var catalog = new TextureCatalog();
        using var lowerTex = new FakeShaderResourceView(1001);
        using var lowerReplacement = new FakeShaderResourceView(1002);
        using var upperTex = new FakeShaderResourceView(1003);

        const string lowerName = "crate_diffuse";
        const string upperName = "CRATE_DIFFUSE";
        uint sharedHash = BKDRHash.Calculate(lowerName);
        Assert.Equal(sharedHash, BKDRHash.Calculate(upperName));

        Assert.False(catalog.Set(lowerName, lowerTex, out ShaderResourceView prev));
        Assert.Null(prev);
        Assert.Equal(1, catalog.Count);
        Assert.True(catalog.TryGetTexture(lowerName, out ShaderResourceView resolvedByName));
        Assert.Same(lowerTex, resolvedByName);
        Assert.True(catalog.TryGetTexture(sharedHash, out ShaderResourceView resolvedByHash));
        Assert.Same(lowerTex, resolvedByHash);

        // Replacing existing key returns previous texture without duplicating hash bucket entry.
        Assert.True(catalog.Set(lowerName, lowerReplacement, out prev));
        Assert.Same(lowerTex, prev);
        Assert.True(catalog.TryGetTexture(sharedHash, out resolvedByHash));
        Assert.Same(lowerReplacement, resolvedByHash);

        // Adding colliding key keeps first live entry on hash lookup, and falls through if first is disposed.
        Assert.False(catalog.Set(upperName, upperTex, out _));
        Assert.Equal(2, catalog.Count);
        Assert.True(catalog.TryGetTexture(sharedHash, out resolvedByHash));
        Assert.Same(lowerReplacement, resolvedByHash);

        lowerReplacement.Dispose();
        Assert.False(catalog.TryGetTexture(lowerName, out _));
        Assert.True(catalog.TryGetTexture(sharedHash, out resolvedByHash));
        Assert.Same(upperTex, resolvedByHash);

        // Removing first colliding key leaves second intact in hash index.
        Assert.True(catalog.Remove(lowerName, out ShaderResourceView removed));
        Assert.Same(lowerReplacement, removed);
        Assert.Equal(1, catalog.Count);
        Assert.True(catalog.TryGetTexture(sharedHash, out resolvedByHash));
        Assert.Same(upperTex, resolvedByHash);

        // Removing last colliding key clears hash bucket.
        Assert.True(catalog.Remove(upperName, out removed));
        Assert.Same(upperTex, removed);
        Assert.Equal(0, catalog.Count);
        Assert.False(catalog.TryGetTexture(sharedHash, out _));
    }

    [Fact]
    public void TextureCatalog_ClearAndNullGuards_InvokeCallbackAndResetState()
    {
        var catalog = new TextureCatalog();
        using var texA = new FakeShaderResourceView(1010);
        using var texB = new FakeShaderResourceView(1011);

        Assert.False(catalog.TryGetTexture((string)null, out _));
        Assert.False(catalog.Remove(null, out _));
        Assert.False(catalog.Remove("missing", out _));

        catalog.Set("tex_a", texA, out _);
        catalog.Set("tex_b", texB, out _);

        var cleared = new List<ShaderResourceView>();
        catalog.Clear(cleared.Add);

        Assert.Equal(2, cleared.Count);
        Assert.Contains(texA, cleared);
        Assert.Contains(texB, cleared);
        Assert.Equal(0, catalog.Count);
        Assert.False(catalog.TryGetTexture("tex_a", out _));
        Assert.False(catalog.TryGetTexture(BKDRHash.Calculate("tex_b"), out _));
    }

    // -------------------------------------------------------------------------
    // TextureRetirementTracker
    // -------------------------------------------------------------------------

    [Fact]
    public void TextureRetirementTracker_SharedSrvRefCounts_DefersDisposalUntilAllReferencesReleased()
    {
        var tracker = new TextureRetirementTracker();
        using var whiteDefault = new FakeShaderResourceView(2000);
        using var sharedSrv = new FakeShaderResourceView(2001);
        using var replacementSrv = new FakeShaderResourceView(2002);

        // Assign sharedSrv under two distinct texture names.
        tracker.TrackAssignment(hadOld: false, oldTexture: null, newTexture: sharedSrv, defaultWhiteTexture: whiteDefault);
        tracker.TrackAssignment(hadOld: false, oldTexture: null, newTexture: sharedSrv, defaultWhiteTexture: whiteDefault);
        Assert.Equal(2, tracker.GetActiveRefCount(sharedSrv));
        Assert.True(tracker.HasActiveReferences(sharedSrv));

        // Replacing one name decrements ref count to 1 and retires sharedSrv, but DisposeRetired must keep it alive.
        tracker.TrackAssignment(hadOld: true, oldTexture: sharedSrv, newTexture: replacementSrv, defaultWhiteTexture: whiteDefault);
        Assert.Equal(1, tracker.GetActiveRefCount(sharedSrv));
        Assert.Equal(1, tracker.GetActiveRefCount(replacementSrv));
        Assert.Equal(1, tracker.RetiredCount);

        tracker.DisposeRetired(device: null);
        Assert.False(sharedSrv.IsDisposed);
        Assert.False(replacementSrv.IsDisposed);

        // Re-assigning the same SRV to itself does not change ref count or retire it.
        tracker.TrackAssignment(hadOld: true, oldTexture: sharedSrv, newTexture: sharedSrv, defaultWhiteTexture: whiteDefault);
        Assert.Equal(1, tracker.GetActiveRefCount(sharedSrv));

        // Releasing the final reference allows DisposeRetired to dispose sharedSrv.
        tracker.DecrementActiveRefCount(sharedSrv);
        tracker.Retire(sharedSrv, whiteDefault);
        Assert.False(tracker.HasActiveReferences(sharedSrv));

        tracker.DisposeRetired(device: null);
        Assert.True(sharedSrv.IsDisposed);
        Assert.Equal(0, tracker.RetiredCount);
        Assert.False(replacementSrv.IsDisposed);

        // DefaultWhiteTexture must never be retired or disposed.
        tracker.Retire(whiteDefault, whiteDefault);
        Assert.Equal(0, tracker.RetiredCount);
        tracker.DisposeRetired(device: null);
        Assert.False(whiteDefault.IsDisposed);
    }

    [Fact]
    public void TextureRetirementTracker_DisposeRetired_EvictsFromSharpDeviceBeforeDisposing()
    {
        var tracker = new TextureRetirementTracker();
        using var whiteDefault = new FakeShaderResourceView(2010);
        var binder = new RecordingPipelineStateBinder();
        using var device = new SharpDevice(binder, null, null, null, null, null, null, null, null, null, null);

        bool evictedBeforeDispose = false;
        FakeShaderResourceView doomed = null;
        doomed = new FakeShaderResourceView(2011, () =>
        {
            int countBeforeRebind = binder.PixelShaderResources.Count;
            device.SetPixelShaderResource(0, doomed);
            evictedBeforeDispose = binder.PixelShaderResources.Count == countBeforeRebind + 1;
        });

        using (doomed)
        {
            device.SetPixelShaderResource(0, doomed);
            Assert.Single(binder.PixelShaderResources);

            tracker.TrackAssignment(hadOld: false, oldTexture: null, newTexture: doomed, defaultWhiteTexture: whiteDefault);
            tracker.ClearActiveRefCounts();
            tracker.Retire(doomed, whiteDefault);
            tracker.DisposeRetired(device);

            Assert.True(evictedBeforeDispose);
            Assert.True(doomed.IsDisposed);
        }
    }

    // -------------------------------------------------------------------------
    // TextureSubsetIndex
    // -------------------------------------------------------------------------

    [Fact]
    public void TextureSubsetIndex_VersionedRebuilds_RebuildsOnTrackUntrackSwapAndDirtyReapply()
    {
        var index = new TextureSubsetIndex();
        var catalog = new TextureCatalog();
        using var whiteDefault = new FakeShaderResourceView(3000);
        using var texA = new FakeShaderResourceView(3001);
        using var texB = new FakeShaderResourceView(3002);
        using var texC = new FakeShaderResourceView(3003);

        var registry1 = new ModelMeshRegistry();
        var sub1 = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "tex_ver");
        var mesh1 = CreateMesh(sub1);
        registry1.Track(mesh1);

        Assert.Equal(0, index.RebuildCount);
        index.ApplyReplace(registry1, "tex_ver", texA, whiteDefault);
        Assert.Equal(1, index.RebuildCount);
        Assert.Same(texA, sub1.DiffuseMap);

        // Repeated indexed operation without mutation does not rebuild.
        index.ApplyReplace(registry1, "tex_ver", texB, whiteDefault);
        Assert.Equal(1, index.RebuildCount);
        Assert.Same(texB, sub1.DiffuseMap);

        // Tracking a new mesh increments Version and rebuilds once.
        var sub2 = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "tex_ver");
        registry1.Track(CreateMesh(sub2));
        index.ApplyReplace(registry1, "tex_ver", texA, whiteDefault);
        Assert.Equal(2, index.RebuildCount);
        Assert.Same(texA, sub2.DiffuseMap);

        // Animating and then calling ReapplyAll marks index dirty for next lookup.
        catalog.Set("tex_ver", texA, out _);
        index.SetTextureForAnimation(registry1, "tex_ver", "anim_frame", texB);
        Assert.Equal(2, index.RebuildCount);
        Assert.Equal("anim_frame", sub1.AnimatedTextureName);

        index.ReapplyAll(registry1, catalog, whiteDefault);
        Assert.Null(sub1.AnimatedTextureName);
        Assert.Same(texA, sub1.DiffuseMap);

        index.ApplyReplace(registry1, "tex_ver", texB, whiteDefault);
        Assert.Equal(3, index.RebuildCount);

        // Swapping to a new ModelMeshRegistry rebuilds even if its Version matches.
        var registry2 = new ModelMeshRegistry();
        var sub3 = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "tex_swap");
        registry2.Track(CreateMesh(sub3));
        index.ApplyReplace(registry2, "tex_swap", texC, whiteDefault);
        Assert.Equal(4, index.RebuildCount);
        Assert.Same(texC, sub3.DiffuseMap);
    }

    [Fact]
    public void TextureSubsetIndex_AnimationBucketsAndActiveNameRebinding_IsolateSlotsCorrectly()
    {
        var index = new TextureSubsetIndex();
        var catalog = new TextureCatalog();
        using var whiteDefault = new FakeShaderResourceView(3100);
        using var baseTex = new FakeShaderResourceView(3101);
        using var baseUpdated = new FakeShaderResourceView(3102);
        using var frame1 = new FakeShaderResourceView(3103);
        using var frame1Updated = new FakeShaderResourceView(3104);
        using var frame2 = new FakeShaderResourceView(3105);

        catalog.Set("base_tex", baseTex, out _);
        catalog.Set("frame_1", frame1, out _);
        catalog.Set("frame_2", frame2, out _);

        var registry = new ModelMeshRegistry();
        var sub = new SharpSubSet(0, 3, baseTex, Vector4.One, "base_tex")
        {
            LightmapName = "frame_1",
            DualTextureEffect = CreateDualEffect("dual_tex"),
            JspDualTextureEffect = CreateDualEffect("jsp_dual_tex")
        };
        var nullDiffuseSub = new SharpSubSet(0, 3, whiteDefault, Vector4.One, null);
        registry.Track(CreateMesh(sub, nullDiffuseSub));

        // Animate base_tex -> frame_1.
        index.SetTextureForAnimation(registry, "base_tex", "frame_1", frame1);
        Assert.Equal(1, index.RebuildCount);
        Assert.Equal("frame_1", sub.AnimatedTextureName);
        Assert.Same(frame1, sub.DiffuseMap);

        // Replacing base_tex while animated to frame_1 must NOT overwrite DiffuseMap (PR #522 invariant).
        catalog.Set("base_tex", baseUpdated, out _);
        index.ApplyReplace(registry, "base_tex", baseUpdated, whiteDefault);
        Assert.Same(frame1, sub.DiffuseMap);

        // Switching animation to frame_2 keeps sub indexed under frame_1 because LightmapName == "frame_1".
        index.SetTextureForAnimation(registry, "base_tex", "frame_2", frame2);
        Assert.Equal(1, index.RebuildCount);
        Assert.Same(frame2, sub.DiffuseMap);

        catalog.Set("frame_1", frame1Updated, out _);
        index.ApplyReplace(registry, "frame_1", frame1Updated, whiteDefault);
        Assert.Same(frame1Updated, sub.Lightmap);
        Assert.Same(frame2, sub.DiffuseMap);

        // Disposing frame_2 clears AnimatedTextureName and restores DiffuseMap to latest baseUpdated.
        catalog.Remove("frame_2", out _);
        Assert.True(index.TryApplyDispose(registry, "frame_2", frame2, oldTextureHasZeroRefs: true, catalog, whiteDefault));
        Assert.Null(sub.AnimatedTextureName);
        Assert.Same(baseUpdated, sub.DiffuseMap);

        // Null DiffuseMapName subsets are indexed and animated cleanly.
        index.SetTextureForAnimation(registry, null, "frame_1", frame1Updated);
        Assert.Equal("frame_1", nullDiffuseSub.AnimatedTextureName);
        Assert.Same(frame1Updated, nullDiffuseSub.DiffuseMap);

        // Non-registry IEnumerable<SharpMesh> returns false from TryApplyDispose and supports fallback ApplyReplace.
        var plainSet = new HashSet<SharpMesh> { CreateMesh(new SharpSubSet(0, 3, whiteDefault, Vector4.One, "plain")) };
        Assert.False(index.TryApplyDispose(plainSet, "plain", frame1, oldTextureHasZeroRefs: true, catalog, whiteDefault));
        index.ApplyReplace(plainSet, "plain", baseTex, whiteDefault);
        foreach (SharpMesh m in plainSet)
            Assert.Same(baseTex, m.SubSets[0].DiffuseMap);
    }

    // -------------------------------------------------------------------------
    // TextureUpdateBatcher
    // -------------------------------------------------------------------------

    [Fact]
    public void TextureUpdateBatcher_NestedBeginEnd_TracksDepthAndThrowsOnUnderflow()
    {
        var batcher = new TextureUpdateBatcher();

        Assert.False(batcher.IsBatching);
        Assert.Equal(0, batcher.UpdateDepth);
        Assert.Throws<InvalidOperationException>((Action)(() => batcher.End()));

        batcher.Begin();
        batcher.Begin();
        Assert.True(batcher.IsBatching);
        Assert.Equal(2, batcher.UpdateDepth);

        Assert.False(batcher.End());
        Assert.True(batcher.IsBatching);
        Assert.Equal(1, batcher.UpdateDepth);

        Assert.True(batcher.End());
        Assert.False(batcher.IsBatching);
        Assert.Equal(0, batcher.UpdateDepth);

        Assert.Throws<InvalidOperationException>((Action)(() => batcher.End()));
    }

    [Fact]
    public void TextureUpdateBatcher_PendingReplacementsAndRemovals_ResolveAuthoritativeActiveNamesAcrossAllSlots()
    {
        var batcher = new TextureUpdateBatcher();
        var catalog = new TextureCatalog();
        using var whiteDefault = new FakeShaderResourceView(4000);
        using var initialTex = new FakeShaderResourceView(4001);
        using var animTex = new FakeShaderResourceView(4002);
        using var lmTex = new FakeShaderResourceView(4003);
        using var dualTex = new FakeShaderResourceView(4004);
        using var jspDualTex = new FakeShaderResourceView(4005);

        var sub = new SharpSubSet(0, 3, initialTex, Vector4.One, "base_diff")
        {
            AnimatedTextureName = "anim_active",
            LightmapName = "lm_slot",
            DualTextureEffect = CreateDualEffect("dual_slot"),
            JspDualTextureEffect = CreateDualEffect("jsp_dual_slot")
        };
        var registry = new ModelMeshRegistry();
        registry.Track(CreateMesh(sub));

        batcher.Begin();
        catalog.Set("anim_active", animTex, out _);
        catalog.Set("lm_slot", lmTex, out _);
        catalog.Set("dual_slot", dualTex, out _);
        catalog.Set("jsp_dual_slot", jspDualTex, out _);
        batcher.RecordReplacement("anim_active", animTex);
        batcher.RecordReplacement("lm_slot", lmTex);
        batcher.RecordReplacement("dual_slot", dualTex);
        batcher.RecordReplacement("jsp_dual_slot", jspDualTex);

        Assert.True(batcher.HasPendingNames);
        Assert.True(batcher.ContainsPendingName("anim_active"));
        Assert.False(batcher.ContainsPendingName("base_diff"));

        batcher.ApplyPendingMeshes(registry, catalog, whiteDefault);
        Assert.Same(animTex, sub.DiffuseMap);
        Assert.Same(lmTex, sub.Lightmap);
        Assert.Same(dualTex, sub.DualTextureMap);
        Assert.Same(jspDualTex, sub.JspDualTextureMap);

        // ClearPending clears pending replacements and removals without touching updateDepth.
        batcher.RecordRemoval("removed_tex", initialTex);
        Assert.True(batcher.HasPendingRemovals);
        Assert.True(batcher.HasPendingChanges);
        batcher.ClearPending();
        Assert.False(batcher.HasPendingNames);
        Assert.False(batcher.HasPendingRemovals);
        Assert.False(batcher.HasPendingChanges);
        Assert.Equal(1, batcher.UpdateDepth);

        // Reset clears pending replacements, removals, and updateDepth.
        batcher.Begin();
        batcher.RecordReplacement("base_diff", initialTex);
        batcher.RecordRemoval("removed_tex", initialTex);
        batcher.Reset();
        Assert.False(batcher.IsBatching);
        Assert.Equal(0, batcher.UpdateDepth);
        Assert.False(batcher.HasPendingNames);
        Assert.False(batcher.HasPendingRemovals);
        Assert.False(batcher.HasPendingChanges);
    }

    [Fact]
    public void TextureUpdateBatcher_ReconcilesSameNameTransitions_AndEnumeratesWithoutBoxing()
    {
        var batcher = new TextureUpdateBatcher();
        using var tex1 = new FakeShaderResourceView(4100);
        using var tex2 = new FakeShaderResourceView(4101);
        using var tex3 = new FakeShaderResourceView(4102);

        // Replace then remove: pending replacement cleared, pending removal recorded.
        batcher.RecordReplacement("same_a", tex1);
        Assert.True(batcher.HasPendingNames);
        Assert.False(batcher.HasPendingRemovals);

        batcher.RecordRemoval("same_a", tex1);
        Assert.False(batcher.HasPendingNames);
        Assert.True(batcher.HasPendingRemovals);
        Assert.False(batcher.ContainsPendingName("same_a"));

        // Remove then replace: pending removal cleared, pending replacement recorded.
        batcher.RecordReplacement("same_a", tex2);
        Assert.True(batcher.HasPendingNames);
        Assert.False(batcher.HasPendingRemovals);
        Assert.True(batcher.ContainsPendingName("same_a"));

        // Distinct names coexist in both dictionaries.
        batcher.RecordRemoval("removed_b", tex3);
        Assert.True(batcher.HasPendingNames);
        Assert.True(batcher.HasPendingRemovals);

        int replaceCount = 0;
        using (var replacements = batcher.GetPendingReplacementsEnumerator())
        {
            while (replacements.MoveNext())
            {
                Assert.Equal("same_a", replacements.Current.Key);
                Assert.Same(tex2, replacements.Current.Value);
                replaceCount++;
            }
        }
        Assert.Equal(1, replaceCount);

        int removalCount = 0;
        using (var removals = batcher.GetPendingRemovalsEnumerator())
        {
            while (removals.MoveNext())
            {
                Assert.Equal("removed_b", removals.Current.Key);
                Assert.Same(tex3, removals.Current.Value);
                removalCount++;
            }
        }
        Assert.Equal(1, removalCount);
    }

    [Fact]
    public void TextureSubsetIndex_TryApplyBatch_DispatchesRemovalsAndReplacementsOnceAndRejectsNonRegistry()
    {
        var index = new TextureSubsetIndex();
        var catalog = new TextureCatalog();
        var retirementTracker = new TextureRetirementTracker();
        var batcher = new TextureUpdateBatcher();

        using var whiteDefault = new FakeShaderResourceView(4200);
        using var oldTex = new FakeShaderResourceView(4201);
        using var newTex = new FakeShaderResourceView(4202);
        using var removedTex = new FakeShaderResourceView(4203);

        var subReplace = new SharpSubSet(0, 3, oldTex, Vector4.One, "batch_replace");
        var subRemove = new SharpSubSet(0, 3, removedTex, Vector4.One, "batch_remove");
        var subUnrelated = new SharpSubSet(0, 3, whiteDefault, Vector4.One, "batch_unrelated");

        var registry = new ModelMeshRegistry();
        registry.Track(CreateMesh(subReplace, subRemove, subUnrelated));

        catalog.Set("batch_replace", newTex, out _);
        retirementTracker.TrackAssignment(hadOld: false, oldTexture: null, newTexture: newTex, defaultWhiteTexture: whiteDefault);
        batcher.RecordReplacement("batch_replace", newTex);
        batcher.RecordRemoval("batch_remove", removedTex);

        // Non-ModelMeshRegistry returns false so caller can run fallback.
        var plainSet = new HashSet<SharpMesh> { CreateMesh(new SharpSubSet(0, 3, whiteDefault, Vector4.One, "batch_replace")) };
        Assert.False(index.TryApplyBatch(plainSet, batcher, catalog, retirementTracker, whiteDefault));
        Assert.Equal(0, index.RebuildCount);

        // ModelMeshRegistry builds index once and updates only affected subsets.
        Assert.True(index.TryApplyBatch(registry, batcher, catalog, retirementTracker, whiteDefault));
        Assert.Equal(1, index.RebuildCount);
        Assert.Equal(2, index.SubsetsTouchedCount);
        Assert.Same(newTex, subReplace.DiffuseMap);
        Assert.Same(whiteDefault, subRemove.DiffuseMap);
        Assert.Same(whiteDefault, subUnrelated.DiffuseMap);
    }
}
