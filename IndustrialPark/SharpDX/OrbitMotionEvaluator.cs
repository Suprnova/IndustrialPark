using SharpDX;
using System;

namespace IndustrialPark;

public sealed class OrbitMotionEvaluator : IMotionModeEvaluator
{
    private float orbitWidth;
    private float orbitHeight;
    private float orbitPeriod;

    public OrbitMotionEvaluator()
    {
    }

    public OrbitMotionEvaluator(float width, float height, float period)
    {
        Configure(width, height, period);
    }

    public double LocalFrameCounter { get; set; } = -1;

    public void Configure(float width, float height, float period)
    {
        orbitWidth = width;
        orbitHeight = height;
        orbitPeriod = period;
    }

    public void Reset()
    {
        LocalFrameCounter = -1;
    }

    public void Update(double frames)
    {
        if (double.IsFinite(frames))
            LocalFrameCounter += frames;
    }

    public Matrix PlatLocalTranslation()
    {
        double periodFrames = orbitPeriod * 60.0;
        if (!float.IsFinite(orbitPeriod) || orbitPeriod <= 0f ||
            !double.IsFinite(periodFrames) || periodFrames <= 0.0 ||
            !float.IsFinite(orbitWidth) || !float.IsFinite(orbitHeight) ||
            !double.IsFinite(LocalFrameCounter))
        {
            return Matrix.Identity;
        }

        double param = MathUtil.Pi + LocalFrameCounter * MathUtil.TwoPi / periodFrames;
        if (!double.IsFinite(param))
            return Matrix.Identity;

        float x = orbitWidth + orbitWidth * (float)Math.Cos(param);
        float z = orbitHeight * (float)Math.Sin(param);
        if (!float.IsFinite(x) || !float.IsFinite(z))
            return Matrix.Identity;

        return Matrix.Translation(x, 0f, z);
    }

    public Matrix PlatLocalRotation() => Matrix.Identity;
}
