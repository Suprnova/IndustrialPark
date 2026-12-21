using EvilHop.Assets;
using EvilHop.Primitives;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using IndustrialPark.Randomizer;
using SharpDX;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;
using EvilPhysical = EvilHop.Assets.Physical;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class EvilHopSpatialDynamicsAdaptersTests : IDisposable
{
    private static readonly GameVersion[] AllGames =
    [
        GameVersion.N100F,
        GameVersion.BFBB,
        GameVersion.Incredibles,
        GameVersion.TSSM,
        GameVersion.ROTU,
        GameVersion.Ratatouille
    ];

    private static readonly DynamicKind[] SevenSpatialDynamicKinds =
    [
        DynamicKind.TrainCar,
        DynamicKind.CarryingCarryableObject,
        DynamicKind.EffectSparkEmitter,
        DynamicKind.FlameEmitter,
        DynamicKind.HUDCompassObject,
        DynamicKind.IncrediblesIcon,
        DynamicKind.NPCCoverPoint
    ];

    private readonly string tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"IndustrialPark_SpatialDynaTests_{Guid.NewGuid():N}");

    public EvilHopSpatialDynamicsAdaptersTests()
    {
        AssetMetadataRegistration.EnsureRegistered();
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, recursive: true);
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
        AssetVisibilityState visibility = null,
        AssetRenderer assetRenderer = null,
        SceneStateService sceneState = null,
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

        SetField(renderer, "_widgetRenderer", widgetRenderer);
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.Visibility), visibility ?? new AssetVisibilityState());
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.SceneState), sceneState ?? new SceneStateService());
        renderer.Assets = assetRenderer ?? new AssetRenderer { PauseMatrixRecalculation = true };
        renderer.frustum = new BoundingFrustum(Matrix.OrthoLH(200f, 200f, -200f, 200f));
        renderer.Camera = new SharpCamera { FarPlane = 500f };
        renderer.Camera.SetPosition(cameraPosition ?? new Vector3(0f, 0f, 50f));
        return renderer;
    }

    private static (GameVersion Game, short Version) FindSupportedDynamic(DynamicKind kind)
    {
        foreach (var game in AllGames)
            for (short v = 1; v <= 32; v++)
                if (AssetSupport.Of(kind, game, v) == SupportState.Typed)
                    return (game, v);

        throw new InvalidOperationException($"No Typed support found for DynamicKind.{kind}.");
    }

    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.Incredibles, Platform platform = Platform.GameCube) =>
        new Archive(
            platform,
            game,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

    private static void AssertMatricesEqual(Matrix expected, Matrix actual, float tolerance = 1e-4f)
    {
        for (int row = 0; row < 4; row++)
            for (int col = 0; col < 4; col++)
                Assert.True(
                    MathF.Abs(expected[row, col] - actual[row, col]) <= tolerance,
                    $"Matrix mismatch at [{row},{col}]: expected {expected[row, col]}, actual {actual[row, col]}");
    }

    private static void AssertVectorsEqual(Vector3 expected, Vector3 actual, float tolerance = 1e-3f)
    {
        Assert.True(
            Vector3.Distance(expected, actual) <= tolerance,
            $"Vector mismatch: expected {expected}, actual {actual}");
    }

    private static void AssertNumVectorsEqual(NumVector3 expected, NumVector3 actual, float tolerance = 1e-3f)
    {
        Assert.True(
            NumVector3.Distance(expected, actual) <= tolerance,
            $"Vector mismatch: expected {expected}, actual {actual}");
    }

    private static void WriteSyntheticEvilHopHip(
        string outputPath,
        GameVersion game,
        Platform platform,
        IReadOnlyList<EvilAsset> assets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01");
        var records = new List<AssetRecord>(assets.Count);
        var assetIds = new List<uint>(assets.Count);
        foreach (var asset in assets)
        {
            var host = AssetHost.FromEvilHop(asset, game, platform);
            var record = host.ToAssetRecord();
            records.Add(record);
            assetIds.Add(record.AssetID);
        }

        var layers = new List<ArchiveLayerEntry>
        {
            new()
            {
                Type = LayerType.Default,
                AssetIds = assetIds
            }
        };
        var hipb = new ArchiveHipbMetadata
        {
            HasNoLayers = 0,
            ScoobyPlatform = platform,
            IncrediblesGame = game,
            LayerNames = []
        };

        var container = new ArchiveContainer(game, platform, package, records, layers, hipb);
        new EvilHopContainerAdapter().Save(container, outputPath, includeHipb: true);
    }

    private RandomizableArchive OpenRandomizable(string path, GameVersion game, Platform platform, int seed) =>
        RandomizableArchive.Open(
            path,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = game,
                KnownPlatform = platform
            },
            new Random(seed),
            tempRoot);

    [Fact]
    public void Policy_OptsInAllSevenSpatialDynamicKinds_AndCreatesTypedDefaults()
    {
        Assert.Equal(124, EvilHopStoragePolicy.OptInDynamicKinds.Count);

        foreach (DynamicKind kind in SevenSpatialDynamicKinds)
        {
            Assert.True(EvilHopStoragePolicy.IsOptInDynamicKind(kind), $"Expected DynamicKind.{kind} to be opted in.");
            Assert.True(EvilHopStoragePolicy.IsOptInKind(AssetKind.FromDynamic(kind)));

            var (game, _) = FindSupportedDynamic(kind);
            var record = new AssetRecord
            {
                AssetID = AssetRecord.BKDRHash($"DEFAULT_{kind}"),
                AssetName = $"DEFAULT_{kind}",
                AssetType = AssetType.Dynamic,
                AssetKind = AssetKind.FromDynamic(kind),
                Game = game,
                Platform = Platform.GameCube
            };

            Assert.True(
                EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(record, game, Platform.GameCube, out AssetRecord populated),
                $"Expected TryCreateDefaultEvilHopRecord to succeed for DynamicKind.{kind} in {game}.");
            Assert.NotNull(populated.Data);
            Assert.True(populated.Data.Length > 0);
            Assert.True(EvilHopStoragePolicy.ShouldStoreAsEvilHop(populated, game, Platform.GameCube));

            var host = AssetHost.FromRecord(populated, preferEvilHop: true);
            Assert.True(host.IsEvilHopBacked);
            Assert.NotNull(host.EvilHopAsset);
        }
    }

    [Fact]
    public void FlameEmitter_PreservesFormatProfileFlameEmitterHasSound_AcrossDefaultCreationAndRoundTrip()
    {
        // TSSM v4: never stores SoundId (4 bytes shorter than Incredibles v4)
        var tssmProfile = Serializer.Create(GameVersion.TSSM, Platform.GameCube).Profile;

        var tssmRecord = new AssetRecord
        {
            AssetID = AssetRecord.BKDRHash("FLAME_TSSM"),
            AssetName = "FLAME_TSSM",
            AssetType = AssetType.Dynamic,
            AssetKind = AssetKind.FromDynamic(DynamicKind.FlameEmitter),
            Game = GameVersion.TSSM,
            Platform = Platform.GameCube
        };
        Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(
            tssmRecord,
            GameVersion.TSSM,
            Platform.GameCube,
            out AssetRecord tssmPopulated,
            tssmProfile));

        var tssmHost = AssetHost.FromRecord(tssmPopulated, preferEvilHop: true, formatProfile: tssmProfile);
        var tssmFlame = Assert.IsType<FlameEmitterDynamicAsset>(tssmHost.EvilHopAsset);
        Assert.Equal((short)4, tssmFlame.Physical.Version);

        // Incredibles v4: FlameEmitterHasSound == true (4 bytes longer than TSSM v4)
        var incProfile = Serializer.Create(GameVersion.Incredibles, Platform.GameCube).Profile;
        Assert.True(incProfile.FlameEmitterHasSound);

        var incRecord = new AssetRecord
        {
            AssetID = AssetRecord.BKDRHash("FLAME_INC"),
            AssetName = "FLAME_INC",
            AssetType = AssetType.Dynamic,
            AssetKind = AssetKind.FromDynamic(DynamicKind.FlameEmitter),
            Game = GameVersion.Incredibles,
            Platform = Platform.GameCube
        };
        Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(
            incRecord,
            GameVersion.Incredibles,
            Platform.GameCube,
            out AssetRecord incPopulated,
            incProfile));

        var incHost = AssetHost.FromRecord(incPopulated, preferEvilHop: true, formatProfile: incProfile);
        var incFlame = Assert.IsType<FlameEmitterDynamicAsset>(incHost.EvilHopAsset);
        Assert.Equal((short)4, incFlame.Physical.Version);
        Assert.Equal(tssmPopulated.Data.Length + 4, incPopulated.Data.Length);

        // Round-trip with non-default Incredibles profile where FlameEmitterHasSound == false
        var protoProfile = incProfile with { FlameEmitterHasSound = false };
        Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(
            incRecord,
            GameVersion.Incredibles,
            Platform.GameCube,
            out AssetRecord protoPopulated,
            protoProfile));
        Assert.Equal(tssmPopulated.Data.Length, protoPopulated.Data.Length);

        var protoHost = AssetHost.FromRecord(protoPopulated, preferEvilHop: true, formatProfile: protoProfile);
        var protoFlame = Assert.IsType<FlameEmitterDynamicAsset>(protoHost.EvilHopAsset);
        protoFlame.Physical.Location = new NumVector3(10f, 20f, 30f);
        protoFlame.SoundId = new AssetId(0x12345678u);

        byte[] reserialized = AssetCodec.Write(protoFlame, protoProfile);
        Assert.Equal(tssmPopulated.Data.Length, reserialized.Length);
        var rereadHost = AssetHost.FromRecord(
            protoPopulated with { Data = reserialized, FileSize = reserialized.Length },
            preferEvilHop: true,
            formatProfile: protoProfile);
        var reread = Assert.IsType<FlameEmitterDynamicAsset>(rereadHost.EvilHopAsset);
        AssertNumVectorsEqual(new NumVector3(10f, 20f, 30f), reread.Physical.Location);
        Assert.Equal(0u, reread.SoundId.Value);

        // Round-trip Incredibles default profile preserves SoundId
        incFlame.SoundId = new AssetId(0xCAFEBABEu);
        byte[] incReserialized = AssetCodec.Write(incFlame, incProfile);
        Assert.Equal(incPopulated.Data.Length, incReserialized.Length);
        var incRereadHost = AssetHost.FromRecord(
            incPopulated with { Data = incReserialized, FileSize = incReserialized.Length },
            preferEvilHop: true,
            formatProfile: incProfile);
        var incReread = Assert.IsType<FlameEmitterDynamicAsset>(incRereadHost.EvilHopAsset);
        Assert.Equal(0xCAFEBABEu, incReread.SoundId.Value);
    }

    [Fact]
    public void RenderAdapters_EntityDynamics_ComputeWorldBoundingBoxPickExportAndModelIds()
    {
        var renderer = CreateHeadlessRenderer();

        var trainCar = new TrainCarDynamicAsset
        {
            Id = new AssetId(0x61000001u),
            Name = "TRAIN_CAR",
            Position = new NumVector3(5f, 2f, -3f),
            Angle = new NumVector3(MathUtil.DegreesToRadians(30f), MathUtil.DegreesToRadians(15f), MathUtil.DegreesToRadians(-10f)),
            Scale = new NumVector3(2f, 1.5f, 0.75f),
            ColorMultiplier = new Rgba(0.9f, 0.8f, 0.7f, 0.6f)
        };
        trainCar.Physical.ModelId = new AssetId(0x71000001u);
        var trainHost = AssetHost.FromEvilHop(trainCar, GameVersion.Incredibles, Platform.GameCube);

        var carryable = new CarryingCarryableObjectDynamicAsset
        {
            Id = new AssetId(0x61000002u),
            Name = "CARRYABLE_OBJ",
            Position = new NumVector3(-4f, 6f, 8f),
            Angle = new NumVector3(MathUtil.DegreesToRadians(-45f), MathUtil.DegreesToRadians(20f), MathUtil.DegreesToRadians(5f)),
            Scale = new NumVector3(1.25f, 1.25f, 1.25f),
            ColorMultiplier = new Rgba(0.5f, 0.6f, 0.7f, 1f)
        };
        carryable.Physical.ModelId = new AssetId(0x71000002u);
        var carryHost = AssetHost.FromEvilHop(carryable, GameVersion.Ratatouille, Platform.GameCube);

        foreach (var (host, pos, angle, scale, expectedModelId) in new (AssetHost, NumVector3, NumVector3, NumVector3, uint)[]
        {
            (trainHost, trainCar.Position, trainCar.Angle, trainCar.Scale, 0x71000001u),
            (carryHost, carryable.Position, carryable.Angle, carryable.Scale, 0x71000002u)
        })
        {
            var renderAdapter = Assert.IsType<EvilHopEnemySbRenderAdapter>(
                DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, renderer.Assets, archiveContext: null));
            var pickAdapter = DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, renderAdapter);
            Assert.Same(renderAdapter, pickAdapter);

            renderAdapter.CalculateTransformation(renderer);

            var expectedWorld = EntityRenderAdapterHelpers.ComputeEntityWorld(
                renderer,
                expectedModelId,
                new Vector3(scale.X, scale.Y, scale.Z),
                angle.X,
                angle.Y,
                angle.Z,
                new Vector3(pos.X, pos.Y, pos.Z));
            AssertMatricesEqual(expectedWorld, renderAdapter.World);

            var expectedBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, expectedModelId, expectedWorld);
            AssertVectorsEqual(expectedBox.Minimum, pickAdapter.GetBoundingBox().Minimum);
            AssertVectorsEqual(expectedBox.Maximum, pickAdapter.GetBoundingBox().Maximum);

            Assert.True(renderAdapter.ShouldDraw(renderer));
            Assert.Equal(
                Vector3.Distance(new Vector3(0f, 0f, 50f), new Vector3(pos.X, pos.Y, pos.Z)),
                renderAdapter.GetDistanceFrom(new Vector3(0f, 0f, 50f)),
                3);

            // Ray aimed at entity center hits fallback cube
            var center = new Vector3(pos.X, pos.Y, pos.Z);
            var hitRay = new Ray(center + new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));
            Assert.NotNull(pickAdapter.GetIntersectionPosition(renderer, hitRay));

            var missRay = new Ray(center + new Vector3(50f, 50f, 10f), new Vector3(0f, 0f, -1f));
            Assert.Null(pickAdapter.GetIntersectionPosition(renderer, missRay));

            // Referenced model IDs & exportable model
            var referencedModels = new List<uint>();
            renderAdapter.CollectReferencedModelIds(renderer.Assets, referencedModels);
            Assert.Equal([expectedModelId], referencedModels);

            Assert.True(renderAdapter.TryGetExportableModel(renderer.Assets, out uint exportModelId, out string exportName, out Matrix exportWorld));
            Assert.Equal(expectedModelId, exportModelId);
            Assert.Equal(host.AssetName, exportName);
            AssertMatricesEqual(expectedWorld, exportWorld);
        }

        // Guard: passing a non-IEntity dynamic throws ArgumentException
        var nonEntity = new EffectSparkEmitterDynamicAsset { Id = new AssetId(0x61000099u), Name = "NOT_ENTITY" };
        var nonEntityHost = AssetHost.FromEvilHop(nonEntity, GameVersion.Incredibles, Platform.GameCube);
        Assert.Throws<ArgumentException>((Action)(() => _ = new EvilHopEnemySbRenderAdapter(nonEntityHost, nonEntity)));
    }

    [Fact]
    public void RenderAdapters_CubeWidgetDynamics_ComputeWorldBoundingBoxPickAndDegreeRotationParity()
    {
        var visibility = new AssetVisibilityState();
        var renderer = CreateHeadlessRenderer(visibility: visibility);

        var spark = new EffectSparkEmitterDynamicAsset { Id = new AssetId(0x62000001u), Name = "SPARK" };
        spark.Physical.Position = new NumVector3(1f, 2f, 3f);
        var sparkHost = AssetHost.FromEvilHop(spark, GameVersion.Incredibles, Platform.GameCube);

        var flame = new FlameEmitterDynamicAsset { Id = new AssetId(0x62000002u), Name = "FLAME" };
        flame.Physical.Location = new NumVector3(4f, 5f, 6f);
        var flameHost = AssetHost.FromEvilHop(flame, GameVersion.Incredibles, Platform.GameCube);

        var compass = new HUDCompassObjectDynamicAsset { Id = new AssetId(0x62000003u), Name = "COMPASS" };
        compass.Physical.Location = new NumVector3(7f, 8f, 9f);
        var compassHost = AssetHost.FromEvilHop(compass, GameVersion.Incredibles, Platform.GameCube);

        var icon = new IncrediblesIconDynamicAsset { Id = new AssetId(0x62000004u), Name = "ICON" };
        icon.Physical.Position = new NumVector3(10f, 11f, 12f);
        icon.Physical.Yaw = 45f;
        icon.Physical.Pitch = 30f;
        icon.Physical.Roll = -15f;
        var iconHost = AssetHost.FromEvilHop(icon, GameVersion.Incredibles, Platform.GameCube);

        var cover = new NPCCoverPointDynamicAsset { Id = new AssetId(0x62000005u), Name = "COVER" };
        cover.Physical.Location = new NumVector3(13f, 14f, 15f);
        cover.Physical.DirectionYaw = -60f;
        cover.Physical.DirectionPitch = 10f;
        cover.Physical.DirectionRoll = 25f;
        var coverHost = AssetHost.FromEvilHop(cover, GameVersion.Incredibles, Platform.GameCube);

        // Position-only cubes
        foreach (var (host, pos, defaultHidden) in new (AssetHost, Vector3, bool)[]
        {
            (sparkHost, new Vector3(1f, 2f, 3f), false),
            (flameHost, new Vector3(4f, 5f, 6f), false),
            (compassHost, new Vector3(7f, 8f, 9f), true)
        })
        {
            var renderAdapter = Assert.IsType<EvilHopCubeDynaRenderAdapter>(
                DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, renderer.Assets, archiveContext: null));
            var pickAdapter = DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, renderAdapter);
            Assert.Same(renderAdapter, pickAdapter);

            renderAdapter.CalculateTransformation(renderer);

            Matrix expectedWorld = Matrix.Translation(pos);
            AssertMatricesEqual(expectedWorld, renderAdapter.World);

            BoundingBox expectedBox = RenderGeometryMath.CreateBoundingBox(renderer.cubeVertices, expectedWorld, 0.5f);
            AssertVectorsEqual(expectedBox.Minimum, pickAdapter.GetBoundingBox().Minimum);
            AssertVectorsEqual(expectedBox.Maximum, pickAdapter.GetBoundingBox().Maximum);
            Assert.True(renderAdapter.SpecialBlendMode(renderer));

            if (defaultHidden)
            {
                Assert.False(renderAdapter.ShouldDraw(renderer));
                visibility.SetHidden(DynamicKind.HUDCompassObject, false);
            }

            Assert.True(renderAdapter.ShouldDraw(renderer));
            var hitRay = new Ray(pos + new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));
            Assert.NotNull(pickAdapter.GetIntersectionPosition(renderer, hitRay));

            var missRay = new Ray(pos + new Vector3(50f, 50f, 10f), new Vector3(0f, 0f, -1f));
            Assert.Null(pickAdapter.GetIntersectionPosition(renderer, missRay));
        }

        // Degree-rotatable cubes (verify exact match with Matrix.RotationYawPitchRoll(DegreesToRadians(...)) * Translation)
        foreach (var (host, pos, yawDeg, pitchDeg, rollDeg) in new (AssetHost, Vector3, float, float, float)[]
        {
            (iconHost, new Vector3(10f, 11f, 12f), 45f, 30f, -15f),
            (coverHost, new Vector3(13f, 14f, 15f), -60f, 10f, 25f)
        })
        {
            var renderAdapter = Assert.IsType<EvilHopCubeDynaRenderAdapter>(
                DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, renderer.Assets, archiveContext: null));
            var pickAdapter = DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, renderAdapter);
            Assert.Same(renderAdapter, pickAdapter);

            renderAdapter.CalculateTransformation(renderer);

            Matrix expectedWorld = Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(yawDeg),
                MathUtil.DegreesToRadians(pitchDeg),
                MathUtil.DegreesToRadians(rollDeg)) * Matrix.Translation(pos);
            AssertMatricesEqual(expectedWorld, renderAdapter.World);

            BoundingBox expectedBox = RenderGeometryMath.CreateBoundingBox(renderer.cubeVertices, expectedWorld, 0.5f);
            AssertVectorsEqual(expectedBox.Minimum, pickAdapter.GetBoundingBox().Minimum);
            AssertVectorsEqual(expectedBox.Maximum, pickAdapter.GetBoundingBox().Maximum);

            Assert.True(renderAdapter.ShouldDraw(renderer));
            var hitRay = new Ray(pos + new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));
            Assert.NotNull(pickAdapter.GetIntersectionPosition(renderer, hitRay));
        }
    }

    [Fact]
    public void TransformAdapters_AllSevenKinds_SupportExpectedCapabilitiesAndAngleUnits()
    {
        // 1. Entity dynamics (Move / Rotate / Scale, Angle stored in radians)
        var trainCar = new TrainCarDynamicAsset
        {
            Id = new AssetId(0x63000001u),
            Name = "TRAIN",
            Position = new NumVector3(1f, 2f, 3f),
            Angle = new NumVector3(MathUtil.DegreesToRadians(30f), MathUtil.DegreesToRadians(45f), MathUtil.DegreesToRadians(60f)),
            Scale = new NumVector3(1f, 2f, 3f)
        };
        var carryable = new CarryingCarryableObjectDynamicAsset
        {
            Id = new AssetId(0x63000002u),
            Name = "CARRY",
            Position = new NumVector3(4f, 5f, 6f),
            Angle = new NumVector3(MathUtil.DegreesToRadians(-15f), MathUtil.DegreesToRadians(90f), MathUtil.DegreesToRadians(180f)),
            Scale = new NumVector3(2f, 2f, 2f)
        };

        foreach (var (host, readPos, readAngle, readScale) in new (AssetHost, Func<NumVector3>, Func<NumVector3>, Func<NumVector3>)[]
        {
            (AssetHost.FromEvilHop(trainCar, GameVersion.Incredibles, Platform.GameCube), () => trainCar.Position, () => trainCar.Angle, () => trainCar.Scale),
            (AssetHost.FromEvilHop(carryable, GameVersion.Ratatouille, Platform.GameCube), () => carryable.Position, () => carryable.Angle, () => carryable.Scale)
        })
        {
            var adapter = EvilHopAssetTransformAdapter.Create(host);
            Assert.NotNull(adapter);
            Assert.True(adapter.CanMove);
            Assert.True(adapter.CanRotate);
            Assert.True(adapter.CanScale);

            adapter.Position = new Vector3(10f, 20f, 30f);
            AssertNumVectorsEqual(new NumVector3(10f, 20f, 30f), readPos());
            AssertVectorsEqual(new Vector3(10f, 20f, 30f), adapter.Position);

            adapter.RotationEulerDegrees = new Vector3(90f, -45f, 30f);
            AssertNumVectorsEqual(
                new NumVector3(MathUtil.DegreesToRadians(90f), MathUtil.DegreesToRadians(-45f), MathUtil.DegreesToRadians(30f)),
                readAngle());
            AssertVectorsEqual(new Vector3(90f, -45f, 30f), adapter.RotationEulerDegrees);

            adapter.Scale = new Vector3(3f, 4f, 5f);
            AssertNumVectorsEqual(new NumVector3(3f, 4f, 5f), readScale());
            AssertVectorsEqual(new Vector3(3f, 4f, 5f), adapter.Scale);
        }

        // 2. Position-only cube dynamics (Move only)
        var spark = new EffectSparkEmitterDynamicAsset { Id = new AssetId(0x63000003u), Name = "SPARK" };
        var flame = new FlameEmitterDynamicAsset { Id = new AssetId(0x63000004u), Name = "FLAME" };
        var compass = new HUDCompassObjectDynamicAsset { Id = new AssetId(0x63000005u), Name = "COMPASS" };

        foreach (var (host, readPos) in new (AssetHost, Func<NumVector3>)[]
        {
            (AssetHost.FromEvilHop(spark, GameVersion.Incredibles, Platform.GameCube), () => spark.Physical.Position),
            (AssetHost.FromEvilHop(flame, GameVersion.Incredibles, Platform.GameCube), () => flame.Physical.Location),
            (AssetHost.FromEvilHop(compass, GameVersion.Incredibles, Platform.GameCube), () => compass.Physical.Location)
        })
        {
            var adapter = EvilHopAssetTransformAdapter.Create(host);
            Assert.NotNull(adapter);
            Assert.True(adapter.CanMove);
            Assert.False(adapter.CanRotate);
            Assert.False(adapter.CanScale);

            adapter.Position = new Vector3(11f, 22f, 33f);
            AssertNumVectorsEqual(new NumVector3(11f, 22f, 33f), readPos());
            AssertVectorsEqual(new Vector3(11f, 22f, 33f), adapter.Position);
        }

        // 3. Degree-rotatable cube dynamics (Move / Rotate in exact degrees, no Scale)
        var icon = new IncrediblesIconDynamicAsset { Id = new AssetId(0x63000006u), Name = "ICON" };
        var iconAdapter = EvilHopAssetTransformAdapter.Create(
            AssetHost.FromEvilHop(icon, GameVersion.Incredibles, Platform.GameCube));
        Assert.NotNull(iconAdapter);
        Assert.True(iconAdapter.CanMove);
        Assert.True(iconAdapter.CanRotate);
        Assert.False(iconAdapter.CanScale);
        iconAdapter.Position = new Vector3(7f, 8f, 9f);
        iconAdapter.RotationEulerDegrees = new Vector3(120f, -35f, 15f);
        AssertNumVectorsEqual(new NumVector3(7f, 8f, 9f), icon.Physical.Position);
        Assert.Equal(120f, icon.Physical.Yaw, 4);
        Assert.Equal(-35f, icon.Physical.Pitch, 4);
        Assert.Equal(15f, icon.Physical.Roll, 4);
        AssertVectorsEqual(new Vector3(120f, -35f, 15f), iconAdapter.RotationEulerDegrees);

        var cover = new NPCCoverPointDynamicAsset { Id = new AssetId(0x63000007u), Name = "COVER" };
        var coverAdapter = EvilHopAssetTransformAdapter.Create(
            AssetHost.FromEvilHop(cover, GameVersion.Incredibles, Platform.GameCube));
        Assert.NotNull(coverAdapter);
        Assert.True(coverAdapter.CanMove);
        Assert.True(coverAdapter.CanRotate);
        Assert.False(coverAdapter.CanScale);
        coverAdapter.Position = new Vector3(-3f, 4f, -5f);
        coverAdapter.RotationEulerDegrees = new Vector3(270f, 12.5f, -40f);
        AssertNumVectorsEqual(new NumVector3(-3f, 4f, -5f), cover.Physical.Location);
        Assert.Equal(270f, cover.Physical.DirectionYaw, 4);
        Assert.Equal(12.5f, cover.Physical.DirectionPitch, 4);
        Assert.Equal(-40f, cover.Physical.DirectionRoll, 4);
        AssertVectorsEqual(new Vector3(270f, 12.5f, -40f), coverAdapter.RotationEulerDegrees);
    }

    [Fact]
    public void ScaleHandlers_AllSevenKinds_ScaleWorldPositionsByNumFactor()
    {
        var archive = CreateHeadlessArchive();
        var dynamicHandler = new EvilHopDynamicScaleHandler();
        var effectHandler = new EvilHopEffectScaleHandler();
        var factor = new Vector3(2f, 3f, 4f);
        var context = new EvilHopScaleContext(
            Factor: factor,
            NumFactor: new NumVector3(factor.X, factor.Y, factor.Z),
            SingleFactor: 3f,
            BakeEntityUnproportionalScales: false,
            BakeNpcsVilScales: false,
            Host: HeadlessArchiveHost.Instance);

        var trainCar = new TrainCarDynamicAsset { Id = new AssetId(1), Position = new NumVector3(1f, 2f, 3f) };
        var carryable = new CarryingCarryableObjectDynamicAsset { Id = new AssetId(2), Position = new NumVector3(2f, 3f, 4f) };
        var compass = new HUDCompassObjectDynamicAsset { Id = new AssetId(3) };
        compass.Physical.Location = new NumVector3(3f, 4f, 5f);
        var icon = new IncrediblesIconDynamicAsset { Id = new AssetId(4) };
        icon.Physical.Position = new NumVector3(4f, 5f, 6f);
        var cover = new NPCCoverPointDynamicAsset { Id = new AssetId(5) };
        cover.Physical.Location = new NumVector3(5f, 6f, 7f);

        foreach (var (asset, readPos, expected) in new (EvilAsset, Func<NumVector3>, NumVector3)[]
        {
            (trainCar, () => trainCar.Position, new NumVector3(2f, 6f, 12f)),
            (carryable, () => carryable.Position, new NumVector3(4f, 9f, 16f)),
            (compass, () => compass.Physical.Location, new NumVector3(6f, 12f, 20f)),
            (icon, () => icon.Physical.Position, new NumVector3(8f, 15f, 24f)),
            (cover, () => cover.Physical.Location, new NumVector3(10f, 18f, 28f))
        })
        {
            var host = AssetHost.FromEvilHop(asset, GameVersion.Incredibles, Platform.GameCube);
            Assert.True(dynamicHandler.CanScale(archive, host));
            Assert.False(effectHandler.CanScale(archive, host));
            Assert.True(dynamicHandler.TryApplyScale(host, context));
            AssertNumVectorsEqual(expected, readPos());
        }

        var spark = new EffectSparkEmitterDynamicAsset { Id = new AssetId(6) };
        spark.Physical.Position = new NumVector3(6f, 7f, 8f);
        var flame = new FlameEmitterDynamicAsset { Id = new AssetId(7) };
        flame.Physical.Location = new NumVector3(7f, 8f, 9f);

        foreach (var (asset, readPos, expected) in new (EvilAsset, Func<NumVector3>, NumVector3)[]
        {
            (spark, () => spark.Physical.Position, new NumVector3(12f, 21f, 32f)),
            (flame, () => flame.Physical.Location, new NumVector3(14f, 24f, 36f))
        })
        {
            var host = AssetHost.FromEvilHop(asset, GameVersion.Incredibles, Platform.GameCube);
            Assert.True(effectHandler.CanScale(archive, host));
            Assert.False(dynamicHandler.CanScale(archive, host));
            Assert.True(effectHandler.TryApplyScale(host, context));
            AssertNumVectorsEqual(expected, readPos());
        }
    }

    [Fact]
    public void SelfIdSync_TrainCarAndCarryingCarryableObject_SyncCaptureAndRestoreEntityBaseId()
    {
        var trainCar = new TrainCarDynamicAsset { Id = new AssetId(0x11111111u), Name = "TRAIN" };
        trainCar.Physical.EntityBaseId = new AssetId(0xAAAAAAAAu);
        var trainSnap = EvilHopSelfIdSync.Capture(trainCar);
        Assert.Equal(new AssetId(0xAAAAAAAAu), trainSnap.EntityBaseId);

        EvilHopSelfIdSync.Sync(trainCar, new AssetId(0x22222222u));
        Assert.Equal(new AssetId(0x22222222u), trainCar.Physical.BaseId);
        Assert.Equal(new AssetId(0x22222222u), trainCar.Physical.EntityBaseId);

        EvilHopSelfIdSync.Restore(trainCar, in trainSnap);
        Assert.Equal(new AssetId(0xAAAAAAAAu), trainCar.Physical.EntityBaseId);

        var carryable = new CarryingCarryableObjectDynamicAsset { Id = new AssetId(0x33333333u), Name = "CARRY" };
        carryable.Physical.EntityBaseId = new AssetId(0xBBBBBBBBu);
        var carrySnap = EvilHopSelfIdSync.Capture(carryable);
        Assert.Equal(new AssetId(0xBBBBBBBBu), carrySnap.EntityBaseId);

        EvilHopSelfIdSync.Sync(carryable, new AssetId(0x44444444u));
        Assert.Equal(new AssetId(0x44444444u), carryable.Physical.BaseId);
        Assert.Equal(new AssetId(0x44444444u), carryable.Physical.EntityBaseId);

        EvilHopSelfIdSync.Restore(carryable, in carrySnap);
        Assert.Equal(new AssetId(0xBBBBBBBBu), carryable.Physical.EntityBaseId);
    }

    [Fact]
    public void MetadataRules_PhysicalBrowsable_HidesEntityBaseIds_AndShowsSparkCount()
    {
        static PropertyDescriptorCollection GetPhysicalSubProps(EvilAsset asset)
        {
            ICustomTypeDescriptor descriptor = DynamicTypeDescriptor.Create(asset);
            var physicalProp = descriptor.GetProperties()["Physical"];
            Assert.NotNull(physicalProp);
            Assert.True(physicalProp.IsBrowsable);
            var converter = Assert.IsType<EvilHopPhysicalTypeConverter>(physicalProp.Converter);
            var subProps = converter.GetProperties(context: null, physicalProp.GetValue(asset), attributes: null);
            Assert.NotNull(subProps);
            return subProps;
        }

        // TrainCar & CarryingCarryableObject hide EntityBaseId
        var trainSubProps = GetPhysicalSubProps(new TrainCarDynamicAsset());
        Assert.Null(trainSubProps[nameof(EvilPhysical.ITrainCarDynamicAsset.EntityBaseId)]);

        var carrySubProps = GetPhysicalSubProps(new CarryingCarryableObjectDynamicAsset());
        Assert.Null(carrySubProps[nameof(EvilPhysical.ICarryingCarryableObjectDynamicAsset.EntityBaseId)]);

        // EffectSparkEmitter exposes SparkCount
        var sparkSubProps = GetPhysicalSubProps(new EffectSparkEmitterDynamicAsset());
        Assert.NotNull(sparkSubProps[nameof(EvilPhysical.IEffectSparkEmitterDynamicAsset.SparkCount)]);

        // Remaining four spatial dynamics have browsable Physical descriptors
        _ = GetPhysicalSubProps(new FlameEmitterDynamicAsset());
        _ = GetPhysicalSubProps(new HUDCompassObjectDynamicAsset());
        _ = GetPhysicalSubProps(new IncrediblesIconDynamicAsset());
        _ = GetPhysicalSubProps(new NPCCoverPointDynamicAsset());
    }

    [Fact]
    public void DisplayMetadata_FormatInfo_MatchesExpectedFieldsForAllSevenKinds()
    {
        static string FormatId(uint id) => $"ID:{id:X8}";

        var trainCar = new TrainCarDynamicAsset { Id = new AssetId(1) };
        trainCar.Physical.ModelId = new AssetId(0x10000001u);
        Assert.Equal("ID:10000001", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(trainCar, GameVersion.Incredibles, Platform.GameCube), FormatId));

        var carryable = new CarryingCarryableObjectDynamicAsset { Id = new AssetId(2) };
        carryable.Physical.ModelId = new AssetId(0x10000002u);
        Assert.Equal("ID:10000002", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(carryable, GameVersion.Ratatouille, Platform.GameCube), FormatId));

        var compass = new HUDCompassObjectDynamicAsset { Id = new AssetId(3), ObjectId = new AssetId(0x10000003u) };
        Assert.Equal("ID:10000003", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(compass, GameVersion.Incredibles, Platform.GameCube), FormatId));

        var cover = new NPCCoverPointDynamicAsset { Id = new AssetId(4), ObjectId = new AssetId(0x10000004u) };
        Assert.Equal("ID:10000004", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(cover, GameVersion.Incredibles, Platform.GameCube), FormatId));

        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(new EffectSparkEmitterDynamicAsset { Id = new AssetId(5) }, GameVersion.Incredibles, Platform.GameCube), FormatId));
        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(new FlameEmitterDynamicAsset { Id = new AssetId(6) }, GameVersion.Incredibles, Platform.GameCube), FormatId));
        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(new IncrediblesIconDynamicAsset { Id = new AssetId(7) }, GameVersion.Incredibles, Platform.GameCube), FormatId));
    }

    [Fact]
    public void VisibilityState_IncludesCarryingCarryableObjectVisible_AndKeepsHUDCompassObjectHidden()
    {
        var state = new AssetVisibilityState();

        Assert.Contains((AssetKind)DynamicKind.CarryingCarryableObject, AssetVisibilityState.DefaultAssetKinds);
        Assert.True(state.Contains(DynamicKind.CarryingCarryableObject));
        Assert.False(state.IsHidden(DynamicKind.CarryingCarryableObject));

        Assert.True(state.Contains(DynamicKind.HUDCompassObject));
        Assert.True(state.IsHidden(DynamicKind.HUDCompassObject));

        foreach (DynamicKind kind in SevenSpatialDynamicKinds)
            Assert.True(state.Contains(kind), $"Expected AssetVisibilityState to contain DynamicKind.{kind}.");
    }

    [Fact]
    public void Randomizer_ShufflePlaceableDynaColors_MutatesTrainCarPreservingAlpha_AndSkipsCarryingCarryableObject()
    {
        // Incredibles archive with TrainCarDynamicAsset -> RGB mutated, Alpha preserved
        var trainPath = Path.Combine(tempRoot, "inc_train.hip");
        var trainCar = new TrainCarDynamicAsset
        {
            Id = new AssetId(AssetRecord.BKDRHash("TRAIN_CAR_01")),
            Name = "TRAIN_CAR_01",
            ColorMultiplier = new Rgba(0f, 0f, 0f, 0.65f)
        };
        trainCar.Physical.Version = FindSupportedDynamic(DynamicKind.TrainCar).Version;
        EvilHopSelfIdSync.Sync(trainCar, trainCar.Id);

        WriteSyntheticEvilHopHip(trainPath, GameVersion.Incredibles, Platform.GameCube, [trainCar]);
        var trainArchive = OpenRandomizable(trainPath, GameVersion.Incredibles, Platform.GameCube, seed: 2025);
        var trainHost = trainArchive.GetAssetHost(trainCar.Id.Value);
        Assert.True(trainHost.IsEvilHopBacked);
        Assert.IsType<TrainCarDynamicAsset>(trainHost.EvilHopAsset);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Colors = true;
        settings.brightColors = true;
        settings.strongColors = false;

        Assert.True(trainArchive.Randomize(settings));
        var updatedTrain = Assert.IsType<TrainCarDynamicAsset>(trainArchive.GetAssetHost(trainCar.Id.Value).EvilHopAsset);
        Assert.InRange(updatedTrain.ColorMultiplier.R, 0.5f, 1.0f);
        Assert.InRange(updatedTrain.ColorMultiplier.G, 0.5f, 1.0f);
        Assert.InRange(updatedTrain.ColorMultiplier.B, 0.5f, 1.0f);
        Assert.Equal(0.65f, updatedTrain.ColorMultiplier.A, 4);

        // Ratatouille archive with CarryingCarryableObjectDynamicAsset -> NOT shuffled
        var carryPath = Path.Combine(tempRoot, "rats_carryable.hip");
        var carryable = new CarryingCarryableObjectDynamicAsset
        {
            Id = new AssetId(AssetRecord.BKDRHash("CARRYABLE_01")),
            Name = "CARRYABLE_01",
            ColorMultiplier = new Rgba(0.12f, 0.23f, 0.34f, 0.77f)
        };
        carryable.Physical.Version = FindSupportedDynamic(DynamicKind.CarryingCarryableObject).Version;
        EvilHopSelfIdSync.Sync(carryable, carryable.Id);

        WriteSyntheticEvilHopHip(carryPath, GameVersion.Ratatouille, Platform.GameCube, [carryable]);
        var carryArchive = OpenRandomizable(carryPath, GameVersion.Ratatouille, Platform.GameCube, seed: 2025);
        var carryHost = carryArchive.GetAssetHost(carryable.Id.Value);
        Assert.True(carryHost.IsEvilHopBacked);
        Assert.IsType<CarryingCarryableObjectDynamicAsset>(carryHost.EvilHopAsset);

        carryArchive.Randomize(settings);
        var unchangedCarry = Assert.IsType<CarryingCarryableObjectDynamicAsset>(carryArchive.GetAssetHost(carryable.Id.Value).EvilHopAsset);
        Assert.Equal(0.12f, unchangedCarry.ColorMultiplier.R, 4);
        Assert.Equal(0.23f, unchangedCarry.ColorMultiplier.G, 4);
        Assert.Equal(0.34f, unchangedCarry.ColorMultiplier.B, 4);
        Assert.Equal(0.77f, unchangedCarry.ColorMultiplier.A, 4);
    }

    [Fact]
    public void HostLookups_AllSevenSpatialDynamics_ResolveWorldPositionLegacyAttachAndSfxAttachment()
    {
        var trainCar = new TrainCarDynamicAsset
        {
            Id = new AssetId(0x64000001u),
            Name = "WAVE4A_TRAIN_CAR",
            Position = new NumVector3(1.5f, 2.5f, 3.5f)
        };
        var carryable = new CarryingCarryableObjectDynamicAsset
        {
            Id = new AssetId(0x64000002u),
            Name = "WAVE4A_CARRYABLE",
            Position = new NumVector3(-4.25f, 5.5f, -6.75f)
        };
        var spark = new EffectSparkEmitterDynamicAsset
        {
            Id = new AssetId(0x64000003u),
            Name = "WAVE4A_SPARK"
        };
        spark.Physical.Position = new NumVector3(7.125f, -8.25f, 9.5f);

        var flame = new FlameEmitterDynamicAsset
        {
            Id = new AssetId(0x64000004u),
            Name = "WAVE4A_FLAME"
        };
        flame.Physical.Location = new NumVector3(10.5f, 11.75f, -12.25f);

        var compass = new HUDCompassObjectDynamicAsset
        {
            Id = new AssetId(0x64000005u),
            Name = "WAVE4A_COMPASS"
        };
        compass.Physical.Location = new NumVector3(-13.5f, -14.25f, 15.75f);

        var icon = new IncrediblesIconDynamicAsset
        {
            Id = new AssetId(0x64000006u),
            Name = "WAVE4A_ICON"
        };
        icon.Physical.Position = new NumVector3(16.25f, 17.5f, 18.75f);

        var cover = new NPCCoverPointDynamicAsset
        {
            Id = new AssetId(0x64000007u),
            Name = "WAVE4A_COVER"
        };
        cover.Physical.Location = new NumVector3(-19.5f, 20.25f, -21.75f);

        (AssetHost Host, NumVector3 ExpectedPosition)[] spatialTargets =
        [
            (AssetHost.FromEvilHop(trainCar, GameVersion.Incredibles, Platform.GameCube), new NumVector3(1.5f, 2.5f, 3.5f)),
            (AssetHost.FromEvilHop(carryable, GameVersion.Ratatouille, Platform.GameCube), new NumVector3(-4.25f, 5.5f, -6.75f)),
            (AssetHost.FromEvilHop(spark, GameVersion.Incredibles, Platform.GameCube), new NumVector3(7.125f, -8.25f, 9.5f)),
            (AssetHost.FromEvilHop(flame, GameVersion.Incredibles, Platform.GameCube), new NumVector3(10.5f, 11.75f, -12.25f)),
            (AssetHost.FromEvilHop(compass, GameVersion.Incredibles, Platform.GameCube), new NumVector3(-13.5f, -14.25f, 15.75f)),
            (AssetHost.FromEvilHop(icon, GameVersion.Incredibles, Platform.GameCube), new NumVector3(16.25f, 17.5f, 18.75f)),
            (AssetHost.FromEvilHop(cover, GameVersion.Incredibles, Platform.GameCube), new NumVector3(-19.5f, 20.25f, -21.75f))
        ];

        // 1. Direct world-position extraction and legacy attach proxy resolution
        foreach (var (host, expectedPos) in spatialTargets)
        {
            Assert.True(EvilHopHostLookups.TryExtractWorldPosition(host, out NumVector3 extracted));
            Assert.Equal(expectedPos, extracted);

            var legacyAttach = Assert.IsType<AssetMRKR>(EvilHopHostLookups.ResolveLegacyAttachAsset(host));
            Assert.Equal(host.AssetID, legacyAttach.assetID);
            Assert.Equal(expectedPos.X, (float)legacyAttach.PositionX, 4);
            Assert.Equal(expectedPos.Y, (float)legacyAttach.PositionY, 4);
            Assert.Equal(expectedPos.Z, (float)legacyAttach.PositionZ, 4);
        }

        // 2. ArchiveSubscriber-wired SFX attachment lookup and EvilHopSoundTransformAdapter behavior
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.Incredibles,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: true,
            host: HeadlessArchiveHost.Instance);
        int layer = archive.AddLayer(LayerType.Default);

        foreach (var (host, _) in spatialTargets)
            archive.AddNewAssetHost(host, layer);

        var nonSpatial = new TaskBoxDynamicAsset
        {
            Id = new AssetId(0x64000090u),
            Name = "WAVE4A_NON_SPATIAL"
        };
        var nonSpatialHost = AssetHost.FromEvilHop(nonSpatial, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(nonSpatialHost, layer);

        var rawSfxPos = new NumVector3(100f, 200f, 300f);
        var sfx = new SoundFXAsset
        {
            Id = new AssetId(0x64000099u),
            Name = "WAVE4A_ATTACHED_SFX",
            Position = rawSfxPos,
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(spatialTargets[0].Host.AssetID),
            InnerRadius = 2f,
            OuterRadius = 8f
        };
        var sfxHost = AssetHost.FromEvilHop(sfx, GameVersion.Incredibles, Platform.GameCube);
        archive.AddNewAssetHost(sfxHost, layer);

        var soundAdapter = Assert.IsType<EvilHopSoundTransformAdapter>(EvilHopAssetTransformAdapter.Create(sfxHost));

        foreach (var (host, expectedPos) in spatialTargets)
        {
            Assert.True(EvilHopHostLookups.TryGetAttachPosition(sfxHost, host.AssetID, out NumVector3 attachedPos));
            Assert.Equal(expectedPos, attachedPos);

            sfx.AttachId = new AssetId(host.AssetID);
            Assert.False(soundAdapter.CanMove);
            AssertVectorsEqual(new Vector3(expectedPos.X, expectedPos.Y, expectedPos.Z), soundAdapter.GetScaleGizmoPosition());
        }

        // 3. Non-spatial dynamic and missing attach ID remain unresolved and leave SFX movable at raw coordinates
        Assert.False(EvilHopHostLookups.TryExtractWorldPosition(nonSpatialHost, out _));
        Assert.Null(EvilHopHostLookups.ResolveLegacyAttachAsset(nonSpatialHost));
        Assert.False(EvilHopHostLookups.TryGetAttachPosition(sfxHost, nonSpatialHost.AssetID, out _));

        sfx.AttachId = new AssetId(nonSpatialHost.AssetID);
        Assert.True(soundAdapter.CanMove);
        AssertVectorsEqual(new Vector3(rawSfxPos.X, rawSfxPos.Y, rawSfxPos.Z), soundAdapter.GetScaleGizmoPosition());

        const uint missingAttachId = 0x64FFFFFFu;
        Assert.False(EvilHopHostLookups.TryGetAttachPosition(sfxHost, missingAttachId, out _));
        sfx.AttachId = new AssetId(missingAttachId);
        Assert.True(soundAdapter.CanMove);
        AssertVectorsEqual(new Vector3(rawSfxPos.X, rawSfxPos.Y, rawSfxPos.Z), soundAdapter.GetScaleGizmoPosition());
    }
}
