using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest.Infrastructure;

public class AsyncOperationRunnerTests
{
    [Fact]
    public void OperationProgress_Determinate_ComputesFractionAndPercent()
    {
        var progress = OperationProgress.Create(3, 4, "Working");

        Assert.False(progress.IsIndeterminate);
        Assert.Equal(3, progress.Completed);
        Assert.Equal(4, progress.Total);
        Assert.Equal(0.75, progress.Fraction, 5);
        Assert.Equal(75, progress.Percent);
        Assert.Equal("Working", progress.Status);
    }

    [Fact]
    public void OperationProgress_Indeterminate_ReportsZeroFractionAndPercent()
    {
        var progress = OperationProgress.Indeterminate("Loading...");

        Assert.True(progress.IsIndeterminate);
        Assert.Equal(0, progress.Completed);
        Assert.Equal(0, progress.Total);
        Assert.Equal(0.0, progress.Fraction);
        Assert.Equal(0, progress.Percent);
        Assert.Equal("Loading...", progress.Status);
    }

    [Fact]
    public void OperationProgress_ClampsOutOfRangeValuesAndNormalizesNullStatus()
    {
        var over = new OperationProgress(15, 10, null);
        Assert.Equal(1.0, over.Fraction);
        Assert.Equal(100, over.Percent);
        Assert.Equal(string.Empty, over.Status);

        var negative = new OperationProgress(-5, -2, "neg");
        Assert.Equal(0, negative.Completed);
        Assert.Equal(0, negative.Total);
        Assert.True(negative.IsIndeterminate);
        Assert.Equal(0.0, negative.Fraction);
        Assert.Equal(0, negative.Percent);
    }

    [Fact]
    public void OperationProgress_SupportsValueEquality()
    {
        var a = OperationProgress.Create(2, 5, "Step 2");
        var b = new OperationProgress(2, 5, "Step 2");
        var c = OperationProgress.Create(3, 5, "Step 3");

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }

