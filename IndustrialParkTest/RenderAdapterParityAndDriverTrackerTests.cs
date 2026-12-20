using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("MovementPreviewTests")]
public class RenderAdapterParityAndDriverTrackerTests
{
    private sealed class StubModelAdapter : IModelResourceAdapter
    {
        private readonly RenderWareModelFile modelFile;

        public StubModelAdapter(uint assetId, Matrix transformMatrix = default, RenderWareModelFile modelFile = null)
        {
            AssetID = assetId;
            TransformMatrix = transformMatrix == default ? Matrix.Identity : transformMatrix;
            this.modelFile = modelFile;
        }

        public uint AssetID { get; }
        public object TargetAsset => null;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix { get; }

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => modelFile;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
        public AssetMODL ResolveExportableModl(AssetRenderer renderer) => null;
    }

    private sealed class StubDriverAdapter : AssetRenderAdapterBase, IDriverEntityRenderAdapter
    {
        private readonly Matrix localRotation;
        private readonly Func<SharpRenderer, HashSet<uint>, Matrix> localWorldFunc;

        public StubDriverAdapter(
            uint assetId,
            Matrix localRotation,
            Func<SharpRenderer, HashSet<uint>, Matrix> localWorldFunc)
        {
            AssetID = assetId;
            this.localRotation = localRotation;
            this.localWorldFunc = localWorldFunc;
        }

        public override uint AssetID { get; }
        public int TransformGeneration { get; set; }
        public override object TargetAsset => null;
        public override bool IsSelected => false;

        public override void CalculateTransformation(SharpRenderer renderer) { }
        public override bool ShouldDraw(SharpRenderer renderer) => true;
        public override void Draw(SharpRenderer renderer) { }
        public override float GetDistanceFrom(Vector3 position) => 0f;

