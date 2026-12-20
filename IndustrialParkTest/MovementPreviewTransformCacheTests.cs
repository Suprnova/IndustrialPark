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
using LegacyEntityAsset = IndustrialPark.Assets.EntityAsset;
using LegacyLink = IndustrialPark.Assets.Link;
using LegacyMotion = IndustrialPark.Assets.Motion;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("MovementPreviewTests")]
public class MovementPreviewTransformCacheTests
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

    private sealed class CountingDriverStub : AssetRenderAdapterBase, IDriverEntityRenderAdapter
    {
        private int generation;
        public int LocalWorldCallCount { get; private set; }
        public int PlatLocalRotationCallCount { get; private set; }
        public Matrix CurrentWorld { get; set; } = Matrix.Identity;
        public Matrix CurrentRotation { get; set; } = Matrix.Identity;

        public CountingDriverStub(uint assetId)
        {
            AssetID = assetId;
        }

        public override uint AssetID { get; }
        public int TransformGeneration => generation;
        public override object TargetAsset => null;
        public override bool IsSelected => false;

        public override void CalculateTransformation(SharpRenderer renderer) => generation++;
        public override bool ShouldDraw(SharpRenderer renderer) => true;
        public override void Draw(SharpRenderer renderer) { }
        public override float GetDistanceFrom(Vector3 position) => 0f;

        public void Advance(Matrix nextWorld, Matrix nextRotation)
        {
            CurrentWorld = nextWorld;
            CurrentRotation = nextRotation;
            generation++;
        }

        public Matrix PlatLocalRotation()
        {
            PlatLocalRotationCallCount++;
            return CurrentRotation;
        }

        public Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
        {
            LocalWorldCallCount++;
            return CurrentWorld;
        }
    }

    private sealed class CountingMotion : LegacyMotion
    {
        private double frameCounter = -1;
        public int TranslationCallCount { get; private set; }
        public int RotationCallCount { get; private set; }

        public CountingMotion() : base(GameVersion.BFBB, MotionType.Mechanism) { }

        public override void Reset()
        {
            frameCounter = -1;
            base.Reset();
        }

        public override void Update(double frames)
        {
            frameCounter += frames;
        }

        public override Matrix PlatLocalTranslation()
        {
            TranslationCallCount++;
            return Matrix.Translation((float)frameCounter, 0f, 0f);
        }

        public override Matrix PlatLocalRotation()
        {
            RotationCallCount++;
            return Matrix.RotationY((float)frameCounter * 0.05f);
        }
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

    private static LegacyLink CreateDrivenByLink(uint driverId, bool useRotation) =>
        new(GameVersion.BFBB)
        {
            EventSendBFBB = BFBBEvent.Drivenby,
            TargetAsset = driverId,
            FloatParameter1 = useRotation ? 1f : 0f
        };

    private static EvilHop.Assets.Link CreateEvilHopDrivenByLink(uint driverId, bool useRotation) =>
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

    private static void AssertMatrixBitIdentical(Matrix expected, Matrix actual)
    {
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M11), BitConverter.SingleToInt32Bits(actual.M11));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M12), BitConverter.SingleToInt32Bits(actual.M12));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M13), BitConverter.SingleToInt32Bits(actual.M13));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M14), BitConverter.SingleToInt32Bits(actual.M14));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M21), BitConverter.SingleToInt32Bits(actual.M21));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M22), BitConverter.SingleToInt32Bits(actual.M22));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M23), BitConverter.SingleToInt32Bits(actual.M23));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M24), BitConverter.SingleToInt32Bits(actual.M24));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M31), BitConverter.SingleToInt32Bits(actual.M31));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M32), BitConverter.SingleToInt32Bits(actual.M32));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M33), BitConverter.SingleToInt32Bits(actual.M33));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M34), BitConverter.SingleToInt32Bits(actual.M34));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M41), BitConverter.SingleToInt32Bits(actual.M41));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M42), BitConverter.SingleToInt32Bits(actual.M42));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M43), BitConverter.SingleToInt32Bits(actual.M43));
        Assert.Equal(BitConverter.SingleToInt32Bits(expected.M44), BitConverter.SingleToInt32Bits(actual.M44));
    }

    private static Matrix ReferenceUncachedOrbit(AssetPLAT plat, double frameCounter)
    {
        var orbit = (Motion_Orbit)plat.Motion;
        double periodFrames = orbit.Period * 60.0;
        double param = MathUtil.Pi + frameCounter * MathUtil.TwoPi / periodFrames;
        float x = orbit.Width + orbit.Width * (float)Math.Cos(param);
        float z = orbit.Height * (float)Math.Sin(param);
        Matrix platLocalTrans = Matrix.Translation(x, 0f, z);
        return Matrix.Scaling(plat.ScaleVector)
            * Matrix.Identity * platLocalTrans
            * Matrix.RotationYawPitchRoll(plat.YawRadians, plat.PitchRadians, plat.RollRadians)
            * Matrix.Translation(plat.PositionVector);
    }

    private static Matrix ReferenceUncachedMotion(AssetWithMotion entity, IMotionModeEvaluator evaluator)
    {
        return Matrix.Scaling(entity.ScaleVector)
            * evaluator.PlatLocalRotation() * evaluator.PlatLocalTranslation()
            * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians)
            * Matrix.Translation(entity.PositionVector);
    }

    private static Matrix ReferenceUncachedDriven(
        LegacyEntityAsset child,
        Vector3 driverRestPos,
        bool useRotation,
        Matrix driverRotation,
        Matrix driverWorld)
    {
        Matrix localTransform = Matrix.Scaling(child.ScaleVector)
            * Matrix.RotationYawPitchRoll(child.YawRadians, child.PitchRadians, child.RollRadians);
        return localTransform
            * Matrix.Translation(child.PositionVector - driverRestPos)
            * (useRotation ? driverRotation : Matrix.Identity)
            * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverWorld));
    }

    [Fact]
    public void BitIdenticalParity_Across120Frames_AllMotionDriverSkyboxPickupVillainAndRingTopologies()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var sceneState = new SceneStateService();
            var renderer = CreateHeadlessRenderer(sceneState: sceneState, cameraPosition: new Vector3(1f, 2f, 3f));
            var context = new DictionaryArchiveContext();

            // 1. Orbit platform + reference
            var orbitPlat = new AssetPLAT("ORBIT_PLAT", new Vector3(10f, 2f, -4f), AssetTemplate.Null)
            {
                assetID = 0x94000001u,
                PlatformType = PlatType.Orbit,
                ScaleX = 1.5f, ScaleY = 0.8f, ScaleZ = 1.2f,
                Yaw = 25f, Pitch = 10f, Roll = -5f,
                Motion = new Motion_Orbit(GameVersion.BFBB) { Width = 7f, Height = 4f, Period = 2.5f }
            };
            context.Add(orbitPlat);
            var orbitAdapter = new PlatEntityRenderAdapter(orbitPlat, renderer.Assets, context);
            orbitAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(orbitAdapter);

            // 2. Mechanism platform + independent reference evaluator
            var mechPlat = new AssetPLAT("MECH_PLAT", new Vector3(-5f, 3f, 8f), AssetTemplate.Null)
            {
                assetID = 0x94000002u,
                PlatformType = PlatType.Mechanism,
                ScaleX = 1f, ScaleY = 1f, ScaleZ = 1f,
                Yaw = 15f, Pitch = 0f, Roll = 0f,
                Motion = new Motion_Mechanism(GameVersion.BFBB)
                {
                    MovementType = EMovementType.SlideAndRotate,
                    MovementLoopMode = EMechanismFlags.ReturnToStart,
                    SlideAxis = Axis.X,
                    SlideDistance = 6f,
                    SlideTime = 1.5f,
                    SlideAccelTime = 0.2f,
                    SlideDecelTime = 0.2f,
                    RotateAxis = Axis.Y,
                    RotateDistance = 90f,
                    RotateTime = 1.5f,
                    RotateAccelTime = 0.2f,
                    RotateDecelTime = 0.2f,
                    RetractDelay = 0.1f,
                    PostRetractDelay = 0.1f
                }
            };
            context.Add(mechPlat);
            var mechAdapter = new PlatEntityRenderAdapter(mechPlat, renderer.Assets, context);
            mechAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(mechAdapter);

            var refMechEval = new MechanismMotionEvaluator();
            refMechEval.Configure(
                EMovementType.SlideAndRotate, EMechanismFlags.ReturnToStart,
                Axis.X, 6f, 1.5f, 0.2f, 0.2f,
                Axis.Y, 90f, 1.5f, 0.2f, 0.2f,
                0.1f, 0.1f);
            refMechEval.Reset();

            // 3. Pendulum platform + independent reference evaluator
            var pendPlat = new AssetPLAT("PEND_PLAT", new Vector3(0f, 12f, 2f), AssetTemplate.Null)
            {
                assetID = 0x94000003u,
                PlatformType = PlatType.Pendulum,
                ScaleX = 1.1f, ScaleY = 1.1f, ScaleZ = 1.1f,
                Yaw = 30f, Pitch = 5f, Roll = 10f,
                Motion = new Motion_Pendulum(GameVersion.BFBB) { Length = 5f, Range = 45f, Period = 2f }
            };
            context.Add(pendPlat);
            var pendAdapter = new PlatEntityRenderAdapter(pendPlat, renderer.Assets, context);
            pendAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(pendAdapter);

            var refPendEval = new PendulumMotionEvaluator();
            refPendEval.Configure(5f, MathUtil.DegreesToRadians(45f), 2f);
            refPendEval.Reset();

            // 4. Single-driver child (driven by mechPlat)
            var singleChild = new AssetSIMP("SINGLE_CHILD", new Vector3(-2f, 4f, 9f), AssetTemplate.Null)
            {
                assetID = 0x94000004u,
                ScaleX = 1.2f, ScaleY = 0.9f, ScaleZ = 1.3f,
                Yaw = 12f, Pitch = 4f, Roll = 8f,
                Links = [CreateDrivenByLink(mechPlat.assetID, useRotation: true)]
            };
            context.Add(singleChild);
            var singleChildAdapter = new EntityRenderAdapter(singleChild, renderer.Assets, context);
            singleChildAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(singleChildAdapter);

            // 5. 3-deep chained driver: chainLeaf -> chainMid -> pendPlat
            var chainMid = new AssetSIMP("CHAIN_MID", new Vector3(2f, 12f, 4f), AssetTemplate.Null)
            {
                assetID = 0x94000005u,
                ScaleX = 1f, ScaleY = 1f, ScaleZ = 1f,
                Yaw = 5f, Pitch = 0f, Roll = 0f,
                Links = [CreateDrivenByLink(pendPlat.assetID, useRotation: true)]
            };
            context.Add(chainMid);
            var chainMidAdapter = new EntityRenderAdapter(chainMid, renderer.Assets, context);
            chainMidAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(chainMidAdapter);

            var chainLeaf = new AssetSIMP("CHAIN_LEAF", new Vector3(4f, 13f, 5f), AssetTemplate.Null)
            {
                assetID = 0x94000006u,
                ScaleX = 0.8f, ScaleY = 1.2f, ScaleZ = 0.7f,
                Yaw = 20f, Pitch = 3f, Roll = 6f,
                Links = [CreateDrivenByLink(chainMid.assetID, useRotation: false)]
            };
            context.Add(chainLeaf);
            var chainLeafAdapter = new EntityRenderAdapter(chainLeaf, renderer.Assets, context);
            chainLeafAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(chainLeafAdapter);

            // 6. Cyclic-driver pair: cycleA <-> cycleB
            var cycleA = new AssetSIMP("CYCLE_A", new Vector3(10f, 0f, 0f), AssetTemplate.Null)
            {
                assetID = 0x94000007u,
                Links = [CreateDrivenByLink(0x94000008u, useRotation: false)]
            };
            var cycleB = new AssetSIMP("CYCLE_B", new Vector3(20f, 0f, 0f), AssetTemplate.Null)
            {
                assetID = 0x94000008u,
                Links = [CreateDrivenByLink(0x94000007u, useRotation: false)]
            };
            context.Add(cycleA);
            context.Add(cycleB);
            var cycleAdapterA = new EntityRenderAdapter(cycleA, renderer.Assets, context);
            var cycleAdapterB = new EntityRenderAdapter(cycleB, renderer.Assets, context);
            cycleAdapterA.CalculateTransformation(renderer);
            cycleAdapterB.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(cycleAdapterA);
            renderer.Assets.AddRenderAdapter(cycleAdapterB);

            // 7. Skybox platform (SetSkyDome with FloatParameter2 = 0 -> Y locked to plat.PositionY)
            var skyPlat = new AssetPLAT("SKY_PLAT", new Vector3(0f, 5f, 0f), AssetTemplate.Null)
            {
                assetID = 0x94000009u,
                PlatformType = PlatType.Orbit,
                Motion = new Motion_Orbit(GameVersion.BFBB) { Width = 2f, Height = 1f, Period = 4f },
                Links =
                [
                    new LegacyLink(GameVersion.BFBB)
                    {
                        EventSendBFBB = BFBBEvent.SetSkyDome,
                        TargetAsset = 0x94000009u,
                        FloatParameter2 = 0f
                    }
                ]
            };
            context.Add(skyPlat);
            var skyAdapter = new PlatEntityRenderAdapter(skyPlat, renderer.Assets, context);
            skyAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(skyAdapter);

            // 8. Pickup (undriven with PICK model transform)
            const uint pickModelId = 0x94000090u;
            const uint pickupHash = 0x94000091u;
            Matrix pickModelTransform = Matrix.Scaling(1.5f, 1.5f, 1.5f) * Matrix.Translation(0f, 0.5f, 0f);
            renderer.Assets.AddModelAdapter(new StubModelAdapter(pickModelId, pickModelTransform));
            sceneState.SetPickEntry(pickupHash, pickModelId);

            var pickup = new AssetPKUP("PKUP_PARITY", GameVersion.BFBB, new Vector3(3f, 2f, 1f), AssetTemplate.Shiny_Red)
            {
                assetID = 0x9400000Au,
                PositionY = 2f,
                PickReferenceID = pickupHash,
                ScaleX = 1f, ScaleY = 1f, ScaleZ = 1f
            };
            var pickupAdapter = new PickupEntityRenderAdapter(pickup, renderer.Assets, context);
            pickupAdapter.CalculateTransformation(renderer);

            // 9. Villain with MovePoint
            var mvpt = new AssetMVPT("VIL_MVPT", new Vector3(15f, 4f, -6f), GameVersion.BFBB, AssetTemplate.Null)
            {
                assetID = 0x9400000Bu,
                ZoneRadius = 3.5f
            };
            context.Add(mvpt);
            var vil = new AssetVIL("VIL_PARITY", new Vector3(15f, 4f, -6f), AssetTemplate.Null, mvpt.assetID)
            {
                assetID = 0x9400000Cu,
                ScaleX = 1.2f, ScaleY = 1.2f, ScaleZ = 1.2f
            };
            var vilAdapter = new VilEntityRenderAdapter(vil, renderer.Assets, context);
            vilAdapter.CalculateTransformation(renderer);

            // 10. EvilHopRingDynaRenderAdapter driven by mechPlat
            var ring = new RingDynamicAsset { Id = new AssetId(0x9400000Du), Name = "RING_PARITY" };
            ring.Physical.Location = new System.Numerics.Vector3(-3f, 5f, 10f);
            ring.Physical.Scale = new System.Numerics.Vector3(1f, 1f, 1f);
            ring.Physical.Direction = new System.Numerics.Vector3(0.2f, 0.1f, 0f);
            ring.Physical.DrivenById = new AssetId(mechPlat.assetID);
            var ringAdapter = new EvilHopRingDynaRenderAdapter(
                AssetHost.FromEvilHop(ring, GameVersion.Incredibles, Platform.GameCube),
                ring,
                context);
            ringAdapter.CalculateTransformation(renderer);

            EntityRenderAdapter.MovementPreview = true;
            double frameCounter = -1.0;

            for (int frame = 0; frame < 120; frame++)
            {
                frameCounter += 1.0;
                refMechEval.Update(1.0);
                refPendEval.Update(1.0);

                orbitAdapter.UpdateMovementPreview(1.0);
                mechAdapter.UpdateMovementPreview(1.0);
                pendAdapter.UpdateMovementPreview(1.0);
                singleChildAdapter.UpdateMovementPreview(1.0);
                chainMidAdapter.UpdateMovementPreview(1.0);
                chainLeafAdapter.UpdateMovementPreview(1.0);
                cycleAdapterA.UpdateMovementPreview(1.0);
                cycleAdapterB.UpdateMovementPreview(1.0);
                skyAdapter.UpdateMovementPreview(1.0);
                pickupAdapter.UpdateMovementPreview(1.0);
                vilAdapter.UpdateMovementPreview(1.0);
                ringAdapter.UpdateMovementPreview(1.0);

                // Query twice per frame to verify both cache miss (1st call) and cache hit (2nd call)
                Matrix refOrbit = ReferenceUncachedOrbit(orbitPlat, frameCounter);
                AssertMatrixBitIdentical(refOrbit, orbitAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refOrbit, orbitAdapter.LocalWorld(renderer));

                Matrix refMech = ReferenceUncachedMotion(mechPlat, refMechEval);
                AssertMatrixBitIdentical(refMech, mechAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refMech, mechAdapter.LocalWorld(renderer));

                Matrix refPend = ReferenceUncachedMotion(pendPlat, refPendEval);
                AssertMatrixBitIdentical(refPend, pendAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refPend, pendAdapter.LocalWorld(renderer));

                Matrix refSingle = ReferenceUncachedDriven(
                    singleChild, mechPlat.PositionVector, true, refMechEval.PlatLocalRotation(), refMech);
                AssertMatrixBitIdentical(refSingle, singleChildAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refSingle, singleChildAdapter.LocalWorld(renderer));

                Matrix refMid = ReferenceUncachedDriven(
                    chainMid, pendPlat.PositionVector, true, refPendEval.PlatLocalRotation(), refPend);
                Matrix refLeaf = ReferenceUncachedDriven(
                    chainLeaf, chainMid.PositionVector, false, Matrix.Identity, refMid);
                AssertMatrixBitIdentical(refLeaf, chainLeafAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refLeaf, chainLeafAdapter.LocalWorld(renderer));

                // Cyclic pair: A->B breaks at B (falls back to worldB at 20), B->A breaks at A (falls back to worldA at 10)
                // A: (10 - 20) + 20 = 10; B: (20 - 10) + 10 = 20
                Matrix refCycleA = ReferenceUncachedDriven(cycleA, cycleB.PositionVector, false, Matrix.Identity, cycleAdapterB.World);
                Matrix refCycleB = ReferenceUncachedDriven(cycleB, cycleA.PositionVector, false, Matrix.Identity, cycleAdapterA.World);
                AssertMatrixBitIdentical(refCycleA, cycleAdapterA.LocalWorld(renderer));
                AssertMatrixBitIdentical(refCycleB, cycleAdapterB.LocalWorld(renderer));
                AssertMatrixBitIdentical(refCycleA, cycleAdapterA.LocalWorld(renderer));

                // Skybox with camera moving mid-frame
                var camPos1 = new Vector3(frame * 2f, 50f + frame, -frame * 1.5f);
                renderer.Camera.SetPosition(camPos1);
                Matrix refSkyBase = ReferenceUncachedOrbit(skyPlat, frameCounter);
                Matrix refSky1 = refSkyBase * Matrix.Translation(-skyPlat.PositionVector) * Matrix.Translation(camPos1.X, skyPlat.PositionY, camPos1.Z);
                AssertMatrixBitIdentical(refSky1, skyAdapter.LocalWorld(renderer));

                var camPos2 = new Vector3(frame * 2f + 100f, 99f, -frame * 1.5f - 40f);
                renderer.Camera.SetPosition(camPos2);
                Matrix refSky2 = refSkyBase * Matrix.Translation(-skyPlat.PositionVector) * Matrix.Translation(camPos2.X, skyPlat.PositionY, camPos2.Z);
                AssertMatrixBitIdentical(refSky2, skyAdapter.LocalWorld(renderer));

                // Pickup
                Matrix refPickup = EntityRenderAdapterHelpers.ComputePickupLocalWorld(
                    renderer.Assets.GetModelAdapter(pickModelId),
                    Matrix.RotationY((float)frameCounter * MathUtil.Pi / 60f),
                    pickup.ScaleVector,
                    pickup.YawRadians,
                    pickup.PitchRadians,
                    pickup.RollRadians,
                    pickup.PositionVector);
                AssertMatrixBitIdentical(refPickup, pickupAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refPickup, pickupAdapter.LocalWorld(renderer));

                // Villain
                Matrix refVil = Matrix.Scaling(vil.ScaleVector)
                    * Matrix.Translation(new Vector3(mvpt.PositionX, mvpt.PositionY, mvpt.PositionZ))
                    * Matrix.Translation(
                        (float)(mvpt.ZoneRadius * Math.Cos(frameCounter * Math.PI / 180f)),
                        0f,
                        (float)(mvpt.ZoneRadius * Math.Sin(frameCounter * Math.PI / 180f)));
                AssertMatrixBitIdentical(refVil, vilAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refVil, vilAdapter.LocalWorld(renderer));

                // EvilHopRingDynaRenderAdapter
                Matrix ringLocal = Matrix.Scaling(1f, 1f, 1f) * Matrix.RotationYawPitchRoll(0.2f, 0.1f, 0f);
                Matrix refRing = ringLocal
                    * Matrix.Translation(new Vector3(-3f, 5f, 10f) - mechPlat.PositionVector)
                    * refMechEval.PlatLocalRotation()
                    * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, refMech));
                AssertMatrixBitIdentical(refRing, ringAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refRing, ringAdapter.LocalWorld(renderer));
            }
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void CallCountInvariant_DriverEvaluatedOncePerFrameAcrossRepeatedQueriesAndChildren()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var renderer = CreateHeadlessRenderer();
            var context = new DictionaryArchiveContext();

            // 1. Counting IDriverEntityRenderAdapter stub driving C children across K repeated queries
            const uint stubDriverId = 0x94000100u;
            var stubDriverPlat = new AssetPLAT("STUB_DRIVER_PLAT", Vector3.Zero, AssetTemplate.Null) { assetID = stubDriverId };
            context.Add(stubDriverPlat);

            var countingStub = new CountingDriverStub(stubDriverId);
            renderer.Assets.AddRenderAdapter(countingStub);

            const int childCount = 12;
            var stubChildren = new List<EntityRenderAdapter>(childCount);
            for (int i = 0; i < childCount; i++)
            {
                var child = new AssetSIMP($"STUB_CHILD_{i}", new Vector3(i + 1f, 0f, 0f), AssetTemplate.Null)
                {
                    assetID = 0x94000101u + (uint)i,
                    Links = [CreateDrivenByLink(stubDriverId, useRotation: true)]
                };
                context.Add(child);
                var adapter = new EntityRenderAdapter(child, renderer.Assets, context);
                adapter.CalculateTransformation(renderer);
                stubChildren.Add(adapter);
            }

            // 2. Real MotionEntityRenderAdapter with CountingMotion driving C children
            const uint realDriverId = 0x94000200u;
            var countingMotion = new CountingMotion();
            var realDriverPlat = new AssetPLAT("REAL_DRIVER_PLAT", Vector3.Zero, AssetTemplate.Null)
            {
                assetID = realDriverId,
                PlatformType = PlatType.Mechanism,
                Motion = countingMotion
            };
            context.Add(realDriverPlat);
            var realDriverAdapter = new PlatEntityRenderAdapter(realDriverPlat, renderer.Assets, context);
            realDriverAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(realDriverAdapter);

            var realChildren = new List<EntityRenderAdapter>(childCount);
            for (int i = 0; i < childCount; i++)
            {
                var child = new AssetSIMP($"REAL_CHILD_{i}", new Vector3(i + 1f, 2f, 0f), AssetTemplate.Null)
                {
                    assetID = 0x94000201u + (uint)i,
                    Links = [CreateDrivenByLink(realDriverId, useRotation: true)]
                };
                context.Add(child);
                var adapter = new EntityRenderAdapter(child, renderer.Assets, context);
                adapter.CalculateTransformation(renderer);
                realChildren.Add(adapter);
            }

            EntityRenderAdapter.MovementPreview = true;

            const int frames = 10;
            const int queriesPerFrame = 5;
            for (int f = 0; f < frames; f++)
            {
                countingStub.Advance(Matrix.Translation(f * 2f, 0f, 0f), Matrix.RotationY(f * 0.1f));
                realDriverAdapter.UpdateMovementPreview(1.0);
                for (int i = 0; i < childCount; i++)
                {
                    stubChildren[i].UpdateMovementPreview(1.0);
                    realChildren[i].UpdateMovementPreview(1.0);
                }

                for (int q = 0; q < queriesPerFrame; q++)
                {
                    _ = realDriverAdapter.LocalWorld(renderer);
                    for (int i = 0; i < childCount; i++)
                    {
                        _ = stubChildren[i].LocalWorld(renderer);
                        _ = realChildren[i].LocalWorld(renderer);
                    }
                }
            }

            // Each stub child queries stubDriver once per frame (NOT queriesPerFrame times)
            Assert.Equal(frames * childCount, countingStub.LocalWorldCallCount);
            Assert.Equal(frames * childCount, countingStub.PlatLocalRotationCallCount);

            // Real motion driver computes PlatLocalTranslation and PlatLocalRotation ONCE per frame
            // across all C children and K repeated queries (NOT O(C) or O(C * K) times)
            Assert.Equal(frames, countingMotion.TranslationCallCount);
            Assert.Equal(frames, countingMotion.RotationCallCount);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void InvalidationChecks_UpdateResetCalculateOrbitParamsPickupModelAndSkyboxCamera()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var sceneState = new SceneStateService();
            var renderer = CreateHeadlessRenderer(sceneState: sceneState, cameraPosition: Vector3.Zero);
            var context = new DictionaryArchiveContext();

            // 1. Orbit parameter change invalidates both platform and driven child immediately
            var orbit = new Motion_Orbit(GameVersion.BFBB) { Width = 5f, Height = 3f, Period = 2f };
            var plat = new AssetPLAT("INV_ORBIT", Vector3.Zero, AssetTemplate.Null)
            {
                assetID = 0x94000301u,
                PlatformType = PlatType.Orbit,
                Motion = orbit
            };
            context.Add(plat);
            var platAdapter = new PlatEntityRenderAdapter(plat, renderer.Assets, context);
            platAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(platAdapter);

            var child = new AssetSIMP("INV_CHILD", new Vector3(1f, 0f, 0f), AssetTemplate.Null)
            {
                assetID = 0x94000302u,
                Links = [CreateDrivenByLink(plat.assetID, useRotation: false)]
            };
            context.Add(child);
            var childAdapter = new EntityRenderAdapter(child, renderer.Assets, context);
            childAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(childAdapter);

            // 3-deep grandchild to verify independent root advancement invalidates transitive children
            var grandChild = new AssetSIMP("INV_GRANDCHILD", new Vector3(2f, 0f, 0f), AssetTemplate.Null)
            {
                assetID = 0x94000303u,
                Links = [CreateDrivenByLink(child.assetID, useRotation: false)]
            };
            context.Add(grandChild);
            var grandChildAdapter = new EntityRenderAdapter(grandChild, renderer.Assets, context);
            grandChildAdapter.CalculateTransformation(renderer);

            EntityRenderAdapter.MovementPreview = true;
            platAdapter.UpdateMovementPreview(15.0);
            childAdapter.UpdateMovementPreview(15.0);
            grandChildAdapter.UpdateMovementPreview(15.0);

            Matrix platBefore = platAdapter.LocalWorld(renderer);
            Matrix childBefore = childAdapter.LocalWorld(renderer);
            Matrix grandChildBefore = grandChildAdapter.LocalWorld(renderer);

            // Direct Motion_Orbit parameter edit without calling Update/Reset/CalculateTransformation
            orbit.Width = 20f;
            Matrix platAfterEdit = platAdapter.LocalWorld(renderer);
            Matrix childAfterEdit = childAdapter.LocalWorld(renderer);
            Matrix grandChildAfterEdit = grandChildAdapter.LocalWorld(renderer);
            Assert.NotEqual(platBefore, platAfterEdit);
            Assert.NotEqual(childBefore, childAfterEdit);
            Assert.NotEqual(grandChildBefore, grandChildAfterEdit);

            // Independent driver UpdateMovementPreview invalidates transitive children
            platAdapter.UpdateMovementPreview(10.0);
            Assert.NotEqual(grandChildAfterEdit, grandChildAdapter.LocalWorld(renderer));

            // ResetMovementPreview invalidates cached LocalWorld
            Matrix beforeReset = platAdapter.LocalWorld(renderer);
            platAdapter.ResetMovementPreview();
            Assert.NotEqual(beforeReset, platAdapter.LocalWorld(renderer));

            // CalculateTransformation invalidates cached LocalWorld and updates ScaleRotationCache
            platAdapter.UpdateMovementPreview(20.0);
            Matrix beforeCalc = platAdapter.LocalWorld(renderer);
            plat.ScaleX = 3f;
            platAdapter.CalculateTransformation(renderer);
            platAdapter.UpdateMovementPreview(20.0);
            Assert.NotEqual(beforeCalc, platAdapter.LocalWorld(renderer));

            // 2. Pickup ResolveRenderModelId change invalidates cached LocalWorld immediately
            const uint modelA = 0x94000310u;
            const uint modelB = 0x94000311u;
            const uint pickHash = 0x94000312u;
            renderer.Assets.AddModelAdapter(new StubModelAdapter(modelA, Matrix.Translation(5f, 0f, 0f)));
            renderer.Assets.AddModelAdapter(new StubModelAdapter(modelB, Matrix.Translation(50f, 0f, 0f)));
            sceneState.SetPickEntry(pickHash, modelA);

            var pkup = new AssetPKUP("INV_PKUP", GameVersion.BFBB, Vector3.Zero, AssetTemplate.Shiny_Red)
            {
                assetID = 0x94000313u,
                PositionY = 0f,
                PickReferenceID = pickHash
            };
            var pkupAdapter = new PickupEntityRenderAdapter(pkup, renderer.Assets, context);
            pkupAdapter.CalculateTransformation(renderer);
            pkupAdapter.UpdateMovementPreview(5.0);

            Matrix pkupBefore = pkupAdapter.LocalWorld(renderer);
            sceneState.SetPickEntry(pickHash, modelB);
            Matrix pkupAfter = pkupAdapter.LocalWorld(renderer);
            Assert.NotEqual(pkupBefore, pkupAfter);
            Matrix expectedPkupAfter = EntityRenderAdapterHelpers.ComputePickupLocalWorld(
                renderer.Assets.GetModelAdapter(modelB),
                pkupAdapter.PlatLocalRotation(),
                pkup.ScaleVector,
                pkup.YawRadians,
                pkup.PitchRadians,
                pkup.RollRadians,
                pkup.PositionVector);
            AssertMatrixBitIdentical(expectedPkupAfter, pkupAfter);

            // 3. Skybox camera movement invalidates immediately without UpdateMovementPreview
            var sky = new AssetPLAT("INV_SKY", new Vector3(0f, 7f, 0f), AssetTemplate.Null)
            {
                assetID = 0x94000320u,
                Links =
                [
                    new LegacyLink(GameVersion.BFBB)
                    {
                        EventSendBFBB = BFBBEvent.SetSkyDome,
                        TargetAsset = 0x94000320u,
                        FloatParameter2 = 1f
                    }
                ]
            };
            var skyAdapter = new PlatEntityRenderAdapter(sky, renderer.Assets, context);
            skyAdapter.CalculateTransformation(renderer);
            renderer.Camera.SetPosition(new Vector3(10f, 20f, 30f));
            Matrix sky1 = skyAdapter.LocalWorld(renderer);
            renderer.Camera.SetPosition(new Vector3(-40f, 50f, 60f));
            Matrix sky2 = skyAdapter.LocalWorld(renderer);
            Assert.Equal(new Vector3(10f, 20f, 30f), sky1.TranslationVector);
            Assert.Equal(new Vector3(-40f, 50f, 60f), sky2.TranslationVector);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void ZeroAllocationInvariant_WarmAdaptersAllocateZeroBytesOnLocalWorld()
    {
        bool previousPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            var renderer = CreateHeadlessRenderer();
            var context = new DictionaryArchiveContext();

            var plat = new AssetPLAT("ALLOC_PLAT", new Vector3(5f, 0f, 0f), AssetTemplate.Null)
            {
                assetID = 0x94000401u,
                PlatformType = PlatType.Orbit,
                Motion = new Motion_Orbit(GameVersion.BFBB) { Width = 6f, Height = 4f, Period = 2f }
            };
            context.Add(plat);
            var platAdapter = new PlatEntityRenderAdapter(plat, renderer.Assets, context);
            platAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(platAdapter);

            var child = new AssetSIMP("ALLOC_CHILD", new Vector3(7f, 1f, 0f), AssetTemplate.Null)
            {
                assetID = 0x94000402u,
                Links = [CreateDrivenByLink(plat.assetID, useRotation: true)]
            };
            context.Add(child);
            var childAdapter = new EntityRenderAdapter(child, renderer.Assets, context);
            childAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(childAdapter);

            var evilPlat = new PlatformAsset
            {
                Id = new AssetId(0x94000403u),
                Name = "ALLOC_EVIL_PLAT",
                Position = new System.Numerics.Vector3(10f, 0f, 0f),
                Scale = System.Numerics.Vector3.One,
                Motion = new EntityMotion.Orbit { Width = 5f, Height = 3f, Period = 2f }
            };
            var evilPlatHost = AssetHost.FromEvilHop(evilPlat, GameVersion.BFBB, Platform.GameCube);
            context.Add(evilPlatHost);
            var evilPlatAdapter = new EvilHopPlatEntityRenderAdapter(evilPlatHost, evilPlat, renderer.Assets, context);
            evilPlatAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(evilPlatAdapter);

            var evilChild = new SimpleObjectAsset
            {
                Id = new AssetId(0x94000404u),
                Name = "ALLOC_EVIL_CHILD",
                Position = new System.Numerics.Vector3(12f, 1f, 0f),
                Scale = System.Numerics.Vector3.One
            };
            evilChild.Links.Add(CreateEvilHopDrivenByLink(evilPlat.Id.Value, useRotation: true));
            var evilChildHost = AssetHost.FromEvilHop(evilChild, GameVersion.BFBB, Platform.GameCube);
            context.Add(evilChildHost);
            var evilChildAdapter = new EvilHopEntityRenderAdapter(evilChildHost, evilChild, renderer.Assets, context);
            evilChildAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(evilChildAdapter);

            var ring = new RingDynamicAsset { Id = new AssetId(0x94000405u), Name = "ALLOC_RING" };
            ring.Physical.Location = new System.Numerics.Vector3(11f, 2f, 0f);
            ring.Physical.Scale = System.Numerics.Vector3.One;
            ring.Physical.DrivenById = new AssetId(evilPlat.Id.Value);
            var ringAdapter = new EvilHopRingDynaRenderAdapter(
                AssetHost.FromEvilHop(ring, GameVersion.Incredibles, Platform.GameCube),
                ring,
                context);
            ringAdapter.CalculateTransformation(renderer);

            EntityRenderAdapter.MovementPreview = true;

            // Warm up JIT and caches
            for (int w = 0; w < 3; w++)
            {
                platAdapter.UpdateMovementPreview(1.0);
                childAdapter.UpdateMovementPreview(1.0);
                evilPlatAdapter.UpdateMovementPreview(1.0);
                evilChildAdapter.UpdateMovementPreview(1.0);
                ringAdapter.UpdateMovementPreview(1.0);
                _ = platAdapter.LocalWorld(renderer);
                _ = childAdapter.LocalWorld(renderer);
                _ = evilPlatAdapter.LocalWorld(renderer);
                _ = evilChildAdapter.LocalWorld(renderer);
                _ = ringAdapter.LocalWorld(renderer);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int f = 0; f < 50; f++)
            {
                platAdapter.UpdateMovementPreview(1.0);
                childAdapter.UpdateMovementPreview(1.0);
                evilPlatAdapter.UpdateMovementPreview(1.0);
                evilChildAdapter.UpdateMovementPreview(1.0);
                ringAdapter.UpdateMovementPreview(1.0);

                for (int q = 0; q < 4; q++)
                {
                    _ = platAdapter.LocalWorld(renderer);
                    _ = childAdapter.LocalWorld(renderer);
                    _ = evilPlatAdapter.LocalWorld(renderer);
                    _ = evilChildAdapter.LocalWorld(renderer);
                    _ = ringAdapter.LocalWorld(renderer);
                }
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(0L, allocated);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = previousPreview;
        }
    }
}
