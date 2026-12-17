using System;

namespace IndustrialPark.Archives;

public static class ArchiveSizeFormatter
{
    public static string FormatSize(int size) => FormatSize((long)size);

    public static string FormatSize(long size)
    {
        if (size <= 0)
            return "0 B";

        if (size <= 1024)
            return $"{size} B";

        string[] name = ["B", "KiB", "MiB", "GiB", "TiB"];

        int i = (int)Math.Floor(Math.Log(size, 1024));
        if (i >= name.Length)
            i = name.Length - 1;

        double s = Math.Round(size / Math.Pow(1024, i), 2);

        return $"{s} {name[i]}";
    }
}
