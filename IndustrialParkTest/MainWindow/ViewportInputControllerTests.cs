using IndustrialPark;
using SharpDX;
using System.Drawing;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.MainWindow;

public class ViewportInputControllerTests
{
    private sealed class FakeCursorHost : IViewportCursorHost
    {
        private System.Drawing.Point _cursorPosition;

        public System.Drawing.Point CursorPosition
        {
            get => _cursorPosition;
            set
            {
                _cursorPosition = value;
                PositionSetCount++;
            }
        }

        public int PositionSetCount { get; private set; }
        public int HideCount { get; private set; }
        public int ShowCount { get; private set; }
        public ViewportCursorShape LastShape { get; private set; } = ViewportCursorShape.Default;

        public void SetInitialCursorPosition(System.Drawing.Point position)
        {
            _cursorPosition = position;
        }

        public void SetCursorShape(ViewportCursorShape shape)
        {
            LastShape = shape;
        }

        public void HideCursor()
        {
            HideCount++;
        }

        public void ShowCursor()
        {
            ShowCount++;
        }
    }

    [Fact]
    public void ToggleFlyMode_WithHiddenCursor_BalancesHideAndShowCounts()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);
        controller.SetFlyModeCursor(FlyModeCursor.Hide);

        // Entering fly mode hides the cursor once
        controller.ToggleFlyMode();
        Assert.True(controller.IsFlyMode);
        Assert.True(controller.IsCursorHidden);
        Assert.Equal(1, host.HideCount);
        Assert.Equal(0, host.ShowCount);

        // Mouse move while hidden must not hide a second time
        var center = new System.Drawing.Point(500, 500);
        host.SetInitialCursorPosition(center);
        controller.HandleMouseMove(100, 100, MouseButtons.None, Keys.None, isDrawingUi: false, center, new SharpCamera());
        Assert.Equal(1, host.HideCount);
        Assert.Equal(0, host.ShowCount);

        // Toggling off restores cursor immediately once
        controller.ToggleFlyMode();
        Assert.False(controller.IsFlyMode);
        Assert.False(controller.IsCursorHidden);
        Assert.Equal(1, host.HideCount);
        Assert.Equal(1, host.ShowCount);
        Assert.Equal(ViewportCursorShape.Default, host.LastShape);

        // Extra exits must never over-call ShowCursor
        controller.ExitFlyMode();
        Assert.Equal(1, host.ShowCount);
    }

    [Fact]
    public void OnDeactivate_ExitsFlyMode_RestoresHiddenCursor_AndClearsPressedKeys()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);
        controller.SetFlyModeCursor(FlyModeCursor.Hide);
        controller.ToggleFlyMode();
        controller.OnKeyDown(Keys.W);
        controller.OnKeyDown(Keys.ShiftKey);

        Assert.True(controller.IsFlyMode);
        Assert.True(controller.IsCursorHidden);
        Assert.Equal(1, host.HideCount);

        controller.OnDeactivate();

        Assert.False(controller.IsFlyMode);
        Assert.False(controller.IsCursorHidden);
        Assert.Empty(controller.PressedKeys);
        Assert.Equal(1, host.ShowCount);
        Assert.Equal(ViewportCursorShape.Default, host.LastShape);
    }

    [Fact]
    public void ExitFlyMode_OnUiModeEntry_RestoresHiddenCursorImmediately()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);
        controller.SetFlyModeCursor(FlyModeCursor.Hide);
        controller.ToggleFlyMode();

        Assert.True(controller.IsCursorHidden);
        Assert.Equal(1, host.HideCount);

        controller.ExitFlyMode();

        Assert.False(controller.IsFlyMode);
        Assert.False(controller.IsCursorHidden);
        Assert.Equal(1, host.ShowCount);
        Assert.Equal(ViewportCursorShape.Default, host.LastShape);

        // Toggling fly mode while in UI mode keeps fly mode disabled and cursor visible
        controller.ToggleFlyMode(isDrawingUi: true);
        Assert.False(controller.IsFlyMode);
        Assert.False(controller.IsCursorHidden);
        Assert.Equal(1, host.HideCount);
        Assert.Equal(1, host.ShowCount);
    }

    [Fact]
    public void SetFlyModeCursor_LeavingHideWhileInFlyMode_RestoresCursorImmediately()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);
        controller.SetFlyModeCursor(FlyModeCursor.Hide);
        controller.ToggleFlyMode();

        Assert.True(controller.IsCursorHidden);
        Assert.Equal(1, host.HideCount);
        Assert.Equal(0, host.ShowCount);

        controller.SetFlyModeCursor(FlyModeCursor.Crosshair);

        Assert.True(controller.IsFlyMode);
        Assert.False(controller.IsCursorHidden);
        Assert.Equal(1, host.ShowCount);
        Assert.Equal(ViewportCursorShape.Crosshair, host.LastShape);

        // Switching back to Hide hides once again
        controller.SetFlyModeCursor(FlyModeCursor.Hide);
        Assert.True(controller.IsCursorHidden);
        Assert.Equal(2, host.HideCount);

        // Switching to Default restores immediately
        controller.SetFlyModeCursor(FlyModeCursor.Default);
        Assert.False(controller.IsCursorHidden);
        Assert.Equal(2, host.ShowCount);
        Assert.Equal(ViewportCursorShape.Default, host.LastShape);
    }

    [Fact]
    public void HandleMouseMove_InFlyMode_SuppressesZeroDeltaWarp_AndWarpsOnNonZeroDelta()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);
        var camera = new SharpCamera();
        var center = new System.Drawing.Point(400, 300);

        controller.SetFlyMode(true);
        host.SetInitialCursorPosition(center);

        // Zero delta from MouseCenter must not warp Cursor.Position or rotate camera
        controller.HandleMouseMove(200, 150, MouseButtons.None, Keys.None, isDrawingUi: false, center, camera);
        Assert.Equal(0, host.PositionSetCount);
        Assert.Equal(0f, camera.Yaw);
        Assert.Equal(0f, camera.Pitch);

        // Non-zero delta rotates camera with DEFAULT_MOUSE_SPEED_MULT and warps back to center
        host.SetInitialCursorPosition(new System.Drawing.Point(412, 294));
        controller.HandleMouseMove(212, 144, MouseButtons.None, Keys.None, isDrawingUi: false, center, camera);

        Assert.Equal(1, host.PositionSetCount);
        Assert.Equal(center, host.CursorPosition);

        float expectedYaw = -SharpCamera.DEFAULT_SPEED_ROT * (12f * SharpCamera.DEFAULT_MOUSE_SPEED_MULT) / 60f;
        float expectedPitch = -SharpCamera.DEFAULT_SPEED_ROT * (-6f * SharpCamera.DEFAULT_MOUSE_SPEED_MULT) / 60f;
        Assert.Equal(expectedYaw, camera.Yaw, precision: 4);
        Assert.Equal(expectedPitch, camera.Pitch, precision: 4);
    }

    [Fact]
    public void ReconcileModifiers_ClearsStuckModifiersAfterSwallowedKeyUp_AndClearTransientModifiersResetsBeforePopup()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);

        controller.OnKeyDown(Keys.ShiftKey);
        controller.OnKeyDown(Keys.ControlKey);
        controller.OnKeyDown(Keys.W);
        Assert.True(controller.IsShiftPressed);
        Assert.True(controller.IsControlPressed);
        Assert.True(controller.SkipGizmos);

        // Simulate popup opening while Shift/Ctrl held
        controller.ClearTransientModifiers();
        Assert.False(controller.IsShiftPressed);
        Assert.False(controller.IsControlPressed);
        Assert.False(controller.SkipGizmos);
        Assert.Contains(Keys.W, controller.PressedKeys);

        // Simulate KeyUp swallowed while Shift was stuck in PressedKeys
        controller.OnKeyDown(Keys.ShiftKey);
        Assert.True(controller.SkipGizmos);

        controller.ReconcileModifiers(Keys.None);
        Assert.False(controller.IsShiftPressed);
        Assert.False(controller.IsControlPressed);
        Assert.False(controller.SkipGizmos);

        // Live modifier flags re-sync pressed state when held
        controller.ReconcileModifiers(Keys.Control);
        Assert.False(controller.IsShiftPressed);
        Assert.True(controller.IsControlPressed);
        Assert.True(controller.SkipGizmos);
    }

    [Fact]
    public void HandleMouseWheel_MovesCameraWithoutFinishingGizmoDragOrOverwritingLastPointerPosition()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);
        var camera = new SharpCamera();
        var center = new System.Drawing.Point(400, 300);

        // Establish panel-relative pointer position during an active left-button gizmo drag
        var firstMove = controller.HandleMouseMove(120, 80, MouseButtons.Left, Keys.None, isDrawingUi: false, center, camera);
        Assert.False(firstMove.ShouldFinishGizmoMovement);
        Assert.Equal(new System.Drawing.Point(120, 80), controller.LastPointerPosition);

        Vector3 positionBeforeWheel = camera.Position;

        // Scroll wheel during gizmo drag
        controller.HandleMouseWheel(120, isDrawingUi: false, camera);

        Assert.NotEqual(positionBeforeWheel, camera.Position);
        Assert.Equal(new System.Drawing.Point(120, 80), controller.LastPointerPosition);

        // Subsequent drag movement preserves exact panel-relative delta from (120, 80)
        var nextMove = controller.HandleMouseMove(135, 90, MouseButtons.Left, Keys.None, isDrawingUi: false, center, camera);
        Assert.False(nextMove.ShouldFinishGizmoMovement);
        Assert.Equal(15, nextMove.PointerDeltaX);
        Assert.Equal(10, nextMove.PointerDeltaY);
        Assert.Equal(new System.Drawing.Point(135, 90), controller.LastPointerPosition);

        // Wheel in UI mode is a no-op
        Vector3 positionBeforeUiWheel = camera.Position;
        controller.HandleMouseWheel(120, isDrawingUi: true, camera);
        Assert.Equal(positionBeforeUiWheel, camera.Position);
    }

    [Fact]
    public void SyncPointerPosition_EliminatesStaleDeltaOnFirstMoveAfterDownOrEnter()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);
        var camera = new SharpCamera();
        var center = new System.Drawing.Point(400, 300);

        // Previous move left LastPointerPosition at (10, 10)
        controller.HandleMouseMove(10, 10, MouseButtons.None, Keys.None, isDrawingUi: false, center, camera);
        Assert.Equal(new System.Drawing.Point(10, 10), controller.LastPointerPosition);

        // Simulate MouseEnter / MouseDown at (300, 200)
        controller.SyncPointerPosition(300, 200);
        Assert.Equal(new System.Drawing.Point(300, 200), controller.LastPointerPosition);

        var move = controller.HandleMouseMove(305, 208, MouseButtons.Left, Keys.None, isDrawingUi: false, center, camera);
        Assert.Equal(5, move.PointerDeltaX);
        Assert.Equal(8, move.PointerDeltaY);
        Assert.False(move.ShouldFinishGizmoMovement);
    }

    [Fact]
    public void SetFlyMode_WithMouseCenter_WarpsCursorImmediately()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);
        var center = new System.Drawing.Point(640, 360);
        host.SetInitialCursorPosition(new System.Drawing.Point(50, 50));

        controller.SetFlyMode(true, center);

        Assert.True(controller.IsFlyMode);
        Assert.Equal(center, host.CursorPosition);
        Assert.Equal(1, host.PositionSetCount);

        // ToggleFlyMode off does not warp again
        controller.ToggleFlyMode(isDrawingUi: false, center);
        Assert.False(controller.IsFlyMode);
        Assert.Equal(1, host.PositionSetCount);

        // ToggleFlyMode on warps to center again
        host.SetInitialCursorPosition(new System.Drawing.Point(120, 80));
        controller.ToggleFlyMode(isDrawingUi: false, center);
        Assert.True(controller.IsFlyMode);
        Assert.Equal(center, host.CursorPosition);
        Assert.Equal(2, host.PositionSetCount);
    }

    [Fact]
    public void HandleMouseMove_InFlyMode_AppliesCameraRollToLookDelta()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);
        var camera = new SharpCamera { Roll = 90f };
        var center = new System.Drawing.Point(400, 300);

        controller.SetFlyMode(true, center);
        host.SetInitialCursorPosition(new System.Drawing.Point(412, 300)); // +12 X, 0 Y

        controller.HandleMouseMove(212, 150, MouseButtons.None, Keys.None, isDrawingUi: false, center, camera);

        // At Roll = 90°, cos = 0, sin = 1 -> adjustedDeltaX = 0, adjustedDeltaY = +12
        float expectedPitch = -SharpCamera.DEFAULT_SPEED_ROT * (12f * SharpCamera.DEFAULT_MOUSE_SPEED_MULT) / 60f;
        Assert.Equal(0f, camera.Yaw, precision: 4);
        Assert.Equal(expectedPitch, camera.Pitch, precision: 4);
    }

    [Fact]
    public void HandleMouseMove_FinishesGizmoMovementWhenLeftButtonNotPressed()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);
        var camera = new SharpCamera();
        var center = new System.Drawing.Point(400, 300);

        Assert.True(controller.HandleMouseMove(10, 10, MouseButtons.None, Keys.None, false, center, camera).ShouldFinishGizmoMovement);
        Assert.True(controller.HandleMouseMove(15, 15, MouseButtons.Right, Keys.None, false, center, camera).ShouldFinishGizmoMovement);
        Assert.True(controller.HandleMouseMove(20, 20, MouseButtons.Middle, Keys.None, false, center, camera).ShouldFinishGizmoMovement);
        Assert.False(controller.HandleMouseMove(25, 25, MouseButtons.Left, Keys.None, false, center, camera).ShouldFinishGizmoMovement);
        Assert.False(controller.HandleMouseMove(30, 30, MouseButtons.Left | MouseButtons.Right, Keys.None, false, center, camera).ShouldFinishGizmoMovement);
    }

    [Fact]
    public void HandleMouseMove_InFlyMode_DuringGizmoDrag_SuspendsMouseLookAndWarp_KeepsCursorVisible_AndReturnsCleanDeltas()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);
        var camera = new SharpCamera();
        var mouseCenter = new System.Drawing.Point(400, 300);

        controller.SetFlyModeCursor(FlyModeCursor.Hide);
        controller.SetFlyMode(true, mouseCenter);
        Assert.True(controller.IsFlyMode);
        Assert.True(controller.IsCursorHidden);
        Assert.Equal(1, host.HideCount);
        Assert.Equal(1, host.PositionSetCount);

        // Simulate mouse down at panel position (200, 150)
        controller.SyncPointerPosition(200, 150);

        // Dragging a gizmo while Fly Mode is active must not rotate camera or warp cursor
        host.SetInitialCursorPosition(new System.Drawing.Point(425, 315));
        ViewportMouseMoveResult move1 = controller.HandleMouseMove(
            225, 165, MouseButtons.Left, Keys.None, isDrawingUi: false, mouseCenter, camera, isMovingGizmo: true);

        Assert.False(move1.ShouldFinishGizmoMovement);
        Assert.Equal(25, move1.PointerDeltaX);
        Assert.Equal(15, move1.PointerDeltaY);
        Assert.Equal(0f, camera.Yaw);
        Assert.Equal(0f, camera.Pitch);
        Assert.Equal(1, host.PositionSetCount);
        Assert.Equal(new System.Drawing.Point(425, 315), host.CursorPosition);
        Assert.False(controller.IsCursorHidden);
        Assert.Equal(1, host.ShowCount);
        Assert.Equal(ViewportCursorShape.Default, host.LastShape);

        // Second drag step produces accurate incremental delta without extra ShowCursor calls
        host.SetInitialCursorPosition(new System.Drawing.Point(440, 305));
        ViewportMouseMoveResult move2 = controller.HandleMouseMove(
            240, 155, MouseButtons.Left, Keys.None, isDrawingUi: false, mouseCenter, camera, isMovingGizmo: true);

        Assert.False(move2.ShouldFinishGizmoMovement);
        Assert.Equal(15, move2.PointerDeltaX);
        Assert.Equal(-10, move2.PointerDeltaY);
        Assert.Equal(0f, camera.Yaw);
        Assert.Equal(0f, camera.Pitch);
        Assert.Equal(1, host.PositionSetCount);
        Assert.Equal(1, host.ShowCount);
        Assert.Equal(new System.Drawing.Point(240, 155), controller.LastPointerPosition);
    }

    [Fact]
    public void ResumeFlyModeAfterGizmoDrag_RestoresFlyModeCursor_RecentersCursor_AndPreventsStaleDeltaSpike()
    {
        var host = new FakeCursorHost();
        var controller = new ViewportInputController(host);
        var camera = new SharpCamera();
        var mouseCenter = new System.Drawing.Point(500, 400);
        var panelCenter = new System.Drawing.Point(250, 200);

        controller.SetFlyModeCursor(FlyModeCursor.Hide);
        controller.SetFlyMode(true, mouseCenter);
        controller.SyncPointerPosition(panelCenter.X, panelCenter.Y);

        // Perform a gizmo drag away from center
        host.SetInitialCursorPosition(new System.Drawing.Point(560, 430));
        controller.HandleMouseMove(310, 230, MouseButtons.Left, Keys.None, isDrawingUi: false, mouseCenter, camera, isMovingGizmo: true);
        Assert.False(controller.IsCursorHidden);
        Assert.Equal(new System.Drawing.Point(310, 230), controller.LastPointerPosition);
        int warpsBeforeResume = host.PositionSetCount;

        // Finish drag and resume Fly Mode
        controller.ResumeFlyModeAfterGizmoDrag(mouseCenter, panelCenter);

        Assert.True(controller.IsFlyMode);
        Assert.True(controller.IsCursorHidden);
        Assert.Equal(2, host.HideCount);
        Assert.Equal(1, host.ShowCount);
        Assert.Equal(mouseCenter, host.CursorPosition);
        Assert.Equal(warpsBeforeResume + 1, host.PositionSetCount);
        Assert.Equal(panelCenter, controller.LastPointerPosition);

        // Next MouseMove at center produces zero delta and zero camera jump
        ViewportMouseMoveResult postResumeMove = controller.HandleMouseMove(
            panelCenter.X, panelCenter.Y, MouseButtons.None, Keys.None, isDrawingUi: false, mouseCenter, camera, isMovingGizmo: false);

        Assert.Equal(0, postResumeMove.PointerDeltaX);
        Assert.Equal(0, postResumeMove.PointerDeltaY);
        Assert.Equal(0f, camera.Yaw);
        Assert.Equal(0f, camera.Pitch);
        Assert.Equal(warpsBeforeResume + 1, host.PositionSetCount);

        // Resuming while not in Fly Mode is a no-op
        controller.ExitFlyMode();
        int warpsAfterExit = host.PositionSetCount;
        controller.SyncPointerPosition(10, 20);
        controller.ResumeFlyModeAfterGizmoDrag(mouseCenter, panelCenter);
        Assert.Equal(warpsAfterExit, host.PositionSetCount);
        Assert.Equal(new System.Drawing.Point(10, 20), controller.LastPointerPosition);
        Assert.False(controller.IsCursorHidden);
    }

    [Fact]
    public void ShouldFinishGizmoMovementOnMouseUp_OnlyReturnsTrueForLeftButton()
    {
        Assert.True(ViewportInputController.ShouldFinishGizmoMovementOnMouseUp(MouseButtons.Left));
        Assert.True(ViewportInputController.ShouldFinishGizmoMovementOnMouseUp(MouseButtons.Left | MouseButtons.Right));

        Assert.False(ViewportInputController.ShouldFinishGizmoMovementOnMouseUp(MouseButtons.None));
        Assert.False(ViewportInputController.ShouldFinishGizmoMovementOnMouseUp(MouseButtons.Right));
        Assert.False(ViewportInputController.ShouldFinishGizmoMovementOnMouseUp(MouseButtons.Middle));
        Assert.False(ViewportInputController.ShouldFinishGizmoMovementOnMouseUp(MouseButtons.XButton1));
        Assert.False(ViewportInputController.ShouldFinishGizmoMovementOnMouseUp(MouseButtons.XButton2));
        Assert.False(ViewportInputController.ShouldFinishGizmoMovementOnMouseUp(MouseButtons.Right | MouseButtons.Middle));
    }
}
