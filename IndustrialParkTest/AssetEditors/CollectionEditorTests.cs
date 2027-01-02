using IndustrialPark.ArchiveEditors;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Xunit;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.AssetEditors;

public class CollectionEditorTests(ITestOutputHelper output)
{
    private sealed class TestItem(string name)
    {
        public string Name { get; } = name;
        public override string ToString() => Name;
    }

    private sealed class CustomObjectList(IEnumerable<object> items) : IList<object>
    {
        private readonly List<object> inner = [.. items];

        public object this[int index]
        {
            get => inner[index];
            set => inner[index] = value;
        }

        public int Count => inner.Count;
        public bool IsReadOnly => false;
        public void Add(object item) => inner.Add(item);
        public void Clear() => inner.Clear();
        public bool Contains(object item) => inner.Contains(item);
        public void CopyTo(object[] array, int arrayIndex) => inner.CopyTo(array, arrayIndex);
        public IEnumerator<object> GetEnumerator() => inner.GetEnumerator();
        public int IndexOf(object item) => inner.IndexOf(item);
        public void Insert(int index, object item) => inner.Insert(index, item);
        public bool Remove(object item) => inner.Remove(item);
        public void RemoveAt(int index) => inner.RemoveAt(index);
        IEnumerator IEnumerable.GetEnumerator() => inner.GetEnumerator();
    }

    [Fact]
    public void ReorderItems_ContiguousTopSelection_MoveUpIsNoOpAndPreservesOrder()
    {
        var a = new TestItem("A");
        var b = new TestItem("B");
        var c = new TestItem("C");
        var d = new TestItem("D");
        var all = new List<object> { a, b, c, d };
        var visible = new List<object> { a, b, c, d };

        var result = CollectionEditorCoordinator.ReorderItems(all, visible, [0, 1], moveUp: true);

        Assert.False(result.Changed);
        Assert.Equal([0, 1], result.NewSelectedIndices);
        Assert.Equal([a, b, c, d], visible);
        Assert.Equal([a, b, c, d], all);
    }

    [Fact]
    public void ReorderItems_ContiguousBottomSelection_MoveDownIsNoOpAndPreservesOrder()
    {
        var a = new TestItem("A");
        var b = new TestItem("B");
        var c = new TestItem("C");
        var d = new TestItem("D");
        var all = new List<object> { a, b, c, d };
        var visible = new List<object> { a, b, c, d };

        var result = CollectionEditorCoordinator.ReorderItems(all, visible, [2, 3], moveUp: false);

        Assert.False(result.Changed);
        Assert.Equal([2, 3], result.NewSelectedIndices);
        Assert.Equal([a, b, c, d], visible);
        Assert.Equal([a, b, c, d], all);
    }

    [Fact]
    public void ReorderItems_NonContiguousAndMiddleMultiSelect_MovesCorrectly()
    {
        var a = new TestItem("A");
        var b = new TestItem("B");
        var c = new TestItem("C");
        var d = new TestItem("D");
        var all = new List<object> { a, b, c, d };
        var visible = new List<object> { a, b, c, d };

        // Select [0, 2] and move up: 0 stays pinned, 2 moves to 1.
        var upResult = CollectionEditorCoordinator.ReorderItems(all, visible, [0, 2], moveUp: true);
        Assert.True(upResult.Changed);
        Assert.Equal([0, 1], upResult.NewSelectedIndices);
        Assert.Equal([a, c, b, d], visible);
        Assert.Equal([a, c, b, d], all);

        // Select [1, 3] and move down: 3 stays pinned, 1 moves to 2.
        var downResult = CollectionEditorCoordinator.ReorderItems(all, visible, [1, 3], moveUp: false);
        Assert.True(downResult.Changed);
        Assert.Equal([2, 3], downResult.NewSelectedIndices);
        Assert.Equal([a, b, c, d], visible);
        Assert.Equal([a, b, c, d], all);
    }

