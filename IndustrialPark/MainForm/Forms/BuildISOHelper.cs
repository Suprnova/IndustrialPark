using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark
{
    public enum BuildIsoCloseAction
    {
        AllowClose,
        CancelBuildAndDeferClose,
        CancelBuildAndAllowClose,
    }

    internal static class BuildISOHelper
    {
        public const int MaxRecentDirectories = 5;

        public static BuildIsoCloseAction EvaluateCloseAction(bool isBuilding, CloseReason closeReason)
        {
            if (!isBuilding)
                return BuildIsoCloseAction.AllowClose;

            if (closeReason == CloseReason.UserClosing)
                return BuildIsoCloseAction.CancelBuildAndDeferClose;

            return BuildIsoCloseAction.CancelBuildAndAllowClose;
        }

        public static string[] UpdateRecentDirectories(
            IEnumerable<string> existingDirectories,
            string selectedDirectory,
            int maxItems = MaxRecentDirectories)
        {
            if (maxItems <= 0)
                return Array.Empty<string>();

            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (existingDirectories != null)
            {
                foreach (string dir in existingDirectories)
                {
                    if (string.IsNullOrWhiteSpace(dir))
                        continue;

                    if (seen.Add(dir))
                        result.Add(dir);
                }
            }

            if (!string.IsNullOrWhiteSpace(selectedDirectory) && seen.Add(selectedDirectory))
                result.Add(selectedDirectory);

            if (result.Count > maxItems)
                result.RemoveRange(0, result.Count - maxItems);

            return result.ToArray();
        }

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

        public static string ResolveNodeAbsolutePath(string gameDirectory, TreeNode node)
        {
            if (string.IsNullOrEmpty(gameDirectory) || node == null)
                return string.Empty;

            if (node.Tag is string relativeKey)
                return string.IsNullOrEmpty(relativeKey)
                    ? gameDirectory
                    : Path.Combine(gameDirectory, relativeKey);

            return ResolveNodeAbsolutePath(gameDirectory, node.FullPath);
        }

        public static string ResolveNodeAbsolutePath(string gameDirectory, string nodeFullPath)
        {
            if (string.IsNullOrEmpty(gameDirectory))
                return nodeFullPath ?? string.Empty;

            if (string.IsNullOrEmpty(nodeFullPath))
                return gameDirectory;

            DirectoryInfo parent = Directory.GetParent(gameDirectory);
            if (parent != null)
                return Path.Combine(parent.FullName, nodeFullPath);

            // Drive root (e.g., "C:\") has no parent directory.
            // Strip the root node label prefix from nodeFullPath and combine with gameDirectory.
            string rootName = new DirectoryInfo(gameDirectory).Name;
            string trimmedRoot = rootName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normalizedNodePath = nodeFullPath.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);

            if (string.Equals(normalizedNodePath, rootName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalizedNodePath, trimmedRoot, StringComparison.OrdinalIgnoreCase))
                return gameDirectory;

            if (normalizedNodePath.StartsWith(rootName, StringComparison.OrdinalIgnoreCase))
            {
                string suffix = normalizedNodePath.Substring(rootName.Length).TrimStart(Path.DirectorySeparatorChar);
                return string.IsNullOrEmpty(suffix) ? gameDirectory : Path.Combine(gameDirectory, suffix);
            }

            if (normalizedNodePath.StartsWith(trimmedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                string suffix = normalizedNodePath.Substring(trimmedRoot.Length + 1).TrimStart(Path.DirectorySeparatorChar);
                return string.IsNullOrEmpty(suffix) ? gameDirectory : Path.Combine(gameDirectory, suffix);
            }

            return Path.Combine(gameDirectory, normalizedNodePath.TrimStart(Path.DirectorySeparatorChar));
        }

        public static string FormatIsoSizeSummary(long checkedBytes, long totalBytes) =>
            $"{ArchiveSizeFormatter.FormatSize(checkedBytes)}/{ArchiveSizeFormatter.FormatSize(totalBytes)}";

        public static string FormatFileSystemWatcherErrorMessage(Exception error)
        {
            string details = string.IsNullOrWhiteSpace(error?.Message)
                ? "Unknown filesystem watcher error."
                : error.Message.Trim();

            return $"Failed to watch for filesystem changes: {details}\nFileSystemWatcher is now disabled. Click Refresh to re-enable watching.";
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

        public static (long CheckedBytes, long TotalBytes) CalculateCachedIsoSizes(
            TreeNodeCollection nodes,
            IReadOnlyDictionary<string, long> cachedFileLengths)
        {
            if (nodes == null || cachedFileLengths == null || cachedFileLengths.Count == 0)
                return (0, 0);

            long checkedBytes = 0;
            long totalBytes = 0;
            AccumulateCachedIsoSizes(nodes, cachedFileLengths, ref checkedBytes, ref totalBytes);
            return (checkedBytes, totalBytes);
        }

        private static void AccumulateCachedIsoSizes(
            TreeNodeCollection nodes,
            IReadOnlyDictionary<string, long> cachedFileLengths,
            ref long checkedBytes,
            ref long totalBytes)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.ImageIndex != 0 &&
                    node.Tag is string relativeKey &&
                    cachedFileLengths.TryGetValue(relativeKey, out long fileSize))
                {
                    totalBytes += fileSize;
                    if (node.Checked)
                        checkedBytes += fileSize;
                }

                if (node.Nodes.Count > 0)
                    AccumulateCachedIsoSizes(node.Nodes, cachedFileLengths, ref checkedBytes, ref totalBytes);
            }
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

        public static bool TryRenameNodeByRelativePath(TreeNodeCollection nodes, string oldRelativePath, string newRelativePath)
        {
            string normalizedOld = NormalizeRelativePath(oldRelativePath);
            string normalizedNew = NormalizeRelativePath(newRelativePath);
            if (string.IsNullOrEmpty(normalizedOld) || string.IsNullOrEmpty(normalizedNew))
                return false;

            TreeNode match = FindNodeByRelativePath(nodes, normalizedOld);
            if (match == null)
                return false;

            match.Text = Path.GetFileName(normalizedNew);
            UpdateNodeRelativePathPrefix(match, normalizedOld, normalizedNew);
            return true;
        }

        public static bool TryDeleteNodeByRelativePath(TreeNodeCollection nodes, string relativePath)
        {
            string normalized = NormalizeRelativePath(relativePath);
            if (string.IsNullOrEmpty(normalized))
                return false;

            TreeNode match = FindNodeByRelativePath(nodes, normalized);
            if (match == null)
                return false;

            match.Remove();
            return true;
        }

        public static TreeNode FindNodeByRelativePath(TreeNodeCollection nodes, string normalizedRelativePath)
        {
            if (nodes == null)
                return null;

            foreach (TreeNode node in nodes)
            {
                if (node.Tag is string tagPath &&
                    string.Equals(tagPath, normalizedRelativePath, StringComparison.OrdinalIgnoreCase))
                {
                    return node;
                }

                if (node.Nodes.Count > 0)
                {
                    TreeNode childMatch = FindNodeByRelativePath(node.Nodes, normalizedRelativePath);
                    if (childMatch != null)
                        return childMatch;
                }
            }

            return null;
        }

        private static void UpdateNodeRelativePathPrefix(TreeNode node, string oldPrefix, string newPrefix)
        {
            if (node.Tag is string currentTag)
            {
                if (string.Equals(currentTag, oldPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    node.Tag = newPrefix;
                }
                else if (currentTag.StartsWith(oldPrefix + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    node.Tag = newPrefix + currentTag.Substring(oldPrefix.Length);
                }
            }

            foreach (TreeNode child in node.Nodes)
                UpdateNodeRelativePathPrefix(child, oldPrefix, newPrefix);
        }
    }

    internal sealed class BuildIsoFileSnapshot(string name, string relativeKey, string fullPath, string extension, long length)
    {
        public string Name { get; } = name;
        public string RelativeKey { get; } = relativeKey;
        public string FullPath { get; } = fullPath;
        public string Extension { get; } = extension;
        public long Length { get; } = length;
    }

    internal sealed class BuildIsoDirectorySnapshot(
        string name,
        string relativeKey,
        IReadOnlyList<BuildIsoDirectorySnapshot> directories,
        IReadOnlyList<BuildIsoFileSnapshot> files)
    {
        public string Name { get; } = name;
        public string RelativeKey { get; } = relativeKey;
        public IReadOnlyList<BuildIsoDirectorySnapshot> Directories { get; } = directories;
        public IReadOnlyList<BuildIsoFileSnapshot> Files { get; } = files;
    }

    internal sealed class BuildIsoScanResult(
        string rootDirectory,
        BuildIsoDirectorySnapshot root,
        Dictionary<string, long> fileLengths)
    {
        public string RootDirectory { get; } = rootDirectory;
        public BuildIsoDirectorySnapshot Root { get; } = root;
        public Dictionary<string, long> FileLengths { get; } = fileLengths;
    }

    internal enum FileSystemRefreshKind
    {
        None = 0,
        SizeOnly = 1,
        FullRebuild = 2,
    }

    internal sealed class FileSystemRefreshBatch(
        FileSystemRefreshKind kind,
        IReadOnlyList<string> dirtyRelativePaths,
        bool requiresAllKeys)
    {
        public FileSystemRefreshKind Kind { get; } = kind;
        public IReadOnlyList<string> DirtyRelativePaths { get; } = dirtyRelativePaths ?? Array.Empty<string>();
        public bool RequiresAllKeys { get; } = requiresAllKeys;
    }

    internal sealed class FileSystemEventDebouncer : IDisposable
    {
        public const int DefaultMaxDirtyRelativePaths = 256;

        private readonly object syncLock = new();
        private readonly TimeSpan delay;
        private readonly Action<FileSystemRefreshBatch> onFlush;
        private readonly int maxDirtyRelativePaths;
        private readonly HashSet<string> pendingDirtyRelativePaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly System.Threading.Timer timer;
        private FileSystemRefreshKind pendingKind = FileSystemRefreshKind.None;
        private bool pendingRequiresAllKeys;
        private bool disposed;

        public FileSystemEventDebouncer(TimeSpan delay, Action<FileSystemRefreshKind> onFlush)
            : this(delay, WrapKindCallback(onFlush))
        {
        }

        public FileSystemEventDebouncer(
            TimeSpan delay,
            Action<FileSystemRefreshBatch> onFlush,
            int maxDirtyRelativePaths = DefaultMaxDirtyRelativePaths)
        {
            if (maxDirtyRelativePaths <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxDirtyRelativePaths), "Maximum dirty relative paths must be positive.");

            this.delay = delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
            this.onFlush = onFlush ?? throw new ArgumentNullException(nameof(onFlush));
            this.maxDirtyRelativePaths = maxDirtyRelativePaths;
            timer = new System.Threading.Timer(OnTimerElapsed, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        private static Action<FileSystemRefreshBatch> WrapKindCallback(Action<FileSystemRefreshKind> onFlush)
        {
            if (onFlush == null)
                throw new ArgumentNullException(nameof(onFlush));

            return batch => onFlush(batch.Kind);
        }

        public void Schedule(FileSystemRefreshKind kind) => Schedule(kind, null);

        public void Schedule(FileSystemRefreshKind kind, string relativePath)
        {
            if (kind == FileSystemRefreshKind.None)
                return;

            lock (syncLock)
            {
                if (disposed)
                    return;

                if (kind > pendingKind)
                    pendingKind = kind;

                if (pendingKind == FileSystemRefreshKind.FullRebuild)
                {
                    pendingDirtyRelativePaths.Clear();
                    pendingRequiresAllKeys = false;
                }
                else if (pendingKind == FileSystemRefreshKind.SizeOnly && !pendingRequiresAllKeys)
                {
                    string normalizedPath = BuildISOHelper.NormalizeRelativePath(relativePath);
                    if (string.IsNullOrEmpty(normalizedPath))
                    {
                        pendingRequiresAllKeys = true;
                        pendingDirtyRelativePaths.Clear();
                    }
                    else if (pendingDirtyRelativePaths.Count >= maxDirtyRelativePaths &&
                             !pendingDirtyRelativePaths.Contains(normalizedPath))
                    {
                        pendingRequiresAllKeys = true;
                        pendingDirtyRelativePaths.Clear();
                    }
                    else
                    {
                        pendingDirtyRelativePaths.Add(normalizedPath);
                    }
                }

                timer.Change(delay, Timeout.InfiniteTimeSpan);
            }
        }

        public void CancelPending()
        {
            lock (syncLock)
            {
                pendingKind = FileSystemRefreshKind.None;
                pendingRequiresAllKeys = false;
                pendingDirtyRelativePaths.Clear();
                if (!disposed)
                    timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
        }

        private void OnTimerElapsed(object state)
        {
            FileSystemRefreshBatch batchToRun;
            lock (syncLock)
            {
                if (disposed || pendingKind == FileSystemRefreshKind.None)
                    return;

                FileSystemRefreshKind kindToRun = pendingKind;
                bool requiresAllKeys = kindToRun == FileSystemRefreshKind.SizeOnly && pendingRequiresAllKeys;
                string[] dirtyPaths = kindToRun == FileSystemRefreshKind.SizeOnly && !requiresAllKeys && pendingDirtyRelativePaths.Count > 0
                    ? new string[pendingDirtyRelativePaths.Count]
                    : Array.Empty<string>();
                if (dirtyPaths.Length > 0)
                    pendingDirtyRelativePaths.CopyTo(dirtyPaths);

                pendingKind = FileSystemRefreshKind.None;
                pendingRequiresAllKeys = false;
                pendingDirtyRelativePaths.Clear();

                batchToRun = new FileSystemRefreshBatch(kindToRun, dirtyPaths, requiresAllKeys);
            }

            onFlush(batchToRun);
        }

        public void Dispose()
        {
            lock (syncLock)
            {
                if (disposed)
                    return;
                disposed = true;
                pendingKind = FileSystemRefreshKind.None;
                pendingRequiresAllKeys = false;
                pendingDirtyRelativePaths.Clear();
            }

            timer.Dispose();
        }
    }
}
