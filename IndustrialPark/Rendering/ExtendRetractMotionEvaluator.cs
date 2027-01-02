using IndustrialPark.Assets;
using SharpDX;

namespace IndustrialPark.Rendering;

public sealed class ExtendRetractMotionEvaluator : IMotionModeEvaluator
{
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

    public ExtendRetractMotionEvaluator()
    {
    }

    public ExtendRetractMotionEvaluator(
        Vector3 retractPosition,
        Vector3 extendDelta,
        float extendTime,
        float extendWaitTime,
        float retractTime,
        float retractWaitTime)
    {
        Configure(retractPosition, extendDelta, extendTime, extendWaitTime, retractTime, retractWaitTime);
    }

    public double LocalFrameCounter { get; set; } = -1;

    public void Configure(
        Vector3 retractPosition,
        Vector3 extendDelta,
        float extendTime,
        float extendWaitTime,
        float retractTime,
        float retractWaitTime)
    {
        this.retractPosition = retractPosition;
        this.extendDelta = extendDelta;
        this.extendTime = extendTime;
        this.extendWaitTime = extendWaitTime;
        this.retractTime = retractTime;
        this.retractWaitTime = retractWaitTime;
    }

    public void Reset()
    {
        currentMovementAction = CurrentMovementAction.StartWait;
        float safeRetractWait = MotionPreviewMath.SanitizeNonNegativeFinite(retractWaitTime);
        float safeExtend = MotionPreviewMath.SanitizeNonNegativeFinite(extendTime);
        float safeExtendWait = MotionPreviewMath.SanitizeNonNegativeFinite(extendWaitTime);
        float safeRetract = MotionPreviewMath.SanitizeNonNegativeFinite(retractTime);

        startWaitRange = 60f * safeRetractWait;
        goingRange = startWaitRange + 60f * safeExtend;
        endWaitRange = goingRange + 60f * safeExtendWait;
        goingBackRange = endWaitRange + 60f * safeRetract;
        LocalFrameCounter = -1;
    }

    public void Update(double frames)
    {
        if (double.IsFinite(frames))
            LocalFrameCounter += frames;
    }

    public Matrix PlatLocalTranslation()
    {
        if (!MotionPreviewMath.IsFinite(retractPosition) || !MotionPreviewMath.IsFinite(extendDelta))
            return Matrix.Identity;

        float translationMultiplier = 0f;

        switch (currentMovementAction)
        {
            case CurrentMovementAction.StartWait:
                if (LocalFrameCounter >= startWaitRange)
                    currentMovementAction = CurrentMovementAction.Going;
                break;

            case CurrentMovementAction.Going:
                if (!float.IsFinite(extendTime) || extendTime <= 0f)
                {
                    currentMovementAction = CurrentMovementAction.StartWait;
                    break;
                }
                translationMultiplier = (float)((LocalFrameCounter - startWaitRange) / (60.0 * extendTime));
                if (LocalFrameCounter >= goingRange)
                    currentMovementAction = CurrentMovementAction.EndWait;
                break;

            case CurrentMovementAction.EndWait:
                translationMultiplier = 1f;
                if (LocalFrameCounter >= endWaitRange)
                    currentMovementAction = CurrentMovementAction.GoingBack;
                break;

            case CurrentMovementAction.GoingBack:
                if (!float.IsFinite(retractTime) || retractTime <= 0f)
                {
                    currentMovementAction = CurrentMovementAction.StartWait;
                    break;
                }
                translationMultiplier = 1f - (float)((LocalFrameCounter - endWaitRange) / (60.0 * retractTime));
                if (LocalFrameCounter >= goingBackRange)
                {
                    currentMovementAction = CurrentMovementAction.StartWait;
                    LocalFrameCounter = MotionPreviewMath.RestartLoop(LocalFrameCounter, goingBackRange);
                }
                break;

            default:
                Reset();
                break;
        }

        translationMultiplier = float.IsFinite(translationMultiplier)
            ? MathUtil.Clamp(translationMultiplier, 0f, 1f)
            : 0f;

        return Matrix.Translation(
            retractPosition.X + extendDelta.X * translationMultiplier,
            retractPosition.Y + extendDelta.Y * translationMultiplier,
            retractPosition.Z + extendDelta.Z * translationMultiplier);
    }

    public Matrix PlatLocalRotation() => Matrix.Identity;
}
