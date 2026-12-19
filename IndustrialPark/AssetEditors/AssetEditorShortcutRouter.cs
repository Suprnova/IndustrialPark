using IndustrialPark.Undo;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

internal static class AssetEditorShortcutRouter
{
    public static void HandleEditorKeyDown(Control editor, KeyEventArgs e, UndoBuffer undoBuffer) =>
        TryDispatchUndoRedoKeyDown(e, IsTextInputFocused(editor), undoBuffer);

    public static bool TryDispatchUndoRedoKeyDown(KeyEventArgs e, bool isTextInputFocused, UndoBuffer undoBuffer)
    {
        if (e == null || e.Handled || undoBuffer == null || isTextInputFocused)
            return false;

        if ((e.KeyCode == Keys.Y && e.Modifiers == Keys.Control) ||
            (e.KeyCode == Keys.Z && e.Modifiers == (Keys.Control | Keys.Shift)))
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            undoBuffer.Redo();
            return true;
        }
        else if (e.KeyCode == Keys.Z && e.Modifiers == Keys.Control)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            undoBuffer.Undo();
            return true;
        }

        return false;
    }

    public static bool IsTextInputFocused(Control editor)
    {
        Control current = editor;
        while (current != null)
        {
            if (current is TextBoxBase ||
                current is UpDownBase ||
                (current is ComboBox comboBox && comboBox.DropDownStyle != ComboBoxStyle.DropDownList))
            {
                return true;
            }

            if (current is not IContainerControl container)
                break;

            Control next = container.ActiveControl;
            if (next == null || ReferenceEquals(next, current))
                break;

            current = next;
        }

        return false;
    }
}
