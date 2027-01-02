using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{   
    // Native Windows API methods to force mouse capture continuation
    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 2;

    public int dockedEditorsCount => tabControlRight.TabPages.Count;
    public const int MaxDockedEditors = 15;
    private Point dragStartPoint;
    private bool isDraggingTab = false;
    private Rectangle initialDragRectangle = default;
    private Rectangle imaginaryDockingZone = default;

    private int dockLeftSizeInit;
    private int dockRightSizeInit;
    private int dockLeftSizeSave;
    private int dockRightSizeSave;
    private bool leftOpenFirst = false;
    private bool rightOpenFirst = false;

    public Panel PanelLeft =>
        LiveFormGuard.IsLive(this) &&
        LiveFormGuard.IsLive(splitContainer1) &&
        LiveFormGuard.IsLive(splitContainer1.Panel1)
            ? splitContainer1.Panel1
            : null;
    public bool AutoDockArchiveEditors;

    public void InitAdvancedDocking()
    {
        tabControlRight.Multiline = true;
        tabControlRight.AllowDrop = true;
        tabControlRight.Padding = new Point(15, 4);
        tabControlRight.MouseDown += tabControl1_MouseDown;
        tabControlRight.MouseMove += tabControl1_MouseMove;
        tabControlRight.MouseUp += tabControl1_MouseUp;
        tabControlRight.MouseCaptureChanged += tabControl1_MouseCaptureChanged;

        this.LocationChanged += (_, _) => UpdateInitialDockingArea();
        this.SizeChanged += (_, _) => UpdateInitialDockingArea();
        this.Layout += (_, _) => UpdateInitialDockingArea();
        this.Shown += (_, _) => UpdateInitialDockingArea();

        splitContainer2.Layout += (_, _) => UpdateInitialDockingArea();
        splitContainer2.SplitterMoved += (_, _) => UpdateInitialDockingArea();

        splitContainer1.SplitterMoved += SaveDockPanelDistances;
        splitContainer2.SplitterMoved += SaveDockPanelDistances;

        renderPanel.TabStop = true;
        renderPanel.MouseDown += (_, _) => renderPanel.Focus();
    }

    private void UpdateInitialDockingArea()
    {
        if (!LiveFormGuard.IsHandleReady(this) || !LiveFormGuard.IsHandleReady(splitContainer2))
            return;
        Rectangle bounds = splitContainer2.RectangleToScreen(splitContainer2.ClientRectangle);
        imaginaryDockingZone = DockLayoutHelper.ComputeImaginaryDockingZone(bounds);
    }

    internal void SetDockLeftSizeInit(int size)
    {
        int clamped = Math.Max(0, size);
        dockLeftSizeInit = clamped;
        dockLeftSizeSave = clamped;
    }

    internal void SetDockRightSizeInit(int size)
    {
        int clamped = Math.Max(0, size);
        dockRightSizeInit = clamped;
        dockRightSizeSave = clamped;
    }

    internal void SaveDockPanelDistances(object sender, SplitterEventArgs e)
    {
        if (splitContainer1 != null && !splitContainer1.IsDisposed &&
            !splitContainer1.Panel1Collapsed && !splitContainer1.Panel2Collapsed &&
            splitContainer1.SplitterDistance > 0)
        {
            dockLeftSizeSave = splitContainer1.SplitterDistance;
        }

        if (splitContainer2 != null && !splitContainer2.IsDisposed &&
            !splitContainer2.Panel1Collapsed && !splitContainer2.Panel2Collapsed &&
            splitContainer2.Panel2.Width > 0)
        {
            dockRightSizeSave = splitContainer2.Panel2.Width;
        }
    }

    private void ApplyTabDragState(DockLayoutHelper.TabDragState state)
    {
        isDraggingTab = state.IsDragging;
        dragStartPoint = state.StartPoint;
        initialDragRectangle = state.InitialBounds;
    }

    internal void ResetTabDragState() => ApplyTabDragState(DockLayoutHelper.ResetTabDrag());

    internal static bool TryGetDockedEditor(TabControl tabControl, int index, out TabPage page, out InternalEditor editor) =>
        DockedEditorHostHelper.TryGetDockedEditor(tabControl, index, out page, out editor);

    private void tabControl1_MouseClick(object sender, MouseEventArgs e)
    {
        if (e == null || e.Button != MouseButtons.Middle || sender is not TabControl tc || tc.IsDisposed)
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

    private void tabControl1_MouseDown(object sender, MouseEventArgs e)
    {
        if (e != null && e.Button == MouseButtons.Left && tabControlRight != null && !tabControlRight.IsDisposed)
        {
            ApplyTabDragState(DockLayoutHelper.BeginTabDrag(
                e.Location,
                tabControlRight.RectangleToScreen(tabControlRight.ClientRectangle)));
        }
    }

    private void tabControl1_MouseUp(object sender, MouseEventArgs e) => ResetTabDragState();

    private void tabControl1_MouseCaptureChanged(object sender, EventArgs e) => ResetTabDragState();

    private void tabControl1_MouseMove(object sender, MouseEventArgs e)
    {
        var currentState = new DockLayoutHelper.TabDragState(isDraggingTab, dragStartPoint, initialDragRectangle);
        bool leftPressed = e != null && e.Button == MouseButtons.Left && tabControlRight != null && !tabControlRight.IsDisposed;

        bool shouldUndock = DockLayoutHelper.EvaluateTabDragMove(
            currentState,
            leftPressed,
            Cursor.Position,
            out DockLayoutHelper.TabDragState nextState,
            out Point startPoint);

        ApplyTabDragState(nextState);
        if (!shouldUndock)
            return;

        for (int i = 0; i < tabControlRight.TabCount; i++)
        {
            if (tabControlRight.GetTabRect(i).Contains(startPoint))
            {
                UndockEditor(i);
                break;
            }
        }
    }

    internal static int? TryClampSplitterDistance(int desired, int totalSize, int splitterWidth, int panel1MinSize, int panel2MinSize) =>
        DockLayoutHelper.TryClampSplitterDistance(desired, totalSize, splitterWidth, panel1MinSize, panel2MinSize);

    internal static bool TrySetClampedSplitterDistance(SplitContainer container, int desired) =>
        DockedEditorHostHelper.TrySetClampedSplitterDistance(container, desired);

    private int dockedBatchUpdateDepth;
    private TabPage pendingBatchSelectedTab;
    internal bool IsDockedBatchUpdating => dockedBatchUpdateDepth > 0;

    public void BeginDockedBatchUpdate()
    {
        if (dockedBatchUpdateDepth == 0 && tabControlRight != null && !tabControlRight.IsDisposed)
            tabControlRight.SuspendLayout();
        dockedBatchUpdateDepth++;
    }

    public void EndDockedBatchUpdate(bool performLayout = true)
    {
        if (dockedBatchUpdateDepth == 0)
            return;

        dockedBatchUpdateDepth--;
        if (dockedBatchUpdateDepth == 0)
        {
            var selectedTab = pendingBatchSelectedTab;
            pendingBatchSelectedTab = null;
            if (tabControlRight != null && !tabControlRight.IsDisposed)
            {
                if (selectedTab != null && !selectedTab.IsDisposed && tabControlRight.TabPages.Contains(selectedTab))
                    tabControlRight.SelectedTab = selectedTab;
                tabControlRight.ResumeLayout(performLayout);
            }
        }
    }

    public void RunDockedBatchUpdate(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        BeginDockedBatchUpdate();
        try
        {
            action();
        }
        finally
        {
            EndDockedBatchUpdate(performLayout: true);
        }
    }

    public void DockAssetEditor(InternalEditor editor)
    {
        if (editor == null || editor.IsDisposed || editor.Disposing || !editor.CanBeDocked)
            return;
        if (tabControlRight == null || tabControlRight.IsDisposed)
            return;

        foreach (TabPage existingPage in tabControlRight.TabPages)
        {
            if (existingPage.Controls.Contains(editor))
            {
                editor.IsDocked = true;
                if (splitContainer2 != null && !splitContainer2.IsDisposed && splitContainer2.Panel2Collapsed)
                    splitContainer2.Panel2Collapsed = false;
                if (!editor.Visible)
                    editor.Visible = true;
                if (IsDockedBatchUpdating)
                    pendingBatchSelectedTab = existingPage;
                else
                    tabControlRight.SelectedTab = existingPage;
                return;
            }
        }

        if (dockedEditorsCount == 0 && splitContainer2 != null && !splitContainer2.IsDisposed)
            splitContainer2.Panel2Collapsed = false;

        if (!rightOpenFirst)
        {
            rightOpenFirst = true;
            if (dockRightSizeInit > 0 && splitContainer2 != null && !splitContainer2.IsDisposed)
                TrySetClampedSplitterDistance(splitContainer2, splitContainer2.ClientSize.Width - splitContainer2.SplitterWidth - dockRightSizeInit);
        }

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
        tabControlRight.TabPages.Add(page);
        if (IsDockedBatchUpdating)
            pendingBatchSelectedTab = page;
        else
            tabControlRight.SelectedTab = page;

        EvictOverflowDockedEditors(tabControlRight, MaxDockedEditors);
    }

    internal static void EvictOverflowDockedEditors(TabControl tabControl, int maxDockedEditors) =>
        DockedEditorHostHelper.EvictOverflowDockedEditors(tabControl, maxDockedEditors);

    public void UndockEditor(int index)
    {
        bool formLive = LiveFormGuard.IsLive(this);
        bool tabControlLive = LiveFormGuard.IsLive(tabControlRight);
        if (!DockLayoutHelper.CanBeginUndock(formLive, tabControlLive))
            return;

        if (!TryGetDockedEditor(tabControlRight, index, out TabPage page, out InternalEditor editor))
            return;

        DockLayoutHelper.TryUndockEditor(
            formLive: formLive,
            tabControlLive: tabControlLive,
            collapseEnabled: collapse,
            detachFromTab: () =>
            {
                page.Controls.Remove(editor);
                tabControlRight.TabPages.RemoveAt(index);
            },
            showFloatingEditor: () =>
            {
                editor.FormBorderStyle = FormBorderStyle.Sizable;
                editor.Dock = DockStyle.None;
                editor.IsDocked = false;
                editor.Location = DockLayoutHelper.ComputeUndockedWindowLocation(Cursor.Position, editor.Width);
                editor.TopLevel = true;
                editor.Visible = false;

                IWin32Window owner = ModalOwnerResolver.Resolve(this);
                if (owner != null)
                    editor.Show(owner);
                else
                    editor.Show();
            },
            restoreToTab: () => RestoreUndockedEditorToTab(page, editor, index),
            disposeTabPage: () =>
            {
                if (page != null && !page.IsDisposed)
                    page.Dispose();
            },
            collapseDockPanelIfEmpty: CloseDockPanelIfEmpty,
            isFormLiveAfterShow: () => LiveFormGuard.IsLive(this),
            isEditorHandleReadyAfterShow: () => LiveFormGuard.IsHandleReady(editor),
            beginNativeWindowDrag: () =>
            {
                ReleaseCapture();
                SendMessage(editor.Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            });
    }

    private void RestoreUndockedEditorToTab(TabPage page, InternalEditor editor, int index)
    {
        bool canRehostInTabControl =
            LiveFormGuard.IsLive(this) &&
            LiveFormGuard.IsLive(tabControlRight) &&
            LiveFormGuard.IsLive(page) &&
            LiveFormGuard.IsLive(editor);

        if (!canRehostInTabControl)
        {
            if (page != null && !page.IsDisposed &&
                (tabControlRight == null || tabControlRight.IsDisposed || !tabControlRight.TabPages.Contains(page)))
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

        if (!tabControlRight.TabPages.Contains(page))
        {
            int insertIndex = Math.Clamp(index, 0, tabControlRight.TabPages.Count);
            tabControlRight.TabPages.Insert(insertIndex, page);
        }

        tabControlRight.SelectedTab = page;
    }

    public void CloseTab(InternalEditor editor)
    {
        if (editor == null || tabControlRight == null || tabControlRight.IsDisposed)
            return;

        foreach (TabPage page in tabControlRight.TabPages)
        {
            if (page.Controls.Contains(editor))
            {
                page.Controls.Remove(editor);
                tabControlRight.TabPages.Remove(page);
                page.Dispose();
                if (collapse)
                    CloseDockPanelIfEmpty();
                return;
            }
        }
    }

    public void SelectDockedTab(InternalEditor editor)
    {
        if (editor == null || tabControlRight == null || tabControlRight.IsDisposed)
            return;

        foreach (TabPage page in tabControlRight.TabPages)
        {
            if (page.Controls.Contains(editor))
            {
                if (IsDockedBatchUpdating)
                    pendingBatchSelectedTab = page;
                else
                    tabControlRight.SelectedTab = page;
                return;
            }
        }
    }

    bool collapse = true;

    private void ClearDockedAssetEditorsCore(Func<InternalEditor, bool> shouldKeep)
    {
        if (tabControlRight == null || tabControlRight.IsDisposed)
            return;

        bool previousCollapse = collapse;
        collapse = false;
        try
        {
            DockedEditorHostHelper.CloseTabsMatching(tabControlRight, shouldKeep);
        }
        finally
        {
            collapse = previousCollapse;
        }
    }

    public void ClearDockedAssetEditors(System.Collections.Generic.IEnumerable<Asset> except)
    {
        var exceptList = except?.ToList() ?? [];
        ClearDockedAssetEditorsCore(editor =>
        {
            var editorAsset = editor.GetAsset();
            return editorAsset != null && exceptList.Contains(editorAsset);
        });
    }

    public void ClearDockedAssetEditors(System.Collections.Generic.IEnumerable<IndustrialPark.Archives.AssetHost> except)
    {
        var exceptList = except?.ToList() ?? [];
        ClearDockedAssetEditorsCore(editor =>
        {
            var editorHost = editor.GetAssetHost();
            return exceptList.Any(h =>
                h != null && (
                    ReferenceEquals(h, editorHost) ||
                    (h.LegacyAsset != null && ReferenceEquals(h.LegacyAsset, editor.GetAsset())) ||
                    (h.EvilHopAsset != null && ReferenceEquals(h.EvilHopAsset, editorHost?.EvilHopAsset))));
        });
    }

    public void CloseDockPanelIfEmpty()
    {
        bool formLive = LiveFormGuard.IsLive(this);
        bool tabControlLive = LiveFormGuard.IsLive(tabControlRight);
        bool splitContainerLive = LiveFormGuard.IsLive(splitContainer2);
        if (!formLive || !tabControlLive || !splitContainerLive)
            return;

        int count = dockedEditorsCount;
        if (!DockLayoutHelper.CanCollapseEmptyDockPanel(formLive, tabControlLive, splitContainerLive, count))
            return;

        if (DockLayoutHelper.TryCaptureEmptyDockPanelBounds(
            formLive,
            LiveFormGuard.IsHandleReady(tabControlRight),
            splitContainerLive,
            count,
            () => tabControlRight.RectangleToScreen(tabControlRight.ClientRectangle),
            out Rectangle capturedZone))
        {
            imaginaryDockingZone = capturedZone;
        }

        splitContainer2.Panel2Collapsed = true;
    }

    public void editor_FormDropped(object sender, EventArgs e)
    {
        InternalEditor editor = sender as InternalEditor;
        if (editor == null)
            return;

        if (this.IsPointerInDockingZone())
        {
            ReleaseCapture();
            DockAssetEditor(editor);
        }
    }

    public bool IsPointerInDockingZone()
    {
        bool formHandleReady = LiveFormGuard.IsHandleReady(this);
        bool tabControlHandleReady = LiveFormGuard.IsHandleReady(tabControlRight);
        if (!DockLayoutHelper.CanQueryDockingZone(formHandleReady, tabControlHandleReady))
            return false;

        return DockLayoutHelper.TryEvaluatePointerInDockingZone(
            formHandleReady,
            tabControlHandleReady,
            dockedEditorsCount > 0,
            () => Cursor.Position,
            () => tabControlRight.RectangleToScreen(tabControlRight.ClientRectangle),
            imaginaryDockingZone);
    }

    public void DockAssetList(ArchiveEditor archiveEditor = null)
    {
        Panel panelLeft = PanelLeft;
        if (!DockLayoutHelper.CanMutateAssetListDock(
            LiveFormGuard.IsLive(this),
            LiveFormGuard.IsLive(splitContainer1),
            LiveFormGuard.IsLive(panelLeft)))
        {
            return;
        }

        if (Program.ArchiveManager != null)
        {
            foreach (var ae in ArchiveEditors.Where(ae => ae != null && ae.AssetListDocked).ToList())
                ae.MoveAssetListBack(panelLeft);
        }

        archiveEditor ??= Program.ArchiveManager?.GetTargetArchiveEditor();
        if (!LiveFormGuard.IsLive(archiveEditor))
            return;

        panelLeft = PanelLeft;
        if (!DockLayoutHelper.CanMutateAssetListDock(
            LiveFormGuard.IsLive(this),
            LiveFormGuard.IsLive(splitContainer1),
            LiveFormGuard.IsLive(panelLeft)))
        {
            return;
        }

        archiveEditor.MoveAssetListToControl(panelLeft);

        if (!LiveFormGuard.IsLive(this) || !LiveFormGuard.IsLive(splitContainer1))
            return;

        if (splitContainer1.Panel1Collapsed)
            splitContainer1.Panel1Collapsed = false;

        if (!leftOpenFirst)
        {
            leftOpenFirst = true;
            if (dockLeftSizeInit > 0)
                TrySetClampedSplitterDistance(splitContainer1, dockLeftSizeInit);
        }
    }

    public void UndockAssetList()
    {
        Panel panelLeft = PanelLeft;
        if (!DockLayoutHelper.CanMutateAssetListDock(
            LiveFormGuard.IsLive(this),
            LiveFormGuard.IsLive(splitContainer1),
            LiveFormGuard.IsLive(panelLeft)))
        {
            return;
        }

        if (Program.ArchiveManager != null)
        {
            foreach (var ae in ArchiveEditors.Where(ae => ae != null && ae.AssetListDocked).ToList())
                ae.MoveAssetListBack(panelLeft);
        }

        if (LiveFormGuard.IsLive(this) && LiveFormGuard.IsLive(splitContainer1) && !splitContainer1.Panel1Collapsed)
            splitContainer1.Panel1Collapsed = true;
    }

    public void RefreshAssetListDock()
    {
        if (!DockLayoutHelper.CanMutateAssetListDock(
            LiveFormGuard.IsLive(this),
            LiveFormGuard.IsLive(splitContainer1),
            LiveFormGuard.IsLive(PanelLeft)))
        {
            return;
        }

        if (AutoDockArchiveEditors && ShowToolbar)
            DockAssetList();
        else
            UndockAssetList();
    }
}
