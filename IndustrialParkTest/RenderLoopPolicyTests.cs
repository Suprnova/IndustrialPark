using IndustrialPark;
using SharpDX;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

public class RenderLoopPolicyTests
{
    [Theory]
    [InlineData(FormWindowState.Normal, true, 800, 600, false, false, false)]
    [InlineData(FormWindowState.Maximized, true, 1920, 1080, false, false, false)]
    [InlineData(FormWindowState.Minimized, true, 800, 600, false, false, true)]
    [InlineData(FormWindowState.Normal, false, 800, 600, false, false, true)]
    [InlineData(FormWindowState.Normal, true, 0, 600, false, false, true)]
    [InlineData(FormWindowState.Normal, true, 800, 0, false, false, true)]
    [InlineData(FormWindowState.Normal, true, 800, 600, true, false, true)]
    [InlineData(FormWindowState.Normal, true, 800, 600, false, true, true)]
    [InlineData(FormWindowState.Normal, true, 800, 600, true, true, true)]
    public void ShouldPauseRendering_IncorporatesWindowOcclusionAndDeviceLoss(
        FormWindowState windowState,
        bool visible,
        int width,
        int height,
        bool isOccluded,
        bool isDeviceLost,
        bool expectedPaused)
    {
        var size = new Size(width, height);
        Assert.Equal(expectedPaused, RenderLoopPolicy.ShouldPauseRendering(windowState, visible, size, isOccluded, isDeviceLost));
        Assert.Equal(expectedPaused, SharpRenderer.ShouldPauseRendering(windowState, visible, size, isOccluded, isDeviceLost));
    }

    [Fact]
    public void ClassifyPresentResult_ClassifiesOkOccludedDeviceLossAndOtherErrors()
    {
        Assert.Equal(PresentOutcome.Presented, RenderLoopPolicy.ClassifyPresentResult(Result.Ok));
        Assert.Equal(PresentOutcome.Occluded, RenderLoopPolicy.ClassifyPresentResult(new Result(RenderLoopPolicy.DxgiStatusOccludedCode)));
        Assert.Equal(PresentOutcome.Occluded, RenderLoopPolicy.ClassifyPresentResult(new Result((int)DXGIStatus.Occluded)));
        Assert.Equal(PresentOutcome.DeviceRemoved, RenderLoopPolicy.ClassifyPresentResult(ResultCode.DeviceRemoved));
        Assert.Equal(PresentOutcome.DeviceReset, RenderLoopPolicy.ClassifyPresentResult(ResultCode.DeviceReset));
        Assert.Equal(PresentOutcome.Error, RenderLoopPolicy.ClassifyPresentResult(ResultCode.InvalidCall));
        Assert.Equal(PresentOutcome.Error, RenderLoopPolicy.ClassifyPresentResult(ResultCode.WasStillDrawing));
    }

    [Fact]
    public void ClassifyDeviceLoss_HandlesResultCodesAndSharpDXExceptions()
    {
        Assert.Equal(DxgiDeviceLossKind.None, RenderLoopPolicy.ClassifyDeviceLoss(Result.Ok));
        Assert.Equal(DxgiDeviceLossKind.None, RenderLoopPolicy.ClassifyDeviceLoss(new Result((int)DXGIStatus.Occluded)));
        Assert.Equal(DxgiDeviceLossKind.DeviceRemoved, RenderLoopPolicy.ClassifyDeviceLoss(ResultCode.DeviceRemoved));
        Assert.Equal(DxgiDeviceLossKind.DeviceReset, RenderLoopPolicy.ClassifyDeviceLoss(ResultCode.DeviceReset));
        Assert.Equal(DxgiDeviceLossKind.None, RenderLoopPolicy.ClassifyDeviceLoss(ResultCode.InvalidCall));

        var removedEx = new SharpDXException(ResultCode.DeviceRemoved);
        var resetEx = new SharpDXException(ResultCode.DeviceReset);
        var invalidCallEx = new SharpDXException(ResultCode.InvalidCall);

        Assert.Equal(DxgiDeviceLossKind.DeviceRemoved, RenderLoopPolicy.ClassifyDeviceLoss(removedEx));
        Assert.Equal(DxgiDeviceLossKind.DeviceReset, RenderLoopPolicy.ClassifyDeviceLoss(resetEx));
        Assert.Equal(DxgiDeviceLossKind.None, RenderLoopPolicy.ClassifyDeviceLoss(invalidCallEx));
        Assert.Equal(DxgiDeviceLossKind.None, RenderLoopPolicy.ClassifyDeviceLoss((SharpDXException)null));

        Assert.True(RenderLoopPolicy.IsDeviceLost(removedEx));
        Assert.True(RenderLoopPolicy.IsDeviceLost(resetEx));
        Assert.False(RenderLoopPolicy.IsDeviceLost(invalidCallEx));
        Assert.False(RenderLoopPolicy.IsDeviceLost((SharpDXException)null));

        Assert.Equal(PresentOutcome.DeviceRemoved, RenderLoopPolicy.ClassifyPresentException(removedEx));
        Assert.Equal(PresentOutcome.DeviceReset, RenderLoopPolicy.ClassifyPresentException(resetEx));
        Assert.Equal(PresentOutcome.Error, RenderLoopPolicy.ClassifyPresentException(invalidCallEx));
        Assert.Equal(PresentOutcome.Error, RenderLoopPolicy.ClassifyPresentException(null));
    }

