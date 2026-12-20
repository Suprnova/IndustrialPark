using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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

    private static AssetHost AddTestTextureHost(Archive archive, string name)
    {
        int layer = archive.LayerCount > 0 ? 0 : archive.AddLayer(LayerType.Default);
        var rwVersion = new RWVersion(3, 5, 0, 0);
        byte[] pixels =
        [
            255, 0, 0, 255, 255, 0, 0, 255,
            255, 0, 0, 255, 255, 0, 0, 255
        ];
        var native = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                textureName = name,
                alphaName = "",
                width = 2,
                height = 2,
                mipMapCount = 1,
                addressModeU = RenderWareFile.Sections.TextureAddressMode.TEXTUREADDRESSWRAP,
                addressModeV = RenderWareFile.Sections.TextureAddressMode.TEXTUREADDRESSWRAP,
                filterMode = TextureFilterMode.FILTERLINEAR,
                bitDepth = 32,
                platformType = TexturePlatformID.PCD3D8,
                compression = 0,
                hasAlpha = true,
                rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                type = 4,
                mipMaps = [new MipMapEntry(pixels.Length, pixels)],
            },
            textureNativeExtension = new Extension_0003()
        };

        byte[] txdBytes = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(native), rwVersion);
        var rwtx = new AssetRWTX(name, txdBytes);
        archive.AddNewAsset(rwtx, layer);
        return archive.GetHost(rwtx.assetID);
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

    [Fact]
    public void WireArchiveSubscriptions_MarshalsHostAddedAndRemovedThroughRunOnUiThreadWhenInvokedOffThread()
    {
        var archive = CreateArchive();
        try
        {
            var subscriptions = new Dictionary<AssetHost, Action>();
            var autocompleteTracker = new AssetAutocompleteTracker();
            var uiQueue = new ConcurrentQueue<Action>();
            int runOnUiThreadCalls = 0;

            var observedThreads = new List<(string EventName, int ThreadId)>();

            ArchiveEventSyncCoordinator.WireArchiveSubscriptions(
                archive,
                subscriptions,
                autocompleteTracker,
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (kind, _, _, _) => observedThreads.Add(($"notify:{kind}", Environment.CurrentManagedThreadId)),
                    RecordTransformMutation = (_, _) => observedThreads.Add(("transform", Environment.CurrentManagedThreadId)),
                    RunOnUiThread = action =>
                    {
                        Interlocked.Increment(ref runOnUiThreadCalls);
                        uiQueue.Enqueue(action);
                    },
                    TryRebindAssetEditor = (_, _) => observedThreads.Add(("rebind", Environment.CurrentManagedThreadId)),
                    IsAssetDataSwap = (_, _) => false,
                    CloseAssetEditor = _ => observedThreads.Add(("close-editor", Environment.CurrentManagedThreadId)),
                    AddAssetToHistory = _ => observedThreads.Add(("history-add", Environment.CurrentManagedThreadId)),
                    RemoveAssetFromHistory = _ => observedThreads.Add(("history-remove", Environment.CurrentManagedThreadId)),
                    UnselectHost = _ => observedThreads.Add(("unselect", Environment.CurrentManagedThreadId)),
                    RemoveTexture = (_, _, _) => { },
                    OnHostPropertyChanged = (_, _) => { },
                    ResetAndBindUndoTransactions = () => { },
                    SetupArchiveUndoBuffer = () => { },
                    NotifyAssetReferencesChanged = () => { }
                });

            int uiThreadId = Environment.CurrentManagedThreadId;
            int workerThreadId = -1;
            AssetHost addedHost = null;

            var addWorker = new Thread(() =>
            {
                workerThreadId = Environment.CurrentManagedThreadId;
                addedHost = AddTestHost(archive, "mrkr_bg_marshal");
            });
            addWorker.Start();
            addWorker.Join();

            // Nothing should have mutated subscriptions or editor callbacks on the worker thread yet.
            Assert.NotEqual(uiThreadId, workerThreadId);
            Assert.Equal(1, runOnUiThreadCalls);
            Assert.Empty(subscriptions);
            Assert.DoesNotContain(observedThreads, e => e.EventName is "rebind" or "history-add");

            // Drain queued UI actions on the UI thread.
            while (uiQueue.TryDequeue(out Action uiAction))
                uiAction();

            Assert.True(subscriptions.ContainsKey(addedHost));
            Assert.Contains(observedThreads, e => e.EventName == "rebind" && e.ThreadId == uiThreadId);
            Assert.Contains(observedThreads, e => e.EventName == "history-add" && e.ThreadId == uiThreadId);
            Assert.Contains(observedThreads, e => e.EventName.StartsWith("notify:", StringComparison.Ordinal) && e.ThreadId == uiThreadId);

            // Now remove from a worker thread and verify removal updates are also marshaled.
            var removeWorker = new Thread(() => archive.RemoveAsset(addedHost.AssetID));
            removeWorker.Start();
            removeWorker.Join();

            Assert.Equal(2, runOnUiThreadCalls);
            Assert.True(subscriptions.ContainsKey(addedHost));
            Assert.DoesNotContain(observedThreads, e => e.EventName is "unselect" or "history-remove" or "close-editor");

            while (uiQueue.TryDequeue(out Action uiAction))
                uiAction();

            Assert.False(subscriptions.ContainsKey(addedHost));
            Assert.Contains(observedThreads, e => e.EventName == "unselect" && e.ThreadId == uiThreadId);
            Assert.Contains(observedThreads, e => e.EventName == "history-remove" && e.ThreadId == uiThreadId);
            Assert.Contains(observedThreads, e => e.EventName == "close-editor" && e.ThreadId == uiThreadId);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void HandleAssetPropertyChanged_MarshalsThroughRunOnUiThreadWhenInvokedOffThread()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost host = AddTestHost(archive, "mrkr_prop_bg");
            var coordinator = new ArchiveEventSyncCoordinator();
            var uiQueue = new ConcurrentQueue<Action>();
            int runOnUiThreadCalls = 0;
            var callbackThreads = new List<(string Name, int ThreadId)>();

            int uiThreadId = Environment.CurrentManagedThreadId;
            int workerThreadId = -1;

            var worker = new Thread(() =>
            {
                workerThreadId = Environment.CurrentManagedThreadId;
                coordinator.HandleAssetPropertyChanged(
                    host,
                    hard: false,
                    flushHistory: (_, _) => callbackThreads.Add(("flush-history", Environment.CurrentManagedThreadId)),
                    enableTextureDisplay: _ => { },
                    refreshReferencedTransforms: _ => callbackThreads.Add(("refresh-transforms", Environment.CurrentManagedThreadId)),
                    updateListView: _ => callbackThreads.Add(("update-listview", Environment.CurrentManagedThreadId)),
                    notifyStateChanged: () => callbackThreads.Add(("notify-state", Environment.CurrentManagedThreadId)),
                    runOnUiThread: action =>
                    {
                        Interlocked.Increment(ref runOnUiThreadCalls);
                        uiQueue.Enqueue(action);
                    });
            });
            worker.Start();
            worker.Join();

            Assert.NotEqual(uiThreadId, workerThreadId);
            Assert.Equal(1, runOnUiThreadCalls);
            Assert.Empty(callbackThreads);

            while (uiQueue.TryDequeue(out Action uiAction))
                uiAction();

            Assert.Equal(
                [
                    ("flush-history", uiThreadId),
                    ("refresh-transforms", uiThreadId),
                    ("update-listview", uiThreadId),
                    ("notify-state", uiThreadId)
                ],
                callbackThreads);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void WireArchiveSubscriptions_SkipsQueuedHostAddedAndRemovedWhenArchiveBecomesInactive()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost existingTextureHost = AddTestTextureHost(archive, "tex_existing");
            var subscriptions = new Dictionary<AssetHost, Action>();
            var autocompleteTracker = new AssetAutocompleteTracker();
            var uiQueue = new Queue<Action>();
            var checkedArchives = new List<Archive>();
            var notifications = new List<ArchiveRefreshKind>();
            var transformMutations = new List<uint>();
            var reboundEditors = new List<uint>();
            var addedToHistory = new List<uint>();
            var removedFromHistory = new List<uint>();
            var unselectedHosts = new List<uint>();
            var removedTextures = new List<uint>();
            var closedEditors = new List<uint>();
            int isAssetDataSwapCalls = 0;
            bool isArchiveActive = true;

            ArchiveEventSyncCoordinator.WireArchiveSubscriptions(
                archive,
                subscriptions,
                autocompleteTracker,
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (kind, _, _, _) => notifications.Add(kind),
                    RecordTransformMutation = (id, _) => transformMutations.Add(id),
                    RunOnUiThread = uiQueue.Enqueue,
                    IsArchiveActive = subscribedArchive =>
                    {
                        checkedArchives.Add(subscribedArchive);
                        return isArchiveActive;
                    },
                    TryRebindAssetEditor = (_, host) => reboundEditors.Add(host.AssetID),
                    IsAssetDataSwap = (_, _) =>
                    {
                        isAssetDataSwapCalls++;
                        return false;
                    },
                    CloseAssetEditor = host => closedEditors.Add(host.AssetID),
                    AddAssetToHistory = host => addedToHistory.Add(host.AssetID),
                    RemoveAssetFromHistory = id => removedFromHistory.Add(id),
                    UnselectHost = host => unselectedHosts.Add(host.AssetID),
                    RemoveTexture = (_, _, id) => removedTextures.Add(id),
                    OnHostPropertyChanged = (_, _) => { },
                    ResetAndBindUndoTransactions = () => { },
                    SetupArchiveUndoBuffer = () => { },
                    NotifyAssetReferencesChanged = () => { }
                });

            Assert.True(subscriptions.ContainsKey(existingTextureHost));

            // Queue both HostAdded and HostRemoved callbacks before flipping IsArchiveActive to false.
            AssetHost queuedAddedHost = AddTestHost(archive, "mrkr_queued_add");
            archive.RemoveAsset(existingTextureHost.AssetID);
            Assert.Equal(2, uiQueue.Count);

            // Clear any synchronous LayerMetadata notifications emitted during archive mutation
            // so we isolate effects of draining the queued HostAdded / HostRemoved callbacks.
            notifications.Clear();

            isArchiveActive = false;

            while (uiQueue.Count > 0)
                uiQueue.Dequeue()();

            Assert.Equal(2, checkedArchives.Count);
            Assert.All(checkedArchives, a => Assert.Same(archive, a));

            Assert.Empty(notifications);
            Assert.Empty(transformMutations);
            Assert.Empty(reboundEditors);
            Assert.Empty(addedToHistory);
            Assert.Empty(removedFromHistory);
            Assert.Empty(unselectedHosts);
            Assert.Empty(removedTextures);
            Assert.Empty(closedEditors);
            Assert.Equal(0, isAssetDataSwapCalls);

            // hostPropertySubscriptions must not have tracked queuedAddedHost or untracked existingTextureHost.
            Assert.False(subscriptions.ContainsKey(queuedAddedHost));
            Assert.True(subscriptions.ContainsKey(existingTextureHost));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void WireArchiveSubscriptions_ProcessesCallbacksWhenArchiveIsActiveAndSkipsAfterReplacement()
    {
        var archive = CreateArchive();
        var replacementArchive = CreateArchive();
        try
        {
            var subscriptions = new Dictionary<AssetHost, Action>();
            var autocompleteTracker = new AssetAutocompleteTracker();
            var uiQueue = new Queue<Action>();
            Archive activeArchive = archive;

            var addedToHistory = new List<uint>();
            var removedFromHistory = new List<uint>();
            var unselectedHosts = new List<uint>();
            var removedTextures = new List<uint>();
            var reboundEditors = new List<uint>();
            var closedEditors = new List<uint>();
            var notifications = new List<ArchiveRefreshKind>();

            ArchiveEventSyncCoordinator.WireArchiveSubscriptions(
                archive,
                subscriptions,
                autocompleteTracker,
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (kind, _, _, _) => notifications.Add(kind),
                    RecordTransformMutation = (_, _) => { },
                    RunOnUiThread = uiQueue.Enqueue,
                    IsArchiveActive = subscribedArchive => ReferenceEquals(subscribedArchive, activeArchive),
                    TryRebindAssetEditor = (_, host) => reboundEditors.Add(host.AssetID),
                    IsAssetDataSwap = (_, _) => false,
                    CloseAssetEditor = host => closedEditors.Add(host.AssetID),
                    AddAssetToHistory = host => addedToHistory.Add(host.AssetID),
                    RemoveAssetFromHistory = id => removedFromHistory.Add(id),
                    UnselectHost = host => unselectedHosts.Add(host.AssetID),
                    RemoveTexture = (_, _, id) => removedTextures.Add(id),
                    OnHostPropertyChanged = (_, _) => { },
                    ResetAndBindUndoTransactions = () => { },
                    SetupArchiveUndoBuffer = () => { },
                    NotifyAssetReferencesChanged = () => { }
                });

            // While activeArchive == archive, queued callbacks execute normally.
            AssetHost texHost = AddTestTextureHost(archive, "tex_active");
            while (uiQueue.Count > 0)
                uiQueue.Dequeue()();

            Assert.Contains(texHost.AssetID, addedToHistory);
            Assert.Contains(texHost.AssetID, reboundEditors);
            Assert.True(subscriptions.ContainsKey(texHost));

            archive.RemoveAsset(texHost.AssetID);
            while (uiQueue.Count > 0)
                uiQueue.Dequeue()();

            Assert.Contains(texHost.AssetID, removedFromHistory);
            Assert.Contains(texHost.AssetID, unselectedHosts);
            Assert.Contains(texHost.AssetID, removedTextures);
            Assert.Contains(texHost.AssetID, closedEditors);
            Assert.False(subscriptions.ContainsKey(texHost));

            // Queue another add, then swap activeArchive to replacementArchive before draining.
            AssetHost staleHost = AddTestHost(archive, "mrkr_stale");
            notifications.Clear();
            activeArchive = replacementArchive;

            while (uiQueue.Count > 0)
                uiQueue.Dequeue()();

            Assert.DoesNotContain(staleHost.AssetID, addedToHistory);
            Assert.DoesNotContain(staleHost.AssetID, reboundEditors);
            Assert.False(subscriptions.ContainsKey(staleHost));
            Assert.Empty(notifications);
        }
        finally
        {
            archive.Dispose();
            replacementArchive.Dispose();
        }
    }
}