    [Fact]
    public void ReorderItems_FilteredSubset_SwapsUnderlyingAllItemsInLinearTime()
    {
        var x0 = new TestItem("other_0");
        var m1 = new TestItem("match_1");
        var x2 = new TestItem("other_2");
        var m3 = new TestItem("match_3");
        var x4 = new TestItem("other_4");
        var m5 = new TestItem("match_5");

        var all = new List<object> { x0, m1, x2, m3, x4, m5 };
        var visible = CollectionEditorCoordinator.FilterItems(all, "match");

        // Move [1, 2] (m3, m5) up over m1 in the filtered view.
        var result = CollectionEditorCoordinator.ReorderItems(all, visible, [1, 2], moveUp: true);

        Assert.True(result.Changed);
        Assert.Equal([0, 1], result.NewSelectedIndices);
        Assert.Equal([m3, m5, m1], visible);
        // Non-matching items remain at their exact indices in allItems; matching slots swapped in place.
        Assert.Equal([x0, m3, x2, m5, x4, m1], all);
        Assert.Equal([m3, m5, m1], CollectionEditorCoordinator.FilterItems(all, "match"));
    }

    [Fact]
    public void ReorderItems_LargeFilteredCollection_CompletesCorrectly()
    {
        const int count = 5000;
        var all = Enumerable.Range(0, count)
            .Select(i => (object)new TestItem(i % 2 == 0 ? $"even_{i}" : $"odd_{i}"))
            .ToList();
        var visible = CollectionEditorCoordinator.FilterItems(all, "even");

        var selected = Enumerable.Range(1, visible.Count - 1).ToList();
        var result = CollectionEditorCoordinator.ReorderItems(all, visible, selected, moveUp: true);

        Assert.True(result.Changed);
        Assert.Equal(selected.Count, result.NewSelectedIndices.Count);
        Assert.Equal(0, result.NewSelectedIndices[0]);
        Assert.Equal(visible.Count - 2, result.NewSelectedIndices[^1]);
        Assert.Equal("even_0", visible[^1].ToString());
        Assert.Equal(visible, CollectionEditorCoordinator.FilterItems(all, "even"));
    }

    [Fact]
    public void AddItemsWithFilter_RespectsActiveSearchFilterForAddAndPaste()
    {
        var existing = new TestItem("alpha_1");
        var all = new List<object> { existing };
        var visible = new List<object> { existing };

        // Adding a non-matching item appends to allItems but NOT to visibleItems.
        var nonMatching = new TestItem("beta_1");
        var addedIndices1 = CollectionEditorCoordinator.AddItemsWithFilter(all, visible, [nonMatching], "alpha");

        Assert.Empty(addedIndices1);
        Assert.Equal([existing, nonMatching], all);
        Assert.Equal([existing], visible);

        // Pasting mixed items appends all to allItems, but only matching items to visibleItems.
        var matchA = new TestItem("alpha_2");
        var skipB = new TestItem("gamma_1");
        var matchC = new TestItem("ALPHA_3");
        var addedIndices2 = CollectionEditorCoordinator.AddItemsWithFilter(all, visible, [matchA, skipB, matchC], "alpha");

        Assert.Equal([1, 2], addedIndices2);
        Assert.Equal([existing, nonMatching, matchA, skipB, matchC], all);
        Assert.Equal([existing, matchA, matchC], visible);
    }

    [Fact]
    public void RemoveItems_DuplicateReferencesUnfiltered_RemovesOnlySelectedIndices()
    {
        var dup = new TestItem("dup");
        var other = new TestItem("other");
        var all = new List<object> { dup, other, dup, dup };
        var visible = new List<object> { dup, other, dup, dup };

        // Remove only the middle duplicate at index 2.
        var result = CollectionEditorCoordinator.RemoveItems(all, visible, [2]);

        Assert.True(result.Changed);
        Assert.Equal(2, result.NewSelectedIndex);
        Assert.Equal([dup, other, dup], visible);
        Assert.Equal([dup, other, dup], all);
        Assert.Same(dup, all[0]);
        Assert.Same(other, all[1]);
        Assert.Same(dup, all[2]);
    }

    [Fact]
    public void RemoveItems_DuplicateReferencesWithActiveSearchFilter_RemovesOnlySelectedVisibleOccurrences()
    {
        var dup = new TestItem("match_dup");
        var skip1 = new TestItem("other_1");
        var skip2 = new TestItem("other_2");
        var unique = new TestItem("match_unique");

        // allItems has 3 occurrences of the exact same reference `dup` interleaved with non-matching items.
        var all = new List<object> { dup, skip1, dup, unique, skip2, dup };
        var visible = CollectionEditorCoordinator.FilterItems(all, "match");
        Assert.Equal([dup, dup, unique, dup], visible);

        // Remove visible indices [1, 3] (the second and third occurrences of `dup`).
        var result = CollectionEditorCoordinator.RemoveItems(all, visible, [1, 3]);

        Assert.True(result.Changed);
        Assert.Equal(1, result.NewSelectedIndex);
        Assert.Equal([dup, unique], visible);
        // The first `dup` at index 0 and all non-matching items remain intact in their relative positions.
        Assert.Equal([dup, skip1, unique, skip2], all);
        Assert.Equal([dup, unique], CollectionEditorCoordinator.FilterItems(all, "match"));
    }

