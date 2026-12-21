using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using Buffer = SharpDX.Direct3D11.Buffer;

namespace IndustrialParkTest;

[Collection("MovementPreviewTests")]
public class Phase2NonEntityDecouplingTests
{
    private sealed class TrackingDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    private static T Uninitialized<T>(uint assetId = 0x1000u) where T : Asset
    {
        var asset = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        asset.assetID = assetId;
        asset.assetName = typeof(T).Name;
        return asset;
    }

    // -------------------------------------------------------------------------
    // 1. AssetVisibilityState & LegacyAssetVisibilityRegistry
    // -------------------------------------------------------------------------

    [Fact]
    public void AssetVisibilityState_DefaultsAndSharedPairsAndFogLightKitFlagsWork()
    {
        var state = new AssetVisibilityState();

        Assert.Equal(81, state.RegisteredAssetKinds.Count);
        Assert.True(state.IsHidden(DynamicKind.HUDCompassObject));
        Assert.False(state.IsHidden(AssetType.Camera));
        Assert.False(state.IsHidden(AssetType.JSP));
        Assert.False(state.IsHidden(AssetType.BSP));
        Assert.False(state.IsHidden(AssetType.SimpleObject));
        Assert.False(state.IsHidden(EvilHopExtensions.AssetTypeTrack));
        Assert.False(state.FogHidden);
        Assert.False(state.LightKitHidden);

        // Shared pair: JSP <-> BSP
        state.SetHidden(AssetType.JSP, true);
        Assert.True(state.IsHidden(AssetType.JSP));
        Assert.True(state.IsHidden(AssetType.BSP));
        state.SetHidden(AssetType.BSP, false);
        Assert.False(state.IsHidden(AssetType.JSP));
        Assert.False(state.IsHidden(AssetType.BSP));

        // Shared pair: SimpleObject <-> Track
        state.SetHidden(AssetType.SimpleObject, true);
        Assert.True(state.IsHidden(AssetType.SimpleObject));
        Assert.True(state.IsHidden(EvilHopExtensions.AssetTypeTrack));
        state.SetHidden(EvilHopExtensions.AssetTypeTrack, false);
        Assert.False(state.IsHidden(AssetType.SimpleObject));
        Assert.False(state.IsHidden(EvilHopExtensions.AssetTypeTrack));

        // Fog and LightKit flags
        state.FogHidden = true;
        state.LightKitHidden = true;
        Assert.True(state.FogHidden);
        Assert.True(state.LightKitHidden);

        // IsHidden(Asset)
        var fog = Uninitialized<AssetFOG>(0x10);
        fog.assetType = AssetType.Fog;
        var lkit = Uninitialized<AssetLKIT>(0x11);
        lkit.assetType = AssetType.LightKit;
        var cam = Uninitialized<AssetCAM>(0x12);
        cam.assetType = AssetType.Camera;
        var compass = Uninitialized<DynaHudCompassObject>(0x13);
        compass.assetType = AssetType.Dynamic;
        typeof(AssetDYNA).GetProperty("Type")!.SetValue(compass, DynamicKind.HUDCompassObject);

        Assert.True(state.IsHidden(fog));
        Assert.True(state.IsHidden(lkit));
        Assert.False(state.IsHidden(cam));
        state.SetHidden(AssetType.Camera, true);
        Assert.True(state.IsHidden(cam));
        Assert.True(state.IsHidden(compass));
    }

    [Fact]
    public void AssetVisibilityState_ExportImportRoundTripPreservesState()
    {
        var source = new AssetVisibilityState();
        source.SetHidden(AssetType.Camera, true);
        source.SetHidden(AssetType.JSP, true);
        source.SetHidden(DynamicKind.HUDCompassObject, false);
        source.SetHidden(DynamicKind.Ring, true);

        var exported = source.ExportDontRenderFlags();

        var target = new AssetVisibilityState();
        target.ImportDontRenderFlags(exported);

        Assert.True(target.IsHidden(AssetType.Camera));
        Assert.True(target.IsHidden(AssetType.JSP));
        Assert.True(target.IsHidden(AssetType.BSP));
        Assert.False(target.IsHidden(DynamicKind.HUDCompassObject));
        Assert.True(target.IsHidden(DynamicKind.Ring));
        Assert.False(target.IsHidden(AssetType.Marker));
    }

