using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class MainForm
{
    public void UpdateTitleBar()
    {
        if (IsDisposed)
            return;

        bool isDebug = false;
#if DEBUG
        isDebug = true;
#endif

        string title = MainFormWorkspaceCoordinator.BuildTitleBarText(
            ArchiveEditors.Select(ae => new ArchiveTitleEntry(Path.GetFileName(ae.GetCurrentFilePath()), ae.UnsavedChanges)),
            new IPversion().version,
            isDebug);

        // Prevents a crash if form is updated from a different thread.
        if (InvokeRequired)
        {
            Action<string> updateTitleSafe = (string s) => Text = s;
            Invoke(updateTitleSafe, title);
        }
        else
        {
            Text = title;
        }
    }

    private void StatusBarTimer_Tick(object sender, EventArgs e)
    {
        if (IsDisposed || Disposing || WindowState == FormWindowState.Minimized || renderer == null || renderer.sharpFPS == null)
            return;

        if (renderer.IsDeviceLost)
        {
            SetToolStripStatusLabel(RenderLoopPolicy.GetRecoveryStatusMessage(renderer.RecoveryState));
            return;
        }

        if (renderer.isDrawingUI)
        {
            if (!hasUiCursorPosition)
                return;

            var snapshot = new StatusBarSnapshot(true, uiCursorX, uiCursorY, 0f, 0f, 0f, 0f, renderer.sharpFPS.FPS);
            if (lastStatusBarSnapshot == snapshot)
                return;

            lastStatusBarSnapshot = snapshot;
            SetToolStripStatusLabel(MainFormWorkspaceCoordinator.FormatUiStatusBarText(uiCursorX, uiCursorY, renderer.sharpFPS.FPS));
        }
        else
        {
            var pos = renderer.Camera.Position;
            var snapshot = new StatusBarSnapshot(false, pos.X, pos.Y, pos.Z, renderer.Camera.Yaw, renderer.Camera.Pitch, renderer.Camera.Roll, renderer.sharpFPS.FPS);
            if (lastStatusBarSnapshot == snapshot)
                return;

            lastStatusBarSnapshot = snapshot;
            SetToolStripStatusLabel(MainFormWorkspaceCoordinator.FormatCameraStatusBarText(renderer.Camera.ToString(), renderer.sharpFPS.FPS));
        }
    }

    public void SetToolStripStatusLabel(string Text)
    {
        if (toolStripStatusLabelMain.Text != Text)
            toolStripStatusLabelMain.Text = Text;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr Handle;
        public uint Message;
        public UIntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public Point Point;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(out NativeMessage message, IntPtr handle, uint filterMin, uint filterMax, uint removeFlags);

    private static bool IsApplicationIdle() =>
        !PeekMessage(out _, IntPtr.Zero, 0, 0, 0);

    private void StartRenderer()
    {
        if (rendererStarted || IsDisposed || renderer == null || renderer.IsDisposed)
            return;

        rendererStarted = true;
        renderer.DeviceLost += OnRendererDeviceLost;
        renderer.RecoveryStateChanged += OnRendererRecoveryStateChanged;
        Application.Idle += OnApplicationIdle;
        ScheduleRenderWakeup(1);
    }

    private void StopRenderer()
    {
        renderWakeupTimer?.Stop();

        if (!rendererStarted)
            return;

        rendererStarted = false;
        Application.Idle -= OnApplicationIdle;
        if (renderer != null)
        {
            renderer.DeviceLost -= OnRendererDeviceLost;
            renderer.RecoveryStateChanged -= OnRendererRecoveryStateChanged;
        }
    }

    private void StopAndDisposeRenderer()
    {
        StopRenderer();
        renderer?.Dispose();
    }

    private void ScheduleRenderWakeup(int delayMs)
    {
        if (!rendererStarted || IsDisposed || Disposing || renderWakeupTimer == null)
            return;

        int clampedDelay = Math.Max(1, delayMs);
        if (renderWakeupTimer.Interval != clampedDelay)
            renderWakeupTimer.Interval = clampedDelay;
        if (!renderWakeupTimer.Enabled)
            renderWakeupTimer.Start();
    }

    private void RenderWakeupTimer_Tick(object sender, EventArgs e)
    {
        // Processing WM_TIMER ends with WinForms raising Application.Idle once the queue empties.
        renderWakeupTimer?.Stop();
    }

    private void OnApplicationIdle(object sender, EventArgs e)
    {
        if (!rendererStarted || isRenderingFrame || IsDisposed || Disposing ||
            renderPanel == null || renderPanel.IsDisposed || renderer == null || renderer.IsDisposed)
            return;

        renderWakeupTimer?.Stop();
        isRenderingFrame = true;
        try
        {
            while (rendererStarted && !IsDisposed && !Disposing && !renderPanel.IsDisposed && IsApplicationIdle())
            {
                int? nextDelayMs = renderer.StepFrame(renderPanel);
                if (nextDelayMs == null)
                    return;

                if (nextDelayMs.Value > 0)
                {
                    ScheduleRenderWakeup(nextDelayMs.Value);
                    return;
                }
            }
        }
        finally
        {
            isRenderingFrame = false;
        }
    }

    private void InitializeDeviceRecoveryUi()
    {
        toolStripStatusResetDeviceLink = new ToolStripStatusLabel("Reset 3D Device")
        {
            Name = "toolStripStatusResetDeviceLink",
            IsLink = true,
            Visible = false,
            ToolTipText = "Recreate the Direct3D 11 device and reload open archive resources.",
        };
        toolStripStatusResetDeviceLink.Click += (_, _) => Reset3DDevice();

        int mainLabelIndex = statusStrip1.Items.IndexOf(toolStripStatusLabelMain);
        if (mainLabelIndex >= 0)
            statusStrip1.Items.Insert(mainLabelIndex + 1, toolStripStatusResetDeviceLink);
        else
            statusStrip1.Items.Add(toolStripStatusResetDeviceLink);

        reset3DDeviceToolStripMenuItem = new ToolStripMenuItem("Reset 3D Device")
        {
            Name = "reset3DDeviceToolStripMenuItem",
            ToolTipText = "Recreate the Direct3D 11 device and reload textures and models from open archives.",
        };
        reset3DDeviceToolStripMenuItem.Click += (_, _) => Reset3DDevice();

        int refreshIndex = displayToolStripMenuItem.DropDownItems.IndexOf(refreshTexturesAndModelsToolStripMenuItem);
        if (refreshIndex >= 0)
            displayToolStripMenuItem.DropDownItems.Insert(refreshIndex + 1, reset3DDeviceToolStripMenuItem);
        else
            displayToolStripMenuItem.DropDownItems.Add(reset3DDeviceToolStripMenuItem);
    }

    private void Reset3DDevice()
    {
        if (IsDisposed || Disposing || renderer == null || renderer.IsDisposed)
            return;

        renderer.RequestManualDeviceReset();
        ScheduleRenderWakeup(1);
    }

    private void OnRendererDeviceLost(DxgiDeviceLossKind reason)
    {
        lastStatusBarSnapshot = null;

        if (IsDisposed || Disposing || renderer == null)
            return;

        var recoveryState = renderer.RecoveryState;
        SetToolStripStatusLabel(RenderLoopPolicy.GetRecoveryStatusMessage(recoveryState));

        if (recoveryState.NextRetryDelayMs is int retryDelayMs)
            ScheduleRenderWakeup(retryDelayMs);
    }

    private void OnRendererRecoveryStateChanged(DeviceRecoverySnapshot state)
    {
        lastStatusBarSnapshot = null;

        if (IsDisposed || Disposing)
            return;

        switch (state.State)
        {
            case DeviceRecoveryState.Active:
                if (toolStripStatusResetDeviceLink != null)
                    toolStripStatusResetDeviceLink.Visible = false;
                ScheduleRenderWakeup(1);
                break;

            case DeviceRecoveryState.Recovering:
                if (toolStripStatusResetDeviceLink != null)
                    toolStripStatusResetDeviceLink.Visible = false;
                SetToolStripStatusLabel(RenderLoopPolicy.GetRecoveryStatusMessage(state));
                if (state.NextRetryDelayMs is int retryDelayMs)
                    ScheduleRenderWakeup(retryDelayMs);
                break;

            case DeviceRecoveryState.RecoveryFailed:
                renderWakeupTimer?.Stop();
                SetToolStripStatusLabel(RenderLoopPolicy.GetRecoveryStatusMessage(state));
                if (toolStripStatusResetDeviceLink != null)
                    toolStripStatusResetDeviceLink.Visible = true;
                break;
        }
    }

    private SharpDX.Rectangle ViewRectangle => new SharpDX.Rectangle(
        renderPanel.ClientRectangle.X,
        renderPanel.ClientRectangle.Y,
        renderPanel.ClientRectangle.Width,
        renderPanel.ClientRectangle.Height);
}
