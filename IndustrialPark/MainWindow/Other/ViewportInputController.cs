using SharpDX;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow.Other;

public enum ViewportCursorShape
{
    Default,
    Crosshair
}

public interface IViewportCursorHost
{
    System.Drawing.Point CursorPosition { get; set; }
    void SetCursorShape(ViewportCursorShape shape);
    void HideCursor();
    void ShowCursor();
}

public readonly record struct ViewportMouseMoveResult(
    bool ShouldFinishGizmoMovement,
    int PointerDeltaX,
    int PointerDeltaY);

internal sealed class ViewportInputController
{
    private readonly IViewportCursorHost _cursorHost;

    public ViewportInputController(IViewportCursorHost cursorHost)
    {
        _cursorHost = cursorHost ?? throw new ArgumentNullException(nameof(cursorHost));
    }

    public bool IsFlyMode { get; private set; }
    public bool IsCursorHidden { get; private set; }
    public FlyModeCursor FlyModeCursor { get; private set; } = FlyModeCursor.Crosshair;
    public HashSet<Keys> PressedKeys { get; } = new();
    public System.Drawing.Point LastPointerPosition { get; private set; }

    public bool IsShiftPressed => PressedKeys.Contains(Keys.ShiftKey);
    public bool IsControlPressed => PressedKeys.Contains(Keys.ControlKey);
    public bool SkipGizmos => IsShiftPressed || IsControlPressed;

    public void OnKeyDown(Keys keyCode)
    {
        PressedKeys.Add(keyCode);
    }

    public void OnKeyUp(Keys keyCode)
    {
        PressedKeys.Remove(keyCode);
    }

    public void ReconcileModifiers(Keys liveModifiers)
    {
        if ((liveModifiers & Keys.Shift) != 0)
            PressedKeys.Add(Keys.ShiftKey);
        else
            PressedKeys.Remove(Keys.ShiftKey);

        if ((liveModifiers & Keys.Control) != 0)
            PressedKeys.Add(Keys.ControlKey);
        else
            PressedKeys.Remove(Keys.ControlKey);
    }

    public void ClearTransientModifiers()
    {
        PressedKeys.Remove(Keys.ShiftKey);
        PressedKeys.Remove(Keys.ControlKey);
    }

    public void OnDeactivate()
    {
        PressedKeys.Clear();
        ExitFlyMode();
    }

    public void SyncPointerPosition(int x, int y)
    {
        LastPointerPosition = new System.Drawing.Point(x, y);
    }

    public void ToggleFlyMode(bool isDrawingUi = false, System.Drawing.Point? mouseCenter = null)
    {
        if (isDrawingUi)
        {
            ExitFlyMode();
            return;
        }

        SetFlyMode(!IsFlyMode, mouseCenter);
    }

    public void SetFlyMode(bool enabled, System.Drawing.Point? mouseCenter = null)
    {
        if (enabled)
        {
            IsFlyMode = true;
            ApplyFlyModeCursor();
            if (mouseCenter.HasValue)
                _cursorHost.CursorPosition = mouseCenter.Value;
        }
        else
        {
            ExitFlyMode();
        }
    }

    public void ExitFlyMode()
    {
        IsFlyMode = false;
        EnsureCursorVisible();
        _cursorHost.SetCursorShape(ViewportCursorShape.Default);
    }

    public void SetFlyModeCursor(FlyModeCursor cursor)
    {
        FlyModeCursor = cursor;

        if (cursor != FlyModeCursor.Hide)
            EnsureCursorVisible();

        if (IsFlyMode)
            ApplyFlyModeCursor();
    }

    public void ResumeFlyModeAfterGizmoDrag(System.Drawing.Point mouseCenter, System.Drawing.Point? pointerPosition = null)
    {
        if (!IsFlyMode)
            return;

        ApplyFlyModeCursor();
        _cursorHost.CursorPosition = mouseCenter;
        LastPointerPosition = pointerPosition ?? mouseCenter;
    }

    public static bool ShouldFinishGizmoMovementOnMouseUp(MouseButtons button) =>
        (button & MouseButtons.Left) != 0;

