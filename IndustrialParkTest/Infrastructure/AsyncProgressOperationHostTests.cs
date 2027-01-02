using IndustrialPark.ArchiveEditors;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.Infrastructure;

public class AsyncProgressOperationHostTests
{
    private sealed class FakeProgressBar : IAsyncProgressBar
    {
        private readonly List<OperationProgress> reported = [];

        public string Title { get; }
        public bool Cancellable { get; }
        public bool Shown { get; private set; }
        public bool Closed { get; private set; }
        public bool Disposed { get; private set; }
        public IReadOnlyList<OperationProgress> Reported => reported;

        public event EventHandler CancelRequested;

        public FakeProgressBar(string title, bool cancellable)
        {
            Title = title;
            Cancellable = cancellable;
        }

        public void TriggerCancel() => CancelRequested?.Invoke(this, EventArgs.Empty);

        public IProgress<OperationProgress> CreateProgress() => new InlineProgress(reported);

        public void SetProgressBar(int min, int max, int step) { }

        public void PerformStep(string label = "") { }

        public void ReportProgress(OperationProgress progress)
        {
            if (progress != null)
                reported.Add(progress);
        }

        public void Show() => Shown = true;

        public void Close() => Closed = true;

        public void Dispose() => Disposed = true;

        private sealed class InlineProgress(List<OperationProgress> target) : IProgress<OperationProgress>
        {
            public void Report(OperationProgress value)
            {
                if (value != null)
                    target.Add(value);
            }
        }
    }

    [Fact]
    public async Task RunGuardedAsync_TogglesEnabledAndRestoresOnException()
    {
        var enabledTransitions = new List<bool>();
        using var host = new AsyncProgressOperationHost(setUiEnabled: enabled => enabledTransitions.Add(enabled));

        AsyncOperationOutcome<int> success = await host.RunGuardedAsync(() => Task.FromResult(42));
        Assert.True(success.Succeeded);
        Assert.Equal(42, success.Result);
        Assert.Equal([false, true], enabledTransitions);

        enabledTransitions.Clear();
        AsyncOperationOutcome<bool> failure = await host.RunGuardedAsync(() => Task.FromException(new InvalidOperationException("boom")));
        Assert.True(failure.Executed);
        Assert.False(failure.Succeeded);
        Assert.IsType<InvalidOperationException>(failure.Error);
        Assert.Equal([false, true], enabledTransitions);
        Assert.False(host.IsRunning);
    }

    [Fact]
    public async Task RunWithProgressAsync_WiresProgressLifecycleAndCleansUpOnError()
    {
        var enabledTransitions = new List<bool>();
        FakeProgressBar createdBar = null;

        using var host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            createProgressBar: (title, cancellable) =>
            {
                createdBar = new FakeProgressBar(title, cancellable);
                return createdBar;
            });

