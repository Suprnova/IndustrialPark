using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Rendering;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Xunit;
using EvilLink = EvilHop.Assets.Link;
using LegacyAsset = IndustrialPark.Assets.Asset;
using NumVector3 = System.Numerics.Vector3;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest.Rendering;

[Collection("MovementPreviewTests")]
public sealed class EvilHopMotionPreviewTransformTests
{
    private sealed class StubArchiveContext : IArchiveContext
    {
        private readonly Dictionary<uint, AssetHost> hosts = [];

        public StubArchiveContext(params AssetHost[] initialHosts)
        {
            foreach (var host in initialHosts)
                hosts[host.AssetID] = host;
        }

        public bool AssetExists(uint assetID) => hosts.ContainsKey(assetID);
        public bool ContainsAssetInOpenArchives(uint assetID) => hosts.ContainsKey(assetID);
        public bool TryGetAsset(uint assetID, out LegacyAsset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : LegacyAsset { asset = null; return false; }
        public bool TryGetHost(uint assetID, out AssetHost host) => hosts.TryGetValue(assetID, out host);
        public string GetAssetName(uint assetID) => hosts.TryGetValue(assetID, out var host) ? host.AssetName : $"0x{assetID:X8}";
    }

    private static SharpRenderer CreateHeadlessRenderer(Vector3 cameraPosition, AssetRenderer assetRenderer = null)
    {
        var renderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
        var camera = new SharpCamera();
        camera.SetPosition(cameraPosition);
        renderer.Camera = camera;
        renderer.Assets = assetRenderer;
        return renderer;
    }

    private static void AssertMatrixClose(Matrix expected, Matrix actual, float epsilon = 1e-4f)
    {
        Assert.Equal(expected.M11, actual.M11, epsilon);
        Assert.Equal(expected.M12, actual.M12, epsilon);
        Assert.Equal(expected.M13, actual.M13, epsilon);
        Assert.Equal(expected.M14, actual.M14, epsilon);
        Assert.Equal(expected.M21, actual.M21, epsilon);
        Assert.Equal(expected.M22, actual.M22, epsilon);
        Assert.Equal(expected.M23, actual.M23, epsilon);
        Assert.Equal(expected.M24, actual.M24, epsilon);
        Assert.Equal(expected.M31, actual.M31, epsilon);
        Assert.Equal(expected.M32, actual.M32, epsilon);
        Assert.Equal(expected.M33, actual.M33, epsilon);
        Assert.Equal(expected.M34, actual.M34, epsilon);
        Assert.Equal(expected.M41, actual.M41, epsilon);
        Assert.Equal(expected.M42, actual.M42, epsilon);
        Assert.Equal(expected.M43, actual.M43, epsilon);
        Assert.Equal(expected.M44, actual.M44, epsilon);
    }

    private static EvilLink CreateDrivenByLink(uint driverId, bool useRotation) =>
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

    private static EvilLink CreateSkyDomeLink(uint selfId, bool skyBoxUseY) =>
        new()
        {
            DestinationEvent = (short)BFBBEvent.SetSkyDome,
            DestinationAssetId = new AssetId(selfId),
            Params = ImmutableArray.Create<Parameter>(
                new FloatParameter(0f),
                new FloatParameter(skyBoxUseY ? 1f : 0f),
                new FloatParameter(0f),
                new FloatParameter(0f))
        };

    private static AssetHost CreateMovePointHost(uint id, Vector3 pos, float delay, params uint[] nextIds)
    {
        var mvpt = new MovePointAsset
        {
            Id = new AssetId(id),
            Name = $"MVPT_{id:X}",
            Position = new NumVector3(pos.X, pos.Y, pos.Z),
            Delay = delay
        };
        foreach (uint nextId in nextIds)
            mvpt.SiblingIds.Add(new AssetId(nextId));

        return AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube);
    }

