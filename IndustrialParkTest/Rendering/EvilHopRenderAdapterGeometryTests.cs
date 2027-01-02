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
using IndustrialPark.Rendering;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest.Rendering;

[CollectionDefinition("MovementPreviewTests", DisableParallelization = true)]
public class MovementPreviewTestsCollection;

[Collection("MovementPreviewTests")]
public class EvilHopRenderAdapterGeometryTests
{
    private sealed class StubModelAdapter(
        uint assetId,
        Matrix transformMatrix,
        RenderWareModelFile modelFile = null) : IModelResourceAdapter
    {
        public uint AssetID { get; } = assetId;
        public object TargetAsset => null;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix { get; } = transformMatrix;

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => modelFile;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
    }

    private static T CreateStub<T>() where T : class =>
        (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static SharpRenderer CreateHeadlessRenderer(
        AssetVisibilityState visibility = null,
        SceneStateService sceneState = null,
        BoundingFrustum? frustum = null,
        Vector3? cameraPosition = null)
    {
        var renderer = CreateStub<SharpRenderer>();

        var widgetRenderer = new WidgetMeshRenderer();
        var cube = WidgetShapes.Box();
        widgetRenderer.CubeVertices = cube.Vertices;
        widgetRenderer.CubeTriangles = cube.Triangles;

        var cylinder = WidgetShapes.Cylinder();
        widgetRenderer.CylinderVertices = cylinder.Vertices;
        widgetRenderer.CylinderTriangles = cylinder.Triangles;

        var pyramid = WidgetShapes.Pyramid();
        widgetRenderer.PyramidVertices = pyramid.Vertices;
        widgetRenderer.PyramidTriangles = pyramid.Triangles;

        var sphere = WidgetShapes.Sphere(0.5f, 32, 16);
        widgetRenderer.SphereVertices = sphere.Vertices;
        widgetRenderer.SphereTriangles = sphere.Triangles;

        widgetRenderer.PlaneVertices =
        [
            new Vector3(0f, 0f, 0f),
            new Vector3(0f, -1f, 0f),
            new Vector3(1f, 0f, 0f),
            new Vector3(1f, -1f, 0f)
        ];
        widgetRenderer.PlaneTriangles =
        [
            new Triangle(0, 0, 1, 2),
            new Triangle(0, 3, 2, 1)
        ];

        SetField(renderer, "_widgetRenderer", widgetRenderer);
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.Visibility), visibility ?? new AssetVisibilityState());
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.SceneState), sceneState ?? new SceneStateService());
        renderer.Assets = new AssetRenderer { PauseMatrixRecalculation = true };
        renderer.frustum = frustum ?? new BoundingFrustum(Matrix.OrthoLH(200f, 200f, -200f, 200f));
        renderer.Camera = new SharpCamera();
        renderer.Camera.SetPosition(cameraPosition ?? Vector3.Zero);
        return renderer;
    }

    private static void SetField(object target, string fieldName, object value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(target, value);
    }

    private static void SetAutoPropertyBackingField(object target, string propertyName, object value) =>
        SetField(target, $"<{propertyName}>k__BackingField", value);

    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.Incredibles, Platform platform = Platform.GameCube)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: true,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    // 1. EvilHopDtrkRenderAdapter UV seam splitting

    [Fact]
    public void EvilHopDtrkRenderAdapter_BuildGeometry_DuplicatesSharedVerticesWhenUVsDifferAcrossAllCorners()
    {
        var sourceVertices = new List<System.Numerics.Vector3>
        {
            new(0f, 0f, 0f),
            new(1f, 0f, 0f),
            new(0f, 1f, 0f),
            new(1f, 1f, 0f)
        };

        var sourceTriangles = new List<DashTrackAsset.Triangle>
        {
            new()
            {
                VertexA = 0, VertexB = 1, VertexC = 2,
                U = new System.Numerics.Vector3(0.0f, 0.5f, 0.0f),
                V = new System.Numerics.Vector3(0.0f, 0.0f, 0.5f)
            },
            // Shares vertex 1 (different U), vertex 2 (different V), and vertex 0 (different U & V)
            new()
            {
                VertexA = 1, VertexB = 2, VertexC = 0,
                U = new System.Numerics.Vector3(1.0f, 0.0f, 0.25f),
                V = new System.Numerics.Vector3(0.0f, 1.0f, 0.75f)
            }
        };

        var (vertices, triangles, bbox) = EvilHopDtrkRenderAdapter.BuildGeometry(sourceVertices, sourceTriangles);

        Assert.Equal(7, vertices.Count); // 4 original + 3 seam splits
        Assert.Equal(2, triangles.Count);

        Assert.Equal(0, triangles[0].MaterialIndex);
        Assert.Equal(0, triangles[0].Vertex1);
        Assert.Equal(1, triangles[0].Vertex2);
        Assert.Equal(2, triangles[0].Vertex3);

        Assert.Equal(0, triangles[1].MaterialIndex);
        Assert.Equal(4, triangles[1].Vertex1);
        Assert.Equal(5, triangles[1].Vertex2);
        Assert.Equal(6, triangles[1].Vertex3);

        Assert.Equal(new Vector2(1.0f, 0.0f), vertices[4].TextureCoordinate);
        Assert.Equal((Vector3)vertices[1].Position, (Vector3)vertices[4].Position);
        Assert.Equal(255, vertices[4].Color.A);

        Assert.Equal(new Vector2(0.0f, 1.0f), vertices[5].TextureCoordinate);
        Assert.Equal((Vector3)vertices[2].Position, (Vector3)vertices[5].Position);
        Assert.Equal(255, vertices[5].Color.A);

        Assert.Equal(new Vector2(0.25f, 0.75f), vertices[6].TextureCoordinate);
        Assert.Equal((Vector3)vertices[0].Position, (Vector3)vertices[6].Position);
        Assert.Equal(255, vertices[6].Color.A);

        Assert.Equal(new Vector3(0f, 0f, 0f), bbox.Minimum);
        Assert.Equal(new Vector3(1f, 1f, 0f), bbox.Maximum);
    }

    [Fact]
    public void EvilHopDtrkRenderAdapter_BuildGeometry_ReusesSharedVerticesWhenUVsMatch_AndSkipsOutOfBoundsTriangles()
    {
        var sourceVertices = new List<System.Numerics.Vector3>
        {
            new(0f, 0f, 0f),
            new(1f, 0f, 0f),
            new(0f, 1f, 0f),
            new(1f, 1f, 0f)
        };

        var sourceTriangles = new List<DashTrackAsset.Triangle>
        {
            new()
            {
                VertexA = 0, VertexB = 1, VertexC = 2,
                U = new System.Numerics.Vector3(0f, 1f, 0f),
                V = new System.Numerics.Vector3(0f, 0f, 1f)
            },
            new()
            {
                VertexA = 1, VertexB = 3, VertexC = 2,
                U = new System.Numerics.Vector3(1f, 1f, 0f),
                V = new System.Numerics.Vector3(0f, 1f, 1f)
            },
            // Triggers a seam split at index 4
            new()
            {
                VertexA = 0, VertexB = 1, VertexC = 2,
                U = new System.Numerics.Vector3(0.5f, 1f, 0f),
                V = new System.Numerics.Vector3(0.5f, 0f, 1f)
            },
            // Out-of-bounds against initialVertexCount (4), even though verticesCT.Count is now 5
            new()
            {
                VertexA = 0, VertexB = 1, VertexC = 4,
                U = new System.Numerics.Vector3(0f, 1f, 0f),
                V = new System.Numerics.Vector3(0f, 0f, 1f)
            }
        };

        var (vertices, triangles, _) = EvilHopDtrkRenderAdapter.BuildGeometry(sourceVertices, sourceTriangles);

        Assert.Equal(5, vertices.Count); // 4 original + 1 seam split on vertex 0
        Assert.Equal(3, triangles.Count); // 4th triangle skipped
        Assert.Equal(0, triangles[1].MaterialIndex);
        Assert.Equal(1, triangles[1].Vertex1);
        Assert.Equal(3, triangles[1].Vertex2);
        Assert.Equal(2, triangles[1].Vertex3);
        Assert.Equal(0, triangles[2].MaterialIndex);
        Assert.Equal(4, triangles[2].Vertex1);
    }

    [Fact]
    public void EvilHopDtrkRenderAdapter_BuildGeometry_AndRaycastPicking_Preserve32BitIndicesPast65535()
    {
        const int sourceVertexCount = ushort.MaxValue + 1; // 65,536 (valid ushort indices 0..65,535)
        var sourceVertices = new List<System.Numerics.Vector3>(sourceVertexCount);
        // Place vertices 0, 1, 2 near the origin so wrapped indices (0, 1, 2) would be at a completely different location
        sourceVertices.Add(new System.Numerics.Vector3(0f, 0f, 0f));
        sourceVertices.Add(new System.Numerics.Vector3(1f, 0f, 0f));
        sourceVertices.Add(new System.Numerics.Vector3(0f, 1f, 0f));
        for (int i = 3; i < sourceVertexCount - 3; i++)
            sourceVertices.Add(new System.Numerics.Vector3(0f, 0f, 0f));

        // High-index triangle vertices placed far from the origin at X in [100, 104], Y in [200, 204], Z = 10
        const ushort highA = ushort.MaxValue - 2; // 65,533
        const ushort highB = ushort.MaxValue - 1; // 65,534
        const ushort highC = ushort.MaxValue;     // 65,535
        sourceVertices.Add(new System.Numerics.Vector3(100f, 200f, 10f));
        sourceVertices.Add(new System.Numerics.Vector3(104f, 200f, 10f));
        sourceVertices.Add(new System.Numerics.Vector3(100f, 204f, 10f));

        var sourceTriangles = new List<DashTrackAsset.Triangle>
        {
            // Prime highA, highB, highC with degenerate zero-area triangles so only the split triangle can be hit by a ray
            new() { VertexA = highA, VertexB = highA, VertexC = highA, U = System.Numerics.Vector3.Zero, V = System.Numerics.Vector3.Zero },
            new() { VertexA = highB, VertexB = highB, VertexC = highB, U = System.Numerics.Vector3.Zero, V = System.Numerics.Vector3.Zero },
            new() { VertexA = highC, VertexB = highC, VertexC = highC, U = System.Numerics.Vector3.Zero, V = System.Numerics.Vector3.Zero },
            // Split all 3 corners -> indices 65,536, 65,537, 65,538 (all strictly > 65,535)
            new()
            {
                VertexA = highA, VertexB = highB, VertexC = highC,
                U = new System.Numerics.Vector3(0.25f, 0.75f, 0.25f),
                V = new System.Numerics.Vector3(0.25f, 0.25f, 0.75f)
            }
        };

        var (vertices, triangles, bbox) = EvilHopDtrkRenderAdapter.BuildGeometry(sourceVertices, sourceTriangles);

        Assert.Equal(sourceVertexCount + 3, vertices.Count); // 65,539
        Assert.Equal(4, triangles.Count);

        Assert.Equal(new PickingTriangle(0, 65536, 65537, 65538), triangles[3]);
        Assert.Equal(new Vector3(100f, 200f, 10f), (Vector3)vertices[65536].Position);
        Assert.Equal(new Vector3(104f, 200f, 10f), (Vector3)vertices[65537].Position);
        Assert.Equal(new Vector3(100f, 204f, 10f), (Vector3)vertices[65538].Position);
        Assert.Equal(new Vector2(0.25f, 0.25f), vertices[65536].TextureCoordinate);
        Assert.Equal(new Vector2(0.75f, 0.25f), vertices[65537].TextureCoordinate);
        Assert.Equal(new Vector2(0.25f, 0.75f), vertices[65538].TextureCoordinate);
        Assert.Equal(new Vector3(104f, 204f, 10f), bbox.Maximum);

        // Verify EvilHopDtrkRenderAdapter builds and raycast-picks the split triangle above index 65,535
        var renderer = CreateHeadlessRenderer();
        using var registry = new GpuResourceRegistry();
        var dtrk = new DashTrackAsset
        {
            Id = new AssetId(0x91000057u),
            Name = "DTRK_32BIT_SEAM_SPLIT"
        };
        foreach (var v in sourceVertices)
            dtrk.Vertices.Add(v);
        foreach (var t in sourceTriangles)
            dtrk.Triangles.Add(t);

        var host = AssetHost.FromEvilHop(dtrk, GameVersion.Incredibles, Platform.GameCube);
        var adapter = new EvilHopDtrkRenderAdapter(host, dtrk, registry);
        adapter.CalculateTransformation(null);

        Assert.Equal(sourceVertexCount + 3, adapter.BuiltVertices.Count);
        Assert.Equal(4, adapter.BuiltTriangles.Count);
        Assert.Equal(new PickingTriangle(0, 65536, 65537, 65538), adapter.BuiltTriangles[3]);

        // Ray aimed at the split triangle at (101, 201, 10) hits via adapter.GetIntersectionPosition
        float? splitHit = adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(101f, 201f, 0f), Vector3.UnitZ));
        Assert.NotNull(splitHit);
        Assert.Equal(10f, splitHit.Value, precision: 4);

        // Ray aimed at the origin triangle (0, 1, 2) must miss (confirming indices did not wrap modulo 65,536)
        float? wrappedOriginHit = adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(0.25f, 0.25f, -5f), Vector3.UnitZ));
        Assert.Null(wrappedOriginHit);
    }

    // 2. EvilHopPointerDynaRenderAdapter & model-less EvilHopPlayerEntityRenderAdapter pyramid bounds & picking

    [Fact]
    public void EvilHopPointerDynaRenderAdapter_UsesPyramidGeometryForBoundsAndPicking()
    {
        var renderer = CreateHeadlessRenderer();

        var pointer = new PointerDynamicAsset
        {
            Id = new AssetId(0x91000001u),
            Name = "TEST_EVIL_POINTER",
            Position = System.Numerics.Vector3.Zero,
            Yaw = 0f,
            Pitch = 0f,
            Roll = 0f
        };
        var host = AssetHost.FromEvilHop(pointer, GameVersion.BFBB, Platform.GameCube);
        var adapter = new EvilHopPointerDynaRenderAdapter(host, pointer);
        adapter.CalculateTransformation(renderer);

        // Pyramid base is at Z=-0.5 and apex is at (0, 0, +0.5).
        // A ray along +X at (Y=0.4, Z=0.4) hits a unit cube but misses the pyramid.
        var cubeOnlyCornerRay = new Ray(new Vector3(-5f, 0.4f, 0.4f), Vector3.UnitX);
        // A ray along +X through (Y=0, Z=0) hits the pyramid side at X=-0.25 (distance 4.75), vs cube at X=-0.5 (4.5).
        var centerRay = new Ray(new Vector3(-5f, 0f, 0f), Vector3.UnitX);

        Assert.Null(adapter.GetIntersectionPosition(renderer, cubeOnlyCornerRay));
        float? hit = adapter.GetIntersectionPosition(renderer, centerRay);
        Assert.NotNull(hit);
        Assert.Equal(4.75f, hit.Value, precision: 4);

        // Under 45-degree yaw, pyramid max Z is 0.5*cos(45deg) ~= 0.3536, whereas cube max Z is 0.5*sqrt(2) ~= 0.7071.
        pointer.Yaw = 45f;
        adapter.CalculateTransformation(renderer);
        BoundingBox expectedPyramidBox = RenderGeometryMath.CreateBoundingBox(renderer.pyramidVertices, adapter.World);
        Assert.Equal(expectedPyramidBox.Minimum.X, adapter.GetBoundingBox().Minimum.X, precision: 4);
        Assert.Equal(expectedPyramidBox.Minimum.Y, adapter.GetBoundingBox().Minimum.Y, precision: 4);
        Assert.Equal(expectedPyramidBox.Minimum.Z, adapter.GetBoundingBox().Minimum.Z, precision: 4);
        Assert.Equal(expectedPyramidBox.Maximum.X, adapter.GetBoundingBox().Maximum.X, precision: 4);
        Assert.Equal(expectedPyramidBox.Maximum.Y, adapter.GetBoundingBox().Maximum.Y, precision: 4);
        Assert.Equal(expectedPyramidBox.Maximum.Z, adapter.GetBoundingBox().Maximum.Z, precision: 4);
        Assert.True(adapter.GetBoundingBox().Maximum.Z < 0.4f);
    }

    [Fact]
    public void EvilHopPlayerEntityRenderAdapter_WithoutModel_UsesPyramidGeometryForBoundsAndPicking()
    {
        var renderer = CreateHeadlessRenderer();

        var player = new PlayerAsset
        {
            Id = new AssetId(0x91000002u),
            Name = "TEST_EVIL_PLAYER",
            Position = System.Numerics.Vector3.Zero,
            Scale = System.Numerics.Vector3.One,
            Angle = System.Numerics.Vector3.Zero
        };
        var host = AssetHost.FromEvilHop(player, GameVersion.BFBB, Platform.GameCube);
        var adapter = new EvilHopPlayerEntityRenderAdapter(host, player);
        adapter.CalculateTransformation(renderer);

        var cubeOnlyCornerRay = new Ray(new Vector3(-5f, 0.4f, 0.4f), Vector3.UnitX);
        var centerRay = new Ray(new Vector3(-5f, 0f, 0f), Vector3.UnitX);

        Assert.Null(adapter.GetIntersectionPosition(renderer, cubeOnlyCornerRay));
        float? hit = adapter.GetIntersectionPosition(renderer, centerRay);
        Assert.NotNull(hit);
        Assert.Equal(4.75f, hit.Value, precision: 4);

        player.Angle = new System.Numerics.Vector3(MathUtil.DegreesToRadians(45f), 0f, 0f);
        adapter.CalculateTransformation(renderer);
        BoundingBox expectedPyramidBox = RenderGeometryMath.CreateBoundingBox(renderer.pyramidVertices, adapter.World);
        Assert.Equal(expectedPyramidBox.Maximum.Z, adapter.GetBoundingBox().Maximum.Z, precision: 4);
        Assert.True(adapter.GetBoundingBox().Maximum.Z < 0.4f);
    }

    // 3. EvilHopTriggerEntityRenderAdapter rotated sphere & VSphere triggers

    [Theory]
    [InlineData(TriggerAsset.Shape.Sphere)]
    [InlineData(TriggerAsset.Shape.VSphere)]
    public void EvilHopTriggerEntityRenderAdapter_RotatedSphereAndVSphere_AlignWorldBoundsDistanceAndPicking(TriggerAsset.Shape shape)
    {
        var renderer = CreateHeadlessRenderer();

        var pivot = new Vector3(1f, 2f, 3f);
        var unrotatedCenter = new Vector3(6f, 2f, 3f); // offset (+5, 0, 0) from pivot
        const float radius = 1.5f;
        const float yaw = MathUtil.PiOverTwo;

        var trigger = new TriggerAsset
        {
            Id = new AssetId(0x91000003u),
            Name = $"TEST_ROTATED_{shape}",
            Kind = shape,
            Position = new System.Numerics.Vector3(pivot.X, pivot.Y, pivot.Z),
            Angle = new System.Numerics.Vector3(yaw, 0f, 0f),
            Scale = System.Numerics.Vector3.One,
            TriggerPosition0 = new System.Numerics.Vector3(unrotatedCenter.X, unrotatedCenter.Y, unrotatedCenter.Z),
            TriggerPosition1 = new System.Numerics.Vector3(radius, 0f, 0f)
        };
        var host = AssetHost.FromEvilHop(trigger, GameVersion.BFBB, Platform.GameCube);
        var adapter = new EvilHopTriggerEntityRenderAdapter(host, trigger);
        adapter.CalculateTransformation(renderer);

        Vector3 expectedCenter = Vector3.TransformCoordinate(
            unrotatedCenter - pivot,
            Matrix.RotationYawPitchRoll(yaw, 0f, 0f)) + pivot;

        // Sanity check that rotation moved the sphere well away from unrotatedCenter
        Assert.True(Vector3.Distance(expectedCenter, unrotatedCenter) > 4f);

        // World translation, bounding box, and distance all share expectedCenter
        Assert.Equal(expectedCenter.X, adapter.World.TranslationVector.X, precision: 4);
        Assert.Equal(expectedCenter.Y, adapter.World.TranslationVector.Y, precision: 4);
        Assert.Equal(expectedCenter.Z, adapter.World.TranslationVector.Z, precision: 4);

        BoundingBox expectedBox = BoundingBox.FromSphere(new BoundingSphere(expectedCenter, radius));
        BoundingBox actualBox = adapter.GetBoundingBox();
        Assert.Equal(expectedBox.Minimum.X, actualBox.Minimum.X, precision: 4);
        Assert.Equal(expectedBox.Minimum.Y, actualBox.Minimum.Y, precision: 4);
        Assert.Equal(expectedBox.Minimum.Z, actualBox.Minimum.Z, precision: 4);
        Assert.Equal(expectedBox.Maximum.X, actualBox.Maximum.X, precision: 4);
        Assert.Equal(expectedBox.Maximum.Y, actualBox.Maximum.Y, precision: 4);
        Assert.Equal(expectedBox.Maximum.Z, actualBox.Maximum.Z, precision: 4);

        float distance = adapter.GetDistanceFrom(expectedCenter + new Vector3(0f, 10f, 0f));
        Assert.Equal(10f - radius, distance, precision: 4);

        // Ray aimed at unrotated TriggerPosition0 misses
        var unrotatedRay = new Ray(unrotatedCenter + new Vector3(0f, 0f, -10f), Vector3.UnitZ);
        Assert.Null(adapter.GetIntersectionPosition(renderer, unrotatedRay));

        // Ray aimed at rotated center hits near (10 - radius) = 8.5
        var rotatedRay = new Ray(expectedCenter + new Vector3(0f, 0f, -10f), Vector3.UnitZ);
        float? hit = adapter.GetIntersectionPosition(renderer, rotatedRay);
        Assert.NotNull(hit);
        Assert.InRange(hit.Value, 10f - radius - 0.1f, 10f - radius + 0.1f);
    }

    private static (AssetHost Host, EvilHopTriggerEntityRenderAdapter Adapter, Ray HitRay) CreateTriggerAdapterForCulling(
        TriggerAsset.Shape shape,
        Vector3 center,
        float extent = 2f,
        uint modelId = 0x910000A0u)
    {
        var trigger = new TriggerAsset
        {
            Id = new AssetId(0x91000090u + (uint)shape),
            Name = $"TEST_CULL_{shape}",
            Kind = shape,
            Position = new System.Numerics.Vector3(center.X, center.Y, center.Z),
            Angle = System.Numerics.Vector3.Zero,
            Scale = System.Numerics.Vector3.One,
            TriggerPosition0 = shape == TriggerAsset.Shape.Box
                ? new System.Numerics.Vector3(center.X - extent, center.Y - extent, center.Z - extent)
                : new System.Numerics.Vector3(center.X, center.Y, center.Z),
            TriggerPosition1 = shape == TriggerAsset.Shape.Box
                ? new System.Numerics.Vector3(center.X + extent, center.Y + extent, center.Z + extent)
                : new System.Numerics.Vector3(extent, extent, 0f)
        };
        trigger.Physical.ModelId = new AssetId(modelId);

        var host = AssetHost.FromEvilHop(trigger, GameVersion.BFBB, Platform.GameCube);
        var adapter = new EvilHopTriggerEntityRenderAdapter(host, trigger);
        var hitRay = new Ray(center + new Vector3(0f, 0f, -(extent + 10f)), Vector3.UnitZ);
        return (host, adapter, hitRay);
    }

    [Theory]
    [InlineData(TriggerAsset.Shape.Box)]
    [InlineData(TriggerAsset.Shape.Sphere)]
    [InlineData(TriggerAsset.Shape.VSphere)]
    [InlineData(TriggerAsset.Shape.Cylinder)]
    public void EvilHopTriggerEntityRenderAdapter_ShouldDrawAndRaycast_CullOutOfFrustumDuringMovementPreview(TriggerAsset.Shape shape)
    {
        // Frustum covers [-20, 20] on X/Y/Z; place trigger well outside at X = 500
        var frustum = new BoundingFrustum(Matrix.OrthoLH(40f, 40f, -20f, 20f));
        var renderer = CreateHeadlessRenderer(frustum: frustum, cameraPosition: Vector3.Zero);
        var (host, adapter, hitRay) = CreateTriggerAdapterForCulling(shape, new Vector3(500f, 0f, 0f));
        adapter.CalculateTransformation(renderer);

        bool previousMovementPreview = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            EntityRenderAdapterHelpers.MovementPreview = true;

            Assert.False(adapter.ShouldDraw(renderer));
            Assert.Null(adapter.GetIntersectionPosition(renderer, hitRay));
            Assert.Null(adapter.GetIntersectionPositionAfterBoxCheck(renderer, hitRay));

            // Selected trigger bypasses frustum culling and stays pickable
            host.IsSelected = true;
            Assert.True(adapter.ShouldDraw(renderer));
            Assert.NotNull(adapter.GetIntersectionPosition(renderer, hitRay));
            Assert.NotNull(adapter.GetIntersectionPositionAfterBoxCheck(renderer, hitRay));
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previousMovementPreview;
        }
    }

    [Theory]
    [InlineData(TriggerAsset.Shape.Box)]
    [InlineData(TriggerAsset.Shape.Sphere)]
    [InlineData(TriggerAsset.Shape.VSphere)]
    [InlineData(TriggerAsset.Shape.Cylinder)]
    public void EvilHopTriggerEntityRenderAdapter_ShouldDrawAndRaycast_UseDefaultLodDistanceAndIgnoreModelLodOverrides(TriggerAsset.Shape shape)
    {
        const uint modelId = 0x910000A5u;
        var sceneState = new SceneStateService { RenderBasedOnLodt = true };
        sceneState.SetLodMaxDistance(modelId, 1f);
        sceneState.SetLodMaxDistance(0u, 1f);

        var frustum = new BoundingFrustum(Matrix.OrthoLH(400f, 400f, -400f, 400f));
        var renderer = CreateHeadlessRenderer(sceneState: sceneState, frustum: frustum, cameraPosition: new Vector3(0f, 0f, -100f));
        var (host, adapter, hitRay) = CreateTriggerAdapterForCulling(shape, Vector3.Zero, extent: 2f, modelId: modelId);
        adapter.CalculateTransformation(renderer);

        // Distance (~100) exceeds the 1.0 model LOD override, but is well within SharpRenderer.DefaultLODTDistance
        Assert.True(adapter.ShouldDraw(renderer));
        Assert.NotNull(adapter.GetIntersectionPosition(renderer, hitRay));
        Assert.NotNull(adapter.GetIntersectionPositionAfterBoxCheck(renderer, hitRay));

        // Beyond SharpRenderer.DefaultLODTDistance -> culled and raycasts gated
        renderer.Camera.SetPosition(new Vector3(0f, 0f, -(SharpRenderer.DefaultLODTDistance + 100f)));
        Assert.False(adapter.ShouldDraw(renderer));
        Assert.Null(adapter.GetIntersectionPosition(renderer, hitRay));
        Assert.Null(adapter.GetIntersectionPositionAfterBoxCheck(renderer, hitRay));

        // Selection bypasses LOD culling
        host.IsSelected = true;
        Assert.True(adapter.ShouldDraw(renderer));
        Assert.NotNull(adapter.GetIntersectionPosition(renderer, hitRay));
        Assert.NotNull(adapter.GetIntersectionPositionAfterBoxCheck(renderer, hitRay));
    }

    [Theory]
    [InlineData(TriggerAsset.Shape.Sphere)]
    [InlineData(TriggerAsset.Shape.VSphere)]
    public void EvilHopTriggerEntityRenderAdapter_SphereAndVSphere_UseBoundingSphereInsteadOfBoundingBoxForFrustumCulling(TriggerAsset.Shape shape)
    {
        // Perspective frustum (90 deg FOV, z in [1, 100]) has right plane x = z (outward normal (1, 0, -1) / sqrt(2)).
        // Sphere at (25, 0, 10) with radius 10 has distance (25 - 10) / sqrt(2) ~= 10.61 > 10 outside the right plane,
        // while its AABB [15..35, -10..10, 0..20] has corner (15, 0, 20) strictly inside the frustum (x < z).
        var frustum = new BoundingFrustum(Matrix.PerspectiveFovLH(MathUtil.PiOverTwo, 1f, 1f, 100f));
        var renderer = CreateHeadlessRenderer(frustum: frustum, cameraPosition: Vector3.Zero);
        var (_, adapter, hitRay) = CreateTriggerAdapterForCulling(shape, new Vector3(25f, 0f, 10f), extent: 10f);
        adapter.CalculateTransformation(renderer);

        BoundingBox box = adapter.GetBoundingBox();
        Assert.True(renderer.frustum.Intersects(ref box));
        Assert.False(adapter.ShouldDraw(renderer));
        Assert.Null(adapter.GetIntersectionPosition(renderer, hitRay));
        Assert.Null(adapter.GetIntersectionPositionAfterBoxCheck(renderer, hitRay));

        // Moving the sphere into the frustum enables both drawing and raycast picking
        var (_, visibleAdapter, visibleHitRay) = CreateTriggerAdapterForCulling(shape, new Vector3(0f, 0f, 10f), extent: 2f);
        visibleAdapter.CalculateTransformation(renderer);
        Assert.True(visibleAdapter.ShouldDraw(renderer));
        Assert.NotNull(visibleAdapter.GetIntersectionPosition(renderer, visibleHitRay));
        Assert.NotNull(visibleAdapter.GetIntersectionPositionAfterBoxCheck(renderer, visibleHitRay));
    }

    [Theory]
    [InlineData(TriggerAsset.Shape.Box)]
    [InlineData(TriggerAsset.Shape.Sphere)]
    [InlineData(TriggerAsset.Shape.VSphere)]
    [InlineData(TriggerAsset.Shape.Cylinder)]
    public void EvilHopTriggerEntityRenderAdapter_ShouldDrawAndRaycast_HonorInvisibleHiddenAndSelectedStates(TriggerAsset.Shape shape)
    {
        var visibility = new AssetVisibilityState();
        var renderer = CreateHeadlessRenderer(visibility: visibility);
        var (host, adapter, hitRay) = CreateTriggerAdapterForCulling(shape, Vector3.Zero);
        adapter.CalculateTransformation(renderer);

        Assert.True(adapter.ShouldDraw(renderer));

        // Invisible trigger stays culled and unpickable unless selected
        host.IsInvisible = true;
        Assert.False(adapter.ShouldDraw(renderer));
        Assert.Null(adapter.GetIntersectionPosition(renderer, hitRay));
        Assert.Null(adapter.GetIntersectionPositionAfterBoxCheck(renderer, hitRay));

        host.IsSelected = true;
        Assert.True(adapter.ShouldDraw(renderer));
        Assert.NotNull(adapter.GetIntersectionPosition(renderer, hitRay));
        Assert.NotNull(adapter.GetIntersectionPositionAfterBoxCheck(renderer, hitRay));
        host.IsSelected = false;
        host.IsInvisible = false;

        // Hidden trigger type stays culled and unpickable unless selected
        visibility.SetHidden(host.AssetKind, true);
        Assert.False(adapter.ShouldDraw(renderer));
        Assert.Null(adapter.GetIntersectionPosition(renderer, hitRay));
        Assert.Null(adapter.GetIntersectionPositionAfterBoxCheck(renderer, hitRay));

        host.IsSelected = true;
        Assert.True(adapter.ShouldDraw(renderer));
        Assert.NotNull(adapter.GetIntersectionPosition(renderer, hitRay));
        Assert.NotNull(adapter.GetIntersectionPositionAfterBoxCheck(renderer, hitRay));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void EvilHopTriggerEntityRenderAdapter_ShouldDrawPivotCube_ExcludesSelectionMaskPass(
        bool isSelected,
        bool isDrawingSelectionMask,
        bool expected)
    {
        Assert.Equal(expected, EvilHopTriggerEntityRenderAdapter.ShouldDrawPivotCube(isSelected, isDrawingSelectionMask));
    }

    // 4. EvilHopUiEntityRenderAdapter 2D UI guard

    [Fact]
    public void EvilHopUiEntityRenderAdapter_NonModelUi_IgnoresModelTransformAndModelBounds()
    {
        var renderer = CreateHeadlessRenderer();

        const uint modelId = 0x91000010u;
        var modelFile = CreateStub<RenderWareModelFile>();
        modelFile.vertexListG =
        [
            new Vector3(-100f, -100f, -100f),
            new Vector3(100f, 100f, 100f)
        ];
        var modelAdapter = new StubModelAdapter(
            modelId,
            Matrix.Scaling(10f, 10f, 10f) * Matrix.Translation(50f, 50f, 50f),
            modelFile);
        renderer.Assets.AddModelAdapter(modelAdapter);

        // Case A: Textured UIAsset (!IsModelUi because TextureId != 0) with a resolved ModelId
        var texturedUi = new UIAsset
        {
            Id = new AssetId(0x91000011u),
            Name = "TEXTURED_UI",
            TextureId = new AssetId(0x91000012u),
            Width = 20,
            Height = 10,
            Position = new System.Numerics.Vector3(5f, 8f, 0f),
            Scale = new System.Numerics.Vector3(3f, 3f, 3f)
        };
        texturedUi.Physical.ModelId = new AssetId(modelId);
        var texturedHost = AssetHost.FromEvilHop(texturedUi, GameVersion.BFBB, Platform.GameCube);
        var texturedAdapter = new EvilHopUiEntityRenderAdapter(texturedHost, texturedUi);

        // Case B: UIFontAsset (!IsModelUi always) with a resolved ModelId
        var uiFont = new UIFontAsset
        {
            Id = new AssetId(0x91000013u),
            Name = "TEXT_UIFT",
            TextureId = new AssetId(0u),
            Width = 20,
            Height = 10,
            Position = new System.Numerics.Vector3(5f, 8f, 0f),
            Scale = new System.Numerics.Vector3(3f, 3f, 3f)
        };
        uiFont.Physical.ModelId = new AssetId(modelId);
        var uiFontHost = AssetHost.FromEvilHop(uiFont, GameVersion.BFBB, Platform.GameCube);
        var uiFontAdapter = new EvilHopUiEntityRenderAdapter(uiFontHost, uiFont);

        Matrix expectedWorld = Matrix.Scaling(20f, 10f, 1f) * Matrix.Translation(5f, -8f, 0f);
        var expectedMin = new Vector3(5f, -18f, 0f);
        var expectedMax = new Vector3(25f, -8f, 0f);

        foreach (var adapter in new[] { texturedAdapter, uiFontAdapter })
        {
            adapter.CalculateTransformation(renderer);

            Assert.Equal(expectedWorld, adapter.World);
            BoundingBox bbox = adapter.GetBoundingBox();
            Assert.Equal(expectedMin, bbox.Minimum);
            Assert.Equal(expectedMax, bbox.Maximum);

            // Plane center at (15, -13, 0) is hit at distance 5
            float? planeHit = adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(15f, -13f, -5f), Vector3.UnitZ));
            Assert.NotNull(planeHit);
            Assert.Equal(5f, planeHit.Value, precision: 4);

            // Model-only area outside the plane misses
            Assert.Null(adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(50f, 50f, -5f), Vector3.UnitZ)));
        }
    }

    // 5. Malformed mesh index guards (NGMS, GRSM, RenderGeometryMath)

    [Fact]
    public void EvilHopNgmsRenderAdapter_SkipsOutOfBoundsTrianglesWithoutThrowing()
    {
        var renderer = CreateHeadlessRenderer();

        var ngms = new NavigationMeshAsset
        {
            Id = new AssetId(0x91000020u),
            Name = "MALFORMED_NGMS"
        };
        var subMesh = new NavigationMeshAsset.SubMesh();
        subMesh.Vertices.Add(new System.Numerics.Vector3(0f, 0f, 0f));
        subMesh.Vertices.Add(new System.Numerics.Vector3(2f, 0f, 0f));
        subMesh.Vertices.Add(new System.Numerics.Vector3(0f, 2f, 0f));
        subMesh.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 99 }); // invalid C
        subMesh.Triangles.Add(new NavigationMeshAsset.Triangle { A = 5, B = 1, C = 2 });  // invalid A
        subMesh.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 3, C = 2 });  // invalid B
        subMesh.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 2 });  // valid
        ngms.SubMeshes.Add(subMesh);

        var host = AssetHost.FromEvilHop(ngms, GameVersion.Incredibles, Platform.GameCube);
        var adapter = new EvilHopNgmsRenderAdapter(host, ngms);

        adapter.CalculateTransformation(renderer);

        float? hit = adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(0.5f, 0.5f, -5f), Vector3.UnitZ));
        Assert.NotNull(hit);
        Assert.Equal(5f, hit.Value, precision: 4);
    }

    [Fact]
    public void EvilHopGrsmRenderAdapter_SkipsOutOfBoundsFaceIndicesWithoutThrowing()
    {
        var renderer = CreateHeadlessRenderer();

        var grsm = new GrassMeshAsset
        {
            Id = new AssetId(0x91000021u),
            Name = "MALFORMED_GRSM"
        };
        grsm.Vertices.Add(new GrassMeshAsset.Vertex { Position = new System.Numerics.Vector3(0f, 0f, 0f) });
        grsm.Vertices.Add(new GrassMeshAsset.Vertex { Position = new System.Numerics.Vector3(2f, 0f, 0f) });
        grsm.Vertices.Add(new GrassMeshAsset.Vertex { Position = new System.Numerics.Vector3(0f, 2f, 0f) });
        grsm.Faces.Add(new GrassMeshAsset.Face { VertexA = 9, VertexB = 1, VertexC = 2 }); // invalid A
        grsm.Faces.Add(new GrassMeshAsset.Face { VertexA = 0, VertexB = 9, VertexC = 2 }); // invalid B
        grsm.Faces.Add(new GrassMeshAsset.Face { VertexA = 0, VertexB = 1, VertexC = 9 }); // invalid C
        grsm.Faces.Add(new GrassMeshAsset.Face { VertexA = 0, VertexB = 1, VertexC = 2 }); // valid

        var host = AssetHost.FromEvilHop(grsm, GameVersion.Incredibles, Platform.GameCube);
        var adapter = new EvilHopGrsmRenderAdapter(host, grsm);

        adapter.CalculateTransformation(renderer);

        float? hit = adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(0.5f, 0.5f, -5f), Vector3.UnitZ));
        Assert.NotNull(hit);
        Assert.Equal(5f, hit.Value, precision: 4);
    }

    [Fact]
    public void RenderGeometryMath_TriangleIntersection_SkipsOutOfBoundsTrianglesWithoutThrowing()
    {
        var vertices = new List<Vector3>
        {
            new(0f, 0f, 0f),
            new(2f, 0f, 0f),
            new(0f, 2f, 0f)
        };

        var malformedOnly = new List<Triangle>
        {
            new(0, 3, 1, 2),
            new(0, 0, 4, 2),
            new(0, 0, 1, 5)
        };

        var ray = new Ray(new Vector3(0.5f, 0.5f, -5f), Vector3.UnitZ);

        Assert.Null(RenderGeometryMath.TriangleIntersection(ray, malformedOnly, vertices, Matrix.Identity));

        var mixed = new List<Triangle>(malformedOnly)
        {
            new(0, 0, 1, 2)
        };
        float? hit = RenderGeometryMath.TriangleIntersection(ray, mixed, vertices, Matrix.Identity);
        Assert.NotNull(hit);
        Assert.Equal(5f, hit.Value, precision: 4);
    }

    // 6. EvilHopSfxRenderAdapter.GetDistanceFrom & EvilHopPickupEntityRenderAdapter.LocalWorld

    [Fact]
    public void EvilHopSfxRenderAdapter_GetDistanceFrom_UsesResolvedAttachedEntityPosition()
    {
        Archive archive = CreateHeadlessArchive(GameVersion.Incredibles, Platform.GameCube);

        var attachTarget = new SimpleObjectAsset
        {
            Id = new AssetId(0x91000030u),
            Name = "SFX_ATTACH_TARGET",
            Position = new System.Numerics.Vector3(100f, 0f, 0f)
        };
        var attachTargetHost = AssetHost.FromEvilHop(attachTarget, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(attachTargetHost, 0);

        var sfx = new SoundFXAsset
        {
            Id = new AssetId(0x91000031u),
            Name = "ATTACHED_SFX_DIST",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(attachTargetHost.AssetID),
            Position = System.Numerics.Vector3.Zero, // stale unattached coordinate
            InnerRadius = 2f,
            OuterRadius = 10f
        };
        var sfxHost = AssetHost.FromEvilHop(sfx, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(sfxHost, 0);

        try
        {
            var adapter = new EvilHopSfxRenderAdapter(sfxHost, sfx);
            adapter.CalculateTransformation(null);

            // Camera at (110, 0, 0) is 10 units from attached target (100, 0, 0), minus innerRadius 2 => 8.
            float distance = adapter.GetDistanceFrom(new Vector3(110f, 0f, 0f));
            Assert.Equal(8f, distance, precision: 4);
        }
        finally
        {
            archive.RemoveAsset(sfxHost.AssetID);
            archive.RemoveAsset(attachTargetHost.AssetID);
        }
    }

    [Fact]
    public void EvilHopSfxRenderAdapter_SelectedNonPositional_DoesNotDrawOrPickAtOrigin()
    {
        var renderer = CreateHeadlessRenderer();

        var sfx = new SoundFXAsset
        {
            Id = new AssetId(0x91000032u),
            Name = "NON_POSITIONAL_SFX",
            Positional = false,
            Position = System.Numerics.Vector3.Zero,
            InnerRadius = 2f,
            OuterRadius = 10f
        };
        var host = AssetHost.FromEvilHop(sfx, GameVersion.Incredibles, Platform.GameCube);
        host.IsSelected = true;

        var adapter = new EvilHopSfxRenderAdapter(host, sfx);
        adapter.CalculateTransformation(renderer);

        Assert.False(adapter.ShouldDraw(renderer));
        Assert.Null(adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(0f, 0f, -5f), Vector3.UnitZ)));
        Assert.Null(adapter.GetIntersectionPosition(renderer, new Ray(Vector3.Zero, Vector3.UnitZ)));

        // Positional SFX still honors selection override even when invisible
        sfx.Positional = true;
        host.IsInvisible = true;
        adapter.CalculateTransformation(renderer);

        Assert.True(adapter.ShouldDraw(renderer));
        float? hit = adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(0f, 0f, -5f), Vector3.UnitZ));
        Assert.NotNull(hit);
        Assert.InRange(hit.Value, 2.95f, 3.05f);
    }

    [Fact]
    public void EvilHopPickupEntityRenderAdapter_LocalWorld_IncludesModelTransformMatrixDuringMovementPreview()
    {
        bool previousPreview = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            var renderer = CreateHeadlessRenderer();

            const uint modelId = 0x91000040u;
            const uint pickupHash = 0x91000041u;
            Matrix modelTransform = Matrix.Scaling(2f, 3f, 4f);
            renderer.Assets.AddModelAdapter(new StubModelAdapter(modelId, modelTransform));
            renderer.SceneState.SetPickEntry(pickupHash, modelId);

            var pickup = new PickupAsset
            {
                Id = new AssetId(0x91000042u),
                Name = "PREVIEW_PICKUP",
                PickupHash = pickupHash,
                Position = new System.Numerics.Vector3(4f, 5f, 6f),
                Scale = new System.Numerics.Vector3(1.5f, 1.5f, 1.5f),
                Angle = new System.Numerics.Vector3(0.25f, 0.5f, 0.75f)
            };
            var host = AssetHost.FromEvilHop(pickup, GameVersion.BFBB, Platform.GameCube);
            var adapter = new EvilHopPickupEntityRenderAdapter(host, pickup);
            adapter.CalculateTransformation(renderer);

            EntityRenderAdapterHelpers.MovementPreview = true;
            adapter.UpdateMovementPreview(1.0); // localFrameCounter becomes 0 -> RotationY(0) == Identity

            // At frame 0, LocalWorld with MovementPreview must match CalculateTransformation's world (including modelTransform)
            Assert.Equal(adapter.World, adapter.LocalWorld(renderer));

            // After advancing 30 frames (RotationY(pi/2)), LocalWorld must still include modelTransform on the left
            adapter.UpdateMovementPreview(30.0);
            Matrix expectedRotated = modelTransform
                * Matrix.RotationY(30f * MathUtil.Pi / 60f)
                * Matrix.Scaling(1.5f, 1.5f, 1.5f)
                * Matrix.RotationYawPitchRoll(0.25f, 0.5f, 0.75f)
                * Matrix.Translation(4f, 5f, 6f);
            Assert.Equal(expectedRotated, adapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previousPreview;
        }
    }

    // 7. EvilHopNgmsRenderAdapter, EvilHopGrsmRenderAdapter, EvilHopWireRenderAdapter buffer pre-sizing & dirty-checks

    private sealed class TrackingFakeBuffer(int handleSeed) : SharpDX.Direct3D11.Buffer(new IntPtr(handleSeed))
    {
        public int DisposeCount { get; private set; }

        protected override void Dispose(bool disposing)
        {
            DisposeCount++;
            GC.SuppressFinalize(this);
        }
    }

    private static (SharpMesh Mesh, TrackingFakeBuffer VertexBuffer) CreateTrackedFakeMesh(int handleSeed)
    {
        var mesh = CreateStub<SharpMesh>();
        var vb = new TrackingFakeBuffer(handleSeed);
        SetField(mesh, "VertexBuffer", vb);
        return (mesh, vb);
    }

    [Fact]
    public void EvilHopNgmsRenderAdapter_MultiSubMeshEquivalence_DirtyCheckInvalidation_AndEmptyRelease()
    {
        var renderer = CreateHeadlessRenderer();
        using var registry = new GpuResourceRegistry();

        const uint assetId = 0x91000050u;
        var ngms = new NavigationMeshAsset
        {
            Id = new AssetId(assetId),
            Name = "NGMS_DIRTY_TEST"
        };

        var sub0 = new NavigationMeshAsset.SubMesh();
        sub0.Vertices.Add(new System.Numerics.Vector3(0f, 0f, 0f));
        sub0.Vertices.Add(new System.Numerics.Vector3(2f, 0f, 0f));
        sub0.Vertices.Add(new System.Numerics.Vector3(0f, 2f, 0f));
        sub0.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 2 });
        sub0.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 5 }); // out-of-range

        var sub1 = new NavigationMeshAsset.SubMesh();
        sub1.Vertices.Add(new System.Numerics.Vector3(10f, 0f, 1f));
        sub1.Vertices.Add(new System.Numerics.Vector3(12f, 0f, 1f));
        sub1.Vertices.Add(new System.Numerics.Vector3(10f, 2f, 1f));
        sub1.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 2 });

        ngms.SubMeshes.Add(sub0);
        ngms.SubMeshes.Add(null); // null submesh entry must be skipped safely
        ngms.SubMeshes.Add(sub1);

        var host = AssetHost.FromEvilHop(ngms, GameVersion.Incredibles, Platform.GameCube);
        var adapter = new EvilHopNgmsRenderAdapter(host, ngms, registry);

        adapter.CalculateTransformation(renderer);
        Assert.Equal(1, adapter.BuildCount);
        Assert.Equal(6, adapter.BuiltVertices.Length);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, adapter.BuiltIndices.ToArray());
        Assert.Equal(new BoundingBox(new Vector3(0f, 0f, 0f), new Vector3(12f, 2f, 1f)), adapter.GetBoundingBox());

        // Picking hits second submesh triangle at Z=1 from Z=-5 => distance 6
        float? hit = adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(10.5f, 0.5f, -5f), Vector3.UnitZ));
        Assert.NotNull(hit);
        Assert.Equal(6f, hit.Value, precision: 4);

        // Repeated unchanged call skips rebuild
        adapter.CalculateTransformation(renderer);
        Assert.Equal(1, adapter.BuildCount);

        // Mutating a vertex invalidates signature and updates bounds
        sub1.Vertices[1] = new System.Numerics.Vector3(20f, 0f, 1f);
        adapter.CalculateTransformation(renderer);
        Assert.Equal(2, adapter.BuildCount);
        Assert.Equal(20f, adapter.GetBoundingBox().Maximum.X, precision: 4);

        // Mutating a triangle invalidates signature
        sub0.Triangles.Add(new NavigationMeshAsset.Triangle { A = 2, B = 1, C = 0 });
        adapter.CalculateTransformation(renderer);
        Assert.Equal(3, adapter.BuildCount);
        Assert.Equal(9, adapter.BuiltIndices.Length);

        // ReleaseGpuResources clears cached signature and releases tracked mesh
        var (fakeMesh, fakeVb) = CreateTrackedFakeMesh(701);
        registry.SetMesh(assetId, fakeMesh);
        adapter.TrackCurrentMeshIfUnset(registry);
        adapter.ReleaseGpuResources();
        Assert.Equal(1, fakeVb.DisposeCount);
        Assert.Null(registry.GetMesh(assetId));

        adapter.CalculateTransformation(renderer);
        Assert.Equal(4, adapter.BuildCount);

        // RebuildGpuResources forces a fresh build even when geometry is unchanged
        adapter.RebuildGpuResources(renderer);
        Assert.Equal(5, adapter.BuildCount);

        // Transitioning from headless (device == null) to non-null device does not skip rebuild
        var rendererWithStubDevice = CreateHeadlessRenderer();
        rendererWithStubDevice.device = CreateStub<SharpDevice>();
        Assert.Throws<NullReferenceException>(() => adapter.CalculateTransformation(rendererWithStubDevice));
        Assert.Equal(6, adapter.BuildCount);

        // Clearing SubMeshes resets geometry/bounds and releases owned GPU mesh
        var (fakeMesh2, fakeVb2) = CreateTrackedFakeMesh(702);
        registry.SetMesh(assetId, fakeMesh2);
        adapter.TrackCurrentMeshIfUnset(registry);
        ngms.SubMeshes.Clear();
        adapter.CalculateTransformation(renderer);
        Assert.Equal(7, adapter.BuildCount);
        Assert.Equal(0, adapter.BuiltVertices.Length);
        Assert.Equal(0, adapter.BuiltIndices.Length);
        Assert.Equal(new BoundingBox(), adapter.GetBoundingBox());
        Assert.Equal(1, fakeVb2.DisposeCount);
        Assert.Null(registry.GetMesh(assetId));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void EvilHopNgmsRenderAdapter_MultiSubMesh_SteadyStateAllocatesZeroBytes()
    {
        var renderer = CreateHeadlessRenderer();
        using var registry = new GpuResourceRegistry();

        const uint assetId = 0x91000050u;
        var ngms = new NavigationMeshAsset
        {
            Id = new AssetId(assetId),
            Name = "NGMS_DIRTY_ALLOC_TEST"
        };

        var sub0 = new NavigationMeshAsset.SubMesh();
        sub0.Vertices.Add(new System.Numerics.Vector3(0f, 0f, 0f));
        sub0.Vertices.Add(new System.Numerics.Vector3(2f, 0f, 0f));
        sub0.Vertices.Add(new System.Numerics.Vector3(0f, 2f, 0f));
        sub0.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 2 });
        sub0.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 5 });

        var sub1 = new NavigationMeshAsset.SubMesh();
        sub1.Vertices.Add(new System.Numerics.Vector3(10f, 0f, 1f));
        sub1.Vertices.Add(new System.Numerics.Vector3(12f, 0f, 1f));
        sub1.Vertices.Add(new System.Numerics.Vector3(10f, 2f, 1f));
        sub1.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 2 });

        ngms.SubMeshes.Add(sub0);
        ngms.SubMeshes.Add(null);
        ngms.SubMeshes.Add(sub1);

        var host = AssetHost.FromEvilHop(ngms, GameVersion.Incredibles, Platform.GameCube);
        var adapter = new EvilHopNgmsRenderAdapter(host, ngms, registry);

        adapter.CalculateTransformation(renderer);
        Assert.Equal(1, adapter.BuildCount);

        AllocationAssert.ZeroBytes(() => adapter.CalculateTransformation(renderer));
        Assert.Equal(1, adapter.BuildCount);
    }

    [Fact]
    public void EvilHopNgmsRenderAdapter_MixTriangleIndices_DistinguishesFullWidthIndicesAbove1024And4096()
    {
        // Previously, 10-bit packing ((uint)a | ((uint)b << 10) | ((uint)c << 20)) collided for (1024, 0, 0) vs (0, 1, 0)
        var h1024A = EvilHopGeometryHasher.Create();
        EvilHopNgmsRenderAdapter.MixTriangleIndices(ref h1024A, 1024, 0, 0);

        var h1024B = EvilHopGeometryHasher.Create();
        EvilHopNgmsRenderAdapter.MixTriangleIndices(ref h1024B, 0, 1, 0);

        Assert.NotEqual((h1024A.Hash1, h1024A.Hash2), (h1024B.Hash1, h1024B.Hash2));

        // Previously, 10-bit packing truncated bit 12 of C under (uint)c << 20, colliding C = 4096 vs C = 0
        var h4096A = EvilHopGeometryHasher.Create();
        EvilHopNgmsRenderAdapter.MixTriangleIndices(ref h4096A, 0, 1, 4096);

        var h4096B = EvilHopGeometryHasher.Create();
        EvilHopNgmsRenderAdapter.MixTriangleIndices(ref h4096B, 0, 1, 0);

        Assert.NotEqual((h4096A.Hash1, h4096A.Hash2), (h4096B.Hash1, h4096B.Hash2));
    }

    [Fact]
    public void EvilHopNgmsRenderAdapter_LargeSubMesh_DetectsTriangleChangesAbove1024And4096Vertices_AndInvalidatesOnGpuLifecycle()
    {
        var renderer = CreateHeadlessRenderer();
        using var registry = new GpuResourceRegistry();

        // Navigation mesh with >= 1,024 vertices across submeshes (built indices >= 1,024)
        const uint assetId1024 = 0x91000054u;
        var ngms1024 = new NavigationMeshAsset
        {
            Id = new AssetId(assetId1024),
            Name = "NGMS_LARGE_1024"
        };
        var sub1024Lead = new NavigationMeshAsset.SubMesh();
        for (int i = 0; i < 1024; i++)
            sub1024Lead.Vertices.Add(new System.Numerics.Vector3(i, 0f, 0f));
        var sub1024Tail = new NavigationMeshAsset.SubMesh();
        for (int i = 0; i < 4; i++)
            sub1024Tail.Vertices.Add(new System.Numerics.Vector3(1024 + i, 1f, 0f));
        sub1024Tail.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 2 });
        ngms1024.SubMeshes.Add(sub1024Lead);
        ngms1024.SubMeshes.Add(sub1024Tail);

        var host1024 = AssetHost.FromEvilHop(ngms1024, GameVersion.Incredibles, Platform.GameCube);
        var adapter1024 = new EvilHopNgmsRenderAdapter(host1024, ngms1024, registry);

        adapter1024.CalculateTransformation(renderer);
        Assert.Equal(1, adapter1024.BuildCount);
        Assert.Equal(1028, adapter1024.BuiltVertices.Length);
        Assert.Equal(new[] { 1024, 1025, 1026 }, adapter1024.BuiltIndices.ToArray());

        adapter1024.CalculateTransformation(renderer);
        Assert.Equal(1, adapter1024.BuildCount);

        sub1024Tail.Triangles[0] = new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 3 };
        adapter1024.CalculateTransformation(renderer);
        Assert.Equal(2, adapter1024.BuildCount);
        Assert.Equal(new[] { 1024, 1025, 1027 }, adapter1024.BuiltIndices.ToArray());

        adapter1024.CalculateTransformation(renderer);
        Assert.Equal(2, adapter1024.BuildCount);

        // Navigation mesh with >= 4,096 vertices across submeshes (built indices >= 4,096)
        const uint assetId4096 = 0x91000055u;
        var ngms4096 = new NavigationMeshAsset
        {
            Id = new AssetId(assetId4096),
            Name = "NGMS_LARGE_4096"
        };
        var sub4096Lead = new NavigationMeshAsset.SubMesh();
        for (int i = 0; i < 4096; i++)
            sub4096Lead.Vertices.Add(new System.Numerics.Vector3(i, 0f, 0f));
        var sub4096Tail = new NavigationMeshAsset.SubMesh();
        for (int i = 0; i < 4; i++)
            sub4096Tail.Vertices.Add(new System.Numerics.Vector3(4096 + i, 1f, 0f));
        sub4096Tail.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 2 });
        ngms4096.SubMeshes.Add(sub4096Lead);
        ngms4096.SubMeshes.Add(sub4096Tail);

        var host4096 = AssetHost.FromEvilHop(ngms4096, GameVersion.Incredibles, Platform.GameCube);
        var adapter4096 = new EvilHopNgmsRenderAdapter(host4096, ngms4096, registry);

        adapter4096.CalculateTransformation(renderer);
        Assert.Equal(1, adapter4096.BuildCount);
        Assert.Equal(4100, adapter4096.BuiltVertices.Length);
        Assert.Equal(new[] { 4096, 4097, 4098 }, adapter4096.BuiltIndices.ToArray());

        adapter4096.CalculateTransformation(renderer);
        Assert.Equal(1, adapter4096.BuildCount);

        sub4096Tail.Triangles[0] = new NavigationMeshAsset.Triangle { A = 1, B = 2, C = 3 };
        adapter4096.CalculateTransformation(renderer);
        Assert.Equal(2, adapter4096.BuildCount);
        Assert.Equal(new[] { 4097, 4098, 4099 }, adapter4096.BuiltIndices.ToArray());

        adapter4096.CalculateTransformation(renderer);
        Assert.Equal(2, adapter4096.BuildCount);

        // ReleaseGpuResources invalidates cache and disposes owned GPU mesh
        var (fakeMesh, fakeVb) = CreateTrackedFakeMesh(706);
        registry.SetMesh(assetId4096, fakeMesh);
        adapter4096.TrackCurrentMeshIfUnset(registry);
        adapter4096.ReleaseGpuResources();
        Assert.Equal(1, fakeVb.DisposeCount);
        Assert.Null(registry.GetMesh(assetId4096));

        adapter4096.CalculateTransformation(renderer);
        Assert.Equal(3, adapter4096.BuildCount);

        // RebuildGpuResources invalidates cache and forces rebuild on unchanged geometry
        adapter4096.RebuildGpuResources(renderer);
        Assert.Equal(4, adapter4096.BuildCount);

        adapter4096.CalculateTransformation(renderer);
        Assert.Equal(4, adapter4096.BuildCount);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void EvilHopNgmsRenderAdapter_LargeSubMesh_SteadyStateAllocatesZeroBytes()
    {
        var renderer = CreateHeadlessRenderer();
        using var registry = new GpuResourceRegistry();

        const uint assetId1024 = 0x91000054u;
        var ngms1024 = new NavigationMeshAsset { Id = new AssetId(assetId1024), Name = "NGMS_LARGE_1024_ALLOC" };
        var sub1024Lead = new NavigationMeshAsset.SubMesh();
        for (int i = 0; i < 1024; i++)
            sub1024Lead.Vertices.Add(new System.Numerics.Vector3(i, 0f, 0f));
        var sub1024Tail = new NavigationMeshAsset.SubMesh();
        for (int i = 0; i < 4; i++)
            sub1024Tail.Vertices.Add(new System.Numerics.Vector3(1024 + i, 1f, 0f));
        sub1024Tail.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 2 });
        ngms1024.SubMeshes.Add(sub1024Lead);
        ngms1024.SubMeshes.Add(sub1024Tail);

        var adapter1024 = new EvilHopNgmsRenderAdapter(AssetHost.FromEvilHop(ngms1024, GameVersion.Incredibles, Platform.GameCube), ngms1024, registry);
        adapter1024.CalculateTransformation(renderer);
        AllocationAssert.ZeroBytes(() => adapter1024.CalculateTransformation(renderer));
        Assert.Equal(1, adapter1024.BuildCount);

        sub1024Tail.Triangles[0] = new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 3 };
        adapter1024.CalculateTransformation(renderer);
        AllocationAssert.ZeroBytes(() => adapter1024.CalculateTransformation(renderer));
        Assert.Equal(2, adapter1024.BuildCount);

        const uint assetId4096 = 0x91000055u;
        var ngms4096 = new NavigationMeshAsset { Id = new AssetId(assetId4096), Name = "NGMS_LARGE_4096_ALLOC" };
        var sub4096Lead = new NavigationMeshAsset.SubMesh();
        for (int i = 0; i < 4096; i++)
            sub4096Lead.Vertices.Add(new System.Numerics.Vector3(i, 0f, 0f));
        var sub4096Tail = new NavigationMeshAsset.SubMesh();
        for (int i = 0; i < 4; i++)
            sub4096Tail.Vertices.Add(new System.Numerics.Vector3(4096 + i, 1f, 0f));
        sub4096Tail.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 2 });
        ngms4096.SubMeshes.Add(sub4096Lead);
        ngms4096.SubMeshes.Add(sub4096Tail);

        var adapter4096 = new EvilHopNgmsRenderAdapter(AssetHost.FromEvilHop(ngms4096, GameVersion.Incredibles, Platform.GameCube), ngms4096, registry);
        adapter4096.CalculateTransformation(renderer);
        AllocationAssert.ZeroBytes(() => adapter4096.CalculateTransformation(renderer));
        Assert.Equal(1, adapter4096.BuildCount);

        sub4096Tail.Triangles[0] = new NavigationMeshAsset.Triangle { A = 1, B = 2, C = 3 };
        adapter4096.CalculateTransformation(renderer);
        AllocationAssert.ZeroBytes(() => adapter4096.CalculateTransformation(renderer));
        Assert.Equal(2, adapter4096.BuildCount);

        adapter4096.RebuildGpuResources(renderer);
        AllocationAssert.ZeroBytes(() => adapter4096.CalculateTransformation(renderer));
        Assert.Equal(3, adapter4096.BuildCount);
    }

    [Fact]
    public void EvilHopGrsmRenderAdapter_Equivalence_DirtyCheckInvalidation_AndEmptyRelease()
    {
        var renderer = CreateHeadlessRenderer();
        using var registry = new GpuResourceRegistry();

        const uint assetId = 0x91000051u;
        var grsm = new GrassMeshAsset
        {
            Id = new AssetId(assetId),
            Name = "GRSM_DIRTY_TEST"
        };
        grsm.Vertices.Add(new GrassMeshAsset.Vertex { Position = new System.Numerics.Vector3(0f, 0f, 0f), Color = new(255, 0, 0, 255) });
        grsm.Vertices.Add(new GrassMeshAsset.Vertex { Position = new System.Numerics.Vector3(4f, 0f, 0f), Color = new(0, 255, 0, 255) });
        grsm.Vertices.Add(new GrassMeshAsset.Vertex { Position = new System.Numerics.Vector3(0f, 4f, 0f), Color = new(0, 0, 255, 255) });
        grsm.Faces.Add(new GrassMeshAsset.Face { VertexA = 0, VertexB = 1, VertexC = 2 });
        grsm.Faces.Add(new GrassMeshAsset.Face { VertexA = 0, VertexB = 1, VertexC = 99 }); // out-of-range

        var host = AssetHost.FromEvilHop(grsm, GameVersion.Incredibles, Platform.GameCube);
        var adapter = new EvilHopGrsmRenderAdapter(host, grsm, registry);

        adapter.CalculateTransformation(renderer);
        Assert.Equal(1, adapter.BuildCount);
        Assert.Equal(3, adapter.BuiltVertices.Count);
        Assert.Single(adapter.BuiltTriangles);
        Assert.Equal(new BoundingBox(new Vector3(0f, 0f, 0f), new Vector3(4f, 4f, 0f)), adapter.GetBoundingBox());

        float? hit = adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(1f, 1f, -5f), Vector3.UnitZ));
        Assert.NotNull(hit);
        Assert.Equal(5f, hit.Value, precision: 4);

        // Repeated unchanged call skips rebuild
        adapter.CalculateTransformation(renderer);
        Assert.Equal(1, adapter.BuildCount);

        // Mutating vertex position invalidates signature
        grsm.Vertices[1] = new GrassMeshAsset.Vertex { Position = new System.Numerics.Vector3(8f, 0f, 0f), Color = new(0, 255, 0, 255) };
        adapter.CalculateTransformation(renderer);
        Assert.Equal(2, adapter.BuildCount);
        Assert.Equal(8f, adapter.GetBoundingBox().Maximum.X, precision: 4);

        // Mutating vertex color invalidates signature
        grsm.Vertices[1] = new GrassMeshAsset.Vertex { Position = new System.Numerics.Vector3(8f, 0f, 0f), Color = new(128, 128, 128, 255) };
        adapter.CalculateTransformation(renderer);
        Assert.Equal(3, adapter.BuildCount);

        // Mutating faces invalidates signature
        grsm.Faces.Add(new GrassMeshAsset.Face { VertexA = 2, VertexB = 1, VertexC = 0 });
        adapter.CalculateTransformation(renderer);
        Assert.Equal(4, adapter.BuildCount);
        Assert.Equal(2, adapter.BuiltTriangles.Count);

        // ReleaseGpuResources clears cached signature and releases tracked mesh
        var (fakeMesh, fakeVb) = CreateTrackedFakeMesh(703);
        registry.SetMesh(assetId, fakeMesh);
        adapter.TrackCurrentMeshIfUnset(registry);
        adapter.ReleaseGpuResources();
        Assert.Equal(1, fakeVb.DisposeCount);
        Assert.Null(registry.GetMesh(assetId));

        adapter.CalculateTransformation(renderer);
        Assert.Equal(5, adapter.BuildCount);

        // RebuildGpuResources forces a fresh build
        adapter.RebuildGpuResources(renderer);
        Assert.Equal(6, adapter.BuildCount);

        // Transitioning from headless (device == null) to non-null device does not skip rebuild
        var rendererWithStubDevice = CreateHeadlessRenderer();
        rendererWithStubDevice.device = CreateStub<SharpDevice>();
        Assert.Throws<NullReferenceException>(() => adapter.CalculateTransformation(rendererWithStubDevice));
        Assert.Equal(7, adapter.BuildCount);

        // Emptying faces releases owned GPU mesh
        var (fakeMesh2, fakeVb2) = CreateTrackedFakeMesh(704);
        registry.SetMesh(assetId, fakeMesh2);
        adapter.TrackCurrentMeshIfUnset(registry);
        grsm.Faces.Clear();
        adapter.CalculateTransformation(renderer);
        Assert.Equal(8, adapter.BuildCount);
        Assert.Empty(adapter.BuiltTriangles);
        Assert.Equal(1, fakeVb2.DisposeCount);
        Assert.Null(registry.GetMesh(assetId));

        // Emptying vertices resets bounding box
        grsm.Vertices.Clear();
        adapter.CalculateTransformation(renderer);
        Assert.Equal(9, adapter.BuildCount);
        Assert.Empty(adapter.BuiltVertices);
        Assert.Equal(new BoundingBox(), adapter.GetBoundingBox());
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void EvilHopGrsmRenderAdapter_SteadyStateAllocatesZeroBytes()
    {
        var renderer = CreateHeadlessRenderer();
        using var registry = new GpuResourceRegistry();

        const uint assetId = 0x91000051u;
        var grsm = new GrassMeshAsset { Id = new AssetId(assetId), Name = "GRSM_DIRTY_ALLOC_TEST" };
        grsm.Vertices.Add(new GrassMeshAsset.Vertex { Position = new System.Numerics.Vector3(0f, 0f, 0f), Color = new(255, 0, 0, 255) });
        grsm.Vertices.Add(new GrassMeshAsset.Vertex { Position = new System.Numerics.Vector3(4f, 0f, 0f), Color = new(0, 255, 0, 255) });
        grsm.Vertices.Add(new GrassMeshAsset.Vertex { Position = new System.Numerics.Vector3(0f, 4f, 0f), Color = new(0, 0, 255, 255) });
        grsm.Faces.Add(new GrassMeshAsset.Face { VertexA = 0, VertexB = 1, VertexC = 2 });
        grsm.Faces.Add(new GrassMeshAsset.Face { VertexA = 0, VertexB = 1, VertexC = 99 });

        var adapter = new EvilHopGrsmRenderAdapter(AssetHost.FromEvilHop(grsm, GameVersion.Incredibles, Platform.GameCube), grsm, registry);
        adapter.CalculateTransformation(renderer);
        Assert.Equal(1, adapter.BuildCount);

        AllocationAssert.ZeroBytes(() => adapter.CalculateTransformation(renderer));
        Assert.Equal(1, adapter.BuildCount);
    }

    [Fact]
    public void EvilHopDtrkRenderAdapter_Equivalence_DirtyCheckInvalidation_AndEmptyRelease()
    {
        var renderer = CreateHeadlessRenderer();
        using var registry = new GpuResourceRegistry();

        const uint assetId = 0x91000056u;
        var dtrk = new DashTrackAsset
        {
            Id = new AssetId(assetId),
            Name = "DTRK_DIRTY_TEST"
        };
        dtrk.Vertices.Add(new System.Numerics.Vector3(0f, 0f, 0f));
        dtrk.Vertices.Add(new System.Numerics.Vector3(4f, 0f, 0f));
        dtrk.Vertices.Add(new System.Numerics.Vector3(0f, 4f, 0f));
        dtrk.Vertices.Add(new System.Numerics.Vector3(4f, 4f, 0f));
        dtrk.Triangles.Add(new DashTrackAsset.Triangle
        {
            VertexA = 0,
            VertexB = 1,
            VertexC = 2,
            U = new System.Numerics.Vector3(0f, 1f, 0f),
            V = new System.Numerics.Vector3(0f, 0f, 1f)
        });
        dtrk.Triangles.Add(new DashTrackAsset.Triangle
        {
            VertexA = 0,
            VertexB = 1,
            VertexC = 99, // out-of-range
            U = new System.Numerics.Vector3(0f, 1f, 0f),
            V = new System.Numerics.Vector3(0f, 0f, 1f)
        });

        var host = AssetHost.FromEvilHop(dtrk, GameVersion.Incredibles, Platform.GameCube);
        var adapter = new EvilHopDtrkRenderAdapter(host, dtrk, registry);

        // Initial build with null renderer
        adapter.CalculateTransformation(null);
        Assert.Equal(1, adapter.BuildCount);
        Assert.Equal(4, adapter.BuiltVertices.Count);
        Assert.Single(adapter.BuiltTriangles);
        Assert.Equal(new BoundingBox(new Vector3(0f, 0f, 0f), new Vector3(4f, 4f, 0f)), adapter.GetBoundingBox());

        float? hit = adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(1f, 1f, -5f), Vector3.UnitZ));
        Assert.NotNull(hit);
        Assert.Equal(5f, hit.Value, precision: 4);

        // Repeated unchanged calls skip rebuild
        adapter.CalculateTransformation(null);
        adapter.CalculateTransformation(renderer);
        Assert.Equal(1, adapter.BuildCount);

        // Mutating a vertex position invalidates signature and updates bounds
        dtrk.Vertices[1] = new System.Numerics.Vector3(8f, 0f, 0f);
        adapter.CalculateTransformation(null);
        Assert.Equal(2, adapter.BuildCount);
        Assert.Equal(8f, adapter.GetBoundingBox().Maximum.X, precision: 4);

        // Mutating a triangle index invalidates signature
        dtrk.Triangles[0] = new DashTrackAsset.Triangle
        {
            VertexA = 0,
            VertexB = 3,
            VertexC = 2,
            U = new System.Numerics.Vector3(0f, 1f, 0f),
            V = new System.Numerics.Vector3(0f, 0f, 1f)
        };
        adapter.CalculateTransformation(null);
        Assert.Equal(3, adapter.BuildCount);
        Assert.Equal(3, adapter.BuiltTriangles[0].Vertex2);

        // Mutating a U coordinate invalidates signature
        dtrk.Triangles[0] = new DashTrackAsset.Triangle
        {
            VertexA = 0,
            VertexB = 3,
            VertexC = 2,
            U = new System.Numerics.Vector3(0.25f, 1f, 0f),
            V = new System.Numerics.Vector3(0f, 0f, 1f)
        };
        adapter.CalculateTransformation(null);
        Assert.Equal(4, adapter.BuildCount);

        // Mutating a V coordinate invalidates signature
        dtrk.Triangles[0] = new DashTrackAsset.Triangle
        {
            VertexA = 0,
            VertexB = 3,
            VertexC = 2,
            U = new System.Numerics.Vector3(0.25f, 1f, 0f),
            V = new System.Numerics.Vector3(0f, 0.5f, 1f)
        };
        adapter.CalculateTransformation(null);
        Assert.Equal(5, adapter.BuildCount);

        // ReleaseGpuResources clears cached signature and releases tracked mesh
        var (fakeMesh, fakeVb) = CreateTrackedFakeMesh(707);
        registry.SetMesh(assetId, fakeMesh);
        adapter.TrackCurrentMeshIfUnset(registry);
        adapter.ReleaseGpuResources();
        Assert.Equal(1, fakeVb.DisposeCount);
        Assert.Null(registry.GetMesh(assetId));

        adapter.CalculateTransformation(renderer);
        Assert.Equal(6, adapter.BuildCount);

        // RebuildGpuResources forces a fresh build even when geometry is unchanged
        adapter.RebuildGpuResources(renderer);
        Assert.Equal(7, adapter.BuildCount);

        // Transitioning from headless (device == null) to non-null device does not skip rebuild
        var rendererWithStubDevice = CreateHeadlessRenderer();
        rendererWithStubDevice.device = CreateStub<SharpDevice>();
        Assert.Throws<NullReferenceException>(() => adapter.CalculateTransformation(rendererWithStubDevice));
        Assert.Equal(8, adapter.BuildCount);

        // Emptying triangles releases owned GPU mesh and stays cached on repeated empty calls
        var (fakeMesh2, fakeVb2) = CreateTrackedFakeMesh(708);
        registry.SetMesh(assetId, fakeMesh2);
        adapter.TrackCurrentMeshIfUnset(registry);
        dtrk.Triangles.Clear();
        adapter.CalculateTransformation(null);
        Assert.Equal(9, adapter.BuildCount);
        Assert.Empty(adapter.BuiltTriangles);
        Assert.Equal(1, fakeVb2.DisposeCount);
        Assert.Null(registry.GetMesh(assetId));

        adapter.CalculateTransformation(null);
        Assert.Equal(9, adapter.BuildCount);

        // Emptying vertices resets bounding box and stays cached on repeated empty calls
        dtrk.Vertices.Clear();
        adapter.CalculateTransformation(null);
        Assert.Equal(10, adapter.BuildCount);
        Assert.Empty(adapter.BuiltVertices);
        Assert.Empty(adapter.BuiltTriangles);
        Assert.Equal(new BoundingBox(), adapter.GetBoundingBox());

        adapter.CalculateTransformation(null);
        Assert.Equal(10, adapter.BuildCount);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void EvilHopDtrkRenderAdapter_SteadyStateAndEmptyCallsAllocateZeroBytes()
    {
        var renderer = CreateHeadlessRenderer();
        using var registry = new GpuResourceRegistry();

        const uint assetId = 0x91000056u;
        var dtrk = new DashTrackAsset { Id = new AssetId(assetId), Name = "DTRK_DIRTY_ALLOC_TEST" };
        dtrk.Vertices.Add(new System.Numerics.Vector3(0f, 0f, 0f));
        dtrk.Vertices.Add(new System.Numerics.Vector3(4f, 0f, 0f));
        dtrk.Vertices.Add(new System.Numerics.Vector3(0f, 4f, 0f));
        dtrk.Vertices.Add(new System.Numerics.Vector3(4f, 4f, 0f));
        dtrk.Triangles.Add(new DashTrackAsset.Triangle
        {
            VertexA = 0,
            VertexB = 1,
            VertexC = 2,
            U = new System.Numerics.Vector3(0f, 1f, 0f),
            V = new System.Numerics.Vector3(0f, 0f, 1f)
        });

        var adapter = new EvilHopDtrkRenderAdapter(AssetHost.FromEvilHop(dtrk, GameVersion.Incredibles, Platform.GameCube), dtrk, registry);
        adapter.CalculateTransformation(null);
        Assert.Equal(1, adapter.BuildCount);

        AllocationAssert.ZeroBytes(() => adapter.CalculateTransformation(null));
        AllocationAssert.ZeroBytes(() => adapter.CalculateTransformation(renderer));
        Assert.Equal(1, adapter.BuildCount);

        dtrk.Triangles.Clear();
        adapter.CalculateTransformation(null);
        AllocationAssert.ZeroBytes(() => adapter.CalculateTransformation(null));
        Assert.Equal(2, adapter.BuildCount);

        dtrk.Vertices.Clear();
        adapter.CalculateTransformation(null);
        AllocationAssert.ZeroBytes(() => adapter.CalculateTransformation(null));
        Assert.Equal(3, adapter.BuildCount);
    }

    [Fact]
    public void EvilHopWireRenderAdapter_BuildLineVertices_HandlesValidOutOfRangeAndEmptyCases()
    {
        // Null wire
        Assert.Equal(0, EvilHopWireRenderAdapter.BuildLineVertices(null, out var nullVerts));
        Assert.Empty(nullVerts);

        // Empty wire
        var emptyWire = new WireframeAsset { Id = new AssetId(0x91000052u), Name = "EMPTY_WIRE" };
        Assert.Equal(0, EvilHopWireRenderAdapter.BuildLineVertices(emptyWire, out var emptyVerts));
        Assert.Empty(emptyVerts);

        // Valid + out-of-range lines: out-of-range skipped and array trimmed to exact valid count
        var wire = new WireframeAsset { Id = new AssetId(0x91000053u), Name = "MIXED_WIRE" };
        wire.Vertices.Add(new System.Numerics.Vector3(1f, 2f, 3f));
        wire.Vertices.Add(new System.Numerics.Vector3(4f, 5f, 6f));
        wire.Vertices.Add(new System.Numerics.Vector3(7f, 8f, 9f));
        wire.Lines.Add(new WireframeAsset.Line { Start = 0, End = 1 });
        wire.Lines.Add(new WireframeAsset.Line { Start = 0, End = 99 }); // invalid End
        wire.Lines.Add(new WireframeAsset.Line { Start = 50, End = 1 }); // invalid Start
        wire.Lines.Add(new WireframeAsset.Line { Start = 1, End = 2 });

        int count = EvilHopWireRenderAdapter.BuildLineVertices(wire, out var lineVerts);
        Assert.Equal(4, count);
        Assert.Equal(4, lineVerts.Length);
        Assert.Equal(new Vector3(1f, 2f, 3f), lineVerts[0]);
        Assert.Equal(new Vector3(4f, 5f, 6f), lineVerts[1]);
        Assert.Equal(new Vector3(4f, 5f, 6f), lineVerts[2]);
        Assert.Equal(new Vector3(7f, 8f, 9f), lineVerts[3]);

        // All out-of-range lines => 0 vertices and Setup releases owned GPU buffer
        wire.Lines.Clear();
        wire.Lines.Add(new WireframeAsset.Line { Start = 10, End = 20 });
        Assert.Equal(0, EvilHopWireRenderAdapter.BuildLineVertices(wire, out var invalidOnlyVerts));
        Assert.Empty(invalidOnlyVerts);

        using var registry = new GpuResourceRegistry();
        var host = AssetHost.FromEvilHop(wire, GameVersion.BFBB, Platform.GameCube);
        var adapter = new EvilHopWireRenderAdapter(host, wire, registry);
        var fakeVb = new TrackingFakeBuffer(705);
        registry.SetVertexBuffer(host.AssetID, fakeVb, 6);
        adapter.TrackCurrentVertexBufferIfUnset(registry);

        var renderer = CreateHeadlessRenderer();
        renderer.device = CreateStub<SharpDevice>();
        SetField(renderer.Assets, "<GpuResources>k__BackingField", registry);
        adapter.Setup(renderer);

        Assert.Equal(1, fakeVb.DisposeCount);
        Assert.False(registry.TryGetVertexBuffer(host.AssetID, out _, out _));
    }
}
