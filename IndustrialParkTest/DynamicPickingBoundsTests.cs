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
public class DynamicPickingBoundsTests
{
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
        public bool TryGetAsset(uint assetID, out IndustrialPark.Assets.Asset asset) => legacyAssets.TryGetValue(assetID, out asset);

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

    private sealed class InstrumentedAnimatedPickAdapter : AssetRenderAdapterBase, IAssetPickAdapter
    {
        public InstrumentedAnimatedPickAdapter(uint assetId, object targetAsset, BoundingBox restBounds, BoundingBox animatedBounds, float? hitDistance)
        {
            AssetID = assetId;
            TargetAsset = targetAsset;
            boundingBox = restBounds;
            AnimatedBounds = animatedBounds;
            HitDistance = hitDistance;
        }

        public override uint AssetID { get; }
        public override object TargetAsset { get; }
        public override bool IsSelected => false;
        public BoundingBox AnimatedBounds { get; set; }
        public float? HitDistance { get; set; }
        public int IntersectionCallCount { get; private set; }
        public int PickingBoundsCallCount { get; private set; }

        public override void CalculateTransformation(SharpRenderer renderer) { }
        public override bool ShouldDraw(SharpRenderer renderer) => true;
        public override void Draw(SharpRenderer renderer) { }
        public override float GetDistanceFrom(Vector3 position) => 0f;

        public override BoundingBox GetPickingBoundingBox(SharpRenderer renderer)
        {
            PickingBoundsCallCount++;
            return EntityRenderAdapter.MovementPreview ? AnimatedBounds : boundingBox;
        }

        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
        {
            IntersectionCallCount++;
            return HitDistance;
        }
    }

    private sealed class CountingLegacyEntityAdapter : EntityRenderAdapter
    {
        public Matrix AnimatedWorld { get; set; }
        public int LocalWorldCallCount { get; private set; }

        public CountingLegacyEntityAdapter(IndustrialPark.Assets.EntityAsset entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
            : base(entity, assetRenderer, archiveContext)
        {
        }

        protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
        {
            LocalWorldCallCount++;
            return MovementPreview ? AnimatedWorld : world;
        }
    }

    private sealed class CountingEvilHopEntityAdapter : EvilHopEntityRenderAdapter
    {
        public Matrix AnimatedWorld { get; set; }
        public int LocalWorldCallCount { get; private set; }