        public Matrix PlatLocalRotation() => localRotation;
        public Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited) => localWorldFunc(renderer, visited);
    }

    private sealed class DictionaryArchiveContext : IArchiveContext
    {
        private readonly Dictionary<uint, IndustrialPark.Assets.Asset> legacyAssets = new();
        private readonly Dictionary<uint, AssetHost> hosts = new();

        public void Add(IndustrialPark.Assets.Asset asset) => legacyAssets[asset.assetID] = asset;
        public void Add(AssetHost host) => hosts[host.AssetID] = host;

        public bool AssetExists(uint assetID) => hosts.ContainsKey(assetID) || legacyAssets.ContainsKey(assetID);

        public bool ContainsAssetInOpenArchives(uint assetID) => AssetExists(assetID);

        public string GetAssetName(uint assetID) => null;

        public bool TryGetHost(uint assetID, out AssetHost host) => hosts.TryGetValue(assetID, out host);

        public bool TryGetAsset(uint assetID, out IndustrialPark.Assets.Asset asset) =>
            legacyAssets.TryGetValue(assetID, out asset);

        public bool TryGetAsset<T>(uint assetID, out T asset) where T : IndustrialPark.Assets.Asset
        {
            if (legacyAssets.TryGetValue(assetID, out var found) && found is T typed)
            {
                asset = typed;
                return true;
            }
            asset = null;
            return false;
        }
    }

    private static T CreateStub<T>() where T : class =>
        (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static void SetField(object target, string fieldName, object value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(target, value);
    }

    private static void SetAutoPropertyBackingField(object target, string propertyName, object value) =>
        SetField(target, $"<{propertyName}>k__BackingField", value);

    private static SharpRenderer CreateHeadlessRenderer(
        SceneStateService sceneState = null,
        BoundingFrustum? frustum = null,
        Vector3? cameraPosition = null)
    {
        var renderer = CreateStub<SharpRenderer>();

        var widgetRenderer = new WidgetMeshRenderer();
        var cube = WidgetShapes.Box();
        widgetRenderer.CubeVertices = cube.Vertices;
        widgetRenderer.CubeTriangles = cube.Triangles;

        var pyramid = WidgetShapes.Pyramid();
        widgetRenderer.PyramidVertices = pyramid.Vertices;
        widgetRenderer.PyramidTriangles = pyramid.Triangles;

        SetField(renderer, "_widgetRenderer", widgetRenderer);
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.Visibility), new AssetVisibilityState());
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.SceneState), sceneState ?? new SceneStateService());
        renderer.Assets = new AssetRenderer { PauseMatrixRecalculation = true };
        renderer.frustum = frustum ?? new BoundingFrustum(Matrix.OrthoLH(200f, 200f, -200f, 200f));
        renderer.Camera = new SharpCamera();
        renderer.Camera.SetPosition(cameraPosition ?? Vector3.Zero);
        return renderer;
    }

    private static RenderWareModelFile CreateQuadModelFile(float halfWidth, float halfHeight, float zOffset)
    {
        var model = CreateStub<RenderWareModelFile>();
        model.vertexListG =
        [
            new Vector3(-halfWidth, -halfHeight, zOffset),
            new Vector3(halfWidth, -halfHeight, zOffset),
            new Vector3(halfWidth, halfHeight, zOffset),
            new Vector3(-halfWidth, halfHeight, zOffset)
        ];
        model.triangleList =
        [
            new PickingTriangle(0, 0, 1, 2),
            new PickingTriangle(0, 0, 2, 3)
        ];
        model.atomicBounds = null;
        return model;
    }

    [Fact]
    public void PickupEntityRenderAdapter_ResolvesPickModel_InTransformLodtAndPicking_MatchingEvilHop()
    {
        var sceneState = new SceneStateService { RenderBasedOnLodt = true };
        var renderer = CreateHeadlessRenderer(sceneState: sceneState, cameraPosition: Vector3.Zero);

        const uint rawModelId = 0x93000001u;
        const uint pickModelId = 0x93000002u;
        const uint pickupHash = 0x93000003u;

        Matrix rawTransform = Matrix.Translation(50f, 0f, 0f);
        Matrix pickTransform = Matrix.Scaling(2f, 2f, 2f) * Matrix.Translation(3f, 0f, 0f);
        var rawModelFile = CreateQuadModelFile(1f, 1f, 0f);
        var pickModelFile = CreateQuadModelFile(0.5f, 0.5f, 0f);

        renderer.Assets.AddModelAdapter(new StubModelAdapter(rawModelId, rawTransform, rawModelFile));
        renderer.Assets.AddModelAdapter(new StubModelAdapter(pickModelId, pickTransform, pickModelFile));
        sceneState.SetPickEntry(pickupHash, pickModelId);

        // Give rawModelId a huge LODT distance and pickModelId a tight LODT distance (5 units)
        sceneState.SetLodMaxDistance(rawModelId, 500f);
        sceneState.SetLodMaxDistance(pickModelId, 5f);

        var legacyPkup = new AssetPKUP("LEGACY_PICKUP_PARITY", GameVersion.BFBB, new Vector3(0f, 0f, 10f), AssetTemplate.Shiny_Red)
        {
            PositionY = 0f,
            Model = rawModelId,
            PickReferenceID = pickupHash
        };
        var evilPkup = new PickupAsset
        {
            Id = new AssetId(0x93000004u),
            Name = "EVIL_PICKUP_PARITY",
            PickupHash = pickupHash,
            Position = new System.Numerics.Vector3(0f, 0f, 10f),
            Scale = System.Numerics.Vector3.One
        };
        evilPkup.Physical.ModelId = new AssetId(rawModelId);

        var legacyAdapter = new PickupEntityRenderAdapter(legacyPkup);
        var evilAdapter = new EvilHopPickupEntityRenderAdapter(
            AssetHost.FromEvilHop(evilPkup, GameVersion.BFBB, Platform.GameCube),
            evilPkup);

        // 1. CalculateTransformation uses PICK-resolved model transform (not raw entity.Model)
        legacyAdapter.CalculateTransformation(renderer);
        evilAdapter.CalculateTransformation(renderer);

        Assert.Equal(evilAdapter.World, legacyAdapter.World);
        Assert.Equal(pickTransform * Matrix.Translation(0f, 0f, 10f), legacyAdapter.World);

        // 2. ShouldDraw uses PICK-resolved model LODT max distance (5f, so at z=10 from origin it is culled)
        Assert.False(legacyAdapter.ShouldDraw(renderer));
        Assert.False(evilAdapter.ShouldDraw(renderer));

        // Move camera within 5 units of pickup (at x=3, z=10) -> both draw
        renderer.Camera.SetPosition(new Vector3(3f, 0f, 8f));
        Assert.True(legacyAdapter.ShouldDraw(renderer));
        Assert.True(evilAdapter.ShouldDraw(renderer));

        // 3. GetIntersectionPosition raycasts against the PICK-resolved model (centered at x=3, y=0, z=10, half-size 1 after 2x scale)
        var hitRay = new Ray(new Vector3(3f, 0f, 0f), Vector3.UnitZ);
        float? legacyHit = legacyAdapter.GetIntersectionPosition(renderer, hitRay);
        float? evilHit = evilAdapter.GetIntersectionPosition(renderer, hitRay);

        Assert.NotNull(legacyHit);
        Assert.NotNull(evilHit);
        Assert.Equal(10f, legacyHit.Value, precision: 4);
        Assert.Equal(evilHit.Value, legacyHit.Value, precision: 4);

        // Ray aimed at rawModelId's transform (x=50) misses both
        var rawMissRay = new Ray(new Vector3(50f, 0f, 0f), Vector3.UnitZ);
        Assert.Null(legacyAdapter.GetIntersectionPosition(renderer, rawMissRay));
        Assert.Null(evilAdapter.GetIntersectionPosition(renderer, rawMissRay));
    }

    [Fact]
    public void PlyrEntityRenderAdapter_GetIntersectionPosition_UsesPyramidGeometry_MatchingEvilHop()
    {
        var renderer = CreateHeadlessRenderer();

        var legacyPlyr = new AssetPLYR("LEGACY_PLYR", Vector3.Zero, GameVersion.BFBB)
        {
            Model = 0
        };
        var evilPlyr = new PlayerAsset
        {
            Id = new AssetId(0x93000010u),
            Name = "EVIL_PLYR",
            Position = System.Numerics.Vector3.Zero,
            Scale = System.Numerics.Vector3.One
        };
        evilPlyr.Physical.ModelId = new AssetId(0);

        var legacyAdapter = new PlyrEntityRenderAdapter(legacyPlyr);
        var evilAdapter = new EvilHopPlayerEntityRenderAdapter(
            AssetHost.FromEvilHop(evilPlyr, GameVersion.BFBB, Platform.GameCube),
            evilPlyr);

        legacyAdapter.CalculateTransformation(renderer);
        evilAdapter.CalculateTransformation(renderer);

        // Ray through the center of the pyramid hits both at the exact same distance
        var centerHitRay = new Ray(new Vector3(0f, 0f, -5f), Vector3.UnitZ);
        float? legacyHit = legacyAdapter.GetIntersectionPosition(renderer, centerHitRay);
        float? evilHit = evilAdapter.GetIntersectionPosition(renderer, centerHitRay);

        Assert.NotNull(legacyHit);
        Assert.NotNull(evilHit);
        Assert.Equal(evilHit.Value, legacyHit.Value, precision: 4);

        // Pyramid base is at z = -0.5 and apex is at (0, 0, +0.5).
        // A ray at (x = 0.45, z = 0.45) traveling along +Y passes through the unit cube [-0.5, 0.5]^3
        // but misses the tapered pyramid near its apex.
        var cubeCornerOutsidePyramidRay = new Ray(new Vector3(0.45f, -5f, 0.45f), Vector3.UnitY);
        var box = legacyAdapter.GetBoundingBox();
        Assert.NotNull(EntityRenderAdapterHelpers.RaycastModelOrCube(
            renderer, cubeCornerOutsidePyramidRay, 0, legacyAdapter.World, ref box, shouldDraw: true, fallbackScale: 1f));
        Assert.Null(legacyAdapter.GetIntersectionPosition(renderer, cubeCornerOutsidePyramidRay));
        Assert.Null(evilAdapter.GetIntersectionPosition(renderer, cubeCornerOutsidePyramidRay));
    }

    [Fact]
    public void DriverAttachmentTracker_CachesInvalidatesOnVersionChangeAndRendererSwap()
    {
        var renderer1 = CreateHeadlessRenderer();
        var renderer2 = CreateHeadlessRenderer();

        const uint driverId = 0x93000020u;
        var driver1 = new StubDriverAdapter(driverId, Matrix.Identity, (_, _) => Matrix.Translation(1f, 0f, 0f));
        var driver2 = new StubDriverAdapter(driverId, Matrix.Identity, (_, _) => Matrix.Translation(2f, 0f, 0f));
        var driverInRenderer2 = new StubDriverAdapter(driverId, Matrix.Identity, (_, _) => Matrix.Translation(3f, 0f, 0f));

        renderer1.Assets.AddRenderAdapter(driver1);
        renderer2.Assets.AddRenderAdapter(driverInRenderer2);

        var tracker = new DriverAttachmentTracker(allowFallbackAdapter: false);
        tracker.SetDriver(new DriverEntityReference(driverId, Vector3.Zero), useRotation: true);

        int lookups0 = renderer1.Assets.RenderAdapterLookupCount;
        Assert.Same(driver1, tracker.ResolveAdapter(renderer1));
        Assert.Equal(lookups0 + 1, renderer1.Assets.RenderAdapterLookupCount);

        // Repeated calls at same RenderAdaptersVersion reuse cache without extra lookups
        for (int i = 0; i < 5; i++)
            Assert.Same(driver1, tracker.ResolveAdapter(renderer1));
        Assert.Equal(lookups0 + 1, renderer1.Assets.RenderAdapterLookupCount);

        // Replacing adapter bumps RenderAdaptersVersion -> invalidates cache
        renderer1.Assets.AddRenderAdapter(driver2);
        Assert.Same(driver2, tracker.ResolveAdapter(renderer1));
        Assert.Equal(lookups0 + 2, renderer1.Assets.RenderAdapterLookupCount);

        // Removing adapter bumps RenderAdaptersVersion -> resolves to null (and caches null)
        renderer1.Assets.RemoveRenderAdapter(driverId);
        Assert.Null(tracker.ResolveAdapter(renderer1));
        int lookupsAfterRemove = renderer1.Assets.RenderAdapterLookupCount;
        Assert.Equal(lookups0 + 3, lookupsAfterRemove);
        Assert.Null(tracker.ResolveAdapter(renderer1));
        Assert.Equal(lookupsAfterRemove, renderer1.Assets.RenderAdapterLookupCount);

        // Swapping AssetRenderer instance invalidates cache
        Assert.Same(driverInRenderer2, tracker.ResolveAdapter(renderer2));
    }

    [Fact]
    public void DriverAttachmentTracker_CycleProtection_BlocksSelfAndMutualCycles()
    {
        var renderer = CreateHeadlessRenderer();

        // 1. Direct self-cycle: ownerAssetId == driver.AssetID
        const uint selfId = 0x93000030u;
        var selfTracker = new DriverAttachmentTracker(allowFallbackAdapter: false);
        selfTracker.SetDriver(new DriverEntityReference(selfId, Vector3.Zero), useRotation: false);

        HashSet<uint> visited = null;
        Assert.False(selfTracker.TryBeginDriverTraversal(selfId, ref visited, out bool ownsVisited, out bool addedSelf));
        Assert.False(ownsVisited);
        Assert.False(addedSelf);

        Matrix local = Matrix.Identity;
        Assert.False(selfTracker.TryComputeDrivenLocalWorld(selfId, renderer, null, in local, Vector3.Zero, out _));

        // 2. Mutual cycle: A -> B -> A through TryComputeDrivenLocalWorld
        const uint idA = 0x93000031u;
        const uint idB = 0x93000032u;

        var trackerA = new DriverAttachmentTracker(allowFallbackAdapter: false);
        var trackerB = new DriverAttachmentTracker(allowFallbackAdapter: false);
        trackerA.SetDriver(new DriverEntityReference(idB, new Vector3(1f, 0f, 0f)), useRotation: false);
        trackerB.SetDriver(new DriverEntityReference(idA, new Vector3(2f, 0f, 0f)), useRotation: false);

        Matrix worldA = Matrix.Translation(10f, 0f, 0f);
        Matrix worldB = Matrix.Translation(20f, 0f, 0f);

        var adapterA = new StubDriverAdapter(idA, Matrix.Identity, (r, v) =>
            trackerA.TryComputeDrivenLocalWorld(idA, r, v, in local, new Vector3(10f, 0f, 0f), out Matrix driven)
                ? driven
                : worldA);
        var adapterB = new StubDriverAdapter(idB, Matrix.Identity, (r, v) =>
            trackerB.TryComputeDrivenLocalWorld(idB, r, v, in local, new Vector3(20f, 0f, 0f), out Matrix driven)
                ? driven
                : worldB);

        renderer.Assets.AddRenderAdapter(adapterA);
        renderer.Assets.AddRenderAdapter(adapterB);

        // Starting from A: A traverses to B; B detects A in visited and falls back to worldB (20,0,0).
        // A composes Translation(10 - 1) * Translation(20) = Translation(29, 0, 0).
        Matrix resultA = adapterA.LocalWorld(renderer, null);
        Assert.Equal(new Vector3(29f, 0f, 0f), resultA.TranslationVector);

        // Starting from B: B traverses to A; A detects B in visited and falls back to worldA (10,0,0).
        // B composes Translation(20 - 2) * Translation(10) = Translation(28, 0, 0).
        Matrix resultB = adapterB.LocalWorld(renderer, null);
        Assert.Equal(new Vector3(28f, 0f, 0f), resultB.TranslationVector);
    }

    [Fact]
    public void EvilHopRingDynaRenderAdapter_DrivenLocalWorld_UsesDriverAttachmentTrackerAndInvalidatesOnVersionChange()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var context = new DictionaryArchiveContext();
            var renderer = CreateHeadlessRenderer();

            const uint driverId = 0x93000040u;
            var driverPlat = new PlatformAsset
            {
                Id = new AssetId(driverId),
                Name = "RING_DRIVER_PLAT",
                Position = new System.Numerics.Vector3(2f, 0f, 0f),
                Scale = System.Numerics.Vector3.One
            };
            context.Add(AssetHost.FromEvilHop(driverPlat, GameVersion.Incredibles, Platform.GameCube));

            var ring = new RingDynamicAsset
            {
                Id = new AssetId(0x93000041u),
                Name = "DRIVEN_RING"
            };
            ring.Physical.Location = new System.Numerics.Vector3(5f, 1f, 0f);
            ring.Physical.Scale = System.Numerics.Vector3.One;
            ring.Physical.DrivenById = new AssetId(driverId);

            var ringHost = AssetHost.FromEvilHop(ring, GameVersion.Incredibles, Platform.GameCube);
            var ringAdapter = new EvilHopRingDynaRenderAdapter(ringHost, ring, context);
            ringAdapter.CalculateTransformation(renderer);

            EntityRenderAdapter.MovementPreview = true;

            // Before driver is registered in AssetRenderer, ring falls back to static world
            Assert.Equal(ringAdapter.World, ringAdapter.LocalWorld(renderer));

            // Register driver adapter -> RenderAdaptersVersion bumps, ring composes driven transform
            var driverAdapter = new StubDriverAdapter(
                driverId,
                Matrix.Identity,
                (_, _) => Matrix.Translation(12f, 0f, 0f));
            renderer.Assets.AddRenderAdapter(driverAdapter);

            Matrix driven = ringAdapter.LocalWorld(renderer);
            // Offset from driver (5-2, 1-0, 0-0) = (3, 1, 0) + driver origin (12, 0, 0) = (15, 1, 0)
            Assert.Equal(new Vector3(15f, 1f, 0f), driven.TranslationVector);

            // Remove driver adapter -> RenderAdaptersVersion bumps, ring returns to static world
            renderer.Assets.RemoveRenderAdapter(driverId);
            Assert.Equal(ringAdapter.World, ringAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }
}
