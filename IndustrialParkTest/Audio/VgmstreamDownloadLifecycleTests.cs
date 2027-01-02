using IndustrialPark;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.Audio;

public class VgmstreamDownloadLifecycleTests
{
    private sealed class FakeProgressHost(Func<bool> isDisposed, Action<bool> setEnabled) : IAsyncProgressHost
    {
        public bool IsDisposed => isDisposed();
        public void SetEnabled(bool enabled) => setEnabled(enabled);
    }

    private sealed class FakeProgressDialog : IProgressDialog
    {
        private readonly CancellationTokenSource cts = new();

        public event EventHandler CancelRequested;
        public CancellationToken CancellationToken => cts.Token;
        public bool IsDisposed { get; private set; }

        public IProgress<OperationProgress> CreateProgress() => new Progress<OperationProgress>(_ => { });
        public void ReportProgress(OperationProgress progress) { }
        public void Show() { }
        public void Close() { }

        public void RequestCancel()
        {
            cts.Cancel();
            CancelRequested?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            IsDisposed = true;
            cts.Dispose();
        }
    }

    private sealed class FakeProgressDialogFactory(Func<FakeProgressDialog> create = null) : IProgressDialogFactory
    {
        public IProgressDialog Create(string title, bool cancellable) =>
            create?.Invoke() ?? new FakeProgressDialog();
    }

    private sealed class BlockingUiSynchronizationContext : SynchronizationContext
    {
        public int PostCount { get; private set; }

        public override void Post(SendOrPostCallback d, object state)
        {
            PostCount++;
            // Simulate a blocked UI message pump that cannot process posted continuations
            // while synchronous OnFormClosed teardown is running on the UI thread.
        }

        public override void Send(SendOrPostCallback d, object state)
        {
            throw new InvalidOperationException("Synchronous Send to blocked UI context would deadlock.");
        }
    }

    [Fact]
    public async Task RunUpdateCheckAsync_RejectsDownloadWhenShutdownRequestedOrClosing()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        coordinator.CancelShutdown();