    [Fact]
    public void LegacyAssetVisibilityRegistry_HasNoReflectionFieldDependencies()
    {
        var fields = typeof(LegacyAssetVisibilityRegistry).GetFields(
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        Assert.DoesNotContain(fields, f => f.FieldType == typeof(FieldInfo));
        Assert.DoesNotContain(fields, f =>
            f.FieldType.IsGenericType && f.FieldType.GetGenericArguments().Contains(typeof(FieldInfo)));

        var backing = new AssetVisibilityState();
        var registry = new LegacyAssetVisibilityRegistry(backing);
        registry.SetHidden(AssetType.Marker, true);
        Assert.True(backing.IsHidden(AssetType.Marker));
    }

    // -------------------------------------------------------------------------
    // 2. SceneStateService
    // -------------------------------------------------------------------------

    [Fact]
    public void SceneStateService_ManagesLightKitsFogsPickupsLodsAndFlags()
    {
        var scene = new SceneStateService();

        Assert.Null(scene.SceneLightKit);
        Assert.Null(scene.ActiveFog);
        Assert.False(scene.RenderBasedOnLodt);
        Assert.True(scene.RenderBasedOnPipt);
        Assert.Equal(SharpRenderer.DefaultLODTDistance, scene.GetMaxDistance(0xDEADu));

        // LightKit stack
        var lkit1 = Uninitialized<AssetLKIT>(0x101);
        var lkit2 = Uninitialized<AssetLKIT>(0x102);
        scene.AddLightKit(lkit1);
        Assert.Same(lkit1, scene.SceneLightKit);
        scene.AddLightKit(lkit2);
        Assert.Same(lkit2, scene.SceneLightKit);
        scene.RemoveLightKit(lkit2);
        Assert.Same(lkit1, scene.SceneLightKit);
        scene.ClearActiveLightKit();
        Assert.Null(scene.SceneLightKit);

        // Fog stack
        var fog1 = Uninitialized<AssetFOG>(0x201);
        var fog2 = Uninitialized<AssetFOG>(0x202);
        scene.AddFog(fog1);
        scene.AddFog(fog2);
        Assert.Same(fog2, scene.ActiveFog);
        scene.RemoveFog(fog2);
        Assert.Same(fog1, scene.ActiveFog);
        scene.RemoveFog(fog1);
        Assert.Null(scene.ActiveFog);

        // PICK table
        var pickEntries = new[]
        {
            new PickupTableEntry(0xAAu, 0xBBu),
        };
        scene.RegisterPickEntries(pickEntries);
        Assert.True(scene.TryGetPickupModel(0xAAu, out uint modelId));
        Assert.Equal(0xBBu, modelId);
        scene.UnregisterPickEntries(pickEntries);
        Assert.False(scene.TryGetPickupModel(0xAAu, out _));

        // LODT max distances
        var lodEntries = new[]
        {
            new EntryLODT(GameVersion.BFBB) { BaseModel = 0xCCu, MaxDistance = 42.5f },
        };
        scene.RegisterLodEntries(lodEntries);
        Assert.Equal(42.5f, scene.GetMaxDistance(0xCCu));
        scene.UnregisterLodEntries(lodEntries);
        Assert.Equal(SharpRenderer.DefaultLODTDistance, scene.GetMaxDistance(0xCCu));

        // Flags
        scene.RenderBasedOnLodt = true;
        scene.RenderBasedOnPipt = false;
        Assert.True(scene.RenderBasedOnLodt);
        Assert.False(scene.RenderBasedOnPipt);
    }

    // -------------------------------------------------------------------------
    // 3. GpuResourceRegistry
    // -------------------------------------------------------------------------

    [Fact]
    public void GpuResourceRegistry_TracksReplacesReleasesAndDisposesDeterministically()
    {
        var registry = new GpuResourceRegistry();
        var r1 = new TrackingDisposable();
        var r2 = new TrackingDisposable();
        var shared1 = new TrackingDisposable();
        var shared2 = new TrackingDisposable();

        registry.SetResource(0x10u, r1);
        Assert.Same(r1, registry.GetResource<TrackingDisposable>(0x10u));
        Assert.Equal(1, registry.TrackedAssetResourceCount);

        // Replacing disposes previous
        registry.SetResource(0x10u, r2);
        Assert.Equal(1, r1.DisposeCount);
        Assert.Equal(0, r2.DisposeCount);
        Assert.Same(r2, registry.GetResource<TrackingDisposable>(0x10u));

        // Shared resource replace + release
        registry.SetSharedResource("shared-key", shared1);
        Assert.Same(shared1, registry.GetSharedResource<TrackingDisposable>("shared-key"));
        Assert.Equal(1, registry.TrackedSharedResourceCount);

        registry.SetSharedResource("shared-key", shared2);
        Assert.Equal(1, shared1.DisposeCount);
        Assert.Equal(0, shared2.DisposeCount);

        // ReleaseAsset disposes and removes
        registry.ReleaseAsset(0x10u);
        Assert.Equal(1, r2.DisposeCount);
        Assert.Null(registry.GetResource<TrackingDisposable>(0x10u));
        Assert.Equal(0, registry.TrackedAssetResourceCount);

        // DisposeAll disposes remaining shared resources but leaves registry usable
        registry.DisposeAll();
        Assert.Equal(1, shared2.DisposeCount);
        Assert.Equal(0, registry.TrackedSharedResourceCount);
        Assert.False(registry.IsDisposed);

        var r3 = new TrackingDisposable();
        registry.SetResource(0x20u, r3);
        Assert.Equal(1, registry.TrackedAssetResourceCount);

        // Dispose disposes all and is idempotent
        registry.Dispose();
        registry.Dispose();
        Assert.True(registry.IsDisposed);
        Assert.Equal(1, r3.DisposeCount);

        var r4 = new TrackingDisposable();
        Assert.Throws<ObjectDisposedException>(() => registry.SetResource(0x30u, r4));
        Assert.Equal(1, r4.DisposeCount);
    }

    // -------------------------------------------------------------------------
    // 4. AssetRenderer Subscriptions, Scene Descriptors, & Exportable Model
    // -------------------------------------------------------------------------

    [Fact]
    public void AssetRenderer_RegisterSubscriptions_FeedsSceneStateAndReleasesGpuResources()
    {
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UnixEpoch, "1970-01-01", false, false, false);
        var layer = archive.AddLayer(LayerType.Default);
        renderer.RegisterSubscriptions(archive);

        var lkit = Uninitialized<AssetLKIT>(0x3001u);
        lkit.assetType = AssetType.LightKit;
        var fog = new AssetFOG("TEST_FOG")
        {
            assetID = 0x3002u,
            Links = [new Link(GameVersion.BFBB) { EventSendBFBB = BFBBEvent.On }]
        };
        var pick = new EvilHop.Assets.PickupTableAsset { Id = new EvilHop.Common.AssetId(0x3003u), Name = "TEST_PICK" };
        pick.Entries.Add(new EvilHop.Assets.PickupTableAsset.Entry { PickupHash = 0x5555u, ModelId = new EvilHop.Common.AssetId(0x6666u) });
        var lodt = new AssetLODT("TEST_LODT")
        {
            assetID = 0x3004u,
            Entries = [new EntryLODT(GameVersion.BFBB) { BaseModel = 0x6666u, MaxDistance = 123.0f }]
        };
        var cam = new AssetCAM("TEST_CAM", Vector3.Zero, AssetTemplate.Camera) { assetID = 0x3005u };
        var gpuHandle = new TrackingDisposable();
        renderer.GpuResources.SetResource(cam.assetID, gpuHandle);

        archive.AddNewAssetHost(AssetHost.FromLegacy(lkit, archive.Platform), layer);
        archive.AddNewAssetHost(AssetHost.FromLegacy(fog, archive.Platform), layer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(pick, archive.Game, archive.Platform), layer);
        archive.AddNewAssetHost(AssetHost.FromLegacy(lodt, archive.Platform), layer);
        archive.AddNewAsset(cam, layer);

        Assert.Same(lkit, renderer.SceneState.SceneLightKit);
        Assert.Same(fog, renderer.SceneState.ActiveFog);
        Assert.True(renderer.SceneState.TryGetPickupModel(0x5555u, out uint resolvedPickupModel));
        Assert.Equal(0x6666u, resolvedPickupModel);
        Assert.Equal(123.0f, renderer.SceneState.GetMaxDistance(0x6666u));

        // Removing assets unregisters scene state and disposes GPU resources
        archive.RemoveAsset(lkit.assetID);
        archive.RemoveAsset(fog.assetID);
        archive.RemoveAsset(pick.Id.Value);
        archive.RemoveAsset(lodt.assetID);
        archive.RemoveAsset(cam.assetID);

        Assert.Null(renderer.SceneState.SceneLightKit);
        Assert.Null(renderer.SceneState.ActiveFog);
        Assert.False(renderer.SceneState.TryGetPickupModel(0x5555u, out _));
        Assert.Equal(SharpRenderer.DefaultLODTDistance, renderer.SceneState.GetMaxDistance(0x6666u));
        Assert.Equal(1, gpuHandle.DisposeCount);
    }

