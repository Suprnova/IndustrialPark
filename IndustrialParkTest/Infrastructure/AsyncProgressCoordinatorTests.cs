using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest.Infrastructure;

public class AsyncProgressCoordinatorTests
{
    private sealed class FakeHost : IAsyncProgressHost
    {
        public bool IsDisposed { get; set; }
        public List<bool> EnabledTransitions { get; } = [];

        public void SetEnabled(bool enabled)
        {
            if (IsDisposed)
                throw new ObjectDisposedException(nameof(FakeHost));
            EnabledTransitions.Add(enabled);
        }
    }

    private sealed class FakeProgressDialog : IProgressDialog
    {
        private readonly CancellationTokenSource cts;
        private readonly List<OperationProgress> reported = [];

        public FakeProgressDialog(string title, bool cancellable)
        {
            Title = title;
            Cancellable = cancellable;
            cts = cancellable ? new CancellationTokenSource() : null;
        }

        public string Title { get; }
        public bool Cancellable { get; }
        public bool Shown { get; private set; }
        public bool Closed { get; private set; }
        public bool Disposed { get; private set; }
        public bool IsDisposed { get; set; }
        public IReadOnlyList<OperationProgress> Reported => reported;

        public event EventHandler CancelRequested;

        public CancellationToken CancellationToken => cts?.Token ?? CancellationToken.None;

        public void TriggerCancelEvent() => CancelRequested?.Invoke(this, EventArgs.Empty);

        public void CancelDialogToken() => cts?.Cancel();

        public IProgress<OperationProgress> CreateProgress() => new InlineProgress(reported);

        public void ReportProgress(OperationProgress progress)
        {
            if (progress != null)
                reported.Add(progress);
        }

        public void Show() => Shown = true;

        public void Close()
        {
            if (IsDisposed)
                throw new ObjectDisposedException(nameof(FakeProgressDialog));
            Closed = true;
            IsDisposed = true;
        }

        public void Dispose()
        {
            Disposed = true;
            IsDisposed = true;
            cts?.Dispose();
        }

        private sealed class InlineProgress(List<OperationProgress> target) : IProgress<OperationProgress>
        {
            public void Report(OperationProgress value)
            {
                if (value != null)
                    target.Add(value);
            }
        }
    }

    private sealed class FakeDialogFactory : IProgressDialogFactory
    {
        public FakeProgressDialog LastDialog { get; private set; }

        public IProgressDialog Create(string title, bool cancellable)
        {
            LastDialog = new FakeProgressDialog(title, cancellable);
            return LastDialog;
        }
    }

    [Fact]
    public async Task RunAsync_ManagesHostAndDialogLifecycleAndCallbacks()
    {
        var host = new FakeHost();
        var factory = new FakeDialogFactory();
        var progressStatuses = new List<string>();
        string successResult = null;
        bool finallyCalled = false;

        using var coordinator = new AsyncProgressCoordinator(host, factory);

        AsyncProgressResult<string> result = await coordinator.RunAsync(
            "Exporting Model",
            (progress, _) =>
            {
                progress.Report(OperationProgress.Indeterminate("Writing file..."));
                return Task.FromResult("done");
            },
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Starting..."),
            cancellationToken: TestContext.Current.CancellationToken,
            onProgress: report => progressStatuses.Add(report.Status),
            onSuccess: value => successResult = value,
            onFinally: () => finallyCalled = true);

        Assert.True(result.Succeeded);
        Assert.Equal("done", result.Value);
        Assert.Equal("done", successResult);
        Assert.True(finallyCalled);
        Assert.Equal([false, true], host.EnabledTransitions);
        Assert.NotNull(factory.LastDialog);
        Assert.Equal("Exporting Model", factory.LastDialog.Title);
        Assert.True(factory.LastDialog.Shown);
        Assert.True(factory.LastDialog.Closed);
        Assert.True(factory.LastDialog.Disposed);
        Assert.Contains(factory.LastDialog.Reported, p => p.Status == "Starting...");
        Assert.Contains("Writing file...", progressStatuses);
        Assert.False(coordinator.IsRunning);
    }

    [Fact]
    public async Task RunAsync_BlocksReentrancyAndPropagatesCancellation()
    {
        var host = new FakeHost();
        var factory = new FakeDialogFactory();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var coordinator = new AsyncProgressCoordinator(host, factory);

        Task<AsyncProgressResult<bool>> firstRun = coordinator.RunAsync(
            "Long Work",
            async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            },
            cancellable: true,
            cancellationToken: TestContext.Current.CancellationToken);

        await started.Task;
        Assert.True(coordinator.IsRunning);