    private static PlatformAsset CreateDriverPlatform(uint id, Vector3 pos)
    {
        var driver = new PlatformAsset
        {
            Id = new AssetId(id),
            Name = $"DRIVER_{id:X}",
            Position = new NumVector3(pos.X, pos.Y, pos.Z),
            Scale = NumVector3.One,
            Angle = NumVector3.Zero,
            Motion = new EntityMotion.Mechanism
            {
                Movement = EntityMotion.Mechanism.Sequence.SlideAndRotate,
                Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
                SlideAxis = EntityMotion.Mechanism.Axis.X,
                SlideDistance = 6f,
                SlideTime = 1.0f,
                RotateAxis = EntityMotion.Mechanism.Axis.Y,
                RotateDistance = 90f,
                RotateTime = 1.0f
            }
        };
        driver.Physical.PlatformType = PlatformType.Mechanism;
        return driver;
    }

    [Fact]
    public void NonDriven_MovePoint_MotionAdapter_UsesWorldSpacePosition()
    {
        var mvpt1Pos = new Vector3(25f, 8f, -12f);
        var mvpt2Pos = new Vector3(45f, 18f, -2f);
        var context = new StubArchiveContext(
            CreateMovePointHost(0x9101, mvpt1Pos, 0f, 0x9102),
            CreateMovePointHost(0x9102, mvpt2Pos, 0f, 0x9101));

        var entityPos = new Vector3(10f, 5f, -3f);
        var entityScale = new Vector3(1.5f, 2f, 0.75f);
        float yaw = MathUtil.DegreesToRadians(45f);
        float pitch = MathUtil.DegreesToRadians(20f);
        float roll = MathUtil.DegreesToRadians(-30f);

        var plat = new PlatformAsset
        {
            Id = new AssetId(0x9110),
            Name = "MVPT_MOTION_ENTITY",
            Position = new NumVector3(entityPos.X, entityPos.Y, entityPos.Z),
            Scale = new NumVector3(entityScale.X, entityScale.Y, entityScale.Z),
            Angle = new NumVector3(yaw, pitch, roll),
            Motion = new EntityMotion.MovePoint
            {
                MovePointId = new AssetId(0x9101),
                Speed = 10f
            }
        };
        plat.Physical.PlatformType = PlatformType.MovePoint;

        var host = AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);
        var adapter = new EvilHopMotionEntityRenderAdapter(host, plat, null, context);
        adapter.CalculateTransformation(null);

        Matrix scaleRot = Matrix.Scaling(entityScale) * Matrix.RotationYawPitchRoll(yaw, pitch, roll);
        Matrix expectedStaticWorld = scaleRot * Matrix.Translation(entityPos);
        AssertMatrixClose(expectedStaticWorld, adapter.World);

        bool previous = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            EntityRenderAdapterHelpers.MovementPreview = false;
            AssertMatrixClose(expectedStaticWorld, adapter.LocalWorld(null));

            EntityRenderAdapterHelpers.MovementPreview = true;

            // First evaluation returns mvpt1 world position and advances target to mvpt2.
            AssertMatrixClose(scaleRot * Matrix.Translation(mvpt1Pos), adapter.LocalWorld(null));

            // Advance 30 frames toward mvpt2 at speed 10 units/sec (10/60 units/frame).
            adapter.UpdateMovementPreview(30.0);
            float distance = Vector3.Distance(mvpt1Pos, mvpt2Pos);
            float t = MathUtil.Clamp((float)(30.0 / (distance / (10f / 60f))), 0f, 1f);
            Vector3 expectedMidPos = Vector3.Lerp(mvpt1Pos, mvpt2Pos, t);

