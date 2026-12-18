using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using NumVector3 = System.Numerics.Vector3;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

public class EntityBoundingBoxPerformanceTests
{
    private readonly ITestOutputHelper _output;

    public EntityBoundingBoxPerformanceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private sealed class StubModelAdapter : IModelResourceAdapter
    {
        private readonly RenderWareModelFile modelFile;

        public StubModelAdapter(uint assetId, RenderWareModelFile modelFile, Matrix transformMatrix = default)
        {
            AssetID = assetId;
            this.modelFile = modelFile;
            TransformMatrix = transformMatrix == default ? Matrix.Identity : transformMatrix;
        }

        public uint AssetID { get; }
        public object TargetAsset => null;
        public string FileNameWithoutExtension => "stub_model";
        public Matrix TransformMatrix { get; }

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => modelFile;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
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
        AssetRenderer assetRenderer = null,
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
        renderer.Assets = assetRenderer ?? new AssetRenderer { PauseMatrixRecalculation = true };
        renderer.frustum = frustum ?? new BoundingFrustum(Matrix.OrthoLH(200f, 200f, -200f, 200f));
        renderer.Camera = new SharpCamera { FarPlane = 500f };
        renderer.Camera.SetPosition(cameraPosition ?? new Vector3(0f, 0f, 50f));
        return renderer;
    }

    private static RenderWareModelFile CreateSyntheticModel(int vertexCount, Vector3 offset = default, bool populateAtomicBounds = false)
    {
        return new RenderWareModelFile(
            device: null,
            rwSectionArray: null,
            textureProvider: null,
            meshRegistry: null,
            onBuild: model =>
            {
                for (int i = 0; i < vertexCount; i++)
                {
                    float t = i * 0.0173f;
                    float x = MathF.Sin(t) * 3.5f + offset.X;
                    float y = MathF.Cos(t * 1.3f) * 2.25f + offset.Y;
                    float z = MathF.Sin(t * 0.7f + 0.5f) * 4.75f + offset.Z;
                    model.vertexListG.Add(new Vector3(x, y, z));
                }

                if (populateAtomicBounds && vertexCount > 0)
                {
                    var bounds = RenderWareModelFile.ComputeAtomicBounds(model.vertexListG, 0, vertexCount, 0, 0);
                    model.AddToMeshList(null, bounds);
                }
            });
    }

    private static RenderWareModelFile CreateAsymmetricBoxModel(Vector3 min, Vector3 max)
    {
        return new RenderWareModelFile(
            device: null,
            rwSectionArray: null,
            textureProvider: null,
            meshRegistry: null,
            onBuild: model =>
            {
                model.vertexListG.AddRange(
                [
                    new Vector3(min.X, min.Y, min.Z),
                    new Vector3(max.X, min.Y, min.Z),
                    new Vector3(max.X, max.Y, min.Z),
                    new Vector3(min.X, max.Y, min.Z),
                    new Vector3(min.X, min.Y, max.Z),
                    new Vector3(max.X, min.Y, max.Z),
                    new Vector3(max.X, max.Y, max.Z),
                    new Vector3(min.X, max.Y, max.Z),
                ]);
                model.triangleList.AddRange(
                [
                    new PickingTriangle(0, 0, 1, 2), new PickingTriangle(0, 0, 2, 3),
                    new PickingTriangle(0, 4, 6, 5), new PickingTriangle(0, 4, 7, 6),
                    new PickingTriangle(0, 0, 4, 5), new PickingTriangle(0, 0, 5, 1),
                    new PickingTriangle(0, 3, 2, 6), new PickingTriangle(0, 3, 6, 7),
                    new PickingTriangle(0, 0, 3, 7), new PickingTriangle(0, 0, 7, 4),
                    new PickingTriangle(0, 1, 5, 6), new PickingTriangle(0, 1, 6, 2),
                ]);
                var bounds = RenderWareModelFile.ComputeAtomicBounds(
                    model.vertexListG, 0, model.vertexListG.Count, 0, model.triangleList.Count);
                model.AddToMeshList(null, bounds);
            });
    }