    [Fact]
    public void RemoveItems_EmptyOutOfRangeAndCompleteRemoval_ReturnsExpectedSelection()
    {
        var a = new TestItem("A");
        var b = new TestItem("B");
        var all = new List<object> { a, b };
        var visible = new List<object> { a, b };

        // Out-of-range / empty selections are no-ops.
        var noOp = CollectionEditorCoordinator.RemoveItems(all, visible, [-1, 5]);
        Assert.False(noOp.Changed);
        Assert.Equal(-1, noOp.NewSelectedIndex);
        Assert.Equal([a, b], all);
        Assert.Equal([a, b], visible);

        // Removing the last item clamps selection to the new last index.
        var removeLast = CollectionEditorCoordinator.RemoveItems(all, visible, [1]);
        Assert.True(removeLast.Changed);
        Assert.Equal(0, removeLast.NewSelectedIndex);
        Assert.Equal([a], all);
        Assert.Equal([a], visible);

        // Removing the final remaining item yields NewSelectedIndex == -1.
        var removeAll = CollectionEditorCoordinator.RemoveItems(all, visible, [0]);
        Assert.True(removeAll.Changed);
        Assert.Equal(-1, removeAll.NewSelectedIndex);
        Assert.Empty(all);
        Assert.Empty(visible);
    }

    [Fact]
    public void RemoveItems_SharedListReference_RemovesSelectedItemsOnce()
    {
        var a = new TestItem("A");
        var b = new TestItem("B");
        var c = new TestItem("C");
        var d = new TestItem("D");
        var shared = new List<object> { a, b, c, d };

        var result = CollectionEditorCoordinator.RemoveItems(shared, shared, [3, 1, 1]);

        Assert.True(result.Changed);
        Assert.Equal(1, result.NewSelectedIndex);
        Assert.Equal([a, c], shared);
    }

    [Fact]
    public void ReorderItems_SharedListReference_DoesNotDoubleSwap()
    {
        var a = new TestItem("A");
        var b = new TestItem("B");
        var c = new TestItem("C");
        var d = new TestItem("D");
        var shared = new List<object> { a, b, c, d };

        var upResult = CollectionEditorCoordinator.ReorderItems(shared, shared, [1, 3], moveUp: true);
        Assert.True(upResult.Changed);
        Assert.Equal([0, 2], upResult.NewSelectedIndices);
        Assert.Equal([b, a, d, c], shared);

        var downResult = CollectionEditorCoordinator.ReorderItems(shared, shared, [0, 2], moveUp: false);
        Assert.True(downResult.Changed);
        Assert.Equal([1, 3], downResult.NewSelectedIndices);
        Assert.Equal([a, b, c, d], shared);
    }

    [Fact]
    public void RemoveItems_AndReorderItems_NullElementsAlignedAndFiltered_PreserveFifoMapping()
    {
        var a = new TestItem("A");
        var b = new TestItem("B");
        var skip = new TestItem("skip");

        // Aligned lists containing multiple nulls
        var alignedAll = new List<object> { null, a, null, b, null };
        var alignedVisible = new List<object> { null, a, null, b, null };

        var removeAligned = CollectionEditorCoordinator.RemoveItems(alignedAll, alignedVisible, [0, 4]);
        Assert.True(removeAligned.Changed);
        Assert.Equal(0, removeAligned.NewSelectedIndex);
        Assert.Equal([a, null, b], alignedVisible);
        Assert.Equal([a, null, b], alignedAll);

        // Filtered lists with multiple nulls interleaved with non-matching items
        var filteredAll = new List<object> { null, skip, a, null, skip, null, b };
        var filteredVisible = new List<object> { null, a, null, null, b };

        // Move visible index 2 (second null, at all[3]) up over a (at all[2]).
        var reorderFiltered = CollectionEditorCoordinator.ReorderItems(filteredAll, filteredVisible, [2], moveUp: true);
        Assert.True(reorderFiltered.Changed);
        Assert.Equal([1], reorderFiltered.NewSelectedIndices);
        Assert.Equal([null, null, a, null, b], filteredVisible);
        Assert.Equal([null, skip, null, a, skip, null, b], filteredAll);

        // Remove visible indices [0, 3] (first null at all[0] and third null at all[5]).
        var removeFiltered = CollectionEditorCoordinator.RemoveItems(filteredAll, filteredVisible, [0, 3]);
        Assert.True(removeFiltered.Changed);
        Assert.Equal(0, removeFiltered.NewSelectedIndex);
        Assert.Equal([null, a, b], filteredVisible);
        Assert.Equal([skip, null, a, skip, b], filteredAll);
    }

