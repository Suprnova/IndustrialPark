using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;

namespace IndustrialPark.MainWindow.Forms
{
    internal sealed class BuildIsoWatcherController : IDisposable
    {
        public const string FileWatchingDisabledStatus = "File watching disabled for this directory.";
        private static readonly TimeSpan DefaultDebounceDelay = TimeSpan.FromMilliseconds(150);

        private readonly object syncLock = new();
        private readonly FileSystemEventDebouncer debouncer;
        private readonly Action<FileSystemRefreshBatch> onRefreshDebounced;
        private readonly Func<string, string, bool> tryHandleRename;
        private readonly Func<string, bool> tryHandleDelete;
        private readonly Action<string, Exception> onInitializeError;
        private readonly Action<string> onWatcherError;
        private readonly Action onWatchingEnabled;
        private readonly Func<string, FileSystemWatcher> watcherFactory;
        private readonly int maxDirtyRelativePaths;
        private readonly HashSet<string> deferredDirtyRelativePaths = new(StringComparer.OrdinalIgnoreCase);

        private FileSystemWatcher activeWatcher;
        private bool suspendedForBuild;
        private FileSystemRefreshKind deferredKind = FileSystemRefreshKind.None;
        private bool deferredRequiresAllKeys;
        private string deferredWatcherError;
        private bool disposed;

        public BuildIsoWatcherController(
            Action<FileSystemRefreshBatch> onRefreshDebounced,
            Func<string, string, bool> tryHandleRename,
            Func<string, bool> tryHandleDelete,
            Action<string, Exception> onInitializeError = null,
            Action<string> onWatcherError = null,
            Action onWatchingEnabled = null,
            ISynchronizeInvoke synchronizingObject = null,
            Func<string, FileSystemWatcher> watcherFactory = null,
            TimeSpan? debounceDelay = null,
            int maxDirtyRelativePaths = FileSystemEventDebouncer.DefaultMaxDirtyRelativePaths)
        {
            this.onRefreshDebounced = onRefreshDebounced ?? throw new ArgumentNullException(nameof(onRefreshDebounced));
            this.tryHandleRename = tryHandleRename ?? throw new ArgumentNullException(nameof(tryHandleRename));
            this.tryHandleDelete = tryHandleDelete ?? throw new ArgumentNullException(nameof(tryHandleDelete));
            this.onInitializeError = onInitializeError;
            this.onWatcherError = onWatcherError;
            this.onWatchingEnabled = onWatchingEnabled;
            this.watcherFactory = watcherFactory ?? (path => CreateDefaultWatcher(path, synchronizingObject));
            this.maxDirtyRelativePaths = maxDirtyRelativePaths;

            debouncer = new FileSystemEventDebouncer(
                debounceDelay ?? DefaultDebounceDelay,
                HandleDebouncedRefresh,
                maxDirtyRelativePaths);
        }

        public FileSystemWatcher ActiveWatcher => activeWatcher;

        public bool HasActiveWatcher => activeWatcher != null;

        public bool IsSuspendedForBuild
        {
            get
            {
                lock (syncLock)
                    return suspendedForBuild;
            }
        }

        public void SuspendForBuild()
        {
            lock (syncLock)
            {
                if (disposed)
                    return;

                suspendedForBuild = true;
            }

            debouncer.CancelPending();
        }

        public void ResumeAfterBuild()
        {
            string errorToEmit;
            FileSystemRefreshBatch batchToEmit;

            lock (syncLock)
            {
                if (disposed || !suspendedForBuild)
                    return;

                suspendedForBuild = false;
                errorToEmit = deferredWatcherError;
                deferredWatcherError = null;
                batchToEmit = errorToEmit == null ? TakeDeferredBatchLocked() : null;
                ClearDeferredRefreshLocked();
            }

            if (errorToEmit != null)
                onWatcherError?.Invoke(errorToEmit);
            else if (batchToEmit != null)
                onRefreshDebounced(batchToEmit);
        }

