using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using System;
using System.Windows.Forms;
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

    [Theory]
    [InlineData(false, false, CloseReason.UserClosing, false, FlyEditorCloseAction.AllowClose)]
    [InlineData(false, false, CloseReason.UserClosing, true, FlyEditorCloseAction.AllowClose)]
    [InlineData(false, false, CloseReason.ApplicationExitCall, false, FlyEditorCloseAction.AllowClose)]
    [InlineData(false, false, CloseReason.WindowsShutDown, false, FlyEditorCloseAction.AllowClose)]
    [InlineData(false, false, CloseReason.TaskManagerClosing, false, FlyEditorCloseAction.AllowClose)]
    [InlineData(false, false, CloseReason.FormOwnerClosing, false, FlyEditorCloseAction.AllowClose)]
    [InlineData(true, false, CloseReason.UserClosing, false, FlyEditorCloseAction.CancelClose)]
    [InlineData(false, true, CloseReason.UserClosing, false, FlyEditorCloseAction.CancelClose)]
    [InlineData(true, true, CloseReason.UserClosing, false, FlyEditorCloseAction.CancelClose)]
    [InlineData(true, false, CloseReason.UserClosing, true, FlyEditorCloseAction.StopAndClose)]
    [InlineData(false, true, CloseReason.UserClosing, true, FlyEditorCloseAction.StopAndClose)]
    [InlineData(true, true, CloseReason.UserClosing, true, FlyEditorCloseAction.StopAndClose)]
    [InlineData(true, false, CloseReason.ApplicationExitCall, false, FlyEditorCloseAction.StopAndClose)]
    [InlineData(false, true, CloseReason.ApplicationExitCall, false, FlyEditorCloseAction.StopAndClose)]
    [InlineData(true, false, CloseReason.WindowsShutDown, false, FlyEditorCloseAction.StopAndClose)]
    [InlineData(false, true, CloseReason.WindowsShutDown, false, FlyEditorCloseAction.StopAndClose)]
    [InlineData(true, false, CloseReason.TaskManagerClosing, false, FlyEditorCloseAction.StopAndClose)]
    [InlineData(false, true, CloseReason.TaskManagerClosing, false, FlyEditorCloseAction.StopAndClose)]
    [InlineData(true, false, CloseReason.FormOwnerClosing, false, FlyEditorCloseAction.StopAndClose)]
    [InlineData(false, true, CloseReason.FormOwnerClosing, false, FlyEditorCloseAction.StopAndClose)]
    [InlineData(true, false, CloseReason.ApplicationExitCall, true, FlyEditorCloseAction.StopAndClose)]
    [InlineData(false, true, CloseReason.FormOwnerClosing, true, FlyEditorCloseAction.StopAndClose)]
    public void EvaluateCloseAction_HandlesCloseReasonsAndForcedCloseAcrossPlaybackStates(
        bool isPlaying,
        bool isRecording,
        CloseReason closeReason,
        bool forceClose,
        FlyEditorCloseAction expected)
    {
        var actual = FlyPlaybackController.EvaluateCloseAction(isPlaying, isRecording, closeReason, forceClose);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TryBufferRecordedFrame_BuffersAlternatingFramesAndAssignsSequentialFrameNumbers()
    {
        var controller = new FlyPlaybackController();
        controller.BeginRecording(existingFrameCount: 0, lastExistingFrame: null);

        // Tick 1: accepted -> Frame 0
        var f0 = CreateDistinctFrame(1f);
        Assert.True(controller.TryBufferRecordedFrame(f0, out int num0));
        Assert.Equal(0, num0);
        Assert.Equal(0, f0.FrameNumber);
        Assert.Equal(1, controller.BufferedRecordingCount);

        // Tick 2: distinct camera, but alternating-frame cadence skips it
        var skipped1 = CreateDistinctFrame(2f);
        Assert.False(controller.TryBufferRecordedFrame(skipped1, out int numSkipped1));
        Assert.Equal(-1, numSkipped1);
        Assert.Equal(1, controller.BufferedRecordingCount);

        // Tick 3: accepted -> Frame 1
        var f1 = CreateDistinctFrame(3f);
        Assert.True(controller.TryBufferRecordedFrame(f1, out int num1));
        Assert.Equal(1, num1);
        Assert.Equal(1, f1.FrameNumber);
        Assert.Equal(2, controller.BufferedRecordingCount);

        // Tick 4: skipped alternating frame
        var skipped2 = CreateDistinctFrame(4f);
        Assert.False(controller.TryBufferRecordedFrame(skipped2, out int numSkipped2));
        Assert.Equal(-1, numSkipped2);
        Assert.Equal(2, controller.BufferedRecordingCount);

        // Drain returns all buffered frames once and clears buffer state.
        FlyFrame[] drained = controller.DrainRecordedFrames();
        Assert.Equal(2, drained.Length);
        Assert.Same(f0, drained[0]);
        Assert.Same(f1, drained[1]);
        Assert.Equal(0, controller.BufferedRecordingCount);
        Assert.False(controller.IsRecordingSessionActive);
        Assert.Empty(controller.DrainRecordedFrames());
    }

    [Fact]
    public void TryBufferRecordedFrame_SuppressesNearlySimilarFramesWithoutDisruptingCadence()
    {
        var existingLast = CreateDistinctFrame(10f);
        existingLast.FrameNumber = 2;

        var controller = new FlyPlaybackController();
        controller.BeginRecording(existingFrameCount: 3, lastExistingFrame: existingLast);

        // Duplicate of last existing frame is suppressed and does not toggle switcher.
        Assert.False(controller.TryBufferRecordedFrame(CreateDistinctFrame(10f), out int dupExistingNum));
        Assert.Equal(-1, dupExistingNum);
        Assert.Equal(0, controller.BufferedRecordingCount);

        // First distinct frame after duplicate is still accepted immediately (Frame 3).
        var firstNew = CreateDistinctFrame(20f);
        Assert.True(controller.TryBufferRecordedFrame(firstNew, out int num3));
        Assert.Equal(3, num3);
        Assert.Equal(3, firstNew.FrameNumber);
        Assert.Equal(1, controller.BufferedRecordingCount);

        // Duplicate of newly buffered frame is suppressed and does not consume the skipped tick.
        Assert.False(controller.TryBufferRecordedFrame(CreateDistinctFrame(20f), out int dupNewNum));
        Assert.Equal(-1, dupNewNum);
        Assert.Equal(1, controller.BufferedRecordingCount);

        // Next distinct frame hits the alternating skip tick.
        Assert.False(controller.TryBufferRecordedFrame(CreateDistinctFrame(30f), out int skippedNum));
        Assert.Equal(-1, skippedNum);

        // Following distinct frame is accepted as Frame 4.
        var secondNew = CreateDistinctFrame(40f);
        Assert.True(controller.TryBufferRecordedFrame(secondNew, out int num4));
        Assert.Equal(4, num4);
        Assert.Equal(4, secondNew.FrameNumber);

        // Null candidate is safely ignored.
        Assert.False(controller.TryBufferRecordedFrame(null, out int nullNum));
        Assert.Equal(-1, nullNum);

        FlyFrame[] drained = controller.DrainRecordedFrames();
        Assert.Equal(2, drained.Length);
        Assert.Equal(3, drained[0].FrameNumber);
        Assert.Equal(4, drained[1].FrameNumber);
    }

    [Fact]
    public void ResetAndDiscardRecordedFrames_ClearBufferedStateWithoutLeakingAcrossSessions()
    {
        var controller = new FlyPlaybackController();
        controller.BeginRecording(existingFrameCount: 5, lastExistingFrame: CreateDistinctFrame(1f));

        Assert.True(controller.TryBufferRecordedFrame(CreateDistinctFrame(2f), out int frameNumber));
        Assert.Equal(5, frameNumber);
        Assert.Equal(1, controller.BufferedRecordingCount);
        Assert.True(controller.IsRecordingSessionActive);

        controller.Reset();

        Assert.Equal(0, controller.BufferedRecordingCount);
        Assert.False(controller.IsRecordingSessionActive);
        Assert.Empty(controller.DrainRecordedFrames());
    }

    [Theory]
    [InlineData(-1, 0, -1)]
    [InlineData(-1, 5, -1)]
    [InlineData(-5, 3, -1)]
    [InlineData(0, 0, -1)]
    [InlineData(2, 0, -1)]
    [InlineData(0, 1, 0)]
    [InlineData(1, 3, 1)]
    [InlineData(2, 2, 1)]
    [InlineData(10, 2, 1)]
    public void ClampSelectionIndex_DeterministicallyClampsToValidRange(
        int requestedIndex,
        int itemCount,
        int expected)
    {
        Assert.Equal(expected, FlyPlaybackController.ClampSelectionIndex(requestedIndex, itemCount));
    }

    [Theory]
    [InlineData(false, false, FlyToggleAction.Ignore)]
    [InlineData(false, true, FlyToggleAction.Start)]
    [InlineData(true, false, FlyToggleAction.Stop)]
    [InlineData(true, true, FlyToggleAction.Stop)]
    public void EvaluateToggleAction_GuardsNullRendererOnStartAndAlwaysAllowsStop(
        bool isActive,
        bool hasRenderer,
        FlyToggleAction expected)
    {
        Assert.Equal(expected, FlyPlaybackController.EvaluateToggleAction(isActive, hasRenderer));
    }

    private static FlyFrame CreateDistinctFrame(float x) =>
        new()
        {
            CameraPosition = new WireVector(x, 0f, 0f),
            CameraNormalizedRight = new WireVector(1f, 0f, 0f),
            CameraNormalizedUp = new WireVector(0f, 1f, 0f),
            CameraNormalizedBackward = new WireVector(0f, 0f, 1f),
            ApertureX = 0.98f,
            ApertureY = 0.735f,
            Focal = 26.69057f,
        };
}
