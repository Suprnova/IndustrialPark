using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.AssetEditors;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// Owns mutable docking state and coordinates splitter persistence, tab drag/undock,
/// right-hand docked editor tabs, batch updates, and left-hand archive asset-list docking.
/// </summary>
internal sealed class MainWindowDockingCoordinator
{
    private readonly IMainWindowDockHost _host;
    private readonly INativeWindowDragService _nativeWindowDragService;

    private Point _dragStartPoint;
    private bool _isDraggingTab;
    private Rectangle _initialDragRectangle;
    private Rectangle _imaginaryDockingZone;

    private int _dockLeftSizeInit;
    private int _dockRightSizeInit;
    private int _dockLeftSizeSave;
    private int _dockRightSizeSave;
    private bool _leftOpenFirst;
    private bool _rightOpenFirst;

    private int _dockedBatchUpdateDepth;
    private object _pendingBatchSelectedTab;
    private bool _collapse = true;

    public MainWindowDockingCoordinator(
        IMainWindowDockHost host,
        INativeWindowDragService nativeWindowDragService)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _nativeWindowDragService = nativeWindowDragService ?? throw new ArgumentNullException(nameof(nativeWindowDragService));
    }

    public bool AutoDockArchiveEditors { get; set; }

    public int DockLeftSizeInit => _dockLeftSizeInit;
    public int DockRightSizeInit => _dockRightSizeInit;
    public int DockLeftSizeSave => _dockLeftSizeSave;
    public int DockRightSizeSave => _dockRightSizeSave;

    public bool IsDraggingTab => _isDraggingTab;
    public Point DragStartPoint => _dragStartPoint;
    public Rectangle InitialDragRectangle => _initialDragRectangle;
    public Rectangle ImaginaryDockingZone => _imaginaryDockingZone;

    public bool IsDockedBatchUpdating => _dockedBatchUpdateDepth > 0;
    public bool CollapseOnEmpty => _collapse;

    public void UpdateInitialDockingArea()
    {
        if (!_host.IsFormHandleReady || !_host.IsRightSplitContainerHandleReady)
            return;

        Rectangle bounds = _host.GetRightSplitContainerScreenBounds();
        _imaginaryDockingZone = DockLayoutHelper.ComputeImaginaryDockingZone(bounds);
    }

    public void SetDockLeftSizeInit(int size)
    {
        int clamped = Math.Max(0, size);
        _dockLeftSizeInit = clamped;
        _dockLeftSizeSave = clamped;
    }

    public void SetDockRightSizeInit(int size)
    {
        int clamped = Math.Max(0, size);
        _dockRightSizeInit = clamped;
        _dockRightSizeSave = clamped;
    }

    public void SaveDockPanelDistances()
    {
        if (_host.IsLeftSplitContainerReadyForSave && _host.LeftSplitterDistance > 0)
            _dockLeftSizeSave = _host.LeftSplitterDistance;

        if (_host.IsRightSplitContainerReadyForSave && _host.RightPanelWidth > 0)
            _dockRightSizeSave = _host.RightPanelWidth;
    }

    private void ApplyTabDragState(DockLayoutHelper.TabDragState state)
    {
        _isDraggingTab = state.IsDragging;
        _dragStartPoint = state.StartPoint;
        _initialDragRectangle = state.InitialBounds;
    }

    public void ResetTabDragState() => ApplyTabDragState(DockLayoutHelper.ResetTabDrag());

    public void HandleTabMouseClick(MouseButtons button, Point location)
    {
        if (button != MouseButtons.Middle || !_host.IsTabControlLive)
            return;

        if (_host.TryFindTabIndexAt(location, out int index))
            _host.CloseDockedEditorAt(index);
    }

    public void HandleTabMouseDown(MouseButtons button, Point location)
    {
        if (button == MouseButtons.Left && _host.IsTabControlLive)
        {
            ApplyTabDragState(DockLayoutHelper.BeginTabDrag(
                location,
                _host.GetTabControlScreenBounds()));
        }
    }

    public void HandleTabMouseUp() => ResetTabDragState();

    public void HandleTabMouseCaptureChanged() => ResetTabDragState();

    public void HandleTabMouseMove(MouseButtons button)
    {
        var currentState = new DockLayoutHelper.TabDragState(_isDraggingTab, _dragStartPoint, _initialDragRectangle);
        bool leftPressed = button == MouseButtons.Left && _host.IsTabControlLive;

        bool shouldUndock = DockLayoutHelper.EvaluateTabDragMove(
            currentState,
            leftPressed,
            _host.CursorPosition,
            out DockLayoutHelper.TabDragState nextState,
            out Point startPoint);

        ApplyTabDragState(nextState);
        if (!shouldUndock)
            return;

        if (_host.TryFindTabIndexAt(startPoint, out int index))
            UndockEditor(index);
    }

    public void BeginDockedBatchUpdate()
    {
        if (_dockedBatchUpdateDepth == 0 && _host.IsTabControlLive)
            _host.SuspendTabControlLayout();
        _dockedBatchUpdateDepth++;
    }

    public void EndDockedBatchUpdate(bool performLayout = true)
    {
        if (_dockedBatchUpdateDepth == 0)
            return;

        _dockedBatchUpdateDepth--;
        if (_dockedBatchUpdateDepth == 0)
        {
            object selectedTab = _pendingBatchSelectedTab;
            _pendingBatchSelectedTab = null;
            if (_host.IsTabControlLive)
            {
                if (selectedTab != null)
                    _host.TrySelectTabToken(selectedTab);
                _host.ResumeTabControlLayout(performLayout);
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

    internal void SelectOrDeferTab(object tabToken)
    {
        if (tabToken == null)
            return;

        if (IsDockedBatchUpdating)
            _pendingBatchSelectedTab = tabToken;
        else
            _host.TrySelectTabToken(tabToken);
    }

    public void DockAssetEditor(InternalEditor editor, int maxDockedEditors = MainForm.MaxDockedEditors)
    {
        if (editor == null || !_host.CanDockEditor(editor) || !_host.IsTabControlLive)
            return;

        if (_host.TryFindTabTokenForEditor(editor, out object existingTabToken))
        {
            _host.ActivateAlreadyDockedEditor(editor);
            if (_host.IsRightSplitContainerLive && _host.IsRightDockPanelCollapsed)
                _host.SetRightDockPanelCollapsed(false);
            SelectOrDeferTab(existingTabToken);
            return;
        }

        if (_host.DockedEditorsCount == 0 && _host.IsRightSplitContainerLive)
            _host.SetRightDockPanelCollapsed(false);

        if (!_rightOpenFirst)
        {
            _rightOpenFirst = true;
            if (_dockRightSizeInit > 0 && _host.IsRightSplitContainerLive)
                _host.TryApplyRightDockWidth(_dockRightSizeInit);
        }

        object newTabToken = _host.AttachEditorToNewTab(editor);
        SelectOrDeferTab(newTabToken);

        _host.EvictOverflowDockedEditors(maxDockedEditors);
    }

    public void UndockEditor(int index)
    {
        bool formLive = _host.IsFormLive;
        bool tabControlLive = _host.IsTabControlLive;
        if (!DockLayoutHelper.CanBeginUndock(formLive, tabControlLive))
            return;

        if (!_host.TryGetDockedEditorAt(index, out object tabToken, out object editorToken))
            return;

        DockLayoutHelper.TryUndockEditor(
            formLive: formLive,
            tabControlLive: tabControlLive,
            collapseEnabled: _collapse,
            detachFromTab: () => _host.DetachEditorFromTab(index, tabToken, editorToken),
            showFloatingEditor: () => _host.ShowFloatingEditor(
                editorToken,
                DockLayoutHelper.ComputeUndockedWindowLocation(
                    _host.CursorPosition,
                    _host.GetEditorWidth(editorToken))),
            restoreToTab: () => _host.RestoreUndockedEditorToTab(tabToken, editorToken, index),
            disposeTabPage: () => _host.DisposeTabToken(tabToken),
            collapseDockPanelIfEmpty: CloseDockPanelIfEmpty,
            isFormLiveAfterShow: () => _host.IsFormLive,
            isEditorHandleReadyAfterShow: () => _host.IsEditorHandleReady(editorToken),
            beginNativeWindowDrag: () => _nativeWindowDragService.BeginTitleBarDrag(_host.GetEditorHandle(editorToken)));
    }

    public void CloseTab(InternalEditor editor)
    {
        if (editor == null || !_host.IsTabControlLive)
            return;

        if (_host.TryRemoveAndDisposeTabForEditor(editor) && _collapse)
            CloseDockPanelIfEmpty();
    }

    public void SelectDockedTab(InternalEditor editor)
    {
        if (editor == null || !_host.IsTabControlLive)
            return;

        if (_host.TryFindTabTokenForEditor(editor, out object tabToken))
            SelectOrDeferTab(tabToken);
    }

    internal void ClearDockedAssetEditorsCore(Func<InternalEditor, bool> shouldKeep)
    {
        if (!_host.IsTabControlLive)
            return;

        bool previousCollapse = _collapse;
        _collapse = false;
        try
        {
            _host.CloseDockedEditorsMatching(shouldKeep);
        }
        finally
        {
            _collapse = previousCollapse;
        }
    }

    public void ClearDockedAssetEditors(IEnumerable<Asset> except)
    {
        var exceptList = except?.ToList() ?? [];
        ClearDockedAssetEditorsCore(editor =>
        {
            var editorAsset = editor.GetAsset();
            return editorAsset != null && exceptList.Contains(editorAsset);
        });
    }

    public void ClearDockedAssetEditors(IEnumerable<AssetHost> except)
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
        bool formLive = _host.IsFormLive;
        bool tabControlLive = _host.IsTabControlLive;
        bool splitContainerLive = _host.IsRightSplitContainerLive;
        if (!formLive || !tabControlLive || !splitContainerLive)
            return;

        int count = _host.DockedEditorsCount;
        if (!DockLayoutHelper.CanCollapseEmptyDockPanel(formLive, tabControlLive, splitContainerLive, count))
            return;

        if (DockLayoutHelper.TryCaptureEmptyDockPanelBounds(
            formLive,
            _host.IsTabControlHandleReady,
            splitContainerLive,
            count,
            _host.GetTabControlScreenBounds,
            out Rectangle capturedZone))
        {
            _imaginaryDockingZone = capturedZone;
        }

        _host.SetRightDockPanelCollapsed(true);
    }

    public void HandleEditorFormDropped(object sender)
    {
        if (sender is not InternalEditor editor)
            return;

        if (IsPointerInDockingZone())
        {
            _nativeWindowDragService.ReleaseCapture();
            DockAssetEditor(editor);
        }
    }

    public bool IsPointerInDockingZone()
    {
        bool formHandleReady = _host.IsFormHandleReady;
        bool tabControlHandleReady = _host.IsTabControlHandleReady;
        if (!DockLayoutHelper.CanQueryDockingZone(formHandleReady, tabControlHandleReady))
            return false;

        return DockLayoutHelper.TryEvaluatePointerInDockingZone(
            formHandleReady,
            tabControlHandleReady,
            _host.DockedEditorsCount > 0,
            () => _host.CursorPosition,
            _host.GetTabControlScreenBounds,
            _imaginaryDockingZone);
    }

    public void DockAssetList(ArchiveEditor archiveEditor = null)
    {
        if (!DockLayoutHelper.CanMutateAssetListDock(
            _host.IsFormLive,
            _host.IsLeftSplitContainerLive,
            _host.IsLeftPanelLive))
        {
            return;
        }

        _host.UndockAllDockedArchiveEditors();

        if (!_host.TryDockTargetArchiveEditor(archiveEditor))
            return;

        if (!_host.IsFormLive || !_host.IsLeftSplitContainerLive)
            return;

        if (_host.IsLeftDockPanelCollapsed)
            _host.SetLeftDockPanelCollapsed(false);

        if (!_leftOpenFirst)
        {
            _leftOpenFirst = true;
            if (_dockLeftSizeInit > 0)
                _host.TryApplyLeftDockWidth(_dockLeftSizeInit);
        }
    }

    public void UndockAssetList()
    {
        if (!DockLayoutHelper.CanMutateAssetListDock(
            _host.IsFormLive,
            _host.IsLeftSplitContainerLive,
            _host.IsLeftPanelLive))
        {
            return;
        }

        _host.UndockAllDockedArchiveEditors();

        if (_host.IsFormLive && _host.IsLeftSplitContainerLive && !_host.IsLeftDockPanelCollapsed)
            _host.SetLeftDockPanelCollapsed(true);
    }

    public void RefreshAssetListDock()
    {
        if (!DockLayoutHelper.CanMutateAssetListDock(
            _host.IsFormLive,
            _host.IsLeftSplitContainerLive,
            _host.IsLeftPanelLive))
        {
            return;
        }

        if (AutoDockArchiveEditors && _host.ShowToolbar)
            DockAssetList();
        else
            UndockAssetList();
    }
}
