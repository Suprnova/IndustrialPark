using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark;

public readonly struct ResolvedMovePoint
{
    public Vector3 Position { get; }
    public float Delay { get; }
    public uint FirstNextMovePointId { get; }
    public bool HasNextMovePoint { get; }

    public ResolvedMovePoint(Vector3 position, float delay, uint firstNextMovePointId, bool hasNextMovePoint)
    {
        Position = position;
        Delay = delay;
        FirstNextMovePointId = firstNextMovePointId;
        HasNextMovePoint = hasNextMovePoint;
    }
}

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
/// Backend-agnostic motion preview state machine shared by legacy <see cref="Motion"/> subclasses
/// and EvilHop motion/platform entity render adapters.
/// </summary>
public sealed class MotionPreviewEvaluator
{
    private MotionPreviewKind kind;
    private double localFrameCounter = -1;

    // ExtendRetract parameters & state
    private Vector3 retractPosition;
    private Vector3 extendDelta;
    private float extendTime;
    private float extendWaitTime;
    private float retractTime;
    private float retractWaitTime;
    private CurrentMovementAction currentMovementAction;
    private float startWaitRange;
    private float goingRange;
    private float endWaitRange;
    private float goingBackRange;

    // Orbit parameters
    private float orbitWidth;
    private float orbitHeight;
    private float orbitPeriod;

    // MovePoint parameters & state
    private uint movePointId;
    private float movePointSpeed;
    private Vector3 movePointInitialPosition;
    private IArchiveContext archiveContext;
    private bool hasCurrentMovePoint;
    private ResolvedMovePoint currentMovePoint;
    private Vector3 oldPosition;
    private Vector3 targetPosition;
    private double delay;

    // Mechanism parameters & state
    private EMovementType mechanismMovementType;
    private EMechanismFlags mechanismLoopMode;
    private Axis slideAxis;
    private float slideDistance;
    private float slideTime;
    private float slideAccelTime;
    private float slideDecelTime;
    private Axis rotateAxis;
    private float rotateDistanceDegrees;
    private float rotateTime;
    private float rotateAccelTime;
    private float rotateDecelTime;
    private float retractDelay;
    private float postRetractDelay;
    private int amountOfMovementsPerformed;
    private float slideMovementMultiplier;
    private float rotationMovementMultiplier;

    // Pendulum parameters & state
    private float pendulumLength;
    private float pendulumRangeRadians;
    private float pendulumPeriod;
    private float pendulumSpeed;
    private float pendulumAngle;
    private bool pendulumComingBack;

    public MotionPreviewKind Kind => kind;

    public double LocalFrameCounter
    {
        get => localFrameCounter;
        set => localFrameCounter = value;
    }

    public void ConfigureNone()
    {
        kind = MotionPreviewKind.None;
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
        this.retractPosition = retractPosition;
        this.extendDelta = extendDelta;
        this.extendTime = extendTime;
        this.extendWaitTime = extendWaitTime;
        this.retractTime = retractTime;
        this.retractWaitTime = retractWaitTime;
    }

    public void ConfigureOrbit(float width, float height, float period)
    {
        kind = MotionPreviewKind.Orbit;
        orbitWidth = width;
        orbitHeight = height;
        orbitPeriod = period;
    }

    public void ConfigureMovePoint(uint movePointId, float speed, Vector3 initialPosition)
    {
        kind = MotionPreviewKind.MovePoint;
        this.movePointId = movePointId;
        movePointSpeed = speed;
        movePointInitialPosition = initialPosition;
    }

    public void SetMovePointInitialPosition(Vector3 initialPosition)
    {
        movePointInitialPosition = initialPosition;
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
        mechanismMovementType = movementType;
        mechanismLoopMode = loopMode;
        this.slideAxis = slideAxis;
        this.slideDistance = slideDistance;
        this.slideTime = slideTime;
        this.slideAccelTime = slideAccelTime;
        this.slideDecelTime = slideDecelTime;
        this.rotateAxis = rotateAxis;
        this.rotateDistanceDegrees = rotateDistanceDegrees;
        this.rotateTime = rotateTime;
        this.rotateAccelTime = rotateAccelTime;
        this.rotateDecelTime = rotateDecelTime;
        this.retractDelay = retractDelay;
        this.postRetractDelay = postRetractDelay;
    }

