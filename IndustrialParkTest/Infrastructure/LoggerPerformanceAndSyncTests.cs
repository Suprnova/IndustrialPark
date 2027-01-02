using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.Infrastructure;

public class LoggerPerformanceAndSyncTests
{
    [Fact]
    public void Logger_Get_MatchesStringJoinAcrossNormalEmptyNullAndClearSequences()
    {
        var logger = new Logger();
        Assert.Equal(string.Join("\n\n", logger.Lines), logger.Get());

        string[] sequence1 =
        [
            "first",
            "second",
            "",
            "after-empty",
            null,
            "after-null",
            "",
            "",
            null,
            null,
            "final",
        ];

        foreach (string entry in sequence1)
        {
            logger.Log(entry);
            Assert.Equal(string.Join("\n\n", logger.Lines), logger.Get());
        }

        logger.Clear();
        Assert.Empty(logger.Lines);
        Assert.Equal(string.Empty, logger.Get());
        Assert.Equal(string.Join("\n\n", logger.Lines), logger.Get());

        // Starting with empty string after Clear must still emit "\n\n" before the second entry.
        logger.Log("");
        Assert.Equal(string.Join("\n\n", logger.Lines), logger.Get());
        logger.Log("second-after-empty");
        Assert.Equal("\n\nsecond-after-empty", logger.Get());
        Assert.Equal(string.Join("\n\n", logger.Lines), logger.Get());

        logger.Clear();

        // Starting with null after Clear must still emit "\n\n" before the second entry.
        logger.Log(null);
        Assert.Equal(string.Join("\n\n", logger.Lines), logger.Get());
        logger.Log("second-after-null");
        Assert.Equal("\n\nsecond-after-null", logger.Get());
        Assert.Equal(string.Join("\n\n", logger.Lines), logger.Get());
    }

    [Fact]
    public void Logger_OutputAndIncrementalEvents_PreserveCompatibility()
    {
        var logger = new Logger();
        var outputEvents = new List<(string Text, bool Important)>();
        var incrementalEvents = new List<(string Entry, bool Important)>();
        int clearCount = 0;

        Logger.OutputHandler outputHandler = (text, important) => outputEvents.Add((text, important));
        logger.Subscribe(outputHandler);
        logger.EntryLogged += (entry, important) => incrementalEvents.Add((entry, important));
        logger.Cleared += () => clearCount++;

        logger.Log("alpha", important: false);
        logger.Log("beta", important: true);
        logger.Clear();

        Assert.Equal(3, outputEvents.Count);
        Assert.Equal(("alpha", false), outputEvents[0]);
        Assert.Equal(("alpha\n\nbeta", true), outputEvents[1]);
        Assert.Equal((string.Empty, false), outputEvents[2]);

        Assert.Equal(2, incrementalEvents.Count);
        Assert.Equal(("alpha", false), incrementalEvents[0]);
        Assert.Equal(("beta", true), incrementalEvents[1]);
        Assert.Equal(1, clearCount);

        logger.Unsubscribe(outputHandler);
        logger.Log("gamma");
        Assert.Equal(3, outputEvents.Count);
        Assert.Equal(3, incrementalEvents.Count);
    }

    [Fact]
    public async Task Logger_ConcurrentLogClearAndGet_RemainsThreadSafeAndConsistent()
    {
        var logger = new Logger();
        var testCt = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(testCt);
        var exceptions = new List<Exception>();
        var exceptionLock = new object();

        void Record(Exception ex)
        {
            lock (exceptionLock)
                exceptions.Add(ex);
        }

        Task[] writers = new Task[4];
        for (int w = 0; w < writers.Length; w++)
        {
            int workerId = w;
            writers[w] = Task.Run(() =>
            {
                try
                {
                    for (int i = 0; i < 400; i++)
                    {
                        logger.Log($"w{workerId}-m{i}");
                        if (i % 75 == 0)
                            logger.Clear();
                    }
                }
                catch (Exception ex)
                {
                    Record(ex);
                }
            }, testCt);
        }

        Task reader = Task.Run(() =>
        {
            try
            {
                int syncedCount = 0;
                long syncedGen = 0;
                while (!cts.IsCancellationRequested)
                {
                    _ = logger.Get();
                    _ = logger.GetDelta(syncedCount, syncedGen, out syncedCount, out syncedGen, out _);
                }
            }
            catch (Exception ex)
            {
                Record(ex);
            }
        }, testCt);

        await Task.WhenAll(writers);
        cts.Cancel();
        await reader;

        Assert.Empty(exceptions);
        Assert.Equal(string.Join("\n\n", logger.Lines), logger.Get());
    }

