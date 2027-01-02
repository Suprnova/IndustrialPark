using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.AssetEditors;
using IndustrialPark.Assets;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Other;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    public const int MaxDockedEditors = 15;

    internal MainWindowDockingCoordinator DockingCoordinator =>
        _dockingCoordinator ??= new MainWindowDockingCoordinator(new MainFormDockHost(this), Win32WindowDragService.Instance);

    public int dockedEditorsCount => LiveFormGuard.IsLive(tabControlRight) ? tabControlRight.TabPages.Count : 0;

    public Panel PanelLeft =>
        LiveFormGuard.IsLive(this) &&
        LiveFormGuard.IsLive(splitContainer1) &&
        LiveFormGuard.IsLive(splitContainer1.Panel1)
            ? splitContainer1.Panel1
            : null;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool AutoDockArchiveEditors
    {
        get => DockingCoordinator.AutoDockArchiveEditors;
        set => DockingCoordinator.AutoDockArchiveEditors = value;
    }

    internal int DockLeftSizeInit => DockingCoordinator.DockLeftSizeInit;
    internal int DockRightSizeInit => DockingCoordinator.DockRightSizeInit;
    internal int DockLeftSizeSave => DockingCoordinator.DockLeftSizeSave;
    internal int DockRightSizeSave => DockingCoordinator.DockRightSizeSave;
    internal bool IsDockedBatchUpdating => DockingCoordinator.IsDockedBatchUpdating;

    public void InitAdvancedDocking()
    {
        tabControlRight.Multiline = true;
        tabControlRight.AllowDrop = true;
        tabControlRight.Padding = new Point(15, 4);
        tabControlRight.MouseDown += (_, e) => { if (e != null) DockingCoordinator.HandleTabMouseDown(e.Button, e.Location); };
        tabControlRight.MouseMove += (_, e) => DockingCoordinator.HandleTabMouseMove(e?.Button ?? MouseButtons.None);
        tabControlRight.MouseUp += (_, _) => DockingCoordinator.HandleTabMouseUp();
        tabControlRight.MouseCaptureChanged += (_, _) => DockingCoordinator.HandleTabMouseCaptureChanged();

        LocationChanged += (_, _) => UpdateInitialDockingArea();
        SizeChanged += (_, _) => UpdateInitialDockingArea();
        Layout += (_, _) => UpdateInitialDockingArea();
        Shown += (_, _) => UpdateInitialDockingArea();

        splitContainer2.Layout += (_, _) => UpdateInitialDockingArea();
        splitContainer2.SplitterMoved += (_, _) => UpdateInitialDockingArea();

        splitContainer1.SplitterMoved += SaveDockPanelDistances;
        splitContainer2.SplitterMoved += SaveDockPanelDistances;

        renderPanel.TabStop = true;
        renderPanel.MouseDown += (_, _) => renderPanel.Focus();
    }

    private void UpdateInitialDockingArea() => DockingCoordinator.UpdateInitialDockingArea();

    internal void SetDockLeftSizeInit(int size) => DockingCoordinator.SetDockLeftSizeInit(size);
    internal void SetDockRightSizeInit(int size) => DockingCoordinator.SetDockRightSizeInit(size);
    internal void SaveDockPanelDistances(object sender, SplitterEventArgs e) => DockingCoordinator.SaveDockPanelDistances();
    internal void ResetTabDragState() => DockingCoordinator.ResetTabDragState();

    internal static bool TryGetDockedEditor(TabControl tabControl, int index, out TabPage page, out InternalEditor editor) =>
        DockedEditorHostHelper.TryGetDockedEditor(tabControl, index, out page, out editor);

    internal static int? TryClampSplitterDistance(int desired, int totalSize, int splitterWidth, int panel1MinSize, int panel2MinSize) =>
        DockLayoutHelper.TryClampSplitterDistance(desired, totalSize, splitterWidth, panel1MinSize, panel2MinSize);

    internal static bool TrySetClampedSplitterDistance(SplitContainer container, int desired) =>
        DockedEditorHostHelper.TrySetClampedSplitterDistance(container, desired);

    internal static void EvictOverflowDockedEditors(TabControl tabControl, int maxDockedEditors) =>
        DockedEditorHostHelper.EvictOverflowDockedEditors(tabControl, maxDockedEditors);

    private void tabControl1_MouseClick(object sender, MouseEventArgs e)
    {
        if (e == null || sender is not TabControl tc || tc.IsDisposed)
            return;

        if (ReferenceEquals(tc, tabControlRight))
        {
            DockingCoordinator.HandleTabMouseClick(e.Button, e.Location);
            return;
        }

        if (e.Button != MouseButtons.Middle)
            return;

        for (int i = 0; i < tc.TabCount; i++)
        {
            if (tc.GetTabRect(i).Contains(e.Location))
            {
                if (TryGetDockedEditor(tc, i, out _, out InternalEditor editor))
                    editor.Close();
                return;
            }
        }
    }

    public void BeginDockedBatchUpdate() => DockingCoordinator.BeginDockedBatchUpdate();
    public void EndDockedBatchUpdate(bool performLayout = true) => DockingCoordinator.EndDockedBatchUpdate(performLayout);
    public void RunDockedBatchUpdate(Action action) => DockingCoordinator.RunDockedBatchUpdate(action);
    public void DockAssetEditor(InternalEditor editor) => DockingCoordinator.DockAssetEditor(editor, MaxDockedEditors);
    public void UndockEditor(int index) => DockingCoordinator.UndockEditor(index);
    public void CloseTab(InternalEditor editor) => DockingCoordinator.CloseTab(editor);
    public void SelectDockedTab(InternalEditor editor) => DockingCoordinator.SelectDockedTab(editor);
    public void ClearDockedAssetEditors(IEnumerable<Asset> except) => DockingCoordinator.ClearDockedAssetEditors(except);
    public void ClearDockedAssetEditors(IEnumerable<AssetHost> except) => DockingCoordinator.ClearDockedAssetEditors(except);
    public void CloseDockPanelIfEmpty() => DockingCoordinator.CloseDockPanelIfEmpty();
    public void editor_FormDropped(object sender, EventArgs e) => DockingCoordinator.HandleEditorFormDropped(sender);
    public bool IsPointerInDockingZone() => DockingCoordinator.IsPointerInDockingZone();
    public void DockAssetList(ArchiveEditor archiveEditor = null) => DockingCoordinator.DockAssetList(archiveEditor);
    public void UndockAssetList() => DockingCoordinator.UndockAssetList();
    public void RefreshAssetListDock() => DockingCoordinator.RefreshAssetListDock();

    private sealed class MainFormDockHost(MainForm owner) : IMainWindowDockHost
    {
        public bool IsFormLive => LiveFormGuard.IsLive(owner);
        public bool IsFormHandleReady => LiveFormGuard.IsHandleReady(owner);
        public bool IsTabControlLive => LiveFormGuard.IsLive(owner.tabControlRight);
        public bool IsTabControlHandleReady => LiveFormGuard.IsHandleReady(owner.tabControlRight);
        public bool IsLeftSplitContainerLive => LiveFormGuard.IsLive(owner.splitContainer1);
        public bool IsLeftPanelLive => LiveFormGuard.IsLive(owner.PanelLeft);
        public bool IsRightSplitContainerLive => LiveFormGuard.IsLive(owner.splitContainer2);
        public bool IsRightSplitContainerHandleReady => LiveFormGuard.IsHandleReady(owner.splitContainer2);

        public bool IsLeftSplitContainerReadyForSave =>
            owner.splitContainer1 != null && !owner.splitContainer1.IsDisposed &&
            !owner.splitContainer1.Panel1Collapsed && !owner.splitContainer1.Panel2Collapsed;

        public int LeftSplitterDistance => owner.splitContainer1.SplitterDistance;

        public bool IsRightSplitContainerReadyForSave =>
            owner.splitContainer2 != null && !owner.splitContainer2.IsDisposed &&
            !owner.splitContainer2.Panel1Collapsed && !owner.splitContainer2.Panel2Collapsed;

        public int RightPanelWidth => owner.splitContainer2.Panel2.Width;
        public bool IsLeftDockPanelCollapsed => owner.splitContainer1.Panel1Collapsed;
        public bool IsRightDockPanelCollapsed => owner.splitContainer2.Panel2Collapsed;
        public void SetLeftDockPanelCollapsed(bool collapsed) => owner.splitContainer1.Panel1Collapsed = collapsed;
        public void SetRightDockPanelCollapsed(bool collapsed) => owner.splitContainer2.Panel2Collapsed = collapsed;

        public bool TryApplyLeftDockWidth(int desiredWidth) =>
            DockedEditorHostHelper.TrySetClampedSplitterDistance(owner.splitContainer1, desiredWidth);

        public bool TryApplyRightDockWidth(int desiredWidth) =>
            DockedEditorHostHelper.TrySetClampedSplitterDistance(
                owner.splitContainer2,
                owner.splitContainer2.ClientSize.Width - owner.splitContainer2.SplitterWidth - desiredWidth);

        public Rectangle GetRightSplitContainerScreenBounds() =>
            owner.splitContainer2.RectangleToScreen(owner.splitContainer2.ClientRectangle);

        public Rectangle GetTabControlScreenBounds() =>
            owner.tabControlRight.RectangleToScreen(owner.tabControlRight.ClientRectangle);

        public Point CursorPosition => Cursor.Position;
        public bool ShowToolbar => owner.ShowToolbar;
        public int DockedEditorsCount => owner.dockedEditorsCount;
        public void SuspendTabControlLayout() => owner.tabControlRight.SuspendLayout();
        public void ResumeTabControlLayout(bool performLayout) => owner.tabControlRight.ResumeLayout(performLayout);

        public bool TryFindTabIndexAt(Point clientLocation, out int index)
        {
            for (int i = 0; i < owner.tabControlRight.TabCount; i++)
            {
                if (owner.tabControlRight.GetTabRect(i).Contains(clientLocation))
                {
                    index = i;
                    return true;
                }
            }
            index = -1;
            return false;
        }

        public void CloseDockedEditorAt(int index)
        {
            if (DockedEditorHostHelper.TryGetDockedEditor(owner.tabControlRight, index, out _, out InternalEditor editor))
                editor.Close();
        }

        public bool TryGetDockedEditorAt(int index, out object tabToken, out object editorToken)
        {
            if (DockedEditorHostHelper.TryGetDockedEditor(owner.tabControlRight, index, out TabPage page, out InternalEditor editor))
            {
                tabToken = page;
                editorToken = editor;
                return true;
            }
            tabToken = null;
            editorToken = null;
            return false;
        }

        public void DetachEditorFromTab(int index, object tabToken, object editorToken)
        {
            ((TabPage)tabToken).Controls.Remove((InternalEditor)editorToken);
            owner.tabControlRight.TabPages.RemoveAt(index);
        }

        public int GetEditorWidth(object editorToken) => ((InternalEditor)editorToken).Width;

        public void ShowFloatingEditor(object editorToken, Point location)
        {
            var editor = (InternalEditor)editorToken;
            editor.FormBorderStyle = FormBorderStyle.Sizable;
            editor.Dock = DockStyle.None;
            editor.IsDocked = false;
            editor.Location = location;
            editor.TopLevel = true;
            editor.Visible = false;

            IWin32Window modalOwner = ModalOwnerResolver.Resolve(owner);
            if (modalOwner != null)
                editor.Show(modalOwner);
            else
                editor.Show();
        }

        public void RestoreUndockedEditorToTab(object tabToken, object editorToken, int index)
        {
            var page = tabToken as TabPage;
            var editor = editorToken as InternalEditor;
            bool canRehost =
                LiveFormGuard.IsLive(owner) &&
                LiveFormGuard.IsLive(owner.tabControlRight) &&
                LiveFormGuard.IsLive(page) &&
                LiveFormGuard.IsLive(editor);

            if (!canRehost)
            {
                if (page != null && !page.IsDisposed &&
                    (owner.tabControlRight == null || owner.tabControlRight.IsDisposed || !owner.tabControlRight.TabPages.Contains(page)))
                {
                    page.Dispose();
                }
                return;
            }

            editor.TopLevel = false;
            editor.FormBorderStyle = FormBorderStyle.None;
            editor.Dock = DockStyle.Fill;
            editor.IsDocked = true;
            if (!page.Controls.Contains(editor))
                page.Controls.Add(editor);
            if (!editor.Visible)
                editor.Visible = true;
            if (!owner.tabControlRight.TabPages.Contains(page))
                owner.tabControlRight.TabPages.Insert(Math.Clamp(index, 0, owner.tabControlRight.TabPages.Count), page);
            owner.tabControlRight.SelectedTab = page;
        }

        public void DisposeTabToken(object tabToken)
        {
            if (tabToken is TabPage page && !page.IsDisposed)
                page.Dispose();
        }

        public bool IsEditorHandleReady(object editorToken) => LiveFormGuard.IsHandleReady(editorToken as Control);
        public IntPtr GetEditorHandle(object editorToken) => ((Control)editorToken).Handle;
        public bool CanDockEditor(InternalEditor editor) => !editor.IsDisposed && !editor.Disposing && editor.CanBeDocked;

        public bool TryFindTabTokenForEditor(InternalEditor editor, out object tabToken)
        {
            foreach (TabPage page in owner.tabControlRight.TabPages)
            {
                if (page.Controls.Contains(editor))
                {
                    tabToken = page;
                    return true;
                }
            }
            tabToken = null;
            return false;
        }

        public void ActivateAlreadyDockedEditor(InternalEditor editor)
        {
            editor.IsDocked = true;
            if (!editor.Visible)
                editor.Visible = true;
        }

        public object AttachEditorToNewTab(InternalEditor editor)
        {
            if (editor.TopLevel)
                editor.Opacity = 1f;
            var page = new TabPage(editor.Text);
            editor.TopLevel = false;
            editor.FormBorderStyle = FormBorderStyle.None;
            editor.Dock = DockStyle.Fill;
            editor.IsDocked = true;
            page.Controls.Add(editor);
            if (!editor.Visible)
                editor.Visible = true;
            owner.tabControlRight.TabPages.Add(page);
            return page;
        }

        public void TrySelectTabToken(object tabToken)
        {
            if (tabToken is TabPage page && !page.IsDisposed && owner.tabControlRight.TabPages.Contains(page))
                owner.tabControlRight.SelectedTab = page;
        }

        public bool TryRemoveAndDisposeTabForEditor(InternalEditor editor)
        {
            foreach (TabPage page in owner.tabControlRight.TabPages)
            {
                if (page.Controls.Contains(editor))
                {
                    page.Controls.Remove(editor);
                    owner.tabControlRight.TabPages.Remove(page);
                    page.Dispose();
                    return true;
                }
            }
            return false;
        }

        public void EvictOverflowDockedEditors(int maxDockedEditors) =>
            DockedEditorHostHelper.EvictOverflowDockedEditors(owner.tabControlRight, maxDockedEditors);

        public void CloseDockedEditorsMatching(Func<InternalEditor, bool> shouldKeep) =>
            DockedEditorHostHelper.CloseTabsMatching(owner.tabControlRight, shouldKeep);

        public void UndockAllDockedArchiveEditors()
        {
            Panel panelLeft = owner.PanelLeft;
            if (Program.ArchiveManager == null || !LiveFormGuard.IsLive(panelLeft))
                return;
            foreach (var ae in owner.ArchiveEditors.Where(ae => ae != null && ae.AssetListDocked).ToList())
                ae.MoveAssetListBack(panelLeft);
        }

        public bool TryDockTargetArchiveEditor(ArchiveEditor archiveEditor)
        {
            archiveEditor ??= Program.ArchiveManager?.GetTargetArchiveEditor();
            if (!LiveFormGuard.IsLive(archiveEditor))
                return false;
            Panel panelLeft = owner.PanelLeft;
            if (!DockLayoutHelper.CanMutateAssetListDock(
                LiveFormGuard.IsLive(owner),
                LiveFormGuard.IsLive(owner.splitContainer1),
                LiveFormGuard.IsLive(panelLeft)))
            {
                return false;
            }
            archiveEditor.MoveAssetListToControl(panelLeft);
            return true;
        }
    }
}