        public CountingEvilHopEntityAdapter(AssetHost host, EvilHop.Assets.EntityAsset entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
            : base(host, entity, assetRenderer, archiveContext)
        {
        }

        protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
        {
            LocalWorldCallCount++;
            return EntityRenderAdapter.MovementPreview ? AnimatedWorld : world;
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

    private static RenderWareModelFile CreateBoxModelFile(float halfExtent)
    {
        var model = CreateStub<RenderWareModelFile>();
        model.vertexListG =
        [
            new Vector3(-halfExtent, -halfExtent, -halfExtent),
            new Vector3( halfExtent, -halfExtent, -halfExtent),
            new Vector3( halfExtent,  halfExtent, -halfExtent),
            new Vector3(-halfExtent,  halfExtent, -halfExtent),
            new Vector3(-halfExtent, -halfExtent,  halfExtent),
            new Vector3( halfExtent, -halfExtent,  halfExtent),
            new Vector3( halfExtent,  halfExtent,  halfExtent),
            new Vector3(-halfExtent,  halfExtent,  halfExtent),
        ];
        model.triangleList =
        [
            new PickingTriangle(0, 0, 1, 2), new PickingTriangle(0, 0, 2, 3),
            new PickingTriangle(0, 4, 6, 5), new PickingTriangle(0, 4, 7, 6),
            new PickingTriangle(0, 0, 4, 5), new PickingTriangle(0, 0, 5, 1),
            new PickingTriangle(0, 3, 2, 6), new PickingTriangle(0, 3, 6, 7),
            new PickingTriangle(0, 0, 3, 7), new PickingTriangle(0, 0, 7, 4),
            new PickingTriangle(0, 1, 5, 6), new PickingTriangle(0, 1, 6, 2),
        ];
        model.atomicBounds = null;
        return model;
    }

    private static BoundingBox ReferenceTransformBoxByCorners(BoundingBox localBox, Matrix world)
    {
        Vector3[] corners = localBox.GetCorners();
        Vector3 min = new(float.MaxValue);
        Vector3 max = new(float.MinValue);
        for (int i = 0; i < corners.Length; i++)
        {
            Vector3 transformed = Vector3.TransformCoordinate(corners[i], world);
            min = Vector3.Min(min, transformed);
            max = Vector3.Max(max, transformed);
        }
        return new BoundingBox(min, max);
    }

    private static void AdvanceMotionPreview(IAssetRenderAdapter adapter, SharpRenderer renderer, int frames = 65)
    {
        bool prev = EntityRenderAdapter.MovementPreview;
        EntityRenderAdapter.MovementPreview = true;
        try
        {
            for (int i = 0; i < frames; i++)
            {
                adapter.UpdateMovementPreview(1.0);
                if (adapter is EntityRenderAdapter legacy)
                    _ = legacy.LocalWorld(renderer);
                else if (adapter is EvilHopEntityRenderAdapter evil)
                    _ = evil.LocalWorld(renderer);
            }
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = prev;
        }
    }

    private static void AssertBoundingBoxEqual(BoundingBox expected, BoundingBox actual, int precision = 4)
    {
        Assert.Equal(expected.Minimum.X, actual.Minimum.X, precision);
        Assert.Equal(expected.Minimum.Y, actual.Minimum.Y, precision);
        Assert.Equal(expected.Minimum.Z, actual.Minimum.Z, precision);
        Assert.Equal(expected.Maximum.X, actual.Maximum.X, precision);
        Assert.Equal(expected.Maximum.Y, actual.Maximum.Y, precision);
        Assert.Equal(expected.Maximum.Z, actual.Maximum.Z, precision);
    }

    [Fact]
    public void BoundingBoxMath_TransformBoundingBox_MatchesCornerTransform_ForTranslationRotationAndNonUniformScale()
    {
        var localBox = new BoundingBox(new Vector3(-1f, -2f, -0.5f), new Vector3(3f, 4f, 1.5f));

        Matrix translated = Matrix.Translation(10f, -5f, 2.5f);
        AssertBoundingBoxEqual(
            ReferenceTransformBoxByCorners(localBox, translated),
            BoundingBoxMath.TransformBoundingBox(in localBox, in translated));

        Matrix rotated = Matrix.RotationYawPitchRoll(MathUtil.PiOverFour, MathUtil.DegreesToRadians(30f), MathUtil.DegreesToRadians(-20f))
            * Matrix.Translation(-3f, 7f, 12f);
        AssertBoundingBoxEqual(
            ReferenceTransformBoxByCorners(localBox, rotated),
            BoundingBoxMath.TransformBoundingBox(in localBox, in rotated));

        Matrix nonUniformScale = Matrix.Scaling(2.5f, -3f, 0.5f)
            * Matrix.RotationY(MathUtil.DegreesToRadians(60f))
            * Matrix.Translation(4f, 1f, -8f);
        AssertBoundingBoxEqual(
            ReferenceTransformBoxByCorners(localBox, nonUniformScale),
            BoundingBoxMath.TransformBoundingBox(in localBox, in nonUniformScale));

        // Flat box (zero thickness along Z) remains valid and transforms accurately
        var flatBox = new BoundingBox(new Vector3(-1f, -2f, 0f), new Vector3(1f, 2f, 0f));
        Matrix rotY90 = Matrix.RotationY(MathUtil.PiOverTwo) * Matrix.Translation(5f, 0f, 0f);
        BoundingBox transformedFlat = BoundingBoxMath.TransformBoundingBox(in flatBox, in rotY90);
        Assert.True(PickingMath.IsValidBoundingBox(in transformedFlat));
        AssertBoundingBoxEqual(ReferenceTransformBoxByCorners(flatBox, rotY90), transformedFlat);
    }

    [Fact]
    public void BoundingBoxMath_TransformBoundingBox_ReturnsDefaultForInvalidOrDegenerateInputs()
    {
        Matrix validWorld = Matrix.Translation(5f, 10f, 15f);

        BoundingBox emptyBox = default;
        Assert.Equal(default, BoundingBoxMath.TransformBoundingBox(in emptyBox, in validWorld));

        var pointBox = new BoundingBox(new Vector3(1f, 2f, 3f), new Vector3(1f, 2f, 3f));
        Assert.Equal(default, BoundingBoxMath.TransformBoundingBox(in pointBox, in validWorld));

        var invertedBox = new BoundingBox(new Vector3(2f, 0f, 0f), new Vector3(1f, 1f, 1f));
        Assert.Equal(default, BoundingBoxMath.TransformBoundingBox(in invertedBox, in validWorld));

        var nanBox = new BoundingBox(new Vector3(float.NaN, 0f, 0f), new Vector3(1f, 1f, 1f));
        Assert.Equal(default, BoundingBoxMath.TransformBoundingBox(in nanBox, in validWorld));

        var validBox = new BoundingBox(new Vector3(-1f), new Vector3(1f));
        Matrix zeroScale = Matrix.Scaling(0f) * Matrix.Translation(5f, 0f, 0f);
        Assert.Equal(default, BoundingBoxMath.TransformBoundingBox(in validBox, in zeroScale));

        Matrix nanWorld = Matrix.Translation(float.NaN, 0f, 0f);
        Assert.Equal(default, BoundingBoxMath.TransformBoundingBox(in validBox, in nanWorld));
    }

    [Fact]
    public void ScenePickingService_PrunesUsingAnimatedPickingBounds_AcrossAllFourPickingMethods()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var renderer = CreateHeadlessRenderer(assetRenderer: assetRenderer);

        var targetEntity = new AssetSIMP("ANIM_PICK_TARGET", Vector3.Zero, 0) { assetID = 0x51000001u };
        var restBox = new BoundingBox(new Vector3(-1f, -1f, -1f), new Vector3(1f, 1f, 1f));
        var animatedBox = new BoundingBox(new Vector3(19f, -1f, -1f), new Vector3(21f, 1f, 1f));

        var adapter = new InstrumentedAnimatedPickAdapter(
            targetEntity.assetID,
            targetEntity,
            restBox,
            animatedBox,
            hitDistance: 9f);
        assetRenderer.AddRenderAdapter(adapter, adapter);

        var restRay = new Ray(new Vector3(0f, 0f, 10f), -Vector3.UnitZ);
        var animatedRay = new Ray(new Vector3(20f, 0f, 10f), -Vector3.UnitZ);

        bool prev = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;

            // Parameterless GetBoundingBox stays at rest pose
            Assert.Equal(restBox, adapter.GetBoundingBox());
            Assert.Equal(animatedBox, adapter.GetPickingBoundingBox(renderer));

            // Ray at vacated rest pose is pruned BEFORE calling GetIntersectionPosition
            Assert.Null(ScenePickingService.GetClickedAsset(assetRenderer, renderer, restRay, selectionFilter: null));
            Assert.Null(ScenePickingService.GetClickedAssetID(assetRenderer, renderer, restRay, selectionFilter: null));
            Assert.False(ScenePickingService.TryGetClickedHost(assetRenderer, renderer, restRay, selectionFilter: null, out _, out _));
            Vector3 fallbackPos = ScenePickingService.GetRayIntersectionPosition(assetRenderer, renderer, restRay);
            Assert.Equal(new Vector3(0f, 0f, 7f), fallbackPos);
            Assert.Equal(0, adapter.IntersectionCallCount);

            // Ray at animated pose passes broadphase and hits across all four methods
            Assert.Same(targetEntity, ScenePickingService.GetClickedAsset(assetRenderer, renderer, animatedRay, selectionFilter: null));
            Assert.Equal(targetEntity.assetID, ScenePickingService.GetClickedAssetID(assetRenderer, renderer, animatedRay, selectionFilter: null));
            Assert.True(ScenePickingService.TryGetClickedHost(assetRenderer, renderer, animatedRay, selectionFilter: null, out uint hitId, out _, out var legacyAsset));
            Assert.Equal(targetEntity.assetID, hitId);
            Assert.Same(targetEntity, legacyAsset);
            Vector3 hitPos = ScenePickingService.GetRayIntersectionPosition(assetRenderer, renderer, animatedRay);
            Assert.Equal(new Vector3(20f, 0f, 1f), hitPos);
            Assert.Equal(4, adapter.IntersectionCallCount);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = prev;
        }
    }

