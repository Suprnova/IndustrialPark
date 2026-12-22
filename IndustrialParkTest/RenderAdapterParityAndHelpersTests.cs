using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using Color = SharpDX.Color;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class RenderAdapterParityAndHelpersTests
{
    private sealed class FakeShaderResourceView : ShaderResourceView
    {
        public bool WasDisposed { get; private set; }

        public FakeShaderResourceView(int id) : base(new IntPtr(id))
        {
            GC.SuppressFinalize(this);
        }

        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
            NativePointer = IntPtr.Zero;
        }
    }

    private sealed class CountingModelAdapter : IModelResourceAdapter
    {
        private readonly RenderWareModelFile modelFile;
        private readonly bool specialBlend;
        private readonly AssetMODL exportableModl;

        public CountingModelAdapter(
            uint assetId,
            Matrix transformMatrix = default,
            RenderWareModelFile modelFile = null,
            bool specialBlend = false,
            AssetMODL exportableModl = null)
        {
            AssetID = assetId;
            TransformMatrix = transformMatrix == default ? Matrix.Identity : transformMatrix;
            this.modelFile = modelFile;
            this.specialBlend = specialBlend;
            this.exportableModl = exportableModl;
        }

        public uint AssetID { get; }
        public object TargetAsset => null;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix { get; }
        public int DrawCalls { get; private set; }

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected)
        {
            DrawCalls++;
        }

        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => modelFile;
        public bool SpecialBlendMode(SharpRenderer renderer) => specialBlend;
        public void ApplyScale(Vector3 factor) { }
        public AssetMODL ResolveExportableModl(AssetRenderer renderer) => exportableModl;
    }

    private static T CreateStub<T>() where T : class =>
        (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static void SetField(object target, string fieldName, object value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(target, value);
    }

    private static object GetField(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return field.GetValue(target);
    }

    private static void SetAutoPropertyBackingField(object target, string propertyName, object value) =>
        SetField(target, $"<{propertyName}>k__BackingField", value);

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

    private static void AssertBoundingBoxEqual(BoundingBox expected, BoundingBox actual, int precision = 4)
    {
        Assert.Equal(expected.Minimum.X, actual.Minimum.X, precision);
        Assert.Equal(expected.Minimum.Y, actual.Minimum.Y, precision);
        Assert.Equal(expected.Minimum.Z, actual.Minimum.Z, precision);
        Assert.Equal(expected.Maximum.X, actual.Maximum.X, precision);
        Assert.Equal(expected.Maximum.Y, actual.Maximum.Y, precision);
        Assert.Equal(expected.Maximum.Z, actual.Maximum.Z, precision);
    }

    // 1. EvilHopUiEntityRenderAdapter.RebuildGpuResources & Legacy/EvilHop UI parity

    [Fact]
    public void EvilHopUiEntityRenderAdapter_RebuildGpuResources_MatchesLegacyUiCleanup()
    {
        var legacyUi = new AssetUIFT("LEGACY_UIFT", Vector3.Zero);
        var legacyAdapter = new UiEntityRenderAdapter(legacyUi);

        var evilUiFont = new UIFontAsset
        {
            Id = new AssetId(0x92000001u),
            Name = "EVIL_UIFT",
            Width = 32,
            Height = 16
        };
        var evilHost = AssetHost.FromEvilHop(evilUiFont, GameVersion.BFBB, Platform.GameCube);
        var evilAdapter = new EvilHopUiEntityRenderAdapter(evilHost, evilUiFont);

#if DEBUG
        var legacySrv = new FakeShaderResourceView(101);
        var evilSrv = new FakeShaderResourceView(102);

        SetField(legacyAdapter, "image", legacySrv);
        SetField(legacyAdapter, "text", "cached legacy text");
        SetField(evilAdapter, "image", evilSrv);
        SetField(evilAdapter, "text", "cached evilhop text");

        legacyAdapter.RebuildGpuResources(null);
        evilAdapter.RebuildGpuResources(null);

        Assert.True(legacySrv.WasDisposed);
        Assert.True(evilSrv.WasDisposed);
        Assert.Null(GetField(legacyAdapter, "image"));
        Assert.Null(GetField(legacyAdapter, "text"));
        Assert.Null(GetField(evilAdapter, "image"));
        Assert.Null(GetField(evilAdapter, "text"));
#else
        legacyAdapter.RebuildGpuResources(null);
        evilAdapter.RebuildGpuResources(null);
#endif
    }

    [Fact]
    public void UiAdapters_ModelAndNonModelUi_ProduceIdenticalWorldAndBoundsAcrossLegacyAndEvilHop()
    {
        var renderer = CreateHeadlessRenderer();

        const uint modelId = 0x92000010u;
        var modelFile = CreateStub<RenderWareModelFile>();
        modelFile.vertexListG =
        [
            new Vector3(-1f, -2f, -3f),
            new Vector3(4f, 5f, 6f)
        ];
        renderer.Assets.AddModelAdapter(new CountingModelAdapter(
            modelId,
            Matrix.Scaling(2f, 3f, 4f) * Matrix.Translation(1f, 2f, 3f),
            modelFile));

        // Case A: Non-model UI (textured UI with a resolved ModelId)
        var legacyTextured = new AssetUI("LEGACY_TEX_UI", new Vector3(12f, 18f, 4f))
        {
            Texture = 0x92000011u,
            Model = modelId,
            Width = 40,
            Height = 25,
            ScaleX = 2f,
            ScaleY = 2f,
            ScaleZ = 2f
        };
        var evilTextured = new UIAsset
        {
            Id = new AssetId(0x92000012u),
            Name = "EVIL_TEX_UI",
            TextureId = new AssetId(0x92000011u),
            Width = 40,
            Height = 25,
            Position = new System.Numerics.Vector3(12f, 18f, 4f),
            Scale = new System.Numerics.Vector3(2f, 2f, 2f)
        };
        evilTextured.Physical.ModelId = new AssetId(modelId);

        var legacyTexturedAdapter = new UiEntityRenderAdapter(legacyTextured);
        var evilTexturedAdapter = new EvilHopUiEntityRenderAdapter(
            AssetHost.FromEvilHop(evilTextured, GameVersion.BFBB, Platform.GameCube),
            evilTextured);

        legacyTexturedAdapter.CalculateTransformation(renderer);
        evilTexturedAdapter.CalculateTransformation(renderer);

        Assert.Equal(legacyTexturedAdapter.World, evilTexturedAdapter.World);
        AssertBoundingBoxEqual(legacyTexturedAdapter.GetBoundingBox(), evilTexturedAdapter.GetBoundingBox());
        Assert.Equal(Matrix.Scaling(40f, 25f, 1f) * Matrix.Translation(12f, -18f, -4f), legacyTexturedAdapter.World);

        // Case B: Model UI (Texture == 0, not UIFT)
        var legacyModelUi = new AssetUI("LEGACY_MODEL_UI", new Vector3(3f, 6f, 9f))
        {
            Texture = 0,
            Model = modelId,
            Width = 10,
            Height = 5,
            ScaleX = 1.5f,
            ScaleY = 2f,
            ScaleZ = 2.5f,
            Yaw = 45f,
            Pitch = 15f,
            Roll = 30f
        };
        var evilModelUi = new UIAsset
        {
            Id = new AssetId(0x92000013u),
            Name = "EVIL_MODEL_UI",
            TextureId = new AssetId(0),
            Width = 10,
            Height = 5,
            Position = new System.Numerics.Vector3(3f, 6f, 9f),
            Scale = new System.Numerics.Vector3(1.5f, 2f, 2.5f),
            Angle = new System.Numerics.Vector3(
                MathUtil.DegreesToRadians(45f),
                MathUtil.DegreesToRadians(15f),
                MathUtil.DegreesToRadians(30f))
        };
        evilModelUi.Physical.ModelId = new AssetId(modelId);

        var legacyModelAdapter = new UiEntityRenderAdapter(legacyModelUi);
        var evilModelAdapter = new EvilHopUiEntityRenderAdapter(
            AssetHost.FromEvilHop(evilModelUi, GameVersion.BFBB, Platform.GameCube),
            evilModelUi);

        legacyModelAdapter.CalculateTransformation(renderer);
        evilModelAdapter.CalculateTransformation(renderer);

        Assert.Equal(legacyModelAdapter.World, evilModelAdapter.World);
        AssertBoundingBoxEqual(legacyModelAdapter.GetBoundingBox(), evilModelAdapter.GetBoundingBox());
    }

    // 2. Pickup LocalWorld parity

    [Fact]
    public void PickupAdapters_LocalWorld_MatchAcrossLegacyAndEvilHopWithModelTransformMatrix()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var renderer = CreateHeadlessRenderer();

            const uint modelId = 0x92000020u;
            const uint pickupHash = 0x92000021u;
            Matrix modelTransform = Matrix.Scaling(2f, 3f, 4f) * Matrix.Translation(0.5f, 1f, 1.5f);
            renderer.Assets.AddModelAdapter(new CountingModelAdapter(modelId, modelTransform));
            renderer.SceneState.SetPickEntry(pickupHash, modelId);

            var legacyPkup = new AssetPKUP("LEGACY_PKUP", GameVersion.BFBB, new Vector3(4f, 5f, 6f), AssetTemplate.Shiny_Red)
            {
                PositionY = 5f,
                PickReferenceID = pickupHash,
                ScaleX = 1.5f,
                ScaleY = 2f,
                ScaleZ = 2.5f,
                Yaw = 30f,
                Pitch = 45f,
                Roll = 60f
            };
            var evilPkup = new PickupAsset
            {
                Id = new AssetId(0x92000022u),
                Name = "EVIL_PKUP",
                PickupHash = pickupHash,
                Position = new System.Numerics.Vector3(4f, 5f, 6f),
                Scale = new System.Numerics.Vector3(1.5f, 2f, 2.5f),
                Angle = new System.Numerics.Vector3(
                    MathUtil.DegreesToRadians(30f),
                    MathUtil.DegreesToRadians(45f),
                    MathUtil.DegreesToRadians(60f))
            };

            var legacyAdapter = new PickupEntityRenderAdapter(legacyPkup);
            var evilAdapter = new EvilHopPickupEntityRenderAdapter(
                AssetHost.FromEvilHop(evilPkup, GameVersion.BFBB, Platform.GameCube),
                evilPkup);

            legacyAdapter.CalculateTransformation(renderer);
            evilAdapter.CalculateTransformation(renderer);

            EntityRenderAdapter.MovementPreview = true;
            legacyAdapter.UpdateMovementPreview(1.0);
            evilAdapter.UpdateMovementPreview(1.0);
            Assert.Equal(legacyAdapter.LocalWorld(renderer), evilAdapter.LocalWorld(renderer));

            legacyAdapter.UpdateMovementPreview(30.0);
            evilAdapter.UpdateMovementPreview(30.0);
            Matrix expected = modelTransform
                * Matrix.RotationY(30f * MathUtil.Pi / 60f)
                * Matrix.Scaling(1.5f, 2f, 2.5f)
                * Matrix.RotationYawPitchRoll(
                    MathUtil.DegreesToRadians(30f),
                    MathUtil.DegreesToRadians(45f),
                    MathUtil.DegreesToRadians(60f))
                * Matrix.Translation(4f, 5f, 6f);

            Assert.Equal(expected, legacyAdapter.LocalWorld(renderer));
            Assert.Equal(expected, evilAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    // 3. Trigger sphere bounds parity

    [Fact]
    public void TriggerAdapters_RotatedSphereTrigger_ProduceIdenticalWorldBoundsDistanceAndPicking()
    {
        var renderer = CreateHeadlessRenderer();

        var pivot = new Vector3(2f, 3f, 4f);
        var unrotatedCenter = new Vector3(7f, 3f, 4f);
        const float radius = 1.5f;
        const float yawDegrees = 90f;
        float yawRadians = MathUtil.DegreesToRadians(yawDegrees);

        var legacyTrig = new AssetTRIG("LEGACY_SPHERE_TRIG", pivot, AssetTemplate.Sphere_Trigger)
        {
            Shape = TriggerShape.Sphere,
            Yaw = yawDegrees,
            Pitch = 0f,
            Roll = 0f,
            MinimumX = unrotatedCenter.X,
            MinimumY = unrotatedCenter.Y,
            MinimumZ = unrotatedCenter.Z,
            Radius = radius
        };

        var evilTrig = new TriggerAsset
        {
            Id = new AssetId(0x92000030u),
            Name = "EVIL_SPHERE_TRIG",
            Kind = TriggerAsset.Shape.Sphere,
            Position = new System.Numerics.Vector3(pivot.X, pivot.Y, pivot.Z),
            Angle = new System.Numerics.Vector3(yawRadians, 0f, 0f),
            Scale = System.Numerics.Vector3.One,
            TriggerPosition0 = new System.Numerics.Vector3(unrotatedCenter.X, unrotatedCenter.Y, unrotatedCenter.Z),
            TriggerPosition1 = new System.Numerics.Vector3(radius, 0f, 0f)
        };

        var legacyAdapter = new TrigEntityRenderAdapter(legacyTrig);
        var evilAdapter = new EvilHopTriggerEntityRenderAdapter(
            AssetHost.FromEvilHop(evilTrig, GameVersion.BFBB, Platform.GameCube),
            evilTrig);

        legacyAdapter.CalculateTransformation(renderer);
        evilAdapter.CalculateTransformation(renderer);

        Assert.Equal(legacyAdapter.World, evilAdapter.World);
        AssertBoundingBoxEqual(legacyAdapter.GetBoundingBox(), evilAdapter.GetBoundingBox());

        Vector3 rotatedCenter = legacyAdapter.World.TranslationVector;
        Vector3 probePos = rotatedCenter + new Vector3(0f, 10f, 0f);
        Assert.Equal(legacyAdapter.GetDistanceFrom(probePos), evilAdapter.GetDistanceFrom(probePos), precision: 4);
        Assert.Equal(10f - radius, legacyAdapter.GetDistanceFrom(probePos), precision: 4);

        var missRay = new Ray(unrotatedCenter + new Vector3(0f, 0f, -10f), Vector3.UnitZ);
        Assert.Null(legacyAdapter.GetIntersectionPosition(renderer, missRay));
        Assert.Null(evilAdapter.GetIntersectionPosition(renderer, missRay));

        var hitRay = new Ray(rotatedCenter + new Vector3(0f, 0f, -10f), Vector3.UnitZ);
        float? legacyHit = legacyAdapter.GetIntersectionPosition(renderer, hitRay);
        float? evilHit = evilAdapter.GetIntersectionPosition(renderer, hitRay);
        Assert.NotNull(legacyHit);
        Assert.NotNull(evilHit);
        Assert.Equal(legacyHit.Value, evilHit.Value, precision: 4);
    }

    // 4. NGMS out-of-range index handling parity & shared mesh helpers

    [Fact]
    public void EvilHopNgmsAdapter_OutOfRangeTriangleIndices_SkipInvalidAndPreserveValid()
    {
        var renderer = CreateHeadlessRenderer();

        var evilNgms = new NavigationMeshAsset
        {
            Id = new AssetId(0x92000041u),
            Name = "EVIL_NGMS_OOB"
        };
        var evilSubMesh = new NavigationMeshAsset.SubMesh();
        evilSubMesh.Vertices.Add(new System.Numerics.Vector3(0f, 0f, 0f));
        evilSubMesh.Vertices.Add(new System.Numerics.Vector3(2f, 0f, 0f));
        evilSubMesh.Vertices.Add(new System.Numerics.Vector3(0f, 2f, 0f));
        evilSubMesh.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 99 });
        evilSubMesh.Triangles.Add(new NavigationMeshAsset.Triangle { A = 5, B = 1, C = 2 });
        evilSubMesh.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 3, C = 2 });
        evilSubMesh.Triangles.Add(new NavigationMeshAsset.Triangle { A = 0, B = 1, C = 2 });
        evilNgms.SubMeshes.Add(evilSubMesh);

        var evilAdapter = new EvilHopNgmsRenderAdapter(
            AssetHost.FromEvilHop(evilNgms, GameVersion.Incredibles, Platform.GameCube),
            evilNgms);

        evilAdapter.CalculateTransformation(renderer);

        var expectedBounds = new BoundingBox(new Vector3(0f, 0f, 0f), new Vector3(2f, 2f, 0f));
        AssertBoundingBoxEqual(expectedBounds, evilAdapter.GetBoundingBox());

        var ray = new Ray(new Vector3(0.5f, 0.5f, -5f), Vector3.UnitZ);
        float? evilHit = evilAdapter.GetIntersectionPosition(renderer, ray);
        Assert.NotNull(evilHit);
        Assert.Equal(5f, evilHit.Value, precision: 4);
    }

    [Fact]
    public void MeshRenderAdapterHelpers_ResolveDtrkCornerVertex_AssignsReusesAndSplitsSeams()
    {
        var verts = new List<VertexColoredTextured>
        {
            new(new Vector3(1f, 2f, 3f), Vector2.Zero, new Color(255, 255, 255, 0))
        };

        // First assignment populates UV and sets alpha = 255 in-place
        int first = MeshRenderAdapterHelpers.ResolveDtrkCornerVertex(verts, 0, 0.25f, 0.75f);
        Assert.Equal(0, first);
        Assert.Single(verts);
        Assert.Equal(new Vector2(0.25f, 0.75f), verts[0].TextureCoordinate);
        Assert.Equal(255, verts[0].Color.A);

        // Matching UV reuses existing vertex
        int reused = MeshRenderAdapterHelpers.ResolveDtrkCornerVertex(verts, 0, 0.25f, 0.75f);
        Assert.Equal(0, reused);
        Assert.Single(verts);

        // Differing UV splits into a new vertex preserving position
        int split = MeshRenderAdapterHelpers.ResolveDtrkCornerVertex(verts, 0, 0.5f, 1.0f);
        Assert.Equal(1, split);
        Assert.Equal(2, verts.Count);
        Assert.Equal((Vector3)verts[0].Position, (Vector3)verts[1].Position);
        Assert.Equal(new Vector2(0.5f, 1.0f), verts[1].TextureCoordinate);
        Assert.Equal(255, verts[1].Color.A);
    }

    [Fact]
    public void MeshRenderAdapterHelpers_ResolveDtrkCornerVertex_Preserves32BitIndicesPast65535()
    {
        const int initialCount = ushort.MaxValue + 1; // 65,536
        var verts = new List<VertexColoredTextured>(initialCount + 2);
        for (int i = 0; i < initialCount; i++)
            verts.Add(new VertexColoredTextured(new Vector3(i, 2f, 3f), Vector2.Zero, new Color(255, 255, 255, 0)));

        // First assignment on vertex 0 populates UV in-place
        int first = MeshRenderAdapterHelpers.ResolveDtrkCornerVertex(verts, 0, 0.1f, 0.2f);
        Assert.Equal(0, first);
        Assert.Equal(initialCount, verts.Count);

        // Seam split past 65,535 must return 65,536 and 65,537 without wrapping modulo 65,536
        int split1 = MeshRenderAdapterHelpers.ResolveDtrkCornerVertex(verts, 0, 0.3f, 0.4f);
        int split2 = MeshRenderAdapterHelpers.ResolveDtrkCornerVertex(verts, 0, 0.5f, 0.6f);

        Assert.Equal(65536, split1);
        Assert.Equal(65537, split2);
        Assert.Equal(initialCount + 2, verts.Count);
        Assert.Equal((Vector3)verts[0].Position, (Vector3)verts[split1].Position);
        Assert.Equal(new Vector2(0.3f, 0.4f), verts[split1].TextureCoordinate);
        Assert.Equal(255, verts[split1].Color.A);
        Assert.Equal((Vector3)verts[0].Position, (Vector3)verts[split2].Position);
        Assert.Equal(new Vector2(0.5f, 0.6f), verts[split2].TextureCoordinate);
        Assert.Equal(255, verts[split2].Color.A);
    }

    [Fact]
    public void MeshRenderAdapterHelpers_DrawSingleSubsetMesh_CallsBeginBeforeSubsetZeroDraw()
    {
        var mesh = CreateStub<SharpMesh>();
        SetAutoPropertyBackingField(mesh, nameof(SharpMesh.SubSets), new List<SharpSubSet>
        {
            new(0, 6, null)
        });
        var device = CreateStub<SharpDevice>();

        var calls = new List<string>();
        SharpMesh beginMesh = null;
        SharpDevice beginDevice = null;
        SharpMesh drawMesh = null;
        SharpDevice drawDevice = null;
        int? drawnSubset = null;

        MeshRenderAdapterHelpers.DrawSingleSubsetMesh(
            mesh,
            device,
            (m, d) =>
            {
                calls.Add("Begin");
                beginMesh = m;
                beginDevice = d;
            },
            (m, d, subset) =>
            {
                calls.Add($"Draw:{subset}");
                drawMesh = m;
                drawDevice = d;
                drawnSubset = subset;
            });

        Assert.Equal(["Begin", "Draw:0"], calls);
        Assert.Same(mesh, beginMesh);
        Assert.Same(device, beginDevice);
        Assert.Same(mesh, drawMesh);
        Assert.Same(device, drawDevice);
        Assert.Equal(0, drawnSubset);
    }

    [Fact]
    public void MeshRenderAdapterHelpers_DrawSingleSubsetMesh_NoOpsSafelyForInvalidInputs()
    {
        var validMesh = CreateStub<SharpMesh>();
        SetAutoPropertyBackingField(validMesh, nameof(SharpMesh.SubSets), new List<SharpSubSet>
        {
            new(0, 3, null)
        });
        var meshWithNullSubSets = CreateStub<SharpMesh>();
        var meshWithEmptySubSets = CreateStub<SharpMesh>();
        SetAutoPropertyBackingField(meshWithEmptySubSets, nameof(SharpMesh.SubSets), new List<SharpSubSet>());
        var device = CreateStub<SharpDevice>();

        int callCount = 0;
        Action<SharpMesh, SharpDevice> begin = (_, _) => callCount++;
        Action<SharpMesh, SharpDevice, int> drawSubset = (_, _, _) => callCount++;

        // Null mesh
        MeshRenderAdapterHelpers.DrawSingleSubsetMesh(null, device, begin, drawSubset);
        MeshRenderAdapterHelpers.DrawSingleSubsetMesh(null, device);

        // Null device
        MeshRenderAdapterHelpers.DrawSingleSubsetMesh(validMesh, null, begin, drawSubset);
        MeshRenderAdapterHelpers.DrawSingleSubsetMesh(validMesh, null);

        // Null SubSets
        MeshRenderAdapterHelpers.DrawSingleSubsetMesh(meshWithNullSubSets, device, begin, drawSubset);
        MeshRenderAdapterHelpers.DrawSingleSubsetMesh(meshWithNullSubSets, device);

        // Empty SubSets
        MeshRenderAdapterHelpers.DrawSingleSubsetMesh(meshWithEmptySubSets, device, begin, drawSubset);
        MeshRenderAdapterHelpers.DrawSingleSubsetMesh(meshWithEmptySubSets, device);

        Assert.Equal(0, callCount);
    }

    // 5. Shared MINF caching/invalidation and cycle guards

    [Fact]
    public void MinfModelAdapterCache_InvalidatesOnVersionChangeReferenceChangeAndRendererSwap()
    {
        var cache = new MinfModelAdapterCache();
        var renderer1 = new AssetRenderer { PauseMatrixRecalculation = true };
        var renderer2 = new AssetRenderer { PauseMatrixRecalculation = true };

        const uint modelAId = 0x92000050u;
        const uint modelBId = 0x92000051u;
        var modelA1 = new CountingModelAdapter(modelAId);
        var modelA2 = new CountingModelAdapter(modelAId);
        var modelB = new CountingModelAdapter(modelBId);
        var modelAInRenderer2 = new CountingModelAdapter(modelAId);

        renderer1.AddModelAdapter(modelA1);
        renderer1.AddModelAdapter(modelB);
        renderer2.AddModelAdapter(modelAInRenderer2);

        // Initial resolve caches modelA1
        Assert.Same(modelA1, cache.ResolvePrimary(renderer1, modelAId));

        // Replacing model adapter bumps ModelAdaptersVersion -> invalidates cache
        renderer1.AddModelAdapter(modelA2);
        Assert.Same(modelA2, cache.ResolvePrimary(renderer1, modelAId));

        // Changing primary ID invalidates cache
        Assert.Same(modelB, cache.ResolvePrimary(renderer1, modelBId));

        // Swapping AssetRenderer instance invalidates cache
        Assert.Same(modelAInRenderer2, cache.ResolvePrimary(renderer2, modelAId));

        // ResolveAll caches array and invalidates when reference IDs or version change
        uint[] ids = [modelAId, modelBId];
        IModelResourceAdapter[] firstAll = cache.ResolveAll(renderer1, ids, ids.Length, static (arr, i) => arr[i]);
        IModelResourceAdapter[] cachedAll = cache.ResolveAll(renderer1, ids, ids.Length, static (arr, i) => arr[i]);
        Assert.Same(firstAll, cachedAll);
        Assert.Equal([modelA2, modelB], cachedAll);

        ids[1] = modelAId;
        IModelResourceAdapter[] changedIdsAll = cache.ResolveAll(renderer1, ids, ids.Length, static (arr, i) => arr[i]);
        Assert.NotSame(firstAll, changedIdsAll);
        Assert.Equal([modelA2, modelA2], changedIdsAll);
    }

    [Fact]
    public void MinfAdapters_CycleGuards_PreventInfiniteRecursionAcrossLegacyAndEvilHop()
    {
        var renderer = CreateHeadlessRenderer();

        // Mutual cycle: Legacy MINF A -> EvilHop MINF B -> Legacy MINF A
        const uint idA = 0x92000060u;
        const uint idB = 0x92000061u;

        var legacyMinf = new AssetMINF("CYCLE_A")
        {
            assetID = idA,
            References = [new MinfReference { Model = idB }]
        };
        var adapterA = new MinfModelResourceAdapter(legacyMinf);

        var evilMinf = new ModelInfoAsset
        {
            Id = new AssetId(idB),
            Name = "CYCLE_B"
        };
        evilMinf.ModelInstances.Add(new ModelInfoAsset.Instance { ModelId = new AssetId(idA) });
        var hostB = AssetHost.FromEvilHop(evilMinf, GameVersion.BFBB, Platform.GameCube);
        var adapterB = new EvilHopMinfModelResourceAdapter(hostB, evilMinf);

        renderer.Assets.AddModelAdapter(adapterA);
        renderer.Assets.AddModelAdapter(adapterB);

        // None of these may throw StackOverflowException; all return deterministic cycle-safe values
        adapterA.Draw(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false);
        adapterB.Draw(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false);

        Assert.Null(adapterA.GetRenderWareModelFile(renderer.Assets));
        Assert.Null(adapterB.GetRenderWareModelFile(renderer.Assets));

        Assert.True(adapterA.SpecialBlendMode(renderer));
        Assert.True(adapterB.SpecialBlendMode(renderer));

        Assert.Null(adapterA.ResolveExportableModl(renderer.Assets));
        Assert.Null(adapterB.ResolveExportableModl(renderer.Assets));
    }

    // 6. EvilHop DYNA adapters inherit AssetRenderAdapterBase and delegate culling & depth

    [Fact]
    public void EvilHopDynaAdapters_InheritAssetRenderAdapterBase_AndUseBaseDepthAndCullingHelpers()
    {
        var visibility = new AssetVisibilityState();
        var sceneState = new SceneStateService { RenderBasedOnLodt = true };
        var frustum = new BoundingFrustum(Matrix.OrthoLH(100f, 100f, -100f, 100f));
        var renderer = CreateHeadlessRenderer(visibility, sceneState, frustum, cameraPosition: Vector3.Zero);

        var enemy = new EnemySBStandardDynamicAsset
        {
            Id = new AssetId(0x92000070u),
            Name = "DYNA_ENEMY",
            Position = new System.Numerics.Vector3(0f, 0f, 10f),
            Scale = System.Numerics.Vector3.One
        };
        var enemyHost = AssetHost.FromEvilHop(enemy, GameVersion.Incredibles, Platform.GameCube);
        var enemyAdapter = new EvilHopEnemySbRenderAdapter(enemyHost, enemy);

        var pointer = new PointerDynamicAsset
        {
            Id = new AssetId(0x92000071u),
            Name = "DYNA_POINTER",
            Position = new System.Numerics.Vector3(0f, 0f, 12f)
        };
        var pointerHost = AssetHost.FromEvilHop(pointer, GameVersion.BFBB, Platform.GameCube);
        var pointerAdapter = new EvilHopPointerDynaRenderAdapter(pointerHost, pointer);

        var ring = new RingDynamicAsset
        {
            Id = new AssetId(0x92000072u),
            Name = "DYNA_RING"
        };
        ring.Physical.Location = new System.Numerics.Vector3(0f, 0f, 14f);
        ring.Physical.Scale = System.Numerics.Vector3.One;
        var ringHost = AssetHost.FromEvilHop(ring, GameVersion.Incredibles, Platform.GameCube);
        var ringAdapter = new EvilHopRingDynaRenderAdapter(ringHost, ring);

        var teleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x92000073u),
            Name = "DYNA_TELEPORT",
            LaunchAngle = 45u
        };
        var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);
        var teleportAdapter = new EvilHopTeleportDynaRenderAdapter(teleportHost, teleport);

        AssetRenderAdapterBase[] adapters = [enemyAdapter, pointerAdapter, ringAdapter, teleportAdapter];
        AssetHost[] hosts = [enemyHost, pointerHost, ringHost, teleportHost];

        for (int i = 0; i < adapters.Length; i++)
        {
            var adapter = adapters[i];
            var host = hosts[i];

            // Before CalculateTransformation (empty bounding box), GetCameraDepth falls back to GetDistanceFrom
            Assert.Equal(adapter.GetDistanceFrom(Vector3.Zero), adapter.GetCameraDepth(Vector3.Zero, Vector3.UnitZ), precision: 4);

            adapter.CalculateTransformation(renderer);

            // After CalculateTransformation (non-empty box), GetCameraDepth uses box center projection
            var box = adapter.GetBoundingBox();
            float expectedDepth = AssetRenderAdapterBase.ComputeBoundingBoxCameraDepth(in box, Vector3.Zero, Vector3.UnitZ);
            Assert.Equal(expectedDepth, adapter.GetCameraDepth(Vector3.Zero, Vector3.UnitZ), precision: 4);

            // In-frustum & within LOD -> draws
            Assert.True(adapter.ShouldDraw(renderer));

            // Invisible -> culled unless selected
            host.IsInvisible = true;
            Assert.False(adapter.ShouldDraw(renderer));
            host.IsSelected = true;
            Assert.True(adapter.ShouldDraw(renderer));
            host.IsSelected = false;
            host.IsInvisible = false;

            // Beyond LOD distance -> culled
            renderer.Camera.SetPosition(new Vector3(0f, 0f, -(SharpRenderer.DefaultLODTDistance + 100f)));
            Assert.False(adapter.ShouldDraw(renderer));
            renderer.Camera.SetPosition(Vector3.Zero);
        }
    }

    // 7. Fallback widget picking and AABB scale alignment

    private sealed class TestRenderableDyna : RenderableDynaBase
    {
        public TestRenderableDyna(string name, Vector3 position)
            : base(name, DynamicKind.Pointer, position)
        {
        }

        protected override void SerializeDyna(EvilHop.Primitives.EndianWriter writer) { }
    }

    private sealed class TestScaleDynaEnemy : DynaEnemy
    {
        public TestScaleDynaEnemy(string name, Vector3 position)
            : base(name, DynamicKind.EnemySBStandard, position)
        {
        }

        protected override void SerializeDyna(EvilHop.Primitives.EndianWriter writer) { }
    }

    [Fact]
    public void PointWidgetAdapters_ZlinAndLite_PickAndBoundAtHalfScaleAcrossLegacyAndEvilHop()
    {
        var renderer = CreateHeadlessRenderer();
        var pos = new Vector3(0f, 0f, 10f);

        var legacyZlin = new AssetZLIN("TEST_ZLIN", pos);
        var legacyLite = new AssetLITE("TEST_LITE", pos, AssetTemplate.Null);
        var evilZlin = new ZipLineAsset
        {
            Id = new AssetId(0x92000101u),
            Name = "EVIL_ZLIN",
            Position = new System.Numerics.Vector3(pos.X, pos.Y, pos.Z)
        };
        var evilLite = new LightAsset
        {
            Id = new AssetId(0x92000102u),
            Name = "EVIL_LITE",
            Position = new System.Numerics.Vector3(pos.X, pos.Y, pos.Z)
        };

        AssetRenderAdapterBase[] adapters =
        [
            new ZlinRenderAdapter(legacyZlin),
            new LiteRenderAdapter(legacyLite),
            new EvilHopZlinRenderAdapter(AssetHost.FromEvilHop(evilZlin, GameVersion.Incredibles, Platform.GameCube), evilZlin),
            new EvilHopLiteRenderAdapter(AssetHost.FromEvilHop(evilLite, GameVersion.BFBB, Platform.GameCube), evilLite)
        ];

        var expectedBox = new BoundingBox(new Vector3(-0.25f, -0.25f, 9.75f), new Vector3(0.25f, 0.25f, 10.25f));
        var centerRay = new Ray(new Vector3(0f, 0f, 20f), new Vector3(0f, 0f, -1f));
        var outsideHalfInsideFullRay = new Ray(new Vector3(0.35f, 0f, 20f), new Vector3(0f, 0f, -1f));

        foreach (var adapter in adapters)
        {
            adapter.CalculateTransformation(renderer);
            AssertBoundingBoxEqual(expectedBox, adapter.GetBoundingBox());

            var pickAdapter = (IAssetPickAdapter)adapter;
            float? hit = pickAdapter.GetIntersectionPosition(renderer, centerRay);
            Assert.NotNull(hit);
            Assert.Equal(9.75f, hit.Value, precision: 3);
            Assert.Null(pickAdapter.GetIntersectionPosition(renderer, outsideHalfInsideFullRay));
        }
    }

    [Fact]
    public void DynaFallbackAdapters_BoundAndPickAtHalfScale_AndUseFullScaleForLoadedModels()
    {
        var renderer = CreateHeadlessRenderer();

        // 1. DynaEnemyRenderAdapter & EvilHopEnemySbRenderAdapter (0.5f fallback cube)
        var legacyEnemy = new TestScaleDynaEnemy("LEGACY_ENEMY", new Vector3(0f, 0f, 10f))
        {
            Model = 0,
            ScaleX = 1f,
            ScaleY = 1f,
            ScaleZ = 1f
        };
        var evilEnemy = new EnemySBStandardDynamicAsset
        {
            Id = new AssetId(0x92000110u),
            Name = "EVIL_ENEMY",
            Position = new System.Numerics.Vector3(0f, 0f, 10f),
            Scale = System.Numerics.Vector3.One
        };
        evilEnemy.Physical.ModelId = new AssetId(0);

        // 2. EvilHopRingDynaRenderAdapter (0.5f fallback cube)
        var evilRing = new RingDynamicAsset
        {
            Id = new AssetId(0x92000111u),
            Name = "EVIL_RING"
        };
        evilRing.Physical.Location = new System.Numerics.Vector3(0f, 0f, 10f);
        evilRing.Physical.Scale = System.Numerics.Vector3.One;

        // 3. EvilHopModelFallbackDynaRenderAdapter cube fallback (FreezableObject, 0.5f fallback cube)
        uint freezableModelId = 0;
        Vector3 freezablePos = new(0f, 0f, 10f);
        var freezableHost = CreateStub<AssetHost>();
        var freezableAdapter = new EvilHopModelFallbackDynaRenderAdapter(
            freezableHost,
            () => freezableModelId,
            () => freezablePos);

        // 4. RenderableDynaRenderAdapter (0.5f cube)
        var baseDyna = new TestRenderableDyna("BASE_DYNA", new Vector3(0f, 0f, 10f));

        var expectedCubeBox = new BoundingBox(new Vector3(-0.25f, -0.25f, 9.75f), new Vector3(0.25f, 0.25f, 10.25f));
        var centerRayZ = new Ray(new Vector3(0f, 0f, 20f), new Vector3(0f, 0f, -1f));
        var outerRayZ = new Ray(new Vector3(0.35f, 0f, 20f), new Vector3(0f, 0f, -1f));

        AssetRenderAdapterBase[] cubeFallbackAdapters =
        [
            new DynaEnemyRenderAdapter(legacyEnemy),
            new EvilHopEnemySbRenderAdapter(AssetHost.FromEvilHop(evilEnemy, GameVersion.Incredibles, Platform.GameCube), evilEnemy),
            new EvilHopRingDynaRenderAdapter(AssetHost.FromEvilHop(evilRing, GameVersion.Incredibles, Platform.GameCube), evilRing),
            freezableAdapter,
            new RenderableDynaRenderAdapter(baseDyna)
        ];

        foreach (var adapter in cubeFallbackAdapters)
        {
            adapter.CalculateTransformation(renderer);
            AssertBoundingBoxEqual(expectedCubeBox, adapter.GetBoundingBox());

            var pickAdapter = (IAssetPickAdapter)adapter;
            float? hit = pickAdapter.GetIntersectionPosition(renderer, centerRayZ);
            Assert.NotNull(hit);
            Assert.Equal(9.75f, hit.Value, precision: 3);
            Assert.Null(pickAdapter.GetIntersectionPosition(renderer, outerRayZ));
        }

        // 5. Pyramid fallback adapters at 0.5f: EvilHopPyramidDynaRenderAdapter, EvilHopTeleportDynaRenderAdapter,
        //    EvilHopModelFallbackDynaRenderAdapter (SwitchLever / SpringBoard)
        var evilTeleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x92000112u),
            Name = "EVIL_TELEPORT",
            LaunchAngle = 0u
        };
        uint switchLeverModelId = 0;
        uint springBoardModelId = 0;
        var pyramidHost = CreateStub<AssetHost>();
        var switchLeverHost = CreateStub<AssetHost>();
        var springBoardHost = CreateStub<AssetHost>();

        var switchLeverAdapter = new EvilHopModelFallbackDynaRenderAdapter(
            switchLeverHost,
            () => switchLeverModelId,
            () => Vector3.Zero,
            () => (0f, 0f, 0f),
            usePyramidFallback: true);
        var springBoardAdapter = new EvilHopModelFallbackDynaRenderAdapter(
            springBoardHost,
            () => springBoardModelId,
            () => Vector3.Zero,
            () => (0f, 0f, 0f),
            usePyramidFallback: true);

        var expectedPyramidBox = new BoundingBox(new Vector3(-0.25f, -0.25f, -0.25f), new Vector3(0.25f, 0.25f, 0.25f));
        var centerRayX = new Ray(new Vector3(-5f, 0f, 0f), Vector3.UnitX);
        var outerRayX = new Ray(new Vector3(-5f, 0.35f, 0f), Vector3.UnitX);

        AssetRenderAdapterBase[] pyramidFallbackAdapters =
        [
            new EvilHopPyramidDynaRenderAdapter(pyramidHost, () => Vector3.Zero, () => (0f, 0f, 0f)),
            new EvilHopTeleportDynaRenderAdapter(AssetHost.FromEvilHop(evilTeleport, GameVersion.BFBB, Platform.GameCube), evilTeleport),
            switchLeverAdapter,
            springBoardAdapter
        ];

        foreach (var adapter in pyramidFallbackAdapters)
        {
            adapter.CalculateTransformation(renderer);
            AssertBoundingBoxEqual(expectedPyramidBox, adapter.GetBoundingBox());

            var pickAdapter = (IAssetPickAdapter)adapter;
            float? hit = pickAdapter.GetIntersectionPosition(renderer, centerRayX);
            Assert.NotNull(hit);
            Assert.Equal(4.875f, hit.Value, precision: 3);
            Assert.Null(pickAdapter.GetIntersectionPosition(renderer, outerRayX));
        }

        // 6. Loaded models still compute 1f bounding boxes on EvilHopRing, FreezableObject, SwitchLever, SpringBoard
        const uint loadedModelId = 0x92000120u;
        var modelFile = CreateStub<RenderWareModelFile>();
        modelFile.vertexListG =
        [
            new Vector3(-2f, -2f, -2f),
            new Vector3(2f, 2f, 2f)
        ];
        renderer.Assets.AddModelAdapter(new CountingModelAdapter(loadedModelId, Matrix.Identity, modelFile));
        renderer.SceneState.RingModelAssetId = loadedModelId;

        evilRing.Physical.Location = System.Numerics.Vector3.Zero;
        freezablePos = Vector3.Zero;
        freezableModelId = loadedModelId;
        switchLeverModelId = loadedModelId;
        springBoardModelId = loadedModelId;

        var expectedModelBox = new BoundingBox(new Vector3(-2f, -2f, -2f), new Vector3(2f, 2f, 2f));
        AssetRenderAdapterBase[] modelAdapters =
        [
            new EvilHopRingDynaRenderAdapter(AssetHost.FromEvilHop(evilRing, GameVersion.Incredibles, Platform.GameCube), evilRing),
            freezableAdapter,
            switchLeverAdapter,
            springBoardAdapter
        ];

        foreach (var adapter in modelAdapters)
        {
            adapter.CalculateTransformation(renderer);
            AssertBoundingBoxEqual(expectedModelBox, adapter.GetBoundingBox());
        }
    }

    [Fact]
    public void FullScaleWidgets_PlayerPointerOrientedPyramidAndSpheres_PreserveFullScaleBoundsAndPicking()
    {
        var renderer = CreateHeadlessRenderer();

        // 1f-scaled player fallback pyramids (legacy + EvilHop)
        var legacyPlyr = new AssetPLYR("LEGACY_PLYR", Vector3.Zero, GameVersion.BFBB) { Model = 0 };
        var evilPlyr = new PlayerAsset
        {
            Id = new AssetId(0x92000130u),
            Name = "EVIL_PLYR",
            Position = System.Numerics.Vector3.Zero,
            Scale = System.Numerics.Vector3.One
        };
        evilPlyr.Physical.ModelId = new AssetId(0);

        // 1f-scaled EvilHopPointerDynaRenderAdapter and EvilHopPyramidDynaRenderAdapter (oriented)
        var evilPointer = new PointerDynamicAsset
        {
            Id = new AssetId(0x92000131u),
            Name = "TEST_POINTER_1F",
            Position = System.Numerics.Vector3.Zero
        };
        var orientedHost = CreateStub<AssetHost>();

        var expectedUnitBox = new BoundingBox(new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(0.5f, 0.5f, 0.5f));
        var centerRayX = new Ray(new Vector3(-5f, 0f, 0f), Vector3.UnitX);

        AssetRenderAdapterBase[] unitPyramids =
        [
            new PlyrEntityRenderAdapter(legacyPlyr),
            new EvilHopPlayerEntityRenderAdapter(AssetHost.FromEvilHop(evilPlyr, GameVersion.BFBB, Platform.GameCube), evilPlyr),
            new EvilHopPointerDynaRenderAdapter(AssetHost.FromEvilHop(evilPointer, GameVersion.BFBB, Platform.GameCube), evilPointer),
            new EvilHopPyramidDynaRenderAdapter(orientedHost, () => Vector3.Zero, () => (0f, 0f, 0f), widgetScale: 1f, preRotation: Matrix.RotationX(-MathUtil.PiOverTwo))
        ];

        foreach (var adapter in unitPyramids)
        {
            adapter.CalculateTransformation(renderer);
            AssertBoundingBoxEqual(expectedUnitBox, adapter.GetBoundingBox());

            var pickAdapter = (IAssetPickAdapter)adapter;
            float? hit = pickAdapter.GetIntersectionPosition(renderer, centerRayX);
            Assert.NotNull(hit);
            Assert.Equal(4.75f, hit.Value, precision: 3);
        }

        // 1f-scaled sphere DYNA adapters (radius = 2 -> hit from z = 10 along -Z at distance ~8)
        var sphereRay = new Ray(new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));
        AssetRenderAdapterBase[] sphereAdapters =
        [
            new EvilHopSphereDynaRenderAdapter(CreateStub<AssetHost>(), () => Vector3.Zero, () => 2f, useBoundingSphere: false),
            new EvilHopSphereDynaRenderAdapter(CreateStub<AssetHost>(), () => Vector3.Zero, () => 2f, useBoundingSphere: true)
        ];

        foreach (var adapter in sphereAdapters)
        {
            adapter.CalculateTransformation(renderer);
            var box = adapter.GetBoundingBox();
            Assert.InRange(box.Maximum.Z, 1.95f, 2.05f);
            Assert.InRange(box.Minimum.Z, -2.05f, -1.95f);

            var pickAdapter = (IAssetPickAdapter)adapter;
            float? hit = pickAdapter.GetIntersectionPosition(renderer, sphereRay);
            Assert.NotNull(hit);
            Assert.InRange(hit.Value, 7.95f, 8.05f);
        }
    }

    [Fact]
    public void SfxRenderAdapter_SelectedNon3D_DoesNotDrawOrPickAtOrigin()
    {
        var renderer = CreateHeadlessRenderer();

        var sfx = new AssetSFX("NON_3D_SFX", Vector3.Zero, GameVersion.BFBB, AssetTemplate.SFX_OnEvent)
        {
            PlayIn3D = false,
            isSelected = true,
            InnerRadius = 2f,
            OuterRadius = 5f
        };

        var adapter = new SfxRenderAdapter(sfx);
        adapter.CalculateTransformation(renderer);

        Assert.False(adapter.ShouldDraw(renderer));
        Assert.Null(adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(0f, 0f, -5f), Vector3.UnitZ)));
        Assert.Null(adapter.GetIntersectionPosition(renderer, new Ray(Vector3.Zero, Vector3.UnitZ)));

        // Positional 3D SFX still honors selection override even when invisible
        sfx.PlayIn3D = true;
        sfx.isInvisible = true;
        adapter.CalculateTransformation(renderer);

        Assert.True(adapter.ShouldDraw(renderer));
        float? hit = adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(0f, 0f, -5f), Vector3.UnitZ));
        Assert.NotNull(hit);
        Assert.InRange(hit.Value, 2.95f, 3.05f);
    }

    [Fact]
    public void SfxRenderAdapter_GetDistanceFrom_UsesResolvedAttachedEntityPosition()
    {
        var attachTarget = new AssetPLYR("SFX_ATTACH_TARGET", new Vector3(100f, 0f, 0f), GameVersion.BFBB);
        var sfx = new AssetSFX("ATTACHED_LEGACY_SFX", Vector3.Zero, GameVersion.BFBB, AssetTemplate.SFX_OnRadius)
        {
            UseAttach = true,
            Attach = attachTarget.assetID,
            GetAttach = id => id == attachTarget.assetID ? attachTarget : null,
            InnerRadius = 2f,
            OuterRadius = 10f
        };

        var adapter = new SfxRenderAdapter(sfx);
        adapter.CalculateTransformation(null);

        // Camera at (110, 0, 0) is 10 units from attached target (100, 0, 0), minus innerRadius 2 => 8.
        float distance = adapter.GetDistanceFrom(new Vector3(110f, 0f, 0f));
        Assert.Equal(8f, distance, precision: 4);
    }

    [Fact]
    public void DupcRenderAdapter_GetIntersectionPosition_SyncsNpcFlagsWithoutPriorShouldDrawOrDraw()
    {
        var renderer = CreateHeadlessRenderer();

        var dupc = new AssetDUPC("TEST_DUPC", Vector3.Zero);
        dupc.NPC.Model = 0;

        var adapter = new DupcRenderAdapter(dupc);
        adapter.CalculateTransformation(renderer);

        var ray = new Ray(new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));

        // Visible and unselected: picking hits
        dupc.isInvisible = false;
        dupc.isSelected = false;
        Assert.NotNull(adapter.GetIntersectionPosition(renderer, ray));

        // Hide without calling ShouldDraw or Draw: picking must be blocked immediately
        dupc.isInvisible = true;
        dupc.isSelected = false;
        Assert.Null(adapter.GetIntersectionPosition(renderer, ray));
        Assert.True(dupc.NPC.isInvisible);
        Assert.False(dupc.NPC.isSelected);

        // Select hidden DUPC without calling ShouldDraw or Draw: picking must be allowed immediately
        dupc.isSelected = true;
        Assert.NotNull(adapter.GetIntersectionPosition(renderer, ray));
        Assert.True(dupc.NPC.isInvisible);
        Assert.True(dupc.NPC.isSelected);

        // Deselect hidden DUPC without calling ShouldDraw or Draw: picking must be blocked again
        dupc.isSelected = false;
        Assert.Null(adapter.GetIntersectionPosition(renderer, ray));
        Assert.True(dupc.NPC.isInvisible);
        Assert.False(dupc.NPC.isSelected);
    }
}
