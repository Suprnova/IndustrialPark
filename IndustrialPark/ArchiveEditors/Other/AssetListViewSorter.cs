using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

internal sealed class AssetListViewSorter : System.Collections.IComparer
{
    public int Column { get; set; }
    public bool reverseSorting { get; set; }

    public AssetListViewSorter(int column, bool reverseSorting)
    {
        Column = column;
        this.reverseSorting = reverseSorting;
    }

    public int Compare(ListViewItem x, ListViewItem y)
    {
        var left = new AssetRowSortKey((uint)x.Tag, x.SubItems[Column].Text);
        var right = new AssetRowSortKey((uint)y.Tag, y.SubItems[Column].Text);
        return AssetListController.CompareRows(left, right, Column, reverseSorting);
    }

    public int Compare(object x, object y) => Compare((ListViewItem)x, (ListViewItem)y);
}