    [Fact]
    public void LegacyMovingPlatformAndDrivenEntity_PickedAtAnimatedPose_AndRejectedAtRestPose()
    {
        var context = new DictionaryArchiveContext();
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var renderer = CreateHeadlessRenderer(assetRenderer: assetRenderer);

        // Moving platform at origin extending by (+20, 0, 0) over 1 second
        var plat = new AssetPLAT("MOVING_PLAT", Vector3.Zero, AssetTemplate.Platform)
        {
            assetID = 0x52000001u,
            Model = 0,
            PlatformType = PlatType.ExtendRetract,
            Motion = new Motion_ExtendRetract(GameVersion.BFBB)
            {
                RetractPositionX = 0f,
                RetractPositionY = 0f,
                RetractPositionZ = 0f,
                ExtendDeltaPositionX = 20f,
                ExtendDeltaPositionY = 0f,
                ExtendDeltaPositionZ = 0f,
                ExtendTime = 1f,
                ExtendWaitTime = 10f,
                RetractTime = 1f,
                RetractWaitTime = 0f,
            }
        };

        // Driven entity resting at (0, 3, 0), driven by plat
        var driven = new AssetSIMP("DRIVEN_SIMP", new Vector3(0f, 3f, 0f), 0)
        {
            assetID = 0x52000002u,
            Model = 0,
            Links =
            [
                new IndustrialPark.Assets.Link(GameVersion.BFBB)
                {
                    EventSendBFBB = EventBFBB.Drivenby,
                    TargetAsset = plat.assetID,
                    FloatParameter1 = 1f
                }
            ]
        };

        context.Add(plat);
        context.Add(driven);

        var platAdapter = new PlatEntityRenderAdapter(plat, assetRenderer, context);
        var drivenAdapter = new EntityRenderAdapter(driven, assetRenderer, context);
        assetRenderer.AddRenderAdapter(platAdapter, platAdapter);
        assetRenderer.AddRenderAdapter(drivenAdapter, drivenAdapter);

        platAdapter.CalculateTransformation(renderer);
        drivenAdapter.CalculateTransformation(renderer);

        BoundingBox platRestBox = platAdapter.GetBoundingBox();
        BoundingBox drivenRestBox = drivenAdapter.GetBoundingBox();

        var platRestRay = new Ray(new Vector3(0f, 0f, 10f), -Vector3.UnitZ);
        var platAnimRay = new Ray(new Vector3(20f, 0f, 10f), -Vector3.UnitZ);
        var drivenRestRay = new Ray(new Vector3(0f, 3f, 10f), -Vector3.UnitZ);
        var drivenAnimRay = new Ray(new Vector3(20f, 3f, 10f), -Vector3.UnitZ);

        bool prev = EntityRenderAdapter.MovementPreview;
        try
        {
            // Advance motion 65 frames (1+ second -> fully extended to x = 20 in EndWait)
            AdvanceMotionPreview(platAdapter, renderer);
            drivenAdapter.UpdateMovementPreview(65.0);

            // Static editing mode (MovementPreview == false): rest pose selected, animated pose rejected
            EntityRenderAdapter.MovementPreview = false;
            Assert.Equal(platRestBox, platAdapter.GetPickingBoundingBox(renderer));
            Assert.Equal(drivenRestBox, drivenAdapter.GetPickingBoundingBox(renderer));
            Assert.Same(plat, ScenePickingService.GetClickedAsset(assetRenderer, renderer, platRestRay, null));
            Assert.Null(ScenePickingService.GetClickedAsset(assetRenderer, renderer, platAnimRay, null));
            Assert.Same(driven, ScenePickingService.GetClickedAsset(assetRenderer, renderer, drivenRestRay, null));
            Assert.Null(ScenePickingService.GetClickedAsset(assetRenderer, renderer, drivenAnimRay, null));

            // Movement preview mode (MovementPreview == true): animated pose selected, vacated rest pose rejected
            EntityRenderAdapter.MovementPreview = true;
            Assert.Equal(platRestBox, platAdapter.GetBoundingBox());
            Assert.Equal(drivenRestBox, drivenAdapter.GetBoundingBox());
            Assert.True(platAdapter.GetPickingBoundingBox(renderer).Minimum.X > 19f);
            Assert.True(drivenAdapter.GetPickingBoundingBox(renderer).Minimum.X > 19f);

            Assert.Same(plat, ScenePickingService.GetClickedAsset(assetRenderer, renderer, platAnimRay, null));
            Assert.Null(ScenePickingService.GetClickedAsset(assetRenderer, renderer, platRestRay, null));
            Assert.Same(driven, ScenePickingService.GetClickedAsset(assetRenderer, renderer, drivenAnimRay, null));
            Assert.Null(ScenePickingService.GetClickedAsset(assetRenderer, renderer, drivenRestRay, null));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = prev;
        }
    }

