using IndustrialPark;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

public class BuildIsoExtractedComponentsTests
{
    #region FileSystemEventDebouncer

    [Fact]
    public void FileSystemEventDebouncer_ConstructorValidation_RejectsInvalidArguments()
    {
        Assert.Throws<ArgumentNullException>((Action)(() =>
            _ = new FileSystemEventDebouncer(TimeSpan.FromMilliseconds(10), (Action<FileSystemRefreshKind>)null)));

        Assert.Throws<ArgumentNullException>((Action)(() =>
            _ = new FileSystemEventDebouncer(TimeSpan.FromMilliseconds(10), (Action<FileSystemRefreshBatch>)null)));

        Assert.Throws<ArgumentOutOfRangeException>((Action)(() =>
            _ = new FileSystemEventDebouncer(TimeSpan.FromMilliseconds(10), (FileSystemRefreshBatch _) => { }, maxDirtyRelativePaths: 0)));

        Assert.Throws<ArgumentOutOfRangeException>((Action)(() =>
            _ = new FileSystemEventDebouncer(TimeSpan.FromMilliseconds(10), (FileSystemRefreshBatch _) => { }, maxDirtyRelativePaths: -5)));
    }

    [Fact]
    public void FileSystemEventDebouncer_CoalescesAndEscalatesOnDirtyCap()
    {
        var batches = new List<FileSystemRefreshBatch>();
        using var firstFlushed = new ManualResetEventSlim(false);
        using var secondFlushed = new ManualResetEventSlim(false);

        using var debouncer = new FileSystemEventDebouncer(
            TimeSpan.FromMilliseconds(35),
            (FileSystemRefreshBatch batch) =>
            {
                lock (batches)
                {
                    batches.Add(batch);
                    if (batches.Count == 1)
                        firstFlushed.Set();
                    else if (batches.Count == 2)
                        secondFlushed.Set();
                }
            },
            maxDirtyRelativePaths: 2);

        debouncer.Schedule(FileSystemRefreshKind.None, "ignored.hip");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "a.hip");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "A.HIP");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "b.hip");

        Assert.True(firstFlushed.Wait(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));

        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "a.hip");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "b.hip");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "c.hip");

        Assert.True(secondFlushed.Wait(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));

        Assert.Equal(2, batches.Count);
        Assert.Equal(FileSystemRefreshKind.SizeOnly, batches[0].Kind);
        Assert.False(batches[0].RequiresAllKeys);
        Assert.Equal(2, batches[0].DirtyRelativePaths.Count);

        Assert.Equal(FileSystemRefreshKind.SizeOnly, batches[1].Kind);
        Assert.True(batches[1].RequiresAllKeys);
        Assert.Empty(batches[1].DirtyRelativePaths);
    }

    [Fact]
    public async Task FileSystemEventDebouncer_CancelAndDispose_SuppressPendingAndPostDisposeFlushes()
    {
        int flushCount = 0;
        var debouncer = new FileSystemEventDebouncer(
            TimeSpan.FromMilliseconds(30),
            (FileSystemRefreshBatch _) => Interlocked.Increment(ref flushCount));

        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "a.hip");
        debouncer.CancelPending();
        await Task.Delay(70, TestContext.Current.CancellationToken);
        Assert.Equal(0, Volatile.Read(ref flushCount));

        debouncer.Schedule(FileSystemRefreshKind.FullRebuild);
        debouncer.Dispose();
        debouncer.Dispose(); // idempotent
        debouncer.Schedule(FileSystemRefreshKind.FullRebuild);
        await Task.Delay(70, TestContext.Current.CancellationToken);
        Assert.Equal(0, Volatile.Read(ref flushCount));
    }

    #endregion

    #region FileExtensionIconCache

    [Fact]
    public void FileExtensionIconCache_CacheHit_MissDisposal_AndFailureMemoization()
    {
        var cache = new FileExtensionIconCache();
        var stored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var createdIcons = new List<TrackingIcon>();
        int extractCalls = 0;

        // First call for .hip: extracts, stores, and disposes the temporary icon.
        bool ok1 = cache.TryEnsureIcon(
            ".hip",
            "level1.hip",
            stored.Contains,
            _ =>
            {
                extractCalls++;
                var icon = new TrackingIcon();
                createdIcons.Add(icon);
                return icon;
            },
            (ext, icon) =>
            {
                Assert.False(icon.IsDisposed);
                stored.Add(ext);
            });

        Assert.True(ok1);
        Assert.Equal(1, extractCalls);
        Assert.Single(createdIcons);
        Assert.True(createdIcons[0].IsDisposed);
        Assert.False(cache.IsFailedExtension(".hip"));

        // Second call for .HIP: cache hit, extractIcon is not invoked.
        bool ok2 = cache.TryEnsureIcon<TrackingIcon>(
            ".HIP",
            "level2.HIP",
            stored.Contains,
            _ => throw new InvalidOperationException("Should not extract on cache hit"),
            (_, _) => throw new InvalidOperationException("Should not store on cache hit"));

        Assert.True(ok2);
        Assert.Equal(1, extractCalls);

        // Failing extension is memoized after first failure.
        int badCalls = 0;
        bool fail1 = cache.TryEnsureIcon<TrackingIcon>(
            ".broken",
            "a.broken",
            stored.Contains,
            _ =>
            {
                badCalls++;
                throw new IOException("failed");
            },
            (_, _) => { });
        bool fail2 = cache.TryEnsureIcon<TrackingIcon>(
            ".BROKEN",
            "b.BROKEN",
            stored.Contains,
            _ =>
            {
                badCalls++;
                return new TrackingIcon();
            },
            (_, _) => { });

        Assert.False(fail1);
        Assert.False(fail2);
        Assert.Equal(1, badCalls);
        Assert.True(cache.IsFailedExtension(".broken"));
        Assert.True(cache.IsFailedExtension(".BROKEN"));
    }

    [Fact]
    public void FileExtensionIconCache_ThrowsOnNullDelegates()
    {
        var cache = new FileExtensionIconCache();

        Assert.Throws<ArgumentNullException>((Action)(() =>
            cache.TryEnsureIcon<TrackingIcon>(".hip", "a.hip", null, _ => null, (_, _) => { })));
        Assert.Throws<ArgumentNullException>((Action)(() =>
            cache.TryEnsureIcon<TrackingIcon>(".hip", "a.hip", _ => false, null, (_, _) => { })));
        Assert.Throws<ArgumentNullException>((Action)(() =>
            cache.TryEnsureIcon<TrackingIcon>(".hip", "a.hip", _ => false, _ => null, null)));
    }

    #endregion

    #region BuildIsoRequestBuilder

    [Fact]
    public void BuildIsoRequestBuilder_RelativeKeysAndTreeNodes_ProduceIdenticalRequestsAndSkipTraversal()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string gameDir = Path.Combine(tempRoot, "MyGame");
            string outputIso = Path.Combine(tempRoot, "mygame.iso");
            string subKey = "levels";
            string fileKey = Path.Combine("levels", "hb01.hip");
            string escapeKey = Path.Combine("..", "outside.bin");
            string nestedEscapeKey = Path.Combine("levels", "..", "..", "outside2.bin");

            string[] relativeKeys = [string.Empty, ".", escapeKey, nestedEscapeKey, subKey, fileKey];

            var rootNode = new TreeNode("MyGame") { Tag = string.Empty, Checked = true };
            var escapeNode = new TreeNode("outside.bin") { Tag = escapeKey, Checked = true };
            var nestedEscapeNode = new TreeNode("outside2.bin") { Tag = nestedEscapeKey, Checked = true };
            var subNode = new TreeNode("levels") { Tag = subKey, Checked = true };
            var fileNode = new TreeNode("hb01.hip") { Tag = fileKey, Checked = true };
            subNode.Nodes.Add(fileNode);
            rootNode.Nodes.Add(escapeNode);
            rootNode.Nodes.Add(nestedEscapeNode);
            rootNode.Nodes.Add(subNode);
            TreeNode[] nodes = [null, rootNode, escapeNode, nestedEscapeNode, subNode, fileNode];

            Assert.True(BuildIsoRequestBuilder.TryPrepareRequest(gameDir, outputIso, relativeKeys, out BuildIsoRequest tryRel, out string relErr));
            Assert.Null(relErr);
            Assert.True(BuildIsoRequestBuilder.TryPrepareRequest(gameDir, outputIso, nodes, out BuildIsoRequest tryTree, out string treeErr));
            Assert.Null(treeErr);

            BuildIsoRequest prepRel = BuildIsoRequestBuilder.PrepareRequest(gameDir, outputIso, relativeKeys);
            BuildIsoRequest prepTree = BuildIsoRequestBuilder.PrepareRequest(gameDir, outputIso, nodes);

            foreach (BuildIsoRequest req in new[] { tryRel, tryTree, prepRel, prepTree })
            {
                Assert.Equal(Path.GetFullPath(gameDir), req.RootDirectory);
                Assert.Equal(Path.GetFullPath(outputIso), req.OutputPath);
                Assert.Equal("MyGame", req.VolumeIdentifier);
                Assert.Equal(2, req.Entries.Count);
                Assert.Equal(subKey, req.Entries[0].RelativePath);
                Assert.Equal(Path.GetFullPath(Path.Combine(gameDir, subKey)), req.Entries[0].FullPath);
                Assert.Equal(fileKey, req.Entries[1].RelativePath);
                Assert.Equal(Path.GetFullPath(Path.Combine(gameDir, fileKey)), req.Entries[1].FullPath);
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void BuildIsoRequestBuilder_InvalidPaths_RejectedConsistentlyAcrossTryAndThrowingOverloads()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string gameDir = Path.Combine(tempRoot, "Game");
            string outputIso = Path.Combine(tempRoot, "out.iso");
            var rootNode = new TreeNode("Game") { Tag = string.Empty };
            var badNode = new TreeNode("bad.bin") { Tag = "bad|entry.bin" };
            rootNode.Nodes.Add(badNode);

            Assert.False(BuildIsoRequestBuilder.TryPrepareRequest("  ", outputIso, ["a.bin"], out _, out string errRoot));
            Assert.Contains("Invalid root directory", errRoot, StringComparison.Ordinal);
            Assert.Throws<ArgumentException>((Action)(() => BuildIsoRequestBuilder.PrepareRequest("  ", outputIso, ["a.bin"])));
            Assert.Throws<ArgumentException>((Action)(() => BuildIsoRequestBuilder.PrepareRequest("  ", outputIso, [rootNode])));

            Assert.False(BuildIsoRequestBuilder.TryPrepareRequest(gameDir, "", ["a.bin"], out _, out string errOut));
            Assert.Contains("Invalid output ISO path", errOut, StringComparison.Ordinal);
            Assert.Throws<ArgumentException>((Action)(() => BuildIsoRequestBuilder.PrepareRequest(gameDir, "", ["a.bin"])));
            Assert.Throws<ArgumentException>((Action)(() => BuildIsoRequestBuilder.PrepareRequest(gameDir, "", [rootNode])));

            Assert.False(BuildIsoRequestBuilder.TryPrepareRequest(gameDir, outputIso, ["bad|file.bin"], out _, out string errKey));
            Assert.Contains("Invalid entry path", errKey, StringComparison.Ordinal);
            Assert.Throws<ArgumentException>((Action)(() => BuildIsoRequestBuilder.PrepareRequest(gameDir, outputIso, ["bad|file.bin"])));

            Assert.False(BuildIsoRequestBuilder.TryPrepareRequest(gameDir, outputIso, [rootNode, badNode], out _, out string errNode));
            Assert.Contains("Invalid entry path", errNode, StringComparison.Ordinal);
            Assert.Throws<ArgumentException>((Action)(() => BuildIsoRequestBuilder.PrepareRequest(gameDir, outputIso, [rootNode, badNode])));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    #endregion

    #region BuildIsoDirectoryScanner

    [Fact]
    public void BuildIsoDirectoryScanner_ScanRefreshMergeRenameAndRemove_MaintainAccurateCache()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string subDir = Path.Combine(tempRoot, "sub");
            Directory.CreateDirectory(subDir);
            string fileA = Path.Combine(subDir, "a.hip");
            string fileB = Path.Combine(subDir, "b.hop");
            File.WriteAllBytes(fileA, new byte[100]);
            File.WriteAllBytes(fileB, new byte[250]);

            BuildIsoScanResult scan = BuildIsoDirectoryScanner.ScanDirectoryTree(tempRoot, TestContext.Current.CancellationToken);
            string keyA = Path.Combine("sub", "a.hip");
            string keyB = Path.Combine("sub", "b.hop");

            Assert.Equal(2, scan.FileLengths.Count);
            Assert.Equal(100L, scan.FileLengths[keyA]);
            Assert.Equal(250L, scan.FileLengths[keyB]);

            // Modify a.hip and delete b.hop, then refresh & merge.
            File.WriteAllBytes(fileA, new byte[512]);
            File.Delete(fileB);

            Dictionary<string, long> refreshed = BuildIsoDirectoryScanner.RefreshCachedFileSizes(
                tempRoot,
                [keyA, keyB],
                TestContext.Current.CancellationToken);
            Assert.Single(refreshed);
            Assert.Equal(512L, refreshed[keyA]);

            BuildIsoDirectoryScanner.MergeRefreshedFileSizes(scan.FileLengths, [keyA, keyB], refreshed);
            Assert.Single(scan.FileLengths);
            Assert.Equal(512L, scan.FileLengths[keyA]);
            Assert.False(scan.FileLengths.ContainsKey(keyB));

            // Rename directory prefix and remove subtree.
            BuildIsoDirectoryScanner.UpdateCachedFileLengthsOnRename(scan.FileLengths, "sub", "renamed");
            string renamedKeyA = Path.Combine("renamed", "a.hip");
            Assert.Single(scan.FileLengths);
            Assert.Equal(512L, scan.FileLengths[renamedKeyA]);

            BuildIsoDirectoryScanner.RemoveCachedFileLengths(scan.FileLengths, "renamed");
            Assert.Empty(scan.FileLengths);

            Assert.Throws<ArgumentException>((Action)(() =>
                BuildIsoDirectoryScanner.ScanDirectoryTree(string.Empty, TestContext.Current.CancellationToken)));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    #endregion

    #region BuildIsoWatcherController

    [Fact]
    public void BuildIsoWatcherController_RoutesEventsAndFallsBackToFullRebuildWhenIncrementalFails()
    {
        var batches = new List<FileSystemRefreshBatch>();
        using var flushEvent = new ManualResetEventSlim(false);
        bool allowIncrementalRename = true;
        bool allowIncrementalDelete = true;
        int renameCalls = 0;
        int deleteCalls = 0;

        using var controller = new BuildIsoWatcherController(
            onRefreshDebounced: batch =>
            {
                lock (batches)
                {
                    batches.Add(batch);
                    flushEvent.Set();
                }
            },
            tryHandleRename: (_, _) =>
            {
                renameCalls++;
                return allowIncrementalRename;
            },
            tryHandleDelete: _ =>
            {
                deleteCalls++;
                return allowIncrementalDelete;
            },
            debounceDelay: TimeSpan.FromMilliseconds(30));

        // Incremental rename/delete handled -> no refresh scheduled.
        controller.HandleRenamed(null, new RenamedEventArgs(WatcherChangeTypes.Renamed, "root", "new.hip", "old.hip"));
        controller.HandleDeleted(null, new FileSystemEventArgs(WatcherChangeTypes.Deleted, "root", "gone.hip"));
        // WatcherChangeTypes.Renamed on HandleChanged is ignored.
        controller.HandleChanged(null, new FileSystemEventArgs(WatcherChangeTypes.Renamed, "root", "ignored.hip"));
        Assert.Equal(1, renameCalls);
        Assert.Equal(1, deleteCalls);

        // Changed event schedules SizeOnly with relative path.
        controller.HandleChanged(null, new FileSystemEventArgs(WatcherChangeTypes.Changed, "root", "sub/a.hip"));
        Assert.True(flushEvent.Wait(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));

        lock (batches)
        {
            Assert.Single(batches);
            Assert.Equal(FileSystemRefreshKind.SizeOnly, batches[0].Kind);
            Assert.Single(batches[0].DirtyRelativePaths);
            Assert.Equal(Path.Combine("sub", "a.hip"), batches[0].DirtyRelativePaths[0]);
            flushEvent.Reset();
        }

        // Fallback when incremental rename returns false -> FullRebuild.
        allowIncrementalRename = false;
        controller.HandleRenamed(null, new RenamedEventArgs(WatcherChangeTypes.Renamed, "root", "new2.hip", "old2.hip"));
        Assert.True(flushEvent.Wait(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));

        lock (batches)
        {
            Assert.Equal(2, batches.Count);
            Assert.Equal(FileSystemRefreshKind.FullRebuild, batches[1].Kind);
            flushEvent.Reset();
        }

        // Created event schedules FullRebuild.
        controller.HandleCreated(null, new FileSystemEventArgs(WatcherChangeTypes.Created, "root", "created.hip"));
        Assert.True(flushEvent.Wait(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));

        lock (batches)
        {
            Assert.Equal(3, batches.Count);
            Assert.Equal(FileSystemRefreshKind.FullRebuild, batches[2].Kind);
        }
    }

    [Fact]
    public void BuildIsoWatcherController_InitializeFailureAndRuntimeError_TearDownWatcherSafely()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            string initErrorPath = null;
            Exception initException = null;
            string watcherErrorMessage = null;
            int enabledCount = 0;

            using var controller = new BuildIsoWatcherController(
                onRefreshDebounced: _ => { },
                tryHandleRename: (_, _) => true,
                tryHandleDelete: _ => true,
                onInitializeError: (p, ex) =>
                {
                    initErrorPath = p;
                    initException = ex;
                },
                onWatcherError: msg => watcherErrorMessage = msg,
                onWatchingEnabled: () => enabledCount++,
                debounceDelay: TimeSpan.FromMilliseconds(30));

            // Non-existent path triggers ArgumentException -> onInitializeError callback.
            string missingPath = Path.Combine(tempRoot, "does_not_exist");
            Assert.False(controller.Initialize(missingPath));
            Assert.False(controller.HasActiveWatcher);
            Assert.Equal(missingPath, initErrorPath);
            Assert.NotNull(initException);
            Assert.Equal(0, enabledCount);

            // Valid directory initializes watcher and notifies onWatchingEnabled.
            Assert.True(controller.Initialize(tempRoot));
            Assert.True(controller.HasActiveWatcher);
            Assert.Equal(1, enabledCount);

            FileSystemWatcher activeWatcher = controller.ActiveWatcher;

            // Error from an unrelated watcher instance must be ignored.
            using var otherWatcher = new FileSystemWatcher(tempRoot);
            controller.HandleError(otherWatcher, new ErrorEventArgs(new IOException("stale watcher")));
            Assert.True(controller.HasActiveWatcher);
            Assert.Null(watcherErrorMessage);

            // Error from the active watcher tears it down and reports formatted error.
            controller.HandleError(activeWatcher, new ErrorEventArgs(new InternalBufferOverflowException("overflow")));
            Assert.False(controller.HasActiveWatcher);
            Assert.NotNull(watcherErrorMessage);
            Assert.Contains("overflow", watcherErrorMessage, StringComparison.Ordinal);
            Assert.Throws<ObjectDisposedException>(() => activeWatcher.EnableRaisingEvents = true);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task BuildIsoWatcherController_SuspendForBuild_SuppressesPendingAndLiveEvents_ThenCoalescesOnResume()
    {
        var batches = new List<FileSystemRefreshBatch>();
        int renameCalls = 0;
        int deleteCalls = 0;

        using var controller = new BuildIsoWatcherController(
            onRefreshDebounced: batch =>
            {
                lock (batches)
                    batches.Add(batch);
            },
            tryHandleRename: (_, _) =>
            {
                renameCalls++;
                return true;
            },
            tryHandleDelete: _ =>
            {
                deleteCalls++;
                return true;
            },
            debounceDelay: TimeSpan.FromMilliseconds(25));

        // Schedule a debounced refresh, then immediately suspend before it can flush.
        controller.ScheduleRefresh(FileSystemRefreshKind.SizeOnly, "pre_build.hip");
        controller.SuspendForBuild();
        Assert.True(controller.IsSuspendedForBuild);

        await Task.Delay(70, TestContext.Current.CancellationToken);
        lock (batches)
            Assert.Empty(batches);

        // Fire rename, delete, changed, and created events while suspended.
        controller.HandleRenamed(null, new RenamedEventArgs(WatcherChangeTypes.Renamed, "root", "new.hip", "old.hip"));
        controller.HandleDeleted(null, new FileSystemEventArgs(WatcherChangeTypes.Deleted, "root", "deleted.hip"));
        controller.HandleChanged(null, new FileSystemEventArgs(WatcherChangeTypes.Changed, "root", "sub/a.hip"));
        controller.HandleCreated(null, new FileSystemEventArgs(WatcherChangeTypes.Created, "root", "out.iso"));

        Assert.Equal(0, renameCalls);
        Assert.Equal(0, deleteCalls);
        await Task.Delay(70, TestContext.Current.CancellationToken);
        lock (batches)
            Assert.Empty(batches);

        // Resume emits exactly one coalesced FullRebuild batch.
        controller.ResumeAfterBuild();
        Assert.False(controller.IsSuspendedForBuild);
        lock (batches)
        {
            Assert.Single(batches);
            Assert.Equal(FileSystemRefreshKind.FullRebuild, batches[0].Kind);
            Assert.Empty(batches[0].DirtyRelativePaths);
            Assert.False(batches[0].RequiresAllKeys);
        }
    }

    [Fact]
    public void BuildIsoWatcherController_SuspendForBuild_CoalescesSizeOnlyPathsAndEscalatesOnDirtyCap()
    {
        var batches = new List<FileSystemRefreshBatch>();

        using var controller = new BuildIsoWatcherController(
            onRefreshDebounced: batch => batches.Add(batch),
            tryHandleRename: (_, _) => true,
            tryHandleDelete: _ => true,
            debounceDelay: TimeSpan.FromMilliseconds(30),
            maxDirtyRelativePaths: 2);

        // Within cap: deduplicated SizeOnly batch on resume.
        controller.SuspendForBuild();
        controller.HandleChanged(null, new FileSystemEventArgs(WatcherChangeTypes.Changed, "root", "sub/a.hip"));
        controller.HandleChanged(null, new FileSystemEventArgs(WatcherChangeTypes.Changed, "root", Path.Combine("SUB", "A.HIP")));
        controller.HandleChanged(null, new FileSystemEventArgs(WatcherChangeTypes.Changed, "root", "sub/b.hip"));
        Assert.Empty(batches);

        controller.ResumeAfterBuild();
        Assert.Single(batches);
        Assert.Equal(FileSystemRefreshKind.SizeOnly, batches[0].Kind);
        Assert.False(batches[0].RequiresAllKeys);
        Assert.Equal(2, batches[0].DirtyRelativePaths.Count);

        // Exceeding cap: escalates to RequiresAllKeys.
        controller.SuspendForBuild();
        controller.HandleChanged(null, new FileSystemEventArgs(WatcherChangeTypes.Changed, "root", "a.hip"));
        controller.HandleChanged(null, new FileSystemEventArgs(WatcherChangeTypes.Changed, "root", "b.hip"));
        controller.HandleChanged(null, new FileSystemEventArgs(WatcherChangeTypes.Changed, "root", "c.hip"));
        controller.ResumeAfterBuild();

        Assert.Equal(2, batches.Count);
        Assert.Equal(FileSystemRefreshKind.SizeOnly, batches[1].Kind);
        Assert.True(batches[1].RequiresAllKeys);
        Assert.Empty(batches[1].DirtyRelativePaths);
    }

    [Fact]
    public void BuildIsoWatcherController_SuspendForBuild_DefersWatcherErrorUntilResume()
    {
        string tempRoot = CreateTempDirectory();
        try
        {
            var batches = new List<FileSystemRefreshBatch>();
            var errors = new List<string>();

            using var controller = new BuildIsoWatcherController(
                onRefreshDebounced: batch => batches.Add(batch),
                tryHandleRename: (_, _) => true,
                tryHandleDelete: _ => true,
                onWatcherError: msg => errors.Add(msg),
                debounceDelay: TimeSpan.FromMilliseconds(30));

            Assert.True(controller.Initialize(tempRoot));
            FileSystemWatcher activeWatcher = controller.ActiveWatcher;

            controller.SuspendForBuild();
            controller.HandleChanged(null, new FileSystemEventArgs(WatcherChangeTypes.Changed, tempRoot, "a.hip"));
            controller.HandleError(activeWatcher, new ErrorEventArgs(new InternalBufferOverflowException("buffer full")));

            // Watcher is torn down immediately, but callback is deferred until resume.
            Assert.False(controller.HasActiveWatcher);
            Assert.Empty(errors);
            Assert.Empty(batches);

            controller.ResumeAfterBuild();
            Assert.Single(errors);
            Assert.Contains("buffer full", errors[0], StringComparison.Ordinal);
            Assert.Empty(batches);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void BuildIsoWatcherController_ResumeAfterBuild_WhenClean_IsNoOp()
    {
        int refreshCount = 0;
        int errorCount = 0;

        using var controller = new BuildIsoWatcherController(
            onRefreshDebounced: _ => Interlocked.Increment(ref refreshCount),
            tryHandleRename: (_, _) => true,
            tryHandleDelete: _ => true,
            onWatcherError: _ => Interlocked.Increment(ref errorCount),
            debounceDelay: TimeSpan.FromMilliseconds(30));

        controller.SuspendForBuild();
        controller.ResumeAfterBuild();
        controller.ResumeAfterBuild(); // idempotent when not suspended

        Assert.False(controller.IsSuspendedForBuild);
        Assert.Equal(0, Volatile.Read(ref refreshCount));
        Assert.Equal(0, Volatile.Read(ref errorCount));
    }

    #endregion

    #region BuildIsoRefreshCoordinator

    [Fact]
    public void BuildIsoRefreshCoordinator_GatesLeasesOnIsBuildingCancellationAndDisposal()
    {
        Assert.Throws<ArgumentNullException>((Action)(() => _ = new BuildIsoRefreshCoordinator(null)));

        bool isBuilding = false;
        using var coordinator = new BuildIsoRefreshCoordinator(() => isBuilding);

        Assert.True(coordinator.CanApplyMutation);
        Assert.True(coordinator.TryBeginTreeScan(out TreeScanLease scanLease));
        Assert.True(coordinator.CanCommitTreeScan(scanLease));

        Assert.True(coordinator.TryBeginSizeRefresh(out SizeRefreshLease sizeLease));
        Assert.True(coordinator.CanCommitSizeRefresh(sizeLease));

        // Flipping IsBuilding immediately blocks commits and new leases even before cancellation.
        isBuilding = true;
        Assert.False(coordinator.CanApplyMutation);
        Assert.False(coordinator.CanCommitTreeScan(scanLease));
        Assert.False(coordinator.CanCommitSizeRefresh(sizeLease));
        Assert.False(coordinator.TryBeginTreeScan(out _));
        Assert.False(coordinator.TryBeginSizeRefresh(out _));

        // CancelActiveRefreshes cancels both active tokens and invalidates prior leases permanently.
        coordinator.CancelActiveRefreshes();
        Assert.True(scanLease.CancellationToken.IsCancellationRequested);
        Assert.True(sizeLease.CancellationToken.IsCancellationRequested);

        isBuilding = false;
        Assert.True(coordinator.CanApplyMutation);
        Assert.False(coordinator.CanCommitTreeScan(scanLease));
        Assert.False(coordinator.CanCommitSizeRefresh(sizeLease));

        // Starting a new tree scan cancels any in-flight size refresh and invalidates its lease.
        Assert.True(coordinator.TryBeginTreeScan(out TreeScanLease scanLease2));
        Assert.True(coordinator.TryBeginSizeRefresh(out SizeRefreshLease sizeLease2));
        Assert.True(coordinator.CanCommitSizeRefresh(sizeLease2));

        Assert.True(coordinator.TryBeginTreeScan(out TreeScanLease scanLease3));
        Assert.True(scanLease2.CancellationToken.IsCancellationRequested);
        Assert.True(sizeLease2.CancellationToken.IsCancellationRequested);
        Assert.False(coordinator.CanCommitTreeScan(scanLease2));
        Assert.False(coordinator.CanCommitSizeRefresh(sizeLease2));
        Assert.True(coordinator.CanCommitTreeScan(scanLease3));

        // Dispose cancels active leases and permanently prevents new work or commits.
        coordinator.Dispose();
        coordinator.Dispose(); // idempotent
        Assert.True(coordinator.IsDisposed);
        Assert.True(scanLease3.CancellationToken.IsCancellationRequested);
        Assert.False(coordinator.CanApplyMutation);
        Assert.False(coordinator.CanCommitTreeScan(scanLease3));
        Assert.False(coordinator.TryBeginTreeScan(out _));
        Assert.False(coordinator.TryBeginSizeRefresh(out _));
    }

    #endregion

    #region Pcsx2LaunchHelper

    [Fact]
    public void Pcsx2LaunchHelper_ValidatesPathFormatsArgumentsAndInvokesStarter()
    {
        // Missing emulator path fails before invoking starter.
        bool starterCalled = false;
        Pcsx2LaunchResult missingResult = Pcsx2LaunchHelper.Launch(
            "missing_pcsx2.exe",
            "game.iso",
            "--fullscreen",
            fileExists: _ => false,
            processStarter: _ => starterCalled = true);

        Assert.False(missingResult.Succeeded);
        Assert.Equal("Invalid PCSX2 path", missingResult.ErrorMessage);
        Assert.False(starterCalled);

        // Valid path builds expected ProcessStartInfo and invokes starter.
        ProcessStartInfo captured = null;
        Pcsx2LaunchResult okResult = Pcsx2LaunchHelper.Launch(
            @"C:\Emulators\pcsx2.exe",
            @"C:\Games\bfbb.iso",
            "-batch -fullscreen",
            fileExists: _ => true,
            processStarter: info => captured = info);

        Assert.True(okResult.Succeeded);
        Assert.Null(okResult.ErrorMessage);
        Assert.NotNull(captured);
        Assert.Equal(@"C:\Emulators\pcsx2.exe", captured.FileName);
        Assert.Equal("\"C:\\Games\\bfbb.iso\" -batch -fullscreen", captured.Arguments);
        Assert.False(captured.UseShellExecute);
        Assert.False(captured.RedirectStandardOutput);
        Assert.False(captured.RedirectStandardError);
        Assert.True(captured.CreateNoWindow);

        // Starter exception returns structured failure message.
        Pcsx2LaunchResult failedStart = Pcsx2LaunchHelper.Launch(
            @"C:\Emulators\pcsx2.exe",
            @"C:\Games\bfbb.iso",
            string.Empty,
            fileExists: _ => true,
            processStarter: _ => throw new InvalidOperationException("spawn failed"));

        Assert.False(failedStart.Succeeded);
        Assert.Equal("Failed to start PCSX2: spawn failed", failedStart.ErrorMessage);
    }

    #endregion

    #region BuildIsoTreeNodeHelper

    [Fact]
    public void BuildIsoTreeNodeHelper_CheckPropagation_RenameDelete_AndSizeCalculation()
    {
        var container = new TreeNode();
        var root = new TreeNode("Game") { Tag = string.Empty, ImageIndex = 0, Checked = true };
        var dirA = new TreeNode("dirA") { Tag = "dirA", ImageIndex = 0, Checked = true };
        var file1 = new TreeNode("a.hip") { Tag = Path.Combine("dirA", "a.hip"), ImageIndex = -1, Checked = true };
        var file2 = new TreeNode("b.hip") { Tag = Path.Combine("dirA", "b.hip"), ImageIndex = -1, Checked = true };
        dirA.Nodes.Add(file1);
        dirA.Nodes.Add(file2);
        root.Nodes.Add(dirA);
        container.Nodes.Add(root);

        // Unchecking dirA propagates to children and updates parent.
        dirA.Checked = false;
        BuildIsoTreeNodeHelper.CheckAllChildNodes(dirA);
        BuildIsoTreeNodeHelper.CheckAllParentNodes(dirA);
        Assert.False(file1.Checked);
        Assert.False(file2.Checked);
        Assert.False(root.Checked);
        Assert.Empty(BuildIsoTreeNodeHelper.GetCheckedNodes(container.Nodes));
        Assert.Equal(4, BuildIsoTreeNodeHelper.GetCheckedNodes(container.Nodes, allNodes: true).Count);

        // Re-checking file1 checks dirA and root.
        file1.Checked = true;
        BuildIsoTreeNodeHelper.CheckAllParentNodes(file1);
        Assert.True(dirA.Checked);
        Assert.True(root.Checked);

        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            [Path.Combine("dirA", "a.hip")] = 1000L,
            [Path.Combine("dirA", "b.hip")] = 2000L,
        };
        var (checkedBytes, totalBytes) = BuildIsoTreeNodeHelper.CalculateCachedIsoSizes(container.Nodes, sizes);
        Assert.Equal(1000L, checkedBytes);
        Assert.Equal(3000L, totalBytes);

        // Rename and delete by relative path.
        Assert.True(BuildIsoTreeNodeHelper.TryRenameNodeByRelativePath(container.Nodes, "dirA", "dirRenamed"));
        Assert.Equal("dirRenamed", dirA.Text);
        Assert.Equal(Path.Combine("dirRenamed", "a.hip"), file1.Tag);

        Assert.True(BuildIsoTreeNodeHelper.TryDeleteNodeByRelativePath(container.Nodes, Path.Combine("dirRenamed", "b.hip")));
        Assert.Single(dirA.Nodes);
    }

    [Fact]
    public void BuildIsoTreeNodeHelper_GetCheckedNodes_And_CollectCheckedNodes_PreserveExactPreOrderAndFiltering()
    {
        var container = new TreeNode();
        var root = new TreeNode("Game") { Tag = string.Empty, ImageIndex = 0, Checked = true };
        var dirA = new TreeNode("dirA") { Tag = "dirA", ImageIndex = 0, Checked = true };
        var subA1 = new TreeNode("subA1") { Tag = Path.Combine("dirA", "subA1"), ImageIndex = 0, Checked = false };
        var deepChecked = new TreeNode("deep.hip") { Tag = Path.Combine("dirA", "subA1", "deep.hip"), ImageIndex = -1, Checked = true };
        var deepUnchecked = new TreeNode("skip.hip") { Tag = Path.Combine("dirA", "subA1", "skip.hip"), ImageIndex = -1, Checked = false };
        var emptyDir = new TreeNode("empty") { Tag = Path.Combine("dirA", "empty"), ImageIndex = 0, Checked = true };
        var fileA = new TreeNode("a.hip") { Tag = Path.Combine("dirA", "a.hip"), ImageIndex = -1, Checked = true };
        var dirB = new TreeNode("dirB") { Tag = "dirB", ImageIndex = 0, Checked = false };
        var fileB = new TreeNode("b.hip") { Tag = Path.Combine("dirB", "b.hip"), ImageIndex = -1, Checked = false };
        var rootFile = new TreeNode("root.elf") { Tag = "root.elf", ImageIndex = -1, Checked = true };

        subA1.Nodes.Add(deepChecked);
        subA1.Nodes.Add(deepUnchecked);
        dirA.Nodes.Add(subA1);
        dirA.Nodes.Add(emptyDir);
        dirA.Nodes.Add(fileA);
        dirB.Nodes.Add(fileB);
        root.Nodes.Add(dirA);
        root.Nodes.Add(dirB);
        root.Nodes.Add(rootFile);
        container.Nodes.Add(root);

        TreeNode[] expectedChecked = [root, dirA, deepChecked, emptyDir, fileA, rootFile];
        TreeNode[] expectedAll = [root, dirA, subA1, deepChecked, deepUnchecked, emptyDir, fileA, dirB, fileB, rootFile];

        Assert.Equal(expectedChecked, BuildIsoTreeNodeHelper.GetCheckedNodes(container.Nodes));
        Assert.Equal(expectedAll, BuildIsoTreeNodeHelper.GetCheckedNodes(container.Nodes, allNodes: true));

        var sentinel = new TreeNode("sentinel");
        var buffer = new List<TreeNode> { sentinel };
        BuildIsoTreeNodeHelper.CollectCheckedNodes(container.Nodes, buffer);
        Assert.Equal([sentinel, .. expectedChecked], buffer);

        buffer.Clear();
        BuildIsoTreeNodeHelper.CollectCheckedNodes(container.Nodes, buffer, allNodes: true);
        Assert.Equal(expectedAll, buffer);
    }

    [Fact]
    public void BuildIsoTreeNodeHelper_CaptureCheckedRelativeKeys_And_GetAllFileRelativeKeys_PreserveFilteringAndOrder()
    {
        var container = new TreeNode();
        var root = new TreeNode("Game") { Tag = string.Empty, ImageIndex = 0, Checked = true };
        var dirA = new TreeNode("DirA") { Tag = "DirA", ImageIndex = 0, Checked = true };
        var file1 = new TreeNode("file1.hip") { Tag = Path.Combine("DirA", "file1.hip"), ImageIndex = -1, Checked = true };
        var file2 = new TreeNode("file2.hip") { Tag = Path.Combine("DirA", "file2.hip"), ImageIndex = 1, Checked = false };
        var nullTagFile = new TreeNode("null.hip") { Tag = null, ImageIndex = 2, Checked = true };
        var nonStringTagFile = new TreeNode("obj.hip") { Tag = 12345, ImageIndex = 2, Checked = true };
        var dirB = new TreeNode("DirB") { Tag = "DirB", ImageIndex = 0, Checked = false };
        var file3 = new TreeNode("file3.hip") { Tag = Path.Combine("DirB", "file3.hip"), ImageIndex = 1, Checked = true };

        dirA.Nodes.Add(file1);
        dirA.Nodes.Add(file2);
        dirA.Nodes.Add(nullTagFile);
        dirA.Nodes.Add(nonStringTagFile);
        dirB.Nodes.Add(file3);
        root.Nodes.Add(dirA);
        root.Nodes.Add(dirB);
        container.Nodes.Add(root);

        HashSet<string> checkedKeys = BuildIsoTreeNodeHelper.CaptureCheckedRelativeKeys(container.Nodes);
        Assert.Equal(StringComparer.OrdinalIgnoreCase, checkedKeys.Comparer);
        Assert.Equal(4, checkedKeys.Count);
        Assert.Contains(string.Empty, checkedKeys);
        Assert.Contains("dira", checkedKeys);
        Assert.Contains(Path.Combine("DIRA", "FILE1.HIP"), checkedKeys);
        Assert.Contains(Path.Combine("dirb", "file3.hip"), checkedKeys);
        Assert.DoesNotContain(Path.Combine("DirA", "file2.hip"), checkedKeys);
        Assert.DoesNotContain("DirB", checkedKeys);

        var reusedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        BuildIsoTreeNodeHelper.CollectCheckedRelativeKeys(container.Nodes, reusedSet);
        Assert.True(reusedSet.SetEquals(checkedKeys));

        string[] expectedFileKeys =
        [
            Path.Combine("DirA", "file1.hip"),
            Path.Combine("DirA", "file2.hip"),
            Path.Combine("DirB", "file3.hip"),
        ];
        Assert.Equal(expectedFileKeys, BuildIsoTreeNodeHelper.GetAllFileRelativeKeys(container.Nodes));

        var reusedFileList = new List<string>();
        BuildIsoTreeNodeHelper.CollectAllFileRelativeKeys(container.Nodes, reusedFileList);
        Assert.Equal(expectedFileKeys, reusedFileList);
    }

    [Fact]
    public void BuildIsoTreeNodeHelper_TraversalHelpers_HandleNullAndEmptyInputs()
    {
        Assert.Empty(BuildIsoTreeNodeHelper.GetCheckedNodes(null));
        Assert.Empty(BuildIsoTreeNodeHelper.GetCheckedNodes(null, allNodes: true));
        Assert.Empty(BuildIsoTreeNodeHelper.CaptureCheckedRelativeKeys(null));
        Assert.Empty(BuildIsoTreeNodeHelper.GetAllFileRelativeKeys(null));

        var nodeBuffer = new List<TreeNode>();
        var keySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fileKeys = new List<string>();

        BuildIsoTreeNodeHelper.CollectCheckedNodes(null, nodeBuffer);
        BuildIsoTreeNodeHelper.CollectCheckedRelativeKeys(null, keySet);
        BuildIsoTreeNodeHelper.CollectAllFileRelativeKeys(null, fileKeys);
        Assert.Empty(nodeBuffer);
        Assert.Empty(keySet);
        Assert.Empty(fileKeys);

        var emptyContainer = new TreeNode();
        Assert.Empty(BuildIsoTreeNodeHelper.GetCheckedNodes(emptyContainer.Nodes));
        Assert.Empty(BuildIsoTreeNodeHelper.GetCheckedNodes(emptyContainer.Nodes, allNodes: true));
        Assert.Empty(BuildIsoTreeNodeHelper.CaptureCheckedRelativeKeys(emptyContainer.Nodes));
        Assert.Empty(BuildIsoTreeNodeHelper.GetAllFileRelativeKeys(emptyContainer.Nodes));

        Assert.Throws<ArgumentNullException>(() => BuildIsoTreeNodeHelper.CollectCheckedNodes(emptyContainer.Nodes, null));
        Assert.Throws<ArgumentNullException>(() => BuildIsoTreeNodeHelper.CollectCheckedRelativeKeys(emptyContainer.Nodes, null));
        Assert.Throws<ArgumentNullException>(() => BuildIsoTreeNodeHelper.CollectAllFileRelativeKeys(emptyContainer.Nodes, null));
    }

    [Fact]
    public void BuildIsoTreeNodeHelper_TraversalHelpers_AvoidPerFolderThrowawayListAllocations()
    {
        const int topDirCount = 10;
        const int subDirPerTopCount = 10;
        const int filesPerSubDir = 50;
        const int totalFiles = topDirCount * subDirPerTopCount * filesPerSubDir; // 5,000 files
        const int totalNestedNodes = 1 + topDirCount + (topDirCount * subDirPerTopCount) + totalFiles; // 5,111 nodes

        var nestedContainer = new TreeNode();
        var nestedRoot = new TreeNode("Game") { Tag = string.Empty, ImageIndex = 0, Checked = true };
        var flatContainer = new TreeNode();
        var flatRoot = new TreeNode("Game") { Tag = string.Empty, ImageIndex = 0, Checked = true };
        var cachedSizes = new Dictionary<string, long>(totalFiles, StringComparer.OrdinalIgnoreCase);
        TreeNode sampleLeaf = null;

        for (int t = 0; t < topDirCount; t++)
        {
            string topName = $"dir_{t:D2}";
            var topNode = new TreeNode(topName) { Tag = topName, ImageIndex = 0, Checked = true };

            for (int s = 0; s < subDirPerTopCount; s++)
            {
                string subName = $"sub_{s:D2}";
                string subKey = Path.Combine(topName, subName);
                var subNode = new TreeNode(subName) { Tag = subKey, ImageIndex = 0, Checked = true };

                for (int f = 0; f < filesPerSubDir; f++)
                {
                    string fileName = $"asset_{f:D2}.hip";
                    string fileKey = Path.Combine(subKey, fileName);
                    bool isChecked = (f & 1) == 0;
                    var fileNode = new TreeNode(fileName) { Tag = fileKey, ImageIndex = -1, Checked = isChecked };
                    subNode.Nodes.Add(fileNode);
                    sampleLeaf ??= fileNode;

                    flatRoot.Nodes.Add(new TreeNode(fileName) { Tag = fileKey, ImageIndex = -1, Checked = isChecked });
                    cachedSizes[fileKey] = 1024L + f;
                }

                topNode.Nodes.Add(subNode);
            }

            nestedRoot.Nodes.Add(topNode);
        }

        nestedContainer.Nodes.Add(nestedRoot);
        flatContainer.Nodes.Add(flatRoot);

        // 1. Reusable accumulator paths and tree walkers allocate 0 bytes in steady state.
        var reusableNodes = new List<TreeNode>(totalNestedNodes);
        AllocationAssert.ZeroBytes(
            () => BuildIsoTreeNodeHelper.CollectCheckedNodes(nestedContainer.Nodes, reusableNodes),
            beforeEach: () => reusableNodes.Clear(),
            warmupIterations: 4,
            measuredTrials: 8);
        Assert.Equal(1 + topDirCount + (topDirCount * subDirPerTopCount) + (totalFiles / 2), reusableNodes.Count);

        AllocationAssert.ZeroBytes(
            () => BuildIsoTreeNodeHelper.CollectCheckedNodes(nestedContainer.Nodes, reusableNodes, allNodes: true),
            beforeEach: () => reusableNodes.Clear(),
            warmupIterations: 4,
            measuredTrials: 8);
        Assert.Equal(totalNestedNodes, reusableNodes.Count);

        var reusableKeys = new HashSet<string>(totalNestedNodes, StringComparer.OrdinalIgnoreCase);
        AllocationAssert.ZeroBytes(
            () => BuildIsoTreeNodeHelper.CollectCheckedRelativeKeys(nestedContainer.Nodes, reusableKeys),
            beforeEach: () => reusableKeys.Clear(),
            warmupIterations: 4,
            measuredTrials: 8);
        Assert.Equal(1 + topDirCount + (topDirCount * subDirPerTopCount) + (totalFiles / 2), reusableKeys.Count);

        var reusableFileKeys = new List<string>(totalFiles);
        AllocationAssert.ZeroBytes(
            () => BuildIsoTreeNodeHelper.CollectAllFileRelativeKeys(nestedContainer.Nodes, reusableFileKeys),
            beforeEach: () => reusableFileKeys.Clear(),
            warmupIterations: 4,
            measuredTrials: 8);
        Assert.Equal(totalFiles, reusableFileKeys.Count);

        AllocationAssert.ZeroBytes(
            () => _ = BuildIsoTreeNodeHelper.CalculateCachedIsoSizes(nestedContainer.Nodes, cachedSizes),
            warmupIterations: 4,
            measuredTrials: 8);

        AllocationAssert.ZeroBytes(
            () => BuildIsoTreeNodeHelper.CheckAllParentNodes(sampleLeaf),
            warmupIterations: 8,
            measuredTrials: 8);

        // 2. Single-allocation public helpers allocate only for the returned List<T>,
        //    independent of folder nesting depth (no per-folder throwaway lists or LINQ passes).
        static long MeasureMinAllocatedBytes(Action action)
        {
            for (int i = 0; i < 4; i++)
                action();

            long minBytes = long.MaxValue;
            for (int trial = 0; trial < 8; trial++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                action();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (allocated < minBytes)
                    minBytes = allocated;
            }

            return minBytes;
        }

        int nestedFileCount = 0;
        long nestedFileKeysBytes = MeasureMinAllocatedBytes(() =>
            nestedFileCount = BuildIsoTreeNodeHelper.GetAllFileRelativeKeys(nestedContainer.Nodes).Count);

        int flatFileCount = 0;
        long flatFileKeysBytes = MeasureMinAllocatedBytes(() =>
            flatFileCount = BuildIsoTreeNodeHelper.GetAllFileRelativeKeys(flatContainer.Nodes).Count);

        Assert.Equal(totalFiles, nestedFileCount);
        Assert.Equal(totalFiles, flatFileCount);
        Assert.True(
            Math.Abs(nestedFileKeysBytes - flatFileKeysBytes) <= 1024,
            $"Expected nested (111 folders) and flat (1 folder) GetAllFileRelativeKeys allocations to match without per-folder throwaway lists, but got nested={nestedFileKeysBytes}B vs flat={flatFileKeysBytes}B.");
        Assert.True(
            nestedFileKeysBytes <= 200_000,
            $"Expected GetAllFileRelativeKeys on 5,000 files to allocate only a single growing List<string> (<= 200,000B), but allocated {nestedFileKeysBytes}B.");

        int nestedNodeCount = 0;
        long nestedCheckedNodesBytes = MeasureMinAllocatedBytes(() =>
            nestedNodeCount = BuildIsoTreeNodeHelper.GetCheckedNodes(nestedContainer.Nodes, allNodes: true).Count);

        Assert.Equal(totalNestedNodes, nestedNodeCount);
        Assert.True(
            nestedCheckedNodesBytes <= 200_000,
            $"Expected GetCheckedNodes(allNodes: true) on 5,111 nodes to allocate only a single growing List<TreeNode> (<= 200,000B), but allocated {nestedCheckedNodesBytes}B.");
    }

    #endregion

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "IndustrialPark_ExtractedTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class TrackingIcon : IDisposable
    {
        public bool IsDisposed { get; private set; }
        public void Dispose() => IsDisposed = true;
    }
}
