using System;

namespace IndustrialPark.Archives;

public static class ArchiveSizeFormatter
{
    public static string FormatSize(int size)
    {
        if (size <= 1024)
            return $"{size} B";

        string[] name = ["B", "KiB", "MiB", "GiB"];

        double i = Math.Floor(Math.Log(size, 1024));
        double s = Math.Round(size / Math.Pow(1024, i), 2);

        return $"{s} {name[(int)i]}";
    }
}
