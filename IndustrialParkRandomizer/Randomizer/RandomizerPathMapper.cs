using System;
using System.IO;

namespace IndustrialPark.Randomizer
{
    public static class RandomizerPathMapper
    {
        public static string ResolveSourceRoot(string backupDir, string destinationDir)
        {
            if (string.IsNullOrWhiteSpace(destinationDir))
                throw new ArgumentException("Destination directory cannot be null or empty.", nameof(destinationDir));

            string effectiveSource = string.IsNullOrWhiteSpace(backupDir) ? destinationDir : backupDir;
            return NormalizeDirectoryPath(effectiveSource);
        }

        public static string ResolveSourceFile(string backupDir, string destinationDir, params string[] relativeSegments)
        {
            string sourceRoot = ResolveSourceRoot(backupDir, destinationDir);
            if (relativeSegments == null || relativeSegments.Length == 0)
                return sourceRoot;

            return Path.Combine(sourceRoot, Path.Combine(relativeSegments));
        }

        public static string MapToDestination(string backupDir, string destinationDir, string sourceFilePath)
        {
            if (string.IsNullOrWhiteSpace(sourceFilePath))
                throw new ArgumentException("Source file path cannot be null or empty.", nameof(sourceFilePath));

            string normalizedDest = NormalizeDirectoryPath(destinationDir);
            string relativePath = GetRelativePathFromSource(backupDir, destinationDir, sourceFilePath);
            return Path.Combine(normalizedDest, relativePath);
        }

        public static string GetRelativePathFromSource(string backupDir, string destinationDir, string sourceFilePath)
        {
            if (string.IsNullOrWhiteSpace(sourceFilePath))
                throw new ArgumentException("Source file path cannot be null or empty.", nameof(sourceFilePath));

            string sourceRoot = ResolveSourceRoot(backupDir, destinationDir);
            string normalizedFile = NormalizeFilePath(sourceFilePath);
            string alignedFile = AlignPrefixCasing(sourceRoot, normalizedFile);
            return Path.GetRelativePath(sourceRoot, alignedFile);
        }

        public static bool IsInPlace(string backupDir, string destinationDir)
        {
            string sourceRoot = ResolveSourceRoot(backupDir, destinationDir);
            string normalizedDest = NormalizeDirectoryPath(destinationDir);
            return string.Equals(sourceRoot, normalizedDest, StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeDirectoryPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Directory path cannot be null or empty.", nameof(path));

            string normalizedSeparators = NormalizeSeparators(path);
            string fullPath = Path.GetFullPath(normalizedSeparators);
            return Path.TrimEndingDirectorySeparator(fullPath);
        }

        private static string NormalizeFilePath(string path)
        {
            string normalizedSeparators = NormalizeSeparators(path);
            return Path.GetFullPath(normalizedSeparators);
        }

        private static string NormalizeSeparators(string path)
        {
            return path
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);
        }

        private static string AlignPrefixCasing(string normalizedRoot, string normalizedPath)
        {
            if (string.Equals(normalizedPath, normalizedRoot, StringComparison.OrdinalIgnoreCase))
                return normalizedRoot;

            if (normalizedRoot.EndsWith(Path.DirectorySeparatorChar))
            {
                if (normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                    return normalizedRoot + normalizedPath.Substring(normalizedRoot.Length);
                return normalizedPath;
            }

            if (normalizedPath.Length > normalizedRoot.Length &&
                normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase) &&
                normalizedPath[normalizedRoot.Length] == Path.DirectorySeparatorChar)
            {
                return normalizedRoot + normalizedPath.Substring(normalizedRoot.Length);
            }

            return normalizedPath;
        }
    }
}
