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
public class MinfLocalWorldTransformTests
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

    private static LegacyLink CreateLegacySetSkyDomeLink(uint targetAssetId, bool useY) =>
        new(GameVersion.BFBB)
        {
            EventSendBFBB = BFBBEvent.SetSkyDome,
            TargetAsset = targetAssetId,
            FloatParameter2 = useY ? 1f : 0f
        };

    private static EvilHop.Assets.Link CreateEvilHopSetSkyDomeLink(uint targetAssetId, bool useY) =>
        new()
        {
            DestinationEvent = (short)BFBBEvent.SetSkyDome,
            DestinationAssetId = new AssetId(targetAssetId),
            Params = ImmutableArray.Create<Parameter>(
                new FloatParameter(0f),
                new FloatParameter(useY ? 1f : 0f),
                new FloatParameter(0f),
                new FloatParameter(0f))
        };

    [Fact]
    public void LegacyAndEvilHop_DrivenEntities_PremultiplyModelTransform_AndDoNotDoublePremultiplyWhenStatic()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var renderer = CreateHeadlessRenderer();
            var context = new DictionaryArchiveContext();

            const uint childModelId = 0x95000001u;
            Matrix minfTransform = Matrix.Scaling(2.5f, 3f, 4f) * Matrix.Translation(1f, -2f, 0.5f);
            renderer.Assets.AddModelAdapter(new StubModelAdapter(childModelId, minfTransform));

            // Legacy driver + driven child
            const uint legacyDriverId = 0x95000002u;
            var legacyDriver = new AssetPLAT("MINF_LEGACY_DRV", new Vector3(10f, 0f, 0f), AssetTemplate.Null)
            {
                assetID = legacyDriverId,
                PlatformType = PlatType.Orbit,
                Motion = new Motion_Orbit(GameVersion.BFBB) { Width = 6f, Height = 4f, Period = 2f }
            };
            var legacyChild = new AssetSIMP("MINF_LEGACY_CHILD", new Vector3(13f, 2f, 1f), AssetTemplate.Null)
            {
                assetID = 0x95000003u,
                Model = childModelId,
                ScaleX = 1.5f,
                ScaleY = 1.5f,
                ScaleZ = 1.5f,
                Links = [CreateLegacyDrivenByLink(legacyDriverId, useRotation: false)]
            };
            var legacyStatic = new AssetSIMP("MINF_LEGACY_STATIC", new Vector3(5f, 6f, 7f), AssetTemplate.Null)
            {
                assetID = 0x95000004u,
                Model = childModelId
            };
            context.Add(legacyDriver);
            context.Add(legacyChild);
            context.Add(legacyStatic);

            var legacyDriverAdapter = new PlatEntityRenderAdapter(legacyDriver, renderer.Assets, context);
            var legacyChildAdapter = new EntityRenderAdapter(legacyChild, renderer.Assets, context);
            var legacyStaticAdapter = new EntityRenderAdapter(legacyStatic, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(legacyDriverAdapter);
            renderer.Assets.AddRenderAdapter(legacyChildAdapter);
            renderer.Assets.AddRenderAdapter(legacyStaticAdapter);
            legacyDriverAdapter.CalculateTransformation(renderer);
            legacyChildAdapter.CalculateTransformation(renderer);
            legacyStaticAdapter.CalculateTransformation(renderer);

            // EvilHop driver + driven child
            const uint evilDriverId = 0x95000012u;
            var evilDriver = new PlatformAsset
            {
                Id = new AssetId(evilDriverId),
                Name = "MINF_EVIL_DRV",
                Position = new System.Numerics.Vector3(10f, 0f, 0f),
                Scale = System.Numerics.Vector3.One,
                Motion = new EntityMotion.Orbit { Width = 6f, Height = 4f, Period = 2f }
            };
            var evilChild = new SimpleObjectAsset
            {
                Id = new AssetId(0x95000013u),
                Name = "MINF_EVIL_CHILD",
                Position = new System.Numerics.Vector3(13f, 2f, 1f),
                Scale = new System.Numerics.Vector3(1.5f, 1.5f, 1.5f)
            };
            evilChild.Physical.ModelId = new AssetId(childModelId);
            evilChild.Links.Add(CreateEvilHopDrivenByLink(evilDriverId, useRotation: false));
            var evilStatic = new SimpleObjectAsset
            {
                Id = new AssetId(0x95000014u),
                Name = "MINF_EVIL_STATIC",
                Position = new System.Numerics.Vector3(5f, 6f, 7f),
                Scale = System.Numerics.Vector3.One
            };
            evilStatic.Physical.ModelId = new AssetId(childModelId);

            var evilDriverHost = AssetHost.FromEvilHop(evilDriver, GameVersion.BFBB, Platform.GameCube);
            var evilChildHost = AssetHost.FromEvilHop(evilChild, GameVersion.BFBB, Platform.GameCube);
            var evilStaticHost = AssetHost.FromEvilHop(evilStatic, GameVersion.BFBB, Platform.GameCube);
            context.Add(evilDriverHost);
            context.Add(evilChildHost);
            context.Add(evilStaticHost);

            var evilDriverAdapter = new EvilHopPlatEntityRenderAdapter(evilDriverHost, evilDriver, renderer.Assets, context);
            var evilChildAdapter = new EvilHopEntityRenderAdapter(evilChildHost, evilChild, renderer.Assets, context);
            var evilStaticAdapter = new EvilHopEntityRenderAdapter(evilStaticHost, evilStatic, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(evilDriverAdapter);
            renderer.Assets.AddRenderAdapter(evilChildAdapter);
            renderer.Assets.AddRenderAdapter(evilStaticAdapter);
            evilDriverAdapter.CalculateTransformation(renderer);
            evilChildAdapter.CalculateTransformation(renderer);
            evilStaticAdapter.CalculateTransformation(renderer);

            // When MovementPreview is false, LocalWorld must equal static World (single premultiply)
            EntityRenderAdapter.MovementPreview = false;
            Assert.Equal(legacyChildAdapter.World, legacyChildAdapter.LocalWorld(renderer));
            Assert.Equal(evilChildAdapter.World, evilChildAdapter.LocalWorld(renderer));

            // Enable MovementPreview and advance 15 frames
            EntityRenderAdapter.MovementPreview = true;
            legacyDriverAdapter.UpdateMovementPreview(15.0);
            legacyChildAdapter.UpdateMovementPreview(15.0);
            evilDriverAdapter.UpdateMovementPreview(15.0);
            evilChildAdapter.UpdateMovementPreview(15.0);

            // Non-driven static fallback must NOT double-premultiply TransformMatrix
            Assert.Equal(legacyStaticAdapter.World, legacyStaticAdapter.LocalWorld(renderer));
            Assert.Equal(evilStaticAdapter.World, evilStaticAdapter.LocalWorld(renderer));

            Matrix expectedLegacyDriverOrigin = Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, legacyDriverAdapter.LocalWorld(renderer)));
            Matrix expectedLegacyDriven = minfTransform
                * (Matrix.Scaling(1.5f)
                    * Matrix.Translation(legacyChild.PositionVector - legacyDriver.PositionVector)
                    * expectedLegacyDriverOrigin);
            Assert.Equal(expectedLegacyDriven, legacyChildAdapter.LocalWorld(renderer));

            Matrix expectedEvilDriverOrigin = Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, evilDriverAdapter.LocalWorld(renderer)));
            Matrix expectedEvilDriven = minfTransform
                * (Matrix.Scaling(1.5f)
                    * Matrix.Translation(new Vector3(13f, 2f, 1f) - new Vector3(10f, 0f, 0f))
                    * expectedEvilDriverOrigin);
            Assert.Equal(expectedEvilDriven, evilChildAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void LegacyAndEvilHop_MotionEntities_StandardAndExtendRetract_PremultiplyModelTransform()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var renderer = CreateHeadlessRenderer();
            var context = new DictionaryArchiveContext();

            const uint modelId = 0x95000021u;
            Matrix minfTransform = Matrix.Scaling(2f, 0.5f, 3f);
            renderer.Assets.AddModelAdapter(new StubModelAdapter(modelId, minfTransform));

            // Legacy Orbit + ExtendRetract
            var legacyOrbit = new AssetPLAT("MINF_LEGACY_ORBIT", new Vector3(4f, 5f, 6f), AssetTemplate.Null)
            {
                assetID = 0x95000022u,
                Model = modelId,
                PlatformType = PlatType.Orbit,
                Motion = new Motion_Orbit(GameVersion.BFBB) { Width = 3f, Height = 2f, Period = 4f }
            };
            var legacyEr = new AssetPLAT("MINF_LEGACY_ER", new Vector3(1f, 2f, 3f), AssetTemplate.Null)
            {
                assetID = 0x95000023u,
                Model = modelId,
                PlatformType = PlatType.ExtendRetract,
                Motion = new Motion_ExtendRetract(GameVersion.BFBB)
                {
                    RetractPositionX = 1f,
                    RetractPositionY = 2f,
                    RetractPositionZ = 3f,
                    ExtendDeltaPositionX = 10f,
                    ExtendDeltaPositionY = 0f,
                    ExtendDeltaPositionZ = 0f,
                    ExtendTime = 1f,
                    RetractTime = 1f
                }
            };
            context.Add(legacyOrbit);
            context.Add(legacyEr);

            var legacyOrbitAdapter = new MotionEntityRenderAdapter(legacyOrbit, renderer.Assets, context);
            var legacyErAdapter = new MotionEntityRenderAdapter(legacyEr, renderer.Assets, context);
            legacyOrbitAdapter.CalculateTransformation(renderer);
            legacyErAdapter.CalculateTransformation(renderer);

            // EvilHop Orbit + ExtendRetract
            var evilOrbit = new PlatformAsset
            {
                Id = new AssetId(0x95000024u),
                Name = "MINF_EVIL_ORBIT",
                Position = new System.Numerics.Vector3(4f, 5f, 6f),
                Scale = System.Numerics.Vector3.One,
                Motion = new EntityMotion.Orbit { Width = 3f, Height = 2f, Period = 4f }
            };
            evilOrbit.Physical.ModelId = new AssetId(modelId);

            var evilEr = new PlatformAsset
            {
                Id = new AssetId(0x95000025u),
                Name = "MINF_EVIL_ER",
                Position = new System.Numerics.Vector3(1f, 2f, 3f),
                Scale = System.Numerics.Vector3.One,
                Motion = new EntityMotion.ExtendRetract
                {
                    RetractPosition = new System.Numerics.Vector3(1f, 2f, 3f),
                    ExtendOffset = new System.Numerics.Vector3(10f, 0f, 0f),
                    ExtendTime = 1f,
                    RetractTime = 1f
                }
            };
            evilEr.Physical.ModelId = new AssetId(modelId);

            var evilOrbitAdapter = new EvilHopMotionEntityRenderAdapter(
                AssetHost.FromEvilHop(evilOrbit, GameVersion.BFBB, Platform.GameCube),
                evilOrbit,
                renderer.Assets,
                context);
            var evilErAdapter = new EvilHopMotionEntityRenderAdapter(
                AssetHost.FromEvilHop(evilEr, GameVersion.BFBB, Platform.GameCube),
                evilEr,
                renderer.Assets,
                context);
            evilOrbitAdapter.CalculateTransformation(renderer);
            evilErAdapter.CalculateTransformation(renderer);

            EntityRenderAdapter.MovementPreview = true;
            legacyOrbitAdapter.UpdateMovementPreview(20.0);
            legacyErAdapter.UpdateMovementPreview(20.0);
            evilOrbitAdapter.UpdateMovementPreview(20.0);
            evilErAdapter.UpdateMovementPreview(20.0);

            var refEr = new MotionPreviewEvaluator();
            refEr.ConfigureExtendRetract(new Vector3(1f, 2f, 3f), new Vector3(10f, 0f, 0f), 1f, 0f, 1f, 0f);
            refEr.Reset(context);
            refEr.Update(20.0);
            Matrix expectedEr = minfTransform * refEr.PlatLocalTranslation();

            Matrix expectedLegacyOrbit = minfTransform
                * (Matrix.Scaling(legacyOrbit.ScaleVector)
                    * legacyOrbitAdapter.PlatLocalRotation()
                    * legacyOrbitAdapter.PlatLocalTranslation()
                    * Matrix.Translation(legacyOrbit.PositionVector));
            Assert.Equal(expectedLegacyOrbit, legacyOrbitAdapter.LocalWorld(renderer));
            Assert.Equal(expectedEr, legacyErAdapter.LocalWorld(renderer));

            Matrix expectedEvilOrbit = minfTransform
                * (evilOrbitAdapter.PlatLocalRotation()
                    * evilOrbitAdapter.PlatLocalTranslation()
                    * Matrix.Translation(4f, 5f, 6f));
            Assert.Equal(expectedEvilOrbit, evilOrbitAdapter.LocalWorld(renderer));
            Assert.Equal(expectedEr, evilErAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void LegacyAndEvilHop_MovePointPlatforms_PremultiplyModelTransform()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var renderer = CreateHeadlessRenderer();
            var context = new DictionaryArchiveContext();

            const uint modelId = 0x95000031u;
            Matrix minfTransform = Matrix.Scaling(3f, 2f, 5f);
            renderer.Assets.AddModelAdapter(new StubModelAdapter(modelId, minfTransform));

            // Legacy MovePoint platform
            const uint legacyMvptId = 0x95000032u;
            var legacyMvpt = new AssetMVPT("MINF_LEGACY_MVPT", new Vector3(20f, 3f, 4f), GameVersion.BFBB, AssetTemplate.MovePoint)
            {
                assetID = legacyMvptId
            };
            var legacyPlat = new AssetPLAT("MINF_LEGACY_MP_PLAT", new Vector3(0f, 3f, 4f), AssetTemplate.Null)
            {
                assetID = 0x95000033u,
                Model = modelId,
                PlatformType = PlatType.MovePoint,
                Motion = new Motion_MovePoint(GameVersion.BFBB, new Vector3(0f, 3f, 4f))
                {
                    MovePoint = legacyMvptId,
                    Speed = 6f
                }
            };
            context.Add(legacyMvpt);
            context.Add(legacyPlat);

            var legacyPlatAdapter = new PlatEntityRenderAdapter(legacyPlat, renderer.Assets, context);
            legacyPlatAdapter.CalculateTransformation(renderer);

            // EvilHop MovePoint platform
            const uint evilMvptId = 0x95000034u;
            var evilMvpt = new MovePointAsset
            {
                Id = new AssetId(evilMvptId),
                Name = "MINF_EVIL_MVPT",
                Position = new System.Numerics.Vector3(20f, 3f, 4f)
            };
            var evilPlat = new PlatformAsset
            {
                Id = new AssetId(0x95000035u),
                Name = "MINF_EVIL_MP_PLAT",
                Position = new System.Numerics.Vector3(0f, 3f, 4f),
                Scale = System.Numerics.Vector3.One,
                Motion = new EntityMotion.MovePoint
                {
                    MovePointId = new AssetId(evilMvptId),
                    Speed = 6f
                }
            };
            evilPlat.Physical.ModelId = new AssetId(modelId);
            evilPlat.Physical.PlatformType = PlatformType.MovePoint;

            var evilMvptHost = AssetHost.FromEvilHop(evilMvpt, GameVersion.BFBB, Platform.GameCube);
            var evilPlatHost = AssetHost.FromEvilHop(evilPlat, GameVersion.BFBB, Platform.GameCube);
            context.Add(evilMvptHost);
            context.Add(evilPlatHost);

            var evilPlatAdapter = new EvilHopPlatEntityRenderAdapter(evilPlatHost, evilPlat, renderer.Assets, context);
            evilPlatAdapter.CalculateTransformation(renderer);

            EntityRenderAdapter.MovementPreview = true;
            legacyPlatAdapter.UpdateMovementPreview(10.0);
            evilPlatAdapter.UpdateMovementPreview(10.0);

            Matrix expectedLegacy = minfTransform * legacyPlatAdapter.PlatLocalTranslation();
            Matrix expectedEvil = minfTransform * evilPlatAdapter.PlatLocalTranslation();
            Assert.Equal(expectedLegacy, legacyPlatAdapter.LocalWorld(renderer));
            Assert.Equal(expectedEvil, evilPlatAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyAndEvilHop_SkyboxPlatforms_PremultiplyModelTransform_AndTrackCameraWithoutCaching(bool skyBoxUseY)
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var renderer = CreateHeadlessRenderer(cameraPosition: new Vector3(12f, 25f, 30f));
            var context = new DictionaryArchiveContext();

            const uint modelId = 0x95000041u;
            Matrix minfTransform = Matrix.Scaling(2f, 4f, 6f);
            renderer.Assets.AddModelAdapter(new StubModelAdapter(modelId, minfTransform));

            const uint legacyId = 0x95000042u;
            var legacySky = new AssetPLAT("MINF_LEGACY_SKY", new Vector3(1f, 5f, 2f), AssetTemplate.Null)
            {
                assetID = legacyId,
                Model = modelId,
                Links = [CreateLegacySetSkyDomeLink(legacyId, skyBoxUseY)]
            };
            context.Add(legacySky);
            var legacyAdapter = new PlatEntityRenderAdapter(legacySky, renderer.Assets, context);
            legacyAdapter.CalculateTransformation(renderer);

            const uint evilId = 0x95000043u;
            var evilSky = new PlatformAsset
            {
                Id = new AssetId(evilId),
                Name = "MINF_EVIL_SKY",
                Position = new System.Numerics.Vector3(1f, 5f, 2f),
                Scale = System.Numerics.Vector3.One
            };
            evilSky.Physical.ModelId = new AssetId(modelId);
            evilSky.Links.Add(CreateEvilHopSetSkyDomeLink(evilId, skyBoxUseY));
            var evilHost = AssetHost.FromEvilHop(evilSky, GameVersion.BFBB, Platform.GameCube);
            context.Add(evilHost);
            var evilAdapter = new EvilHopPlatEntityRenderAdapter(evilHost, evilSky, renderer.Assets, context);
            evilAdapter.CalculateTransformation(renderer);

            EntityRenderAdapter.MovementPreview = true;

            Assert.False(legacyAdapter.IsTransformCacheValid(renderer));
            Assert.False(evilAdapter.IsTransformCacheValid(renderer));

            float expectedY1 = skyBoxUseY ? 25f : 5f;
            Matrix expected1 = minfTransform * Matrix.Translation(12f, expectedY1, 30f);
            Assert.Equal(expected1, legacyAdapter.LocalWorld(renderer));
            Assert.Equal(expected1, evilAdapter.LocalWorld(renderer));

            // Still non-cacheable after LocalWorld; moving camera updates immediately with MINF scale intact
            Assert.False(legacyAdapter.IsTransformCacheValid(renderer));
            Assert.False(evilAdapter.IsTransformCacheValid(renderer));

            renderer.Camera.SetPosition(new Vector3(-18f, 90f, 4f));
            float expectedY2 = skyBoxUseY ? 90f : 5f;
            Matrix expected2 = minfTransform * Matrix.Translation(-18f, expectedY2, 4f);
            Assert.Equal(expected2, legacyAdapter.LocalWorld(renderer));
            Assert.Equal(expected2, evilAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void LegacyAndEvilHop_Villains_PremultiplyModelTransform()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var renderer = CreateHeadlessRenderer();
            var context = new DictionaryArchiveContext();

            const uint modelId = 0x95000051u;
            Matrix minfTransform = Matrix.Scaling(1.5f, 2.5f, 3.5f);
            renderer.Assets.AddModelAdapter(new StubModelAdapter(modelId, minfTransform));

            const uint legacyMvptId = 0x95000052u;
            var legacyMvpt = new AssetMVPT("MINF_VIL_MVPT", new Vector3(8f, 2f, 4f), GameVersion.BFBB, AssetTemplate.MovePoint)
            {
                assetID = legacyMvptId,
                ZoneRadius = 5f
            };
            var legacyVil = new AssetVIL("MINF_LEGACY_VIL", new Vector3(1f, 2f, 3f), AssetTemplate.Fodder, legacyMvptId)
            {
                assetID = 0x95000053u,
                Model = modelId
            };
            context.Add(legacyMvpt);
            context.Add(legacyVil);

            var legacyAdapter = (VilEntityRenderAdapter)EntityRenderAdapter.Create(legacyVil, renderer.Assets, context);
            legacyAdapter.CalculateTransformation(renderer);

            const uint evilMvptId = 0x95000054u;
            var evilMvpt = new MovePointAsset
            {
                Id = new AssetId(evilMvptId),
                Name = "MINF_EVIL_VIL_MVPT",
                Position = new System.Numerics.Vector3(8f, 2f, 4f),
                ZoneRadius = 5f
            };
            var evilVil = new VillainAsset
            {
                Id = new AssetId(0x95000055u),
                Name = "MINF_EVIL_VIL",
                Position = new System.Numerics.Vector3(1f, 2f, 3f),
                Scale = System.Numerics.Vector3.One,
                MovePointId = new AssetId(evilMvptId)
            };
            evilVil.Physical.ModelId = new AssetId(modelId);
            context.Add(AssetHost.FromEvilHop(evilMvpt, GameVersion.BFBB, Platform.GameCube));
            var evilVilHost = AssetHost.FromEvilHop(evilVil, GameVersion.BFBB, Platform.GameCube);
            context.Add(evilVilHost);

            var evilAdapter = EvilHopEntityRenderAdapter.Create(evilVilHost, evilVil, renderer.Assets, context);
            evilAdapter.CalculateTransformation(renderer);

            EntityRenderAdapter.MovementPreview = true;
            legacyAdapter.UpdateMovementPreview(31.0); // localFrameCounter = 30
            evilAdapter.UpdateMovementPreview(31.0);

            Matrix expected = minfTransform
                * (Matrix.Translation(8f, 2f, 4f)
                    * Matrix.Translation(
                        (float)(5f * Math.Cos(30.0 * Math.PI / 180f)),
                        0f,
                        (float)(5f * Math.Sin(30.0 * Math.PI / 180f))));
            Assert.Equal(expected, legacyAdapter.LocalWorld(renderer));
            Assert.Equal(expected, evilAdapter.LocalWorld(renderer));

            // Clearing MovePoint falls back to static World without double-premultiplication
            legacyVil.MovePoint = 0;
            evilVil.MovePointId = new AssetId(0);
            Assert.Equal(legacyAdapter.World, legacyAdapter.LocalWorld(renderer));
            Assert.Equal(evilAdapter.World, evilAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void LegacyAndEvilHop_Pickups_DrivenAndNonDriven_PremultiplyModelTransform()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var sceneState = new SceneStateService();
            var renderer = CreateHeadlessRenderer(sceneState: sceneState);
            var context = new DictionaryArchiveContext();

            const uint pickupHash = 0x95000061u;
            const uint modelId = 0x95000062u;
            Matrix minfTransform = Matrix.Scaling(2f, 3f, 4f);
            renderer.Assets.AddModelAdapter(new StubModelAdapter(modelId, minfTransform));
            sceneState.SetPickEntry(pickupHash, modelId);

            // Legacy driver + driven pickup + non-driven pickup
            const uint legacyDriverId = 0x95000063u;
            var legacyDriver = new AssetPLAT("MINF_PKUP_DRV", new Vector3(10f, 0f, 0f), AssetTemplate.Null)
            {
                assetID = legacyDriverId,
                PlatformType = PlatType.Orbit,
                Motion = new Motion_Orbit(GameVersion.BFBB) { Width = 4f, Height = 2f, Period = 2f }
            };
            var legacyDrivenPkup = new AssetPKUP("MINF_LEGACY_DRV_PKUP", GameVersion.BFBB, new Vector3(12f, 1f, 0f), AssetTemplate.Shiny_Red)
            {
                assetID = 0x95000064u,
                PositionY = 1f,
                PickReferenceID = pickupHash,
                Links = [CreateLegacyDrivenByLink(legacyDriverId, useRotation: false)]
            };
            var legacyFreePkup = new AssetPKUP("MINF_LEGACY_FREE_PKUP", GameVersion.BFBB, new Vector3(2f, 1f, 0f), AssetTemplate.Shiny_Red)
            {
                assetID = 0x95000065u,
                PositionY = 1f,
                PickReferenceID = pickupHash
            };
            context.Add(legacyDriver);
            context.Add(legacyDrivenPkup);
            context.Add(legacyFreePkup);

            var legacyDriverAdapter = new PlatEntityRenderAdapter(legacyDriver, renderer.Assets, context);
            var legacyDrivenAdapter = new PickupEntityRenderAdapter(legacyDrivenPkup, renderer.Assets, context);
            var legacyFreeAdapter = new PickupEntityRenderAdapter(legacyFreePkup, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(legacyDriverAdapter);
            legacyDriverAdapter.CalculateTransformation(renderer);
            legacyDrivenAdapter.CalculateTransformation(renderer);
            legacyFreeAdapter.CalculateTransformation(renderer);

            // EvilHop driver + driven pickup + non-driven pickup
            const uint evilDriverId = 0x95000066u;
            var evilDriver = new PlatformAsset
            {
                Id = new AssetId(evilDriverId),
                Name = "MINF_EVIL_PKUP_DRV",
                Position = new System.Numerics.Vector3(10f, 0f, 0f),
                Scale = System.Numerics.Vector3.One,
                Motion = new EntityMotion.Orbit { Width = 4f, Height = 2f, Period = 2f }
            };
            var evilDrivenPkup = new PickupAsset
            {
                Id = new AssetId(0x95000067u),
                Name = "MINF_EVIL_DRV_PKUP",
                PickupHash = pickupHash,
                Position = new System.Numerics.Vector3(12f, 1f, 0f),
                Scale = System.Numerics.Vector3.One
            };
            evilDrivenPkup.Links.Add(CreateEvilHopDrivenByLink(evilDriverId, useRotation: false));
            var evilFreePkup = new PickupAsset
            {
                Id = new AssetId(0x95000068u),
                Name = "MINF_EVIL_FREE_PKUP",
                PickupHash = pickupHash,
                Position = new System.Numerics.Vector3(2f, 1f, 0f),
                Scale = System.Numerics.Vector3.One
            };
            var evilDriverHost = AssetHost.FromEvilHop(evilDriver, GameVersion.BFBB, Platform.GameCube);
            var evilDrivenHost = AssetHost.FromEvilHop(evilDrivenPkup, GameVersion.BFBB, Platform.GameCube);
            var evilFreeHost = AssetHost.FromEvilHop(evilFreePkup, GameVersion.BFBB, Platform.GameCube);
            context.Add(evilDriverHost);
            context.Add(evilDrivenHost);
            context.Add(evilFreeHost);

            var evilDriverAdapter = new EvilHopPlatEntityRenderAdapter(evilDriverHost, evilDriver, renderer.Assets, context);
            var evilDrivenAdapter = new EvilHopPickupEntityRenderAdapter(evilDrivenHost, evilDrivenPkup, renderer.Assets, context);
            var evilFreeAdapter = new EvilHopPickupEntityRenderAdapter(evilFreeHost, evilFreePkup, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(evilDriverAdapter);
            evilDriverAdapter.CalculateTransformation(renderer);
            evilDrivenAdapter.CalculateTransformation(renderer);
            evilFreeAdapter.CalculateTransformation(renderer);

            EntityRenderAdapter.MovementPreview = true;
            legacyDriverAdapter.UpdateMovementPreview(16.0);
            legacyDrivenAdapter.UpdateMovementPreview(16.0);
            legacyFreeAdapter.UpdateMovementPreview(16.0);
            evilDriverAdapter.UpdateMovementPreview(16.0);
            evilDrivenAdapter.UpdateMovementPreview(16.0);
            evilFreeAdapter.UpdateMovementPreview(16.0);

            Matrix rot = Matrix.RotationY(15f * MathUtil.Pi / 60f);

            // Non-driven pickups
            Matrix expectedFree = minfTransform * (rot * Matrix.Translation(2f, 1f, 0f));
            Assert.Equal(expectedFree, legacyFreeAdapter.LocalWorld(renderer));
            Assert.Equal(expectedFree, evilFreeAdapter.LocalWorld(renderer));

            // Driven pickups
            Matrix legacyDriverOrigin = Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, legacyDriverAdapter.LocalWorld(renderer)));
            Matrix expectedLegacyDriven = minfTransform * (rot * Matrix.Translation(new Vector3(2f, 1f, 0f)) * legacyDriverOrigin);
            Assert.Equal(expectedLegacyDriven, legacyDrivenAdapter.LocalWorld(renderer));

            Matrix evilDriverOrigin = Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, evilDriverAdapter.LocalWorld(renderer)));
            Matrix expectedEvilDriven = minfTransform * (rot * Matrix.Translation(new Vector3(2f, 1f, 0f)) * evilDriverOrigin);
            Assert.Equal(expectedEvilDriven, evilDrivenAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void EvilHopRingDynaRenderAdapter_Driven_PremultipliesModelTransform_AndDoesNotDoublePremultiplyWhenStatic()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var sceneState = new SceneStateService();
            var renderer = CreateHeadlessRenderer(sceneState: sceneState);
            var context = new DictionaryArchiveContext();

            const uint ringModelId = 0x95000071u;
            Matrix minfTransform = Matrix.Scaling(2f, 3f, 4f);
            renderer.Assets.AddModelAdapter(new StubModelAdapter(ringModelId, minfTransform));
            sceneState.RingModelAssetId = ringModelId;

            const uint driverId = 0x95000072u;
            var driver = new PlatformAsset
            {
                Id = new AssetId(driverId),
                Name = "MINF_RING_DRV",
                Position = new System.Numerics.Vector3(5f, 0f, 0f),
                Scale = System.Numerics.Vector3.One,
                Motion = new EntityMotion.Orbit { Width = 6f, Height = 3f, Period = 2f }
            };
            var driverHost = AssetHost.FromEvilHop(driver, GameVersion.Incredibles, Platform.GameCube);
            context.Add(driverHost);
            var driverAdapter = new EvilHopPlatEntityRenderAdapter(driverHost, driver, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(driverAdapter);
            driverAdapter.CalculateTransformation(renderer);

            var ring = new RingDynamicAsset { Id = new AssetId(0x95000073u), Name = "MINF_RING" };
            ring.Physical.Location = new System.Numerics.Vector3(7f, 2f, 1f);
            ring.Physical.Scale = System.Numerics.Vector3.One;
            ring.Physical.DrivenById = new AssetId(driverId);
            var ringAdapter = new EvilHopRingDynaRenderAdapter(
                AssetHost.FromEvilHop(ring, GameVersion.Incredibles, Platform.GameCube),
                ring,
                context);
            ringAdapter.CalculateTransformation(renderer);

            // Static mode: must NOT double-premultiply
            EntityRenderAdapter.MovementPreview = false;
            Assert.Equal(ringAdapter.World, ringAdapter.LocalWorld(renderer));

            // Movement preview mode: must premultiply minfTransform
            EntityRenderAdapter.MovementPreview = true;
            driverAdapter.UpdateMovementPreview(15.0);
            ringAdapter.UpdateMovementPreview(15.0);

            Matrix driverOrigin = Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer)));
            Matrix expectedRing = minfTransform * (Matrix.Translation(2f, 2f, 1f) * driverOrigin);
            Assert.Equal(expectedRing, ringAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void GetPickingBoundingBox_MatchesMinfScaledPreviewMesh_AcrossLegacyEvilHopAndRing()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var sceneState = new SceneStateService();
            var renderer = CreateHeadlessRenderer(sceneState: sceneState);
            var context = new DictionaryArchiveContext();

            const uint modelId = 0x95000081u;
            Matrix minfScale = Matrix.Scaling(3f, 2f, 4f);
            renderer.Assets.AddModelAdapter(new StubModelAdapter(modelId, minfScale));
            sceneState.RingModelAssetId = modelId;

            // Fallback cube vertices span [-0.5, 0.5] * fallbackScale(0.5) = [-0.25, 0.25]
            var localBox = new BoundingBox(new Vector3(-0.25f, -0.25f, -0.25f), new Vector3(0.25f, 0.25f, 0.25f));

            // 1. Legacy moving platform
            var legacyPlat = new AssetPLAT("PICK_LEGACY_PLAT", new Vector3(10f, 0f, 0f), AssetTemplate.Null)
            {
                assetID = 0x95000082u,
                Model = modelId,
                PlatformType = PlatType.Orbit,
                Motion = new Motion_Orbit(GameVersion.BFBB) { Width = 4f, Height = 2f, Period = 2f }
            };
            context.Add(legacyPlat);
            var legacyAdapter = new PlatEntityRenderAdapter(legacyPlat, renderer.Assets, context);
            legacyAdapter.CalculateTransformation(renderer);

            // 2. EvilHop moving platform
            var evilPlat = new PlatformAsset
            {
                Id = new AssetId(0x95000083u),
                Name = "PICK_EVIL_PLAT",
                Position = new System.Numerics.Vector3(10f, 0f, 0f),
                Scale = System.Numerics.Vector3.One,
                Motion = new EntityMotion.Orbit { Width = 4f, Height = 2f, Period = 2f }
            };
            evilPlat.Physical.ModelId = new AssetId(modelId);
            var evilPlatHost = AssetHost.FromEvilHop(evilPlat, GameVersion.Incredibles, Platform.GameCube);
            context.Add(evilPlatHost);
            var evilAdapter = new EvilHopPlatEntityRenderAdapter(evilPlatHost, evilPlat, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(evilAdapter);
            evilAdapter.CalculateTransformation(renderer);

            // 3. Driven EvilHop ring
            var ring = new RingDynamicAsset { Id = new AssetId(0x95000084u), Name = "PICK_RING" };
            ring.Physical.Location = new System.Numerics.Vector3(12f, 0f, 0f);
            ring.Physical.Scale = System.Numerics.Vector3.One;
            ring.Physical.DrivenById = new AssetId(evilPlat.Id.Value);
            var ringAdapter = new EvilHopRingDynaRenderAdapter(
                AssetHost.FromEvilHop(ring, GameVersion.Incredibles, Platform.GameCube),
                ring,
                context);
            ringAdapter.CalculateTransformation(renderer);

            EntityRenderAdapter.MovementPreview = true;
            legacyAdapter.UpdateMovementPreview(15.0);
            evilAdapter.UpdateMovementPreview(15.0);
            ringAdapter.UpdateMovementPreview(15.0);

            Matrix legacyWorld = legacyAdapter.LocalWorld(renderer);
            BoundingBox expectedLegacyBox = BoundingBoxMath.TransformBoundingBox(in localBox, in legacyWorld);
            BoundingBox actualLegacyBox = legacyAdapter.GetPickingBoundingBox(renderer);
            Assert.Equal(expectedLegacyBox, actualLegacyBox);
            Assert.Equal(new Vector3(1.5f, 1f, 2f), actualLegacyBox.Size);

            Matrix evilWorld = evilAdapter.LocalWorld(renderer);
            BoundingBox expectedEvilBox = BoundingBoxMath.TransformBoundingBox(in localBox, in evilWorld);
            BoundingBox actualEvilBox = evilAdapter.GetPickingBoundingBox(renderer);
            Assert.Equal(expectedEvilBox, actualEvilBox);
            Assert.Equal(new Vector3(1.5f, 1f, 2f), actualEvilBox.Size);

            Matrix ringWorld = ringAdapter.LocalWorld(renderer);
            BoundingBox expectedRingBox = BoundingBoxMath.TransformBoundingBox(in localBox, in ringWorld);
            BoundingBox actualRingBox = ringAdapter.GetPickingBoundingBox(renderer);
            Assert.Equal(expectedRingBox, actualRingBox);
            Assert.Equal(new Vector3(1.5f, 1f, 2f), actualRingBox.Size);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void ModelAdaptersVersion_ReplacementAndPickupMappingChange_InvalidatesTransformCache_AndUpdatesLocalWorld()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var sceneState = new SceneStateService();
            var renderer = CreateHeadlessRenderer(sceneState: sceneState);
            var context = new DictionaryArchiveContext();

            const uint modelIdA = 0x95000091u;
            const uint modelIdB = 0x95000092u;
            const uint pickupHash = 0x95000093u;

            Matrix transform1 = Matrix.Scaling(2f, 2f, 2f);
            Matrix transform2 = Matrix.Scaling(5f, 5f, 5f);
            Matrix transformB = Matrix.Scaling(7f, 7f, 7f);

            renderer.Assets.AddModelAdapter(new StubModelAdapter(modelIdA, transform1));
            renderer.Assets.AddModelAdapter(new StubModelAdapter(modelIdB, transformB));
            sceneState.SetPickEntry(pickupHash, modelIdA);
            sceneState.RingModelAssetId = modelIdA;

            // Legacy motion platform + driven child + driven pickup
            const uint legacyPlatId = 0x95000094u;
            var legacyPlat = new AssetPLAT("INV_MINF_PLAT", new Vector3(1f, 0f, 0f), AssetTemplate.Null)
            {
                assetID = legacyPlatId,
                Model = modelIdA,
                PlatformType = PlatType.Orbit,
                Motion = new Motion_Orbit(GameVersion.BFBB) { Width = 2f, Height = 1f, Period = 2f }
            };
            var legacyChild = new AssetSIMP("INV_MINF_CHILD", new Vector3(3f, 0f, 0f), AssetTemplate.Null)
            {
                assetID = 0x95000095u,
                Model = modelIdA,
                Links = [CreateLegacyDrivenByLink(legacyPlatId)]
            };
            var legacyDrivenPkup = new AssetPKUP("INV_MINF_PKUP", GameVersion.BFBB, new Vector3(4f, 0f, 0f), AssetTemplate.Shiny_Red)
            {
                assetID = 0x95000096u,
                PositionY = 0f,
                PickReferenceID = pickupHash,
                Links = [CreateLegacyDrivenByLink(legacyPlatId)]
            };
            context.Add(legacyPlat);
            context.Add(legacyChild);
            context.Add(legacyDrivenPkup);

            var legacyPlatAdapter = new PlatEntityRenderAdapter(legacyPlat, renderer.Assets, context);
            var legacyChildAdapter = new EntityRenderAdapter(legacyChild, renderer.Assets, context);
            var legacyDrivenPkupAdapter = new PickupEntityRenderAdapter(legacyDrivenPkup, renderer.Assets, context);
            renderer.Assets.AddRenderAdapter(legacyPlatAdapter);
            legacyPlatAdapter.CalculateTransformation(renderer);
            legacyChildAdapter.CalculateTransformation(renderer);
            legacyDrivenPkupAdapter.CalculateTransformation(renderer);

            // EvilHop motion platform + driven child + driven ring + driven pickup
            const uint evilPlatId = 0x95000097u;
            var evilPlat = new PlatformAsset
            {
                Id = new AssetId(evilPlatId),
                Name = "INV_MINF_EVIL_PLAT",
                Position = new System.Numerics.Vector3(1f, 0f, 0f),
                Scale = System.Numerics.Vector3.One,
                Motion = new EntityMotion.Orbit { Width = 2f, Height = 1f, Period = 2f }
            };
            evilPlat.Physical.ModelId = new AssetId(modelIdA);
            var evilChild = new SimpleObjectAsset
            {
                Id = new AssetId(0x95000098u),
                Name = "INV_MINF_EVIL_CHILD",
                Position = new System.Numerics.Vector3(3f, 0f, 0f),
                Scale = System.Numerics.Vector3.One
            };
            evilChild.Physical.ModelId = new AssetId(modelIdA);
            evilChild.Links.Add(CreateEvilHopDrivenByLink(evilPlatId));
            var evilDrivenPkup = new PickupAsset
            {
                Id = new AssetId(0x95000099u),
                Name = "INV_MINF_EVIL_PKUP",
                PickupHash = pickupHash,
                Position = new System.Numerics.Vector3(4f, 0f, 0f),
                Scale = System.Numerics.Vector3.One
            };
            evilDrivenPkup.Links.Add(CreateEvilHopDrivenByLink(evilPlatId));
            var ring = new RingDynamicAsset { Id = new AssetId(0x9500009Au), Name = "INV_MINF_RING" };
            ring.Physical.Location = new System.Numerics.Vector3(5f, 0f, 0f);
            ring.Physical.Scale = System.Numerics.Vector3.One;
            ring.Physical.DrivenById = new AssetId(evilPlatId);

            var evilPlatHost = AssetHost.FromEvilHop(evilPlat, GameVersion.Incredibles, Platform.GameCube);
            var evilChildHost = AssetHost.FromEvilHop(evilChild, GameVersion.Incredibles, Platform.GameCube);
            var evilPkupHost = AssetHost.FromEvilHop(evilDrivenPkup, GameVersion.Incredibles, Platform.GameCube);
            context.Add(evilPlatHost);
            context.Add(evilChildHost);
            context.Add(evilPkupHost);

            var evilPlatAdapter = new EvilHopPlatEntityRenderAdapter(evilPlatHost, evilPlat, renderer.Assets, context);
            var evilChildAdapter = new EvilHopEntityRenderAdapter(evilChildHost, evilChild, renderer.Assets, context);
            var evilDrivenPkupAdapter = new EvilHopPickupEntityRenderAdapter(evilPkupHost, evilDrivenPkup, renderer.Assets, context);
            var ringAdapter = new EvilHopRingDynaRenderAdapter(
                AssetHost.FromEvilHop(ring, GameVersion.Incredibles, Platform.GameCube),
                ring,
                context);
            renderer.Assets.AddRenderAdapter(evilPlatAdapter);
            evilPlatAdapter.CalculateTransformation(renderer);
            evilChildAdapter.CalculateTransformation(renderer);
            evilDrivenPkupAdapter.CalculateTransformation(renderer);
            ringAdapter.CalculateTransformation(renderer);

            EntityRenderAdapter.MovementPreview = true;
            legacyPlatAdapter.UpdateMovementPreview(5.0);
            legacyChildAdapter.UpdateMovementPreview(5.0);
            legacyDrivenPkupAdapter.UpdateMovementPreview(5.0);
            evilPlatAdapter.UpdateMovementPreview(5.0);
            evilChildAdapter.UpdateMovementPreview(5.0);
            evilDrivenPkupAdapter.UpdateMovementPreview(5.0);
            ringAdapter.UpdateMovementPreview(5.0);

            // Populate caches
            Matrix legacyPlatW1 = legacyPlatAdapter.LocalWorld(renderer);
            Matrix legacyChildW1 = legacyChildAdapter.LocalWorld(renderer);
            Matrix legacyPkupW1 = legacyDrivenPkupAdapter.LocalWorld(renderer);
            Matrix evilPlatW1 = evilPlatAdapter.LocalWorld(renderer);
            Matrix evilChildW1 = evilChildAdapter.LocalWorld(renderer);
            Matrix evilPkupW1 = evilDrivenPkupAdapter.LocalWorld(renderer);
            Matrix ringW1 = ringAdapter.LocalWorld(renderer);

            Assert.True(legacyPlatAdapter.IsTransformCacheValid(renderer));
            Assert.True(legacyChildAdapter.IsTransformCacheValid(renderer));
            Assert.True(legacyDrivenPkupAdapter.IsTransformCacheValid(renderer));
            Assert.True(evilPlatAdapter.IsTransformCacheValid(renderer));
            Assert.True(evilChildAdapter.IsTransformCacheValid(renderer));
            Assert.True(evilDrivenPkupAdapter.IsTransformCacheValid(renderer));
            Assert.True(ringAdapter.IsTransformCacheValid(renderer));

            // Replace modelIdA adapter -> bumps ModelAdaptersVersion and invalidates every adapter
            renderer.Assets.AddModelAdapter(new StubModelAdapter(modelIdA, transform2));

            Assert.False(legacyPlatAdapter.IsTransformCacheValid(renderer));
            Assert.False(legacyChildAdapter.IsTransformCacheValid(renderer));
            Assert.False(legacyDrivenPkupAdapter.IsTransformCacheValid(renderer));
            Assert.False(evilPlatAdapter.IsTransformCacheValid(renderer));
            Assert.False(evilChildAdapter.IsTransformCacheValid(renderer));
            Assert.False(evilDrivenPkupAdapter.IsTransformCacheValid(renderer));
            Assert.False(ringAdapter.IsTransformCacheValid(renderer));

            // Next LocalWorld updates to transform2 and re-validates cache
            Matrix legacyPlatW2 = legacyPlatAdapter.LocalWorld(renderer);
            Matrix legacyChildW2 = legacyChildAdapter.LocalWorld(renderer);
            Matrix legacyPkupW2 = legacyDrivenPkupAdapter.LocalWorld(renderer);
            Matrix evilPlatW2 = evilPlatAdapter.LocalWorld(renderer);
            Matrix evilChildW2 = evilChildAdapter.LocalWorld(renderer);
            Matrix evilPkupW2 = evilDrivenPkupAdapter.LocalWorld(renderer);
            Matrix ringW2 = ringAdapter.LocalWorld(renderer);

            Assert.NotEqual(legacyPlatW1, legacyPlatW2);
            Assert.NotEqual(legacyChildW1, legacyChildW2);
            Assert.NotEqual(legacyPkupW1, legacyPkupW2);
            Assert.NotEqual(evilPlatW1, evilPlatW2);
            Assert.NotEqual(evilChildW1, evilChildW2);
            Assert.NotEqual(evilPkupW1, evilPkupW2);
            Assert.NotEqual(ringW1, ringW2);
            Assert.Equal(5f, legacyPlatW2.M11);
            Assert.Equal(5f, evilPlatW2.M11);
            Assert.Equal(5f, ringW2.M11);

            Assert.True(legacyPlatAdapter.IsTransformCacheValid(renderer));
            Assert.True(legacyChildAdapter.IsTransformCacheValid(renderer));
            Assert.True(legacyDrivenPkupAdapter.IsTransformCacheValid(renderer));
            Assert.True(evilPlatAdapter.IsTransformCacheValid(renderer));
            Assert.True(evilChildAdapter.IsTransformCacheValid(renderer));
            Assert.True(evilDrivenPkupAdapter.IsTransformCacheValid(renderer));
            Assert.True(ringAdapter.IsTransformCacheValid(renderer));

            // Changing PICK mapping invalidates driven pickups and updates them to modelIdB
            sceneState.SetPickEntry(pickupHash, modelIdB);
            Assert.False(legacyDrivenPkupAdapter.IsTransformCacheValid(renderer));
            Assert.False(evilDrivenPkupAdapter.IsTransformCacheValid(renderer));

            Matrix legacyPkupW3 = legacyDrivenPkupAdapter.LocalWorld(renderer);
            Matrix evilPkupW3 = evilDrivenPkupAdapter.LocalWorld(renderer);
            Assert.NotEqual(legacyPkupW2, legacyPkupW3);
            Assert.NotEqual(evilPkupW2, evilPkupW3);
            Assert.Equal(modelIdB, legacyDrivenPkupAdapter.CachedPickupModelId);
            Assert.Equal(modelIdB, evilDrivenPkupAdapter.CachedPickupModelId);
            Assert.True(legacyDrivenPkupAdapter.IsTransformCacheValid(renderer));
            Assert.True(evilDrivenPkupAdapter.IsTransformCacheValid(renderer));
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }
}
