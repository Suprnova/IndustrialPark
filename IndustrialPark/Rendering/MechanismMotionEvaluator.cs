using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark.Rendering;

public sealed class MechanismMotionEvaluator : IMotionModeEvaluator
{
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
    private CurrentMovementAction currentMovementAction;
    private int amountOfMovementsPerformed;
    private float slideMovementMultiplier;
    private float rotationMovementMultiplier;

    public MechanismMotionEvaluator()
    {
    }

    public MechanismMotionEvaluator(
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
        Configure(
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

    public double LocalFrameCounter { get; set; } = -1;

    public void Configure(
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

    public void Reset()
    {
        currentMovementAction = CurrentMovementAction.StartWait;
        amountOfMovementsPerformed = 0;
        slideMovementMultiplier = 0f;
        rotationMovementMultiplier = 0f;
        LocalFrameCounter = -1;
    }

    public void Update(double frames)
    {
        if (!double.IsFinite(frames))
            return;

        LocalFrameCounter += frames;
        UpdateMechanism();
    }

    public Matrix PlatLocalTranslation()
    {
        if (!HasSlide)
            return Matrix.Identity;

        float distance = slideMovementMultiplier * slideDistance;
        if (!float.IsFinite(distance))
            return Matrix.Identity;

        return slideAxis switch
        {
            Axis.X => Matrix.Translation(distance, 0f, 0f),
            Axis.Y => Matrix.Translation(0f, distance, 0f),
            Axis.Z => Matrix.Translation(0f, 0f, distance),
            _ => Matrix.Identity,
        };
    }

    public Matrix PlatLocalRotation()
    {
        if (!HasRotation)
            return Matrix.Identity;

        float angle = rotationMovementMultiplier * MathUtil.DegreesToRadians(rotateDistanceDegrees);
        if (!float.IsFinite(angle))
            return Matrix.Identity;

        return rotateAxis switch
        {
            Axis.X => Matrix.RotationX(angle),
            Axis.Y => Matrix.RotationY(angle),
            Axis.Z => Matrix.RotationZ(angle),
            _ => Matrix.Identity,
        };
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

    private float SafeSlideTime => MotionPreviewMath.SanitizeNonNegativeFinite(slideTime);
    private float SafeRotateTime => MotionPreviewMath.SanitizeNonNegativeFinite(rotateTime);

    private float MechanismMovementDuration => mechanismMovementType switch
    {
        EMovementType.Slide => SafeSlideTime,
        EMovementType.Rotate => SafeRotateTime,
        EMovementType.SlideAndRotate => Math.Max(SafeSlideTime, SafeRotateTime),
        EMovementType.SlideThenRotate => SafeSlideTime + SafeRotateTime,
        EMovementType.RotateThenSlide => SafeRotateTime + SafeSlideTime,
        _ => 0f,
    };

    private float MechanismStartWaitRange => 60f * MotionPreviewMath.SanitizeNonNegativeFinite(postRetractDelay);
    private float MechanismGoingRange => MechanismStartWaitRange + 60f * MechanismMovementDuration;
    private float MechanismEndWaitRange => MechanismGoingRange + 60f * MotionPreviewMath.SanitizeNonNegativeFinite(retractDelay);
    private float MechanismGoingBackRange => MechanismEndWaitRange + 60f * MechanismMovementDuration;

    private static float CalculateMovementProgress(float time, float duration, float accelTime, float decelTime)
    {
        if (!float.IsFinite(duration) || duration <= 0f)
            return 1f;

        if (!float.IsFinite(time))
            return 0f;

        time = Math.Max(0f, Math.Min(time, duration));

        accelTime = MotionPreviewMath.SanitizeNonNegativeFinite(accelTime);
        decelTime = MotionPreviewMath.SanitizeNonNegativeFinite(decelTime);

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
            EMovementType.RotateThenSlide => CalculateMovementProgress(time - SafeRotateTime, slideTime, slideAccelTime, slideDecelTime),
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
            EMovementType.SlideThenRotate => CalculateMovementProgress(time - SafeSlideTime, rotateTime, rotateAccelTime, rotateDecelTime),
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
                if (LocalFrameCounter >= MechanismStartWaitRange)
                    currentMovementAction = CurrentMovementAction.Going;
                break;

            case CurrentMovementAction.Going:
            {
                float movementTime = Math.Max(0f, (float)(LocalFrameCounter - MechanismStartWaitRange) / 60f);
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

                if (LocalFrameCounter >= MechanismGoingRange)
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
                        LocalFrameCounter = MotionPreviewMath.RestartLoop(LocalFrameCounter, MechanismGoingRange);
                        currentMovementAction = CurrentMovementAction.StartWait;
                    }
                }
                break;
            }

            case CurrentMovementAction.EndWait:
                slideMovementMultiplier = HasSlide ? 1f : 0f;
                rotationMovementMultiplier = HasRotation ? 1f : 0f;
                if (LocalFrameCounter >= MechanismEndWaitRange)
                    currentMovementAction = CurrentMovementAction.GoingBack;
                break;

            case CurrentMovementAction.GoingBack:
            {
                float movementTime = Math.Max(0f, (float)(LocalFrameCounter - MechanismEndWaitRange) / 60f);
                float slideProgress = GetSlideProgress(movementTime);
                float rotationProgress = GetRotationProgress(movementTime);
                slideMovementMultiplier = HasSlide ? 1f - slideProgress : 0f;
                rotationMovementMultiplier = HasRotation ? 1f - rotationProgress : 0f;
                if (LocalFrameCounter >= MechanismGoingBackRange)
                {
                    slideMovementMultiplier = 0f;
                    rotationMovementMultiplier = 0f;
                    amountOfMovementsPerformed = 0;
                    LocalFrameCounter = MotionPreviewMath.RestartLoop(LocalFrameCounter, MechanismGoingBackRange);
                    currentMovementAction = CurrentMovementAction.StartWait;
                }
                break;
            }
        }
    }
}
