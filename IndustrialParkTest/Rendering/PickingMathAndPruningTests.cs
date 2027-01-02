using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

public class PickingMathAndPruningTests
{
    private sealed class CountingTriangleList : IReadOnlyList<PickingTriangle>
    {
        private readonly PickingTriangle[] items;
        private readonly int[] accessCounts;

        public CountingTriangleList(params PickingTriangle[] items)
        {
            this.items = items;
            accessCounts = new int[items.Length];
        }

        public int Count => items.Length;

        public int GetAccessCount(int index) => accessCounts[index];

        public PickingTriangle this[int index]
        {
            get
            {
                accessCounts[index]++;
                return items[index];
            }
        }

        public IEnumerator<PickingTriangle> GetEnumerator()
        {
            for (int i = 0; i < items.Length; i++)
                yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class InstrumentedClickableAsset : IAssetRenderAdapter, IAssetPickAdapter, IPositionableAsset
    {
        public uint assetID { get; init; }
        public uint AssetID => assetID;
        public object TargetAsset => this;
        public AssetSingle PositionX { get; set; }
        public AssetSingle PositionY { get; set; }
        public AssetSingle PositionZ { get; set; }
        public bool isSelected { get; set; }
        public bool IsSelected => isSelected;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public bool IsUIAsset => false;
        public float UiSortZ => 0f;
        public Matrix World => Matrix.Identity;
        public BoundingBox Bounds { get; set; }
        public float? HitDistance { get; set; }
        public int IntersectionCallCount { get; private set; }
        public Ray LastReceivedRay { get; private set; }

        public void CalculateTransformation(SharpRenderer renderer) { }
        public float GetDistanceFrom(Vector3 position) => HitDistance ?? 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => HitDistance ?? 0f;
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
        public BoundingBox GetBoundingBox() => Bounds;

        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
        {
            IntersectionCallCount++;
            LastReceivedRay = ray;
            return HitDistance;
        }
    }

    private sealed class FakeModelAdapter : IModelResourceAdapter
    {
        private readonly RenderWareModelFile model;

        public FakeModelAdapter(uint id, RenderWareModelFile model)
        {
            AssetID = id;
            this.model = model;
        }

        public uint AssetID { get; }
        public object TargetAsset => this;
        public string FileNameWithoutExtension => "test_model";
        public Matrix TransformMatrix { get; set; } = Matrix.Identity;

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => model;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
    }

    private sealed class TestDynaEnemy : DynaEnemy
    {
        public TestDynaEnemy(string assetName, Vector3 position)
            : base(assetName, DynamicKind.EnemySBStandard, position)
        {
        }

        protected override void SerializeDyna(EvilHop.Primitives.EndianWriter writer) { }
    }

    private static SharpRenderer CreateHeadlessSharpRenderer(float farPlane = 100f, bool isDrawingUI = false, AssetRenderer assets = null)
    {
        var renderer = new SharpRenderer(assets ?? new AssetRenderer());
        renderer.Camera = new SharpCamera { FarPlane = farPlane };
        renderer.isDrawingUI = isDrawingUI;

        // Standard UI quad geometry matching SharpRenderer.CreatePlaneMesh()
        renderer.planeVertices =
        [
            new Vector3(0f, 0f, 0f),
            new Vector3(0f, -1f, 0f),
            new Vector3(1f, 0f, 0f),
            new Vector3(1f, -1f, 0f),
        ];
        renderer.planeTriangles =
        [
            new Triangle(0, 0, 1, 2),
            new Triangle(0, 3, 2, 1),
        ];

        // Unit cube geometry centered at origin in [-0.5, +0.5]^3
        renderer.cubeVertices =
        [
            new Vector3(-0.5f, -0.5f, -0.5f),
            new Vector3( 0.5f, -0.5f, -0.5f),
            new Vector3( 0.5f,  0.5f, -0.5f),
            new Vector3(-0.5f,  0.5f, -0.5f),
            new Vector3(-0.5f, -0.5f,  0.5f),
            new Vector3( 0.5f, -0.5f,  0.5f),
            new Vector3( 0.5f,  0.5f,  0.5f),
            new Vector3(-0.5f,  0.5f,  0.5f),
        ];
        renderer.cubeTriangles =
        [
            new Triangle(0, 0, 1, 2), new Triangle(0, 0, 2, 3), // -Z
            new Triangle(0, 4, 6, 5), new Triangle(0, 4, 7, 6), // +Z
            new Triangle(0, 0, 4, 5), new Triangle(0, 0, 5, 1), // -Y
            new Triangle(0, 3, 2, 6), new Triangle(0, 3, 6, 7), // +Y
            new Triangle(0, 0, 3, 7), new Triangle(0, 0, 7, 4), // -X
            new Triangle(0, 1, 5, 6), new Triangle(0, 1, 6, 2), // +X
        ];

        var pyramid = WidgetShapes.Pyramid();
        renderer.pyramidVertices = pyramid.Vertices;
        renderer.pyramidTriangles = pyramid.Triangles;

        // Wide frustum looking down -Z from z = +50 covering our test geometry
        Matrix view = Matrix.LookAtRH(new Vector3(0f, 0f, 50f), Vector3.Zero, Vector3.UnitY);
        Matrix proj = Matrix.PerspectiveFovRH(MathUtil.PiOverTwo, 1f, 0.1f, 500f);
        renderer.frustum = new BoundingFrustum(view * proj);

        return renderer;
    }

    private static RenderWareModelFile CreateMultiAtomicModelWithDecoys()
    {
        var model = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        model.vertexListG =
        [
            // Atomic 0 (near): quad at z = +2 in local space, x in [-1, 1], y in [-1, 1]
            new Vector3(-1f, -1f, 2f),
            new Vector3( 1f, -1f, 2f),
            new Vector3( 1f,  1f, 2f),
            new Vector3(-1f,  1f, 2f),
            // Atomic 1 (off-axis missed): bounds at x in [50, 52]
            new Vector3(50f, -1f, 0f),
            new Vector3(52f,  1f, 1f),
            // Atomic 2 (distant along ray): bounds at z in [-10, -8]
            new Vector3(-1f, -1f, -10f),
            new Vector3( 1f,  1f,  -8f),
        ];

        // Decoy triangles for atomics 1 and 2 intentionally use out-of-range vertex indices
        // so any failure to prune them immediately throws ArgumentOutOfRangeException.
        model.triangleList =
        [
            new PickingTriangle(0, 0, 1, 2),
            new PickingTriangle(0, 0, 2, 3),
            new PickingTriangle(0, 9999, 9999, 9999), // Atomic 1 decoy (missed)
            new PickingTriangle(0, 9999, 9999, 9999), // Atomic 2 decoy (distant)
        ];

        model.atomicBounds =
        [
            new RenderWareModelFile.AtomicBounds(new BoundingBox(new Vector3(-1f, -1f, 2f), new Vector3(1f, 1f, 2f)), 0, 2, true),
            new RenderWareModelFile.AtomicBounds(new BoundingBox(new Vector3(50f, -1f, 0f), new Vector3(52f, 1f, 1f)), 2, 1, true),
            new RenderWareModelFile.AtomicBounds(new BoundingBox(new Vector3(-1f, -1f, -10f), new Vector3(1f, 1f, -8f)), 3, 1, true),
        ];

        return model;
    }

    private static AssetJSP CreateJspWithBounds(AssetRenderer assetRenderer, uint assetId, BoundingBox bounds, RenderWareModelFile model)
    {
        var jsp = (AssetJSP)RuntimeHelpers.GetUninitializedObject(typeof(AssetJSP));
        jsp.assetID = assetId;
        jsp.isSelected = true; // bypass frustum culling inside ShouldDraw
        assetRenderer.GpuResources.SetModel(assetId, model);
        var createdAdapter = DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(jsp, assetRenderer, archiveContext: null);
        assetRenderer.AddRenderAdapter(createdAdapter, createdAdapter as IAssetPickAdapter);
        if (assetRenderer.TryGetRenderAdapter(assetId, out var adapter) && adapter is JspRenderAdapter jspAdapter)
            typeof(JspRenderAdapter).GetField("boundingBox", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(jspAdapter, bounds);
        return jsp;
    }

    [Fact]
    public void PickingMath_GetMaxPickDistance_MatchesUiAnd3DFrustums()
    {
        Assert.Equal(201f, PickingMath.GetMaxPickDistance(isDrawingUI: true, farPlane: 100f));
        Assert.Equal(101f, PickingMath.GetMaxPickDistance(isDrawingUI: false, farPlane: 100f));
    }

    [Fact]
    public void AssetRenderer_UiModePicking_SelectsAssetUiAndAssetUiftAtPositionZ1And10()
    {
        const float farPlane = 100f;
        var assetRenderer = new AssetRenderer();
        var sharpRenderer = CreateHeadlessSharpRenderer(farPlane: farPlane, isDrawingUI: true, assets: assetRenderer);

        // Orthographic UI pick ray matching SharpRenderer.OrthoOffCenterRH(0, 640, -480, 0, -FarPlane, FarPlane)
        var pickRay = new Ray(new Vector3(150f, -150f, farPlane), new Vector3(0f, 0f, -1f));

        // 1. UIAsset at PositionZ = 10f (ray distance = 110f, previously rejected by FarPlane + 1f = 101f)
        var uiFar = new EvilHop.Assets.UIAsset
        {
            Id = new EvilHop.Common.AssetId(10),
            Name = "ui_z10",
            Position = new System.Numerics.Vector3(100f, 100f, 10f),
            Scale = System.Numerics.Vector3.One,
            TextureId = new EvilHop.Common.AssetId(1),
            Width = 100,
            Height = 100,
        };
        var uiFarHost = AssetHost.FromEvilHop(uiFar, GameVersion.BFBB, Platform.GameCube);
        var uiFarAdapter = new EvilHopUiEntityRenderAdapter(uiFarHost, uiFar, assetRenderer);
        uiFarAdapter.CalculateTransformation(sharpRenderer);
        assetRenderer.AddRenderAdapter(uiFarAdapter, uiFarAdapter);

        Assert.True(assetRenderer.TryGetClickedHost(sharpRenderer, pickRay, selectionFilter: null, out uint clickedId1, out AssetHost clickedHost1, out _));
        Assert.Equal(10u, clickedId1);
        Assert.Same(uiFarHost, clickedHost1);

        // 2. Overlapping UIAsset at PositionZ = 1f (ray distance = 101f, previously rejected by < 101f)
        var uiNear = new EvilHop.Assets.UIAsset
        {
            Id = new EvilHop.Common.AssetId(11),
            Name = "ui_z1",
            Position = new System.Numerics.Vector3(100f, 100f, 1f),
            Scale = System.Numerics.Vector3.One,
            TextureId = new EvilHop.Common.AssetId(1),
            Width = 100,
            Height = 100,
        };
        var uiNearHost = AssetHost.FromEvilHop(uiNear, GameVersion.BFBB, Platform.GameCube);
        var uiNearAdapter = new EvilHopUiEntityRenderAdapter(uiNearHost, uiNear, assetRenderer);
        uiNearAdapter.CalculateTransformation(sharpRenderer);
        assetRenderer.AddRenderAdapter(uiNearAdapter, uiNearAdapter);

        Assert.True(assetRenderer.TryGetClickedHost(sharpRenderer, pickRay, selectionFilter: null, out uint clickedId2, out AssetHost clickedHost2, out _));
        Assert.Equal(11u, clickedId2);
        Assert.Same(uiNearHost, clickedHost2);

        // 3. UIFontAsset at PositionZ = 10f and PositionZ = 1f
        var uiftRenderer = new AssetRenderer();
        var uiftSharpRenderer = CreateHeadlessSharpRenderer(farPlane: farPlane, isDrawingUI: true, assets: uiftRenderer);

        var uiftFar = new EvilHop.Assets.UIFontAsset
        {
            Id = new EvilHop.Common.AssetId(20),
            Name = "uift_z10",
            Position = new System.Numerics.Vector3(100f, 100f, 10f),
            Scale = System.Numerics.Vector3.One,
            Width = 100,
            Height = 100,
        };
        var uiftFarHost = AssetHost.FromEvilHop(uiftFar, GameVersion.BFBB, Platform.GameCube);
        var uiftFarAdapter = new EvilHopUiEntityRenderAdapter(uiftFarHost, uiftFar, uiftRenderer);
        uiftFarAdapter.CalculateTransformation(uiftSharpRenderer);
        uiftRenderer.AddRenderAdapter(uiftFarAdapter, uiftFarAdapter);

        Assert.True(uiftRenderer.TryGetClickedHost(uiftSharpRenderer, pickRay, selectionFilter: null, out uint clickedId3, out AssetHost clickedHost3, out _));
        Assert.Equal(20u, clickedId3);
        Assert.Same(uiftFarHost, clickedHost3);

        var uiftNear = new EvilHop.Assets.UIFontAsset
        {
            Id = new EvilHop.Common.AssetId(21),
            Name = "uift_z1",
            Position = new System.Numerics.Vector3(100f, 100f, 1f),
            Scale = System.Numerics.Vector3.One,
            Width = 100,
            Height = 100,
        };
        var uiftNearHost = AssetHost.FromEvilHop(uiftNear, GameVersion.BFBB, Platform.GameCube);
        var uiftNearAdapter = new EvilHopUiEntityRenderAdapter(uiftNearHost, uiftNear, uiftRenderer);
        uiftNearAdapter.CalculateTransformation(uiftSharpRenderer);
        uiftRenderer.AddRenderAdapter(uiftNearAdapter, uiftNearAdapter);

        Assert.True(uiftRenderer.TryGetClickedHost(uiftSharpRenderer, pickRay, selectionFilter: null, out uint clickedId4, out AssetHost clickedHost4, out _));
        Assert.Equal(21u, clickedId4);
        Assert.Same(uiftNearHost, clickedHost4);
    }

    [Fact]
    public void RenderGeometryMath_TriangleIntersection_RejectsSingularZeroScaleAndNaNMatricesWithoutScanningTriangles()
    {
        // Out-of-range vertex indices ensure any attempt to scan triangles throws ArgumentOutOfRangeException.
        var vertices = new List<Vector3> { Vector3.Zero };
        var decoyTriangles = new List<Triangle> { new Triangle(0, 9999, 9999, 9999) };
        var ray = new Ray(new Vector3(0f, 0f, 5f), new Vector3(0f, 0f, -1f));

        Matrix zeroScale = Matrix.Scaling(0f, 1f, 1f);
        Matrix singular = new Matrix(
            1f, 2f, 3f, 0f,
            2f, 4f, 6f, 0f,
            3f, 6f, 9f, 0f,
            0f, 0f, 0f, 1f);
        Matrix nanMatrix = Matrix.Identity;
        nanMatrix.M11 = float.NaN;
        Matrix infMatrix = Matrix.Identity;
        infMatrix.M41 = float.PositiveInfinity;

        Assert.False(PickingMath.TryTransformRayToLocal(ray, zeroScale, out _));
        Assert.False(PickingMath.TryTransformRayToLocal(ray, singular, out _));
        Assert.False(PickingMath.TryTransformRayToLocal(ray, nanMatrix, out _));
        Assert.False(PickingMath.TryTransformRayToLocal(ray, infMatrix, out _));

        Assert.Null(RenderGeometryMath.TriangleIntersection(ray, decoyTriangles, vertices, zeroScale));
        Assert.Null(RenderGeometryMath.TriangleIntersection(ray, decoyTriangles, vertices, singular));
        Assert.Null(RenderGeometryMath.TriangleIntersection(ray, decoyTriangles, vertices, nanMatrix));
        Assert.Null(RenderGeometryMath.TriangleIntersection(ray, decoyTriangles, vertices, infMatrix));

        // Zero-length and NaN rays also short-circuit before scanning triangles
        Assert.Null(RenderGeometryMath.TriangleIntersection(new Ray(Vector3.Zero, Vector3.Zero), decoyTriangles, vertices, Matrix.Identity));
        Assert.Null(RenderGeometryMath.TriangleIntersection(new Ray(new Vector3(float.NaN, 0f, 0f), Vector3.UnitZ), decoyTriangles, vertices, Matrix.Identity));
    }

    [Fact]
    public void AssetRenderer_GetClickedAsset_PrunesMissedAndDistantAABBsWithNonUnitRayAndPreservesInvalidBoundsFallback()
    {
        var assetRenderer = new AssetRenderer();
        var sharpRenderer = CreateHeadlessSharpRenderer(farPlane: 100f, isDrawingUI: false, assets: assetRenderer);

        var nearAsset = new InstrumentedClickableAsset
        {
            assetID = 1,
            Bounds = new BoundingBox(new Vector3(-1f, -1f, 4f), new Vector3(1f, 1f, 6f)),
            HitDistance = 5f,
        };
        var distantAsset = new InstrumentedClickableAsset
        {
            assetID = 2,
            Bounds = new BoundingBox(new Vector3(-1f, -1f, 20f), new Vector3(1f, 1f, 25f)),
            HitDistance = 21f,
        };
        var missedAsset = new InstrumentedClickableAsset
        {
            assetID = 3,
            Bounds = new BoundingBox(new Vector3(50f, 50f, 4f), new Vector3(52f, 52f, 6f)),
            HitDistance = 4f,
        };
        var uninitializedBoundsAsset = new InstrumentedClickableAsset
        {
            assetID = 4,
            Bounds = default, // Minimum == Maximum == Zero (uninitialized before CalculateTransformation)
            HitDistance = 3f,
        };
        var invertedBoundsAsset = new InstrumentedClickableAsset
        {
            assetID = 5,
            Bounds = new BoundingBox(new Vector3(10f, 10f, 10f), new Vector3(-10f, -10f, -10f)),
            HitDistance = 8f,
        };

        // Register in deterministic order so nearAsset sets smallestDistance = 5f before distantAsset is evaluated.
        assetRenderer.AddRenderAdapter(nearAsset, nearAsset);
        assetRenderer.AddRenderAdapter(distantAsset, distantAsset);
        assetRenderer.AddRenderAdapter(missedAsset, missedAsset);
        assetRenderer.AddRenderAdapter(uninitializedBoundsAsset, uninitializedBoundsAsset);
        assetRenderer.AddRenderAdapter(invertedBoundsAsset, invertedBoundsAsset);

        // Non-unit ray along +Z (length = 5)
        var nonUnitRay = new Ray(Vector3.Zero, new Vector3(0f, 0f, 5f));
        IPositionableAsset clicked = assetRenderer.GetClickedAsset(sharpRenderer, nonUnitRay, selectionFilter: null);

        Assert.Same(uninitializedBoundsAsset, clicked);
        Assert.Equal(1, nearAsset.IntersectionCallCount);
        Assert.Equal(0, distantAsset.IntersectionCallCount);
        Assert.Equal(0, missedAsset.IntersectionCallCount);
        Assert.Equal(1, uninitializedBoundsAsset.IntersectionCallCount);
        Assert.Equal(1, invertedBoundsAsset.IntersectionCallCount);
        Assert.Equal(1f, nearAsset.LastReceivedRay.Direction.Length(), precision: 4);
    }

    [Fact]
    public void AssetRenderer_GetRayIntersectionPosition_PrunesDistantClickableAndJspWithNonUnitRay()
    {
        var assetRenderer = new AssetRenderer();
        var sharpRenderer = CreateHeadlessSharpRenderer(farPlane: 100f, isDrawingUI: false, assets: assetRenderer);

        var nearAsset = new InstrumentedClickableAsset
        {
            assetID = 1,
            Bounds = new BoundingBox(new Vector3(-1f, -1f, 4f), new Vector3(1f, 1f, 6f)),
            HitDistance = 5f,
        };
        var distantAsset = new InstrumentedClickableAsset
        {
            assetID = 2,
            Bounds = new BoundingBox(new Vector3(-1f, -1f, 15f), new Vector3(1f, 1f, 20f)),
            HitDistance = 16f,
        };

        // Distant JSP with decoy out-of-range triangle index: if AssetRenderer failed to prune its AABB
        // at entry distance 30 >= smallestDistance 5, GetIntersectionPosition would throw.
        var decoyJspModel = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        decoyJspModel.vertexListG = [new Vector3(0f, 0f, 30f)];
        decoyJspModel.triangleList = [new PickingTriangle(0, 9999, 9999, 9999)];
        decoyJspModel.atomicBounds = [];
        assetRenderer.AddRenderAdapter(nearAsset, nearAsset);
        assetRenderer.AddRenderAdapter(distantAsset, distantAsset);
        CreateJspWithBounds(
            assetRenderer,
            assetId: 100,
            bounds: new BoundingBox(new Vector3(-1f, -1f, 30f), new Vector3(1f, 1f, 35f)),
            model: decoyJspModel);

        var nonUnitRay = new Ray(Vector3.Zero, new Vector3(0f, 0f, 4f));
        Vector3 hitPos = assetRenderer.GetRayIntersectionPosition(sharpRenderer, nonUnitRay);

        Assert.Equal(new Vector3(0f, 0f, 5f), hitPos);
        Assert.Equal(1, nearAsset.IntersectionCallCount);
        Assert.Equal(0, distantAsset.IntersectionCallCount);
    }

    [Fact]
    public void PickingMath_RaycastTransformedAtomics_SkipsMissedAndDistantAtomicsAndReturnsWorldSpaceDistance()
    {
        var vertices = new List<Vector3>
        {
            // Atomic 0 (near): local z = 2
            new(-1f, -1f, 2f), new(1f, -1f, 2f), new(1f, 1f, 2f),
            // Atomic 1 (missed off-axis): local x in [50, 52]
            new(50f, -1f, 0f), new(52f, -1f, 0f), new(52f, 1f, 0f),
            // Atomic 2 (distant along ray): local z = -10
            new(-1f, -1f, -10f), new(1f, -1f, -10f), new(1f, 1f, -10f),
        };
        var countingTriangles = new CountingTriangleList(
            new PickingTriangle(0, 0, 1, 2),
            new PickingTriangle(0, 3, 4, 5),
            new PickingTriangle(0, 6, 7, 8));
        var atomicBounds = new List<RenderWareModelFile.AtomicBounds>
        {
            new(new BoundingBox(new Vector3(-1f, -1f, 2f), new Vector3(1f, 1f, 2f)), 0, 1, true),
            new(new BoundingBox(new Vector3(50f, -1f, 0f), new Vector3(52f, 1f, 0f)), 1, 1, true),
            new(new BoundingBox(new Vector3(-1f, -1f, -10f), new Vector3(1f, 1f, -10f)), 2, 1, true),
        };

        // Non-uniform world scale (1, 1, 3) + translation (0, 0, 10):
        // Local z = 2 maps to world z = 2 * 3 + 10 = 16.
        // Ray from z = 30 along -Z (non-unit length 2) hits at world distance 30 - 16 = 14.
        Matrix world = Matrix.Scaling(1f, 1f, 3f) * Matrix.Translation(0f, 0f, 10f);
        var ray = new Ray(new Vector3(0.25f, 0f, 30f), new Vector3(0f, 0f, -2f));

        float? distance = PickingMath.RaycastTransformedAtomics(ray, world, vertices, countingTriangles, atomicBounds);

        Assert.NotNull(distance);
        Assert.Equal(14f, distance.Value, precision: 3);
        Assert.Equal(1, countingTriangles.GetAccessCount(0));
        Assert.Equal(0, countingTriangles.GetAccessCount(1));
        Assert.Equal(0, countingTriangles.GetAccessCount(2));
    }

    [Fact]
    public void EntityRenderAdapter_GetIntersectionPosition_UsesAtomicBoundsAndFallsBackToCube()
    {
        const uint modelId = 0x12345678u;
        var assetRenderer = new AssetRenderer();
        var sharpRenderer = CreateHeadlessSharpRenderer(farPlane: 200f, isDrawingUI: false, assets: assetRenderer);

        RenderWareModelFile multiAtomicModel = CreateMultiAtomicModelWithDecoys();
        assetRenderer.AddModelAdapter(new FakeModelAdapter(modelId, multiAtomicModel));

        var entity = new EvilHop.Assets.SimpleObjectAsset
        {
            Id = new EvilHop.Common.AssetId(1u),
            Name = "test_simp",
            Position = new System.Numerics.Vector3(0f, 0f, 10f),
            Scale = new System.Numerics.Vector3(1f, 1f, 3f),
        };
        entity.Physical.ModelId = new EvilHop.Common.AssetId(modelId);
        var host = AssetHost.FromEvilHop(entity, GameVersion.BFBB, Platform.GameCube);
        host.IsSelected = true;
        var adapter = new EvilHopEntityRenderAdapter(host, entity, assetRenderer);
        adapter.CalculateTransformation(sharpRenderer);

        // Local z = +2 with ScaleZ = 3 and PositionZ = 10 => world z = 16.
        // Ray from z = 30 pointing -Z hits at distance 14 without touching decoy atomics 1 & 2.
        var ray = new Ray(new Vector3(0f, 0f, 30f), new Vector3(0f, 0f, -1f));
        float? modelHit = adapter.GetIntersectionPosition(sharpRenderer, ray);
        Assert.NotNull(modelHit);
        Assert.Equal(14f, modelHit.Value, precision: 3);

        // Fallback to cube geometry when no model is loaded
        var fallbackEntity = new EvilHop.Assets.SimpleObjectAsset
        {
            Id = new EvilHop.Common.AssetId(2u),
            Name = "test_simp_cube",
            Position = new System.Numerics.Vector3(0f, 0f, 10f),
            Scale = new System.Numerics.Vector3(2f, 2f, 2f),
        };
        var fallbackHost = AssetHost.FromEvilHop(fallbackEntity, GameVersion.BFBB, Platform.GameCube);
        fallbackHost.IsSelected = true;
        var fallbackAdapter = new EvilHopEntityRenderAdapter(fallbackHost, fallbackEntity, assetRenderer);
        fallbackAdapter.CalculateTransformation(sharpRenderer);

        // Cube spans [-0.5, +0.5], scaled by fallbackScale 0.5 => [-0.25, +0.25],
        // then scaled by 2 => [-0.5, +0.5], translated to z = 10 => front face at z = 10.5.
        // Ray from z = 30 pointing -Z hits at distance 19.5.
        float? cubeHit = fallbackAdapter.GetIntersectionPosition(sharpRenderer, ray);
        Assert.NotNull(cubeHit);
        Assert.Equal(19.5f, cubeHit.Value, precision: 3);
    }

    [Fact]
    public void DynaEnemy_GetIntersectionPosition_UsesAtomicBoundsAndFallsBackToCube()
    {
        const uint modelId = 0x22334455u;
        var assetRenderer = new AssetRenderer();
        var sharpRenderer = CreateHeadlessSharpRenderer(farPlane: 200f, isDrawingUI: false, assets: assetRenderer);

        RenderWareModelFile multiAtomicModel = CreateMultiAtomicModelWithDecoys();
        assetRenderer.AddModelAdapter(new FakeModelAdapter(modelId, multiAtomicModel));

        var enemy = new TestDynaEnemy("test_enemy", new Vector3(0f, 0f, 10f))
        {
            assetID = 10,
            Model = modelId,
            ScaleX = 1f,
            ScaleY = 1f,
            ScaleZ = 3f,
            isSelected = true,
        };
        var enemyAdapter = new DynaEnemyRenderAdapter(enemy);
        enemyAdapter.CalculateTransformation(sharpRenderer);

        var ray = new Ray(new Vector3(0f, 0f, 30f), new Vector3(0f, 0f, -1f));
        float? modelHit = enemyAdapter.GetIntersectionPosition(sharpRenderer, ray);
        Assert.NotNull(modelHit);
        Assert.Equal(14f, modelHit.Value, precision: 3);

        // Fallback to cube geometry when no model is loaded
        var fallbackEnemy = new TestDynaEnemy("test_enemy_cube", new Vector3(0f, 0f, 10f))
        {
            assetID = 11,
            Model = 0,
            ScaleX = 2f,
            ScaleY = 2f,
            ScaleZ = 2f,
            isSelected = true,
        };
        var fallbackAdapter = new DynaEnemyRenderAdapter(fallbackEnemy);
        fallbackAdapter.CalculateTransformation(sharpRenderer);

        float? cubeHit = fallbackAdapter.GetIntersectionPosition(sharpRenderer, ray);
        Assert.NotNull(cubeHit);
        Assert.Equal(19.5f, cubeHit.Value, precision: 3);
    }

    [Fact]
    public void PickingMath_RaycastTransformedAtomics_SkipsOutOfRangeTriangleVertexIndicesInFlatAndAtomicBoundsLoops()
    {
        var vertices = new List<Vector3>
        {
            new(-1f, -1f, 2f),
            new( 1f, -1f, 2f),
            new( 0f,  1f, 2f),
        };
        var outOfRangeOnly = new List<PickingTriangle>
        {
            new(0, 3, 0, 1),
            new(0, 0, 4, 1),
            new(0, 0, 1, 99),
            new(0, -1, 0, 1),
        };
        var mixedTriangles = new List<PickingTriangle>
        {
            new(0, 3, 0, 1),
            new(0, 0, 4, 1),
            new(0, 0, 1, 99),
            new(0, -1, 0, 1),
            new(0, 0, 1, 2),
        };
        var fullBox = new BoundingBox(new Vector3(-1f, -1f, 2f), new Vector3(1f, 1f, 2f));
        var ray = new Ray(new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));

        // Flat loop (atomicBounds == null): skips invalid triangles without throwing
        Assert.Null(PickingMath.RaycastTransformedAtomics(ray, Matrix.Identity, vertices, outOfRangeOnly, atomicBounds: null));
        float? flatHit = PickingMath.RaycastTransformedAtomics(ray, Matrix.Identity, vertices, mixedTriangles, atomicBounds: null);
        Assert.NotNull(flatHit);
        Assert.Equal(8f, flatHit.Value, precision: 3);

        // AtomicBounds loop: skips invalid triangles without throwing and still hits valid triangles
        var oobBounds = new List<RenderWareModelFile.AtomicBounds>
        {
            new(fullBox, 0, outOfRangeOnly.Count, true),
        };
        Assert.Null(PickingMath.RaycastTransformedAtomics(ray, Matrix.Identity, vertices, outOfRangeOnly, oobBounds));

        var mixedBounds = new List<RenderWareModelFile.AtomicBounds>
        {
            new(fullBox, 0, mixedTriangles.Count, true),
        };
        float? boundsHit = PickingMath.RaycastTransformedAtomics(ray, Matrix.Identity, vertices, mixedTriangles, mixedBounds);
        Assert.NotNull(boundsHit);
        Assert.Equal(8f, boundsHit.Value, precision: 3);
    }

    [Fact]
    public void PickingMath_RaycastTransformedAtomics_HitsDecodedPs2MultiAtomicMeshWithStripRestarts()
    {
        static NativeDataPS2 MakePs2Data(List<Vertex4> vertices)
        {
            var nativePs2 = (NativeDataPS2)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPS2));
            var texCoords = new List<Vertex2>(vertices.Count);
            for (int i = 0; i < vertices.Count; i++)
                texCoords.Add(new Vertex2(0f, 0f));

            nativePs2.Batches =
            [
                new Batch
                {
                    Clusters =
                    [
                        new Cluster
                        {
                            VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_32 }
                        }.CreateDataCluster(vertices),
                        new Cluster
                        {
                            VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V2_32 }
                        }.CreateDataCluster(texCoords),
                    ]
                }
            ];
            return nativePs2;
        }

        // Atomic 0 contains two strips separated by consecutive 0x8000 ADC restart flags
        NativeDataPS2 atomic0 = MakePs2Data(
        [
            new Vertex4(-4f, -1f, 2f, 0),
            new Vertex4(-2f, -1f, 2f, 0),
            new Vertex4(-3f,  1f, 2f, 0),
            new Vertex4( 2f, -1f, 2f, 0x8000),
            new Vertex4( 4f, -1f, 2f, 0x8000),
            new Vertex4( 3f,  1f, 2f, 0),
        ]);

        // Atomic 1 follows Atomic 0 at local z = -2
        NativeDataPS2 atomic1 = MakePs2Data(
        [
            new Vertex4(-1f, -1f, -2f, 0),
            new Vertex4( 1f, -1f, -2f, 0),
            new Vertex4( 0f,  1f, -2f, 0),
        ]);

        var vertices = new List<Vector3>();
        var triangles = new List<PickingTriangle>();
        var atomicBounds = new List<RenderWareModelFile.AtomicBounds>();
        int offset = 0;

        int v0 = vertices.Count;
        int t0 = triangles.Count;
        RenderWareNativeDataDecoder.DecodePS2NativeGeometry(atomic0, Matrix.Identity, vertices, triangles, ref offset);
        atomicBounds.Add(RenderWareModelFile.ComputeAtomicBounds(vertices, v0, vertices.Count - v0, t0, triangles.Count - t0));

        int v1 = vertices.Count;
        int t1 = triangles.Count;
        RenderWareNativeDataDecoder.DecodePS2NativeGeometry(atomic1, Matrix.Identity, vertices, triangles, ref offset);
        atomicBounds.Add(RenderWareModelFile.ComputeAtomicBounds(vertices, v1, vertices.Count - v1, t1, triangles.Count - t1));

        // World transform translates by (0, 0, 10):
        // Atomic 0 second strip at local (3, 0, 2) -> world (3, 0, 12); ray from z = 20 hits at distance 8
        Matrix world = Matrix.Translation(0f, 0f, 10f);
        var rayStrip2 = new Ray(new Vector3(3f, 0f, 20f), new Vector3(0f, 0f, -1f));
        float? hitStrip2Bounds = PickingMath.RaycastTransformedAtomics(rayStrip2, world, vertices, triangles, atomicBounds);
        float? hitStrip2Flat = PickingMath.RaycastTransformedAtomics(rayStrip2, world, vertices, triangles, atomicBounds: null);
        Assert.NotNull(hitStrip2Bounds);
        Assert.NotNull(hitStrip2Flat);
        Assert.Equal(8f, hitStrip2Bounds.Value, precision: 3);
        Assert.Equal(8f, hitStrip2Flat.Value, precision: 3);

        // Atomic 1 at local (0, 0, -2) -> world (0, 0, 8); ray from z = 20 hits at distance 12
        var rayAtomic1 = new Ray(new Vector3(0f, 0f, 20f), new Vector3(0f, 0f, -1f));
        float? hitAtomic1Bounds = PickingMath.RaycastTransformedAtomics(rayAtomic1, world, vertices, triangles, atomicBounds);
        float? hitAtomic1Flat = PickingMath.RaycastTransformedAtomics(rayAtomic1, world, vertices, triangles, atomicBounds: null);
        Assert.NotNull(hitAtomic1Bounds);
        Assert.NotNull(hitAtomic1Flat);
        Assert.Equal(12f, hitAtomic1Bounds.Value, precision: 3);
        Assert.Equal(12f, hitAtomic1Flat.Value, precision: 3);
    }

    [Fact]
    public void EntityRenderAdapterHelpers_RaycastModelOrCubeAndPyramid_ApplyFallbackScaleAndPreserveMatrixOrder()
    {
        var sharpRenderer = CreateHeadlessSharpRenderer(farPlane: 200f, isDrawingUI: false);

        // Identity world at origin: default fallbackScale = 0.5f spans [-0.25, +0.25]
        Matrix identity = Matrix.Identity;
        BoundingBox cubeBoxHalf = EntityRenderAdapterHelpers.CreateEntityBoundingBox(sharpRenderer, 0, identity);
        BoundingBox cubeBoxFull = EntityRenderAdapterHelpers.CreateEntityBoundingBox(sharpRenderer, 0, identity, fallbackScale: 1f);
        BoundingBox pyramidBoxHalf = EntityRenderAdapterHelpers.CreateEntityBoundingBox(sharpRenderer, 0, identity, sharpRenderer.pyramidVertices, fallbackScale: 0.5f);
        BoundingBox pyramidBoxFull = EntityRenderAdapterHelpers.CreateEntityBoundingBox(sharpRenderer, 0, identity, sharpRenderer.pyramidVertices, fallbackScale: 1f);

        var centerRayZ = new Ray(new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));
        var outerCubeRay = new Ray(new Vector3(0.35f, 0f, 10f), new Vector3(0f, 0f, -1f));

        // Default 0.5f cube: front face at z = +0.25 (hit at 9.75), misses at x = 0.35
        float? cubeHalfHit = EntityRenderAdapterHelpers.RaycastModelOrCube(sharpRenderer, centerRayZ, 0, identity, ref cubeBoxHalf, shouldDraw: true);
        Assert.NotNull(cubeHalfHit);
        Assert.Equal(9.75f, cubeHalfHit.Value, precision: 3);
        Assert.Null(EntityRenderAdapterHelpers.RaycastModelOrCube(sharpRenderer, outerCubeRay, 0, identity, ref cubeBoxHalf, shouldDraw: true));

        // Explicit 1f cube: front face at z = +0.5 (hit at 9.5), hits at x = 0.35
        float? cubeFullHit = EntityRenderAdapterHelpers.RaycastModelOrCube(sharpRenderer, centerRayZ, 0, identity, ref cubeBoxFull, shouldDraw: true, fallbackScale: 1f);
        Assert.NotNull(cubeFullHit);
        Assert.Equal(9.5f, cubeFullHit.Value, precision: 3);
        Assert.NotNull(EntityRenderAdapterHelpers.RaycastModelOrCube(sharpRenderer, outerCubeRay, 0, identity, ref cubeBoxFull, shouldDraw: true, fallbackScale: 1f));

        // Pyramid side along +X at (y=0, z=0): 0.5f hits at x = -0.125 (dist 4.875), 1f hits at x = -0.25 (dist 4.75)
        var centerRayX = new Ray(new Vector3(-5f, 0f, 0f), Vector3.UnitX);
        float? pyramidHalfHit = EntityRenderAdapterHelpers.RaycastModelOrPyramid(sharpRenderer, centerRayX, 0, identity, ref pyramidBoxHalf, shouldDraw: true);
        float? pyramidFullHit = EntityRenderAdapterHelpers.RaycastModelOrPyramid(sharpRenderer, centerRayX, 0, identity, ref pyramidBoxFull, shouldDraw: true, fallbackScale: 1f);
        Assert.NotNull(pyramidHalfHit);
        Assert.NotNull(pyramidFullHit);
        Assert.Equal(4.875f, pyramidHalfHit.Value, precision: 3);
        Assert.Equal(4.75f, pyramidFullHit.Value, precision: 3);

        // Non-uniform scale + 90-degree yaw + translation: Matrix.Scaling(0.5f) * world
        // Local X scale 4 -> 0.5 * 4 = 2 (half-extent 1); local Z scale 2 -> 0.5 * 2 = 1 (half-extent 0.5).
        // Yaw +90 deg maps local X to -Z and local Z to +X.
        // Translated to (0, 0, 10): world Z spans [10 - 1, 10 + 1] = [9, 11], world X spans [-0.5, +0.5].
        Matrix transformedWorld =
            Matrix.Scaling(4f, 2f, 2f)
            * Matrix.RotationY(MathUtil.PiOverTwo)
            * Matrix.Translation(0f, 0f, 10f);
        BoundingBox transformedBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(sharpRenderer, 0, transformedWorld);

        // Ray along -Z from z = 20 hits front face at z = 11 -> distance 9
        var transformedHitRay = new Ray(new Vector3(0f, 0f, 20f), new Vector3(0f, 0f, -1f));
        float? transformedHit = EntityRenderAdapterHelpers.RaycastModelOrCube(sharpRenderer, transformedHitRay, 0, transformedWorld, ref transformedBox, shouldDraw: true);
        Assert.NotNull(transformedHit);
        Assert.Equal(9f, transformedHit.Value, precision: 3);

        // Ray at x = 0.75 misses because rotated local Z half-extent is 0.5 (not 1.0)
        var transformedMissRay = new Ray(new Vector3(0.75f, 0f, 20f), new Vector3(0f, 0f, -1f));
        Assert.Null(EntityRenderAdapterHelpers.RaycastModelOrCube(sharpRenderer, transformedMissRay, 0, transformedWorld, ref transformedBox, shouldDraw: true));
    }

    [Fact]
    public void ScenePickingService_StackedBackToFrontAdapters_PrunesOccludedAdaptersAcrossAllFourMethods()
    {
        var assetRenderer = new AssetRenderer();
        var sharpRenderer = CreateHeadlessSharpRenderer(farPlane: 200f, isDrawingUI: false, assets: assetRenderer);

        const int adapterCount = 16;
        var adapters = new InstrumentedClickableAsset[adapterCount];

        // Register back-to-front: index 0 is farthest (z in [34, 36]), index 15 is nearest (z in [4, 6])
        for (int i = 0; i < adapterCount; i++)
        {
            float minZ = 4f + (adapterCount - 1 - i) * 2f;
            adapters[i] = new InstrumentedClickableAsset
            {
                assetID = (uint)(100 + i),
                Bounds = new BoundingBox(new Vector3(-1f, -1f, minZ), new Vector3(1f, 1f, minZ + 1.5f)),
                HitDistance = minZ + 0.5f,
            };
            assetRenderer.AddRenderAdapter(adapters[i], adapters[i]);
        }

        var ray = new Ray(Vector3.Zero, Vector3.UnitZ);
        InstrumentedClickableAsset nearest = adapters[^1];

        Assert.Same(nearest, ScenePickingService.GetClickedAsset(assetRenderer, sharpRenderer, ray, selectionFilter: null));
        Assert.Equal(nearest.assetID, ScenePickingService.GetClickedAssetID(assetRenderer, sharpRenderer, ray, selectionFilter: null));
        Assert.True(ScenePickingService.TryGetClickedHost(assetRenderer, sharpRenderer, ray, selectionFilter: null, out uint hitId, out _, out _));
        Assert.Equal(nearest.assetID, hitId);
        Assert.Equal(new Vector3(0f, 0f, 4.5f), ScenePickingService.GetRayIntersectionPosition(assetRenderer, sharpRenderer, ray));

        Assert.Equal(4, nearest.IntersectionCallCount);
        for (int i = 0; i < adapterCount - 1; i++)
            Assert.Equal(0, adapters[i].IntersectionCallCount);
    }

    [Fact]
    public void ScenePickingService_EqualDistanceTieBreaking_PreservesRegistrationOrderAndKeepsInvalidBoundsUnpruned()
    {
        var assetRenderer = new AssetRenderer();
        var sharpRenderer = CreateHeadlessSharpRenderer(farPlane: 200f, isDrawingUI: false, assets: assetRenderer);

        // Registered first with a farther AABB entry (z=3) than second (z=1), but identical hit distance (5f)
        var firstRegistered = new InstrumentedClickableAsset
        {
            assetID = 1,
            Bounds = new BoundingBox(new Vector3(-1f, -1f, 3f), new Vector3(1f, 1f, 6f)),
            HitDistance = 5f,
        };
        var secondRegistered = new InstrumentedClickableAsset
        {
            assetID = 2,
            Bounds = new BoundingBox(new Vector3(-1f, -1f, 1f), new Vector3(1f, 1f, 6f)),
            HitDistance = 5f,
        };
        var thirdSameBox = new InstrumentedClickableAsset
        {
            assetID = 3,
            Bounds = new BoundingBox(new Vector3(-1f, -1f, 1f), new Vector3(1f, 1f, 6f)),
            HitDistance = 5f,
        };

        assetRenderer.AddRenderAdapter(firstRegistered, firstRegistered);
        assetRenderer.AddRenderAdapter(secondRegistered, secondRegistered);
        assetRenderer.AddRenderAdapter(thirdSameBox, thirdSameBox);

        var ray = new Ray(Vector3.Zero, Vector3.UnitZ);
        Assert.Same(firstRegistered, ScenePickingService.GetClickedAsset(assetRenderer, sharpRenderer, ray, selectionFilter: null));
        Assert.Equal(firstRegistered.assetID, ScenePickingService.GetClickedAssetID(assetRenderer, sharpRenderer, ray, selectionFilter: null));
        Assert.True(ScenePickingService.TryGetClickedHost(assetRenderer, sharpRenderer, ray, selectionFilter: null, out uint hitId, out _, out _));
        Assert.Equal(firstRegistered.assetID, hitId);

        // Invalid bounding box registered last must still remain unpruned and win if closer
        var invalidBoundsCloser = new InstrumentedClickableAsset
        {
            assetID = 4,
            Bounds = default,
            HitDistance = 0.5f,
        };
        assetRenderer.AddRenderAdapter(invalidBoundsCloser, invalidBoundsCloser);

        Assert.Same(invalidBoundsCloser, ScenePickingService.GetClickedAsset(assetRenderer, sharpRenderer, ray, selectionFilter: null));
        Assert.Equal(invalidBoundsCloser.assetID, ScenePickingService.GetClickedAssetID(assetRenderer, sharpRenderer, ray, selectionFilter: null));
        Assert.True(ScenePickingService.TryGetClickedHost(assetRenderer, sharpRenderer, ray, selectionFilter: null, out uint invalidHitId, out _, out _));
        Assert.Equal(invalidBoundsCloser.assetID, invalidHitId);
        Assert.Equal(new Vector3(0f, 0f, 0.5f), ScenePickingService.GetRayIntersectionPosition(assetRenderer, sharpRenderer, ray));
        Assert.Equal(4, invalidBoundsCloser.IntersectionCallCount);
    }

    [Fact]
    public void PickingMath_RaycastTransformedAtomics_BackToFrontAtomics_SkipsOccludedTrianglesAndMatchesListVsReadOnlyList()
    {
        const int atomicCount = 70; // > 64 to also exercise ArrayPool fallback
        var vertices = new List<Vector3>(atomicCount * 3);
        var triangles = new List<PickingTriangle>(atomicCount);
        var atomicBounds = new List<RenderWareModelFile.AtomicBounds>(atomicCount);

        // Register back-to-front along -Z: atomic 0 at z = -140, atomic 69 at z = -2
        for (int a = 0; a < atomicCount; a++)
        {
            float z = -2f * (atomicCount - a);
            int vStart = vertices.Count;
            vertices.Add(new Vector3(-1f, -1f, z));
            vertices.Add(new Vector3( 1f, -1f, z));
            vertices.Add(new Vector3( 0f,  1f, z));
            triangles.Add(new PickingTriangle(0, vStart, vStart + 1, vStart + 2));
            atomicBounds.Add(new RenderWareModelFile.AtomicBounds(
                new BoundingBox(new Vector3(-1f, -1f, z), new Vector3(1f, 1f, z)),
                a,
                1,
                true));
        }

        var countingTriangles = new CountingTriangleList(triangles.ToArray());
        IReadOnlyList<Vector3> readOnlyVertices = vertices.AsReadOnly();
        IReadOnlyList<RenderWareModelFile.AtomicBounds> readOnlyAtomics = atomicBounds.AsReadOnly();

        var ray = new Ray(new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));
        float? listHit = PickingMath.RaycastTransformedAtomics(ray, Matrix.Identity, vertices, triangles, atomicBounds);
        float? readOnlyHit = PickingMath.RaycastTransformedAtomics(ray, Matrix.Identity, readOnlyVertices, countingTriangles, readOnlyAtomics);
        float? flatListHit = PickingMath.RaycastTransformedAtomics(ray, Matrix.Identity, vertices, triangles, atomicBounds: null);
        float? flatReadOnlyHit = PickingMath.RaycastTransformedAtomics(ray, Matrix.Identity, readOnlyVertices, new CountingTriangleList(triangles.ToArray()), atomicBounds: null);

        Assert.NotNull(listHit);
        Assert.Equal(12f, listHit.Value, precision: 4);
        Assert.Equal(listHit, readOnlyHit);
        Assert.Equal(listHit, flatListHit);
        Assert.Equal(listHit, flatReadOnlyHit);

        // Only the nearest atomic (last index) should have its triangle accessed
        Assert.Equal(1, countingTriangles.GetAccessCount(atomicCount - 1));
        for (int i = 0; i < atomicCount - 1; i++)
            Assert.Equal(0, countingTriangles.GetAccessCount(i));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ScenePickingService_And_PickingMath_AllocateZeroBytesAfterWarmup()
    {
        var assetRenderer = new AssetRenderer();
        var sharpRenderer = CreateHeadlessSharpRenderer(farPlane: 200f, isDrawingUI: false, assets: assetRenderer);

        for (int i = 0; i < 32; i++)
        {
            float minZ = 4f + (31 - i) * 2f;
            var pickable = new InstrumentedClickableAsset
            {
                assetID = (uint)(200 + i),
                Bounds = new BoundingBox(new Vector3(-1f, -1f, minZ), new Vector3(1f, 1f, minZ + 1.5f)),
                HitDistance = minZ + 0.5f,
            };
            assetRenderer.AddRenderAdapter(pickable, pickable);
        }

        var sceneRay = new Ray(Vector3.Zero, Vector3.UnitZ);

        // Build 32-atomic (stackalloc) and 70-atomic (ArrayPool) meshes
        static (List<Vector3> Vertices, List<PickingTriangle> Triangles, List<RenderWareModelFile.AtomicBounds> Atomics) BuildMesh(int count)
        {
            var verts = new List<Vector3>(count * 3);
            var tris = new List<PickingTriangle>(count);
            var bounds = new List<RenderWareModelFile.AtomicBounds>(count);
            for (int a = 0; a < count; a++)
            {
                float z = -2f * (count - a);
                int v = verts.Count;
                verts.Add(new Vector3(-1f, -1f, z));
                verts.Add(new Vector3( 1f, -1f, z));
                verts.Add(new Vector3( 0f,  1f, z));
                tris.Add(new PickingTriangle(0, v, v + 1, v + 2));
                bounds.Add(new RenderWareModelFile.AtomicBounds(
                    new BoundingBox(new Vector3(-1f, -1f, z), new Vector3(1f, 1f, z)),
                    a,
                    1,
                    true));
            }
            return (verts, tris, bounds);
        }

        var mesh32 = BuildMesh(32);
        var mesh70 = BuildMesh(70);
        var meshRay = new Ray(new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));

        // Warm up JIT, thread-static scratch buffer, and ArrayPool
        _ = ScenePickingService.GetRayIntersectionPosition(assetRenderer, sharpRenderer, sceneRay);
        _ = ScenePickingService.GetClickedAsset(assetRenderer, sharpRenderer, sceneRay, null);
        _ = ScenePickingService.GetClickedAssetID(assetRenderer, sharpRenderer, sceneRay, null);
        _ = ScenePickingService.TryGetClickedHost(assetRenderer, sharpRenderer, sceneRay, null, out _, out _);
        _ = PickingMath.RaycastTransformedAtomics(meshRay, Matrix.Identity, mesh32.Vertices, mesh32.Triangles, mesh32.Atomics);
        _ = PickingMath.RaycastTransformedAtomics(meshRay, Matrix.Identity, mesh70.Vertices, mesh70.Triangles, mesh70.Atomics);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            _ = ScenePickingService.GetRayIntersectionPosition(assetRenderer, sharpRenderer, sceneRay);
            _ = ScenePickingService.GetClickedAsset(assetRenderer, sharpRenderer, sceneRay, null);
            _ = ScenePickingService.GetClickedAssetID(assetRenderer, sharpRenderer, sceneRay, null);
            _ = ScenePickingService.TryGetClickedHost(assetRenderer, sharpRenderer, sceneRay, null, out _, out _);
            _ = PickingMath.RaycastTransformedAtomics(meshRay, Matrix.Identity, mesh32.Vertices, mesh32.Triangles, mesh32.Atomics);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0, after - before);

        // Verify ArrayPool (> 64 atomics) also allocates 0 bytes when no concurrent Gen2 GC trims ArrayPool.Shared
        long poolAllocated = -1;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            _ = PickingMath.RaycastTransformedAtomics(meshRay, Matrix.Identity, mesh70.Vertices, mesh70.Triangles, mesh70.Atomics);
            int gen2Before = GC.CollectionCount(2);
            long poolBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++)
                _ = PickingMath.RaycastTransformedAtomics(meshRay, Matrix.Identity, mesh70.Vertices, mesh70.Triangles, mesh70.Atomics);
            long poolAfter = GC.GetAllocatedBytesForCurrentThread();
            if (GC.CollectionCount(2) == gen2Before)
            {
                poolAllocated = poolAfter - poolBefore;
                break;
            }
        }
        Assert.Equal(0, poolAllocated);
    }
}