    public void ConfigurePendulum(float length, float rangeRadians, float period)
    {
        kind = MotionPreviewKind.Pendulum;
        pendulumLength = length;
        pendulumRangeRadians = rangeRadians;
        pendulumPeriod = period;
    }

    public void Reset(IArchiveContext archiveContext = null)
    {
        switch (kind)
        {
            case MotionPreviewKind.ExtendRetract:
                currentMovementAction = CurrentMovementAction.StartWait;
                startWaitRange = 60f * retractWaitTime;
                goingRange = startWaitRange + 60f * extendTime;
                endWaitRange = goingRange + 60f * extendWaitTime;
                goingBackRange = endWaitRange + 60f * retractTime;
                break;

            case MotionPreviewKind.MovePoint:
                this.archiveContext = archiveContext ?? AssetServices.ArchiveContext;
                if (TryResolveMovePoint(this.archiveContext, movePointId, out var resolved))
                {
                    hasCurrentMovePoint = true;
                    currentMovePoint = resolved;
                    delay = resolved.Delay * 60;
                    targetPosition = resolved.Position;
                    oldPosition = targetPosition;
                }
                else
                {
                    hasCurrentMovePoint = false;
                    currentMovePoint = default;
                    delay = 0;
                    oldPosition = movePointInitialPosition;
                    targetPosition = movePointInitialPosition;
                }
                break;

            case MotionPreviewKind.Mechanism:
                currentMovementAction = CurrentMovementAction.StartWait;
                amountOfMovementsPerformed = 0;
                slideMovementMultiplier = 0f;
                rotationMovementMultiplier = 0f;
                break;

            case MotionPreviewKind.Pendulum:
                pendulumSpeed = 2f * pendulumRangeRadians / (pendulumPeriod * 30f);
                pendulumAngle = -pendulumRangeRadians;
                pendulumComingBack = false;
                break;
        }

        localFrameCounter = -1;
    }

    public void Update(double frames)
    {
        switch (kind)
        {
            case MotionPreviewKind.MovePoint:
                if (delay > 0)
                    delay -= frames;
                else
                    localFrameCounter += frames;
                break;

            case MotionPreviewKind.Mechanism:
                localFrameCounter += frames;
                UpdateMechanism();
                break;

            default:
                localFrameCounter += frames;
                break;
        }
    }

    public void RestartLoop(float loopLength)
    {
        localFrameCounter = loopLength > 0 ? Math.Max(0, localFrameCounter - loopLength) : 0;
    }

    public Matrix PlatLocalTranslation() =>
        kind switch
        {
            MotionPreviewKind.ExtendRetract => ComputeExtendRetractTranslation(),
            MotionPreviewKind.Orbit => ComputeOrbitTranslation(),
            MotionPreviewKind.MovePoint => ComputeMovePointTranslation(),
            MotionPreviewKind.Mechanism => ComputeMechanismTranslation(),
            _ => Matrix.Identity,
        };

    public Matrix PlatLocalRotation() =>
        kind switch
        {
            MotionPreviewKind.Mechanism => ComputeMechanismRotation(),
            MotionPreviewKind.Pendulum => ComputePendulumRotation(),
            _ => Matrix.Identity,
        };

    public static bool TryResolveMovePoint(IArchiveContext context, uint assetId, out ResolvedMovePoint movePoint)
    {
        movePoint = default;
        if (assetId == 0)
            return false;

        context ??= AssetServices.ArchiveContext;
        if (context == null)
            return false;

        if (context.TryGetHost(assetId, out AssetHost host) && host != null)
        {
            if (host.IsEvilHopBacked && host.EvilHopAsset is MovePointAsset evilMvpt)
            {
                bool hasNext = evilMvpt.SiblingIds != null && evilMvpt.SiblingIds.Count > 0;
                uint nextId = hasNext ? evilMvpt.SiblingIds[0].Value : 0u;
                movePoint = new ResolvedMovePoint(
                    new Vector3(evilMvpt.Position.X, evilMvpt.Position.Y, evilMvpt.Position.Z),
                    evilMvpt.Delay,
                    nextId,
                    hasNext);
                return true;
            }

            if (!host.IsEvilHopBacked && host.LegacyAsset is AssetMVPT legacyFromHost)
            {
                bool hasNext = legacyFromHost.NextMovePoints != null && legacyFromHost.NextMovePoints.Length > 0;
                uint nextId = hasNext ? (uint)legacyFromHost.NextMovePoints[0] : 0u;
                movePoint = new ResolvedMovePoint(
                    new Vector3(legacyFromHost.PositionX, legacyFromHost.PositionY, legacyFromHost.PositionZ),
                    legacyFromHost.Delay,
                    nextId,
                    hasNext);
                return true;
            }
        }

        if (context.TryGetAsset(assetId, out var asset) && asset is AssetMVPT legacyMvpt)
        {
            bool hasNext = legacyMvpt.NextMovePoints != null && legacyMvpt.NextMovePoints.Length > 0;
            uint nextId = hasNext ? (uint)legacyMvpt.NextMovePoints[0] : 0u;
            movePoint = new ResolvedMovePoint(
                new Vector3(legacyMvpt.PositionX, legacyMvpt.PositionY, legacyMvpt.PositionZ),
                legacyMvpt.Delay,
                nextId,
                hasNext);
            return true;
        }

        return false;
    }

