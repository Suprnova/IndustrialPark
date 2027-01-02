using SharpDX;
using System;

namespace IndustrialPark.Rendering;

/// <summary>
/// Mode-specific motion preview state machine implemented by each motion preview strategy.
/// </summary>
public interface IMotionModeEvaluator
{
    double LocalFrameCounter { get; set; }
    void Reset();
    void Update(double frames);
    Matrix PlatLocalTranslation();
    Matrix PlatLocalRotation();
}

internal static class MotionPreviewMath
{
    public static double RestartLoop(double currentFrameCounter, float loopLength)
    {
        if (!double.IsFinite(currentFrameCounter) || !float.IsFinite(loopLength) || loopLength <= 0f)
            return 0.0;

        return Math.Max(0.0, currentFrameCounter - loopLength);
    }

    public static float SanitizeNonNegativeFinite(float value) =>
        float.IsFinite(value) && value > 0f ? value : 0f;

    public static bool IsFinite(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
