using IndustrialPark;
using System.Collections.Generic;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;
using KeyBinding = IndustrialPark.MainWindow.MainForm.KeyBinding;

namespace IndustrialParkTest.MainWindow;

public class KeybindRegistryTests
{
    [Fact]
    public void TryGetAction_ResolvesPresetUserAndReservedNoneBindings()
    {
        var registry = new KeybindRegistry();
        registry.ResetKeyBinds(useClassic: false);

        // Named preset binding
        Assert.True(registry.TryGetAction(Keys.C, Keys.Control, out var copyAction));
        Assert.Equal(KeyboardAction.Copy, copyAction);
        Assert.True(registry.IsKeyBindPreset(KeyboardAction.Copy));

        // Reserved preset binding mapped to KeyboardAction.None must still match
        Assert.True(registry.TryGetAction(Keys.W, Keys.None, out var reservedMove));
        Assert.Equal(KeyboardAction.None, reservedMove);
        Assert.True(registry.TryGetAction(Keys.Z, Keys.Control | Keys.Shift, out var reservedRedo));
        Assert.Equal(KeyboardAction.None, reservedRedo);

        // User binding from modern defaults
        Assert.True(registry.TryGetAction(Keys.F, Keys.None, out var fogAction));
        Assert.Equal(KeyboardAction.ToggleFog, fogAction);
        Assert.False(registry.IsKeyBindPreset(KeyboardAction.ToggleFog));

        // Unbound combination
        Assert.False(registry.TryGetAction(Keys.F12, Keys.Alt, out _));
    }

    [Fact]
    public void SetKeyBind_RejectsPresetConflicts_IncludingReservedNoneKeys()
    {
        var registry = new KeybindRegistry();
        registry.ResetKeyBinds(useClassic: false);

        var originalFog = registry.GetKeyBind(KeyboardAction.ToggleFog);

        // Conflicts with named preset (Ctrl+C -> Copy)
        Assert.False(registry.SetKeyBind(KeyboardAction.ToggleFog, new KeyBinding(Keys.C, Keys.Control)));
        Assert.Equal(originalFog, registry.GetKeyBind(KeyboardAction.ToggleFog));
        Assert.True(registry.TryGetAction(Keys.C, Keys.Control, out var copyAction));
        Assert.Equal(KeyboardAction.Copy, copyAction);

        // Conflicts with reserved KeyboardAction.None preset (W)
        Assert.False(registry.SetKeyBind(KeyboardAction.ToggleFog, new KeyBinding(Keys.W, Keys.None)));
        Assert.Equal(originalFog, registry.GetKeyBind(KeyboardAction.ToggleFog));
        Assert.True(registry.TryGetAction(Keys.W, Keys.None, out var noneAction));
        Assert.Equal(KeyboardAction.None, noneAction);
    }

    [Fact]
    public void SetKeyBind_SnapToGrid_StripsModifiers_AndChecksPressedState()
    {
        var registry = new KeybindRegistry();

        // Modifiers are stripped for SnapToGrid
        Assert.True(registry.SetKeyBind(KeyboardAction.SnapToGrid, new KeyBinding(Keys.X, Keys.Control | Keys.Shift)));

        var snapBinding = registry.GetKeyBind(KeyboardAction.SnapToGrid);
        Assert.NotNull(snapBinding);
        Assert.Equal(Keys.X, snapBinding.Key);
        Assert.Equal(Keys.None, snapBinding.Modifiers);

        Assert.True(registry.TryGetAction(Keys.X, Keys.None, out var snapAction));
        Assert.Equal(KeyboardAction.SnapToGrid, snapAction);
        Assert.False(registry.TryGetAction(Keys.X, Keys.Control | Keys.Shift, out _));

        // After stripping modifiers, Keys.W conflicts with reserved preset (W, None)
        Assert.False(registry.SetKeyBind(KeyboardAction.SnapToGrid, new KeyBinding(Keys.W, Keys.Alt)));
        Assert.Equal(Keys.X, registry.GetKeyBind(KeyboardAction.SnapToGrid).Key);

        // IsSnapToGridPressed checks PressedKeys against SnapToGrid key
        var pressed = new HashSet<Keys> { Keys.X };
        Assert.True(registry.IsSnapToGridPressed(pressed));
        pressed.Clear();
        Assert.False(registry.IsSnapToGridPressed(pressed));
    }

