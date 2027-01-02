using System;
using System.Collections.Generic;
using System.Drawing;

namespace IndustrialPark.AssetEditors;

internal interface IPropertyGridRowBoundsProvider
{
    int RowCount { get; }
    Rectangle GetRowBounds(int index);
}

internal sealed class PropertyGridRowBoundsCache<TRow>(Func<int, (TRow Row, Rectangle Bounds)> rowFetcher)
    : IPropertyGridRowBoundsProvider
{
    private readonly Func<int, (TRow Row, Rectangle Bounds)> rowFetcher =
        rowFetcher ?? throw new ArgumentNullException(nameof(rowFetcher));
    private readonly Dictionary<int, (TRow Row, Rectangle Bounds)> cache = new();
    private int rowCount;

    public int RowCount => rowCount;
    public int CachedCount => cache.Count;

    public void Reset(int count)
    {
        cache.Clear();
        rowCount = Math.Max(0, count);
    }

    public void Clear()
    {
        cache.Clear();
        rowCount = 0;
    }

    public Rectangle GetRowBounds(int index) => GetRow(index).Bounds;

    public (TRow Row, Rectangle Bounds) GetRow(int index)
    {
        if (cache.TryGetValue(index, out (TRow Row, Rectangle Bounds) cached))
            return cached;

        (TRow Row, Rectangle Bounds) fetched = rowFetcher(index);
        cache[index] = fetched;
        return fetched;
    }
}

internal readonly record struct PropertyGridRowRange(int StartIndex, int EndIndex)
{
    public static PropertyGridRowRange Empty => new(0, 0);
    public bool IsEmpty => StartIndex >= EndIndex;
    public int Count => IsEmpty ? 0 : EndIndex - StartIndex;
}

internal static class PropertyGridViewportRangeFinder
{
    private const int MaxEmptyProbeDistance = 8;

    private enum ProbeResult : byte
    {
        Found,
        IntervalAllEmpty,
        ExceededProbeLimit,
    }

    public static PropertyGridRowRange FindVisibleRowRange(
        IPropertyGridRowBoundsProvider boundsProvider,
        Rectangle clientRect)
    {
        if (boundsProvider == null)
            throw new ArgumentNullException(nameof(boundsProvider));

        int count = boundsProvider.RowCount;
        if (count <= 0 || clientRect.IsEmpty || clientRect.Height <= 0)
            return PropertyGridRowRange.Empty;

        if (!TryFindFirstVisibleRow(boundsProvider, clientRect, count, out int startIndex))
            return LinearFallback(boundsProvider, clientRect, count);

        if (startIndex >= count)
            return PropertyGridRowRange.Empty;

        if (!TryFindEndVisibleRow(boundsProvider, clientRect, startIndex, count, out int endIndex))
            return LinearFallback(boundsProvider, clientRect, count);

        return endIndex <= startIndex
            ? PropertyGridRowRange.Empty
            : new PropertyGridRowRange(startIndex, endIndex);
    }

    private static bool TryFindFirstVisibleRow(
        IPropertyGridRowBoundsProvider boundsProvider,
        Rectangle clientRect,
        int count,
        out int startIndex)
    {
        int low = 0;
        int high = count - 1;
        int bestStart = count;
        int leftKnownIndex = -1;
        Rectangle leftKnownBounds = Rectangle.Empty;
        int rightKnownIndex = -1;
        Rectangle rightKnownBounds = Rectangle.Empty;

        while (low <= high)
        {
            int mid = low + ((high - low) >> 1);
            ProbeResult probe = TryFindNonEmptyNear(boundsProvider, mid, low, high, out int probeIndex, out Rectangle bounds);
            if (probe == ProbeResult.IntervalAllEmpty)
                break;
            if (probe == ProbeResult.ExceededProbeLimit)
            {
                startIndex = 0;
                return false;
            }

            if (IsNonMonotonic(probeIndex, bounds, leftKnownIndex, leftKnownBounds, rightKnownIndex, rightKnownBounds))
            {
                startIndex = 0;
                return false;
            }

            if (bounds.Bottom > clientRect.Top)
            {
                if (probeIndex < bestStart)
                    bestStart = probeIndex;
                rightKnownIndex = probeIndex;
                rightKnownBounds = bounds;
                high = Math.Min(mid, probeIndex) - 1;
            }
            else
            {
                leftKnownIndex = probeIndex;
                leftKnownBounds = bounds;
                low = Math.Max(mid, probeIndex) + 1;
            }
        }

        startIndex = bestStart;
        return true;
    }