        AsyncOperationOutcome<string> outcome = await host.RunWithProgressAsync(
            "Verify Archive",
            (progress, _) =>
            {
                progress.Report(OperationProgress.Create(1, 2, "Halfway"));
                return Task.FromResult("ok");
            },
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Starting..."),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded);
        Assert.Equal("ok", outcome.Result);
        Assert.NotNull(createdBar);
        Assert.Equal("Verify Archive", createdBar.Title);
        Assert.True(createdBar.Cancellable);
        Assert.True(createdBar.Shown);
        Assert.True(createdBar.Closed);
        Assert.True(createdBar.Disposed);
        Assert.Contains(createdBar.Reported, p => p.Status == "Starting...");
        Assert.Equal([false, true], enabledTransitions);

        enabledTransitions.Clear();
        AsyncOperationOutcome<bool> failed = await host.RunWithProgressAsync(
            "Failing Op",
            (_, _) => throw new NotSupportedException("unsupported"),
            cancellable: false,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(failed.Executed);
        Assert.False(failed.Succeeded);
        Assert.IsType<NotSupportedException>(failed.Error);
        Assert.True(createdBar.Closed);
        Assert.True(createdBar.Disposed);
        Assert.Equal([false, true], enabledTransitions);
    }

    [Fact]
    public async Task RunWithProgressAsync_BlocksReentrancyAndPropagatesProgressBarCancel()
    {
        var enabledTransitions = new List<bool>();
        FakeProgressBar createdBar = null;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            createProgressBar: (title, cancellable) =>
            {
                createdBar = new FakeProgressBar(title, cancellable);
                return createdBar;
            });

        Task<AsyncOperationOutcome<bool>> firstRun = host.RunWithProgressAsync(
            "Long Task",
            async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            },
            cancellable: true,
            cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;
        Assert.True(host.IsRunning);

        AsyncOperationOutcome<bool> overlapping = await host.RunWithProgressAsync(
            "Overlapping",
            (_, _) => Task.CompletedTask,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(overlapping.Executed);

        createdBar.TriggerCancel();
        AsyncOperationOutcome<bool> result = await firstRun;

        Assert.True(result.Executed);
        Assert.True(result.Canceled);
        Assert.Null(result.Error);
        Assert.False(host.IsRunning);
        Assert.Equal([false, true], enabledTransitions);
        Assert.True(createdBar.Closed);
        Assert.True(createdBar.Disposed);
    }

    [Fact]
    public async Task ExternalBusyPredicate_PreventsExecution()
    {
        bool busy = true;
        using var host = new AsyncProgressOperationHost(isExternalBusy: () => busy);

        Assert.True(host.IsRunning);
        AsyncOperationOutcome<bool> blocked = await host.RunGuardedAsync(() => Task.CompletedTask);
        Assert.False(blocked.Executed);

        busy = false;
        Assert.False(host.IsRunning);
        AsyncOperationOutcome<bool> allowed = await host.RunGuardedAsync(() => Task.CompletedTask);
        Assert.True(allowed.Succeeded);
    }

    [Fact]
    public async Task RunGuardedAndRunWithProgress_WhenPreDisposed_ReturnUnexecutedWithoutInvokingCallbacks()
    {
        var enabledTransitions = new List<bool>();
        bool progressBarCreated = false;
        bool guardedWorkCalled = false;
        bool progressWorkCalled = false;

        var host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            createProgressBar: (title, cancellable) =>
            {
                progressBarCreated = true;
                return new FakeProgressBar(title, cancellable);
            });
        host.Dispose();

        AsyncOperationOutcome<int> guarded = await host.RunGuardedAsync(() =>
        {
            guardedWorkCalled = true;
            return Task.FromResult(7);
        });
        AsyncOperationOutcome<string> withProgress = await host.RunWithProgressAsync(
            "Disposed Op",
            (_, _) =>
            {
                progressWorkCalled = true;
                return Task.FromResult("nope");
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(guarded.Executed);
        Assert.False(guarded.Canceled);
        Assert.Equal(0, guarded.Result);
        Assert.Null(guarded.Error);
        Assert.False(guardedWorkCalled);

        Assert.False(withProgress.Executed);
        Assert.False(withProgress.Canceled);
        Assert.Null(withProgress.Result);
        Assert.Null(withProgress.Error);
        Assert.False(progressWorkCalled);

        Assert.Empty(enabledTransitions);
        Assert.False(progressBarCreated);
        Assert.False(host.IsRunning);
    }

    [Fact]
    public async Task RunWithProgressAsync_DisposedDuringEntryRace_ReturnsUnexecutedAndSkipsReEnable()
    {
        var enabledTransitions = new List<bool>();
        FakeProgressBar createdBar = null;
        AsyncProgressOperationHost host = null;
        bool workCalled = false;

        host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            createProgressBar: (title, cancellable) =>
            {
                createdBar = new FakeProgressBar(title, cancellable);
                host.Dispose();
                return createdBar;
            });

        AsyncOperationOutcome<int> outcome = await host.RunWithProgressAsync(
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
        Assert.Equal([false], enabledTransitions);
        Assert.NotNull(createdBar);
        Assert.True(createdBar.Closed);
        Assert.True(createdBar.Disposed);
        Assert.False(host.IsRunning);
    }

    [Fact]
    public async Task RunWithProgressAsync_DisposedMidRun_CallbackProgressHostSkipsReEnable()
    {
        var enabledTransitions = new List<bool>();
        AsyncProgressOperationHost host = null;

        host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            createProgressBar: (title, cancellable) => new FakeProgressBar(title, cancellable));

        AsyncOperationOutcome<string> outcome = await host.RunWithProgressAsync(
            "Dispose Mid-Run",
            (_, _) =>
            {
                host.Dispose();
                return Task.FromResult("done");
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Executed);
        Assert.Null(outcome.Error);
        Assert.Equal([false], enabledTransitions);
        Assert.False(host.IsRunning);
    }

    [Fact]
    public async Task RunGuardedAsync_DisposedMidRun_SkipsReEnable()
    {
        var enabledTransitions = new List<bool>();
        AsyncProgressOperationHost host = null;

        host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => enabledTransitions.Add(enabled));

        AsyncOperationOutcome<int> outcome = await host.RunGuardedAsync(() =>
        {
            host.Dispose();
            return Task.FromResult(99);
        });

        Assert.True(outcome.Executed);
        Assert.Equal(99, outcome.Result);
        Assert.Null(outcome.Error);
        Assert.Equal([false], enabledTransitions);
        Assert.False(host.IsRunning);
    }

    [Fact]
    public async Task RunGuardedAsync_AndRunWithProgressAsync_MutuallyExcludeEachOtherOnSingleHost()
    {
        var enabledTransitions = new List<bool>();
        int progressBarCreations = 0;

        using var host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            createProgressBar: (title, cancellable) =>
            {
                progressBarCreations++;
                return new FakeProgressBar(title, cancellable);
            });

        // Guarded active -> progress rejected without creating progress bar or toggling UI.
        var guardedStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var guardedRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<AsyncOperationOutcome<bool>> guardedTask = host.RunGuardedAsync(async () =>
        {
            guardedStarted.TrySetResult();
            await guardedRelease.Task;
        });

        await guardedStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        AsyncOperationOutcome<bool> blockedProgress = await host.RunWithProgressAsync(
            "Overlapping Progress",
            (_, _) => Task.CompletedTask,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(blockedProgress.Executed);
        Assert.Equal(0, progressBarCreations);
        Assert.Equal([false], enabledTransitions);

        guardedRelease.TrySetResult();
        Assert.True((await guardedTask).Succeeded);
        Assert.Equal([false, true], enabledTransitions);

        // Progress active -> guarded rejected without toggling UI.
        enabledTransitions.Clear();
        var progressStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progressRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<AsyncOperationOutcome<bool>> progressTask = host.RunWithProgressAsync(
            "Active Progress",
            async (_, _) =>
            {
                progressStarted.TrySetResult();
                await progressRelease.Task;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        await progressStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        AsyncOperationOutcome<bool> blockedGuarded = await host.RunGuardedAsync(() => Task.CompletedTask);

        Assert.False(blockedGuarded.Executed);
        Assert.Equal(1, progressBarCreations);
        Assert.Equal([false], enabledTransitions);

        progressRelease.TrySetResult();
        Assert.True((await progressTask).Succeeded);
        Assert.Equal([false, true], enabledTransitions);
    }

    [Fact]
    public async Task ExternalBusyPredicate_RejectsBothRunGuardedAndRunWithProgressWithoutSideEffects()
    {
        var enabledTransitions = new List<bool>();
        int progressBarCreations = 0;
        bool isClosing = true;

        using var host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            createProgressBar: (title, cancellable) =>
            {
                progressBarCreations++;
                return new FakeProgressBar(title, cancellable);
            },
            isExternalBusy: () => isClosing);

        Assert.True(host.IsRunning);

        AsyncOperationOutcome<bool> blockedGuarded = await host.RunGuardedAsync(() => Task.CompletedTask);
        AsyncOperationOutcome<bool> blockedProgress = await host.RunWithProgressAsync(
            "Blocked While Closing",
            (_, _) => Task.CompletedTask,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(blockedGuarded.Executed);
        Assert.False(blockedProgress.Executed);
        Assert.Empty(enabledTransitions);
        Assert.Equal(0, progressBarCreations);

        isClosing = false;
        Assert.False(host.IsRunning);
        Assert.True((await host.RunWithProgressAsync(
            "Allowed When Open",
            (_, _) => Task.CompletedTask,
            cancellationToken: TestContext.Current.CancellationToken)).Succeeded);
        Assert.Equal(1, progressBarCreations);
        Assert.Equal([false, true], enabledTransitions);
    }

    [Fact]
    public async Task RunGuardedAsync_InvokesOnErrorAfterUiReEnabledAndPopulatesOutcome()
    {
        var events = new List<string>();
        AsyncProgressOperationHost host = null;
        host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => events.Add(enabled ? "ui:true" : "ui:false"),
            onError: (operationName, ex) =>
            {
                Assert.False(host.IsRunning);
                events.Add($"error:{operationName}:{ex.Message}");
            });

        using (host)
        {
            AsyncOperationOutcome<bool> outcome = await host.RunGuardedAsync(
                () => Task.FromException(new InvalidOperationException("corrupt texture")),
                operationName: "Import Textures");

            Assert.True(outcome.Executed);
            Assert.False(outcome.Succeeded);
            Assert.IsType<InvalidOperationException>(outcome.Error);
            Assert.Equal("corrupt texture", outcome.Error.Message);
            Assert.Equal(["ui:false", "ui:true", "error:Import Textures:corrupt texture"], events);
        }
    }

    [Fact]
    public async Task RunGuardedAsync_WhenReportErrorIsFalse_SuppressesOnErrorWhilePopulatingOutcome()
    {
        var reportedErrors = new List<(string Operation, Exception Error)>();
        using var host = new AsyncProgressOperationHost(
            onError: (operationName, ex) => reportedErrors.Add((operationName, ex)));

        AsyncOperationOutcome<int> outcome = await host.RunGuardedAsync<int>(
            () => Task.FromException<int>(new InvalidOperationException("handled by caller")),
            operationName: "Custom Op",
            reportError: false);

        Assert.True(outcome.Executed);
        Assert.False(outcome.Succeeded);
        Assert.IsType<InvalidOperationException>(outcome.Error);
        Assert.Empty(reportedErrors);
    }

    [Fact]
    public async Task RunGuardedAsync_OnCancellationOrMidRunDisposal_SuppressesOnError()
    {
        var reportedErrors = new List<(string Operation, Exception Error)>();
        var enabledTransitions = new List<bool>();
        AsyncProgressOperationHost host = null;
        host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            onError: (operationName, ex) => reportedErrors.Add((operationName, ex)));

        AsyncOperationOutcome<bool> canceled = await host.RunGuardedAsync(
            () => Task.FromException(new OperationCanceledException()),
            operationName: "Canceled Op");

        Assert.True(canceled.Executed);
        Assert.True(canceled.Canceled);
        Assert.Null(canceled.Error);
        Assert.Empty(reportedErrors);

        enabledTransitions.Clear();
        AsyncOperationOutcome<bool> disposedFailure = await host.RunGuardedAsync(
            () =>
            {
                host.Dispose();
                return Task.FromException(new InvalidOperationException("disposed mid-run"));
            },
            operationName: "Disposed Op");

        Assert.True(disposedFailure.Executed);
        Assert.IsType<InvalidOperationException>(disposedFailure.Error);
        Assert.Empty(reportedErrors);
        Assert.Equal([false], enabledTransitions);
    }

    [Fact]
    public async Task RunWithProgressAsync_ReportErrorControlsOnErrorInvocationAndRespectsDisposal()
    {
        var events = new List<string>();
        FakeProgressBar createdBar = null;
        AsyncProgressOperationHost host = null;
        host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => events.Add(enabled ? "ui:true" : "ui:false"),
            createProgressBar: (title, cancellable) =>
            {
                createdBar = new FakeProgressBar(title, cancellable);
                return createdBar;
            },
            onError: (operationName, ex) =>
            {
                Assert.True(createdBar.Closed);
                Assert.True(createdBar.Disposed);
                Assert.False(host.IsRunning);
                events.Add($"error:{operationName}:{ex.Message}");
            });

        // Default reportError: false preserves existing callers that inspect outcome.Error themselves.
        AsyncOperationOutcome<bool> unreported = await host.RunWithProgressAsync(
            "Explicitly Handled",
            (_, _) => throw new InvalidOperationException("caller handles"),
            cancellable: false,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.IsType<InvalidOperationException>(unreported.Error);
        Assert.Equal(["ui:false", "ui:true"], events);

        // Opt-in reportError: true invokes centralized onError after cleanup.
        events.Clear();
        AsyncOperationOutcome<bool> reported = await host.RunWithProgressAsync(
            "Apply Scale",
            (_, _) => throw new InvalidOperationException("scale failed"),
            cancellable: false,
            cancellationToken: TestContext.Current.CancellationToken,
            reportError: true);

        Assert.IsType<InvalidOperationException>(reported.Error);
        Assert.Equal(["ui:false", "ui:true", "error:Apply Scale:scale failed"], events);

        // Mid-run disposal suppresses onError even when reportError: true.
        events.Clear();
        AsyncOperationOutcome<bool> disposedFailure = await host.RunWithProgressAsync(
            "Disposing Op",
            (_, _) =>
            {
                host.Dispose();
                throw new InvalidOperationException("after dispose");
            },
            cancellable: false,
            cancellationToken: TestContext.Current.CancellationToken,
            reportError: true);

        Assert.IsType<InvalidOperationException>(disposedFailure.Error);
        Assert.Equal(["ui:false"], events);
    }

    [Fact]
    public async Task RunGuardedAsync_Cancel_CancelsActiveGuardedTokenAndCompletesCanceled()
    {
        var enabledTransitions = new List<bool>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken observedToken = default;

        using var host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => enabledTransitions.Add(enabled));

        Task<AsyncOperationOutcome<bool>> runTask = host.RunGuardedAsync(async ct =>
        {
            observedToken = ct;
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        }, operationName: "Import Textures");

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(host.HasActiveGuardedOperation);
        Assert.False(observedToken.IsCancellationRequested);

        host.Cancel();
        Assert.True(observedToken.IsCancellationRequested);

        AsyncOperationOutcome<bool> outcome = await runTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(outcome.Executed);
        Assert.True(outcome.Canceled);
        Assert.Null(outcome.Error);
        Assert.False(host.HasActiveGuardedOperation);
        Assert.False(host.IsRunning);
        Assert.Equal([false, true], enabledTransitions);
    }

