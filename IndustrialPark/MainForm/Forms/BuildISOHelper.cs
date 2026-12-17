using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark
{
    internal static class BuildISOHelper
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

    internal enum FileSystemRefreshKind
    {
        None = 0,
        SizeOnly = 1,
        FullRebuild = 2,
    }

    internal sealed class FileSystemEventDebouncer : IDisposable
    {
        private readonly object syncLock = new();
        private readonly TimeSpan delay;
        private readonly Action<FileSystemRefreshKind> onFlush;
        private readonly System.Threading.Timer timer;
        private FileSystemRefreshKind pendingKind = FileSystemRefreshKind.None;
        private bool disposed;

        public FileSystemEventDebouncer(TimeSpan delay, Action<FileSystemRefreshKind> onFlush)
        {
            this.delay = delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
            this.onFlush = onFlush ?? throw new ArgumentNullException(nameof(onFlush));
            timer = new System.Threading.Timer(OnTimerElapsed, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        public void Schedule(FileSystemRefreshKind kind)
        {
            if (kind == FileSystemRefreshKind.None)
                return;

            lock (syncLock)
            {
                if (disposed)
                    return;

                if (kind > pendingKind)
                    pendingKind = kind;

                timer.Change(delay, Timeout.InfiniteTimeSpan);
            }
        }

        public void CancelPending()
        {
            lock (syncLock)
            {
                pendingKind = FileSystemRefreshKind.None;
                if (!disposed)
                    timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
        }

        private void OnTimerElapsed(object state)
        {
            FileSystemRefreshKind kindToRun;
            lock (syncLock)
            {
                if (disposed || pendingKind == FileSystemRefreshKind.None)
                    return;

                kindToRun = pendingKind;
                pendingKind = FileSystemRefreshKind.None;
            }

            onFlush(kindToRun);
        }

        public void Dispose()
        {
            lock (syncLock)
            {
                if (disposed)
                    return;
                disposed = true;
                pendingKind = FileSystemRefreshKind.None;
            }

            timer.Dispose();
        }
    }
}
