using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public enum ExistingEditorAction
{
    None,
    Activate,
    SelectDockedTabAndActivate,
    Dock,
    DockAndActivate,
}

public enum EditorCloseMode
{
    None,
    Close,
    ForceClose,
}

public enum DockedEvictionStepAction
{
    Stop,
    EvictOldest,
}

internal static class AssetEditorLifecycleHelper
{
    public static ExistingEditorAction EvaluateExistingEditorAction(
        bool isDocked,
        bool canBeDocked,
        bool forceDock,
        bool activateExisting,
        bool hasLiveMainForm)
    {
        if (!isDocked && canBeDocked && forceDock && hasLiveMainForm)
            return activateExisting
                ? ExistingEditorAction.DockAndActivate
                : ExistingEditorAction.Dock;

        if (!activateExisting)
            return ExistingEditorAction.None;

        if (isDocked && hasLiveMainForm)
            return ExistingEditorAction.SelectDockedTabAndActivate;

        return ExistingEditorAction.Activate;
    }

    public static EditorCloseMode EvaluateCloseMode(bool isAlive, bool isInternalEditor, bool isProgrammaticClose)
    {
        if (!isAlive)
            return EditorCloseMode.None;

        return isProgrammaticClose && isInternalEditor
            ? EditorCloseMode.ForceClose
            : EditorCloseMode.Close;
    }

    public static void CloseFormProgrammatically(Form form)
    {
        bool isAlive = form != null && !form.IsDisposed && !form.Disposing;
        switch (EvaluateCloseMode(isAlive, form is InternalEditor, isProgrammaticClose: true))
        {
            case EditorCloseMode.ForceClose:
                ((InternalEditor)form).ForceClose();
                break;
            case EditorCloseMode.Close:
                form.Close();
                break;
        }
    }

    public static DockedEvictionStepAction EvaluateEvictionStep(
        int currentCount,
        int maxDockedEditors,
        bool oldestTabHasClosableForm)
    {
        if (maxDockedEditors < 0 || currentCount <= maxDockedEditors || !oldestTabHasClosableForm)
            return DockedEvictionStepAction.Stop;

        return DockedEvictionStepAction.EvictOldest;
    }

    public static bool ShouldStopEvictionAfterClose(int countBefore, int countAfter, int maxDockedEditors) =>
        maxDockedEditors < 0 || countAfter <= maxDockedEditors || countAfter >= countBefore;

    public static int PruneDead<TEditor>(List<TEditor> editors, Func<TEditor, bool> isAlive)
    {
        ArgumentNullException.ThrowIfNull(editors);
        ArgumentNullException.ThrowIfNull(isAlive);

        int removed = 0;
        for (int i = editors.Count - 1; i >= 0; i--)
        {
            if (!isAlive(editors[i]))
            {
                editors.RemoveAt(i);
                removed++;
            }
        }
        return removed;
    }

    public static TEditor FindLive<TEditor>(
        List<TEditor> editors,
        Func<TEditor, bool> isAlive,
        Func<TEditor, bool> predicate)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(predicate);
        PruneDead(editors, isAlive);

        for (int i = 0; i < editors.Count; i++)
        {
            var editor = editors[i];
            if (isAlive(editor) && predicate(editor))
                return editor;
        }
        return null;
    }

    public static List<TEditor> GetLive<TEditor>(List<TEditor> editors, Func<TEditor, bool> isAlive)
    {
        PruneDead(editors, isAlive);

        var live = new List<TEditor>(editors.Count);
        for (int i = 0; i < editors.Count; i++)
        {
            var editor = editors[i];
            if (isAlive(editor))
                live.Add(editor);
        }
        return live;
    }

    public static int CloseMatching<TEditor>(
        List<TEditor> editors,
        Func<TEditor, bool> isAlive,
        Func<TEditor, bool> predicate,
        Action<TEditor> closeEditor)
    {
        ArgumentNullException.ThrowIfNull(editors);
        ArgumentNullException.ThrowIfNull(isAlive);
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(closeEditor);

        PruneDead(editors, isAlive);

        List<TEditor> snapshot = null;
        for (int i = editors.Count - 1; i >= 0; i--)
        {
            var editor = editors[i];
            if (isAlive(editor) && predicate(editor))
            {
                snapshot ??= new List<TEditor>();
                snapshot.Add(editor);
            }
        }

        if (snapshot == null)
            return 0;

        int closed = 0;
        for (int i = 0; i < snapshot.Count; i++)
        {
            var editor = snapshot[i];
            if (isAlive(editor))
            {
                closeEditor(editor);
                closed++;
            }
        }

        return closed;
    }

    public static void OpenWithRollback<TEditor>(
        TEditor editor,
        Action<TEditor> dockAndShow,
        Action<TEditor> register,
        Action<TEditor> cleanupOnFailure,
        Func<TEditor, bool> isDisposed,
        Action<TEditor> disposeEditor)
    {
        ArgumentNullException.ThrowIfNull(dockAndShow);
        ArgumentNullException.ThrowIfNull(register);
        ArgumentNullException.ThrowIfNull(isDisposed);
        ArgumentNullException.ThrowIfNull(disposeEditor);

        bool opened = false;
        try
        {
            dockAndShow(editor);
            register(editor);
            opened = true;
        }
        finally
        {
            if (!opened)
            {
                cleanupOnFailure?.Invoke(editor);
                if (!isDisposed(editor))
                    disposeEditor(editor);
            }
        }
    }
}
