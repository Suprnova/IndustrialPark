using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Other;

public static class ExportPathSanitizer
{
    public const string DefaultFallbackName = "unnamed";
    public const int DefaultMaxFileNameLength = 200;

    private static readonly HashSet<char> InvalidFileNameChars = BuildInvalidFileNameChars();

    private static readonly HashSet<string> ReservedWindowsDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> ReservedWindowsDeviceNamesLookup =
        ReservedWindowsDeviceNames.GetAlternateLookup<ReadOnlySpan<char>>();

    internal readonly struct ConfinedBaseDirectory
    {
        public string FullPath { get; }
        public string NormalizedPrefix { get; }

        private ConfinedBaseDirectory(string fullPath, string normalizedPrefix)
        {
            FullPath = fullPath;
            NormalizedPrefix = normalizedPrefix;
        }

        public static ConfinedBaseDirectory Create(string baseDirectory)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
            string fullBaseDirectory = Path.GetFullPath(baseDirectory);
            return new ConfinedBaseDirectory(fullBaseDirectory, NormalizeBasePrefix(fullBaseDirectory));
        }

        internal static ConfinedBaseDirectory FromCanonicalFullPath(string fullBaseDirectory)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fullBaseDirectory);
            return new ConfinedBaseDirectory(fullBaseDirectory, NormalizeBasePrefix(fullBaseDirectory));
        }

        private static string NormalizeBasePrefix(string fullBaseDirectory) =>
            fullBaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
    }

    private static HashSet<char> BuildInvalidFileNameChars()
    {
        var chars = new HashSet<char>(Path.GetInvalidFileNameChars());
        // Always include Windows-disallowed filename characters even when running on Linux/macOS.
        foreach (char c in new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' })
            chars.Add(c);
        return chars;
    }

    public static string SanitizeFileName(
        string name,
        string fallbackName = DefaultFallbackName,
        int maxLength = DefaultMaxFileNameLength)
    {
        if (maxLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxLength), "Maximum filename length must be positive.");

        string safeFallback = string.IsNullOrEmpty(fallbackName) ? string.Empty : fallbackName;

        if (string.IsNullOrWhiteSpace(name))
            return safeFallback;

        if (IsAlreadySafeFileName(name, maxLength))
            return name;

        Span<char> buffer = name.Length <= 256
            ? stackalloc char[name.Length]
            : new char[name.Length];
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            buffer[i] = (char.IsControl(c) || InvalidFileNameChars.Contains(c)) ? '_' : c;
        }

        string sanitized = new string(buffer.Trim(" .".AsSpan()));
        while (sanitized.Contains("..", StringComparison.Ordinal))
            sanitized = sanitized.Replace("..", "_", StringComparison.Ordinal);

        sanitized = sanitized.Trim(' ', '.');

        if (sanitized.Length > maxLength)
            sanitized = sanitized[..maxLength].Trim(' ', '.');

        if (string.IsNullOrEmpty(sanitized))
            return safeFallback;

        if (IsReservedWindowsDeviceName(sanitized.AsSpan()))
        {
            sanitized = "_" + sanitized;
            if (sanitized.Length > maxLength)
                sanitized = sanitized[..maxLength].TrimEnd(' ', '.');
        }

        return string.IsNullOrEmpty(sanitized) ? safeFallback : sanitized;
    }

    private static bool IsAlreadySafeFileName(string name, int maxLength)
    {
        if (name.Length > maxLength)
            return false;

        char first = name[0];
        char last = name[^1];
        if (first == ' ' || first == '.' || last == ' ' || last == '.')
            return false;

        bool prevWasDot = false;
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (char.IsControl(c) || InvalidFileNameChars.Contains(c))
                return false;
            if (c == '.')
            {
                if (prevWasDot)
                    return false;
                prevWasDot = true;
            }
            else
            {
                prevWasDot = false;
            }
        }

        return !IsReservedWindowsDeviceName(name.AsSpan());
    }

    public static string SanitizeFileNameWithExtension(
        string name,
        string extension,
        string fallbackName = DefaultFallbackName,
        int maxLength = DefaultMaxFileNameLength)
    {
        if (maxLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxLength), "Maximum filename length must be positive.");

        if (string.IsNullOrEmpty(extension))
            return SanitizeFileName(name, fallbackName, maxLength);

        ValidateSuffixOrExtension(extension);

        int stemBudget = Math.Max(1, maxLength - extension.Length);
        string safeStem = SanitizeFileName(name, fallbackName, stemBudget);
        if (string.IsNullOrEmpty(safeStem))
            safeStem = DefaultFallbackName;

        if (safeStem.Length > stemBudget)
            safeStem = safeStem[..stemBudget].TrimEnd(' ', '.');

        if (string.IsNullOrEmpty(safeStem))
            safeStem = DefaultFallbackName;

        string combined = safeStem + extension;
        if (IsReservedWindowsDeviceName(combined.AsSpan()))
        {
            int prefixedStemBudget = Math.Max(1, stemBudget - 1);
            if (safeStem.Length > prefixedStemBudget)
                safeStem = safeStem[..prefixedStemBudget].TrimEnd(' ', '.');
            combined = "_" + safeStem + extension;
        }

        return combined;
    }

    public static string CombineSafePath(
        string baseDirectory,
        string rawName,
        string extension = null,
        string fallbackName = DefaultFallbackName,
        int maxLength = DefaultMaxFileNameLength)
    {
        var confinedBase = ConfinedBaseDirectory.Create(baseDirectory);
        return CombineSafePath(in confinedBase, rawName, extension, fallbackName, maxLength);
    }

    internal static string CombineSafePath(
        in ConfinedBaseDirectory baseDirectory,
        string rawName,
        string extension = null,
        string fallbackName = DefaultFallbackName,
        int maxLength = DefaultMaxFileNameLength)
    {
        string safeFileName = string.IsNullOrEmpty(extension)
            ? SanitizeFileName(rawName, fallbackName, maxLength)
            : SanitizeFileNameWithExtension(rawName, extension, fallbackName, maxLength);

        if (string.IsNullOrEmpty(safeFileName))
            safeFileName = DefaultFallbackName;

        string candidatePath = Path.Combine(baseDirectory.FullPath, safeFileName);
        return EnsureConfinedPath(in baseDirectory, candidatePath);
    }

    public static string CombineSafeUniquePath(
        string baseDirectory,
        string rawName,
        ISet<string> usedFileNames,
        string extension = null,
        string fallbackName = DefaultFallbackName,
        int maxLength = DefaultMaxFileNameLength)
    {
        var confinedBase = ConfinedBaseDirectory.Create(baseDirectory);
        return CombineSafeUniquePath(in confinedBase, rawName, usedFileNames, extension, fallbackName, maxLength);
    }

    internal static string CombineSafeUniquePath(
        in ConfinedBaseDirectory baseDirectory,
        string rawName,
        ISet<string> usedFileNames,
        string extension = null,
        string fallbackName = DefaultFallbackName,
        int maxLength = DefaultMaxFileNameLength)
    {
        string safeFileName = string.IsNullOrEmpty(extension)
            ? SanitizeFileName(rawName, fallbackName, maxLength)
            : SanitizeFileNameWithExtension(rawName, extension, fallbackName, maxLength);

        if (string.IsNullOrEmpty(safeFileName))
            safeFileName = DefaultFallbackName;

        if (usedFileNames != null && !usedFileNames.Add(safeFileName))
        {
            string splitExtension = !string.IsNullOrEmpty(extension)
                ? extension
                : Path.GetExtension(safeFileName);
            string baseStem = !string.IsNullOrEmpty(splitExtension) &&
                              safeFileName.Length > splitExtension.Length &&
                              safeFileName.EndsWith(splitExtension, StringComparison.OrdinalIgnoreCase)
                ? safeFileName[..^splitExtension.Length]
                : safeFileName;
            if (string.IsNullOrEmpty(baseStem))
            {
                baseStem = safeFileName;
                splitExtension = string.Empty;
            }

            int counter = 1;
            string uniqueFileName;
            do
            {
                string suffix = "_" + counter.ToString();
                int stemBudget = Math.Max(1, maxLength - suffix.Length - splitExtension.Length);
                string trimmedStem = baseStem.Length > stemBudget
                    ? baseStem[..stemBudget].TrimEnd(' ', '.')
                    : baseStem;
                if (string.IsNullOrEmpty(trimmedStem))
                    trimmedStem = DefaultFallbackName;

                uniqueFileName = trimmedStem + suffix + splitExtension;
                counter++;
            }
            while (!usedFileNames.Add(uniqueFileName));

            safeFileName = uniqueFileName;
        }

        string candidatePath = Path.Combine(baseDirectory.FullPath, safeFileName);
        return EnsureConfinedPath(in baseDirectory, candidatePath);
    }

    internal static string EnsureConfinedPath(string baseDirectory, string candidatePath)
    {
        var confinedBase = ConfinedBaseDirectory.Create(baseDirectory);
        return EnsureConfinedPath(in confinedBase, candidatePath);
    }

    internal static string EnsureConfinedPath(in ConfinedBaseDirectory baseDirectory, string candidatePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory.FullPath, nameof(baseDirectory));
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory.NormalizedPrefix, nameof(baseDirectory));
        ArgumentException.ThrowIfNullOrWhiteSpace(candidatePath);

        string fullTargetPath = Path.GetFullPath(candidatePath);

        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!fullTargetPath.StartsWith(baseDirectory.NormalizedPrefix, comparison) ||
            fullTargetPath.Length <= baseDirectory.NormalizedPrefix.Length)
        {
            throw new InvalidOperationException(
                $"Resolved export path '{fullTargetPath}' escapes target directory '{baseDirectory.FullPath}'.");
        }

        ReadOnlySpan<char> relativeSegment = fullTargetPath.AsSpan(baseDirectory.NormalizedPrefix.Length);
        if (relativeSegment.IndexOf(Path.DirectorySeparatorChar) >= 0 ||
            relativeSegment.IndexOf(Path.AltDirectorySeparatorChar) >= 0)
        {
            throw new InvalidOperationException(
                $"Resolved export path '{fullTargetPath}' must stay directly inside target directory '{baseDirectory.FullPath}'.");
        }

        return fullTargetPath;
    }

    internal static bool IsReservedWindowsDeviceName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return false;

        return IsReservedWindowsDeviceName(fileName.AsSpan());
    }

    private static bool IsReservedWindowsDeviceName(ReadOnlySpan<char> fileName)
    {
        if (fileName.IsWhiteSpace())
            return false;

        int dotIndex = fileName.IndexOf('.');
        ReadOnlySpan<char> stem = (dotIndex >= 0 ? fileName[..dotIndex] : fileName).TrimEnd(' ');
        return ReservedWindowsDeviceNamesLookup.Contains(stem);
    }

    private static void ValidateSuffixOrExtension(string suffix)
    {
        if (suffix.Contains("..", StringComparison.Ordinal))
            throw new ArgumentException("Export file extension or suffix must not contain traversal sequences.", nameof(suffix));

        foreach (char c in suffix)
        {
            if (char.IsControl(c) || InvalidFileNameChars.Contains(c))
                throw new ArgumentException($"Export file extension or suffix contains invalid character '{c}'.", nameof(suffix));
        }
    }
}
