using IndustrialPark.ArchiveEditors;
using IndustrialPark.Async;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveEditorTeardownCancellationTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    private sealed class DedicatedUiSynchronizationContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object State)> queue = new();
        private readonly Thread thread;

        public int ThreadId => thread.ManagedThreadId;

        public DedicatedUiSynchronizationContext()
        {
            thread = new Thread(Pump)
            {
                IsBackground = true,
                Name = "TestArchiveEditorUiContext"
            };
            thread.Start();
        }

        public override void Post(SendOrPostCallback d, object state)
        {
            ArgumentNullException.ThrowIfNull(d);
            queue.Add((d, state));
        }

        public Task<T> InvokeAsync<T>(Func<T> func)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(_ =>
            {
                try
                {
                    tcs.SetResult(func());
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            }, null);
            return tcs.Task;
        }

        private void Pump()
        {
            SetSynchronizationContext(this);
            foreach (var (callback, state) in queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }

        public void Dispose()
        {
            queue.CompleteAdding();
            thread.Join(TimeSpan.FromSeconds(5));
            queue.Dispose();
        }
    }

    [Fact]
    public async Task TeardownCoordinator_CloseAsync_CallerCancellationDoesNotDisposeBeforeAsyncOperationRunnerWorkerExits()
    {
        using var runner = new AsyncOperationRunner();
        using var callerCts = new CancellationTokenSource();
        var events = new List<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWorker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int drainCount = 0;

        var teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation,
            cancelOperations: runner.Cancel,
            cancelAndDrainAsync: ct =>
            {
                Interlocked.Increment(ref drainCount);
                Assert.False(ct.CanBeCanceled);
                return runner.CancelAndDrainAsync(ct);
            },
            disposeUiResources: () => events.Add("dispose-ui"),
            disposeArchiveAndSubscriptions: _ => events.Add("dispose-archive"),
            disposeCoordinators: () => events.Add("dispose-coordinators"));

        Task activeOp = runner.RunAsync(async (_, ct) =>
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            catch (OperationCanceledException)
            {
                cancelObserved.TrySetResult();
                await releaseWorker.Task;
                events.Add("worker-finished");
                throw;
            }
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

        Task firstClose = teardown.CloseAsync(showProgressBar: true, callerCts.Token);
        await cancelObserved.Task.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

        callerCts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstClose);

        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.True(teardown.IsClosing);
        Assert.False(teardown.IsTeardownComplete);
        Assert.Empty(events);

#pragma warning disable xUnit1051
        Task secondClose = teardown.CloseAsync(showProgressBar: false, CancellationToken.None);
#pragma warning restore xUnit1051
        Assert.False(secondClose.IsCompleted);

        releaseWorker.TrySetResult();
        await secondClose.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => activeOp);

        Assert.True(teardown.IsTeardownComplete);
        Assert.Equal(1, drainCount);
        Assert.Equal(["worker-finished", "dispose-ui", "dispose-archive", "dispose-coordinators"], events);
    }

    [Fact]
    public async Task TeardownCoordinator_CloseAsync_CallerCancellationDoesNotDisposeBeforeAsyncProgressOperationHostWorkerExits()
    {
        using var runner = new AsyncOperationRunner();
        using var host = new AsyncProgressOperationHost(sharedRunner: runner);
        using var callerCts = new CancellationTokenSource();
        var events = new List<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWorker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation || host.HasActiveGuardedOperation,
            cancelOperations: () =>
            {
                host.Cancel();
                runner.Cancel();
            },
            cancelAndDrainAsync: ct =>
            {
                Assert.False(ct.CanBeCanceled);
                return Task.WhenAll(runner.CancelAndDrainAsync(ct), host.CancelAndDrainAsync(ct));
            },
            disposeUiResources: () => events.Add("dispose-ui"),
            disposeArchiveAndSubscriptions: _ => events.Add("dispose-archive"),
            disposeCoordinators: () => events.Add("dispose-coordinators"));

        Task<AsyncOperationOutcome<bool>> activeOp = host.RunGuardedAsync(async ct =>
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            catch (OperationCanceledException)
            {
                cancelObserved.TrySetResult();
                await releaseWorker.Task;
                events.Add("guarded-worker-finished");
                throw;
            }
        });

        await started.Task.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

        Task firstClose = teardown.CloseAsync(showProgressBar: true, callerCts.Token);
        await cancelObserved.Task.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

        callerCts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstClose);

        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.True(teardown.IsClosing);
        Assert.False(teardown.IsTeardownComplete);
        Assert.Empty(events);

