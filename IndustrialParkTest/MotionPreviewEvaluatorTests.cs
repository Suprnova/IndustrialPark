using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using Xunit;
using LegacyAsset = IndustrialPark.Assets.Asset;
using NumVector3 = System.Numerics.Vector3;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

public sealed class MotionPreviewEvaluatorTests
{
    private sealed class StubMovePointResolver : IMovePointResolver
    {
        private readonly Dictionary<uint, ResolvedMovePoint> points = [];

        public StubMovePointResolver Add(uint id, Vector3 position, float delay = 0f, uint nextId = 0u)
        {
            points[id] = new ResolvedMovePoint(position, delay, nextId, nextId != 0u);
            return this;
        }

        public bool TryResolveMovePoint(uint assetId, out ResolvedMovePoint movePoint) =>
            points.TryGetValue(assetId, out movePoint);
    }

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

        public bool TryGetAsset(uint assetID, out LegacyAsset asset)
        {
            if (hosts.TryGetValue(assetID, out var host) && !host.IsEvilHopBacked && host.LegacyAsset != null)
            {
                asset = host.LegacyAsset;
                return true;
            }

            asset = null;
            return false;
        }

        public bool TryGetAsset<T>(uint assetID, out T asset) where T : LegacyAsset
        {
            if (TryGetAsset(assetID, out var found) && found is T typed)
            {
                asset = typed;
                return true;
            }

            asset = null;
            return false;
        }

        public bool TryGetHost(uint assetID, out AssetHost host) => hosts.TryGetValue(assetID, out host);
        public string GetAssetName(uint assetID) => hosts.TryGetValue(assetID, out var host) ? host.AssetName : $"0x{assetID:X8}";

        public IEnumerable<LegacyAsset> EnumerateAssets()
        {
            foreach (var host in hosts.Values)
            {
                if (!host.IsEvilHopBacked && host.LegacyAsset != null)
                    yield return host.LegacyAsset;
            }
        }

