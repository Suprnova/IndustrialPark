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

    [Fact]
    public void ComputeNextWakeupDelayMs_HandlesAllRenderStates()
    {
        // Device lost: stop scheduling wakeups.
        Assert.Null(RenderLoopPolicy.ComputeNextWakeupDelayMs(
            isDeviceLost: true,
            isWindowPaused: false,
            isOccluded: false,
            elapsedSinceLastProbeMs: 0));

        // Window minimized/hidden/zero-sized: coarse poll interval.
        Assert.Equal(RenderLoopPolicy.PausedPollIntervalMs, RenderLoopPolicy.ComputeNextWakeupDelayMs(
            isDeviceLost: false,
            isWindowPaused: true,
            isOccluded: false,
            elapsedSinceLastProbeMs: 0));

        // Occluded: wait remaining probe interval, then 0 when due.
        Assert.Equal(150, RenderLoopPolicy.ComputeNextWakeupDelayMs(
            isDeviceLost: false,
            isWindowPaused: false,
            isOccluded: true,
            elapsedSinceLastProbeMs: 100));

        Assert.Equal(0, RenderLoopPolicy.ComputeNextWakeupDelayMs(
            isDeviceLost: false,
            isWindowPaused: false,
            isOccluded: true,
            elapsedSinceLastProbeMs: RenderLoopPolicy.OcclusionProbeIntervalMs));

        // Visible: render immediately (Present paces when VSync is on).
        Assert.Equal(0, RenderLoopPolicy.ComputeNextWakeupDelayMs(
            isDeviceLost: false,
            isWindowPaused: false,
            isOccluded: false,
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

    [Fact]
    public void ComputeRecoveryBackoffMs_ExponentiallyBacksOffAndCaps()
    {
        Assert.Equal(250, RenderLoopPolicy.ComputeRecoveryBackoffMs(0));
        Assert.Equal(500, RenderLoopPolicy.ComputeRecoveryBackoffMs(1));
        Assert.Equal(1000, RenderLoopPolicy.ComputeRecoveryBackoffMs(2));
        Assert.Equal(2000, RenderLoopPolicy.ComputeRecoveryBackoffMs(3));
        Assert.Equal(4000, RenderLoopPolicy.ComputeRecoveryBackoffMs(4));
        Assert.Equal(4000, RenderLoopPolicy.ComputeRecoveryBackoffMs(10));
        Assert.Equal(250, RenderLoopPolicy.ComputeRecoveryBackoffMs(-3));
    }

    [Fact]
    public void DeviceRecoveryTransitions_AdvanceFromActiveToRecoveringThenFailedOrRecovered()
    {
        var initial = DeviceRecoverySnapshot.Active;
        Assert.False(initial.IsDeviceLost);

        // None loss kind is a no-op
        Assert.Equal(initial, RenderLoopPolicy.BeginDeviceRecovery(initial, DxgiDeviceLossKind.None));

        // Begin recovery from Active
        var recovering = RenderLoopPolicy.BeginDeviceRecovery(initial, DxgiDeviceLossKind.DeviceRemoved, maxAttempts: 3, initialDelayMs: 250);
        Assert.Equal(DeviceRecoveryState.Recovering, recovering.State);
        Assert.Equal(DxgiDeviceLossKind.DeviceRemoved, recovering.DeviceLossKind);
        Assert.Equal(0, recovering.AttemptCount);
        Assert.Equal(3, recovering.MaxAttempts);
        Assert.Equal(250, recovering.NextRetryDelayMs);
        Assert.True(recovering.IsDeviceLost);

        // Calling BeginDeviceRecovery while already recovering is idempotent
        var duplicate = RenderLoopPolicy.BeginDeviceRecovery(recovering, DxgiDeviceLossKind.DeviceReset, maxAttempts: 5);
        Assert.Equal(recovering, duplicate);

        // Failed attempt 1 -> Recovering with increased backoff
        var afterFail1 = RenderLoopPolicy.ApplyRecoveryAttemptResult(recovering, succeeded: false, initialDelayMs: 250, maxDelayMs: 4000);
        Assert.Equal(DeviceRecoveryState.Recovering, afterFail1.State);
        Assert.Equal(1, afterFail1.AttemptCount);
        Assert.Equal(500, afterFail1.NextRetryDelayMs);

        // Failed attempt 2 -> Recovering with 1000ms backoff
        var afterFail2 = RenderLoopPolicy.ApplyRecoveryAttemptResult(afterFail1, succeeded: false, initialDelayMs: 250, maxDelayMs: 4000);
        Assert.Equal(DeviceRecoveryState.Recovering, afterFail2.State);
        Assert.Equal(2, afterFail2.AttemptCount);
        Assert.Equal(1000, afterFail2.NextRetryDelayMs);

        // Failed attempt 3 (maxAttempts reached) -> RecoveryFailed
        var failed = RenderLoopPolicy.ApplyRecoveryAttemptResult(afterFail2, succeeded: false, initialDelayMs: 250, maxDelayMs: 4000);
        Assert.Equal(DeviceRecoveryState.RecoveryFailed, failed.State);
        Assert.Equal(DxgiDeviceLossKind.DeviceRemoved, failed.DeviceLossKind);
        Assert.Equal(3, failed.AttemptCount);
        Assert.Null(failed.NextRetryDelayMs);
        Assert.True(failed.IsDeviceLost);

        // Manual recovery resets attempt count and schedules immediate retry
        var manual = RenderLoopPolicy.RequestManualRecovery(failed, maxAttempts: 5);
        Assert.Equal(DeviceRecoveryState.Recovering, manual.State);
        Assert.Equal(DxgiDeviceLossKind.DeviceRemoved, manual.DeviceLossKind);
        Assert.Equal(0, manual.AttemptCount);
        Assert.Equal(5, manual.MaxAttempts);
        Assert.Equal(0, manual.NextRetryDelayMs);

        // Successful attempt returns to Active
        var active = RenderLoopPolicy.ApplyRecoveryAttemptResult(manual, succeeded: true);
        Assert.Equal(DeviceRecoveryState.Active, active.State);
        Assert.Equal(DxgiDeviceLossKind.None, active.DeviceLossKind);
        Assert.Equal(0, active.AttemptCount);
        Assert.Null(active.NextRetryDelayMs);
        Assert.False(active.IsDeviceLost);
    }

    [Fact]
    public void RequestManualRecovery_FromActive_DefaultsReasonToDeviceReset()
    {
        var manual = RenderLoopPolicy.RequestManualRecovery(DeviceRecoverySnapshot.Active);
        Assert.Equal(DeviceRecoveryState.Recovering, manual.State);
        Assert.Equal(DxgiDeviceLossKind.DeviceReset, manual.DeviceLossKind);
        Assert.Equal(0, manual.AttemptCount);
        Assert.Equal(0, manual.NextRetryDelayMs);
    }

    [Fact]
    public void ShouldAttemptRecovery_AndComputeNextWakeupDelayMs_RespectRecoveryStateAndBackoff()
    {
        var recovering = new DeviceRecoverySnapshot(
            DeviceRecoveryState.Recovering,
            DxgiDeviceLossKind.DeviceReset,
            AttemptCount: 1,
            MaxAttempts: 5,
            NextRetryDelayMs: 500);

        Assert.False(RenderLoopPolicy.ShouldAttemptRecovery(DeviceRecoverySnapshot.Active, isWindowPaused: false, elapsedSinceLastAttemptMs: 1000));
        Assert.False(RenderLoopPolicy.ShouldAttemptRecovery(recovering, isWindowPaused: true, elapsedSinceLastAttemptMs: 1000));
        Assert.False(RenderLoopPolicy.ShouldAttemptRecovery(recovering, isWindowPaused: false, elapsedSinceLastAttemptMs: 499));
        Assert.True(RenderLoopPolicy.ShouldAttemptRecovery(recovering, isWindowPaused: false, elapsedSinceLastAttemptMs: 500));

        // While recovering and visible: remaining backoff delay, then 0 when due
        Assert.Equal(300, RenderLoopPolicy.ComputeNextWakeupDelayMs(recovering, isWindowPaused: false, isOccluded: false, elapsedSinceLastEventMs: 200));
        Assert.Equal(0, RenderLoopPolicy.ComputeNextWakeupDelayMs(recovering, isWindowPaused: false, isOccluded: false, elapsedSinceLastEventMs: 500));

        // While recovering and window paused: coarse poll interval
        Assert.Equal(RenderLoopPolicy.PausedPollIntervalMs, RenderLoopPolicy.ComputeNextWakeupDelayMs(recovering, isWindowPaused: true, isOccluded: false, elapsedSinceLastEventMs: 0));

        // RecoveryFailed stops wakeups
        var failed = new DeviceRecoverySnapshot(DeviceRecoveryState.RecoveryFailed, DxgiDeviceLossKind.DeviceRemoved, 5, 5, null);
        Assert.Null(RenderLoopPolicy.ComputeNextWakeupDelayMs(failed, isWindowPaused: false, isOccluded: false, elapsedSinceLastEventMs: 0));

        // Active delegates to normal wakeup logic
        Assert.Equal(0, RenderLoopPolicy.ComputeNextWakeupDelayMs(DeviceRecoverySnapshot.Active, isWindowPaused: false, isOccluded: false, elapsedSinceLastEventMs: 0));
    }

    [Fact]
    public void GetRecoveryStatusMessage_ReflectsStateReasonAndAttemptCount()
    {
        Assert.Equal(string.Empty, RenderLoopPolicy.GetRecoveryStatusMessage(DeviceRecoverySnapshot.Active));

        var recovering = new DeviceRecoverySnapshot(DeviceRecoveryState.Recovering, DxgiDeviceLossKind.DeviceReset, 1, 5, 500);
        string recoveringMsg = RenderLoopPolicy.GetRecoveryStatusMessage(recovering);
        Assert.Contains("DXGI_ERROR_DEVICE_RESET", recoveringMsg);
        Assert.Contains("2/5", recoveringMsg);

        var failed = new DeviceRecoverySnapshot(DeviceRecoveryState.RecoveryFailed, DxgiDeviceLossKind.DeviceRemoved, 5, 5, null);
        string failedMsg = RenderLoopPolicy.GetRecoveryStatusMessage(failed);
        Assert.Contains("DXGI_ERROR_DEVICE_REMOVED", failedMsg);
        Assert.Contains("Reset 3D Device", failedMsg);
    }
}
