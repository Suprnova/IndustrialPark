using IndustrialPark;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.MainWindow.Forms;

namespace IndustrialParkTest.MainWindow;

public class BuildIsoIncrementalRefreshTests
{
    [Fact]
    public void FileSystemEventDebouncer_SizeOnly_DeduplicatesAndNormalizesDirtyRelativePaths()
    {
        FileSystemRefreshBatch flushedBatch = null;
        int flushCount = 0;
        using var flushedEvent = new ManualResetEventSlim(false);

        using var debouncer = new FileSystemEventDebouncer(
            TimeSpan.FromMilliseconds(40),
            (FileSystemRefreshBatch batch) =>
            {
                Interlocked.Increment(ref flushCount);
                flushedBatch = batch;
                flushedEvent.Set();
            });

        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "dirA/level.hip");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, Path.Combine("dirA", "level.hip"));
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, Path.Combine("DIRA", "LEVEL.HIP"));
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "/dirB/other.hop/");

        Assert.True(flushedEvent.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken), "Debouncer did not flush within timeout.");
        debouncer.Dispose();

        Assert.Equal(1, Volatile.Read(ref flushCount));
        Assert.NotNull(flushedBatch);
        Assert.Equal(FileSystemRefreshKind.SizeOnly, flushedBatch.Kind);
        Assert.False(flushedBatch.RequiresAllKeys);
        Assert.Equal(2, flushedBatch.DirtyRelativePaths.Count);
        Assert.Contains(Path.Combine("dirA", "level.hip"), flushedBatch.DirtyRelativePaths, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(Path.Combine("dirB", "other.hop"), flushedBatch.DirtyRelativePaths, StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/")]
    public void FileSystemEventDebouncer_SizeOnly_NullOrEmptyPath_SetsRequiresAllKeys(string emptyOrNullPath)
    {
        FileSystemRefreshBatch flushedBatch = null;
        using var flushedEvent = new ManualResetEventSlim(false);

        using var debouncer = new FileSystemEventDebouncer(
            TimeSpan.FromMilliseconds(40),
            (FileSystemRefreshBatch batch) =>
            {
                flushedBatch = batch;
                flushedEvent.Set();
            });

        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "dirA/level.hip");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, emptyOrNullPath);

        Assert.True(flushedEvent.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken), "Debouncer did not flush within timeout.");

        Assert.NotNull(flushedBatch);
        Assert.Equal(FileSystemRefreshKind.SizeOnly, flushedBatch.Kind);
        Assert.True(flushedBatch.RequiresAllKeys);
        Assert.Empty(flushedBatch.DirtyRelativePaths);
    }

    [Fact]
    public void FileSystemEventDebouncer_SizeOnly_ExceedingDirtyCap_SetsRequiresAllKeys()
    {
        var batches = new List<FileSystemRefreshBatch>();
        using var firstFlush = new ManualResetEventSlim(false);
        using var secondFlush = new ManualResetEventSlim(false);

        using var debouncer = new FileSystemEventDebouncer(
            TimeSpan.FromMilliseconds(40),
            (FileSystemRefreshBatch batch) =>
            {
                lock (batches)
                {
                    batches.Add(batch);
                    if (batches.Count == 1)
                        firstFlush.Set();
                    else if (batches.Count == 2)
                        secondFlush.Set();
                }
            },
            maxDirtyRelativePaths: 3);

        // At cap (3 unique paths + duplicate) stays incremental.
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "a.hip");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "b.hip");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "c.hip");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "A.HIP");

        Assert.True(firstFlush.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken), "First flush did not occur.");

        // Exceeding cap (4 unique paths) escalates to RequiresAllKeys.
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "a.hip");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "b.hip");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "c.hip");
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "d.hip");

        Assert.True(secondFlush.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken), "Second flush did not occur.");

        Assert.Equal(2, batches.Count);
        Assert.Equal(FileSystemRefreshKind.SizeOnly, batches[0].Kind);
        Assert.False(batches[0].RequiresAllKeys);
        Assert.Equal(3, batches[0].DirtyRelativePaths.Count);

        Assert.Equal(FileSystemRefreshKind.SizeOnly, batches[1].Kind);
        Assert.True(batches[1].RequiresAllKeys);
        Assert.Empty(batches[1].DirtyRelativePaths);
    }

    [Fact]
    public void FileSystemEventDebouncer_FullRebuild_ClearsDirtyPathsAndEscalatesKind()
    {
        FileSystemRefreshBatch flushedBatch = null;
        using var flushedEvent = new ManualResetEventSlim(false);

        using var debouncer = new FileSystemEventDebouncer(
            TimeSpan.FromMilliseconds(40),
            (FileSystemRefreshBatch batch) =>
            {
                flushedBatch = batch;
                flushedEvent.Set();
            });

        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "dirA/level.hip");
        debouncer.Schedule(FileSystemRefreshKind.FullRebuild);
        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "dirB/other.hop");

        Assert.True(flushedEvent.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken), "Debouncer did not flush within timeout.");

        Assert.NotNull(flushedBatch);
        Assert.Equal(FileSystemRefreshKind.FullRebuild, flushedBatch.Kind);
        Assert.False(flushedBatch.RequiresAllKeys);
        Assert.Empty(flushedBatch.DirtyRelativePaths);
    }

    [Fact]
    public void FileSystemEventDebouncer_CancelPending_ClearsDirtyPathsAndRequiresAllKeys()
    {
        FileSystemRefreshBatch flushedBatch = null;
        using var flushedEvent = new ManualResetEventSlim(false);

        using var debouncer = new FileSystemEventDebouncer(
            TimeSpan.FromMilliseconds(40),
            (FileSystemRefreshBatch batch) =>
            {
                flushedBatch = batch;
                flushedEvent.Set();
            });

        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, null);
        debouncer.CancelPending();

        debouncer.Schedule(FileSystemRefreshKind.SizeOnly, "dirA/level.hip");
        Assert.True(flushedEvent.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken), "Debouncer did not flush within timeout.");

        Assert.NotNull(flushedBatch);
        Assert.Equal(FileSystemRefreshKind.SizeOnly, flushedBatch.Kind);
        Assert.False(flushedBatch.RequiresAllKeys);
        Assert.Single(flushedBatch.DirtyRelativePaths);
        Assert.Equal(Path.Combine("dirA", "level.hip"), flushedBatch.DirtyRelativePaths[0]);
    }

    [Fact]
    public void RefreshCachedFileSizes_SingleDirtyKey_UpdatesChangedAndOmitsMissingWithoutThrowing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_iso_single_dirty_{Guid.NewGuid():N}");
        string subDir = Path.Combine(tempDir, "sub");
        Directory.CreateDirectory(subDir);

        try
        {
            string dirtyFile = Path.Combine(subDir, "edited.hip");
            string untouchedFile = Path.Combine(subDir, "untouched.hip");
            File.WriteAllBytes(dirtyFile, new byte[256]);
            File.WriteAllBytes(untouchedFile, new byte[512]);

            // Modify the dirty file on disk.
            File.WriteAllBytes(dirtyFile, new byte[4096]);

            string dirtyKey = Path.Combine("sub", "edited.hip");
            string missingKey = Path.Combine("sub", "deleted.hip");
            string missingDirKey = Path.Combine("no_such_dir", "missing.hip");

            Dictionary<string, long> refreshed = BuildISOHelper.RefreshCachedFileSizes(
                tempDir,
                [dirtyKey, missingKey, missingDirKey, "sub"],
                TestContext.Current.CancellationToken);

            Assert.Single(refreshed);
            Assert.Equal(4096L, refreshed[dirtyKey]);
            Assert.False(refreshed.ContainsKey(missingKey));
            Assert.False(refreshed.ContainsKey(missingDirKey));
            Assert.False(refreshed.ContainsKey("sub"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void RefreshCachedFileSizes_MalformedOrInvalidKeysMixedWithValidFiles_RefreshesValidFilesWithoutThrowing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_iso_invalid_keys_{Guid.NewGuid():N}");
        string subDir = Path.Combine(tempDir, "sub");
        Directory.CreateDirectory(subDir);

        try
        {
            string validFile = Path.Combine(subDir, "valid.hip");
            File.WriteAllBytes(validFile, new byte[1234]);

            string validKey = Path.Combine("sub", "valid.hip");
            string nullCharKey = "bad\0file.hip";
            string nullCharDirKey = Path.Combine("bad\0dir", "nested.hip");
            string invalidColonKey = "C::invalid:path.hip";

            Dictionary<string, long> refreshed = BuildISOHelper.RefreshCachedFileSizes(
                tempDir,
                [null, string.Empty, nullCharKey, invalidColonKey, validKey, nullCharDirKey],
                TestContext.Current.CancellationToken);

            Assert.Single(refreshed);
            Assert.Equal(1234L, refreshed[validKey]);
            Assert.False(refreshed.ContainsKey(nullCharKey));
            Assert.False(refreshed.ContainsKey(nullCharDirKey));
            Assert.False(refreshed.ContainsKey(invalidColonKey));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void RefreshCachedFileSizes_CanceledToken_PropagatesOperationCanceledException()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_iso_cancel_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.Throws<OperationCanceledException>((Action)(() =>
                BuildISOHelper.RefreshCachedFileSizes(tempDir, ["valid.hip", "bad\0file.hip"], cts.Token)));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FormatFileSystemWatcherErrorMessage_NormalException_UsesMessageWithoutStackTraceOrLeadingPeriod()
    {
        Exception captured;
        try
        {
            throw new InternalBufferOverflowException("Too many changes at once.");
        }
        catch (Exception ex)
        {
            captured = ex;
        }

        string formatted = BuildISOHelper.FormatFileSystemWatcherErrorMessage(captured);

        Assert.Contains("Too many changes at once.", formatted, StringComparison.Ordinal);
        Assert.Contains("FileSystemWatcher is now disabled", formatted, StringComparison.Ordinal);
        Assert.DoesNotContain("\n.", formatted, StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(captured.StackTrace));
        Assert.DoesNotContain(captured.StackTrace, formatted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t\r\n  ")]
    public void FormatFileSystemWatcherErrorMessage_NullOrWhitespaceMessage_UsesFallback(string message)
    {
        Exception error = message == null ? null : new IOException(message);

        string formatted = BuildISOHelper.FormatFileSystemWatcherErrorMessage(error);

        Assert.Contains("Unknown filesystem watcher error.", formatted, StringComparison.Ordinal);
        Assert.Contains("FileSystemWatcher is now disabled", formatted, StringComparison.Ordinal);
        Assert.DoesNotContain("\n.", formatted, StringComparison.Ordinal);
    }

    [Fact]
    public void MergeRefreshedFileSizes_UpdatesDirtyKey_RemovesMissingDirtyKey_PreservesUntouchedKeys()
    {
        string dirtyKey = Path.Combine("dirA", "edited.hip");
        string deletedKey = Path.Combine("dirA", "deleted.hip");
        string untouchedKey = Path.Combine("dirB", "untouched.hop");

        var cachedFileLengths = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            [dirtyKey] = 1024L,
            [deletedKey] = 2048L,
            [untouchedKey] = 4096L,
        };

        var refreshedSubset = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            [dirtyKey] = 8192L,
        };

        BuildISOHelper.MergeRefreshedFileSizes(
            cachedFileLengths,
            [dirtyKey, deletedKey],
            refreshedSubset);

        Assert.Equal(2, cachedFileLengths.Count);
        Assert.Equal(8192L, cachedFileLengths[dirtyKey]);
        Assert.False(cachedFileLengths.ContainsKey(deletedKey));
        Assert.Equal(4096L, cachedFileLengths[untouchedKey]);
    }

    [Fact]
    public void DeletePath_RemoveCachedFileLengths_UpdatesCalculateCachedIsoSizesImmediatelyWithoutDiskAccess()
    {
        string keyA = Path.Combine("dirA", "keep.hip");
        string keyB = Path.Combine("dirA", "delete_me.hip");
        string keyC = Path.Combine("dirB", "unchecked.hop");

        var cachedFileLengths = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            [keyA] = 1000L,
            [keyB] = 2500L,
            [keyC] = 5000L,
        };

        var container = new TreeNode();
        var rootNode = new TreeNode("Game") { Tag = string.Empty, ImageIndex = 0, Checked = true };
        var dirA = new TreeNode("dirA") { Tag = "dirA", ImageIndex = 0, Checked = true };
        var dirB = new TreeNode("dirB") { Tag = "dirB", ImageIndex = 0, Checked = false };
        dirA.Nodes.Add(new TreeNode("keep.hip") { Tag = keyA, Checked = true });
        dirA.Nodes.Add(new TreeNode("delete_me.hip") { Tag = keyB, Checked = true });
        dirB.Nodes.Add(new TreeNode("unchecked.hop") { Tag = keyC, Checked = false });
        rootNode.Nodes.Add(dirA);
        rootNode.Nodes.Add(dirB);
        container.Nodes.Add(rootNode);

        var (checkedBefore, totalBefore) = BuildISOHelper.CalculateCachedIsoSizes(container.Nodes, cachedFileLengths);
        Assert.Equal(3500L, checkedBefore);
        Assert.Equal(8500L, totalBefore);

        // Simulate OnFileDeleted fast path: delete node, remove cached length, recalculate immediately.
        Assert.True(BuildISOHelper.TryDeleteNodeByRelativePath(container.Nodes, keyB));
        BuildISOHelper.RemoveCachedFileLengths(cachedFileLengths, keyB);

        var (checkedAfter, totalAfter) = BuildISOHelper.CalculateCachedIsoSizes(container.Nodes, cachedFileLengths);
        Assert.Equal(1000L, checkedAfter);
        Assert.Equal(6000L, totalAfter);
        Assert.False(cachedFileLengths.ContainsKey(keyB));
    }

    [Fact]
    public void ScanDirectoryTree_ProducesIdenticalRelativeKeysCountsAndLengthsAcrossNestedSubdirectories()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_iso_scan_{Guid.NewGuid():N}");
        string subA = Path.Combine(tempDir, "dirA");
        string subDeep = Path.Combine(subA, "nested", "deep");
        string subEmpty = Path.Combine(tempDir, "emptyDir");
        Directory.CreateDirectory(subDeep);
        Directory.CreateDirectory(subEmpty);

        try
        {
            string rootFile = Path.Combine(tempDir, "SYSTEM.CNF");
            string midFile = Path.Combine(subA, "hb01.hip");
            string deepFile = Path.Combine(subDeep, "hb01.hop");
            File.WriteAllBytes(rootFile, new byte[128]);
            File.WriteAllBytes(midFile, new byte[1024]);
            File.WriteAllBytes(deepFile, new byte[3072]);

            BuildIsoScanResult scan = BuildISOHelper.ScanDirectoryTree(tempDir, TestContext.Current.CancellationToken);

            Assert.Equal(string.Empty, scan.Root.RelativeKey);
            Assert.Equal(3, scan.FileLengths.Count);
            Assert.Equal(128L, scan.FileLengths[BuildISOHelper.GetRelativePathKey(tempDir, rootFile)]);
            Assert.Equal(1024L, scan.FileLengths[BuildISOHelper.GetRelativePathKey(tempDir, midFile)]);
            Assert.Equal(3072L, scan.FileLengths[BuildISOHelper.GetRelativePathKey(tempDir, deepFile)]);

            void AssertSnapshotKeysMatchGetRelativePathKey(BuildIsoDirectorySnapshot dirSnapshot, string expectedDirPath)
            {
                Assert.Equal(BuildISOHelper.GetRelativePathKey(tempDir, expectedDirPath), dirSnapshot.RelativeKey);
                foreach (var fileSnapshot in dirSnapshot.Files)
                {
                    Assert.Equal(BuildISOHelper.GetRelativePathKey(tempDir, fileSnapshot.FullPath), fileSnapshot.RelativeKey);
                    Assert.Equal(scan.FileLengths[fileSnapshot.RelativeKey], fileSnapshot.Length);
                }

                foreach (var childDir in dirSnapshot.Directories)
                {
                    AssertSnapshotKeysMatchGetRelativePathKey(childDir, Path.Combine(expectedDirPath, childDir.Name));
                }
            }

            AssertSnapshotKeysMatchGetRelativePathKey(scan.Root, tempDir);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void BuildIsoRefreshMicrobenchmark_SyntheticTree_VerifiesIncrementalKeyCountAndAllocations()
    {
        // Use a smaller tree in default CI test execution to stay fast while verifying the microbenchmark helper
        // and functional/allocation invariants without brittle wall-clock assertions.
        BuildIsoBenchmarkSummary summary = BuildIsoRefreshMicrobenchmark.RunSyntheticTreeBenchmark(
            subdirectoryCount: 10,
            filesPerSubdirectory: 15,
            measuredTrials: 3,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(150, summary.TotalFiles);
        Assert.Equal(1, summary.SingleDirtyKeyRefreshedCount);
        Assert.Equal(150, summary.FullRefreshKeyCount);
        Assert.Equal(150, summary.ScannedFileCount);
        Assert.True(summary.SingleDirtyKeyMedianAllocatedBytes < summary.FullRefreshMedianAllocatedBytes);
    }
}

internal readonly record struct BuildIsoBenchmarkSummary(
    int TotalFiles,
    int SingleDirtyKeyRefreshedCount,
    int FullRefreshKeyCount,
    int ScannedFileCount,
    double SingleDirtyKeyMedianMs,
    long SingleDirtyKeyMedianAllocatedBytes,
    double FullRefreshMedianMs,
    long FullRefreshMedianAllocatedBytes,
    double ScanDirectoryTreeMedianMs,
    long ScanDirectoryTreeMedianAllocatedBytes);

internal static class BuildIsoRefreshMicrobenchmark
{
    public static BuildIsoBenchmarkSummary RunSyntheticTreeBenchmark(
        int subdirectoryCount = 50,
        int filesPerSubdirectory = 30,
        int measuredTrials = 7,
        CancellationToken cancellationToken = default)
    {
        if (subdirectoryCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(subdirectoryCount));
        if (filesPerSubdirectory <= 0)
            throw new ArgumentOutOfRangeException(nameof(filesPerSubdirectory));
        if (measuredTrials <= 0)
            throw new ArgumentOutOfRangeException(nameof(measuredTrials));

        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_iso_bench_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            int totalFiles = subdirectoryCount * filesPerSubdirectory;
            var allKeys = new List<string>(totalFiles);
            byte[] payload = new byte[64];

            for (int d = 0; d < subdirectoryCount; d++)
            {
                string dirName = $"dir_{d:D2}";
                string dirPath = Path.Combine(tempDir, dirName);
                Directory.CreateDirectory(dirPath);

                for (int f = 0; f < filesPerSubdirectory; f++)
                {
                    string fileName = $"file_{f:D2}.hip";
                    string filePath = Path.Combine(dirPath, fileName);
                    File.WriteAllBytes(filePath, payload);
                    allKeys.Add(Path.Combine(dirName, fileName));
                }
            }

            string[] singleDirtyKey = [allKeys[0]];

            // Warmup
            _ = BuildISOHelper.RefreshCachedFileSizes(tempDir, singleDirtyKey, cancellationToken);
            _ = BuildISOHelper.RefreshCachedFileSizes(tempDir, allKeys, cancellationToken);
            _ = BuildISOHelper.ScanDirectoryTree(tempDir, cancellationToken);

            double[] singleMs = new double[measuredTrials];
            long[] singleAlloc = new long[measuredTrials];
            int singleCount = 0;

            double[] fullMs = new double[measuredTrials];
            long[] fullAlloc = new long[measuredTrials];
            int fullCount = 0;

            double[] scanMs = new double[measuredTrials];
            long[] scanAlloc = new long[measuredTrials];
            int scanCount = 0;

            var sw = new Stopwatch();

            for (int i = 0; i < measuredTrials; i++)
            {
                long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                sw.Restart();
                Dictionary<string, long> singleResult = BuildISOHelper.RefreshCachedFileSizes(tempDir, singleDirtyKey, cancellationToken);
                sw.Stop();
                long allocAfter = GC.GetAllocatedBytesForCurrentThread();
                singleMs[i] = sw.Elapsed.TotalMilliseconds;
                singleAlloc[i] = allocAfter - allocBefore;
                singleCount = singleResult.Count;
            }

            for (int i = 0; i < measuredTrials; i++)
            {
                long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                sw.Restart();
                Dictionary<string, long> fullResult = BuildISOHelper.RefreshCachedFileSizes(tempDir, allKeys, cancellationToken);
                sw.Stop();
                long allocAfter = GC.GetAllocatedBytesForCurrentThread();
                fullMs[i] = sw.Elapsed.TotalMilliseconds;
                fullAlloc[i] = allocAfter - allocBefore;
                fullCount = fullResult.Count;
            }

            for (int i = 0; i < measuredTrials; i++)
            {
                long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                sw.Restart();
                BuildIsoScanResult scanResult = BuildISOHelper.ScanDirectoryTree(tempDir, cancellationToken);
                sw.Stop();
                long allocAfter = GC.GetAllocatedBytesForCurrentThread();
                scanMs[i] = sw.Elapsed.TotalMilliseconds;
                scanAlloc[i] = allocAfter - allocBefore;
                scanCount = scanResult.FileLengths.Count;
            }

            return new BuildIsoBenchmarkSummary(
                TotalFiles: totalFiles,
                SingleDirtyKeyRefreshedCount: singleCount,
                FullRefreshKeyCount: fullCount,
                ScannedFileCount: scanCount,
                SingleDirtyKeyMedianMs: Median(singleMs),
                SingleDirtyKeyMedianAllocatedBytes: Median(singleAlloc),
                FullRefreshMedianMs: Median(fullMs),
                FullRefreshMedianAllocatedBytes: Median(fullAlloc),
                ScanDirectoryTreeMedianMs: Median(scanMs),
                ScanDirectoryTreeMedianAllocatedBytes: Median(scanAlloc));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private static double Median(double[] values)
    {
        Array.Sort(values);
        int mid = values.Length / 2;
        return values.Length % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2.0;
    }

    private static long Median(long[] values)
    {
        Array.Sort(values);
        int mid = values.Length / 2;
        return values.Length % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
    }
}
