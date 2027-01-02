using IndustrialPark.ArchiveEditors;
using System.Globalization;
using System.Linq;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class AssetListSortingTests
{
    private static AssetListRow CreateRow(uint id, string name, string type, string info, string links) =>
        new(id, imageKey: null, name, type, info, links);

    [Theory]
    [InlineData(0, false, new uint[] { 2, 1, 4, 3 })] // Name asc (case-insensitive: alpha, Beta, beta, gamma)
    [InlineData(0, true, new uint[] { 3, 1, 4, 2 })]  // Name desc (stable tie-break preserves 1 before 4)
    [InlineData(1, false, new uint[] { 1, 2, 3, 4 })] // ID asc
    [InlineData(1, true, new uint[] { 4, 3, 2, 1 })]  // ID desc
    [InlineData(2, false, new uint[] { 2, 3, 4, 1 })] // Type asc (DYNA, modl, MODL, TRIG; stable tie-break 3 before 4)
    [InlineData(2, true, new uint[] { 1, 3, 4, 2 })]  // Type desc (TRIG, modl, MODL, DYNA; stable tie-break 3 before 4)
    [InlineData(3, false, new uint[] { 3, 1, 2, 4 })] // Info asc (a-info, b-info, B-info, c-info; stable tie-break 1 before 2)
    [InlineData(3, true, new uint[] { 4, 1, 2, 3 })]  // Info desc (c-info, b-info, B-info, a-info; stable tie-break 1 before 2)
    [InlineData(4, false, new uint[] { 4, 2, 3, 1 })] // Links asc ("-"=-1, "0"=0, "2"=2, "10"=10)
    [InlineData(4, true, new uint[] { 1, 3, 2, 4 })]  // Links desc ("10", "2", "0", "-")
    public void Sorter_AllColumns_AscendingAndDescendingWithStableTieBreaking(int column, bool reverseSorting, uint[] expectedOrder)
    {
        AssetListRow[] rows =
        [
            CreateRow(1, "Beta", "TRIG", "b-info", "10"),
            CreateRow(2, "alpha", "DYNA", "B-info", "0"),
            CreateRow(3, "gamma", "modl", "a-info", "2"),
            CreateRow(4, "beta", "MODL", "c-info", "-"),
        ];

        var sorter = new AssetListViewSorter(column, reverseSorting);
        uint[] actualOrder = rows.Order(sorter).Select(row => row.AssetID).ToArray();

        Assert.Equal(expectedOrder, actualOrder);
    }

    [Fact]
    public void Sorter_Column1_ComparesUnsignedAssetIdDirectly()
    {
        AssetListRow low = CreateRow(0x00000010u, "Z", "TRIG", "info", "1");
        AssetListRow mid = CreateRow(0x7FFFFFFFu, "M", "TRIG", "info", "1");
        AssetListRow high = CreateRow(0x80000000u, "A", "TRIG", "info", "1");
        AssetListRow max = CreateRow(0xFFFFFFFFu, "B", "TRIG", "info", "1");

        // Mutate Texts[1] to prove column 1 compares uint AssetID directly without consulting Texts[1].
        low.Texts[1] = "FFFFFFFF";
        max.Texts[1] = "00000000";

        AssetListRow[] rows = [max, mid, low, high];

        uint[] asc = rows.Order(new AssetListViewSorter(1, reverseSorting: false)).Select(r => r.AssetID).ToArray();
        uint[] desc = rows.Order(new AssetListViewSorter(1, reverseSorting: true)).Select(r => r.AssetID).ToArray();

        Assert.Equal([0x00000010u, 0x7FFFFFFFu, 0x80000000u, 0xFFFFFFFFu], asc);
        Assert.Equal([0xFFFFFFFFu, 0x80000000u, 0x7FFFFFFFu, 0x00000010u], desc);
    }

    [Fact]
    public void ParseLinkCount_AndColumn4Sort_HandleSentinelAndNonNumericFallbacks()
    {
        Assert.Equal(-1, AssetListSortHelper.ParseLinkCount("-"));
        Assert.Equal(-1, AssetListSortHelper.ParseLinkCount(""));
        Assert.Equal(-1, AssetListSortHelper.ParseLinkCount(null));
        Assert.Equal(-1, AssetListSortHelper.ParseLinkCount("N/A"));
        Assert.Equal(-1, AssetListSortHelper.ParseLinkCount("12abc"));
        Assert.Equal(0, AssetListSortHelper.ParseLinkCount("0"));
        Assert.Equal(42, AssetListSortHelper.ParseLinkCount("42"));

        AssetListRow sentinel = CreateRow(1, "A", "TRIG", "", "-");
        AssetListRow nonNumeric = CreateRow(2, "B", "TRIG", "", "invalid");
        AssetListRow empty = CreateRow(3, "C", "TRIG", "", "");
        AssetListRow zero = CreateRow(4, "D", "TRIG", "", "0");
        AssetListRow ten = CreateRow(5, "E", "TRIG", "", "10");

        Assert.Equal(-1, sentinel.LinkCount);
        Assert.Equal(-1, nonNumeric.LinkCount);
        Assert.Equal(-1, empty.LinkCount);
        Assert.Equal(0, zero.LinkCount);
        Assert.Equal(10, ten.LinkCount);

        AssetListRow[] rows = [ten, sentinel, zero, nonNumeric, empty];
        uint[] asc = rows.Order(new AssetListViewSorter(4, reverseSorting: false)).Select(r => r.AssetID).ToArray();
        // Stable sort preserves relative order of -1 rows (1, 2, 3), followed by 0 (4) and 10 (5).
        Assert.Equal([1u, 2u, 3u, 4u, 5u], asc);

        // Legacy AssetRowSortKey overload also safely falls back to -1 without throwing.
        var keyInvalid = new AssetRowSortKey(2, "not-a-number");
        var keySentinel = new AssetRowSortKey(1, "-");
        var keyZero = new AssetRowSortKey(3, "0");
        Assert.Equal(0, AssetListSortHelper.CompareRows(keyInvalid, keySentinel, 4, reverseSorting: false));
        Assert.True(AssetListSortHelper.CompareRows(keyInvalid, keyZero, 4, reverseSorting: false) < 0);
    }

    [Fact]
    public void SetInfo_UpdatesPreParsedLinkCountAndSortOrder()
    {
        AssetListRow first = CreateRow(1, "A", "TRIG", "old", "-");
        AssetListRow second = CreateRow(2, "B", "TRIG", "old", "5");

        Assert.Equal(-1, first.LinkCount);
        Assert.Equal([1u, 2u], new[] { first, second }.Order(new AssetListViewSorter(4, false)).Select(r => r.AssetID).ToArray());

        first.SetInfo("new info", "12");
        Assert.Equal("new info", first.Texts[3]);
        Assert.Equal("12", first.Texts[4]);
        Assert.Equal(12, first.LinkCount);

        Assert.Equal([2u, 1u], new[] { first, second }.Order(new AssetListViewSorter(4, false)).Select(r => r.AssetID).ToArray());

        first.SetInfo("cleared", "-");
        Assert.Equal(-1, first.LinkCount);
        Assert.Equal([1u, 2u], new[] { first, second }.Order(new AssetListViewSorter(4, false)).Select(r => r.AssetID).ToArray());
    }

    [Fact]
    public void TextComparison_UsesOrdinalIgnoreCaseUnderTurkishCulture()
    {
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            AssetListRow upperI = CreateRow(1, "ITEM_01", "TRIG", "INFO", "1");
            AssetListRow lowerI = CreateRow(2, "item_01", "trig", "info", "1");
            var sorter = new AssetListViewSorter(0, reverseSorting: false);

            Assert.Equal(0, sorter.Compare(upperI, lowerI));
            Assert.Equal(0, AssetListSortHelper.CompareRows(
                new AssetRowSortKey(1, "ITEM_01"),
                new AssetRowSortKey(2, "item_01"),
                0,
                reverseSorting: false));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void EmptyList_Unsorted_AndNullRows_AreHandledSafely()
    {
        AssetListRow[] empty = [];
        for (int column = 0; column <= 4; column++)
        {
            Assert.Empty(empty.Order(new AssetListViewSorter(column, reverseSorting: false)).ToArray());
            Assert.Empty(empty.Order(new AssetListViewSorter(column, reverseSorting: true)).ToArray());
        }

        // Unsorted controller has no active sort and strips stale header indicators.
        var controller = new AssetListController();
        Assert.False(controller.HasActiveSort);
        Assert.Equal("Name", controller.FormatColumnHeader("Name ▲", 0));

        // Null-safety in AssetListViewSorter.Compare.
        AssetListRow row = CreateRow(1, "A", "TRIG", "info", "1");
        var ascSorter = new AssetListViewSorter(0, reverseSorting: false);
        var descSorter = new AssetListViewSorter(0, reverseSorting: true);

        Assert.Equal(0, ascSorter.Compare(null, null));
        Assert.Equal(0, ascSorter.Compare(row, row));
        Assert.True(ascSorter.Compare(null, row) < 0);
        Assert.True(ascSorter.Compare(row, null) > 0);
        Assert.True(descSorter.Compare(null, row) > 0);
        Assert.True(descSorter.Compare(row, null) < 0);
    }

    [Fact]
    public void LinkCountParsing_RunsOncePerRowAtConstruction_AndZeroTimesDuringSort()
    {
        const int rowCount = 1000;
        AssetListSortHelper.ResetLinkCountParseCount();

        var rows = new AssetListRow[rowCount];
        for (int i = 0; i < rowCount; i++)
        {
            string links = i % 5 == 0 ? "-" : ((i * 37) % 128).ToString(CultureInfo.InvariantCulture);
            rows[i] = CreateRow((uint)(i + 1), $"ASSET_{rowCount - i:D4}", "TRIG", "info", links);
        }

        // O(N): parsed exactly once per constructed row.
        Assert.Equal(rowCount, AssetListSortHelper.LinkCountParseCount);

        // Sorting ascending and descending on column 4 must perform zero additional parses (not 2 * O(N log N)).
        AssetListRow[] asc = rows.Order(new AssetListViewSorter(4, reverseSorting: false)).ToArray();
        AssetListRow[] desc = rows.Order(new AssetListViewSorter(4, reverseSorting: true)).ToArray();

        Assert.Equal(rowCount, asc.Length);
        Assert.Equal(rowCount, desc.Length);
        Assert.Equal(rowCount, AssetListSortHelper.LinkCountParseCount);

        for (int i = 1; i < asc.Length; i++)
            Assert.True(asc[i - 1].LinkCount <= asc[i].LinkCount);
        for (int i = 1; i < desc.Length; i++)
            Assert.True(desc[i - 1].LinkCount >= desc[i].LinkCount);

        // Updating a single row's info parses exactly once more; re-sorting still parses zero times.
        rows[0].SetInfo("updated", "999");
        Assert.Equal(rowCount + 1, AssetListSortHelper.LinkCountParseCount);

        AssetListRow[] resorted = rows.Order(new AssetListViewSorter(4, reverseSorting: true)).ToArray();
        Assert.Equal(999, resorted[0].LinkCount);
        Assert.Equal(rowCount + 1, AssetListSortHelper.LinkCountParseCount);
    }
}
