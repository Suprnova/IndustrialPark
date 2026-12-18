using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class EvilHopGameplayDynamicsTests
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

    private static readonly DynamicKind[] GameplayDynamicKinds =
    [
        DynamicKind.CameraPreset,
        DynamicKind.ContextObjectSpringboard,
        DynamicKind.FreezableObject,
        DynamicKind.INPickup,
        DynamicKind.InteractionSwitchLever,
        DynamicKind.InterestPointer,
        DynamicKind.Vent
    ];

    private sealed class StubModelAdapter : IModelResourceAdapter
    {
        private readonly RenderWareModelFile modelFile;
        private readonly bool specialBlend;

        public StubModelAdapter(uint assetId, RenderWareModelFile modelFile, Matrix? transformMatrix = null, bool specialBlend = false)
        {
            AssetID = assetId;
            this.modelFile = modelFile;
            TransformMatrix = transformMatrix ?? Matrix.Identity;
            this.specialBlend = specialBlend;
        }

        public uint AssetID { get; }
        public object TargetAsset => null;
        public string FileNameWithoutExtension => "stub_model";
        public Matrix TransformMatrix { get; }

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => modelFile;
        public bool SpecialBlendMode(SharpRenderer renderer) => specialBlend;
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
        renderer.frustum = new BoundingFrustum(Matrix.OrthoLH(200f, 200f, -200f, 200f));
        renderer.Camera = new SharpCamera { FarPlane = 500f };
        renderer.Camera.SetPosition(cameraPosition ?? new Vector3(0f, 0f, 50f));
        return renderer;
    }

    private static RenderWareModelFile CreateBoxModelFile(Vector3 center, float halfExtent)
    {
        var model = CreateStub<RenderWareModelFile>();
        model.vertexListG =
        [
            center + new Vector3(-halfExtent, -halfExtent, -halfExtent),
            center + new Vector3( halfExtent, -halfExtent, -halfExtent),
            center + new Vector3( halfExtent,  halfExtent, -halfExtent),
            center + new Vector3(-halfExtent,  halfExtent, -halfExtent),
            center + new Vector3(-halfExtent, -halfExtent,  halfExtent),
            center + new Vector3( halfExtent, -halfExtent,  halfExtent),
            center + new Vector3( halfExtent,  halfExtent,  halfExtent),
            center + new Vector3(-halfExtent,  halfExtent,  halfExtent),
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

    private static (AssetHost Host, EvilAsset Asset)[] CreateAllSevenHosts()
    {
        var camPreset = new CameraPresetDynamicAsset
        {
            Id = new AssetId(0x10000001u),
            Name = "CAM_PRESET",
            CheckpointId = new AssetId(0x20000001u)
        };
        camPreset.Physical.Location = new NumVector3(1f, 2f, 3f);
        camPreset.Physical.Yaw = MathUtil.DegreesToRadians(30f);
        camPreset.Physical.Pitch = MathUtil.DegreesToRadians(15f);
        camPreset.Physical.Roll = MathUtil.DegreesToRadians(-10f);

        var springboard = new ContextObjectSpringboardDynamicAsset
        {
            Id = new AssetId(0x10000002u),
            Name = "SPRINGBOARD"
        };
        springboard.Physical.Position = new NumVector3(4f, 5f, 6f);
        springboard.Physical.Yaw = MathUtil.DegreesToRadians(45f);
        springboard.Physical.Pitch = MathUtil.DegreesToRadians(10f);
        springboard.Physical.Roll = MathUtil.DegreesToRadians(5f);
        springboard.Physical.ModelId = new AssetId(0x20000002u);

        var freezable = new FreezableObjectDynamicAsset
        {
            Id = new AssetId(0x10000003u),
            Name = "FREEZABLE"
        };
        freezable.Physical.Position = new NumVector3(7f, 8f, 9f);
        freezable.Physical.ModelId = new AssetId(0x20000003u);

        var inPickup = new INPickupDynamicAsset
        {
            Id = new AssetId(0x10000004u),
            Name = "IN_PICKUP"
        };
        inPickup.Physical.Position = new NumVector3(10f, 11f, 12f);
        inPickup.Physical.TypeHash = 0x20000004u;

        var lever = new InteractionSwitchLeverDynamicAsset
        {
            Id = new AssetId(0x10000005u),
            Name = "SWITCH_LEVER"
        };
        lever.Physical.Position = new NumVector3(13f, 14f, 15f);
        lever.Physical.Yaw = MathUtil.DegreesToRadians(60f);
        lever.Physical.ModelId = new AssetId(0x20000005u);

        var interestPointer = new InterestPointerDynamicAsset
        {
            Id = new AssetId(0x10000006u),
            Name = "INTEREST_POINTER"
        };
        interestPointer.Physical.Position = new NumVector3(16f, 17f, 18f);
        interestPointer.Physical.Yaw = 90f;
        interestPointer.Physical.Pitch = 20f;
        interestPointer.Physical.Roll = -5f;

        var vent = new VentDynamicAsset
        {
            Id = new AssetId(0x10000007u),
            Name = "VENT",
            VentTypeId = new AssetId(0x20000007u)
        };
        vent.Physical.Location = new NumVector3(19f, 20f, 21f);
        vent.Physical.Direction = new NumVector3(
            MathUtil.DegreesToRadians(120f),
            MathUtil.DegreesToRadians(25f),
            MathUtil.DegreesToRadians(-15f));

        return
        [
            (AssetHost.FromEvilHop(camPreset, GameVersion.Incredibles, Platform.GameCube), camPreset),
            (AssetHost.FromEvilHop(springboard, GameVersion.Ratatouille, Platform.GameCube), springboard),
            (AssetHost.FromEvilHop(freezable, GameVersion.Incredibles, Platform.GameCube), freezable),
            (AssetHost.FromEvilHop(inPickup, GameVersion.Incredibles, Platform.GameCube), inPickup),
            (AssetHost.FromEvilHop(lever, GameVersion.Ratatouille, Platform.GameCube), lever),
            (AssetHost.FromEvilHop(interestPointer, GameVersion.Incredibles, Platform.GameCube), interestPointer),
            (AssetHost.FromEvilHop(vent, GameVersion.Incredibles, Platform.GameCube), vent)
        ];
    }

    [Fact]
    public void Policy_OptsInAllSevenGameplayDynamicKinds_AndCreatesTypedDefaults()
    {
        Assert.Equal(51, EvilHopStoragePolicy.OptInDynamicKinds.Count);

        foreach (DynamicKind kind in GameplayDynamicKinds)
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
    }

    [Fact]
    public void RenderAdapterFactory_CreatesRenderAndPickAdaptersForAllSevenKinds()
    {
        var renderer = CreateHeadlessRenderer();

        foreach (var (host, _) in CreateAllSevenHosts())
        {
            var renderAdapter = DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, renderer.Assets, archiveContext: null);
            Assert.NotNull(renderAdapter);
            var pickAdapter = DefaultAssetAdapterFactory.Instance.CreatePickAdapter(host, renderAdapter);
            Assert.NotNull(pickAdapter);

            renderAdapter.CalculateTransformation(renderer);
            Assert.Equal(host.AssetID, renderAdapter.AssetID);
            Assert.Same(host, renderAdapter.TargetAsset);
        }
    }

    [Fact]
    public void PyramidAdapters_MatchLegacyScalePreRotationAndRotationUnits()
    {
        var renderer = CreateHeadlessRenderer();

        var camPreset = new CameraPresetDynamicAsset { Id = new AssetId(1u), Name = "CAM" };
        camPreset.Physical.Location = new NumVector3(1f, 2f, 3f);
        camPreset.Physical.Yaw = MathUtil.PiOverTwo;
        camPreset.Physical.Pitch = 0.25f;
        camPreset.Physical.Roll = -0.1f;
        var camHost = AssetHost.FromEvilHop(camPreset, GameVersion.Incredibles, Platform.GameCube);
        var camAdapter = Assert.IsType<EvilHopPyramidDynaRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(camHost, renderer.Assets, null));
        camAdapter.CalculateTransformation(renderer);
        Matrix expectedCamWorld = Matrix.RotationYawPitchRoll(MathUtil.PiOverTwo, 0.25f, -0.1f) * Matrix.Translation(1f, 2f, 3f);
        Assert.Equal(expectedCamWorld, camAdapter.World);

        var interestPointer = new InterestPointerDynamicAsset { Id = new AssetId(2u), Name = "IP" };
        interestPointer.Physical.Position = new NumVector3(4f, 5f, 6f);
        interestPointer.Physical.Yaw = 90f;
        interestPointer.Physical.Pitch = 30f;
        interestPointer.Physical.Roll = -15f;
        var ipHost = AssetHost.FromEvilHop(interestPointer, GameVersion.Incredibles, Platform.GameCube);
        var ipAdapter = Assert.IsType<EvilHopPyramidDynaRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(ipHost, renderer.Assets, null));
        ipAdapter.CalculateTransformation(renderer);
        Matrix expectedIpWorld = Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(90f),
                MathUtil.DegreesToRadians(30f),
                MathUtil.DegreesToRadians(-15f))
            * Matrix.Translation(4f, 5f, 6f);
        Assert.Equal(expectedIpWorld, ipAdapter.World);

        var vent = new VentDynamicAsset { Id = new AssetId(3u), Name = "VENT" };
        vent.Physical.Location = new NumVector3(7f, 8f, 9f);
        vent.Physical.Direction = new NumVector3(0.5f, 0.25f, 0.1f);
        var ventHost = AssetHost.FromEvilHop(vent, GameVersion.Incredibles, Platform.GameCube);
        var ventAdapter = Assert.IsType<EvilHopPyramidDynaRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(ventHost, renderer.Assets, null));
        ventAdapter.CalculateTransformation(renderer);
        Matrix expectedVentWorld = Matrix.RotationX(-MathUtil.PiOverTwo)
            * Matrix.RotationYawPitchRoll(0.5f, 0.25f, 0.1f)
            * Matrix.Translation(7f, 8f, 9f);
        Assert.Equal(expectedVentWorld, ventAdapter.World);
    }

    [Fact]
    public void SpringboardRenderAdapter_PremultipliesModelTransformAndAppliesEntityLod()
    {
        const uint modelId = 0x77770001u;
        var modelFile = CreateBoxModelFile(Vector3.Zero, 1f);
        Matrix modelTransform = Matrix.Scaling(2f, 3f, 4f);

        var sceneState = new SceneStateService { RenderBasedOnLodt = true };
        sceneState.SetLodMaxDistance(modelId, 10f);

        var assetRenderer = new AssetRenderer(sceneState: sceneState) { PauseMatrixRecalculation = true };
        assetRenderer.AddModelAdapter(new StubModelAdapter(modelId, modelFile, modelTransform));
        var renderer = CreateHeadlessRenderer(assetRenderer, sceneState, cameraPosition: new Vector3(0f, 0f, 25f));

        var springboard = new ContextObjectSpringboardDynamicAsset { Id = new AssetId(0x55550001u), Name = "SB" };
        springboard.Physical.ModelId = new AssetId(modelId);
        springboard.Physical.Position = new NumVector3(0f, 0f, 0f);
        springboard.Physical.Yaw = 0.5f;
        springboard.Physical.Pitch = 0.25f;
        springboard.Physical.Roll = 0.1f;

        var host = AssetHost.FromEvilHop(springboard, GameVersion.Ratatouille, Platform.GameCube);
        var adapter = Assert.IsType<EvilHopModelFallbackDynaRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, assetRenderer, null));
        adapter.CalculateTransformation(renderer);

        Matrix expectedWorld = modelTransform * Matrix.RotationYawPitchRoll(0.5f, 0.25f, 0.1f) * Matrix.Translation(0f, 0f, 0f);
        Assert.Equal(expectedWorld, adapter.World);

        // Camera at z=25 is beyond model LOD maxDistance=10 => culled.
        Assert.False(adapter.ShouldDraw(renderer));

        // Camera at z=5 is within maxDistance=10 => drawn.
        renderer.Camera.SetPosition(new Vector3(0f, 0f, 5f));
        Assert.True(adapter.ShouldDraw(renderer));
    }

    [Fact]
    public void InPickupRenderAdapter_MergesDualModelBoundsAppliesMaxLodAndPicksClosestAtomic()
    {
        const uint typeHash = 0xCAFEBABEu;
        const uint primaryModelId = 0x88880001u;
        const uint pulseModelId = 0x88880002u;

        var primaryModel = CreateBoxModelFile(new Vector3(0f, 0f, 0f), 1f);
        var pulseModel = CreateBoxModelFile(new Vector3(0f, 0f, 5f), 1f);

        var sceneState = new SceneStateService { RenderBasedOnLodt = true };
        sceneState.SetLodMaxDistance(primaryModelId, 10f);
        sceneState.SetLodMaxDistance(pulseModelId, 30f);

        var assetRenderer = new AssetRenderer(sceneState: sceneState) { PauseMatrixRecalculation = true };
        assetRenderer.AddModelAdapter(new StubModelAdapter(primaryModelId, primaryModel));
        assetRenderer.AddModelAdapter(new StubModelAdapter(pulseModelId, pulseModel));
        var renderer = CreateHeadlessRenderer(assetRenderer, sceneState, cameraPosition: new Vector3(0f, 0f, 20f));

        var inPickup = new INPickupDynamicAsset { Id = new AssetId(0x55550002u), Name = "IN_PKUP" };
        inPickup.Physical.TypeHash = typeHash;
        inPickup.Physical.Position = new NumVector3(0f, 0f, 0f);
        var host = AssetHost.FromEvilHop(inPickup, GameVersion.Incredibles, Platform.GameCube);
        var adapter = Assert.IsType<EvilHopInPickupDynaRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, assetRenderer, null));

        bool hadPrevious = AssetTPIK.tpikEntries.TryGetValue(typeHash, out var previousEntry);
        try
        {
            // Fallback 0.5f cube when TPIK entry is absent (unit cube [-0.5, 0.5] scaled by 0.5f => [-0.25, 0.25]).
            AssetTPIK.tpikEntries.Remove(typeHash);
            adapter.CalculateTransformation(renderer);
            BoundingBox fallbackBox = adapter.GetBoundingBox();
            Assert.Equal(-0.25f, fallbackBox.Minimum.X, 4);
            Assert.Equal(0.25f, fallbackBox.Maximum.X, 4);

            // Dual-model merged bounds, max LOD distance, and closest atomic raycast hit.
            AssetTPIK.tpikEntries[typeHash] = new EntryTPIK
            {
                PickupHash = typeHash,
                Model = primaryModelId,
                PulseModel = pulseModelId,
                ColorRed = 1f,
                ColorGreen = 0.5f,
                ColorBlue = 0.25f
            };

            adapter.CalculateTransformation(renderer);
            BoundingBox mergedBox = adapter.GetBoundingBox();
            Assert.Equal(-1f, mergedBox.Minimum.Z, 4);
            Assert.Equal(6f, mergedBox.Maximum.Z, 4);

            // Distance 20 is > primary LOD (10) but <= pulse LOD (30) => should draw.
            Assert.True(adapter.ShouldDraw(renderer));

            // Distance 40 exceeds max(10, 30) => culled.
            renderer.Camera.SetPosition(new Vector3(0f, 0f, 40f));
            Assert.False(adapter.ShouldDraw(renderer));

            // Ray from z=20 towards -Z hits pulse box at z=6 (distance 14) before primary box at z=1 (distance 19).
            renderer.Camera.SetPosition(new Vector3(0f, 0f, 20f));
            float? hit = adapter.GetIntersectionPosition(renderer, new Ray(new Vector3(0f, 0f, 20f), new Vector3(0f, 0f, -1f)));
            Assert.True(hit.HasValue);
            Assert.Equal(14f, hit.Value, 3);
        }
        finally
        {
            if (hadPrevious)
                AssetTPIK.tpikEntries[typeHash] = previousEntry;
            else
                AssetTPIK.tpikEntries.Remove(typeHash);
        }
    }

    [Fact]
    public void InPickupRenderAdapter_EmptyModelsFallBackToPositionCube_AndPulseOnlyUsesPulseBounds()
    {
        const uint typeHash = 0xCAFEBABFu;
        const uint emptyPrimaryModelId = 0x88880011u;
        const uint emptyPulseModelId = 0x88880012u;
        const uint validPulseModelId = 0x88880013u;

        static RenderWareModelFile CreateEmptyModelFile()
        {
            var model = CreateStub<RenderWareModelFile>();
            model.vertexListG = [];
            model.triangleList = [];
            model.atomicBounds = [];
            return model;
        }

        var emptyPrimary = CreateEmptyModelFile();
        var emptyPulse = CreateEmptyModelFile();
        var validPulse = CreateBoxModelFile(new Vector3(0f, 0f, 5f), 1f);

        var sceneState = new SceneStateService();
        var assetRenderer = new AssetRenderer(sceneState: sceneState) { PauseMatrixRecalculation = true };
        assetRenderer.AddModelAdapter(new StubModelAdapter(emptyPrimaryModelId, emptyPrimary));
        assetRenderer.AddModelAdapter(new StubModelAdapter(emptyPulseModelId, emptyPulse));
        assetRenderer.AddModelAdapter(new StubModelAdapter(validPulseModelId, validPulse));
        var renderer = CreateHeadlessRenderer(assetRenderer, sceneState);

        var inPickup = new INPickupDynamicAsset { Id = new AssetId(0x55550003u), Name = "IN_PKUP_EMPTY" };
        inPickup.Physical.TypeHash = typeHash;
        inPickup.Physical.Position = new NumVector3(10f, 20f, 30f);
        var host = AssetHost.FromEvilHop(inPickup, GameVersion.Incredibles, Platform.GameCube);
        var adapter = Assert.IsType<EvilHopInPickupDynaRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(host, assetRenderer, null));

        bool hadPrevious = AssetTPIK.tpikEntries.TryGetValue(typeHash, out var previousEntry);
        try
        {
            // Non-null models with empty geometry fall back to a 0.5-scaled cube anchored at Position (not origin).
            AssetTPIK.tpikEntries[typeHash] = new EntryTPIK
            {
                PickupHash = typeHash,
                Model = emptyPrimaryModelId,
                PulseModel = emptyPulseModelId
            };
            adapter.CalculateTransformation(renderer);
            BoundingBox emptyFallbackBox = adapter.GetBoundingBox();
            Assert.Equal(9.75f, emptyFallbackBox.Minimum.X, 4);
            Assert.Equal(19.75f, emptyFallbackBox.Minimum.Y, 4);
            Assert.Equal(29.75f, emptyFallbackBox.Minimum.Z, 4);
            Assert.Equal(10.25f, emptyFallbackBox.Maximum.X, 4);
            Assert.Equal(20.25f, emptyFallbackBox.Maximum.Y, 4);
            Assert.Equal(30.25f, emptyFallbackBox.Maximum.Z, 4);

            // Null primary model paired with a valid pulse model uses the transformed pulse model bounds.
            AssetTPIK.tpikEntries[typeHash] = new EntryTPIK
            {
                PickupHash = typeHash,
                Model = 0u,
                PulseModel = validPulseModelId
            };
            adapter.CalculateTransformation(renderer);
            BoundingBox nullPrimaryPulseBox = adapter.GetBoundingBox();
            Assert.Equal(9f, nullPrimaryPulseBox.Minimum.X, 4);
            Assert.Equal(19f, nullPrimaryPulseBox.Minimum.Y, 4);
            Assert.Equal(34f, nullPrimaryPulseBox.Minimum.Z, 4);
            Assert.Equal(11f, nullPrimaryPulseBox.Maximum.X, 4);
            Assert.Equal(21f, nullPrimaryPulseBox.Maximum.Y, 4);
            Assert.Equal(36f, nullPrimaryPulseBox.Maximum.Z, 4);

            // Non-null empty primary model paired with a valid pulse model also uses the transformed pulse model bounds.
            AssetTPIK.tpikEntries[typeHash] = new EntryTPIK
            {
                PickupHash = typeHash,
                Model = emptyPrimaryModelId,
                PulseModel = validPulseModelId
            };
            adapter.CalculateTransformation(renderer);
            BoundingBox emptyPrimaryPulseBox = adapter.GetBoundingBox();
            Assert.Equal(9f, emptyPrimaryPulseBox.Minimum.X, 4);
            Assert.Equal(19f, emptyPrimaryPulseBox.Minimum.Y, 4);
            Assert.Equal(34f, emptyPrimaryPulseBox.Minimum.Z, 4);
            Assert.Equal(11f, emptyPrimaryPulseBox.Maximum.X, 4);
            Assert.Equal(21f, emptyPrimaryPulseBox.Maximum.Y, 4);
            Assert.Equal(36f, emptyPrimaryPulseBox.Maximum.Z, 4);
        }
        finally
        {
            if (hadPrevious)
                AssetTPIK.tpikEntries[typeHash] = previousEntry;
            else
                AssetTPIK.tpikEntries.Remove(typeHash);
        }
    }

    [Fact]
    public void TransformAdapters_EnforceMoveOnlyYawOnlyDegreesAndRadians()
    {
        // FreezableObject: move-only
        var freezable = new FreezableObjectDynamicAsset { Id = new AssetId(1u), Name = "FRZ" };
        var freezableAdapter = EvilHopAssetTransformAdapter.Create(AssetHost.FromEvilHop(freezable, GameVersion.Incredibles, Platform.GameCube));
        Assert.NotNull(freezableAdapter);
        Assert.True(freezableAdapter.CanMove);
        Assert.False(freezableAdapter.CanRotate);
        freezableAdapter.Position = new Vector3(1f, 2f, 3f);
        Assert.Equal(new NumVector3(1f, 2f, 3f), freezable.Physical.Position);

        // INPickup: move-only
        var inPickup = new INPickupDynamicAsset { Id = new AssetId(2u), Name = "PKUP" };
        var inPickupAdapter = EvilHopAssetTransformAdapter.Create(AssetHost.FromEvilHop(inPickup, GameVersion.Incredibles, Platform.GameCube));
        Assert.NotNull(inPickupAdapter);
        Assert.True(inPickupAdapter.CanMove);
        Assert.False(inPickupAdapter.CanRotate);
        inPickupAdapter.Position = new Vector3(4f, 5f, 6f);
        Assert.Equal(new NumVector3(4f, 5f, 6f), inPickup.Physical.Position);

        // InteractionSwitchLever: yaw-only radians, pitch & roll locked to 0
        var lever = new InteractionSwitchLeverDynamicAsset { Id = new AssetId(3u), Name = "LEVER" };
        var leverAdapter = EvilHopAssetTransformAdapter.Create(AssetHost.FromEvilHop(lever, GameVersion.Ratatouille, Platform.GameCube));
        Assert.NotNull(leverAdapter);
        Assert.True(leverAdapter.CanMove);
        Assert.True(leverAdapter.CanRotate);
        leverAdapter.RotationEulerDegrees = new Vector3(90f, 45f, 30f);
        Assert.Equal(MathUtil.DegreesToRadians(90f), lever.Physical.Yaw, 4);
        Assert.Equal(90f, leverAdapter.RotationEulerDegrees.X, 4);
        Assert.Equal(0f, leverAdapter.RotationEulerDegrees.Y, 4);
        Assert.Equal(0f, leverAdapter.RotationEulerDegrees.Z, 4);

        // InterestPointer: raw degrees
        var interestPointer = new InterestPointerDynamicAsset { Id = new AssetId(4u), Name = "IP" };
        var ipAdapter = EvilHopAssetTransformAdapter.Create(AssetHost.FromEvilHop(interestPointer, GameVersion.Incredibles, Platform.GameCube));
        Assert.NotNull(ipAdapter);
        Assert.True(ipAdapter.CanRotate);
        ipAdapter.RotationEulerDegrees = new Vector3(90f, 30f, -15f);
        Assert.Equal(90f, interestPointer.Physical.Yaw, 4);
        Assert.Equal(30f, interestPointer.Physical.Pitch, 4);
        Assert.Equal(-15f, interestPointer.Physical.Roll, 4);
        Assert.Equal(new Vector3(90f, 30f, -15f), ipAdapter.RotationEulerDegrees);

        // CameraPreset: radians
        var camPreset = new CameraPresetDynamicAsset { Id = new AssetId(5u), Name = "CAM" };
        var camAdapter = EvilHopAssetTransformAdapter.Create(AssetHost.FromEvilHop(camPreset, GameVersion.Incredibles, Platform.GameCube));
        Assert.NotNull(camAdapter);
        camAdapter.Position = new Vector3(7f, 8f, 9f);
        camAdapter.RotationEulerDegrees = new Vector3(90f, 45f, -30f);
        Assert.Equal(new NumVector3(7f, 8f, 9f), camPreset.Physical.Location);
        Assert.Equal(MathUtil.DegreesToRadians(90f), camPreset.Physical.Yaw, 4);
        Assert.Equal(MathUtil.DegreesToRadians(45f), camPreset.Physical.Pitch, 4);
        Assert.Equal(MathUtil.DegreesToRadians(-30f), camPreset.Physical.Roll, 4);

        // ContextObjectSpringboard: radians
        var springboard = new ContextObjectSpringboardDynamicAsset { Id = new AssetId(6u), Name = "SB" };
        var sbAdapter = EvilHopAssetTransformAdapter.Create(AssetHost.FromEvilHop(springboard, GameVersion.Ratatouille, Platform.GameCube));
        Assert.NotNull(sbAdapter);
        sbAdapter.RotationEulerDegrees = new Vector3(180f, 60f, 15f);
        Assert.Equal(MathUtil.DegreesToRadians(180f), springboard.Physical.Yaw, 4);
        Assert.Equal(MathUtil.DegreesToRadians(60f), springboard.Physical.Pitch, 4);
        Assert.Equal(MathUtil.DegreesToRadians(15f), springboard.Physical.Roll, 4);

        // Vent: radians in Physical.Direction
        var vent = new VentDynamicAsset { Id = new AssetId(7u), Name = "VENT" };
        var ventAdapter = EvilHopAssetTransformAdapter.Create(AssetHost.FromEvilHop(vent, GameVersion.Incredibles, Platform.GameCube));
        Assert.NotNull(ventAdapter);
        ventAdapter.Position = new Vector3(10f, 20f, 30f);
        ventAdapter.RotationEulerDegrees = new Vector3(45f, 30f, -60f);
        Assert.Equal(new NumVector3(10f, 20f, 30f), vent.Physical.Location);
        Assert.Equal(MathUtil.DegreesToRadians(45f), vent.Physical.Direction.X, 4);
        Assert.Equal(MathUtil.DegreesToRadians(30f), vent.Physical.Direction.Y, 4);
        Assert.Equal(MathUtil.DegreesToRadians(-60f), vent.Physical.Direction.Z, 4);
    }

    [Fact]
    public void HostLookupsAndArchiveScaling_HandleAllSevenGameplayDynamics()
    {
        var archive = CreateHeadlessArchive(GameVersion.Incredibles, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        var hosts = CreateAllSevenHosts();
        foreach (var (host, _) in hosts)
        {
            Assert.True(EvilHopHostLookups.TryExtractWorldPosition(host, out var pos));
            Assert.NotEqual(NumVector3.Zero, pos);
            archive.AddNewAssetHost(host, layer);
        }

        var scalableTypes = ArchiveModelTransformer.ScalableAssetTypesOnArchive(archive).ToHashSet();
        Assert.Contains(AssetType.Dynamic, scalableTypes);

        var mutated = ArchiveModelTransformer.ApplyScale(archive, new Vector3(2f, 3f, 4f));
        Assert.Equal(7, mutated.Count);

        Assert.Equal(new NumVector3(2f, 6f, 12f), ((CameraPresetDynamicAsset)hosts[0].Asset).Physical.Location);
        Assert.Equal(new NumVector3(8f, 15f, 24f), ((ContextObjectSpringboardDynamicAsset)hosts[1].Asset).Physical.Position);
        Assert.Equal(new NumVector3(14f, 24f, 36f), ((FreezableObjectDynamicAsset)hosts[2].Asset).Physical.Position);
        Assert.Equal(new NumVector3(20f, 33f, 48f), ((INPickupDynamicAsset)hosts[3].Asset).Physical.Position);
        Assert.Equal(new NumVector3(26f, 42f, 60f), ((InteractionSwitchLeverDynamicAsset)hosts[4].Asset).Physical.Position);
        Assert.Equal(new NumVector3(32f, 51f, 72f), ((InterestPointerDynamicAsset)hosts[5].Asset).Physical.Position);
        Assert.Equal(new NumVector3(38f, 60f, 84f), ((VentDynamicAsset)hosts[6].Asset).Physical.Location);
    }

    [Fact]
    public void MetadataRegistration_ExposesPhysicalCategorySpringboardSizeAndVentTypeValidation()
    {
        AssetMetadataRegistration.EnsureRegistered();
        var registry = AssetMetadataRegistry.Default;

        Type[] dynamicTypes =
        [
            typeof(CameraPresetDynamicAsset),
            typeof(ContextObjectSpringboardDynamicAsset),
            typeof(FreezableObjectDynamicAsset),
            typeof(INPickupDynamicAsset),
            typeof(InteractionSwitchLeverDynamicAsset),
            typeof(InterestPointerDynamicAsset),
            typeof(VentDynamicAsset)
        ];

        foreach (Type dynamicType in dynamicTypes)
        {
            Assert.True(registry.TryGetPropertyOverride(dynamicType, "Physical", out var physOverride), $"Missing Physical override for {dynamicType.Name}");
            Assert.Equal("Dynamic", physOverride.Category);
            Assert.True(physOverride.IsBrowsable);
            Assert.Equal(typeof(EvilHopPhysicalTypeConverter), physOverride.TypeConverterType);
        }

        // EvilHopPhysicalPropertyPolicy.IsStructuralPropertyName("Size") remains true globally,
        // while IContextObjectSpringboardDynamicAsset.Size is explicitly visible in PropertyGrid.
        Assert.True(EvilHopPhysicalPropertyPolicy.IsStructuralPropertyName("Size"));
        var springboard = new ContextObjectSpringboardDynamicAsset();
        var wrapped = DynamicTypeDescriptor.Create(springboard);
        var physProp = TypeDescriptor.GetProperties(wrapped)["Physical"];
        Assert.NotNull(physProp);
        Assert.IsType<EvilHopPhysicalTypeConverter>(physProp.Converter);
        var childProps = physProp.Converter.GetProperties(context: null, physProp.GetValue(springboard), [BrowsableAttribute.Yes]);
        Assert.NotNull(childProps);
        Assert.NotNull(childProps[nameof(EvilHop.Assets.Physical.IContextObjectSpringboardDynamicAsset.Size)]);

        // VentDynamicAsset.VentTypeId requires a valid reference.
        Assert.True(registry.TryGetPropertyOverride(typeof(VentDynamicAsset), nameof(VentDynamicAsset.VentTypeId), out var ventRule));
        Assert.True(ventRule.IsValidReferenceRequired);
    }

    [Fact]
    public void DisplayMetadata_FormatInfo_MatchesLegacyAssetInfoForAllSevenKinds()
    {
        static string FormatId(uint id) => $"[0x{id:X8}]";
        var hosts = CreateAllSevenHosts();

        Assert.Equal("[0x20000001]", AssetHostDisplayMetadata.FormatInfo(hosts[0].Host, FormatId));
        Assert.Equal("[0x20000002]", AssetHostDisplayMetadata.FormatInfo(hosts[1].Host, FormatId));
        Assert.Equal("[0x20000003]", AssetHostDisplayMetadata.FormatInfo(hosts[2].Host, FormatId));
        Assert.Equal("[0x20000005]", AssetHostDisplayMetadata.FormatInfo(hosts[4].Host, FormatId));
        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(hosts[5].Host, FormatId));
        Assert.Equal("[0x20000007]", AssetHostDisplayMetadata.FormatInfo(hosts[6].Host, FormatId));

        // INPickup: fallback to TypeHash when absent from AssetTPIK.tpikEntries, resolved Model when present.
        const uint typeHash = 0x20000004u;
        const uint resolvedModelId = 0x30000004u;
        bool hadPrevious = AssetTPIK.tpikEntries.TryGetValue(typeHash, out var previousEntry);
        try
        {
            AssetTPIK.tpikEntries.Remove(typeHash);
            Assert.Equal("game_object:IN_pickup [0x20000004]", AssetHostDisplayMetadata.FormatInfo(hosts[3].Host, FormatId));

            AssetTPIK.tpikEntries[typeHash] = new EntryTPIK
            {
                PickupHash = typeHash,
                Model = resolvedModelId
            };
            Assert.Equal("game_object:IN_pickup [0x30000004]", AssetHostDisplayMetadata.FormatInfo(hosts[3].Host, FormatId));
        }
        finally
        {
            if (hadPrevious)
                AssetTPIK.tpikEntries[typeHash] = previousEntry;
            else
                AssetTPIK.tpikEntries.Remove(typeHash);
        }
    }
}
