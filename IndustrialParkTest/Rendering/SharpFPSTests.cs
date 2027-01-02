using IndustrialPark;
using System;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

public class SharpFPSTests
{
    [Fact]
    public void Constructor_NullClock_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new SharpFPS(null));
    }

    [Fact]
    public void Update_AccumulatesFramesAndRollsOverAtOneSecond()
    {
        long nowMs = 0;
        var fps = new SharpFPS(() => nowMs);

        Assert.Equal(0, fps.FPS);

        for (int i = 0; i < 59; i++)
        {
            nowMs += 16; // 944 ms total
            fps.Update();
        }

        Assert.Equal(0, fps.FPS);

        // 60th frame crosses the 1,000 ms boundary
        nowMs = 1000;
        fps.Update();
        Assert.Equal(60, fps.FPS);

        // Second interval with 30 frames
        for (int i = 0; i < 29; i++)
        {
            nowMs += 30;
            fps.Update();
        }
        Assert.Equal(60, fps.FPS);

        nowMs = 2000;
        fps.Update();
        Assert.Equal(30, fps.FPS);
    }

    [Fact]
    public void Reset_ClearsFpsAndResetsWindowBaseline()
    {
        long nowMs = 500;
        var fps = new SharpFPS(() => nowMs);

        nowMs = 1500;
        fps.Update();
        Assert.Equal(1, fps.FPS);

        nowMs = 1600;
        fps.Reset();
        Assert.Equal(0, fps.FPS);

        // 900 ms after reset: still within the new 1,000 ms window
        nowMs = 2500;
        fps.Update();
        Assert.Equal(0, fps.FPS);

        // 1,000 ms after reset: rolls over with 2 frames
        nowMs = 2600;
        fps.Update();
        Assert.Equal(2, fps.FPS);
    }
}