        int started = 0;
        WorkspaceActionStatus status = await coordinator.RunUpdateCheckAsync(_ =>
        {
            Interlocked.Increment(ref started);
            return Task.CompletedTask;
        });

        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, status);
        Assert.Equal(0, Volatile.Read(ref started));

        using var closingCoordinator = new MainFormAsyncLifecycleCoordinator();
        closingCoordinator.MarkClosing();

        WorkspaceActionStatus closingStatus = await closingCoordinator.RunUpdateCheckAsync(_ =>
        {
            Interlocked.Increment(ref started);
            return Task.CompletedTask;
        });

        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, closingStatus);
        Assert.Equal(0, Volatile.Read(ref started));
    }

    [Fact]
    public async Task CancelShutdown_CancelsActiveDownloadTrackedByDownloadRunner()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observedCancel = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<WorkspaceActionStatus> runTask = coordinator.RunUpdateCheckAsync(async ct =>
        {
            using var progressCoordinator = new AsyncProgressCoordinator(
                sharedRunner: coordinator.DownloadRunner);

            AsyncProgressResult<bool> result = await progressCoordinator.RunAsync(
                "Downloading vgmstream",
                async (_, downloadCt) =>
                {
                    entered.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, downloadCt).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        observedCancel.TrySetResult();
                        throw;
                    }
                },
                cancellationToken: ct);

            Assert.True(result.Canceled);
        });

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(coordinator.DownloadRunner.HasActiveOperation);

        coordinator.CancelShutdown();

        await observedCancel.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        WorkspaceActionStatus status = await runTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(WorkspaceActionStatus.Completed, status);
        Assert.False(coordinator.DownloadRunner.HasActiveOperation);
    }

    [Fact]
    public async Task DrainDownloadsAndDisposeVgmstream_DrainsActiveDownloadBeforeDisposingVgmstream()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = new List<string>();
        var eventsLock = new object();

        void Record(string name)
        {
            lock (eventsLock)
                events.Add(name);
        }

        Task downloadTask = coordinator.DownloadRunner.RunAsync(async (_, downloadCt) =>
        {
            entered.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, downloadCt).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await Task.Delay(30, TestContext.Current.CancellationToken).ConfigureAwait(false);
                Record("download-finished");
                throw;
            }
        }, cancellationToken: TestContext.Current.CancellationToken);

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        MainForm.DrainDownloadsAndDisposeVgmstream(
            coordinator,
            disposeVgmstream: () => Record("vgmstream-disposed"),
            timeout: TimeSpan.FromSeconds(5));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => downloadTask);

        Assert.Equal(["download-finished", "vgmstream-disposed"], events);
        Assert.False(coordinator.DownloadRunner.HasActiveOperation);
    }

    [Fact]
    public async Task DrainDownloadsAndDisposeVgmstream_CompletesWithoutDeadlockUnderBlockedUiSyncContext()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task downloadTask = coordinator.DownloadRunner.RunAsync(async (_, downloadCt) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, downloadCt).ConfigureAwait(false);
        }, cancellationToken: TestContext.Current.CancellationToken);

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        bool disposed = false;
        var blockedContext = new BlockingUiSynchronizationContext();
        SynchronizationContext previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(blockedContext);
        try
        {
            MainForm.DrainDownloadsAndDisposeVgmstream(
                coordinator,
                disposeVgmstream: () => disposed = true,
                timeout: TimeSpan.FromSeconds(5));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => downloadTask);
        Assert.True(disposed);
        Assert.Equal(0, blockedContext.PostCount);
    }

    [Fact]
    public async Task DrainDownloadsAndDisposeVgmstream_BoundedTimeoutStillDisposesWhenDownloadIgnoresCancellation()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task stalledDownload = coordinator.DownloadRunner.RunAsync(async (_, _) =>
        {
            entered.TrySetResult();
            await releaseStalled.Task.ConfigureAwait(false);
        }, cancellationToken: TestContext.Current.CancellationToken);

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        bool disposed = false;
        bool drained = false;

        MainForm.DrainDownloadsAndDisposeVgmstream(
            coordinator,
            disposeVgmstream: () =>
            {
                disposed = true;
                drained = !coordinator.DownloadRunner.HasActiveOperation;
            },
            timeout: TimeSpan.FromMilliseconds(50));

        Assert.True(disposed);
        Assert.False(drained);

        releaseStalled.TrySetResult();
        await stalledDownload.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(coordinator.DownloadRunner.HasActiveOperation);
    }

    [Fact]
    public async Task CancelAndDrainDownloadsAsync_ReturnsFalseOnTimeoutAndThrowsOnNegativeTimeout()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => coordinator.CancelAndDrainDownloadsAsync(TimeSpan.FromMilliseconds(-1), TestContext.Current.CancellationToken));

        Assert.True(await coordinator.CancelAndDrainDownloadsAsync(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken));

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task stalledDownload = coordinator.DownloadRunner.RunAsync(async (_, _) =>
        {
            entered.TrySetResult();
            await releaseStalled.Task.ConfigureAwait(false);
        }, cancellationToken: TestContext.Current.CancellationToken);

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        bool drained = await coordinator.CancelAndDrainDownloadsAsync(
            TimeSpan.FromMilliseconds(40),
            TestContext.Current.CancellationToken);

        Assert.False(drained);

        releaseStalled.TrySetResult();
        await stalledDownload.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task DownloadCallbacks_SuppressSuccessErrorAndSetEnabledDuringShutdownOrDisposal()
    {
        using var shutdownCoordinator = new MainFormAsyncLifecycleCoordinator();
        var enabledTransitions = new List<bool>();
        int successShown = 0;
        int errorShown = 0;

        await shutdownCoordinator.RunUpdateCheckAsync(async ct =>
        {
            bool CanUpdateUi() => MainForm.CanUpdateDownloadUi(
                isDisposed: false,
                isDisposing: false,
                isShutdownRequested: shutdownCoordinator.IsShutdownRequested,
                cancellationToken: ct);

            using var progressCoordinator = new AsyncProgressCoordinator(
                host: new FakeProgressHost(() => false, enabled =>
                {
                    if (CanUpdateUi())
                        enabledTransitions.Add(enabled);
                }),
                sharedRunner: shutdownCoordinator.DownloadRunner);

            await progressCoordinator.RunAsync(
                "Downloading vgmstream",
                (_, _) =>
                {
                    shutdownCoordinator.CancelShutdown();
                    return Task.CompletedTask;
                },
                cancellationToken: ct,
                onSuccess: () =>
                {
                    if (CanUpdateUi())
                        successShown++;
                },
                onError: _ =>
                {
                    if (CanUpdateUi())
                        errorShown++;
                });
        });

        Assert.Equal([false], enabledTransitions);
        Assert.Equal(0, successShown);
        Assert.Equal(0, errorShown);

        using var errorCoordinator = new MainFormAsyncLifecycleCoordinator();
        bool disposed = false;
        int disposedErrorShown = 0;
        var disposedTransitions = new List<bool>();

        await errorCoordinator.RunUpdateCheckAsync(async ct =>
        {
            bool CanUpdateUi() => MainForm.CanUpdateDownloadUi(
                isDisposed: disposed,
                isDisposing: false,
                isShutdownRequested: errorCoordinator.IsShutdownRequested,
                cancellationToken: ct);

            using var progressCoordinator = new AsyncProgressCoordinator(
                host: new FakeProgressHost(() => disposed, enabled =>
                {
                    if (CanUpdateUi())
                        disposedTransitions.Add(enabled);
                }),
                sharedRunner: errorCoordinator.DownloadRunner);

            await progressCoordinator.RunAsync(
                "Downloading vgmstream",
                (_, _) =>
                {
                    disposed = true;
                    throw new InvalidOperationException("network failure during dispose");
                },
                cancellationToken: ct,
                onSuccess: () =>
                {
                    if (CanUpdateUi())
                        successShown++;
                },
                onError: _ =>
                {
                    if (CanUpdateUi())
                        disposedErrorShown++;
                });
        });

        Assert.Equal([false], disposedTransitions);
        Assert.Equal(0, disposedErrorShown);
    }

    [Fact]
    public async Task DownloadCallbacks_NormalSuccessAndUserCancelPreserveInteractiveBehavior()
    {
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        var enabledTransitions = new List<bool>();
        int successShown = 0;
        int errorShown = 0;

        await coordinator.RunUpdateCheckAsync(async ct =>
        {
            bool CanUpdateUi() => MainForm.CanUpdateDownloadUi(
                isDisposed: false,
                isDisposing: false,
                isShutdownRequested: coordinator.IsShutdownRequested,
                cancellationToken: ct);

            using var progressCoordinator = new AsyncProgressCoordinator(
                host: new FakeProgressHost(() => false, enabled =>
                {
                    if (CanUpdateUi())
                        enabledTransitions.Add(enabled);
                }),
                sharedRunner: coordinator.DownloadRunner);

            await progressCoordinator.RunAsync(
                "Downloading vgmstream",
                (_, _) => Task.CompletedTask,
                cancellationToken: ct,
                onSuccess: () =>
                {
                    if (CanUpdateUi())
                        successShown++;
                },
                onError: _ =>
                {
                    if (CanUpdateUi())
                        errorShown++;
                });
        });

        Assert.Equal([false, true], enabledTransitions);
        Assert.Equal(1, successShown);
        Assert.Equal(0, errorShown);

        // User cancels via progress dialog (not shutdown): menu item must re-enable and no error dialog shown.
        enabledTransitions.Clear();
        FakeProgressDialog dialog = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<WorkspaceActionStatus> userCancelTask = coordinator.RunUpdateCheckAsync(async ct =>
        {
            bool CanUpdateUi() => MainForm.CanUpdateDownloadUi(
                isDisposed: false,
                isDisposing: false,
                isShutdownRequested: coordinator.IsShutdownRequested,
                cancellationToken: ct);

            using var progressCoordinator = new AsyncProgressCoordinator(
                host: new FakeProgressHost(() => false, enabled =>
                {
                    if (CanUpdateUi())
                        enabledTransitions.Add(enabled);
                }),
                dialogFactory: new FakeProgressDialogFactory(() => dialog = new FakeProgressDialog()),
                sharedRunner: coordinator.DownloadRunner);

            await progressCoordinator.RunAsync(
                "Downloading vgmstream",
                async (_, downloadCt) =>
                {
                    entered.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, downloadCt).ConfigureAwait(false);
                },
                cancellationToken: ct,
                onSuccess: () =>
                {
                    if (CanUpdateUi())
                        successShown++;
                },
                onError: _ =>
                {
                    if (CanUpdateUi())
                        errorShown++;
                });
        });

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        dialog.RequestCancel();

        WorkspaceActionStatus userCancelStatus = await userCancelTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(WorkspaceActionStatus.Completed, userCancelStatus);
        Assert.Equal([false, true], enabledTransitions);
        Assert.Equal(1, successShown);
        Assert.Equal(0, errorShown);
    }

    [Fact]
    public void Dispose_DisposesOwnedDownloadRunner()
    {
        var coordinator = new MainFormAsyncLifecycleCoordinator();
        Assert.False(coordinator.DownloadRunner.IsDisposed);

        coordinator.Dispose();

        Assert.True(coordinator.DownloadRunner.IsDisposed);
    }
}
