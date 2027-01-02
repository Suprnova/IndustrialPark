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
using IndustrialPark.Rendering;
using NumVector3 = System.Numerics.Vector3;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest.Rendering;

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

    private static EvilHop.Assets.Link CreateEvilHopSkyDomeLink(uint targetId, bool trackY) =>
        new()
        {
            DestinationEvent = (short)BFBBEvent.SetSkyDome,
            DestinationAssetId = new AssetId(targetId),
            Params = ImmutableArray.Create<Parameter>(
                new FloatParameter(0f),
                new FloatParameter(trackY ? 1f : 0f),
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

    private static Vector3 ToSharp(NumVector3 v) => new(v.X, v.Y, v.Z);

    private static Matrix ReferenceUncachedOrbit(PlatformAsset plat, double frameCounter)
    {
        var orbit = (EntityMotion.Orbit)plat.Motion;
        double periodFrames = orbit.Period * 60.0;
        double param = MathUtil.Pi + frameCounter * MathUtil.TwoPi / periodFrames;
        float x = orbit.Width + orbit.Width * (float)Math.Cos(param);
        float z = orbit.Height * (float)Math.Sin(param);
        Matrix platLocalTrans = Matrix.Translation(x, 0f, z);
        return Matrix.Scaling(ToSharp(plat.Scale))
            * Matrix.Identity * platLocalTrans
            * Matrix.RotationYawPitchRoll(plat.Angle.X, plat.Angle.Y, plat.Angle.Z)
            * Matrix.Translation(ToSharp(plat.Position));
    }

    private static Matrix ReferenceUncachedMotion(PlatformAsset entity, IMotionModeEvaluator evaluator)
    {
        return Matrix.Scaling(ToSharp(entity.Scale))
            * evaluator.PlatLocalRotation() * evaluator.PlatLocalTranslation()
            * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
            * Matrix.Translation(ToSharp(entity.Position));
    }

    private static Matrix ReferenceUncachedDriven(
        EntityAsset child,
        Vector3 driverRestPos,
        bool useRotation,
        Matrix driverRotation,
        Matrix driverWorld)
    {
        Matrix localTransform = Matrix.Scaling(ToSharp(child.Scale))
            * Matrix.RotationYawPitchRoll(child.Angle.X, child.Angle.Y, child.Angle.Z);
        return localTransform
            * Matrix.Translation(ToSharp(child.Position) - driverRestPos)
            * (useRotation ? driverRotation : Matrix.Identity)
            * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverWorld));
    }

    [Fact]
    public void BitIdenticalParity_Across120Frames_AllMotionDriverSkyboxPickupVillainAndRingTopologies()
    {
        bool previousPreview = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            var sceneState = new SceneStateService();
            var renderer = CreateHeadlessRenderer(sceneState: sceneState, cameraPosition: new Vector3(1f, 2f, 3f));
            var context = new DictionaryArchiveContext();

            // 1. Orbit platform + reference
            var orbitPlat = new PlatformAsset
            {
                Id = new AssetId(0x94000001u),
                Name = "ORBIT_PLAT",
                Position = new NumVector3(10f, 2f, -4f),
                Scale = new NumVector3(1.5f, 0.8f, 1.2f),
                Angle = new NumVector3(MathUtil.DegreesToRadians(25f), MathUtil.DegreesToRadians(10f), MathUtil.DegreesToRadians(-5f)),
                Motion = new EntityMotion.Orbit { Width = 7f, Height = 4f, Period = 2.5f }
            };
            orbitPlat.Physical.PlatformType = PlatformType.Orbit;
            var orbitHost = AssetHost.FromEvilHop(orbitPlat, GameVersion.BFBB, Platform.GameCube);
            context.Add(orbitHost);
            var orbitAdapter = new EvilHopPlatEntityRenderAdapter(orbitHost, orbitPlat, renderer.Assets, context);
            orbitAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(orbitAdapter);

            // 2. Mechanism platform + independent reference evaluator
            var mechPlat = new PlatformAsset
            {
                Id = new AssetId(0x94000002u),
                Name = "MECH_PLAT",
                Position = new NumVector3(-5f, 3f, 8f),
                Scale = NumVector3.One,
                Angle = new NumVector3(MathUtil.DegreesToRadians(15f), 0f, 0f),
                Motion = new EntityMotion.Mechanism
                {
                    Movement = EntityMotion.Mechanism.Sequence.SlideAndRotate,
                    Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
                    SlideAxis = EntityMotion.Mechanism.Axis.X,
                    SlideDistance = 6f,
                    SlideTime = 1.5f,
                    SlideAccelTime = 0.2f,
                    SlideDecelTime = 0.2f,
                    RotateAxis = EntityMotion.Mechanism.Axis.Y,
                    RotateDistance = 90f,
                    RotateTime = 1.5f,
                    RotateAccelTime = 0.2f,
                    RotateDecelTime = 0.2f,
                    ReturnDelay = 0.1f,
                    PostReturnDelay = 0.1f
                }
            };
            mechPlat.Physical.PlatformType = PlatformType.Mechanism;
            var mechHost = AssetHost.FromEvilHop(mechPlat, GameVersion.BFBB, Platform.GameCube);
            context.Add(mechHost);
            var mechAdapter = new EvilHopPlatEntityRenderAdapter(mechHost, mechPlat, renderer.Assets, context);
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
            var pendPlat = new PlatformAsset
            {
                Id = new AssetId(0x94000003u),
                Name = "PEND_PLAT",
                Position = new NumVector3(0f, 12f, 2f),
                Scale = new NumVector3(1.1f, 1.1f, 1.1f),
                Angle = new NumVector3(MathUtil.DegreesToRadians(30f), MathUtil.DegreesToRadians(5f), MathUtil.DegreesToRadians(10f)),
                Motion = new EntityMotion.Pendulum { Length = 5f, Range = MathUtil.DegreesToRadians(45f), Period = 2f }
            };
            pendPlat.Physical.PlatformType = PlatformType.Pendulum;
            var pendHost = AssetHost.FromEvilHop(pendPlat, GameVersion.BFBB, Platform.GameCube);
            context.Add(pendHost);
            var pendAdapter = new EvilHopPlatEntityRenderAdapter(pendHost, pendPlat, renderer.Assets, context);
            pendAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(pendAdapter);

            var refPendEval = new PendulumMotionEvaluator();
            refPendEval.Configure(5f, MathUtil.DegreesToRadians(45f), 2f);
            refPendEval.Reset();

            // 4. Single-driver child (driven by mechPlat)
            var singleChild = new SimpleObjectAsset
            {
                Id = new AssetId(0x94000004u),
                Name = "SINGLE_CHILD",
                Position = new NumVector3(-2f, 4f, 9f),
                Scale = new NumVector3(1.2f, 0.9f, 1.3f),
                Angle = new NumVector3(MathUtil.DegreesToRadians(12f), MathUtil.DegreesToRadians(4f), MathUtil.DegreesToRadians(8f))
            };
            singleChild.Links.Add(CreateEvilHopDrivenByLink(mechPlat.Id.Value, useRotation: true));
            var singleChildHost = AssetHost.FromEvilHop(singleChild, GameVersion.BFBB, Platform.GameCube);
            context.Add(singleChildHost);
            var singleChildAdapter = new EvilHopEntityRenderAdapter(singleChildHost, singleChild, renderer.Assets, context);
            singleChildAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(singleChildAdapter);

            // 5. 3-deep chained driver: chainLeaf -> chainMid -> pendPlat
            var chainMid = new SimpleObjectAsset
            {
                Id = new AssetId(0x94000005u),
                Name = "CHAIN_MID",
                Position = new NumVector3(2f, 12f, 4f),
                Scale = NumVector3.One,
                Angle = new NumVector3(MathUtil.DegreesToRadians(5f), 0f, 0f)
            };
            chainMid.Links.Add(CreateEvilHopDrivenByLink(pendPlat.Id.Value, useRotation: true));
            var chainMidHost = AssetHost.FromEvilHop(chainMid, GameVersion.BFBB, Platform.GameCube);
            context.Add(chainMidHost);
            var chainMidAdapter = new EvilHopEntityRenderAdapter(chainMidHost, chainMid, renderer.Assets, context);
            chainMidAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(chainMidAdapter);

            var chainLeaf = new SimpleObjectAsset
            {
                Id = new AssetId(0x94000006u),
                Name = "CHAIN_LEAF",
                Position = new NumVector3(4f, 13f, 5f),
                Scale = new NumVector3(0.8f, 1.2f, 0.7f),
                Angle = new NumVector3(MathUtil.DegreesToRadians(20f), MathUtil.DegreesToRadians(3f), MathUtil.DegreesToRadians(6f))
            };
            chainLeaf.Links.Add(CreateEvilHopDrivenByLink(chainMid.Id.Value, useRotation: false));
            var chainLeafHost = AssetHost.FromEvilHop(chainLeaf, GameVersion.BFBB, Platform.GameCube);
            context.Add(chainLeafHost);
            var chainLeafAdapter = new EvilHopEntityRenderAdapter(chainLeafHost, chainLeaf, renderer.Assets, context);
            chainLeafAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(chainLeafAdapter);

            // 6. Cyclic-driver pair: cycleA <-> cycleB
            var cycleA = new SimpleObjectAsset
            {
                Id = new AssetId(0x94000007u),
                Name = "CYCLE_A",
                Position = new NumVector3(10f, 0f, 0f),
                Scale = NumVector3.One
            };
            cycleA.Links.Add(CreateEvilHopDrivenByLink(0x94000008u, useRotation: false));
            var cycleB = new SimpleObjectAsset
            {
                Id = new AssetId(0x94000008u),
                Name = "CYCLE_B",
                Position = new NumVector3(20f, 0f, 0f),
                Scale = NumVector3.One
            };
            cycleB.Links.Add(CreateEvilHopDrivenByLink(0x94000007u, useRotation: false));
            var cycleHostA = AssetHost.FromEvilHop(cycleA, GameVersion.BFBB, Platform.GameCube);
            var cycleHostB = AssetHost.FromEvilHop(cycleB, GameVersion.BFBB, Platform.GameCube);
            context.Add(cycleHostA);
            context.Add(cycleHostB);
            var cycleAdapterA = new EvilHopEntityRenderAdapter(cycleHostA, cycleA, renderer.Assets, context);
            var cycleAdapterB = new EvilHopEntityRenderAdapter(cycleHostB, cycleB, renderer.Assets, context);
            cycleAdapterA.CalculateTransformation(renderer);
            cycleAdapterB.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(cycleAdapterA);
            renderer.Assets.AddRenderAdapter(cycleAdapterB);

            // 7. Skybox platform (SetSkyDome with FloatParameter2 = 0 -> Y locked to plat.Position.Y)
            var skyPlat = new PlatformAsset
            {
                Id = new AssetId(0x94000009u),
                Name = "SKY_PLAT",
                Position = new NumVector3(0f, 5f, 0f),
                Scale = NumVector3.One,
                Motion = new EntityMotion.Orbit { Width = 2f, Height = 1f, Period = 4f }
            };
            skyPlat.Physical.PlatformType = PlatformType.Orbit;
            skyPlat.Links.Add(CreateEvilHopSkyDomeLink(0x94000009u, trackY: false));
            var skyHost = AssetHost.FromEvilHop(skyPlat, GameVersion.BFBB, Platform.GameCube);
            context.Add(skyHost);
            var skyAdapter = new EvilHopPlatEntityRenderAdapter(skyHost, skyPlat, renderer.Assets, context);
            skyAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(skyAdapter);

            // 8. Pickup (undriven with PICK model transform)
            const uint pickModelId = 0x94000090u;
            const uint pickupHash = 0x94000091u;
            Matrix pickModelTransform = Matrix.Scaling(1.5f, 1.5f, 1.5f) * Matrix.Translation(0f, 0.5f, 0f);
            renderer.Assets.AddModelAdapter(new StubModelAdapter(pickModelId, pickModelTransform));
            sceneState.SetPickEntry(pickupHash, pickModelId);

            var pickup = new PickupAsset
            {
                Id = new AssetId(0x9400000Au),
                Name = "PKUP_PARITY",
                Position = new NumVector3(3f, 2f, 1f),
                Scale = NumVector3.One,
                PickupHash = pickupHash
            };
            var pickupHost = AssetHost.FromEvilHop(pickup, GameVersion.BFBB, Platform.GameCube);
            var pickupAdapter = new EvilHopPickupEntityRenderAdapter(pickupHost, pickup, renderer.Assets, context);
            pickupAdapter.CalculateTransformation(renderer);

            // 9. Villain with MovePoint
            var mvpt = new MovePointAsset
            {
                Id = new AssetId(0x9400000Bu),
                Name = "VIL_MVPT",
                Position = new NumVector3(15f, 4f, -6f),
                ZoneRadius = 3.5f
            };
            context.Add(AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube));
            var vil = new VillainAsset
            {
                Id = new AssetId(0x9400000Cu),
                Name = "VIL_PARITY",
                Position = new NumVector3(15f, 4f, -6f),
                Scale = new NumVector3(1.2f, 1.2f, 1.2f),
                MovePointId = new AssetId(mvpt.Id.Value)
            };
            var vilHost = AssetHost.FromEvilHop(vil, GameVersion.BFBB, Platform.GameCube);
            var vilAdapter = new EvilHopVillainEntityRenderAdapter(vilHost, vil, renderer.Assets, context);
            vilAdapter.CalculateTransformation(renderer);

            // 10. EvilHopRingDynaRenderAdapter driven by mechPlat
            var ring = new RingDynamicAsset { Id = new AssetId(0x9400000Du), Name = "RING_PARITY" };
            ring.Physical.Location = new NumVector3(-3f, 5f, 10f);
            ring.Physical.Scale = NumVector3.One;
            ring.Physical.Direction = new NumVector3(0.2f, 0.1f, 0f);
            ring.Physical.DrivenById = new AssetId(mechPlat.Id.Value);
            var ringAdapter = new EvilHopRingDynaRenderAdapter(
                AssetHost.FromEvilHop(ring, GameVersion.Incredibles, Platform.GameCube),
                ring,
                context);
            ringAdapter.CalculateTransformation(renderer);

            EntityRenderAdapterHelpers.MovementPreview = true;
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
                    singleChild, ToSharp(mechPlat.Position), true, refMechEval.PlatLocalRotation(), refMech);
                AssertMatrixBitIdentical(refSingle, singleChildAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refSingle, singleChildAdapter.LocalWorld(renderer));

                Matrix refMid = ReferenceUncachedDriven(
                    chainMid, ToSharp(pendPlat.Position), true, refPendEval.PlatLocalRotation(), refPend);
                Matrix refLeaf = ReferenceUncachedDriven(
                    chainLeaf, ToSharp(chainMid.Position), false, Matrix.Identity, refMid);
                AssertMatrixBitIdentical(refLeaf, chainLeafAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refLeaf, chainLeafAdapter.LocalWorld(renderer));

                // Cyclic pair: A->B breaks at B (falls back to worldB at 20), B->A breaks at A (falls back to worldA at 10)
                Matrix refCycleA = ReferenceUncachedDriven(cycleA, ToSharp(cycleB.Position), false, Matrix.Identity, cycleAdapterB.World);
                Matrix refCycleB = ReferenceUncachedDriven(cycleB, ToSharp(cycleA.Position), false, Matrix.Identity, cycleAdapterA.World);
                AssertMatrixBitIdentical(refCycleA, cycleAdapterA.LocalWorld(renderer));
                AssertMatrixBitIdentical(refCycleB, cycleAdapterB.LocalWorld(renderer));
                AssertMatrixBitIdentical(refCycleA, cycleAdapterA.LocalWorld(renderer));

                // Skybox with camera moving mid-frame
                var camPos1 = new Vector3(frame * 2f, 50f + frame, -frame * 1.5f);
                renderer.Camera.SetPosition(camPos1);
                Matrix refSkyBase = ReferenceUncachedOrbit(skyPlat, frameCounter);
                Matrix refSky1 = refSkyBase * Matrix.Translation(-ToSharp(skyPlat.Position)) * Matrix.Translation(camPos1.X, skyPlat.Position.Y, camPos1.Z);
                AssertMatrixBitIdentical(refSky1, skyAdapter.LocalWorld(renderer));

                var camPos2 = new Vector3(frame * 2f + 100f, 99f, -frame * 1.5f - 40f);
                renderer.Camera.SetPosition(camPos2);
                Matrix refSky2 = refSkyBase * Matrix.Translation(-ToSharp(skyPlat.Position)) * Matrix.Translation(camPos2.X, skyPlat.Position.Y, camPos2.Z);
                AssertMatrixBitIdentical(refSky2, skyAdapter.LocalWorld(renderer));

                // Pickup
                Matrix refPickup = EntityRenderAdapterHelpers.ComputePickupLocalWorld(
                    renderer.Assets.GetModelAdapter(pickModelId),
                    Matrix.RotationY((float)frameCounter * MathUtil.Pi / 60f),
                    ToSharp(pickup.Scale),
                    pickup.Angle.X,
                    pickup.Angle.Y,
                    pickup.Angle.Z,
                    ToSharp(pickup.Position));
                AssertMatrixBitIdentical(refPickup, pickupAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refPickup, pickupAdapter.LocalWorld(renderer));

                // Villain
                Matrix refVil = Matrix.Scaling(ToSharp(vil.Scale))
                    * Matrix.Translation(ToSharp(mvpt.Position))
                    * Matrix.Translation(
                        (float)(mvpt.ZoneRadius * Math.Cos(frameCounter * Math.PI / 180f)),
                        0f,
                        (float)(mvpt.ZoneRadius * Math.Sin(frameCounter * Math.PI / 180f)));
                AssertMatrixBitIdentical(refVil, vilAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refVil, vilAdapter.LocalWorld(renderer));

                // EvilHopRingDynaRenderAdapter
                Matrix ringLocal = Matrix.Scaling(1f, 1f, 1f) * Matrix.RotationYawPitchRoll(0.2f, 0.1f, 0f);
                Matrix refRing = ringLocal
                    * Matrix.Translation(new Vector3(-3f, 5f, 10f) - ToSharp(mechPlat.Position))
                    * refMechEval.PlatLocalRotation()
                    * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, refMech));
                AssertMatrixBitIdentical(refRing, ringAdapter.LocalWorld(renderer));
                AssertMatrixBitIdentical(refRing, ringAdapter.LocalWorld(renderer));
            }
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void CallCountInvariant_DriverEvaluatedOncePerFrameAcrossRepeatedQueriesAndChildren()
    {
        bool previousPreview = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            var renderer = CreateHeadlessRenderer();
            var context = new DictionaryArchiveContext();

            // Counting IDriverEntityRenderAdapter stub driving C children across K repeated queries
            const uint stubDriverId = 0x94000100u;
            var stubDriverPlat = new PlatformAsset { Id = new AssetId(stubDriverId), Name = "STUB_DRIVER_PLAT" };
            context.Add(AssetHost.FromEvilHop(stubDriverPlat, GameVersion.BFBB, Platform.GameCube));

            var countingStub = new CountingDriverStub(stubDriverId);
            renderer.Assets.AddRenderAdapter(countingStub);

            const int childCount = 12;
            var stubChildren = new List<EvilHopEntityRenderAdapter>(childCount);
            for (int i = 0; i < childCount; i++)
            {
                var child = new SimpleObjectAsset
                {
                    Id = new AssetId(0x94000101u + (uint)i),
                    Name = $"STUB_CHILD_{i}",
                    Position = new NumVector3(i + 1f, 0f, 0f),
                    Scale = NumVector3.One
                };
                child.Links.Add(CreateEvilHopDrivenByLink(stubDriverId, useRotation: true));
                var childHost = AssetHost.FromEvilHop(child, GameVersion.BFBB, Platform.GameCube);
                context.Add(childHost);
                var adapter = new EvilHopEntityRenderAdapter(childHost, child, renderer.Assets, context);
                adapter.CalculateTransformation(renderer);
                stubChildren.Add(adapter);
            }

            EntityRenderAdapterHelpers.MovementPreview = true;

            const int frames = 10;
            const int queriesPerFrame = 5;
            for (int f = 0; f < frames; f++)
            {
                countingStub.Advance(Matrix.Translation(f * 2f, 0f, 0f), Matrix.RotationY(f * 0.1f));
                for (int i = 0; i < childCount; i++)
                    stubChildren[i].UpdateMovementPreview(1.0);

                for (int q = 0; q < queriesPerFrame; q++)
                {
                    for (int i = 0; i < childCount; i++)
                        _ = stubChildren[i].LocalWorld(renderer);
                }
            }

            // Each stub child queries stubDriver once per frame (NOT queriesPerFrame times)
            Assert.Equal(frames * childCount, countingStub.LocalWorldCallCount);
            Assert.Equal(frames * childCount, countingStub.PlatLocalRotationCallCount);
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previousPreview;
        }
    }

    [Fact]
    public void InvalidationChecks_UpdateResetCalculateOrbitParamsPickupModelAndSkyboxCamera()
    {
        bool previousPreview = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            var sceneState = new SceneStateService();
            var renderer = CreateHeadlessRenderer(sceneState: sceneState, cameraPosition: Vector3.Zero);
            var context = new DictionaryArchiveContext();

            // 1. Orbit parameter change invalidates both platform and driven child immediately
            var orbit = new EntityMotion.Orbit { Width = 5f, Height = 3f, Period = 2f };
            var plat = new PlatformAsset
            {
                Id = new AssetId(0x94000301u),
                Name = "INV_ORBIT",
                Position = NumVector3.Zero,
                Scale = NumVector3.One,
                Motion = orbit
            };
            plat.Physical.PlatformType = PlatformType.Orbit;
            var platHost = AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);
            context.Add(platHost);
            var platAdapter = new EvilHopPlatEntityRenderAdapter(platHost, plat, renderer.Assets, context);
            platAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(platAdapter);

            var child = new SimpleObjectAsset
            {
                Id = new AssetId(0x94000302u),
                Name = "INV_CHILD",
                Position = new NumVector3(1f, 0f, 0f),
                Scale = NumVector3.One
            };
            child.Links.Add(CreateEvilHopDrivenByLink(plat.Id.Value, useRotation: false));
            var childHost = AssetHost.FromEvilHop(child, GameVersion.BFBB, Platform.GameCube);
            context.Add(childHost);
            var childAdapter = new EvilHopEntityRenderAdapter(childHost, child, renderer.Assets, context);
            childAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(childAdapter);

            // 3-deep grandchild to verify independent root advancement invalidates transitive children
            var grandChild = new SimpleObjectAsset
            {
                Id = new AssetId(0x94000303u),
                Name = "INV_GRANDCHILD",
                Position = new NumVector3(2f, 0f, 0f),
                Scale = NumVector3.One
            };
            grandChild.Links.Add(CreateEvilHopDrivenByLink(child.Id.Value, useRotation: false));
            var grandChildHost = AssetHost.FromEvilHop(grandChild, GameVersion.BFBB, Platform.GameCube);
            context.Add(grandChildHost);
            var grandChildAdapter = new EvilHopEntityRenderAdapter(grandChildHost, grandChild, renderer.Assets, context);
            grandChildAdapter.CalculateTransformation(renderer);

            EntityRenderAdapterHelpers.MovementPreview = true;
            platAdapter.UpdateMovementPreview(15.0);
            childAdapter.UpdateMovementPreview(15.0);
            grandChildAdapter.UpdateMovementPreview(15.0);

            Matrix platBefore = platAdapter.LocalWorld(renderer);
            Matrix childBefore = childAdapter.LocalWorld(renderer);
            Matrix grandChildBefore = grandChildAdapter.LocalWorld(renderer);

            // Direct Orbit parameter edit without calling Update/Reset/CalculateTransformation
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
            plat.Scale = new NumVector3(3f, 1f, 1f);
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

            var pkup = new PickupAsset
            {
                Id = new AssetId(0x94000313u),
                Name = "INV_PKUP",
                Position = NumVector3.Zero,
                Scale = NumVector3.One,
                PickupHash = pickHash
            };
            var pkupHost = AssetHost.FromEvilHop(pkup, GameVersion.BFBB, Platform.GameCube);
            var pkupAdapter = new EvilHopPickupEntityRenderAdapter(pkupHost, pkup, renderer.Assets, context);
            pkupAdapter.CalculateTransformation(renderer);
            pkupAdapter.UpdateMovementPreview(5.0);

            Matrix pkupBefore = pkupAdapter.LocalWorld(renderer);
            sceneState.SetPickEntry(pickHash, modelB);
            Matrix pkupAfter = pkupAdapter.LocalWorld(renderer);
            Assert.NotEqual(pkupBefore, pkupAfter);
            Matrix expectedPkupAfter = EntityRenderAdapterHelpers.ComputePickupLocalWorld(
                renderer.Assets.GetModelAdapter(modelB),
                pkupAdapter.PlatLocalRotation(),
                ToSharp(pkup.Scale),
                pkup.Angle.X,
                pkup.Angle.Y,
                pkup.Angle.Z,
                ToSharp(pkup.Position));
            AssertMatrixBitIdentical(expectedPkupAfter, pkupAfter);

            // 3. Skybox camera movement invalidates immediately without UpdateMovementPreview
            var sky = new PlatformAsset
            {
                Id = new AssetId(0x94000320u),
                Name = "INV_SKY",
                Position = new NumVector3(0f, 7f, 0f),
                Scale = NumVector3.One
            };
            sky.Links.Add(CreateEvilHopSkyDomeLink(0x94000320u, trackY: true));
            var skyHost = AssetHost.FromEvilHop(sky, GameVersion.BFBB, Platform.GameCube);
            var skyAdapter = new EvilHopPlatEntityRenderAdapter(skyHost, sky, renderer.Assets, context);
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
            EntityRenderAdapterHelpers.MovementPreview = previousPreview;
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ZeroAllocationInvariant_WarmAdaptersAllocateZeroBytesOnLocalWorld()
    {
        bool previousPreview = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            var renderer = CreateHeadlessRenderer();
            var context = new DictionaryArchiveContext();

            var evilPlat = new PlatformAsset
            {
                Id = new AssetId(0x94000403u),
                Name = "ALLOC_EVIL_PLAT",
                Position = new NumVector3(10f, 0f, 0f),
                Scale = NumVector3.One,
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
                Position = new NumVector3(12f, 1f, 0f),
                Scale = NumVector3.One
            };
            evilChild.Links.Add(CreateEvilHopDrivenByLink(evilPlat.Id.Value, useRotation: true));
            var evilChildHost = AssetHost.FromEvilHop(evilChild, GameVersion.BFBB, Platform.GameCube);
            context.Add(evilChildHost);
            var evilChildAdapter = new EvilHopEntityRenderAdapter(evilChildHost, evilChild, renderer.Assets, context);
            evilChildAdapter.CalculateTransformation(renderer);
            renderer.Assets.AddRenderAdapter(evilChildAdapter);

            var ring = new RingDynamicAsset { Id = new AssetId(0x94000405u), Name = "ALLOC_RING" };
            ring.Physical.Location = new NumVector3(11f, 2f, 0f);
            ring.Physical.Scale = NumVector3.One;
            ring.Physical.DrivenById = new AssetId(evilPlat.Id.Value);
            var ringAdapter = new EvilHopRingDynaRenderAdapter(
                AssetHost.FromEvilHop(ring, GameVersion.Incredibles, Platform.GameCube),
                ring,
                context);
            ringAdapter.CalculateTransformation(renderer);

            EntityRenderAdapterHelpers.MovementPreview = true;

            // Warm up JIT and caches
            for (int w = 0; w < 3; w++)
            {
                evilPlatAdapter.UpdateMovementPreview(1.0);
                evilChildAdapter.UpdateMovementPreview(1.0);
                ringAdapter.UpdateMovementPreview(1.0);
                _ = evilPlatAdapter.LocalWorld(renderer);
                _ = evilChildAdapter.LocalWorld(renderer);
                _ = ringAdapter.LocalWorld(renderer);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int f = 0; f < 50; f++)
            {
                evilPlatAdapter.UpdateMovementPreview(1.0);
                evilChildAdapter.UpdateMovementPreview(1.0);
                ringAdapter.UpdateMovementPreview(1.0);

                for (int q = 0; q < 4; q++)
                {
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
            EntityRenderAdapterHelpers.MovementPreview = previousPreview;
        }
    }
}
