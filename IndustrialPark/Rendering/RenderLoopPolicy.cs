using SharpDX;
using SharpDX.DXGI;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace IndustrialPark.Rendering;

public enum PresentOutcome
{
    Presented,
    Occluded,
    DeviceRemoved,
    DeviceReset,
    Error,
}

public enum DxgiDeviceLossKind
{
    None,
    DeviceRemoved,
    DeviceReset,
}

public enum DeviceRecoveryState
{
    Active,
    Recovering,
    RecoveryFailed,
}

public readonly record struct DeviceRecoverySnapshot(
    DeviceRecoveryState State,
    DxgiDeviceLossKind DeviceLossKind,
    int AttemptCount,
    int MaxAttempts,
    int? NextRetryDelayMs)
{
    public static DeviceRecoverySnapshot Active =>
        new(DeviceRecoveryState.Active, DxgiDeviceLossKind.None, 0, RenderLoopPolicy.DefaultMaxRecoveryAttempts, null);

    public bool IsDeviceLost => State != DeviceRecoveryState.Active;
}

public readonly record struct RenderLoopPresentTransition(
    bool IsOccluded,
    bool IsDeviceLost,
    DxgiDeviceLossKind DeviceLossKind);

/// <summary>
/// Pure, UI-free policy helpers for render loop pause decisions, DXGI occlusion probing,
/// wakeup scheduling, DXGI device-loss classification, and bounded recovery state transitions.
/// </summary>
public static class RenderLoopPolicy
{
    public const int OcclusionProbeIntervalMs = 250;
    public const int PausedPollIntervalMs = 100;
    public const int DxgiStatusOccludedCode = (int)DXGIStatus.Occluded;
    public const int DefaultMaxRecoveryAttempts = 5;
    public const int InitialRecoveryBackoffMs = 250;
    public const int MaxRecoveryBackoffMs = 4000;

    public static bool ShouldPauseRendering(
        FormWindowState? windowState,
        bool controlVisible,
        Size clientSize,
        bool isOccluded = false,
        bool isDeviceLost = false) =>
        isDeviceLost ||
        isOccluded ||
        windowState == FormWindowState.Minimized ||
        !controlVisible ||
        clientSize.Width <= 0 ||
        clientSize.Height <= 0;

    public static PresentOutcome ClassifyPresentResult(Result result)
    {
        if (result == Result.Ok)
            return PresentOutcome.Presented;

        if (result.Code == DxgiStatusOccludedCode)
            return PresentOutcome.Occluded;

        if (result == ResultCode.DeviceRemoved)
            return PresentOutcome.DeviceRemoved;

        if (result == ResultCode.DeviceReset)
            return PresentOutcome.DeviceReset;

        return result.Success ? PresentOutcome.Presented : PresentOutcome.Error;
    }

    public static PresentOutcome ClassifyPresentException(SharpDXException exception)
    {
        if (exception == null)
            return PresentOutcome.Error;

        return ClassifyDeviceLoss(exception.ResultCode) switch
        {
            DxgiDeviceLossKind.DeviceRemoved => PresentOutcome.DeviceRemoved,
            DxgiDeviceLossKind.DeviceReset => PresentOutcome.DeviceReset,
            _ => PresentOutcome.Error,
        };
    }

    public static DxgiDeviceLossKind ClassifyDeviceLoss(Result result)
    {
        if (result == ResultCode.DeviceRemoved)
            return DxgiDeviceLossKind.DeviceRemoved;

        if (result == ResultCode.DeviceReset)
            return DxgiDeviceLossKind.DeviceReset;

        return DxgiDeviceLossKind.None;
    }

    public static DxgiDeviceLossKind ClassifyDeviceLoss(SharpDXException exception) =>
        exception == null ? DxgiDeviceLossKind.None : ClassifyDeviceLoss(exception.ResultCode);

    public static bool IsDeviceLost(Result result) =>
        ClassifyDeviceLoss(result) != DxgiDeviceLossKind.None;

    public static bool IsDeviceLost(SharpDXException exception) =>
        ClassifyDeviceLoss(exception) != DxgiDeviceLossKind.None;

    public static RenderLoopPresentTransition ApplyPresentOutcome(bool currentlyOccluded, PresentOutcome outcome) =>
        outcome switch
        {
            PresentOutcome.Presented => new RenderLoopPresentTransition(
                IsOccluded: false,
                IsDeviceLost: false,
                DeviceLossKind: DxgiDeviceLossKind.None),
            PresentOutcome.Occluded => new RenderLoopPresentTransition(
                IsOccluded: true,
                IsDeviceLost: false,
                DeviceLossKind: DxgiDeviceLossKind.None),
            PresentOutcome.DeviceRemoved => new RenderLoopPresentTransition(
                IsOccluded: false,
                IsDeviceLost: true,
                DeviceLossKind: DxgiDeviceLossKind.DeviceRemoved),
            PresentOutcome.DeviceReset => new RenderLoopPresentTransition(
                IsOccluded: false,
                IsDeviceLost: true,
                DeviceLossKind: DxgiDeviceLossKind.DeviceReset),
            _ => new RenderLoopPresentTransition(
                IsOccluded: currentlyOccluded,
                IsDeviceLost: false,
                DeviceLossKind: DxgiDeviceLossKind.None),
        };

