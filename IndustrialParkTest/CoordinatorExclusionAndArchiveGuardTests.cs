using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class CoordinatorExclusionAndArchiveGuardTests
{
    private static Archive CreateHeadlessArchive()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private sealed class DedicatedThreadUiDispatcher : IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> queue = new();
        private readonly Thread thread;

        public int ThreadId => thread.ManagedThreadId;

        public DedicatedThreadUiDispatcher()
        {
            thread = new Thread(Pump)
            {
                IsBackground = true,
                Name = "TestUiDispatcher"
            };
            thread.Start();
        }

        public bool TryPost(Action action)
        {
            if (action == null)
                return false;

            try
            {
                queue.Add(action);
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private void Pump()
        {
            foreach (Action work in queue.GetConsumingEnumerable())
                work();
        }

        public void Dispose()
        {
            queue.CompleteAdding();
            thread.Join(TimeSpan.FromSeconds(5));
            queue.Dispose();
        }
    }

    private static (
        AsyncOperationRunner Runner,
        ArchiveEditorTeardownCoordinator Teardown,
        ArchiveIoCoordinator IoCoordinator,
        AsyncProgressOperationHost Host) CreateWiredCoordinators(
        Action<bool> setIoUiInteractive = null,
        Action<bool> setHostUiEnabled = null,
        Action disposeUiResources = null,
        Action<bool> disposeArchive = null,
        Action disposeCoordinators = null,
        Func<Action, bool> tryPostToUiThread = null,
        Action onDeferredArchiveDisposalSkipped = null)
    {
        var runner = new AsyncOperationRunner();
        ArchiveEditorTeardownCoordinator teardown = null;
        ArchiveIoCoordinator ioCoordinator = null;
        AsyncProgressOperationHost host = null;

        teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation || (host?.HasActiveGuardedOperation ?? false),
            cancelOperations: () =>
            {
                host?.Cancel();
                ioCoordinator?.Cancel();
                runner.Cancel();
            },
            cancelAndDrainAsync: ct => Task.WhenAll(
                runner.CancelAndDrainAsync(ct),
                host?.CancelAndDrainAsync(ct) ?? Task.CompletedTask),
            disposeUiResources: disposeUiResources,
            disposeArchiveAndSubscriptions: disposeArchive,
            disposeCoordinators: disposeCoordinators,
            tryPostToUiThread: tryPostToUiThread,
            onDeferredArchiveDisposalSkipped: onDeferredArchiveDisposalSkipped);

        ioCoordinator = new ArchiveIoCoordinator(
            setUiInteractive: setIoUiInteractive,
            sharedRunner: runner,
            isExternalBusy: () => teardown.IsClosing || (host?.HasActiveGuardedOperation ?? false));

        host = new AsyncProgressOperationHost(
            setUiEnabled: setHostUiEnabled,
            sharedRunner: runner,
            isExternalBusy: () => ioCoordinator.IsRunning || teardown.IsClosing);

        return (runner, teardown, ioCoordinator, host);
    }

    [Fact]
    public async Task RunGuardedAsync_BlocksArchiveIoCoordinator_WithoutTogglingIoUiState()
    {
        var ioUiTransitions = new List<bool>();
        var hostUiTransitions = new List<bool>();
        var (runner, _, ioCoordinator, host) = CreateWiredCoordinators(
            setIoUiInteractive: enabled => ioUiTransitions.Add(enabled),
            setHostUiEnabled: enabled => hostUiTransitions.Add(enabled));

        using (runner)
        using (ioCoordinator)
        using (host)
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            Task<AsyncOperationOutcome<int>> guardedTask = host.RunGuardedAsync(async () =>
            {
                started.TrySetResult();
                await release.Task;
                return 123;
            });

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.True(host.HasActiveGuardedOperation);
            Assert.True(host.IsRunning);
            Assert.True(ioCoordinator.IsRunning);

            bool ioWorkCalled = false;
            ArchiveIoOutcome<bool> blockedIo = await ioCoordinator.RunAsync(
                "Concurrent Save",
                (_, _) =>
                {
                    ioWorkCalled = true;
                    return Task.CompletedTask;
                },
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.False(blockedIo.Executed);
            Assert.False(blockedIo.Canceled);
            Assert.Null(blockedIo.Error);
            Assert.False(ioWorkCalled);
            Assert.Empty(ioUiTransitions);

            release.TrySetResult();
            AsyncOperationOutcome<int> guardedOutcome = await guardedTask;

            Assert.True(guardedOutcome.Succeeded);
            Assert.Equal(123, guardedOutcome.Result);
            Assert.Equal([false, true], hostUiTransitions);
            Assert.False(host.HasActiveGuardedOperation);
            Assert.False(host.IsRunning);
            Assert.False(ioCoordinator.IsRunning);

            // Once guarded operation finishes, ArchiveIoCoordinator can execute normally.
            ArchiveIoOutcome<bool> allowedIo = await ioCoordinator.RunAsync(
                "Post-Import Save",
                (_, _) =>
                {
                    ioWorkCalled = true;
                    return Task.CompletedTask;
                },
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(allowedIo.Succeeded);
            Assert.True(ioWorkCalled);
            Assert.Equal([false, true], ioUiTransitions);
        }
    }

    [Fact]
    public async Task IsRunning_ChecksInEitherOrder_DoNotRecurse()
    {
        var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators();

        using (runner)
        using (ioCoordinator)
        using (host)
        {
            // Idle state: both orders return false without recursing.
            Assert.False(ioCoordinator.IsRunning);
            Assert.False(host.IsRunning);
            Assert.False(host.IsRunning);
            Assert.False(ioCoordinator.IsRunning);

            // Guarded operation active: both orders return true without recursing.
            var guardedStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var guardedRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<AsyncOperationOutcome<bool>> guardedTask = host.RunGuardedAsync(async () =>
            {
                guardedStarted.TrySetResult();
                await guardedRelease.Task;
            });

            await guardedStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(host.HasActiveGuardedOperation);
            Assert.True(ioCoordinator.IsRunning);
            Assert.True(host.IsRunning);
            Assert.True(host.IsRunning);
            Assert.True(ioCoordinator.IsRunning);

            guardedRelease.TrySetResult();
            await guardedTask;

            // IO coordinator active: both orders return true while HasActiveGuardedOperation stays false.
            var ioStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var ioRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<ArchiveIoOutcome<bool>> ioTask = ioCoordinator.RunAsync(
                "Active IO",
                async (_, _) =>
                {
                    ioStarted.TrySetResult();
                    await ioRelease.Task;
                },
                cancellationToken: TestContext.Current.CancellationToken);

            await ioStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(host.HasActiveGuardedOperation);
            Assert.True(ioCoordinator.IsRunning);
            Assert.True(host.IsRunning);
            Assert.True(host.IsRunning);
            Assert.True(ioCoordinator.IsRunning);

            ioRelease.TrySetResult();
            await ioTask;

            // Closing state: both orders return true without recursing.
            teardown.BeginClosing();
            Assert.False(host.HasActiveGuardedOperation);
            Assert.True(ioCoordinator.IsRunning);
            Assert.True(host.IsRunning);
            Assert.True(host.IsRunning);
            Assert.True(ioCoordinator.IsRunning);
        }
    }

    [Fact]
    public async Task TeardownCoordinator_CloseAsync_DrainsActiveGuardedOperationBeforeDisposingArchive()
    {
        var events = new List<string>();
        var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators(
            disposeUiResources: () => events.Add("dispose-ui"),
            disposeArchive: _ => events.Add("dispose-archive"),
            disposeCoordinators: () => events.Add("dispose-coordinators"));

        using (runner)
        using (ioCoordinator)
        using (host)
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            Task<AsyncOperationOutcome<bool>> guardedTask = host.RunGuardedAsync(async () =>
            {
                started.TrySetResult();
                await release.Task;
                events.Add("guarded-finished");
            });

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // Verify CloseArchiveEditor's condition detects the guarded operation even though runner is idle.
            Assert.False(runner.HasActiveOperation);
            Assert.True(host.HasActiveGuardedOperation);

            Task closeTask = teardown.CloseAsync(showProgressBar: true, TestContext.Current.CancellationToken);
            Assert.True(teardown.IsClosing);
            Assert.False(closeTask.IsCompleted);
            Assert.Empty(events);

            release.TrySetResult();
            await closeTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            AsyncOperationOutcome<bool> guardedOutcome = await guardedTask;

            Assert.True(guardedOutcome.Succeeded);
            Assert.True(teardown.IsTeardownComplete);
            Assert.Equal(["guarded-finished", "dispose-ui", "dispose-archive", "dispose-coordinators"], events);
        }
    }

    [Fact]
    public async Task TeardownCoordinator_DisposeSynchronously_DefersArchiveDisposalUntilGuardedOperationFinishes()
    {
        using var uiDispatcher = new DedicatedThreadUiDispatcher();
        var events = new List<string>();
        var eventsGate = new object();
        var archiveDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinatorsDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int? archiveDisposeThreadId = null;
        bool? archiveDisposedOnThreadPool = null;
        int skippedCount = 0;

        void RecordEvent(string name)
        {
            lock (eventsGate)
                events.Add(name);
        }

        var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators(
            disposeUiResources: () => RecordEvent("dispose-ui"),
            disposeArchive: _ =>
            {
                archiveDisposeThreadId = Environment.CurrentManagedThreadId;
                archiveDisposedOnThreadPool = Thread.CurrentThread.IsThreadPoolThread;
                RecordEvent("dispose-archive");
                archiveDisposed.TrySetResult();
            },
            disposeCoordinators: () =>
            {
                RecordEvent("dispose-coordinators");
                coordinatorsDisposed.TrySetResult();
            },
            tryPostToUiThread: uiDispatcher.TryPost,
            onDeferredArchiveDisposalSkipped: () => Interlocked.Increment(ref skippedCount));

        using (runner)
        using (ioCoordinator)
        using (host)
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            Task<AsyncOperationOutcome<bool>> guardedTask = host.RunGuardedAsync(async () =>
            {
                started.TrySetResult();
                await release.Task;
                RecordEvent("guarded-finished");
            });

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            teardown.DisposeSynchronously();
            Assert.True(teardown.IsClosing);
            Assert.False(teardown.IsTeardownComplete);
            lock (eventsGate)
                Assert.Equal(["dispose-ui"], events);

            release.TrySetResult();
            await guardedTask;
            await Task.WhenAll(archiveDisposed.Task, coordinatorsDisposed.Task)
                .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.True(teardown.IsTeardownComplete);
            Assert.False(teardown.DeferredArchiveDisposalSkipped);
            Assert.Equal(0, skippedCount);
            Assert.Equal(uiDispatcher.ThreadId, archiveDisposeThreadId);
            Assert.False(archiveDisposedOnThreadPool);
            lock (eventsGate)
            {
                Assert.Equal(4, events.Count);
                Assert.Equal("dispose-ui", events[0]);
                Assert.Equal("guarded-finished", events[1]);
                Assert.Contains("dispose-archive", events);
                Assert.Contains("dispose-coordinators", events);
            }
        }
    }

    [Fact]
    public async Task AsyncProgressOperationHost_CancelAndDrainAsync_RespectsCancellationTokenForGuardedOperation()
    {
        using var host = new AsyncProgressOperationHost();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<AsyncOperationOutcome<bool>> guardedTask = host.RunGuardedAsync(async () =>
        {
            started.TrySetResult();
            await release.Task;
        });

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        using var cts = new CancellationTokenSource();
        Task drainTask = host.CancelAndDrainAsync(cts.Token);
        Assert.False(drainTask.IsCompleted);

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => drainTask);

        release.TrySetResult();
        await guardedTask;
        await host.CancelAndDrainAsync(TestContext.Current.CancellationToken);
        Assert.False(host.HasActiveGuardedOperation);
    }

    [Fact]
    public void ArchiveEditorAsyncGuard_CanContinue_EnforcesExpectedArchiveIdentity()
    {
        var originalArchive = new object();
        var replacementArchive = new object();

        // Matching archive identity succeeds when editor is alive and not closing.
        Assert.True(ArchiveEditorAsyncGuard.CanContinue(
            isDisposed: false,
            disposing: false,
            isClosing: false,
            requireArchive: true,
            archive: originalArchive,
            expectedArchive: originalArchive));

        // Replaced archive identity is rejected even when archive is non-null.
        Assert.False(ArchiveEditorAsyncGuard.CanContinue(
            isDisposed: false,
            disposing: false,
            isClosing: false,
            requireArchive: true,
            archive: replacementArchive,
            expectedArchive: originalArchive));

        // Null current archive is rejected when an expectedArchive is provided.
        Assert.False(ArchiveEditorAsyncGuard.CanContinue(
            isDisposed: false,
            disposing: false,
            isClosing: false,
            requireArchive: false,
            archive: null,
            expectedArchive: originalArchive));

        // Lifecycle teardown states still reject even when archive identity matches.
        Assert.False(ArchiveEditorAsyncGuard.CanContinue(
            isDisposed: true,
            disposing: false,
            isClosing: false,
            requireArchive: true,
            archive: originalArchive,
            expectedArchive: originalArchive));
        Assert.False(ArchiveEditorAsyncGuard.CanContinue(
            isDisposed: false,
            disposing: true,
            isClosing: false,
            requireArchive: true,
            archive: originalArchive,
            expectedArchive: originalArchive));
        Assert.False(ArchiveEditorAsyncGuard.CanContinue(
            isDisposed: false,
            disposing: false,
            isClosing: true,
            requireArchive: true,
            archive: originalArchive,
            expectedArchive: originalArchive));

        // Busy state rejects via both CanContinue(..., isBusy: true) and CanContinueWhenIdle.
        Assert.False(ArchiveEditorAsyncGuard.CanContinue(
            isDisposed: false,
            disposing: false,
            isClosing: false,
            requireArchive: true,
            archive: originalArchive,
            expectedArchive: originalArchive,
            isBusy: true));
        Assert.False(ArchiveEditorAsyncGuard.CanContinueWhenIdle(
            isBusy: true,
            isDisposed: false,
            disposing: false,
            isClosing: false,
            requireArchive: true,
            archive: originalArchive,
            expectedArchive: originalArchive));
        Assert.True(ArchiveEditorAsyncGuard.CanContinueWhenIdle(
            isBusy: false,
            isDisposed: false,
            disposing: false,
            isClosing: false,
            requireArchive: true,
            archive: originalArchive,
            expectedArchive: originalArchive));
        Assert.False(ArchiveEditorAsyncGuard.CanContinueWhenIdle(
            isBusy: false,
            isDisposed: false,
            disposing: false,
            isClosing: false,
            requireArchive: true,
            archive: replacementArchive,
            expectedArchive: originalArchive));
    }

    [Fact]
    public void BuildCollTree_ApplyBuiltCollisionTrees_SkipsRemovedAndReplacedModels()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            byte[] liveOriginal = [0x01, 0x02, 0x03];
            byte[] removedOriginal = [0x04, 0x05, 0x06];
            byte[] replacedOldOriginal = [0x07, 0x08, 0x09];
            byte[] replacementOriginal = [0x0A, 0x0B, 0x0C];

            byte[] liveBuilt = [0xAA, 0xBB, 0xCC];
            byte[] removedBuilt = [0xDD, 0xEE, 0xFF];
            byte[] replacedOldBuilt = [0x11, 0x22, 0x33];

            var liveModel = new AssetMODL("LIVE_MODL", (byte[])liveOriginal.Clone()) { assetID = 0x11110001u };
            var removedModel = new AssetMODL("REMOVED_MODL", (byte[])removedOriginal.Clone()) { assetID = 0x11110002u };
            var replacedOldModel = new AssetMODL("REPLACED_MODL", (byte[])replacedOldOriginal.Clone()) { assetID = 0x11110003u };

            archive.AddNewAsset(liveModel, 0);
            archive.AddNewAsset(removedModel, 0);
            archive.AddNewAsset(replacedOldModel, 0);

            var builtResults = new List<(AssetMODL Asset, byte[] Data)>
            {
                (liveModel, liveBuilt),
                (removedModel, removedBuilt),
                (replacedOldModel, replacedOldBuilt),
            };

            // Simulate user deleting one model and replacing another while BuildCollTree was awaiting.
            archive.RemoveAsset(removedModel.assetID);
            archive.RemoveAsset(replacedOldModel.assetID);
            var replacementModel = new AssetMODL("REPLACED_MODL", (byte[])replacementOriginal.Clone()) { assetID = 0x11110003u };
            archive.AddNewAsset(replacementModel, 0);

            List<AssetMODL> applied = ArchiveEditor.ApplyBuiltCollisionTrees(archive, builtResults);

            Assert.Single(applied);
            Assert.Same(liveModel, applied[0]);
            Assert.Equal(liveBuilt, liveModel.Data);
            Assert.Equal(removedOriginal, removedModel.Data);
            Assert.Equal(replacedOldOriginal, replacedOldModel.Data);
            Assert.Equal(replacementOriginal, replacementModel.Data);
        }
        finally
        {
            archive.Dispose();
        }
    }

    private static (
        AsyncOperationRunner Runner,
        ArchiveEditorTeardownCoordinator Teardown,
        AsyncProgressOperationHost Host) CreateSingleHostCoordinators(
        Action<bool> setHostUiEnabled = null,
        Action disposeUiResources = null,
        Action<bool> disposeArchive = null,
        Action disposeCoordinators = null)
    {
        var runner = new AsyncOperationRunner();
        ArchiveEditorTeardownCoordinator teardown = null;
        AsyncProgressOperationHost host = null;

        teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation || (host?.HasActiveGuardedOperation ?? false),
            cancelOperations: () =>
            {
                host?.Cancel();
                runner.Cancel();
            },
            cancelAndDrainAsync: ct => Task.WhenAll(
                runner.CancelAndDrainAsync(ct),
                host?.CancelAndDrainAsync(ct) ?? Task.CompletedTask),
            disposeUiResources: disposeUiResources,
            disposeArchiveAndSubscriptions: disposeArchive,
            disposeCoordinators: disposeCoordinators);

        host = new AsyncProgressOperationHost(
            setUiEnabled: setHostUiEnabled,
            sharedRunner: runner,
            isExternalBusy: () => teardown.IsClosing);

        return (runner, teardown, host);
    }

    [Fact]
    public async Task SingleHost_RunGuardedAndRunWithProgress_AreMutuallyExclusiveWithoutSpuriousUiToggles()
    {
        var uiTransitions = new List<bool>();
        var (runner, _, host) = CreateSingleHostCoordinators(
            setHostUiEnabled: enabled => uiTransitions.Add(enabled));

        using (runner)
        using (host)
        {
            // 1) Guarded operation blocks progress operation.
            var guardedStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var guardedRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            Task<AsyncOperationOutcome<int>> guardedTask = host.RunGuardedAsync(async () =>
            {
                guardedStarted.TrySetResult();
                await guardedRelease.Task;
                return 7;
            });

            await guardedStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(host.HasActiveGuardedOperation);
            Assert.True(host.IsRunning);

            bool progressWorkCalled = false;
            AsyncOperationOutcome<bool> blockedProgress = await host.RunWithProgressAsync(
                "Blocked Save",
                (_, _) =>
                {
                    progressWorkCalled = true;
                    return Task.CompletedTask;
                },
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.False(blockedProgress.Executed);
            Assert.False(blockedProgress.Canceled);
            Assert.Null(blockedProgress.Error);
            Assert.False(progressWorkCalled);
            Assert.Equal([false], uiTransitions);

            guardedRelease.TrySetResult();
            AsyncOperationOutcome<int> guardedOutcome = await guardedTask;
            Assert.True(guardedOutcome.Succeeded);
            Assert.Equal(7, guardedOutcome.Result);
            Assert.Equal([false, true], uiTransitions);

            // 2) Progress operation blocks guarded operation.
            uiTransitions.Clear();
            var progressStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var progressRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            Task<AsyncOperationOutcome<bool>> progressTask = host.RunWithProgressAsync(
                "Active Export",
                async (_, _) =>
                {
                    progressStarted.TrySetResult();
                    await progressRelease.Task;
                },
                cancellationToken: TestContext.Current.CancellationToken);

            await progressStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(host.HasActiveGuardedOperation);
            Assert.True(host.IsRunning);

            bool guardedWorkCalled = false;
            AsyncOperationOutcome<bool> blockedGuarded = await host.RunGuardedAsync(() =>
            {
                guardedWorkCalled = true;
                return Task.CompletedTask;
            });

            Assert.False(blockedGuarded.Executed);
            Assert.False(blockedGuarded.Canceled);
            Assert.Null(blockedGuarded.Error);
            Assert.False(guardedWorkCalled);
            Assert.Equal([false], uiTransitions);

            progressRelease.TrySetResult();
            AsyncOperationOutcome<bool> progressOutcome = await progressTask;
            Assert.True(progressOutcome.Succeeded);
            Assert.Equal([false, true], uiTransitions);
            Assert.False(host.IsRunning);
        }
    }

    [Fact]
    public async Task SingleHost_TeardownClosing_RejectsNewOperationsAndDrainsActiveProgressWork()
    {
        var events = new List<string>();
        var uiTransitions = new List<bool>();
        var (runner, teardown, host) = CreateSingleHostCoordinators(
            setHostUiEnabled: enabled => uiTransitions.Add(enabled),
            disposeUiResources: () => events.Add("dispose-ui"),
            disposeArchive: _ => events.Add("dispose-archive"),
            disposeCoordinators: () => events.Add("dispose-coordinators"));

        using (runner)
        using (host)
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var allowFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            Task<AsyncOperationOutcome<bool>> activeProgress = host.RunWithProgressAsync(
                "Exporting Raw Sounds",
                async (_, ct) =>
                {
                    started.TrySetResult();
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(30), ct);
                    }
                    finally
                    {
                        await allowFinish.Task;
                        events.Add("progress-finished");
                    }
                },
                cancellable: true,
                cancellationToken: TestContext.Current.CancellationToken);

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Task closeTask = teardown.CloseAsync(showProgressBar: false, TestContext.Current.CancellationToken);
            Assert.True(teardown.IsClosing);
            Assert.True(host.IsRunning);
            Assert.False(closeTask.IsCompleted);

            AsyncOperationOutcome<bool> rejectedProgress = await host.RunWithProgressAsync(
                "Rejected Save",
                (_, _) => Task.CompletedTask,
                cancellationToken: TestContext.Current.CancellationToken);
            AsyncOperationOutcome<bool> rejectedGuarded = await host.RunGuardedAsync(() => Task.CompletedTask);

            Assert.False(rejectedProgress.Executed);
            Assert.False(rejectedGuarded.Executed);

            allowFinish.TrySetResult();
            await closeTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            AsyncOperationOutcome<bool> activeOutcome = await activeProgress;

            Assert.True(activeOutcome.Canceled);
            Assert.True(teardown.IsTeardownComplete);
            Assert.Equal(["progress-finished", "dispose-ui", "dispose-archive", "dispose-coordinators"], events);

            // After closing, new operations remain blocked without toggling UI state.
            uiTransitions.Clear();
            Assert.True(host.IsRunning);
            Assert.False((await host.RunWithProgressAsync("Post-Close", (_, _) => Task.CompletedTask, cancellationToken: TestContext.Current.CancellationToken)).Executed);
            Assert.False((await host.RunGuardedAsync(() => Task.CompletedTask)).Executed);
            Assert.Empty(uiTransitions);
        }
    }

    [Fact]
    public void ArchiveEditorAsyncGuard_TryPromptWithArchiveGuard_EnforcesPreAndPostDialogInvariants()
    {
        var originalArchive = new object();
        var replacementArchive = new object();
        object currentArchive = originalArchive;
        bool isBusy = false;
        bool isDisposed = false;
        bool isDisposing = false;
        bool isClosing = false;
        bool dialogCalled = false;

        // Happy path: matching archive identity and live editor state.
        Assert.True(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: archive =>
            {
                dialogCalled = true;
                Assert.Same(originalArchive, archive);
                return (true, "C:\\out\\export.txd");
            },
            out object capturedArchive,
            out string selectedPath));
        Assert.True(dialogCalled);
        Assert.Same(originalArchive, capturedArchive);
        Assert.Equal("C:\\out\\export.txd", selectedPath);

        // Busy before dialog: skips dialog completely.
        dialogCalled = false;
        isBusy = true;
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ =>
            {
                dialogCalled = true;
                return (true, "ignored");
            },
            out capturedArchive,
            out selectedPath));
        Assert.False(dialogCalled);
        Assert.Null(capturedArchive);
        Assert.Null(selectedPath);
        isBusy = false;

        // Pre-dialog null archive: skips dialog completely.
        currentArchive = null;
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ =>
            {
                dialogCalled = true;
                return (true, "ignored");
            },
            out _,
            out _));
        Assert.False(dialogCalled);
        currentArchive = originalArchive;

        // Dialog canceled by user: returns false.
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ => (false, (string)null),
            out capturedArchive,
            out selectedPath));
        Assert.Null(capturedArchive);
        Assert.Null(selectedPath);

        // Archive replaced while modal dialog is open: rejected immediately after dialog returns.
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ =>
            {
                currentArchive = replacementArchive;
                return (true, "C:\\out\\stale.txd");
            },
            out capturedArchive,
            out selectedPath));
        Assert.Null(capturedArchive);
        Assert.Null(selectedPath);
        currentArchive = originalArchive;

        // Archive cleared to null while modal dialog is open: rejected.
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ =>
            {
                currentArchive = null;
                return (true, "C:\\out\\null.txd");
            },
            out _,
            out _));
        currentArchive = originalArchive;

        // Editor starts closing while modal dialog is open: rejected.
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ =>
            {
                isClosing = true;
                return (true, "C:\\out\\closing.txd");
            },
            out _,
            out _));
        isClosing = false;

        // Editor starts disposing while modal dialog is open: rejected.
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ =>
            {
                isDisposing = true;
                return (true, "C:\\out\\disposing.txd");
            },
            out _,
            out _));
        isDisposing = false;

        // Editor disposed while modal dialog is open: rejected.
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ =>
            {
                isDisposed = true;
                return (true, "C:\\out\\disposed.txd");
            },
            out _,
            out _));
    }

    [Fact]
    public async Task ArchiveEditorAsyncGuard_RunGuardedHandlerAsync_CompletesNormallyAndRejectsWhenBusyOrCannotContinue()
    {
        bool isBusy = false;
        bool canContinue = true;
        int executions = 0;
        var reportedErrors = new List<Exception>();

        // Normal completion
        bool completed = await ArchiveEditorAsyncGuard.RunGuardedHandlerAsync(
            isBusy: () => isBusy,
            canContinue: () => canContinue,
            action: async () =>
            {
                await Task.Yield();
                executions++;
            },
            onError: reportedErrors.Add,
            isClosingOrDisposed: () => false);

        Assert.True(completed);
        Assert.Equal(1, executions);
        Assert.Empty(reportedErrors);

        // Busy rejection
        isBusy = true;
        bool busyResult = await ArchiveEditorAsyncGuard.RunGuardedHandlerAsync(
            isBusy: () => isBusy,
            canContinue: () => canContinue,
            action: () =>
            {
                executions++;
                return Task.CompletedTask;
            },
            onError: reportedErrors.Add,
            isClosingOrDisposed: () => false);

        Assert.False(busyResult);
        Assert.Equal(1, executions);
        Assert.Empty(reportedErrors);
        isBusy = false;

        // canContinue false on entry
        canContinue = false;
        bool cannotContinueResult = await ArchiveEditorAsyncGuard.RunGuardedHandlerAsync(
            isBusy: () => isBusy,
            canContinue: () => canContinue,
            action: () =>
            {
                executions++;
                return Task.CompletedTask;
            },
            onError: reportedErrors.Add,
            isClosingOrDisposed: () => false);

        Assert.False(cannotContinueResult);
        Assert.Equal(1, executions);
        Assert.Empty(reportedErrors);

        // Null action
        canContinue = true;
        Assert.False(await ArchiveEditorAsyncGuard.RunGuardedHandlerAsync(
            isBusy: () => false,
            canContinue: () => true,
            action: null,
            onError: reportedErrors.Add));
        Assert.Empty(reportedErrors);
    }

    [Fact]
    public async Task ArchiveEditorAsyncGuard_RunGuardedHandlerAsync_HandlesCancellationDisposalAndGeneralErrors()
    {
        var reportedErrors = new List<Exception>();
        bool isClosingOrDisposed = false;

        // OperationCanceledException is swallowed without invoking onError.
        bool canceledResult = await ArchiveEditorAsyncGuard.RunGuardedHandlerAsync(
            isBusy: () => false,
            canContinue: () => true,
            action: () => Task.FromException(new OperationCanceledException("User canceled")),
            onError: reportedErrors.Add,
            isClosingOrDisposed: () => isClosingOrDisposed);

        Assert.False(canceledResult);
        Assert.Empty(reportedErrors);

        // ObjectDisposedException is suppressed when editor is closing or disposed.
        bool disposedSuppressedResult = await ArchiveEditorAsyncGuard.RunGuardedHandlerAsync(
            isBusy: () => false,
            canContinue: () => true,
            action: () =>
            {
                isClosingOrDisposed = true;
                throw new ObjectDisposedException("ArchiveEditor");
            },
            onError: reportedErrors.Add,
            isClosingOrDisposed: () => isClosingOrDisposed);

        Assert.False(disposedSuppressedResult);
        Assert.Empty(reportedErrors);

        // ObjectDisposedException is routed to onError when editor remains alive.
        isClosingOrDisposed = false;
        bool disposedWhileAliveResult = await ArchiveEditorAsyncGuard.RunGuardedHandlerAsync(
            isBusy: () => false,
            canContinue: () => true,
            action: () => throw new ObjectDisposedException("MemoryStream"),
            onError: reportedErrors.Add,
            isClosingOrDisposed: () => isClosingOrDisposed);

        Assert.False(disposedWhileAliveResult);
        Exception disposedEx = Assert.Single(reportedErrors);
        Assert.IsType<ObjectDisposedException>(disposedEx);
        reportedErrors.Clear();

        // General exception is routed to onError when editor remains alive.
        var expectedFailure = new InvalidOperationException("Snapshot capture failed");
        bool generalErrorResult = await ArchiveEditorAsyncGuard.RunGuardedHandlerAsync(
            isBusy: () => false,
            canContinue: () => true,
            action: async () =>
            {
                await Task.Yield();
                throw expectedFailure;
            },
            onError: reportedErrors.Add,
            isClosingOrDisposed: () => isClosingOrDisposed);

        Assert.False(generalErrorResult);
        Assert.Same(expectedFailure, Assert.Single(reportedErrors));
        reportedErrors.Clear();

        // General exception is suppressed when editor is closing/disposed during execution.
        bool generalErrorWhileClosingResult = await ArchiveEditorAsyncGuard.RunGuardedHandlerAsync(
            isBusy: () => false,
            canContinue: () => true,
            action: () =>
            {
                isClosingOrDisposed = true;
                throw new InvalidOperationException("Teardown race");
            },
            onError: reportedErrors.Add,
            isClosingOrDisposed: () => isClosingOrDisposed);

        Assert.False(generalErrorWhileClosingResult);
        Assert.Empty(reportedErrors);
    }

    [Fact]
    public async Task ArchiveEditorAsyncGuard_RunGuardedHandlerAsync_AllowsNestedRunWithProgressAsyncWithoutSelfBlocking()
    {
        var uiTransitions = new List<bool>();
        var reportedErrors = new List<Exception>();
        var (runner, _, host) = CreateSingleHostCoordinators(
            setHostUiEnabled: enabled => uiTransitions.Add(enabled));

        using (runner)
        using (host)
        {
            bool preProgressUiWasUntouched = false;
            int stage1Result = 0;
            int stage2Result = 0;

            bool completed = await ArchiveEditorAsyncGuard.RunGuardedHandlerAsync(
                isBusy: () => host.IsRunning,
                canContinue: () => true,
                action: async () =>
                {
                    // Outer guard must not acquire host gate or disable UI before modal dialogs / progress stages.
                    preProgressUiWasUntouched = !host.HasActiveGuardedOperation && !host.IsRunning && uiTransitions.Count == 0;

                    AsyncOperationOutcome<int> first = await host.RunWithProgressAsync(
                        "Stage 1",
                        (_, _) => Task.FromResult(21),
                        cancellationToken: TestContext.Current.CancellationToken);
                    Assert.True(first.Succeeded);
                    stage1Result = first.Result;

                    AsyncOperationOutcome<int> second = await host.RunWithProgressAsync(
                        "Stage 2",
                        (_, _) => Task.FromResult(first.Result * 2),
                        cancellationToken: TestContext.Current.CancellationToken);
                    Assert.True(second.Succeeded);
                    stage2Result = second.Result;
                },
                onError: reportedErrors.Add,
                isClosingOrDisposed: () => false);

            Assert.True(completed);
            Assert.True(preProgressUiWasUntouched);
            Assert.Equal(21, stage1Result);
            Assert.Equal(42, stage2Result);
            Assert.Equal([false, true, false, true], uiTransitions);
            Assert.False(host.IsRunning);
            Assert.Empty(reportedErrors);
        }
    }

    [Fact]
    public void ArchiveEditorAsyncGuard_TryPromptWithArchiveGuard_MultiStep_EnforcesArchiveIdentityAcrossAllPrompts()
    {
        var originalArchive = new object();
        var replacementArchive = new object();
        object currentArchive = originalArchive;
        bool isBusy = false;
        bool isDisposed = false;
        bool isDisposing = false;
        bool isClosing = false;
        bool secondPromptCalled = false;

        // 1) Happy path with two value-producing prompts.
        Assert.True(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            firstPrompt: archive =>
            {
                Assert.Same(originalArchive, archive);
                return (true, "C:\\exports\\wav");
            },
            secondPrompt: (archive, folder) =>
            {
                secondPromptCalled = true;
                Assert.Same(originalArchive, archive);
                Assert.Equal("C:\\exports\\wav", folder);
                return (true, "vgmstream-ok");
            },
            out object capturedArchive,
            out string capturedFolder,
            out string capturedToolState));
        Assert.True(secondPromptCalled);
        Assert.Same(originalArchive, capturedArchive);
        Assert.Equal("C:\\exports\\wav", capturedFolder);
        Assert.Equal("vgmstream-ok", capturedToolState);

        // 2) Happy path with confirmation-step overload.
        secondPromptCalled = false;
        Assert.True(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ => (true, "C:\\exports\\sounds"),
            confirmStep: (archive, folder) =>
            {
                secondPromptCalled = true;
                Assert.Same(originalArchive, archive);
                Assert.Equal("C:\\exports\\sounds", folder);
                return true;
            },
            out capturedArchive,
            out capturedFolder));
        Assert.True(secondPromptCalled);
        Assert.Same(originalArchive, capturedArchive);
        Assert.Equal("C:\\exports\\sounds", capturedFolder);

        // 3) Archive swapped during first prompt: second prompt must NOT run.
        secondPromptCalled = false;
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ =>
            {
                currentArchive = replacementArchive;
                return (true, "C:\\exports\\stale");
            },
            confirmStep: (_, _) =>
            {
                secondPromptCalled = true;
                return true;
            },
            out capturedArchive,
            out capturedFolder));
        Assert.False(secondPromptCalled);
        Assert.Null(capturedArchive);
        Assert.Null(capturedFolder);
        currentArchive = originalArchive;

        // 4) Second confirmation step returns false: rejected and outputs cleared.
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ => (true, "C:\\exports\\wav"),
            confirmStep: (_, _) => false,
            out capturedArchive,
            out capturedFolder));
        Assert.Null(capturedArchive);
        Assert.Null(capturedFolder);

        // 5) Archive swapped during second prompt: rejected and outputs cleared.
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ => (true, "C:\\exports\\wav"),
            confirmStep: (_, _) =>
            {
                currentArchive = replacementArchive;
                return true;
            },
            out capturedArchive,
            out capturedFolder));
        Assert.Null(capturedArchive);
        Assert.Null(capturedFolder);
        currentArchive = originalArchive;

        // 6) Archive closed (set to null) during second prompt: rejected.
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ => (true, "C:\\exports\\wav"),
            confirmStep: (_, _) =>
            {
                currentArchive = null;
                return true;
            },
            out capturedArchive,
            out capturedFolder));
        Assert.Null(capturedArchive);
        Assert.Null(capturedFolder);
        currentArchive = originalArchive;

        // 7) Editor begins closing during second prompt: rejected.
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ => (true, "C:\\exports\\wav"),
            confirmStep: (_, _) =>
            {
                isClosing = true;
                return true;
            },
            out capturedArchive,
            out capturedFolder));
        Assert.Null(capturedArchive);
        Assert.Null(capturedFolder);
        isClosing = false;

        // 8) Busy becomes true during first prompt: second prompt is skipped.
        secondPromptCalled = false;
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ =>
            {
                isBusy = true;
                return (true, "C:\\exports\\wav");
            },
            confirmStep: (_, _) =>
            {
                secondPromptCalled = true;
                return true;
            },
            out capturedArchive,
            out capturedFolder));
        Assert.False(secondPromptCalled);
        Assert.Null(capturedArchive);
        Assert.Null(capturedFolder);
    }

    [Fact]
    public void ArchiveEditorAsyncGuard_TryPromptWithArchiveGuard_RejectsWhenBusyTransitionsDuringAnyPrompt()
    {
        var originalArchive = new object();
        object currentArchive = originalArchive;
        bool isBusy = false;
        bool isDisposed = false;
        bool isDisposing = false;
        bool isClosing = false;

        // 1) Single-prompt overload: isBusy transitions false -> true while showDialog runs.
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ =>
            {
                isBusy = true;
                return (true, "C:\\out\\busy.txd");
            },
            out object capturedArchive,
            out string selectedPath));
        Assert.Null(capturedArchive);
        Assert.Null(selectedPath);
        isBusy = false;

        // 2) Two-prompt overload: isBusy transitions false -> true during firstPrompt.
        bool secondPromptCalled = false;
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            firstPrompt: _ =>
            {
                isBusy = true;
                return (true, "C:\\exports\\wav");
            },
            secondPrompt: (_, _) =>
            {
                secondPromptCalled = true;
                return (true, "vgmstream-ok");
            },
            out capturedArchive,
            out string capturedFolder,
            out string capturedToolState));
        Assert.False(secondPromptCalled);
        Assert.Null(capturedArchive);
        Assert.Null(capturedFolder);
        Assert.Null(capturedToolState);
        isBusy = false;

        // 3) Two-prompt overload: isBusy transitions false -> true during secondPrompt.
        secondPromptCalled = false;
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            firstPrompt: _ => (true, "C:\\exports\\wav"),
            secondPrompt: (_, _) =>
            {
                secondPromptCalled = true;
                isBusy = true;
                return (true, "vgmstream-ok");
            },
            out capturedArchive,
            out capturedFolder,
            out capturedToolState));
        Assert.True(secondPromptCalled);
        Assert.Null(capturedArchive);
        Assert.Null(capturedFolder);
        Assert.Null(capturedToolState);
        isBusy = false;

        // 4) Confirm-step overload: isBusy transitions false -> true during showDialog.
        bool confirmStepCalled = false;
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ =>
            {
                isBusy = true;
                return (true, "C:\\exports\\sounds");
            },
            confirmStep: (_, _) =>
            {
                confirmStepCalled = true;
                return true;
            },
            out capturedArchive,
            out capturedFolder));
        Assert.False(confirmStepCalled);
        Assert.Null(capturedArchive);
        Assert.Null(capturedFolder);
        isBusy = false;

        // 5) Confirm-step overload: isBusy transitions false -> true during confirmStep.
        confirmStepCalled = false;
        Assert.False(ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => isBusy,
            isDisposed: () => isDisposed,
            isDisposing: () => isDisposing,
            isClosing: () => isClosing,
            getCurrentArchive: () => currentArchive,
            showDialog: _ => (true, "C:\\exports\\sounds"),
            confirmStep: (_, _) =>
            {
                confirmStepCalled = true;
                isBusy = true;
                return true;
            },
            out capturedArchive,
            out capturedFolder));
        Assert.True(confirmStepCalled);
        Assert.Null(capturedArchive);
        Assert.Null(capturedFolder);
    }
}
