using SharpDX;
using System;
using System.Diagnostics;

namespace IndustrialPark.Rendering;

internal interface IFrameStepCallbacks
{
    void ResetStopwatch();
    bool TryRecoverDevice();
    void OnRecoveryStateChanged(DeviceRecoverySnapshot recoveryState);
    PresentOutcome TestPresent();
    PresentOutcome RenderFrame();
    void HandleDeviceLoss(DxgiDeviceLossKind kind);
}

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
        var callbacks = new DelegateFrameStepCallbacks(
            resetStopwatch,
            tryRecoverDevice,
            onRecoveryStateChanged,
            testPresent,
            renderFrame,
            handleDeviceLoss);

        return Step(
            isDisposed,
            hasDeviceOrRecoveryOverride,
            isWindowPaused,
            ref recoveryState,
            ref isOccluded,
            ref lastRecoveryAttemptTimestamp,
            ref lastOcclusionProbeTimestamp,
            in callbacks);
    }

    public int? Step<TCallbacks>(
        bool isDisposed,
        bool hasDeviceOrRecoveryOverride,
        bool isWindowPaused,
        ref DeviceRecoverySnapshot recoveryState,
        ref bool isOccluded,
        ref long lastRecoveryAttemptTimestamp,
        ref long lastOcclusionProbeTimestamp,
        in TCallbacks callbacks)
        where TCallbacks : struct, IFrameStepCallbacks
    {
        if (isDisposed || !hasDeviceOrRecoveryOverride)
        {
            callbacks.ResetStopwatch();
            return null;
        }

        if (recoveryState.State == DeviceRecoveryState.RecoveryFailed)
        {
            callbacks.ResetStopwatch();
            return null;
        }

        if (isWindowPaused)
        {
            callbacks.ResetStopwatch();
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
            bool recovered = callbacks.TryRecoverDevice();
            recoveryState = RenderLoopPolicy.ApplyRecoveryAttemptResult(recoveryState, recovered);
            callbacks.OnRecoveryStateChanged(recoveryState);

            if (recovered)
                return 0;

            callbacks.ResetStopwatch();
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
            PresentOutcome probeOutcome = callbacks.TestPresent();
            var probeTransition = RenderLoopPolicy.ApplyPresentOutcome(isOccluded, probeOutcome);
            if (probeTransition.IsDeviceLost)
            {
                isOccluded = false;
                callbacks.HandleDeviceLoss(probeTransition.DeviceLossKind);
                return recoveryState.NextRetryDelayMs;
            }

            isOccluded = probeTransition.IsOccluded;
            if (isOccluded)
            {
                callbacks.ResetStopwatch();
                return RenderLoopPolicy.OcclusionProbeIntervalMs;
            }
        }

        PresentOutcome presentOutcome;
        try
        {
            presentOutcome = callbacks.RenderFrame();
        }
        catch (SharpDXException ex)
        {
            DxgiDeviceLossKind loss = RenderLoopPolicy.ClassifyDeviceLoss(ex);
            if (loss != DxgiDeviceLossKind.None)
            {
                isOccluded = false;
                callbacks.HandleDeviceLoss(loss);
                return recoveryState.NextRetryDelayMs;
            }
            throw;
        }

        long afterPresent = _getTimestamp();

        var transition = RenderLoopPolicy.ApplyPresentOutcome(isOccluded, presentOutcome);
        if (transition.IsDeviceLost)
        {
            isOccluded = false;
            callbacks.HandleDeviceLoss(transition.DeviceLossKind);
            return recoveryState.NextRetryDelayMs;
        }

        if (transition.IsOccluded)
        {
            isOccluded = true;
            lastOcclusionProbeTimestamp = afterPresent;
            callbacks.ResetStopwatch();
            return RenderLoopPolicy.OcclusionProbeIntervalMs;
        }

        isOccluded = false;
        return 0;
    }

    private readonly struct DelegateFrameStepCallbacks : IFrameStepCallbacks
    {
        private readonly Action _resetStopwatch;
        private readonly Func<bool> _tryRecoverDevice;
        private readonly Action<DeviceRecoverySnapshot> _onRecoveryStateChanged;
        private readonly Func<PresentOutcome> _testPresent;
        private readonly Func<PresentOutcome> _renderFrame;
        private readonly Action<DxgiDeviceLossKind> _handleDeviceLoss;

        public DelegateFrameStepCallbacks(
            Action resetStopwatch,
            Func<bool> tryRecoverDevice,
            Action<DeviceRecoverySnapshot> onRecoveryStateChanged,
            Func<PresentOutcome> testPresent,
            Func<PresentOutcome> renderFrame,
            Action<DxgiDeviceLossKind> handleDeviceLoss)
        {
            _resetStopwatch = resetStopwatch;
            _tryRecoverDevice = tryRecoverDevice;
            _onRecoveryStateChanged = onRecoveryStateChanged;
            _testPresent = testPresent;
            _renderFrame = renderFrame;
            _handleDeviceLoss = handleDeviceLoss;
        }

        public void ResetStopwatch() => _resetStopwatch?.Invoke();

        public bool TryRecoverDevice() => _tryRecoverDevice();

        public void OnRecoveryStateChanged(DeviceRecoverySnapshot recoveryState) =>
            _onRecoveryStateChanged?.Invoke(recoveryState);

        public PresentOutcome TestPresent() => _testPresent();

        public PresentOutcome RenderFrame() => _renderFrame();

        public void HandleDeviceLoss(DxgiDeviceLossKind kind) => _handleDeviceLoss(kind);
    }
}
