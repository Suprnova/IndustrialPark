using System.Collections.Generic;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Other
{
    public enum GlobalShortcutAction
    {
        None,
        Undo,
        Redo,
        SaveAllOpenHips
    }

    public readonly record struct CameraKeyboardStep(
        float YawDelta,
        float PitchDelta,
        float RollDelta,
        float ForwardDelta,
        float SidewaysDelta,
        float UpDelta);

    public static class MainFormKeybindPresets
    {
        public static readonly List<(KeyboardAction Action, MainForm.KeyBinding Binding)> PresetBindings =
        [
            (KeyboardAction.Copy, new MainForm.KeyBinding(Keys.C, Keys.Control)),
            (KeyboardAction.Copy, new MainForm.KeyBinding(Keys.C, Keys.Control | Keys.Shift)),
            (KeyboardAction.Paste, new MainForm.KeyBinding(Keys.V, Keys.Control)),
            (KeyboardAction.Delete, new MainForm.KeyBinding(Keys.Delete)),
            (KeyboardAction.NewArchiveEditor, new MainForm.KeyBinding(Keys.N, Keys.Control)),
            (KeyboardAction.OpenLevel, new MainForm.KeyBinding(Keys.O, Keys.Control)),

            (KeyboardAction.None, new MainForm.KeyBinding(Keys.W)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.A)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.S)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.D)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.E)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.Q)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.W, Keys.Control)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.A, Keys.Control)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.S, Keys.Control)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.D, Keys.Control)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.E, Keys.Control)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.Q, Keys.Control)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.W, Keys.Shift)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.A, Keys.Shift)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.S, Keys.Shift)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.D, Keys.Shift)),

            (KeyboardAction.None, new MainForm.KeyBinding(Keys.Z, Keys.Control)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.Z, Keys.Control | Keys.Shift)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.Y, Keys.Control)),
            (KeyboardAction.None, new MainForm.KeyBinding(Keys.S, Keys.Control | Keys.Shift)),
        ];

        public static List<(KeyboardAction Action, MainForm.KeyBinding Binding)> CreateModernBindings() =>
        [
            (KeyboardAction.SnapToGrid, new MainForm.KeyBinding(Keys.X)),
            (KeyboardAction.SelectPreviousTemplate, new MainForm.KeyBinding(Keys.Oemcomma)),
            (KeyboardAction.SelectNextTemplate, new MainForm.KeyBinding(Keys.OemPeriod)),
            (KeyboardAction.OpenHeaderEditor, new MainForm.KeyBinding(Keys.H, Keys.Control)),
            (KeyboardAction.OpenInternalEditors, new MainForm.KeyBinding(Keys.G, Keys.Control)),
            (KeyboardAction.OpenSelectedAssetArchiveEditor, new MainForm.KeyBinding(Keys.G, Keys.Alt)),
            (KeyboardAction.CloseMostForms, new MainForm.KeyBinding(Keys.H, Keys.Control | Keys.Shift)),
            (KeyboardAction.HideSelectedAssets, new MainForm.KeyBinding(Keys.H)),
            (KeyboardAction.UnhideAllAssets, new MainForm.KeyBinding(Keys.H, Keys.Alt)),
            (KeyboardAction.DropSelectedAssets, new MainForm.KeyBinding(Keys.B, Keys.Control)),
            (KeyboardAction.CycleGizmoMode, new MainForm.KeyBinding(Keys.Tab)),
            (KeyboardAction.ToggleCulling, new MainForm.KeyBinding(Keys.C)),
            (KeyboardAction.ToggleFog, new MainForm.KeyBinding(Keys.F)),
            (KeyboardAction.ToggleWireframe, new MainForm.KeyBinding(Keys.Y)),
            (KeyboardAction.ToggleHideInvisibleMeshes, new MainForm.KeyBinding(Keys.I)),
            (KeyboardAction.ToggleLightKit, new MainForm.KeyBinding(Keys.L)),
            (KeyboardAction.ToggleVertexColors, new MainForm.KeyBinding(Keys.V)),
            (KeyboardAction.ToggleUIMode, new MainForm.KeyBinding(Keys.U)),
            (KeyboardAction.ToggleMovementPreview, new MainForm.KeyBinding(Keys.M)),
            (KeyboardAction.ToggleMouseMode, new MainForm.KeyBinding(Keys.Z)),
            (KeyboardAction.ToggleTextures, new MainForm.KeyBinding(Keys.T)),
            (KeyboardAction.ResetCamera, new MainForm.KeyBinding(Keys.R)),
            (KeyboardAction.ResetRoll, new MainForm.KeyBinding(Keys.R, Keys.Control)),
            (KeyboardAction.DecreaseCameraSpeed, new MainForm.KeyBinding(Keys.D1)),
            (KeyboardAction.IncreaseCameraSpeed, new MainForm.KeyBinding(Keys.D2)),
            (KeyboardAction.DecreaseRotationSpeed, new MainForm.KeyBinding(Keys.D3)),
            (KeyboardAction.IncreaseRotationSpeed, new MainForm.KeyBinding(Keys.D4)),
            (KeyboardAction.ViewControls, new MainForm.KeyBinding(Keys.F1)),
            (KeyboardAction.ViewConfig, new MainForm.KeyBinding(Keys.F2)),
            (KeyboardAction.ViewAbout, new MainForm.KeyBinding(Keys.F3)),
            (KeyboardAction.SaveAllOpenHIPs, new MainForm.KeyBinding(Keys.F4)),
            (KeyboardAction.RunGame, new MainForm.KeyBinding(Keys.F5)),
            (KeyboardAction.BuildAndRunPS2ISO, new MainForm.KeyBinding(Keys.F6)),
            (KeyboardAction.CreateGameCubeBanner, new MainForm.KeyBinding(Keys.F7)),
            (KeyboardAction.OpenScriptEditor, new MainForm.KeyBinding(Keys.F8)),
            (KeyboardAction.OpenNewScriptEditor, new MainForm.KeyBinding(Keys.F8, Keys.Shift)),
        ];

        public static List<(KeyboardAction Action, MainForm.KeyBinding Binding)> CreateClassicBindings() =>
        [
            (KeyboardAction.SelectPreviousTemplate, new MainForm.KeyBinding(Keys.B)),
            (KeyboardAction.SelectNextTemplate, new MainForm.KeyBinding(Keys.N)),
            (KeyboardAction.OpenInternalEditors, new MainForm.KeyBinding(Keys.G)),
            (KeyboardAction.OpenSelectedAssetArchiveEditor, new MainForm.KeyBinding(Keys.G, Keys.Control)),
            (KeyboardAction.CloseMostForms, new MainForm.KeyBinding(Keys.H, Keys.Control | Keys.Shift)),
            (KeyboardAction.DropSelectedAssets, new MainForm.KeyBinding(Keys.H)),
            (KeyboardAction.HideSelectedAssets, new MainForm.KeyBinding(Keys.H, Keys.Control)),
            (KeyboardAction.CycleGizmoMode, new MainForm.KeyBinding(Keys.V)),
            (KeyboardAction.ToggleCulling, new MainForm.KeyBinding(Keys.C)),
            (KeyboardAction.ToggleFog, new MainForm.KeyBinding(Keys.F)),
            (KeyboardAction.ToggleWireframe, new MainForm.KeyBinding(Keys.Y)),
            (KeyboardAction.ToggleLightKit, new MainForm.KeyBinding(Keys.L)),
            (KeyboardAction.ToggleVertexColors, new MainForm.KeyBinding(Keys.P)),
            (KeyboardAction.ToggleUIMode, new MainForm.KeyBinding(Keys.U)),
            (KeyboardAction.ToggleMouseMode, new MainForm.KeyBinding(Keys.Z)),
            (KeyboardAction.SnapToGrid, new MainForm.KeyBinding(Keys.T)),
        ];

        public static GlobalShortcutAction ClassifyGlobalShortcut(Keys keyCode, Keys modifiers)
        {
            Keys masked = modifiers & (Keys.Control | Keys.Shift | Keys.Alt);

            if ((keyCode == Keys.Y && masked == Keys.Control) ||
                (keyCode == Keys.Z && masked == (Keys.Control | Keys.Shift)))
                return GlobalShortcutAction.Redo;

            if (keyCode == Keys.Z && masked == Keys.Control)
                return GlobalShortcutAction.Undo;

            if (keyCode == Keys.S && masked == (Keys.Control | Keys.Shift))
                return GlobalShortcutAction.SaveAllOpenHips;

            return GlobalShortcutAction.None;
        }

        public static List<int> ResolveCtrlNumberArchiveIndices(IReadOnlySet<Keys> pressedKeys, int archiveCount)
        {
            var indices = new List<int>();
            if (pressedKeys == null || !pressedKeys.Contains(Keys.ControlKey) || archiveCount <= 0)
                return indices;

            const int numberKeyOffset = (int)Keys.D1;
            foreach (var key in pressedKeys)
            {
                int index = (int)key - numberKeyOffset;
                if (index >= 0 && index <= 8 && index < archiveCount)
                    indices.Add(index);
            }

            return indices;
        }

        public static CameraKeyboardStep ComputeCameraKeyboardStep(IReadOnlySet<Keys> pressedKeys, float scale)
        {
            if (pressedKeys == null || pressedKeys.Count == 0)
                return default;

            bool ctrl = pressedKeys.Contains(Keys.ControlKey);
            bool shift = pressedKeys.Contains(Keys.ShiftKey);

            float yaw = 0f, pitch = 0f, roll = 0f;
            float forward = 0f, sideways = 0f, up = 0f;

            if (pressedKeys.Contains(Keys.A) && ctrl)
                yaw -= scale;
            else if (pressedKeys.Contains(Keys.A))
                sideways += scale;
            else if (pressedKeys.Contains(Keys.D) && ctrl)
                yaw += scale;
            else if (pressedKeys.Contains(Keys.D))
                sideways -= scale;

            if (pressedKeys.Contains(Keys.W) && ctrl)
                pitch -= scale;
            else if (pressedKeys.Contains(Keys.W) && shift)
                up += scale;
            else if (pressedKeys.Contains(Keys.W))
                forward += scale;
            else if (pressedKeys.Contains(Keys.S) && ctrl && !shift)
                pitch += scale;
            else if (pressedKeys.Contains(Keys.S) && shift && !ctrl)
                up -= scale;
            else if (pressedKeys.Contains(Keys.S) && !shift && !ctrl)
                forward -= scale;

            if (pressedKeys.Contains(Keys.Q) && ctrl)
                roll += scale;
            else if (pressedKeys.Contains(Keys.Q))
                up -= scale;
            else if (pressedKeys.Contains(Keys.E) && ctrl)
                roll -= scale;
            else if (pressedKeys.Contains(Keys.E))
                up += scale;

            return new CameraKeyboardStep(yaw, pitch, roll, forward, sideways, up);
        }
    }
}