#pragma warning disable xUnit1051
        Task secondClose = teardown.CloseAsync(showProgressBar: true, CancellationToken.None);
#pragma warning restore xUnit1051
        Assert.False(secondClose.IsCompleted);

        releaseWorker.TrySetResult();
        await secondClose.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
        AsyncOperationOutcome<bool> outcome = await activeOp.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

        Assert.True(outcome.Canceled);
        Assert.True(teardown.IsTeardownComplete);
        Assert.Equal(["guarded-worker-finished", "dispose-ui", "dispose-archive", "dispose-coordinators"], events);
    }

    [Fact]
    public async Task TeardownCoordinator_CloseAsync_WhenDrainFaultsWithNonCancellationException_CompletesDisposalAndAvoidsZombieTask()
    {
        using var callerCts = new CancellationTokenSource();
        var events = new List<string>();
        var releaseFault = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => true,
            cancelOperations: () => { },
            cancelAndDrainAsync: async ct =>
            {
                Assert.False(ct.CanBeCanceled);
                await releaseFault.Task;
                events.Add("drain-faulting");
                throw new InvalidOperationException("Simulated drain failure.");
            },
            disposeUiResources: () => events.Add("dispose-ui"),
            disposeArchiveAndSubscriptions: _ => events.Add("dispose-archive"),
            disposeCoordinators: () => events.Add("dispose-coordinators"));

        Task firstClose = teardown.CloseAsync(showProgressBar: false, callerCts.Token);
        callerCts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstClose);

        Assert.False(teardown.IsTeardownComplete);
        Assert.Empty(events);

#pragma warning disable xUnit1051
        Task secondClose = teardown.CloseAsync(showProgressBar: false, CancellationToken.None);
#pragma warning restore xUnit1051
        Assert.False(secondClose.IsCompleted);

        releaseFault.TrySetResult();
        await secondClose.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

        Assert.True(teardown.IsTeardownComplete);
        Assert.Equal(["drain-faulting", "dispose-ui", "dispose-archive", "dispose-coordinators"], events);

#pragma warning disable xUnit1051
        await teardown.CloseAsync(showProgressBar: false, CancellationToken.None)
            .WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
#pragma warning restore xUnit1051
    }

    [Fact]
    public async Task ArchiveEditor_CloseArchiveEditorAsync_RunsFinalizeFormCloseOnUiContextAfterCallerCancelsAndFollowUpCompletes()
    {
        using var uiContext = new DedicatedUiSynchronizationContext();
        using var runner = new AsyncOperationRunner();
        using var callerCts = new CancellationTokenSource();
        var events = new List<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWorker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finalizeCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int disableUiCount = 0;
        int finalizeCount = 0;
        int finalizeThreadId = -1;
        int disposeUiThreadId = -1;

        var editor = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
        var teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation,
            cancelOperations: runner.Cancel,
            cancelAndDrainAsync: runner.CancelAndDrainAsync,
            disposeUiResources: () =>
            {
                disposeUiThreadId = Environment.CurrentManagedThreadId;
                events.Add("dispose-ui");
            },
            disposeArchiveAndSubscriptions: _ => events.Add("dispose-archive"),
            disposeCoordinators: () => events.Add("dispose-coordinators"));

        void DisableUi()
        {
            Interlocked.Increment(ref disableUiCount);
            events.Add("disable-ui");
        }

        void FinalizeFormClose()
        {
            finalizeThreadId = Environment.CurrentManagedThreadId;
            Interlocked.Increment(ref finalizeCount);
            events.Add("finalize-form-close");
            finalizeCompleted.TrySetResult();
        }

        Task activeOp = runner.RunAsync(async (_, ct) =>
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            catch (OperationCanceledException)
            {
                cancelObserved.TrySetResult();
                await releaseWorker.Task;
                events.Add("worker-finished");
                throw;
            }
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

        Task firstClose = await uiContext.InvokeAsync(() =>
            editor.CloseArchiveEditorCoreAsync(teardown, DisableUi, FinalizeFormClose, callerCts.Token));

        await cancelObserved.Task.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

        callerCts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstClose);

        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(1, disableUiCount);
        Assert.Equal(0, finalizeCount);
        Assert.False(teardown.IsTeardownComplete);
        Assert.Equal(["disable-ui"], events);

        Task followUpClose = await uiContext.InvokeAsync(() =>
#pragma warning disable xUnit1051
            editor.CloseArchiveEditorCoreAsync(teardown, DisableUi, FinalizeFormClose, CancellationToken.None));
