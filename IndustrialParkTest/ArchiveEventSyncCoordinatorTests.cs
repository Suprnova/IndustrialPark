using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveEventSyncCoordinatorTests
{
    private static Archive CreateArchive() =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", true, false);

    private static AssetHost AddTestHost(Archive archive, string name)
    {
        int layer = archive.LayerCount > 0 ? 0 : archive.AddLayer(LayerType.Default);
        var record = new AssetRecord(name, new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform);
        return archive.ImportAssetHosts([record], layer, overwrite: true)[0];
    }

    [Fact]
    public void WireArchiveSubscriptions_ReactsToHostAddRemoveAndDataSwap()
    {
        var archive = CreateArchive();
        try
        {
            var coordinator = new ArchiveEventSyncCoordinator();
            var subscriptions = new Dictionary<AssetHost, Action>();
            var autocompleteTracker = new AssetAutocompleteTracker();
            var addedToHistory = new List<uint>();
            var removedFromHistory = new List<uint>();
            var closedEditors = new List<uint>();
            var reboundEditors = new List<uint>();
            var refreshKinds = new List<ArchiveRefreshKind>();
            bool simulateDataSwap = false;

            ArchiveEventSyncCoordinator.WireArchiveSubscriptions(
                archive,
                subscriptions,
                autocompleteTracker,
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (kind, _, _, _) => refreshKinds.Add(kind),
                    RecordTransformMutation = (_, _) => { },
                    RunOnUiThread = action => action(),
                    TryRebindAssetEditor = (_, host) => reboundEditors.Add(host.AssetID),
                    IsAssetDataSwap = (_, _) => simulateDataSwap,
                    CloseAssetEditor = host => closedEditors.Add(host.AssetID),
                    AddAssetToHistory = host => addedToHistory.Add(host.AssetID),
                    RemoveAssetFromHistory = id => removedFromHistory.Add(id),
                    UnselectHost = _ => { },
                    RemoveTexture = (_, _, _) => { },
                    OnHostPropertyChanged = (_, _) => { },
                    ResetAndBindUndoTransactions = () => { },
                    SetupArchiveUndoBuffer = () => { },
                    NotifyAssetReferencesChanged = () => { }
                });

            AssetHost host1 = AddTestHost(archive, "mrkr_one");
            Assert.Contains(host1.AssetID, addedToHistory);
            Assert.Contains(host1.AssetID, reboundEditors);
            Assert.True(subscriptions.ContainsKey(host1));

            archive.RemoveAsset(host1.AssetID);
            Assert.Contains(host1.AssetID, removedFromHistory);
            Assert.Contains(host1.AssetID, closedEditors);
            Assert.False(subscriptions.ContainsKey(host1));

            // Data swap should skip closing editor
            AssetHost host2 = AddTestHost(archive, "mrkr_two");
            simulateDataSwap = true;
            archive.RemoveAsset(host2.AssetID);
            Assert.DoesNotContain(host2.AssetID, closedEditors);
            Assert.False(subscriptions.ContainsKey(host2));

            Assert.NotEmpty(refreshKinds);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void RecordStateChange_DelegatesToRefreshCoordinatorWithExpectedFlags()
    {
        var archive = CreateArchive();
        try
        {
            var coordinator = new ArchiveEventSyncCoordinator();
            var applied = new List<ArchiveRefreshBatch>();
            var refreshCoordinator = new ArchiveRefreshCoordinator(
                action => action(),
                () => true,
                batch => applied.Add(batch));

            ArchiveEventSyncCoordinator.RecordStateChange(
                refreshCoordinator,
                ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete,
                assetID: 0x42u,
                added: true,
                assetName: "asset_42",
                raiseArchiveStateChanged: kind => refreshCoordinator.RequestRefresh(kind));

            Assert.Single(applied);
            Assert.Contains(0x42u, applied[0].AddedAssetIDs);
            Assert.Contains("asset_42", applied[0].AddedAutocompleteNames);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void RefreshArchiveView_DisposedOrNullArchive_DoesNothing()
    {
        var archive = CreateArchive();
        try
        {
            var coordinator = new ArchiveEventSyncCoordinator();
            var refreshCoordinator = new ArchiveRefreshCoordinator(a => a(), () => true, _ => { });
            bool populated = false;
            var emptyBatch = new ArchiveRefreshBatch(
                ArchiveRefreshKind.None, [], [], [], [], new HashSet<uint>(), new HashSet<uint>(), false, false);

            ArchiveEventSyncCoordinator.RefreshArchiveView(
                archive,
                refreshCoordinator,
                emptyBatch,
                new ArchiveViewRefreshAdapters
                {
                    IsDisposed = () => true,
                    PopulateAssetListAndComboBox = () => populated = true
                });

            Assert.False(populated);

            ArchiveEventSyncCoordinator.RefreshArchiveView(
                null,
                refreshCoordinator,
                emptyBatch,
                new ArchiveViewRefreshAdapters
                {
                    IsDisposed = () => false,
                    PopulateAssetListAndComboBox = () => populated = true
                });

            Assert.False(populated);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void RefreshArchiveView_ExecutesIncrementalMutationAndUpdatesAutocompleteAndMenus()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost host = AddTestHost(archive, "mrkr_a");
            var coordinator = new ArchiveEventSyncCoordinator();
            var refreshCoordinator = new ArchiveRefreshCoordinator(a => a(), () => true, _ => { });

            bool incrementalCalled = false;
            bool fullPopulateCalled = false;
            bool autocompleteRefreshed = false;
            bool menusUpdated = false;

            var batch = new ArchiveRefreshBatch(
                Kind: ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete | ArchiveRefreshKind.Menus,
                AddedAssetIDs: [host.AssetID],
                RemovedAssetIDs: [],
                AddedAutocompleteNames: ["mrkr_a"],
                RemovedAutocompleteNames: [],
                MovedAssetIDs: new HashSet<uint>(),
                MovedMarkerIDs: new HashSet<uint>(),
                InvalidateAssetReferences: false,
                InvalidateLinkAutocomplete: false);

            ArchiveEventSyncCoordinator.RefreshArchiveView(
                archive,
                refreshCoordinator,
                batch,
                new ArchiveViewRefreshAdapters
                {
                    IsDisposed = () => false,
                    RefreshReferencedTransformMatrices = (_, _) => { },
                    NotifyAssetReferencesChanged = () => false,
                    IsLinkAutocompleteSubscribedToArchiveManager = () => true,
                    InvalidateLinkAutocompleteCache = () => { },
                    RefreshAutocompleteSource = (_, _) => autocompleteRefreshed = true,
                    GetSelectedHosts = () => [host],
                    GetSelectedLayerIndex = () => 0,
                    SetSelectedLayerIndex = _ => { },
                    GetLayerComboItemCount = () => 1,
                    GetAutoLayersMenuChecked = () => true,
                    SetAutoLayers = () => { },
                    PopulateLayerComboBox = () => { },
                    RunInUiMutation = action => action(),
                    SelectFirstLayer = () => { },
                    ShowSelectedLayerType = () => { },
                    RefreshLayerLabels = () => { },
                    PopulateAssetListAndComboBox = () => fullPopulateCalled = true,
                    RefreshAssetMutations = (_, _) => { incrementalCalled = true; return true; },
                    SetSelectedHosts = _ => { },
                    SetupAssetVisibilityButtons = () => { },
                    SetMenuItemsEnabled = () => menusUpdated = true
                });

            Assert.True(incrementalCalled);
            Assert.False(fullPopulateCalled);
            Assert.True(autocompleteRefreshed);
            Assert.True(menusUpdated);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void HandleAssetPropertyChanged_CoalescesNotificationsInsidePropertyChangeBatch()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost host1 = AddTestHost(archive, "mrkr_1");
            AssetHost host2 = AddTestHost(archive, "mrkr_2");
            var coordinator = new ArchiveEventSyncCoordinator();

            int flushCount = 0;
            IReadOnlyCollection<AssetHost> flushedHosts = null;
            int immediateUpdates = 0;

            using (coordinator.BeginPropertyChangeBatch((hosts, _, _) =>
            {
                flushCount++;
                flushedHosts = hosts;
            }))
            {
                Assert.True(coordinator.IsPropertyChangeBatchActive);

                coordinator.HandleAssetPropertyChanged(
                    host1,
                    hard: false,
                    flushHistory: (_, _) => { },
                    enableTextureDisplay: _ => { },
                    refreshReferencedTransforms: _ => { },
                    updateListView: _ => immediateUpdates++,
                    notifyStateChanged: () => immediateUpdates++);

                coordinator.HandleAssetPropertyChanged(
                    host2,
                    hard: false,
                    flushHistory: (_, _) => { },
                    enableTextureDisplay: _ => { },
                    refreshReferencedTransforms: _ => { },
                    updateListView: _ => immediateUpdates++,
                    notifyStateChanged: () => immediateUpdates++);

                Assert.Equal(0, flushCount);
                Assert.Equal(0, immediateUpdates);
            }

            Assert.False(coordinator.IsPropertyChangeBatchActive);
            Assert.Equal(1, flushCount);
            Assert.Equal(2, flushedHosts.Count);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void FlushCoalescedPropertyChanges_SkipsWhenDisposedOrEmpty()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost host = AddTestHost(archive, "mrkr_x");
            int called = 0;

            ArchiveEventSyncCoordinator.FlushCoalescedPropertyChanges(
                isDisposed: true,
                updatedHosts: [host],
                movedAssetIDs: new HashSet<uint>(),
                movedMarkerIDs: new HashSet<uint>(),
                refreshReferencedTransforms: (_, _) => called++,
                updateListView: _ => called++,
                notifyStateChanged: () => called++);
            Assert.Equal(0, called);

            ArchiveEventSyncCoordinator.FlushCoalescedPropertyChanges(
                isDisposed: false,
                updatedHosts: [],
                movedAssetIDs: new HashSet<uint>(),
                movedMarkerIDs: new HashSet<uint>(),
                refreshReferencedTransforms: (_, _) => called++,
                updateListView: _ => called++,
                notifyStateChanged: () => called++);
            Assert.Equal(0, called);

            ArchiveEventSyncCoordinator.FlushCoalescedPropertyChanges(
                isDisposed: false,
                updatedHosts: [host],
                movedAssetIDs: new HashSet<uint> { host.AssetID },
                movedMarkerIDs: new HashSet<uint>(),
                refreshReferencedTransforms: (_, _) => called++,
                updateListView: _ => called++,
                notifyStateChanged: () => called++);
            Assert.Equal(3, called);
        }
        finally
        {
            archive.Dispose();
        }
    }
}
