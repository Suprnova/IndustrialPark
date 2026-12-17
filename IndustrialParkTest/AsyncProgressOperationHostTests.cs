using IndustrialPark.ArchiveEditors;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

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
}