    [Fact]
    public void EvilHopMovingPlatformAndDrivenEntity_PickedAtAnimatedPose_AndRejectedAtRestPose()
    {
        var context = new DictionaryArchiveContext();
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var renderer = CreateHeadlessRenderer(assetRenderer: assetRenderer);

        var plat = new PlatformAsset
        {
            Id = new AssetId(0x53000001u),
            Name = "EVIL_MOVING_PLAT",
            Position = System.Numerics.Vector3.Zero,
            Scale = System.Numerics.Vector3.One,
            Motion = new EntityMotion.ExtendRetract
            {
                RetractPosition = System.Numerics.Vector3.Zero,
                ExtendOffset = new System.Numerics.Vector3(20f, 0f, 0f),
                ExtendTime = 1f,
                ExtendWaitTime = 10f,
                RetractTime = 1f,
                RetractWaitTime = 0f,
            }
        };
        plat.Physical.PlatformType = PlatformType.ExtendRetract;
        var platHost = AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);

        var driven = new SimpleObjectAsset
        {
            Id = new AssetId(0x53000002u),
            Name = "EVIL_DRIVEN_SIMP",
            Position = new System.Numerics.Vector3(0f, 3f, 0f),
            Scale = System.Numerics.Vector3.One,
        };
        driven.Links.Add(new EvilHop.Assets.Link
        {
            DestinationEvent = unchecked((short)(ushort)EventBFBB.Drivenby),
            DestinationAssetId = plat.Id,
        });
        var drivenHost = AssetHost.FromEvilHop(driven, GameVersion.BFBB, Platform.GameCube);

