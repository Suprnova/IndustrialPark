using EvilHop.Assets;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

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
            var subscriptions = new Dictionary<AssetHost, Action>();
            var autocompleteTracker = new AssetAutocompleteTracker();
            var addedToHistory = new List<uint>();
            var removedFromHistory = new List<uint>();
            var closedEditors = new List<uint>();
            var reboundEditors = new List<uint>();
            var refreshKinds = new List<ArchiveRefreshKind>();
            bool simulateDataSwap = false;

            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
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
            var applied = new List<ArchiveRefreshBatch>();
            var refreshCoordinator = new ArchiveRefreshCoordinator(
                action => action(),
                () => true,
                batch => applied.Add(batch));

            ArchiveViewRefreshCoordinator.RecordStateChange(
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
            var refreshCoordinator = new ArchiveRefreshCoordinator(a => a(), () => true, _ => { });
            bool populated = false;
            var emptyBatch = new ArchiveRefreshBatch(
                ArchiveRefreshKind.None, [], [], [], [], new HashSet<uint>(), new HashSet<uint>(), false, false);

            ArchiveViewRefreshCoordinator.RefreshArchiveView(
                archive,
                refreshCoordinator,
                emptyBatch,
                new ArchiveViewRefreshAdapters
                {
                    IsDisposed = () => true,
                    PopulateAssetListAndComboBox = () => populated = true
                });

            Assert.False(populated);

            ArchiveViewRefreshCoordinator.RefreshArchiveView(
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

            ArchiveViewRefreshCoordinator.RefreshArchiveView(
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
            var coordinator = new AssetPropertyChangeCoordinator();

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

            AssetPropertyChangeCoordinator.FlushCoalescedPropertyChanges(
                isDisposed: true,
                updatedHosts: [host],
                movedAssetIDs: new HashSet<uint>(),
                movedMarkerIDs: new HashSet<uint>(),
                refreshReferencedTransforms: (_, _) => called++,
                updateListView: _ => called++,
                notifyStateChanged: () => called++);
            Assert.Equal(0, called);

            AssetPropertyChangeCoordinator.FlushCoalescedPropertyChanges(
                isDisposed: false,
                updatedHosts: [],
                movedAssetIDs: new HashSet<uint>(),
                movedMarkerIDs: new HashSet<uint>(),
                refreshReferencedTransforms: (_, _) => called++,
                updateListView: _ => called++,
                notifyStateChanged: () => called++);
            Assert.Equal(0, called);

            AssetPropertyChangeCoordinator.FlushCoalescedPropertyChanges(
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

            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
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
            var coordinator = new AssetPropertyChangeCoordinator();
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

            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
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

            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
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

    [Fact]
    public void WireArchiveSubscriptions_SynchronizesReferencedTransformIndexAcrossLoadAddRemovePropertyEditsSwapsAndRebind()
    {
        const uint targetA = 0x81000001u;
        const uint targetB = 0x81000002u;
        const uint markerA = 0x81000003u;
        const uint markerB = 0x81000004u;

        var archive = CreateArchive();
        var secondArchive = CreateArchive();
        try
        {
            int layer = archive.AddLayer(LayerType.Default);

            // Initial host already present before WireArchiveSubscriptions
            var initialSfxSeed = AssetHost.FromEvilHop(new SoundFXAsset
            {
                Id = new AssetId(0x81000009u),
                Name = "INIT_EVIL_SFX",
                Positional = true,
                PlayFromEntity = true,
                AttachId = new AssetId(targetA),
            }, GameVersion.BFBB, Platform.GameCube);
            AssetHost initialSfxHost = archive.ImportAssetHosts([initialSfxSeed.ToAssetRecord()], layer, overwrite: true)[0];
            var initialSfx = (SoundFXAsset)initialSfxHost.EvilHopAsset;

            var subscriptions = new Dictionary<AssetHost, Action>(ReferenceEqualityComparer.Instance);
            var autocompleteTracker = new AssetAutocompleteTracker();
            var index = new ReferencedTransformIndex();
            var propertyChangeCoordinator = new AssetPropertyChangeCoordinator();

            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
                archive,
                subscriptions,
                autocompleteTracker,
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (_, _, _, _) => { },
                    RecordTransformMutation = (_, _) => { },
                    RunOnUiThread = action => action(),
                    IsArchiveActive = _ => true,
                    OnHostPropertyChanged = (host, hard) => propertyChangeCoordinator.HandleAssetPropertyChanged(
                        host,
                        hard,
                        flushHistory: null,
                        enableTextureDisplay: null,
                        refreshReferencedTransforms: null,
                        updateListView: null,
                        notifyStateChanged: null,
                        referencedTransformIndex: index),
                },
                index);

            // 1. Initial load populated the index
            var found = new List<AssetHost>();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetA }, new HashSet<uint>(), found);
            Assert.Equal([initialSfxHost], found);

            // 2. Host added updates the index (EvilHop SoundFX + two EvilHop Teleports)
            var evilSfxSeed = AssetHost.FromEvilHop(new SoundFXAsset
            {
                Id = new AssetId(0x81000010u),
                Name = "ADDED_EVIL_SFX",
                Positional = true,
                PlayFromEntity = true,
                AttachId = new AssetId(targetA),
            }, GameVersion.BFBB, Platform.GameCube);
            AssetHost evilSfxHost = archive.ImportAssetHosts([evilSfxSeed.ToAssetRecord()], layer, overwrite: true)[0];
            var evilSfx = (SoundFXAsset)evilSfxHost.EvilHopAsset;

            var firstTeleportAsset = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
                DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
            firstTeleportAsset.Id = new AssetId(0x81000012u);
            firstTeleportAsset.Name = "ADDED_FIRST_TELEPORT";
            firstTeleportAsset.MarkerId = new AssetId(markerA);
            AssetHost firstTeleportHost = archive.ImportAssetHosts(
                [AssetHost.FromEvilHop(firstTeleportAsset, GameVersion.BFBB, Platform.GameCube).ToAssetRecord()],
                layer,
                overwrite: true)[0];
            var firstTeleport = (TeleportDynamicAsset)firstTeleportHost.EvilHopAsset;

            var evilTeleportAsset = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
                DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
            evilTeleportAsset.Id = new AssetId(0x81000011u);
            evilTeleportAsset.Name = "ADDED_EVIL_TELEPORT";
            evilTeleportAsset.MarkerId = new AssetId(markerA);
            AssetHost evilTeleportHost = archive.ImportAssetHosts(
                [AssetHost.FromEvilHop(evilTeleportAsset, GameVersion.BFBB, Platform.GameCube).ToAssetRecord()],
                layer,
                overwrite: true)[0];
            var evilTeleport = (TeleportDynamicAsset)evilTeleportHost.EvilHopAsset;

            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetA, markerA }, new HashSet<uint> { markerA }, found);
            Assert.Equal(4, found.Count);
            Assert.Contains(initialSfxHost, found);
            Assert.Contains(evilSfxHost, found);
            Assert.Contains(firstTeleportHost, found);
            Assert.Contains(evilTeleportHost, found);

            // 3. Reference property edits re-index cleanly with no stale entries
            // 3a. Initial SFX host: change AttachId targetA -> targetB, then detach
            initialSfx.AttachId = new AssetId(targetB);
            initialSfxHost.NotifyAssetChanged(false);

            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetA }, new HashSet<uint>(), found);
            Assert.Equal([evilSfxHost], found);

            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
            Assert.Equal([initialSfxHost], found);

            initialSfx.PlayFromEntity = false;
            initialSfxHost.NotifyAssetChanged(false);
            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
            Assert.Empty(found);

            // 3b. EvilHop SoundFXAsset: AttachId -> targetB, Positional -> false, Positional -> true & PlayFromEntity -> false
            evilSfx.AttachId = new AssetId(targetB);
            evilSfxHost.NotifyAssetChanged(false);
            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetA }, new HashSet<uint>(), found);
            Assert.Empty(found);
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
            Assert.Equal([evilSfxHost], found);

            evilSfx.Positional = false;
            evilSfxHost.NotifyAssetChanged(false);
            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
            Assert.Empty(found);

            evilSfx.Positional = true;
            evilSfx.PlayFromEntity = false;
            evilSfxHost.NotifyAssetChanged(false);
            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
            Assert.Empty(found);

            evilSfx.PlayFromEntity = true;
            evilSfxHost.NotifyAssetChanged(false);
            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
            Assert.Equal([evilSfxHost], found);

            // 3c. MarkerId edits on both teleports
            firstTeleport.MarkerId = new AssetId(markerB);
            firstTeleportHost.NotifyAssetChanged(false);
            evilTeleport.MarkerId = new AssetId(markerB);
            evilTeleportHost.NotifyAssetChanged(false);

            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { markerA }, new HashSet<uint> { markerA }, found);
            Assert.Empty(found);
            index.CollectReferencedTransformHosts(new HashSet<uint> { markerB }, new HashSet<uint> { markerB }, found);
            Assert.Equal(2, found.Count);
            Assert.Contains(firstTeleportHost, found);
            Assert.Contains(evilTeleportHost, found);

            // 4. Undo/redo data swap (remove old host + add new host with same AssetID and different AttachId)
            uint swappedAssetId = evilSfxHost.AssetID;
            archive.RemoveAsset(swappedAssetId);
            var swappedEvilSfxSeed = AssetHost.FromEvilHop(new SoundFXAsset
            {
                Id = new AssetId(swappedAssetId),
                Name = "SWAPPED_EVIL_SFX",
                Positional = true,
                PlayFromEntity = true,
                AttachId = new AssetId(targetA),
            }, GameVersion.BFBB, Platform.GameCube);
            AssetHost swappedEvilSfxHost = archive.ImportAssetHosts([swappedEvilSfxSeed.ToAssetRecord()], layer, overwrite: true)[0];

            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
            Assert.Empty(found);
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetA }, new HashSet<uint>(), found);
            Assert.Equal([swappedEvilSfxHost], found);

            // 5. Host removal cleans up index
            archive.RemoveAsset(swappedEvilSfxHost.AssetID);
            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetA }, new HashSet<uint>(), found);
            Assert.Empty(found);

            // 6. Rebinding to a new archive clears previous entries so disposed hosts are not retained
            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
                secondArchive,
                subscriptions,
                autocompleteTracker,
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (_, _, _, _) => { },
                    RecordTransformMutation = (_, _) => { },
                    RunOnUiThread = action => action(),
                    IsArchiveActive = _ => true,
                    OnHostPropertyChanged = (_, _) => { },
                },
                index);

            Assert.Equal(0, index.IndexedHostCount);
            Assert.Equal(0, index.IndexedAssetBucketCount);
            Assert.Equal(0, index.IndexedMarkerBucketCount);
        }
        finally
        {
            archive.Dispose();
            secondArchive.Dispose();
        }
    }

    [Fact]
    public void CommitAssetPropertyChanges_ReindexesBeforeFlushingAndRefreshesOnlyIndexedDependents()
    {
        const uint targetA = 0x82000001u;
        const uint targetB = 0x82000002u;

        var archive = CreateArchive();
        try
        {
            int layer = archive.AddLayer(LayerType.Default);
            var sfxSeed = AssetHost.FromEvilHop(new SoundFXAsset
            {
                Id = new AssetId(0x82000010u),
                Name = "COMMIT_SFX",
                Positional = true,
                PlayFromEntity = true,
                AttachId = new AssetId(targetA),
            }, GameVersion.BFBB, Platform.GameCube);
            AssetHost sfxHost = archive.ImportAssetHosts([sfxSeed.ToAssetRecord()], layer, overwrite: true)[0];
            var backedSfx = (SoundFXAsset)sfxHost.EvilHopAsset;

            var index = new ReferencedTransformIndex();
            index.Reset(archive.Hosts);

            var coordinator = new AssetPropertyChangeCoordinator();

            // Mutate AttachId and commit through CommitAssetPropertyChanges (which suppresses HandleAssetPropertyChanged)
            backedSfx.AttachId = new AssetId(targetB);
            var refreshedIds = new List<uint>();

            coordinator.CommitAssetPropertyChanges(
                archive,
                [sfxHost],
                hard: false,
                flushHistory: null,
                enableTextureDisplay: null,
                flushCoalesced: (_, _, _) =>
                {
                    ReferencedTransformRefreshCoordinator.RefreshReferencedTransformMatrices(
                        index,
                        targetA,
                        isMarker: false,
                        id => refreshedIds.Add(id));
                    Assert.Empty(refreshedIds);

                    ReferencedTransformRefreshCoordinator.RefreshReferencedTransformMatrices(
                        index,
                        targetB,
                        isMarker: false,
                        id => refreshedIds.Add(id));
                },
                referencedTransformIndex: index);

            Assert.Equal([sfxHost.AssetID], refreshedIds);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void HandleAssetPropertyChanged_ReindexesLegacyAssetSfxAndTeleportHostsCleanly()
    {
        const uint targetA = 0x83000001u;
        const uint targetB = 0x83000002u;
        const uint markerA = 0x83000003u;
        const uint markerB = 0x83000004u;

        var evilSfx = new SoundFXAsset
        {
            Id = new AssetId(0x83000010u),
            Name = "EVIL_ONLY_SFX",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(targetA),
        };
        var sfxHost = AssetHost.FromEvilHop(evilSfx, GameVersion.BFBB, Platform.GameCube);

        var evilTeleport = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        evilTeleport.Id = new AssetId(0x83000011u);
        evilTeleport.Name = "EVIL_ONLY_TELEPORT";
        evilTeleport.MarkerId = new AssetId(markerA);
        var teleportHost = AssetHost.FromEvilHop(evilTeleport, GameVersion.BFBB, Platform.GameCube);

        var index = new ReferencedTransformIndex();
        index.Reset([sfxHost, teleportHost]);

        var coordinator = new AssetPropertyChangeCoordinator();
        var found = new List<AssetHost>();

        // Change SoundFXAsset.AttachId targetA -> targetB
        evilSfx.AttachId = new AssetId(targetB);
        coordinator.HandleAssetPropertyChanged(
            sfxHost,
            hard: false,
            flushHistory: null,
            enableTextureDisplay: null,
            refreshReferencedTransforms: null,
            updateListView: null,
            notifyStateChanged: null,
            referencedTransformIndex: index);

        index.CollectReferencedTransformHosts(new HashSet<uint> { targetA }, new HashSet<uint>(), found);
        Assert.Empty(found);
        index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
        Assert.Equal([sfxHost], found);

        // Toggle SoundFXAsset.PlayFromEntity -> false
        evilSfx.PlayFromEntity = false;
        coordinator.HandleAssetPropertyChanged(
            sfxHost,
            hard: false,
            flushHistory: null,
            enableTextureDisplay: null,
            refreshReferencedTransforms: null,
            updateListView: null,
            notifyStateChanged: null,
            referencedTransformIndex: index);

        found.Clear();
        index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
        Assert.Empty(found);

        // Change TeleportDynamicAsset.MarkerId markerA -> markerB
        evilTeleport.MarkerId = new AssetId(markerB);
        coordinator.HandleAssetPropertyChanged(
            teleportHost,
            hard: false,
            flushHistory: null,
            enableTextureDisplay: null,
            refreshReferencedTransforms: null,
            updateListView: null,
            notifyStateChanged: null,
            referencedTransformIndex: index);

        found.Clear();
        index.CollectReferencedTransformHosts(new HashSet<uint> { markerA }, new HashSet<uint> { markerA }, found);
        Assert.Empty(found);
        index.CollectReferencedTransformHosts(new HashSet<uint> { markerB }, new HashSet<uint> { markerB }, found);
        Assert.Equal([teleportHost], found);
    }

    [Fact]
    public void PropertyEdit_UpdatesReferencedTransformIndexOnceWithoutWrapperPost()
    {
        const uint targetA = 0x84000001u;
        const uint targetB = 0x84000002u;

        var archive = CreateArchive();
        try
        {
            int layer = archive.AddLayer(LayerType.Default);
            var sfxSeed = AssetHost.FromEvilHop(new SoundFXAsset
            {
                Id = new AssetId(0x84000010u),
                Name = "SINGLE_UPDATE_SFX",
                Positional = true,
                PlayFromEntity = true,
                AttachId = new AssetId(targetA),
            }, GameVersion.BFBB, Platform.GameCube);
            AssetHost sfxHost = archive.ImportAssetHosts([sfxSeed.ToAssetRecord()], layer, overwrite: true)[0];
            var backedSfx = (SoundFXAsset)sfxHost.EvilHopAsset;

            var subscriptions = new Dictionary<AssetHost, Action>(ReferenceEqualityComparer.Instance);
            var autocompleteTracker = new AssetAutocompleteTracker();
            var index = new ReferencedTransformIndex();
            var propertyCoordinator = new AssetPropertyChangeCoordinator();
            var uiQueue = new Queue<Action>();

            int flushHistoryCalls = 0;
            int refreshCalls = 0;
            int listViewCalls = 0;
            int notifyStateCalls = 0;

            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
                archive,
                subscriptions,
                autocompleteTracker,
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (_, _, _, _) => { },
                    RecordTransformMutation = (_, _) => { },
                    RunOnUiThread = uiQueue.Enqueue,
                    IsArchiveActive = _ => true,
                    OnHostPropertyChanged = (host, hard) => propertyCoordinator.HandleAssetPropertyChanged(
                        host,
                        hard,
                        flushHistory: (_, _) => flushHistoryCalls++,
                        enableTextureDisplay: null,
                        refreshReferencedTransforms: _ => refreshCalls++,
                        updateListView: _ => listViewCalls++,
                        notifyStateChanged: () => notifyStateCalls++,
                        runOnUiThread: uiQueue.Enqueue,
                        referencedTransformIndex: index,
                        canContinue: () => true),
                },
                index);

            Assert.Empty(uiQueue);

            backedSfx.AttachId = new AssetId(targetB);

            sfxHost.NotifyAssetChanged(false);

            // Exactly one UI action is queued (owned by AssetPropertyChangeCoordinator, not duplicated by WireArchiveSubscriptions).
            Assert.Single(uiQueue);

            // Before draining the single queued UI callback, the index still reflects targetA.
            var found = new List<AssetHost>();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetA }, new HashSet<uint>(), found);
            Assert.Equal([sfxHost], found);

            uiQueue.Dequeue()();

            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetA }, new HashSet<uint>(), found);
            Assert.Empty(found);
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
            Assert.Equal([sfxHost], found);
            Assert.Equal(1, flushHistoryCalls);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(1, listViewCalls);
            Assert.Equal(1, notifyStateCalls);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void WireArchiveSubscriptions_DoesNotWrapOnHostPropertyChangedWithUpdateHost()
    {
        const uint targetA = 0x84100001u;
        const uint targetB = 0x84100002u;

        var archive = CreateArchive();
        try
        {
            int layer = archive.AddLayer(LayerType.Default);
            var sfxSeed = AssetHost.FromEvilHop(new SoundFXAsset
            {
                Id = new AssetId(0x84100010u),
                Name = "NO_WRAPPER_SFX",
                Positional = true,
                PlayFromEntity = true,
                AttachId = new AssetId(targetA),
            }, GameVersion.BFBB, Platform.GameCube);
            AssetHost sfxHost = archive.ImportAssetHosts([sfxSeed.ToAssetRecord()], layer, overwrite: true)[0];
            var backedSfx = (SoundFXAsset)sfxHost.EvilHopAsset;

            var subscriptions = new Dictionary<AssetHost, Action>(ReferenceEqualityComparer.Instance);
            var autocompleteTracker = new AssetAutocompleteTracker();
            var index = new ReferencedTransformIndex();
            var uiQueue = new Queue<Action>();
            int propertyCallbackCalls = 0;

            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
                archive,
                subscriptions,
                autocompleteTracker,
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (_, _, _, _) => { },
                    RecordTransformMutation = (_, _) => { },
                    RunOnUiThread = uiQueue.Enqueue,
                    IsArchiveActive = _ => true,
                    OnHostPropertyChanged = (_, _) => propertyCallbackCalls++,
                },
                index);

            backedSfx.AttachId = new AssetId(targetB);

            sfxHost.NotifyAssetChanged(false);

            Assert.Equal(1, propertyCallbackCalls);
            Assert.Empty(uiQueue);

            // WireArchiveSubscriptions no longer runs UpdateHost on property edits.
            var found = new List<AssetHost>();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetA }, new HashSet<uint>(), found);
            Assert.Equal([sfxHost], found);
            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
            Assert.Empty(found);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void CommitAssetPropertyChanges_UpdatesIndexOnceWithZeroReentrantUiPosts()
    {
        const uint targetA = 0x85000001u;
        const uint targetB = 0x85000002u;

        var archive = CreateArchive();
        try
        {
            int layer = archive.AddLayer(LayerType.Default);
            var sfxSeed = AssetHost.FromEvilHop(new SoundFXAsset
            {
                Id = new AssetId(0x85000010u),
                Name = "COMMIT_NO_REENTRANT_SFX",
                Positional = true,
                PlayFromEntity = true,
                AttachId = new AssetId(targetA),
            }, GameVersion.BFBB, Platform.GameCube);
            AssetHost sfxHost = archive.ImportAssetHosts([sfxSeed.ToAssetRecord()], layer, overwrite: true)[0];
            var backedSfx = (SoundFXAsset)sfxHost.EvilHopAsset;

            var subscriptions = new Dictionary<AssetHost, Action>(ReferenceEqualityComparer.Instance);
            var autocompleteTracker = new AssetAutocompleteTracker();
            var index = new ReferencedTransformIndex();
            var propertyCoordinator = new AssetPropertyChangeCoordinator();
            var uiQueue = new Queue<Action>();

            int handlerFlushHistoryCalls = 0;
            int commitFlushHistoryCalls = 0;
            int flushCoalescedCalls = 0;

            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
                archive,
                subscriptions,
                autocompleteTracker,
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (_, _, _, _) => { },
                    RecordTransformMutation = (_, _) => { },
                    RunOnUiThread = uiQueue.Enqueue,
                    IsArchiveActive = _ => true,
                    OnHostPropertyChanged = (host, hard) => propertyCoordinator.HandleAssetPropertyChanged(
                        host,
                        hard,
                        flushHistory: (_, _) => handlerFlushHistoryCalls++,
                        enableTextureDisplay: null,
                        refreshReferencedTransforms: null,
                        updateListView: null,
                        notifyStateChanged: null,
                        runOnUiThread: uiQueue.Enqueue,
                        referencedTransformIndex: index,
                        canContinue: () => true),
                },
                index);

            backedSfx.AttachId = new AssetId(targetB);

            propertyCoordinator.CommitAssetPropertyChanges(
                archive,
                [sfxHost],
                hard: false,
                flushHistory: (_, _) => commitFlushHistoryCalls++,
                enableTextureDisplay: null,
                flushCoalesced: (_, _, _) => flushCoalescedCalls++,
                referencedTransformIndex: index,
                canContinue: () => true);

            // Commit suppresses re-entrant HandleAssetPropertyChanged before marshaling and WireArchiveSubscriptions has no wrapper.
            Assert.Empty(uiQueue);
            Assert.Equal(0, handlerFlushHistoryCalls);
            Assert.Equal(1, commitFlushHistoryCalls);
            Assert.Equal(1, flushCoalescedCalls);

            var found = new List<AssetHost>();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetA }, new HashSet<uint>(), found);
            Assert.Empty(found);
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
            Assert.Equal([sfxHost], found);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void HandleAssetPropertyChanged_DropsCallbackWhenCanContinueIsFalseBeforeOrAfterMarshaling()
    {
        const uint targetA = 0x86000001u;
        const uint targetB = 0x86000002u;

        var archive = CreateArchive();
        try
        {
            int layer = archive.AddLayer(LayerType.Default);
            var sfxSeed = AssetHost.FromEvilHop(new SoundFXAsset
            {
                Id = new AssetId(0x86000010u),
                Name = "GUARD_SFX",
                Positional = true,
                PlayFromEntity = true,
                AttachId = new AssetId(targetA),
            }, GameVersion.BFBB, Platform.GameCube);
            AssetHost sfxHost = archive.ImportAssetHosts([sfxSeed.ToAssetRecord()], layer, overwrite: true)[0];
            var backedSfx = (SoundFXAsset)sfxHost.EvilHopAsset;
            AssetHost texHost = AddTestTextureHost(archive, "tex_guard");

            var index = new ReferencedTransformIndex();
            index.Reset(archive.Hosts);
            var coordinator = new AssetPropertyChangeCoordinator();
            var uiQueue = new Queue<Action>();

            int flushHistoryCalls = 0;
            int enableTextureCalls = 0;
            int refreshCalls = 0;
            int listViewCalls = 0;
            int notifyStateCalls = 0;

            backedSfx.AttachId = new AssetId(targetB);

            // Case 1: canContinue is false before marshaling -> nothing queued and no callbacks invoked.
            coordinator.HandleAssetPropertyChanged(
                sfxHost,
                hard: false,
                flushHistory: (_, _) => flushHistoryCalls++,
                enableTextureDisplay: _ => enableTextureCalls++,
                refreshReferencedTransforms: _ => refreshCalls++,
                updateListView: _ => listViewCalls++,
                notifyStateChanged: () => notifyStateCalls++,
                runOnUiThread: uiQueue.Enqueue,
                referencedTransformIndex: index,
                canContinue: () => false);

            Assert.Empty(uiQueue);
            Assert.Equal(0, flushHistoryCalls);
            Assert.Equal(0, enableTextureCalls);
            Assert.Equal(0, refreshCalls);
            Assert.Equal(0, listViewCalls);
            Assert.Equal(0, notifyStateCalls);

            // Case 2: canContinue turns false after marshaling (editor disposed or archive switched before UI drain).
            bool canContinue = true;
            coordinator.HandleAssetPropertyChanged(
                sfxHost,
                hard: false,
                flushHistory: (_, _) => flushHistoryCalls++,
                enableTextureDisplay: _ => enableTextureCalls++,
                refreshReferencedTransforms: _ => refreshCalls++,
                updateListView: _ => listViewCalls++,
                notifyStateChanged: () => notifyStateCalls++,
                runOnUiThread: uiQueue.Enqueue,
                referencedTransformIndex: index,
                canContinue: () => canContinue);

            coordinator.HandleAssetPropertyChanged(
                texHost,
                hard: false,
                flushHistory: (_, _) => flushHistoryCalls++,
                enableTextureDisplay: _ => enableTextureCalls++,
                refreshReferencedTransforms: _ => refreshCalls++,
                updateListView: _ => listViewCalls++,
                notifyStateChanged: () => notifyStateCalls++,
                runOnUiThread: uiQueue.Enqueue,
                referencedTransformIndex: index,
                canContinue: () => canContinue);

            Assert.Equal(2, uiQueue.Count);

            canContinue = false;
            while (uiQueue.Count > 0)
                uiQueue.Dequeue()();

            Assert.Equal(0, flushHistoryCalls);
            Assert.Equal(0, enableTextureCalls);
            Assert.Equal(0, refreshCalls);
            Assert.Equal(0, listViewCalls);
            Assert.Equal(0, notifyStateCalls);

            // Index must not have been mutated by dropped callbacks.
            var found = new List<AssetHost>();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetA }, new HashSet<uint>(), found);
            Assert.Equal([sfxHost], found);
            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
            Assert.Empty(found);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void CommitAssetPropertyChanges_DropsWorkWhenCanContinueIsFalse()
    {
        const uint targetA = 0x87000001u;
        const uint targetB = 0x87000002u;

        var archive = CreateArchive();
        try
        {
            int layer = archive.AddLayer(LayerType.Default);
            var sfxSeed = AssetHost.FromEvilHop(new SoundFXAsset
            {
                Id = new AssetId(0x87000010u),
                Name = "COMMIT_GUARD_SFX",
                Positional = true,
                PlayFromEntity = true,
                AttachId = new AssetId(targetA),
            }, GameVersion.BFBB, Platform.GameCube);
            AssetHost sfxHost = archive.ImportAssetHosts([sfxSeed.ToAssetRecord()], layer, overwrite: true)[0];
            var backedSfx = (SoundFXAsset)sfxHost.EvilHopAsset;

            var index = new ReferencedTransformIndex();
            index.Reset(archive.Hosts);
            var coordinator = new AssetPropertyChangeCoordinator();

            int flushHistoryCalls = 0;
            int enableTextureCalls = 0;
            int flushCoalescedCalls = 0;

            backedSfx.AttachId = new AssetId(targetB);

            coordinator.CommitAssetPropertyChanges(
                archive,
                [sfxHost],
                hard: false,
                flushHistory: (_, _) => flushHistoryCalls++,
                enableTextureDisplay: _ => enableTextureCalls++,
                flushCoalesced: (_, _, _) => flushCoalescedCalls++,
                referencedTransformIndex: index,
                canContinue: () => false);

            Assert.Equal(0, flushHistoryCalls);
            Assert.Equal(0, enableTextureCalls);
            Assert.Equal(0, flushCoalescedCalls);

            var found = new List<AssetHost>();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetA }, new HashSet<uint>(), found);
            Assert.Equal([sfxHost], found);
            found.Clear();
            index.CollectReferencedTransformHosts(new HashSet<uint> { targetB }, new HashSet<uint>(), found);
            Assert.Empty(found);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ReferencedTransformRefreshCoordinator_PreservesZeroAllocationFastPath()
    {
        const uint targetAssetId = 0x88000001u;
        const uint targetMarkerId = 0x88000002u;

        var sfxHost = AssetHost.FromEvilHop(new SoundFXAsset
        {
            Id = new AssetId(0x88000010u),
            Name = "ZERO_ALLOC_SFX",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(targetAssetId),
        }, GameVersion.BFBB, Platform.GameCube);

        var teleportAsset = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        teleportAsset.Id = new AssetId(0x88000011u);
        teleportAsset.Name = "ZERO_ALLOC_TELEPORT";
        teleportAsset.MarkerId = new AssetId(targetMarkerId);
        var teleportHost = AssetHost.FromEvilHop(teleportAsset, GameVersion.BFBB, Platform.GameCube);

        var index = new ReferencedTransformIndex();
        index.Reset([sfxHost, teleportHost]);

        var movedAssets = new HashSet<uint> { targetAssetId, targetMarkerId };
        var movedMarkers = new HashSet<uint> { targetMarkerId };
        int refreshedCount = 0;
        Action<uint> recalc = _ => refreshedCount++;

        // Warmup JIT and caches
        ReferencedTransformRefreshCoordinator.RefreshReferencedTransformMatrices(index, movedAssets, movedMarkers, recalc);
        Assert.Equal(2, refreshedCount);

        refreshedCount = 0;
        long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
        ReferencedTransformRefreshCoordinator.RefreshReferencedTransformMatrices(index, movedAssets, movedMarkers, recalc);
        long allocBytes = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;

        Assert.Equal(2, refreshedCount);
        Assert.Equal(0, allocBytes);
    }

    [Fact]
    public void SetAssetData_PreservesIsInvisibleForHiddenAndVisibleHosts()
    {
        var archive = CreateArchive();
        try
        {
            int layer = archive.AddLayer(LayerType.Default);

            // EvilHop-backed hosts (hidden and visible)
            AssetHost evilHidden = AddTestHost(archive, "mrkr_hidden");
            evilHidden.IsInvisible = true;
            AssetHost evilVisible = AddTestHost(archive, "mrkr_visible");
            evilVisible.IsInvisible = false;

            // Legacy-backed hosts (hidden and visible)
            var legacyHiddenAsset = new DynaEnemyIN2Rat("SIMP_HIDDEN", Vector3.Zero);
            archive.AddNewAsset(legacyHiddenAsset, layer);
            AssetHost legacyHidden = archive.GetHost(legacyHiddenAsset.assetID);
            legacyHidden.IsInvisible = true;

            var legacyVisibleAsset = new DynaEnemyIN2Rat("SIMP_VISIBLE", Vector3.Zero);
            archive.AddNewAsset(legacyVisibleAsset, layer);
            AssetHost legacyVisible = archive.GetHost(legacyVisibleAsset.assetID);
            legacyVisible.IsInvisible = false;

            archive.SetAssetData(evilHidden.AssetID, evilHidden.ToAssetRecord().Data, archive.Game, archive.Platform);
            archive.SetAssetData(evilVisible.AssetID, evilVisible.ToAssetRecord().Data, archive.Game, archive.Platform);
            archive.SetAssetData(legacyHidden.AssetID, legacyHidden.ToAssetRecord().Data, archive.Game, archive.Platform);
            archive.SetAssetData(legacyVisible.AssetID, legacyVisible.ToAssetRecord().Data, archive.Game, archive.Platform);

            AssetHost replacedEvilHidden = archive.GetHost(evilHidden.AssetID);
            AssetHost replacedEvilVisible = archive.GetHost(evilVisible.AssetID);
            AssetHost replacedLegacyHidden = archive.GetHost(legacyHidden.AssetID);
            AssetHost replacedLegacyVisible = archive.GetHost(legacyVisible.AssetID);

            Assert.NotSame(evilHidden, replacedEvilHidden);
            Assert.NotSame(evilVisible, replacedEvilVisible);
            Assert.NotSame(legacyHidden, replacedLegacyHidden);
            Assert.NotSame(legacyVisible, replacedLegacyVisible);

            Assert.True(replacedEvilHidden.IsInvisible);
            Assert.False(replacedEvilVisible.IsInvisible);
            Assert.True(replacedLegacyHidden.IsInvisible);
            Assert.False(replacedLegacyVisible.IsInvisible);

            if (replacedLegacyHidden.LegacyAsset != null)
                Assert.True(replacedLegacyHidden.LegacyAsset.isInvisible);
            if (replacedLegacyVisible.LegacyAsset != null)
                Assert.False(replacedLegacyVisible.LegacyAsset.isInvisible);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void WireArchiveSubscriptions_DataSwapRestoresSelectionOnReplacementHostWithoutStaleReferences()
    {
        var archive = CreateArchive();
        try
        {
            var subscriptions = new Dictionary<AssetHost, Action>(ReferenceEqualityComparer.Instance);
            var autocompleteTracker = new AssetAutocompleteTracker();
            var selectionManager = new AssetSelectionManager();
            var events = new List<string>();
            bool isDataSwap = false;

            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
                archive,
                subscriptions,
                autocompleteTracker,
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (_, assetId, added, _) =>
                    {
                        if (assetId.HasValue && added.HasValue)
                            events.Add(added.Value ? $"notify-add:{assetId.Value:X8}" : $"notify-remove:{assetId.Value:X8}");
                    },
                    RecordTransformMutation = (_, _) => { },
                    RunOnUiThread = action => action(),
                    IsArchiveActive = _ => true,
                    IsAssetDataSwap = (_, _) => isDataSwap,
                    IsHostSelected = selectionManager.IsSelected,
                    SelectHost = host =>
                    {
                        events.Add($"select:{host.AssetID:X8}");
                        selectionManager.Select(host);
                    },
                    UnselectHost = host =>
                    {
                        events.Add($"unselect:{host.AssetID:X8}");
                        selectionManager.Unselect(host);
                    },
                });

            AssetHost originalHost = AddTestHost(archive, "mrkr_swap_select");
            selectionManager.SetSelected(originalHost);
            Assert.True(selectionManager.IsSelected(originalHost));
            events.Clear();

            isDataSwap = true;
            archive.SetAssetData(originalHost.AssetID, originalHost.ToAssetRecord().Data, archive.Game, archive.Platform);
            isDataSwap = false;

            AssetHost replacementHost = archive.GetHost(originalHost.AssetID);
            Assert.NotSame(originalHost, replacementHost);

            Assert.False(originalHost.IsSelected);
            Assert.False(selectionManager.IsSelected(originalHost));
            Assert.True(replacementHost.IsSelected);
            Assert.True(selectionManager.IsSelected(replacementHost));

            AssetHost selected = Assert.Single(selectionManager.SelectedHosts);
            Assert.Same(replacementHost, selected);
            Assert.Equal(1, selectionManager.SelectedAssetCount);

            int selectIndex = events.IndexOf($"select:{originalHost.AssetID:X8}");
            int notifyAddIndex = events.IndexOf($"notify-add:{originalHost.AssetID:X8}");
            Assert.True(selectIndex >= 0);
            Assert.True(notifyAddIndex > selectIndex);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void WireArchiveSubscriptions_DataSwapPreservesMultiSelection()
    {
        var archive = CreateArchive();
        try
        {
            var subscriptions = new Dictionary<AssetHost, Action>(ReferenceEqualityComparer.Instance);
            var autocompleteTracker = new AssetAutocompleteTracker();
            var selectionManager = new AssetSelectionManager();
            bool isDataSwap = false;

            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
                archive,
                subscriptions,
                autocompleteTracker,
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (_, _, _, _) => { },
                    RecordTransformMutation = (_, _) => { },
                    RunOnUiThread = action => action(),
                    IsArchiveActive = _ => true,
                    IsAssetDataSwap = (_, _) => isDataSwap,
                    IsHostSelected = selectionManager.IsSelected,
                    SelectHost = selectionManager.Select,
                    UnselectHost = selectionManager.Unselect,
                });

            AssetHost host1 = AddTestHost(archive, "mrkr_multi_1");
            AssetHost host2 = AddTestHost(archive, "mrkr_multi_2");
            selectionManager.SetSelected(host1, host2);

            isDataSwap = true;
            archive.SetAssetData(host1.AssetID, host1.ToAssetRecord().Data, archive.Game, archive.Platform);
            isDataSwap = false;

            AssetHost replacedHost1 = archive.GetHost(host1.AssetID);
            Assert.NotSame(host1, replacedHost1);
            Assert.Equal(2, selectionManager.SelectedAssetCount);
            Assert.True(selectionManager.IsSelected(replacedHost1));
            Assert.True(selectionManager.IsSelected(host2));
            Assert.False(selectionManager.IsSelected(host1));
            Assert.Contains(replacedHost1, selectionManager.SelectedHosts);
            Assert.Contains(host2, selectionManager.SelectedHosts);
            Assert.DoesNotContain(host1, selectionManager.SelectedHosts);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void WireArchiveSubscriptions_DataSwapKeepsUnselectedUnselectedAndHandlesNonSwapRemoval()
    {
        var archive = CreateArchive();
        try
        {
            var subscriptions = new Dictionary<AssetHost, Action>(ReferenceEqualityComparer.Instance);
            var autocompleteTracker = new AssetAutocompleteTracker();
            var selectionManager = new AssetSelectionManager();
            bool isArchiveActive = true;
            bool isDataSwap = false;

            ArchiveSubscriptionCoordinator.WireArchiveSubscriptions(
                archive,
                subscriptions,
                autocompleteTracker,
                new ArchiveEventSyncAdapters
                {
                    InitializeAutocompleteNames = _ => { },
                    NotifyArchiveStateChanged = (_, _, _, _) => { },
                    RecordTransformMutation = (_, _) => { },
                    RunOnUiThread = action => action(),
                    IsArchiveActive = _ => isArchiveActive,
                    IsAssetDataSwap = (_, _) => isDataSwap,
                    IsHostSelected = selectionManager.IsSelected,
                    SelectHost = selectionManager.Select,
                    UnselectHost = selectionManager.Unselect,
                });

            // 1. Unselected swapped host stays unselected
            AssetHost unselectedHost = AddTestHost(archive, "mrkr_unselected");
            isDataSwap = true;
            archive.SetAssetData(unselectedHost.AssetID, unselectedHost.ToAssetRecord().Data, archive.Game, archive.Platform);
            isDataSwap = false;

            AssetHost replacedUnselected = archive.GetHost(unselectedHost.AssetID);
            Assert.NotSame(unselectedHost, replacedUnselected);
            Assert.False(replacedUnselected.IsSelected);
            Assert.False(selectionManager.IsSelected(replacedUnselected));
            Assert.Empty(selectionManager.SelectedHosts);

            // 2. Non-swap removal unselects host and re-adding the same ID does not select it
            AssetHost removedHost = AddTestHost(archive, "mrkr_removed");
            AssetRecord removedRecord = removedHost.ToAssetRecord();
            selectionManager.SetSelected(removedHost);

            archive.RemoveAsset(removedHost.AssetID);
            Assert.False(removedHost.IsSelected);
            Assert.Empty(selectionManager.SelectedHosts);

            AssetHost readdedHost = archive.ImportAssetHosts([removedRecord], 0, overwrite: true)[0];
            Assert.False(readdedHost.IsSelected);
            Assert.False(selectionManager.IsSelected(readdedHost));
            Assert.Empty(selectionManager.SelectedHosts);

            // 3. Swap removal without matching HostAdded clears selection immediately,
            //    and a subsequent non-swap removal clears any stale pending ID.
            AssetHost staleSwapHost = AddTestHost(archive, "mrkr_stale_swap");
            AssetRecord staleSwapRecord = staleSwapHost.ToAssetRecord();
            selectionManager.SetSelected(staleSwapHost);

            isDataSwap = true;
            archive.RemoveAsset(staleSwapHost.AssetID);
            isDataSwap = false;

            Assert.False(staleSwapHost.IsSelected);
            Assert.Empty(selectionManager.SelectedHosts);

            // Re-insert while inactive so pending ID is not consumed by HostAdded,
            // then remove as a non-swap while active to clear the stale pending ID.
            isArchiveActive = false;
            archive.ImportAssetHosts([staleSwapRecord], 0, overwrite: true);
            isArchiveActive = true;
            archive.RemoveAsset(staleSwapRecord.AssetID);

            AssetHost laterHost = archive.ImportAssetHosts([staleSwapRecord], 0, overwrite: true)[0];
            Assert.False(laterHost.IsSelected);
            Assert.False(selectionManager.IsSelected(laterHost));
            Assert.Empty(selectionManager.SelectedHosts);
        }
        finally
        {
            archive.Dispose();
        }
    }
}
