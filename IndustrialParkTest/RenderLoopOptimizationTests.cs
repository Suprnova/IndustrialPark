using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

public class RenderLoopOptimizationTests
{
    private sealed class DummyRenderableAsset(uint id) : IRenderableAsset
    {
        public uint assetID { get; } = id;

        public void CalculateTransformation(SharpRenderer renderer) { }
        public float GetDistanceFrom(Vector3 position) => 0f;
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
    }

    [Fact]
    public void SortJspNodes_MatchesOrderJspNodesIncludingStability()
    {
        var nodeInfos = new[]
        {
            new xJSPNodeInfo { sortOrder = 2, nodeFlags = 0 },
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 2 },
            new xJSPNodeInfo { sortOrder = 1, nodeFlags = 0 },
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0 },
            new xJSPNodeInfo { sortOrder = 2, nodeFlags = 2 },
            new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0 },
            new xJSPNodeInfo { sortOrder = 2, nodeFlags = 0 },
        };

        var linqEntries = Enumerable.Range(0, nodeInfos.Length)
            .Select(i => (Asset: (AssetJSP)null, AtomicIndex: i, NodeInfos: nodeInfos))
            .ToList();
        var expectedOrder = SharpRenderer.OrderJspNodes(linqEntries)
            .Select(n => n.AtomicIndex)
            .ToArray();

        var scratch = new List<SharpRenderer.JspRenderNode>();
        for (int i = 0; i < nodeInfos.Length; i++)
            scratch.Add(new SharpRenderer.JspRenderNode(null, i, nodeInfos, i));

        SharpRenderer.SortJspNodes(scratch);

        Assert.Equal(expectedOrder, scratch.Select(n => n.AtomicIndex).ToArray());
    }

    [Fact]
    public void SortTransparentEntries_OrdersByDepthDescendingThenAssetIdAscending()
    {
        var a1 = new DummyRenderableAsset(0x30);
        var a2 = new DummyRenderableAsset(0x10);
        var a3 = new DummyRenderableAsset(0x20);
        var a4 = new DummyRenderableAsset(0x05);

        var entries = new List<SharpRenderer.TransparentRenderEntry>
        {
            new(a1, 10f),
            new(a2, 25f),
            new(a3, 10f),
            new(a4, 10f),
        };

        SharpRenderer.SortTransparentEntries(entries);

        Assert.Equal(new uint[] { 0x10, 0x05, 0x20, 0x30 }, entries.Select(e => e.Asset.assetID).ToArray());
    }

    [Theory]
    [InlineData(FormWindowState.Minimized, true, 800, 600, true)]
    [InlineData(FormWindowState.Normal, false, 800, 600, true)]
    [InlineData(FormWindowState.Normal, true, 0, 600, true)]
    [InlineData(FormWindowState.Normal, true, 800, 0, true)]
    [InlineData(FormWindowState.Normal, true, 0, 0, true)]
    [InlineData(FormWindowState.Normal, true, 800, 600, false)]
    [InlineData(FormWindowState.Maximized, true, 1920, 1080, false)]
    public void ShouldPauseRendering_HandlesWindowVisibilityAndSize(
        FormWindowState windowState,
        bool visible,
        int width,
        int height,
        bool expectedPaused)
    {
        Assert.Equal(expectedPaused, SharpRenderer.ShouldPauseRendering(windowState, visible, new Size(width, height)));
    }

    [Fact]
    public void AssetRenderer_SnapshotsReflectAddAndRemoveWithoutCopyingOnRead()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var a1 = new DummyRenderableAsset(1);
        var a2 = new DummyRenderableAsset(2);

        Assert.Empty(renderer.GetRenderableAssetsSnapshot());

        renderer.AddToRenderableAssets(a1);
        renderer.AddToRenderableAssets(a2);

        var snap1 = renderer.GetRenderableAssetsSnapshot();
        var snap2 = renderer.GetRenderableAssetsSnapshot();
        Assert.Equal(2, snap1.Length);
        Assert.True(snap1.Equals(snap2));

        renderer.RemoveFromRenderableAssets(a1);
        var snap3 = renderer.GetRenderableAssetsSnapshot();
        Assert.Single(snap3);
        Assert.Equal(2u, snap3[0].assetID);
        Assert.Equal(2, snap1.Length);
    }

    [Fact]
    public void ArchiveSoak_ReportsProgressViaIProgress()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ArchiveSoakTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var reports = new List<ArchiveSoakProgress>();
            IProgress<ArchiveSoakProgress> progress = new InlineProgress(reports.Add);

            string report = ArchiveSoak.Run(progress, [tempDir], cancellationToken: TestContext.Current.CancellationToken);

            Assert.Contains("INDUSTRIAL PARK SOAK REPORT", report);
            Assert.Single(reports);
            Assert.Equal(0, reports[0].Completed);
            Assert.Equal(0, reports[0].Total);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void AssetLODT_UnsubscribedLoadDoesNotMutateGlobalDistances()
    {
        const uint existingModelId = 0x11111111u;
        const uint soakModelId = 0x22222222u;

        var activeLodt = new AssetLODT("ACTIVE_LODT")
        {
            Entries = [new EntryLODT(GameVersion.BFBB) { BaseModel = existingModelId, MaxDistance = 123f }]
        };
        activeLodt.RegisterGlobalEntries();
        try
        {
            Assert.Equal(123f, AssetLODT.MaxDistanceTo(existingModelId));

            var soakLodt = new AssetLODT("SOAK_LODT")
            {
                Entries =
                [
                    new EntryLODT(GameVersion.BFBB) { BaseModel = existingModelId, MaxDistance = 999f },
                    new EntryLODT(GameVersion.BFBB) { BaseModel = soakModelId, MaxDistance = 456f }
                ]
            };

            Assert.Equal(123f, AssetLODT.MaxDistanceTo(existingModelId));
            Assert.Equal(SharpRenderer.DefaultLODTDistance, AssetLODT.MaxDistanceTo(soakModelId));

            soakLodt.Dispose();
            Assert.Equal(123f, AssetLODT.MaxDistanceTo(existingModelId));
        }
        finally
        {
            activeLodt.Dispose();
        }

        Assert.Equal(SharpRenderer.DefaultLODTDistance, AssetLODT.MaxDistanceTo(existingModelId));
    }

    [Fact]
    public void AssetPICKAndTPIK_UnsubscribedLoadDoesNotMutateGlobalDictionaries()
    {
        const uint existingHash = 0x33333333u;
        const uint existingModel = 0x44444444u;
        const uint soakHash = 0x55555555u;

        AssetPICK.pickEntries.Clear();
        AssetTPIK.tpikEntries.Clear();

        var activeTpik = new AssetTPIK("ACTIVE_TPIK")
        {
            Entries = [new EntryTPIK { PickupHash = existingHash, Model = existingModel }]
        };
        activeTpik.RegisterGlobalEntries();

        byte[] pickData;
        using (var writer = new EndianBinaryWriter(Endianness.Big))
        {
            writer.WriteMagic("PICK");
            writer.Write(1);
            new EntryPICK { PickupHash = soakHash, Model = 0x66666666u }.Serialize(writer);
            pickData = writer.ToArray();
        }
        var pickRecord = new AssetRecord
        {
            AssetID = 0x100,
            AssetKind = new AssetKind(AssetType.PickupTable),
            Flags = default,
            AssetName = "SOAK_PICK",
            AssetFileName = "",
            Checksum = 0,
            Data = pickData,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube,
            FileSize = pickData.Length
        };

        try
        {
            AssetPICK.pickEntries[existingHash] = existingModel;

            var soakPick = Assert.IsType<AssetPICK>(AssetService.ConvertRecordToAsset(pickRecord, testBuild: false, out var error));
            Assert.Equal(ErrorReason.NoError, error.reason);

            Assert.True(AssetPICK.pickEntries.TryGetValue(existingHash, out uint pickModel));
            Assert.Equal(existingModel, pickModel);
            Assert.False(AssetPICK.pickEntries.ContainsKey(soakHash));

            soakPick.Dispose();
            Assert.True(AssetPICK.pickEntries.ContainsKey(existingHash));

            var soakTpik = new AssetTPIK("SOAK_TPIK")
            {
                Entries = [new EntryTPIK { PickupHash = soakHash, Model = 0x77777777u }]
            };

            Assert.True(AssetTPIK.tpikEntries.TryGetValue(existingHash, out EntryTPIK tpikEntry));
            Assert.Equal(existingModel, (uint)tpikEntry.Model);
            Assert.False(AssetTPIK.tpikEntries.ContainsKey(soakHash));

            soakTpik.Dispose();
            Assert.True(AssetTPIK.tpikEntries.ContainsKey(existingHash));
        }
        finally
        {
            activeTpik.Dispose();
            AssetPICK.pickEntries.Clear();
            AssetTPIK.tpikEntries.Clear();
        }
    }

    private sealed class InlineProgress(Action<ArchiveSoakProgress> callback) : IProgress<ArchiveSoakProgress>
    {
        public void Report(ArchiveSoakProgress value) => callback(value);
    }

    private sealed class DummyModelAdapter(uint id) : IModelResourceAdapter
    {
        public uint AssetID { get; } = id;
        public object TargetAsset => null;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix => Matrix.Identity;
        public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
    }

    private static SharpRenderer CreateHeadlessSharpRenderer(AssetRenderer assetRenderer, GpuResourceRegistry gpuResources)
    {
        var renderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
        renderer.Assets = assetRenderer;
        typeof(SharpRenderer)
            .GetField("<GpuResources>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(renderer, gpuResources);
        return renderer;
    }

    [Fact]
    public void JspRenderNode_CarriesResolvedAdapterAndModel_DrawNodeSkipsRegistryLookups()
    {
        var gpuResources = new GpuResourceRegistry();
        var assetRenderer = new AssetRenderer(gpuResources: gpuResources) { PauseMatrixRecalculation = true };
        var sharpRenderer = CreateHeadlessSharpRenderer(assetRenderer, gpuResources);

        var jsp = (AssetJSP)RuntimeHelpers.GetUninitializedObject(typeof(AssetJSP));
        jsp.assetID = 0x4001u;
        jsp.assetName = "TEST_JSP";
        jsp.assetType = AssetType.JSP;

        var model = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        gpuResources.SetModel(jsp.assetID, model);

        assetRenderer.AddToRenderableAssets(jsp);
        var jspAdapter = assetRenderer.GetJspRenderAdapter(jsp);
        var resolvedModel = gpuResources.GetModel(jsp.assetID);

        var nodeInfos = new[] { new xJSPNodeInfo { sortOrder = 0, nodeFlags = 0 } };
        var node = new SharpRenderer.JspRenderNode(jsp, 0, nodeInfos, 0, jspAdapter, resolvedModel);

        Assert.Same(jspAdapter, node.Adapter);
        Assert.Same(model, node.Model);

        int jspLookupsBefore = assetRenderer.JspRenderAdapterLookupCount;
        int modelLookupsBefore = gpuResources.ModelLookupCount;

        // Passing the resolved model (here null so RenderJsp is a no-op without D3D) must not lock either registry.
        node.Adapter.DrawNode(sharpRenderer, model: null, node.AtomicIndex, node.NodeInfos);

        Assert.Equal(jspLookupsBefore, assetRenderer.JspRenderAdapterLookupCount);
        Assert.Equal(modelLookupsBefore, gpuResources.ModelLookupCount);

        // Contrast: legacy overload without resolved model queries GpuResourceRegistry.GetModel.
        gpuResources.ReleaseModel(jsp.assetID);
        node.Adapter.DrawNode(sharpRenderer, node.AtomicIndex, node.NodeInfos);
        Assert.Equal(modelLookupsBefore + 1, gpuResources.ModelLookupCount);
    }

    [Fact]
    public void RegistryVersionCounters_IncrementOnlyOnMutationsAndRemainStableOnReads()
    {
        var gpuResources = new GpuResourceRegistry();
        var assetRenderer = new AssetRenderer(gpuResources: gpuResources) { PauseMatrixRecalculation = true };

        int renderVer0 = assetRenderer.RenderAdaptersVersion;
        int modelAdapterVer0 = assetRenderer.ModelAdaptersVersion;
        int gpuModelVer0 = gpuResources.ModelVersion;

        // Reads do not bump versions.
        _ = assetRenderer.TryGetRenderAdapter(0x1u, out _);
        _ = assetRenderer.GetModelAdapter(0x1u);
        _ = gpuResources.GetModel(0x1u);

        Assert.Equal(renderVer0, assetRenderer.RenderAdaptersVersion);
        Assert.Equal(modelAdapterVer0, assetRenderer.ModelAdaptersVersion);
        Assert.Equal(gpuModelVer0, gpuResources.ModelVersion);

        // Render adapter add/remove bumps RenderAdaptersVersion.
        var dummyRenderable = new DummyRenderableAsset(0x10u);
        assetRenderer.AddToRenderableAssets(dummyRenderable);
        int renderVer1 = assetRenderer.RenderAdaptersVersion;
        Assert.True(renderVer1 > renderVer0);

        assetRenderer.RemoveFromRenderableAssets(dummyRenderable);
        int renderVer2 = assetRenderer.RenderAdaptersVersion;
        Assert.True(renderVer2 > renderVer1);

        // Model adapter add/remove bumps ModelAdaptersVersion.
        var dummyModel = new DummyModelAdapter(0x20u);
        assetRenderer.AddModelAdapter(dummyModel);
        int modelAdapterVer1 = assetRenderer.ModelAdaptersVersion;
        Assert.True(modelAdapterVer1 > modelAdapterVer0);

        assetRenderer.RemoveModelAdapter(dummyModel);
        int modelAdapterVer2 = assetRenderer.ModelAdaptersVersion;
        Assert.True(modelAdapterVer2 > modelAdapterVer1);

        // GpuResourceRegistry SetModel / ReleaseModel bumps ModelVersion.
        var rwModel = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        gpuResources.SetModel(0x30u, rwModel);
        int gpuModelVer1 = gpuResources.ModelVersion;
        Assert.True(gpuModelVer1 > gpuModelVer0);

        // Setting the exact same reference is a no-op.
        gpuResources.SetModel(0x30u, rwModel);
        Assert.Equal(gpuModelVer1, gpuResources.ModelVersion);

        gpuResources.ReleaseModel(0x30u);
        int gpuModelVer2 = gpuResources.ModelVersion;
        Assert.True(gpuModelVer2 > gpuModelVer1);
    }

    private sealed class CountingModelAdapterLookup : IModelAdapterLookup
    {
        private readonly Dictionary<uint, IModelResourceAdapter> adapters = new();
        public int ModelAdaptersVersion { get; set; }
        public int LookupCount { get; private set; }

        public void Set(uint modelId, IModelResourceAdapter adapter)
        {
            adapters[modelId] = adapter;
            ModelAdaptersVersion++;
        }

        public void Remove(uint modelId)
        {
            adapters.Remove(modelId);
            ModelAdaptersVersion++;
        }

        public IModelResourceAdapter GetModelAdapter(uint assetID)
        {
            LookupCount++;
            return adapters.TryGetValue(assetID, out var adapter) ? adapter : null;
        }
    }

    private sealed class CountingPickupTableLookup : IPickupTableLookup
    {
        private readonly Dictionary<uint, uint> entries = new();
        public int PickupTableVersion { get; set; }
        public int LookupCount { get; private set; }

        public void Set(uint pickupHash, uint modelId)
        {
            entries[pickupHash] = modelId;
            PickupTableVersion++;
        }

        public void Remove(uint pickupHash)
        {
            entries.Remove(pickupHash);
            PickupTableVersion++;
        }

        public bool TryGetPickupModel(uint pickupHash, out uint modelId)
        {
            LookupCount++;
            return entries.TryGetValue(pickupHash, out modelId);
        }
    }

    private sealed class TrackingModelAdapter(uint id, bool specialBlend = false, Matrix? transform = null) : IModelResourceAdapter
    {
        public uint AssetID { get; } = id;
        public object TargetAsset => null;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix { get; } = transform ?? Matrix.Identity;
        public int DrawCount { get; private set; }
        public int SpecialBlendCount { get; private set; }

        public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected) => DrawCount++;
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer)
        {
            SpecialBlendCount++;
            return specialBlend;
        }
        public void ApplyScale(Vector3 factor) { }
    }

    private static SharpRenderer CreateHeadlessSharpRendererWithScene(
        AssetRenderer assetRenderer,
        SceneStateService sceneState = null,
        AssetVisibilityState visibility = null)
    {
        var renderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
        renderer.Assets = assetRenderer;
        typeof(SharpRenderer)
            .GetField("<SceneState>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(renderer, sceneState ?? assetRenderer.SceneState);
        typeof(SharpRenderer)
            .GetField("<Visibility>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(renderer, visibility ?? assetRenderer.Visibility);
        renderer.Camera = new SharpCamera();
        renderer.frustum = new BoundingFrustum(Matrix.OrthoLH(200f, 200f, -200f, 200f));
        return renderer;
    }

    [Fact]
    public void VersionedModelAdapterCache_CachesHitsAndMissesAndInvalidatesOnChange()
    {
        var sourceA = new CountingModelAdapterLookup();
        var sourceB = new CountingModelAdapterLookup();
        var model1 = new TrackingModelAdapter(0x101u);
        var model1Replacement = new TrackingModelAdapter(0x101u);
        var model2 = new TrackingModelAdapter(0x102u);

        VersionedModelAdapterCache cache = default;

        // Null source and zero modelId never query the lookup.
        Assert.Null(cache.Resolve(null, 0x101u));
        Assert.Null(cache.Resolve(sourceA, 0u));
        Assert.Equal(0, sourceA.LookupCount);

        // Negative (null) lookup is cached at the current version.
        Assert.Null(cache.Resolve(sourceA, 0x101u));
        Assert.Null(cache.Resolve(sourceA, 0x101u));
        Assert.Equal(1, sourceA.LookupCount);

        // Version bump invalidates cached null and resolves the new adapter.
        sourceA.Set(0x101u, model1);
        Assert.Same(model1, cache.Resolve(sourceA, 0x101u));
        Assert.Same(model1, cache.Resolve(sourceA, 0x101u));
        Assert.Equal(2, sourceA.LookupCount);

        // Replacing model bumps version and refreshes cached reference.
        sourceA.Set(0x101u, model1Replacement);
        Assert.Same(model1Replacement, cache.Resolve(sourceA, 0x101u));
        Assert.Equal(3, sourceA.LookupCount);

        // Changing modelId invalidates cache.
        sourceA.Set(0x102u, model2);
        Assert.Same(model2, cache.Resolve(sourceA, 0x102u));
        Assert.Same(model2, cache.Resolve(sourceA, 0x102u));
        Assert.Equal(4, sourceA.LookupCount);

        // Switching source invalidates cache.
        sourceB.Set(0x102u, model1);
        Assert.Same(model1, cache.Resolve(sourceB, 0x102u));
        Assert.Same(model1, cache.Resolve(sourceB, 0x102u));
        Assert.Equal(1, sourceB.LookupCount);

        // Removing model bumps version and returns null again.
        sourceB.Remove(0x102u);
        Assert.Null(cache.Resolve(sourceB, 0x102u));
        Assert.Null(cache.Resolve(sourceB, 0x102u));
        Assert.Equal(2, sourceB.LookupCount);
    }

    [Fact]
    public void VersionedPickupModelCache_CachesHitsAndMissesAndInvalidatesOnChange()
    {
        var sourceA = new CountingPickupTableLookup();
        var sourceB = new CountingPickupTableLookup();
        VersionedPickupModelCache cache = default;

        // Null source never queries.
        Assert.False(cache.TryResolve(null, 0x201u, out uint nullModel));
        Assert.Equal(0u, nullModel);
        Assert.Equal(0, sourceA.LookupCount);

        // Negative lookup is cached at version 0.
        Assert.False(cache.TryResolve(sourceA, 0x201u, out uint missingModel));
        Assert.Equal(0u, missingModel);
        Assert.False(cache.TryResolve(sourceA, 0x201u, out missingModel));
        Assert.Equal(1, sourceA.LookupCount);

        // Version bump resolves newly added entry and caches it.
        sourceA.Set(0x201u, 0xA001u);
        Assert.True(cache.TryResolve(sourceA, 0x201u, out uint resolved));
        Assert.Equal(0xA001u, resolved);
        Assert.Equal(0xA001u, cache.ResolveModelId(sourceA, 0x201u));
        Assert.Equal(2, sourceA.LookupCount);

        // Changing pickupHash invalidates cache.
        sourceA.Set(0x202u, 0xA002u);
        Assert.Equal(0xA002u, cache.ResolveModelId(sourceA, 0x202u));
        Assert.Equal(0xA002u, cache.ResolveModelId(sourceA, 0x202u));
        Assert.Equal(3, sourceA.LookupCount);

        // Switching source invalidates cache.
        sourceB.Set(0x202u, 0xB002u);
        Assert.Equal(0xB002u, cache.ResolveModelId(sourceB, 0x202u));
        Assert.Equal(0xB002u, cache.ResolveModelId(sourceB, 0x202u));
        Assert.Equal(1, sourceB.LookupCount);

        // Removing entry invalidates and caches negative result.
        sourceB.Remove(0x202u);
        Assert.False(cache.TryResolve(sourceB, 0x202u, out resolved));
        Assert.Equal(0u, resolved);
        Assert.False(cache.TryResolve(sourceB, 0x202u, out resolved));
        Assert.Equal(2, sourceB.LookupCount);
    }

    [Fact]
    public void EntityAndDynaRenderAdapters_CacheModelAdapterAcrossFramesAndRefreshOnVersionBump()
    {
        var sceneState = new SceneStateService();
        var assetRenderer = new AssetRenderer(sceneState: sceneState) { PauseMatrixRecalculation = true };
        var renderer = CreateHeadlessSharpRendererWithScene(assetRenderer, sceneState);

        const uint entityModelId = 0x5101u;
        const uint evilEntityModelId = 0x5102u;
        const uint dynaEnemyModelId = 0x5103u;
        const uint evilEnemyModelId = 0x5104u;
        const uint pickupHash = 0x5105u;
        const uint pickupModelId = 0x5106u;

        var entityModel = new TrackingModelAdapter(entityModelId, specialBlend: false);
        var entityModelV2 = new TrackingModelAdapter(entityModelId, specialBlend: true);
        var evilEntityModel = new TrackingModelAdapter(evilEntityModelId, specialBlend: false);
        var dynaEnemyModel = new TrackingModelAdapter(dynaEnemyModelId, specialBlend: false);
        var evilEnemyModel = new TrackingModelAdapter(evilEnemyModelId, specialBlend: false);
        var pickupModel = new TrackingModelAdapter(pickupModelId, specialBlend: false);

        assetRenderer.AddModelAdapter(entityModel);
        assetRenderer.AddModelAdapter(evilEntityModel);
        assetRenderer.AddModelAdapter(dynaEnemyModel);
        assetRenderer.AddModelAdapter(evilEnemyModel);
        assetRenderer.AddModelAdapter(pickupModel);
        sceneState.SetPickEntry(pickupHash, pickupModelId);

        // Legacy EntityRenderAdapter
        var simp = (AssetSIMP)RuntimeHelpers.GetUninitializedObject(typeof(AssetSIMP));
        simp.assetID = 0x6001u;
        simp.assetName = "LEGACY_SIMP";
        simp.Model = entityModelId;
        var legacyEntityAdapter = new EntityRenderAdapter(simp, assetRenderer);

        // EvilHopEntityRenderAdapter
        var evilSimp = new EvilHop.Assets.SimpleObjectAsset { Id = new EvilHop.Common.AssetId(0x6002u), Name = "EVIL_SIMP" };
        evilSimp.Physical.ModelId = new EvilHop.Common.AssetId(evilEntityModelId);
        var evilSimpHost = AssetHost.FromEvilHop(evilSimp, GameVersion.BFBB, Platform.GameCube);
        var evilEntityAdapter = new EvilHopEntityRenderAdapter(evilSimpHost, evilSimp, assetRenderer);

        // Legacy DynaEnemyRenderAdapter
        var dynaEnemy = (DynaEnemyStandard)RuntimeHelpers.GetUninitializedObject(typeof(DynaEnemyStandard));
        dynaEnemy.assetID = 0x6003u;
        dynaEnemy.assetName = "LEGACY_DYNA_ENEMY";
        dynaEnemy.Model = dynaEnemyModelId;
        var dynaEnemyAdapter = new DynaEnemyRenderAdapter(dynaEnemy);

        // EvilHopEnemySbRenderAdapter
        var evilEnemy = new EvilHop.Assets.EnemySBStandardDynamicAsset { Id = new EvilHop.Common.AssetId(0x6004u), Name = "EVIL_DYNA_ENEMY" };
        evilEnemy.Physical.ModelId = new EvilHop.Common.AssetId(evilEnemyModelId);
        var evilEnemyHost = AssetHost.FromEvilHop(evilEnemy, GameVersion.Incredibles, Platform.GameCube);
        var evilEnemyAdapter = new EvilHopEnemySbRenderAdapter(evilEnemyHost, evilEnemy);

        // Legacy PickupEntityRenderAdapter
        var pkup = (AssetPKUP)RuntimeHelpers.GetUninitializedObject(typeof(AssetPKUP));
        pkup.assetID = 0x6005u;
        pkup.assetName = "LEGACY_PKUP";
        pkup.PickReferenceID = pickupHash;
        var legacyPickupAdapter = new PickupEntityRenderAdapter(pkup, assetRenderer);

        // EvilHopPickupEntityRenderAdapter
        var evilPickup = new EvilHop.Assets.PickupAsset { Id = new EvilHop.Common.AssetId(0x6006u), Name = "EVIL_PKUP", PickupHash = pickupHash };
        var evilPickupHost = AssetHost.FromEvilHop(evilPickup, GameVersion.BFBB, Platform.GameCube);
        var evilPickupAdapter = new EvilHopPickupEntityRenderAdapter(evilPickupHost, evilPickup, assetRenderer);

        IAssetRenderAdapter[] adapters =
        [
            legacyEntityAdapter,
            evilEntityAdapter,
            dynaEnemyAdapter,
            evilEnemyAdapter,
            legacyPickupAdapter,
            evilPickupAdapter,
        ];

        int lookupsBefore = assetRenderer.ModelAdapterLookupCount;

        // First frame warms each adapter's cache (1 lookup per adapter across SpecialBlendMode + Draw).
        foreach (var adapter in adapters)
        {
            Assert.False(adapter.SpecialBlendMode(renderer));
            adapter.Draw(renderer);
        }

        int lookupsAfterWarmup = assetRenderer.ModelAdapterLookupCount;
        Assert.Equal(lookupsBefore + adapters.Length, lookupsAfterWarmup);

        // Steady-state frames perform zero model adapter lookups.
        for (int frame = 0; frame < 5; frame++)
        {
            foreach (var adapter in adapters)
            {
                Assert.False(adapter.SpecialBlendMode(renderer));
                adapter.Draw(renderer);
            }
        }

        Assert.Equal(lookupsAfterWarmup, assetRenderer.ModelAdapterLookupCount);
        Assert.Equal(6, entityModel.DrawCount);
        Assert.Equal(6, evilEntityModel.DrawCount);
        Assert.Equal(6, dynaEnemyModel.DrawCount);
        Assert.Equal(6, evilEnemyModel.DrawCount);
        Assert.Equal(12, pickupModel.DrawCount);

        // Replacing entityModel bumps ModelAdaptersVersion; next call refreshes to entityModelV2.
        assetRenderer.AddModelAdapter(entityModelV2);
        Assert.True(legacyEntityAdapter.SpecialBlendMode(renderer));
        legacyEntityAdapter.Draw(renderer);
        Assert.Equal(1, entityModelV2.DrawCount);
        int afterReplace = assetRenderer.ModelAdapterLookupCount;
        Assert.Equal(lookupsAfterWarmup + 1, afterReplace);

        // Steady-state again after refresh.
        Assert.True(legacyEntityAdapter.SpecialBlendMode(renderer));
        legacyEntityAdapter.Draw(renderer);
        Assert.Equal(afterReplace, assetRenderer.ModelAdapterLookupCount);

        // Removing model bumps ModelAdaptersVersion and falls back to null (SpecialBlendMode == true).
        assetRenderer.RemoveModelAdapter(entityModelV2);
        Assert.True(legacyEntityAdapter.SpecialBlendMode(renderer));
        int afterRemove = assetRenderer.ModelAdapterLookupCount;
        Assert.Equal(afterReplace + 1, afterRemove);

        // Negative null lookup stays cached across subsequent calls.
        Assert.True(legacyEntityAdapter.SpecialBlendMode(renderer));
        Assert.Equal(afterRemove, assetRenderer.ModelAdapterLookupCount);

        // Zero model ID never increments lookup count and preserves SpecialBlendMode == true fallback.
        simp.Model = 0;
        Assert.True(legacyEntityAdapter.SpecialBlendMode(renderer));
        Assert.Equal(afterRemove, assetRenderer.ModelAdapterLookupCount);
    }

    [Fact]
    public void DynaInPickupRenderAdapter_CachesPrimaryAndPulseModelsSeparately()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var renderer = CreateHeadlessSharpRendererWithScene(assetRenderer);

        const uint tpikHash = 0x7101u;
        const uint mainModelId = 0x7102u;
        const uint pulseModelId = 0x7103u;

        var mainModel = new TrackingModelAdapter(mainModelId, specialBlend: false);
        var pulseModel = new TrackingModelAdapter(pulseModelId, specialBlend: false);
        assetRenderer.AddModelAdapter(mainModel);
        assetRenderer.AddModelAdapter(pulseModel);

        var inPickup = (DynaGObjectInPickup)RuntimeHelpers.GetUninitializedObject(typeof(DynaGObjectInPickup));
        inPickup.assetID = 0x7104u;
        inPickup.assetName = "TEST_IN_PICKUP";
        inPickup.PickupHash = tpikHash;

        AssetTPIK.tpikEntries[tpikHash] = new EntryTPIK
        {
            PickupHash = tpikHash,
            Model = mainModelId,
            PulseModel = pulseModelId,
            ColorRed = 1f,
            ColorGreen = 1f,
            ColorBlue = 1f,
        };

        try
        {
            var adapter = new DynaInPickupRenderAdapter(inPickup);
            int before = assetRenderer.ModelAdapterLookupCount;

            // Warmup: 1 lookup for Model + 1 lookup for PulseModel.
            Assert.False(adapter.SpecialBlendMode(renderer));
            adapter.Draw(renderer);
            Assert.Equal(before + 2, assetRenderer.ModelAdapterLookupCount);

            // Steady-state: zero additional lookups.
            for (int i = 0; i < 4; i++)
            {
                Assert.False(adapter.SpecialBlendMode(renderer));
                adapter.Draw(renderer);
            }

            Assert.Equal(before + 2, assetRenderer.ModelAdapterLookupCount);
            Assert.Equal(5, mainModel.DrawCount);
            Assert.Equal(5, pulseModel.DrawCount);
        }
        finally
        {
            AssetTPIK.tpikEntries.Remove(tpikHash);
        }
    }

    [Fact]
    public void PickupRenderAdapters_QueryPickupTableOncePerVersionAcrossRenderLoopCalls()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
            var renderer = CreateHeadlessSharpRendererWithScene(assetRenderer);
            var lookup = new CountingPickupTableLookup();

            const uint pickupHash = 0x8101u;
            const uint modelIdV1 = 0x8102u;
            const uint modelIdV2 = 0x8103u;
            var modelV1 = new TrackingModelAdapter(modelIdV1, specialBlend: false, transform: Matrix.Scaling(2f));
            var modelV2 = new TrackingModelAdapter(modelIdV2, specialBlend: true, transform: Matrix.Scaling(3f));
            assetRenderer.AddModelAdapter(modelV1);
            assetRenderer.AddModelAdapter(modelV2);
            lookup.Set(pickupHash, modelIdV1);

            var legacyPkup = (AssetPKUP)RuntimeHelpers.GetUninitializedObject(typeof(AssetPKUP));
            legacyPkup.assetID = 0x8201u;
            legacyPkup.assetName = "LEGACY_PICKUP";
            legacyPkup.PickReferenceID = pickupHash;
            var legacyAdapter = new PickupEntityRenderAdapter(legacyPkup, assetRenderer, pickupTableLookup: lookup);

            var evilPkup = new EvilHop.Assets.PickupAsset
            {
                Id = new EvilHop.Common.AssetId(0x8202u),
                Name = "EVIL_PICKUP",
                PickupHash = pickupHash,
                Scale = System.Numerics.Vector3.One
            };
            var evilHost = AssetHost.FromEvilHop(evilPkup, GameVersion.BFBB, Platform.GameCube);
            var evilAdapter = new EvilHopPickupEntityRenderAdapter(evilHost, evilPkup, assetRenderer, pickupTableLookup: lookup);

            EntityRenderAdapter.MovementPreview = true;

            int modelLookupsBefore = assetRenderer.ModelAdapterLookupCount;

            // Multiple frames exercising ShouldDraw, SpecialBlendMode, Draw, and LocalWorld.
            for (int frame = 0; frame < 4; frame++)
            {
                _ = legacyAdapter.ShouldDraw(renderer);
                Assert.False(legacyAdapter.SpecialBlendMode(renderer));
                _ = legacyAdapter.LocalWorld(renderer);
                legacyAdapter.Draw(renderer);

                _ = evilAdapter.ShouldDraw(renderer);
                Assert.False(evilAdapter.SpecialBlendMode(renderer));
                _ = evilAdapter.LocalWorld(renderer);
                evilAdapter.Draw(renderer);
            }

            // Exactly 1 pickup table lookup per adapter for this PickupTableVersion (2 total, not 3-4 per frame).
            Assert.Equal(2, lookup.LookupCount);
            // Exactly 1 model adapter lookup per adapter for this ModelAdaptersVersion.
            Assert.Equal(modelLookupsBefore + 2, assetRenderer.ModelAdapterLookupCount);

            // Mutating pickup table bumps PickupTableVersion and refreshes both adapters once.
            lookup.Set(pickupHash, modelIdV2);
            Assert.True(legacyAdapter.SpecialBlendMode(renderer));
            legacyAdapter.Draw(renderer);
            _ = legacyAdapter.LocalWorld(renderer);
            Assert.True(evilAdapter.SpecialBlendMode(renderer));
            evilAdapter.Draw(renderer);
            _ = evilAdapter.LocalWorld(renderer);

            Assert.Equal(4, lookup.LookupCount);
            Assert.Equal(modelLookupsBefore + 4, assetRenderer.ModelAdapterLookupCount);
            Assert.Equal(2, modelV2.DrawCount);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }
}
