using SharpDX;

namespace IndustrialPark.Rendering;

public sealed class PendulumMotionEvaluator : IMotionModeEvaluator
{
    private float pendulumLength;
    private float pendulumRangeRadians;
    private float pendulumPeriod;
    private float pendulumSpeed;
    private float pendulumAngle;
    private bool pendulumComingBack;

    public PendulumMotionEvaluator()
    {
    }

    public PendulumMotionEvaluator(float length, float rangeRadians, float period)
    {
        Configure(length, rangeRadians, period);
        Reset();
    }

    public double LocalFrameCounter { get; set; } = -1;

    public void Configure(float length, float rangeRadians, float period)
    {
        pendulumLength = length;
        pendulumRangeRadians = rangeRadians;
        pendulumPeriod = period;
    }

    public void Reset()
    {
        float halfPeriodFrames = pendulumPeriod * 30f;
        if (float.IsFinite(pendulumPeriod) && pendulumPeriod > 0f &&
            float.IsFinite(halfPeriodFrames) && halfPeriodFrames > 0f &&
            float.IsFinite(pendulumRangeRadians))
        {
            float computedSpeed = 2f * pendulumRangeRadians / halfPeriodFrames;
            pendulumSpeed = float.IsFinite(computedSpeed) ? computedSpeed : 0f;
            pendulumAngle = -pendulumRangeRadians;
        }
        else
        {
            pendulumSpeed = 0f;
            pendulumAngle = 0f;
        }

        pendulumComingBack = false;
        LocalFrameCounter = -1;
    }

    public void Update(double frames)
    {
        if (double.IsFinite(frames))
            LocalFrameCounter += frames;
    }

    public Matrix PlatLocalTranslation() => Matrix.Identity;

    public Matrix PlatLocalRotation()
    {
        float halfPeriodFrames = pendulumPeriod * 30f;
        if (!float.IsFinite(pendulumPeriod) || pendulumPeriod <= 0f ||
            !float.IsFinite(halfPeriodFrames) || halfPeriodFrames <= 0f ||
            !float.IsFinite(pendulumLength) || !float.IsFinite(pendulumRangeRadians) ||
            !float.IsFinite(pendulumSpeed) || !double.IsFinite(LocalFrameCounter))
        {
            return Matrix.Identity;
        }

        if (LocalFrameCounter >= halfPeriodFrames)
        {
            LocalFrameCounter = MotionPreviewMath.RestartLoop(LocalFrameCounter, halfPeriodFrames);
            pendulumComingBack = !pendulumComingBack;
        }

        pendulumAngle = (pendulumComingBack ? 1 : -1) * (pendulumRangeRadians - (float)LocalFrameCounter * pendulumSpeed);
        if (!float.IsFinite(pendulumAngle))
            return Matrix.Identity;

        return Matrix.Translation(0f, -pendulumLength, 0f) *
            Matrix.RotationZ(pendulumAngle) *
            Matrix.Translation(0f, pendulumLength, 0f);
    }
}
