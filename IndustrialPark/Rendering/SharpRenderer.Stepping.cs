using IndustrialPark.ArchiveEditors;
using System;
using System.Windows.Forms;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Rendering;

public partial class SharpRenderer
{
    private static readonly FrameStepCoordinator DefaultFrameStepCoordinator = new();

    private static bool IsWindowPaused(Control control)
    {
        if (control == null || control.IsDisposed)
            return true;

        Form form = control.FindForm();
        return ShouldPauseRendering(form?.WindowState, control.Visible, control.ClientSize);
    }

    private bool ShouldPauseRendering(Control control)
    {
        if (control == null || control.IsDisposed)
            return true;

        Form form = control.FindForm();
        return ShouldPauseRendering(form?.WindowState, control.Visible, control.ClientSize, IsOccluded, IsDeviceLost);
    }

    /// <summary>
    /// Advances rendering by at most one frame when invoked from WinForms Application.Idle.
    /// Returns null when rendering is permanently stopped (disposed or device lost),
    /// 0 when ready to render again immediately on the next idle iteration, or a positive
    /// millisecond delay to schedule the wakeup timer without busy-waiting.
    /// </summary>
    public int? StepFrame(Control control)
    {
        bool occluded = IsOccluded;
        var callbacks = new RendererFrameStepCallbacks(this, control);
        int? result = DefaultFrameStepCoordinator.Step(
            isDisposed: disposed,
            hasDeviceOrRecoveryOverride: device != null || RecoveryAttemptOverride != null,
            isWindowPaused: IsWindowPaused(control),
            recoveryState: ref _recoveryState,
            isOccluded: ref occluded,
            lastRecoveryAttemptTimestamp: ref _lastRecoveryAttemptTimestamp,
            lastOcclusionProbeTimestamp: ref _lastOcclusionProbeTimestamp,
            callbacks: in callbacks);
        IsOccluded = occluded;
        return result;
    }

    private readonly struct RendererFrameStepCallbacks : IFrameStepCallbacks
    {
        private readonly SharpRenderer _renderer;
        private readonly Control _control;

        public RendererFrameStepCallbacks(SharpRenderer renderer, Control control)
        {
            _renderer = renderer;
            _control = control;
        }

        public void ResetStopwatch() => _renderer.ResetStopwatchIfRunning();

        public bool TryRecoverDevice() => _renderer.TryRecoverDevice();

        public void OnRecoveryStateChanged(DeviceRecoverySnapshot recoveryState) =>
            _renderer.RecoveryStateChanged?.Invoke(recoveryState);

        public PresentOutcome TestPresent() => _renderer.device.TestPresent();

        public PresentOutcome RenderFrame() => _renderer.MainLoop(_control.ClientSize);

        public void HandleDeviceLoss(DxgiDeviceLossKind kind) => _renderer.HandleDeviceLoss(kind);
    }

    private void ResetStopwatchIfRunning()
    {
        if (stopwatch != null && stopwatch.IsRunning)
            stopwatch.Reset();
    }

    internal void StepFlySession()
    {
        var mode = flySessionMode;
        if (mode == FlySessionMode.None)
            return;

        var editor = flyToPlay;
        if (!IsFlyEditorAlive(editor))
        {
            StopFly();
            return;
        }

        if (mode == FlySessionMode.Recording)
            editor.Record();
        else if (mode == FlySessionMode.Playing)
            editor.Play();
    }

    internal void StepFlySession(
        Func<InternalFlyEditor, bool> isAlive,
        Action<InternalFlyEditor> record,
        Action<InternalFlyEditor> play)
    {
        var mode = flySessionMode;
        if (mode == FlySessionMode.None)
            return;

        var editor = flyToPlay;
        if (editor == null || !isAlive(editor))
        {
            StopFly();
            return;
        }

        if (mode == FlySessionMode.Recording)
            record(editor);
        else if (mode == FlySessionMode.Playing)
            play(editor);
    }

    internal void SetFlySessionStateForTest(FlySessionMode mode, InternalFlyEditor editor)
    {
        flySessionMode = mode;
        flyToPlay = editor;
    }
}
