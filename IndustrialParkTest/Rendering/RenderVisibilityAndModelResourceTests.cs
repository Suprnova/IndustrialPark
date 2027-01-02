using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.Rendering;
using Asset = IndustrialPark.Assets.Asset;
using EvilLink = EvilHop.Assets.Link;
using Link = IndustrialPark.Assets.Link;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.Rendering;

[Collection("MovementPreviewTests")]
public class RenderVisibilityAndModelResourceTests
{
    private sealed class CullingTestAdapter : AssetRenderAdapterBase
    {
        private readonly float distance;

        public CullingTestAdapter(float distance)
        {
            this.distance = distance;
        }

        public override uint AssetID => 0xAA000001u;
        public override object TargetAsset => this;
        public override bool IsSelected => false;
        public override void CalculateTransformation(SharpRenderer renderer) { }
        public override bool ShouldDraw(SharpRenderer renderer) => true;
        public override void Draw(SharpRenderer renderer) { }
        public override float GetDistanceFrom(Vector3 position) => distance;

        public bool CallInstanceShouldDrawWidget(
            SharpRenderer renderer,
            bool isSelected,
            bool isInvisible,
            bool isHidden,
            ref BoundingBox box,
            float maxDistance = SharpRenderer.DefaultLODTDistance) =>
            ShouldDrawWidget(renderer, isSelected, isInvisible, isHidden, ref box, maxDistance);

        public bool CallInstanceShouldDrawSphereWidget(
            SharpRenderer renderer,
            bool isSelected,
            bool isInvisible,
            bool isHidden,
            ref BoundingSphere sphere,
            float maxDistance = SharpRenderer.DefaultLODTDistance) =>
            ShouldDrawSphereWidget(renderer, isSelected, isInvisible, isHidden, ref sphere, maxDistance);

        public bool CallInstanceShouldDrawCameraWidget(
            SharpRenderer renderer,
            bool isSelected,
            bool isInvisible,
            bool isHidden,
            ref BoundingBox box,
            float minDistance,
            float maxDistance = SharpRenderer.DefaultLODTDistance) =>
            ShouldDrawCameraWidget(renderer, isSelected, isInvisible, isHidden, ref box, minDistance, maxDistance);

        public bool CallInstanceShouldDrawEntity(
            SharpRenderer renderer,
            bool isSelected,
            bool isInvisible,
            bool isHidden,
            bool movementPreview,
            uint modelId,
            ref BoundingBox box) =>
            ShouldDrawEntity(renderer, isSelected, isInvisible, isHidden, movementPreview, modelId, ref box);
    }

    private sealed class NoAllocOutlineBackend : SelectionOutlinePass.IOutlineBackend
    {
        public bool SelectionMaskMode { get; set; }
        public int DrawFullscreenOutlineCalls { get; private set; }
        public int LastThickness { get; private set; }
        public int CleanupCalls { get; private set; }

        public void SetSelectionMaskTarget() { }
        public void SetDefaultTargets() { }
        public void SetFillModeSolid() { }
        public void SetFillModeDefault() => CleanupCalls++;
        public void SetCullModeDefault() { }
        public void SetCullModeNone() { }
        public void ApplyRasterState() { }
        public void SetDefaultDepthState() { }
        public void SetDepthStateNone() { }
        public void SetBlendStateAlphaBlend() { }
        public void UpdateAllStates() { }
        public void ClearOutlineShaderResource() { }

        public void DrawFullscreenOutline(int thickness)
        {
            DrawFullscreenOutlineCalls++;
            LastThickness = thickness;
        }
    }

    private sealed class CountingRenderAdapter(uint id) : IAssetRenderAdapter
    {
        public int DrawCalls { get; private set; }
        public SharpRenderer LastRenderer { get; private set; }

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

        public void Draw(SharpRenderer renderer)
        {
            DrawCalls++;
            LastRenderer = renderer;
        }

        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
    }

    private sealed class TrackingDisposable : IDisposable
    {
        private int disposeCount;
        public int DisposeCount => Volatile.Read(ref disposeCount);
        public void Dispose() => Interlocked.Increment(ref disposeCount);
    }

    private sealed class MixedArchiveContext : IArchiveContext
    {
        private readonly Dictionary<uint, Asset> legacyAssets = new();
        private readonly Dictionary<uint, AssetHost> hosts = new();

        public void AddLegacy(Asset asset) => legacyAssets[asset.assetID] = asset;
        public void AddHost(AssetHost host) => hosts[host.AssetID] = host;

        public bool AssetExists(uint assetID) => hosts.ContainsKey(assetID) || legacyAssets.ContainsKey(assetID);

