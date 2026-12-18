using System;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public enum ArchiveEditorShortcutAction
{
    None = 0,
    Redo,
    Undo,
    NewArchive,
    OpenArchive,
    CloseArchive,
    RemoveSelectedAssets,
    SaveArchive,
    ImportAsset,
    DuplicateSelectedAssets,
    CopySelectedAssets,
    PasteAssets,
    OpenInternalEditors,
    EditHeader,
    SelectAllAssets,
    FocusFindAsset
}

public static class ArchiveEditorShortcutRouter
{
    public static ArchiveEditorShortcutAction Resolve(
        Keys keyCode,
        Keys modifiers,
        bool hasArchive,
        bool isSearchBoxFocused,
        bool isHandled)
    {
        if (isHandled || isSearchBoxFocused)
            return ArchiveEditorShortcutAction.None;

        Keys normalizedKey = keyCode & Keys.KeyCode;
        Keys normalizedModifiers = modifiers & Keys.Modifiers;

        if (normalizedModifiers == (Keys.Control | Keys.Shift))
        {
            return normalizedKey == Keys.Z
                ? ArchiveEditorShortcutAction.Redo
                : ArchiveEditorShortcutAction.None;
        }

        if (normalizedModifiers == Keys.None)
        {
            return hasArchive && normalizedKey == Keys.Delete
                ? ArchiveEditorShortcutAction.RemoveSelectedAssets
                : ArchiveEditorShortcutAction.None;
        }

        if (normalizedModifiers != Keys.Control)
            return ArchiveEditorShortcutAction.None;

        switch (normalizedKey)
        {
            case Keys.Y:
                return ArchiveEditorShortcutAction.Redo;
            case Keys.Z:
                return ArchiveEditorShortcutAction.Undo;
            case Keys.N:
                return ArchiveEditorShortcutAction.NewArchive;
            case Keys.O:
                return ArchiveEditorShortcutAction.OpenArchive;
            case Keys.W:
                return ArchiveEditorShortcutAction.CloseArchive;
        }

        if (!hasArchive)
            return ArchiveEditorShortcutAction.None;

        return normalizedKey switch
        {
            Keys.S => ArchiveEditorShortcutAction.SaveArchive,
            Keys.I => ArchiveEditorShortcutAction.ImportAsset,
            Keys.D => ArchiveEditorShortcutAction.DuplicateSelectedAssets,
            Keys.C => ArchiveEditorShortcutAction.CopySelectedAssets,
            Keys.V => ArchiveEditorShortcutAction.PasteAssets,
            Keys.G => ArchiveEditorShortcutAction.OpenInternalEditors,
            Keys.H => ArchiveEditorShortcutAction.EditHeader,
            Keys.A => ArchiveEditorShortcutAction.SelectAllAssets,
            Keys.F => ArchiveEditorShortcutAction.FocusFindAsset,
            _ => ArchiveEditorShortcutAction.None
        };
    }

    public static bool ShouldClearOtherEditorsOnSelection(Keys liveModifiers) =>
        (liveModifiers & (Keys.Control | Keys.Shift)) == Keys.None;

    public static bool ShouldCopyHeaders(Keys liveModifiers) =>
        (liveModifiers & Keys.Shift) != Keys.None;

    public static string FormatCopyButtonText(Keys liveModifiers) =>
        ShouldCopyHeaders(liveModifiers) ? "Copy + H." : "Copy";

    public static async Task<bool> ExecuteGuardedSaveAsync(
        Func<bool> canContinue,
        Func<bool> isIoRunning,
        Func<Task<bool>> saveAsync,
        Action<Exception> onError = null)
    {
        if (canContinue == null || !canContinue())
            return false;

        if (isIoRunning != null && isIoRunning())
            return false;

        if (saveAsync == null)
            return false;

        try
        {
            return await saveAsync();
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex);
            return false;
        }
    }
}