    public static bool ShouldProbeOcclusion(
        bool isOccluded,
        bool isDeviceLost,
        bool isWindowPaused,
        double elapsedSinceLastProbeMs,
        double probeIntervalMs = OcclusionProbeIntervalMs)
    {
        if (!isOccluded || isDeviceLost || isWindowPaused)
            return false;

        if (probeIntervalMs <= 0)
            return true;

        return elapsedSinceLastProbeMs >= probeIntervalMs;
    }

    public static int? ComputeNextWakeupDelayMs(
        bool isDeviceLost,
        bool isWindowPaused,
        bool isOccluded,
        double elapsedSinceLastProbeMs,
        int occlusionProbeIntervalMs = OcclusionProbeIntervalMs,
        int pausedPollIntervalMs = PausedPollIntervalMs)
    {
        if (isDeviceLost)
            return null;

        if (isWindowPaused)
            return Math.Max(1, pausedPollIntervalMs);

        if (isOccluded)
        {
            if (occlusionProbeIntervalMs <= 0)
                return 0;

            double remainingProbeMs = occlusionProbeIntervalMs - Math.Max(0, elapsedSinceLastProbeMs);
            if (remainingProbeMs <= 0)
                return 0;

            return Math.Max(1, (int)Math.Ceiling(remainingProbeMs));
        }

        return 0;
    }

    public static int ComputeRecoveryBackoffMs(
        int failedAttempts,
        int initialDelayMs = InitialRecoveryBackoffMs,
        int maxDelayMs = MaxRecoveryBackoffMs)
    {
        int clampedInitial = Math.Max(1, initialDelayMs);
        int clampedMax = Math.Max(clampedInitial, maxDelayMs);

        if (failedAttempts <= 0)
            return clampedInitial;

        long delay = clampedInitial;
        for (int i = 0; i < failedAttempts && delay < clampedMax; i++)
            delay = Math.Min(clampedMax, delay * 2);

        return (int)Math.Min(clampedMax, delay);
    }

    public static DeviceRecoverySnapshot BeginDeviceRecovery(
        DeviceRecoverySnapshot current,
        DxgiDeviceLossKind lossKind,
        int maxAttempts = DefaultMaxRecoveryAttempts,
        int initialDelayMs = InitialRecoveryBackoffMs)
    {
        if (lossKind == DxgiDeviceLossKind.None)
            return current;

        if (current.State != DeviceRecoveryState.Active)
            return current;

        int boundedMaxAttempts = Math.Max(1, maxAttempts);
        int clampedInitialDelay = Math.Max(1, initialDelayMs);
        return new DeviceRecoverySnapshot(
            DeviceRecoveryState.Recovering,
            lossKind,
            AttemptCount: 0,
            MaxAttempts: boundedMaxAttempts,
            NextRetryDelayMs: clampedInitialDelay);
    }

    public static DeviceRecoverySnapshot ApplyRecoveryAttemptResult(
        DeviceRecoverySnapshot current,
        bool succeeded,
        int initialDelayMs = InitialRecoveryBackoffMs,
        int maxDelayMs = MaxRecoveryBackoffMs)
    {
        int boundedMaxAttempts = current.MaxAttempts > 0 ? current.MaxAttempts : DefaultMaxRecoveryAttempts;
        if (succeeded)
        {
            return new DeviceRecoverySnapshot(
                DeviceRecoveryState.Active,
                DxgiDeviceLossKind.None,
                AttemptCount: 0,
                MaxAttempts: boundedMaxAttempts,
                NextRetryDelayMs: null);
        }

        int nextAttemptCount = current.AttemptCount + 1;
        if (nextAttemptCount >= boundedMaxAttempts)
        {
            return new DeviceRecoverySnapshot(
                DeviceRecoveryState.RecoveryFailed,
                current.DeviceLossKind,
                AttemptCount: nextAttemptCount,
                MaxAttempts: boundedMaxAttempts,
                NextRetryDelayMs: null);
        }

        return new DeviceRecoverySnapshot(
            DeviceRecoveryState.Recovering,
            current.DeviceLossKind,
            AttemptCount: nextAttemptCount,
            MaxAttempts: boundedMaxAttempts,
            NextRetryDelayMs: ComputeRecoveryBackoffMs(nextAttemptCount, initialDelayMs, maxDelayMs));
    }

