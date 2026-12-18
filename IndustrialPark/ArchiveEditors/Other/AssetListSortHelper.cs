using System;

namespace IndustrialPark.ArchiveEditors;

public readonly record struct AssetRowSortKey(uint AssetID, string ColumnText);

public readonly record struct AssetSortState(int Column, bool ReverseSorting);

public static class AssetListSortHelper
{
    public static string StripSortIndicator(string columnHeader)
    {
        if (string.IsNullOrEmpty(columnHeader))
            return columnHeader ?? string.Empty;

        if (columnHeader.EndsWith("▲", StringComparison.Ordinal) || columnHeader.EndsWith("▼", StringComparison.Ordinal))
            return columnHeader.Length >= 2 ? columnHeader.Substring(0, columnHeader.Length - 2) : string.Empty;

        return columnHeader;
    }

    public static string FormatColumnHeader(string columnHeader, bool isSortedColumn, bool reverseSorting)
    {
        string stripped = StripSortIndicator(columnHeader);
        if (!isSortedColumn)
            return stripped;

        return stripped + (reverseSorting ? " ▼" : " ▲");
    }

    public static string TruncateInfo(string info)
    {
        if (string.IsNullOrEmpty(info))
            return info ?? string.Empty;

        if (info.Length > 50)
            return info.Substring(0, 47) + "...";

        return info;
    }

    public static int CompareRows(AssetRowSortKey x, AssetRowSortKey y, int column, bool reverseSorting)
    {
        int comp;
        if (column == 1)
        {
            comp = x.AssetID.CompareTo(y.AssetID);
        }
        else if (column == 4)
        {
            int links1 = x.ColumnText == "-" ? -1 : Convert.ToInt32(x.ColumnText);
            int links2 = y.ColumnText == "-" ? -1 : Convert.ToInt32(y.ColumnText);
            comp = links1.CompareTo(links2);
        }
        else
        {
            comp = string.Compare(x.ColumnText, y.ColumnText, StringComparison.CurrentCulture);
        }

        return reverseSorting ? -comp : comp;
    }
}
