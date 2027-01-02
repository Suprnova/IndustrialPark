using IndustrialPark;
using System;
using System.Drawing;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.AssetEditors;

public sealed class PropertyGridViewportRangeFinderTests
{
    private sealed class CountingBoundsProvider(Func<int, Rectangle> getBounds, int rowCount) : IPropertyGridRowBoundsProvider
    {
        public int RowCount => rowCount;
        public int QueryCount { get; private set; }

        public Rectangle GetRowBounds(int index)
        {
            QueryCount++;
            return getBounds(index);
        }
    }

    [Fact]
    public void FindVisibleRowRange_TopOfList_FindsExactSliceInLogarithmicQueries()
    {
        const int totalRows = 1000;
        const int rowHeight = 20;
        var provider = new CountingBoundsProvider(
            i => new Rectangle(0, i * rowHeight, 300, rowHeight),
            totalRows);

        var viewport = new Rectangle(0, 0, 300, 200);
        PropertyGridRowRange range = PropertyGridViewportRangeFinder.FindVisibleRowRange(provider, viewport);

        Assert.Equal(0, range.StartIndex);
        Assert.Equal(10, range.EndIndex);
        Assert.Equal(10, range.Count);
        Assert.True(provider.QueryCount <= 30, $"Expected O(log N) queries, got {provider.QueryCount}.");
    }

    [Fact]
    public void FindVisibleRowRange_DeepScrolled_FindsExactSliceInLogarithmicQueries()
    {
        const int totalRows = 2000;
        const int rowHeight = 20;
        const int scrollOffset = 1500 * rowHeight;
        var provider = new CountingBoundsProvider(
            i => new Rectangle(0, i * rowHeight - scrollOffset, 300, rowHeight),
            totalRows);

        var viewport = new Rectangle(0, 0, 300, 250);
        PropertyGridRowRange range = PropertyGridViewportRangeFinder.FindVisibleRowRange(provider, viewport);

        // Rows 1500..1512 have Top in [0..240] and Bottom in [20..260] -> 13 visible rows (1512 partially visible)
        Assert.Equal(1500, range.StartIndex);
        Assert.Equal(1513, range.EndIndex);
        Assert.Equal(13, range.Count);
        Assert.True(provider.QueryCount <= 35, $"Expected O(log N) queries, got {provider.QueryCount}.");
    }

    [Fact]
    public void FindVisibleRowRange_PartiallyClippedTopAndBottomRows_IncludesPartialRowsAndExcludesTouchingEdges()
    {
        const int totalRows = 100;
        const int rowHeight = 20;
        var provider = new CountingBoundsProvider(
            i => new Rectangle(0, i * rowHeight, 300, rowHeight),
            totalRows);

        // Viewport [100, 200): row 4 ends at 100 (excluded), row 5 starts at 100 (included), row 9 ends at 200 (included), row 10 starts at 200 (excluded)
        PropertyGridRowRange exactEdges = PropertyGridViewportRangeFinder.FindVisibleRowRange(
            provider,
            new Rectangle(0, 100, 300, 100));
        Assert.Equal(5, exactEdges.StartIndex);
        Assert.Equal(10, exactEdges.EndIndex);

        // Viewport [110, 210): row 5 is [100, 120) (partially visible), row 10 is [200, 220) (partially visible)
        PropertyGridRowRange partialEdges = PropertyGridViewportRangeFinder.FindVisibleRowRange(
            provider,
            new Rectangle(0, 110, 300, 100));
        Assert.Equal(5, partialEdges.StartIndex);
        Assert.Equal(11, partialEdges.EndIndex);
    }

    [Fact]
    public void FindVisibleRowRange_SparseEmptyBounds_ProbesAdjacentRowsWithoutSkippingVisibleRows()
    {
        const int totalRows = 1000;
        const int rowHeight = 20;
        const int scrollOffset = 500 * rowHeight;
        var provider = new CountingBoundsProvider(
            i => (i % 7 == 0) ? Rectangle.Empty : new Rectangle(0, i * rowHeight - scrollOffset, 300, rowHeight),
            totalRows);

        var viewport = new Rectangle(0, 0, 300, 200);
        PropertyGridRowRange range = PropertyGridViewportRangeFinder.FindVisibleRowRange(provider, viewport);

        // First non-empty visible row >= 500 (500 % 7 == 3 -> non-empty), end at 510 (510 % 7 == 6 -> non-empty)
        Assert.True(range.StartIndex <= 500);
        Assert.True(range.EndIndex >= 510);
        Assert.True(provider.QueryCount <= 60, $"Expected bounded logarithmic queries with sparse empty rows, got {provider.QueryCount}.");
    }

