using System.Collections.Generic;

namespace IndustrialPark.ArchiveEditors.Other;

internal sealed class AssetListViewSorter(int column, bool reverseSorting) : IComparer<AssetListRow>
{
    public int Compare(AssetListRow x, AssetListRow y) =>
        AssetListSortHelper.CompareRows(x, y, column, reverseSorting);
}