        context.Add(platHost);
        context.Add(drivenHost);

        var platAdapter = new EvilHopPlatEntityRenderAdapter(platHost, plat, assetRenderer, context);
        var drivenAdapter = new EvilHopEntityRenderAdapter(drivenHost, driven, assetRenderer, context);
        assetRenderer.AddRenderAdapter(platAdapter, platAdapter);
        assetRenderer.AddRenderAdapter(drivenAdapter, drivenAdapter);

        platAdapter.CalculateTransformation(renderer);
        drivenAdapter.CalculateTransformation(renderer);

        var platRestRay = new Ray(new Vector3(0f, 0f, 10f), -Vector3.UnitZ);
        var platAnimRay = new Ray(new Vector3(20f, 0f, 10f), -Vector3.UnitZ);
        var drivenRestRay = new Ray(new Vector3(0f, 3f, 10f), -Vector3.UnitZ);
        var drivenAnimRay = new Ray(new Vector3(20f, 3f, 10f), -Vector3.UnitZ);

        bool prev = EntityRenderAdapter.MovementPreview;
        try
        {
            AdvanceMotionPreview(platAdapter, renderer);
            drivenAdapter.UpdateMovementPreview(65.0);

            EntityRenderAdapter.MovementPreview = true;
            Assert.True(ScenePickingService.TryGetClickedHost(assetRenderer, renderer, platAnimRay, null, out uint platHitId, out var platHitHost));
            Assert.Equal(platHost.AssetID, platHitId);
            Assert.Same(platHost, platHitHost);
            Assert.False(ScenePickingService.TryGetClickedHost(assetRenderer, renderer, platRestRay, null, out _, out _));

            Assert.True(ScenePickingService.TryGetClickedHost(assetRenderer, renderer, drivenAnimRay, null, out uint drivenHitId, out var drivenHitHost));
            Assert.Equal(drivenHost.AssetID, drivenHitId);
            Assert.Same(drivenHost, drivenHitHost);
            Assert.False(ScenePickingService.TryGetClickedHost(assetRenderer, renderer, drivenRestRay, null, out _, out _));

            // Static mode unchanged
            EntityRenderAdapter.MovementPreview = false;
            Assert.Equal(platHost.AssetID, ScenePickingService.GetClickedAssetID(assetRenderer, renderer, platRestRay, null));
            Assert.Null(ScenePickingService.GetClickedAssetID(assetRenderer, renderer, platAnimRay, null));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = prev;
        }
    }

    [Fact]
    public void LegacyAndEvilHopPlayers_PickedAtAnimatedPoseWithPyramidFallback_AndRejectedAtRestPose()
    {
        var context = new DictionaryArchiveContext();
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var renderer = CreateHeadlessRenderer(assetRenderer: assetRenderer);

        // Shared moving driver platform moving +15 along X
        var driver = new AssetPLAT("PLYR_DRIVER", Vector3.Zero, AssetTemplate.Platform)
        {
            assetID = 0x54000001u,
            Model = 0,
            PlatformType = PlatType.ExtendRetract,
            Motion = new Motion_ExtendRetract(GameVersion.BFBB)
            {
                ExtendDeltaPositionX = 15f,
                ExtendTime = 1f,
                ExtendWaitTime = 10f,
                RetractTime = 1f,
            }
        };
        context.Add(driver);
        var driverAdapter = new PlatEntityRenderAdapter(driver, assetRenderer, context);
        assetRenderer.AddRenderAdapter(driverAdapter, driverAdapter);

        // Legacy player resting at (0, 5, 0)
        var legacyPlyr = new AssetPLYR("LEGACY_PLYR", new Vector3(0f, 5f, 0f), GameVersion.BFBB)
        {
            assetID = 0x54000002u,
            Model = 0,
            Links =
            [
                new IndustrialPark.Assets.Link(GameVersion.BFBB)
                {
                    EventSendBFBB = EventBFBB.Drivenby,
                    TargetAsset = driver.assetID
                }
            ]
        };
        var legacyPlyrAdapter = new PlyrEntityRenderAdapter(legacyPlyr, assetRenderer, context);
        assetRenderer.AddRenderAdapter(legacyPlyrAdapter, legacyPlyrAdapter);

        // EvilHop player resting at (0, -5, 0)
        var evilPlyr = new PlayerAsset
        {
            Id = new AssetId(0x54000003u),
            Name = "EVIL_PLYR",
            Position = new System.Numerics.Vector3(0f, -5f, 0f),
            Scale = System.Numerics.Vector3.One
        };
        evilPlyr.Links.Add(new EvilHop.Assets.Link
        {
            DestinationEvent = unchecked((short)(ushort)EventBFBB.Drivenby),
            DestinationAssetId = new AssetId(driver.assetID)
        });
        var evilPlyrHost = AssetHost.FromEvilHop(evilPlyr, GameVersion.BFBB, Platform.GameCube);
        var evilPlyrAdapter = new EvilHopPlayerEntityRenderAdapter(evilPlyrHost, evilPlyr, assetRenderer, context);
        assetRenderer.AddRenderAdapter(evilPlyrAdapter, evilPlyrAdapter);

        driverAdapter.CalculateTransformation(renderer);
        legacyPlyrAdapter.CalculateTransformation(renderer);
        evilPlyrAdapter.CalculateTransformation(renderer);

        bool prev = EntityRenderAdapter.MovementPreview;
        try
        {
            AdvanceMotionPreview(driverAdapter, renderer);
            EntityRenderAdapter.MovementPreview = true;

            var legacyRestRay = new Ray(new Vector3(0f, 5f, 10f), -Vector3.UnitZ);
            var legacyAnimRay = new Ray(new Vector3(15f, 5f, 10f), -Vector3.UnitZ);
            Assert.Equal(legacyPlyr.assetID, ScenePickingService.GetClickedAssetID(assetRenderer, renderer, legacyAnimRay, null));
            Assert.Null(ScenePickingService.GetClickedAssetID(assetRenderer, renderer, legacyRestRay, null));

            var evilRestRay = new Ray(new Vector3(0f, -5f, 10f), -Vector3.UnitZ);
            var evilAnimRay = new Ray(new Vector3(15f, -5f, 10f), -Vector3.UnitZ);
            Assert.Equal(evilPlyrHost.AssetID, ScenePickingService.GetClickedAssetID(assetRenderer, renderer, evilAnimRay, null));
            Assert.Null(ScenePickingService.GetClickedAssetID(assetRenderer, renderer, evilRestRay, null));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = prev;
        }
    }