    [Fact]
    public void ApplyPresentOutcome_TransitionsOcclusionAndDeviceLossStates()
    {
        var enterOccluded = RenderLoopPolicy.ApplyPresentOutcome(currentlyOccluded: false, PresentOutcome.Occluded);
        Assert.True(enterOccluded.IsOccluded);
        Assert.False(enterOccluded.IsDeviceLost);
        Assert.Equal(DxgiDeviceLossKind.None, enterOccluded.DeviceLossKind);

        var stayOccluded = RenderLoopPolicy.ApplyPresentOutcome(currentlyOccluded: true, PresentOutcome.Occluded);
        Assert.True(stayOccluded.IsOccluded);
        Assert.False(stayOccluded.IsDeviceLost);

        var recoverFromOcclusion = RenderLoopPolicy.ApplyPresentOutcome(currentlyOccluded: true, PresentOutcome.Presented);
        Assert.False(recoverFromOcclusion.IsOccluded);
        Assert.False(recoverFromOcclusion.IsDeviceLost);

        var lostWhileOccluded = RenderLoopPolicy.ApplyPresentOutcome(currentlyOccluded: true, PresentOutcome.DeviceRemoved);
        Assert.False(lostWhileOccluded.IsOccluded);
        Assert.True(lostWhileOccluded.IsDeviceLost);
        Assert.Equal(DxgiDeviceLossKind.DeviceRemoved, lostWhileOccluded.DeviceLossKind);

        var resetWhileActive = RenderLoopPolicy.ApplyPresentOutcome(currentlyOccluded: false, PresentOutcome.DeviceReset);
        Assert.False(resetWhileActive.IsOccluded);
        Assert.True(resetWhileActive.IsDeviceLost);
        Assert.Equal(DxgiDeviceLossKind.DeviceReset, resetWhileActive.DeviceLossKind);

        var transientErrorWhileOccluded = RenderLoopPolicy.ApplyPresentOutcome(currentlyOccluded: true, PresentOutcome.Error);
        Assert.True(transientErrorWhileOccluded.IsOccluded);
        Assert.False(transientErrorWhileOccluded.IsDeviceLost);
    }

    [Theory]
    [InlineData(false, false, false, 500, false)]
    [InlineData(true, true, false, 500, false)]
    [InlineData(true, false, true, 500, false)]
    [InlineData(true, false, false, 0, false)]
    [InlineData(true, false, false, 249.9, false)]
    [InlineData(true, false, false, 250, true)]
    [InlineData(true, false, false, 400, true)]
    public void ShouldProbeOcclusion_RespectsStateAndInterval(
        bool isOccluded,
        bool isDeviceLost,
        bool isWindowPaused,
        double elapsedSinceLastProbeMs,
        bool expectedShouldProbe)
    {
        Assert.Equal(
            expectedShouldProbe,
            RenderLoopPolicy.ShouldProbeOcclusion(isOccluded, isDeviceLost, isWindowPaused, elapsedSinceLastProbeMs));
    }

    [Theory]
    [InlineData(0.0, 16.0, 16)]
    [InlineData(5.2, 16.0, 11)]
    [InlineData(15.9, 16.0, 1)]
    [InlineData(16.0, 16.0, 0)]
    [InlineData(25.0, 16.0, 0)]
    [InlineData(-5.0, 16.0, 16)]
    [InlineData(0.0, 0.0, 0)]
    public void ComputeVSyncOffDelayMs_ReturnsExpectedBoundedWait(
        double elapsedSinceLastFrameMs,
        double targetFrameIntervalMs,
        int expectedDelayMs)
    {
        Assert.Equal(expectedDelayMs, RenderLoopPolicy.ComputeVSyncOffDelayMs(elapsedSinceLastFrameMs, targetFrameIntervalMs));
    }

