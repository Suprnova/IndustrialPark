using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.MainWindow.Forms
{
    public partial class ViewControls : OwnerFocusForm
    {
        public class ShortcutInfo
        {
            public string Input { get; set; }
            public string Description { get; set; }
            public string Category { get; set; }
            public KeyboardAction? EditorAction;
            public bool IsPreset;

            public ShortcutInfo(string input, string description, string category, KeyboardAction? editorAction = null)
            {
                Input = input;
                Description = description;
                Category = category;
                EditorAction = editorAction;
            }

            public ShortcutInfo(string description, string category, KeyboardAction editorAction)
            {
                Input = null;
                Description = description;
                Category = category;
                EditorAction = editorAction;
            }
        }

        public ViewControls()
        {
            InitializeComponent();
            originalText = labelEditHelp.Text;

            InitializePresetFlags(shortcuts, Program.MainForm);

            RefreshKeybindCache();

            shortcutBindingSource.DataSource = shortcuts;

            dataGridView1.AutoGenerateColumns = true;
            dataGridView1.DataSource = shortcutBindingSource;

            dataGridView1.DataBindingComplete += (_, _) =>
            {
                dataGridView1.Columns[0].Width = 136;
                dataGridView1.Columns[1].Width = 360;
                dataGridView1.Columns[2].Width = 66;
            };
            KeyPreview = true;

            foreach (DataGridViewRow row in dataGridView1.Rows)
                row.Selected = false;
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            _capturingRow = -1;
            if (Visible)
            {
                RefreshKeybindCache();
                ApplySearchFilter();
            }
        }

        protected override bool HideOnUserClose => true;

        private readonly BindingSource shortcutBindingSource = new();
        private readonly Dictionary<MainForm.KeyBinding, string> _formattedBindingCache = new();
        private readonly Dictionary<KeyboardAction, (MainForm.KeyBinding Binding, string Formatted)> _resolvedActionCache = new();

        internal static string ResolveShortcutInput(
            ShortcutInfo shortcut,
            Func<KeyboardAction, MainForm.KeyBinding> getKeyBind,
            Func<MainForm.KeyBinding, string> formatBinding)
        {
            if (!shortcut.EditorAction.HasValue)
                return shortcut.Input ?? string.Empty;

            var binding = getKeyBind(shortcut.EditorAction.Value);
            if (binding == null)
                return "Unassigned";

            return formatBinding(binding) + shortcut.Input;
        }

        internal static bool MatchesSearch(ShortcutInfo shortcut, string resolvedInput, string search)
        {
            if (string.IsNullOrEmpty(search))
                return true;

            return (resolvedInput?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                   (shortcut.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                   (shortcut.Category?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false);
        }

        private string GetFormattedBinding(MainForm.KeyBinding binding)
        {
            if (binding == null)
                return null;

            if (!_formattedBindingCache.TryGetValue(binding, out string formatted))
            {
                formatted = binding.ToString();
                _formattedBindingCache[binding] = formatted;
            }

            return formatted;
        }

        internal static void InitializePresetFlags(
            IReadOnlyList<ShortcutInfo> shortcuts,
            Func<KeyboardAction, bool> isKeyBindPreset)
        {
            foreach (var s in shortcuts)
                s.IsPreset = !s.EditorAction.HasValue || (isKeyBindPreset != null && isKeyBindPreset(s.EditorAction.Value));
        }

        private static void InitializePresetFlags(IReadOnlyList<ShortcutInfo> shortcuts, MainForm mainForm) =>
            InitializePresetFlags(
                shortcuts,
                LiveFormGuard.TryGetLive(mainForm, out var liveMainForm) ? liveMainForm.IsKeyBindPreset : null);

        internal static void RefreshKeybindCacheCore(
            IReadOnlyList<ShortcutInfo> shortcuts,
            Dictionary<KeyboardAction, (MainForm.KeyBinding Binding, string Formatted)> resolvedActionCache,
            Func<KeyboardAction, MainForm.KeyBinding> getKeyBind,
            Func<MainForm.KeyBinding, string> formatBinding)
        {
            resolvedActionCache.Clear();

            if (getKeyBind == null)
                return;

            foreach (var shortcut in shortcuts)
            {
                if (!shortcut.EditorAction.HasValue)
                    continue;

                var action = shortcut.EditorAction.Value;
                if (resolvedActionCache.ContainsKey(action))
                    continue;

                var binding = getKeyBind(action);
                resolvedActionCache[action] = (binding, formatBinding(binding));
            }
        }

        internal void RefreshKeybindCache()
        {
            RefreshKeybindCacheCore(
                shortcuts,
                _resolvedActionCache,
                LiveFormGuard.TryGetLiveMainForm(out var mainForm) ? mainForm.GetKeyBind : null,
                GetFormattedBinding);
        }

        private string GetResolvedInput(ShortcutInfo shortcut)
        {
            if (!shortcut.EditorAction.HasValue)
                return shortcut.Input ?? string.Empty;

            if (_resolvedActionCache.TryGetValue(shortcut.EditorAction.Value, out var cached) && cached.Binding != null)
                return cached.Formatted + shortcut.Input;

            return "Unassigned";
        }

        internal static bool IsValidCaptureRowIndex(int capturingRow, int rowCount) =>
            capturingRow >= 0 && capturingRow < rowCount;

        internal static bool TryGetCapturableAction(
            int capturingRow,
            int rowCount,
            Func<int, ShortcutInfo> getShortcut,
            out KeyboardAction action)
        {
            action = default;
            if (!IsValidCaptureRowIndex(capturingRow, rowCount) || getShortcut == null)
                return false;

            var shortcut = getShortcut(capturingRow);
            if (shortcut == null || shortcut.IsPreset || !shortcut.EditorAction.HasValue)
                return false;

            action = shortcut.EditorAction.Value;
            return true;
        }

        private void ApplySearchFilter()
        {
            _capturingRow = -1;
            string search = textBoxSearch.Text.Trim();

            shortcutBindingSource.DataSource = string.IsNullOrEmpty(search)
                ? shortcuts
                : [.. shortcuts.Where(s => MatchesSearch(s, GetResolvedInput(s), search))];

            foreach (DataGridViewRow row in dataGridView1.Rows)
                row.Selected = false;
        }

        private void textBoxSearch_TextChanged(object sender, EventArgs e)
        {
            _capturingRow = -1;
            ApplySearchFilter();
        }

        private void dataGridView1_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (dataGridView1.Rows[e.RowIndex].DataBoundItem is not ShortcutInfo shortcut)
                return;

            if (shortcut.EditorAction.HasValue)
            {
                _resolvedActionCache.TryGetValue(shortcut.EditorAction.Value, out var cached);

                if (!shortcut.IsPreset)
                    e.CellStyle.BackColor = cached.Binding == null ?
                        (Program.IsDarkMode ? System.Drawing.Color.DarkRed : System.Drawing.Color.Orange) :
                        (Program.IsDarkMode ? System.Drawing.Color.DarkSlateBlue : System.Drawing.Color.LightBlue);

                if (e.ColumnIndex == 0)
                {
                    if (e.RowIndex == _capturingRow)
                        e.Value = "Press a key...";
                    else if (cached.Binding != null)
                        e.Value = cached.Formatted + shortcut.Input;
                    else
                        e.Value = "Unassigned";
                }

                e.FormattingApplied = true;
            }
        }

        private void dataGridView1_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0)
                return;

            if (dataGridView1.Rows[e.RowIndex].DataBoundItem is not ShortcutInfo shortcut || shortcut.IsPreset)
                return;

            _capturingRow = e.RowIndex;
            dataGridView1.Invalidate();
        }

        private readonly string originalText;
        private int _capturingRow
        {
            get;
            set
            {
                field = value;

                if (labelEditHelp != null && !labelEditHelp.IsDisposed)
                {
                    if (value >= 0)
                        labelEditHelp.Text = "Press a key to bind, or Esc to cancel";
                    else
                        labelEditHelp.Text = originalText;
                }
            }
        } = -1;

        private void ViewControls_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                _capturingRow = -1;
                dataGridView1.Refresh();
                e.Handled = true;
                return;
            }

            if (_capturingRow < 0)
                return;
            if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu)
                return;

            if (!TryGetCapturableAction(
                _capturingRow,
                dataGridView1.Rows.Count,
                rowIndex => dataGridView1.Rows[rowIndex].DataBoundItem as ShortcutInfo,
                out KeyboardAction editorAction))
            {
                _capturingRow = -1;
                return;
            }

            _capturingRow = -1;
            if (!LiveFormGuard.TryGetLiveMainForm(out var mainForm))
            {
                if (dataGridView1 != null && !dataGridView1.IsDisposed)
                    dataGridView1.Refresh();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            Keys modifiers = ModifierKeys & (Keys.Control | Keys.Shift | Keys.Alt);
            var binding = new MainForm.KeyBinding(e.KeyCode, modifiers);
            mainForm.SetKeyBind(editorAction, binding, true, this);
            RefreshKeybindCache();
            ApplySearchFilter();
            dataGridView1.Refresh();

            e.Handled = true;
            e.SuppressKeyPress = true;
        }

        private readonly List<ShortcutInfo> shortcuts = new()
        {
            new("W / A / S / D", "Move camera forward / left / backward / right", "Camera"),
            new("E / Q", "Move camera up / down", "Camera"),
            new("Shift + W / A / S / D", "Move camera up / left / down / right", "Camera"),
            new("Ctrl + W / A / S / D", "Rotate camera up / left / down / right (pitch and yaw)", "Camera"),
            new("Ctrl + E / Q", "Rotate camera sideways (roll)", "Camera"),
            new("Reset camera roll", "Camera", KeyboardAction.ResetRoll),
            new("Middle mouse + drag", "Rotate camera", "Camera"),
            new("Shift + Middle mouse + drag", "Move camera up / left / down / right", "Camera"),
            new("Ctrl + Middle mouse + drag", "Move camera forward / backward", "Camera"),
            new("Mouse wheel", "Move camera forward / backward", "Camera"),
            new("Decrease camera movement speed", "Camera", KeyboardAction.DecreaseCameraSpeed),
            new("Increase camera movement speed", "Camera", KeyboardAction.IncreaseCameraSpeed),
            new("Decrease camera rotation speed", "Camera", KeyboardAction.DecreaseRotationSpeed),
            new("Increase camera rotation speed", "Camera", KeyboardAction.IncreaseRotationSpeed),
            new("Reset camera view to origin", "Camera", KeyboardAction.ResetCamera),
            new("Toggle fly mode; rotate with the mouse and move with the keyboard", "Camera", KeyboardAction.ToggleMouseMode),

            new("Left mouse", "Select an asset", "Selection"),
            new("Ctrl + Left mouse", "Toggle asset selection", "Selection"),
            new("Shift + Left mouse", "Add asset to selection", "Selection"),
            new("Ctrl + Shift + Left mouse", "Remove asset from selection", "Selection"),
            new("Left mouse + drag", "Transform selected assets with gizmo", "Editing"),
            new("Right mouse", "Choose a gizmo or template from context menu", "Selection"),
            new("Shift + Right mouse", "Place a template", "Editing"),
            new("Select previous template", "Selection", KeyboardAction.SelectPreviousTemplate),
            new("Select next template", "Selection", KeyboardAction.SelectNextTemplate),
            new(" (with selected assets)", "Hide selected assets", "View", KeyboardAction.HideSelectedAssets),
            new(" (without selected assets)", "Unhide latest hidden assets", "View", KeyboardAction.HideSelectedAssets),
            new("Unhide all individually hidden assets", "View", KeyboardAction.UnhideAllAssets),
            new(" (twice)", "Unhide all asset types", "View", KeyboardAction.UnhideAllAssets),
            new("Open Asset Header Editor for selected assets", "Tools", KeyboardAction.OpenHeaderEditor),
            new("Open Asset Data Editor for selected assets", "Tools", KeyboardAction.OpenInternalEditors),
            new("Open Archive Editor containing selected assets", "Tools", KeyboardAction.OpenSelectedAssetArchiveEditor),
            new("Close all forms except Archive Editors", "Tools", KeyboardAction.CloseMostForms),
            new("Drop selected assets to floor below", "Editing", KeyboardAction.DropSelectedAssets),
            new("Hold while transforming assets with gizmos to snap to grid", "Editing", KeyboardAction.SnapToGrid),
            new("Cycle through gizmos", "Selection", KeyboardAction.CycleGizmoMode),
            new("Copy selected assets", "Selection", KeyboardAction.Copy),
            new("Paste assets from clipboard", "Editing", KeyboardAction.Paste),
            new("Delete selected assets", "Editing", KeyboardAction.Delete),
            new("Ctrl + Z", "Undo", "Editing"),
            new("Ctrl + Y", "Redo", "Editing"),
            new("Ctrl + Shift + Z", "Redo", "Editing"),
            new("Ctrl + 1–9", "Open corresponding Archive Editor window", "Tools"),

            new("Open new Archive Editor window", "Tools", KeyboardAction.NewArchiveEditor),
            new("Open Level - opens all HIPs needed for a level", "Tools", KeyboardAction.OpenLevel),

            new("Toggle backface culling", "View", KeyboardAction.ToggleCulling),
            new("Toggle wireframe mode", "View", KeyboardAction.ToggleWireframe),
            new("Toggle texture display", "View", KeyboardAction.ToggleTextures),
            new("Toggle vertex color display", "View", KeyboardAction.ToggleVertexColors),
            new("Toggle invisible geometry display", "View", KeyboardAction.ToggleHideInvisibleMeshes),
            new("Toggle light kit view", "View", KeyboardAction.ToggleLightKit),
            new("Toggle fog", "View", KeyboardAction.ToggleFog),
            new("Toggle movement preview", "View", KeyboardAction.ToggleMovementPreview),
            new("Toggle UI mode", "View", KeyboardAction.ToggleUIMode),

            new("Open View Controls", "Tools", KeyboardAction.ViewControls),
            new("Open View Config", "Tools", KeyboardAction.ViewConfig),
            new("Open About Box", "Tools", KeyboardAction.ViewAbout),
            new("Ctrl + Shift + S", "Save all open Archive Editors", "Tools"),
            new("Save all open Archive Editors", "Tools", KeyboardAction.SaveAllOpenHIPs),
            new("Launch game", "Tools", KeyboardAction.RunGame),
            new("Open PS2 ISO Build/Run tool", "Tools", KeyboardAction.BuildAndRunPS2ISO),
            new("Open GameCube banner tool", "Tools", KeyboardAction.CreateGameCubeBanner),
            new("Open C# Script Editor", "Tools", KeyboardAction.OpenScriptEditor),
            new("Open new C# Script Editor", "Tools", KeyboardAction.OpenNewScriptEditor),
        };

        internal static bool TryResetKeyBindsCore(
            bool isMainFormLive,
            string searchText,
            Action clearSearchText,
            Action<bool> resetKeyBinds,
            Action refreshUi)
        {
            if (!isMainFormLive)
                return false;

            bool classic = false;
            if (!string.IsNullOrEmpty(searchText) &&
                searchText.Contains("classic", StringComparison.InvariantCultureIgnoreCase))
            {
                classic = true;
                clearSearchText?.Invoke();
            }

            resetKeyBinds?.Invoke(classic);
            refreshUi?.Invoke();
            return true;
        }

        internal static bool TryHandleCellMouseKeybindCore(
            MouseButtons button,
            ShortcutInfo shortcut,
            bool isMainFormLive,
            Action<KeyboardAction> resetKeyBind,
            Action<KeyboardAction> removeKeyBind,
            Action refreshUi)
        {
            if (button is not (MouseButtons.Right or MouseButtons.Middle) ||
                shortcut == null ||
                shortcut.IsPreset ||
                !shortcut.EditorAction.HasValue ||
                !isMainFormLive)
                return false;

            if (button == MouseButtons.Right)
                resetKeyBind?.Invoke(shortcut.EditorAction.Value);
            else
                removeKeyBind?.Invoke(shortcut.EditorAction.Value);

            refreshUi?.Invoke();
            return true;
        }

        private void buttonDefaults_Click(object sender, EventArgs e)
        {
            _capturingRow = -1;
            bool isLive = LiveFormGuard.TryGetLiveMainForm(out var mainForm);
            TryResetKeyBindsCore(
                isLive,
                textBoxSearch.Text,
                () => textBoxSearch.Text = "",
                classic => mainForm.ResetKeyBinds(classic),
                () =>
                {
                    RefreshKeybindCache();
                    ApplySearchFilter();
                    dataGridView1.Refresh();
                });
        }

        private void dataGridView1_CellMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.Button is not (MouseButtons.Right or MouseButtons.Middle))
                return;

            if (e.RowIndex < 0 || e.RowIndex >= dataGridView1.Rows.Count ||
                dataGridView1.Rows[e.RowIndex].DataBoundItem is not ShortcutInfo shortcut ||
                shortcut.IsPreset ||
                !shortcut.EditorAction.HasValue)
                return;

            _capturingRow = -1;
            bool isLive = LiveFormGuard.TryGetLiveMainForm(out var mainForm);
            TryHandleCellMouseKeybindCore(
                e.Button,
                shortcut,
                isLive,
                action => mainForm.ResetKeyBind(action),
                action => mainForm.RemoveKeyBind(action),
                () =>
                {
                    RefreshKeybindCache();
                    ApplySearchFilter();
                    dataGridView1.Invalidate();
                });
        }
    }
}
