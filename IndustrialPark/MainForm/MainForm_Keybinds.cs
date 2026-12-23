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

        public void SetCursorShape(ViewportCursorShape shape) =>
            TryApplyCursorShape(
                LiveFormGuard.IsLive(owner),
                shape,
                () => Cursors.Default,
                () => Cursors.Cross,
                () => owner.Cursor,
                cursor => owner.Cursor = cursor);

        public void HideCursor() => Cursor.Hide();

        public void ShowCursor() => Cursor.Show();
    }

    internal static bool TryApplyCursorShape<TCursor>(
        bool isOwnerLive,
        ViewportCursorShape shape,
        Func<TCursor> getDefaultCursor,
        Func<TCursor> getCrosshairCursor,
        Func<TCursor> getCurrentCursor,
        Action<TCursor> setCursor)
    {
        if (!isOwnerLive)
            return false;

        TCursor target = shape == ViewportCursorShape.Crosshair ? getCrosshairCursor() : getDefaultCursor();
        if (!EqualityComparer<TCursor>.Default.Equals(getCurrentCursor(), target))
            setCursor(target);
        return true;
    }

    internal static bool EvaluateRendererCameraReady(bool formDisposed, bool formDisposing, SharpRenderer renderer) =>
        EvaluateRendererLive(formDisposed, formDisposing, renderer) && renderer.Camera != null;

    internal static bool EvaluateRendererAssetsReady(bool formDisposed, bool formDisposing, SharpRenderer renderer) =>
        EvaluateRendererLive(formDisposed, formDisposing, renderer) && renderer.Assets != null;

    internal static bool EvaluateViewportInputReady(
        bool formDisposed,
        bool formDisposing,
        bool renderPanelHandleReady,
        SharpRenderer renderer,
        GizmoManager gizmoManager) =>
        renderPanelHandleReady && EvaluateRendererLive(formDisposed, formDisposing, renderer) && gizmoManager != null;

    internal static void CompleteScreenUnclicked(
        bool hasGizmoManager,
        Func<bool> isMovingGizmo,
        Action finishGizmoMovement,
        bool isFlyMode,
        bool canResumeFlyMode,
        Action resumeFlyMode)
    {
        if (!hasGizmoManager)
            return;

        bool wasMovingGizmo = isMovingGizmo();
        finishGizmoMovement();

        if (wasMovingGizmo && isFlyMode && canResumeFlyMode)
            resumeFlyMode();
    }

    private bool IsRenderPanelHandleReady => LiveFormGuard.IsHandleReady(renderPanel);

    private bool IsRendererCameraReady => EvaluateRendererCameraReady(IsDisposed, Disposing, renderer);

    private bool IsRendererAssetsReady => EvaluateRendererAssetsReady(IsDisposed, Disposing, renderer);

    private bool IsViewportInputReady =>
        EvaluateViewportInputReady(IsDisposed, Disposing, IsRenderPanelHandleReady, renderer, gizmoManager);

    private readonly ViewportInputController _viewportInput;
    private System.Drawing.Point MouseCenter;
    public bool TranslucentWhenOutOfFocus;

    private void renderPanel_MouseClick(object sender, MouseEventArgs e)
    {
        if (!LiveFormGuard.IsLive(this) || !IsRenderPanelHandleReady)
            return;

        _viewportInput.ReconcileModifiers(ModifierKeys);

        if (e.Button == MouseButtons.Left)
        {
            ScreenClicked(ViewRectangle, e.X, e.Y, false);
        }
        else if (e.Button == MouseButtons.Right && PressedKeys.Contains(Keys.ShiftKey))
        {
            if (!IsRendererAssetsReady)
                return;

            Vector3 Position = GetScreenClickedPosition(ViewRectangle, e.X, e.Y);

            if (Program.ArchiveManager.GetTargetArchiveEditor() is ArchiveEditor archiveEditor && archiveEditor.HasArchive && !archiveEditor.IsBusyOrClosing)
                archiveEditor.PlaceTemplateHosts(CurrentAssetTemplate, Position);
            else if (!ArchiveEditors.Any(ae => ae.Targeted && ae.HasArchive && ae.IsBusyOrClosing))
            {
                _viewportInput.ClearTransientModifiers();
                MessageBox.Show(ModalOwnerResolver.Resolve(this), $"The template could not be placed because no Archive Editor is selected as the target.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        else if (e.Button == MouseButtons.Right)
        {
            var hasSelectedInIdleEditor = ArchiveEditors.Any(ae => !ae.IsBusyOrClosing && ae.HasSelectedAssets);

            contextUndoToolStripMenuItem.Enabled = Program.UndoBuffer.CanUndo;
            contextRedoToolStripMenuItem.Enabled = Program.UndoBuffer.CanRedo;
            contextHideToolStripMenuItem.Enabled = hasSelectedInIdleEditor;
            contextCopyToolStripMenuItem.Enabled = hasSelectedInIdleEditor;
            contextPasteToolStripMenuItem.Enabled = Program.ArchiveManager.GetTargetArchiveEditor() is ArchiveEditor target
                && target.HasArchive
                && !target.IsBusyOrClosing
                && (target.AutoLayers || target.SelectedLayerIndex != -1);
            contextEditDataToolStripMenuItem.Enabled = hasSelectedInIdleEditor;
            contextRemoveToolStripMenuItem.Enabled = hasSelectedInIdleEditor;

            _viewportInput.ClearTransientModifiers();
            contextMenuStripMain.Show(renderPanel.PointToScreen(e.Location));
        }
    }

    private void renderPanel_MouseMove(object sender, MouseEventArgs e)
    {
        if (!IsViewportInputReady)
            return;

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
            renderer.Camera,
            gizmoManager.IsMovingGizmo);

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
        if (!IsRendererCameraReady)
            return;

        _viewportInput.HandleMouseWheel(e.Delta, renderer.isDrawingUI, renderer.Camera);
    }

    private void renderPanel_MouseDown(object sender, MouseEventArgs e)
    {
        if (!LiveFormGuard.IsLive(this) || !IsRenderPanelHandleReady)
            return;

        _viewportInput.ReconcileModifiers(ModifierKeys);
        _viewportInput.SyncPointerPosition(e.X, e.Y);

        if (e.Button == MouseButtons.Left)
            ScreenClicked(ViewRectangle, e.X, e.Y, true);
    }

    private void renderPanel_MouseEnter(object sender, EventArgs e)
    {
        if (!LiveFormGuard.IsLive(this) || !IsRenderPanelHandleReady)
            return;

        var pointer = renderPanel.PointToClient(Cursor.Position);
        _viewportInput.SyncPointerPosition(pointer.X, pointer.Y);
    }

    private void renderPanel_MouseUp(object sender, MouseEventArgs e)
    {
        if (ViewportInputController.ShouldFinishGizmoMovementOnMouseUp(e.Button))
            ScreenUnclicked();
    }

    private void renderPanel_MouseLeave(object sender, EventArgs e)
    {
        ScreenUnclicked();
    }

    public void ScreenClicked(Rectangle viewRectangle, int X, int Y, bool isMouseDown)
    {
        if (!IsRendererLive || gizmoManager == null)
            return;

        if (!isMouseDown && renderer.Assets == null)
            return;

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
            // asset previous selection state must be equal to this, ignored if null
            bool? alreadySelectedFilter = ViewportPickingDispatcher.GetSelectionFilter(addToSelection, toggleSelection);

            bool hasHit = renderer.Assets.TryGetClickedHost(
                renderer,
                ray,
                alreadySelectedFilter,
                out uint clickedAssetID,
                out AssetHost clickedHost,
                out Asset clickedLegacyAsset);

            bool dispatched = ViewportPickingDispatcher.DispatchClickSelection(
                new ViewportPickResult(hasHit, clickedAssetID, clickedHost, clickedLegacyAsset),
                addToSelection,
                toggleSelection,
                ArchiveEditors,
                host => Program.ArchiveManager.ArchiveEditorContainingAsset(host),
                asset => Program.ArchiveManager.ArchiveEditorContainingAsset(asset),
                id => Program.ArchiveManager.ArchiveEditorContainingAsset(id),
                (ae, id) => ae.archive != null && ae.archive.TryGetHost(id, out AssetHost host) ? host : null,
                (ae, id) => ae.RemoveFromSelection(id),
                (ae, host, add, toggle) => ae.SetSelectedHost(host, add, toggle));

            if (dispatched && Program.EditorManager.AutoDockSelectedAssetEditors && IsRenderPanelHandleReady)
                renderPanel.Focus();
        }
    }

    public Vector3 GetScreenClickedPosition(Rectangle viewRectangle, int X, int Y)
    {
        if (!IsRendererAssetsReady)
            return Vector3.Zero;

        return renderer.Assets.GetRayIntersectionPosition(renderer, Ray.GetPickRay(X, Y, new Viewport(viewRectangle), renderer.viewProjection));
    }

    public void ScreenUnclicked()
    {
        CompleteScreenUnclicked(
            hasGizmoManager: gizmoManager != null,
            isMovingGizmo: () => gizmoManager.IsMovingGizmo,
            finishGizmoMovement: () => gizmoManager.FinishGizmoMovement(),
            isFlyMode: _viewportInput?.IsFlyMode == true,
            canResumeFlyMode: LiveFormGuard.IsLive(this) && IsRenderPanelHandleReady,
            resumeFlyMode: () => _viewportInput.ResumeFlyModeAfterGizmoDrag(
                MouseCenter,
                renderPanel.PointToClient(MouseCenter)));
    }

    private void MouseModeToggle()
    {
        if (gizmoManager != null && gizmoManager.IsMovingGizmo)
            gizmoManager.FinishGizmoMovement();

        if (!IsRendererLive)
            return;

        _viewportInput.ToggleFlyMode(renderer.isDrawingUI, MouseCenter);
    }

    private void ResetMouseCenter(object sender, EventArgs e)
    {
        if (!LiveFormGuard.IsLive(this) || !IsRenderPanelHandleReady)
            return;

        MouseCenter = renderPanel.PointToScreen(new System.Drawing.Point(renderPanel.Width / 2, renderPanel.Height / 2));
    }

    public void KeyboardController()
    {
        if (!IsRenderPanelHandleReady || !IsRendererCameraReady)
            return;

        _viewportInput.ReconcileModifiers(ModifierKeys);
        if (gizmoManager != null)
            gizmoManager.SkipGizmos = _viewportInput.SkipGizmos;

        if (!renderPanel.Focused || renderer.isDrawingUI)
            return;

        var step = MainFormKeybindPresets.ComputeCameraKeyboardStep(PressedKeys, renderer.TransformScaleFactor);
        if (step.YawDelta != 0f) renderer.Camera.AddYaw(step.YawDelta);
        if (step.PitchDelta != 0f) renderer.Camera.AddPitch(step.PitchDelta);
        if (step.RollDelta != 0f) renderer.Camera.AddRoll(step.RollDelta);
        if (step.ForwardDelta != 0f) renderer.Camera.AddPositionForward(step.ForwardDelta);
        if (step.SidewaysDelta != 0f) renderer.Camera.AddPositionSideways(step.SidewaysDelta);
        if (step.UpDelta != 0f) renderer.Camera.AddPositionUp(step.UpDelta);
    }

    private HashSet<Keys> PressedKeys => _viewportInput.PressedKeys;

    private void MainForm_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled)
            return;

        _viewportInput.OnKeyDown(e.KeyCode);
        _viewportInput.ReconcileModifiers(e.Modifiers);

        switch (MainFormKeybindPresets.ClassifyGlobalShortcut(e.KeyCode, e.Modifiers))
        {
            case GlobalShortcutAction.Redo:
                if (Program.UndoBuffer.CanRedo)
                    Program.UndoBuffer.Redo();
                e.Handled = true;
                return;
            case GlobalShortcutAction.Undo:
                if (Program.UndoBuffer.CanUndo)
                    Program.UndoBuffer.Undo();
                e.Handled = true;
                return;
            case GlobalShortcutAction.SaveAllOpenHips:
                saveAllOpenHIPsToolStripMenuItem.PerformClick();
                e.Handled = true;
                return;
        }

        if (!IsRenderPanelHandleReady || !renderPanel.Focused)
            return;

        if (_keybindRegistry.TryGetAction(e.KeyCode, e.Modifiers, out var action))
        {
            HandleAction(action);
            e.Handled = true;
            return;
        }

        // Open archive editors with ctrl and 1-9
        var archiveIndices = MainFormKeybindPresets.ResolveCtrlNumberArchiveIndices(PressedKeys, ArchiveEditors.Count);
        if (archiveIndices.Count > 0)
        {
            e.Handled = true;
            foreach (int index in archiveIndices)
                Program.ArchiveManager.ShowArchiveEditor(ArchiveEditors[index], this);
        }
    }

    private void MainForm_KeyUp(object sender, KeyEventArgs e)
    {
        _viewportInput.OnKeyUp(e.KeyCode);
    }

    private void MainForm_Deactivate(object sender, EventArgs e)
    {
        _viewportInput?.OnDeactivate();
        ScreenUnclicked();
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

    public void SetKeyBind(KeyboardAction editorAction, KeyBinding binding, bool displayError, IWin32Window errorOwner = null)
    {
        if (!_keybindRegistry.SetKeyBind(editorAction, binding))
            NotifyKeyBindConflict(binding, displayError, errorOwner, this);
    }

    internal static void NotifyKeyBindConflict(
        KeyBinding binding,
        bool displayError,
        IWin32Window errorOwner,
        IWin32Window fallbackOwner)
    {
        if (!displayError)
            return;

        IWin32Window preferredOwner = ModalOwnerResolver.IsLiveOwner(errorOwner)
            ? errorOwner
            : fallbackOwner;

        MessageBox.Show(
            ModalOwnerResolver.Resolve(preferredOwner),
            $"The binding {binding} is already assigned and cannot be changed.",
            "Key Binding Conflict",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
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
                if (IsRendererCameraReady)
                    renderer.Camera.Reset();
                return;
            case KeyboardAction.ResetRoll:
                if (IsRendererCameraReady)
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
                if (IsRendererCameraReady)
                    renderer.Camera.IncreaseCameraSpeed(SharpCamera.DEFAULT_SPEED_INCREMENT);
                return;
            case KeyboardAction.DecreaseCameraSpeed:
                if (IsRendererCameraReady)
                    renderer.Camera.IncreaseCameraSpeed(-SharpCamera.DEFAULT_SPEED_INCREMENT);
                return;
            case KeyboardAction.IncreaseRotationSpeed:
                if (IsRendererCameraReady)
                    renderer.Camera.IncreaseCameraRotationSpeed(SharpCamera.DEFAULT_SPEED_ROT_INCREMENT);
                return;
            case KeyboardAction.DecreaseRotationSpeed:
                if (IsRendererCameraReady)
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

    public static List<(KeyboardAction Action, KeyBinding Binding)> IpPresetBindings => MainFormKeybindPresets.PresetBindings;

    public static List<(KeyboardAction Action, KeyBinding Binding)> IpModernBindings => MainFormKeybindPresets.CreateModernBindings();

    public static List<(KeyboardAction Action, KeyBinding Binding)> IpClassicBindings => MainFormKeybindPresets.CreateClassicBindings();
}
