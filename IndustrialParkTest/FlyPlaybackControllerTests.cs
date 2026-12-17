using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using System;
using Xunit;

namespace IndustrialParkTest;

public class FlyPlaybackControllerTests
{
    [Fact]
    public void RebuildAndStepPlayback_LooksUpFramesByNumberAndWrapsAtMaxFrame()
    {
        var f0 = new FlyFrame { FrameNumber = 0 };
        var f2 = new FlyFrame { FrameNumber = 2 };
        var controller = new FlyPlaybackController();

        controller.Rebuild([f0, f2]);

        Assert.Equal(2, controller.IndexedFrameCount);
        Assert.Equal(2, controller.MaxFrame);
        Assert.True(controller.TryGetFrame(0, out FlyFrame found0));
        Assert.Same(f0, found0);
        Assert.False(controller.TryGetFrame(1, out _));
        Assert.True(controller.TryGetFrame(2, out FlyFrame found2));
        Assert.Same(f2, found2);

        // Tick 1: frame 0 found, switcher becomes true -> advances to frame 1
        Assert.True(controller.StepPlayback(out FlyFrame step1, out int disp1, out bool adv1));
        Assert.Same(f0, step1);
        Assert.True(adv1);
        Assert.Equal(1, disp1);

        // Tick 2: frame 1 missing, switcher becomes false -> stays at frame 1
        Assert.False(controller.StepPlayback(out FlyFrame step2, out int disp2, out bool adv2));
        Assert.Null(step2);
        Assert.False(adv2);
        Assert.Equal(1, disp2);

        // Tick 3: frame 1 missing, switcher becomes true -> advances to frame 2
        Assert.False(controller.StepPlayback(out _, out int disp3, out bool adv3));
        Assert.True(adv3);
        Assert.Equal(2, disp3);

        // Tick 4: frame 2 found, switcher becomes false -> stays at frame 2
        Assert.True(controller.StepPlayback(out FlyFrame step4, out int disp4, out bool adv4));
        Assert.Same(f2, step4);
        Assert.False(adv4);
        Assert.Equal(2, disp4);

        // Tick 5: frame 2 found, switcher becomes true -> wraps around to frame 0
        Assert.True(controller.StepPlayback(out FlyFrame step5, out int disp5, out bool adv5));
        Assert.Same(f2, step5);
        Assert.True(adv5);
        Assert.Equal(0, disp5);

        controller.Reset();
        Assert.Equal(0, controller.CurrentFrame);
    }

    [Fact]
    public void StepPlayback_PerformsZeroManagedAllocationsOnHotPath()
    {
        var frames = new FlyFrame[128];
        for (int i = 0; i < frames.Length; i++)
            frames[i] = new FlyFrame { FrameNumber = i };

        var controller = new FlyPlaybackController();
        controller.Rebuild(frames);

        // Warm up
        controller.StepPlayback(out _, out _, out _);
        controller.Reset();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++)
            controller.StepPlayback(out _, out _, out _);
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0, after - before);
    }
}
