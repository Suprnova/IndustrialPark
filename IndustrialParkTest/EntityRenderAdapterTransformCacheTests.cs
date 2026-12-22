using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using LegacyLink = IndustrialPark.Assets.Link;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("MovementPreviewTests")]
public class EntityRenderAdapterTransformCacheTests
{
    private sealed class StubModelAdapter : IModelResourceAdapter
    {
        public StubModelAdapter(uint assetId, Matrix transformMatrix)
        {
            AssetID = assetId;
            TransformMatrix = transformMatrix;
        }

        public uint AssetID { get; }
        public object TargetAsset => null;
        public string FileNameWithoutExtension => null;
        public Matrix TransformMatrix { get; }

        public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
        public AssetMODL ResolveExportableModl(AssetRenderer renderer) => null;
    }

    private sealed class CyclicValidatingDriverStub : AssetRenderAdapterBase, IDriverEntityRenderAdapter
    {
        private readonly Matrix localWorld;
        private readonly Func<SharpRenderer, HashSet<uint>, bool> validateFunc;

        public CyclicValidatingDriverStub(
            uint assetId,
            Matrix localWorld,
            Func<SharpRenderer, HashSet<uint>, bool> validateFunc)
        {
            AssetID = assetId;
            this.localWorld = localWorld;
            this.validateFunc = validateFunc;
        }

        public override uint AssetID { get; }
        public int TransformGeneration => 1;
        public bool HasDriver => true;
        public override object TargetAsset => null;
        public override bool IsSelected => false;

        public override void CalculateTransformation(SharpRenderer renderer) { }
        public override bool ShouldDraw(SharpRenderer renderer) => true;
        public override void Draw(SharpRenderer renderer) { }
        public override float GetDistanceFrom(Vector3 position) => 0f;

        public bool IsTransformCacheValid(SharpRenderer renderer, HashSet<uint> visited) =>
            validateFunc(renderer, visited);