    [Fact]
    public void LoggerViewSyncCoordinator_HiddenWindow_PerformsZeroUiFlushesAndSyncsOnOpen()
    {
        var logger = new Logger();
        var coordinator = new LoggerViewSyncCoordinator();
        var viewText = new StringBuilder();
        int scheduledFlushes = 0;
        int replaceCalls = 0;
        int appendCalls = 0;

        logger.EntryLogged += (_, important) =>
        {
            if (coordinator.NotifyEntryLogged(important))
                scheduledFlushes++;
        };
        logger.Cleared += () =>
        {
            if (coordinator.NotifyCleared())
                scheduledFlushes++;
        };

        for (int i = 0; i < 500; i++)
            logger.Log($"hidden-entry-{i}");

        Assert.Equal(0, scheduledFlushes);
        Assert.Equal(0, replaceCalls);
        Assert.Equal(0, appendCalls);
        Assert.Equal(0, coordinator.SyncedLineCount);

        // Open window and flush unsynced entries.
        coordinator.SetVisible(true);
        bool updated = coordinator.Flush(
            logger,
            replaceText: text =>
            {
                replaceCalls++;
                viewText.Clear();
                viewText.Append(text);
            },
            appendText: delta =>
            {
                appendCalls++;
                viewText.Append(delta);
            });

        Assert.True(updated);
        Assert.Equal(0, replaceCalls);
        Assert.Equal(1, appendCalls);
        Assert.Equal(500, coordinator.SyncedLineCount);
        Assert.Equal(logger.Get(), viewText.ToString());

        // Hide window again and log more entries -> zero UI flushes while hidden.
        coordinator.SetVisible(false);
        for (int i = 500; i < 600; i++)
            logger.Log($"hidden-again-{i}");

        Assert.Equal(0, scheduledFlushes);
        Assert.Equal(500, coordinator.SyncedLineCount);

        // Reopen window -> only unsynced delta is appended incrementally.
        coordinator.SetVisible(true);
        coordinator.Flush(
            logger,
            replaceText: text =>
            {
                replaceCalls++;
                viewText.Clear();
                viewText.Append(text);
            },
            appendText: delta =>
            {
                appendCalls++;
                viewText.Append(delta);
            });

        Assert.Equal(0, replaceCalls);
        Assert.Equal(2, appendCalls);
        Assert.Equal(600, coordinator.SyncedLineCount);
        Assert.Equal(logger.Get(), viewText.ToString());
    }

    [Fact]
    public void LoggerViewSyncCoordinator_VisibleWindow_CoalescesFlushesAndAppendsIncrementally()
    {
        var logger = new Logger();
        var coordinator = new LoggerViewSyncCoordinator();
        coordinator.SetVisible(true);

        var viewText = new StringBuilder();
        int scheduledFlushes = 0;
        int replaceCalls = 0;
        int appendCalls = 0;
        string lastAppended = null;

        logger.EntryLogged += (_, important) =>
        {
            if (coordinator.NotifyEntryLogged(important))
                scheduledFlushes++;
        };

        // Burst of 5 entries before UI thread pumps -> coalesced into a single scheduled flush.
        for (int i = 0; i < 5; i++)
            logger.Log($"burst-{i}");

        Assert.Equal(1, scheduledFlushes);

        coordinator.Flush(
            logger,
            replaceText: text =>
            {
                replaceCalls++;
                viewText.Clear();
                viewText.Append(text);
            },
            appendText: delta =>
            {
                appendCalls++;
                lastAppended = delta;
                viewText.Append(delta);
            });

        Assert.Equal(0, replaceCalls);
        Assert.Equal(1, appendCalls);
        Assert.Equal(logger.Get(), viewText.ToString());

        // Single subsequent entry appends only "\n\n" + entry.
        logger.Log("single-next");
        Assert.Equal(2, scheduledFlushes);

        coordinator.Flush(
            logger,
            replaceText: text =>
            {
                replaceCalls++;
                viewText.Clear();
                viewText.Append(text);
            },
            appendText: delta =>
            {
                appendCalls++;
                lastAppended = delta;
                viewText.Append(delta);
            });

        Assert.Equal(0, replaceCalls);
        Assert.Equal(2, appendCalls);
        Assert.Equal("\n\nsingle-next", lastAppended);
        Assert.Equal(logger.Get(), viewText.ToString());
    }

    [Fact]
    public void LoggerViewSyncCoordinator_ImportantWhileHidden_SyncsTextAndShowsWindow()
    {
        var logger = new Logger();
        var coordinator = new LoggerViewSyncCoordinator();
        var viewText = new StringBuilder();
        int scheduledFlushes = 0;
        int showCalls = 0;

        logger.EntryLogged += (_, important) =>
        {
            if (coordinator.NotifyEntryLogged(important))
                scheduledFlushes++;
        };

        logger.Log("info-1");
        logger.Log("info-2");
        Assert.Equal(0, scheduledFlushes);

        logger.Log("critical-error", important: true);
        Assert.Equal(1, scheduledFlushes);

        coordinator.Flush(
            logger,
            replaceText: text =>
            {
                viewText.Clear();
                viewText.Append(text);
            },
            appendText: delta => viewText.Append(delta),
            showWindow: () =>
            {
                showCalls++;
                coordinator.SetVisible(true);
            });

        Assert.Equal(1, showCalls);
        Assert.True(coordinator.IsVisible);
        Assert.Equal(logger.Get(), viewText.ToString());
    }

