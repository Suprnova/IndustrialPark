using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.Archives;
using IndustrialPark.AssetEditors;
using IndustrialPark.Undo;
using IndustrialPark.Undo.Actions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.AssetEditors;

public sealed class MultiArchivePropertyEditTransactionTests
{
    private sealed class CallbackDisposable(Action onDispose) : IDisposable
    {
        private Action onDispose = onDispose;

        public void Dispose()
        {
            var action = onDispose;
            onDispose = null;
            action?.Invoke();
        }
    }

    private sealed class MultiArchiveEditFixture : IDisposable
    {
        private static readonly FieldInfo RefreshCoordinatorField =
            typeof(ArchiveEditor).GetField("refreshCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly FieldInfo TeardownCoordinatorField =
            typeof(ArchiveEditor).GetField("teardownCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!;

        private readonly Dictionary<AssetHost, Action> subscriptions = new(ReferenceEqualityComparer.Instance);
        private readonly UndoBuffer undoBuffer;

        public string Name { get; }
        public Archive Archive { get; }
        public ArchiveEditor Editor { get; }
        public AssetHistoryManager HistoryManager { get; }
        public AssetPropertyChangeBatchCoordinator BatchCoordinator { get; } = new();
        public List<string> Events { get; }
        public int SingleScopeBeginCount { get; private set; }
        public int FlushesInsideTransaction { get; private set; }
        public int UndoFlushesOutsideTransaction { get; private set; }

        public MultiArchiveEditFixture(string name, UndoBuffer undoBuffer, List<string> sharedEvents)
        {
            Name = name;
            this.undoBuffer = undoBuffer;
            Events = sharedEvents;

            Archive = new Archive(
                Platform.GameCube,
                GameVersion.BFBB,
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                name,
                autoLayers: false,
                addDefaultAssets: false,
                subscriptions: false,
                host: HeadlessArchiveHost.Instance);
            Archive.AddLayer(LayerType.Default);

            Editor = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
            Editor.archive = Archive;

            RefreshCoordinatorField.SetValue(
                Editor,
                new ArchiveRefreshCoordinator(flush => flush(), () => true, _ => { }));

            TeardownCoordinatorField.SetValue(
                Editor,
                new ArchiveEditorTeardownCoordinator(
                    hasActiveOperation: () => false,
                    cancelOperations: null,
                    cancelAndDrainAsync: _ => Task.CompletedTask,
                    disposeUiResources: null,
                    disposeArchiveAndSubscriptions: null,
                    disposeCoordinators: null));

            Editor.TransactionBegin += () =>
            {
                SingleScopeBeginCount++;
                Events.Add($"{Name}:single-tx:begin");
                undoBuffer?.BeginTransaction(Editor);
            };
            Editor.TransactionEnd += () =>
            {
                undoBuffer?.EndTransaction(Editor);
                Events.Add($"{Name}:single-tx:end");
            };

            HistoryManager = new AssetHistoryManager(Archive, undoBuffer);
        }

        public (AssetHost Host, MarkerAsset Asset) AddMarker(uint assetId, string name, NumVector3 position)
        {
            var marker = new MarkerAsset
            {
                Id = new AssetId(assetId),
                Name = name,
                Position = position
            };
            var host = AssetHost.FromEvilHop(marker, Archive.Game, Archive.Platform);
            Archive.AddNewAssetHost(host, 0);
            HistoryManager.AddAsset(host);
            ArchiveEditor.TrackHostPropertySubscription(subscriptions, host, OnAssetPropertyChanged);
            return (host, marker);
        }

        public IDisposable BeginPropertyChangeBatch()
        {
            Events.Add($"{Name}:batch:begin");
            var inner = BatchCoordinator.BeginBatch(FlushBatch);
            return new CallbackDisposable(() =>
            {
                inner.Dispose();
                Events.Add($"{Name}:batch:end");
            });
        }

        private void OnAssetPropertyChanged(AssetHost host, bool hard)
        {
            if (host == null)
                return;

            if (undoBuffer != null && !undoBuffer.HasActiveTransaction(Editor))
                UndoFlushesOutsideTransaction++;

            HistoryManager.FlushChangesToUndoBuffer(Editor, host, hard);
            Events.Add($"{Name}:notify:{host.AssetName}:{hard}");

            if (!BatchCoordinator.TryRecord(host))
                FlushBatch([host], null, null);
        }

        private void FlushBatch(
            IReadOnlyCollection<AssetHost> updatedHosts,
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs)
        {
            if (updatedHosts == null || updatedHosts.Count == 0)
                return;

            if (undoBuffer != null && undoBuffer.HasActiveTransaction(Editor))
                FlushesInsideTransaction++;

            Events.Add($"{Name}:batch:flush:{updatedHosts.Count}");
        }

        public void Dispose()
        {
            HistoryManager.Dispose();
            Archive.Dispose();
        }
    }

    [Fact]
    public void NotifyAssetsChanged_AcrossTwoArchives_OpensOneMultiArchiveScopeFlushesBatchesInsideAndSupportsAtomicUndoRedo()
    {
        var undoBuffer = new UndoBuffer();
        var committed = new List<MultiAction>();
        undoBuffer.ActionAdded += committed.Add;

        var events = new List<string>();
        using var fixtureA = new MultiArchiveEditFixture("A", undoBuffer, events);
        using var fixtureB = new MultiArchiveEditFixture("B", undoBuffer, events);

        var (hostA, markerA) = fixtureA.AddMarker(0x71000001u, "MRKR_A", new NumVector3(1f, 2f, 3f));
        var (hostB, markerB) = fixtureB.AddMarker(0x72000001u, "MRKR_B", new NumVector3(4f, 5f, 6f));

        var unownedMarker = new MarkerAsset { Id = new AssetId(0x73000001u), Name = "MRKR_UNOWNED", Position = new NumVector3(7f, 8f, 9f) };
        var unownedHost = AssetHost.FromEvilHop(unownedMarker, GameVersion.BFBB, Platform.GameCube);
        unownedHost.AssetPropertyChanged += hard =>
        {
            bool txOpen = undoBuffer.HasActiveTransaction(fixtureA.Editor) || undoBuffer.HasActiveTransaction(fixtureB.Editor);
            events.Add($"unowned:notify:{hard}:txOpen={txOpen}");
        };

        // Mutate shared property across both archives before notifying.
        var editedPosA = new NumVector3(10f, 20f, 30f);
        var editedPosB = new NumVector3(40f, 50f, 60f);
        markerA.Position = editedPosA;
        markerB.Position = editedPosB;

        var owners = new Dictionary<AssetHost, MultiArchiveEditFixture>(ReferenceEqualityComparer.Instance)
        {
            [hostA] = fixtureA,
            [hostB] = fixtureB
        };

        InternalMultiAssetEditor.NotifyAssetsChanged(
            [hostA, unownedHost, hostB],
            h => owners.GetValueOrDefault(h),
            f => f.Editor.BeginTransactionScope(),
            f => f.BeginPropertyChangeBatch(),
            fixtures =>
            {
                events.Add("multi-tx:begin");
                var inner = undoBuffer.BeginTransactionScope(fixtures.Select(f => f.Editor));
                return new CallbackDisposable(() =>
                {
                    inner.Dispose();
                    events.Add("multi-tx:end");
                });
            });

        // Verify outer multi-archive scope wraps both per-archive batches, and unowned notification runs outside it.
        Assert.Equal(
            [
                "multi-tx:begin",
                "A:batch:begin",
                "A:notify:MRKR_A:False",
                "A:batch:flush:1",
                "A:batch:end",
                "B:batch:begin",
                "B:notify:MRKR_B:False",
                "B:batch:flush:1",
                "B:batch:end",
                "multi-tx:end",
                "unowned:notify:True:txOpen=False"
            ],
            events);

        Assert.Equal(0, fixtureA.SingleScopeBeginCount);
        Assert.Equal(0, fixtureB.SingleScopeBeginCount);
        Assert.Equal(1, fixtureA.FlushesInsideTransaction);
        Assert.Equal(1, fixtureB.FlushesInsideTransaction);
        Assert.Equal(0, fixtureA.UndoFlushesOutsideTransaction);
        Assert.Equal(0, fixtureB.UndoFlushesOutsideTransaction);

        MultiAction entry = Assert.Single(committed);
        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.True(entry.TargetsArchiveEditor(fixtureA.Editor));
        Assert.True(entry.TargetsArchiveEditor(fixtureB.Editor));

        // Single undo reverts both archives atomically.
        undoBuffer.Undo();
        Assert.Equal(new NumVector3(1f, 2f, 3f), ((MarkerAsset)fixtureA.Archive.GetHost(hostA.AssetID).EvilHopAsset).Position);
        Assert.Equal(new NumVector3(4f, 5f, 6f), ((MarkerAsset)fixtureB.Archive.GetHost(hostB.AssetID).EvilHopAsset).Position);

        // Single redo reapplies both archives atomically.
        undoBuffer.Redo();
        Assert.Equal(editedPosA, ((MarkerAsset)fixtureA.Archive.GetHost(hostA.AssetID).EvilHopAsset).Position);
        Assert.Equal(editedPosB, ((MarkerAsset)fixtureB.Archive.GetHost(hostB.AssetID).EvilHopAsset).Position);
    }

    [Fact]
    public void CreatePropertyChangeNotifier_AcrossTwoArchives_CommitsOneMultiActionAndSupportsAtomicUndoRedo()
    {
        var undoBuffer = new UndoBuffer();
        var committed = new List<MultiAction>();
        undoBuffer.ActionAdded += committed.Add;

        var events = new List<string>();
        using var fixtureA = new MultiArchiveEditFixture("A", undoBuffer, events);
        using var fixtureB = new MultiArchiveEditFixture("B", undoBuffer, events);

        var (hostA, markerA) = fixtureA.AddMarker(0x74000001u, "GRID_A", new NumVector3(1f, 0f, 0f));
        var (hostB, markerB) = fixtureB.AddMarker(0x75000001u, "GRID_B", new NumVector3(2f, 0f, 0f));

        int selfRefreshCount = 0;
        int invalidateCount = 0;
        int gridRefreshCount = 0;
        var session = new MultiAssetEditorSession(
            [hostA, hostB],
            [fixtureA.Archive, fixtureB.Archive],
            () => selfRefreshCount++);

        var fixturesByArchive = new Dictionary<Archive, MultiArchiveEditFixture>(ReferenceEqualityComparer.Instance)
        {
            [fixtureA.Archive] = fixtureA,
            [fixtureB.Archive] = fixtureB
        };

        var notifier = InternalMultiAssetEditor.CreatePropertyChangeNotifier(
            session.AssetHosts,
            h => session.TryGetOwnerArchive(h, out var owner) && fixturesByArchive.TryGetValue(owner, out var f) ? f : null,
            f => f.Editor.BeginTransactionScope(),
            invalidatePlacementCache: () => invalidateCount++,
            refreshGrid: () => gridRefreshCount++,
            suppressSelfRefresh: session.SuppressNotifications,
            beginPropertyChangeBatch: f => f.BeginPropertyChangeBatch(),
            beginMultiArchiveTransactionScope: fixtures => undoBuffer.BeginTransactionScope(fixtures.Select(f => f.Editor)));

        markerA.Position = new NumVector3(11f, 0f, 0f);
        markerB.Position = new NumVector3(22f, 0f, 0f);

        notifier.NotifyPropertyChanged();

        Assert.Equal(0, selfRefreshCount);
        Assert.Equal(1, invalidateCount);
        Assert.Equal(1, gridRefreshCount);
        Assert.Equal(1, fixtureA.FlushesInsideTransaction);
        Assert.Equal(1, fixtureB.FlushesInsideTransaction);
        Assert.Equal(0, fixtureA.UndoFlushesOutsideTransaction);
        Assert.Equal(0, fixtureB.UndoFlushesOutsideTransaction);

        MultiAction entry = Assert.Single(committed);
        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.True(entry.TargetsArchiveEditor(fixtureA.Editor));
        Assert.True(entry.TargetsArchiveEditor(fixtureB.Editor));

        undoBuffer.Undo();
        Assert.Equal(new NumVector3(1f, 0f, 0f), ((MarkerAsset)fixtureA.Archive.GetHost(hostA.AssetID).EvilHopAsset).Position);
        Assert.Equal(new NumVector3(2f, 0f, 0f), ((MarkerAsset)fixtureB.Archive.GetHost(hostB.AssetID).EvilHopAsset).Position);

        undoBuffer.Redo();
        Assert.Equal(new NumVector3(11f, 0f, 0f), ((MarkerAsset)fixtureA.Archive.GetHost(hostA.AssetID).EvilHopAsset).Position);
        Assert.Equal(new NumVector3(22f, 0f, 0f), ((MarkerAsset)fixtureB.Archive.GetHost(hostB.AssetID).EvilHopAsset).Position);

        session.DetachAll();
    }

    [Fact]
    public void NotifyAssetsChanged_EmptyOrUnownedParticipants_OpenNoScope_AndSingleOrNullMultiScopeFallsBackSafely()
    {
        var undoBuffer = new UndoBuffer();
        var events = new List<string>();
        using var fixtureA = new MultiArchiveEditFixture("A", undoBuffer, events);
        using var fixtureB = new MultiArchiveEditFixture("B", undoBuffer, events);

        var (hostA, _) = fixtureA.AddMarker(0x76000001u, "ONLY_A", NumVector3.Zero);
        var (hostB, _) = fixtureB.AddMarker(0x76000002u, "ONLY_B", NumVector3.Zero);
        var unownedHost = AssetHost.FromEvilHop(
            new MarkerAsset { Id = new AssetId(0x76000003u), Name = "ONLY_UNOWNED" },
            GameVersion.BFBB,
            Platform.GameCube);

        int multiScopeCalls = 0;
        int unownedNotifications = 0;
        unownedHost.AssetPropertyChanged += _ => unownedNotifications++;

        // Empty hosts and unowned-only hosts open zero transaction scopes.
        InternalMultiAssetEditor.NotifyAssetsChanged<MultiArchiveEditFixture>(
            [],
            _ => fixtureA,
            f => f.Editor.BeginTransactionScope(),
            f => f.BeginPropertyChangeBatch(),
            _ => { multiScopeCalls++; return null; });

        InternalMultiAssetEditor.NotifyAssetsChanged<MultiArchiveEditFixture>(
            [unownedHost],
            _ => null,
            f => f.Editor.BeginTransactionScope(),
            f => f.BeginPropertyChangeBatch(),
            _ => { multiScopeCalls++; return null; });

        Assert.Equal(0, multiScopeCalls);
        Assert.Equal(0, fixtureA.SingleScopeBeginCount);
        Assert.Equal(0, undoBuffer.ActionCount);
        Assert.Equal(1, unownedNotifications);

        // Single archive uses single-archive BeginTransactionScope without calling multi-archive delegate.
        InternalMultiAssetEditor.NotifyAssetsChanged(
            [hostA],
            _ => fixtureA,
            f => f.Editor.BeginTransactionScope(),
            f => f.BeginPropertyChangeBatch(),
            _ => { multiScopeCalls++; return null; });

        Assert.Equal(0, multiScopeCalls);
        Assert.Equal(1, fixtureA.SingleScopeBeginCount);

        // Multi-archive delegate returning null (e.g., Program.UndoBuffer == null) falls back to per-archive scopes.
        InternalMultiAssetEditor.NotifyAssetsChanged(
            [hostA, hostB],
            h => ReferenceEquals(h, hostA) ? fixtureA : fixtureB,
            f => f.Editor.BeginTransactionScope(),
            f => f.BeginPropertyChangeBatch(),
            _ => { multiScopeCalls++; return null; });

        Assert.Equal(1, multiScopeCalls);
        Assert.Equal(2, fixtureA.SingleScopeBeginCount);
        Assert.Equal(1, fixtureB.SingleScopeBeginCount);
    }
}