    [Fact]
    public void RemoveItems_AndReorderItems_UnmatchedVisibleDuplicatesAndNulls_HandleMissingAllIndexSafely()
    {
        var dup = new TestItem("dup");
        var other = new TestItem("other");

        // visible has more occurrences of dup and null than allItems
        var all = new List<object> { dup, other, null };
        var visible = new List<object> { dup, dup, null, null };

        // Move second dup (unmatched -> -1) up over first dup (all[0]): visible swaps, all untouched.
        var reorderResult = CollectionEditorCoordinator.ReorderItems(all, visible, [1], moveUp: true);
        Assert.True(reorderResult.Changed);
        Assert.Equal([0], reorderResult.NewSelectedIndices);
        Assert.Equal([dup, dup, null, null], visible);
        Assert.Equal([dup, other, null], all);

        // Remove visible indices [1, 3] (both unmatched -> -1): visible shrinks, all untouched.
        var removeResult = CollectionEditorCoordinator.RemoveItems(all, visible, [1, 3]);
        Assert.True(removeResult.Changed);
        Assert.Equal(1, removeResult.NewSelectedIndex);
        Assert.Equal([dup, null], visible);
        Assert.Equal([dup, other, null], all);
    }

    [Fact]
    public void RemoveItems_FilteredCompleteVisibleRemoval_PreservesHiddenItemsInAllItems()
    {
        var h1 = new TestItem("hidden_1");
        var m1 = new TestItem("match_1");
        var h2 = new TestItem("hidden_2");
        var m2 = new TestItem("match_2");
        var all = new List<object> { h1, m1, h2, m2 };
        var visible = CollectionEditorCoordinator.FilterItems(all, "match");

        var result = CollectionEditorCoordinator.RemoveItems(all, visible, [0, 1]);

        Assert.True(result.Changed);
        Assert.Equal(-1, result.NewSelectedIndex);
        Assert.Empty(visible);
        Assert.Equal([h1, h2], all);
    }

    [Fact]
    public void RemoveItems_AndReorderItems_CustomNonListIList_CompactsAndSwapsCorrectly()
    {
        var a = new TestItem("A");
        var b = new TestItem("B");
        var c = new TestItem("C");
        var d = new TestItem("D");
        var e = new TestItem("E");

        // Aligned custom IList<object>
        var allAligned = new CustomObjectList([a, b, c, d, e]);
        var visibleAligned = new CustomObjectList([a, b, c, d, e]);

        var reorderResult = CollectionEditorCoordinator.ReorderItems(allAligned, visibleAligned, [2, 4], moveUp: true);
        Assert.True(reorderResult.Changed);
        Assert.Equal([1, 3], reorderResult.NewSelectedIndices);
        Assert.Equal([a, c, b, e, d], visibleAligned);
        Assert.Equal([a, c, b, e, d], allAligned);

        var removeResult = CollectionEditorCoordinator.RemoveItems(allAligned, visibleAligned, [0, 2, 4]);
        Assert.True(removeResult.Changed);
        Assert.Equal(0, removeResult.NewSelectedIndex);
        Assert.Equal([c, e], visibleAligned);
        Assert.Equal([c, e], allAligned);

        // Filtered custom IList<object>
        var allFiltered = new CustomObjectList([a, b, c, d, e]);
        var visibleFiltered = new CustomObjectList([b, d]);
        var removeFiltered = CollectionEditorCoordinator.RemoveItems(allFiltered, visibleFiltered, [0]);
        Assert.True(removeFiltered.Changed);
        Assert.Equal(0, removeFiltered.NewSelectedIndex);
        Assert.Equal([d], visibleFiltered);
        Assert.Equal([a, c, d, e], allFiltered);
    }