    [Fact]
    public void AssetRenderer_TryResolveExportableModel_ResolvesEntitiesPickupsEnemiesAndRingsViaAdapters()
    {
        var renderer = new AssetRenderer(visibility: new AssetVisibilityState()) { PauseMatrixRecalculation = true };
        var modl = new AssetMODL("EXPORT_MODL", Array.Empty<byte>()) { assetID = 0x4001u };
        var minf = new AssetMINF("EXPORT_MINF")
        {
            assetID = 0x4002u,
            References = [new MinfReference { Model = modl.assetID }]
        };
        renderer.AddToRenderingDictionary(modl);
        renderer.AddToRenderingDictionary(minf);

        // 1) AssetSIMP via MINF
        var simp = new AssetSIMP("EXPORT_SIMP", Vector3.Zero, AssetTemplate.Simple_Object)
        {
            assetID = 0x4010u,
            Model = minf.assetID
        };
        Assert.True(renderer.TryResolveExportableModel(simp, out var simpModl, out var simpName, out _, out var simpSkipped));
        Assert.Same(modl, simpModl);
        Assert.Equal("EXPORT_SIMP", simpName);
        Assert.Null(simpSkipped);

        // 2) AssetPKUP via SceneState PICK table
        renderer.SceneState.RegisterPickEntries([new PickupTableEntry(0x7777u, modl.assetID)]);
        var pkup = new AssetPKUP("EXPORT_PKUP", GameVersion.BFBB, Vector3.Zero, AssetTemplate.Shiny_Red)
        {
            assetID = 0x4011u,
            PickReferenceID = 0x7777u
        };
        Assert.True(renderer.TryResolveExportableModel(pkup, out var pkupModl, out var pkupName, out _, out var pkupSkipped));
        Assert.Same(modl, pkupModl);
        Assert.Equal("EXPORT_PKUP", pkupName);
        Assert.Null(pkupSkipped);

        // 3) DynaEnemyStandard
        var enemy = Uninitialized<DynaEnemyStandard>(0x4012u);
        enemy.assetName = "EXPORT_ENEMY";
        enemy.assetType = AssetType.Dynamic;
        typeof(AssetDYNA).GetProperty("Type")!.SetValue(enemy, DynamicKind.EnemySBStandard);
        enemy.Model = modl.assetID;
        Assert.True(renderer.TryResolveExportableModel(enemy, out var enemyModl, out var enemyName, out _, out var enemySkipped));
        Assert.Same(modl, enemyModl);
        Assert.Equal("EXPORT_ENEMY", enemyName);
        Assert.Null(enemySkipped);

        // 4) AssetTRIG is never exportable
        var trig = new AssetTRIG("EXPORT_TRIG", Vector3.Zero, AssetTemplate.Box_Trigger)
        {
            assetID = 0x4013u,
            Model = modl.assetID
        };
        Assert.False(renderer.TryResolveExportableModel(trig, out _, out _, out _, out var trigSkipped));
        Assert.Null(trigSkipped);

        // 5) Hidden type is skipped without error
        renderer.Visibility.SetHidden(AssetType.SimpleObject, true);
        Assert.False(renderer.TryResolveExportableModel(simp, out _, out _, out _, out var hiddenSkipped));
        Assert.Null(hiddenSkipped);
    }

