using SharpDX;

namespace IndustrialPark.Rendering;

public sealed class NoneMotionEvaluator : IMotionModeEvaluator
{
    public double LocalFrameCounter { get; set; } = -1;

    public void Reset()
    {
        LocalFrameCounter = -1;
    }

    public void Update(double frames)
    {
        if (double.IsFinite(frames))
            LocalFrameCounter += frames;
    }

    public Matrix PlatLocalTranslation() => Matrix.Identity;

    public Matrix PlatLocalRotation() => Matrix.Identity;
}
