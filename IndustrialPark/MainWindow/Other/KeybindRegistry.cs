using System.Collections.Generic;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Other;

internal sealed class KeybindRegistry
{
    private readonly IReadOnlyList<(KeyboardAction Action, MainForm.KeyBinding Binding)> _modernBindings;
    private readonly IReadOnlyList<(KeyboardAction Action, MainForm.KeyBinding Binding)> _classicBindings;
    private readonly Dictionary<(Keys Key, Keys Modifiers), KeyboardAction> _presetByKeys = new();
    private readonly Dictionary<KeyboardAction, MainForm.KeyBinding> _presetByAction = new();
    private readonly Dictionary<(Keys Key, Keys Modifiers), KeyboardAction> _actionByKeys = new();
    private readonly Dictionary<KeyboardAction, MainForm.KeyBinding> _userByAction = new();

    public KeybindRegistry()
        : this(MainForm.IpPresetBindings, MainForm.IpModernBindings, MainForm.IpClassicBindings)
    {
    }

    public KeybindRegistry(
        IReadOnlyList<(KeyboardAction Action, MainForm.KeyBinding Binding)> presetBindings,
        IReadOnlyList<(KeyboardAction Action, MainForm.KeyBinding Binding)> modernBindings,
        IReadOnlyList<(KeyboardAction Action, MainForm.KeyBinding Binding)> classicBindings)
    {
        _modernBindings = modernBindings;
        _classicBindings = classicBindings;

        foreach (var (action, binding) in presetBindings)
        {
            var key = (binding.Key, binding.Modifiers);
            _presetByKeys.TryAdd(key, action);
            _actionByKeys.TryAdd(key, action);
            _presetByAction.TryAdd(action, binding);
        }
    }

    public bool TryGetAction(Keys key, Keys modifiers, out KeyboardAction action) =>
        _actionByKeys.TryGetValue((key, modifiers & (Keys.Control | Keys.Shift | Keys.Alt)), out action);

    public MainForm.KeyBinding GetKeyBind(KeyboardAction editorAction)
    {
        if (_presetByAction.TryGetValue(editorAction, out var presetBinding))
            return presetBinding;
        return _userByAction.TryGetValue(editorAction, out var userBinding) ? userBinding : null;
    }

    public bool IsKeyBindPreset(KeyboardAction editorAction) =>
        _presetByAction.ContainsKey(editorAction);

    public bool SetKeyBind(KeyboardAction editorAction, MainForm.KeyBinding binding)
    {
        var bindingModifiers = editorAction == KeyboardAction.SnapToGrid ? Keys.None : binding.Modifiers;
        var key = (binding.Key, bindingModifiers);

        if (_presetByKeys.ContainsKey(key))
            return false;

        if (_userByAction.Remove(editorAction, out var previousBinding))
            _actionByKeys.Remove((previousBinding.Key, previousBinding.Modifiers));

        if (_actionByKeys.TryGetValue(key, out var conflictingAction))
        {
            _userByAction.Remove(conflictingAction);
            _actionByKeys.Remove(key);
        }

        var normalizedBinding = bindingModifiers == binding.Modifiers
            ? binding
            : new MainForm.KeyBinding(binding.Key, bindingModifiers);
        _userByAction[editorAction] = normalizedBinding;
        _actionByKeys[key] = editorAction;
        return true;
    }

    public void ResetKeyBind(KeyboardAction editorAction)
    {
        RemoveKeyBind(editorAction);
        foreach (var (action, binding) in _modernBindings)
        {
            if (action == editorAction)
            {
                SetKeyBind(action, binding);
                break;
            }
        }
    }

    public void RemoveKeyBind(KeyboardAction editorAction)
    {
        if (_userByAction.Remove(editorAction, out var binding))
            _actionByKeys.Remove((binding.Key, binding.Modifiers));
    }

    public void ResetKeyBinds(bool useClassic)
    {
        foreach (var binding in _userByAction.Values)
            _actionByKeys.Remove((binding.Key, binding.Modifiers));
        _userByAction.Clear();

        foreach (var (action, binding) in _modernBindings)
            SetKeyBind(action, binding);

        if (useClassic)
        {
            foreach (var (action, binding) in _classicBindings)
                SetKeyBind(action, binding);
        }
    }

    public bool IsSnapToGridPressed(HashSet<Keys> pressedKeys) =>
        _userByAction.TryGetValue(KeyboardAction.SnapToGrid, out var binding) && pressedKeys.Contains(binding.Key);

    public List<(KeyboardAction Action, MainForm.KeyBinding Binding)> GetUserBindings()
    {
        var result = new List<(KeyboardAction Action, MainForm.KeyBinding Binding)>(_userByAction.Count);
        foreach (var (action, binding) in _userByAction)
            result.Add((action, binding));
        return result;
    }
}
