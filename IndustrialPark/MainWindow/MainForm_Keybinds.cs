using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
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
    private IKeyboardActionTarget _keyboardActionTarget;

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

    public void HandleAction(KeyboardAction action) =>
        KeyboardActionDispatcher.Dispatch(
            action,
            _keyboardActionTarget ??= new MainFormKeyboardActionTarget(this),
            _viewportInput?.PressedKeys.Contains(Keys.ShiftKey) == true);

    private sealed class MainFormKeyboardActionTarget(MainForm owner) : IKeyboardActionTarget
    {
        // note: only do perform click on buttons from menuStrip1 and toolStripMain
        public bool IsRendererCameraReady => owner.IsRendererCameraReady;

        public void CopySelectedAssets(bool includeReferences) => Program.ArchiveManager.CopySelectedAssets(includeReferences);
        public void PasteAssets() => Program.ArchiveManager.PasteAssets();
        public void DeleteSelectedAssets() => Program.ArchiveManager.DeleteSelectedAssets();
        public void ResetCamera() => owner.renderer.Camera.Reset();
        public void ResetCameraRoll() => owner.renderer.Camera.ResetRoll();
        public void ToggleMouseMode() => owner.MouseModeToggle();
        public void AddArchiveEditor() => owner.AddArchiveEditor(recalculateMatrices: false);
        public void OpenLevel() => ToolWindowPresenter.TryShowNewOwned(owner, () => new OpenLevel());
        public void SelectPreviousTemplate() => owner.SelectPreviousTemplate();
        public void SelectNextTemplate() => owner.SelectNextTemplate();
        public void OpenInternalEditors() => Program.EditorManager.OpenInternalEditors();
        public void OpenHeaderEditor() => Program.ArchiveManager.OpenHeaderEditor();
        public void OpenSelectedAssetArchiveEditor() => Program.ArchiveManager.OpenSelectedAssetArchiveEditor(owner);
        public void CloseMostForms() => MainForm.CloseMostForms();
        public void HideSelectedAssets() => Program.ArchiveManager.HideSelectedAssets();
        public void UnhideAllAssets() => owner.UnhideAllAssets();
        public void DropSelectedAssets() => Program.ArchiveManager.DropSelectedAssets();
        public void CycleGizmoMode() => owner.SetGizmoMode(GizmoMode.Cycle);
        public void RunGame() => owner.launchGameToolStripMenuItem.PerformClick();
        public void ToggleCulling() => owner.backfaceCullingToolStripMenuItem.PerformClick();
        public void ToggleFog() => owner.fogToolStripMenuItem.PerformClick();
        public void ToggleWireframe() => owner.wireframeToolStripMenuItem.PerformClick();
        public void ToggleHideInvisibleMeshes() => owner.hideInvisibleGeometryToolStripMenuItem.PerformClick();
        public void ToggleLightKit() => owner.lightKitToolStripMenuItem.PerformClick();
        public void ToggleMovementPreview() => owner.movementPreviewToolStripMenuItem.PerformClick();
        public void ToggleVertexColors() => owner.vertexColorsToolStripMenuItem.PerformClick();
        public void ToggleUIMode() => owner.uIModeToolStripMenuItem.PerformClick();
        public void ToggleTextures() => owner.texturesToolStripMenuItem.PerformClick();
        public void IncreaseCameraSpeed() => owner.renderer.Camera.IncreaseCameraSpeed(SharpCamera.DEFAULT_SPEED_INCREMENT);
        public void DecreaseCameraSpeed() => owner.renderer.Camera.IncreaseCameraSpeed(-SharpCamera.DEFAULT_SPEED_INCREMENT);
        public void IncreaseRotationSpeed() => owner.renderer.Camera.IncreaseCameraRotationSpeed(SharpCamera.DEFAULT_SPEED_ROT_INCREMENT);
        public void DecreaseRotationSpeed() => owner.renderer.Camera.IncreaseCameraRotationSpeed(-SharpCamera.DEFAULT_SPEED_ROT_INCREMENT);
        public void ViewControls() => owner.viewControlsToolStripMenuItem.PerformClick();
        public void ViewConfig() => owner.viewConfigToolStripMenuItem.PerformClick();
        public void ViewAbout() => owner.aboutToolStripMenuItem.PerformClick();
        public void SaveAllOpenHIPs() => owner.saveAllOpenHIPsToolStripMenuItem.PerformClick();
        public void BuildAndRunPS2ISO() => owner.buildAndRunPS2ISOToolStripMenuItem.PerformClick();
        public void CreateGameCubeBanner() => owner.createGameCubeBannerToolStripMenuItem.PerformClick();
        public void OpenNewScriptEditor() => owner.scriptEditorToolStripMenuItem.PerformClick();
        public void OpenScriptEditor() => ToolWindowPresenter.TryShowOrActivateOwned(owner, () => new Scripting.ScriptEditorForm());
    }

    public static List<(KeyboardAction Action, KeyBinding Binding)> IpPresetBindings => MainFormKeybindPresets.PresetBindings;

    public static List<(KeyboardAction Action, KeyBinding Binding)> IpModernBindings => MainFormKeybindPresets.CreateModernBindings();

    public static List<(KeyboardAction Action, KeyBinding Binding)> IpClassicBindings => MainFormKeybindPresets.CreateClassicBindings();
}