    private Matrix ComputeExtendRetractTranslation()
    {
        float translationMultiplier = 0;

        switch (currentMovementAction)
        {
            case CurrentMovementAction.StartWait:
                if (localFrameCounter >= startWaitRange)
                    currentMovementAction = CurrentMovementAction.Going;
                break;

            case CurrentMovementAction.Going:
                if (extendTime == 0)
                {
                    currentMovementAction = CurrentMovementAction.StartWait;
                    break;
                }
                translationMultiplier = (float)((localFrameCounter - startWaitRange) / (60 * extendTime));
                if (localFrameCounter >= goingRange)
                    currentMovementAction = CurrentMovementAction.EndWait;
                break;

            case CurrentMovementAction.EndWait:
                translationMultiplier = 1;
                if (localFrameCounter >= endWaitRange)
                    currentMovementAction = CurrentMovementAction.GoingBack;
                break;

            case CurrentMovementAction.GoingBack:
                if (retractTime == 0)
                {
                    currentMovementAction = CurrentMovementAction.StartWait;
                    break;
                }
                translationMultiplier = 1 - (float)((localFrameCounter - endWaitRange) / (60 * retractTime));
                if (localFrameCounter >= goingBackRange)
                {
                    currentMovementAction = CurrentMovementAction.StartWait;
                    RestartLoop(goingBackRange);
                }
                break;

            default:
                Reset();
                break;
        }

        return Matrix.Translation(
            retractPosition.X + extendDelta.X * translationMultiplier,
            retractPosition.Y + extendDelta.Y * translationMultiplier,
            retractPosition.Z + extendDelta.Z * translationMultiplier);
    }

    private Matrix ComputeOrbitTranslation()
    {
        var param = MathUtil.Pi + localFrameCounter * MathUtil.TwoPi / (orbitPeriod * 60);

        return Matrix.Translation(
            orbitWidth + orbitWidth * (float)Math.Cos(param),
            0,
            orbitHeight * (float)Math.Sin(param));
    }

    private Matrix ComputeMovePointTranslation()
    {
        if (delay <= 0 && hasCurrentMovePoint)
        {
            float distance = Vector3.Distance(oldPosition, targetPosition);
            float speedPerFrame = Math.Abs(movePointSpeed) / 60f;
            float t = distance <= 0f || speedPerFrame <= 0f
                ? 1f
                : (float)Math.Min(1.0, localFrameCounter / (distance / speedPerFrame));
            Vector3 newPosition = Vector3.Lerp(oldPosition, targetPosition, t);

            if (Vector3.Distance(newPosition, targetPosition) < 0.05f)
            {
                localFrameCounter = 0;
                oldPosition = targetPosition;

                if (currentMovePoint.HasNextMovePoint &&
                    TryResolveMovePoint(archiveContext, currentMovePoint.FirstNextMovePointId, out var nextMovePoint))
                {
                    currentMovePoint = nextMovePoint;
                    targetPosition = nextMovePoint.Position;
                    delay = nextMovePoint.Delay * 60;
                }
                else
                {
                    Reset(archiveContext);
                }
            }

            return Matrix.Translation(newPosition);
        }

        return Matrix.Translation(oldPosition);
    }

    private bool HasSlide =>
        mechanismMovementType == EMovementType.Slide ||
        mechanismMovementType == EMovementType.SlideAndRotate ||
        mechanismMovementType == EMovementType.SlideThenRotate ||
        mechanismMovementType == EMovementType.RotateThenSlide;