        public IEnumerable<AssetHost> EnumerateHosts() => hosts.Values;
    }

    private static void AssertMatrixFinite(Matrix m)
    {
        Assert.True(float.IsFinite(m.M11) && float.IsFinite(m.M12) && float.IsFinite(m.M13) && float.IsFinite(m.M14), $"Row 1 not finite: {m}");
        Assert.True(float.IsFinite(m.M21) && float.IsFinite(m.M22) && float.IsFinite(m.M23) && float.IsFinite(m.M24), $"Row 2 not finite: {m}");
        Assert.True(float.IsFinite(m.M31) && float.IsFinite(m.M32) && float.IsFinite(m.M33) && float.IsFinite(m.M34), $"Row 3 not finite: {m}");
        Assert.True(float.IsFinite(m.M41) && float.IsFinite(m.M42) && float.IsFinite(m.M43) && float.IsFinite(m.M44), $"Row 4 not finite: {m}");
    }

    private static void AssertWithinBounds(Vector3 pos, Vector3 retractPosition, Vector3 extendDelta, float tolerance = 1e-4f)
    {
        Vector3 end = retractPosition + extendDelta;
        float minX = Math.Min(retractPosition.X, end.X) - tolerance;
        float maxX = Math.Max(retractPosition.X, end.X) + tolerance;
        float minY = Math.Min(retractPosition.Y, end.Y) - tolerance;
        float maxY = Math.Max(retractPosition.Y, end.Y) + tolerance;
        float minZ = Math.Min(retractPosition.Z, end.Z) - tolerance;
        float maxZ = Math.Max(retractPosition.Z, end.Z) + tolerance;

        Assert.InRange(pos.X, minX, maxX);
        Assert.InRange(pos.Y, minY, maxY);
        Assert.InRange(pos.Z, minZ, maxZ);
    }

    [Fact]
    public void NoneEvaluator_AlwaysReturnsIdentityAndTracksFrames()
    {
        var evaluator = new NoneMotionEvaluator();
        evaluator.Reset();
        Assert.Equal(-1.0, evaluator.LocalFrameCounter);

        evaluator.Update(12.5);
        Assert.Equal(11.5, evaluator.LocalFrameCounter);
        Assert.Equal(Matrix.Identity, evaluator.PlatLocalTranslation());
        Assert.Equal(Matrix.Identity, evaluator.PlatLocalRotation());
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(-0.001f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void PendulumEvaluator_InvalidOrNonFinitePeriod_ReturnsFiniteRestMatrixWithoutLooping(float invalidPeriod)
    {
        var evaluator = new PendulumMotionEvaluator(length: 8f, rangeRadians: MathUtil.PiOverFour, period: invalidPeriod);
        evaluator.Reset();

        for (int i = 0; i < 10; i++)
        {
            evaluator.Update(1.0);
            Matrix rotation = evaluator.PlatLocalRotation();
            AssertMatrixFinite(rotation);
            Assert.Equal(Matrix.Identity, rotation);
            Assert.Equal(Matrix.Identity, evaluator.PlatLocalTranslation());
        }

        // Frame counter should advance monotonically instead of resetting to 0 every frame.
        Assert.Equal(9.0, evaluator.LocalFrameCounter, 6);
    }

    [Fact]
    public void PendulumEvaluator_ValidPeriod_SwingsSmoothlyAndStaysFinite()
    {
        var evaluator = new PendulumMotionEvaluator(length: 6f, rangeRadians: MathUtil.PiOverFour, period: 2f);
        evaluator.Reset();

        // Advance to frame 0 (start of swing at -range)
        evaluator.Update(1.0);
        Matrix startRot = evaluator.PlatLocalRotation();
        AssertMatrixFinite(startRot);

        // Advance half-swing (30 frames for period=2 -> halfPeriodFrames=60, so 30 frames is midpoint angle=0)
        evaluator.Update(30.0);
        Matrix midRot = evaluator.PlatLocalRotation();
        AssertMatrixFinite(midRot);
        Assert.Equal(Matrix.Identity.M11, midRot.M11, 1e-4f);
        Assert.Equal(Matrix.Identity.M22, midRot.M22, 1e-4f);

        // Advance past half-period to trigger direction reversal
        evaluator.Update(35.0);
        Matrix reversedRot = evaluator.PlatLocalRotation();
        AssertMatrixFinite(reversedRot);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-2f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void OrbitEvaluator_InvalidOrNonFinitePeriod_ReturnsFiniteRestMatrix(float invalidPeriod)
    {
        var evaluator = new OrbitMotionEvaluator(width: 6f, height: 9f, period: invalidPeriod);
        evaluator.Reset();

        for (int i = 0; i < 8; i++)
        {
            evaluator.Update(10.0);
            Matrix translation = evaluator.PlatLocalTranslation();
            AssertMatrixFinite(translation);
            Assert.Equal(Matrix.Identity, translation);
            Assert.Equal(Matrix.Identity, evaluator.PlatLocalRotation());
        }
    }

    [Fact]
    public void OrbitEvaluator_ValidPeriod_TracesEllipseAndFacadeReconfigurePreservesFrameCounter()
    {
        var facade = new MotionPreviewEvaluator();
        facade.ConfigureOrbit(width: 5f, height: 10f, period: 2f);
        facade.Reset();

        // Advance to frame 30 (quarter period of 120 frames => param = Pi + Pi/2 = 3Pi/2 => cos=0, sin=-1)
        facade.Update(31.0);
        // Simulate Motion_Orbit.PlatLocalTranslation calling ConfigureOrbit every frame
        facade.ConfigureOrbit(width: 5f, height: 10f, period: 2f);

        Assert.Equal(30.0, facade.LocalFrameCounter, 6);
        Matrix t = facade.PlatLocalTranslation();
        AssertMatrixFinite(t);
        Assert.Equal(5f, t.TranslationVector.X, 1e-3f);
        Assert.Equal(0f, t.TranslationVector.Y, 1e-3f);
        Assert.Equal(-10f, t.TranslationVector.Z, 1e-3f);
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(0.5)]
    public void MovePointEvaluator_DelayZeroSubFrameSteps_NeverMovesBackwardsBehindOldPosition(double frameStep)
    {
        var resolver = new StubMovePointResolver()
            .Add(1u, new Vector3(0f, 0f, 0f), delay: 0f, nextId: 2u)
            .Add(2u, new Vector3(10f, 0f, 0f), delay: 0f, nextId: 1u);

        var evaluator = new MovePointMotionEvaluator(1u, speed: 6f, initialPosition: Vector3.Zero, resolver);
        evaluator.Reset();

        // First evaluation at MP1 transitions target to MP2 (10, 0, 0) from oldPosition (0, 0, 0).
        Matrix initial = evaluator.PlatLocalTranslation();
        AssertMatrixFinite(initial);
        Assert.Equal(0f, initial.TranslationVector.X, 1e-4f);

        float previousX = initial.TranslationVector.X;
        for (int i = 0; i < 40; i++)
        {
            evaluator.Update(frameStep);
            Matrix m = evaluator.PlatLocalTranslation();
            AssertMatrixFinite(m);
            Assert.True(m.TranslationVector.X >= 0f, $"Step {i}: X={m.TranslationVector.X} moved backwards behind oldPosition.X=0");
            Assert.True(m.TranslationVector.X >= previousX - 1e-5f, $"Step {i}: X={m.TranslationVector.X} regressed from {previousX}");
            Assert.True(m.TranslationVector.X <= 10f + 1e-4f, $"Step {i}: X={m.TranslationVector.X} overshot targetPosition.X=10");
            previousX = m.TranslationVector.X;
        }

        Assert.True(previousX > 0.5f, "Sub-frame updates should advance forward along the segment.");
    }

    [Fact]
    public void MovePointEvaluator_NegativeLocalFrameCounter_ClampsInterpolationFactorToZero()
    {
        var resolver = new StubMovePointResolver()
            .Add(1u, new Vector3(0f, 0f, 0f), delay: 0f, nextId: 2u)
            .Add(2u, new Vector3(20f, 0f, 0f), delay: 0f, nextId: 1u);

        var evaluator = new MovePointMotionEvaluator(1u, speed: 10f, initialPosition: Vector3.Zero, resolver);
        evaluator.Reset();
        // Transition from MP1 to MP2
        evaluator.PlatLocalTranslation();

        // Force negative frame counter as in the old Reset() = -1 + sub-frame step bug
        evaluator.LocalFrameCounter = -0.75;
        Matrix m = evaluator.PlatLocalTranslation();
        AssertMatrixFinite(m);
        Assert.Equal(0f, m.TranslationVector.X, 1e-5f);
        Assert.Equal(0f, m.TranslationVector.Y, 1e-5f);
        Assert.Equal(0f, m.TranslationVector.Z, 1e-5f);
    }

    [Fact]
    public void MovePointEvaluator_StubbedChainWithoutGlobals_FollowsMultiPointLoopAndClampsSpikes()
    {
        var resolver = new StubMovePointResolver()
            .Add(10u, new Vector3(0f, 1f, 0f), delay: 0f, nextId: 20u)
            .Add(20u, new Vector3(10f, 1f, 0f), delay: 0f, nextId: 30u)
            .Add(30u, new Vector3(10f, 1f, 10f), delay: 0f, nextId: 10u);

        var facade = new MotionPreviewEvaluator();
        facade.ConfigureMovePoint(10u, speed: 10f, initialPosition: new Vector3(-5f, -5f, -5f));
        facade.Reset(resolver);

        // Start at MP10 -> targets MP20
        Assert.Equal(new Vector3(0f, 1f, 0f), facade.PlatLocalTranslation().TranslationVector);

        // Huge frame spike should clamp at MP20 (10, 1, 0), never overshoot to X > 10
        facade.Update(500.0);
        Matrix atMp20 = facade.PlatLocalTranslation();
        AssertMatrixFinite(atMp20);
        Assert.Equal(10f, atMp20.TranslationVector.X, 1e-3f);
        Assert.Equal(1f, atMp20.TranslationVector.Y, 1e-3f);
        Assert.Equal(0f, atMp20.TranslationVector.Z, 1e-3f);

        // Next spike should advance to MP30 (10, 1, 10)
        facade.Update(500.0);
        Matrix atMp30 = facade.PlatLocalTranslation();
        AssertMatrixFinite(atMp30);
        Assert.Equal(10f, atMp30.TranslationVector.X, 1e-3f);
        Assert.Equal(1f, atMp30.TranslationVector.Y, 1e-3f);
        Assert.Equal(10f, atMp30.TranslationVector.Z, 1e-3f);
    }

    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(1f, 0f)]
    [InlineData(-1f, 1f)]
    [InlineData(1f, -1f)]
    [InlineData(-2f, -3f)]
    [InlineData(float.NaN, 1f)]
    [InlineData(1f, float.NaN)]
    [InlineData(float.PositiveInfinity, 1f)]
    [InlineData(1f, float.NegativeInfinity)]
    public void ExtendRetractEvaluator_ZeroNegativeOrNonFiniteTimes_AlwaysFiniteAndWithinBounds(float extendTime, float retractTime)
    {
        var retractPos = new Vector3(10f, 5f, -3f);
        var extendDelta = new Vector3(12f, -4f, 8f);

        var evaluator = new ExtendRetractMotionEvaluator(
            retractPos,
            extendDelta,
            extendTime,
            extendWaitTime: 0.25f,
            retractTime,
            retractWaitTime: 0.25f);
        evaluator.Reset();

        for (int i = 0; i < 30; i++)
        {
            evaluator.Update(15.0);
            Matrix m = evaluator.PlatLocalTranslation();
            AssertMatrixFinite(m);
            AssertWithinBounds(m.TranslationVector, retractPos, extendDelta);
            Assert.Equal(Matrix.Identity, evaluator.PlatLocalRotation());
        }
    }

    [Fact]
    public void ExtendRetractEvaluator_LargeFrameSpikes_StaysStrictlyWithinEndpointBounds()
    {
        var retractPos = new Vector3(10f, 5f, -3f);
        var extendDelta = new Vector3(12f, -4f, 8f);

        var evaluator = new ExtendRetractMotionEvaluator(
            retractPos,
            extendDelta,
            extendTime: 1.0f,
            extendWaitTime: 0.5f,
            retractTime: 0.75f,
            retractWaitTime: 0.25f);
        evaluator.Reset();

        double[] spikes = [500.0, 500.0, 500.0, 500.0, 1000.0, 10.0, 500.0, 500.0];
        foreach (double dt in spikes)
        {
            evaluator.Update(dt);
            Matrix m = evaluator.PlatLocalTranslation();
            AssertMatrixFinite(m);
            AssertWithinBounds(m.TranslationVector, retractPos, extendDelta);
        }
    }

    [Theory]
    [InlineData(EMovementType.Slide, EMechanismFlags.ReturnToStart)]
    [InlineData(EMovementType.Rotate, EMechanismFlags.DontLoop)]
    [InlineData(EMovementType.SlideAndRotate, EMechanismFlags.ReturnToStart)]
    [InlineData(EMovementType.SlideThenRotate, EMechanismFlags.None)]
    [InlineData(EMovementType.RotateThenSlide, EMechanismFlags.ReturnToStart)]
    public void MechanismEvaluator_AllMovementTypes_ProduceFiniteMatrices(EMovementType movementType, EMechanismFlags loopMode)
    {
        var evaluator = new MechanismMotionEvaluator(
            movementType,
            loopMode,
            Axis.Y,
            slideDistance: 6f,
            slideTime: 1.0f,
            slideAccelTime: 0.2f,
            slideDecelTime: 0.3f,
            Axis.Z,
            rotateDistanceDegrees: 90f,
            rotateTime: 0.8f,
            rotateAccelTime: 0.1f,
            rotateDecelTime: 0.2f,
            retractDelay: 0.25f,
            postRetractDelay: 0.15f);
        evaluator.Reset();

        for (int i = 0; i < 30; i++)
        {
            evaluator.Update(12.0);
            AssertMatrixFinite(evaluator.PlatLocalTranslation());
            AssertMatrixFinite(evaluator.PlatLocalRotation());
        }
    }

    [Fact]
    public void MechanismEvaluator_NonFiniteDurations_ProduceFiniteMatrices()
    {
        var evaluator = new MechanismMotionEvaluator(
            EMovementType.SlideAndRotate,
            EMechanismFlags.ReturnToStart,
            Axis.X,
            slideDistance: 5f,
            slideTime: float.NaN,
            slideAccelTime: float.PositiveInfinity,
            slideDecelTime: -1f,
            Axis.Y,
            rotateDistanceDegrees: 45f,
            rotateTime: -2f,
            rotateAccelTime: float.NaN,
            rotateDecelTime: 0f,
            retractDelay: float.NaN,
            postRetractDelay: -1f);
        evaluator.Reset();

        for (int i = 0; i < 10; i++)
        {
            evaluator.Update(10.0);
            AssertMatrixFinite(evaluator.PlatLocalTranslation());
            AssertMatrixFinite(evaluator.PlatLocalRotation());
        }
    }

    [Fact]
    public void ArchiveContextMovePointResolver_ResolvesBothLegacyAndEvilHopMovePoints()
    {
        const uint legacyId = 0x5101u;
        const uint evilId = 0x5102u;

        var legacyMp = new AssetMVPT("LEG_MP", new Vector3(1f, 2f, 3f), GameVersion.BFBB, AssetTemplate.MovePoint)
        {
            assetID = legacyId,
            Delay = 0.5f,
            NextMovePoints = [new AssetID(evilId)]
        };

        var evilMp = new MovePointAsset
        {
            Id = new AssetId(evilId),
            Name = "EVIL_MP",
            Position = new NumVector3(4f, 5f, 6f),
            Delay = 0.25f
        };
        evilMp.SiblingIds.Add(new AssetId(legacyId));

        var context = new StubArchiveContext(
            AssetHost.FromLegacy(legacyMp, Platform.GameCube),
            AssetHost.FromEvilHop(evilMp, GameVersion.BFBB, Platform.GameCube));

        var resolver = new ArchiveContextMovePointResolver(context);

        Assert.True(resolver.TryResolveMovePoint(legacyId, out var resolvedLegacy));
        Assert.Equal(new Vector3(1f, 2f, 3f), resolvedLegacy.Position);
        Assert.Equal(0.5f, resolvedLegacy.Delay, 4);
        Assert.True(resolvedLegacy.HasNextMovePoint);
        Assert.Equal(evilId, resolvedLegacy.FirstNextMovePointId);

        Assert.True(resolver.TryResolveMovePoint(evilId, out var resolvedEvil));
        Assert.Equal(new Vector3(4f, 5f, 6f), resolvedEvil.Position);
        Assert.Equal(0.25f, resolvedEvil.Delay, 4);
        Assert.True(resolvedEvil.HasNextMovePoint);
        Assert.Equal(legacyId, resolvedEvil.FirstNextMovePointId);

        Assert.False(resolver.TryResolveMovePoint(0u, out _));
        Assert.False(resolver.TryResolveMovePoint(0x9999u, out _));

        // Compatibility static helper still works
        Assert.True(MotionPreviewEvaluator.TryResolveMovePoint(context, evilId, out var viaFacade));
        Assert.Equal(resolvedEvil.Position, viaFacade.Position);
    }

    [Fact]
    public void MotionPreviewEvaluator_DelegatesToDedicatedModeStrategies()
    {
        var facade = new MotionPreviewEvaluator();
        Assert.Equal(MotionPreviewKind.None, facade.Kind);
        Assert.IsType<NoneMotionEvaluator>(facade.ActiveEvaluator);

        facade.ConfigureExtendRetract(Vector3.Zero, Vector3.UnitX, 1f, 0f, 1f, 0f);
        Assert.Equal(MotionPreviewKind.ExtendRetract, facade.Kind);
        Assert.IsType<ExtendRetractMotionEvaluator>(facade.ActiveEvaluator);

        facade.ConfigureOrbit(3f, 4f, 2f);
        Assert.Equal(MotionPreviewKind.Orbit, facade.Kind);
        Assert.IsType<OrbitMotionEvaluator>(facade.ActiveEvaluator);

        facade.ConfigureMovePoint(1u, 5f, Vector3.Zero);
        Assert.Equal(MotionPreviewKind.MovePoint, facade.Kind);
        Assert.IsType<MovePointMotionEvaluator>(facade.ActiveEvaluator);

        facade.ConfigureMechanism(EMovementType.Slide, EMechanismFlags.ReturnToStart, Axis.X, 2f, 1f, 0f, 0f, Axis.Y, 0f, 0f, 0f, 0f, 0f, 0f);
        Assert.Equal(MotionPreviewKind.Mechanism, facade.Kind);
        Assert.IsType<MechanismMotionEvaluator>(facade.ActiveEvaluator);

        facade.ConfigurePendulum(5f, 0.5f, 2f);
        Assert.Equal(MotionPreviewKind.Pendulum, facade.Kind);
        Assert.IsType<PendulumMotionEvaluator>(facade.ActiveEvaluator);

        facade.ConfigureNone();
        Assert.Equal(MotionPreviewKind.None, facade.Kind);
        Assert.IsType<NoneMotionEvaluator>(facade.ActiveEvaluator);
    }
}