    public static DeviceRecoverySnapshot RequestManualRecovery(
        DeviceRecoverySnapshot current,
        int maxAttempts = DefaultMaxRecoveryAttempts)
    {
        int boundedMaxAttempts = Math.Max(1, maxAttempts);
        DxgiDeviceLossKind reason = current.DeviceLossKind == DxgiDeviceLossKind.None
            ? DxgiDeviceLossKind.DeviceReset
            : current.DeviceLossKind;

        return new DeviceRecoverySnapshot(
            DeviceRecoveryState.Recovering,
            reason,
            AttemptCount: 0,
            MaxAttempts: boundedMaxAttempts,
            NextRetryDelayMs: 0);
    }

    public static bool ShouldAttemptRecovery(
        DeviceRecoverySnapshot recovery,
        bool isWindowPaused,
        double elapsedSinceLastAttemptMs)
    {
        if (recovery.State != DeviceRecoveryState.Recovering || isWindowPaused)
            return false;

        int targetDelay = Math.Max(0, recovery.NextRetryDelayMs ?? 0);
        return elapsedSinceLastAttemptMs >= targetDelay;
    }

    public static int? ComputeNextWakeupDelayMs(
        DeviceRecoverySnapshot recovery,
        bool isWindowPaused,
        bool isOccluded,
        double elapsedSinceLastEventMs,
        int occlusionProbeIntervalMs = OcclusionProbeIntervalMs,
        int pausedPollIntervalMs = PausedPollIntervalMs)
    {
        if (recovery.State == DeviceRecoveryState.RecoveryFailed)
            return null;

        if (recovery.State == DeviceRecoveryState.Recovering)
        {
            if (isWindowPaused)
                return Math.Max(1, pausedPollIntervalMs);

            int targetDelay = Math.Max(0, recovery.NextRetryDelayMs ?? 0);
            if (targetDelay <= 0)
                return 0;

            double remainingMs = targetDelay - Math.Max(0, elapsedSinceLastEventMs);
            if (remainingMs <= 0)
                return 0;

            return Math.Max(1, (int)Math.Ceiling(remainingMs));
        }

        return ComputeNextWakeupDelayMs(
            isDeviceLost: false,
            isWindowPaused: isWindowPaused,
            isOccluded: isOccluded,
            elapsedSinceLastProbeMs: elapsedSinceLastEventMs,
            occlusionProbeIntervalMs: occlusionProbeIntervalMs,
            pausedPollIntervalMs: pausedPollIntervalMs);
    }

    public static string GetRecoveryStatusMessage(DeviceRecoverySnapshot recovery)
    {
        string dxgiCode = recovery.DeviceLossKind switch
        {
            DxgiDeviceLossKind.DeviceReset => "DXGI_ERROR_DEVICE_RESET",
            DxgiDeviceLossKind.DeviceRemoved => "DXGI_ERROR_DEVICE_REMOVED",
            _ => "device lost",
        };

        int maxAttempts = recovery.MaxAttempts > 0 ? recovery.MaxAttempts : DefaultMaxRecoveryAttempts;
        return recovery.State switch
        {
            DeviceRecoveryState.Recovering =>
                $"3D device lost ({dxgiCode}) — recovering 3D device (attempt {Math.Min(recovery.AttemptCount + 1, maxAttempts)}/{maxAttempts})...",
            DeviceRecoveryState.RecoveryFailed =>
                $"3D device recovery failed ({dxgiCode}) — rendering paused. Save open archives or click Reset 3D Device.",
            _ => string.Empty,
        };
    }

    public static string GetDeviceLossStatusMessage(DxgiDeviceLossKind kind) =>
        kind switch
        {
            DxgiDeviceLossKind.DeviceReset =>
                "3D device reset (DXGI_ERROR_DEVICE_RESET) — rendering paused. Save open archives and restart Industrial Park.",
            DxgiDeviceLossKind.DeviceRemoved =>
                "3D device lost (DXGI_ERROR_DEVICE_REMOVED) — rendering paused. Save open archives and restart Industrial Park.",
            _ =>
                "3D device lost — rendering paused. Save open archives and restart Industrial Park.",
        };

    public static string GetDeviceLossNoticeMessage(DxgiDeviceLossKind kind) =>
        kind switch
        {
            DxgiDeviceLossKind.DeviceReset =>
                "The Direct3D 11 graphics device was reset (DXGI_ERROR_DEVICE_RESET).\n\n" +
                "3D viewport rendering has been paused to prevent a crash. You can still save your open archives and then restart Industrial Park to restore 3D rendering.",
            DxgiDeviceLossKind.DeviceRemoved =>
                "The Direct3D 11 graphics device was removed (DXGI_ERROR_DEVICE_REMOVED).\n\n" +
                "3D viewport rendering has been paused to prevent a crash. You can still save your open archives and then restart Industrial Park to restore 3D rendering.",
            _ =>
                "The Direct3D 11 graphics device is no longer available.\n\n" +
                "3D viewport rendering has been paused to prevent a crash. You can still save your open archives and then restart Industrial Park to restore 3D rendering.",
        };
}
