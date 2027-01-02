using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Threading;

namespace IndustrialPark.MainWindow.Forms
{
    internal static class BuildIsoDirectoryScanner
    {
        public static string NormalizeRelativePath(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath))
                return string.Empty;

            return relativePath
                .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)
                .Trim(Path.DirectorySeparatorChar);
        }

        public static string GetRelativePathKey(string rootDirectory, string fullPath)
        {
            if (string.IsNullOrEmpty(rootDirectory) || string.IsNullOrEmpty(fullPath))
                return string.Empty;

            string normalizedRoot = Path.GetFullPath(rootDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normalizedFull = Path.GetFullPath(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            if (string.Equals(normalizedRoot, normalizedFull, StringComparison.OrdinalIgnoreCase))
                return string.Empty;

            string relative = Path.GetRelativePath(rootDirectory, fullPath);
            if (relative == ".")
                return string.Empty;

            return NormalizeRelativePath(relative);
        }

        public static BuildIsoScanResult ScanDirectoryTree(string rootDirectory, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(rootDirectory))
                throw new ArgumentException("Root directory must be provided.", nameof(rootDirectory));

            string normalizedRoot = Path.GetFullPath(rootDirectory);
            var rootInfo = new DirectoryInfo(normalizedRoot);
            var fileLengths = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            BuildIsoDirectorySnapshot rootSnapshot = ScanDirectorySnapshot(rootInfo, string.Empty, fileLengths, cancellationToken);
            return new BuildIsoScanResult(normalizedRoot, rootSnapshot, fileLengths);
        }

        private static BuildIsoDirectorySnapshot ScanDirectorySnapshot(
            DirectoryInfo directoryInfo,
            string dirRelativeKey,
            Dictionary<string, long> fileLengths,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var directories = new List<BuildIsoDirectorySnapshot>();
            var files = new List<BuildIsoFileSnapshot>();

            DirectoryInfo[] childDirs;
            try
            {
                childDirs = directoryInfo.GetDirectories();
            }
            catch (IOException)
            {
                childDirs = [];
            }
            catch (UnauthorizedAccessException)
            {
                childDirs = [];
            }

            foreach (var directory in childDirs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string childDirRelativeKey = string.IsNullOrEmpty(dirRelativeKey)
                    ? directory.Name
                    : Path.Combine(dirRelativeKey, directory.Name);
                directories.Add(ScanDirectorySnapshot(directory, childDirRelativeKey, fileLengths, cancellationToken));
            }

            FileInfo[] childFiles;
            try
            {
                childFiles = directoryInfo.GetFiles();
            }
            catch (IOException)
            {
                childFiles = [];
            }
            catch (UnauthorizedAccessException)
            {
                childFiles = [];
            }

            foreach (var file in childFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();

                long length;
                try
                {
                    length = file.Length;
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }

                string fileRelativeKey = string.IsNullOrEmpty(dirRelativeKey)
                    ? file.Name
                    : Path.Combine(dirRelativeKey, file.Name);
                fileLengths[fileRelativeKey] = length;
                files.Add(new BuildIsoFileSnapshot(file.Name, fileRelativeKey, file.FullName, file.Extension, length));
            }

            return new BuildIsoDirectorySnapshot(directoryInfo.Name, dirRelativeKey, directories, files);
        }

        public static Dictionary<string, long> RefreshCachedFileSizes(
            string rootDirectory,
            IEnumerable<string> relativeKeys,
            CancellationToken cancellationToken = default)
        {
            var refreshed = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(rootDirectory) || relativeKeys == null)
                return refreshed;

            foreach (string rawKey in relativeKeys)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string normalizedKey = NormalizeRelativePath(rawKey);
                if (string.IsNullOrEmpty(normalizedKey))
                    continue;

                try
                {
                    string filePath = Path.Combine(rootDirectory, normalizedKey);
                    refreshed[normalizedKey] = new FileInfo(filePath).Length;
                }
                catch (FileNotFoundException)
                {
                }
                catch (DirectoryNotFoundException)
                {
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
                catch (ArgumentException)
                {
                }
                catch (NotSupportedException)
                {
                }
                catch (SecurityException)
                {
                }
            }

            return refreshed;
        }

        public static void MergeRefreshedFileSizes(
            Dictionary<string, long> cachedFileLengths,
            IEnumerable<string> dirtyRelativeKeys,
            IReadOnlyDictionary<string, long> refreshedSizes)
        {
            if (cachedFileLengths == null || dirtyRelativeKeys == null)
                return;

            foreach (string rawKey in dirtyRelativeKeys)
            {
                string normalizedKey = NormalizeRelativePath(rawKey);
                if (string.IsNullOrEmpty(normalizedKey))
                    continue;

                if (refreshedSizes != null && refreshedSizes.TryGetValue(normalizedKey, out long length))
                    cachedFileLengths[normalizedKey] = length;
                else
                    cachedFileLengths.Remove(normalizedKey);
            }
        }

        public static void UpdateCachedFileLengthsOnRename(
            Dictionary<string, long> cachedFileLengths,
            string oldRelativePath,
            string newRelativePath)
        {
            if (cachedFileLengths == null || cachedFileLengths.Count == 0)
                return;

            string normalizedOld = NormalizeRelativePath(oldRelativePath);
            string normalizedNew = NormalizeRelativePath(newRelativePath);
            if (string.IsNullOrEmpty(normalizedOld) || string.IsNullOrEmpty(normalizedNew))
                return;

            string oldDirPrefix = normalizedOld + Path.DirectorySeparatorChar;
            var updates = new List<(string OldKey, string NewKey, long Length)>();

            foreach (var kvp in cachedFileLengths)
            {
                if (string.Equals(kvp.Key, normalizedOld, StringComparison.OrdinalIgnoreCase))
                {
                    updates.Add((kvp.Key, normalizedNew, kvp.Value));
                }
                else if (kvp.Key.StartsWith(oldDirPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    updates.Add((kvp.Key, normalizedNew + kvp.Key.Substring(normalizedOld.Length), kvp.Value));
                }
            }

            foreach (var (oldKey, _, _) in updates)
                cachedFileLengths.Remove(oldKey);

            foreach (var (_, newKey, length) in updates)
                cachedFileLengths[newKey] = length;
        }

        public static void RemoveCachedFileLengths(
            Dictionary<string, long> cachedFileLengths,
            string relativePath)
        {
            if (cachedFileLengths == null || cachedFileLengths.Count == 0)
                return;

            string normalized = NormalizeRelativePath(relativePath);
            if (string.IsNullOrEmpty(normalized))
                return;

            string dirPrefix = normalized + Path.DirectorySeparatorChar;
            var toRemove = new List<string>();

            foreach (string key in cachedFileLengths.Keys)
            {
                if (string.Equals(key, normalized, StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    toRemove.Add(key);
                }
            }

            foreach (string key in toRemove)
                cachedFileLengths.Remove(key);
        }
    }
}
