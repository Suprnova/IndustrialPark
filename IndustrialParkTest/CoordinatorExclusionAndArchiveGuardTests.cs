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

    private static (
        AsyncOperationRunner Runner,
        ArchiveEditorTeardownCoordinator Teardown,
        ArchiveIoCoordinator IoCoordinator,
        AsyncProgressOperationHost Host) CreateWiredCoordinators(
        Action<bool> setIoUiInteractive = null,
        Action<bool> setHostUiEnabled = null,
        Action disposeUiResources = null,
        Action<bool> disposeArchive = null,
        Action disposeCoordinators = null)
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
            disposeCoordinators: disposeCoordinators);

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
        var events = new List<string>();
        var archiveDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators(
            disposeUiResources: () => events.Add("dispose-ui"),
            disposeArchive: _ => events.Add("dispose-archive"),
            disposeCoordinators: () =>
            {
                events.Add("dispose-coordinators");
                archiveDisposed.TrySetResult();
            });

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

            teardown.DisposeSynchronously();
            Assert.True(teardown.IsClosing);
            Assert.False(teardown.IsTeardownComplete);
            Assert.Equal(["dispose-ui"], events);

            release.TrySetResult();
            await guardedTask;
            await archiveDisposed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.True(teardown.IsTeardownComplete);
            Assert.Equal(["dispose-ui", "guarded-finished", "dispose-archive", "dispose-coordinators"], events);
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
}