        AsyncProgressResult<bool> overlapping = await coordinator.RunAsync(
            "Overlapping",
            (_, _) => Task.CompletedTask,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(overlapping.Executed);

        factory.LastDialog.CancelDialogToken();
        AsyncProgressResult<bool> outcome = await firstRun;

        Assert.True(outcome.Executed);
        Assert.True(outcome.Canceled);
        Assert.Null(outcome.Error);
        Assert.False(coordinator.IsRunning);
        Assert.Equal([false, true], host.EnabledTransitions);
        Assert.True(factory.LastDialog.Closed);
        Assert.True(factory.LastDialog.Disposed);
    }

    [Fact]
    public async Task RunAsync_CancelRequested_KeepsDialogOpenUntilFinallyClosesIt()
    {
        var host = new FakeHost();
        var factory = new FakeDialogFactory();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var coordinator = new AsyncProgressCoordinator(host, factory);

        Task<AsyncProgressResult<bool>> runTask = coordinator.RunAsync(
            "Building ISO",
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
        Assert.NotNull(factory.LastDialog);

        factory.LastDialog.TriggerCancelEvent();
        await cancelObserved.Task.WaitAsync(TestContext.Current.CancellationToken);

        // Dialog must remain open while the operation finishes unwinding after CancelRequested.
        Assert.False(factory.LastDialog.Closed);
        Assert.False(factory.LastDialog.Disposed);
        Assert.False(factory.LastDialog.IsDisposed);
        Assert.True(coordinator.IsRunning);
        Assert.Equal([false], host.EnabledTransitions);

        releaseCleanup.TrySetResult();
        AsyncProgressResult<bool> outcome = await runTask;

        Assert.True(outcome.Executed);
        Assert.True(outcome.Canceled);
        Assert.Null(outcome.Error);
        Assert.False(coordinator.IsRunning);
        Assert.Equal([false, true], host.EnabledTransitions);
        Assert.True(factory.LastDialog.Closed);
        Assert.True(factory.LastDialog.Disposed);
    }

    [Fact]
    public async Task RunAsync_InvokesErrorCallbackAndCleansUpOnFailure()
    {
        var host = new FakeHost();
        var factory = new FakeDialogFactory();
        Exception capturedError = null;
        bool successCalled = false;
        bool finallyCalled = false;

        using var coordinator = new AsyncProgressCoordinator(host, factory);

        AsyncProgressResult<bool> outcome = await coordinator.RunAsync(
            "Failing Work",
            (_, _) => throw new InvalidOperationException("disk full"),
            cancellationToken: TestContext.Current.CancellationToken,
            onSuccess: () => successCalled = true,
            onError: ex => capturedError = ex,
            onFinally: () => finallyCalled = true);

        Assert.True(outcome.Executed);
        Assert.False(outcome.Succeeded);
        Assert.False(outcome.Canceled);
        Assert.IsType<InvalidOperationException>(outcome.Error);
        Assert.Same(outcome.Error, capturedError);
        Assert.False(successCalled);
        Assert.True(finallyCalled);
        Assert.Equal([false, true], host.EnabledTransitions);
        Assert.True(factory.LastDialog.Closed);
        Assert.True(factory.LastDialog.Disposed);
    }

    [Fact]
    public async Task RunAsync_DisposedHostSafety_SkipsMutationsAndCallbacks()
    {
        var preDisposedHost = new FakeHost { IsDisposed = true };
        var preFactory = new FakeDialogFactory();
        using var preCoordinator = new AsyncProgressCoordinator(preDisposedHost, preFactory);

        AsyncProgressResult<bool> skipped = await preCoordinator.RunAsync(
            "Skipped",
            (_, _) => Task.CompletedTask,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(skipped.Executed);
        Assert.Null(preFactory.LastDialog);

        var host = new FakeHost();
        var factory = new FakeDialogFactory();
        bool successCalled = false;
        bool errorCalled = false;
        bool finallyCalled = false;

        using var coordinator = new AsyncProgressCoordinator(host, factory);

        AsyncProgressResult<string> result = await coordinator.RunAsync(
            "Dispose Mid-Run",
            (_, _) =>
            {
                host.IsDisposed = true;
                factory.LastDialog.IsDisposed = true;
                return Task.FromResult("completed");
            },
            cancellationToken: TestContext.Current.CancellationToken,
            onSuccess: _ => successCalled = true,
            onError: _ => errorCalled = true,
            onFinally: () => finallyCalled = true);

        Assert.True(result.Succeeded);
        Assert.False(successCalled);
        Assert.False(errorCalled);
        Assert.False(finallyCalled);
        Assert.Equal([false], host.EnabledTransitions);
        Assert.False(factory.LastDialog.Closed);
        Assert.True(factory.LastDialog.Disposed);
    }

    private sealed class CallbackDialogFactory(Func<string, bool, IProgressDialog> onCreate) : IProgressDialogFactory
    {
        public IProgressDialog Create(string title, bool cancellable) => onCreate(title, cancellable);
    }

    [Fact]
    public async Task RunAsync_WhenPreDisposed_ReturnsUnexecutedWithoutInvokingWorkOrCallbacks()
    {
        var host = new FakeHost();
        var factory = new FakeDialogFactory();
        bool workCalled = false;
        bool successCalled = false;
        bool errorCalled = false;
        bool finallyCalled = false;

        var coordinator = new AsyncProgressCoordinator(host, factory);
        coordinator.Dispose();

        AsyncProgressResult<string> result = await coordinator.RunAsync(
            "After Dispose",
            (_, _) =>
            {
                workCalled = true;
                return Task.FromResult("unexpected");
            },
            cancellationToken: TestContext.Current.CancellationToken,
            onSuccess: _ => successCalled = true,
            onError: _ => errorCalled = true,
            onFinally: () => finallyCalled = true);

        Assert.False(result.Executed);
        Assert.False(result.Canceled);
        Assert.Null(result.Value);
        Assert.Null(result.Error);
        Assert.False(workCalled);
        Assert.False(successCalled);
        Assert.False(errorCalled);
        Assert.False(finallyCalled);
        Assert.Empty(host.EnabledTransitions);
        Assert.Null(factory.LastDialog);
        Assert.False(coordinator.IsRunning);
    }

    [Fact]
    public async Task RunAsync_DisposedDuringEntryRace_ReturnsUnexecutedWithoutErrorCallback()
    {
        var host = new FakeHost();
        FakeProgressDialog createdDialog = null;
        AsyncProgressCoordinator coordinator = null;
        bool workCalled = false;
        bool errorCalled = false;
        bool finallyCalled = false;

        var factory = new CallbackDialogFactory((title, cancellable) =>
        {
            createdDialog = new FakeProgressDialog(title, cancellable);
            coordinator.Dispose();
            return createdDialog;
        });

        coordinator = new AsyncProgressCoordinator(host, factory);

        AsyncProgressResult<int> result = await coordinator.RunAsync(
            "Racing Dispose",
            (_, _) =>
            {
                workCalled = true;
                return Task.FromResult(1);
            },
            cancellationToken: TestContext.Current.CancellationToken,
            onError: _ => errorCalled = true,
            onFinally: () => finallyCalled = true);

        Assert.False(result.Executed);
        Assert.False(result.Canceled);
        Assert.Equal(0, result.Value);
        Assert.Null(result.Error);
        Assert.False(workCalled);
        Assert.False(errorCalled);
        Assert.False(finallyCalled);
        Assert.Equal([false], host.EnabledTransitions);
        Assert.NotNull(createdDialog);
        Assert.True(createdDialog.Closed);
        Assert.True(createdDialog.Disposed);
        Assert.False(coordinator.IsRunning);
    }

    [Fact]
    public async Task RunAsync_SharedRunnerDisposedDuringEntryRace_ReturnsUnexecutedAndRestoresLiveHost()
    {
        var host = new FakeHost();
        using var sharedRunner = new AsyncOperationRunner();
        FakeProgressDialog createdDialog = null;
        bool workCalled = false;
        bool errorCalled = false;
        bool finallyCalled = false;

        var factory = new CallbackDialogFactory((title, cancellable) =>
        {
            createdDialog = new FakeProgressDialog(title, cancellable);
            sharedRunner.Dispose();
            return createdDialog;
        });

        using var coordinator = new AsyncProgressCoordinator(host, factory, sharedRunner: sharedRunner);

        AsyncProgressResult<int> result = await coordinator.RunAsync(
            "Racing Shared Runner Dispose",
            (_, _) =>
            {
                workCalled = true;
                return Task.FromResult(1);
            },
            cancellationToken: TestContext.Current.CancellationToken,
            onError: _ => errorCalled = true,
            onFinally: () => finallyCalled = true);

        Assert.False(result.Executed);
        Assert.False(result.Canceled);
        Assert.Null(result.Error);
        Assert.False(workCalled);
        Assert.False(errorCalled);
        Assert.False(finallyCalled);
        Assert.Equal([false, true], host.EnabledTransitions);
        Assert.NotNull(createdDialog);
        Assert.True(createdDialog.Closed);
        Assert.True(createdDialog.Disposed);
        Assert.False(coordinator.IsRunning);
    }

    [Fact]
    public async Task RunAsync_WorkThrowsObjectDisposedExceptionWhileAlive_StillReportsError()
    {
        var host = new FakeHost();
        Exception capturedError = null;
        bool finallyCalled = false;

        using var coordinator = new AsyncProgressCoordinator(host);

        AsyncProgressResult<bool> result = await coordinator.RunAsync(
            "Work Error",
            (_, _) => Task.FromException(new ObjectDisposedException("InnerStream")),
            cancellationToken: TestContext.Current.CancellationToken,
            onError: ex => capturedError = ex,
            onFinally: () => finallyCalled = true);

        Assert.True(result.Executed);
        Assert.False(result.Canceled);
        Assert.IsType<ObjectDisposedException>(result.Error);
        Assert.Same(result.Error, capturedError);
        Assert.True(finallyCalled);
        Assert.Equal([false, true], host.EnabledTransitions);
    }
}