    private static void AssertBoundingBoxWithinTolerance(BoundingBox expected, BoundingBox actual, float tolerance = 1e-4f)
    {
        Assert.InRange(MathF.Abs(expected.Minimum.X - actual.Minimum.X), 0f, tolerance);
        Assert.InRange(MathF.Abs(expected.Minimum.Y - actual.Minimum.Y), 0f, tolerance);
        Assert.InRange(MathF.Abs(expected.Minimum.Z - actual.Minimum.Z), 0f, tolerance);
        Assert.InRange(MathF.Abs(expected.Maximum.X - actual.Maximum.X), 0f, tolerance);
        Assert.InRange(MathF.Abs(expected.Maximum.Y - actual.Maximum.Y), 0f, tolerance);
        Assert.InRange(MathF.Abs(expected.Maximum.Z - actual.Maximum.Z), 0f, tolerance);
    }

    [Fact]
    public void ComputeBoundingBox_CachesForUnchangedModel_AndInvalidatesOnMeshAddDisposeAndVertexCountChange()
    {
        // 1. Direct vertexListG population caches across 200 calls
        var model = CreateSyntheticModel(250, populateAtomicBounds: false);
        BoundingBox expected = BoundingBoxMath.ComputeBoundingBox(model.vertexListG);

        for (int i = 0; i < 200; i++)
        {
            BoundingBox actual = model.ComputeBoundingBox();
            AssertBoundingBoxWithinTolerance(expected, actual);
        }

        Assert.Equal(1, model.LocalBoundsComputeCount);

        // 2. vertexListG.Count change invalidates cache and includes new vertex
        var farVertex = new Vector3(50f, -60f, 70f);
        model.vertexListG.Add(farVertex);
        BoundingBox afterVertexAdd = model.ComputeBoundingBox();
        Assert.Equal(2, model.LocalBoundsComputeCount);
        Assert.Equal(50f, afterVertexAdd.Maximum.X, 4);
        Assert.Equal(-60f, afterVertexAdd.Minimum.Y, 4);
        Assert.Equal(70f, afterVertexAdd.Maximum.Z, 4);

        // Repeated call remains cached
        _ = model.ComputeBoundingBox();
        Assert.Equal(2, model.LocalBoundsComputeCount);

        // 3. Dispose invalidates cache
        model.Dispose();
        BoundingBox afterDispose = model.ComputeBoundingBox();
        Assert.Equal(3, model.LocalBoundsComputeCount);
        AssertBoundingBoxWithinTolerance(afterVertexAdd, afterDispose);

        // 4. Incremental AtomicBounds via AddToMeshList caches and invalidates on new mesh addition
        var atomicModel = new RenderWareModelFile(
            device: null,
            rwSectionArray: null,
            textureProvider: null,
            meshRegistry: null,
            onBuild: m =>
            {
                m.vertexListG.Add(new Vector3(-1f, -2f, -3f));
                m.vertexListG.Add(new Vector3(1f, 2f, 3f));
                var b1 = RenderWareModelFile.ComputeAtomicBounds(m.vertexListG, 0, 2, 0, 0);
                m.AddToMeshList(null, b1);
            });

        for (int i = 0; i < 200; i++)
        {
            BoundingBox b = atomicModel.ComputeBoundingBox();
            AssertBoundingBoxWithinTolerance(new BoundingBox(new Vector3(-1f, -2f, -3f), new Vector3(1f, 2f, 3f)), b);
        }

        Assert.Equal(1, atomicModel.LocalBoundsComputeCount);

        // Add another atomic via AddToMeshList -> invalidates cache and expands bounds
        int start = atomicModel.vertexListG.Count;
        atomicModel.vertexListG.Add(new Vector3(10f, 20f, 30f));
        var b2 = RenderWareModelFile.ComputeAtomicBounds(atomicModel.vertexListG, start, 1, 0, 0);
        atomicModel.AddToMeshList(null, b2);

        BoundingBox expanded = atomicModel.ComputeBoundingBox();
        Assert.Equal(2, atomicModel.LocalBoundsComputeCount);
        AssertBoundingBoxWithinTolerance(new BoundingBox(new Vector3(-1f, -2f, -3f), new Vector3(10f, 20f, 30f)), expanded);
    }