            AssertMatrixClose(scaleRot * Matrix.Translation(expectedMidPos), adapter.LocalWorld(null));
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previous;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Driven_ExtendRetract_Platform_ComposesWorldSpacePositionWithDriver(bool useRotation)
    {
        var driverPos = new Vector3(10f, 2f, -4f);
        var driver = CreateDriverPlatform(0x9201, driverPos);
        var driverHost = AssetHost.FromEvilHop(driver, GameVersion.BFBB, Platform.GameCube);

        var retractPos = new Vector3(14f, 6f, 2f);
        var extendOffset = new Vector3(8f, -2f, 4f);
        var childScale = new Vector3(1.25f, 0.75f, 2f);
        float yaw = MathUtil.DegreesToRadians(30f);
        float pitch = MathUtil.DegreesToRadians(-15f);
        float roll = MathUtil.DegreesToRadians(45f);

        var child = new PlatformAsset
        {
            Id = new AssetId(0x9202),
            Name = "DRIVEN_ER_PLAT",
            Position = new NumVector3(14f, 6f, 2f),
            Scale = new NumVector3(childScale.X, childScale.Y, childScale.Z),
            Angle = new NumVector3(yaw, pitch, roll),
            Motion = new EntityMotion.ExtendRetract
            {
                RetractPosition = new NumVector3(retractPos.X, retractPos.Y, retractPos.Z),
                ExtendOffset = new NumVector3(extendOffset.X, extendOffset.Y, extendOffset.Z),
                ExtendTime = 1.0f,
                ExtendWaitTime = 0.5f,
                RetractTime = 1.0f,
                RetractWaitTime = 0f
            }
        };
        child.Physical.PlatformType = PlatformType.ExtendRetract;
        child.Links.Add(CreateDrivenByLink(0x9201, useRotation));
        var childHost = AssetHost.FromEvilHop(child, GameVersion.BFBB, Platform.GameCube);

        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var context = new StubArchiveContext(driverHost, childHost);
        var driverAdapter = new EvilHopPlatEntityRenderAdapter(driverHost, driver, assetRenderer, context);
        var childAdapter = new EvilHopPlatEntityRenderAdapter(childHost, child, assetRenderer, context);
        driverAdapter.CalculateTransformation(null);
        childAdapter.CalculateTransformation(null);
        assetRenderer.AddRenderAdapter(driverAdapter);
        assetRenderer.AddRenderAdapter(childAdapter);

        var renderer = CreateHeadlessRenderer(Vector3.Zero, assetRenderer);

        bool previous = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            EntityRenderAdapterHelpers.MovementPreview = true;

            // Frame 0 transitions ExtendRetract from StartWait -> Going.
            driverAdapter.UpdateMovementPreview(1.0);
            childAdapter.UpdateMovementPreview(1.0);
            _ = driverAdapter.LocalWorld(renderer);
            _ = childAdapter.LocalWorld(renderer);

            // Frame 30 is halfway through the 1.0s extend (multiplier = 0.5).
            driverAdapter.UpdateMovementPreview(30.0);
            childAdapter.UpdateMovementPreview(30.0);

            Matrix driverRotation = driverAdapter.PlatLocalRotation();
            Assert.NotEqual(Matrix.Identity, driverRotation);
            Vector3 driverWorldPos = Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer));

            Vector3 expectedMotionPos = retractPos + extendOffset * 0.5f;
            Matrix expected = Matrix.Scaling(childScale)
                * Matrix.RotationYawPitchRoll(yaw, pitch, roll)
                * Matrix.Translation(expectedMotionPos - driverPos);
            if (useRotation)
                expected *= driverRotation;
            expected *= Matrix.Translation(driverWorldPos);

            AssertMatrixClose(expected, childAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previous;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Driven_MovePoint_MotionAdapter_ComposesWorldSpacePositionWithDriver(bool useRotation)
    {
        var driverPos = new Vector3(10f, 2f, -4f);
        var driver = CreateDriverPlatform(0x9301, driverPos);
        var driverHost = AssetHost.FromEvilHop(driver, GameVersion.BFBB, Platform.GameCube);

        var mvpt1Pos = new Vector3(16f, 5f, 1f);
        var mvpt2Pos = new Vector3(26f, 5f, 1f);
        var mvpt1Host = CreateMovePointHost(0x9310, mvpt1Pos, 0f, 0x9311);
        var mvpt2Host = CreateMovePointHost(0x9311, mvpt2Pos, 0f, 0x9310);

        var childScale = new Vector3(1.5f, 1f, 0.5f);
        float yaw = MathUtil.DegreesToRadians(60f);
        float pitch = MathUtil.DegreesToRadians(10f);
        float roll = MathUtil.DegreesToRadians(-25f);

        var child = new PlatformAsset
        {
            Id = new AssetId(0x9302),
            Name = "DRIVEN_MVPT_ENTITY",
            Position = new NumVector3(3f, -7f, 9f),
            Scale = new NumVector3(childScale.X, childScale.Y, childScale.Z),
            Angle = new NumVector3(yaw, pitch, roll),
            Motion = new EntityMotion.MovePoint
            {
                MovePointId = new AssetId(0x9310),
                Speed = 10f
            }
        };
        child.Physical.PlatformType = PlatformType.MovePoint;
        child.Links.Add(CreateDrivenByLink(0x9301, useRotation));
        var childHost = AssetHost.FromEvilHop(child, GameVersion.BFBB, Platform.GameCube);

        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var context = new StubArchiveContext(driverHost, childHost, mvpt1Host, mvpt2Host);
        var driverAdapter = new EvilHopPlatEntityRenderAdapter(driverHost, driver, assetRenderer, context);
        var childAdapter = new EvilHopMotionEntityRenderAdapter(childHost, child, assetRenderer, context);
        driverAdapter.CalculateTransformation(null);
        childAdapter.CalculateTransformation(null);
        assetRenderer.AddRenderAdapter(driverAdapter);
        assetRenderer.AddRenderAdapter(childAdapter);

        var renderer = CreateHeadlessRenderer(Vector3.Zero, assetRenderer);

        bool previous = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            EntityRenderAdapterHelpers.MovementPreview = true;

            // Initial evaluation anchors MovePoint at mvpt1 and advances target to mvpt2;
            // step driver by 1 frame so Mechanism transitions out of its initial frame.
            driverAdapter.UpdateMovementPreview(1.0);
            _ = driverAdapter.LocalWorld(renderer);
            _ = childAdapter.LocalWorld(renderer);

            // Advance 30 frames: distance = 10, speed = 10/sec -> 5 units along +X.
            driverAdapter.UpdateMovementPreview(30.0);
            childAdapter.UpdateMovementPreview(30.0);

            Matrix driverRotation = driverAdapter.PlatLocalRotation();
            Assert.NotEqual(Matrix.Identity, driverRotation);
            Vector3 driverWorldPos = Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer));

            Vector3 expectedMotionPos = Vector3.Lerp(mvpt1Pos, mvpt2Pos, 0.5f);
            Matrix expected = Matrix.Scaling(childScale)
                * Matrix.RotationYawPitchRoll(yaw, pitch, roll)
                * Matrix.Translation(expectedMotionPos - driverPos);
            if (useRotation)
                expected *= driverRotation;
            expected *= Matrix.Translation(driverWorldPos);

            AssertMatrixClose(expected, childAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previous;
        }
    }

    [Fact]
    public void DriverCycleFallback_ExtendRetract_DoesNotDoubleStepStateMachine()
    {
        var retractPos = new Vector3(10f, 2f, -5f);
        var extendOffset = new Vector3(20f, 0f, 0f);
        var scale = new Vector3(1f, 2f, 1f);
        float yaw = MathUtil.DegreesToRadians(35f);

        var plat = new PlatformAsset
        {
            Id = new AssetId(0x9401),
            Name = "SELF_DRIVEN_ER",
            Position = new NumVector3(retractPos.X, retractPos.Y, retractPos.Z),
            Scale = new NumVector3(scale.X, scale.Y, scale.Z),
            Angle = new NumVector3(yaw, 0f, 0f),
            Motion = new EntityMotion.ExtendRetract
            {
                RetractPosition = new NumVector3(retractPos.X, retractPos.Y, retractPos.Z),
                ExtendOffset = new NumVector3(extendOffset.X, extendOffset.Y, extendOffset.Z),
                ExtendTime = 1.0f,
                ExtendWaitTime = 0f,
                RetractTime = 1.0f,
                RetractWaitTime = 0f
            }
        };
        plat.Physical.PlatformType = PlatformType.ExtendRetract;
        plat.Links.Add(CreateDrivenByLink(0x9401, useRotation: true));

        var host = AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var context = new StubArchiveContext(host);
        var adapter = new EvilHopPlatEntityRenderAdapter(host, plat, assetRenderer, context);
        adapter.CalculateTransformation(null);
        assetRenderer.AddRenderAdapter(adapter);
        var renderer = CreateHeadlessRenderer(Vector3.Zero, assetRenderer);

        bool previous = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            EntityRenderAdapterHelpers.MovementPreview = true;

            // Advance to LocalFrameCounter = 30 while still in StartWait.
            // A single PlatLocalTranslation() call transitions StartWait -> Going and returns retractPos (t = 0).
            // A double-step would immediately evaluate Going at frame 30 and return retractPos + extendOffset * 0.5f.
            adapter.UpdateMovementPreview(31.0);

            Matrix scaleRot = Matrix.Scaling(scale) * Matrix.RotationYawPitchRoll(yaw, 0f, 0f);
            AssertMatrixClose(scaleRot * Matrix.Translation(retractPos), adapter.LocalWorld(renderer));
            Assert.False(adapter.IsTransformCacheValid(renderer));

            // Subsequent uncached call now evaluates Going at frame 30 -> halfway extended.
            AssertMatrixClose(scaleRot * Matrix.Translation(retractPos + extendOffset * 0.5f), adapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previous;
        }
    }

    [Fact]
    public void DriverCycleFallback_MovePoint_DoesNotDoubleStepStateMachine()
    {
        var mvpt1Pos = new Vector3(10f, 0f, 0f);
        var mvpt2Pos = new Vector3(20f, 0f, 0f);
        var mvpt3Pos = new Vector3(30f, 0f, 0f);
        var mvpt1Host = CreateMovePointHost(0x9411, mvpt1Pos, 0f, 0x9412);
        var mvpt2Host = CreateMovePointHost(0x9412, mvpt2Pos, 0f, 0x9413);
        var mvpt3Host = CreateMovePointHost(0x9413, mvpt3Pos, 0f, 0x9411);

        var scale = new Vector3(1f, 1.5f, 1f);
        float yaw = MathUtil.DegreesToRadians(25f);
        var plat = new PlatformAsset
        {
            Id = new AssetId(0x9410),
            Name = "SELF_DRIVEN_MVPT",
            Position = new NumVector3(1f, 2f, 3f),
            Scale = new NumVector3(scale.X, scale.Y, scale.Z),
            Angle = new NumVector3(yaw, 0f, 0f),
            Motion = new EntityMotion.MovePoint
            {
                MovePointId = new AssetId(0x9411),
                // Zero speed sets t = 1 on every PlatLocalTranslation() call so each call advances one MovePoint.
                Speed = 0f
            }
        };
        plat.Physical.PlatformType = PlatformType.MovePoint;
        plat.Links.Add(CreateDrivenByLink(0x9410, useRotation: false));

        var host = AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var context = new StubArchiveContext(host, mvpt1Host, mvpt2Host, mvpt3Host);
        var adapter = new EvilHopMotionEntityRenderAdapter(host, plat, assetRenderer, context);
        adapter.CalculateTransformation(null);
        assetRenderer.AddRenderAdapter(adapter);
        var renderer = CreateHeadlessRenderer(Vector3.Zero, assetRenderer);

        bool previous = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            EntityRenderAdapterHelpers.MovementPreview = true;

            Matrix scaleRot = Matrix.Scaling(scale) * Matrix.RotationYawPitchRoll(yaw, 0f, 0f);
            // First call must return mvpt1 (not mvpt2 from a double-step).
            AssertMatrixClose(scaleRot * Matrix.Translation(mvpt1Pos), adapter.LocalWorld(renderer));
            Assert.False(adapter.IsTransformCacheValid(renderer));

            // Second call advances exactly once to mvpt2.
            AssertMatrixClose(scaleRot * Matrix.Translation(mvpt2Pos), adapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previous;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SkyDome_MovePointPlatform_AppliesMovePointBeforeSkyTranslation(bool skyBoxUseY)
    {
        var mvpt1Pos = new Vector3(15f, 7f, -8f);
        var mvpt2Pos = new Vector3(25f, 11f, 2f);
        var mvpt1Host = CreateMovePointHost(0x9510, mvpt1Pos, 0f, 0x9511);
        var mvpt2Host = CreateMovePointHost(0x9511, mvpt2Pos, 0f, 0x9510);

        var driver = CreateDriverPlatform(0x9501, new Vector3(-50f, 0f, 0f));
        var driverHost = AssetHost.FromEvilHop(driver, GameVersion.BFBB, Platform.GameCube);

        var platPos = new Vector3(5f, 3f, -2f);
        var platScale = new Vector3(1.5f, 1f, 2f);
        float yaw = MathUtil.DegreesToRadians(45f);
        float pitch = MathUtil.DegreesToRadians(15f);
        float roll = MathUtil.DegreesToRadians(-20f);

        var plat = new PlatformAsset
        {
            Id = new AssetId(0x9502),
            Name = "SKYDOME_MVPT_PLAT",
            Position = new NumVector3(platPos.X, platPos.Y, platPos.Z),
            Scale = new NumVector3(platScale.X, platScale.Y, platScale.Z),
            Angle = new NumVector3(yaw, pitch, roll),
            Motion = new EntityMotion.MovePoint
            {
                MovePointId = new AssetId(0x9510),
                Speed = 10f
            }
        };
        plat.Physical.PlatformType = PlatformType.MovePoint;
        plat.Links.Add(CreateSkyDomeLink(0x9502, skyBoxUseY));
        // MovePoint platforms ignore drivers even when sky-dome is active.
        plat.Links.Add(CreateDrivenByLink(0x9501, useRotation: true));

        var platHost = AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);
        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var context = new StubArchiveContext(driverHost, platHost, mvpt1Host, mvpt2Host);
        var driverAdapter = new EvilHopPlatEntityRenderAdapter(driverHost, driver, assetRenderer, context);
        var platAdapter = new EvilHopPlatEntityRenderAdapter(platHost, plat, assetRenderer, context);
        driverAdapter.CalculateTransformation(null);
        platAdapter.CalculateTransformation(null);
        assetRenderer.AddRenderAdapter(driverAdapter);
        assetRenderer.AddRenderAdapter(platAdapter);

        var cameraPos = new Vector3(100f, 40f, -60f);
        var renderer = CreateHeadlessRenderer(cameraPos, assetRenderer);
        var expectedSkyTranslation = new Vector3(cameraPos.X, skyBoxUseY ? cameraPos.Y : platPos.Y, cameraPos.Z);
        Matrix scaleRot = Matrix.Scaling(platScale) * Matrix.RotationYawPitchRoll(yaw, pitch, roll);

        bool previous = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            EntityRenderAdapterHelpers.MovementPreview = true;

            Matrix expectedAtStart = scaleRot
                * Matrix.Translation(mvpt1Pos)
                * Matrix.Translation(-platPos)
                * Matrix.Translation(expectedSkyTranslation);
            AssertMatrixClose(expectedAtStart, platAdapter.LocalWorld(renderer));
            Assert.False(platAdapter.IsTransformCacheValid(renderer));

            // Advance driver and platform; platform should move along MovePoint chain without driver offset.
            driverAdapter.UpdateMovementPreview(30.0);
            platAdapter.UpdateMovementPreview(30.0);
            float distance = Vector3.Distance(mvpt1Pos, mvpt2Pos);
            float t = MathUtil.Clamp((float)(30.0 / (distance / (10f / 60f))), 0f, 1f);
            Vector3 expectedMidPos = Vector3.Lerp(mvpt1Pos, mvpt2Pos, t);

            Matrix expectedAtMid = scaleRot
                * Matrix.Translation(expectedMidPos)
                * Matrix.Translation(-platPos)
                * Matrix.Translation(expectedSkyTranslation);
            AssertMatrixClose(expectedAtMid, platAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previous;
        }
    }

    [Fact]
    public void LocalOffset_OrbitMechanismAndPendulum_PreservesTransformComposition()
    {
        var orbitPos = new Vector3(8f, -4f, 12f);
        var orbitScale = new Vector3(1.25f, 1.5f, 0.75f);
        float orbitYaw = MathUtil.DegreesToRadians(40f);
        float orbitPitch = MathUtil.DegreesToRadians(-10f);
        float orbitRoll = MathUtil.DegreesToRadians(20f);

        var orbitPlat = new PlatformAsset
        {
            Id = new AssetId(0x9601),
            Name = "ORBIT_PLAT",
            Position = new NumVector3(orbitPos.X, orbitPos.Y, orbitPos.Z),
            Scale = new NumVector3(orbitScale.X, orbitScale.Y, orbitScale.Z),
            Angle = new NumVector3(orbitYaw, orbitPitch, orbitRoll),
            Motion = new EntityMotion.Orbit
            {
                Width = 6f,
                Height = 3.5f,
                Period = 2.0f
            }
        };
        orbitPlat.Physical.PlatformType = PlatformType.Orbit;
        var orbitHost = AssetHost.FromEvilHop(orbitPlat, GameVersion.BFBB, Platform.GameCube);

        var driverPos = new Vector3(5f, 1f, -3f);
        var driver = CreateDriverPlatform(0x9602, driverPos);
        var driverHost = AssetHost.FromEvilHop(driver, GameVersion.BFBB, Platform.GameCube);

        var mechPos = new Vector3(9f, 4f, 2f);
        var mechScale = new Vector3(1f, 2f, 1.5f);
        float mechYaw = MathUtil.DegreesToRadians(30f);
        float mechPitch = MathUtil.DegreesToRadians(15f);
        float mechRoll = MathUtil.DegreesToRadians(-15f);

        var mechButton = new ButtonAsset
        {
            Id = new AssetId(0x9603),
            Name = "DRIVEN_MECH_BUTN",
            Position = new NumVector3(mechPos.X, mechPos.Y, mechPos.Z),
            Scale = new NumVector3(mechScale.X, mechScale.Y, mechScale.Z),
            Angle = new NumVector3(mechYaw, mechPitch, mechRoll),
            Motion = new EntityMotion.Mechanism
            {
                Movement = EntityMotion.Mechanism.Sequence.SlideAndRotate,
                Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
                SlideAxis = EntityMotion.Mechanism.Axis.Z,
                SlideDistance = 5f,
                SlideTime = 1.0f,
                RotateAxis = EntityMotion.Mechanism.Axis.X,
                RotateDistance = 60f,
                RotateTime = 1.0f
            }
        };
        mechButton.Links.Add(CreateDrivenByLink(0x9602, useRotation: true));
        var mechHost = AssetHost.FromEvilHop(mechButton, GameVersion.BFBB, Platform.GameCube);

        var pendPos = new Vector3(-3f, 12f, 6f);
        var pendScale = new Vector3(1f, 1f, 1.25f);
        float pendYaw = MathUtil.DegreesToRadians(15f);
        float pendPitch = MathUtil.DegreesToRadians(-5f);
        float pendRoll = MathUtil.DegreesToRadians(10f);

        var pendulum = new PendulumAsset
        {
            Id = new AssetId(0x9604),
            Name = "LOCAL_PEND",
            Position = new NumVector3(pendPos.X, pendPos.Y, pendPos.Z),
            Scale = new NumVector3(pendScale.X, pendScale.Y, pendScale.Z),
            Angle = new NumVector3(pendYaw, pendPitch, pendRoll),
            Motion = new EntityMotion.Pendulum
            {
                Length = 5f,
                Range = MathUtil.DegreesToRadians(45f),
                Period = 2.0f
            }
        };
        var pendHost = AssetHost.FromEvilHop(pendulum, GameVersion.BFBB, Platform.GameCube);

        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var context = new StubArchiveContext(orbitHost, driverHost, mechHost, pendHost);
        var orbitAdapter = new EvilHopPlatEntityRenderAdapter(orbitHost, orbitPlat, assetRenderer, context);
        var driverAdapter = new EvilHopPlatEntityRenderAdapter(driverHost, driver, assetRenderer, context);
        var mechAdapter = Assert.IsType<EvilHopMotionEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(mechHost, mechButton, assetRenderer, context));
        var pendAdapter = Assert.IsType<EvilHopMotionEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(pendHost, pendulum, assetRenderer, context));

        orbitAdapter.CalculateTransformation(null);
        driverAdapter.CalculateTransformation(null);
        mechAdapter.CalculateTransformation(null);
        pendAdapter.CalculateTransformation(null);
        assetRenderer.AddRenderAdapter(orbitAdapter);
        assetRenderer.AddRenderAdapter(driverAdapter);
        assetRenderer.AddRenderAdapter(mechAdapter);
        assetRenderer.AddRenderAdapter(pendAdapter);

        var renderer = CreateHeadlessRenderer(Vector3.Zero, assetRenderer);

        bool previous = EntityRenderAdapterHelpers.MovementPreview;
        try
        {
            EntityRenderAdapterHelpers.MovementPreview = true;

            orbitAdapter.UpdateMovementPreview(25.0);
            driverAdapter.UpdateMovementPreview(25.0);
            mechAdapter.UpdateMovementPreview(25.0);
            pendAdapter.UpdateMovementPreview(25.0);

            Matrix expectedOrbit = Matrix.Scaling(orbitScale)
                * orbitAdapter.PlatLocalRotation()
                * orbitAdapter.PlatLocalTranslation()
                * Matrix.RotationYawPitchRoll(orbitYaw, orbitPitch, orbitRoll)
                * Matrix.Translation(orbitPos);
            AssertMatrixClose(expectedOrbit, orbitAdapter.LocalWorld(renderer));

            Matrix expectedMech = Matrix.Scaling(mechScale)
                * mechAdapter.PlatLocalRotation()
                * mechAdapter.PlatLocalTranslation()
                * Matrix.RotationYawPitchRoll(mechYaw, mechPitch, mechRoll)
                * Matrix.Translation(mechPos - driverPos)
                * driverAdapter.PlatLocalRotation()
                * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer)));
            AssertMatrixClose(expectedMech, mechAdapter.LocalWorld(renderer));

            Matrix expectedPend = Matrix.Scaling(pendScale)
                * pendAdapter.PlatLocalRotation()
                * pendAdapter.PlatLocalTranslation()
                * Matrix.RotationYawPitchRoll(pendYaw, pendPitch, pendRoll)
                * Matrix.Translation(pendPos);
            AssertMatrixClose(expectedPend, pendAdapter.LocalWorld(renderer));
        }
        finally
        {
            EntityRenderAdapterHelpers.MovementPreview = previous;
        }
    }
}