    private bool HasRotation =>
        mechanismMovementType == EMovementType.Rotate ||
        mechanismMovementType == EMovementType.SlideAndRotate ||
        mechanismMovementType == EMovementType.SlideThenRotate ||
        mechanismMovementType == EMovementType.RotateThenSlide;

    private bool ReturnsToStart => ((int)mechanismLoopMode & (int)EMechanismFlags.ReturnToStart) != 0;
    private bool DontLoop => ((int)mechanismLoopMode & (int)EMechanismFlags.DontLoop) != 0;

    private float MechanismMovementDuration => mechanismMovementType switch
    {
        EMovementType.Slide => slideTime,
        EMovementType.Rotate => rotateTime,
        EMovementType.SlideAndRotate => Math.Max(slideTime, rotateTime),
        EMovementType.SlideThenRotate => slideTime + rotateTime,
        EMovementType.RotateThenSlide => rotateTime + slideTime,
        _ => 0f,
    };

    private float MechanismStartWaitRange => 60f * postRetractDelay;
    private float MechanismGoingRange => MechanismStartWaitRange + 60f * MechanismMovementDuration;
    private float MechanismEndWaitRange => MechanismGoingRange + 60f * retractDelay;
    private float MechanismGoingBackRange => MechanismEndWaitRange + 60f * MechanismMovementDuration;

    private static float CalculateMovementProgress(float time, float duration, float accelTime, float decelTime)
    {
        if (duration <= 0f)
            return 1f;

        time = Math.Max(0f, Math.Min(time, duration));

        accelTime = Math.Max(0f, accelTime);
        decelTime = Math.Max(0f, decelTime);

        if (accelTime + decelTime > duration)
        {
            float total = accelTime + decelTime;
            if (total > 0f)
            {
                float scale = duration / total;
                accelTime *= scale;
                decelTime *= scale;
            }
        }

        float cruiseTime = duration - accelTime - decelTime;

        if (accelTime <= 0f && decelTime <= 0f)
            return time / duration;

        float denominator = cruiseTime + (accelTime + decelTime) * 0.5f;
        if (denominator <= 0f)
            return time / duration;

        float peakVelocity = 1f / denominator;

        if (accelTime > 0f && time < accelTime)
        {
            float acceleration = peakVelocity / accelTime;
            return 0.5f * acceleration * time * time;
        }

        float accelerationDistance = 0.5f * peakVelocity * accelTime;

        if (time < accelTime + cruiseTime)
            return accelerationDistance + peakVelocity * (time - accelTime);

        if (decelTime > 0f)
        {
            float decelerationTime = time - accelTime - cruiseTime;
            float cruiseDistance = peakVelocity * cruiseTime;
            float decelerationStartDistance = accelerationDistance + cruiseDistance;
            float deceleration = peakVelocity / decelTime;
            return Math.Min(1f, decelerationStartDistance + peakVelocity * decelerationTime - 0.5f * deceleration * decelerationTime * decelerationTime);
        }
        return Math.Min(1f, accelerationDistance + peakVelocity * cruiseTime);
    }

    private float GetSlideProgress(float time)
    {
        if (!HasSlide)
            return 0f;
        return mechanismMovementType switch
        {
            EMovementType.Slide or EMovementType.SlideAndRotate => CalculateMovementProgress(time, slideTime, slideAccelTime, slideDecelTime),
            EMovementType.SlideThenRotate => CalculateMovementProgress(time, slideTime, slideAccelTime, slideDecelTime),
            EMovementType.RotateThenSlide => CalculateMovementProgress(time - rotateTime, slideTime, slideAccelTime, slideDecelTime),
            _ => 0f,
        };
    }

    private float GetRotationProgress(float time)
    {
        if (!HasRotation)
            return 0f;
        return mechanismMovementType switch
        {
            EMovementType.Rotate or EMovementType.SlideAndRotate => CalculateMovementProgress(time, rotateTime, rotateAccelTime, rotateDecelTime),
            EMovementType.SlideThenRotate => CalculateMovementProgress(time - slideTime, rotateTime, rotateAccelTime, rotateDecelTime),
            EMovementType.RotateThenSlide => CalculateMovementProgress(time, rotateTime, rotateAccelTime, rotateDecelTime),
            _ => 0f,
        };
    }

