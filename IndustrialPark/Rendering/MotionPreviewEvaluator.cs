using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;

namespace IndustrialPark.Rendering;

public enum MotionPreviewKind : byte
{
    None = 0,
    ExtendRetract = 1,
    Orbit = 2,
    MovePoint = 3,
    Mechanism = 4,
    Pendulum = 5,
}

/// <summary>
/// Backend-agnostic motion preview facade shared by legacy <see cref="Motion"/> subclasses
/// and EvilHop motion/platform entity render adapters. Delegates all mode-specific state
/// machine logic to an active <see cref="IMotionModeEvaluator"/>.
/// </summary>
public sealed class MotionPreviewEvaluator
{
    private MotionPreviewKind kind = MotionPreviewKind.None;
    private IMotionModeEvaluator activeEvaluator = new NoneMotionEvaluator();
    private ArchiveContextMovePointResolver movePointResolver;

    public MotionPreviewKind Kind => kind;

    public IMotionModeEvaluator ActiveEvaluator => activeEvaluator;

    public double LocalFrameCounter
    {
        get => activeEvaluator.LocalFrameCounter;
        set => activeEvaluator.LocalFrameCounter = value;
    }

    public void ConfigureNone()
    {
        kind = MotionPreviewKind.None;
        if (activeEvaluator is not NoneMotionEvaluator)
        {
            double frameCounter = activeEvaluator.LocalFrameCounter;
            activeEvaluator = new NoneMotionEvaluator { LocalFrameCounter = frameCounter };
        }
    }

    public void ConfigureExtendRetract(
        Vector3 retractPosition,
        Vector3 extendDelta,
        float extendTime,
        float extendWaitTime,
        float retractTime,
        float retractWaitTime)
    {
        kind = MotionPreviewKind.ExtendRetract;
        if (activeEvaluator is ExtendRetractMotionEvaluator extendRetract)
        {
            extendRetract.Configure(retractPosition, extendDelta, extendTime, extendWaitTime, retractTime, retractWaitTime);
        }
        else
        {
            double frameCounter = activeEvaluator.LocalFrameCounter;
            activeEvaluator = new ExtendRetractMotionEvaluator(
                retractPosition,
                extendDelta,
                extendTime,
                extendWaitTime,
                retractTime,
                retractWaitTime)
            {
                LocalFrameCounter = frameCounter
            };
        }
    }

    public void ConfigureOrbit(float width, float height, float period)
    {
        kind = MotionPreviewKind.Orbit;
        if (activeEvaluator is OrbitMotionEvaluator orbit)
        {
            orbit.Configure(width, height, period);
        }
        else
        {
            double frameCounter = activeEvaluator.LocalFrameCounter;
            activeEvaluator = new OrbitMotionEvaluator(width, height, period)
            {
                LocalFrameCounter = frameCounter
            };
        }
    }

    public void ConfigureMovePoint(uint movePointId, float speed, Vector3 initialPosition)
    {
        kind = MotionPreviewKind.MovePoint;
        if (activeEvaluator is MovePointMotionEvaluator movePoint)
        {
            movePoint.Configure(movePointId, speed, initialPosition);
        }
        else
        {
            double frameCounter = activeEvaluator.LocalFrameCounter;
            activeEvaluator = new MovePointMotionEvaluator(movePointId, speed, initialPosition, movePointResolver)
            {
                LocalFrameCounter = frameCounter
            };
        }
    }

    public void SetMovePointInitialPosition(Vector3 initialPosition)
    {
        if (activeEvaluator is MovePointMotionEvaluator movePoint)
            movePoint.SetInitialPosition(initialPosition);
    }

    public void ConfigureMechanism(
        EMovementType movementType,
        EMechanismFlags loopMode,
        Axis slideAxis,
        float slideDistance,
        float slideTime,
        float slideAccelTime,
        float slideDecelTime,
        Axis rotateAxis,
        float rotateDistanceDegrees,
        float rotateTime,
        float rotateAccelTime,
        float rotateDecelTime,
        float retractDelay,
        float postRetractDelay)
    {
        kind = MotionPreviewKind.Mechanism;
        if (activeEvaluator is MechanismMotionEvaluator mechanism)
        {
            mechanism.Configure(
                movementType,
                loopMode,
                slideAxis,
                slideDistance,
                slideTime,
                slideAccelTime,
                slideDecelTime,
                rotateAxis,
                rotateDistanceDegrees,
                rotateTime,
                rotateAccelTime,
                rotateDecelTime,
                retractDelay,
                postRetractDelay);
        }
        else
        {
            double frameCounter = activeEvaluator.LocalFrameCounter;
            activeEvaluator = new MechanismMotionEvaluator(
                movementType,
                loopMode,
                slideAxis,
                slideDistance,
                slideTime,
                slideAccelTime,
                slideDecelTime,
                rotateAxis,
                rotateDistanceDegrees,
                rotateTime,
                rotateAccelTime,
                rotateDecelTime,
                retractDelay,
                postRetractDelay)
            {
                LocalFrameCounter = frameCounter
            };
        }
    }

    public void ConfigurePendulum(float length, float rangeRadians, float period)
    {
        kind = MotionPreviewKind.Pendulum;
        if (activeEvaluator is PendulumMotionEvaluator pendulum)
        {
            pendulum.Configure(length, rangeRadians, period);
        }
        else
        {
            double frameCounter = activeEvaluator.LocalFrameCounter;
            activeEvaluator = new PendulumMotionEvaluator(length, rangeRadians, period)
            {
                LocalFrameCounter = frameCounter
            };
        }
    }

    public void Reset(IArchiveContext archiveContext = null)
    {
        if (activeEvaluator is MovePointMotionEvaluator movePoint)
        {
            IArchiveContext resolvedContext = archiveContext ?? AssetServices.ArchiveContext;
            if (movePointResolver == null)
                movePointResolver = new ArchiveContextMovePointResolver(resolvedContext);
            else
                movePointResolver.ArchiveContext = resolvedContext;

            movePoint.SetResolver(movePointResolver);
        }

        activeEvaluator.Reset();
    }

    public void Reset(IMovePointResolver resolver)
    {
        if (activeEvaluator is MovePointMotionEvaluator movePoint)
            movePoint.SetResolver(resolver);

        activeEvaluator.Reset();
    }

    public void Update(double frames) => activeEvaluator.Update(frames);

    public void RestartLoop(float loopLength)
    {
        activeEvaluator.LocalFrameCounter = MotionPreviewMath.RestartLoop(activeEvaluator.LocalFrameCounter, loopLength);
    }

    public Matrix PlatLocalTranslation() => activeEvaluator.PlatLocalTranslation();

    public Matrix PlatLocalRotation() => activeEvaluator.PlatLocalRotation();

    public static bool TryResolveMovePoint(IArchiveContext context, uint assetId, out ResolvedMovePoint movePoint) =>
        ArchiveContextMovePointResolver.TryResolveMovePoint(context, assetId, out movePoint);
}