    [Fact]
    public void FindVisibleRowRange_WideEmptyGapAndNonMonotonicBounds_FallsBackSafelyWithoutSkippingVisibleRows()
    {
        // Wide gap of empty bounds around midpoint
        const int totalRows = 200;
        var wideGapProvider = new CountingBoundsProvider(
            i => (i >= 180 && i < 190) ? new Rectangle(0, (i - 180) * 20, 300, 20) : Rectangle.Empty,
            totalRows);

        PropertyGridRowRange wideGapRange = PropertyGridViewportRangeFinder.FindVisibleRowRange(
            wideGapProvider,
            new Rectangle(0, 0, 300, 200));
        Assert.Equal(180, wideGapRange.StartIndex);
        Assert.Equal(190, wideGapRange.EndIndex);

        // Non-monotonic row bounds (reversed order)
        var reversedProvider = new CountingBoundsProvider(
            i => new Rectangle(0, (49 - i) * 20, 300, 20),
            50);

        PropertyGridRowRange reversedRange = PropertyGridViewportRangeFinder.FindVisibleRowRange(
            reversedProvider,
            new Rectangle(0, 0, 300, 60));
        Assert.Equal(47, reversedRange.StartIndex);
        Assert.Equal(50, reversedRange.EndIndex);
    }

    [Fact]
    public void FindVisibleRowRange_SingleRow_HandlesVisibleAboveBelowAndEmpty()
    {
        var viewport = new Rectangle(0, 0, 300, 200);

        var visible = new CountingBoundsProvider(_ => new Rectangle(0, 10, 300, 20), 1);
        Assert.Equal(new PropertyGridRowRange(0, 1), PropertyGridViewportRangeFinder.FindVisibleRowRange(visible, viewport));

        var above = new CountingBoundsProvider(_ => new Rectangle(0, -40, 300, 20), 1);
        Assert.True(PropertyGridViewportRangeFinder.FindVisibleRowRange(above, viewport).IsEmpty);

        var below = new CountingBoundsProvider(_ => new Rectangle(0, 250, 300, 20), 1);
        Assert.True(PropertyGridViewportRangeFinder.FindVisibleRowRange(below, viewport).IsEmpty);

        var empty = new CountingBoundsProvider(_ => Rectangle.Empty, 1);
        Assert.True(PropertyGridViewportRangeFinder.FindVisibleRowRange(empty, viewport).IsEmpty);
    }

    [Fact]
    public void FindVisibleRowRange_OutOfRangeAndEmptyInputs_ReturnEmptyRangeInLogarithmicQueries()
    {
        var viewport = new Rectangle(0, 0, 300, 200);

        // Empty row list -> 0 queries
        var zeroRows = new CountingBoundsProvider(_ => Rectangle.Empty, 0);
        Assert.True(PropertyGridViewportRangeFinder.FindVisibleRowRange(zeroRows, viewport).IsEmpty);
        Assert.Equal(0, zeroRows.QueryCount);

        // Empty viewport -> 0 queries
        var normalRows = new CountingBoundsProvider(i => new Rectangle(0, i * 20, 300, 20), 500);
        Assert.True(PropertyGridViewportRangeFinder.FindVisibleRowRange(normalRows, Rectangle.Empty).IsEmpty);
        Assert.Equal(0, normalRows.QueryCount);

        // All rows above viewport
        var allAbove = new CountingBoundsProvider(i => new Rectangle(0, (i - 600) * 20, 300, 20), 500);
        Assert.True(PropertyGridViewportRangeFinder.FindVisibleRowRange(allAbove, viewport).IsEmpty);
        Assert.True(allAbove.QueryCount <= 20, $"Expected O(log N) queries, got {allAbove.QueryCount}.");

        // All rows below viewport
        var allBelow = new CountingBoundsProvider(i => new Rectangle(0, 300 + i * 20, 300, 20), 500);
        Assert.True(PropertyGridViewportRangeFinder.FindVisibleRowRange(allBelow, viewport).IsEmpty);
        Assert.True(allBelow.QueryCount <= 25, $"Expected O(log N) queries, got {allBelow.QueryCount}.");
    }
}
