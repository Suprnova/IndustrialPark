using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using IndustrialPark.MainWindow;

namespace IndustrialPark.AssetEditors;

public enum MultiEditorShowAction
{
    Abort,
    ShowOwned,
    ShowUnowned,
}

internal static class AssetEditorWindowHelper
{
    public static Point ComputeClampedCenteredLocation(Point anchor, Size editorSize) =>
        new(
            Math.Max(0, anchor.X - editorSize.Width / 2),
            Math.Max(0, anchor.Y - editorSize.Height / 2));

    public static void ConfigureEditorWindow(Form editor, Point? location, Func<UndoBuffer> getUndoBuffer = null)
    {
        ArgumentNullException.ThrowIfNull(editor);

        editor.KeyPreview = true;
        editor.KeyDown += (_, e) => AssetEditorShortcutRouter.HandleEditorKeyDown(
            editor,
            e,
            getUndoBuffer != null ? getUndoBuffer() : Program.UndoBuffer);

        if (location.HasValue)
        {
            editor.StartPosition = FormStartPosition.Manual;
            editor.Location = ComputeClampedCenteredLocation(location.Value, editor.Size);
        }
    }

    public static int CloseAndRemoveMatching<TEditor>(
        List<TEditor> editors,
        Func<TEditor, bool> isAlive,
        Func<TEditor, bool> predicate,
        Action<TEditor> closeEditor)
    {
        ArgumentNullException.ThrowIfNull(closeEditor);

        return AssetEditorLifecycleHelper.CloseMatching(
            editors,
            isAlive,
            predicate,
            editor =>
            {
                closeEditor(editor);
                editors.Remove(editor);
            });
    }

    public static MultiEditorShowAction EvaluateMultiEditorShowAction(bool hasMainForm, bool isMainFormLive)
    {
        if (!hasMainForm)
            return MultiEditorShowAction.ShowUnowned;

        return isMainFormLive
            ? MultiEditorShowAction.ShowOwned
            : MultiEditorShowAction.Abort;
    }

    public static MultiEditorShowAction EvaluateMultiEditorShowAction(MainForm mainForm) =>
        EvaluateMultiEditorShowAction(
            hasMainForm: mainForm != null,
            isMainFormLive: AssetEditorLifecycleHelper.IsMainFormLive(mainForm));
}
