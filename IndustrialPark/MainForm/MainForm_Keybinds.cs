using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class MainForm
{
    private sealed class MainFormCursorHost(MainForm owner) : IViewportCursorHost
    {
        public System.Drawing.Point CursorPosition
        {
            get => Cursor.Position;
            set => Cursor.Position = value;
        }

        public void SetCursorShape(ViewportCursorShape shape)
        {
            Cursor target = shape == ViewportCursorShape.Crosshair ? Cursors.Cross : Cursors.Default;
            if (owner.Cursor != target)
                owner.Cursor = target;
        }

        public void HideCursor() => Cursor.Hide();

        public void ShowCursor() => Cursor.Show();
    }

    private readonly ViewportInputController _viewportInput;
    private System.Drawing.Point MouseCenter;
    public bool TranslucentWhenOutOfFocus;

    private void renderPanel_MouseClick(object sender, MouseEventArgs e)
    {
        _viewportInput.ReconcileModifiers(ModifierKeys);

        if (e.Button == MouseButtons.Left)
        {
            ScreenClicked(ViewRectangle, e.X, e.Y, false);
        }
        else if (e.Button == MouseButtons.Right && PressedKeys.Contains(Keys.ShiftKey))
        {
            Vector3 Position = GetScreenClickedPosition(ViewRectangle, e.X, e.Y);

            if (Program.ArchiveManager.GetTargetArchiveEditor() is ArchiveEditor archiveEditor)
                archiveEditor.PlaceTemplate(CurrentAssetTemplate, Position);
            else
            {
                _viewportInput.ClearTransientModifiers();
                MessageBox.Show($"The template could not be placed because no Archive Editor is selected as the target.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        else if (e.Button == MouseButtons.Right)
        {
            var selected = ArchiveEditors.Any(ae => ae.HasSelectedAssets);

            contextUndoToolStripMenuItem.Enabled = Program.UndoBuffer.CanUndo;
            contextRedoToolStripMenuItem.Enabled = Program.UndoBuffer.CanRedo;
            contextHideToolStripMenuItem.Enabled = selected;
            contextCopyToolStripMenuItem.Enabled = selected;
            contextPasteToolStripMenuItem.Enabled = Program.ArchiveManager.GetTargetArchiveEditor() is ArchiveEditor target && (target.archive.AutoLayers || target.SelectedLayerIndex != -1);
            contextEditDataToolStripMenuItem.Enabled = selected;
            contextRemoveToolStripMenuItem.Enabled = selected;

            _viewportInput.ClearTransientModifiers();
            contextMenuStripMain.Show(renderPanel.PointToScreen(e.Location));
        }
    }

    private void renderPanel_MouseMove(object sender, MouseEventArgs e)
    {
        if (renderer.isDrawingUI && renderPanel.ClientRectangle.Width > 0 && renderPanel.ClientRectangle.Height > 0)
        {
            uiCursorX = (e.X - renderPanel.ClientRectangle.X) * 640f / renderPanel.ClientRectangle.Width;
            uiCursorY = (e.Y - renderPanel.ClientRectangle.Y) * 480f / renderPanel.ClientRectangle.Height;
            hasUiCursorPosition = true;
        }

        ViewportMouseMoveResult moveResult = _viewportInput.HandleMouseMove(
            e.X,
            e.Y,
            e.Button,
            ModifierKeys,
            renderer.isDrawingUI,
            MouseCenter,
            renderer.Camera);

        if (moveResult.ShouldFinishGizmoMovement)
            ScreenUnclicked();

        if (gizmoManager.IsMovingGizmo)
        {
            var grid = _keybindRegistry.IsSnapToGridPressed(PressedKeys);

            gizmoManager.MouseMoveGizmos(renderer.viewProjection, moveResult.PointerDeltaX, moveResult.PointerDeltaY, grid);
        }
    }

    private void MainForm_MouseWheel(object sender, MouseEventArgs e)
    {
        _viewportInput.HandleMouseWheel(e.Delta, renderer.isDrawingUI, renderer.Camera);
    }

    private void renderPanel_MouseDown(object sender, MouseEventArgs e)
    {
        _viewportInput.ReconcileModifiers(ModifierKeys);
        _viewportInput.SyncPointerPosition(e.X, e.Y);

        if (e.Button == MouseButtons.Left)
            ScreenClicked(ViewRectangle, e.X, e.Y, true);
    }

    private void renderPanel_MouseEnter(object sender, EventArgs e)
    {
        var pointer = renderPanel.PointToClient(Cursor.Position);
        _viewportInput.SyncPointerPosition(pointer.X, pointer.Y);
    }

    private void renderPanel_MouseUp(object sender, MouseEventArgs e)
    {
        ScreenUnclicked();
    }

    private void renderPanel_MouseLeave(object sender, EventArgs e)
    {
        ScreenUnclicked();
    }

    public void ScreenClicked(Rectangle viewRectangle, int X, int Y, bool isMouseDown)
    {
        if (gizmoManager.IsMovingGizmo)
            return;

        bool addToSelection = PressedKeys.Contains(Keys.ShiftKey);
        bool toggleSelection = PressedKeys.Contains(Keys.ControlKey);

        Ray ray = Ray.GetPickRay(X, Y, new Viewport(viewRectangle), renderer.viewProjection);

        if (isMouseDown)
        {
            if (!addToSelection && !toggleSelection)
                gizmoManager.TrySelectGizmo(ray);
        }
        else
        {
            // both ctrl and shift
            var removeFromSelection = addToSelection && toggleSelection;

            // asset previous selection state must be equal to this, ignored if null
            bool? alreadySelectedFilter = removeFromSelection ? true : addToSelection ? false : null;

            uint? clickedAssetID = renderer.Assets.GetClickedAssetID(renderer, ray, alreadySelectedFilter);
            ArchiveEditor archive = clickedAssetID.HasValue
                ? Program.ArchiveManager.ArchiveEditorContainingAsset(clickedAssetID.Value)
                : null;
            AssetHost clickedHost = null;
            if (clickedAssetID.HasValue && archive?.archive != null)
                archive.archive.TryGetHost(clickedAssetID.Value, out clickedHost);

            if (!clickedAssetID.HasValue && (addToSelection || toggleSelection))
                return;

            foreach (ArchiveEditor ae in ArchiveEditors)
                if (removeFromSelection)
                    ae.RemoveFromSelection(ae == archive ? clickedAssetID : null);
                else
                    ae.SetSelectedHost(ae == archive ? clickedHost : null, addToSelection, toggleSelection);
            if (Program.EditorManager.AutoDockSelectedAssetEditors)
                renderPanel.Focus();
        }
    }

    public Vector3 GetScreenClickedPosition(Rectangle viewRectangle, int X, int Y) =>
        renderer.Assets.GetRayIntersectionPosition(renderer, Ray.GetPickRay(X, Y, new Viewport(viewRectangle), renderer.viewProjection));

    public void ScreenUnclicked()
    {
        gizmoManager.FinishGizmoMovement();
    }

    private void MouseModeToggle()
    {
        _viewportInput.ToggleFlyMode(renderer.isDrawingUI, MouseCenter);
    }

    private void ResetMouseCenter(object sender, EventArgs e)
    {
        MouseCenter = renderPanel.PointToScreen(new System.Drawing.Point(renderPanel.Width / 2, renderPanel.Height / 2));
    }

    public void KeyboardController()
    {
        _viewportInput.ReconcileModifiers(ModifierKeys);
        gizmoManager.SkipGizmos = _viewportInput.SkipGizmos;

        if (!renderPanel.Focused || renderer.isDrawingUI)
            return;

        if (PressedKeys.Contains(Keys.A) && PressedKeys.Contains(Keys.ControlKey))
            renderer.Camera.AddYaw(-renderer.TransformScaleFactor);
        else if (PressedKeys.Contains(Keys.A))
            renderer.Camera.AddPositionSideways(renderer.TransformScaleFactor);
        else if (PressedKeys.Contains(Keys.D) && PressedKeys.Contains(Keys.ControlKey))
            renderer.Camera.AddYaw(renderer.TransformScaleFactor);
        else if (PressedKeys.Contains(Keys.D))
            renderer.Camera.AddPositionSideways(-renderer.TransformScaleFactor);

        if (PressedKeys.Contains(Keys.W) && PressedKeys.Contains(Keys.ControlKey))
            renderer.Camera.AddPitch(-renderer.TransformScaleFactor);
        else if (PressedKeys.Contains(Keys.W) && PressedKeys.Contains(Keys.ShiftKey))
            renderer.Camera.AddPositionUp(renderer.TransformScaleFactor);
        else if (PressedKeys.Contains(Keys.W))
            renderer.Camera.AddPositionForward(renderer.TransformScaleFactor);
        else if (PressedKeys.Contains(Keys.S) && PressedKeys.Contains(Keys.ControlKey) && !PressedKeys.Contains(Keys.ShiftKey))
            renderer.Camera.AddPitch(renderer.TransformScaleFactor);
        else if (PressedKeys.Contains(Keys.S) && PressedKeys.Contains(Keys.ShiftKey) && !PressedKeys.Contains(Keys.ControlKey))
            renderer.Camera.AddPositionUp(-renderer.TransformScaleFactor);
        else if (PressedKeys.Contains(Keys.S) && !PressedKeys.Contains(Keys.ShiftKey) && !PressedKeys.Contains(Keys.ControlKey))
            renderer.Camera.AddPositionForward(-renderer.TransformScaleFactor);

        if (PressedKeys.Contains(Keys.Q) && PressedKeys.Contains(Keys.ControlKey))
            renderer.Camera.AddRoll(renderer.TransformScaleFactor);
        else if (PressedKeys.Contains(Keys.Q))
            renderer.Camera.AddPositionUp(-renderer.TransformScaleFactor);
        else if (PressedKeys.Contains(Keys.E) && PressedKeys.Contains(Keys.ControlKey))
            renderer.Camera.AddRoll(-renderer.TransformScaleFactor);
        else if (PressedKeys.Contains(Keys.E))
            renderer.Camera.AddPositionUp(renderer.TransformScaleFactor);
    }

    private HashSet<Keys> PressedKeys => _viewportInput.PressedKeys;

    private void MainForm_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled)
            return;

        _viewportInput.OnKeyDown(e.KeyCode);
        _viewportInput.ReconcileModifiers(e.Modifiers);

        Keys modifiers = e.Modifiers & (Keys.Control | Keys.Shift | Keys.Alt);

        if ((e.KeyCode == Keys.Y && modifiers == Keys.Control) ||
            (e.KeyCode == Keys.Z && modifiers == (Keys.Control | Keys.Shift)))
        {
            Program.UndoBuffer.Redo();
            e.Handled = true;
            return;
        }
        else if (e.KeyCode == Keys.Z && modifiers == Keys.Control)
        {
            Program.UndoBuffer.Undo();
            e.Handled = true;
            return;
        }
        else if (e.KeyCode == Keys.S && modifiers == (Keys.Control | Keys.Shift))
        {
            saveAllOpenHIPsToolStripMenuItem.PerformClick();
            e.Handled = true;
            return;
        }

        if (!renderPanel.Focused)
            return;

        if (_keybindRegistry.TryGetAction(e.KeyCode, e.Modifiers, out var action))
        {
            HandleAction(action);
            e.Handled = true;
            return;
        }

        // Open archive editors with ctrl and 1-9
        if (PressedKeys.Contains(Keys.ControlKey))
        {
            // in enum, Keys.D1 through Keys.D9 are numbers 49 to 57.
            int numberKeyOffset = 49;
            var editorsToShow = new List<ArchiveEditor>();

            foreach (var item in PressedKeys)
            {
                if ((int)item >= numberKeyOffset
                    && (int)item <= numberKeyOffset + 8
                    && (int)item - numberKeyOffset < ArchiveEditors.Count)
                {
                    editorsToShow.Add(ArchiveEditors[(int)item - numberKeyOffset]);
                    e.Handled = true;
                }
            }

            foreach (var ae in editorsToShow)
                Program.ArchiveManager.ShowArchiveEditor(ae, this);
        }
    }

    private void MainForm_KeyUp(object sender, KeyEventArgs e)
    {
        _viewportInput.OnKeyUp(e.KeyCode);
    }

    private void MainForm_Deactivate(object sender, EventArgs e)
    {
        ScreenUnclicked();
        _viewportInput.OnDeactivate();
    }

    private readonly KeybindRegistry _keybindRegistry = new();

    public record KeyBinding(Keys Key, Keys Modifiers = Keys.None)
    {
        private const uint MapVirtualKeyToChar = 2;

        [DllImport("user32.dll")]
        private static extern nint GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKeyEx(uint uCode, uint uMapType, nint dwhkl);

        private static string GetKeyName(Keys key)
        {
            uint virtualKey = (uint)key & (uint)Keys.KeyCode;
            uint character = MapVirtualKeyEx(virtualKey, MapVirtualKeyToChar, GetKeyboardLayout(0));

            // MapVirtualKeyEx returns the unshifted character for the active layout.
            // A dead key is indicated by the high bit and cannot be displayed by itself.
            if ((character & 0x80000000) == 0 && character is >= 0x20 and <= char.MaxValue)
                return ((char)character).ToString();

            return key.ToString();
        }

        public override string ToString()
        {
            var result = new StringBuilder();
            if (Modifiers.HasFlag(Keys.Control))
                result.Append("Ctrl + ");
            if (Modifiers.HasFlag(Keys.Shift))
                result.Append("Shift + ");
            if (Modifiers.HasFlag(Keys.Alt))
                result.Append("Alt + ");
            result.Append(GetKeyName(Key));
            return result.ToString();
        }
    }

    public KeyBinding GetKeyBind(KeyboardAction editorAction) =>
        _keybindRegistry.GetKeyBind(editorAction);

    public bool IsKeyBindPreset(KeyboardAction editorAction) =>
        _keybindRegistry.IsKeyBindPreset(editorAction);

    public void SetKeyBind(KeyboardAction editorAction, KeyBinding binding, bool displayError)
    {
        if (!_keybindRegistry.SetKeyBind(editorAction, binding) && displayError)
            MessageBox.Show($"The binding {binding} is already assigned and cannot be changed.", "Key Binding Conflict", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    public void ResetKeyBind(KeyboardAction editorAction) =>
        _keybindRegistry.ResetKeyBind(editorAction);

    public void RemoveKeyBind(KeyboardAction editorAction) =>
        _keybindRegistry.RemoveKeyBind(editorAction);

    public void ResetKeyBinds(bool useClassic) =>
        _keybindRegistry.ResetKeyBinds(useClassic);

    public void HandleAction(KeyboardAction action)
    {
        // note: only do perform click on buttons from menuStrip1 and toolStripMain
        switch (action)
        {
            case KeyboardAction.Copy:
                Program.ArchiveManager.CopySelectedAssets(PressedKeys.Contains(Keys.ShiftKey));
                break;
            case KeyboardAction.Paste:
                Program.ArchiveManager.PasteAssets();
                return;
            case KeyboardAction.Delete:
                Program.ArchiveManager.DeleteSelectedAssets();
                return;
            case KeyboardAction.ResetCamera:
                renderer.Camera.Reset();
                return;
            case KeyboardAction.ResetRoll:
                renderer.Camera.ResetRoll();
                return;
            case KeyboardAction.ToggleMouseMode:
                MouseModeToggle();
                return;
            case KeyboardAction.NewArchiveEditor:
                AddArchiveEditor(recalculateMatrices: false);
                return;
            case KeyboardAction.OpenLevel:
                new OpenLevel().Show(this);
                return;
            case KeyboardAction.SelectPreviousTemplate:
                SelectPreviousTemplate();
                break;
            case KeyboardAction.SelectNextTemplate:
                SelectNextTemplate();
                break;
            case KeyboardAction.OpenInternalEditors:
                Program.EditorManager.OpenInternalEditors();
                break;
            case KeyboardAction.OpenHeaderEditor:
                Program.ArchiveManager.OpenHeaderEditor();
                break;
            case KeyboardAction.OpenSelectedAssetArchiveEditor:
                Program.ArchiveManager.OpenSelectedAssetArchiveEditor(this);
                break;
            case KeyboardAction.CloseMostForms:
                CloseMostForms();
                break;
            case KeyboardAction.HideSelectedAssets:
                Program.ArchiveManager.HideSelectedAssets();
                break;
            case KeyboardAction.UnhideAllAssets:
                UnhideAllAssets();
                break;
            case KeyboardAction.DropSelectedAssets:
                Program.ArchiveManager.DropSelectedAssets();
                break;
            case KeyboardAction.CycleGizmoMode:
                SetGizmoMode(GizmoMode.Cycle);
                break;
            case KeyboardAction.RunGame:
                launchGameToolStripMenuItem.PerformClick();
                break;
            case KeyboardAction.ToggleCulling:
                backfaceCullingToolStripMenuItem.PerformClick();
                break;
            case KeyboardAction.ToggleFog:
                fogToolStripMenuItem.PerformClick();
                break;
            case KeyboardAction.ToggleWireframe:
                wireframeToolStripMenuItem.PerformClick();
                break;
            case KeyboardAction.ToggleHideInvisibleMeshes:
                hideInvisibleGeometryToolStripMenuItem.PerformClick();
                break;
            case KeyboardAction.ToggleLightKit:
                lightKitToolStripMenuItem.PerformClick();
                break;
            case KeyboardAction.ToggleMovementPreview:
                movementPreviewToolStripMenuItem.PerformClick();
                break;
            case KeyboardAction.ToggleVertexColors:
                vertexColorsToolStripMenuItem.PerformClick();
                break;
            case KeyboardAction.ToggleUIMode:
                uIModeToolStripMenuItem.PerformClick();
                break;
            case KeyboardAction.ToggleTextures:
                texturesToolStripMenuItem.PerformClick();
                return;
            case KeyboardAction.IncreaseCameraSpeed:
                renderer.Camera.IncreaseCameraSpeed(SharpCamera.DEFAULT_SPEED_INCREMENT);
                return;
            case KeyboardAction.DecreaseCameraSpeed:
                renderer.Camera.IncreaseCameraSpeed(-SharpCamera.DEFAULT_SPEED_INCREMENT);
                return;
            case KeyboardAction.IncreaseRotationSpeed:
                renderer.Camera.IncreaseCameraRotationSpeed(SharpCamera.DEFAULT_SPEED_ROT_INCREMENT);
                return;
            case KeyboardAction.DecreaseRotationSpeed:
                renderer.Camera.IncreaseCameraRotationSpeed(-SharpCamera.DEFAULT_SPEED_ROT_INCREMENT);
                return;
            case KeyboardAction.ViewControls:
                viewControlsToolStripMenuItem.PerformClick();
                return;
            case KeyboardAction.ViewConfig:
                viewConfigToolStripMenuItem.PerformClick();
                return;
            case KeyboardAction.ViewAbout:
                aboutToolStripMenuItem.PerformClick();
                return;
            case KeyboardAction.SaveAllOpenHIPs:
                saveAllOpenHIPsToolStripMenuItem.PerformClick();
                return;
            case KeyboardAction.BuildAndRunPS2ISO:
                buildAndRunPS2ISOToolStripMenuItem.PerformClick();
                return;
            case KeyboardAction.CreateGameCubeBanner:
                createGameCubeBannerToolStripMenuItem.PerformClick();
                return;
            case KeyboardAction.OpenNewScriptEditor:
                scriptEditorToolStripMenuItem.PerformClick();
                return;
            case KeyboardAction.OpenScriptEditor:
                var form = OwnedForms.OfType<Scripting.ScriptEditorForm>().FirstOrDefault();
                if (form == null)
                    scriptEditorToolStripMenuItem.PerformClick();
                else
                    form.BringToFront();
                return;
        }
    }

    public static readonly List<(KeyboardAction Action, KeyBinding Binding)> IpPresetBindings = new()
    {
        (KeyboardAction.Copy, new KeyBinding(Keys.C, Keys.Control)),
        (KeyboardAction.Copy, new KeyBinding(Keys.C, Keys.Control | Keys.Shift)),
        (KeyboardAction.Paste, new KeyBinding(Keys.V, Keys.Control)),
        (KeyboardAction.Delete, new KeyBinding(Keys.Delete)),
        (KeyboardAction.NewArchiveEditor, new KeyBinding(Keys.N, Keys.Control)),
        (KeyboardAction.OpenLevel, new KeyBinding(Keys.O, Keys.Control)),

        (KeyboardAction.None, new KeyBinding(Keys.W)),
        (KeyboardAction.None, new KeyBinding(Keys.A)),
        (KeyboardAction.None, new KeyBinding(Keys.S)),
        (KeyboardAction.None, new KeyBinding(Keys.D)),
        (KeyboardAction.None, new KeyBinding(Keys.E)),
        (KeyboardAction.None, new KeyBinding(Keys.Q)),
        (KeyboardAction.None, new KeyBinding(Keys.W, Keys.Control)),
        (KeyboardAction.None, new KeyBinding(Keys.A, Keys.Control)),
        (KeyboardAction.None, new KeyBinding(Keys.S, Keys.Control)),
        (KeyboardAction.None, new KeyBinding(Keys.D, Keys.Control)),
        (KeyboardAction.None, new KeyBinding(Keys.E, Keys.Control)),
        (KeyboardAction.None, new KeyBinding(Keys.Q, Keys.Control)),
        (KeyboardAction.None, new KeyBinding(Keys.W, Keys.Shift)),
        (KeyboardAction.None, new KeyBinding(Keys.A, Keys.Shift)),
        (KeyboardAction.None, new KeyBinding(Keys.S, Keys.Shift)),
        (KeyboardAction.None, new KeyBinding(Keys.D, Keys.Shift)),

        (KeyboardAction.None, new KeyBinding(Keys.Z, Keys.Control)),
        (KeyboardAction.None, new KeyBinding(Keys.Z, Keys.Control | Keys.Shift)),
        (KeyboardAction.None, new KeyBinding(Keys.Y, Keys.Control)),
        (KeyboardAction.None, new KeyBinding(Keys.S, Keys.Control | Keys.Shift)),
    };

    public static List<(KeyboardAction Action, KeyBinding Binding)> IpModernBindings =>
    [
        (KeyboardAction.SnapToGrid, new KeyBinding(Keys.X)),
        (KeyboardAction.SelectPreviousTemplate, new KeyBinding(Keys.Oemcomma)),
        (KeyboardAction.SelectNextTemplate, new KeyBinding(Keys.OemPeriod)),
        (KeyboardAction.OpenHeaderEditor, new KeyBinding(Keys.H, Keys.Control)),
        (KeyboardAction.OpenInternalEditors, new KeyBinding(Keys.G, Keys.Control)),
        (KeyboardAction.OpenSelectedAssetArchiveEditor, new KeyBinding(Keys.G, Keys.Alt)),
        (KeyboardAction.CloseMostForms, new KeyBinding(Keys.H, Keys.Control | Keys.Shift)),
        (KeyboardAction.HideSelectedAssets, new KeyBinding(Keys.H)),
        (KeyboardAction.UnhideAllAssets, new KeyBinding(Keys.H, Keys.Alt)),
        (KeyboardAction.DropSelectedAssets, new KeyBinding(Keys.B, Keys.Control)),
        (KeyboardAction.CycleGizmoMode, new KeyBinding(Keys.Tab)),
        (KeyboardAction.ToggleCulling, new KeyBinding(Keys.C)),
        (KeyboardAction.ToggleFog, new KeyBinding(Keys.F)),
        (KeyboardAction.ToggleWireframe, new KeyBinding(Keys.Y)),
        (KeyboardAction.ToggleHideInvisibleMeshes, new KeyBinding(Keys.I)),
        (KeyboardAction.ToggleLightKit, new KeyBinding(Keys.L)),
        (KeyboardAction.ToggleVertexColors, new KeyBinding(Keys.V)),
        (KeyboardAction.ToggleUIMode, new KeyBinding(Keys.U)),
        (KeyboardAction.ToggleMovementPreview, new KeyBinding(Keys.M)),
        (KeyboardAction.ToggleMouseMode, new KeyBinding(Keys.Z)),
        (KeyboardAction.ToggleTextures, new KeyBinding(Keys.T)),
        (KeyboardAction.ResetCamera, new KeyBinding(Keys.R)),
        (KeyboardAction.ResetRoll, new KeyBinding(Keys.R, Keys.Control)),
        (KeyboardAction.DecreaseCameraSpeed, new KeyBinding(Keys.D1)),
        (KeyboardAction.IncreaseCameraSpeed, new KeyBinding(Keys.D2)),
        (KeyboardAction.DecreaseRotationSpeed, new KeyBinding(Keys.D3)),
        (KeyboardAction.IncreaseRotationSpeed, new KeyBinding(Keys.D4)),
        (KeyboardAction.ViewControls, new KeyBinding(Keys.F1)),
        (KeyboardAction.ViewConfig, new KeyBinding(Keys.F2)),
        (KeyboardAction.ViewAbout, new KeyBinding(Keys.F3)),
        (KeyboardAction.SaveAllOpenHIPs, new KeyBinding(Keys.F4)),
        (KeyboardAction.RunGame, new KeyBinding(Keys.F5)),
        (KeyboardAction.BuildAndRunPS2ISO, new KeyBinding(Keys.F6)),
        (KeyboardAction.CreateGameCubeBanner, new KeyBinding(Keys.F7)),
        (KeyboardAction.OpenScriptEditor, new KeyBinding(Keys.F8)),
        (KeyboardAction.OpenNewScriptEditor, new KeyBinding(Keys.F8, Keys.Shift)),
    ];

    public static List<(KeyboardAction Action, KeyBinding Binding)> IpClassicBindings =>
    [
        (KeyboardAction.SelectPreviousTemplate, new KeyBinding(Keys.B)),
        (KeyboardAction.SelectNextTemplate, new KeyBinding(Keys.N)),
        (KeyboardAction.OpenInternalEditors, new KeyBinding(Keys.G)),
        (KeyboardAction.OpenSelectedAssetArchiveEditor, new KeyBinding(Keys.G, Keys.Control)),
        (KeyboardAction.CloseMostForms, new KeyBinding(Keys.H, Keys.Control | Keys.Shift)),
        (KeyboardAction.DropSelectedAssets, new KeyBinding(Keys.H)),
        (KeyboardAction.HideSelectedAssets, new KeyBinding(Keys.H, Keys.Control)),
        (KeyboardAction.CycleGizmoMode, new KeyBinding(Keys.V)),
        (KeyboardAction.ToggleCulling, new KeyBinding(Keys.C)),
        (KeyboardAction.ToggleFog, new KeyBinding(Keys.F)),
        (KeyboardAction.ToggleWireframe, new KeyBinding(Keys.Y)),
        (KeyboardAction.ToggleLightKit, new KeyBinding(Keys.L)),
        (KeyboardAction.ToggleVertexColors, new KeyBinding(Keys.P)),
        (KeyboardAction.ToggleUIMode, new KeyBinding(Keys.U)),
        (KeyboardAction.ToggleMouseMode, new KeyBinding(Keys.Z)),
        (KeyboardAction.SnapToGrid, new KeyBinding(Keys.T)),
    ];
}