    [Fact]
    public void ComputeNextWakeupDelayMs_HandlesAllRenderStates()
    {
        // Device lost: stop scheduling wakeups.
        Assert.Null(RenderLoopPolicy.ComputeNextWakeupDelayMs(
            isDeviceLost: true,
            isWindowPaused: false,
            isOccluded: false,
            vSyncEnabled: true,
            elapsedSinceLastFrameMs: 0,
            elapsedSinceLastProbeMs: 0));

        // Window minimized/hidden/zero-sized: coarse poll interval.
        Assert.Equal(RenderLoopPolicy.PausedPollIntervalMs, RenderLoopPolicy.ComputeNextWakeupDelayMs(
            isDeviceLost: false,
            isWindowPaused: true,
            isOccluded: false,
            vSyncEnabled: true,
            elapsedSinceLastFrameMs: 0,
            elapsedSinceLastProbeMs: 0));

        // Occluded: wait remaining probe interval, then 0 when due.
        Assert.Equal(150, RenderLoopPolicy.ComputeNextWakeupDelayMs(
            isDeviceLost: false,
            isWindowPaused: false,
            isOccluded: true,
            vSyncEnabled: true,
            elapsedSinceLastFrameMs: 0,
            elapsedSinceLastProbeMs: 100));

        Assert.Equal(0, RenderLoopPolicy.ComputeNextWakeupDelayMs(
            isDeviceLost: false,
            isWindowPaused: false,
            isOccluded: true,
            vSyncEnabled: true,
            elapsedSinceLastFrameMs: 0,
            elapsedSinceLastProbeMs: RenderLoopPolicy.OcclusionProbeIntervalMs));

        // VSync off: pace to target frame interval.
        Assert.Equal(10, RenderLoopPolicy.ComputeNextWakeupDelayMs(
            isDeviceLost: false,
            isWindowPaused: false,
            isOccluded: false,
            vSyncEnabled: false,
            elapsedSinceLastFrameMs: 6.5,
            elapsedSinceLastProbeMs: 0,
            targetVSyncOffIntervalMs: 16.0));

        Assert.Equal(0, RenderLoopPolicy.ComputeNextWakeupDelayMs(
            isDeviceLost: false,
            isWindowPaused: false,
            isOccluded: false,
            vSyncEnabled: false,
            elapsedSinceLastFrameMs: 20.0,
            elapsedSinceLastProbeMs: 0,
            targetVSyncOffIntervalMs: 16.0));

        // VSync on: render immediately (Present blocks on VSync).
        Assert.Equal(0, RenderLoopPolicy.ComputeNextWakeupDelayMs(
            isDeviceLost: false,
            isWindowPaused: false,
            isOccluded: false,
            vSyncEnabled: true,
            elapsedSinceLastFrameMs: 0,
            elapsedSinceLastProbeMs: 0));
    }

    [Fact]
    public void DeviceLossMessages_IncludeDxgiReasonAndSaveGuidance()
    {
        string removedStatus = RenderLoopPolicy.GetDeviceLossStatusMessage(DxgiDeviceLossKind.DeviceRemoved);
        string resetStatus = RenderLoopPolicy.GetDeviceLossStatusMessage(DxgiDeviceLossKind.DeviceReset);
        string removedNotice = RenderLoopPolicy.GetDeviceLossNoticeMessage(DxgiDeviceLossKind.DeviceRemoved);
        string resetNotice = RenderLoopPolicy.GetDeviceLossNoticeMessage(DxgiDeviceLossKind.DeviceReset);

        Assert.Contains("DXGI_ERROR_DEVICE_REMOVED", removedStatus);
        Assert.Contains("save", removedStatus, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DXGI_ERROR_DEVICE_RESET", resetStatus);
        Assert.Contains("save", resetStatus, StringComparison.OrdinalIgnoreCase);

        Assert.Contains("DXGI_ERROR_DEVICE_REMOVED", removedNotice);
        Assert.Contains("save", removedNotice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DXGI_ERROR_DEVICE_RESET", resetNotice);
        Assert.Contains("save", resetNotice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SharpRenderer_HandleDeviceLoss_IsIdempotentAndNotifiesOnce()
    {
        var renderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
        var notifications = new List<DxgiDeviceLossKind>();
        renderer.DeviceLost += notifications.Add;

        renderer.HandleDeviceLoss(DxgiDeviceLossKind.None);
        Assert.False(renderer.IsDeviceLost);
        Assert.Empty(notifications);

        renderer.HandleDeviceLoss(DxgiDeviceLossKind.DeviceRemoved);
        Assert.True(renderer.IsDeviceLost);
        Assert.Equal(DxgiDeviceLossKind.DeviceRemoved, renderer.DeviceLossReason);
        Assert.False(renderer.IsOccluded);
        Assert.Single(notifications);
        Assert.Equal(DxgiDeviceLossKind.DeviceRemoved, notifications[0]);

        // Subsequent device-loss reports must not re-fire the notice or overwrite the original reason.
        renderer.HandleDeviceLoss(DxgiDeviceLossKind.DeviceReset);
        Assert.True(renderer.IsDeviceLost);
        Assert.Equal(DxgiDeviceLossKind.DeviceRemoved, renderer.DeviceLossReason);
        Assert.Single(notifications);
    }
}