    private void UpdateMechanism()
    {
        switch (currentMovementAction)
        {
            case CurrentMovementAction.StartWait:
                slideMovementMultiplier = HasSlide ? amountOfMovementsPerformed : 0f;
                rotationMovementMultiplier = HasRotation ? amountOfMovementsPerformed : 0f;
                if (localFrameCounter >= MechanismStartWaitRange)
                    currentMovementAction = CurrentMovementAction.Going;
                break;
            case CurrentMovementAction.Going:
            {
                float movementTime = Math.Max(0f, (float)(localFrameCounter - MechanismStartWaitRange) / 60f);
                float slideProgress = GetSlideProgress(movementTime);
                float rotationProgress = GetRotationProgress(movementTime);
                float movementOffset = amountOfMovementsPerformed;
                if (ReturnsToStart)
                {
                    slideMovementMultiplier = HasSlide ? slideProgress : 0f;
                    rotationMovementMultiplier = HasRotation ? rotationProgress : 0f;
                }
                else
                {
                    slideMovementMultiplier = HasSlide ? movementOffset + slideProgress : 0f;
                    rotationMovementMultiplier = HasRotation ? movementOffset + rotationProgress : 0f;
                }
                if (localFrameCounter >= MechanismGoingRange)
                {
                    if (ReturnsToStart)
                    {
                        slideMovementMultiplier = HasSlide ? 1f : 0f;
                        rotationMovementMultiplier = HasRotation ? 1f : 0f;
                        currentMovementAction = CurrentMovementAction.EndWait;
                    }
                    else
                    {
                        if (!DontLoop)
                            amountOfMovementsPerformed++;
                        slideMovementMultiplier = HasSlide ? amountOfMovementsPerformed : 0f;
                        rotationMovementMultiplier = HasRotation ? amountOfMovementsPerformed : 0f;
                        RestartLoop(MechanismGoingRange);
                        currentMovementAction = CurrentMovementAction.StartWait;
                    }
                }
                break;
            }
            case CurrentMovementAction.EndWait:
                slideMovementMultiplier = HasSlide ? 1f : 0f;
                rotationMovementMultiplier = HasRotation ? 1f : 0f;
                if (localFrameCounter >= MechanismEndWaitRange)
                    currentMovementAction = CurrentMovementAction.GoingBack;
                break;
            case CurrentMovementAction.GoingBack:
            {
                float movementTime = Math.Max(0f, (float)(localFrameCounter - MechanismEndWaitRange) / 60f);
                float slideProgress = GetSlideProgress(movementTime);
                float rotationProgress = GetRotationProgress(movementTime);
                slideMovementMultiplier = HasSlide ? 1f - slideProgress : 0f;
                rotationMovementMultiplier = HasRotation ? 1f - rotationProgress : 0f;
                if (localFrameCounter >= MechanismGoingBackRange)
                {
                    slideMovementMultiplier = 0f;
                    rotationMovementMultiplier = 0f;
                    amountOfMovementsPerformed = 0;
                    RestartLoop(MechanismGoingBackRange);
                    currentMovementAction = CurrentMovementAction.StartWait;
                }
                break;
            }
        }
    }

    private Matrix ComputeMechanismTranslation()
    {
        if (!HasSlide)
            return Matrix.Identity;
        float distance = slideMovementMultiplier * slideDistance;
        return slideAxis switch
        {
            Axis.X => Matrix.Translation(distance, 0f, 0f),
            Axis.Y => Matrix.Translation(0f, distance, 0f),
            Axis.Z => Matrix.Translation(0f, 0f, distance),
            _ => Matrix.Identity,
        };
    }

    private Matrix ComputeMechanismRotation()
    {
        if (!HasRotation)
            return Matrix.Identity;
        float angle = rotationMovementMultiplier * MathUtil.DegreesToRadians(rotateDistanceDegrees);
        return rotateAxis switch
        {
            Axis.X => Matrix.RotationX(angle),
            Axis.Y => Matrix.RotationY(angle),
            Axis.Z => Matrix.RotationZ(angle),
            _ => Matrix.Identity,
        };
    }

    private Matrix ComputePendulumRotation()
    {
        if (localFrameCounter >= (pendulumPeriod * 30))
        {
            RestartLoop(pendulumPeriod * 30);
            pendulumComingBack = !pendulumComingBack;
        }

        pendulumAngle = (pendulumComingBack ? 1 : -1) * (pendulumRangeRadians - (float)localFrameCounter * pendulumSpeed);

        return Matrix.Translation(0, -pendulumLength, 0) *
            Matrix.RotationZ(pendulumAngle) *
            Matrix.Translation(0, pendulumLength, 0);
    }
}
