using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using System.ComponentModel;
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
public sealed class EvilHopEffectDynamicsTests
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

    private static readonly DynamicKind[] EffectDynamicKinds =
    [
        DynamicKind.EffectFlamethrower,
        DynamicKind.EffectLight,
        DynamicKind.EffectLightning,
        DynamicKind.EffectParticleGenerator,
        DynamicKind.EffectRumbleSphericalEmitter,
        DynamicKind.EffectScreenWarp,
        DynamicKind.EffectSmokeEmitter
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

    private static SharpRenderer CreateHeadlessRenderer(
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
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.Visibility), new AssetVisibilityState());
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

    private static (AssetHost Host, EvilAsset Asset)[] CreateAllSevenHosts()
    {
        var flamethrower = new EffectFlamethrowerDynamicAsset
        {
            Id = new AssetId(0x30000001u),
            Name = "EFFECT_FLAMETHROWER"
        };
        flamethrower.Physical.Position = new NumVector3(1f, 2f, 3f);
        flamethrower.Physical.Rotation = new NumVector3(30f, 15f, -10f);

        var effectLight = new EffectLightDynamicAsset
        {
            Id = new AssetId(0x30000002u),
            Name = "EFFECT_LIGHT"
        };
        effectLight.Physical.Center = new NumVector3(4f, 5f, 6f);
        effectLight.Physical.Radius = 3.5f;

        var lightning = new EffectLightningDynamicAsset
        {
            Id = new AssetId(0x30000003u),
            Name = "EFFECT_LIGHTNING"
        };
        lightning.Physical.StartPosition = new NumVector3(7f, 8f, 9f);
        lightning.Physical.EndPosition = new NumVector3(17f, 18f, 19f);

        var particleGenerator = new EffectParticleGeneratorDynamicAsset
        {
            Id = new AssetId(0x30000004u),
            Name = "EFFECT_PARTICLE_GENERATOR",
            TextureId = new AssetId(0x40000004u)
        };
        particleGenerator.Physical.Location = new NumVector3(10f, 11f, 12f);
        particleGenerator.Physical.Yaw = MathUtil.DegreesToRadians(45f);
        particleGenerator.Physical.Pitch = MathUtil.DegreesToRadians(20f);
        particleGenerator.Physical.Roll = MathUtil.DegreesToRadians(-15f);

        var rumble = new EffectRumbleSphericalEmitterDynamicAsset
        {
            Id = new AssetId(0x30000005u),
            Name = "EFFECT_RUMBLE",
            EffectId = new AssetId(0x40000005u)
        };
        rumble.Physical.Position = new NumVector3(13f, 14f, 15f);
        rumble.Physical.Radius = 4.25f;

        var screenWarp = new EffectScreenWarpDynamicAsset
        {
            Id = new AssetId(0x30000006u),
            Name = "EFFECT_SCREEN_WARP"
        };
        screenWarp.Physical.Position = new NumVector3(16f, 17f, 18f);
        screenWarp.Physical.Radius = 2.75f;

        var smokeEmitter = new EffectSmokeEmitterDynamicAsset
        {
            Id = new AssetId(0x30000007u),
            Name = "EFFECT_SMOKE_EMITTER",
            TextureId = new AssetId(0x40000007u)
        };
        smokeEmitter.Physical.Location = new NumVector3(19f, 20f, 21f);
        smokeEmitter.Physical.Direction = new NumVector3(
            MathUtil.DegreesToRadians(60f),
            MathUtil.DegreesToRadians(-25f),
            MathUtil.DegreesToRadians(12f));

        return
        [
            (AssetHost.FromEvilHop(flamethrower, GameVersion.Incredibles, Platform.GameCube), flamethrower),
            (AssetHost.FromEvilHop(effectLight, GameVersion.ROTU, Platform.GameCube), effectLight),
            (AssetHost.FromEvilHop(lightning, GameVersion.Incredibles, Platform.GameCube), lightning),
            (AssetHost.FromEvilHop(particleGenerator, GameVersion.Incredibles, Platform.GameCube), particleGenerator),
            (AssetHost.FromEvilHop(rumble, GameVersion.Incredibles, Platform.GameCube), rumble),
            (AssetHost.FromEvilHop(screenWarp, GameVersion.ROTU, Platform.GameCube), screenWarp),
            (AssetHost.FromEvilHop(smokeEmitter, GameVersion.Incredibles, Platform.GameCube), smokeEmitter)
        ];
    }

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

    [Fact]
    public void Policy_OptsInAllSevenEffectDynamicKinds_AndCreatesTypedDefaults()
    {
        Assert.Equal(124, EvilHopStoragePolicy.OptInDynamicKinds.Count);

        foreach (DynamicKind kind in EffectDynamicKinds)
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
    public void RenderAdapters_SphereEffects_ScaleToRadiusTimesTwo_AndPickCleanly()
    {
        var renderer = CreateHeadlessRenderer();

        var light = new EffectLightDynamicAsset { Id = new AssetId(1), Name = "LIGHT" };
        light.Physical.Center = new NumVector3(1f, 2f, 3f);
        light.Physical.Radius = 4f;

        var screenWarp = new EffectScreenWarpDynamicAsset { Id = new AssetId(2), Name = "WARP" };
        screenWarp.Physical.Position = new NumVector3(-3f, 4f, 5f);
        screenWarp.Physical.Radius = 2.5f;

        var rumble = new EffectRumbleSphericalEmitterDynamicAsset { Id = new AssetId(3), Name = "RUMBLE" };
        rumble.Physical.Position = new NumVector3(6f, -2f, 1f);
        rumble.Physical.Radius = 3f;

        (AssetHost Host, Vector3 Pos, float Radius)[] cases =
        [
            (AssetHost.FromEvilHop(light, GameVersion.ROTU, Platform.GameCube), new Vector3(1f, 2f, 3f), 4f),
            (AssetHost.FromEvilHop(screenWarp, GameVersion.ROTU, Platform.GameCube), new Vector3(-3f, 4f, 5f), 2.5f),
            (AssetHost.FromEvilHop(rumble, GameVersion.Incredibles, Platform.GameCube), new Vector3(6f, -2f, 1f), 3f)
        ];

        foreach (var (host, pos, radius) in cases)
        {
            var adapter = Assert.IsType<EvilHopSphereDynaRenderAdapter>(
                DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, renderer.Assets, archiveContext: null));
            Assert.True(adapter.IsWidget);

            var pick = DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, adapter);
            Assert.Same(adapter, pick);

            adapter.CalculateTransformation(renderer);
            AssertMatricesEqual(Matrix.Scaling(radius * 2f) * Matrix.Translation(pos), adapter.World);
            Assert.True(adapter.ShouldDraw(renderer));

            var hitRay = new Ray(pos + new Vector3(0f, 0f, radius + 10f), new Vector3(0f, 0f, -1f));
            var hit = pick.GetIntersectionPosition(renderer, hitRay);
            Assert.NotNull(hit);
            Assert.True(hit.Value > 0f);

            var missRay = new Ray(pos + new Vector3(radius + 5f, 0f, 10f), new Vector3(0f, 0f, -1f));
            Assert.Null(pick.GetIntersectionPosition(renderer, missRay));
        }
    }

    [Fact]
    public void RenderAdapters_EffectLightning_ConditionalCubes_MatchFollowStartAndFollowEnd()
    {
        var renderer = CreateHeadlessRenderer();

        var lightning = new EffectLightningDynamicAsset { Id = new AssetId(10), Name = "LIGHTNING" };
        lightning.Physical.StartPosition = new NumVector3(2f, 3f, 4f);
        lightning.Physical.EndPosition = new NumVector3(12f, 13f, 14f);
        lightning.FollowStartId = new AssetId(0u);
        lightning.FollowEndId = new AssetId(0u);

        var host = AssetHost.FromEvilHop(lightning, GameVersion.Incredibles, Platform.GameCube);
        var adapter = Assert.IsType<EvilHopLightningDynaRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, renderer.Assets, archiveContext: null));
        var pick = DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, adapter);
        Assert.Same(adapter, pick);

        adapter.CalculateTransformation(renderer);
        AssertMatricesEqual(Matrix.Translation(2f, 3f, 4f), adapter.World);
        AssertMatricesEqual(Matrix.Translation(12f, 13f, 14f), adapter.EndWorldMatrix);
        Assert.True(adapter.ShouldDraw(renderer));

        var hitRay = new Ray(new Vector3(2f, 3f, 14f), new Vector3(0f, 0f, -1f));
        Assert.NotNull(pick.GetIntersectionPosition(renderer, hitRay));

        // When FollowStartId != 0, start cube is suppressed (ShouldDraw == false and pick == null)
        lightning.FollowStartId = new AssetId(0x12345678u);
        adapter.CalculateTransformation(renderer);
        Assert.False(adapter.ShouldDraw(renderer));
        Assert.Null(pick.GetIntersectionPosition(renderer, hitRay));
    }

    [Fact]
    public void RenderAdapters_EffectLightning_SelectedEndCubeAndMergedBounds_DrawBoundAndPickAccurately()
    {
        var renderer = CreateHeadlessRenderer();

        var lightning = new EffectLightningDynamicAsset { Id = new AssetId(11), Name = "LIGHTNING_END" };
        lightning.Physical.StartPosition = new NumVector3(2f, 3f, 4f);
        lightning.Physical.EndPosition = new NumVector3(12f, 13f, 14f);
        lightning.FollowStartId = new AssetId(0u);
        lightning.FollowEndId = new AssetId(0u);

        var host = AssetHost.FromEvilHop(lightning, GameVersion.Incredibles, Platform.GameCube);
        var adapter = Assert.IsType<EvilHopLightningDynaRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, renderer.Assets, archiveContext: null));
        var pick = DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, adapter);

        // Both FollowStartId == 0 and FollowEndId == 0 => merged bounding box covers start and end cubes.
        adapter.CalculateTransformation(renderer);
        BoundingBox mergedBox = adapter.GetBoundingBox();
        AssertVectorsEqual(new Vector3(1.75f, 2.75f, 3.75f), mergedBox.Minimum);
        AssertVectorsEqual(new Vector3(12.25f, 13.25f, 14.25f), mergedBox.Maximum);

        // When FollowStartId != 0 and FollowEndId == 0:
        // unselected stays hidden and unpickable; selected draws, bounds center at EndPosition, and picking hits end cube.
        lightning.FollowStartId = new AssetId(0x12345678u);
        adapter.CalculateTransformation(renderer);
        BoundingBox endOnlyBox = adapter.GetBoundingBox();
        AssertVectorsEqual(new Vector3(11.75f, 12.75f, 13.75f), endOnlyBox.Minimum);
        AssertVectorsEqual(new Vector3(12.25f, 13.25f, 14.25f), endOnlyBox.Maximum);

        var startRay = new Ray(new Vector3(2f, 3f, 24f), new Vector3(0f, 0f, -1f));
        var endRay = new Ray(new Vector3(12f, 13f, 24f), new Vector3(0f, 0f, -1f));

        Assert.False(adapter.ShouldDraw(renderer));
        Assert.Null(pick.GetIntersectionPosition(renderer, endRay));

        host.IsSelected = true;
        Assert.True(adapter.ShouldDraw(renderer));
        float? endHit = pick.GetIntersectionPosition(renderer, endRay);
        Assert.True(endHit.HasValue);
        Assert.Equal(9.75f, endHit.Value, 3);
        Assert.Null(pick.GetIntersectionPosition(renderer, startRay));

        // When both IDs are 0 and selected, picking returns the closest hit across both start and end cubes.
        lightning.FollowStartId = new AssetId(0u);
        lightning.Physical.StartPosition = new NumVector3(2f, 3f, 4f);
        lightning.Physical.EndPosition = new NumVector3(2f, 3f, 14f);
        adapter.CalculateTransformation(renderer);

        var alignedRay = new Ray(new Vector3(2f, 3f, 24f), new Vector3(0f, 0f, -1f));
        float? closestHit = pick.GetIntersectionPosition(renderer, alignedRay);
        Assert.True(closestHit.HasValue);
        Assert.Equal(9.75f, closestHit.Value, 3);

        // When both FollowStartId != 0 and FollowEndId != 0, neither cube is drawn even when selected.
        lightning.FollowStartId = new AssetId(0x11111111u);
        lightning.FollowEndId = new AssetId(0x22222222u);
        adapter.CalculateTransformation(renderer);
        Assert.False(adapter.ShouldDraw(renderer));
        Assert.Null(pick.GetIntersectionPosition(renderer, alignedRay));
    }

    [Fact]
    public void RenderAdapters_PyramidEffects_PreserveDegreesVsRadiansAndRotXPreMultiply()
    {
        var renderer = CreateHeadlessRenderer();

        var flamethrower = new EffectFlamethrowerDynamicAsset { Id = new AssetId(20), Name = "FLAME" };
        flamethrower.Physical.Position = new NumVector3(1f, 2f, 3f);
        flamethrower.Physical.Rotation = new NumVector3(45f, 30f, -15f); // degrees

        var smoke = new EffectSmokeEmitterDynamicAsset { Id = new AssetId(21), Name = "SMOKE" };
        smoke.Physical.Location = new NumVector3(4f, 5f, 6f);
        smoke.Physical.Direction = new NumVector3(
            MathUtil.DegreesToRadians(60f),
            MathUtil.DegreesToRadians(-20f),
            MathUtil.DegreesToRadians(10f)); // radians

        var particle = new EffectParticleGeneratorDynamicAsset { Id = new AssetId(22), Name = "PARTICLE" };
        particle.Physical.Location = new NumVector3(7f, 8f, 9f);
        particle.Physical.Yaw = MathUtil.DegreesToRadians(90f);
        particle.Physical.Pitch = MathUtil.DegreesToRadians(15f);
        particle.Physical.Roll = MathUtil.DegreesToRadians(-30f); // radians

        var flameHost = AssetHost.FromEvilHop(flamethrower, GameVersion.Incredibles, Platform.GameCube);
        var flameAdapter = Assert.IsType<EvilHopPyramidDynaRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(flameHost, renderer.Assets, null));
        flameAdapter.CalculateTransformation(renderer);
        AssertMatricesEqual(
            Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(45f),
                MathUtil.DegreesToRadians(30f),
                MathUtil.DegreesToRadians(-15f))
            * Matrix.Translation(1f, 2f, 3f),
            flameAdapter.World);

        var smokeHost = AssetHost.FromEvilHop(smoke, GameVersion.Incredibles, Platform.GameCube);
        var smokeAdapter = Assert.IsType<EvilHopPyramidDynaRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(smokeHost, renderer.Assets, null));
        smokeAdapter.CalculateTransformation(renderer);
        AssertMatricesEqual(
            Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(60f),
                MathUtil.DegreesToRadians(-20f),
                MathUtil.DegreesToRadians(10f))
            * Matrix.Translation(4f, 5f, 6f),
            smokeAdapter.World);

        var particleHost = AssetHost.FromEvilHop(particle, GameVersion.Incredibles, Platform.GameCube);
        var particleAdapter = Assert.IsType<EvilHopPyramidDynaRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(particleHost, renderer.Assets, null));
        particleAdapter.CalculateTransformation(renderer);
        AssertMatricesEqual(
            Matrix.RotationX(-MathUtil.PiOverTwo)
            * Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(90f),
                MathUtil.DegreesToRadians(15f),
                MathUtil.DegreesToRadians(-30f))
            * Matrix.Translation(7f, 8f, 9f),
            particleAdapter.World);
    }

    [Fact]
    public void TransformAdapters_SupportMoveOnAllSeven_AndExactDegreeVsRadianRoundTrips()
    {
        var hosts = CreateAllSevenHosts();
        foreach (var (host, _) in hosts)
        {
            var gizmo = EvilHopAssetTransformAdapter.Create(host);
            Assert.NotNull(gizmo);
            Assert.True(gizmo.CanMove);

            Vector3 originalPos = gizmo.Position;
            Vector3 movedPos = originalPos + new Vector3(10f, -5f, 2.5f);
            gizmo.Position = movedPos;
            AssertVectorsEqual(movedPos, gizmo.Position);
        }

        // Flamethrower: degrees pass-through
        var flamethrower = new EffectFlamethrowerDynamicAsset { Id = new AssetId(101), Name = "FLAME_ROT" };
        var flameHost = AssetHost.FromEvilHop(flamethrower, GameVersion.Incredibles, Platform.GameCube);
        var flameGizmo = EvilHopAssetTransformAdapter.Create(flameHost);
        Assert.True(flameGizmo.CanRotate);
        flameGizmo.RotationEulerDegrees = new Vector3(135f, -40f, 22.5f);
        AssertNumVectorsEqual(new NumVector3(135f, -40f, 22.5f), flamethrower.Physical.Rotation);
        AssertVectorsEqual(new Vector3(135f, -40f, 22.5f), flameGizmo.RotationEulerDegrees);

        // SmokeEmitter: radians stored on Physical.Direction
        var smoke = new EffectSmokeEmitterDynamicAsset { Id = new AssetId(102), Name = "SMOKE_ROT" };
        var smokeHost = AssetHost.FromEvilHop(smoke, GameVersion.Incredibles, Platform.GameCube);
        var smokeGizmo = EvilHopAssetTransformAdapter.Create(smokeHost);
        Assert.True(smokeGizmo.CanRotate);
        smokeGizmo.RotationEulerDegrees = new Vector3(90f, 45f, -30f);
        AssertNumVectorsEqual(
            new NumVector3(MathUtil.DegreesToRadians(90f), MathUtil.DegreesToRadians(45f), MathUtil.DegreesToRadians(-30f)),
            smoke.Physical.Direction);
        AssertVectorsEqual(new Vector3(90f, 45f, -30f), smokeGizmo.RotationEulerDegrees);

        // ParticleGenerator: radians stored on Physical.Yaw/Pitch/Roll
        var particle = new EffectParticleGeneratorDynamicAsset { Id = new AssetId(103), Name = "PARTICLE_ROT" };
        var particleHost = AssetHost.FromEvilHop(particle, GameVersion.Incredibles, Platform.GameCube);
        var particleGizmo = EvilHopAssetTransformAdapter.Create(particleHost);
        Assert.True(particleGizmo.CanRotate);
        particleGizmo.RotationEulerDegrees = new Vector3(-60f, 30f, 15f);
        Assert.Equal(MathUtil.DegreesToRadians(-60f), particle.Physical.Yaw, 3);
        Assert.Equal(MathUtil.DegreesToRadians(30f), particle.Physical.Pitch, 3);
        Assert.Equal(MathUtil.DegreesToRadians(15f), particle.Physical.Roll, 3);
        AssertVectorsEqual(new Vector3(-60f, 30f, 15f), particleGizmo.RotationEulerDegrees);

        // Non-rotatable effect kinds
        var lightHost = AssetHost.FromEvilHop(new EffectLightDynamicAsset { Id = new AssetId(104), Name = "L" }, GameVersion.ROTU, Platform.GameCube);
        var lightningHost = AssetHost.FromEvilHop(new EffectLightningDynamicAsset { Id = new AssetId(105), Name = "LN" }, GameVersion.Incredibles, Platform.GameCube);
        var rumbleHost = AssetHost.FromEvilHop(new EffectRumbleSphericalEmitterDynamicAsset { Id = new AssetId(106), Name = "R" }, GameVersion.Incredibles, Platform.GameCube);
        var warpHost = AssetHost.FromEvilHop(new EffectScreenWarpDynamicAsset { Id = new AssetId(107), Name = "W" }, GameVersion.ROTU, Platform.GameCube);

        Assert.False(EvilHopAssetTransformAdapter.Create(lightHost).CanRotate);
        Assert.False(EvilHopAssetTransformAdapter.Create(lightningHost).CanRotate);
        Assert.False(EvilHopAssetTransformAdapter.Create(rumbleHost).CanRotate);
        Assert.False(EvilHopAssetTransformAdapter.Create(warpHost).CanRotate);
    }

    [Fact]
    public void HostLookupsAndArchiveScaling_SupportAllSevenEffectTypes()
    {
        var archive = CreateHeadlessArchive();
        int layer = archive.AddLayer(LayerType.Default);
        var hosts = CreateAllSevenHosts();

        var expectedBefore = new Dictionary<uint, NumVector3>
        {
            [0x30000001u] = new(1f, 2f, 3f),
            [0x30000002u] = new(4f, 5f, 6f),
            [0x30000003u] = new(7f, 8f, 9f),
            [0x30000004u] = new(10f, 11f, 12f),
            [0x30000005u] = new(13f, 14f, 15f),
            [0x30000006u] = new(16f, 17f, 18f),
            [0x30000007u] = new(19f, 20f, 21f)
        };

        foreach (var (host, _) in hosts)
        {
            Assert.True(EvilHopHostLookups.TryExtractWorldPosition(host, out NumVector3 pos));
            AssertNumVectorsEqual(expectedBefore[host.AssetID], pos);
            archive.AddNewAssetHost(host, layer);
        }

        Assert.Contains(AssetType.Dynamic, ArchiveModelTransformer.ScalableAssetTypesOnArchive(archive));

        var scale = new Vector3(2f, 3f, 4f);
        float expectedSingleFactor = (scale.X + scale.Y + scale.Z) / 3f;
        var mutated = ArchiveModelTransformer.ApplyScale(archive, scale, host: HeadlessArchiveHost.Instance, notifyPerHost: false);
        Assert.Equal(7, mutated.Count);

        foreach (var (host, _) in hosts)
        {
            Assert.True(EvilHopHostLookups.TryExtractWorldPosition(host, out NumVector3 scaledPos));
            var orig = expectedBefore[host.AssetID];
            AssertNumVectorsEqual(new NumVector3(orig.X * 2f, orig.Y * 3f, orig.Z * 4f), scaledPos);
        }

        var effectLight = Assert.IsType<EffectLightDynamicAsset>(hosts[1].Asset);
        var lightning = Assert.IsType<EffectLightningDynamicAsset>(hosts[2].Asset);
        var rumble = Assert.IsType<EffectRumbleSphericalEmitterDynamicAsset>(hosts[4].Asset);
        var screenWarp = Assert.IsType<EffectScreenWarpDynamicAsset>(hosts[5].Asset);

        AssertNumVectorsEqual(new NumVector3(17f * 2f, 18f * 3f, 19f * 4f), lightning.Physical.EndPosition);
        Assert.Equal(3.5f * expectedSingleFactor, effectLight.Physical.Radius, 3);
        Assert.Equal(4.25f * expectedSingleFactor, rumble.Physical.Radius, 3);
        Assert.Equal(2.75f * expectedSingleFactor, screenWarp.Physical.Radius, 3);
    }

    [Theory]
    [InlineData(1.5f, 3f, 7.5f)]
    [InlineData(-2f, -4f, -6f)]
    [InlineData(-1f, 2f, 5f)]
    public void ArchiveScaling_NonUniformAndNegativeScales_ScaleLightningEndpointAndSphericalRadii(float sx, float sy, float sz)
    {
        var archive = CreateHeadlessArchive();
        int layer = archive.AddLayer(LayerType.Default);
        var hosts = CreateAllSevenHosts();

        var flamethrower = Assert.IsType<EffectFlamethrowerDynamicAsset>(hosts[0].Asset);
        var effectLight = Assert.IsType<EffectLightDynamicAsset>(hosts[1].Asset);
        var lightning = Assert.IsType<EffectLightningDynamicAsset>(hosts[2].Asset);
        var particleGenerator = Assert.IsType<EffectParticleGeneratorDynamicAsset>(hosts[3].Asset);
        var rumble = Assert.IsType<EffectRumbleSphericalEmitterDynamicAsset>(hosts[4].Asset);
        var screenWarp = Assert.IsType<EffectScreenWarpDynamicAsset>(hosts[5].Asset);
        var smokeEmitter = Assert.IsType<EffectSmokeEmitterDynamicAsset>(hosts[6].Asset);

        // Verify EndPosition still scales unconditionally when FollowEndId is non-zero.
        lightning.FollowEndId = new AssetId(0x12345678u);

        var origFlameRotation = flamethrower.Physical.Rotation;
        float origParticleYaw = particleGenerator.Physical.Yaw;
        float origParticlePitch = particleGenerator.Physical.Pitch;
        float origParticleRoll = particleGenerator.Physical.Roll;
        var origSmokeDirection = smokeEmitter.Physical.Direction;

        foreach (var (host, _) in hosts)
            archive.AddNewAssetHost(host, layer);

        var scale = new Vector3(sx, sy, sz);
        var numFactor = new NumVector3(sx, sy, sz);
        float singleFactor = (sx + sy + sz) / 3f;

        var mutated = ArchiveModelTransformer.ApplyScale(archive, scale, host: HeadlessArchiveHost.Instance, notifyPerHost: false);
        Assert.Equal(7, mutated.Count);

        AssertNumVectorsEqual(new NumVector3(7f, 8f, 9f) * numFactor, lightning.Physical.StartPosition);
        AssertNumVectorsEqual(new NumVector3(17f, 18f, 19f) * numFactor, lightning.Physical.EndPosition);

        AssertNumVectorsEqual(new NumVector3(4f, 5f, 6f) * numFactor, effectLight.Physical.Center);
        Assert.Equal(3.5f * singleFactor, effectLight.Physical.Radius, 3);

        AssertNumVectorsEqual(new NumVector3(13f, 14f, 15f) * numFactor, rumble.Physical.Position);
        Assert.Equal(4.25f * singleFactor, rumble.Physical.Radius, 3);

        AssertNumVectorsEqual(new NumVector3(16f, 17f, 18f) * numFactor, screenWarp.Physical.Position);
        Assert.Equal(2.75f * singleFactor, screenWarp.Physical.Radius, 3);

        // Non-spherical effect dynamics scale positions only; orientations stay unchanged.
        AssertNumVectorsEqual(new NumVector3(1f, 2f, 3f) * numFactor, flamethrower.Physical.Position);
        AssertNumVectorsEqual(origFlameRotation, flamethrower.Physical.Rotation);

        AssertNumVectorsEqual(new NumVector3(10f, 11f, 12f) * numFactor, particleGenerator.Physical.Location);
        Assert.Equal(origParticleYaw, particleGenerator.Physical.Yaw, 4);
        Assert.Equal(origParticlePitch, particleGenerator.Physical.Pitch, 4);
        Assert.Equal(origParticleRoll, particleGenerator.Physical.Roll, 4);

        AssertNumVectorsEqual(new NumVector3(19f, 20f, 21f) * numFactor, smokeEmitter.Physical.Location);
        AssertNumVectorsEqual(origSmokeDirection, smokeEmitter.Physical.Direction);
    }

    [Fact]
    public void MetadataRegistration_ExposesDynamicPhysical_HidesDiscriminatorBytes_AndValidatesReferences()
    {
        AssetMetadataRegistration.EnsureRegistered();

        Type[] allEffectTypes =
        [
            typeof(EffectFlamethrowerDynamicAsset),
            typeof(EffectLightDynamicAsset),
            typeof(EffectLightningDynamicAsset),
            typeof(EffectParticleGeneratorDynamicAsset),
            typeof(EffectRumbleSphericalEmitterDynamicAsset),
            typeof(EffectScreenWarpDynamicAsset),
            typeof(EffectSmokeEmitterDynamicAsset)
        ];

        foreach (Type effectType in allEffectTypes)
        {
            AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(effectType);
            PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(effectType)["Physical"];
            Assert.NotNull(physicalProp);
            Assert.True(physicalProp.IsBrowsable);
            Assert.Equal("Dynamic", physicalProp.Category);
            Assert.IsType<EvilHopPhysicalTypeConverter>(physicalProp.Converter);
        }

        // ValidReferenceRequired checks
        Assert.NotNull(TypeDescriptor.GetProperties(typeof(EffectParticleGeneratorDynamicAsset))["TextureId"].Attributes[typeof(ValidReferenceRequiredAttribute)]);
        Assert.NotNull(TypeDescriptor.GetProperties(typeof(EffectRumbleSphericalEmitterDynamicAsset))["EffectId"].Attributes[typeof(ValidReferenceRequiredAttribute)]);
        Assert.NotNull(TypeDescriptor.GetProperties(typeof(EffectSmokeEmitterDynamicAsset))["TextureId"].Attributes[typeof(ValidReferenceRequiredAttribute)]);

        // Hidden Physical.*Type discriminator bytes on EffectParticleGeneratorDynamicAsset
        var pg = new EffectParticleGeneratorDynamicAsset();
        var pgPhysicalProp = TypeDescriptor.GetProperties(pg)["Physical"];
        var physicalChildren = pgPhysicalProp.Converter.GetProperties(
            context: null,
            pg.Physical,
            [BrowsableAttribute.Yes]);

        Assert.Null(physicalChildren[nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.AttachType)]);
        Assert.Null(physicalChildren[nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.MotionType)]);
        Assert.Null(physicalChildren[nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.VolumeType)]);
        Assert.Null(physicalChildren[nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.SystemType)]);
    }

    [Fact]
    public void DisplayMetadata_FormatInfo_MatchesLegacyAssetInfo()
    {
        var hosts = CreateAllSevenHosts();
        static string FormatId(uint id) => $"ID_{id:X8}";

        var byId = hosts.ToDictionary(h => h.Host.AssetID, h => h.Host);

        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(byId[0x30000001u], FormatId)); // Flamethrower
        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(byId[0x30000002u], FormatId)); // Light
        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(byId[0x30000003u], FormatId)); // Lightning
        Assert.Equal("ID_40000004", AssetHostDisplayMetadata.FormatInfo(byId[0x30000004u], FormatId)); // ParticleGenerator.TextureId
        Assert.Equal("ID_40000005", AssetHostDisplayMetadata.FormatInfo(byId[0x30000005u], FormatId)); // Rumble.EffectId
        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(byId[0x30000006u], FormatId)); // ScreenWarp
        Assert.Equal("ID_40000007", AssetHostDisplayMetadata.FormatInfo(byId[0x30000007u], FormatId)); // SmokeEmitter.TextureId
    }

    [Fact]
    public void PolymorphicConverter_SwitchesAll21Subtypes_SyncsDiscriminatorBytes_HandlesNull_AndRoundTrips()
    {
        AssetMetadataRegistration.EnsureRegistered();
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(typeof(EffectParticleGeneratorDynamicAsset));

        var pg = new EffectParticleGeneratorDynamicAsset
        {
            Id = new AssetId(0x55550001u),
            Name = "PG_POLY_TEST"
        };
        pg.Physical.Version = 1;

        var props = TypeDescriptor.GetProperties(pg);
        var attachProp = props[nameof(EffectParticleGeneratorDynamicAsset.Attach)];
        var motionProp = props[nameof(EffectParticleGeneratorDynamicAsset.Motion)];
        var volumeProp = props[nameof(EffectParticleGeneratorDynamicAsset.Volume)];
        var settingsProp = props[nameof(EffectParticleGeneratorDynamicAsset.Settings)];

        foreach (var prop in new[] { attachProp, motionProp, volumeProp, settingsProp })
        {
            Assert.NotNull(prop);
            var refreshAttr = prop.Attributes[typeof(RefreshPropertiesAttribute)] as RefreshPropertiesAttribute;
            Assert.NotNull(refreshAttr);
            Assert.Equal(RefreshProperties.All, refreshAttr.RefreshProperties);
            Assert.True(prop.Converter.GetStandardValuesSupported());
            Assert.True(prop.Converter.GetStandardValuesExclusive());
            Assert.True(prop.Converter.CanConvertFrom(typeof(string)));
            Assert.True(prop.Converter.CanConvertTo(typeof(string)));
        }

        // 3 AttachData subtypes
        (string Name, Type ExpectedType, byte ExpectedByte)[] attachCases =
        [
            ("Fixed", typeof(EffectParticleGeneratorDynamicAsset.AttachData.Fixed), 0),
            ("Entity", typeof(EffectParticleGeneratorDynamicAsset.AttachData.Entity), 1),
            ("EntityTag", typeof(EffectParticleGeneratorDynamicAsset.AttachData.EntityTag), 2)
        ];
        Assert.Equal(3, attachProp.Converter.GetStandardValues().Count);
        foreach (var (name, expectedType, expectedByte) in attachCases)
        {
            object converted = attachProp.Converter.ConvertFromInvariantString(name);
            Assert.IsType(expectedType, converted);
            Assert.Equal(name, attachProp.Converter.ConvertToInvariantString(converted));
            attachProp.SetValue(pg, converted);
            Assert.Equal(expectedByte, pg.Physical.AttachType);
            Assert.NotNull(attachProp.Converter.GetProperties(converted));
        }

        // 2 MotionData subtypes
        (string Name, Type ExpectedType, byte ExpectedByte)[] motionCases =
        [
            ("None", typeof(EffectParticleGeneratorDynamicAsset.MotionData.None), 0),
            ("Spiral", typeof(EffectParticleGeneratorDynamicAsset.MotionData.Spiral), 1)
        ];
        Assert.Equal(2, motionProp.Converter.GetStandardValues().Count);
        foreach (var (name, expectedType, expectedByte) in motionCases)
        {
            object converted = motionProp.Converter.ConvertFromInvariantString(name);
            Assert.IsType(expectedType, converted);
            Assert.Equal(name, motionProp.Converter.ConvertToInvariantString(converted));
            motionProp.SetValue(pg, converted);
            Assert.Equal(expectedByte, pg.Physical.MotionType);
        }

        // 6 VolumeData subtypes
        (string Name, Type ExpectedType, byte ExpectedByte)[] volumeCases =
        [
            ("Point", typeof(EffectParticleGeneratorDynamicAsset.VolumeData.Point), 0),
            ("Sphere", typeof(EffectParticleGeneratorDynamicAsset.VolumeData.Sphere), 1),
            ("Circle", typeof(EffectParticleGeneratorDynamicAsset.VolumeData.Circle), 2),
            ("Line", typeof(EffectParticleGeneratorDynamicAsset.VolumeData.Line), 3),
            ("Model", typeof(EffectParticleGeneratorDynamicAsset.VolumeData.Model), 4),
            ("Box", typeof(EffectParticleGeneratorDynamicAsset.VolumeData.Box), 5)
        ];
        Assert.Equal(6, volumeProp.Converter.GetStandardValues().Count);
        foreach (var (name, expectedType, expectedByte) in volumeCases)
        {
            object converted = volumeProp.Converter.ConvertFromInvariantString(name);
            Assert.IsType(expectedType, converted);
            Assert.Equal(name, volumeProp.Converter.ConvertToInvariantString(converted));
            volumeProp.SetValue(pg, converted);
            Assert.Equal(expectedByte, pg.Physical.VolumeType);
        }

        // 10 SystemSettings subtypes
        (string Name, Type ExpectedType, byte ExpectedByte)[] systemCases =
        [
            ("Dummy", typeof(EffectParticleGeneratorDynamicAsset.SystemSettings.Dummy), 0),
            ("Waterfall", typeof(EffectParticleGeneratorDynamicAsset.SystemSettings.Waterfall), 1),
            ("WaterfallMist", typeof(EffectParticleGeneratorDynamicAsset.SystemSettings.WaterfallMist), 2),
            ("WaterfallSplash", typeof(EffectParticleGeneratorDynamicAsset.SystemSettings.WaterfallSplash), 3),
            ("Snow", typeof(EffectParticleGeneratorDynamicAsset.SystemSettings.Snow), 4),
            ("Rain", typeof(EffectParticleGeneratorDynamicAsset.SystemSettings.Rain), 5),
            ("EarthDust", typeof(EffectParticleGeneratorDynamicAsset.SystemSettings.EarthDust), 6),
            ("Pop", typeof(EffectParticleGeneratorDynamicAsset.SystemSettings.Pop), 7),
            ("BurrowKickup", typeof(EffectParticleGeneratorDynamicAsset.SystemSettings.BurrowKickup), 8),
            ("Puffer", typeof(EffectParticleGeneratorDynamicAsset.SystemSettings.Puffer), 9)
        ];
        Assert.Equal(10, settingsProp.Converter.GetStandardValues().Count);
        foreach (var (name, expectedType, expectedByte) in systemCases)
        {
            object converted = settingsProp.Converter.ConvertFromInvariantString(name);
            Assert.IsType(expectedType, converted);
            Assert.Equal(name, settingsProp.Converter.ConvertToInvariantString(converted));
            settingsProp.SetValue(pg, converted);
            Assert.Equal(expectedByte, pg.Physical.SystemType);
        }

        // Null safety: displays clear label, returns empty child properties, does not clobber an overridden Physical.*Type
        Assert.Equal(EvilHopPolymorphicSubtypeConverter<EffectParticleGeneratorDynamicAsset.AttachData>.NullDisplayLabel, attachProp.Converter.ConvertToInvariantString(null));
        Assert.Empty(attachProp.Converter.GetProperties(null));
        pg.Attach = new EffectParticleGeneratorDynamicAsset.AttachData.Fixed();
        pg.Physical.AttachType = 2;
        attachProp.SetValue(pg, null);
        Assert.Equal((byte)2, pg.Physical.AttachType);

        // Pre-serialization sync when properties are mutated directly without TypeDescriptor
        pg.Attach = new EffectParticleGeneratorDynamicAsset.AttachData.EntityTag();
        pg.Motion = new EffectParticleGeneratorDynamicAsset.MotionData.Spiral();
        pg.Volume = new EffectParticleGeneratorDynamicAsset.VolumeData.Box();
        pg.Settings = new EffectParticleGeneratorDynamicAsset.SystemSettings.Rain();
        pg.Physical.AttachType = 0;
        pg.Physical.MotionType = 0;
        pg.Physical.VolumeType = 0;
        pg.Physical.SystemType = 0;

        var host = AssetHost.FromEvilHop(pg, GameVersion.Incredibles, Platform.GameCube);
        AssetRecord serialized = host.ToAssetRecord(GameVersion.Incredibles, Platform.GameCube);
        Assert.Equal((byte)2, pg.Physical.AttachType);
        Assert.Equal((byte)1, pg.Physical.MotionType);
        Assert.Equal((byte)5, pg.Physical.VolumeType);
        Assert.Equal((byte)5, pg.Physical.SystemType);

        var reloadedHost = AssetHost.FromRecord(serialized, preferEvilHop: true);
        var reloadedPg = Assert.IsType<EffectParticleGeneratorDynamicAsset>(reloadedHost.EvilHopAsset);
        Assert.IsType<EffectParticleGeneratorDynamicAsset.AttachData.EntityTag>(reloadedPg.Attach);
        Assert.IsType<EffectParticleGeneratorDynamicAsset.MotionData.Spiral>(reloadedPg.Motion);
        Assert.IsType<EffectParticleGeneratorDynamicAsset.VolumeData.Box>(reloadedPg.Volume);
        Assert.IsType<EffectParticleGeneratorDynamicAsset.SystemSettings.Rain>(reloadedPg.Settings);
    }

    [Fact]
    public void ParticleGenerator_PolymorphicSubtypeSelection_IsolatesMultiSelectHostsPreservesSameSubtypeAndAllowsDirectSet()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var pg1 = new EffectParticleGeneratorDynamicAsset
        {
            Id = new AssetId(0x55550011u),
            Name = "PG_MULTI_1"
        };
        pg1.Physical.Version = 1;

        var pg2 = new EffectParticleGeneratorDynamicAsset
        {
            Id = new AssetId(0x55550012u),
            Name = "PG_MULTI_2"
        };
        pg2.Physical.Version = 1;

        var wrapped1 = DynamicTypeDescriptor.Create(pg1);
        var wrapped2 = DynamicTypeDescriptor.Create(pg2);
        var props = TypeDescriptor.GetProperties(wrapped1);
        var attachProp = props[nameof(EffectParticleGeneratorDynamicAsset.Attach)];
        var motionProp = props[nameof(EffectParticleGeneratorDynamicAsset.Motion)];
        var volumeProp = props[nameof(EffectParticleGeneratorDynamicAsset.Volume)];
        var settingsProp = props[nameof(EffectParticleGeneratorDynamicAsset.Settings)];

        Assert.NotNull(attachProp);
        Assert.NotNull(motionProp);
        Assert.NotNull(volumeProp);
        Assert.NotNull(settingsProp);

        // Single ConvertFromInvariantString result applied to two hosts (simulating multi-select PropertyGrid edit)
        object convertedAttach = attachProp.Converter.ConvertFromInvariantString("Entity");
        attachProp.SetValue(wrapped1, convertedAttach);
        attachProp.SetValue(wrapped2, convertedAttach);

        object convertedMotion = motionProp.Converter.ConvertFromInvariantString("Spiral");
        motionProp.SetValue(wrapped1, convertedMotion);
        motionProp.SetValue(wrapped2, convertedMotion);

        object convertedVolume = volumeProp.Converter.ConvertFromInvariantString("Sphere");
        volumeProp.SetValue(wrapped1, convertedVolume);
        volumeProp.SetValue(wrapped2, convertedVolume);

        object convertedSettings = settingsProp.Converter.ConvertFromInvariantString("Rain");
        settingsProp.SetValue(wrapped1, convertedSettings);
        settingsProp.SetValue(wrapped2, convertedSettings);

        var attach1 = Assert.IsType<EffectParticleGeneratorDynamicAsset.AttachData.Entity>(pg1.Attach);
        var attach2 = Assert.IsType<EffectParticleGeneratorDynamicAsset.AttachData.Entity>(pg2.Attach);
        Assert.NotSame(attach1, attach2);
        attach1.EntityId = new AssetId(0x11112222u);
        attach1.Bone = 7;
        Assert.Equal(new AssetId(0u), attach2.EntityId);
        Assert.Equal((byte)0, attach2.Bone);

        var motion1 = Assert.IsType<EffectParticleGeneratorDynamicAsset.MotionData.Spiral>(pg1.Motion);
        var motion2 = Assert.IsType<EffectParticleGeneratorDynamicAsset.MotionData.Spiral>(pg2.Motion);
        Assert.NotSame(motion1, motion2);
        motion1.RadiusInner = 3.5f;
        Assert.Equal(0f, motion2.RadiusInner);

        var volume1 = Assert.IsType<EffectParticleGeneratorDynamicAsset.VolumeData.Sphere>(pg1.Volume);
        var volume2 = Assert.IsType<EffectParticleGeneratorDynamicAsset.VolumeData.Sphere>(pg2.Volume);
        Assert.NotSame(volume1, volume2);
        volume1.Radius = 9.25f;
        Assert.Equal(0f, volume2.Radius);

        var settings1 = Assert.IsType<EffectParticleGeneratorDynamicAsset.SystemSettings.Rain>(pg1.Settings);
        var settings2 = Assert.IsType<EffectParticleGeneratorDynamicAsset.SystemSettings.Rain>(pg2.Settings);
        Assert.NotSame(settings1, settings2);
        settings1.DropWidth = 2.75f;
        Assert.Equal(0f, settings2.DropWidth);

        // Re-selecting the same subtype preserves existing instance + field values AND syncs Physical.*Type discriminators
        pg1.Physical.AttachType = 0;
        pg1.Physical.MotionType = 0;
        pg1.Physical.VolumeType = 0;
        pg1.Physical.SystemType = 0;

        attachProp.SetValue(wrapped1, attachProp.Converter.ConvertFromInvariantString("Entity"));
        motionProp.SetValue(wrapped1, motionProp.Converter.ConvertFromInvariantString("Spiral"));
        volumeProp.SetValue(wrapped1, volumeProp.Converter.ConvertFromInvariantString("Sphere"));
        settingsProp.SetValue(wrapped1, settingsProp.Converter.ConvertFromInvariantString("Rain"));

        Assert.Same(attach1, pg1.Attach);
        Assert.Equal(new AssetId(0x11112222u), attach1.EntityId);
        Assert.Equal((byte)7, attach1.Bone);
        Assert.Equal((byte)1, pg1.Physical.AttachType);

        Assert.Same(motion1, pg1.Motion);
        Assert.Equal(3.5f, motion1.RadiusInner);
        Assert.Equal((byte)1, pg1.Physical.MotionType);

        Assert.Same(volume1, pg1.Volume);
        Assert.Equal(9.25f, volume1.Radius);
        Assert.Equal((byte)1, pg1.Physical.VolumeType);

        Assert.Same(settings1, pg1.Settings);
        Assert.Equal(2.75f, settings1.DropWidth);
        Assert.Equal((byte)5, pg1.Physical.SystemType);

        // Direct programmatic SetValue with caller-constructed instances replaces the existing instance normally
        var customAttach = new EffectParticleGeneratorDynamicAsset.AttachData.Entity { EntityId = new AssetId(0x33334444u), Bone = 3 };
        var customMotion = new EffectParticleGeneratorDynamicAsset.MotionData.Spiral { RadiusInner = 6.5f };
        var customVolume = new EffectParticleGeneratorDynamicAsset.VolumeData.Sphere { Radius = 12.5f };
        var customSettings = new EffectParticleGeneratorDynamicAsset.SystemSettings.Rain { DropWidth = 4.25f };

        attachProp.SetValue(wrapped1, customAttach);
        motionProp.SetValue(wrapped1, customMotion);
        volumeProp.SetValue(wrapped1, customVolume);
        settingsProp.SetValue(wrapped1, customSettings);

        Assert.Same(customAttach, pg1.Attach);
        Assert.Same(customMotion, pg1.Motion);
        Assert.Same(customVolume, pg1.Volume);
        Assert.Same(customSettings, pg1.Settings);
    }
}
