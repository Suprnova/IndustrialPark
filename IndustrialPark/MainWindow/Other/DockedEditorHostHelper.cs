using IndustrialPark.ArchiveEditors;
using System;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// WinForms helpers for docked <see cref="InternalEditor"/> tabs, splitters, and overflow eviction.
/// </summary>
internal static class DockedEditorHostHelper
{
    internal static bool TryGetDockedEditor(TabControl tabControl, int index, out TabPage page, out InternalEditor editor)
    {
        page = null;
        editor = null;

        if (tabControl == null || tabControl.IsDisposed)
            return false;

        if (index < 0 || index >= tabControl.TabPages.Count)
            return false;

        TabPage candidatePage = tabControl.TabPages[index];
        if (candidatePage == null || candidatePage.IsDisposed || candidatePage.Controls.Count == 0)
            return false;

        if (candidatePage.Controls[0] is not InternalEditor candidateEditor ||
            candidateEditor.IsDisposed ||
            candidateEditor.Disposing)
        {
            return false;
        }

        page = candidatePage;
        editor = candidateEditor;
        return true;
    }

    internal static bool TrySetClampedSplitterDistance(SplitContainer container, int desired)
    {
        if (container == null || container.IsDisposed)
            return false;

        int totalSize = container.Orientation == Orientation.Vertical
            ? container.ClientSize.Width
            : container.ClientSize.Height;

        int? clamped = DockLayoutHelper.TryClampSplitterDistance(
            desired,
            totalSize,
            container.SplitterWidth,
            container.Panel1MinSize,
            container.Panel2MinSize);

        if (!clamped.HasValue)
            return false;

        container.SplitterDistance = clamped.Value;
        return true;
    }

    internal static void EvictOverflowDockedEditors(TabControl tabControl, int maxDockedEditors)
    {
        if (tabControl == null || maxDockedEditors < 0)
            return;

        while (true)
        {
            int countBefore = tabControl.TabPages.Count;
            Form editorOld = countBefore > 0 && tabControl.TabPages[0].Controls.Count > 0
                ? tabControl.TabPages[0].Controls[0] as Form
                : null;

            if (AssetEditorLifecycleHelper.EvaluateEvictionStep(countBefore, maxDockedEditors, editorOld != null) != DockedEvictionStepAction.EvictOldest)
                break;

            AssetEditorLifecycleHelper.CloseFormProgrammatically(editorOld);

            if (AssetEditorLifecycleHelper.ShouldStopEvictionAfterClose(countBefore, tabControl.TabPages.Count, maxDockedEditors))
                break;
        }
    }

    internal static void CloseTabsMatching(TabControl tabControl, Func<InternalEditor, bool> shouldKeep)
    {
        if (tabControl == null || tabControl.IsDisposed)
            return;

        foreach (TabPage page in tabControl.TabPages.Cast<TabPage>().ToList())
        {
            if (page.Controls.Count == 0 || page.Controls[0] is not InternalEditor editor)
                continue;
            if (!shouldKeep(editor))
                AssetEditorLifecycleHelper.CloseFormProgrammatically(editor);
        }
    }
}
