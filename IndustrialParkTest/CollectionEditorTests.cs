using IndustrialPark.ArchiveEditors;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

public class CollectionEditorTests
{
    private sealed class TestItem(string name)
    {
        public string Name { get; } = name;
        public override string ToString() => Name;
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

        var result = CollectionEditor.ReorderItems(all, visible, [0, 1], moveUp: true);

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

        var result = CollectionEditor.ReorderItems(all, visible, [2, 3], moveUp: false);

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
        var upResult = CollectionEditor.ReorderItems(all, visible, [0, 2], moveUp: true);
        Assert.True(upResult.Changed);
        Assert.Equal([0, 1], upResult.NewSelectedIndices);
        Assert.Equal([a, c, b, d], visible);
        Assert.Equal([a, c, b, d], all);

        // Select [1, 3] and move down: 3 stays pinned, 1 moves to 2.
        var downResult = CollectionEditor.ReorderItems(all, visible, [1, 3], moveUp: false);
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
        var visible = CollectionEditor.FilterItems(all, "match");

        // Move [1, 2] (m3, m5) up over m1 in the filtered view.
        var result = CollectionEditor.ReorderItems(all, visible, [1, 2], moveUp: true);

        Assert.True(result.Changed);
        Assert.Equal([0, 1], result.NewSelectedIndices);
        Assert.Equal([m3, m5, m1], visible);
        // Non-matching items remain at their exact indices in allItems; matching slots swapped in place.
        Assert.Equal([x0, m3, x2, m5, x4, m1], all);
        Assert.Equal([m3, m5, m1], CollectionEditor.FilterItems(all, "match"));
    }

    [Fact]
    public void ReorderItems_LargeFilteredCollection_CompletesCorrectly()
    {
        const int count = 5000;
        var all = Enumerable.Range(0, count)
            .Select(i => (object)new TestItem(i % 2 == 0 ? $"even_{i}" : $"odd_{i}"))
            .ToList();
        var visible = CollectionEditor.FilterItems(all, "even");

        var selected = Enumerable.Range(1, visible.Count - 1).ToList();
        var result = CollectionEditor.ReorderItems(all, visible, selected, moveUp: true);

        Assert.True(result.Changed);
        Assert.Equal(selected.Count, result.NewSelectedIndices.Count);
        Assert.Equal(0, result.NewSelectedIndices[0]);
        Assert.Equal(visible.Count - 2, result.NewSelectedIndices[^1]);
        Assert.Equal("even_0", visible[^1].ToString());
        Assert.Equal(visible, CollectionEditor.FilterItems(all, "even"));
    }

    [Fact]
    public void AddItemsWithFilter_RespectsActiveSearchFilterForAddAndPaste()
    {
        var existing = new TestItem("alpha_1");
        var all = new List<object> { existing };
        var visible = new List<object> { existing };

        // Adding a non-matching item appends to allItems but NOT to visibleItems.
        var nonMatching = new TestItem("beta_1");
        var addedIndices1 = CollectionEditor.AddItemsWithFilter(all, visible, [nonMatching], "alpha");

        Assert.Empty(addedIndices1);
        Assert.Equal([existing, nonMatching], all);
        Assert.Equal([existing], visible);

        // Pasting mixed items appends all to allItems, but only matching items to visibleItems.
        var matchA = new TestItem("alpha_2");
        var skipB = new TestItem("gamma_1");
        var matchC = new TestItem("ALPHA_3");
        var addedIndices2 = CollectionEditor.AddItemsWithFilter(all, visible, [matchA, skipB, matchC], "alpha");

        Assert.Equal([1, 2], addedIndices2);
        Assert.Equal([existing, nonMatching, matchA, skipB, matchC], all);
        Assert.Equal([existing, matchA, matchC], visible);
    }
}