    // -------------------------------------------------------------------------
    // 5. DefaultAssetAdapterFactory Coverage & Legacy Adapter Removal
    // -------------------------------------------------------------------------

    [Fact]
    public void DefaultAssetAdapterFactory_CreatesConcreteAdaptersForAllNonEntityAssetsAndLegacyAdaptersAreRemoved()
    {
        var assembly = typeof(AssetRenderer).Assembly;
        Assert.Null(assembly.GetType("IndustrialPark.LegacyRenderableAssetAdapter"));
        Assert.Null(assembly.GetType("IndustrialPark.LegacyModelResourceAdapter"));
        Assert.Null(assembly.GetType("IndustrialPark.DynaRingRenderAdapter"));
        Assert.Null(assembly.GetType("IndustrialPark.DynaPointerRenderAdapter"));
        Assert.Null(assembly.GetType("IndustrialPark.DynaEffectLightRenderAdapter"));
        Assert.Null(assembly.GetType("IndustrialPark.DynaTeleportRenderAdapter"));
        Assert.Null(assembly.GetType("IndustrialPark.DynaInPickupRenderAdapter"));
        Assert.Null(assembly.GetType("IndustrialPark.DynaPyramidRenderAdapter"));
        Assert.Null(assembly.GetType("IndustrialPark.DynaOrientedPyramidRenderAdapter"));

        var factory = new DefaultAssetAdapterFactory();
        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };

        // Render adapters for all non-Entity renderables
        Assert.IsType<JspRenderAdapter>(factory.CreateRenderAdapter(Uninitialized<AssetJSP>(1), renderer, null));
        Assert.IsType<CamRenderAdapter>(factory.CreateRenderAdapter(Uninitialized<AssetCAM>(2), renderer, null));
        Assert.IsType<MvptRenderAdapter>(factory.CreateRenderAdapter(Uninitialized<AssetMVPT>(8), renderer, null));
        Assert.IsType<MrkrRenderAdapter>(factory.CreateRenderAdapter(Uninitialized<AssetMRKR>(9), renderer, null));
        Assert.IsType<ZlinRenderAdapter>(factory.CreateRenderAdapter(Uninitialized<AssetZLIN>(10), renderer, null));
        Assert.IsType<VoluRenderAdapter>(factory.CreateRenderAdapter(Uninitialized<AssetVOLU>(11), renderer, null));
        Assert.IsType<SfxRenderAdapter>(factory.CreateRenderAdapter(Uninitialized<AssetSFX>(12), renderer, null));
        Assert.IsType<LiteRenderAdapter>(factory.CreateRenderAdapter(Uninitialized<AssetLITE>(13), renderer, null));
        Assert.IsType<SdfxRenderAdapter>(factory.CreateRenderAdapter(Uninitialized<AssetSDFX>(14), renderer, null));
        Assert.IsType<DynaEnemyRenderAdapter>(factory.CreateRenderAdapter(Uninitialized<DynaEnemyStandard>(15), renderer, null));

        // RenderableDynaRenderAdapter.Create fallback routing for untyped RenderableDynaBase vs RenderableRotatableDynaBase
        var untypedDyna = Uninitialized<DynaPointer>(16);
        var untypedRotatableDyna = Uninitialized<DynaGObjectRing>(17);
        Assert.IsType<RenderableDynaRenderAdapter>(RenderableDynaRenderAdapter.Create(untypedDyna));
        Assert.IsType<DynaRotatableCubeRenderAdapter>(RenderableDynaRenderAdapter.Create(untypedRotatableDyna));
        Assert.IsType<RenderableDynaRenderAdapter>(factory.CreateRenderAdapter(untypedDyna, renderer, null));
        Assert.IsType<DynaRotatableCubeRenderAdapter>(factory.CreateRenderAdapter(untypedRotatableDyna, renderer, null));