    [Fact]
    public void ReorderItems_NoOpBoundaryAndUnsortedDuplicateSelections_ReturnSortedUnchangedIndices()
    {
        var a = new TestItem("A");
        var b = new TestItem("B");
        var c = new TestItem("C");
        var d = new TestItem("D");
        var all = new List<object> { a, b, c, d };
        var visible = new List<object> { a, b, c, d };

        var topNoOp = CollectionEditorCoordinator.ReorderItems(all, visible, [1, 0, 1, -5, 99], moveUp: true);
        Assert.False(topNoOp.Changed);
        Assert.Equal([0, 1], topNoOp.NewSelectedIndices);
        Assert.Equal([a, b, c, d], visible);

        var bottomNoOp = CollectionEditorCoordinator.ReorderItems(all, visible, [3, 2, 3], moveUp: false);
        Assert.False(bottomNoOp.Changed);
        Assert.Equal([2, 3], bottomNoOp.NewSelectedIndices);
        Assert.Equal([a, b, c, d], visible);

        var fullUpNoOp = CollectionEditorCoordinator.ReorderItems(all, visible, [3, 1, 2, 0], moveUp: true);
        Assert.False(fullUpNoOp.Changed);
        Assert.Equal([0, 1, 2, 3], fullUpNoOp.NewSelectedIndices);

        var fullDownNoOp = CollectionEditorCoordinator.ReorderItems(all, visible, [3, 1, 2, 0], moveUp: false);
        Assert.False(fullDownNoOp.Changed);
        Assert.Equal([0, 1, 2, 3], fullDownNoOp.NewSelectedIndices);

        var emptyNoOp = CollectionEditorCoordinator.ReorderItems(all, visible, [-1, 10], moveUp: true);
        Assert.False(emptyNoOp.Changed);
        Assert.Empty(emptyNoOp.NewSelectedIndices);
    }

    private static IEnumerable<int> YieldIndices(params int[] indices)
    {
        foreach (int index in indices)
            yield return index;
    }

    [Fact]
    public void RemoveItems_AndReorderItems_NonListEnumerableAndDuplicateOutOfRangeIndices_DeduplicateCorrectly()
    {
        var a = new TestItem("A");
        var b = new TestItem("B");
        var c = new TestItem("C");
        var d = new TestItem("D");
        var e = new TestItem("E");

        // Non-IList<int> iterator with duplicates, unsorted order, and out-of-range indices for ReorderItems
        var all = new List<object> { a, b, c, d, e };
        var visible = new List<object> { a, b, c, d, e };
        var reorderUp = CollectionEditorListOperations.ReorderItems(
            all,
            visible,
            YieldIndices(4, -2, 2, 4, 99, 2),
            moveUp: true);

        Assert.True(reorderUp.Changed);
        Assert.Equal([1, 3], reorderUp.NewSelectedIndices);
        Assert.Equal([a, c, b, e, d], visible);
        Assert.Equal([a, c, b, e, d], all);

        var reorderDown = CollectionEditorListOperations.ReorderItems(
            all,
            visible,
            YieldIndices(3, 1, 1, -1, 10, 3),
            moveUp: false);

        Assert.True(reorderDown.Changed);
        Assert.Equal([2, 4], reorderDown.NewSelectedIndices);
        Assert.Equal([a, b, c, d, e], visible);
        Assert.Equal([a, b, c, d, e], all);

        // Non-IList<int> iterator with duplicates, unsorted order, and out-of-range indices for RemoveItems
        var removeResult = CollectionEditorListOperations.RemoveItems(
            all,
            visible,
            YieldIndices(3, -1, 1, 3, 42, 1));

        Assert.True(removeResult.Changed);
        Assert.Equal(1, removeResult.NewSelectedIndex);
        Assert.Equal([a, c, e], visible);
        Assert.Equal([a, c, e], all);
    }