        public bool Initialize(string path)
        {
            if (disposed)
                return false;

            StopWatcher();

            FileSystemWatcher watcher = null;
            try
            {
                watcher = watcherFactory(path);
                watcher.Renamed += HandleRenamed;
                watcher.Changed += HandleChanged;
                watcher.Deleted += HandleDeleted;
                watcher.Created += HandleCreated;
                watcher.Error += HandleError;
                watcher.EnableRaisingEvents = true;
                activeWatcher = watcher;
                watcher = null;

                onWatchingEnabled?.Invoke();
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or Win32Exception)
            {
                if (watcher != null)
                {
                    UnsubscribeAndDispose(watcher);
                }

                onInitializeError?.Invoke(path, ex);
                return false;
            }
        }

        public void StopWatcher()
        {
            debouncer?.CancelPending();

            FileSystemWatcher watcher = activeWatcher;
            activeWatcher = null;
            if (watcher == null)
                return;

            UnsubscribeAndDispose(watcher);
        }

        public void ScheduleRefresh(FileSystemRefreshKind kind, string relativePath = null)
        {
            if (kind == FileSystemRefreshKind.None)
                return;

            lock (syncLock)
            {
                if (disposed)
                    return;

                if (suspendedForBuild)
                {
                    RecordDeferredRefreshLocked(kind, relativePath);
                    return;
                }
            }

            debouncer.Schedule(kind, relativePath);
        }

        internal void HandleRenamed(object sender, RenamedEventArgs e)
        {
            lock (syncLock)
            {
                if (disposed)
                    return;

                if (suspendedForBuild)
                {
                    RecordDeferredRefreshLocked(FileSystemRefreshKind.FullRebuild, null);
                    return;
                }
            }

            if (!tryHandleRename(e.OldName, e.Name))
                ScheduleRefresh(FileSystemRefreshKind.FullRebuild);
        }

        internal void HandleDeleted(object sender, FileSystemEventArgs e)
        {
            lock (syncLock)
            {
                if (disposed)
                    return;

                if (suspendedForBuild)
                {
                    RecordDeferredRefreshLocked(FileSystemRefreshKind.FullRebuild, null);
                    return;
                }
            }

            if (!tryHandleDelete(e.Name))
                ScheduleRefresh(FileSystemRefreshKind.FullRebuild);
        }

        internal void HandleChanged(object sender, FileSystemEventArgs e)
        {
            if (disposed)
                return;

            if (e.ChangeType != WatcherChangeTypes.Renamed)
                ScheduleRefresh(FileSystemRefreshKind.SizeOnly, e.Name);
        }

        internal void HandleCreated(object sender, FileSystemEventArgs e)
        {
            if (disposed)
                return;

            ScheduleRefresh(FileSystemRefreshKind.FullRebuild);
        }

        internal void HandleError(object sender, ErrorEventArgs e)
        {
            if (disposed)
                return;

            FileSystemWatcher watcher = activeWatcher;
            if (watcher == null)
                return;

            if (sender != null && !ReferenceEquals(sender, watcher))
                return;

            StopWatcher();
            string formattedError = BuildISOHelper.FormatFileSystemWatcherErrorMessage(e?.GetException());

            lock (syncLock)
            {
                if (disposed)
                    return;

                if (suspendedForBuild)
                {
                    deferredWatcherError ??= formattedError;
                    ClearDeferredRefreshLocked();
                    return;
                }
            }

            onWatcherError?.Invoke(formattedError);
        }

        public void Dispose()
        {
            lock (syncLock)
            {
                if (disposed)
                    return;

                disposed = true;
                suspendedForBuild = false;
                deferredWatcherError = null;
                ClearDeferredRefreshLocked();
            }

            StopWatcher();
            debouncer.Dispose();
        }

        private void HandleDebouncedRefresh(FileSystemRefreshBatch batch)
        {
            if (batch == null || batch.Kind == FileSystemRefreshKind.None)
                return;

            lock (syncLock)
            {
                if (disposed)
                    return;

                if (suspendedForBuild)
                {
                    RecordDeferredBatchLocked(batch);
                    return;
                }
            }

            onRefreshDebounced(batch);
        }