    [Fact]
    public async Task RunAsync_ExecutesWorkAndReturnsResult()
    {
        using var runner = new AsyncOperationRunner();

        int result = await runner.RunAsync(async (progress, ct) =>
        {
            await Task.Yield();
            progress.Report(OperationProgress.Create(1, 1, "Done"));
            return 42;
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(42, result);
        Assert.False(runner.IsRunning);
    }

    [Fact]
    public async Task RunAsync_ThrottlesIntermediateProgressAndFlushesPendingReport()
    {
        TimeSpan now = TimeSpan.Zero;
        using var runner = new AsyncOperationRunner(
            progressThrottleInterval: TimeSpan.FromMilliseconds(100),
            clock: () => now);

        var received = new List<OperationProgress>();
        var sink = new SynchronousProgress<OperationProgress>(p => received.Add(p));

        await runner.RunAsync((progress, _) =>
        {
            // First report is always delivered immediately (t = 0ms)
            progress.Report(OperationProgress.Create(1, 10, "step 1"));

            // Within 100ms window -> throttled (t = 20ms, 50ms)
            now = TimeSpan.FromMilliseconds(20);
            progress.Report(OperationProgress.Create(2, 10, "step 2"));
            now = TimeSpan.FromMilliseconds(50);
            progress.Report(OperationProgress.Create(3, 10, "step 3"));

            // Past 100ms window -> delivered (t = 120ms)
            now = TimeSpan.FromMilliseconds(120);
            progress.Report(OperationProgress.Create(4, 10, "step 4"));

            // Within next 100ms window -> held as pending and flushed on completion (t = 150ms)
            now = TimeSpan.FromMilliseconds(150);
            progress.Report(OperationProgress.Create(5, 10, "step 5"));

            return Task.CompletedTask;
        }, sink, TestContext.Current.CancellationToken);

        Assert.Equal(3, received.Count);
        Assert.Equal(1, received[0].Completed);
        Assert.Equal(4, received[1].Completed);
        Assert.Equal(5, received[2].Completed);
    }

    [Fact]
    public async Task RunAsync_DeliversTerminalProgressImmediatelyDespiteThrottle()
    {
        TimeSpan now = TimeSpan.Zero;
        using var runner = new AsyncOperationRunner(
            progressThrottleInterval: TimeSpan.FromSeconds(10),
            clock: () => now);

        var received = new List<OperationProgress>();
        var sink = new SynchronousProgress<OperationProgress>(p => received.Add(p));

        await runner.RunAsync((progress, _) =>
        {
            progress.Report(OperationProgress.Create(1, 5, "start"));
            now = TimeSpan.FromMilliseconds(5);
            progress.Report(OperationProgress.Create(2, 5, "mid"));
            now = TimeSpan.FromMilliseconds(10);
            progress.Report(OperationProgress.Create(5, 5, "done"));
            return Task.CompletedTask;
        }, sink, TestContext.Current.CancellationToken);

        Assert.Equal(2, received.Count);
        Assert.Equal(1, received[0].Completed);
        Assert.Equal(5, received[1].Completed);
    }

    [Fact]
    public async Task RunAsync_CancelMethodCancelsActiveOperationAndAllowsReuse()
    {
        using var runner = new AsyncOperationRunner();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task operation = runner.RunAsync(async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;
        Assert.True(runner.IsRunning);

        runner.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.False(runner.IsRunning);

        int nextResult = await runner.RunAsync((_, _) => Task.FromResult(7), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(7, nextResult);
    }

    [Fact]
    public async Task RunAsync_ExternalCancellationTokenCancelsOperation()
    {
        using var runner = new AsyncOperationRunner();
        using var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task operation = runner.RunAsync(async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
        }, cancellationToken: cts.Token);

        await started.Task;
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.False(runner.IsRunning);
    }

    [Fact]
    public async Task RunAsync_PropagatesExceptionsAndResetsRunningState()
    {
        using var runner = new AsyncOperationRunner();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync((_, _) => Task.FromException(new InvalidOperationException("boom")), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("boom", ex.Message);
        Assert.False(runner.IsRunning);

        int recovered = await runner.RunAsync((_, _) => Task.FromResult(99), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(99, recovered);
    }

    [Fact]
    public async Task RunAsync_PreventsReentrancyWhileOperationIsRunning()
    {
        using var runner = new AsyncOperationRunner();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task first = runner.RunAsync(async (_, ct) =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(ct);
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync((_, _) => Task.CompletedTask, cancellationToken: TestContext.Current.CancellationToken));

        release.TrySetResult();
        await first;
        Assert.False(runner.IsRunning);
    }

    [Fact]
    public async Task Dispose_CancelsRunningOperationAndRejectsSubsequentRuns()
    {
        var runner = new AsyncOperationRunner();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task active = runner.RunAsync(async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;
        runner.Dispose();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            runner.RunAsync((_, _) => Task.CompletedTask, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CancelAndDrainAsync_WhenIdle_CompletesImmediately()
    {
        using var runner = new AsyncOperationRunner();

        Assert.False(runner.HasActiveOperation);
        await runner.DrainAsync(TestContext.Current.CancellationToken);
        await runner.CancelAndDrainAsync(TestContext.Current.CancellationToken);
        Assert.False(runner.HasActiveOperation);
    }

    [Fact]
    public async Task CancelAndDrainAsync_CancelsAndWaitsForCancellableOperationToFinish()
    {
        using var runner = new AsyncOperationRunner();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool cleanupFinished = false;

        Task active = runner.RunAsync(async (_, ct) =>
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            finally
            {
                await allowCleanup.Task;
                cleanupFinished = true;
            }
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;
        Assert.True(runner.HasActiveOperation);

        Task drainTask = runner.CancelAndDrainAsync(TestContext.Current.CancellationToken);
        Assert.False(drainTask.IsCompleted);

        allowCleanup.TrySetResult();
        await drainTask;

        Assert.True(cleanupFinished);
        Assert.False(runner.HasActiveOperation);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active);
    }

    [Fact]
    public async Task CancelAndDrainAsync_WaitsForNonCancellableOperationIgnoringToken()
    {
        using var runner = new AsyncOperationRunner();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool workCompleted = false;

        Task active = runner.RunAsync(async (_, _) =>
        {
            started.TrySetResult();
            await release.Task;
            workCompleted = true;
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;
        Task drainTask = runner.CancelAndDrainAsync(TestContext.Current.CancellationToken);
        Assert.False(drainTask.IsCompleted);

        release.TrySetResult();
        await drainTask;
        await active;

        Assert.True(workCompleted);
        Assert.False(runner.HasActiveOperation);
    }

    [Fact]
    public async Task CancelAndDrainAsync_SwallowsOperationFaultAndCompletesAfterCleanup()
    {
        using var runner = new AsyncOperationRunner();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task active = runner.RunAsync(async (_, _) =>
        {
            started.TrySetResult();
            await release.Task;
            throw new InvalidOperationException("worker failure");
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;
        Task drainTask = runner.CancelAndDrainAsync(TestContext.Current.CancellationToken);
        release.TrySetResult();

        await drainTask;
        await Assert.ThrowsAsync<InvalidOperationException>(() => active);
        Assert.False(runner.HasActiveOperation);
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
