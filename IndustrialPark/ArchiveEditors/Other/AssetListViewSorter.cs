using System.Collections.Generic;

namespace IndustrialPark.ArchiveEditors;

internal sealed class AssetListViewSorter(int column, bool reverseSorting) : IComparer<AssetListRow>
{
    public int Compare(AssetListRow x, AssetListRow y) =>
        AssetListSortHelper.CompareRows(
            new AssetRowSortKey(x.AssetID, x.Texts[column]),
            new AssetRowSortKey(y.AssetID, y.Texts[column]),
            column,
            reverseSorting);
}