    [Fact]
    public void LegacyAndEvilHopDrivenRings_PickedAtAnimatedPose_AndShouldDrawWhenMovedOutsideRestFrustum()
    {
        var context = new DictionaryArchiveContext();
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sceneState = new SceneStateService();
        const uint ringModelId = 0x55000099u;
        sceneState.RingModelAssetId = ringModelId;
        assetRenderer.AddModelAdapter(new StubModelAdapter(ringModelId, CreateBoxModelFile(0.5f)));

        // Camera frustum covers X in [-10, 10], Y in [-10, 10], Z in [-50, 50]
        // Rest pose of rings at X = -30 is OUTSIDE this frustum; animated pose at X = 0 is INSIDE!
        var tightFrustum = new BoundingFrustum(Matrix.OrthoLH(20f, 20f, -50f, 50f));
        var renderer = CreateHeadlessRenderer(assetRenderer: assetRenderer, sceneState: sceneState, frustum: tightFrustum);

        var driver = new AssetPLAT("RING_DRIVER", new Vector3(-30f, 0f, 0f), AssetTemplate.Platform)
        {
            assetID = 0x55000001u,
            Model = 0,
            PlatformType = PlatType.ExtendRetract,
            Motion = new Motion_ExtendRetract(GameVersion.BFBB)
            {
                RetractPositionX = -30f,
                ExtendDeltaPositionX = 30f,
                ExtendTime = 1f,
                ExtendWaitTime = 10f,
                RetractTime = 1f,
            }
        };
        context.Add(driver);
        var driverAdapter = new PlatEntityRenderAdapter(driver, assetRenderer, context);
        assetRenderer.AddRenderAdapter(driverAdapter, driverAdapter);

        // Legacy driven ring at (-30, 3, 0) -> animates to (0, 3, 0)
        var legacyRing = new DynaGObjectRing("LEGACY_RING", new Vector3(-30f, 3f, 0f))
        {
            assetID = 0x55000002u,
            DriverPlatform = driver.assetID,
            ScaleX = 1f,
            ScaleY = 1f,
            ScaleZ = 1f,
        };
        var legacyRingAdapter = new DynaRingRenderAdapter(legacyRing, context);
        assetRenderer.AddRenderAdapter(legacyRingAdapter, legacyRingAdapter);

        // EvilHop driven ring at (-30, -3, 0) -> animates to (0, -3, 0)
        var evilRing = new RingDynamicAsset
        {
            Id = new AssetId(0x55000003u),
            Name = "EVIL_RING",
        };
        evilRing.Physical.Location = new System.Numerics.Vector3(-30f, -3f, 0f);
        evilRing.Physical.Scale = System.Numerics.Vector3.One;
        evilRing.Physical.DrivenById = new AssetId(driver.assetID);
        var evilRingHost = AssetHost.FromEvilHop(evilRing, GameVersion.BFBB, Platform.GameCube);
        var evilRingAdapter = new EvilHopRingDynaRenderAdapter(evilRingHost, evilRing, context);
        assetRenderer.AddRenderAdapter(evilRingAdapter, evilRingAdapter);

        driverAdapter.CalculateTransformation(renderer);
        legacyRingAdapter.CalculateTransformation(renderer);
        evilRingAdapter.CalculateTransformation(renderer);

        bool prev = EntityRenderAdapter.MovementPreview;
        try
        {
            AdvanceMotionPreview(driverAdapter, renderer);

            // Static mode: rest pose at X = -30 is outside frustum -> ShouldDraw is false
            EntityRenderAdapter.MovementPreview = false;
            Assert.False(legacyRingAdapter.ShouldDraw(renderer));
            Assert.False(evilRingAdapter.ShouldDraw(renderer));

            // Movement preview: ShouldDraw returns true despite rest pose being outside frustum
            EntityRenderAdapter.MovementPreview = true;
            Assert.True(legacyRingAdapter.ShouldDraw(renderer));
            Assert.True(evilRingAdapter.ShouldDraw(renderer));

            // Picking hits at animated pose (X = 0) and rejects vacated rest pose (X = -30)
            var legacyAnimRay = new Ray(new Vector3(0f, 3f, 10f), -Vector3.UnitZ);
            var legacyRestRay = new Ray(new Vector3(-30f, 3f, 10f), -Vector3.UnitZ);
            Assert.Equal(legacyRing.assetID, ScenePickingService.GetClickedAssetID(assetRenderer, renderer, legacyAnimRay, null));
            Assert.Null(ScenePickingService.GetClickedAssetID(assetRenderer, renderer, legacyRestRay, null));

            var evilAnimRay = new Ray(new Vector3(0f, -3f, 10f), -Vector3.UnitZ);
            var evilRestRay = new Ray(new Vector3(-30f, -3f, 10f), -Vector3.UnitZ);
            Assert.Equal(evilRingHost.AssetID, ScenePickingService.GetClickedAssetID(assetRenderer, renderer, evilAnimRay, null));
            Assert.Null(ScenePickingService.GetClickedAssetID(assetRenderer, renderer, evilRestRay, null));

            // Invisible rings still stay hidden even in movement preview
            legacyRing.isInvisible = true;
            evilRingHost.IsInvisible = true;
            Assert.False(legacyRingAdapter.ShouldDraw(renderer));
            Assert.False(evilRingAdapter.ShouldDraw(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = prev;
        }
    }

    [Fact]
    public void LegacyAndEvilHopDupcWrappers_ForwardDynamicPickingBoundsAndPickAtAnimatedPose()
    {
        var context = new DictionaryArchiveContext();
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var renderer = CreateHeadlessRenderer(assetRenderer: assetRenderer);

        // MovePoint at (25, 0, 0) with ZoneRadius = 0 so orbiting VIL / DUPC template sits at (25, 0, 0)
        var mvpt = new AssetMVPT("DUPC_MVPT", new Vector3(25f, 0f, 0f), GameVersion.BFBB, AssetTemplate.MovePoint)
        {
            assetID = 0x56000001u,
            ZoneRadius = 0f
        };
        context.Add(mvpt);

        var legacyDupc = new AssetDUPC("LEGACY_DUPC", Vector3.Zero)
        {
            assetID = 0x56000002u,
        };
        legacyDupc.NPC.PositionX = 0f;
        legacyDupc.NPC.PositionY = 0f;
        legacyDupc.NPC.PositionZ = 0f;
        legacyDupc.NPC.Model = 0;
        legacyDupc.NPC.MovePoint = mvpt.assetID;
        var legacyDupcAdapter = new DupcRenderAdapter(legacyDupc, assetRenderer, context);
        assetRenderer.AddRenderAdapter(legacyDupcAdapter, legacyDupcAdapter);

        // Second MovePoint at (-25, 0, 0) for EvilHop DUPC
        var evilMvpt = new MovePointAsset
        {
            Id = new AssetId(0x56000003u),
            Name = "EVIL_DUPC_MVPT",
            Position = new System.Numerics.Vector3(-25f, 0f, 0f),
            ZoneRadius = 0f
        };
        context.Add(AssetHost.FromEvilHop(evilMvpt, GameVersion.BFBB, Platform.GameCube));

        var evilDupc = new DuplicatorAsset
        {
            Id = new AssetId(0x56000004u),
            Name = "EVIL_DUPC",
        };
        evilDupc.Template.Position = new System.Numerics.Vector3(0f, 5f, 0f);
        evilDupc.Template.Scale = System.Numerics.Vector3.One;
        evilDupc.Template.MovePointId = evilMvpt.Id;
        var evilDupcHost = AssetHost.FromEvilHop(evilDupc, GameVersion.BFBB, Platform.GameCube);
        var evilDupcAdapter = new EvilHopDupcRenderAdapter(evilDupcHost, evilDupc, assetRenderer, context);
        assetRenderer.AddRenderAdapter(evilDupcAdapter, evilDupcAdapter);

        legacyDupcAdapter.CalculateTransformation(renderer);
        evilDupcAdapter.CalculateTransformation(renderer);

        bool prev = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;

            // Rest GetBoundingBox stays at rest pose, GetPickingBoundingBox moves to MovePoint
            Assert.True(legacyDupcAdapter.GetBoundingBox().Maximum.X < 5f);
            Assert.True(legacyDupcAdapter.GetPickingBoundingBox(renderer).Minimum.X > 24f);
            Assert.True(evilDupcAdapter.GetBoundingBox().Minimum.X > -5f);
            Assert.True(evilDupcAdapter.GetPickingBoundingBox(renderer).Maximum.X < -24f);

            var legacyAnimRay = new Ray(new Vector3(25f, 0f, 10f), -Vector3.UnitZ);
            var legacyRestRay = new Ray(new Vector3(0f, 0f, 10f), -Vector3.UnitZ);
            Assert.Same(legacyDupc, ScenePickingService.GetClickedAsset(assetRenderer, renderer, legacyAnimRay, null));
            Assert.Null(ScenePickingService.GetClickedAsset(assetRenderer, renderer, legacyRestRay, null));

            var evilAnimRay = new Ray(new Vector3(-25f, 0f, 10f), -Vector3.UnitZ);
            var evilRestRay = new Ray(new Vector3(0f, 5f, 10f), -Vector3.UnitZ);
            Assert.Equal(evilDupcHost.AssetID, ScenePickingService.GetClickedAssetID(assetRenderer, renderer, evilAnimRay, null));
            Assert.Null(ScenePickingService.GetClickedAssetID(assetRenderer, renderer, evilRestRay, null));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = prev;
        }
    }

    [Fact]
    public void GetIntersectionPosition_EvaluatesLocalWorldAtMostOnce_AndZeroTimesInStaticMode()
    {
        var renderer = CreateHeadlessRenderer();

        var legacyEntity = new AssetSIMP("COUNT_LEGACY", Vector3.Zero, 0) { assetID = 0x57000001u, Model = 0 };
        var legacyAdapter = new CountingLegacyEntityAdapter(legacyEntity)
        {
            AnimatedWorld = Matrix.Translation(12f, 0f, 0f)
        };
        legacyAdapter.CalculateTransformation(renderer);

        var evilEntity = new SimpleObjectAsset
        {
            Id = new AssetId(0x57000002u),
            Name = "COUNT_EVIL",
            Position = System.Numerics.Vector3.Zero,
            Scale = System.Numerics.Vector3.One
        };
        var evilHost = AssetHost.FromEvilHop(evilEntity, GameVersion.BFBB, Platform.GameCube);
        var evilAdapter = new CountingEvilHopEntityAdapter(evilHost, evilEntity)
        {
            AnimatedWorld = Matrix.Translation(12f, 0f, 0f)
        };
        evilAdapter.CalculateTransformation(renderer);

        var restRay = new Ray(new Vector3(0f, 0f, 10f), -Vector3.UnitZ);
        var animRay = new Ray(new Vector3(12f, 0f, 10f), -Vector3.UnitZ);

        bool prev = EntityRenderAdapter.MovementPreview;
        try
        {
            // Static mode: 0 LocalWorld calls during GetPickingBoundingBox and GetIntersectionPosition
            EntityRenderAdapter.MovementPreview = false;
            _ = legacyAdapter.GetPickingBoundingBox(renderer);
            Assert.NotNull(legacyAdapter.GetIntersectionPosition(renderer, restRay));
            Assert.Equal(0, legacyAdapter.LocalWorldCallCount);

            _ = evilAdapter.GetPickingBoundingBox(renderer);
            Assert.NotNull(evilAdapter.GetIntersectionPosition(renderer, restRay));
            Assert.Equal(0, evilAdapter.LocalWorldCallCount);

            // Movement preview mode: exactly 1 LocalWorld call per GetIntersectionPosition
            EntityRenderAdapter.MovementPreview = true;
            Assert.NotNull(legacyAdapter.GetIntersectionPosition(renderer, animRay));
            Assert.Equal(1, legacyAdapter.LocalWorldCallCount);

            Assert.NotNull(evilAdapter.GetIntersectionPosition(renderer, animRay));
            Assert.Equal(1, evilAdapter.LocalWorldCallCount);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = prev;
        }
    }
}
