using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.Archives;
using IndustrialPark.Undo;
using IndustrialPark.Undo.Actions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest.ArchiveEditors;

public sealed class MultiArchiveDeleteTransactionTests
{
    private sealed class HeadlessUndoHost(UndoBuffer undoBuffer) : IUndoTransactionHost
    {
        public object GetTransactionOwner(IndustrialPark.Assets.Asset asset) => null;
        public object GetTransactionOwner(AssetHost host) => null;
        public object GetTransactionOwner(Archive archive) => null;

        public void BeginTransaction(object owner)
        {
            if (owner is ArchiveEditor editor)
                undoBuffer.BeginTransaction(editor);
        }

        public void EndTransaction(object owner)
        {
            if (owner is ArchiveEditor editor)
                undoBuffer.EndTransaction(editor);
        }

        public IDisposable BeginMultiArchiveTransactionScope(IEnumerable<object> owners)
        {
            if (owners == null)
                return null;

            var editors = owners.OfType<ArchiveEditor>().Distinct().ToList();
            return editors.Count > 0 ? undoBuffer.BeginTransactionScope(editors) : null;
        }

        public void AddActionToTransaction(object owner, IReversibleAction action)
        {
            if (owner is ArchiveEditor editor)
                undoBuffer.AddActionToTransaction(editor, action);
        }
    }

