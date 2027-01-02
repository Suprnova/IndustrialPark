using EvilHop.Assets;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Gizmos;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class MutationBatchNotificationCoalescingTests
{
    private sealed class HeadlessUndoHost(UndoBuffer undoBuffer) : IUndoTransactionHost
    {
        public object GetTransactionOwner(IndustrialPark.Assets.Asset asset) => null;
        public object GetTransactionOwner(AssetHost host) => null;
        public void BeginTransaction(object owner) => undoBuffer.BeginTransaction(owner as ArchiveEditor);
        public void EndTransaction(object owner) => undoBuffer.EndTransaction(owner as ArchiveEditor);
        public void AddActionToTransaction(object owner, IReversibleAction action) =>
            undoBuffer.AddActionToTransaction(owner as ArchiveEditor, action);
    }

    private sealed class CountingTransformAdapterFactory(IAssetTransformAdapterFactory inner) : IAssetTransformAdapterFactory
    {
        public int CreateCount { get; private set; }

        public IAssetTransformAdapter CreateTransformAdapter(AssetHost host)
        {
            CreateCount++;
            return inner.CreateTransformAdapter(host);
        }

        public void Reset() => CreateCount = 0;
    }

    private sealed class HeadlessEditorHarness : IDisposable
    {
        private static readonly FieldInfo RefreshCoordinatorField =
            typeof(ArchiveEditor).GetField("refreshCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly FieldInfo SelectionManagerField =
            typeof(ArchiveEditor).GetField("selectionManager", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly FieldInfo AutocompleteTrackerField =
            typeof(ArchiveEditor).GetField("autocompleteTracker", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly FieldInfo HostPropertySubscriptionsField =
            typeof(ArchiveEditor).GetField("hostPropertySubscriptions", BindingFlags.Instance | BindingFlags.NonPublic)!;

        public Archive Archive { get; }
        public ArchiveEditor Editor { get; }
        public AssetSelectionManager SelectionManager { get; }
        public ArchiveRefreshCoordinator RefreshCoordinator { get; }
        public UndoBuffer UndoBuffer { get; }
        public GizmoSelectionState GizmoState { get; }
        public CountingTransformAdapterFactory AdapterFactory { get; }

        public int SelectionChangedCount { get; private set; }
        public int ChangesMadeCount { get; private set; }
        public int RefreshRequestedCount { get; private set; }

        public HeadlessEditorHarness(bool enableUndoBuffer = false)
        {
            Archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers: true, addDefaultAssets: false, subscriptions: false);
            Archive.AddLayer(LayerType.Default);

            Editor = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
            SelectionManager = new AssetSelectionManager();
            RefreshCoordinator = new ArchiveRefreshCoordinator(
                _ => RefreshRequestedCount++,
                () => true,
                _ => { });
            UndoBuffer = new UndoBuffer();
            AdapterFactory = new CountingTransformAdapterFactory(DefaultAssetTransformAdapterFactory.Instance);
            GizmoState = new GizmoSelectionState(AdapterFactory);

            RefreshCoordinatorField.SetValue(Editor, RefreshCoordinator);
            SelectionManagerField.SetValue(Editor, SelectionManager);
            AutocompleteTrackerField.SetValue(Editor, new AssetAutocompleteTracker());
            var subscriptions = new Dictionary<AssetHost, Action>(ReferenceEqualityComparer.Instance);
            HostPropertySubscriptionsField.SetValue(Editor, subscriptions);
#pragma warning disable IP0001
            Editor.archive = Archive;
#pragma warning restore IP0001

            Editor.ArchiveStateChanged += kind =>
            {
                Editor.MarkArchiveChanged();
                RefreshCoordinator.RequestRefresh(kind);
            };

            Editor.ChangesMade += () =>
            {
                ChangesMadeCount++;
                GizmoState.RefreshTargetCapabilities();
            };

            Editor.SubscribeToSelectionChanged(() =>
            {
                SelectionChangedCount++;
                GizmoState.RefreshSelectedHosts(SelectionManager.SelectedHosts);
            });

            var undoHost = enableUndoBuffer ? new HeadlessUndoHost(UndoBuffer) : null;
            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
                Archive,
                subscriptions,
                new AssetAutocompleteTracker(),
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (kind, assetId, added, assetName) =>
                        Editor.NotifyArchiveStateChanged(kind, assetId, added, assetName),
                    RecordTransformMutation = (assetId, isMarker) => RefreshCoordinator.RecordTransformMutation(assetId, isMarker),
                    RunOnUiThread = action => action(),
                    TryRebindAssetEditor = (_, _) => { },
                    IsAssetDataSwap = (_, _) => false,
                    CloseAssetEditor = _ => { },
                    AddAssetToHistory = _ => { },
                    RemoveAssetFromHistory = _ => { },
                    UnselectHost = host => SelectionManager.Unselect(host),
                    RemoveTexture = (_, _, _) => { },
                    OnHostPropertyChanged = (_, _) => { },
                    ResetAndBindUndoTransactions = () => { },
                    SetupArchiveUndoBuffer = undoHost != null
                        ? () => Archive.Subscriber.SetupUndoBuffer(Editor, undoHost)
                        : () => { },
                    NotifyAssetReferencesChanged = () => { }
                });
        }

        public void ResetCounters()
        {
            SelectionChangedCount = 0;
            ChangesMadeCount = 0;
            RefreshRequestedCount = 0;
            AdapterFactory.Reset();
        }

        public void Dispose()
        {
            Archive.Dispose();
        }
    }

    private static AssetHost CreatePlatformHost(uint id, string name)
    {
        var plat = new PlatformAsset
        {
            Id = new AssetId(id),
            Name = name
        };
        return AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);
    }

    private static List<AssetHost> SeedPlatformHosts(Archive archive, int count, uint idStart = 0x10000000u, string prefix = "PLAT_BATCH")
    {
        var hosts = new List<AssetHost>(count);
        for (int i = 0; i < count; i++)
        {
            var host = CreatePlatformHost(idStart + (uint)i, $"{prefix}_{i}");
            hosts.Add(archive.AddNewAssetHost(host, 0));
        }
        return hosts;
    }

    private static void AssertGizmoSelectionParity(GizmoSelectionState expected, GizmoSelectionState actual)
    {
        Assert.Equal(expected.SelectedHosts.Select(h => h.AssetID).OrderBy(id => id), actual.SelectedHosts.Select(h => h.AssetID).OrderBy(id => id));
        Assert.Equal(expected.SelectedTargets.Count, actual.SelectedTargets.Count);
        Assert.Equal(expected.SelectedMovableTargets.Count, actual.SelectedMovableTargets.Count);
        Assert.Equal(expected.SelectedRotatableTargets.Count, actual.SelectedRotatableTargets.Count);
        Assert.Equal(expected.SelectedScalableTargets.Count, actual.SelectedScalableTargets.Count);
        Assert.Equal(expected.SelectedCameraTargets.Count, actual.SelectedCameraTargets.Count);
        Assert.Equal(expected.SelectedBoxBoundTargets.Count, actual.SelectedBoxBoundTargets.Count);
    }

    [Fact]
    public void AssetSelectionManager_NestedSelectionUpdateScopes_InvokeSelectionChangedOnceAtOutermostExit()
    {
        var manager = new AssetSelectionManager();
        var hosts = Enumerable.Range(0, 10)
            .Select(i => CreatePlatformHost(0x2000u + (uint)i, $"PLAT_{i}"))
            .ToList();

        int notifications = 0;
        manager.SelectionChanged += () => notifications++;

        // No-op nested scope should not fire SelectionChanged at all
        using (manager.BeginSelectionUpdate())
        {
            Assert.True(manager.IsSelectionUpdateBatchActive);
            using (manager.BeginSelectionUpdate())
            {
                manager.UnselectAll();
            }
            Assert.True(manager.IsSelectionUpdateBatchActive);
            Assert.Equal(0, notifications);
        }
        Assert.False(manager.IsSelectionUpdateBatchActive);
        Assert.Equal(0, notifications);

        // Nested scopes with multiple mutations update sets immediately and fire once at outermost exit
        IDisposable outer = manager.BeginSelectionUpdate();
        using (outer)
        {
            manager.SetSelected(hosts);
            Assert.Equal(10, manager.SelectedAssetCount);
            Assert.Equal(0, notifications);

            using (manager.BeginSelectionUpdate())
            {
                manager.Unselect(hosts[0]);
                manager.Unselect(hosts[1]);
                Assert.Equal(8, manager.SelectedAssetCount);
                Assert.Equal(0, notifications);
            }

            // Inner scope disposed -> still suppressed
            Assert.True(manager.IsSelectionUpdateBatchActive);
            Assert.Equal(0, notifications);

            manager.Unselect(hosts[2]);
            Assert.Equal(7, manager.SelectedAssetCount);
            Assert.Equal(0, notifications);
        }

        Assert.False(manager.IsSelectionUpdateBatchActive);
        Assert.Equal(1, notifications);
        Assert.Equal(7, manager.SelectedAssetCount);

        // Double-disposing the scope must be a safe no-op
        outer.Dispose();
        Assert.False(manager.IsSelectionUpdateBatchActive);
        Assert.Equal(1, notifications);
    }

    [Fact]
    public void ArchiveEditor_UnsavedChangesSetter_GuardsRedundantNotifications_WhileMarkArchiveChangedAlwaysNotifies()
    {
        using var harness = new HeadlessEditorHarness();
        harness.ResetCounters();

        Assert.False(harness.Editor.UnsavedChanges);

        // false -> false: guarded
        harness.Editor.UnsavedChanges = false;
        Assert.Equal(0, harness.ChangesMadeCount);

        // false -> true: notifies once
        harness.Editor.UnsavedChanges = true;
        Assert.True(harness.Editor.UnsavedChanges);
        Assert.Equal(1, harness.ChangesMadeCount);

        // true -> true: guarded against redundant notification
        harness.Editor.UnsavedChanges = true;
        Assert.Equal(1, harness.ChangesMadeCount);

        // Explicit structural mutation still notifies even when UnsavedChanges is already true
        harness.Editor.MarkArchiveChanged();
        Assert.True(harness.Editor.UnsavedChanges);
        Assert.Equal(2, harness.ChangesMadeCount);

        // true -> false (e.g. save): notifies once
        harness.Editor.UnsavedChanges = false;
        Assert.False(harness.Editor.UnsavedChanges);
        Assert.Equal(3, harness.ChangesMadeCount);
    }

    [Fact]
    public void BulkRemove_300SelectedPlatformHosts_CoalescesToSingleSelectionAndChangeNotification_WithGizmoParity()
    {
        const int count = 300;
        using var batched = new HeadlessEditorHarness();
        using var unbatched = new HeadlessEditorHarness();

        var batchedHosts = SeedPlatformHosts(batched.Archive, count);
        var unbatchedHosts = SeedPlatformHosts(unbatched.Archive, count);

        batched.SelectionManager.SetSelected(batchedHosts);
        unbatched.SelectionManager.SetSelected(unbatchedHosts);

        batched.Editor.UnsavedChanges = false;
        unbatched.Editor.UnsavedChanges = false;
        batched.ResetCounters();
        unbatched.ResetCounters();

        var ids = batchedHosts.Select(h => h.AssetID).ToHashSet();

        using (batched.Editor.BeginMutationBatch())
        {
            batched.Archive.RemoveAssets(ids);
        }

        unbatched.Archive.RemoveAssets(ids);

        Assert.Equal(1, batched.SelectionChangedCount);
        Assert.Equal(1, batched.ChangesMadeCount);
        Assert.True(batched.Editor.UnsavedChanges);
        Assert.Equal(0, batched.SelectionManager.SelectedAssetCount);
        Assert.Equal(0, batched.AdapterFactory.CreateCount);

        Assert.Equal(count, unbatched.SelectionChangedCount);
        Assert.Equal(count, unbatched.ChangesMadeCount);
        Assert.True(unbatched.AdapterFactory.CreateCount > count);

        AssertGizmoSelectionParity(unbatched.GizmoState, batched.GizmoState);
    }

    [Fact]
    public void BulkAdd_300HostsWith300SelectedTargets_CoalescesChangesMadeToOnce_WithGizmoParity()
    {
        const int existingSelectedCount = 300;
        const int addedCount = 300;
        using var batched = new HeadlessEditorHarness();
        using var unbatched = new HeadlessEditorHarness();

        var existingBatched = SeedPlatformHosts(batched.Archive, existingSelectedCount, idStart: 0x10000000u, prefix: "EXIST");
        var existingUnbatched = SeedPlatformHosts(unbatched.Archive, existingSelectedCount, idStart: 0x10000000u, prefix: "EXIST");

        batched.SelectionManager.SetSelected(existingBatched);
        unbatched.SelectionManager.SetSelected(existingUnbatched);

        batched.Editor.UnsavedChanges = false;
        unbatched.Editor.UnsavedChanges = false;
        batched.ResetCounters();
        unbatched.ResetCounters();

        var toAddBatched = Enumerable.Range(0, addedCount)
            .Select(i => CreatePlatformHost(0x20000000u + (uint)i, $"NEW_{i}"))
            .ToList();
        var toAddUnbatched = Enumerable.Range(0, addedCount)
            .Select(i => CreatePlatformHost(0x20000000u + (uint)i, $"NEW_{i}"))
            .ToList();

        using (batched.Editor.BeginMutationBatch())
        {
            batched.Archive.AddMultipleAssetHosts(toAddBatched, 0, false);
        }

        unbatched.Archive.AddMultipleAssetHosts(toAddUnbatched, 0, false);

        Assert.Equal(0, batched.SelectionChangedCount);
        Assert.Equal(1, batched.ChangesMadeCount);
        Assert.True(batched.Editor.UnsavedChanges);
        Assert.Equal(existingSelectedCount, batched.SelectionManager.SelectedAssetCount);

        Assert.Equal(addedCount, unbatched.ChangesMadeCount);
        AssertGizmoSelectionParity(unbatched.GizmoState, batched.GizmoState);
    }

    [Fact]
    public void BulkMutation_WhenUnsavedChangesAlreadyTrue_StillFiresChangesMadeOnceAtScopeExit()
    {
        using var harness = new HeadlessEditorHarness();
        var hosts = SeedPlatformHosts(harness.Archive, 50);
        harness.SelectionManager.SetSelected(hosts);

        // Ensure UnsavedChanges is already true before the bulk mutation
        harness.Editor.UnsavedChanges = true;
        Assert.True(harness.Editor.UnsavedChanges);
        harness.ResetCounters();

        using (harness.Editor.BeginMutationBatch())
        {
            harness.Archive.RemoveAssets(hosts.Select(h => h.AssetID).ToHashSet());
        }

        Assert.True(harness.Editor.UnsavedChanges);
        Assert.Equal(1, harness.SelectionChangedCount);
        Assert.Equal(1, harness.ChangesMadeCount);
    }

    [Fact]
    public void UndoBuffer_UndoAndRedoMultiActionWith300AssetAddedActions_CoalescesNotifications()
    {
        const int count = 300;
        using var harness = new HeadlessEditorHarness(enableUndoBuffer: true);

        // Record a single MultiAction transaction that adds 300 PlatformAsset hosts
        harness.UndoBuffer.BeginTransaction(harness.Editor);
        var addedHosts = new List<AssetHost>(count);
        using (harness.Editor.BeginMutationBatch())
        {
            for (int i = 0; i < count; i++)
                addedHosts.Add(harness.Archive.AddNewAssetHost(CreatePlatformHost(0x30000000u + (uint)i, $"UNDO_PLAT_{i}"), 0));
        }
        harness.UndoBuffer.EndTransaction(harness.Editor);
        Assert.Equal(1, harness.UndoBuffer.ActionCount);

        // Select all 300 added hosts so Undo removes selected hosts and triggers SelectionChanged + ChangesMade
        harness.SelectionManager.SetSelected(addedHosts);
        Assert.Equal(count, harness.SelectionManager.SelectedAssetCount);
        Assert.Equal(count, harness.GizmoState.SelectedHosts.Count);

        harness.Editor.UnsavedChanges = true;
        harness.ResetCounters();

        // Undo 300 additions -> should coalesce to 1 SelectionChanged and 1 ChangesMade
        harness.UndoBuffer.Undo();

        Assert.Equal(0, harness.Archive.AssetCount);
        Assert.Equal(0, harness.SelectionManager.SelectedAssetCount);
        Assert.Empty(harness.GizmoState.SelectedHosts);
        Assert.Equal(1, harness.SelectionChangedCount);
        Assert.Equal(1, harness.ChangesMadeCount);
        Assert.False(harness.RefreshCoordinator.IsMutationBatchActive);
        Assert.False(harness.SelectionManager.IsSelectionUpdateBatchActive);

        // Redo 300 additions -> should coalesce to 0 SelectionChanged (none selected) and 1 ChangesMade
        harness.ResetCounters();
        harness.UndoBuffer.Redo();

        Assert.Equal(count, harness.Archive.AssetCount);
        Assert.Equal(0, harness.SelectionChangedCount);
        Assert.Equal(1, harness.ChangesMadeCount);
        Assert.False(harness.RefreshCoordinator.IsMutationBatchActive);
        Assert.False(harness.SelectionManager.IsSelectionUpdateBatchActive);
    }

    [Fact]
    public void SingleAssetEditsOutsideBatch_FireSelectionChangedAndChangesMadeImmediately()
    {
        using var harness = new HeadlessEditorHarness();
        var host1 = CreatePlatformHost(0x40000001u, "SINGLE_1");
        var host2 = CreatePlatformHost(0x40000002u, "SINGLE_2");

        harness.Editor.UnsavedChanges = false;
        harness.ResetCounters();

        var added1 = harness.Archive.AddNewAssetHost(host1, 0);
        Assert.Equal(1, harness.ChangesMadeCount);
        Assert.True(harness.Editor.UnsavedChanges);

        var added2 = harness.Archive.AddNewAssetHost(host2, 0);
        Assert.Equal(2, harness.ChangesMadeCount);

        harness.SelectionManager.SetSelected([added1, added2]);
        Assert.Equal(1, harness.SelectionChangedCount);

        harness.Archive.RemoveAsset(added1.AssetID);
        Assert.Equal(2, harness.SelectionChangedCount);
        Assert.Equal(3, harness.ChangesMadeCount);

        harness.Archive.RemoveAsset(added2.AssetID);
        Assert.Equal(3, harness.SelectionChangedCount);
        Assert.Equal(4, harness.ChangesMadeCount);
    }

    [Fact]
    public void ExceptionInsideMutationBatch_UnwindsBatchDepthAndFlushesPartialStateChanges()
    {
        using var harness = new HeadlessEditorHarness();
        var hosts = SeedPlatformHosts(harness.Archive, 10);
        harness.SelectionManager.SetSelected(hosts);
        harness.Editor.UnsavedChanges = false;
        harness.ResetCounters();

        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using (harness.Editor.BeginMutationBatch())
            {
                harness.Archive.RemoveAsset(hosts[0].AssetID);
                harness.Archive.RemoveAsset(hosts[1].AssetID);
                Assert.Equal(0, harness.SelectionChangedCount);
                Assert.Equal(0, harness.ChangesMadeCount);

                throw new InvalidOperationException("Simulated mid-batch failure");
            }
        }));

        // Batch depths must unwind cleanly and partial changes must flush once
        Assert.False(harness.RefreshCoordinator.IsMutationBatchActive);
        Assert.False(harness.SelectionManager.IsSelectionUpdateBatchActive);
        Assert.Equal(1, harness.SelectionChangedCount);
        Assert.Equal(1, harness.ChangesMadeCount);
        Assert.True(harness.Editor.UnsavedChanges);
        Assert.Equal(8, harness.SelectionManager.SelectedAssetCount);
        Assert.Equal(8, harness.GizmoState.SelectedHosts.Count);

        // Subsequent single-asset edit outside batch must still fire immediately
        harness.Archive.RemoveAsset(hosts[2].AssetID);
        Assert.Equal(2, harness.SelectionChangedCount);
        Assert.Equal(2, harness.ChangesMadeCount);
        Assert.Equal(7, harness.SelectionManager.SelectedAssetCount);
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void Benchmark_HeadlessRelease_BulkRemoveAndAdd_CoalescingReduction()
    {
        // Measures unbatched vs batched elapsed time and allocated bytes on synthetic PlatformAsset hosts
        // without brittle wall-clock assertions (only structural invariants are asserted).
        int[] sizes = [100, 300, 600];

        foreach (int k in sizes)
        {
            var (unbatchedMs, unbatchedBytes, unbatchedRefreshes) = MeasureBulkRemoveNotificationStorm(k, batched: false);
            var (batchedMs, batchedBytes, batchedRefreshes) = MeasureBulkRemoveNotificationStorm(k, batched: true);

            Assert.Equal(0, batchedRefreshes);
            Assert.True(unbatchedRefreshes >= k * (k - 1) / 2);
            Assert.True(batchedBytes < unbatchedBytes);

            Console.WriteLine(
                $"[BENCH STORM REMOVE K={k}] Unbatched: {unbatchedMs:F4} ms, {unbatchedBytes / 1024.0:F2} KB ({unbatchedRefreshes} adapter refreshes) | " +
                $"Batched: {batchedMs:F4} ms, {batchedBytes} B ({batchedRefreshes} adapter refreshes)");

            var (e2eUnbatchedMs, e2eUnbatchedBytes, e2eUnbatchedRefreshes) = MeasureBulkRemove(k, batched: false);
            var (e2eBatchedMs, e2eBatchedBytes, e2eBatchedRefreshes) = MeasureBulkRemove(k, batched: true);

            Assert.Equal(0, e2eBatchedRefreshes);
            Assert.True(e2eUnbatchedRefreshes >= k * (k - 1) / 2);
            Assert.True(e2eBatchedBytes < e2eUnbatchedBytes);

            Console.WriteLine(
                $"[BENCH ARCHIVE REMOVE K={k}] Unbatched: {e2eUnbatchedMs:F4} ms, {e2eUnbatchedBytes / 1024.0:F2} KB ({e2eUnbatchedRefreshes} adapter refreshes) | " +
                $"Batched: {e2eBatchedMs:F4} ms, {e2eBatchedBytes} B ({e2eBatchedRefreshes} adapter refreshes)");
        }

        var (addStormUnbatchedMs, addStormUnbatchedBytes, addStormUnbatchedChanges) = MeasureBulkAddNotificationStorm(300, 300, batched: false);
        var (addStormBatchedMs, addStormBatchedBytes, addStormBatchedChanges) = MeasureBulkAddNotificationStorm(300, 300, batched: true);

        Assert.Equal(300, addStormUnbatchedChanges);
        Assert.Equal(1, addStormBatchedChanges);

        Console.WriteLine(
            $"[BENCH STORM ADD K=300,S=300] Unbatched: {addStormUnbatchedMs:F4} ms, {addStormUnbatchedBytes / 1024.0:F2} KB ({addStormUnbatchedChanges} ChangesMade) | " +
            $"Batched: {addStormBatchedMs:F4} ms, {addStormBatchedBytes} B ({addStormBatchedChanges} ChangesMade)");

        var (addUnbatchedMs, addUnbatchedBytes, addUnbatchedChanges) = MeasureBulkAdd(300, 300, batched: false);
        var (addBatchedMs, addBatchedBytes, addBatchedChanges) = MeasureBulkAdd(300, 300, batched: true);

        Assert.Equal(300, addUnbatchedChanges);
        Assert.Equal(1, addBatchedChanges);

        Console.WriteLine(
            $"[BENCH ARCHIVE ADD K=300,S=300] Unbatched: {addUnbatchedMs:F4} ms, {addUnbatchedBytes / 1024.0:F2} KB ({addUnbatchedChanges} ChangesMade) | " +
            $"Batched: {addBatchedMs:F4} ms, {addBatchedBytes} B ({addBatchedChanges} ChangesMade)");
    }

    private static (double MedianMs, long MedianBytes, int AdapterRefreshes) MeasureBulkRemoveNotificationStorm(int count, bool batched)
    {
        const int warmupRuns = 2;
        const int measuredRuns = 7;
        var times = new double[measuredRuns];
        var allocs = new long[measuredRuns];
        int lastAdapterRefreshes = 0;

        var hosts = Enumerable.Range(0, count)
            .Select(i => CreatePlatformHost(0x50000000u + (uint)i, $"STORM_PLAT_{i}"))
            .ToList();

        for (int run = 0; run < warmupRuns + measuredRuns; run++)
        {
            var selectionManager = new AssetSelectionManager();
            var refreshCoordinator = new ArchiveRefreshCoordinator(_ => { }, () => true, _ => { });
            var adapterFactory = new CountingTransformAdapterFactory(DefaultAssetTransformAdapterFactory.Instance);
            var gizmoState = new GizmoSelectionState(adapterFactory);

            selectionManager.SelectionChanged += () => gizmoState.RefreshSelectedHosts(selectionManager.SelectedHosts);
            Action onChangesMade = () => gizmoState.RefreshTargetCapabilities();

            selectionManager.SetSelected(hosts);
            adapterFactory.Reset();

            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            long ts = Stopwatch.GetTimestamp();

            if (batched)
            {
                using (refreshCoordinator.BeginMutationBatch(onChangesMade, selectionManager.BeginSelectionUpdate))
                {
                    for (int i = 0; i < hosts.Count; i++)
                    {
                        refreshCoordinator.RecordArchiveMutation(onChangesMade);
                        selectionManager.Unselect(hosts[i]);
                    }
                }
            }
            else
            {
                for (int i = 0; i < hosts.Count; i++)
                {
                    refreshCoordinator.RecordArchiveMutation(onChangesMade);
                    selectionManager.Unselect(hosts[i]);
                }
            }

            double elapsedMs = Stopwatch.GetElapsedTime(ts).TotalMilliseconds;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            lastAdapterRefreshes = adapterFactory.CreateCount;

            if (run >= warmupRuns)
            {
                times[run - warmupRuns] = elapsedMs;
                allocs[run - warmupRuns] = allocated;
            }
        }

        Array.Sort(times);
        Array.Sort(allocs);
        return (times[measuredRuns / 2], allocs[measuredRuns / 2], lastAdapterRefreshes);
    }

    private static (double MedianMs, long MedianBytes, int ChangesMadeCount) MeasureBulkAddNotificationStorm(int addCount, int selectedCount, bool batched)
    {
        const int warmupRuns = 2;
        const int measuredRuns = 7;
        var times = new double[measuredRuns];
        var allocs = new long[measuredRuns];
        int lastChangesMade = 0;

        var selectedHosts = Enumerable.Range(0, selectedCount)
            .Select(i => CreatePlatformHost(0x60000000u + (uint)i, $"STORM_SEL_{i}"))
            .ToList();

        for (int run = 0; run < warmupRuns + measuredRuns; run++)
        {
            var selectionManager = new AssetSelectionManager();
            var refreshCoordinator = new ArchiveRefreshCoordinator(_ => { }, () => true, _ => { });
            var gizmoState = new GizmoSelectionState();
            int changesMade = 0;

            selectionManager.SelectionChanged += () => gizmoState.RefreshSelectedHosts(selectionManager.SelectedHosts);
            Action onChangesMade = () =>
            {
                changesMade++;
                gizmoState.RefreshTargetCapabilities();
            };

            selectionManager.SetSelected(selectedHosts);

            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            long ts = Stopwatch.GetTimestamp();

            if (batched)
            {
                using (refreshCoordinator.BeginMutationBatch(onChangesMade, selectionManager.BeginSelectionUpdate))
                {
                    for (int i = 0; i < addCount; i++)
                        refreshCoordinator.RecordArchiveMutation(onChangesMade);
                }
            }
            else
            {
                for (int i = 0; i < addCount; i++)
                    refreshCoordinator.RecordArchiveMutation(onChangesMade);
            }

            double elapsedMs = Stopwatch.GetElapsedTime(ts).TotalMilliseconds;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            lastChangesMade = changesMade;

            if (run >= warmupRuns)
            {
                times[run - warmupRuns] = elapsedMs;
                allocs[run - warmupRuns] = allocated;
            }
        }

        Array.Sort(times);
        Array.Sort(allocs);
        return (times[measuredRuns / 2], allocs[measuredRuns / 2], lastChangesMade);
    }

    private static (double MedianMs, long MedianBytes, int AdapterRefreshes) MeasureBulkRemove(int count, bool batched)
    {
        const int warmupRuns = 2;
        const int measuredRuns = 7;
        var times = new double[measuredRuns];
        var allocs = new long[measuredRuns];
        int lastAdapterRefreshes = 0;

        for (int run = 0; run < warmupRuns + measuredRuns; run++)
        {
            using var harness = new HeadlessEditorHarness();
            var hosts = SeedPlatformHosts(harness.Archive, count);
            harness.SelectionManager.SetSelected(hosts);
            var ids = hosts.Select(h => h.AssetID).ToHashSet();
            harness.ResetCounters();

            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            long ts = Stopwatch.GetTimestamp();

            if (batched)
            {
                using (harness.Editor.BeginMutationBatch())
                    harness.Archive.RemoveAssets(ids);
            }
            else
            {
                harness.Archive.RemoveAssets(ids);
            }

            double elapsedMs = Stopwatch.GetElapsedTime(ts).TotalMilliseconds;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            lastAdapterRefreshes = harness.AdapterFactory.CreateCount;

            if (run >= warmupRuns)
            {
                times[run - warmupRuns] = elapsedMs;
                allocs[run - warmupRuns] = allocated;
            }
        }

        Array.Sort(times);
        Array.Sort(allocs);
        return (times[measuredRuns / 2], allocs[measuredRuns / 2], lastAdapterRefreshes);
    }

    private static (double MedianMs, long MedianBytes, int ChangesMadeCount) MeasureBulkAdd(int addCount, int selectedCount, bool batched)
    {
        const int warmupRuns = 2;
        const int measuredRuns = 7;
        var times = new double[measuredRuns];
        var allocs = new long[measuredRuns];
        int lastChangesMade = 0;

        for (int run = 0; run < warmupRuns + measuredRuns; run++)
        {
            using var harness = new HeadlessEditorHarness();
            var existing = SeedPlatformHosts(harness.Archive, selectedCount, idStart: 0x10000000u, prefix: "SEL");
            harness.SelectionManager.SetSelected(existing);

            var toAdd = Enumerable.Range(0, addCount)
                .Select(i => CreatePlatformHost(0x20000000u + (uint)i, $"ADD_{i}"))
                .ToList();
            harness.ResetCounters();

            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            long ts = Stopwatch.GetTimestamp();

            if (batched)
            {
                using (harness.Editor.BeginMutationBatch())
                    harness.Archive.AddMultipleAssetHosts(toAdd, 0, false);
            }
            else
            {
                harness.Archive.AddMultipleAssetHosts(toAdd, 0, false);
            }

            double elapsedMs = Stopwatch.GetElapsedTime(ts).TotalMilliseconds;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            lastChangesMade = harness.ChangesMadeCount;

            if (run >= warmupRuns)
            {
                times[run - warmupRuns] = elapsedMs;
                allocs[run - warmupRuns] = allocated;
            }
        }

        Array.Sort(times);
        Array.Sort(allocs);
        return (times[measuredRuns / 2], allocs[measuredRuns / 2], lastChangesMade);
    }
}