    [Fact]
    public async Task RunGuardedAsync_CancelAndDrainAsync_CancelsGuardedTokenAndDrainsPromptly()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowExitAfterCancel = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool observedCancellation = false;

        using var host = new AsyncProgressOperationHost();

        Task<AsyncOperationOutcome<int>> runTask = host.RunGuardedAsync(async ct =>
        {
            started.TrySetResult();
            using var reg = ct.Register(() => observedCancellation = true);
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                await allowExitAfterCancel.Task;
                throw;
            }
            return 1;
        }, operationName: "Import Models");

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Task drainTask = host.CancelAndDrainAsync(TestContext.Current.CancellationToken);
        Assert.True(observedCancellation);
        Assert.False(drainTask.IsCompleted);

        allowExitAfterCancel.TrySetResult();
        await drainTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        AsyncOperationOutcome<int> outcome = await runTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(outcome.Executed);
        Assert.True(outcome.Canceled);
        Assert.False(host.HasActiveGuardedOperation);
    }

    [Fact]
    public async Task RunGuardedAsync_Dispose_CancelsActiveGuardedTokenAndSuppressesUiAndErrorCallbacks()
    {
        var enabledTransitions = new List<bool>();
        var reportedErrors = new List<(string Operation, Exception Error)>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken observedToken = default;

        var host = new AsyncProgressOperationHost(
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            onError: (op, ex) => reportedErrors.Add((op, ex)));

        Task<AsyncOperationOutcome<bool>> runTask = host.RunGuardedAsync(async ct =>
        {
            observedToken = ct;
            started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                throw new InvalidOperationException("error during teardown");
            }
        }, operationName: "Disposing Guarded Op");

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        host.Dispose();

        Assert.True(observedToken.IsCancellationRequested);

        AsyncOperationOutcome<bool> outcome = await runTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(outcome.Executed);
        Assert.IsType<InvalidOperationException>(outcome.Error);
        Assert.Empty(reportedErrors);
        Assert.Equal([false], enabledTransitions);
        Assert.False(host.HasActiveGuardedOperation);
    }
}
