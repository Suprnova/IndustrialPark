using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace IndustrialPark;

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

    public Panel PanelLeft => splitContainer1.Panel1;
    public bool AutoDockArchiveEditors;

    public void InitAdvancedDocking()
    {
        tabControlRight.Multiline = true;
        tabControlRight.AllowDrop = true;
        tabControlRight.Padding = new Point(15, 4);
        tabControlRight.MouseDown += tabControl1_MouseDown;
        tabControlRight.MouseMove += tabControl1_MouseMove;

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
        if (IsDisposed || !IsHandleCreated || splitContainer2.IsDisposed || !splitContainer2.IsHandleCreated)
            return;
        Rectangle bounds = splitContainer2.RectangleToScreen(splitContainer2.ClientRectangle);
        int width = Math.Min(360, bounds.Width);
        imaginaryDockingZone = new Rectangle(bounds.Right - width, bounds.Top, width, bounds.Height);
    }

    private void SaveDockPanelDistances(object sender, SplitterEventArgs e)
    {
        if (!splitContainer1.Panel1Collapsed && !splitContainer1.Panel2Collapsed)
            dockLeftSizeSave = splitContainer1.SplitterDistance;
        if (!splitContainer2.Panel1Collapsed && !splitContainer2.Panel2Collapsed)
            dockRightSizeSave = splitContainer2.Panel2.Width;
    }

    private void tabControl1_MouseClick(object sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Middle)
        {
            TabControl tc = (TabControl)sender;
            for (int i = 0; i < tc.TabCount; i++)
                if (tc.GetTabRect(i).Contains(e.Location))
                {
                    InternalEditor editor = (InternalEditor)tc.TabPages[i].Controls[0];
                    editor.Close();
                    return;
                }
        }
    }

    private void tabControl1_MouseDown(object sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            dragStartPoint = e.Location;
            isDraggingTab = true;
            initialDragRectangle = tabControlRight.RectangleToScreen(tabControlRight.ClientRectangle);
        }
    }

    private void tabControl1_MouseMove(object sender, MouseEventArgs e)
    {
        if (!isDraggingTab || e.Button != MouseButtons.Left)
            return;

        if (!initialDragRectangle.Contains(Cursor.Position))
        {
            isDraggingTab = false;

            for (int i = 0; i < tabControlRight.TabCount; i++)
            {
                if (tabControlRight.GetTabRect(i).Contains(dragStartPoint))
                {
                    UndockEditor(i);
                    break;
                }
            }
        }
    }

    internal static int? TryClampSplitterDistance(int desired, int totalSize, int splitterWidth, int panel1MinSize, int panel2MinSize)
    {
        int minDistance = Math.Max(0, panel1MinSize);
        int maxDistance = totalSize - splitterWidth - Math.Max(0, panel2MinSize);
        if (maxDistance < minDistance)
            return null;

        return Math.Clamp(desired, minDistance, maxDistance);
    }

    internal static bool TrySetClampedSplitterDistance(SplitContainer container, int desired)
    {
        if (container == null || container.IsDisposed)
            return false;

        int totalSize = container.Orientation == Orientation.Vertical
            ? container.ClientSize.Width
            : container.ClientSize.Height;

        int? clamped = TryClampSplitterDistance(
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

    public void UndockEditor(int index)
    {
        TabPage page = tabControlRight.TabPages[index];
        InternalEditor editor = (InternalEditor)page.Controls[0];

        page.Controls.Remove(editor);
        tabControlRight.TabPages.RemoveAt(index);
        page.Dispose();

        editor.FormBorderStyle = FormBorderStyle.Sizable;
        editor.Dock = DockStyle.None;
        editor.IsDocked = false;
        editor.Location = new Point(Cursor.Position.X - (editor.Width / 2), Cursor.Position.Y - 15);
        editor.TopLevel = true;
        editor.Visible = false;
        editor.Show(this);

        ReleaseCapture();
        SendMessage(editor.Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);

        if (collapse)
            CloseDockPanelIfEmpty();
    }

    public void CloseTab(InternalEditor editor)
    {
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

    public void ClearDockedAssetEditors(System.Collections.Generic.IEnumerable<Asset> except)
    {
        if (tabControlRight == null || tabControlRight.IsDisposed)
            return;

        var exceptList = except?.ToList() ?? [];
        bool previousCollapse = collapse;
        collapse = false;
        try
        {
            foreach (TabPage page in tabControlRight.TabPages.Cast<TabPage>().ToList())
            {
                if (page.Controls.Count == 0 || page.Controls[0] is not InternalEditor editor)
                    continue;
                var editorAsset = editor.GetAsset();
                if (editorAsset == null || !exceptList.Contains(editorAsset))
                    AssetEditorLifecycleHelper.CloseFormProgrammatically(editor);
            }
        }
        finally
        {
            collapse = previousCollapse;
        }
    }

    public void ClearDockedAssetEditors(System.Collections.Generic.IEnumerable<IndustrialPark.Archives.AssetHost> except)
    {
        if (tabControlRight == null || tabControlRight.IsDisposed)
            return;

        var exceptList = except?.ToList() ?? [];
        bool previousCollapse = collapse;
        collapse = false;
        try
        {
            foreach (TabPage page in tabControlRight.TabPages.Cast<TabPage>().ToList())
            {
                if (page.Controls.Count == 0 || page.Controls[0] is not InternalEditor editor)
                    continue;
                var editorHost = editor.GetAssetHost();
                bool keep = exceptList.Any(h =>
                    h != null && (
                        ReferenceEquals(h, editorHost) ||
                        (h.LegacyAsset != null && ReferenceEquals(h.LegacyAsset, editor.GetAsset())) ||
                        (h.EvilHopAsset != null && ReferenceEquals(h.EvilHopAsset, editorHost?.EvilHopAsset))));
                if (!keep)
                    AssetEditorLifecycleHelper.CloseFormProgrammatically(editor);
            }
        }
        finally
        {
            collapse = previousCollapse;
        }
    }

    public void CloseDockPanelIfEmpty()
    {
        if (dockedEditorsCount == 0)
        {
            imaginaryDockingZone = tabControlRight.RectangleToScreen(tabControlRight.ClientRectangle);
            splitContainer2.Panel2Collapsed = true;
        }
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
        Point mousePos = Cursor.Position;

        if (dockedEditorsCount > 0)
        {
            Rectangle currentBounds = tabControlRight.RectangleToScreen(tabControlRight.ClientRectangle);
            return currentBounds.Contains(mousePos);
        }
        else
        {
            return imaginaryDockingZone.Contains(mousePos);
        }
    }

    public void DockAssetList(ArchiveEditor archiveEditor = null)
    {
        foreach (var ae in ArchiveEditors.Where(ae => ae.AssetListDocked))
            ae.MoveAssetListBack(PanelLeft);

        archiveEditor ??= Program.ArchiveManager.GetTargetArchiveEditor();
        if (archiveEditor == null)
            return;

        archiveEditor.MoveAssetListToControl(PanelLeft);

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
        foreach (var ae in ArchiveEditors.Where(ae => ae.AssetListDocked))
            ae.MoveAssetListBack(PanelLeft);

        if (!splitContainer1.Panel1Collapsed)
            splitContainer1.Panel1Collapsed = true;
    }

    public void RefreshAssetListDock()
    {
        if (AutoDockArchiveEditors && ShowToolbar)
            DockAssetList();
        else
            UndockAssetList();
    }
}
