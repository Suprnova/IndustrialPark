using SharpDX;
using SharpDX.DXGI;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace IndustrialPark;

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

public readonly record struct RenderLoopPresentTransition(
    bool IsOccluded,
    bool IsDeviceLost,
    DxgiDeviceLossKind DeviceLossKind);

/// <summary>
/// Pure, UI-free policy helpers for render loop pause decisions, DXGI occlusion probing,
/// VSync-off frame pacing, and DXGI device-loss classification.
/// </summary>
public static class RenderLoopPolicy
{
    public const double DefaultVSyncOffFrameIntervalMs = 1000.0 / 60.0;
    public const int OcclusionProbeIntervalMs = 250;
    public const int PausedPollIntervalMs = 100;
    public const int DxgiStatusOccludedCode = (int)DXGIStatus.Occluded;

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

    public static int ComputeVSyncOffDelayMs(
        double elapsedSinceLastFrameMs,
        double targetFrameIntervalMs = DefaultVSyncOffFrameIntervalMs)
    {
        if (targetFrameIntervalMs <= 0)
            return 0;

        if (elapsedSinceLastFrameMs < 0)
            return (int)Math.Ceiling(targetFrameIntervalMs);

        double remainingMs = targetFrameIntervalMs - elapsedSinceLastFrameMs;
        if (remainingMs <= 0)
            return 0;

        return Math.Max(1, (int)Math.Ceiling(remainingMs));
    }

    public static int? ComputeNextWakeupDelayMs(
        bool isDeviceLost,
        bool isWindowPaused,
        bool isOccluded,
        bool vSyncEnabled,
        double elapsedSinceLastFrameMs,
        double elapsedSinceLastProbeMs,
        double targetVSyncOffIntervalMs = DefaultVSyncOffFrameIntervalMs,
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

        if (!vSyncEnabled)
            return ComputeVSyncOffDelayMs(elapsedSinceLastFrameMs, targetVSyncOffIntervalMs);

        return 0;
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