    [Fact]
    public void AllSixPairedAdaptersAndBothInPickupAdapters_DoNotRescanVerticesAcrossRepeatedTransforms()
    {
        var sceneState = new SceneStateService();
        var assetRenderer = new AssetRenderer(sceneState: sceneState) { PauseMatrixRecalculation = true };
        var renderer = CreateHeadlessRenderer(assetRenderer: assetRenderer, sceneState: sceneState);

        const uint evilEntityModelId = 0x91000001u;
        const uint legacyEntityModelId = 0x91000002u;
        const uint legacyPlyrModelId = 0x91000003u;
        const uint evilPlyrModelId = 0x91000004u;
        const uint ringModelId = 0x91000005u;
        const uint pickupPrimaryModelId = 0x91000006u;
        const uint pickupPulseModelId = 0x91000007u;
        const uint tpikHash = 0x91AA55BBu;

        var evilEntityModel = CreateSyntheticModel(200);
        var legacyEntityModel = CreateSyntheticModel(200);
        var legacyPlyrModel = CreateSyntheticModel(200);
        var evilPlyrModel = CreateSyntheticModel(200);
        var ringModel = CreateSyntheticModel(200);
        var pickupPrimaryModel = CreateSyntheticModel(200, offset: new Vector3(-2f, 0f, 0f));
        var pickupPulseModel = CreateSyntheticModel(200, offset: new Vector3(4f, 0f, 0f));

        assetRenderer.AddModelAdapter(new StubModelAdapter(evilEntityModelId, evilEntityModel));
        assetRenderer.AddModelAdapter(new StubModelAdapter(legacyEntityModelId, legacyEntityModel));
        assetRenderer.AddModelAdapter(new StubModelAdapter(legacyPlyrModelId, legacyPlyrModel));
        assetRenderer.AddModelAdapter(new StubModelAdapter(evilPlyrModelId, evilPlyrModel));
        assetRenderer.AddModelAdapter(new StubModelAdapter(ringModelId, ringModel));
        assetRenderer.AddModelAdapter(new StubModelAdapter(pickupPrimaryModelId, pickupPrimaryModel));
        assetRenderer.AddModelAdapter(new StubModelAdapter(pickupPulseModelId, pickupPulseModel));
        sceneState.RingModelAssetId = ringModelId;

        // 1. EvilHopEntityRenderAdapter
        var evilSimp = new SimpleObjectAsset
        {
            Id = new AssetId(0x92000001u),
            Name = "EVIL_SIMP",
            Position = new NumVector3(1f, 2f, 3f),
            Scale = NumVector3.One
        };
        evilSimp.Physical.ModelId = new AssetId(evilEntityModelId);
        var evilEntityAdapter = new EvilHopEntityRenderAdapter(
            AssetHost.FromEvilHop(evilSimp, GameVersion.BFBB, Platform.GameCube), evilSimp, assetRenderer);

        // 2. EntityRenderAdapter
        var legacySimp = new AssetSIMP("LEGACY_SIMP", new Vector3(1f, 2f, 3f), AssetTemplate.Simple_Object)
        {
            assetID = 0x92000002u,
            Model = legacyEntityModelId
        };
        var legacyEntityAdapter = new EntityRenderAdapter(legacySimp, assetRenderer);

        // 3. PlyrEntityRenderAdapter
        var legacyPlyr = new AssetPLYR("LEGACY_PLYR", new Vector3(2f, 3f, 4f), GameVersion.BFBB)
        {
            assetID = 0x92000003u,
            Model = legacyPlyrModelId
        };
        var legacyPlyrAdapter = new PlyrEntityRenderAdapter(legacyPlyr, assetRenderer);

        // 4. EvilHopPlayerEntityRenderAdapter
        var evilPlyr = new PlayerAsset
        {
            Id = new AssetId(0x92000004u),
            Name = "EVIL_PLYR",
            Position = new NumVector3(2f, 3f, 4f),
            Scale = NumVector3.One
        };
        evilPlyr.Physical.ModelId = new AssetId(evilPlyrModelId);
        var evilPlyrAdapter = new EvilHopPlayerEntityRenderAdapter(
            AssetHost.FromEvilHop(evilPlyr, GameVersion.BFBB, Platform.GameCube), evilPlyr, assetRenderer);

        // 5. EvilHopRingDynaRenderAdapter
        var evilRing = new RingDynamicAsset { Id = new AssetId(0x92000005u), Name = "EVIL_RING" };
        evilRing.Physical.Location = new NumVector3(3f, 4f, 5f);
        evilRing.Physical.Scale = NumVector3.One;
        var evilRingAdapter = new EvilHopRingDynaRenderAdapter(
            AssetHost.FromEvilHop(evilRing, GameVersion.BFBB, Platform.GameCube), evilRing);

        // 6. DynaRingRenderAdapter
        var legacyRing = new DynaGObjectRing("LEGACY_RING", new Vector3(3f, 4f, 5f))
        {
            assetID = 0x92000006u,
            ScaleX = 1f,
            ScaleY = 1f,
            ScaleZ = 1f
        };
        var legacyRingAdapter = new DynaRingRenderAdapter(legacyRing);

        // 7. EvilHopInPickupDynaRenderAdapter & 8. DynaInPickupRenderAdapter
        var evilInPickup = new INPickupDynamicAsset { Id = new AssetId(0x92000007u), Name = "EVIL_INPKUP" };
        evilInPickup.Physical.TypeHash = tpikHash;
        evilInPickup.Physical.Position = new NumVector3(5f, 6f, 7f);
        var evilInPickupAdapter = new EvilHopInPickupDynaRenderAdapter(
            AssetHost.FromEvilHop(evilInPickup, GameVersion.Incredibles, Platform.GameCube), evilInPickup);

        var legacyInPickup = new DynaGObjectInPickup("LEGACY_INPKUP", new Vector3(5f, 6f, 7f), AssetTemplate.Health_10)
        {
            assetID = 0x92000008u,
            PickupHash = tpikHash
        };
        var legacyInPickupAdapter = new DynaInPickupRenderAdapter(legacyInPickup);

        bool hadPrevious = AssetTPIK.tpikEntries.TryGetValue(tpikHash, out var previousEntry);
        try
        {
            AssetTPIK.tpikEntries[tpikHash] = new EntryTPIK
            {
                PickupHash = tpikHash,
                Model = pickupPrimaryModelId,
                PulseModel = pickupPulseModelId
            };

            for (int i = 0; i < 25; i++)
            {
                evilSimp.Position = new NumVector3(i, 2f, 3f);
                evilEntityAdapter.CalculateTransformation(renderer);

                legacySimp.PositionX = i;
                legacyEntityAdapter.CalculateTransformation(renderer);

                legacyPlyr.PositionX = i;
                legacyPlyrAdapter.CalculateTransformation(renderer);

                evilPlyr.Position = new NumVector3(i, 3f, 4f);
                evilPlyrAdapter.CalculateTransformation(renderer);

                evilRing.Physical.Location = new NumVector3(i, 4f, 5f);
                evilRingAdapter.CalculateTransformation(renderer);

                legacyRing.PositionX = i;
                legacyRingAdapter.CalculateTransformation(renderer);

                evilInPickup.Physical.Position = new NumVector3(i, 6f, 7f);
                evilInPickupAdapter.CalculateTransformation(renderer);

                legacyInPickup.PositionX = i;
                legacyInPickupAdapter.CalculateTransformation(renderer);
            }

            Assert.Equal(1, evilEntityModel.LocalBoundsComputeCount);
            Assert.Equal(1, legacyEntityModel.LocalBoundsComputeCount);
            Assert.Equal(1, legacyPlyrModel.LocalBoundsComputeCount);
            Assert.Equal(1, evilPlyrModel.LocalBoundsComputeCount);
            Assert.Equal(1, ringModel.LocalBoundsComputeCount);
            Assert.Equal(1, pickupPrimaryModel.LocalBoundsComputeCount);
            Assert.Equal(1, pickupPulseModel.LocalBoundsComputeCount);

            // Verify InPickup merged bounds match expected translated union of primary + pulse
            BoundingBox expectedMerged = BoundingBox.Merge(
                RenderGeometryMath.CreateBoundingBox(pickupPrimaryModel.vertexListG, Matrix.Translation(24f, 6f, 7f), 1f),
                RenderGeometryMath.CreateBoundingBox(pickupPulseModel.vertexListG, Matrix.Translation(24f, 6f, 7f), 1f));
            AssertBoundingBoxWithinTolerance(expectedMerged, evilInPickupAdapter.GetBoundingBox());
            AssertBoundingBoxWithinTolerance(expectedMerged, legacyInPickupAdapter.GetBoundingBox());
        }
        finally
        {
            if (hadPrevious)
                AssetTPIK.tpikEntries[tpikHash] = previousEntry;
            else
                AssetTPIK.tpikEntries.Remove(tpikHash);
        }
    }