    [Fact]
    public void LoggerViewSyncCoordinator_ClearAndEmptyNullEntries_MaintainExactParity()
    {
        var logger = new Logger();
        var coordinator = new LoggerViewSyncCoordinator();
        var viewText = new StringBuilder();
        int scheduledFlushes = 0;
        int replaceCalls = 0;

        logger.EntryLogged += (_, important) =>
        {
            if (coordinator.NotifyEntryLogged(important))
                scheduledFlushes++;
        };
        logger.Cleared += () =>
        {
            if (coordinator.NotifyCleared())
                scheduledFlushes++;
        };

        void Flush()
        {
            coordinator.Flush(
                logger,
                replaceText: text =>
                {
                    replaceCalls++;
                    viewText.Clear();
                    viewText.Append(text);
                },
                appendText: delta => viewText.Append(delta));
        }

        coordinator.SetVisible(true);
        logger.Log("");
        Flush();
        Assert.Equal(logger.Get(), viewText.ToString());

        logger.Log(null);
        Flush();
        Assert.Equal(logger.Get(), viewText.ToString());

        logger.Log("after-empty-and-null");
        Flush();
        Assert.Equal("\n\n\n\nafter-empty-and-null", viewText.ToString());
        Assert.Equal(logger.Get(), viewText.ToString());

        // Clear while visible schedules flush and replaces text with "".
        int flushesBeforeClear = scheduledFlushes;
        logger.Clear();
        Assert.Equal(flushesBeforeClear + 1, scheduledFlushes);
        Flush();
        Assert.Equal(1, replaceCalls);
        Assert.Equal(string.Empty, viewText.ToString());

        // Hide, log, clear, log again -> zero flushes while hidden, full replace on reopen.
        coordinator.SetVisible(false);
        int flushesWhileHiddenStart = scheduledFlushes;
        logger.Log("stale");
        logger.Clear();
        logger.Log("fresh-after-hidden-clear");
        Assert.Equal(flushesWhileHiddenStart, scheduledFlushes);

        coordinator.SetVisible(true);
        Flush();
        Assert.Equal(2, replaceCalls);
        Assert.Equal("fresh-after-hidden-clear", viewText.ToString());
        Assert.Equal(logger.Get(), viewText.ToString());
    }

    [Fact]
    public void LoggerViewSyncCoordinator_CancelScheduledFlush_AllowsFutureFlushes()
    {
        var coordinator = new LoggerViewSyncCoordinator();
        coordinator.SetVisible(true);

        Assert.True(coordinator.NotifyEntryLogged(false));
        Assert.False(coordinator.NotifyEntryLogged(false));

        coordinator.CancelScheduledFlush();
        Assert.True(coordinator.NotifyEntryLogged(false));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void Logger_HiddenWindowScaling_AllocatesLinearlyWithZeroGen2CollectionsAndZeroUiFlushes()
    {
        string payload = new string('x', 100);

        (long AllocatedBytes, int Gen2Collections, int ScheduledFlushes) RunWorkload(int count)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var logger = new Logger();
            var coordinator = new LoggerViewSyncCoordinator();
            int scheduledFlushes = 0;

            logger.EntryLogged += (_, important) =>
            {
                if (coordinator.NotifyEntryLogged(important))
                    scheduledFlushes++;
            };
            logger.Cleared += () =>
            {
                if (coordinator.NotifyCleared())
                    scheduledFlushes++;
            };

            int gen2Before = GC.CollectionCount(2);
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();

            for (int i = 0; i < count; i++)
                logger.Log(payload);

            long allocAfter = GC.GetAllocatedBytesForCurrentThread();
            int gen2After = GC.CollectionCount(2);

            Assert.Equal(count, logger.Lines.Count);
            Assert.Equal(count * payload.Length + (count - 1) * 2, logger.Get().Length);

            return (allocAfter - allocBefore, gen2After - gen2Before, scheduledFlushes);
        }

        // Warmup JIT and caches.
        RunWorkload(100);

        var run1000 = RunWorkload(1000);
        var run3000 = RunWorkload(3000);

        Assert.Equal(0, run1000.ScheduledFlushes);
        Assert.Equal(0, run3000.ScheduledFlushes);

        // Quadratic baseline triggered 26 Gen2 GCs at L=1000 and 200+ Gen2 GCs at L=3000.
        Assert.Equal(0, run1000.Gen2Collections);
        Assert.Equal(0, run3000.Gen2Collections);

        // Quadratic baseline allocated ~97 MiB at L=1000 and ~876 MiB at L=3000;
        // incremental O(L) buffering stays well under a few MiB and scales linearly (< 5x for 3x entries).
        Assert.True(run1000.AllocatedBytes < 2 * 1024 * 1024, $"Expected < 2 MiB for L=1000, got {run1000.AllocatedBytes} bytes.");
        Assert.True(run3000.AllocatedBytes < 4 * 1024 * 1024, $"Expected < 4 MiB for L=3000, got {run3000.AllocatedBytes} bytes.");
        Assert.True(
            run3000.AllocatedBytes <= run1000.AllocatedBytes * 5,
            $"Expected linear O(L) allocation scaling, but L=3000 ({run3000.AllocatedBytes} B) exceeded 5x of L=1000 ({run1000.AllocatedBytes} B).");
    }
}