    public ViewportMouseMoveResult HandleMouseMove(
        int x,
        int y,
        MouseButtons buttons,
        Keys liveModifiers,
        bool isDrawingUi,
        System.Drawing.Point mouseCenter,
        SharpCamera camera,
        bool isMovingGizmo = false)
    {
        ReconcileModifiers(liveModifiers);

        bool shouldFinishGizmoMovement = (buttons & MouseButtons.Left) == 0;
        int deltaX = x - LastPointerPosition.X;
        int deltaY = y - LastPointerPosition.Y;

        if (!isDrawingUi)
        {
            if (IsFlyMode)
            {
                if (isMovingGizmo)
                {
                    EnsureCursorVisible();
                    _cursorHost.SetCursorShape(ViewportCursorShape.Default);
                }
                else
                {
                    ApplyFlyModeCursor();

                    System.Drawing.Point currentCursor = _cursorHost.CursorPosition;
                    int cursorDeltaX = currentCursor.X - mouseCenter.X;
                    int cursorDeltaY = currentCursor.Y - mouseCenter.Y;

                    if (cursorDeltaX != 0 || cursorDeltaY != 0)
                    {
                        if (camera != null)
                            ApplyMouseLook(camera, cursorDeltaX, cursorDeltaY);

                        _cursorHost.CursorPosition = mouseCenter;
                    }
                }
            }
            else
            {
                EnsureCursorVisible();
                _cursorHost.SetCursorShape(ViewportCursorShape.Default);

                if (buttons == MouseButtons.Middle && camera != null)
                {
                    if (IsControlPressed)
                    {
                        camera.AddPositionForward(-deltaY * SharpCamera.DEFAULT_MOUSE_SPEED_MULT);
                    }
                    else if (IsShiftPressed && !PressedKeys.Contains(Keys.W) && !PressedKeys.Contains(Keys.A) && !PressedKeys.Contains(Keys.S) && !PressedKeys.Contains(Keys.D))
                    {
                        camera.AddPositionSideways(deltaX * SharpCamera.DEFAULT_MOUSE_SPEED_MULT);
                        camera.AddPositionUp(deltaY * SharpCamera.DEFAULT_MOUSE_SPEED_MULT);
                    }
                    else
                    {
                        ApplyMouseLook(camera, deltaX, deltaY);
                    }
                }
            }
        }

        LastPointerPosition = new System.Drawing.Point(x, y);
        return new ViewportMouseMoveResult(shouldFinishGizmoMovement, deltaX, deltaY);
    }

    public void HandleMouseWheel(int wheelDelta, bool isDrawingUi, SharpCamera camera)
    {
        if (isDrawingUi || wheelDelta == 0 || camera == null)
            return;

        camera.AddPositionForward(wheelDelta * SharpCamera.DEFAULT_MOUSE_SPEED_MULT);
    }

    private static void ApplyMouseLook(SharpCamera camera, int deltaX, int deltaY)
    {
        float rollRadians = MathUtil.DegreesToRadians(camera.Roll);
        float cos = MathF.Cos(rollRadians);
        float sin = MathF.Sin(rollRadians);
        float adjustedDeltaX = deltaX * cos - deltaY * sin;
        float adjustedDeltaY = deltaX * sin + deltaY * cos;
        camera.AddYaw(adjustedDeltaX * SharpCamera.DEFAULT_MOUSE_SPEED_MULT);
        camera.AddPitch(adjustedDeltaY * SharpCamera.DEFAULT_MOUSE_SPEED_MULT);
    }

    private void ApplyFlyModeCursor()
    {
        switch (FlyModeCursor)
        {
            case FlyModeCursor.Default:
                EnsureCursorVisible();
                _cursorHost.SetCursorShape(ViewportCursorShape.Default);
                break;
            case FlyModeCursor.Crosshair:
                EnsureCursorVisible();
                _cursorHost.SetCursorShape(ViewportCursorShape.Crosshair);
                break;
            case FlyModeCursor.Hide:
                EnsureCursorHidden();
                break;
        }
    }

    private void EnsureCursorHidden()
    {
        if (!IsCursorHidden)
        {
            IsCursorHidden = true;
            _cursorHost.HideCursor();
        }
    }

    private void EnsureCursorVisible()
    {
        if (IsCursorHidden)
        {
            IsCursorHidden = false;
            _cursorHost.ShowCursor();
        }
    }
}