    [Fact]
    public void ReorderItems_FilteredMoveUpAndMoveDown_SwapsVisibleAndBackingItemsSymmetrically()
    {
        var h0 = new TestItem("hidden_0");
        var m1 = new TestItem("match_1");
        var h2 = new TestItem("hidden_2");
        var m3 = new TestItem("match_3");
        var h4 = new TestItem("hidden_4");
        var m5 = new TestItem("match_5");
        var h6 = new TestItem("hidden_6");

        var all = new List<object> { h0, m1, h2, m3, h4, m5, h6 };
        var visible = CollectionEditorListOperations.FilterItems(all, "match");
        Assert.Equal([m1, m3, m5], visible);

        // Filtered move-down: move visible indices [0, 1] (m1, m3) down past m5
        var downResult = CollectionEditorListOperations.ReorderItems(all, visible, [0, 1], moveUp: false);
        Assert.True(downResult.Changed);
        Assert.Equal([1, 2], downResult.NewSelectedIndices);
        Assert.Equal([m5, m1, m3], visible);
        Assert.Equal([h0, m5, h2, m1, h4, m3, h6], all);

        // Filtered move-up: move visible indices [1, 2] (m1, m3) back up past m5
        var upResult = CollectionEditorListOperations.ReorderItems(all, visible, [1, 2], moveUp: true);
        Assert.True(upResult.Changed);
        Assert.Equal([0, 1], upResult.NewSelectedIndices);
        Assert.Equal([m1, m3, m5], visible);
        Assert.Equal([h0, m1, h2, m3, h4, m5, h6], all);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void RemoveItems_Unfiltered5000_AllocatesUnder64KB()
    {
        const int count = 5000;
        var items = CreateBenchmarkItems(count);
        int[] selected = Enumerable.Range(0, count / 2).Select(i => i * 2).ToArray();

        // Warmup
        {
            var warmAll = new List<object>(items);
            var warmVisible = new List<object>(items);
            CollectionEditorCoordinator.RemoveItems(warmAll, warmVisible, selected);
        }

        // Unfiltered separate UI list
        var allSeparate = new List<object>(items);
        var visibleSeparate = new List<object>(items);
        long beforeSeparate = GC.GetAllocatedBytesForCurrentThread();
        var separateResult = CollectionEditorCoordinator.RemoveItems(allSeparate, visibleSeparate, selected);
        long allocatedSeparate = GC.GetAllocatedBytesForCurrentThread() - beforeSeparate;

        Assert.True(separateResult.Changed);
        Assert.Equal(count / 2, allSeparate.Count);
        Assert.Equal(count / 2, visibleSeparate.Count);
        Assert.True(allocatedSeparate < 64 * 1024,
            $"Unfiltered separate-UI RemoveItems(N={count}) allocated {allocatedSeparate:N0} bytes (limit: {64 * 1024:N0}).");

        // Unfiltered shared list
        var shared = new List<object>(items);
        long beforeShared = GC.GetAllocatedBytesForCurrentThread();
        var sharedResult = CollectionEditorCoordinator.RemoveItems(shared, shared, selected);
        long allocatedShared = GC.GetAllocatedBytesForCurrentThread() - beforeShared;

        Assert.True(sharedResult.Changed);
        Assert.Equal(count / 2, shared.Count);
        Assert.True(allocatedShared < 64 * 1024,
            $"Unfiltered shared RemoveItems(N={count}) allocated {allocatedShared:N0} bytes (limit: {64 * 1024:N0}).");
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ReorderItems_FiftyStepsAt2000With100Selected_AllocatesUnder256KB()
    {
        const int count = 2000;
        const int steps = 50;
        var items = CreateBenchmarkItems(count);
        int[] initialSelected = Enumerable.Range(count - 200, 100).ToArray();

        // Warmup
        {
            var warmAll = new List<object>(items);
            var warmVisible = new List<object>(items);
            CollectionEditorCoordinator.ReorderItems(warmAll, warmVisible, initialSelected, moveUp: true);
        }

        var all = new List<object>(items);
        var visible = new List<object>(items);
        IReadOnlyList<int> selected = initialSelected;

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int step = 0; step < steps; step++)
        {
            var result = CollectionEditorCoordinator.ReorderItems(all, visible, selected, moveUp: true);
            Assert.True(result.Changed);
            selected = result.NewSelectedIndices;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(100, selected.Count);
        Assert.Equal(count - 200 - steps, selected[0]);
        Assert.True(allocated < 256 * 1024,
            $"50-step ReorderItems(N={count}, K=100) allocated {allocated:N0} bytes (limit: {256 * 1024:N0}).");
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void RemoveItems_Filtered5000_AvoidsPerItemQueueAllocations()
    {
        const int count = 5000;
        var items = CreateBenchmarkItems(count);
        var filteredTemplate = items.Where((_, i) => i % 4 != 0).ToList(); // 75% visible (3,750 items)
        int[] selected = Enumerable.Range(0, filteredTemplate.Count / 2).Select(i => i * 2).ToArray();

        // Warmup
        {
            var warmAll = new List<object>(items);
            var warmVisible = new List<object>(filteredTemplate);
            CollectionEditorCoordinator.RemoveItems(warmAll, warmVisible, selected);
        }

        var all = new List<object>(items);
        var visible = new List<object>(filteredTemplate);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var result = CollectionEditorCoordinator.RemoveItems(all, visible, selected);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(result.Changed);
        Assert.Equal(filteredTemplate.Count - selected.Length, visible.Count);
        Assert.Equal(count - selected.Length, all.Count);
        // Baseline with per-item Queue<int> allocated ~780 KB; flat index chain stays well under 384 KB.
        Assert.True(allocated < 384 * 1024,
            $"Filtered RemoveItems(N={count}) allocated {allocated:N0} bytes (limit: {384 * 1024:N0}).");
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void Microbenchmark_RemoveItems_AndReorderItems()
    {
        const int trials = 5;

        foreach (int n in new[] { 1000, 5000 })
        {
            var items = CreateBenchmarkItems(n);
            int[] unfilteredSelected = Enumerable.Range(0, n / 2).Select(i => i * 2).ToArray();
            var filteredTemplate = items.Where((_, i) => i % 4 != 0).ToList();
            int[] filteredSelected = Enumerable.Range(0, filteredTemplate.Count / 2).Select(i => i * 2).ToArray();

            RunBenchmark($"RemoveItems N={n} unfiltered-shared", trials, () =>
            {
                var shared = new List<object>(items);
                return () => CollectionEditorCoordinator.RemoveItems(shared, shared, unfilteredSelected);
            });

            RunBenchmark($"RemoveItems N={n} unfiltered-separate-ui", trials, () =>
            {
                var all = new List<object>(items);
                var visible = new List<object>(items);
                return () => CollectionEditorCoordinator.RemoveItems(all, visible, unfilteredSelected);
            });

            RunBenchmark($"RemoveItems N={n} filtered-75pct", trials, () =>
            {
                var all = new List<object>(items);
                var visible = new List<object>(filteredTemplate);
                return () => CollectionEditorCoordinator.RemoveItems(all, visible, filteredSelected);
            });
        }

        var reorderItems = CreateBenchmarkItems(2000);
        int[] initialSelected = Enumerable.Range(1800, 100).ToArray();
        RunBenchmark("ReorderItems N=2000 K=100 50-steps moveUp", trials, () =>
        {
            var all = new List<object>(reorderItems);
            var visible = new List<object>(reorderItems);
            return () =>
            {
                IReadOnlyList<int> selected = initialSelected;
                for (int step = 0; step < 50; step++)
                {
                    var result = CollectionEditorCoordinator.ReorderItems(all, visible, selected, moveUp: true);
                    selected = result.NewSelectedIndices;
                }
            };
        });
    }

    private static List<object> CreateBenchmarkItems(int count)
    {
        var items = new List<object>(count);
        for (int i = 0; i < count; i++)
            items.Add(new TestItem($"item_{i}"));
        return items;
    }

    private void RunBenchmark(string name, int trials, Func<Action> setupTrial)
    {
        // 1 warmup trial
        setupTrial()();

        double[] elapsedMs = new double[trials];
        double[] allocatedKb = new double[trials];

        for (int t = 0; t < trials; t++)
        {
            Action run = setupTrial();
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            long startTicks = Stopwatch.GetTimestamp();
            run();
            long endTicks = Stopwatch.GetTimestamp();
            long afterBytes = GC.GetAllocatedBytesForCurrentThread();

            elapsedMs[t] = (endTicks - startTicks) * 1000.0 / Stopwatch.Frequency;
            allocatedKb[t] = (afterBytes - beforeBytes) / 1024.0;
        }

        Array.Sort(elapsedMs);
        Array.Sort(allocatedKb);
        double medianMs = elapsedMs[trials / 2];
        double medianKb = allocatedKb[trials / 2];
        output.WriteLine($"{name}: median {medianMs:F3} ms, {medianKb:F1} KB");
    }
}
