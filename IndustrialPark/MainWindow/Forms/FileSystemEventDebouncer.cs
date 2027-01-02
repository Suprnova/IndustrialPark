using System;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark.MainWindow.Forms
{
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
                    string normalizedPath = BuildIsoDirectoryScanner.NormalizeRelativePath(relativePath);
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