        public Matrix PlatLocalRotation() => Matrix.Identity;
        public Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited) => localWorld;
    }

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
        public bool TryGetAsset(uint assetID, out IndustrialPark.Assets.Asset asset) =>
            legacyAssets.TryGetValue(assetID, out asset);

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

    private static SharpRenderer CreateHeadlessRenderer(SceneStateService sceneState = null, Vector3? cameraPosition = null)
    {
        var renderer = CreateStub<SharpRenderer>();

        var widgetRenderer = new WidgetMeshRenderer();
        var cube = WidgetShapes.Box();
        widgetRenderer.CubeVertices = cube.Vertices;
        widgetRenderer.CubeTriangles = cube.Triangles;

        SetField(renderer, "_widgetRenderer", widgetRenderer);
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.Visibility), new AssetVisibilityState());
        SetAutoPropertyBackingField(renderer, nameof(SharpRenderer.SceneState), sceneState ?? new SceneStateService());
        renderer.Assets = new AssetRenderer { PauseMatrixRecalculation = true };
        renderer.frustum = new BoundingFrustum(Matrix.OrthoLH(200f, 200f, -200f, 200f));
        renderer.Camera = new SharpCamera();
        renderer.Camera.SetPosition(cameraPosition ?? Vector3.Zero);
        return renderer;
    }

    private static LegacyLink CreateLegacyDrivenByLink(uint driverId, bool useRotation = false) =>
        new(GameVersion.BFBB)
        {
            EventSendBFBB = BFBBEvent.Drivenby,
            TargetAsset = driverId,
            FloatParameter1 = useRotation ? 1f : 0f
        };

    private static EvilHop.Assets.Link CreateEvilHopDrivenByLink(uint driverId, bool useRotation = false) =>
        new()
        {
            DestinationEvent = (short)BFBBEvent.Drivenby,
            DestinationAssetId = new AssetId(driverId),
            Params = ImmutableArray.Create<Parameter>(
                new FloatParameter(useRotation ? 1f : 0f),
                new FloatParameter(0f),
                new FloatParameter(0f),
                new FloatParameter(0f))
        };

    private static LegacyLink CreateLegacySetSkyDomeLink(uint targetAssetId, bool useY, float order = 0f) =>
        new(GameVersion.BFBB)
        {
            EventSendBFBB = BFBBEvent.SetSkyDome,
            TargetAsset = targetAssetId,
            FloatParameter1 = order,
            FloatParameter2 = useY ? 1f : 0f
        };

    private static EvilHop.Assets.Link CreateEvilHopSetSkyDomeLink(uint targetAssetId, bool useY, float order = 0f) =>
        new()
        {
            DestinationEvent = (short)BFBBEvent.SetSkyDome,
            DestinationAssetId = new AssetId(targetAssetId),
            Params = ImmutableArray.Create<Parameter>(
                new FloatParameter(order),
                new FloatParameter(useY ? 1f : 0f),
                new FloatParameter(0f),
                new FloatParameter(0f))
        };

    [Fact]
    public void EntityRenderAdapter_IsTransformCacheValid_BreaksCyclicDriverGraph_WithoutStackOverflow()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            var renderer = CreateHeadlessRenderer();
            var context = new DictionaryArchiveContext();

            // 1. Real self-cycle and mutual cycle between legacy EntityRenderAdapters
            const uint idSelf = 0x94000001u;
            var selfSimp = new AssetSIMP("LEGACY_SELF_CYCLE", Vector3.Zero, AssetTemplate.Simple_Object)
            {
                assetID = idSelf,
                Links = [CreateLegacyDrivenByLink(idSelf)]
            };
            context.Add(selfSimp);
            var selfAdapter = EntityRenderAdapter.Create(selfSimp, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(selfAdapter);
            selfAdapter.CalculateTransformation(renderer);
            Assert.False(selfAdapter.IsTransformCacheValid(renderer));

            const uint idA = 0x94000002u;
            const uint idB = 0x94000003u;
            var simpA = new AssetSIMP("LEGACY_CYCLE_A", new Vector3(1f, 0f, 0f), AssetTemplate.Simple_Object)
            {
                assetID = idA,
                Links = [CreateLegacyDrivenByLink(idB)]
            };
            var simpB = new AssetSIMP("LEGACY_CYCLE_B", new Vector3(2f, 0f, 0f), AssetTemplate.Simple_Object)
            {
                assetID = idB,
                Links = [CreateLegacyDrivenByLink(idA)]
            };
            context.Add(simpA);
            context.Add(simpB);

            var adapterA = EntityRenderAdapter.Create(simpA, renderer.Assets, context);
            var adapterB = EntityRenderAdapter.Create(simpB, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(adapterA);
            renderer.Assets.AddRenderAdapter(adapterB);
            adapterA.CalculateTransformation(renderer);
            adapterB.CalculateTransformation(renderer);

            _ = adapterA.LocalWorld(renderer);
            Assert.False(adapterA.IsTransformCacheValid(renderer));
            Assert.False(adapterB.IsTransformCacheValid(renderer));

            // 2. Populated cache cycle: A caches driven LocalWorld from B, then B's IsTransformCacheValid cycles back into A
            const uint idCachedA = 0x94000004u;
            const uint idStubB = 0x94000005u;
            var stubEntityB = new AssetSIMP("LEGACY_STUB_B", Vector3.Zero, AssetTemplate.Simple_Object)
            {
                assetID = idStubB
            };
            var cachedSimpA = new AssetSIMP("LEGACY_CACHED_A", new Vector3(5f, 0f, 0f), AssetTemplate.Simple_Object)
            {
                assetID = idCachedA,
                Links = [CreateLegacyDrivenByLink(idStubB)]
            };
            context.Add(stubEntityB);
            context.Add(cachedSimpA);

            EntityRenderAdapter cachedAdapterA = null;
            int stubValidationCalls = 0;
            var cyclicStubB = new CyclicValidatingDriverStub(
                idStubB,
                Matrix.Translation(10f, 0f, 0f),
                (r, visited) =>
                {
                    stubValidationCalls++;
                    Assert.NotNull(visited);
                    visited.Add(idStubB);
                    try
                    {
                        return ((IDriverEntityRenderAdapter)cachedAdapterA).IsTransformCacheValid(r, visited);
                    }
                    finally
                    {
                        visited.Remove(idStubB);
                    }
                });

            cachedAdapterA = EntityRenderAdapter.Create(cachedSimpA, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(cyclicStubB);
            renderer.Assets.AddRenderAdapter(cachedAdapterA);
            cachedAdapterA.CalculateTransformation(renderer);

            // Populate cachedAdapterA's localWorldCache
            Matrix driven = cachedAdapterA.LocalWorld(renderer);
            Assert.Equal(new Vector3(15f, 0f, 0f), driven.TranslationVector);

            // Now IsTransformCacheValid recurses A -> B -> A and must terminate safely with false
            Assert.False(cachedAdapterA.IsTransformCacheValid(renderer));
            Assert.Equal(1, stubValidationCalls);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void EvilHopEntityRenderAdapter_IsTransformCacheValid_BreaksCyclicDriverGraph_WithoutStackOverflow()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            var renderer = CreateHeadlessRenderer();
            var context = new DictionaryArchiveContext();

            // 1. Real self-cycle and mutual cycle between EvilHopEntityRenderAdapters
            const uint idSelf = 0x94000011u;
            var selfSimp = new SimpleObjectAsset
            {
                Id = new AssetId(idSelf),
                Name = "EVIL_SELF_CYCLE",
                Position = System.Numerics.Vector3.Zero,
                Scale = System.Numerics.Vector3.One
            };
            selfSimp.Links.Add(CreateEvilHopDrivenByLink(idSelf));
            var selfHost = AssetHost.FromEvilHop(selfSimp, GameVersion.BFBB, Platform.GameCube);
            context.Add(selfHost);
            var selfAdapter = EvilHopEntityRenderAdapter.Create(selfHost, selfSimp, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(selfAdapter);
            selfAdapter.CalculateTransformation(renderer);
            Assert.False(selfAdapter.IsTransformCacheValid(renderer));

            const uint idA = 0x94000012u;
            const uint idB = 0x94000013u;
            var simpA = new SimpleObjectAsset
            {
                Id = new AssetId(idA),
                Name = "EVIL_CYCLE_A",
                Position = new System.Numerics.Vector3(1f, 0f, 0f),
                Scale = System.Numerics.Vector3.One
            };
            simpA.Links.Add(CreateEvilHopDrivenByLink(idB));
            var simpB = new SimpleObjectAsset
            {
                Id = new AssetId(idB),
                Name = "EVIL_CYCLE_B",
                Position = new System.Numerics.Vector3(2f, 0f, 0f),
                Scale = System.Numerics.Vector3.One
            };
            simpB.Links.Add(CreateEvilHopDrivenByLink(idA));
            var hostA = AssetHost.FromEvilHop(simpA, GameVersion.BFBB, Platform.GameCube);
            var hostB = AssetHost.FromEvilHop(simpB, GameVersion.BFBB, Platform.GameCube);
            context.Add(hostA);
            context.Add(hostB);

            var adapterA = EvilHopEntityRenderAdapter.Create(hostA, simpA, renderer.Assets, context);
            var adapterB = EvilHopEntityRenderAdapter.Create(hostB, simpB, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(adapterA);
            renderer.Assets.AddRenderAdapter(adapterB);
            adapterA.CalculateTransformation(renderer);
            adapterB.CalculateTransformation(renderer);

            _ = adapterA.LocalWorld(renderer);
            Assert.False(adapterA.IsTransformCacheValid(renderer));
            Assert.False(adapterB.IsTransformCacheValid(renderer));

            // 2. Populated cache cycle: A caches driven LocalWorld from B, then B's IsTransformCacheValid cycles back into A
            const uint idCachedA = 0x94000014u;
            const uint idStubB = 0x94000015u;
            var stubEntityB = new SimpleObjectAsset
            {
                Id = new AssetId(idStubB),
                Name = "EVIL_STUB_B",
                Position = System.Numerics.Vector3.Zero,
                Scale = System.Numerics.Vector3.One
            };
            var cachedSimpA = new SimpleObjectAsset
            {
                Id = new AssetId(idCachedA),
                Name = "EVIL_CACHED_A",
                Position = new System.Numerics.Vector3(5f, 0f, 0f),
                Scale = System.Numerics.Vector3.One
            };
            cachedSimpA.Links.Add(CreateEvilHopDrivenByLink(idStubB));
            context.Add(AssetHost.FromEvilHop(stubEntityB, GameVersion.BFBB, Platform.GameCube));
            var cachedHostA = AssetHost.FromEvilHop(cachedSimpA, GameVersion.BFBB, Platform.GameCube);
            context.Add(cachedHostA);

            EvilHopEntityRenderAdapter cachedAdapterA = null;
            int stubValidationCalls = 0;
            var cyclicStubB = new CyclicValidatingDriverStub(
                idStubB,
                Matrix.Translation(10f, 0f, 0f),
                (r, visited) =>
                {
                    stubValidationCalls++;
                    Assert.NotNull(visited);
                    visited.Add(idStubB);
                    try
                    {
                        return ((IDriverEntityRenderAdapter)cachedAdapterA).IsTransformCacheValid(r, visited);
                    }
                    finally
                    {
                        visited.Remove(idStubB);
                    }
                });

            cachedAdapterA = EvilHopEntityRenderAdapter.Create(cachedHostA, cachedSimpA, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(cyclicStubB);
            renderer.Assets.AddRenderAdapter(cachedAdapterA);
            cachedAdapterA.CalculateTransformation(renderer);

            Matrix driven = cachedAdapterA.LocalWorld(renderer);
            Assert.Equal(new Vector3(15f, 0f, 0f), driven.TranslationVector);

            Assert.False(cachedAdapterA.IsTransformCacheValid(renderer));
            Assert.Equal(1, stubValidationCalls);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Theory]
    [InlineData(PlatId, 0f, 0)]
    [InlineData(PlatId, 2f, 2)]
    [InlineData(PlatId + 1, 2f, null)]
    public void SkyDomeOrder_IsTheFirstParameterOfASetSkyDomeLinkToItself(uint targetId, float order, int? expected)
    {
        var renderer = CreateHeadlessRenderer();
        var legacy = new AssetPLAT("LEGACY_DOME", Vector3.Zero, AssetTemplate.Platform)
        {
            assetID = PlatId,
            Links = [CreateLegacySetSkyDomeLink(targetId, useY: false, order)]
        };
        var evil = new PlatformAsset { Id = new AssetId(PlatId), Name = "EVIL_DOME" };
        evil.Links.Add(CreateEvilHopSetSkyDomeLink(targetId, useY: false, order));
        var legacyAdapter = new PlatEntityRenderAdapter(legacy);
        var evilAdapter = new EvilHopPlatEntityRenderAdapter(AssetHost.FromEvilHop(evil, GameVersion.BFBB, Platform.GameCube), evil);

        legacyAdapter.CalculateTransformation(renderer);
        evilAdapter.CalculateTransformation(renderer);

        Assert.Equal(expected, legacyAdapter.SkyDomeOrder);
        Assert.Equal(expected, evilAdapter.SkyDomeOrder);
    }

    private const uint PlatId = 0x94000071u;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlatEntityRenderAdapter_SkyboxDriver_UpdatesDrivenEntityLocalWorldWhenCameraMoves(bool skyBoxUseY)
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            var renderer = CreateHeadlessRenderer(cameraPosition: new Vector3(10f, 20f, 30f));
            var context = new DictionaryArchiveContext();

            const uint platId = 0x94000021u;
            const uint childId = 0x94000022u;

            var skyPlat = new AssetPLAT("LEGACY_SKYBOX_PLAT", new Vector3(1f, 5f, 2f), AssetTemplate.Platform)
            {
                assetID = platId,
                Links = [CreateLegacySetSkyDomeLink(platId, skyBoxUseY)]
            };
            var childSimp = new AssetSIMP("LEGACY_SKYBOX_CHILD", new Vector3(4f, 7f, 6f), AssetTemplate.Simple_Object)
            {
                assetID = childId,
                Links = [CreateLegacyDrivenByLink(platId)]
            };
            context.Add(skyPlat);
            context.Add(childSimp);

            var platAdapter = (PlatEntityRenderAdapter)EntityRenderAdapter.Create(skyPlat, renderer.Assets, context);
            var childAdapter = EntityRenderAdapter.Create(childSimp, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(platAdapter);
            renderer.Assets.AddRenderAdapter(childAdapter);

            platAdapter.CalculateTransformation(renderer);
            childAdapter.CalculateTransformation(renderer);

            Assert.False(platAdapter.IsTransformCacheValid(renderer));

            // Offset from plat rest position: (4-1, 7-5, 6-2) = (3, 2, 4)
            Matrix first = childAdapter.LocalWorld(renderer);
            float expectedY1 = skyBoxUseY ? 20f + 2f : 5f + 2f;
            Assert.Equal(new Vector3(10f + 3f, expectedY1, 30f + 4f), first.TranslationVector);

            // Move camera without bumping previewGeneration -> driven child must update
            renderer.Camera.SetPosition(new Vector3(50f, 80f, -10f));
            Matrix second = childAdapter.LocalWorld(renderer);
            float expectedY2 = skyBoxUseY ? 80f + 2f : 5f + 2f;
            Assert.Equal(new Vector3(50f + 3f, expectedY2, -10f + 4f), second.TranslationVector);
            Assert.NotEqual(first.TranslationVector, second.TranslationVector);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EvilHopPlatEntityRenderAdapter_SkyboxDriver_UpdatesDrivenEntityLocalWorldWhenCameraMoves(bool skyBoxUseY)
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            var renderer = CreateHeadlessRenderer(cameraPosition: new Vector3(10f, 20f, 30f));
            var context = new DictionaryArchiveContext();

            const uint platId = 0x94000031u;
            const uint childId = 0x94000032u;

            var skyPlat = new PlatformAsset
            {
                Id = new AssetId(platId),
                Name = "EVIL_SKYBOX_PLAT",
                Position = new System.Numerics.Vector3(1f, 5f, 2f),
                Scale = System.Numerics.Vector3.One
            };
            skyPlat.Links.Add(CreateEvilHopSetSkyDomeLink(platId, skyBoxUseY));
            var childSimp = new SimpleObjectAsset
            {
                Id = new AssetId(childId),
                Name = "EVIL_SKYBOX_CHILD",
                Position = new System.Numerics.Vector3(4f, 7f, 6f),
                Scale = System.Numerics.Vector3.One
            };
            childSimp.Links.Add(CreateEvilHopDrivenByLink(platId));
            var platHost = AssetHost.FromEvilHop(skyPlat, GameVersion.BFBB, Platform.GameCube);
            var childHost = AssetHost.FromEvilHop(childSimp, GameVersion.BFBB, Platform.GameCube);
            context.Add(platHost);
            context.Add(childHost);

            var platAdapter = (EvilHopPlatEntityRenderAdapter)EvilHopEntityRenderAdapter.Create(platHost, skyPlat, renderer.Assets, context);
            var childAdapter = EvilHopEntityRenderAdapter.Create(childHost, childSimp, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(platAdapter);
            renderer.Assets.AddRenderAdapter(childAdapter);

            platAdapter.CalculateTransformation(renderer);
            childAdapter.CalculateTransformation(renderer);

            Assert.False(platAdapter.IsTransformCacheValid(renderer));

            Matrix first = childAdapter.LocalWorld(renderer);
            float expectedY1 = skyBoxUseY ? 20f + 2f : 5f + 2f;
            Assert.Equal(new Vector3(10f + 3f, expectedY1, 30f + 4f), first.TranslationVector);

            renderer.Camera.SetPosition(new Vector3(50f, 80f, -10f));
            Matrix second = childAdapter.LocalWorld(renderer);
            float expectedY2 = skyBoxUseY ? 80f + 2f : 5f + 2f;
            Assert.Equal(new Vector3(50f + 3f, expectedY2, -10f + 4f), second.TranslationVector);
            Assert.NotEqual(first.TranslationVector, second.TranslationVector);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void PickupEntityRenderAdapter_ResetMovementPreview_ClearsPickupCache_AndModelChangeInvalidatesIsTransformCacheValid()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            var sceneState = new SceneStateService();
            var renderer = CreateHeadlessRenderer(sceneState: sceneState);
            var context = new DictionaryArchiveContext();

            const uint pickupId = 0x94000041u;
            const uint pickupHash = 0x94000042u;
            const uint modelIdA = 0x94000043u;
            const uint modelIdB = 0x94000044u;

            var modelA = new StubModelAdapter(modelIdA, Matrix.Translation(2f, 0f, 0f));
            var modelB = new StubModelAdapter(modelIdB, Matrix.Translation(9f, 0f, 0f));
            renderer.Assets.AddModelAdapter(modelA);
            renderer.Assets.AddModelAdapter(modelB);
            sceneState.SetPickEntry(pickupHash, modelIdA);

            var pkup = new AssetPKUP("LEGACY_PKUP_CACHE", GameVersion.BFBB, new Vector3(1f, 0f, 0f), AssetTemplate.Shiny_Red)
            {
                assetID = pickupId,
                PositionY = 0f,
                PickReferenceID = pickupHash
            };
            context.Add(pkup);

            var adapter = new PickupEntityRenderAdapter(pkup, renderer.Assets, context);
            adapter.CalculateTransformation(renderer);

            Assert.Equal(0u, adapter.CachedPickupModelId);
            Assert.Null(adapter.CachedPickupModelAdapter);
            Assert.Equal(0, adapter.CachedPickupModelAdaptersVersion);
            Assert.False(adapter.IsTransformCacheValid(renderer));

            Matrix worldA = adapter.LocalWorld(renderer);
            Assert.Equal(modelIdA, adapter.CachedPickupModelId);
            Assert.Same(modelA, adapter.CachedPickupModelAdapter);
            Assert.Equal(renderer.Assets.ModelAdaptersVersion, adapter.CachedPickupModelAdaptersVersion);
            Assert.True(adapter.IsTransformCacheValid(renderer));

            // Changing PICK table mapping invalidates IsTransformCacheValid
            sceneState.SetPickEntry(pickupHash, modelIdB);
            Assert.False(adapter.IsTransformCacheValid(renderer));

            Matrix worldB = adapter.LocalWorld(renderer);
            Assert.NotEqual(worldA, worldB);
            Assert.Equal(modelIdB, adapter.CachedPickupModelId);
            Assert.Same(modelB, adapter.CachedPickupModelAdapter);
            Assert.True(adapter.IsTransformCacheValid(renderer));

            // Replacing model adapter bumps ModelAdaptersVersion and invalidates IsTransformCacheValid
            var modelB2 = new StubModelAdapter(modelIdB, Matrix.Translation(15f, 0f, 0f));
            renderer.Assets.AddModelAdapter(modelB2);
            Assert.False(adapter.IsTransformCacheValid(renderer));

            // ResetMovementPreview clears all pickup cache fields
            adapter.ResetMovementPreview();
            Assert.Equal(0u, adapter.CachedPickupModelId);
            Assert.Null(adapter.CachedPickupModelAdapter);
            Assert.Equal(0, adapter.CachedPickupModelAdaptersVersion);
            Assert.False(adapter.IsTransformCacheValid(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void EvilHopPickupEntityRenderAdapter_ResetMovementPreview_ClearsPickupCache_AndModelChangeInvalidatesIsTransformCacheValid()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            var sceneState = new SceneStateService();
            var renderer = CreateHeadlessRenderer(sceneState: sceneState);
            var context = new DictionaryArchiveContext();

            const uint pickupId = 0x94000051u;
            const uint pickupHash = 0x94000052u;
            const uint modelIdA = 0x94000053u;
            const uint modelIdB = 0x94000054u;

            var modelA = new StubModelAdapter(modelIdA, Matrix.Translation(2f, 0f, 0f));
            var modelB = new StubModelAdapter(modelIdB, Matrix.Translation(9f, 0f, 0f));
            renderer.Assets.AddModelAdapter(modelA);
            renderer.Assets.AddModelAdapter(modelB);
            sceneState.SetPickEntry(pickupHash, modelIdA);

            var pickup = new PickupAsset
            {
                Id = new AssetId(pickupId),
                Name = "EVIL_PKUP_CACHE",
                PickupHash = pickupHash,
                Position = new System.Numerics.Vector3(1f, 0f, 0f),
                Scale = System.Numerics.Vector3.One
            };
            var host = AssetHost.FromEvilHop(pickup, GameVersion.BFBB, Platform.GameCube);
            context.Add(host);

            var adapter = new EvilHopPickupEntityRenderAdapter(host, pickup, renderer.Assets, context);
            adapter.CalculateTransformation(renderer);

            Assert.Equal(0u, adapter.CachedPickupModelId);
            Assert.Null(adapter.CachedPickupModelAdapter);
            Assert.Equal(0, adapter.CachedPickupModelAdaptersVersion);
            Assert.False(adapter.IsTransformCacheValid(renderer));

            Matrix worldA = adapter.LocalWorld(renderer);
            Assert.Equal(modelIdA, adapter.CachedPickupModelId);
            Assert.Same(modelA, adapter.CachedPickupModelAdapter);
            Assert.Equal(renderer.Assets.ModelAdaptersVersion, adapter.CachedPickupModelAdaptersVersion);
            Assert.True(adapter.IsTransformCacheValid(renderer));

            // Changing PICK table mapping invalidates IsTransformCacheValid
            sceneState.SetPickEntry(pickupHash, modelIdB);
            Assert.False(adapter.IsTransformCacheValid(renderer));

            Matrix worldB = adapter.LocalWorld(renderer);
            Assert.NotEqual(worldA, worldB);
            Assert.Equal(modelIdB, adapter.CachedPickupModelId);
            Assert.Same(modelB, adapter.CachedPickupModelAdapter);
            Assert.True(adapter.IsTransformCacheValid(renderer));

            // Replacing model adapter bumps ModelAdaptersVersion and invalidates IsTransformCacheValid
            var modelB2 = new StubModelAdapter(modelIdB, Matrix.Translation(15f, 0f, 0f));
            renderer.Assets.AddModelAdapter(modelB2);
            Assert.False(adapter.IsTransformCacheValid(renderer));

            // ResetMovementPreview clears all pickup cache fields
            adapter.ResetMovementPreview();
            Assert.Equal(0u, adapter.CachedPickupModelId);
            Assert.Null(adapter.CachedPickupModelAdapter);
            Assert.Equal(0, adapter.CachedPickupModelAdaptersVersion);
            Assert.False(adapter.IsTransformCacheValid(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void VilEntityRenderAdapter_LocalWorld_WhenMovementPreviewIsFalse_PreservesCachedMovePointState()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var renderer = CreateHeadlessRenderer();
            var context = new DictionaryArchiveContext();

            const uint mvptId = 0x94000061u;
            var mvpt = new AssetMVPT("TEST_VIL_MVPT", new Vector3(12f, 3f, 4f), GameVersion.BFBB, AssetTemplate.MovePoint)
            {
                assetID = mvptId,
                ZoneRadius = 5f
            };
            context.Add(mvpt);

            var vil = new AssetVIL("TEST_VIL", new Vector3(1f, 2f, 3f), AssetTemplate.Fodder, mvptId)
            {
                assetID = 0x94000062u
            };
            context.Add(vil);

            var adapter = (VilEntityRenderAdapter)EntityRenderAdapter.Create(vil, renderer.Assets, context);
            adapter.CalculateTransformation(renderer);

            Assert.Equal(mvptId, adapter.CachedMovePointId);
            Assert.True(adapter.HasCachedMovePoint);
            int generationBefore = adapter.TransformGeneration;

            // Calling LocalWorld when MovementPreview is false must not clear cached MovePoint state or bump generation
            EntityRenderAdapter.MovementPreview = false;
            for (int i = 0; i < 3; i++)
            {
                Matrix nonPreviewWorld = adapter.LocalWorld(renderer);
                Assert.Equal(adapter.World, nonPreviewWorld);
                Assert.Equal(mvptId, adapter.CachedMovePointId);
                Assert.True(adapter.HasCachedMovePoint);
                Assert.Equal(generationBefore, adapter.TransformGeneration);
            }

            // Clearing MovePoint while MovementPreview is true should clear cached MovePoint state
            EntityRenderAdapter.MovementPreview = true;
            vil.MovePoint = 0;
            Matrix previewClearedWorld = adapter.LocalWorld(renderer);
            Assert.Equal(adapter.World, previewClearedWorld);
            Assert.Equal(0u, adapter.CachedMovePointId);
            Assert.False(adapter.HasCachedMovePoint);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }
}
