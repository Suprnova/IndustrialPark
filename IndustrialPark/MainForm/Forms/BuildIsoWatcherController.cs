using System;
using System.ComponentModel;
using System.IO;

namespace IndustrialPark
{
    internal sealed class BuildIsoWatcherController : IDisposable
    {
        public const string FileWatchingDisabledStatus = "File watching disabled for this directory.";
        private static readonly TimeSpan DefaultDebounceDelay = TimeSpan.FromMilliseconds(150);

        private readonly FileSystemEventDebouncer debouncer;
        private readonly Func<string, string, bool> tryHandleRename;
        private readonly Func<string, bool> tryHandleDelete;
        private readonly Action<string, Exception> onInitializeError;
        private readonly Action<string> onWatcherError;
        private readonly Action onWatchingEnabled;
        private readonly Func<string, FileSystemWatcher> watcherFactory;

        private FileSystemWatcher activeWatcher;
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
            ArgumentNullException.ThrowIfNull(onRefreshDebounced);
            this.tryHandleRename = tryHandleRename ?? throw new ArgumentNullException(nameof(tryHandleRename));
            this.tryHandleDelete = tryHandleDelete ?? throw new ArgumentNullException(nameof(tryHandleDelete));
            this.onInitializeError = onInitializeError;
            this.onWatcherError = onWatcherError;
            this.onWatchingEnabled = onWatchingEnabled;
            this.watcherFactory = watcherFactory ?? (path => CreateDefaultWatcher(path, synchronizingObject));

            debouncer = new FileSystemEventDebouncer(
                debounceDelay ?? DefaultDebounceDelay,
                onRefreshDebounced,
                maxDirtyRelativePaths);
        }

        public FileSystemWatcher ActiveWatcher => activeWatcher;

        public bool HasActiveWatcher => activeWatcher != null;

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
            if (disposed || kind == FileSystemRefreshKind.None)
                return;

            debouncer.Schedule(kind, relativePath);
        }

        internal void HandleRenamed(object sender, RenamedEventArgs e)
        {
            if (disposed)
                return;

            if (!tryHandleRename(e.OldName, e.Name))
                ScheduleRefresh(FileSystemRefreshKind.FullRebuild);
        }

        internal void HandleDeleted(object sender, FileSystemEventArgs e)
        {
            if (disposed)
                return;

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
            onWatcherError?.Invoke(BuildISOHelper.FormatFileSystemWatcherErrorMessage(e?.GetException()));
        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            StopWatcher();
            debouncer.Dispose();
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
