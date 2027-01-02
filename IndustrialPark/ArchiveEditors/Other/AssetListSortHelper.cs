using System;
using System.Globalization;

namespace IndustrialPark.ArchiveEditors.Other;

public readonly record struct AssetRowSortKey(uint AssetID, string ColumnText);

public readonly record struct AssetSortState(int Column, bool ReverseSorting);

public static class AssetListSortHelper
{
    [ThreadStatic]
    private static long linkCountParseCount;

    internal static long LinkCountParseCount => linkCountParseCount;

    internal static void ResetLinkCountParseCount() => linkCountParseCount = 0;

    public static int ParseLinkCount(string linksText)
    {
        linkCountParseCount++;
        if (string.IsNullOrEmpty(linksText) || linksText == "-")
            return -1;

        return int.TryParse(linksText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count)
            ? count
            : -1;
    }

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
            comp = ParseLinkCount(x.ColumnText).CompareTo(ParseLinkCount(y.ColumnText));
        }
        else
        {
            comp = string.Compare(x.ColumnText, y.ColumnText, StringComparison.OrdinalIgnoreCase);
        }

        return reverseSorting ? -comp : comp;
    }

    internal static int CompareRows(AssetListRow x, AssetListRow y, int column, bool reverseSorting)
    {
        if (ReferenceEquals(x, y))
            return 0;
        if (x is null)
            return reverseSorting ? 1 : -1;
        if (y is null)
            return reverseSorting ? -1 : 1;

        int comp;
        if (column == 1)
        {
            comp = x.AssetID.CompareTo(y.AssetID);
        }
        else if (column == 4)
        {
            comp = x.LinkCount.CompareTo(y.LinkCount);
        }
        else
        {
            comp = string.Compare(x.Texts[column], y.Texts[column], StringComparison.OrdinalIgnoreCase);
        }

        return reverseSorting ? -comp : comp;
    }
}
