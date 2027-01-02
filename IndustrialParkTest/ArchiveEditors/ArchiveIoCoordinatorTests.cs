using IndustrialPark.ArchiveEditors;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class ArchiveIoCoordinatorTests
{
    [Fact]
    public async Task RunAsync_TogglesUiInteractivityAndClosesProgressSessionOnSuccess()
    {
        var uiStates = new List<bool>();
        FakeProgressSession session = null;

        using var coordinator = new ArchiveIoCoordinator(
            setUiInteractive: enabled => uiStates.Add(enabled),
            createProgressSession: (title, cancellable) =>
            {
                session = new FakeProgressSession(title, cancellable);
                return session;
            });

        ArchiveIoOutcome<int> outcome = await coordinator.RunAsync(
            "Save Archive",
            async (progress, ct) =>
            {
                await Task.Yield();
                progress.Report(OperationProgress.Create(1, 1, "Saved"));
                return 123;
            },
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate("Saving..."),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Executed);
        Assert.True(outcome.Succeeded);
        Assert.False(outcome.Canceled);
        Assert.Null(outcome.Error);
        Assert.Equal(123, outcome.Result);
        Assert.False(coordinator.IsRunning);
        Assert.Equal([false, true], uiStates);
        Assert.NotNull(session);
        Assert.Equal("Save Archive", session.Title);
        Assert.False(session.Cancellable);
        Assert.True(session.Closed);
        Assert.True(session.Disposed);
        Assert.Contains(session.Reports, r => r.IsIndeterminate && r.Status == "Saving...");
        Assert.Contains(session.Reports, r => !r.IsIndeterminate && r.Completed == 1 && r.Total == 1);
    }

    [Fact]
    public async Task RunAsync_RestoresUiInteractivityAndClosesProgressSessionOnFault()
    {
        var uiStates = new List<bool>();
        FakeProgressSession session = null;

        using var coordinator = new ArchiveIoCoordinator(
            setUiInteractive: enabled => uiStates.Add(enabled),
            createProgressSession: (title, cancellable) =>
            {
                session = new FakeProgressSession(title, cancellable);
                return session;
            });

        ArchiveIoOutcome<bool> outcome = await coordinator.RunAsync(
            "Import HIP",
            (_, _) => Task.FromException(new InvalidOperationException("corrupt hip")),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Executed);
        Assert.False(outcome.Succeeded);
        Assert.False(outcome.Canceled);
        Assert.IsType<InvalidOperationException>(outcome.Error);
        Assert.Equal("corrupt hip", outcome.Error.Message);
        Assert.False(coordinator.IsRunning);
        Assert.Equal([false, true], uiStates);
        Assert.NotNull(session);
        Assert.True(session.Closed);
        Assert.True(session.Disposed);

        // Verify coordinator can be reused after fault
        ArchiveIoOutcome<int> recovered = await coordinator.RunAsync(
            "Retry",
            (_, _) => Task.FromResult(7),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(recovered.Succeeded);
        Assert.Equal(7, recovered.Result);
    }

    [Fact]
    public async Task RunAsync_RestoresUiInteractivityOnProgressSessionCancelRequested()
    {
        var uiStates = new List<bool>();
        FakeProgressSession session = null;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var coordinator = new ArchiveIoCoordinator(
            setUiInteractive: enabled => uiStates.Add(enabled),
            createProgressSession: (title, cancellable) =>
            {
                session = new FakeProgressSession(title, cancellable);
                return session;
            });

        Task<ArchiveIoOutcome<bool>> task = coordinator.RunAsync(
            "Export All Raw",
            async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            },
            cancellable: true,
            cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;
        Assert.True(coordinator.IsRunning);
        Assert.NotNull(session);

        session.TriggerCancel();
        ArchiveIoOutcome<bool> outcome = await task;

        Assert.True(outcome.Executed);
        Assert.True(outcome.Canceled);
        Assert.False(outcome.Succeeded);
        Assert.Null(outcome.Error);
        Assert.False(coordinator.IsRunning);
        Assert.Equal([false, true], uiStates);
        Assert.True(session.Closed);
        Assert.True(session.Disposed);
    }

    [Fact]
    public async Task RunAsync_CancelRequested_KeepsProgressSessionOpenUntilFinallyClosesIt()
    {
        var uiStates = new List<bool>();
        FakeProgressSession session = null;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var coordinator = new ArchiveIoCoordinator(
            setUiInteractive: enabled => uiStates.Add(enabled),
            createProgressSession: (title, cancellable) =>
            {
                session = new FakeProgressSession(title, cancellable);
                return session;
            });

        Task<ArchiveIoOutcome<bool>> task = coordinator.RunAsync(
            "Opening Archive",
            async (_, ct) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    cancelObserved.TrySetResult();
                    await releaseCleanup.Task.WaitAsync(TestContext.Current.CancellationToken);
                    throw;
                }
            },
            cancellable: true,
            cancellationToken: TestContext.Current.CancellationToken);

        await started.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(session);

        session.TriggerCancel();
        await cancelObserved.Task.WaitAsync(TestContext.Current.CancellationToken);

        // Session must remain open while the operation finishes unwinding after cancellation.
        Assert.False(session.Closed);
        Assert.False(session.Disposed);
        Assert.True(coordinator.IsRunning);
        Assert.Equal([false], uiStates);

        releaseCleanup.TrySetResult();
        ArchiveIoOutcome<bool> outcome = await task;

        Assert.True(outcome.Executed);
        Assert.True(outcome.Canceled);
        Assert.False(outcome.Succeeded);
        Assert.Null(outcome.Error);
        Assert.False(coordinator.IsRunning);
        Assert.Equal([false, true], uiStates);
        Assert.True(session.Closed);
        Assert.True(session.Disposed);
    }

    [Fact]
    public async Task RunAsync_EnforcesSingleFlightExecution()
    {
        var uiStates = new List<bool>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var coordinator = new ArchiveIoCoordinator(
            setUiInteractive: enabled => uiStates.Add(enabled));

        Task<ArchiveIoOutcome<int>> first = coordinator.RunAsync(
            "First",
            async (_, ct) =>
            {
                started.TrySetResult();
                await release.Task.WaitAsync(ct);
                return 1;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;

        ArchiveIoOutcome<int> second = await coordinator.RunAsync(
            "Second",
            (_, _) => Task.FromResult(2),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(second.Executed);
        Assert.False(second.Succeeded);
        Assert.False(second.Canceled);
        Assert.Null(second.Error);

        release.TrySetResult();
        ArchiveIoOutcome<int> firstOutcome = await first;

        Assert.True(firstOutcome.Succeeded);
        Assert.Equal(1, firstOutcome.Result);
        Assert.Equal([false, true], uiStates);
    }

    [Fact]
    public async Task RunAsync_ThrottlesProgressAndFlushesPendingReport()
    {
        TimeSpan now = TimeSpan.Zero;
        FakeProgressSession session = null;

        using var coordinator = new ArchiveIoCoordinator(
            createProgressSession: (title, cancellable) =>
            {
                session = new FakeProgressSession(title, cancellable);
                return session;
            },
            progressThrottleInterval: TimeSpan.FromMilliseconds(100),
            clock: () => now);

        await coordinator.RunAsync(
            "Throttled Work",
            (progress, _) =>
            {
                progress.Report(OperationProgress.Create(1, 10, "step 1"));
                now = TimeSpan.FromMilliseconds(20);
                progress.Report(OperationProgress.Create(2, 10, "step 2"));
                now = TimeSpan.FromMilliseconds(120);
                progress.Report(OperationProgress.Create(3, 10, "step 3"));
                now = TimeSpan.FromMilliseconds(140);
                progress.Report(OperationProgress.Create(4, 10, "step 4"));
                return Task.CompletedTask;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(session);
        Assert.Equal(3, session.Reports.Count);
        Assert.Equal(1, session.Reports[0].Completed);
        Assert.Equal(3, session.Reports[1].Completed);
        Assert.Equal(4, session.Reports[2].Completed);
    }

    [Fact]
    public void CreateProgressBarAdapter_ForwardsSetProgressBarAndPerformStep()
    {
        var reports = new List<OperationProgress>();
        var sink = new SynchronousProgress<OperationProgress>(reports.Add);
        var adapter = ArchiveIoCoordinator.CreateProgressBarAdapter(
            sink,
            cancellationToken: TestContext.Current.CancellationToken,
            statusPrefix: "hb01.hip");

        adapter.SetProgressBar(0, 3, 1);
        adapter.PerformStep("asset_1");
        adapter.PerformStep();
        adapter.PerformStep("asset_3");

        Assert.Equal(4, reports.Count);
        Assert.Equal(0, reports[0].Completed);
        Assert.Equal(3, reports[0].Total);
        Assert.Equal("hb01.hip", reports[0].Status);

        Assert.Equal(1, reports[1].Completed);
        Assert.Equal("hb01.hip asset_1", reports[1].Status);

        Assert.Equal(2, reports[2].Completed);
        Assert.Equal("hb01.hip", reports[2].Status);

        Assert.Equal(3, reports[3].Completed);
        Assert.Equal("hb01.hip asset_3", reports[3].Status);
    }

    [Fact]
    public async Task RunBatchAsync_OpensMultipleArchivesIsolatesErrorsAndRunsCompletionOnce()
    {
        var uiStates = new List<bool>();
        int batchCompletedCount = 0;
        var openedOrder = new List<string>();

        using var coordinator = new ArchiveIoCoordinator(
            setUiInteractive: enabled => uiStates.Add(enabled));

        string[] archives = ["hb01.hip", "corrupt.hop", "boot.hip"];

        var outcome = await coordinator.RunBatchAsync(
            "Opening Level",
            archives,
            async (path, index, total, progress, ct) =>
            {
                await Task.Yield();
                progress.Report(OperationProgress.Create(index, total, path));
                openedOrder.Add(path);
                if (path == "corrupt.hop")
                    throw new InvalidOperationException("bad hop");
                return path.ToUpperInvariant();
            },
            onBatchCompleted: () => batchCompletedCount++,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Executed);
        Assert.True(outcome.Succeeded);
        Assert.Equal(1, batchCompletedCount);
        Assert.Equal([false, true], uiStates);
        Assert.Equal(archives, openedOrder);

        Assert.Equal(3, outcome.Result.Count);
        Assert.True(outcome.Result[0].Succeeded);
        Assert.Equal("HB01.HIP", outcome.Result[0].Result);

        Assert.False(outcome.Result[1].Succeeded);
        Assert.IsType<InvalidOperationException>(outcome.Result[1].Error);

        Assert.True(outcome.Result[2].Succeeded);
        Assert.Equal("BOOT.HIP", outcome.Result[2].Result);
    }

    [Fact]
    public async Task RunBatchAsync_HonorsCancellationAndRestoresUiAndRunsCompletionOnce()
    {
        var uiStates = new List<bool>();
        int batchCompletedCount = 0;
        var secondItemStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var coordinator = new ArchiveIoCoordinator(
            setUiInteractive: enabled => uiStates.Add(enabled));

        string[] archives = ["a.hip", "b.hop", "c.hip"];

        Task<ArchiveIoOutcome<IReadOnlyList<ArchiveBatchItemResult<string, string>>>> task = coordinator.RunBatchAsync(
            "Opening Level",
            archives,
            async (path, _, _, _, ct) =>
            {
                if (path == "b.hop")
                {
                    secondItemStarted.TrySetResult();
                    await Task.Delay(TimeSpan.FromSeconds(30), ct);
                }
                return path;
            },
            onBatchCompleted: () => batchCompletedCount++,
            cancellationToken: TestContext.Current.CancellationToken);

        await secondItemStarted.Task;
        coordinator.Cancel();

        var outcome = await task;

        Assert.True(outcome.Executed);
        Assert.True(outcome.Canceled);
        Assert.Equal(1, batchCompletedCount);
        Assert.Equal([false, true], uiStates);
        Assert.False(coordinator.IsRunning);
    }

    [Fact]
    public async Task RunAsyncAndRunBatchAsync_WhenPreDisposed_ReturnUnexecutedWithoutInvokingCallbacks()
    {
        var uiStates = new List<bool>();
        bool sessionCreated = false;
        bool workCalled = false;
        int batchCompletedCount = 0;

        var coordinator = new ArchiveIoCoordinator(
            setUiInteractive: enabled => uiStates.Add(enabled),
            createProgressSession: (title, cancellable) =>
            {
                sessionCreated = true;
                return new FakeProgressSession(title, cancellable);
            });
        coordinator.Dispose();

        ArchiveIoOutcome<int> outcome = await coordinator.RunAsync(
            "After Dispose",
            (_, _) =>
            {
                workCalled = true;
                return Task.FromResult(1);
            },
            cancellationToken: TestContext.Current.CancellationToken);

        var batchOutcome = await coordinator.RunBatchAsync(
            "Batch After Dispose",
            ["a.hip"],
            (item, _, _, _, _) =>
            {
                workCalled = true;
                return Task.FromResult(item);
            },
            onBatchCompleted: () => batchCompletedCount++,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(outcome.Executed);
        Assert.False(outcome.Canceled);
        Assert.Equal(0, outcome.Result);
        Assert.Null(outcome.Error);

        Assert.False(batchOutcome.Executed);
        Assert.False(batchOutcome.Canceled);
        Assert.Null(batchOutcome.Result);
        Assert.Null(batchOutcome.Error);

        Assert.False(workCalled);
        Assert.Equal(0, batchCompletedCount);
        Assert.False(sessionCreated);
        Assert.Empty(uiStates);
        Assert.False(coordinator.IsRunning);
    }

    [Fact]
    public async Task RunAsync_DisposedDuringEntryRace_ReturnsUnexecutedAndCleansUpSession()
    {
        var uiStates = new List<bool>();
        FakeProgressSession createdSession = null;
        ArchiveIoCoordinator coordinator = null;
        bool workCalled = false;

        coordinator = new ArchiveIoCoordinator(
            setUiInteractive: enabled => uiStates.Add(enabled),
            createProgressSession: (title, cancellable) =>
            {
                createdSession = new FakeProgressSession(title, cancellable);
                coordinator.Dispose();
                return createdSession;
            });

        ArchiveIoOutcome<int> outcome = await coordinator.RunAsync(
            "Racing Dispose",
            (_, _) =>
            {
                workCalled = true;
                return Task.FromResult(1);
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(outcome.Executed);
        Assert.False(outcome.Canceled);
        Assert.Null(outcome.Error);
        Assert.False(workCalled);
        Assert.Equal([false], uiStates);
        Assert.NotNull(createdSession);
        Assert.True(createdSession.Closed);
        Assert.True(createdSession.Disposed);
        Assert.False(coordinator.IsRunning);
    }

    [Fact]
    public async Task RunAsync_SharedRunnerDisposedDuringEntryRace_ReturnsUnexecutedAndRestoresUi()
    {
        var uiStates = new List<bool>();
        using var sharedRunner = new AsyncOperationRunner();
        FakeProgressSession createdSession = null;
        bool workCalled = false;

        using var coordinator = new ArchiveIoCoordinator(
            setUiInteractive: enabled => uiStates.Add(enabled),
            createProgressSession: (title, cancellable) =>
            {
                createdSession = new FakeProgressSession(title, cancellable);
                sharedRunner.Dispose();
                return createdSession;
            },
            sharedRunner: sharedRunner);

        ArchiveIoOutcome<int> outcome = await coordinator.RunAsync(
            "Racing Shared Runner Dispose",
            (_, _) =>
            {
                workCalled = true;
                return Task.FromResult(1);
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(outcome.Executed);
        Assert.False(outcome.Canceled);
        Assert.Null(outcome.Error);
        Assert.False(workCalled);
        Assert.Equal([false, true], uiStates);
        Assert.NotNull(createdSession);
        Assert.True(createdSession.Closed);
        Assert.True(createdSession.Disposed);
        Assert.False(coordinator.IsRunning);
    }

    private sealed class FakeProgressSession(string title, bool cancellable) : IArchiveIoProgressSession
    {
        public string Title { get; } = title;
        public bool Cancellable { get; } = cancellable;
        public bool Closed { get; private set; }
        public bool Disposed { get; private set; }
        public List<OperationProgress> Reports { get; } = [];

        public IProgress<OperationProgress> Progress => new SynchronousProgress<OperationProgress>(Report);

        public event EventHandler CancelRequested;

        public void Report(OperationProgress progress)
        {
            if (progress != null)
                Reports.Add(progress);
        }

        public void TriggerCancel() => CancelRequested?.Invoke(this, EventArgs.Empty);

        public void Close() => Closed = true;

        public void Dispose() => Disposed = true;
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
