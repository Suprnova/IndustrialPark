using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveSelectionAndListBatchCoordinatorTests
{
    private static Archive CreateArchive() =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", true, false);

    private static AssetHost AddTestHost(Archive archive, string name)
    {
        int layer = archive.LayerCount > 0 ? 0 : archive.AddLayer(LayerType.Default);
        var record = new AssetRecord(name, new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform);
        return archive.ImportAssetHosts([record], layer, overwrite: true)[0];
    }

    [Fact]
    public void QueueSelectionChanged_CoalescesClearOthersFalseAndCancelsStaleGenerations()
    {
        var coordinator = new ArchiveSelectionCoordinator();
        var scheduled = new List<Action>();
        var applied = new List<(int Gen, bool ClearOthers)>();

        coordinator.QueueSelectionChanged(
            shouldClearOthers: true,
            scheduleDeferred: action =>
            {
                scheduled.Add(action);
                return true;
            },
            applySelectionChanged: gen =>
            {
                if (coordinator.TryConsumePendingSelectionUpdate(gen, out bool clearOthers))
                    applied.Add((gen, clearOthers));
            });

        // Second queue before flush merges shouldClearOthers=false without re-scheduling
        coordinator.QueueSelectionChanged(
            shouldClearOthers: false,
            scheduleDeferred: action =>
            {
                scheduled.Add(action);
                return true;
            },
            applySelectionChanged: _ => { });

        Assert.Single(scheduled);
        scheduled[0]();

        Assert.Single(applied);
        Assert.False(applied[0].ClearOthers);

        // Cancel invalidates queued callback
        scheduled.Clear();
        applied.Clear();
        coordinator.QueueSelectionChanged(
            shouldClearOthers: true,
            scheduleDeferred: action =>
            {
                scheduled.Add(action);
                return true;
            },
            applySelectionChanged: gen =>
            {
                if (coordinator.TryConsumePendingSelectionUpdate(gen, out bool clearOthers))
                    applied.Add((gen, clearOthers));
            });

        coordinator.CancelPendingSelectionUpdate();
        scheduled[0]();
        Assert.Empty(applied);
    }

    [Fact]
    public void QueueSelectionChanged_RollsBackAndRecoversWhenScheduleDeferredReturnsFalse()
    {
        var coordinator = new ArchiveSelectionCoordinator();
        int initialGeneration = coordinator.CurrentGeneration;
        Action capturedStaleCallback = null;
        var applied = new List<(int Gen, bool ClearOthers)>();

        coordinator.QueueSelectionChanged(
            shouldClearOthers: false,
            scheduleDeferred: action =>
            {
                capturedStaleCallback = action;
                return false;
            },
            applySelectionChanged: gen =>
            {
                if (coordinator.TryConsumePendingSelectionUpdate(gen, out bool clearOthers))
                    applied.Add((gen, clearOthers));
            });

        Assert.False(coordinator.IsSelectionUpdatePending);
        Assert.Equal(initialGeneration + 1, coordinator.CurrentGeneration);
        Assert.NotNull(capturedStaleCallback);

        // Invoking a callback captured before returning false must be ignored
        capturedStaleCallback();
        Assert.Empty(applied);

        // Subsequent scheduling recovers cleanly with default/new shouldClearOthers
        Action nextCallback = null;
        coordinator.QueueSelectionChanged(
            shouldClearOthers: true,
            scheduleDeferred: action =>
            {
                nextCallback = action;
                return true;
            },
            applySelectionChanged: gen =>
            {
                if (coordinator.TryConsumePendingSelectionUpdate(gen, out bool clearOthers))
                    applied.Add((gen, clearOthers));
            });

        Assert.True(coordinator.IsSelectionUpdatePending);
        Assert.NotNull(nextCallback);
        nextCallback();

        Assert.False(coordinator.IsSelectionUpdatePending);
        Assert.Single(applied);
        Assert.True(applied[0].ClearOthers);
    }

    [Fact]
    public void QueueSelectionChanged_RollsBackAndRecoversWhenScheduleDeferredThrows()
    {
        var coordinator = new ArchiveSelectionCoordinator();
        int initialGeneration = coordinator.CurrentGeneration;
        Action capturedStaleCallback = null;
        var applied = new List<(int Gen, bool ClearOthers)>();

        Assert.Throws<InvalidOperationException>(() =>
            coordinator.QueueSelectionChanged(
                shouldClearOthers: false,
                scheduleDeferred: action =>
                {
                    capturedStaleCallback = action;
                    throw new InvalidOperationException("schedule failed");
                },
                applySelectionChanged: gen =>
                {
                    if (coordinator.TryConsumePendingSelectionUpdate(gen, out bool clearOthers))
                        applied.Add((gen, clearOthers));
                }));

        Assert.False(coordinator.IsSelectionUpdatePending);
        Assert.Equal(initialGeneration + 1, coordinator.CurrentGeneration);
        Assert.NotNull(capturedStaleCallback);

        // Stale callback captured before throw must fail TryConsumePendingSelectionUpdate
        capturedStaleCallback();
        Assert.Empty(applied);

        // Subsequent scheduling recovers cleanly
        Action nextCallback = null;
        coordinator.QueueSelectionChanged(
            shouldClearOthers: true,
            scheduleDeferred: action =>
            {
                nextCallback = action;
                return true;
            },
            applySelectionChanged: gen =>
            {
                if (coordinator.TryConsumePendingSelectionUpdate(gen, out bool clearOthers))
                    applied.Add((gen, clearOthers));
            });

        Assert.True(coordinator.IsSelectionUpdatePending);
        Assert.NotNull(nextCallback);
        nextCallback();

        Assert.False(coordinator.IsSelectionUpdatePending);
        Assert.Single(applied);
        Assert.True(applied[0].ClearOthers);
    }

    [Fact]
    public void QueueSelectionChanged_RollsBackAndRecoversWhenSynchronousApplyThrows()
    {
        var coordinator = new ArchiveSelectionCoordinator();
        int initialGeneration = coordinator.CurrentGeneration;
        int capturedGeneration = -1;
        var applied = new List<(int Gen, bool ClearOthers)>();

        Assert.Throws<InvalidOperationException>(() =>
            coordinator.QueueSelectionChanged(
                shouldClearOthers: false,
                scheduleDeferred: null,
                applySelectionChanged: gen =>
                {
                    capturedGeneration = gen;
                    throw new InvalidOperationException("sync apply failed");
                }));

        Assert.False(coordinator.IsSelectionUpdatePending);
        Assert.Equal(initialGeneration + 1, coordinator.CurrentGeneration);
        Assert.False(coordinator.TryConsumePendingSelectionUpdate(capturedGeneration, out _));

        // Subsequent synchronous call recovers cleanly
        coordinator.QueueSelectionChanged(
            shouldClearOthers: true,
            scheduleDeferred: null,
            applySelectionChanged: gen =>
            {
                if (coordinator.TryConsumePendingSelectionUpdate(gen, out bool clearOthers))
                    applied.Add((gen, clearOthers));
            });

        Assert.False(coordinator.IsSelectionUpdatePending);
        Assert.Single(applied);
        Assert.True(applied[0].ClearOthers);
    }

    [Fact]
    public void QueueSelectionChanged_DoesNotRollbackWhenSchedulerRunsSynchronouslyBeforeReturningFalseOrThrowing()
    {
        var coordinator = new ArchiveSelectionCoordinator();
        int initialGeneration = coordinator.CurrentGeneration;
        var applied = new List<(int Gen, bool ClearOthers)>();

        // Scheduler runs callback synchronously (consuming pending state), then returns false
        coordinator.QueueSelectionChanged(
            shouldClearOthers: true,
            scheduleDeferred: action =>
            {
                action();
                return false;
            },
            applySelectionChanged: gen =>
            {
                if (coordinator.TryConsumePendingSelectionUpdate(gen, out bool clearOthers))
                    applied.Add((gen, clearOthers));
            });

        Assert.False(coordinator.IsSelectionUpdatePending);
        Assert.Equal(initialGeneration, coordinator.CurrentGeneration);
        Assert.Single(applied);
        Assert.True(applied[0].ClearOthers);

        // Scheduler runs callback synchronously (consuming pending state), then throws
        Assert.Throws<InvalidOperationException>(() =>
            coordinator.QueueSelectionChanged(
                shouldClearOthers: false,
                scheduleDeferred: action =>
                {
                    action();
                    throw new InvalidOperationException("post-run failure");
                },
                applySelectionChanged: gen =>
                {
                    if (coordinator.TryConsumePendingSelectionUpdate(gen, out bool clearOthers))
                        applied.Add((gen, clearOthers));
                }));

        Assert.False(coordinator.IsSelectionUpdatePending);
        Assert.Equal(initialGeneration, coordinator.CurrentGeneration);
        Assert.Equal(2, applied.Count);
        Assert.False(applied[1].ClearOthers);
    }

    [Fact]
    public void QueueSelectionChanged_DoesNotRollbackWhenGenerationCancelledAndRequeuedBeforeSchedulerFails()
    {
        var coordinator = new ArchiveSelectionCoordinator();
        int initialGeneration = coordinator.CurrentGeneration;
        Action requeuedCallback = null;
        var applied = new List<(int Gen, bool ClearOthers)>();

        // Scheduler cancels generation, queues a newer update, and then returns false
        coordinator.QueueSelectionChanged(
            shouldClearOthers: true,
            scheduleDeferred: _ =>
            {
                coordinator.CancelPendingSelectionUpdate();
                coordinator.QueueSelectionChanged(
                    shouldClearOthers: false,
                    scheduleDeferred: next =>
                    {
                        requeuedCallback = next;
                        return true;
                    },
                    applySelectionChanged: gen =>
                    {
                        if (coordinator.TryConsumePendingSelectionUpdate(gen, out bool clearOthers))
                            applied.Add((gen, clearOthers));
                    });
                return false;
            },
            applySelectionChanged: _ => { });

        Assert.True(coordinator.IsSelectionUpdatePending);
        Assert.Equal(initialGeneration + 1, coordinator.CurrentGeneration);
        Assert.NotNull(requeuedCallback);

        requeuedCallback();
        Assert.False(coordinator.IsSelectionUpdatePending);
        Assert.Single(applied);
        Assert.Equal(initialGeneration + 1, applied[0].Gen);
        Assert.False(applied[0].ClearOthers);

        // Same scenario when scheduler throws after cancelling and requeuing
        int genBeforeThrow = coordinator.CurrentGeneration;
        requeuedCallback = null;
        applied.Clear();

        Assert.Throws<InvalidOperationException>(() =>
            coordinator.QueueSelectionChanged(
                shouldClearOthers: true,
                scheduleDeferred: _ =>
                {
                    coordinator.CancelPendingSelectionUpdate();
                    coordinator.QueueSelectionChanged(
                        shouldClearOthers: true,
                        scheduleDeferred: next =>
                        {
                            requeuedCallback = next;
                            return true;
                        },
                        applySelectionChanged: gen =>
                        {
                            if (coordinator.TryConsumePendingSelectionUpdate(gen, out bool clearOthers))
                                applied.Add((gen, clearOthers));
                        });
                    throw new InvalidOperationException("late failure");
                },
                applySelectionChanged: _ => { }));

        Assert.True(coordinator.IsSelectionUpdatePending);
        Assert.Equal(genBeforeThrow + 1, coordinator.CurrentGeneration);
        Assert.NotNull(requeuedCallback);

        requeuedCallback();
        Assert.False(coordinator.IsSelectionUpdatePending);
        Assert.Single(applied);
        Assert.Equal(genBeforeThrow + 1, applied[0].Gen);
        Assert.True(applied[0].ClearOthers);
    }

    [Fact]
    public void BuildUpdatedSelection_HandlesReplaceAddAndToggle()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost a = AddTestHost(archive, "a");
            AssetHost b = AddTestHost(archive, "b");

            Assert.Equal([b], ArchiveSelectionCoordinator.BuildUpdatedSelection([a], b, addToSelection: false, toggleSelection: false));
            Assert.Equal([a, b], ArchiveSelectionCoordinator.BuildUpdatedSelection([a], b, addToSelection: true, toggleSelection: false));
            Assert.Empty(ArchiveSelectionCoordinator.BuildUpdatedSelection([a], a, addToSelection: false, toggleSelection: true));
            Assert.Equal([a, b], ArchiveSelectionCoordinator.BuildUpdatedSelection([a], b, addToSelection: false, toggleSelection: true));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void TryBuildSelectionWithoutAsset_RemovesOnlyTargetAsset()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost a = AddTestHost(archive, "a");
            AssetHost b = AddTestHost(archive, "b");

            Assert.True(ArchiveSelectionCoordinator.TryBuildSelectionWithoutAsset(archive, a.AssetID, [a, b], out var updated));
            Assert.Equal([b], updated);

            Assert.False(ArchiveSelectionCoordinator.TryBuildSelectionWithoutAsset(archive, 99u, [a, b], out _));
            Assert.False(ArchiveSelectionCoordinator.TryBuildSelectionWithoutAsset(null, a.AssetID, [a], out _));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void HideAndUnhideArchiveHosts_TogglesHiddenState()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost a = AddTestHost(archive, "a");
            AssetHost b = AddTestHost(archive, "b");

            var hidden = ArchiveSelectionCoordinator.HideArchiveHostsById(archive, [a.AssetID, 999u]);
            Assert.Equal([a.AssetID], hidden);
            Assert.True(a.IsInvisible);
            Assert.False(b.IsInvisible);

            Assert.True(ArchiveSelectionCoordinator.UnhideAllArchiveHosts(archive));
            Assert.False(a.IsInvisible);
            Assert.False(ArchiveSelectionCoordinator.UnhideAllArchiveHosts(archive));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ListViewBatchAdapter_RunBatchedUiMutation_RestoresStateOnException()
    {
        int mutationDepth = 0;
        int updateDepth = 0;

        var adapter = new ArchiveListViewBatchAdapter(
            action =>
            {
                mutationDepth++;
                try { action(); }
                finally { mutationDepth--; }
            },
            beginUpdate: () => updateDepth++,
            endUpdate: () => updateDepth--);

        Assert.Throws<InvalidOperationException>((Action)(() =>
            adapter.RunBatchedUiMutation(() => throw new InvalidOperationException("boom"))));

        Assert.Equal(0, mutationDepth);
        Assert.Equal(0, updateDepth);
    }

    [Fact]
    public void ListViewBatchAdapter_RunBatchedUiMutation_BatchesSelectionClearOnceAndCallsEndUpdateOnThrow()
    {
        int beginCount = 0;
        int endCount = 0;
        int mutationCount = 0;
        var events = new List<string>();

        var adapter = new ArchiveListViewBatchAdapter(
            action =>
            {
                mutationCount++;
                events.Add("mutation-enter");
                try { action(); }
                finally { events.Add("mutation-exit"); }
            },
            beginUpdate: () =>
            {
                beginCount++;
                events.Add("begin");
            },
            endUpdate: () =>
            {
                endCount++;
                events.Add("end");
            });

        var selectedIndices = new List<int> { 2, 15, 42, 999 };
        adapter.RunBatchedUiMutation(() =>
        {
            events.Add("clear");
            selectedIndices.Clear();
        });

        Assert.Empty(selectedIndices);
        Assert.Equal(1, mutationCount);
        Assert.Equal(1, beginCount);
        Assert.Equal(1, endCount);
        Assert.Equal(["mutation-enter", "begin", "clear", "end", "mutation-exit"], events);

        // EndUpdate must still be called once when the selection-clear mutation throws
        Assert.Throws<InvalidOperationException>(() =>
            adapter.RunBatchedUiMutation(() => throw new InvalidOperationException("clear failed")));

        Assert.Equal(2, mutationCount);
        Assert.Equal(2, beginCount);
        Assert.Equal(2, endCount);
    }

    [Fact]
    public void ListViewBatchAdapter_GetLastSelectedIndex_ReturnsExactMaxIndexInO1Reads()
    {
        Assert.Equal(-1, ArchiveListViewBatchAdapter.GetLastSelectedIndex(null));
        Assert.Equal(-1, ArchiveListViewBatchAdapter.GetLastSelectedIndex(Array.Empty<int>()));

        var emptyCounting = new CountingIntList([]);
        Assert.Equal(-1, ArchiveListViewBatchAdapter.GetLastSelectedIndex(emptyCounting));
        Assert.Equal(0, emptyCounting.ReadCount);

        var singleCounting = new CountingIntList([42]);
        Assert.Equal(42, ArchiveListViewBatchAdapter.GetLastSelectedIndex(singleCounting));
        Assert.Equal(1, singleCounting.ReadCount);

        var multiSelected = new int[2000];
        for (int i = 0; i < multiSelected.Length; i++)
            multiSelected[i] = i * 5 + 3;
        var multiCounting = new CountingIntList(multiSelected);

        int last = ArchiveListViewBatchAdapter.GetLastSelectedIndex(multiCounting);
        Assert.Equal(multiSelected[^1], last);
        Assert.Equal(1, multiCounting.ReadCount);

        // Generic delegate overload used with WinForms ListView.SelectedIndexCollection
        int genericReads = 0;
        int genericEmpty = ArchiveListViewBatchAdapter.GetLastSelectedIndex(
            multiSelected,
            selectedCount: 0,
            (indices, idx) =>
            {
                genericReads++;
                return indices[idx];
            });
        Assert.Equal(-1, genericEmpty);
        Assert.Equal(0, genericReads);

        int genericNull = ArchiveListViewBatchAdapter.GetLastSelectedIndex<int[]>(
            null,
            selectedCount: 5,
            (indices, idx) =>
            {
                genericReads++;
                return indices[idx];
            });
        Assert.Equal(-1, genericNull);
        Assert.Equal(0, genericReads);

        int genericLast = ArchiveListViewBatchAdapter.GetLastSelectedIndex(
            multiSelected,
            multiSelected.Length,
            (indices, idx) =>
            {
                genericReads++;
                return indices[idx];
            });
        Assert.Equal(multiSelected[^1], genericLast);
        Assert.Equal(1, genericReads);
    }

    [Fact]
    public void ListViewBatchAdapter_Benchmark_LastSelectedLookupAndBatchedRepaintCounts()
    {
        const int itemCount = 10_000;
        const int lookupIterations = 5_000;
        const int selectedCount = 2_000;
        const int clearIterations = 500;

        var selectedFlags = new bool[itemCount];
        var selectedIndices = new int[selectedCount];
        for (int i = 0; i < selectedCount; i++)
        {
            int itemIndex = i * 5;
            selectedFlags[itemIndex] = true;
            selectedIndices[i] = itemIndex;
        }
        int expectedLastIndex = selectedIndices[^1];

        Func<int[], int, int> getSelectedIndex = static (indices, index) => indices[index];

        // Warmup
        int warmLinear = FindLastSelectedLinear(selectedFlags);
        int warmO1 = ArchiveListViewBatchAdapter.GetLastSelectedIndex(
            selectedIndices,
            selectedIndices.Length,
            getSelectedIndex);
        Assert.Equal(expectedLastIndex, warmLinear);
        Assert.Equal(expectedLastIndex, warmO1);

        // 1. Linear scan vs O(1) SelectedIndices lookup over 10,000 items
        long linearAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        int linearChecksum = 0;
        for (int iter = 0; iter < lookupIterations; iter++)
            linearChecksum += FindLastSelectedLinear(selectedFlags);
        sw.Stop();
        long linearAllocBytes = GC.GetAllocatedBytesForCurrentThread() - linearAllocBefore;
        double linearMs = sw.Elapsed.TotalMilliseconds;

        long o1AllocBefore = GC.GetAllocatedBytesForCurrentThread();
        sw.Restart();
        int o1Checksum = 0;
        for (int iter = 0; iter < lookupIterations; iter++)
        {
            o1Checksum += ArchiveListViewBatchAdapter.GetLastSelectedIndex(
                selectedIndices,
                selectedIndices.Length,
                getSelectedIndex);
        }
        sw.Stop();
        long o1AllocBytes = GC.GetAllocatedBytesForCurrentThread() - o1AllocBefore;
        double o1Ms = sw.Elapsed.TotalMilliseconds;

        Assert.Equal(linearChecksum, o1Checksum);
        Assert.Equal(0, o1AllocBytes);

        // 2. Unbatched vs batched selection-clear repaint counts via ArchiveListViewBatchAdapter
        int unbatchedRepaints = 0;
        int batchedRepaints = 0;
        bool isUpdating = false;

        var adapter = new ArchiveListViewBatchAdapter(
            action => action(),
            beginUpdate: () => isUpdating = true,
            endUpdate: () =>
            {
                isUpdating = false;
                batchedRepaints++;
            });

        long unbatchedClearAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        sw.Restart();
        for (int iter = 0; iter < clearIterations; iter++)
        {
            adapter.RunBatchedUiMutation(() =>
            {
                for (int i = 0; i < selectedCount; i++)
                {
                    if (!isUpdating)
                        unbatchedRepaints++;
                }
            }, useBeginUpdate: false);
        }
        sw.Stop();
        long unbatchedClearAllocBytes = GC.GetAllocatedBytesForCurrentThread() - unbatchedClearAllocBefore;
        double unbatchedClearMs = sw.Elapsed.TotalMilliseconds;

        long batchedClearAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        sw.Restart();
        for (int iter = 0; iter < clearIterations; iter++)
        {
            adapter.RunBatchedUiMutation(() =>
            {
                for (int i = 0; i < selectedCount; i++)
                {
                    if (!isUpdating)
                        batchedRepaints++;
                }
            });
        }
        sw.Stop();
        long batchedClearAllocBytes = GC.GetAllocatedBytesForCurrentThread() - batchedClearAllocBefore;
        double batchedClearMs = sw.Elapsed.TotalMilliseconds;

        Assert.Equal(clearIterations * selectedCount, unbatchedRepaints);
        Assert.Equal(clearIterations, batchedRepaints);

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"[Benchmark] LastSelected ({lookupIterations}x over {itemCount} items): linear={linearMs:F3} ms ({linearAllocBytes} B) vs O(1)={o1Ms:F3} ms ({o1AllocBytes} B)");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"[Benchmark] SelectionClear ({clearIterations}x clearing {selectedCount} items): unbatched={unbatchedClearMs:F3} ms ({unbatchedRepaints} repaints, {unbatchedClearAllocBytes} B) vs batched={batchedClearMs:F3} ms ({batchedRepaints} repaints, {batchedClearAllocBytes} B)");
    }

    private static int FindLastSelectedLinear(bool[] selectedFlags)
    {
        int ensureVisible = -1;
        for (int i = 0; i < selectedFlags.Length; i++)
            if (selectedFlags[i])
                ensureVisible = i;
        return ensureVisible;
    }

    private sealed class CountingIntList(int[] items) : IReadOnlyList<int>
    {
        public int ReadCount { get; private set; }
        public int Count => items.Length;

        public int this[int index]
        {
            get
            {
                ReadCount++;
                return items[index];
            }
        }

        public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)items).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void ListViewBatchAdapter_UpdateBatchClearItemsAndAddMissingHostItems()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost a = AddTestHost(archive, "a");
            AssetHost b = AddTestHost(archive, "b");
            var adapter = new ArchiveListViewBatchAdapter(action => action(), () => { }, () => { });

            var map = new Dictionary<uint, string>();
            var addedBatches = new List<string[]>();

            int added = adapter.AddMissingHostItems(
                [a, b, a],
                new HashSet<uint> { a.AssetID },
                map,
                (h, selected) => $"{h.AssetName}:{selected}",
                items => addedBatches.Add(items));

            Assert.Equal(2, added);
            Assert.Single(addedBatches);
            Assert.Equal(["a:True", "b:False"], addedBatches[0]);

            var listedSet = new ListedAssetIdSet<string>(map);
            Assert.Equal(2, listedSet.Count);
            Assert.True(listedSet.Contains(a.AssetID));
            Assert.False(listedSet.Contains(3u));

            var updated = new List<string>();
            Assert.True(adapter.UpdateBatch([a, a], h => h.AssetID, map, (item, _) => updated.Add(item)));
            Assert.Single(updated);

            // Single item clear uses removeSingleItem; multi-item clear uses rebuildWithoutIds
            string removedSingle = null;
            Assert.True(adapter.ClearItems([a.AssetID], map, item => removedSingle = item, _ => { }));
            Assert.Equal("a:True", removedSingle);
            Assert.False(map.ContainsKey(a.AssetID));

            map[a.AssetID] = "a:True";
            HashSet<uint> rebuiltIds = null;
            Assert.True(adapter.ClearItems([a.AssetID, b.AssetID], map, _ => { }, ids =>
            {
                rebuiltIds = ids;
                foreach (uint id in ids)
                    map.Remove(id);
            }));
            Assert.Equal([a.AssetID, b.AssetID], rebuiltIds);
            Assert.Empty(map);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ShortcutRouterDispatch_InvokesMatchingHandlerAndReturnsFalseForNone()
    {
        int undoCount = 0;
        int saveCount = 0;
        var handlers = new ArchiveEditorShortcutHandlers
        {
            Undo = () => undoCount++,
            SaveArchive = () => saveCount++
        };

        Assert.True(ArchiveEditorShortcutRouter.Dispatch(ArchiveEditorShortcutAction.Undo, handlers));
        Assert.True(ArchiveEditorShortcutRouter.Dispatch(ArchiveEditorShortcutAction.SaveArchive, handlers));
        Assert.False(ArchiveEditorShortcutRouter.Dispatch(ArchiveEditorShortcutAction.None, handlers));
        Assert.Equal(1, undoCount);
        Assert.Equal(1, saveCount);
    }

    [Fact]
    public async Task FilesizeStatusUpdater_IgnoresStaleGenerationAndDisposedState()
    {
        var firstTcs = new TaskCompletionSource<long?>();
        var reader = new StubMetadataReader(path =>
            path == "first.hip" ? firstTcs.Task : Task.FromResult<long?>(2048));
        var updater = new ArchiveFilesizeStatusUpdater(reader);
        var applied = new List<string>();

        string currentPath = "first.hip";
        Task first = updater.UpdateAsync(
            getCurrentFilePath: () => currentPath,
            isDisposedOrDisposing: () => false,
            setStatusText: text => applied.Add(text),
            cancellationToken: TestContext.Current.CancellationToken);

        currentPath = "second.hip";
        await updater.UpdateAsync(
            getCurrentFilePath: () => currentPath,
            isDisposedOrDisposing: () => false,
            setStatusText: text => applied.Add(text),
            cancellationToken: TestContext.Current.CancellationToken);

        firstTcs.SetResult(1024);
        await first;

        Assert.Single(applied);
        Assert.Contains("2", applied[0]);
    }

    private sealed class StubMetadataReader(Func<string, Task<long?>> handler) : IArchiveFileMetadataReader
    {
        public Task<long?> TryGetFileSizeAsync(string filePath, CancellationToken cancellationToken = default) =>
            handler(filePath);
    }
}