        private void RecordDeferredBatchLocked(FileSystemRefreshBatch batch)
        {
            if (batch.Kind == FileSystemRefreshKind.FullRebuild)
            {
                RecordDeferredRefreshLocked(FileSystemRefreshKind.FullRebuild, null);
            }
            else if (batch.Kind == FileSystemRefreshKind.SizeOnly)
            {
                if (batch.RequiresAllKeys || batch.DirtyRelativePaths.Count == 0)
                {
                    RecordDeferredRefreshLocked(FileSystemRefreshKind.SizeOnly, null);
                }
                else
                {
                    foreach (string path in batch.DirtyRelativePaths)
                        RecordDeferredRefreshLocked(FileSystemRefreshKind.SizeOnly, path);
                }
            }
        }

        private void RecordDeferredRefreshLocked(FileSystemRefreshKind kind, string relativePath)
        {
            if (kind == FileSystemRefreshKind.None || deferredWatcherError != null)
                return;

            if (kind > deferredKind)
                deferredKind = kind;

            if (deferredKind == FileSystemRefreshKind.FullRebuild)
            {
                deferredDirtyRelativePaths.Clear();
                deferredRequiresAllKeys = false;
            }
            else if (deferredKind == FileSystemRefreshKind.SizeOnly && !deferredRequiresAllKeys)
            {
                string normalizedPath = BuildIsoDirectoryScanner.NormalizeRelativePath(relativePath);
                if (string.IsNullOrEmpty(normalizedPath))
                {
                    deferredRequiresAllKeys = true;
                    deferredDirtyRelativePaths.Clear();
                }
                else if (deferredDirtyRelativePaths.Count >= maxDirtyRelativePaths &&
                         !deferredDirtyRelativePaths.Contains(normalizedPath))
                {
                    deferredRequiresAllKeys = true;
                    deferredDirtyRelativePaths.Clear();
                }
                else
                {
                    deferredDirtyRelativePaths.Add(normalizedPath);
                }
            }
        }

        private FileSystemRefreshBatch TakeDeferredBatchLocked()
        {
            if (deferredKind == FileSystemRefreshKind.None)
                return null;

            FileSystemRefreshKind kindToRun = deferredKind;
            bool requiresAllKeys = kindToRun == FileSystemRefreshKind.SizeOnly && deferredRequiresAllKeys;
            string[] dirtyPaths = kindToRun == FileSystemRefreshKind.SizeOnly && !requiresAllKeys && deferredDirtyRelativePaths.Count > 0
                ? new string[deferredDirtyRelativePaths.Count]
                : Array.Empty<string>();
            if (dirtyPaths.Length > 0)
                deferredDirtyRelativePaths.CopyTo(dirtyPaths);

            ClearDeferredRefreshLocked();
            return new FileSystemRefreshBatch(kindToRun, dirtyPaths, requiresAllKeys);
        }

        private void ClearDeferredRefreshLocked()
        {
            deferredKind = FileSystemRefreshKind.None;
            deferredRequiresAllKeys = false;
            deferredDirtyRelativePaths.Clear();
        }

        private static FileSystemWatcher CreateDefaultWatcher(string path, ISynchronizeInvoke synchronizingObject) =>
            new(path)
            {
                IncludeSubdirectories = true,
                Filter = "*.*",
                NotifyFilter = NotifyFilters.Attributes | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
                SynchronizingObject = synchronizingObject,
            };

        private void UnsubscribeAndDispose(FileSystemWatcher watcher)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
            }
            catch (ObjectDisposedException)
            {
            }

            watcher.Renamed -= HandleRenamed;
            watcher.Changed -= HandleChanged;
            watcher.Deleted -= HandleDeleted;
            watcher.Created -= HandleCreated;
            watcher.Error -= HandleError;

            try
            {
                watcher.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }
}