        public string GetAssetName(uint assetID)
        {
            if (hosts.TryGetValue(assetID, out var host))
                return host.AssetName;
            if (legacyAssets.TryGetValue(assetID, out var asset))
                return asset.assetName;
            return $"0x{assetID:X8}";
        }

        public bool TryGetHost(uint assetID, out AssetHost host) => hosts.TryGetValue(assetID, out host);
        public bool TryGetAsset(uint assetID, out Asset asset) => legacyAssets.TryGetValue(assetID, out asset);

        public bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset
        {
            if (legacyAssets.TryGetValue(assetID, out var found) && found is T typed)
            {
                asset = typed;
                return true;
            }
            asset = null;
            return false;
        }

        public bool ContainsAssetInOpenArchives(uint assetID) => AssetExists(assetID);
    }

    private static SharpRenderer CreateHeadlessSharpRenderer(
        AssetRenderer assetRenderer = null,
        SceneStateService sceneState = null,
        GpuResourceRegistry gpuResources = null,
        BoundingFrustum? frustum = null)
    {
        var renderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
        var resolvedGpu = gpuResources ?? new GpuResourceRegistry();
        var resolvedSceneState = sceneState ?? new SceneStateService();
        renderer.Assets = assetRenderer ?? new AssetRenderer(sceneState: resolvedSceneState, gpuResources: resolvedGpu) { PauseMatrixRecalculation = true };
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.GpuResources), resolvedGpu);
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.SceneState), resolvedSceneState);
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.Visibility), new AssetVisibilityState());
        renderer.Camera = new SharpCamera();
        renderer.frustum = frustum ?? new BoundingFrustum(Matrix.OrthoLH(100f, 100f, -100f, 100f));
        return renderer;
    }

    private static void SetAutoPropertyBackingField(object target, string propertyName, object value)
    {
        FieldInfo field = target.GetType().GetField(
            $"<{propertyName}>k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(target, value);
    }

    private static Link CreateLegacyDrivenByLink(uint targetAssetId) =>
        new(GameVersion.BFBB)
        {
            EventSendBFBB = BFBBEvent.Drivenby,
            TargetAsset = targetAssetId
        };

    private static EvilLink CreateEvilDrivenByLink(uint targetAssetId) =>
        new()
        {
            DestinationEvent = (short)BFBBEvent.Drivenby,
            DestinationAssetId = new AssetId(targetAssetId),
            Params = ImmutableArray.Create<Parameter>(
                new FloatParameter(0f),
                new FloatParameter(0f),
                new FloatParameter(0f),
                new FloatParameter(0f))
        };

    [Fact]
    public void InstanceShouldDrawHelpers_MatchStaticHelpers()
    {
        var sceneState = new SceneStateService { RenderBasedOnLodt = true };
        const uint modelId = 0x55000001u;
        sceneState.SetLodMaxDistance(modelId, 50f);
        var renderer = CreateHeadlessSharpRenderer(sceneState: sceneState);

        var nearAdapter = new CullingTestAdapter(distance: 25f);
        var farAdapter = new CullingTestAdapter(distance: 100f);
        var inBox = new BoundingBox(new Vector3(-1f, -1f, -1f), new Vector3(1f, 1f, 1f));
        var outBox = new BoundingBox(new Vector3(500f, 500f, 500f), new Vector3(501f, 501f, 501f));
        var inSphere = new BoundingSphere(Vector3.Zero, 1f);
        var outSphere = new BoundingSphere(new Vector3(500f, 500f, 500f), 1f);

        foreach (var adapter in new[] { nearAdapter, farAdapter })
        {
            Func<Vector3, float> dist = adapter.GetDistanceFrom;
            foreach (bool isSelected in new[] { false, true })
            foreach (bool isInvisible in new[] { false, true })
            foreach (bool isHidden in new[] { false, true })
            {
                Assert.Equal(
                    AssetRenderAdapterBase.ShouldDrawWidget(renderer, isSelected, isInvisible, isHidden, dist, ref inBox, maxDistance: 50f),
                    adapter.CallInstanceShouldDrawWidget(renderer, isSelected, isInvisible, isHidden, ref inBox, maxDistance: 50f));
                Assert.Equal(
                    AssetRenderAdapterBase.ShouldDrawWidget(renderer, isSelected, isInvisible, isHidden, dist, ref outBox, maxDistance: 50f),
                    adapter.CallInstanceShouldDrawWidget(renderer, isSelected, isInvisible, isHidden, ref outBox, maxDistance: 50f));

                Assert.Equal(
                    AssetRenderAdapterBase.ShouldDrawSphereWidget(renderer, isSelected, isInvisible, isHidden, dist, ref inSphere, maxDistance: 50f),
                    adapter.CallInstanceShouldDrawSphereWidget(renderer, isSelected, isInvisible, isHidden, ref inSphere, maxDistance: 50f));
                Assert.Equal(
                    AssetRenderAdapterBase.ShouldDrawSphereWidget(renderer, isSelected, isInvisible, isHidden, dist, ref outSphere, maxDistance: 50f),
                    adapter.CallInstanceShouldDrawSphereWidget(renderer, isSelected, isInvisible, isHidden, ref outSphere, maxDistance: 50f));

                Assert.Equal(
                    AssetRenderAdapterBase.ShouldDrawCameraWidget(renderer, isSelected, isInvisible, isHidden, dist, ref inBox, minDistance: 30f, maxDistance: 50f),
                    adapter.CallInstanceShouldDrawCameraWidget(renderer, isSelected, isInvisible, isHidden, ref inBox, minDistance: 30f, maxDistance: 50f));
                Assert.Equal(
                    AssetRenderAdapterBase.ShouldDrawCameraWidget(renderer, isSelected, isInvisible, isHidden, dist, ref outBox, minDistance: 10f, maxDistance: 50f),
                    adapter.CallInstanceShouldDrawCameraWidget(renderer, isSelected, isInvisible, isHidden, ref outBox, minDistance: 10f, maxDistance: 50f));

                foreach (bool movementPreview in new[] { false, true })
                {
                    Assert.Equal(
                        AssetRenderAdapterBase.ShouldDrawEntity(renderer, isSelected, isInvisible, isHidden, movementPreview, modelId, dist, ref inBox),
                        adapter.CallInstanceShouldDrawEntity(renderer, isSelected, isInvisible, isHidden, movementPreview, modelId, ref inBox));
                    Assert.Equal(
                        AssetRenderAdapterBase.ShouldDrawEntity(renderer, isSelected, isInvisible, isHidden, movementPreview, modelId, dist, ref outBox),
                        adapter.CallInstanceShouldDrawEntity(renderer, isSelected, isInvisible, isHidden, movementPreview, modelId, ref outBox));
                }
            }
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void InstanceShouldDrawHelpers_AllocateZeroBytes()
    {
        var sceneState = new SceneStateService { RenderBasedOnLodt = true };
        const uint modelId = 0x55000001u;
        sceneState.SetLodMaxDistance(modelId, 50f);
        var renderer = CreateHeadlessSharpRenderer(sceneState: sceneState);

        var nearAdapter = new CullingTestAdapter(distance: 25f);
        var inBox = new BoundingBox(new Vector3(-1f, -1f, -1f), new Vector3(1f, 1f, 1f));
        var inSphere = new BoundingSphere(Vector3.Zero, 1f);

        AllocationAssert.ZeroBytes(
            () =>
            {
                for (int i = 0; i < 64; i++)
                {
                    _ = nearAdapter.CallInstanceShouldDrawWidget(renderer, false, false, false, ref inBox, 50f);
                    _ = nearAdapter.CallInstanceShouldDrawSphereWidget(renderer, false, false, false, ref inSphere, 50f);
                    _ = nearAdapter.CallInstanceShouldDrawCameraWidget(renderer, false, false, false, ref inBox, 10f, 50f);
                    _ = nearAdapter.CallInstanceShouldDrawEntity(renderer, false, false, false, false, modelId, ref inBox);
                }
            },
            warmupIterations: 2);
    }

    [Fact]
    public void MinfModelResourceAdapter_CyclicGraph_TerminatesSafelyWithoutLeakingState()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = CreateHeadlessSharpRenderer(assetRenderer: assetRenderer);

        var adapterA = SyntheticTableAssetFixtures.CreateMinfAdapter("CYCLE_MINF_A", id: 0x61000001u, referencedModelIds: [0x61000002u]);
        var adapterB = SyntheticTableAssetFixtures.CreateMinfAdapter("CYCLE_MINF_B", id: 0x61000002u, referencedModelIds: [0x61000001u]);
        assetRenderer.AddModelAdapter(adapterA);
        assetRenderer.AddModelAdapter(adapterB);

        adapterA.Draw(sharpRenderer, Matrix.Identity, Vector4.One, Vector3.Zero, false);
        Assert.True(adapterA.SpecialBlendMode(sharpRenderer));
        Assert.Null(adapterA.GetRenderWareModelFile(assetRenderer));
        Assert.Null(adapterA.ResolveExportableModl(assetRenderer));

        // Repeat from B as well to verify no visited state leaked from A.
        adapterB.Draw(sharpRenderer, Matrix.Identity, Vector4.One, Vector3.Zero, false);
        Assert.True(adapterB.SpecialBlendMode(sharpRenderer));
        Assert.Null(adapterB.GetRenderWareModelFile(assetRenderer));
        Assert.Null(adapterB.ResolveExportableModl(assetRenderer));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void MinfModelResourceAdapter_CyclicGraph_AllocatesZeroBytes()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = CreateHeadlessSharpRenderer(assetRenderer: assetRenderer);

        var adapterA = SyntheticTableAssetFixtures.CreateMinfAdapter("CYCLE_MINF_A", id: 0x61000001u, referencedModelIds: [0x61000002u]);
        var adapterB = SyntheticTableAssetFixtures.CreateMinfAdapter("CYCLE_MINF_B", id: 0x61000002u, referencedModelIds: [0x61000001u]);
        assetRenderer.AddModelAdapter(adapterA);
        assetRenderer.AddModelAdapter(adapterB);

        AllocationAssert.ZeroBytes(
            () =>
            {
                for (int i = 0; i < 32; i++)
                {
                    adapterA.Draw(sharpRenderer, Matrix.Identity, Vector4.One, Vector3.Zero, false);
                    _ = adapterA.SpecialBlendMode(sharpRenderer);
                    _ = adapterA.GetRenderWareModelFile(assetRenderer);
                    _ = adapterA.ResolveExportableModl(assetRenderer);
                }
            },
            warmupIterations: 2);
    }

    [Fact]
    public void EvilHopMinfModelResourceAdapter_CyclicGraph_TerminatesSafelyWithoutLeakingState()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = CreateHeadlessSharpRenderer(assetRenderer: assetRenderer);

        var minfA = new ModelInfoAsset { Id = new AssetId(0x62000001u), Name = "EVIL_CYCLE_A.MINF" };
        minfA.ModelInstances.Add(new ModelInfoAsset.Instance { ModelId = new AssetId(0x62000002u) });
        var minfB = new ModelInfoAsset { Id = new AssetId(0x62000002u), Name = "EVIL_CYCLE_B.MINF" };
        minfB.ModelInstances.Add(new ModelInfoAsset.Instance { ModelId = new AssetId(0x62000001u) });

        var adapterA = new EvilHopMinfModelResourceAdapter(AssetHost.FromEvilHop(minfA, GameVersion.BFBB, Platform.GameCube), minfA);
        var adapterB = new EvilHopMinfModelResourceAdapter(AssetHost.FromEvilHop(minfB, GameVersion.BFBB, Platform.GameCube), minfB);
        assetRenderer.AddModelAdapter(adapterA);
        assetRenderer.AddModelAdapter(adapterB);

        adapterA.Draw(sharpRenderer, Matrix.Identity, Vector4.One, Vector3.Zero, false);
        Assert.True(adapterA.SpecialBlendMode(sharpRenderer));
        Assert.Null(adapterA.GetRenderWareModelFile(assetRenderer));
        Assert.Null(adapterA.ResolveExportableModl(assetRenderer));

        adapterB.Draw(sharpRenderer, Matrix.Identity, Vector4.One, Vector3.Zero, false);
        Assert.True(adapterB.SpecialBlendMode(sharpRenderer));
        Assert.Null(adapterB.GetRenderWareModelFile(assetRenderer));
        Assert.Null(adapterB.ResolveExportableModl(assetRenderer));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void EvilHopMinfModelResourceAdapter_CyclicGraph_AllocatesZeroBytes()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = CreateHeadlessSharpRenderer(assetRenderer: assetRenderer);

        var minfA = new ModelInfoAsset { Id = new AssetId(0x62000001u), Name = "EVIL_CYCLE_A.MINF" };
        minfA.ModelInstances.Add(new ModelInfoAsset.Instance { ModelId = new AssetId(0x62000002u) });
        var minfB = new ModelInfoAsset { Id = new AssetId(0x62000002u), Name = "EVIL_CYCLE_B.MINF" };
        minfB.ModelInstances.Add(new ModelInfoAsset.Instance { ModelId = new AssetId(0x62000001u) });

        var adapterA = new EvilHopMinfModelResourceAdapter(AssetHost.FromEvilHop(minfA, GameVersion.BFBB, Platform.GameCube), minfA);
        var adapterB = new EvilHopMinfModelResourceAdapter(AssetHost.FromEvilHop(minfB, GameVersion.BFBB, Platform.GameCube), minfB);
        assetRenderer.AddModelAdapter(adapterA);
        assetRenderer.AddModelAdapter(adapterB);

        AllocationAssert.ZeroBytes(
            () =>
            {
                for (int i = 0; i < 32; i++)
                {
                    adapterA.Draw(sharpRenderer, Matrix.Identity, Vector4.One, Vector3.Zero, false);
                    _ = adapterA.SpecialBlendMode(sharpRenderer);
                    _ = adapterA.GetRenderWareModelFile(assetRenderer);
                    _ = adapterA.ResolveExportableModl(assetRenderer);
                }
            },
            warmupIterations: 2);
    }

    [Fact]
    public void EvilHopMinfModelResourceAdapter_TransformMatrix_CachesAndReparsesOnScaleChange()
    {
        var minf = new ModelInfoAsset { Id = new AssetId(0x62000010u), Name = "EVIL_SCALE_HOT.MINF" };
        minf.Parameters.Add(new ModelInfoParameter { HashId = 0x12345678u, Value = "ignored" });
        var scaleParam = new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = "{1.25, 1.5, 2.0}"
        };
        minf.Parameters.Add(scaleParam);

        var adapter = new EvilHopMinfModelResourceAdapter(AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube), minf);
        Matrix expected = Matrix.Scaling(1.25f, 1.5f, 2.0f);
        Matrix expectedB = Matrix.Scaling(2.5f, 3.0f, 4.0f);

        Assert.Equal(expected, adapter.TransformMatrix);
        Assert.Equal(expected, adapter.TransformMatrix);

        scaleParam.Value = "{2.5, 3.0, 4.0}";
        Assert.Equal(expectedB, adapter.TransformMatrix);

        scaleParam.Value = "{1.25, 1.5, 2.0}";
        Assert.Equal(expected, adapter.TransformMatrix);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void EvilHopMinfModelResourceAdapter_TransformMatrix_WarmReadDoesNotAllocate()
    {
        var minf = new ModelInfoAsset { Id = new AssetId(0x62000010u), Name = "EVIL_SCALE_HOT.MINF" };
        minf.Parameters.Add(new ModelInfoParameter { HashId = 0x12345678u, Value = "ignored" });
        var scaleParam = new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = "{1.25, 1.5, 2.0}"
        };
        minf.Parameters.Add(scaleParam);

        var adapter = new EvilHopMinfModelResourceAdapter(AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube), minf);
        Matrix expected = Matrix.Scaling(1.25f, 1.5f, 2.0f);

        Assert.Equal(expected, adapter.TransformMatrix);

        Matrix last = default;
        AllocationAssert.ZeroBytes(
            () =>
            {
                for (int i = 0; i < 1024; i++)
                    last = adapter.TransformMatrix;
            },
            warmupIterations: 2);

        Assert.Equal(expected, last);

        // Also verify cache-miss reparsing via ReadOnlySpan<char> allocates 0 bytes.
        string scaleA = "{1.25, 1.5, 2.0}";
        string scaleB = "{2.5, 3.0, 4.0}";
        Matrix expectedB = Matrix.Scaling(2.5f, 3.0f, 4.0f);

        AllocationAssert.ZeroBytes(
            () =>
            {
                for (int i = 0; i < 64; i++)
                {
                    scaleParam.Value = (i & 1) == 0 ? scaleB : scaleA;
                    last = adapter.TransformMatrix;
                }
            },
            warmupIterations: 2);

        Assert.Equal(expected, last);

        scaleParam.Value = scaleB;
        Assert.Equal(expectedB, adapter.TransformMatrix);
    }

    [Fact]
    public void DriverChains_CyclicLegacyAndEvilHop_TerminateSafelyWithoutLeakingState()
    {
        bool previousPreview = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            EntityRenderAdapterHelpers.MovementPreview = true;

            var context = new MixedArchiveContext();
            var assetRenderer = new AssetRenderer(null, findWhoTargets: null, archiveContext: context)
            {
                PauseMatrixRecalculation = true
            };
            var sharpRenderer = CreateHeadlessSharpRenderer(assetRenderer: assetRenderer);

            var evilA = new SimpleObjectAsset
            {
                Id = new AssetId(0x64000001u),
                Name = "EVIL_CYCLE_A",
                Position = new NumVector3(1f, 2f, 3f),
                Scale = NumVector3.One
            };
            var evilB = new SimpleObjectAsset
            {
                Id = new AssetId(0x64000002u),
                Name = "EVIL_CYCLE_B",
                Position = new NumVector3(4f, 5f, 6f),
                Scale = NumVector3.One
            };
            evilA.Links.Add(CreateEvilDrivenByLink(evilB.Id.Value));
            evilB.Links.Add(CreateEvilDrivenByLink(evilA.Id.Value));

            var evilHostA = AssetHost.FromEvilHop(evilA, GameVersion.BFBB, Platform.GameCube);
            var evilHostB = AssetHost.FromEvilHop(evilB, GameVersion.BFBB, Platform.GameCube);
            context.AddHost(evilHostA);
            context.AddHost(evilHostB);

            var evilAdapterA = EvilHopEntityRenderAdapter.Create(evilHostA, evilA, assetRenderer, context);
            var evilAdapterB = EvilHopEntityRenderAdapter.Create(evilHostB, evilB, assetRenderer, context);
            assetRenderer.AddRenderAdapter(evilAdapterA);
            assetRenderer.AddRenderAdapter(evilAdapterB);
            evilAdapterA.CalculateTransformation(null);
            evilAdapterB.CalculateTransformation(null);

            Matrix evilWarmA = evilAdapterA.LocalWorld(sharpRenderer);
            Matrix evilWarmB = evilAdapterB.LocalWorld(sharpRenderer);

            Assert.True(float.IsFinite(evilWarmA.M41) && float.IsFinite(evilWarmB.M41));
            Assert.Equal(evilWarmA, evilAdapterA.LocalWorld(sharpRenderer));
            Assert.Equal(evilWarmB, evilAdapterB.LocalWorld(sharpRenderer));
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previousPreview;
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void DriverChains_CyclicLegacyAndEvilHop_AllocateZeroBytes()
    {
        bool previousPreview = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            EntityRenderAdapterHelpers.MovementPreview = true;

            var context = new MixedArchiveContext();
            var assetRenderer = new AssetRenderer(null, findWhoTargets: null, archiveContext: context)
            {
                PauseMatrixRecalculation = true
            };
            var sharpRenderer = CreateHeadlessSharpRenderer(assetRenderer: assetRenderer);

            var evilA = new SimpleObjectAsset
            {
                Id = new AssetId(0x64000001u),
                Name = "EVIL_CYCLE_A",
                Position = new NumVector3(1f, 2f, 3f),
                Scale = NumVector3.One
            };
            var evilB = new SimpleObjectAsset
            {
                Id = new AssetId(0x64000002u),
                Name = "EVIL_CYCLE_B",
                Position = new NumVector3(4f, 5f, 6f),
                Scale = NumVector3.One
            };
            evilA.Links.Add(CreateEvilDrivenByLink(evilB.Id.Value));
            evilB.Links.Add(CreateEvilDrivenByLink(evilA.Id.Value));

            var evilHostA = AssetHost.FromEvilHop(evilA, GameVersion.BFBB, Platform.GameCube);
            var evilHostB = AssetHost.FromEvilHop(evilB, GameVersion.BFBB, Platform.GameCube);
            context.AddHost(evilHostA);
            context.AddHost(evilHostB);

            var evilAdapterA = EvilHopEntityRenderAdapter.Create(evilHostA, evilA, assetRenderer, context);
            var evilAdapterB = EvilHopEntityRenderAdapter.Create(evilHostB, evilB, assetRenderer, context);
            assetRenderer.AddRenderAdapter(evilAdapterA);
            assetRenderer.AddRenderAdapter(evilAdapterB);
            evilAdapterA.CalculateTransformation(null);
            evilAdapterB.CalculateTransformation(null);

            Matrix evilWarmA = evilAdapterA.LocalWorld(sharpRenderer);
            Matrix evilWarmB = evilAdapterB.LocalWorld(sharpRenderer);

            AllocationAssert.ZeroBytes(
                () =>
                {
                    for (int i = 0; i < 32; i++)
                    {
                        Matrix m3 = evilAdapterA.LocalWorld(sharpRenderer);
                        Matrix m4 = evilAdapterB.LocalWorld(sharpRenderer);
                        if (m3 != evilWarmA || m4 != evilWarmB)
                            throw new InvalidOperationException("Driver traversal result drifted across calls.");
                    }
                },
                warmupIterations: 2);
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void SelectionOutlinePass_ReusesBackendPerRenderer()
    {
        int factoryCalls = 0;
        var createdBackends = new List<NoAllocOutlineBackend>();
        var pass = new SelectionOutlinePass
        {
            SelectionOutlineThickness = 4,
            BackendFactory = _ =>
            {
                factoryCalls++;
                var backend = new NoAllocOutlineBackend();
                createdBackends.Add(backend);
                return backend;
            }
        };

        var renderer1 = CreateHeadlessSharpRenderer();
        var renderer2 = CreateHeadlessSharpRenderer();
        var adapter = new CountingRenderAdapter(0x71000001u);
        IAssetRenderAdapter[] assets = [adapter];

        // First call creates backend for renderer1.
        pass.Draw(renderer1, assets);
        Assert.Equal(1, factoryCalls);
        Assert.Equal(1, adapter.DrawCalls);
        Assert.Same(renderer1, adapter.LastRenderer);
        Assert.Equal(1, createdBackends[0].DrawFullscreenOutlineCalls);
        Assert.Equal(4, createdBackends[0].LastThickness);
        Assert.False(pass.IsDrawingSelectionMask);

        // Repeated calls for renderer1 reuse the same backend.
        pass.Draw(renderer1, assets);
        Assert.Equal(1, factoryCalls);
        Assert.Equal(2, adapter.DrawCalls);
        Assert.Equal(2, createdBackends[0].DrawFullscreenOutlineCalls);

        // Switching renderer creates and caches a new backend for renderer2.
        pass.Draw(renderer2, assets);
        Assert.Equal(2, factoryCalls);
        Assert.Same(renderer2, adapter.LastRenderer);
        Assert.Equal(1, createdBackends[1].DrawFullscreenOutlineCalls);
        Assert.Same(createdBackends[1], pass.GetOrCreateBackend(renderer2));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void SelectionOutlinePass_AllocatesZeroBytesInSteadyState()
    {
        int factoryCalls = 0;
        var createdBackends = new List<NoAllocOutlineBackend>();
        var pass = new SelectionOutlinePass
        {
            SelectionOutlineThickness = 4,
            BackendFactory = _ =>
            {
                factoryCalls++;
                var backend = new NoAllocOutlineBackend();
                createdBackends.Add(backend);
                return backend;
            }
        };

        var renderer1 = CreateHeadlessSharpRenderer();
        var adapter = new CountingRenderAdapter(0x71000001u);
        IAssetRenderAdapter[] assets = [adapter];

        pass.Draw(renderer1, assets);

        int expectedDrawCalls = 1;
        AllocationAssert.ZeroBytes(
            () =>
            {
                for (int i = 0; i < 32; i++)
                    pass.Draw(renderer1, assets);
                expectedDrawCalls += 32;
            },
            warmupIterations: 2);

        Assert.Equal(1, factoryCalls);
        Assert.Equal(expectedDrawCalls, adapter.DrawCalls);
        Assert.Equal(expectedDrawCalls, createdBackends[0].DrawFullscreenOutlineCalls);
    }

    [Fact]
    public async Task SceneStateService_GetMaxDistance_ConcurrentReadsAndWritesReturnConsistentResults()
    {
        var sceneState = new SceneStateService();
        object sourceA = new();
        object sourceB = new();
        const uint modelId = 0x81000001u;
        const float distance1 = 150f;
        const float distance2 = 300f;

        sceneState.RegisterLodEntries(sourceA, [new LodTableEntry(modelId, distance1)]);

        CancellationToken testToken = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(testToken);
        var exceptions = new System.Collections.Concurrent.ConcurrentQueue<Exception>();

        Task writer = Task.Run(() =>
        {
            try
            {
                for (int i = 0; i < 500; i++)
                {
                    if ((i & 1) == 0)
                        sceneState.RegisterLodEntries(sourceB, [new LodTableEntry(modelId, distance2)]);
                    else
                        sceneState.UnregisterLodEntries(sourceB);
                }
            }
            catch (Exception ex)
            {
                exceptions.Enqueue(ex);
            }
            finally
            {
                cts.Cancel();
            }
        }, testToken);

        Task[] readers = new Task[4];
        for (int r = 0; r < readers.Length; r++)
        {
            readers[r] = Task.Run(() =>
            {
                try
                {
                    while (!cts.IsCancellationRequested)
                    {
                        float d = sceneState.GetMaxDistance(modelId);
                        if (d != distance1 && d != distance2)
                            throw new InvalidOperationException($"Unexpected LOD distance: {d}");
                    }
                }
                catch (Exception ex)
                {
                    exceptions.Enqueue(ex);
                }
            }, testToken);
        }

        await Task.WhenAll([writer, .. readers]);
        Assert.Empty(exceptions);
        Assert.Equal(distance1, sceneState.GetMaxDistance(modelId));
    }

    [Fact]
    public async Task AssetRenderer_GetJspRenderAdapter_ConcurrentReadsAndWritesReturnConsistentAdapters()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var jsps = new AssetJSP[8];
        for (int i = 0; i < jsps.Length; i++)
        {
            var jsp = (AssetJSP)RuntimeHelpers.GetUninitializedObject(typeof(AssetJSP));
            jsp.assetID = 0x82000001u + (uint)i;
            jsp.assetName = $"CONCURRENT_JSP_{i}";
            jsp.assetType = AssetType.JSP;
            jsps[i] = jsp;
        }

        CancellationToken testToken = TestContext.Current.CancellationToken;
        var exceptions = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        Task[] workers = new Task[6];
        for (int w = 0; w < workers.Length; w++)
        {
            int workerIndex = w;
            workers[w] = Task.Run(() =>
            {
                try
                {
                    for (int iter = 0; iter < 300; iter++)
                    {
                        var jsp = jsps[(iter + workerIndex) % jsps.Length];
                        if (workerIndex == 0 && iter % 10 == 0)
                        {
                            assetRenderer.AddToRenderableAssets(jsp);
                            assetRenderer.RemoveFromRenderableAssets(jsp);
                        }
                        else
                        {
                            var adapter = assetRenderer.GetJspRenderAdapter(jsp);
                            if (adapter == null || adapter.AssetID != jsp.assetID)
                                throw new InvalidOperationException("Invalid JSP render adapter returned.");
                        }
                    }
                }
                catch (Exception ex)
                {
                    exceptions.Enqueue(ex);
                }
            }, testToken);
        }

        await Task.WhenAll(workers);
        Assert.Empty(exceptions);

        // Steady-state lookup returns the same cached instance.
        var first = assetRenderer.GetJspRenderAdapter(jsps[0]);
        var second = assetRenderer.GetJspRenderAdapter(jsps[0]);
        Assert.Same(first, second);
    }

    [Fact]
    public async Task GpuResourceRegistry_ConcurrentReadsAndWrites_ConsistentAndDisposesReplacedResources()
    {
        using var registry = new GpuResourceRegistry();
        const uint assetId = 0x83000001u;
        const string sharedKey = "ConcurrentShared";

        var createdCustom = new TrackingDisposable[200];
        var createdShared = new TrackingDisposable[200];
        for (int i = 0; i < createdCustom.Length; i++)
        {
            createdCustom[i] = new TrackingDisposable();
            createdShared[i] = new TrackingDisposable();
        }

        registry.SetResource(assetId, createdCustom[0]);
        registry.SetSharedResource(sharedKey, createdShared[0]);

        CancellationToken testToken = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(testToken);
        var exceptions = new System.Collections.Concurrent.ConcurrentQueue<Exception>();

        Task writer = Task.Run(() =>
        {
            try
            {
                for (int i = 1; i < createdCustom.Length; i++)
                {
                    registry.SetResource(assetId, createdCustom[i]);
                    registry.SetSharedResource(sharedKey, createdShared[i]);
                }
            }
            catch (Exception ex)
            {
                exceptions.Enqueue(ex);
            }
            finally
            {
                cts.Cancel();
            }
        }, testToken);

        Task[] readers = new Task[4];
        for (int r = 0; r < readers.Length; r++)
        {
            readers[r] = Task.Run(() =>
            {
                try
                {
                    while (!cts.IsCancellationRequested)
                    {
                        var custom = registry.GetResource<TrackingDisposable>(assetId);
                        var shared = registry.GetSharedResource<TrackingDisposable>(sharedKey);
                        if (custom == null || shared == null)
                            throw new InvalidOperationException("Unexpected null resource during concurrent replacement.");
                    }
                }
                catch (Exception ex)
                {
                    exceptions.Enqueue(ex);
                }
            }, testToken);
        }

        await Task.WhenAll([writer, .. readers]);
        Assert.Empty(exceptions);

        // All replaced resources must have been disposed exactly once, while the final active ones are untouched.
        for (int i = 0; i < createdCustom.Length - 1; i++)
        {
            Assert.Equal(1, createdCustom[i].DisposeCount);
            Assert.Equal(1, createdShared[i].DisposeCount);
        }

        var lastCustom = createdCustom[^1];
        var lastShared = createdShared[^1];
        Assert.Same(lastCustom, registry.GetResource<TrackingDisposable>(assetId));
        Assert.Same(lastShared, registry.GetSharedResource<TrackingDisposable>(sharedKey));
        Assert.Equal(0, lastCustom.DisposeCount);
        Assert.Equal(0, lastShared.DisposeCount);

        registry.Dispose();
        Assert.Equal(1, lastCustom.DisposeCount);
        Assert.Equal(1, lastShared.DisposeCount);
    }
}