        // Model adapters
        Assert.IsType<ModlModelResourceAdapter>(factory.CreateModelAdapter(Uninitialized<AssetMODL>(21)));
        Assert.IsType<MinfModelResourceAdapter>(factory.CreateModelAdapter(Uninitialized<AssetMINF>(22)));

        // Scene descriptors
        Assert.NotNull(factory.CreateSceneDescriptor(Uninitialized<AssetPIPT>(30)));
        Assert.NotNull(factory.CreateSceneDescriptor(Uninitialized<AssetENV>(31)));
        Assert.NotNull(factory.CreateSceneDescriptor(Uninitialized<AssetFOG>(32)));
        Assert.NotNull(factory.CreateSceneDescriptor(Uninitialized<AssetLKIT>(33)));
        Assert.NotNull(factory.CreateSceneDescriptor(Uninitialized<AssetJSP_INFO>(34)));
        Assert.NotNull(factory.CreateSceneDescriptor(Uninitialized<AssetLODT>(36)));

        // Non-renderable asset returns null
        Assert.Null(factory.CreateRenderAdapter(Uninitialized<AssetTIMR>(40), renderer, null));
        Assert.Null(factory.CreateModelAdapter(Uninitialized<AssetTIMR>(40)));
        Assert.Null(factory.CreateSceneDescriptor(Uninitialized<AssetTIMR>(40)));
    }

    // -------------------------------------------------------------------------
    // 6. Reflection Decoupling Invariants
    // -------------------------------------------------------------------------

    [Fact]
    public void NonEntityAssetClasses_DoNotImplementLegacyRenderInterfacesOrOwnGpuFields()
    {
        Type[] nonEntityTypes =
        [
            typeof(AssetRenderWareModel),
            typeof(AssetMODL),
            typeof(AssetJSP),
            typeof(AssetMINF),
            typeof(AssetCAM),
            typeof(AssetMVPT),
            typeof(AssetMRKR),
            typeof(AssetZLIN),
            typeof(AssetVOLU),
            typeof(AssetSFX),
            typeof(AssetLITE),
            typeof(AssetSDFX),
            typeof(DynaEnemy),
            typeof(RenderableDynaBase),
            typeof(RenderableRotatableDynaBase),
        ];

        foreach (var type in nonEntityTypes)
        {
            Assert.False(typeof(IRenderableAsset).IsAssignableFrom(type), $"{type.Name} should not implement IRenderableAsset");
            Assert.False(typeof(IClickableAsset).IsAssignableFrom(type), $"{type.Name} should not implement IClickableAsset");
            Assert.False(typeof(IAssetWithModel).IsAssignableFrom(type), $"{type.Name} should not implement IAssetWithModel");
            Assert.False(typeof(ISetupableAsset).IsAssignableFrom(type), $"{type.Name} should not implement ISetupableAsset");

            var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            Assert.DoesNotContain(fields, f => f.FieldType == typeof(RenderWareModelFile));
            Assert.DoesNotContain(fields, f => f.FieldType == typeof(Buffer));
            Assert.DoesNotContain(fields, f => f.FieldType == typeof(SharpMesh));
        }

        // Verify removed static rendering/scene flags
        Assert.Null(typeof(AssetCAM).GetField("CamVertexBuffer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
        Assert.Null(typeof(AssetFOG).GetField("DontRender", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
        Assert.Null(typeof(AssetLKIT).GetField("DontRender", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
        Assert.Null(typeof(AssetLKIT).GetField("SceneLightKit", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
        Assert.Null(typeof(AssetMODL).GetField("renderBasedOnLodt", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
        Assert.Null(typeof(AssetMODL).GetField("renderBasedOnPipt", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
    }

    // -------------------------------------------------------------------------
    // 7. Adapter Caching & SpecialBlendMode Delegation
    // -------------------------------------------------------------------------

    private sealed class StubModelResourceAdapter(uint id, bool specialBlendMode) : IModelResourceAdapter
    {
        public uint AssetID { get; } = id;
        public object TargetAsset => null;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix => Matrix.Identity;
        public bool IsSpecialBlendMode { get; set; } = specialBlendMode;

        public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => IsSpecialBlendMode;
        public void ApplyScale(Vector3 factor) { }
    }

    private sealed class SimpleArchiveContext : IArchiveContext
    {
        private readonly Dictionary<uint, Asset> assets = new();
        public void Add(Asset asset) => assets[asset.assetID] = asset;
        public bool AssetExists(uint assetId) => assets.ContainsKey(assetId);
        public string GetAssetName(uint assetId) => assetId.ToString("X8");
        public bool ContainsAssetInOpenArchives(uint assetId) => assets.ContainsKey(assetId);
        public bool TryGetHost(uint assetId, out IndustrialPark.Archives.AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetId, out Asset asset) => assets.TryGetValue(assetId, out asset);
        public bool TryGetAsset<T>(uint assetId, out T asset) where T : Asset
        {
            if (assets.TryGetValue(assetId, out var raw) && raw is T typed)
            {
                asset = typed;
                return true;
            }
            asset = null;
            return false;
        }
    }

    private static SharpRenderer CreateHeadlessSharpRenderer(AssetRenderer assetRenderer)
    {
        var renderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
        renderer.Assets = assetRenderer;
        return renderer;
    }

    [Fact]
    public void SdfxRenderAdapter_CachesSoundGroupRadiiInCalculateTransformation()
    {
        var sgrp = (AssetSGRP)RuntimeHelpers.GetUninitializedObject(typeof(AssetSGRP));
        sgrp.InnerRadius = 4;
        sgrp.OuterRadius = 12;

        int callbackCount = 0;
        var sdfx = Uninitialized<AssetSDFX>(0x5101u);
        sdfx.PositionX = 10f;
        sdfx.PositionY = 0f;
        sdfx.PositionZ = 0f;
        sdfx.SoundGroup = 0x5102u;
        sdfx.GetSGRP = _ =>
        {
            callbackCount++;
            return sgrp;
        };

        var adapter = new SdfxRenderAdapter(sdfx);
        adapter.CalculateTransformation(null);

        Assert.Equal(1, callbackCount);
        Assert.Equal(new Vector3(6f, -4f, -4f), adapter.GetBoundingBox().Minimum);
        Assert.Equal(new Vector3(14f, 4f, 4f), adapter.GetBoundingBox().Maximum);

        // Repeated GetDistanceFrom calls must use cached innerRadius with zero GetSGRP callbacks.
        for (int i = 0; i < 10; i++)
        {
            float dist = adapter.GetDistanceFrom(new Vector3(20f, 0f, 0f));
            Assert.Equal(6f, dist, 3);
        }

        Assert.Equal(1, callbackCount);
    }

    [Fact]
    public void DynaRingRenderAdapter_LocalWorld_CachesDriverLookupAndInvalidatesOnAddRemove()
    {
        var driver = new AssetPLAT("RING_DRIVER", new Vector3(1f, 2f, 3f), AssetTemplate.Platform)
        {
            assetID = 0x5201u,
        };
        var context = new SimpleArchiveContext();
        context.Add(driver);

        var ring = new EvilHop.Assets.RingDynamicAsset
        {
            Id = new AssetId(0x5202u),
            Name = "RING_DRIVEN"
        };
        ring.Physical.DrivenById = new AssetId(driver.assetID);
        ring.Physical.Location = new System.Numerics.Vector3(4f, 5f, 6f);
        ring.Physical.Scale = System.Numerics.Vector3.One;
        var ringHost = AssetHost.FromEvilHop(ring, GameVersion.BFBB, Platform.GameCube);

        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = CreateHeadlessSharpRenderer(assetRenderer);
        var ringAdapter = new EvilHopRingDynaRenderAdapter(ringHost, ring, context);
        ringAdapter.CalculateTransformation(null);

        bool prevPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;

            // Negative lookup (driver not yet registered) is cached until RenderAdaptersVersion changes.
            int lookups0 = assetRenderer.RenderAdapterLookupCount;
            for (int i = 0; i < 5; i++)
                _ = ringAdapter.LocalWorld(sharpRenderer);
            Assert.Equal(lookups0 + 1, assetRenderer.RenderAdapterLookupCount);

            // Adding driver invalidates cache and resolves once across repeated frames.
            var driverAdapter = new PlatEntityRenderAdapter(driver, assetRenderer, context);
            driverAdapter.CalculateTransformation(null);
            assetRenderer.AddRenderAdapter(driverAdapter);

            for (int i = 0; i < 5; i++)
                _ = ringAdapter.LocalWorld(sharpRenderer);
            Assert.Equal(lookups0 + 2, assetRenderer.RenderAdapterLookupCount);

            // Removing driver invalidates cache again.
            assetRenderer.RemoveRenderAdapter(driver.assetID);
            _ = ringAdapter.LocalWorld(sharpRenderer);
            Assert.Equal(lookups0 + 3, assetRenderer.RenderAdapterLookupCount);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = prevPreview;
        }
    }

    [Fact]
    public void DynaRenderAdapters_SpecialBlendMode_DelegatesToModelAdapterForAllSixModelBackedSubclasses()
    {
        const uint opaqueModelId = 0x6001u;
        const uint transparentModelId = 0x6002u;
        const uint missingModelId = 0x6003u;
        const uint teleportModelId = 0x6004u; // overridden below with actual teleportation_box_bind hash

        uint actualTeleportModelId = new AssetID("teleportation_box_bind");
        uint prevRingModelId = DynaGObjectRingControl.RingModelAssetID;
        uint pickupHashOpaque = 0x6101u;
        uint pickupHashTransparent = 0x6102u;
        uint pickupHashMissing = 0x6103u;

        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = CreateHeadlessSharpRenderer(assetRenderer);

        var opaqueModel = new StubModelResourceAdapter(opaqueModelId, specialBlendMode: false);
        var transparentModel = new StubModelResourceAdapter(transparentModelId, specialBlendMode: true);
        assetRenderer.AddModelAdapter(opaqueModel);
        assetRenderer.AddModelAdapter(transparentModel);

        try
        {
            // 1. Ring
            var ring = new EvilHop.Assets.RingDynamicAsset
            {
                Id = new AssetId(0x6201u),
                Name = "RING_BLEND"
            };
            var ringAdapter = new EvilHopRingDynaRenderAdapter(AssetHost.FromEvilHop(ring, GameVersion.BFBB, Platform.GameCube), ring);
            DynaGObjectRingControl.RingModelAssetID = opaqueModelId;
            Assert.False(ringAdapter.SpecialBlendMode(sharpRenderer));
            DynaGObjectRingControl.RingModelAssetID = transparentModelId;
            Assert.True(ringAdapter.SpecialBlendMode(sharpRenderer));
            DynaGObjectRingControl.RingModelAssetID = missingModelId;
            Assert.True(ringAdapter.SpecialBlendMode(sharpRenderer));

            // 2. InPickup (both Model and PulseModel)
            AssetTPIK.tpikEntries[pickupHashOpaque] = new EntryTPIK { PickupHash = pickupHashOpaque, Model = opaqueModelId, PulseModel = 0 };
            AssetTPIK.tpikEntries[pickupHashTransparent] = new EntryTPIK { PickupHash = pickupHashTransparent, Model = opaqueModelId, PulseModel = transparentModelId };
            AssetTPIK.tpikEntries[pickupHashMissing] = new EntryTPIK { PickupHash = pickupHashMissing, Model = missingModelId, PulseModel = 0 };

            var inPickup = new EvilHop.Assets.INPickupDynamicAsset
            {
                Id = new AssetId(0x6202u),
                Name = "INPICKUP_BLEND"
            };
            var inPickupAdapter = new EvilHopInPickupDynaRenderAdapter(AssetHost.FromEvilHop(inPickup, GameVersion.Incredibles, Platform.GameCube), inPickup);
            inPickup.Physical.TypeHash = pickupHashOpaque;
            Assert.False(inPickupAdapter.SpecialBlendMode(sharpRenderer));
            inPickup.Physical.TypeHash = pickupHashTransparent;
            Assert.True(inPickupAdapter.SpecialBlendMode(sharpRenderer));
            inPickup.Physical.TypeHash = pickupHashMissing;
            Assert.True(inPickupAdapter.SpecialBlendMode(sharpRenderer));

            // 3. Teleport
            var teleport = new EvilHop.Assets.TeleportDynamicAsset
            {
                Id = new AssetId(0x6203u),
                Name = "TELEPORT_BLEND"
            };
            var teleportAdapter = new EvilHopTeleportDynaRenderAdapter(AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube), teleport);
            Assert.True(teleportAdapter.SpecialBlendMode(sharpRenderer)); // missing model -> fallback pyramid
            var teleportModel = new StubModelResourceAdapter(actualTeleportModelId, specialBlendMode: false);
            assetRenderer.AddModelAdapter(teleportModel);
            Assert.False(teleportAdapter.SpecialBlendMode(sharpRenderer));
            teleportModel.IsSpecialBlendMode = true;
            Assert.True(teleportAdapter.SpecialBlendMode(sharpRenderer));

            // 4. FreezableObject
            uint freezableModelId = opaqueModelId;
            var freezableAdapter = new EvilHopModelFallbackDynaRenderAdapter(
                (AssetHost)RuntimeHelpers.GetUninitializedObject(typeof(AssetHost)),
                () => freezableModelId,
                () => Vector3.Zero);
            Assert.False(freezableAdapter.SpecialBlendMode(sharpRenderer));
            freezableModelId = transparentModelId;
            Assert.True(freezableAdapter.SpecialBlendMode(sharpRenderer));
            freezableModelId = missingModelId;
            Assert.True(freezableAdapter.SpecialBlendMode(sharpRenderer));

            // 5. SwitchLever
            uint leverModelId = opaqueModelId;
            var leverAdapter = new EvilHopModelFallbackDynaRenderAdapter(
                (AssetHost)RuntimeHelpers.GetUninitializedObject(typeof(AssetHost)),
                () => leverModelId,
                () => Vector3.Zero,
                () => (0f, 0f, 0f),
                usePyramidFallback: true);
            Assert.False(leverAdapter.SpecialBlendMode(sharpRenderer));
            leverModelId = transparentModelId;
            Assert.True(leverAdapter.SpecialBlendMode(sharpRenderer));
            leverModelId = missingModelId;
            Assert.True(leverAdapter.SpecialBlendMode(sharpRenderer));

            // 6. SpringBoard
            uint springBoardModelId = opaqueModelId;
            var springBoardAdapter = new EvilHopModelFallbackDynaRenderAdapter(
                (AssetHost)RuntimeHelpers.GetUninitializedObject(typeof(AssetHost)),
                () => springBoardModelId,
                () => Vector3.Zero,
                () => (0f, 0f, 0f),
                usePyramidFallback: true);
            Assert.False(springBoardAdapter.SpecialBlendMode(sharpRenderer));
            springBoardModelId = transparentModelId;
            Assert.True(springBoardAdapter.SpecialBlendMode(sharpRenderer));
            springBoardModelId = missingModelId;
            Assert.True(springBoardAdapter.SpecialBlendMode(sharpRenderer));

            // Non-model DYNA stays transparent (true).
            var pointer = new EvilHop.Assets.PointerDynamicAsset
            {
                Id = new AssetId(0x6207u),
                Name = "POINTER_BLEND"
            };
            var pointerAdapter = new EvilHopPointerDynaRenderAdapter(AssetHost.FromEvilHop(pointer, GameVersion.BFBB, Platform.GameCube), pointer);
            Assert.True(pointerAdapter.SpecialBlendMode(sharpRenderer));
            _ = teleportModelId;
        }
        finally
        {
            DynaGObjectRingControl.RingModelAssetID = prevRingModelId;
            AssetTPIK.tpikEntries.Remove(pickupHashOpaque);
            AssetTPIK.tpikEntries.Remove(pickupHashTransparent);
            AssetTPIK.tpikEntries.Remove(pickupHashMissing);
        }
    }

    [Fact]
    public void MinfModelResourceAdapter_SpecialBlendMode_ReturnsFalseWhenModelAdapterIsNull()
    {
        const uint modelId = 0x6301u;
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var sharpRenderer = CreateHeadlessSharpRenderer(assetRenderer);

        var minf = Uninitialized<AssetMINF>(0x6302u);
        minf.References = [new MinfReference { Model = modelId }];
        var minfAdapter = new MinfModelResourceAdapter(minf);

        // Missing model adapter must return false (not true).
        Assert.False(minfAdapter.SpecialBlendMode(sharpRenderer));

        // Opaque model adapter -> false.
        var modelStub = new StubModelResourceAdapter(modelId, specialBlendMode: false);
        assetRenderer.AddModelAdapter(modelStub);
        Assert.False(minfAdapter.SpecialBlendMode(sharpRenderer));

        // Transparent model adapter -> true.
        modelStub.IsSpecialBlendMode = true;
        Assert.True(minfAdapter.SpecialBlendMode(sharpRenderer));

        // Removed model adapter -> false again.
        assetRenderer.RemoveModelAdapter(modelStub);
        Assert.False(minfAdapter.SpecialBlendMode(sharpRenderer));
    }

    private sealed class GpuOwnerRenderAdapter(uint assetId) : IAssetRenderAdapter, IGpuResourceOwner
    {
        public uint AssetID { get; } = assetId;
        public object TargetAsset => null;
        public bool IsSelected => false;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public bool IsUIAsset => false;
        public Matrix World => Matrix.Identity;

        public int ReleaseCalls { get; private set; }
        public int RebuildCalls { get; private set; }

        public void CalculateTransformation(SharpRenderer renderer) { }
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
        public void ReleaseGpuResources() => ReleaseCalls++;
        public void RebuildGpuResources(SharpRenderer renderer) => RebuildCalls++;
    }

    [Fact]
    public void AssetRenderer_RemoveRenderAdapter_ReleasesIGpuResourceOwnerAdapterAndPreservesVersionCounters()
    {
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var ownerAdapter = new GpuOwnerRenderAdapter(0x7001u);
        var replacementAdapter = new GpuOwnerRenderAdapter(0x7001u);

        int version0 = assetRenderer.RenderAdaptersVersion;
        assetRenderer.AddRenderAdapter(ownerAdapter);
        Assert.Equal(version0 + 1, assetRenderer.RenderAdaptersVersion);
        Assert.Equal(0, ownerAdapter.ReleaseCalls);

        // Replacing an adapter with a new instance releases the previous IGpuResourceOwner.
        assetRenderer.AddRenderAdapter(replacementAdapter);
        Assert.Equal(version0 + 2, assetRenderer.RenderAdaptersVersion);
        Assert.Equal(1, ownerAdapter.ReleaseCalls);
        Assert.Equal(0, replacementAdapter.ReleaseCalls);

        // Removing the active adapter releases its GPU resources and bumps RenderAdaptersVersion.
        assetRenderer.RemoveRenderAdapter(0x7001u);
        Assert.Equal(version0 + 3, assetRenderer.RenderAdaptersVersion);
        Assert.Equal(1, replacementAdapter.ReleaseCalls);
        Assert.False(assetRenderer.TryGetRenderAdapter(0x7001u, out _));

        // UiEntityRenderAdapter also implements IGpuResourceOwner and releases safely on removal.
        var ui = Uninitialized<AssetUIFT>(0x7002u);
        var uiAdapter = new UiEntityRenderAdapter(ui, assetRenderer);
        Assert.IsAssignableFrom<IGpuResourceOwner>(uiAdapter);
        assetRenderer.AddRenderAdapter(uiAdapter);
        assetRenderer.RemoveRenderAdapter(ui.assetID);
        Assert.False(assetRenderer.TryGetRenderAdapter(ui.assetID, out _));
    }
}