#pragma warning restore xUnit1051
        Assert.False(followUpClose.IsCompleted);

        releaseWorker.TrySetResult();
        await followUpClose.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
        await finalizeCompleted.Task.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => activeOp);

        Assert.True(teardown.IsTeardownComplete);
        Assert.Equal(1, disableUiCount);
        Assert.Equal(1, finalizeCount);
        Assert.Equal(uiContext.ThreadId, disposeUiThreadId);
        Assert.Equal(uiContext.ThreadId, finalizeThreadId);
        Assert.Equal(
            ["disable-ui", "worker-finished", "dispose-ui", "dispose-archive", "dispose-coordinators", "finalize-form-close"],
            events);

        Task postCompleteClose = await uiContext.InvokeAsync(() =>
#pragma warning disable xUnit1051
            editor.CloseArchiveEditorCoreAsync(teardown, DisableUi, FinalizeFormClose, CancellationToken.None));
#pragma warning restore xUnit1051
        await postCompleteClose.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
        Assert.Equal(1, disableUiCount);
        Assert.Equal(1, finalizeCount);
    }

    [Fact]
    public async Task ArchiveEditor_CloseArchiveEditorAsync_PreCanceledCallerStillDrainsAndFinalizesInBackground()
    {
        using var runner = new AsyncOperationRunner();
        using var preCanceledCts = new CancellationTokenSource();
        preCanceledCts.Cancel();
        var events = new List<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWorker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var editor = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
        var teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation,
            cancelOperations: runner.Cancel,
            cancelAndDrainAsync: runner.CancelAndDrainAsync,
            disposeUiResources: () => events.Add("dispose-ui"),
            disposeArchiveAndSubscriptions: _ => events.Add("dispose-archive"),
            disposeCoordinators: () => events.Add("dispose-coordinators"));

        Task activeOp = runner.RunAsync(async (_, ct) =>
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
            catch (OperationCanceledException)
            {
                cancelObserved.TrySetResult();
                await releaseWorker.Task;
                events.Add("worker-finished");
                throw;
            }
        }, cancellationToken: TestContext.Current.CancellationToken);

        await started.Task.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

        Task firstClose = editor.CloseArchiveEditorCoreAsync(
            teardown,
            () => events.Add("disable-ui"),
            () => events.Add("finalize-form-close"),
            preCanceledCts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstClose);
        await cancelObserved.Task.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
        Assert.False(teardown.IsTeardownComplete);

#pragma warning disable xUnit1051
        Task followUpClose = editor.CloseArchiveEditorCoreAsync(
            teardown,
            () => events.Add("disable-ui"),
            () => events.Add("finalize-form-close"),
            CancellationToken.None);
#pragma warning restore xUnit1051

        releaseWorker.TrySetResult();
        await followUpClose.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => activeOp);

        Assert.True(teardown.IsTeardownComplete);
        Assert.Equal(
            ["disable-ui", "worker-finished", "dispose-ui", "dispose-archive", "dispose-coordinators", "finalize-form-close"],
            events);
    }
}