    private static bool TryFindEndVisibleRow(
        IPropertyGridRowBoundsProvider boundsProvider,
        Rectangle clientRect,
        int startIndex,
        int count,
        out int endIndex)
    {
        int low = startIndex;
        int high = count - 1;
        int bestEnd = count;
        int leftKnownIndex = -1;
        Rectangle leftKnownBounds = Rectangle.Empty;
        int rightKnownIndex = -1;
        Rectangle rightKnownBounds = Rectangle.Empty;

        while (low <= high)
        {
            int mid = low + ((high - low) >> 1);
            ProbeResult probe = TryFindNonEmptyNear(boundsProvider, mid, low, high, out int probeIndex, out Rectangle bounds);
            if (probe == ProbeResult.IntervalAllEmpty)
                break;
            if (probe == ProbeResult.ExceededProbeLimit)
            {
                endIndex = count;
                return false;
            }

            if (IsNonMonotonic(probeIndex, bounds, leftKnownIndex, leftKnownBounds, rightKnownIndex, rightKnownBounds))
            {
                endIndex = count;
                return false;
            }

            if (bounds.Top >= clientRect.Bottom)
            {
                if (probeIndex < bestEnd)
                    bestEnd = probeIndex;
                rightKnownIndex = probeIndex;
                rightKnownBounds = bounds;
                high = Math.Min(mid, probeIndex) - 1;
            }
            else
            {
                leftKnownIndex = probeIndex;
                leftKnownBounds = bounds;
                low = Math.Max(mid, probeIndex) + 1;
            }
        }

        endIndex = bestEnd;
        return true;
    }

    private static ProbeResult TryFindNonEmptyNear(
        IPropertyGridRowBoundsProvider boundsProvider,
        int mid,
        int low,
        int high,
        out int foundIndex,
        out Rectangle foundBounds)
    {
        Rectangle midBounds = boundsProvider.GetRowBounds(mid);
        if (!midBounds.IsEmpty)
        {
            foundIndex = mid;
            foundBounds = midBounds;
            return ProbeResult.Found;
        }

        for (int offset = 1; offset <= MaxEmptyProbeDistance; offset++)
        {
            int left = mid - offset;
            bool leftInRange = left >= low;
            if (leftInRange)
            {
                Rectangle leftBounds = boundsProvider.GetRowBounds(left);
                if (!leftBounds.IsEmpty)
                {
                    foundIndex = left;
                    foundBounds = leftBounds;
                    return ProbeResult.Found;
                }
            }

            int right = mid + offset;
            bool rightInRange = right <= high;
            if (rightInRange)
            {
                Rectangle rightBounds = boundsProvider.GetRowBounds(right);
                if (!rightBounds.IsEmpty)
                {
                    foundIndex = right;
                    foundBounds = rightBounds;
                    return ProbeResult.Found;
                }
            }

            if (!leftInRange && !rightInRange)
            {
                foundIndex = -1;
                foundBounds = Rectangle.Empty;
                return ProbeResult.IntervalAllEmpty;
            }
        }

        foundIndex = -1;
        foundBounds = Rectangle.Empty;
        return (mid - MaxEmptyProbeDistance <= low && mid + MaxEmptyProbeDistance >= high)
            ? ProbeResult.IntervalAllEmpty
            : ProbeResult.ExceededProbeLimit;
    }

    private static bool IsNonMonotonic(
        int index,
        Rectangle bounds,
        int leftKnownIndex,
        Rectangle leftKnownBounds,
        int rightKnownIndex,
        Rectangle rightKnownBounds)
    {
        if (leftKnownIndex >= 0 && index > leftKnownIndex &&
            (bounds.Top < leftKnownBounds.Top || bounds.Bottom < leftKnownBounds.Bottom))
        {
            return true;
        }

        if (rightKnownIndex >= 0 && index < rightKnownIndex &&
            (bounds.Top > rightKnownBounds.Top || bounds.Bottom > rightKnownBounds.Bottom))
        {
            return true;
        }

        return false;
    }

    private static PropertyGridRowRange LinearFallback(
        IPropertyGridRowBoundsProvider boundsProvider,
        Rectangle clientRect,
        int count)
    {
        int firstVisible = -1;
        int lastVisible = -1;
        for (int i = 0; i < count; i++)
        {
            Rectangle bounds = boundsProvider.GetRowBounds(i);
            if (bounds.IsEmpty)
                continue;

            if (bounds.Bottom > clientRect.Top && bounds.Top < clientRect.Bottom)
            {
                if (firstVisible < 0)
                    firstVisible = i;
                lastVisible = i;
            }
        }

        return firstVisible < 0
            ? PropertyGridRowRange.Empty
            : new PropertyGridRowRange(firstVisible, lastVisible + 1);
    }
}
