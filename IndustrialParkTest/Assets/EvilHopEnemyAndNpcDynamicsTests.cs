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
using IndustrialPark.AssetEditors;
using IndustrialPark.Rendering;
using EvilAsset = EvilHop.Assets.Asset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.Assets;

[Collection("Asset reference display")]
public sealed class EvilHopEnemyAndNpcDynamicsTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_enemy_npc_{Guid.NewGuid():N}");

    public EvilHopEnemyAndNpcDynamicsTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    private static readonly GameVersion[] AllGames =
    [
        GameVersion.N100F,
        GameVersion.BFBB,
        GameVersion.Incredibles,
        GameVersion.TSSM,
        GameVersion.ROTU,
        GameVersion.Ratatouille
    ];

    private static readonly DynamicKind[] EnemyIN2Kinds =
    [
        DynamicKind.EnemyIN2Bomber,
        DynamicKind.EnemyIN2BossUnderminerDrill,
        DynamicKind.EnemyIN2BossUnderminerUM,
        DynamicKind.EnemyIN2Chicken,
        DynamicKind.EnemyIN2Driller,
        DynamicKind.EnemyIN2Enforcer,
        DynamicKind.EnemyIN2Humanoid,
        DynamicKind.EnemyIN2RobotTank,
        DynamicKind.EnemyIN2Scientist,
        DynamicKind.EnemyIN2Shooter
    ];

    private static readonly DynamicKind[] EnemyRATSKinds =
    [
        DynamicKind.EnemyRATSLeftArm,
        DynamicKind.EnemyRATSRightArm,
        DynamicKind.EnemyRATSSwarmBug,
        DynamicKind.EnemyRATSSwarmOwl,
        DynamicKind.EnemyRATSThief,
        DynamicKind.EnemyRATSWaiter
    ];

    private static readonly DynamicKind[] NonRenderedNpcKinds =
    [
        DynamicKind.EnemyNPCGate,
        DynamicKind.EnemyNPCWalls
    ];

    private static readonly DynamicKind[] All18EnemyAndNpcKinds =
    [
        .. EnemyIN2Kinds,
        .. EnemyRATSKinds,
        .. NonRenderedNpcKinds
    ];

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

    private static SharpRenderer CreateHeadlessRenderer(AssetRenderer assetRenderer = null)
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
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.SceneState), new SceneStateService());
        renderer.Assets = assetRenderer ?? new AssetRenderer { PauseMatrixRecalculation = true };
        renderer.frustum = new BoundingFrustum(Matrix.OrthoLH(200f, 200f, -200f, 200f));
        renderer.Camera = new SharpCamera { FarPlane = 500f };
        renderer.Camera.SetPosition(new Vector3(0f, 0f, 50f));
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

    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.ROTU, Platform platform = Platform.GameCube) =>
        new Archive(
            platform,
            game,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

    private static DynamicAsset CreateEnemyInstance(DynamicKind kind, uint id, NumVector3 position)
    {
        DynamicAsset asset = kind switch
        {
            DynamicKind.EnemyIN2Bomber => new EnemyIN2BomberDynamicAsset(),
            DynamicKind.EnemyIN2BossUnderminerDrill => new EnemyIN2BossUnderminerDrillDynamicAsset(),
            DynamicKind.EnemyIN2BossUnderminerUM => new EnemyIN2BossUnderminerUMDynamicAsset(),
            DynamicKind.EnemyIN2Chicken => new EnemyIN2ChickenDynamicAsset(),
            DynamicKind.EnemyIN2Driller => new EnemyIN2DrillerDynamicAsset(),
            DynamicKind.EnemyIN2Enforcer => new EnemyIN2EnforcerDynamicAsset(),
            DynamicKind.EnemyIN2Humanoid => new EnemyIN2HumanoidDynamicAsset(),
            DynamicKind.EnemyIN2RobotTank => new EnemyIN2RobotTankDynamicAsset(),
            DynamicKind.EnemyIN2Scientist => new EnemyIN2ScientistDynamicAsset(),
            DynamicKind.EnemyIN2Shooter => new EnemyIN2ShooterDynamicAsset(),
            DynamicKind.EnemyRATSLeftArm => new EnemyRATSLeftArmDynamicAsset(),
            DynamicKind.EnemyRATSRightArm => new EnemyRATSRightArmDynamicAsset(),
            DynamicKind.EnemyRATSSwarmBug => new EnemyRATSSwarmBugDynamicAsset(),
            DynamicKind.EnemyRATSSwarmOwl => new EnemyRATSSwarmOwlDynamicAsset(),
            DynamicKind.EnemyRATSThief => new EnemyRATSThiefDynamicAsset(),
            DynamicKind.EnemyRATSWaiter => new EnemyRATSWaiterDynamicAsset(),
            DynamicKind.EnemyNPCGate => new EnemyNPCGateDynamicAsset(),
            DynamicKind.EnemyNPCWalls => new EnemyNPCWallsDynamicAsset(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        asset.Id = new AssetId(id);
        asset.Name = $"TEST_{kind}";
        if (asset is EnemyIN2DynamicAsset in2)
        {
            in2.Position = position;
            in2.Angle = new NumVector3(0.25f, 0.5f, -0.15f);
            in2.Scale = new NumVector3(1.5f, 2f, 0.75f);
            in2.ColorMultiplier = new Rgba(0.2f, 0.4f, 0.6f, 0.85f);
        }
        else if (asset is EnemyRATSDynamicAsset rats)
        {
            rats.Position = position;
            rats.Angle = new NumVector3(0.25f, 0.5f, -0.15f);
            rats.Scale = new NumVector3(1.5f, 2f, 0.75f);
            rats.ColorMultiplier = new Rgba(0.2f, 0.4f, 0.6f, 0.85f);
        }

        return asset;
    }

    [Fact]
    public void Policy_OptsInAll18EnemyAndNpcKinds_CreatesTypedDefaults_AndExcludesUnknown3()
    {
        Assert.Equal(124, EvilHopStoragePolicy.OptInDynamicKinds.Count);

        foreach (DynamicKind kind in All18EnemyAndNpcKinds)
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
                EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(record, game, Platform.GameCube, out var populated),
                $"Expected default EvilHop record creation for DynamicKind.{kind} in {game}.");
            Assert.NotNull(populated);
            Assert.NotEmpty(populated.Data);

            var host = AssetHost.FromRecord(populated, preferEvilHop: true);
            Assert.True(host.IsEvilHopBacked);
            Assert.IsAssignableFrom<DynamicAsset>(host.EvilHopAsset);
        }

        // DynaEnemyIN2Rat (DynamicKind.Unknown3) remains untyped in EvilHop v0.9.0 and must stay on legacy storage.
        Assert.False(EvilHopStoragePolicy.IsOptInDynamicKind(DynamicKind.Unknown3));
        Assert.False(EvilHopStoragePolicy.IsOptInKind(AssetKind.FromDynamic(DynamicKind.Unknown3)));
    }

    [Fact]
    public void RenderAdapterFactory_CreatesSharedAdapterForAll16SpatialEnemies_AndNullForNpcHelpers()
    {
        var renderer = CreateHeadlessRenderer();
        uint nextId = 0x31000001u;

        foreach (DynamicKind kind in EnemyIN2Kinds.Concat(EnemyRATSKinds))
        {
            var (game, _) = FindSupportedDynamic(kind);
            var asset = CreateEnemyInstance(kind, nextId++, new NumVector3(3f, 4f, 5f));
            var host = AssetHost.FromEvilHop(asset, game, Platform.GameCube);

            var renderAdapter = DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, renderer.Assets, archiveContext: null);
            Assert.IsType<EvilHopEnemySbRenderAdapter>(renderAdapter);

            var pickAdapter = DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, renderAdapter);
            Assert.Same(renderAdapter, pickAdapter);

            renderAdapter.CalculateTransformation(renderer);
            Assert.Equal(host.AssetID, renderAdapter.AssetID);
            Assert.Same(host, renderAdapter.TargetAsset);
            Assert.Equal(Vector3.Distance(Vector3.Zero, new Vector3(3f, 4f, 5f)), renderAdapter.GetDistanceFrom(Vector3.Zero), 4);
        }

        foreach (DynamicKind kind in NonRenderedNpcKinds)
        {
            var (game, _) = FindSupportedDynamic(kind);
            var asset = CreateEnemyInstance(kind, nextId++, NumVector3.Zero);
            var host = AssetHost.FromEvilHop(asset, game, Platform.GameCube);

            Assert.Null(DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, renderer.Assets, archiveContext: null));
        }
    }

    [Fact]
    public void SharedEnemyRenderAdapter_ComputesWorldBoundsPickAndExport_MatchingLegacyDynaEnemy()
    {
        var renderer = CreateHeadlessRenderer();

        var in2 = new EnemyIN2BomberDynamicAsset
        {
            Id = new AssetId(0x41000001u),
            Name = "IN2_BOMBER",
            Position = new NumVector3(2f, 3f, 4f),
            Angle = new NumVector3(MathUtil.DegreesToRadians(35f), MathUtil.DegreesToRadians(15f), MathUtil.DegreesToRadians(-10f)),
            Scale = new NumVector3(1.2f, 1.4f, 0.8f),
            ColorMultiplier = new Rgba(0.9f, 0.8f, 0.7f, 1f)
        };
        in2.Physical.ModelId = new AssetId(0x51000001u);

        var in2Host = AssetHost.FromEvilHop(in2, GameVersion.ROTU, Platform.GameCube);
        var evilAdapter = Assert.IsType<EvilHopEnemySbRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(in2Host, renderer.Assets, archiveContext: null));

        evilAdapter.CalculateTransformation(renderer);

        var expectedWorld =
            Matrix.Scaling(1.2f, 1.4f, 0.8f) *
            Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(35f),
                MathUtil.DegreesToRadians(15f),
                MathUtil.DegreesToRadians(-10f)) *
            Matrix.Translation(2f, 3f, 4f);
        Assert.Equal(expectedWorld, evilAdapter.World);

        // Raycast fallback cube at enemy position
        var ray = new Ray(new Vector3(2f, 3f, 14f), new Vector3(0f, 0f, -1f));
        float? evilHit = evilAdapter.GetIntersectionPosition(renderer, ray);
        Assert.NotNull(evilHit);
        Assert.True(evilHit.Value > 0f);

        // Model export
        Assert.True(evilAdapter.TryGetExportableModel(renderer.Assets, out uint exportModelId, out string exportName, out Matrix exportWorld));
        Assert.Equal(0x51000001u, exportModelId);
        Assert.Equal("IN2_BOMBER", exportName);
        Assert.Equal(evilAdapter.World, exportWorld);

        in2Host.IsInvisible = true;
        Assert.False(evilAdapter.TryGetExportableModel(renderer.Assets, out _, out _, out _));

        // Also verify EnemyRATS uses radians directly in world calculation
        var rats = new EnemyRATSWaiterDynamicAsset
        {
            Id = new AssetId(0x41000002u),
            Name = "RATS_WAITER",
            Position = new NumVector3(-5f, 1f, 7f),
            Angle = new NumVector3(MathUtil.DegreesToRadians(90f), 0f, 0f),
            Scale = new NumVector3(2f, 2f, 2f)
        };
        var ratsHost = AssetHost.FromEvilHop(rats, GameVersion.Ratatouille, Platform.GameCube);
        var ratsAdapter = Assert.IsType<EvilHopEnemySbRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(ratsHost, renderer.Assets, archiveContext: null));
        ratsAdapter.CalculateTransformation(renderer);

        var expectedRatsWorld = Matrix.Scaling(2f, 2f, 2f)
            * Matrix.RotationYawPitchRoll(MathUtil.DegreesToRadians(90f), 0f, 0f)
            * Matrix.Translation(-5f, 1f, 7f);
        Assert.Equal(expectedRatsWorld, ratsAdapter.World);
    }

    [Fact]
    public void TransformAdapter_SupportsMoveRadiansRotationAndScale_ForIN2AndRATS_AndNullForNpcHelpers()
    {
        var in2 = new EnemyIN2ShooterDynamicAsset { Id = new AssetId(0x42000001u), Name = "IN2_SHOOTER" };
        var in2Host = AssetHost.FromEvilHop(in2, GameVersion.ROTU, Platform.GameCube);
        var in2Adapter = EvilHopAssetTransformAdapter.Create(in2Host);
        Assert.NotNull(in2Adapter);
        Assert.True(in2Adapter.CanMove);
        Assert.True(in2Adapter.CanRotate);
        Assert.True(in2Adapter.CanScale);

        in2Adapter.Position = new Vector3(10f, 20f, 30f);
        in2Adapter.RotationEulerDegrees = new Vector3(90f, 45f, -30f);
        in2Adapter.Scale = new Vector3(2f, 3f, 4f);

        Assert.Equal(new NumVector3(10f, 20f, 30f), in2.Position);
        Assert.Equal(MathUtil.DegreesToRadians(90f), in2.Angle.X, 4);
        Assert.Equal(MathUtil.DegreesToRadians(45f), in2.Angle.Y, 4);
        Assert.Equal(MathUtil.DegreesToRadians(-30f), in2.Angle.Z, 4);
        Assert.Equal(new NumVector3(2f, 3f, 4f), in2.Scale);
        Assert.Equal(90f, in2Adapter.RotationEulerDegrees.X, 3);
        Assert.Equal(45f, in2Adapter.RotationEulerDegrees.Y, 3);
        Assert.Equal(-30f, in2Adapter.RotationEulerDegrees.Z, 3);

        var rats = new EnemyRATSSwarmBugDynamicAsset { Id = new AssetId(0x42000002u), Name = "RATS_SWARM_BUG" };
        var ratsHost = AssetHost.FromEvilHop(rats, GameVersion.Ratatouille, Platform.GameCube);
        var ratsAdapter = EvilHopAssetTransformAdapter.Create(ratsHost);
        Assert.NotNull(ratsAdapter);
        Assert.True(ratsAdapter.CanMove);
        Assert.True(ratsAdapter.CanRotate);
        Assert.True(ratsAdapter.CanScale);

        ratsAdapter.Position = new Vector3(-4f, 8f, -12f);
        ratsAdapter.RotationEulerDegrees = new Vector3(180f, -60f, 15f);
        ratsAdapter.Scale = new Vector3(0.5f, 1.5f, 2.5f);

        Assert.Equal(new NumVector3(-4f, 8f, -12f), rats.Position);
        Assert.Equal(MathUtil.DegreesToRadians(180f), rats.Angle.X, 4);
        Assert.Equal(MathUtil.DegreesToRadians(-60f), rats.Angle.Y, 4);
        Assert.Equal(MathUtil.DegreesToRadians(15f), rats.Angle.Z, 4);
        Assert.Equal(new NumVector3(0.5f, 1.5f, 2.5f), rats.Scale);

        // Non-rendered NPC helpers have no transform adapter.
        var gateHost = AssetHost.FromEvilHop(new EnemyNPCGateDynamicAsset { Id = new AssetId(0x42000003u), Name = "NPC_GATE" }, GameVersion.Ratatouille, Platform.GameCube);
        var wallsHost = AssetHost.FromEvilHop(new EnemyNPCWallsDynamicAsset { Id = new AssetId(0x42000004u), Name = "NPC_WALLS" }, GameVersion.Ratatouille, Platform.GameCube);
        Assert.Null(EvilHopAssetTransformAdapter.Create(gateHost));
        Assert.Null(EvilHopAssetTransformAdapter.Create(wallsHost));
    }

    [Fact]
    public void HostLookupsAndArchiveScaling_HandleAll16SpatialEnemies_AndIgnoreNpcHelpers()
    {
        var archive = CreateHeadlessArchive(GameVersion.ROTU, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        var spatialAssets = new List<DynamicAsset>();
        uint nextId = 0x43000001u;
        int index = 1;
        foreach (DynamicKind kind in EnemyIN2Kinds.Concat(EnemyRATSKinds))
        {
            var (game, _) = FindSupportedDynamic(kind);
            var asset = CreateEnemyInstance(kind, nextId++, new NumVector3(index, index * 2f, index * 3f));
            var host = AssetHost.FromEvilHop(asset, game, Platform.GameCube);

            Assert.True(EvilHopHostLookups.TryExtractWorldPosition(host, out var pos));
            Assert.Equal(new NumVector3(index, index * 2f, index * 3f), pos);

            archive.AddNewAssetHost(host, layer);
            spatialAssets.Add(asset);
            index++;
        }

        // Add non-rendered NPC helpers: should not resolve world position or be scaled.
        var gateHost = AssetHost.FromEvilHop(new EnemyNPCGateDynamicAsset { Id = new AssetId(nextId++), Name = "NPC_GATE" }, GameVersion.Ratatouille, Platform.GameCube);
        var wallsHost = AssetHost.FromEvilHop(new EnemyNPCWallsDynamicAsset { Id = new AssetId(nextId++), Name = "NPC_WALLS" }, GameVersion.Ratatouille, Platform.GameCube);
        Assert.False(EvilHopHostLookups.TryExtractWorldPosition(gateHost, out _));
        Assert.False(EvilHopHostLookups.TryExtractWorldPosition(wallsHost, out _));
        archive.AddNewAssetHost(gateHost, layer);
        archive.AddNewAssetHost(wallsHost, layer);

        var scalableTypes = ArchiveModelTransformer.ScalableAssetTypesOnArchive(archive).ToHashSet();
        Assert.Contains(AssetType.Dynamic, scalableTypes);

        var mutated = ArchiveModelTransformer.ApplyScale(archive, new Vector3(2f, 3f, 4f));
        Assert.Equal(16, mutated.Count);

        for (int i = 0; i < spatialAssets.Count; i++)
        {
            int n = i + 1;
            NumVector3 scaledPos = spatialAssets[i] switch
            {
                EnemyIN2DynamicAsset in2 => in2.Position,
                EnemyRATSDynamicAsset rats => rats.Position,
                _ => throw new InvalidOperationException()
            };
            Assert.Equal(new NumVector3(n * 2f, n * 6f, n * 12f), scaledPos);
        }
    }

    [Fact]
    public void SelfIdSync_SyncsCapturesAndRestoresEntityBaseId_ForIN2AndRATS()
    {
        var in2 = new EnemyIN2RobotTankDynamicAsset { Id = new AssetId(0x50000001u), Name = "TANK" };
        var rats = new EnemyRATSThiefDynamicAsset { Id = new AssetId(0x50000002u), Name = "THIEF" };

        var in2Host = AssetHost.FromEvilHop(in2, GameVersion.ROTU, Platform.GameCube);
        var ratsHost = AssetHost.FromEvilHop(rats, GameVersion.Ratatouille, Platform.GameCube);

        // Mutating AssetHost.AssetID updates both BaseId and EntityBaseId.
        in2Host.AssetID = 0x50000011u;
        Assert.Equal(0x50000011u, in2.Physical.BaseId.Value);
        Assert.Equal(0x50000011u, in2.Physical.EntityBaseId.Value);

        ratsHost.AssetID = 0x50000022u;
        Assert.Equal(0x50000022u, rats.Physical.BaseId.Value);
        Assert.Equal(0x50000022u, rats.Physical.EntityBaseId.Value);

        // Capture -> Sync -> Restore round-trip
        var in2Snapshot = EvilHopSelfIdSync.Capture(in2);
        var ratsSnapshot = EvilHopSelfIdSync.Capture(rats);
        Assert.Equal(0x50000011u, in2Snapshot.EntityBaseId?.Value);
        Assert.Equal(0x50000022u, ratsSnapshot.EntityBaseId?.Value);

        EvilHopSelfIdSync.Sync(in2, new AssetId(0x50000099u));
        EvilHopSelfIdSync.Sync(rats, new AssetId(0x50000088u));
        Assert.Equal(0x50000099u, in2.Physical.EntityBaseId.Value);
        Assert.Equal(0x50000088u, rats.Physical.EntityBaseId.Value);

        EvilHopSelfIdSync.Restore(in2, in2Snapshot);
        EvilHopSelfIdSync.Restore(rats, ratsSnapshot);
        Assert.Equal(0x50000011u, in2.Physical.EntityBaseId.Value);
        Assert.Equal(0x50000022u, rats.Physical.EntityBaseId.Value);
    }

    [Fact]
    public void MetadataRegistration_RegistersDynamicPhysicalCategory_ShowsMemberCount_AndHidesEntityBaseId()
    {
        AssetMetadataRegistration.EnsureRegistered();

        Type[] dynamicTypes =
        [
            typeof(EnemyIN2DynamicAsset),
            typeof(EnemyIN2BomberDynamicAsset),
            typeof(EnemyIN2RobotTankDynamicAsset),
            typeof(EnemyRATSDynamicAsset),
            typeof(EnemyRATSSwarmBugDynamicAsset),
            typeof(EnemyNPCGateDynamicAsset),
            typeof(EnemyNPCWallsDynamicAsset)
        ];

        foreach (Type dynamicType in dynamicTypes)
        {
            PropertyDescriptor typeLevelPhysical = TypeDescriptor.GetProperties(dynamicType)["Physical"];
            Assert.NotNull(typeLevelPhysical);
            Assert.Equal("Dynamic", typeLevelPhysical.Category);
            Assert.True(typeLevelPhysical.IsBrowsable, $"Expected {dynamicType.Name}.Physical to be browsable.");
            Assert.IsType<EvilHopPhysicalTypeConverter>(typeLevelPhysical.Converter);

            if (!dynamicType.IsAbstract)
            {
                var instance = (EvilHop.Assets.Asset)Activator.CreateInstance(dynamicType);
                Assert.NotNull(instance);

                DynamicTypeDescriptor wrappedDynamic = DynamicTypeDescriptor.Create(instance);
                PropertyDescriptor wrappedPhysical = TypeDescriptor.GetProperties(wrappedDynamic)["Physical"];
                Assert.NotNull(wrappedPhysical);
                Assert.Equal("Dynamic", wrappedPhysical.Category);
                Assert.True(wrappedPhysical.IsBrowsable, $"Expected wrapped {dynamicType.Name}.Physical to be browsable.");
                Assert.IsType<EvilHopPhysicalTypeConverter>(wrappedPhysical.Converter);
            }
        }

        // MemberCount ends with "Count" (structural by default) but must be explicitly visible on IEnemyRATSSwarmDynamicAsset.
        Assert.True(EvilHopPhysicalPropertyPolicy.IsStructuralPropertyName(nameof(EvilHop.Assets.Physical.IEnemyRATSSwarmDynamicAsset.MemberCount)));
        var swarmBug = new EnemyRATSSwarmBugDynamicAsset();
        var swarmWrapped = DynamicTypeDescriptor.Create(swarmBug);
        var swarmPhysProp = TypeDescriptor.GetProperties(swarmWrapped)["Physical"];
        Assert.NotNull(swarmPhysProp);
        Assert.IsType<EvilHopPhysicalTypeConverter>(swarmPhysProp.Converter);
        var swarmChildProps = swarmPhysProp.Converter.GetProperties(context: null, swarmPhysProp.GetValue(swarmBug), [BrowsableAttribute.Yes]);
        Assert.NotNull(swarmChildProps);
        Assert.NotNull(swarmChildProps[nameof(EvilHop.Assets.Physical.IEnemyRATSSwarmDynamicAsset.MemberCount)]);
        Assert.Null(swarmChildProps[nameof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset.EntityBaseId)]);

        // EntityBaseId must be hidden on IEnemyIN2DynamicAsset as well.
        var in2Bomber = new EnemyIN2BomberDynamicAsset();
        var in2Wrapped = DynamicTypeDescriptor.Create(in2Bomber);
        var in2PhysProp = TypeDescriptor.GetProperties(in2Wrapped)["Physical"];
        Assert.NotNull(in2PhysProp);
        var in2ChildProps = in2PhysProp.Converter.GetProperties(context: null, in2PhysProp.GetValue(in2Bomber), [BrowsableAttribute.Yes]);
        Assert.NotNull(in2ChildProps);
        Assert.Null(in2ChildProps[nameof(EvilHop.Assets.Physical.IEnemyIN2DynamicAsset.EntityBaseId)]);
    }

    [Fact]
    public void DisplayMetadata_FormatInfo_FormatsNpcGroupIdsAndEmptyEnemyInfo()
    {
        static string FormatId(uint id) => $"[0x{id:X8}]";

        var gate = new EnemyNPCGateDynamicAsset
        {
            Id = new AssetId(0x60000001u),
            Name = "NPC_GATE",
            TriggerId = new AssetId(0x60000010u),
            NPCGroupId = new AssetId(0x60000011u)
        };
        var walls = new EnemyNPCWallsDynamicAsset
        {
            Id = new AssetId(0x60000002u),
            Name = "NPC_WALLS",
            WallsGroupId = new AssetId(0x60000022u)
        };
        var in2 = new EnemyIN2HumanoidDynamicAsset { Id = new AssetId(0x60000003u), Name = "IN2_HUMANOID" };
        var rats = new EnemyRATSWaiterDynamicAsset { Id = new AssetId(0x60000004u), Name = "RATS_WAITER" };

        Assert.Equal("[0x60000010]", AssetHostDisplayMetadata.FormatInfo(AssetHost.FromEvilHop(gate, GameVersion.Ratatouille, Platform.GameCube), FormatId));
        Assert.Equal("[0x60000022]", AssetHostDisplayMetadata.FormatInfo(AssetHost.FromEvilHop(walls, GameVersion.Ratatouille, Platform.GameCube), FormatId));
        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(AssetHost.FromEvilHop(in2, GameVersion.ROTU, Platform.GameCube), FormatId));
        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(AssetHost.FromEvilHop(rats, GameVersion.Ratatouille, Platform.GameCube), FormatId));
    }

    [Fact]
    public void Randomizer_ShufflePlaceableDynaColors_MutatesIN2AndRATSHosts_PreservingAlpha()
    {
        // ROTU archive with EvilHop-backed EnemyIN2DynamicAsset
        var rotuPath = Path.Combine(tempRoot, "rotu_enemies.hip");
        var in2 = new EnemyIN2BomberDynamicAsset
        {
            Id = new AssetId(AssetRecord.BKDRHash("ROTU_BOMBER")),
            Name = "ROTU_BOMBER",
            ColorMultiplier = new Rgba(0f, 0f, 0f, 0.75f)
        };
        in2.Physical.Version = FindSupportedDynamic(DynamicKind.EnemyIN2Bomber).Version;
        EvilHopSelfIdSync.Sync(in2, in2.Id);

        WriteSyntheticEvilHopHip(rotuPath, GameVersion.ROTU, Platform.GameCube, [in2]);
        var rotuArchive = OpenRandomizable(rotuPath, GameVersion.ROTU, Platform.GameCube, seed: 1337);
        var rotuHost = rotuArchive.GetAssetHost(in2.Id.Value);
        Assert.True(rotuHost.IsEvilHopBacked);
        Assert.IsType<EnemyIN2BomberDynamicAsset>(rotuHost.EvilHopAsset);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Colors = true;
        settings.brightColors = true;
        settings.strongColors = false;

        Assert.True(rotuArchive.Randomize(settings));
        var updatedIn2 = Assert.IsType<EnemyIN2BomberDynamicAsset>(rotuArchive.GetAssetHost(in2.Id.Value).EvilHopAsset);
        Assert.InRange(updatedIn2.ColorMultiplier.R, 0.5f, 1.0f);
        Assert.InRange(updatedIn2.ColorMultiplier.G, 0.5f, 1.0f);
        Assert.InRange(updatedIn2.ColorMultiplier.B, 0.5f, 1.0f);
        Assert.Equal(0.75f, updatedIn2.ColorMultiplier.A, 4);

        // Ratatouille archive with EvilHop-backed EnemyRATSDynamicAsset
        var ratsPath = Path.Combine(tempRoot, "rats_enemies.hip");
        var rats = new EnemyRATSWaiterDynamicAsset
        {
            Id = new AssetId(AssetRecord.BKDRHash("RATS_WAITER")),
            Name = "RATS_WAITER",
            ColorMultiplier = new Rgba(0f, 0f, 0f, 0.6f)
        };
        rats.Physical.Version = FindSupportedDynamic(DynamicKind.EnemyRATSWaiter).Version;
        EvilHopSelfIdSync.Sync(rats, rats.Id);

        WriteSyntheticEvilHopHip(ratsPath, GameVersion.Ratatouille, Platform.GameCube, [rats]);
        var ratsArchive = OpenRandomizable(ratsPath, GameVersion.Ratatouille, Platform.GameCube, seed: 4242);
        var ratsHost = ratsArchive.GetAssetHost(rats.Id.Value);
        Assert.True(ratsHost.IsEvilHopBacked);
        Assert.IsType<EnemyRATSWaiterDynamicAsset>(ratsHost.EvilHopAsset);

        Assert.True(ratsArchive.Randomize(settings));
        var updatedRats = Assert.IsType<EnemyRATSWaiterDynamicAsset>(ratsArchive.GetAssetHost(rats.Id.Value).EvilHopAsset);
        Assert.InRange(updatedRats.ColorMultiplier.R, 0.5f, 1.0f);
        Assert.InRange(updatedRats.ColorMultiplier.G, 0.5f, 1.0f);
        Assert.InRange(updatedRats.ColorMultiplier.B, 0.5f, 1.0f);
        Assert.Equal(0.6f, updatedRats.ColorMultiplier.A, 4);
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

    private static void WriteSyntheticEvilHopHip(
        string outputPath,
        GameVersion game,
        Platform platform,
        IReadOnlyList<EvilAsset> assets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath));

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

    [Theory]
    [InlineData(AssetTemplate.Swarm_Bug, typeof(EnemyRATSSwarmBugDynamicAsset))]
    [InlineData(AssetTemplate.Swarm_Owl, typeof(EnemyRATSSwarmOwlDynamicAsset))]
    public void SwarmTemplates_GenerateCleanEvilHopHostsWithZeroSwarmFlags_AndPreserveNonZeroSwarmFlags(
        AssetTemplate template,
        Type expectedEvilHopType)
    {
        var generatedHosts = AssetFactory.GenerateTemplateHosts(
            GameVersion.Ratatouille,
            Platform.GameCube,
            _ => false,
            template,
            $"TEST_{template}",
            new Vector3(1f, 2f, 3f));

        AssetHost hostedDefault = Assert.Single(generatedHosts);
        Assert.True(hostedDefault.IsEvilHopBacked);
        var defaultSwarm = Assert.IsAssignableFrom<EnemyRATSSwarmDynamicAsset>(hostedDefault.EvilHopAsset);
        Assert.IsType(expectedEvilHopType, defaultSwarm);
        Assert.Equal(1u, defaultSwarm.Physical.NPCFlags);
        Assert.Equal(0u, defaultSwarm.Physical.SwarmFlags);
        Assert.Equal(45, defaultSwarm.Physical.MemberCount);
        Assert.Equal(10f, defaultSwarm.Physical.SpawnRadius);
        Assert.Equal(1f, defaultSwarm.Physical.OneShotSoundMaxTime);

        // Non-zero SwarmFlags must survive EvilHop host serialization and reload
        defaultSwarm.Physical.SwarmFlags = 0x5Au;
        AssetRecord serializedRecord = hostedDefault.ToAssetRecord(GameVersion.Ratatouille, Platform.GameCube);
        AssetHost roundTrippedHost = AssetHost.FromRecord(serializedRecord, preferEvilHop: true);
        Assert.True(roundTrippedHost.IsEvilHopBacked);
        var roundTrippedSwarm = Assert.IsAssignableFrom<EnemyRATSSwarmDynamicAsset>(roundTrippedHost.EvilHopAsset);
        Assert.IsType(expectedEvilHopType, roundTrippedSwarm);
        Assert.Equal(1u, roundTrippedSwarm.Physical.NPCFlags);
        Assert.Equal(0x5Au, roundTrippedSwarm.Physical.SwarmFlags);
    }
}
