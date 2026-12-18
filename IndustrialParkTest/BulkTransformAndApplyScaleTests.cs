using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using SharpDX;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using EvilAssetId = EvilHop.Common.AssetId;
using EvilMovePointAsset = EvilHop.Assets.MovePointAsset;
using EvilTriggerAsset = EvilHop.Assets.TriggerAsset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

public class BulkTransformAndApplyScaleTests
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
        Action<bool> setHostUiEnabled = null)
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
            disposeUiResources: null,
            disposeArchiveAndSubscriptions: null,
            disposeCoordinators: null);

        ioCoordinator = new ArchiveIoCoordinator(
            sharedRunner: runner,
            isExternalBusy: () => teardown.IsClosing || (host?.HasActiveGuardedOperation ?? false));

        host = new AsyncProgressOperationHost(
            setUiEnabled: setHostUiEnabled,
            sharedRunner: runner,
            isExternalBusy: () => ioCoordinator.IsRunning || teardown.IsClosing);

        return (runner, teardown, ioCoordinator, host);
    }

    [Fact]
    public void ApplyScale_MaterializeCheckedAssetTypes_SurvivesSourceDisposalAndSkipsNullEntries()
    {
        Assert.Empty(ApplyScale.MaterializeCheckedAssetTypes(null));

        var source = new DisposableEnumerable(
        [
            new AssetTypeContainer(AssetType.MovePoint),
            new AssetTypeContainer(null),
            "ignored-non-container",
            new AssetTypeContainer(AssetType.Trigger),
        ]);

        IReadOnlyCollection<AssetType> materialized = ApplyScale.MaterializeCheckedAssetTypes(source);
        source.Dispose();

        Assert.Equal([AssetType.MovePoint, AssetType.Trigger], materialized.ToArray());
        // Re-enumerating after source disposal continues to succeed cleanly.
        Assert.Equal([AssetType.MovePoint, AssetType.Trigger], materialized.ToArray());
    }

    [Fact]
    public void ApplyScale_MaterializeCheckedAssetTypes_CheckedListBox_SurvivesControlDisposal()
    {
        RunOnSta(() =>
        {
            IReadOnlyCollection<AssetType> materialized;
            using (var checkedListBox = new CheckedListBox())
            {
                checkedListBox.Items.Add(new AssetTypeContainer(AssetType.MovePoint), isChecked: true);
                checkedListBox.Items.Add(new AssetTypeContainer(AssetType.Trigger), isChecked: false);
                checkedListBox.Items.Add(new AssetTypeContainer(AssetType.SimpleObject), isChecked: true);

                materialized = ApplyScale.MaterializeCheckedAssetTypes(checkedListBox.CheckedItems);
            }

            Assert.Equal([AssetType.MovePoint, AssetType.SimpleObject], materialized.ToArray());
            Assert.Equal(2, materialized.Count);
        });
    }

    [Fact]
    public void ArchiveModelTransformer_ApplyScale_EnumeratesAssetTypesOnceAndScalesOnlyMatchingHosts()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            var mvpt1 = new EvilMovePointAsset { Id = new EvilAssetId(0x61000001u), Name = "MVPT_1", Position = new NumVector3(1f, 2f, 3f) };
            var mvpt2 = new EvilMovePointAsset { Id = new EvilAssetId(0x61000002u), Name = "MVPT_2", Position = new NumVector3(4f, 5f, 6f) };
            var mvpt3 = new EvilMovePointAsset { Id = new EvilAssetId(0x61000003u), Name = "MVPT_3", Position = new NumVector3(-2f, 0f, 1f) };
            var trig1 = new EvilTriggerAsset { Id = new EvilAssetId(0x61000004u), Name = "TRIG_1", Kind = EvilTriggerAsset.Shape.Box, Position = new NumVector3(10f, 20f, 30f) };
            var trig2 = new EvilTriggerAsset { Id = new EvilAssetId(0x61000005u), Name = "TRIG_2", Kind = EvilTriggerAsset.Shape.Box, Position = new NumVector3(5f, 5f, 5f) };

            archive.AddNewAssetHost(AssetHost.FromEvilHop(mvpt1, GameVersion.BFBB, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(mvpt2, GameVersion.BFBB, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(mvpt3, GameVersion.BFBB, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(trig1, GameVersion.BFBB, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(trig2, GameVersion.BFBB, Platform.GameCube), 0);

            var singleUseFilter = new SingleEnumerationAssetTypes([AssetType.MovePoint]);

            List<AssetHost> mutated = ArchiveModelTransformer.ApplyScale(
                archive,
                new Vector3(2f, 3f, 4f),
                assetTypes: singleUseFilter,
                host: HeadlessArchiveHost.Instance);

            Assert.Equal(1, singleUseFilter.EnumerationCount);
            Assert.Equal(3, mutated.Count);
            Assert.All(mutated, h => Assert.Equal(AssetType.MovePoint, h.AssetType));

            Assert.Equal(new NumVector3(2f, 6f, 12f), mvpt1.Position);
            Assert.Equal(new NumVector3(8f, 15f, 24f), mvpt2.Position);
            Assert.Equal(new NumVector3(-4f, 0f, 4f), mvpt3.Position);

            // Non-matching triggers remain unchanged.
            Assert.Equal(new NumVector3(10f, 20f, 30f), trig1.Position);
            Assert.Equal(new NumVector3(5f, 5f, 5f), trig2.Position);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ArchiveModelTransformer_ApplyScale_PreservesUnitScaleNullFilterAndEmptyFilterDefaults()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            var mvpt = new EvilMovePointAsset { Id = new EvilAssetId(0x62000001u), Name = "MVPT_DEFAULT", Position = new NumVector3(2f, 4f, 6f) };
            archive.AddNewAssetHost(AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube), 0);

            // Unit scale (1, 1, 1) exits early without mutating or enumerating assetTypes.
            var unitFilter = new SingleEnumerationAssetTypes([AssetType.MovePoint]);
            List<AssetHost> unitMutated = ArchiveModelTransformer.ApplyScale(
                archive,
                Vector3.One,
                assetTypes: unitFilter,
                host: HeadlessArchiveHost.Instance);

            Assert.Empty(unitMutated);
            Assert.Equal(0, unitFilter.EnumerationCount);
            Assert.Equal(new NumVector3(2f, 4f, 6f), mvpt.Position);

            // Empty assetTypes filter returns empty without mutating.
            List<AssetHost> emptyMutated = ArchiveModelTransformer.ApplyScale(
                archive,
                new Vector3(2f, 2f, 2f),
                assetTypes: Array.Empty<AssetType>(),
                host: HeadlessArchiveHost.Instance);

            Assert.Empty(emptyMutated);
            Assert.Equal(new NumVector3(2f, 4f, 6f), mvpt.Position);

            // Null assetTypes scales all scalable hosts.
            List<AssetHost> allMutated = ArchiveModelTransformer.ApplyScale(
                archive,
                new Vector3(2f, 2f, 2f),
                assetTypes: null,
                host: HeadlessArchiveHost.Instance);

            Assert.Single(allMutated);
            Assert.Equal(new NumVector3(4f, 8f, 12f), mvpt.Position);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ArchiveModelTransformer_ApplyScale_NotifyPerHostControlsPerHostCallbacks()
    {
        var archive = CreateHeadlessArchive();
        var subscriptions = new Dictionary<AssetHost, Action>(ReferenceEqualityComparer.Instance);
        try
        {
            var hosts = new List<AssetHost>();
            for (int i = 0; i < 5; i++)
            {
                var mvpt = new AssetMVPT($"MVPT_BATCH_{i}", new Vector3(i + 1, 1f, 1f), GameVersion.BFBB, AssetTemplate.MovePoint);
                archive.AddNewAsset(mvpt, 0);
                hosts.Add(archive.GetHost(mvpt.assetID));
            }

            int perHostCallbacks = 0;
            foreach (var host in hosts)
                ArchiveEditor.TrackHostPropertySubscription(subscriptions, host, (_, _) => perHostCallbacks++);

            List<AssetHost> batchedMutated = ArchiveModelTransformer.ApplyScale(
                archive,
                new Vector3(2f, 2f, 2f),
                host: HeadlessArchiveHost.Instance,
                notifyPerHost: false);

            Assert.Equal(5, batchedMutated.Count);
            Assert.Equal(0, perHostCallbacks);

            // Default notifyPerHost: true preserves existing per-host notification behavior.
            List<AssetHost> defaultMutated = ArchiveModelTransformer.ApplyScale(
                archive,
                new Vector3(2f, 2f, 2f),
                host: HeadlessArchiveHost.Instance);

            Assert.Equal(5, defaultMutated.Count);
            Assert.Equal(5, perHostCallbacks);
        }
        finally
        {
            ArchiveEditor.ClearHostPropertySubscriptions(subscriptions);
            archive.Dispose();
        }
    }

    [Fact]
    public async Task BulkTransformCoordinator_ApplyScaleAsync_CommitsOnceInsideSingleTransactionAndRecalculatesOnce()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            for (int i = 0; i < 4; i++)
                archive.AddNewAsset(new AssetMVPT($"MVPT_COORD_{i}", new Vector3(1f, 2f, 3f), GameVersion.BFBB, AssetTemplate.MovePoint), 0);

            var uiTransitions = new List<bool>();
            var events = new List<string>();
            var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators(
                setHostUiEnabled: enabled => uiTransitions.Add(enabled));

            using (runner)
            using (ioCoordinator)
            using (host)
            {
                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => archive,
                    beginTransactionScope: () =>
                    {
                        events.Add("begin-tx");
                        return new ActionDisposable(() => events.Add("end-tx"));
                    });

                AsyncOperationOutcome<bool> outcome = await coordinator.ApplyScaleAsync(
                    promptScale: _ =>
                    {
                        events.Add("prompt");
                        return new ApplyScaleRequest(
                            new Vector3(2f, 2f, 2f),
                            [AssetType.MovePoint],
                            BakeEntityUnproportionalScales: true,
                            BakeNpcVilScales: false);
                    },
                    applyScale: (targetArchive, request) =>
                    {
                        events.Add("apply-scale");
                        return ArchiveModelTransformer.ApplyScale(
                            targetArchive,
                            request.Scale,
                            request.AssetTypes,
                            request.BakeEntityUnproportionalScales,
                            request.BakeNpcVilScales,
                            host: HeadlessArchiveHost.Instance,
                            notifyPerHost: false);
                    },
                    commitAssetPropertyChanges: mutatedHosts => events.Add($"commit:{mutatedHosts.Count}"),
                    recalculateAllMatrices: () => events.Add("recalculate"));

                Assert.True(outcome.Succeeded);
                Assert.True(outcome.Result);
                Assert.Equal(["prompt", "begin-tx", "apply-scale", "commit:4", "end-tx", "recalculate"], events);
                Assert.Equal([false, true], uiTransitions);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task BulkTransformCoordinator_ApplyScaleAsync_CanceledOrUnitScale_SkipsCommitAndRecalculate()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            archive.AddNewAsset(new AssetMVPT("MVPT_SKIP", new Vector3(1f, 2f, 3f), GameVersion.BFBB, AssetTemplate.MovePoint), 0);

            var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators();
            using (runner)
            using (ioCoordinator)
            using (host)
            {
                int transactions = 0;
                int commits = 0;
                int recalculates = 0;
                int applyCalls = 0;

                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => archive,
                    beginTransactionScope: () =>
                    {
                        transactions++;
                        return new ActionDisposable(() => { });
                    });

                // Canceled dialog
                AsyncOperationOutcome<bool> canceled = await coordinator.ApplyScaleAsync(
                    promptScale: _ => null,
                    applyScale: (_, _) => { applyCalls++; return []; },
                    commitAssetPropertyChanges: _ => commits++,
                    recalculateAllMatrices: () => recalculates++);

                Assert.True(canceled.Succeeded);
                Assert.False(canceled.Result);
                Assert.Equal(0, transactions);
                Assert.Equal(0, applyCalls);
                Assert.Equal(0, commits);
                Assert.Equal(0, recalculates);

                // Unit scale (1, 1, 1)
                AsyncOperationOutcome<bool> unitScale = await coordinator.ApplyScaleAsync(
                    promptScale: _ => new ApplyScaleRequest(Vector3.One, [AssetType.MovePoint], true, false),
                    applyScale: (targetArchive, request) =>
                    {
                        applyCalls++;
                        return ArchiveModelTransformer.ApplyScale(
                            targetArchive,
                            request.Scale,
                            request.AssetTypes,
                            host: HeadlessArchiveHost.Instance,
                            notifyPerHost: false);
                    },
                    commitAssetPropertyChanges: _ => commits++,
                    recalculateAllMatrices: () => recalculates++);

                Assert.True(unitScale.Succeeded);
                Assert.True(unitScale.Result);
                Assert.Equal(1, transactions);
                Assert.Equal(1, applyCalls);
                Assert.Equal(0, commits);
                Assert.Equal(0, recalculates);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public async Task BulkTransformCoordinator_RejectsWhenArchiveNullOrEditorUnavailable(
        bool nullArchive,
        bool isDisposed,
        bool isDisposing,
        bool isClosing)
    {
        var archive = CreateHeadlessArchive();
        try
        {
            var (runner, _, ioCoordinator, host) = CreateWiredCoordinators();

            using (runner)
            using (ioCoordinator)
            using (host)
            {
                int callbacks = 0;
                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => isDisposed,
                    isDisposing: () => isDisposing,
                    isClosing: () => isClosing,
                    getCurrentArchive: () => nullArchive ? null : archive,
                    beginTransactionScope: () =>
                    {
                        callbacks++;
                        return new ActionDisposable(() => { });
                    });

                AsyncOperationOutcome<bool> scaleOutcome = await coordinator.ApplyScaleAsync(
                    promptScale: _ => { callbacks++; return new ApplyScaleRequest(new Vector3(2f), [AssetType.MovePoint], true, false); },
                    applyScale: (_, _) => { callbacks++; return []; },
                    commitAssetPropertyChanges: _ => callbacks++,
                    recalculateAllMatrices: () => callbacks++);

                AsyncOperationOutcome<bool> convertOutcome = await coordinator.ConvertArchiveAsync(
                    convertArchive: _ => { callbacks++; return (true, Array.Empty<string>()); },
                    onConverted: (_, _) => callbacks++);

                AsyncOperationOutcome<bool> mergeOutcome = await coordinator.MergeSimilarAssetsAsync(
                    mergeSimilarAssets: _ => callbacks++);

                Assert.False(scaleOutcome.Executed);
                Assert.False(convertOutcome.Executed);
                Assert.False(mergeOutcome.Executed);
                Assert.Equal(0, callbacks);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task BulkTransformCoordinator_RejectsWhenIoCoordinatorOrAsyncHostIsRunning()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators();

            using (runner)
            using (ioCoordinator)
            using (host)
            {
                int callbacks = 0;
                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => archive,
                    beginTransactionScope: () =>
                    {
                        callbacks++;
                        return new ActionDisposable(() => { });
                    });

                // 1) Block while ioCoordinator is running.
                var ioStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var ioRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<ArchiveIoOutcome<bool>> ioTask = ioCoordinator.RunAsync(
                    "Active Save",
                    async (_, _) =>
                    {
                        ioStarted.TrySetResult();
                        await ioRelease.Task;
                    },
                    cancellationToken: TestContext.Current.CancellationToken);

                await ioStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

                Assert.False((await coordinator.ApplyScaleAsync(
                    _ => { callbacks++; return null; },
                    (_, _) => { callbacks++; return []; },
                    _ => callbacks++)).Executed);
                Assert.False((await coordinator.ConvertArchiveAsync(
                    _ => { callbacks++; return (true, null); },
                    (_, _) => callbacks++)).Executed);
                Assert.False((await coordinator.MergeSimilarAssetsAsync(_ => callbacks++)).Executed);
                Assert.Equal(0, callbacks);

                ioRelease.TrySetResult();
                await ioTask;

                // 2) Block while asyncOperationHost is running.
                var hostStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var hostRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<AsyncOperationOutcome<bool>> hostTask = host.RunGuardedAsync(async () =>
                {
                    hostStarted.TrySetResult();
                    await hostRelease.Task;
                });

                await hostStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

                Assert.False((await coordinator.ApplyScaleAsync(
                    _ => { callbacks++; return null; },
                    (_, _) => { callbacks++; return []; },
                    _ => callbacks++)).Executed);
                Assert.False((await coordinator.ConvertArchiveAsync(
                    _ => { callbacks++; return (true, null); },
                    (_, _) => callbacks++)).Executed);
                Assert.False((await coordinator.MergeSimilarAssetsAsync(_ => callbacks++)).Executed);
                Assert.Equal(0, callbacks);

                hostRelease.TrySetResult();
                await hostTask;
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task BulkTransformCoordinator_AbortsWhenArchiveSwappedOrClosedWhileDialogOpen()
    {
        var archiveA = CreateHeadlessArchive();
        var archiveB = CreateHeadlessArchive();
        try
        {
            var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators();

            using (runner)
            using (ioCoordinator)
            using (host)
            {
                Archive currentArchive = archiveA;
                int mutations = 0;
                int commits = 0;
                int recalculates = 0;
                int onConvertedCalls = 0;

                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => currentArchive,
                    beginTransactionScope: () => new ActionDisposable(() => { }));

                // ApplyScale: archive swapped while dialog is open -> no mutation or commit.
                AsyncOperationOutcome<bool> swappedScale = await coordinator.ApplyScaleAsync(
                    promptScale: _ =>
                    {
                        currentArchive = archiveB;
                        return new ApplyScaleRequest(new Vector3(2f), [AssetType.MovePoint], true, false);
                    },
                    applyScale: (_, _) => { mutations++; return []; },
                    commitAssetPropertyChanges: _ => commits++,
                    recalculateAllMatrices: () => recalculates++);

                Assert.True(swappedScale.Succeeded);
                Assert.False(swappedScale.Result);
                Assert.Equal(0, mutations);
                Assert.Equal(0, commits);
                Assert.Equal(0, recalculates);

                // ApplyScale: archive closed (set to null) while dialog is open -> no mutation or commit.
                currentArchive = archiveA;
                AsyncOperationOutcome<bool> closedScale = await coordinator.ApplyScaleAsync(
                    promptScale: _ =>
                    {
                        currentArchive = null;
                        return new ApplyScaleRequest(new Vector3(2f), [AssetType.MovePoint], true, false);
                    },
                    applyScale: (_, _) => { mutations++; return []; },
                    commitAssetPropertyChanges: _ => commits++,
                    recalculateAllMatrices: () => recalculates++);

                Assert.True(closedScale.Succeeded);
                Assert.False(closedScale.Result);
                Assert.Equal(0, mutations);
                Assert.Equal(0, commits);
                Assert.Equal(0, recalculates);

                // ConvertArchive: archive swapped while convert dialog is open -> post-dialog onConverted skipped.
                currentArchive = archiveA;
                AsyncOperationOutcome<bool> swappedConvert = await coordinator.ConvertArchiveAsync(
                    convertArchive: _ =>
                    {
                        currentArchive = archiveB;
                        return (true, ["UNCONVERTABLE"]);
                    },
                    onConverted: (_, _) => onConvertedCalls++);

                Assert.True(swappedConvert.Succeeded);
                Assert.True(swappedConvert.Result);
                Assert.Equal(0, onConvertedCalls);
            }
        }
        finally
        {
            archiveA.Dispose();
            archiveB.Dispose();
        }
    }

    [Fact]
    public void ArchiveEditor_BatchedApplyScale_NotifiesArchiveStateOncePerBatch()
    {
        RunOnSta(() =>
        {
            using var archiveEditor = new ArchiveEditor(null, null)
            {
                archive = CreateHeadlessArchive(),
            };
            _ = archiveEditor.Handle;
            try
            {
                for (int i = 0; i < 5; i++)
                {
                    var mvpt = new AssetMVPT($"MVPT_UI_{i}", new Vector3(i + 1, 2f, 3f), GameVersion.BFBB, AssetTemplate.MovePoint);
                    archiveEditor.archive.AddNewAsset(mvpt, 0);
                }

                int stateChangedCount = 0;
                archiveEditor.ArchiveStateChanged += _ => stateChangedCount++;

                List<AssetHost> mutatedHosts = ArchiveModelTransformer.ApplyScale(
                    archiveEditor.archive,
                    new Vector3(2f, 2f, 2f),
                    assetTypes: [AssetType.MovePoint],
                    host: HeadlessArchiveHost.Instance,
                    notifyPerHost: false);

                Assert.Equal(5, mutatedHosts.Count);
                Assert.Equal(0, stateChangedCount);

                archiveEditor.CommitAssetPropertyChanges(mutatedHosts, hard: false);

                // CommitAssetPropertyChanges refreshes referenced transforms, ListView, and state once for the entire batch.
                Assert.Equal(1, stateChangedCount);
            }
            finally
            {
                archiveEditor.archive?.Dispose();
                archiveEditor.archive = null;
            }
        });
    }

    private static void RunOnSta(Action action)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Bulk transform STA test did not complete.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private sealed class DisposableEnumerable(object[] items) : IEnumerable, IDisposable
    {
        private bool disposed;

        public IEnumerator GetEnumerator()
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(DisposableEnumerable));

            foreach (object item in items)
            {
                if (disposed)
                    throw new ObjectDisposedException(nameof(DisposableEnumerable));
                yield return item;
            }
        }

        public void Dispose() => disposed = true;
    }

    private sealed class SingleEnumerationAssetTypes(AssetType[] types) : IEnumerable<AssetType>
    {
        public int EnumerationCount { get; private set; }

        public IEnumerator<AssetType> GetEnumerator()
        {
            EnumerationCount++;
            if (EnumerationCount > 1)
                throw new InvalidOperationException("assetTypes sequence was enumerated more than once.");

            foreach (AssetType type in types)
                yield return type;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