    private sealed class HeadlessArchiveEditorFixture : IDisposable
    {
        private static readonly FieldInfo RefreshCoordinatorField =
            typeof(ArchiveEditor).GetField("refreshCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly FieldInfo TeardownCoordinatorField =
            typeof(ArchiveEditor).GetField("teardownCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!;

        public Archive Archive { get; }
        public ArchiveEditor Editor { get; }
        public List<AssetHost> SelectedHosts { get; } = [];
        public bool IsBusyOrClosing { get; set; }
        public int SingleScopeBeginCount { get; private set; }
        public int SingleScopeEndCount { get; private set; }

        public HeadlessArchiveEditorFixture(UndoBuffer undoBuffer, HeadlessUndoHost undoHost)
        {
            Archive = new Archive(
                Platform.GameCube,
                GameVersion.BFBB,
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                "2026-01-01",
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
                undoBuffer?.BeginTransaction(Editor);
            };
            Editor.TransactionEnd += () =>
            {
                SingleScopeEndCount++;
                undoBuffer?.EndTransaction(Editor);
            };

            if (undoHost != null)
                Archive.Subscriber.SetupUndoBuffer(Editor, undoHost);
        }

        public AssetHost AddMarker(uint assetId, string name)
        {
            var host = AssetHost.FromEvilHop(
                new MarkerAsset { Id = new AssetId(assetId), Name = name },
                Archive.Game,
                Archive.Platform);
            Archive.AddNewAssetHost(host, 0);
            return host;
        }

        public void DeleteSelectedWithNestedScope()
        {
            using (Editor.BeginTransactionScope())
            {
                Archive.RemoveAssets(SelectedHosts.Select(h => h.AssetID).ToList());
            }
            SelectedHosts.Clear();
        }

        public void Dispose() => Archive.Dispose();
    }

    [Fact]
    public void DeleteSelectedAssets_AcrossTwoArchives_CommitsOneMultiActionAndSupportsAtomicUndoRedo()
    {
        var undoBuffer = new UndoBuffer();
        var undoHost = new HeadlessUndoHost(undoBuffer);
        var committed = new List<MultiAction>();
        undoBuffer.ActionAdded += committed.Add;

        using var fixtureA = new HeadlessArchiveEditorFixture(undoBuffer, undoHost);
        using var fixtureB = new HeadlessArchiveEditorFixture(undoBuffer, undoHost);

        var hostA = fixtureA.AddMarker(0x10000001u, "HIP_MARKER");
        var hostB = fixtureB.AddMarker(0x20000001u, "HOP_MARKER");
        fixtureA.SelectedHosts.Add(hostA);
        fixtureB.SelectedHosts.Add(hostB);

        var fixturesByEditor = new Dictionary<ArchiveEditor, HeadlessArchiveEditorFixture>(ReferenceEqualityComparer.Instance)
        {
            [fixtureA.Editor] = fixtureA,
            [fixtureB.Editor] = fixtureB
        };

        ArchiveEditorManager.DeleteSelectedAssets(
            [fixtureA.Editor, fixtureB.Editor],
            ed => fixturesByEditor[ed].SelectedHosts.Count > 0,
            ed => fixturesByEditor[ed].DeleteSelectedWithNestedScope(),
            editors => ArchiveEditorManager.BeginMultiArchiveTransactionScope(editors, undoBuffer),
            ed => fixturesByEditor[ed].IsBusyOrClosing);

        // Both archives had their inner BeginTransactionScope() merged into one outer MultiAction.
        Assert.Equal(1, fixtureA.SingleScopeBeginCount);
        Assert.Equal(1, fixtureA.SingleScopeEndCount);
        Assert.Equal(1, fixtureB.SingleScopeBeginCount);
        Assert.Equal(1, fixtureB.SingleScopeEndCount);

        Assert.False(fixtureA.Archive.ContainsAsset(hostA.AssetID));
        Assert.False(fixtureB.Archive.ContainsAsset(hostB.AssetID));

        MultiAction entry = Assert.Single(committed);
        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.True(entry.TargetsArchiveEditor(fixtureA.Editor));
        Assert.True(entry.TargetsArchiveEditor(fixtureB.Editor));
        Assert.False(undoBuffer.HasActiveTransaction(fixtureA.Editor));
        Assert.False(undoBuffer.HasActiveTransaction(fixtureB.Editor));

        // Single undo restores both archives atomically.
        undoBuffer.Undo();
        Assert.True(fixtureA.Archive.ContainsAsset(hostA.AssetID));
        Assert.True(fixtureB.Archive.ContainsAsset(hostB.AssetID));

        // Single redo removes both archives atomically.
        undoBuffer.Redo();
        Assert.False(fixtureA.Archive.ContainsAsset(hostA.AssetID));
        Assert.False(fixtureB.Archive.ContainsAsset(hostB.AssetID));
    }

    [Fact]
    public void DeleteSelectedAssets_ExcludesBusyAndUnselectedEditors_AndOpensNoScopeWhenEmpty()
    {
        var undoBuffer = new UndoBuffer();
        var undoHost = new HeadlessUndoHost(undoBuffer);

        using var idleWithSelection = new HeadlessArchiveEditorFixture(undoBuffer, undoHost);
        using var busyWithSelection = new HeadlessArchiveEditorFixture(undoBuffer, undoHost) { IsBusyOrClosing = true };
        using var idleEmpty = new HeadlessArchiveEditorFixture(undoBuffer, undoHost);

        var idleHost = idleWithSelection.AddMarker(0x10000010u, "IDLE_SEL");
        var busyHost = busyWithSelection.AddMarker(0x20000010u, "BUSY_SEL");
        idleWithSelection.SelectedHosts.Add(idleHost);
        busyWithSelection.SelectedHosts.Add(busyHost);

        var fixturesByEditor = new Dictionary<ArchiveEditor, HeadlessArchiveEditorFixture>(ReferenceEqualityComparer.Instance)
        {
            [idleWithSelection.Editor] = idleWithSelection,
            [busyWithSelection.Editor] = busyWithSelection,
            [idleEmpty.Editor] = idleEmpty
        };

        var scopeParticipants = new List<IReadOnlyList<ArchiveEditor>>();
        ArchiveWorkspaceMutationCoordinator.DeleteSelectedAssets(
            [null, busyWithSelection.Editor, idleEmpty.Editor, idleWithSelection.Editor, idleWithSelection.Editor],
            ed => fixturesByEditor[ed].SelectedHosts.Count > 0,
            ed => fixturesByEditor[ed].DeleteSelectedWithNestedScope(),
            editors =>
            {
                scopeParticipants.Add(editors.ToArray());
                return ArchiveEditorManager.BeginMultiArchiveTransactionScope(editors, undoBuffer);
            },
            ed => fixturesByEditor[ed].IsBusyOrClosing);

        IReadOnlyList<ArchiveEditor> participants = Assert.Single(scopeParticipants);
        Assert.Same(idleWithSelection.Editor, Assert.Single(participants));
        Assert.False(idleWithSelection.Archive.ContainsAsset(idleHost.AssetID));
        Assert.True(busyWithSelection.Archive.ContainsAsset(busyHost.AssetID));
        Assert.Equal(1, undoBuffer.ActionCount);

        // Empty participant sets (only busy / unselected / null) open no transaction scope and commit nothing.
        int scopeCalls = 0;
        ArchiveWorkspaceMutationCoordinator.DeleteSelectedAssets(
            [null, busyWithSelection.Editor, idleEmpty.Editor],
            ed => fixturesByEditor[ed].SelectedHosts.Count > 0,
            ed => fixturesByEditor[ed].DeleteSelectedWithNestedScope(),
            _ => { scopeCalls++; return null; },
            ed => fixturesByEditor[ed].IsBusyOrClosing);

        ArchiveWorkspaceMutationCoordinator.DeleteSelectedAssets<ArchiveEditor>(
            null,
            _ => true,
            _ => { },
            _ => { scopeCalls++; return null; });

        Assert.Equal(0, scopeCalls);
        Assert.Equal(1, undoBuffer.ActionCount);
    }

    [Fact]
    public void DeleteHosts_AcrossTwoArchives_CommitsOneMultiActionSkipsBusyEditorsAndSupportsAtomicUndoRedo()
    {
        var undoBuffer = new UndoBuffer();
        var undoHost = new HeadlessUndoHost(undoBuffer);
        var committed = new List<MultiAction>();
        undoBuffer.ActionAdded += committed.Add;

        using var fixtureA = new HeadlessArchiveEditorFixture(undoBuffer, undoHost);
        using var fixtureB = new HeadlessArchiveEditorFixture(undoBuffer, undoHost);
        using var busyFixture = new HeadlessArchiveEditorFixture(undoBuffer, undoHost) { IsBusyOrClosing = true };

        var hostA1 = fixtureA.AddMarker(0x30000001u, "A_1");
        var hostA2 = fixtureA.AddMarker(0x30000002u, "A_2");
        var hostB1 = fixtureB.AddMarker(0x40000001u, "B_1");
        var hostBusy = busyFixture.AddMarker(0x50000001u, "BUSY_1");

        var owners = new Dictionary<AssetHost, ArchiveEditor>(ReferenceEqualityComparer.Instance)
        {
            [hostA1] = fixtureA.Editor,
            [hostA2] = fixtureA.Editor,
            [hostB1] = fixtureB.Editor,
            [hostBusy] = busyFixture.Editor
        };
        var fixturesByEditor = new Dictionary<ArchiveEditor, HeadlessArchiveEditorFixture>(ReferenceEqualityComparer.Instance)
        {
            [fixtureA.Editor] = fixtureA,
            [fixtureB.Editor] = fixtureB,
            [busyFixture.Editor] = busyFixture
        };

        var multiScopeCalls = new List<IReadOnlyList<ArchiveEditor>>();
        ArchiveEditorManager.DeleteHosts(
            [null, hostA1, hostBusy, hostB1, hostA2, hostA1],
            h => owners.GetValueOrDefault(h),
            ed => ed.BeginTransactionScope(),
            (ed, ids) => fixturesByEditor[ed].Archive.RemoveAssets(ids),
            ed => fixturesByEditor[ed].IsBusyOrClosing,
            editors =>
            {
                multiScopeCalls.Add(editors.ToArray());
                return ArchiveEditorManager.BeginMultiArchiveTransactionScope(editors, undoBuffer);
            });

        // One outer multi-archive scope with only the two non-busy archives.
        IReadOnlyList<ArchiveEditor> participants = Assert.Single(multiScopeCalls);
        Assert.Equal([fixtureA.Editor, fixtureB.Editor], participants);
        Assert.Equal(0, fixtureA.SingleScopeBeginCount);
        Assert.Equal(0, fixtureB.SingleScopeBeginCount);
        Assert.Equal(0, busyFixture.SingleScopeBeginCount);

        Assert.False(fixtureA.Archive.ContainsAsset(hostA1.AssetID));
        Assert.False(fixtureA.Archive.ContainsAsset(hostA2.AssetID));
        Assert.False(fixtureB.Archive.ContainsAsset(hostB1.AssetID));
        Assert.True(busyFixture.Archive.ContainsAsset(hostBusy.AssetID));

        MultiAction entry = Assert.Single(committed);
        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.True(entry.TargetsArchiveEditor(fixtureA.Editor));
        Assert.True(entry.TargetsArchiveEditor(fixtureB.Editor));
        Assert.False(entry.TargetsArchiveEditor(busyFixture.Editor));

        // Atomic undo restores all deleted assets across both archives.
        undoBuffer.Undo();
        Assert.True(fixtureA.Archive.ContainsAsset(hostA1.AssetID));
        Assert.True(fixtureA.Archive.ContainsAsset(hostA2.AssetID));
        Assert.True(fixtureB.Archive.ContainsAsset(hostB1.AssetID));

        // Atomic redo deletes them again across both archives.
        undoBuffer.Redo();
        Assert.False(fixtureA.Archive.ContainsAsset(hostA1.AssetID));
        Assert.False(fixtureA.Archive.ContainsAsset(hostA2.AssetID));
        Assert.False(fixtureB.Archive.ContainsAsset(hostB1.AssetID));
    }

    [Fact]
    public void DeleteHosts_FallsBackSafelyWhenSingleArchiveOrUndoBufferIsNull_AndOpensNoScopeWhenEmpty()
    {
        using var fixtureA = new HeadlessArchiveEditorFixture(undoBuffer: null, undoHost: null);
        using var fixtureB = new HeadlessArchiveEditorFixture(undoBuffer: null, undoHost: null);

        var hostA = fixtureA.AddMarker(0x60000001u, "FALLBACK_A");
        var hostB = fixtureB.AddMarker(0x60000002u, "FALLBACK_B");

        // Empty hosts open no scope at all.
        int multiScopeCalls = 0;
        ArchiveWorkspaceMutationCoordinator.DeleteHosts<ArchiveEditor>(
            [],
            _ => fixtureA.Editor,
            ed => ed.BeginTransactionScope(),
            (_, _) => { },
            beginMultiArchiveTransactionScope: _ => { multiScopeCalls++; return null; });
        Assert.Equal(0, multiScopeCalls);
        Assert.Equal(0, fixtureA.SingleScopeBeginCount);

        // Single archive falls back to single-archive scope without invoking multi-archive scope.
        ArchiveWorkspaceMutationCoordinator.DeleteHosts(
            [hostA],
            _ => fixtureA.Editor,
            ed => ed.BeginTransactionScope(),
            (ed, ids) => ed.archive.RemoveAssets(ids),
            beginMultiArchiveTransactionScope: _ => { multiScopeCalls++; return null; });
        Assert.Equal(0, multiScopeCalls);
        Assert.Equal(1, fixtureA.SingleScopeBeginCount);
        Assert.Equal(1, fixtureA.SingleScopeEndCount);

        // Multi-archive with null UndoBuffer falls back safely to per-archive single scopes.
        var hostA2 = fixtureA.AddMarker(0x60000003u, "FALLBACK_A2");
        ArchiveWorkspaceMutationCoordinator.DeleteHosts(
            [hostA2, hostB],
            h => ReferenceEquals(h, hostA2) ? fixtureA.Editor : fixtureB.Editor,
            ed => ed.BeginTransactionScope(),
            (ed, ids) => ed.archive.RemoveAssets(ids),
            beginMultiArchiveTransactionScope: editors =>
                ArchiveEditorManager.BeginMultiArchiveTransactionScope(editors, undoBuffer: null));

        Assert.Equal(2, fixtureA.SingleScopeBeginCount);
        Assert.Equal(2, fixtureA.SingleScopeEndCount);
        Assert.Equal(1, fixtureB.SingleScopeBeginCount);
        Assert.Equal(1, fixtureB.SingleScopeEndCount);
        Assert.False(fixtureA.Archive.ContainsAsset(hostA2.AssetID));
        Assert.False(fixtureB.Archive.ContainsAsset(hostB.AssetID));
    }

    [Fact]
    public void BeginMultiArchiveTransactionScope_HandlesEmptySingleAndNullBufferSafely()
    {
        var undoBuffer = new UndoBuffer();
        using var fixtureA = new HeadlessArchiveEditorFixture(undoBuffer, new HeadlessUndoHost(undoBuffer));
        using var fixtureB = new HeadlessArchiveEditorFixture(undoBuffer, new HeadlessUndoHost(undoBuffer));

        Assert.Null(ArchiveEditorManager.BeginMultiArchiveTransactionScope(null, undoBuffer));
        Assert.Null(ArchiveEditorManager.BeginMultiArchiveTransactionScope([], undoBuffer));

        using (var singleScope = ArchiveEditorManager.BeginMultiArchiveTransactionScope([fixtureA.Editor], undoBuffer))
        {
            Assert.NotNull(singleScope);
            Assert.Equal(1, fixtureA.SingleScopeBeginCount);
            Assert.True(undoBuffer.HasActiveTransaction(fixtureA.Editor));
        }
        Assert.Equal(1, fixtureA.SingleScopeEndCount);
        Assert.False(undoBuffer.HasActiveTransaction(fixtureA.Editor));

        Assert.Null(ArchiveEditorManager.BeginMultiArchiveTransactionScope([fixtureA.Editor, fixtureB.Editor], undoBuffer: null));
    }
}
