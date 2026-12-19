using IndustrialPark;
using System.Drawing;
using Xunit;

namespace IndustrialParkTest;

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
}
