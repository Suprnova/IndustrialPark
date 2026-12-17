using SharpDX;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace IndustrialPark;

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

    public void ToggleFlyMode(bool isDrawingUi = false)
    {
        if (isDrawingUi)
        {
            ExitFlyMode();
            return;
        }

        SetFlyMode(!IsFlyMode);
    }

    public void SetFlyMode(bool enabled)
    {
        if (enabled)
        {
            IsFlyMode = true;
            ApplyFlyModeCursor();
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

    public ViewportMouseMoveResult HandleMouseMove(
        int x,
        int y,
        MouseButtons buttons,
        Keys liveModifiers,
        bool isDrawingUi,
        System.Drawing.Point mouseCenter,
        SharpCamera camera)
    {
        ReconcileModifiers(liveModifiers);

        bool shouldFinishGizmoMovement = buttons == MouseButtons.None;
        int deltaX = x - LastPointerPosition.X;
        int deltaY = y - LastPointerPosition.Y;

        if (!isDrawingUi)
        {
            if (IsFlyMode)
            {
                ApplyFlyModeCursor();

                System.Drawing.Point currentCursor = _cursorHost.CursorPosition;
                int cursorDeltaX = currentCursor.X - mouseCenter.X;
                int cursorDeltaY = currentCursor.Y - mouseCenter.Y;

                if (cursorDeltaX != 0 || cursorDeltaY != 0)
                {
                    if (camera != null)
                    {
                        camera.AddYaw(cursorDeltaX * SharpCamera.DEFAULT_MOUSE_SPEED_MULT);
                        camera.AddPitch(cursorDeltaY * SharpCamera.DEFAULT_MOUSE_SPEED_MULT);
                    }

                    _cursorHost.CursorPosition = mouseCenter;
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
                        float rollRadians = MathUtil.DegreesToRadians(camera.Roll);
                        float adjustedDeltaX = deltaX * (float)Math.Cos(rollRadians) - deltaY * (float)Math.Sin(rollRadians);
                        float adjustedDeltaY = deltaX * (float)Math.Sin(rollRadians) + deltaY * (float)Math.Cos(rollRadians);
                        camera.AddYaw(adjustedDeltaX * SharpCamera.DEFAULT_MOUSE_SPEED_MULT);
                        camera.AddPitch(adjustedDeltaY * SharpCamera.DEFAULT_MOUSE_SPEED_MULT);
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