    [Fact]
    public void SetKeyBind_RebindingEvictsPreviousKeyAndConflictingUserAction()
    {
        var registry = new KeybindRegistry();
        registry.ResetKeyBinds(useClassic: false);

        // ToggleFog is F, ToggleWireframe is Y in modern bindings
        Assert.True(registry.SetKeyBind(KeyboardAction.ToggleFog, new KeyBinding(Keys.Y, Keys.None)));

        Assert.Equal(new KeyBinding(Keys.Y, Keys.None), registry.GetKeyBind(KeyboardAction.ToggleFog));
        Assert.Null(registry.GetKeyBind(KeyboardAction.ToggleWireframe));
        Assert.False(registry.TryGetAction(Keys.F, Keys.None, out _));
        Assert.True(registry.TryGetAction(Keys.Y, Keys.None, out var action));
        Assert.Equal(KeyboardAction.ToggleFog, action);
    }

    [Fact]
    public void ResetKeyBind_AndRemoveKeyBind_UpdateMaps()
    {
        var registry = new KeybindRegistry();
        registry.ResetKeyBinds(useClassic: false);

        Assert.True(registry.SetKeyBind(KeyboardAction.ToggleFog, new KeyBinding(Keys.K, Keys.Alt)));
        Assert.True(registry.TryGetAction(Keys.K, Keys.Alt, out _));

        registry.ResetKeyBind(KeyboardAction.ToggleFog);
        Assert.Equal(new KeyBinding(Keys.F, Keys.None), registry.GetKeyBind(KeyboardAction.ToggleFog));
        Assert.False(registry.TryGetAction(Keys.K, Keys.Alt, out _));
        Assert.True(registry.TryGetAction(Keys.F, Keys.None, out var fogAction));
        Assert.Equal(KeyboardAction.ToggleFog, fogAction);

        registry.RemoveKeyBind(KeyboardAction.ToggleFog);
        Assert.Null(registry.GetKeyBind(KeyboardAction.ToggleFog));
        Assert.False(registry.TryGetAction(Keys.F, Keys.None, out _));
    }

    [Fact]
    public void ResetKeyBinds_ModernAndClassic_AppliesExpectedDefaultsAndPreservesPresets()
    {
        var registry = new KeybindRegistry();

        registry.ResetKeyBinds(useClassic: false);
        Assert.Equal(new KeyBinding(Keys.X, Keys.None), registry.GetKeyBind(KeyboardAction.SnapToGrid));
        Assert.Equal(new KeyBinding(Keys.T, Keys.None), registry.GetKeyBind(KeyboardAction.ToggleTextures));
        Assert.Equal(new KeyBinding(Keys.Tab, Keys.None), registry.GetKeyBind(KeyboardAction.CycleGizmoMode));
        Assert.True(registry.TryGetAction(Keys.C, Keys.Control, out var copyAction));
        Assert.Equal(KeyboardAction.Copy, copyAction);

        // User bindings export excludes presets
        var userBindings = registry.GetUserBindings();
        Assert.DoesNotContain(userBindings, b => b.Action == KeyboardAction.Copy || b.Action == KeyboardAction.None);
        Assert.Contains(userBindings, b => b.Action == KeyboardAction.SnapToGrid && b.Binding == new KeyBinding(Keys.X, Keys.None));

        registry.ResetKeyBinds(useClassic: true);
        Assert.Equal(new KeyBinding(Keys.T, Keys.None), registry.GetKeyBind(KeyboardAction.SnapToGrid));
        Assert.Equal(new KeyBinding(Keys.V, Keys.None), registry.GetKeyBind(KeyboardAction.CycleGizmoMode));
        Assert.Equal(new KeyBinding(Keys.P, Keys.None), registry.GetKeyBind(KeyboardAction.ToggleVertexColors));
        // Classic SnapToGrid (T) evicts Modern ToggleTextures (T)
        Assert.Null(registry.GetKeyBind(KeyboardAction.ToggleTextures));
        Assert.False(registry.TryGetAction(Keys.X, Keys.None, out _));
        Assert.True(registry.TryGetAction(Keys.T, Keys.None, out var snapAction));
        Assert.Equal(KeyboardAction.SnapToGrid, snapAction);
        // Presets remain intact
        Assert.True(registry.TryGetAction(Keys.C, Keys.Control, out copyAction));
        Assert.Equal(KeyboardAction.Copy, copyAction);
    }