    [Fact]
    public void CreateEntityBoundingBox_MatchesReferenceVertexScan_ForAxisAlignedTransforms()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var renderer = CreateHeadlessRenderer(assetRenderer: assetRenderer);
        const uint modelId = 0x93000001u;
        var model = CreateAsymmetricBoxModel(new Vector3(-1.5f, -0.75f, -2.25f), new Vector3(3.25f, 4.5f, 1.75f));
        assetRenderer.AddModelAdapter(new StubModelAdapter(modelId, model));

        Matrix[] axisAlignedTransforms =
        [
            Matrix.Identity,
            Matrix.Translation(12.5f, -8.25f, 3.75f),
            Matrix.Scaling(2.5f, 0.5f, 3.0f) * Matrix.Translation(-4f, 9f, 2f),
            Matrix.Scaling(-2.0f, 1.5f, -0.75f) * Matrix.Translation(3f, -1f, 6f),
            Matrix.RotationX(MathUtil.PiOverTwo) * Matrix.Translation(1f, 2f, 3f),
            Matrix.RotationY(MathUtil.PiOverTwo) * Matrix.Translation(-5f, 4f, -2f),
            Matrix.RotationZ(MathUtil.PiOverTwo) * Matrix.Translation(7f, -3f, 8f),
            Matrix.RotationY(MathUtil.Pi) * Matrix.Scaling(2f, 3f, 4f) * Matrix.Translation(1f, -2f, 3f),
            Matrix.RotationX(-MathUtil.PiOverTwo) * Matrix.RotationZ(MathUtil.PiOverTwo) * Matrix.Translation(4f, 5f, -6f),
        ];

