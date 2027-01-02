using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using System.Drawing;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class DockLayoutHelperTests
{
    [Theory]
    [InlineData(50, 800, 4, 100, 100, 100)]
    [InlineData(750, 800, 4, 100, 100, 696)]
    [InlineData(300, 800, 4, 100, 100, 300)]
    [InlineData(10, 50, 4, 30, 30, null)]
    [InlineData(-5, 200, 4, -10, -20, 0)]
    public void TryClampSplitterDistance_ClampsOrReturnsNullWhenRangeIsImpossible(
        int desired,
        int totalSize,
        int splitterWidth,
        int panel1Min,
        int panel2Min,
        int? expected)
    {
        Assert.Equal(
            expected,
            DockLayoutHelper.TryClampSplitterDistance(desired, totalSize, splitterWidth, panel1Min, panel2Min));
    }

    [Fact]
    public void ComputeImaginaryDockingZone_CapsWidthAtMaxAndAlignsToRightEdge()
    {
        var wideZone = DockLayoutHelper.ComputeImaginaryDockingZone(new Rectangle(100, 50, 1000, 600));
        Assert.Equal(new Rectangle(740, 50, 360, 600), wideZone);

        var narrowZone = DockLayoutHelper.ComputeImaginaryDockingZone(new Rectangle(10, 20, 200, 400));
        Assert.Equal(new Rectangle(10, 20, 200, 400), narrowZone);
    }

    [Fact]
    public void IsPointInDockingZone_UsesDockedBoundsWhenNonEmptyAndImaginaryZoneWhenEmpty()
    {
        var docked = new Rectangle(500, 0, 300, 500);
        var imaginary = new Rectangle(600, 0, 200, 500);

        Assert.True(DockLayoutHelper.IsPointInDockingZone(new Point(550, 100), hasDockedEditors: true, docked, imaginary));
        Assert.False(DockLayoutHelper.IsPointInDockingZone(new Point(550, 100), hasDockedEditors: false, docked, imaginary));
        Assert.True(DockLayoutHelper.IsPointInDockingZone(new Point(650, 100), hasDockedEditors: false, docked, imaginary));
    }

    [Fact]
    public void ComputeUndockedWindowLocation_CentersHorizontallyAndOffsetsVertically()
    {
        Assert.Equal(new Point(250, 185), DockLayoutHelper.ComputeUndockedWindowLocation(new Point(400, 200), editorWidth: 300));
    }

    [Fact]
    public void TabDragState_TransitionsAcrossBeginMoveReleaseAndUndock()
    {
        var bounds = new Rectangle(100, 100, 200, 300);
        var start = new Point(12, 14);

        var idle = DockLayoutHelper.ResetTabDrag();
        Assert.False(DockLayoutHelper.EvaluateTabDragMove(idle, true, new Point(0, 0), out var afterIdle, out _));
        Assert.False(afterIdle.IsDragging);

        var dragging = DockLayoutHelper.BeginTabDrag(start, bounds);
        Assert.True(dragging.IsDragging);

        // Moving inside bounds keeps dragging active.
        Assert.False(DockLayoutHelper.EvaluateTabDragMove(dragging, true, new Point(150, 150), out var insideState, out _));
        Assert.Equal(dragging, insideState);

        // Releasing left mouse button cancels drag without undocking.
        Assert.False(DockLayoutHelper.EvaluateTabDragMove(dragging, false, new Point(0, 0), out var releasedState, out _));
        Assert.Equal(DockLayoutHelper.TabDragState.Empty, releasedState);

        // Dragging outside bounds with left button down triggers undock and resets drag state.
        Assert.True(DockLayoutHelper.EvaluateTabDragMove(dragging, true, new Point(50, 150), out var undockedState, out var undockPoint));
        Assert.Equal(DockLayoutHelper.TabDragState.Empty, undockedState);
        Assert.Equal(start, undockPoint);
    }

    [Fact]
    public void ToolbarAssetTypeChooserController_ComputePopupSize_HandlesClampingAndEmptyList()
    {
        Size emptySize = ToolbarAssetTypeChooserController.ComputePopupSize(
            maxTextWidth: 90,
            itemCount: 0,
            itemHeight: 16,
            checkWidth: 14,
            scrollBarWidth: 17,
            maxHeight: 400);
        Assert.Equal(new Size(90 + 14 + 17 + 12, 16), emptySize);

        Size tallSize = ToolbarAssetTypeChooserController.ComputePopupSize(
            maxTextWidth: 120,
            itemCount: 50,
            itemHeight: 16,
            checkWidth: 14,
            scrollBarWidth: 17,
            maxHeight: 400);
        Assert.Equal(new Size(120 + 14 + 17 + 12, 400), tallSize);
    }

    [Fact]
    public void TryEvaluatePointerInDockingZone_ReturnsFalseWithoutReadingBoundsWhenNotHandleReady()
    {
        var imaginary = new Rectangle(600, 0, 200, 500);
        var docked = new Rectangle(500, 0, 300, 500);
        bool cursorRead = false;
        bool boundsRead = false;

        // Form not handle-ready skips cursor and RectangleToScreen reads.
        Assert.False(DockLayoutHelper.TryEvaluatePointerInDockingZone(
            formHandleReady: false,
            tabControlHandleReady: true,
            hasDockedEditors: true,
            getCursorPosition: () => { cursorRead = true; return new Point(550, 100); },
            getDockedTabScreenBounds: () => { boundsRead = true; return docked; },
            imaginary));
        Assert.False(cursorRead);
        Assert.False(boundsRead);

        // tabControlRight not handle-ready skips cursor and RectangleToScreen reads.
        Assert.False(DockLayoutHelper.TryEvaluatePointerInDockingZone(
            formHandleReady: true,
            tabControlHandleReady: false,
            hasDockedEditors: true,
            getCursorPosition: () => { cursorRead = true; return new Point(550, 100); },
            getDockedTabScreenBounds: () => { boundsRead = true; return docked; },
            imaginary));
        Assert.False(cursorRead);
        Assert.False(boundsRead);

        // Both handle-ready evaluates docked bounds when non-empty and imaginary zone when empty.
        Assert.True(DockLayoutHelper.TryEvaluatePointerInDockingZone(
            formHandleReady: true,
            tabControlHandleReady: true,
            hasDockedEditors: true,
            getCursorPosition: () => { cursorRead = true; return new Point(550, 100); },
            getDockedTabScreenBounds: () => { boundsRead = true; return docked; },
            imaginary));
        Assert.True(cursorRead);
        Assert.True(boundsRead);

        boundsRead = false;
        Assert.True(DockLayoutHelper.TryEvaluatePointerInDockingZone(
            formHandleReady: true,
            tabControlHandleReady: true,
            hasDockedEditors: false,
            getCursorPosition: () => new Point(650, 100),
            getDockedTabScreenBounds: () => { boundsRead = true; return docked; },
            imaginary));
        Assert.False(boundsRead);
    }

    [Theory]
    [InlineData(false, true, true, 0, false)]
    [InlineData(true, false, true, 0, false)]
    [InlineData(true, true, false, 0, false)]
    [InlineData(true, true, true, 1, false)]
    [InlineData(true, true, true, 0, true)]
    public void CanCollapseEmptyDockPanel_RequiresLiveControlsAndZeroDockedEditors(
        bool formLive,
        bool tabControlLive,
        bool splitContainerLive,
        int dockedEditorsCount,
        bool expected)
    {
        Assert.Equal(
            expected,
            DockLayoutHelper.CanCollapseEmptyDockPanel(formLive, tabControlLive, splitContainerLive, dockedEditorsCount));
    }

    [Fact]
    public void TryCaptureEmptyDockPanelBounds_RequiresLiveFormAndSplitContainerHandleReadyTabControlAndZeroDockedEditors()
    {
        var expectedBounds = new Rectangle(400, 50, 320, 600);
        bool boundsRead = false;

        Assert.False(DockLayoutHelper.TryCaptureEmptyDockPanelBounds(
            formLive: false,
            tabControlHandleReady: true,
            splitContainerLive: true,
            dockedEditorsCount: 0,
            () => { boundsRead = true; return expectedBounds; },
            out _));
        Assert.False(DockLayoutHelper.TryCaptureEmptyDockPanelBounds(
            formLive: true,
            tabControlHandleReady: false,
            splitContainerLive: true,
            dockedEditorsCount: 0,
            () => { boundsRead = true; return expectedBounds; },
            out _));
        Assert.False(DockLayoutHelper.TryCaptureEmptyDockPanelBounds(
            formLive: true,
            tabControlHandleReady: true,
            splitContainerLive: false,
            dockedEditorsCount: 0,
            () => { boundsRead = true; return expectedBounds; },
            out _));
        Assert.False(DockLayoutHelper.TryCaptureEmptyDockPanelBounds(
            formLive: true,
            tabControlHandleReady: true,
            splitContainerLive: true,
            dockedEditorsCount: 1,
            () => { boundsRead = true; return expectedBounds; },
            out _));
        Assert.False(boundsRead);

        Assert.True(DockLayoutHelper.TryCaptureEmptyDockPanelBounds(
            formLive: true,
            tabControlHandleReady: true,
            splitContainerLive: true,
            dockedEditorsCount: 0,
            () => { boundsRead = true; return expectedBounds; },
            out Rectangle captured));
        Assert.True(boundsRead);
        Assert.Equal(expectedBounds, captured);
    }

    [Fact]
    public void InternalEditor_ProcessDockingWindowMessage_SkipsDockingAndClearsStateWhenMainFormNotLive()
    {
        bool isInDockingZone = false;
        bool queried = false;
        bool dropped = false;

        // Disposing/disposed MainForm skips WM_MOVING docking query and clears stale state.
        isInDockingZone = true;
        Assert.False(InternalEditorDockingHelper.ProcessDockingWindowMessage(
            InternalEditorDockingHelper.WM_MOVING,
            isDocked: false,
            isMainFormLive: false,
            ref isInDockingZone,
            queryPointerInDockingZone: () => { queried = true; return true; },
            onFormDropped: () => dropped = true));
        Assert.False(isInDockingZone);
        Assert.False(queried);
        Assert.False(dropped);

        // Live MainForm tracks WM_MOVING inside docking zone.
        Assert.True(InternalEditorDockingHelper.ProcessDockingWindowMessage(
            InternalEditorDockingHelper.WM_MOVING,
            isDocked: false,
            isMainFormLive: true,
            ref isInDockingZone,
            queryPointerInDockingZone: () => { queried = true; return true; },
            onFormDropped: () => dropped = true));
        Assert.True(isInDockingZone);
        Assert.True(queried);
        Assert.False(dropped);

        // If MainForm begins disposing before WM_EXITSIZEMOVE, FormDropped is not raised and state resets.
        Assert.False(InternalEditorDockingHelper.ProcessDockingWindowMessage(
            InternalEditorDockingHelper.WM_EXITSIZEMOVE,
            isDocked: false,
            isMainFormLive: false,
            ref isInDockingZone,
            queryPointerInDockingZone: () => true,
            onFormDropped: () => dropped = true));
        Assert.False(isInDockingZone);
        Assert.False(dropped);

        // Live MainForm completes drag-and-drop on WM_EXITSIZEMOVE.
        isInDockingZone = true;
        Assert.True(InternalEditorDockingHelper.ProcessDockingWindowMessage(
            InternalEditorDockingHelper.WM_EXITSIZEMOVE,
            isDocked: false,
            isMainFormLive: true,
            ref isInDockingZone,
            queryPointerInDockingZone: () => true,
            onFormDropped: () => dropped = true));
        Assert.False(isInDockingZone);
        Assert.True(dropped);

        // Already-docked editor ignores WM_MOVING and clears state.
        queried = false;
        isInDockingZone = true;
        Assert.False(InternalEditorDockingHelper.ProcessDockingWindowMessage(
            InternalEditorDockingHelper.WM_MOVING,
            isDocked: true,
            isMainFormLive: true,
            ref isInDockingZone,
            queryPointerInDockingZone: () => { queried = true; return true; },
            onFormDropped: () => { }));
        Assert.False(isInDockingZone);
        Assert.False(queried);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void CanBeginUndock_RequiresLiveFormAndTabControl(bool formLive, bool tabControlLive, bool expected)
    {
        Assert.Equal(expected, DockLayoutHelper.CanBeginUndock(formLive, tabControlLive));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void CanBeginUndockedWindowDrag_RequiresLiveFormAndReadyEditorHandle(
        bool formLive,
        bool editorHandleReady,
        bool expected)
    {
        Assert.Equal(expected, DockLayoutHelper.CanBeginUndockedWindowDrag(formLive, editorHandleReady));
    }

    [Theory]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, true)]
    public void CanMutateAssetListDock_RequiresLiveFormSplitContainerAndPanelLeft(
        bool formLive,
        bool splitContainerLive,
        bool panelLeftLive,
        bool expected)
    {
        Assert.Equal(
            expected,
            DockLayoutHelper.CanMutateAssetListDock(formLive, splitContainerLive, panelLeftLive));
    }

    [Fact]
    public void TryUndockEditor_CollapsesEmptyDockPanelBeforeNativeDragAndDisposesPageAfterShow()
    {
        var steps = new System.Collections.Generic.List<string>();

        bool result = DockLayoutHelper.TryUndockEditor(
            formLive: true,
            tabControlLive: true,
            collapseEnabled: true,
            detachFromTab: () => steps.Add("detach"),
            showFloatingEditor: () => steps.Add("show"),
            restoreToTab: () => steps.Add("restore"),
            disposeTabPage: () => steps.Add("disposePage"),
            collapseDockPanelIfEmpty: () => steps.Add("collapse"),
            isFormLiveAfterShow: () => true,
            isEditorHandleReadyAfterShow: () => true,
            beginNativeWindowDrag: () => steps.Add("drag"));

        Assert.True(result);
        Assert.Equal(["detach", "show", "disposePage", "collapse", "drag"], steps);
    }

    [Fact]
    public void TryUndockEditor_RestoresTabAndSkipsDisposeCollapseAndDragWhenShowThrows()
    {
        var steps = new System.Collections.Generic.List<string>();

        bool result = DockLayoutHelper.TryUndockEditor(
            formLive: true,
            tabControlLive: true,
            collapseEnabled: true,
            detachFromTab: () => steps.Add("detach"),
            showFloatingEditor: () =>
            {
                steps.Add("show");
                throw new System.InvalidOperationException("Simulated Show failure");
            },
            restoreToTab: () => steps.Add("restore"),
            disposeTabPage: () => steps.Add("disposePage"),
            collapseDockPanelIfEmpty: () => steps.Add("collapse"),
            isFormLiveAfterShow: () => true,
            isEditorHandleReadyAfterShow: () => true,
            beginNativeWindowDrag: () => steps.Add("drag"));

        Assert.False(result);
        Assert.Equal(["detach", "show", "restore"], steps);
    }

    [Fact]
    public void TryUndockEditor_NoOpsWhenFormOrTabControlNotLive_AndSkipsNativeDragWhenHandleNotReady()
    {
        var steps = new System.Collections.Generic.List<string>();

        Assert.False(DockLayoutHelper.TryUndockEditor(
            formLive: false,
            tabControlLive: true,
            collapseEnabled: true,
            detachFromTab: () => steps.Add("detach"),
            showFloatingEditor: () => steps.Add("show"),
            restoreToTab: () => steps.Add("restore"),
            disposeTabPage: () => steps.Add("disposePage"),
            collapseDockPanelIfEmpty: () => steps.Add("collapse"),
            isFormLiveAfterShow: () => true,
            isEditorHandleReadyAfterShow: () => true,
            beginNativeWindowDrag: () => steps.Add("drag")));
        Assert.Empty(steps);

        Assert.False(DockLayoutHelper.TryUndockEditor(
            formLive: true,
            tabControlLive: false,
            collapseEnabled: true,
            detachFromTab: () => steps.Add("detach"),
            showFloatingEditor: () => steps.Add("show"),
            restoreToTab: () => steps.Add("restore"),
            disposeTabPage: () => steps.Add("disposePage"),
            collapseDockPanelIfEmpty: () => steps.Add("collapse"),
            isFormLiveAfterShow: () => true,
            isEditorHandleReadyAfterShow: () => true,
            beginNativeWindowDrag: () => steps.Add("drag")));
        Assert.Empty(steps);

        // Editor handle not ready after Show skips native drag, while still disposing page and collapsing panel.
        Assert.True(DockLayoutHelper.TryUndockEditor(
            formLive: true,
            tabControlLive: true,
            collapseEnabled: true,
            detachFromTab: () => steps.Add("detach"),
            showFloatingEditor: () => steps.Add("show"),
            restoreToTab: () => steps.Add("restore"),
            disposeTabPage: () => steps.Add("disposePage"),
            collapseDockPanelIfEmpty: () => steps.Add("collapse"),
            isFormLiveAfterShow: () => true,
            isEditorHandleReadyAfterShow: () => false,
            beginNativeWindowDrag: () => steps.Add("drag")));
        Assert.Equal(["detach", "show", "disposePage", "collapse"], steps);

        // Form disposing after Show skips native drag; collapseEnabled: false skips collapse.
        steps.Clear();
        Assert.True(DockLayoutHelper.TryUndockEditor(
            formLive: true,
            tabControlLive: true,
            collapseEnabled: false,
            detachFromTab: () => steps.Add("detach"),
            showFloatingEditor: () => steps.Add("show"),
            restoreToTab: () => steps.Add("restore"),
            disposeTabPage: () => steps.Add("disposePage"),
            collapseDockPanelIfEmpty: () => steps.Add("collapse"),
            isFormLiveAfterShow: () => false,
            isEditorHandleReadyAfterShow: () => true,
            beginNativeWindowDrag: () => steps.Add("drag")));
        Assert.Equal(["detach", "show", "disposePage"], steps);
    }
}