    [Fact]
    public void TryGetAction_RoutesCtrlShiftC_ToCopyPreset_AndProtectsAgainstConflicts()
    {
        var registry = new KeybindRegistry();
        registry.ResetKeyBinds(useClassic: false);

        // Ctrl+Shift+C resolves to KeyboardAction.Copy
        Assert.True(registry.TryGetAction(Keys.C, Keys.Control | Keys.Shift, out var shiftCopyAction));
        Assert.Equal(KeyboardAction.Copy, shiftCopyAction);

        // Primary preset binding for Copy remains Ctrl+C
        Assert.Equal(new KeyBinding(Keys.C, Keys.Control), registry.GetKeyBind(KeyboardAction.Copy));

        // Users cannot rebind another action to Ctrl+Shift+C
        Assert.False(registry.SetKeyBind(KeyboardAction.ToggleFog, new KeyBinding(Keys.C, Keys.Control | Keys.Shift)));
        Assert.True(registry.TryGetAction(Keys.C, Keys.Control | Keys.Shift, out shiftCopyAction));
        Assert.Equal(KeyboardAction.Copy, shiftCopyAction);
    }

    [Fact]
    public void ViewControls_ResolveShortcutInput_AndMatchesSearch_IncludeResolvedBindings()
    {
        var registry = new KeybindRegistry();
        registry.ResetKeyBinds(useClassic: false);

        var fogShortcut = new ViewControls.ShortcutInfo("Toggle fog", "View", KeyboardAction.ToggleFog);
        var hideShortcut = new ViewControls.ShortcutInfo(" (with selected assets)", "Hide selected assets", "View", KeyboardAction.HideSelectedAssets);

        string FormatBinding(KeyBinding b)
        {
            string prefix = string.Empty;
            if (b.Modifiers.HasFlag(Keys.Control)) prefix += "Ctrl + ";
            if (b.Modifiers.HasFlag(Keys.Shift)) prefix += "Shift + ";
            if (b.Modifiers.HasFlag(Keys.Alt)) prefix += "Alt + ";
            return prefix + b.Key;
        }

        // Modern default: ToggleFog -> F, HideSelectedAssets -> H
        string fogInput = ViewControls.ResolveShortcutInput(fogShortcut, registry.GetKeyBind, FormatBinding);
        string hideInput = ViewControls.ResolveShortcutInput(hideShortcut, registry.GetKeyBind, FormatBinding);
        Assert.Equal("F", fogInput);
        Assert.Equal("H (with selected assets)", hideInput);

        // Rebind ToggleFog to Ctrl+Alt+K and verify search matches resolved keybind string
        Assert.True(registry.SetKeyBind(KeyboardAction.ToggleFog, new KeyBinding(Keys.K, Keys.Control | Keys.Alt)));
        string reboundFogInput = ViewControls.ResolveShortcutInput(fogShortcut, registry.GetKeyBind, FormatBinding);
        Assert.Equal("Ctrl + Alt + K", reboundFogInput);
        Assert.True(ViewControls.MatchesSearch(fogShortcut, reboundFogInput, "ctrl + alt + k"));
        Assert.True(ViewControls.MatchesSearch(fogShortcut, reboundFogInput, "fog"));
        Assert.False(ViewControls.MatchesSearch(fogShortcut, reboundFogInput, "Shift"));

        // Unassigned action resolves to "Unassigned" and matches search
        registry.RemoveKeyBind(KeyboardAction.ToggleFog);
        string unassignedInput = ViewControls.ResolveShortcutInput(fogShortcut, registry.GetKeyBind, FormatBinding);
        Assert.Equal("Unassigned", unassignedInput);
        Assert.True(ViewControls.MatchesSearch(fogShortcut, unassignedInput, "unassigned"));
    }
}