        foreach (Matrix world in axisAlignedTransforms)
        {
            BoundingBox expected = RenderGeometryMath.CreateBoundingBox(model.vertexListG, world, 1f);
            BoundingBox actual = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, modelId, world);
            AssertBoundingBoxWithinTolerance(expected, actual, 1e-4f);

            EntityRenderAdapterHelpers.CreateEntityBoundingBoxes(renderer, modelId, world, out BoundingBox pairedWorld, out BoundingBox pairedLocal);
            AssertBoundingBoxWithinTolerance(expected, pairedWorld, 1e-4f);
            AssertBoundingBoxWithinTolerance(model.ComputeBoundingBox(), pairedLocal, 1e-4f);
        }

        Assert.Equal(1, model.LocalBoundsComputeCount);
    }

    [Fact]
    public void CreateEntityBoundingBox_EnclosesAllVerticesAndPreservesPicking_ForArbitraryRotationsAndNegativeScales()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var renderer = CreateHeadlessRenderer(assetRenderer: assetRenderer);
        const uint modelId = 0x94000001u;
        var model = CreateAsymmetricBoxModel(new Vector3(-1f, -2f, -1.5f), new Vector3(2.5f, 1.5f, 3f));
        assetRenderer.AddModelAdapter(new StubModelAdapter(modelId, model));

        Matrix[] arbitraryTransforms =
        [
            Matrix.RotationYawPitchRoll(MathUtil.DegreesToRadians(37f), MathUtil.DegreesToRadians(-23f), MathUtil.DegreesToRadians(61f))
                * Matrix.Translation(4f, -5f, 6f),
            Matrix.Scaling(-1.5f, 2.25f, -0.75f)
                * Matrix.RotationYawPitchRoll(MathUtil.DegreesToRadians(125f), MathUtil.DegreesToRadians(42f), MathUtil.DegreesToRadians(-17f))
                * Matrix.Translation(-10f, 3f, 8f),
            Matrix.Scaling(-1f, -1f, -1f)
                * Matrix.RotationYawPitchRoll(MathUtil.DegreesToRadians(45f), MathUtil.DegreesToRadians(45f), MathUtil.DegreesToRadians(45f))
                * Matrix.Translation(0f, 0f, 0f),
        ];

        const float tol = 1e-4f;
        foreach (Matrix world in arbitraryTransforms)
        {
            BoundingBox box = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, modelId, world);
            foreach (Vector3 v in model.vertexListG)
            {
                Vector3 tv = Vector3.TransformCoordinate(v, world);
                Assert.True(box.Minimum.X <= tv.X + tol && tv.X <= box.Maximum.X + tol);
                Assert.True(box.Minimum.Y <= tv.Y + tol && tv.Y <= box.Maximum.Y + tol);
                Assert.True(box.Minimum.Z <= tv.Z + tol && tv.Z <= box.Maximum.Z + tol);
            }
        }

        // Verify ScenePickingService.GetClickedAssetID hits a rotated + negatively-scaled entity
        var entity = new SimpleObjectAsset
        {
            Id = new AssetId(0x94000002u),
            Name = "ROTATED_NEG_SCALE",
            Position = new NumVector3(5f, -2f, 3f),
            Angle = new NumVector3(MathUtil.DegreesToRadians(35f), MathUtil.DegreesToRadians(-25f), MathUtil.DegreesToRadians(50f)),
            Scale = new NumVector3(-1.5f, 2.0f, -1.25f)
        };
        entity.Physical.ModelId = new AssetId(modelId);
        var host = AssetHost.FromEvilHop(entity, GameVersion.BFBB, Platform.GameCube);
        var adapter = new EvilHopEntityRenderAdapter(host, entity, assetRenderer);
        assetRenderer.AddRenderAdapter(adapter, adapter);
        adapter.CalculateTransformation(renderer);

        // Aim ray from z = 50 directly through the transformed center of the box
        Matrix entityWorld = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer, modelId, new Vector3(-1.5f, 2.0f, -1.25f),
            entity.Angle.X, entity.Angle.Y, entity.Angle.Z, new Vector3(5f, -2f, 3f));
        Vector3 localCenter = (model.ComputeBoundingBox().Minimum + model.ComputeBoundingBox().Maximum) * 0.5f;
        Vector3 worldCenter = Vector3.TransformCoordinate(localCenter, entityWorld);

        var hitRay = new Ray(new Vector3(worldCenter.X, worldCenter.Y, 50f), -Vector3.UnitZ);
        var missRay = new Ray(new Vector3(worldCenter.X + 40f, worldCenter.Y + 40f, 50f), -Vector3.UnitZ);

        Assert.Equal(host.AssetID, ScenePickingService.GetClickedAssetID(assetRenderer, renderer, hitRay, selectionFilter: null));
        Assert.Null(ScenePickingService.GetClickedAssetID(assetRenderer, renderer, missRay, selectionFilter: null));
    }

    [Fact]
    public void EdgeCases_EmptySingleVertexAndNonFiniteMatrices_ReturnSafeBoundsWithoutThrowing()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var renderer = CreateHeadlessRenderer(assetRenderer: assetRenderer);

        const uint emptyModelId = 0x95000001u;
        const uint originPointModelId = 0x95000002u;
        const uint offsetPointModelId = 0x95000003u;
        const uint boxModelId = 0x95000004u;

        var emptyModel = CreateSyntheticModel(0);
        var originPointModel = new RenderWareModelFile(null, null, null, null, m => m.vertexListG.Add(Vector3.Zero));
        var offsetPointModel = new RenderWareModelFile(null, null, null, null, m => m.vertexListG.Add(new Vector3(2f, -3f, 5f)));
        var boxModel = CreateAsymmetricBoxModel(new Vector3(-1f), new Vector3(1f));

        assetRenderer.AddModelAdapter(new StubModelAdapter(emptyModelId, emptyModel));
        assetRenderer.AddModelAdapter(new StubModelAdapter(originPointModelId, originPointModel));
        assetRenderer.AddModelAdapter(new StubModelAdapter(offsetPointModelId, offsetPointModel));
        assetRenderer.AddModelAdapter(new StubModelAdapter(boxModelId, boxModel));

        Matrix transform = Matrix.Scaling(2f, 3f, 4f) * Matrix.Translation(10f, 20f, 30f);

        // 1. Empty model returns default
        Assert.Equal(default(BoundingBox), EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, emptyModelId, transform));
        Assert.Equal(default(BoundingBox), EntityRenderAdapterHelpers.CreateEntityLocalBoundingBox(renderer, emptyModelId));
        EntityRenderAdapterHelpers.CreateEntityBoundingBoxes(renderer, emptyModelId, transform, out BoundingBox emptyWorld, out BoundingBox emptyLocal);
        Assert.Equal(default(BoundingBox), emptyWorld);
        Assert.Equal(default(BoundingBox), emptyLocal);

        // 2. Single-vertex model at origin (0,0,0) transforms directly to (10,20,30) instead of default
        BoundingBox originWorld = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, originPointModelId, transform);
        AssertBoundingBoxWithinTolerance(new BoundingBox(new Vector3(10f, 20f, 30f), new Vector3(10f, 20f, 30f)), originWorld);

        // 3. Single-vertex model at (2,-3,5) transforms directly to (14,11,50)
        BoundingBox offsetWorld = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, offsetPointModelId, transform);
        Vector3 expectedOffsetPt = Vector3.TransformCoordinate(new Vector3(2f, -3f, 5f), transform);
        AssertBoundingBoxWithinTolerance(new BoundingBox(expectedOffsetPt, expectedOffsetPt), offsetWorld);

        // 4. Non-finite matrices return default without throwing for normal, single-vertex, and fallback paths
        Matrix nanTranslation = Matrix.Translation(float.NaN, 0f, 0f);
        Matrix infScale = Matrix.Scaling(float.PositiveInfinity, 1f, 1f);
        Matrix negInfMatrix = Matrix.Translation(0f, float.NegativeInfinity, 0f);

        foreach (Matrix badWorld in new[] { nanTranslation, infScale, negInfMatrix })
        {
            Assert.Equal(default(BoundingBox), EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, boxModelId, badWorld));
            Assert.Equal(default(BoundingBox), EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, offsetPointModelId, badWorld));
            Assert.Equal(default(BoundingBox), EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, 0u, badWorld));

            EntityRenderAdapterHelpers.CreateEntityBoundingBoxes(renderer, boxModelId, badWorld, out BoundingBox badWorldBox, out BoundingBox validLocalBox);
            Assert.Equal(default(BoundingBox), badWorldBox);
            AssertBoundingBoxWithinTolerance(new BoundingBox(new Vector3(-1f), new Vector3(1f)), validLocalBox);
        }
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void Benchmark_5000VertexModel_200PairedCalls_SteadyStateZeroVertexScansAndMinimalAllocations()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var renderer = CreateHeadlessRenderer(assetRenderer: assetRenderer);
        const uint modelId = 0x96000001u;
        var model = CreateSyntheticModel(5000, populateAtomicBounds: false);
        assetRenderer.AddModelAdapter(new StubModelAdapter(modelId, model));

        Matrix[] transforms = new Matrix[200];
        for (int i = 0; i < transforms.Length; i++)
        {
            float angle = i * 0.05f;
            transforms[i] = Matrix.Scaling(1f + (i % 5) * 0.1f)
                * Matrix.RotationYawPitchRoll(angle, angle * 0.5f, angle * 0.25f)
                * Matrix.Translation(i * 0.5f, -i * 0.25f, i * 0.125f);
        }

        // Warmup: 10 iterations (populates local bounds cache on the first call)
        BoundingBox sink = default;
        for (int w = 0; w < 10; w++)
        {
            EntityRenderAdapterHelpers.CreateEntityBoundingBoxes(
                renderer, modelId, transforms[w % transforms.Length], out BoundingBox wBox, out BoundingBox lBox);
            sink = BoundingBox.Merge(wBox, lBox);
        }

        Assert.Equal(1, model.LocalBoundsComputeCount);

        const int trials = 5;
        double[] cachedElapsedMs = new double[trials];
        long[] cachedAllocBytes = new long[trials];
        double[] baselineElapsedMs = new double[trials];
        var sw = new Stopwatch();
        var baselineSw = new Stopwatch();

        for (int t = 0; t < trials; t++)
        {
            long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            for (int i = 0; i < 200; i++)
            {
                EntityRenderAdapterHelpers.CreateEntityBoundingBoxes(
                    renderer, modelId, transforms[i], out BoundingBox wBox, out BoundingBox lBox);
                sink = wBox;
                sink = lBox;
            }
            sw.Stop();
            long bytesAfter = GC.GetAllocatedBytesForCurrentThread();

            cachedElapsedMs[t] = sw.Elapsed.TotalMilliseconds;
            cachedAllocBytes[t] = bytesAfter - bytesBefore;

            baselineSw.Restart();
            for (int i = 0; i < 200; i++)
            {
                BoundingBox wBox = RenderGeometryMath.CreateBoundingBox(model.vertexListG, transforms[i], 1f);
                BoundingBox lBox = BoundingBoxMath.ComputeBoundingBox(model.vertexListG);
                sink = wBox;
                sink = lBox;
            }
            baselineSw.Stop();
            baselineElapsedMs[t] = baselineSw.Elapsed.TotalMilliseconds;
        }

        // Prevent dead-code elimination
        Assert.True(float.IsFinite(sink.Minimum.X));
        Assert.Equal(1, model.LocalBoundsComputeCount);

        Array.Sort(cachedElapsedMs);
        Array.Sort(baselineElapsedMs);
        double medianCachedMs = cachedElapsedMs[trials / 2];
        double medianBaselineMs = baselineElapsedMs[trials / 2];

        _output.WriteLine(
            $"5,000-vertex model x 200 paired calls (median of {trials} trials): " +
            $"cached={medianCachedMs:F4} ms, uncached double-scan={medianBaselineMs:F4} ms, " +
            $"speedup={medianBaselineMs / Math.Max(medianCachedMs, 1e-6):F1}x, " +
            $"allocs=[{string.Join(", ", cachedAllocBytes)}] bytes");

        for (int t = 0; t < trials; t++)
        {
            Assert.True(
                cachedAllocBytes[t] <= 256,
                $"Expected <= 256 bytes allocated per 200-call trial in steady state, got {cachedAllocBytes[t]} bytes in trial {t}.");
        }
    }
}
