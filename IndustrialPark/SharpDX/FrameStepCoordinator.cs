using SharpDX;
using System;
using System.Diagnostics;

namespace IndustrialPark;

internal sealed class FrameStepCoordinator
{
    private readonly Func<long> _getTimestamp;
    private readonly Func<long, long, double> _getElapsedMilliseconds;

    public FrameStepCoordinator(
        Func<long> getTimestamp = null,
        Func<long, long, double> getElapsedMilliseconds = null)
    {
        _getTimestamp = getTimestamp ?? Stopwatch.GetTimestamp;
        _getElapsedMilliseconds = getElapsedMilliseconds ?? (static (start, end) => Stopwatch.GetElapsedTime(start, end).TotalMilliseconds);
    }

    public int? Step(
        bool isDisposed,
        bool hasDeviceOrRecoveryOverride,
        bool isWindowPaused,
        ref DeviceRecoverySnapshot recoveryState,
        ref bool isOccluded,
        ref long lastRecoveryAttemptTimestamp,
        ref long lastOcclusionProbeTimestamp,
        Action resetStopwatch,
        Func<bool> tryRecoverDevice,
        Action<DeviceRecoverySnapshot> onRecoveryStateChanged,
        Func<PresentOutcome> testPresent,
        Func<PresentOutcome> renderFrame,
        Action<DxgiDeviceLossKind> handleDeviceLoss)
    {
        if (isDisposed || !hasDeviceOrRecoveryOverride)
        {
            resetStopwatch?.Invoke();
            return null;
        }

        if (recoveryState.State == DeviceRecoveryState.RecoveryFailed)
        {
            resetStopwatch?.Invoke();
            return null;
        }

        if (isWindowPaused)
        {
            resetStopwatch?.Invoke();
            return RenderLoopPolicy.PausedPollIntervalMs;
        }

        long now = _getTimestamp();

        if (recoveryState.State == DeviceRecoveryState.Recovering)
        {
            double elapsedSinceAttemptMs = lastRecoveryAttemptTimestamp == 0
                ? (recoveryState.NextRetryDelayMs ?? 0)
                : _getElapsedMilliseconds(lastRecoveryAttemptTimestamp, now);

            if (!RenderLoopPolicy.ShouldAttemptRecovery(recoveryState, isWindowPaused: false, elapsedSinceAttemptMs))
            {
                return RenderLoopPolicy.ComputeNextWakeupDelayMs(
                    recoveryState,
                    isWindowPaused: false,
                    isOccluded: false,
                    elapsedSinceLastEventMs: elapsedSinceAttemptMs);
            }

            lastRecoveryAttemptTimestamp = now;
            bool recovered = tryRecoverDevice();
            recoveryState = RenderLoopPolicy.ApplyRecoveryAttemptResult(recoveryState, recovered);
            onRecoveryStateChanged?.Invoke(recoveryState);

            if (recovered)
                return 0;

            resetStopwatch?.Invoke();
            return recoveryState.NextRetryDelayMs;
        }

        if (isOccluded)
        {
            double elapsedSinceProbeMs = lastOcclusionProbeTimestamp == 0
                ? RenderLoopPolicy.OcclusionProbeIntervalMs
                : _getElapsedMilliseconds(lastOcclusionProbeTimestamp, now);

            if (!RenderLoopPolicy.ShouldProbeOcclusion(isOccluded, recoveryState.IsDeviceLost, isWindowPaused: false, elapsedSinceProbeMs))
            {
                return RenderLoopPolicy.ComputeNextWakeupDelayMs(
                    isDeviceLost: false,
                    isWindowPaused: false,
                    isOccluded: true,
                    elapsedSinceLastProbeMs: elapsedSinceProbeMs);
            }

            lastOcclusionProbeTimestamp = now;
            PresentOutcome probeOutcome = testPresent();
            var probeTransition = RenderLoopPolicy.ApplyPresentOutcome(isOccluded, probeOutcome);
            if (probeTransition.IsDeviceLost)
            {
                isOccluded = false;
                handleDeviceLoss(probeTransition.DeviceLossKind);
                return recoveryState.NextRetryDelayMs;
            }

            isOccluded = probeTransition.IsOccluded;
            if (isOccluded)
            {
                resetStopwatch?.Invoke();
                return RenderLoopPolicy.OcclusionProbeIntervalMs;
            }
        }

        PresentOutcome presentOutcome;
        try
        {
            presentOutcome = renderFrame();
        }
        catch (SharpDXException ex)
        {
            DxgiDeviceLossKind loss = RenderLoopPolicy.ClassifyDeviceLoss(ex);
            if (loss != DxgiDeviceLossKind.None)
            {
                isOccluded = false;
                handleDeviceLoss(loss);
                return recoveryState.NextRetryDelayMs;
            }
            throw;
        }

        long afterPresent = _getTimestamp();

        var transition = RenderLoopPolicy.ApplyPresentOutcome(isOccluded, presentOutcome);
        if (transition.IsDeviceLost)
        {
            isOccluded = false;
            handleDeviceLoss(transition.DeviceLossKind);
            return recoveryState.NextRetryDelayMs;
        }

        if (transition.IsOccluded)
        {
            isOccluded = true;
            lastOcclusionProbeTimestamp = afterPresent;
            resetStopwatch?.Invoke();
            return RenderLoopPolicy.OcclusionProbeIntervalMs;
        }

        isOccluded = false;
        return 0;
    }
}
