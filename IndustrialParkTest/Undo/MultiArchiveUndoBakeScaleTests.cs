using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.AssetEditors;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.Undo;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.Undo.Actions;
using IndustrialPark.ArchiveEditors.Other;
using EvilAssetId = EvilHop.Common.AssetId;
using EvilModelInfoAsset = EvilHop.Assets.ModelInfoAsset;
using EvilSimpleObjectAsset = EvilHop.Assets.SimpleObjectAsset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.Undo;

public sealed class MultiArchiveUndoBakeScaleTests
{
    private sealed class DelegateReversibleAction(string name, Action onUndo, Action onRedo) : IReversibleAction
    {
        public void Undo() => onUndo?.Invoke();
        public void Redo() => onRedo?.Invoke();
        public override string ToString() => name;
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        private bool disposed;

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            onDispose?.Invoke();
        }
    }

    private sealed class TestArchive(
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        IArchiveHost host = null)
        : Archive(
            platform,
            game,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2026-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: host ?? HeadlessArchiveHost.Instance)
    {
        public ArchiveSession TestSession => session;
        public AssetRepository TestRepository => assetRepository;
    }

    private sealed class HeadlessArchiveEditorHarness : IDisposable
    {
        private static readonly FieldInfo RefreshCoordinatorField =
            typeof(ArchiveEditor).GetField("refreshCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly FieldInfo TeardownCoordinatorField =
            typeof(ArchiveEditor).GetField("teardownCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly FieldInfo TeardownIsClosingField =
            typeof(ArchiveEditorTeardownCoordinator).GetField("isClosing", BindingFlags.Instance | BindingFlags.NonPublic)!;

        public ArchiveEditor Editor { get; }
        public TestArchive Archive { get; }
        public ArchiveRefreshCoordinator RefreshCoordinator { get; }
        public ArchiveEditorTeardownCoordinator TeardownCoordinator { get; }
        public AssetHistoryManager HistoryManager { get; }
        public List<ArchiveRefreshKind> StateChangedNotifications { get; } = [];
        public int RefreshFlushedCount { get; private set; }
        public int ChangesMadeCount { get; private set; }

        public HeadlessArchiveEditorHarness(
            TestArchive archive,
            UndoBuffer undoBuffer,
            IUndoTransactionHost undoHost = null)
        {
            Archive = archive;
            Editor = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
            Editor.archive = archive;

            RefreshCoordinator = new ArchiveRefreshCoordinator(
                flush => flush(),
                () => true,
                _ => RefreshFlushedCount++);
            RefreshCoordinatorField.SetValue(Editor, RefreshCoordinator);

            TeardownCoordinator = new ArchiveEditorTeardownCoordinator(
                hasActiveOperation: () => false,
                cancelOperations: null,
                cancelAndDrainAsync: _ => Task.CompletedTask,
                disposeUiResources: null,
                disposeArchiveAndSubscriptions: null,
                disposeCoordinators: null);
            TeardownCoordinatorField.SetValue(Editor, TeardownCoordinator);

            Editor.ArchiveStateChanged += kind =>
            {
                StateChangedNotifications.Add(kind);
                Editor.MarkArchiveChanged();
                RefreshCoordinator.RequestRefresh(kind);
            };
            Editor.ChangesMade += () => ChangesMadeCount++;

            HistoryManager = new AssetHistoryManager(archive, undoBuffer);

            if (undoHost != null)
                archive.Subscriber.SetupUndoBuffer(Editor, undoHost);
        }

        public void SetClosing(bool closing) => TeardownIsClosingField.SetValue(TeardownCoordinator, closing);

        public void ResetCounts()
        {
            StateChangedNotifications.Clear();
            RefreshFlushedCount = 0;
            ChangesMadeCount = 0;
        }

        public void Dispose()
        {
            HistoryManager.Dispose();
            Archive.Dispose();
        }
    }

    private sealed class MultiArchiveWorkspaceHost : IArchiveWorkspaceHost
    {
        private readonly List<Archive> archives;

        public MultiArchiveWorkspaceHost(params Archive[] archives) =>
            this.archives = [.. archives];

        public IEnumerable<Archive> OpenArchives => archives;

        public Archive FindArchiveContainingAsset(uint assetID) =>
            archives.FirstOrDefault(a => a.ContainsAsset(assetID));

        public Archive FindArchiveContainingAsset(IndustrialPark.Assets.Asset asset) =>
            asset == null ? null : archives.FirstOrDefault(a => a.ContainsAsset(asset));

        public void CloseAssetEditor(IndustrialPark.Assets.Asset asset) { }
        public void CloseAssetEditor(AssetHost host) { }
        public void RegisterArchiveSubscriptions(Archive archive) { }
        public void UnregisterArchiveSubscriptions(Archive archive) { }
    }

    private sealed class MultiArchiveUndoTransactionHost(
        UndoBuffer undoBuffer,
        IReadOnlyDictionary<Archive, ArchiveEditor> editorByArchive) : IUndoTransactionHost
    {
        public object GetTransactionOwner(IndustrialPark.Assets.Asset asset) =>
            asset == null
                ? null
                : editorByArchive.FirstOrDefault(kvp => kvp.Key.ContainsAsset(asset)).Value;

        public object GetTransactionOwner(AssetHost host) =>
            host == null
                ? null
                : editorByArchive.FirstOrDefault(kvp =>
                    kvp.Key.TryGetHost(host.AssetID, out var found) && ReferenceEquals(found, host)).Value;

        public object GetTransactionOwner(Archive archive) =>
            archive != null && editorByArchive.TryGetValue(archive, out var editor) ? editor : null;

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

    private static TestArchive CreateArchive(
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        IArchiveHost host = null) =>
        new(game, platform, host);

    private static AssetRecord CreateSlideRecord(
        string name,
        bool isEnabled,
        GameVersion game = GameVersion.Incredibles,
        Platform platform = Platform.GameCube)
    {
        var slide = (SlidePropertyAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, game, platform);
        slide.Name = name;
        slide.Id = new EvilAssetId(new AssetID(name));
        slide.IsEnabled = isEnabled;

        var profile = Serializer.Create(game, platform).Profile;
        byte[] bytes = AssetCodec.Write(slide, profile);

        return new AssetRecord
        {
            AssetID = slide.Id.Value,
            AssetKind = new AssetKind(AssetType.SlideProperty),
            Flags = AssetFlags.SourceVirtual,
            AssetName = slide.Name,
            AssetFileName = "",
            Checksum = 0,
            Data = bytes,
            Game = game,
            Platform = platform,
            Alignment = 0,
            FileSize = bytes.Length
        };
    }

    private static byte[] BuildSyntheticClump()
    {
        var material = new Material_0007(
            materialStruct: new MaterialStruct_0001
            {
                unusedFlags = 0,
                color = new RenderWareFile.Color(10, 20, 30, 255),
                unusedInt2 = 0,
                isTextured = 0,
                ambient = 1f,
                specular = 0f,
                diffuse = 1f
            },
            texture: null,
            materialExtension: new Extension_0003());

        var geometry = new Geometry_000F(
            materialList: new MaterialList_0008([material]),
            geometryStruct: new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                numTriangles = 1,
                numVertices = 3,
                numMorphTargets = 1,
                ambient = 1f,
                specular = 0f,
                diffuse = 1f,
                triangles = [new Triangle { vertex1 = 0, vertex2 = 1, vertex3 = 2, materialIndex = 0 }],
                morphTargets =
                [
                    new MorphTarget
                    {
                        sphereCenter = new Vertex3(1f, 2f, 3f),
                        radius = 1f,
                        hasVertices = 1,
                        hasNormals = 0,
                        vertices =
                        [
                            new Vertex3(1f, 2f, 3f),
                            new Vertex3(4f, 5f, 6f),
                            new Vertex3(7f, 8f, 9f)
                        ]
                    }
                ]
            },
            geometryExtension: new Extension_0003());

        var clump = new Clump_0010(
            frameList: new FrameList_000E([new Frame { parentFrame = -1 }], [new Extension_0003()]),
            geometryList: new GeometryList_001A([geometry]),
            atomicList:
            [
                new Atomic_0014
                {
                    atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.Render),
                    atomicExtension = new Extension_0003()
                }
            ],
            clumpExtension: new Extension_0003());

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    private static (AsyncOperationRunner runner, ArchiveEditorTeardownCoordinator teardown, AsyncProgressOperationHost opHost) CreateHeadlessOpHost()
    {
        var runner = new AsyncOperationRunner();
        ArchiveEditorTeardownCoordinator teardown = null;
        AsyncProgressOperationHost opHost = null;

        teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation || (opHost?.HasActiveGuardedOperation ?? false),
            cancelOperations: () =>
            {
                opHost?.Cancel();
                runner.Cancel();
            },
            cancelAndDrainAsync: ct => Task.WhenAll(
                runner.CancelAndDrainAsync(ct),
                opHost?.CancelAndDrainAsync(ct) ?? Task.CompletedTask),
            disposeUiResources: null,
            disposeArchiveAndSubscriptions: null,
            disposeCoordinators: null);

        opHost = new AsyncProgressOperationHost(
            setUiEnabled: null,
            createProgressBar: null,
            sharedRunner: runner,
            isExternalBusy: () => teardown.IsClosing,
            onError: null);

        return (runner, teardown, opHost);
    }

    [Fact]
    public void UndoBuffer_MultiArchiveTransaction_CommitsUndoesRedoesNotifiesBothAndChecksBusyOnBoth()
    {
        var undoBuffer = new UndoBuffer();
        using var harnessA = new HeadlessArchiveEditorHarness(CreateArchive(), undoBuffer);
        using var harnessB = new HeadlessArchiveEditorHarness(CreateArchive(), undoBuffer);

        var log = new List<string>();
        MultiAction recorded = null;
        undoBuffer.ActionAdded += a => recorded = a;

        using (undoBuffer.BeginTransactionScope([harnessA.Editor, harnessB.Editor]))
        {
            undoBuffer.AddActionToTransaction(harnessA.Editor, new DelegateReversibleAction("A1", () => log.Add("undo:A1"), () => log.Add("redo:A1")));
            undoBuffer.AddActionToTransaction(harnessB.Editor, new DelegateReversibleAction("B1", () => log.Add("undo:B1"), () => log.Add("redo:B1")));
        }

        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.NotNull(recorded);
        Assert.Equal(2, recorded.ArchiveEditors.Count);
        Assert.Same(harnessA.Editor, recorded.ArchiveEditors[0]);
        Assert.Same(harnessB.Editor, recorded.ArchiveEditors[1]);

        // Undo notifies both archives and batches refreshes on both
        undoBuffer.Undo();
        Assert.Equal(["undo:B1", "undo:A1"], log);
        Assert.Single(harnessA.StateChangedNotifications);
        Assert.Single(harnessB.StateChangedNotifications);
        Assert.Equal(1, harnessA.RefreshFlushedCount);
        Assert.Equal(1, harnessB.RefreshFlushedCount);
        Assert.False(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);

        // If secondary archive B is closing, CanRedo must be false and Redo must be a no-op
        harnessB.SetClosing(true);
        Assert.False(undoBuffer.CanRedo);
        log.Clear();
        harnessA.ResetCounts();
        harnessB.ResetCounts();
        undoBuffer.Redo();
        Assert.Empty(log);
        Assert.Empty(harnessA.StateChangedNotifications);
        Assert.Empty(harnessB.StateChangedNotifications);

        // Once neither archive is closing, Redo runs and notifies both
        harnessB.SetClosing(false);
        Assert.True(undoBuffer.CanRedo);
        undoBuffer.Redo();
        Assert.Equal(["redo:A1", "redo:B1"], log);
        Assert.Single(harnessA.StateChangedNotifications);
        Assert.Single(harnessB.StateChangedNotifications);
        Assert.Equal(1, harnessA.RefreshFlushedCount);
        Assert.Equal(1, harnessB.RefreshFlushedCount);

        // Busy/closing on secondary archive blocks CanUndo too
        harnessB.SetClosing(true);
        Assert.False(undoBuffer.CanUndo);
    }

    [Fact]
    public void UndoBuffer_NestedSingleAndMultiArchiveTransactions_AndExceptionSafety_PreserveActionsAndDepth()
    {
        var diagnostics = new List<string>();
        var undoBuffer = new UndoBuffer(diagnosticCallback: diagnostics.Add);
        using var harnessA = new HeadlessArchiveEditorHarness(CreateArchive(), undoBuffer);
        using var harnessB = new HeadlessArchiveEditorHarness(CreateArchive(), undoBuffer);

        var log = new List<string>();

        // 1. Single-archive transaction nested inside multi-archive transaction
        using (undoBuffer.BeginTransactionScope([harnessA.Editor, harnessB.Editor]))
        {
            undoBuffer.AddActionToTransaction(harnessA.Editor, new DelegateReversibleAction("outerA", () => log.Add("u:outerA"), () => log.Add("r:outerA")));
            using (undoBuffer.BeginTransactionScope(harnessA.Editor))
            {
                undoBuffer.AddActionToTransaction(harnessA.Editor, new DelegateReversibleAction("innerA", () => log.Add("u:innerA"), () => log.Add("r:innerA")));
            }
            Assert.Equal(0, undoBuffer.ActionCount); // inner scope must not commit early
            undoBuffer.AddActionToTransaction(harnessB.Editor, new DelegateReversibleAction("outerB", () => log.Add("u:outerB"), () => log.Add("r:outerB")));
        }

        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.Empty(diagnostics);

        undoBuffer.Undo();
        Assert.Equal(["u:outerB", "u:innerA", "u:outerA"], log);

        // 2. Multi-archive transaction nested inside single-archive transaction
        log.Clear();
        using (undoBuffer.BeginTransactionScope(harnessA.Editor))
        {
            undoBuffer.AddActionToTransaction(harnessA.Editor, new DelegateReversibleAction("singleA", () => log.Add("u:singleA"), () => log.Add("r:singleA")));
            using (undoBuffer.BeginTransactionScope([harnessA.Editor, harnessB.Editor]))
            {
                undoBuffer.AddActionToTransaction(harnessB.Editor, new DelegateReversibleAction("nestedB", () => log.Add("u:nestedB"), () => log.Add("r:nestedB")));
            }
            Assert.False(undoBuffer.CanUndo); // outer singleA is still open; inner multi-archive scope must not commit early
            Assert.True(undoBuffer.CanRedo);  // redo entry from step 1 is still intact until outer scope commits
        }

        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);
        undoBuffer.Undo();
        Assert.Equal(["u:nestedB", "u:singleA"], log);

        // 3. Exception inside multi-archive scope does not leak unclosed transaction depth
        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using (undoBuffer.BeginTransactionScope([harnessA.Editor, harnessB.Editor]))
            {
                throw new InvalidOperationException("boom");
            }
        }));

        // Subsequent transactions on both archives work cleanly without stale depth
        using (undoBuffer.BeginTransactionScope(harnessA.Editor))
        {
            undoBuffer.AddActionToTransaction(harnessA.Editor, new DelegateReversibleAction("afterA", () => { }, () => { }));
        }
        using (undoBuffer.BeginTransactionScope(harnessB.Editor))
        {
            undoBuffer.AddActionToTransaction(harnessB.Editor, new DelegateReversibleAction("afterB", () => { }, () => { }));
        }

        Assert.Equal(2, undoBuffer.ActionCount);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void MultiAction_ConsolidateActions_IsolatesIdenticalAssetIdsAcrossTwoArchives()
    {
        var undoBuffer = new UndoBuffer();
        using var harnessA = new HeadlessArchiveEditorHarness(CreateArchive(GameVersion.Incredibles), undoBuffer);
        using var harnessB = new HeadlessArchiveEditorHarness(CreateArchive(GameVersion.Incredibles), undoBuffer);

        int layerA = harnessA.Archive.AddLayer(LayerType.Default);
        int layerB = harnessB.Archive.AddLayer(LayerType.Default);

        // Both archives share the exact same AssetID
        var recA_v0 = CreateSlideRecord("COLLIDING_SLIDE", isEnabled: true);
        var recA_v1 = CreateSlideRecord("COLLIDING_SLIDE", isEnabled: false);
        var recB_v0 = CreateSlideRecord("COLLIDING_SLIDE", isEnabled: false);
        uint sharedId = recA_v0.AssetID;

        var hostB = harnessB.Archive.AddNewAssetHost(recB_v0, layerB);

        // In one MultiAction:
        // - archiveA: Added (v0) -> Modified (v1)  ==> should consolidate to Added (v1) for archiveA
        // - archiveB: Removed (v0)                 ==> must NOT cancel archiveA's Added!
        var hostA = harnessA.Archive.AddNewAssetHost(recA_v0, layerA);
        harnessA.Archive.SetAssetData(sharedId, recA_v1.Data, GameVersion.Incredibles, Platform.GameCube);
        harnessB.Archive.RemoveAsset(sharedId);

        var multi = new MultiAction([harnessA.Editor, harnessB.Editor], [
            new AssetAddedAction(harnessA.Archive.TestSession, harnessA.Archive.TestRepository, hostA, assetRemoved: false),
            new AssetDataSwappedAction(harnessA.Archive, sharedId, recA_v0.Data, recA_v1.Data, GameVersion.Incredibles, Platform.GameCube),
            new AssetAddedAction(harnessB.Archive.TestSession, harnessB.Archive.TestRepository, hostB, assetRemoved: true)
        ]);

        undoBuffer.AddAction(multi);
        Assert.Equal(1, undoBuffer.ActionCount);

        var consolidated = multi.GetActions;
        Assert.Equal(2, consolidated.Count);
        var addedA = Assert.IsType<AssetAddedAction>(consolidated[0]);
        var removedB = Assert.IsType<AssetAddedAction>(consolidated[1]);
        Assert.False(addedA.AssetRemoved);
        Assert.Equal(recA_v1.Data, addedA.AssetData);
        Assert.True(removedB.AssetRemoved);
        Assert.Equal(recB_v0.Data, removedB.AssetData);

        // Undo removes from archiveA and restores into archiveB
        undoBuffer.Undo();
        Assert.False(harnessA.Archive.ContainsAsset(sharedId));
        Assert.True(harnessB.Archive.TryGetHost(sharedId, out var restoredB));
        Assert.False(Assert.IsType<SlidePropertyAsset>(restoredB.EvilHopAsset).IsEnabled);

        // Redo re-adds v1 into archiveA and removes from archiveB
        undoBuffer.Redo();
        Assert.True(harnessA.Archive.TryGetHost(sharedId, out var restoredA));
        Assert.False(Assert.IsType<SlidePropertyAsset>(restoredA.EvilHopAsset).IsEnabled);
        Assert.False(harnessB.Archive.ContainsAsset(sharedId));
    }

    [Fact]
    public void UndoBuffer_RemoveActionsOfArchive_PurgesMultiArchiveEntriesAndCleansUpActiveTransactions()
    {
        var diagnostics = new List<string>();
        var undoBuffer = new UndoBuffer(diagnosticCallback: diagnostics.Add);
        using var harnessA = new HeadlessArchiveEditorHarness(CreateArchive(), undoBuffer);
        using var harnessB = new HeadlessArchiveEditorHarness(CreateArchive(), undoBuffer);

        // Entry 1: A only
        using (undoBuffer.BeginTransactionScope(harnessA.Editor))
        {
            undoBuffer.AddActionToTransaction(harnessA.Editor, new DelegateReversibleAction("A_only", () => { }, () => { }));
        }

        // Entry 2: A + B multi-archive
        using (undoBuffer.BeginTransactionScope([harnessA.Editor, harnessB.Editor]))
        {
            undoBuffer.AddActionToTransaction(harnessA.Editor, new DelegateReversibleAction("AB_A", () => { }, () => { }));
            undoBuffer.AddActionToTransaction(harnessB.Editor, new DelegateReversibleAction("AB_B", () => { }, () => { }));
        }

        Assert.Equal(2, undoBuffer.ActionCount);

        // Start an active multi-archive transaction, then close archive B while it's open
        using (undoBuffer.BeginTransactionScope([harnessA.Editor, harnessB.Editor]))
        {
            undoBuffer.AddActionToTransaction(harnessA.Editor, new DelegateReversibleAction("inFlightA", () => { }, () => { }));
            undoBuffer.RemoveActionsOfArchive(harnessB.Editor);
        }

        // Entry 2 was purged, in-flight transaction was invalidated (not committed), Entry 1 remains intact
        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.True(undoBuffer.CanUndo);
        Assert.Empty(diagnostics);

        // Archive A can still start and commit fresh transactions cleanly
        using (undoBuffer.BeginTransactionScope(harnessA.Editor))
        {
            undoBuffer.AddActionToTransaction(harnessA.Editor, new DelegateReversibleAction("A_fresh", () => { }, () => { }));
        }
        Assert.Equal(2, undoBuffer.ActionCount);
    }

    [Fact]
    public void AssetHistoryManager_SynchronizesBothArchivesAcrossMultiArchiveUndoRedoAndSubsequentEdits()
    {
        var undoBuffer = new UndoBuffer();
        var archiveA = CreateArchive(GameVersion.Incredibles);
        var archiveB = CreateArchive(GameVersion.Incredibles);
        var editorMap = new Dictionary<Archive, ArchiveEditor>();
        var undoHost = new MultiArchiveUndoTransactionHost(undoBuffer, editorMap);

        using var harnessA = new HeadlessArchiveEditorHarness(archiveA, undoBuffer, undoHost);
        using var harnessB = new HeadlessArchiveEditorHarness(archiveB, undoBuffer, undoHost);
        editorMap[archiveA] = harnessA.Editor;
        editorMap[archiveB] = harnessB.Editor;

        int layerA = archiveA.AddLayer(LayerType.Default);
        int layerB = archiveB.AddLayer(LayerType.Default);

        var hostA = archiveA.AddNewAssetHost(CreateSlideRecord("HIST_A", isEnabled: true), layerA);
        harnessA.HistoryManager.AddAsset(hostA);

        AssetHost addedB;
        using (undoBuffer.BeginTransactionScope([harnessA.Editor, harnessB.Editor]))
        {
            var slideA = Assert.IsType<SlidePropertyAsset>(hostA.EvilHopAsset);
            slideA.IsEnabled = false;
            harnessA.HistoryManager.FlushChangesToUndoBuffer(harnessA.Editor, hostA, hard: false);

            addedB = archiveB.AddNewAssetHost(CreateSlideRecord("HIST_B", isEnabled: true), layerB);
        }

        Assert.Equal(1, undoBuffer.ActionCount);

        // Undo reverts A to true and removes B
        undoBuffer.Undo();
        Assert.True(archiveA.TryGetHost(hostA.AssetID, out var undoneA));
        Assert.True(Assert.IsType<SlidePropertyAsset>(undoneA.EvilHopAsset).IsEnabled);
        Assert.False(archiveB.ContainsAsset(addedB.AssetID));

        // Redo restores A to false and re-adds B (and updates historyB!)
        undoBuffer.Redo();
        Assert.True(archiveA.TryGetHost(hostA.AssetID, out var redoneA));
        Assert.False(Assert.IsType<SlidePropertyAsset>(redoneA.EvilHopAsset).IsEnabled);
        Assert.True(archiveB.TryGetHost(addedB.AssetID, out var redoneB));
        Assert.True(Assert.IsType<SlidePropertyAsset>(redoneB.EvilHopAsset).IsEnabled);

        // Subsequent edit on redoneB must be detected and recorded cleanly by historyB
        Assert.IsType<SlidePropertyAsset>(redoneB.EvilHopAsset).IsEnabled = false;
        harnessB.HistoryManager.FlushChangesToUndoBuffer(harnessB.Editor, redoneB, hard: true);
        Assert.Equal(2, undoBuffer.ActionCount);

        // Undoing the subsequent edit on B restores B to true without touching A
        undoBuffer.Undo();
        Assert.True(archiveB.TryGetHost(addedB.AssetID, out var undoneEditB));
        Assert.True(Assert.IsType<SlidePropertyAsset>(undoneEditB.EvilHopAsset).IsEnabled);
    }

    [Fact]
    public void SingleAsset_CrossArchiveBakeScale_RecordsSingleMultiActionAndRoundTripsUndoRedo()
    {
        var undoBuffer = new UndoBuffer();
        var editorMap = new Dictionary<Archive, ArchiveEditor>();
        var undoHost = new MultiArchiveUndoTransactionHost(undoBuffer, editorMap);

        var hipArchive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        var hopArchive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        var workspace = new MultiArchiveWorkspaceHost(hipArchive, hopArchive);
        var archiveHost = new HeadlessArchiveHost(workspace: workspace, undo: undoHost);

        using var hipHarness = new HeadlessArchiveEditorHarness(hipArchive, undoBuffer, undoHost);
        using var hopHarness = new HeadlessArchiveEditorHarness(hopArchive, undoBuffer, undoHost);
        editorMap[hipArchive] = hipHarness.Editor;
        editorMap[hopArchive] = hopHarness.Editor;

        int hipLayer = hipArchive.AddLayer(LayerType.Default);
        int hopLayer = hopArchive.AddLayer(LayerType.Default);

        var minf = new EvilModelInfoAsset { Id = new EvilAssetId(0x71000001u), Name = "CROSS_BAKE_MINF" };
        var minfHost = hopArchive.AddNewAssetHost(AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube), hopLayer);
        hopHarness.HistoryManager.AddAsset(minfHost);

        var simp = new EvilSimpleObjectAsset
        {
            Id = new EvilAssetId(0x71000002u),
            Name = "CROSS_BAKE_SIMP",
            Scale = new NumVector3(2f, 3f, 4f)
        };
        simp.Physical.ModelId = new EvilAssetId(minf.Id.Value);
        var simpHost = hipArchive.AddNewAssetHost(AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube), hipLayer);
        hipHarness.HistoryManager.AddAsset(simpHost);
        simpHost.AssetPropertyChanged += hard => hipHarness.HistoryManager.FlushChangesToUndoBuffer(hipHarness.Editor, simpHost, hard);

        Assert.True(AssetEditorSceneActions.ApplyHostBakeScale(simpHost, archiveHost));

        // Exactly ONE combined MultiAction covering both archives
        Assert.Equal(1, undoBuffer.ActionCount);
        uint bakedModelId = simp.Physical.ModelId.Value;
        Assert.NotEqual(minf.Id.Value, bakedModelId);
        Assert.Equal(NumVector3.One, simp.Scale);
        Assert.True(hopArchive.ContainsAsset(bakedModelId));
        Assert.Contains(bakedModelId, hopArchive.GetLayerAssetIDs(hopLayer));

        // Ctrl+Z removes baked MINF + layer entry from .hop and restores original SIMP in .hip
        undoBuffer.Undo();
        Assert.False(hopArchive.ContainsAsset(bakedModelId));
        Assert.DoesNotContain(bakedModelId, hopArchive.GetLayerAssetIDs(hopLayer));
        Assert.True(hipArchive.TryGetHost(simpHost.AssetID, out var undoneSimpHost));
        var undoneSimp = Assert.IsType<EvilSimpleObjectAsset>(undoneSimpHost.EvilHopAsset);
        Assert.Equal(minf.Id.Value, undoneSimp.Physical.ModelId.Value);
        Assert.Equal(new NumVector3(2f, 3f, 4f), undoneSimp.Scale);

        // Ctrl+Y re-adds scaled baked MINF + layer entry in .hop and reapplies SIMP in .hip
        undoBuffer.Redo();
        Assert.True(hopArchive.TryGetHost(bakedModelId, out var redoneMinfHost));
        Assert.Contains(bakedModelId, hopArchive.GetLayerAssetIDs(hopLayer));
        var redoneMinf = Assert.IsType<EvilModelInfoAsset>(redoneMinfHost.EvilHopAsset);
        Assert.Contains(redoneMinf.Parameters, p => (uint)p.HashId == (uint)EMinfParamType.ScaleModel);

        Assert.True(hipArchive.TryGetHost(simpHost.AssetID, out var redoneSimpHost));
        var redoneSimp = Assert.IsType<EvilSimpleObjectAsset>(redoneSimpHost.EvilHopAsset);
        Assert.Equal(bakedModelId, redoneSimp.Physical.ModelId.Value);
        Assert.Equal(NumVector3.One, redoneSimp.Scale);
    }

    [Fact]
    public void SingleAsset_CrossArchiveBakeRotation_SnapshotsRotatedBytesBeforeHostAddedAndRoundTripsUndoRedo()
    {
        var undoBuffer = new UndoBuffer();
        var editorMap = new Dictionary<Archive, ArchiveEditor>();
        var undoHost = new MultiArchiveUndoTransactionHost(undoBuffer, editorMap);

        var hipArchive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        var hopArchive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        var workspace = new MultiArchiveWorkspaceHost(hipArchive, hopArchive);
        var archiveHost = new HeadlessArchiveHost(workspace: workspace, undo: undoHost);

        using var hipHarness = new HeadlessArchiveEditorHarness(hipArchive, undoBuffer, undoHost);
        using var hopHarness = new HeadlessArchiveEditorHarness(hopArchive, undoBuffer, undoHost);
        editorMap[hipArchive] = hipHarness.Editor;
        editorMap[hopArchive] = hopHarness.Editor;

        int hipLayer = hipArchive.AddLayer(LayerType.Default);
        int hopLayer = hopArchive.AddLayer(LayerType.Default);

        byte[] originalClumpBytes = BuildSyntheticClump();
        var modl = new AssetMODL("CROSS_ROT_MODL", originalClumpBytes);
        hopArchive.AddNewAsset(modl, hopLayer);

        var simp = new EvilSimpleObjectAsset
        {
            Id = new EvilAssetId(0x72000002u),
            Name = "CROSS_ROT_SIMP",
            Angle = new NumVector3(MathUtil.DegreesToRadians(90f), 0f, 0f)
        };
        simp.Physical.ModelId = new EvilAssetId(modl.assetID);
        var simpHost = hipArchive.AddNewAssetHost(AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube), hipLayer);
        hipHarness.HistoryManager.AddAsset(simpHost);
        simpHost.AssetPropertyChanged += hard => hipHarness.HistoryManager.FlushChangesToUndoBuffer(hipHarness.Editor, simpHost, hard);

        Assert.True(AssetEditorSceneActions.ApplyHostBakeRotation(simpHost, archiveHost));

        Assert.Equal(1, undoBuffer.ActionCount);
        uint bakedModelId = simp.Physical.ModelId.Value;
        Assert.NotEqual(modl.assetID, bakedModelId);
        Assert.Equal(NumVector3.Zero, simp.Angle);
        Assert.True(hopArchive.TryGetHost(bakedModelId, out var bakedHost));
        byte[] rotatedBytes = bakedHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data;
        Assert.NotEqual(originalClumpBytes, rotatedBytes);

        // Undo removes baked MODL and layer entry, restores entity angle & model ID
        undoBuffer.Undo();
        Assert.False(hopArchive.ContainsAsset(bakedModelId));
        Assert.DoesNotContain(bakedModelId, hopArchive.GetLayerAssetIDs(hopLayer));
        Assert.True(hipArchive.TryGetHost(simpHost.AssetID, out var undoneSimpHost));
        var undoneSimp = Assert.IsType<EvilSimpleObjectAsset>(undoneSimpHost.EvilHopAsset);
        Assert.Equal(modl.assetID, undoneSimp.Physical.ModelId.Value);
        Assert.Equal(MathUtil.DegreesToRadians(90f), undoneSimp.Angle.X, 4);

        // Redo restores the exact ROTATED model bytes (not unrotated original bytes)
        undoBuffer.Redo();
        Assert.True(hopArchive.TryGetHost(bakedModelId, out var redoneBakedHost));
        Assert.Contains(bakedModelId, hopArchive.GetLayerAssetIDs(hopLayer));
        byte[] redoneBytes = redoneBakedHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data;
        Assert.Equal(rotatedBytes, redoneBytes);

        Assert.True(hipArchive.TryGetHost(simpHost.AssetID, out var redoneSimpHost));
        var redoneSimp = Assert.IsType<EvilSimpleObjectAsset>(redoneSimpHost.EvilHopAsset);
        Assert.Equal(bakedModelId, redoneSimp.Physical.ModelId.Value);
        Assert.Equal(NumVector3.Zero, redoneSimp.Angle);
    }

    [Fact]
    public void LegacyBakeScaleLocal_SnapshotsScaledBytesBeforeHostAddedAndPreservesOnRedo()
    {
        var undoBuffer = new UndoBuffer();
        var editorMap = new Dictionary<Archive, ArchiveEditor>();
        var undoHost = new MultiArchiveUndoTransactionHost(undoBuffer, editorMap);

        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        using var harness = new HeadlessArchiveEditorHarness(archive, undoBuffer, undoHost);
        editorMap[archive] = harness.Editor;

        int layer = archive.AddLayer(LayerType.Default);
        byte[] originalClumpBytes = BuildSyntheticClump();
        var modl = new AssetMODL("LEGACY_SCALE_MODL", originalClumpBytes);
        archive.AddNewAsset(modl, layer);

        uint bakedId;
        using (undoBuffer.BeginTransactionScope(harness.Editor))
        {
            bakedId = ArchiveModelBakeService.ApplyBakeScaleLocal(archive, modl, new Vector3(2f, 3f, 4f));
        }

        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.True(archive.TryGetHost(bakedId, out var bakedHost));
        byte[] scaledBytes = bakedHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data;
        Assert.NotEqual(originalClumpBytes, scaledBytes);

        undoBuffer.Undo();
        Assert.False(archive.ContainsAsset(bakedId));

        undoBuffer.Redo();
        Assert.True(archive.TryGetHost(bakedId, out var redoneHost));
        byte[] redoneBytes = redoneHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data;
        Assert.Equal(scaledBytes, redoneBytes);
    }

    [Fact]
    public async Task BulkApplyScale_CrossArchive_RecordsSingleMultiActionAndRoundTripsUndoRedo_AndBlocksBusyModelArchive()
    {
        var undoBuffer = new UndoBuffer();
        var editorMap = new Dictionary<Archive, ArchiveEditor>();
        var undoHost = new MultiArchiveUndoTransactionHost(undoBuffer, editorMap);

        var hipArchive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        var hopArchive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        var workspace = new MultiArchiveWorkspaceHost(hipArchive, hopArchive);
        var archiveHost = new HeadlessArchiveHost(workspace: workspace, undo: undoHost);

        using var hipHarness = new HeadlessArchiveEditorHarness(hipArchive, undoBuffer, undoHost);
        using var hopHarness = new HeadlessArchiveEditorHarness(hopArchive, undoBuffer, undoHost);
        editorMap[hipArchive] = hipHarness.Editor;
        editorMap[hopArchive] = hopHarness.Editor;

        int hipLayer = hipArchive.AddLayer(LayerType.Default);
        int hopLayer = hopArchive.AddLayer(LayerType.Default);

        var minf = new EvilModelInfoAsset { Id = new EvilAssetId(0x73000001u), Name = "BULK_HOP_MINF" };
        var minfHost = hopArchive.AddNewAssetHost(AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube), hopLayer);
        hopHarness.HistoryManager.AddAsset(minfHost);

        var simp = new EvilSimpleObjectAsset
        {
            Id = new EvilAssetId(0x73000002u),
            Name = "BULK_HIP_SIMP",
            Position = new NumVector3(1f, 2f, 3f)
        };
        simp.Physical.ModelId = new EvilAssetId(minf.Id.Value);
        var simpHost = hipArchive.AddNewAssetHost(AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube), hipLayer);
        hipHarness.HistoryManager.AddAsset(simpHost);

        var openEditors = new[] { hipHarness.Editor, hopHarness.Editor };

        // 1. Verify TryResolveScaleTransactionParticipants rejects when secondary archive is closing/busy
        var snapshot = ArchiveModelTransformer.CaptureApplyScaleSnapshot(
            hipArchive,
            new Vector3(2f, 3f, 4f),
            [AssetType.SimpleObject],
            bakeEntityUnproportionalScales: true,
            bakeNpcsVilScales: false,
            host: archiveHost);
        var preparedCheck = ArchiveModelTransformer.PrepareApplyScale(snapshot);

        Assert.False(ArchiveEditorBulkTransformCoordinator.TryResolveScaleTransactionParticipants(
            hipHarness.Editor,
            preparedCheck,
            openEditors,
            out var blockedParticipants,
            isBusyOrClosing: ae => ReferenceEquals(ae, hopHarness.Editor)));
        Assert.Empty(blockedParticipants);

        Assert.True(ArchiveEditorBulkTransformCoordinator.TryResolveScaleTransactionParticipants(
            hipHarness.Editor,
            preparedCheck,
            openEditors,
            out var resolvedParticipants,
            isBusyOrClosing: _ => false));
        Assert.Equal([hipHarness.Editor, hopHarness.Editor], resolvedParticipants);

        // 2. Run full Bulk ApplyScaleAsync with multi-archive transaction scope
        var (runner, teardown, opHost) = CreateHeadlessOpHost();
        using (runner)
        using (opHost)
        {
            var coordinator = new ArchiveEditorBulkTransformCoordinator(
                asyncOperationHost: opHost,
                isIoRunning: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => teardown.IsClosing,
                getCurrentArchive: () => hipArchive,
                beginTransactionScope: () => undoBuffer.BeginTransactionScope(hipHarness.Editor));

            List<ArchiveEditor> participants = null;
            AsyncOperationOutcome<bool> outcome = await coordinator.ApplyScaleAsync(
                promptScale: _ => new ApplyScaleRequest(
                    new Vector3(2f, 3f, 4f),
                    [AssetType.SimpleObject],
                    BakeEntityUnproportionalScales: true,
                    BakeNpcVilScales: false),
                captureSnapshot: (arch, req) => ArchiveModelTransformer.CaptureApplyScaleSnapshot(
                    arch,
                    req.Scale,
                    req.AssetTypes,
                    req.BakeEntityUnproportionalScales,
                    req.BakeNpcVilScales,
                    host: archiveHost),
                prepareScale: ArchiveModelTransformer.PrepareApplyScale,
                applyPreparedScale: (arch, prepared) => ArchiveModelTransformer.ApplyPreparedScale(arch, prepared, notifyPerHost: false),
                commitAssetPropertyChanges: mutatedHosts =>
                {
                    foreach (var host in mutatedHosts)
                        hipHarness.HistoryManager.FlushChangesToUndoBuffer(hipHarness.Editor, host, hard: false);
                },
                canCommitPrepared: (_, prepared) => ArchiveEditorBulkTransformCoordinator.TryResolveScaleTransactionParticipants(
                    hipHarness.Editor,
                    prepared,
                    openEditors,
                    out participants,
                    isBusyOrClosing: _ => false),
                beginPreparedTransactionScope: (_, _) => undoBuffer.BeginTransactionScope(participants));

            Assert.True(outcome.Succeeded);
            Assert.True(outcome.Result);
        }

        // Exactly ONE MultiAction recorded across both .hip and .hop
        Assert.Equal(1, undoBuffer.ActionCount);
        uint bakedModelId = simp.Physical.ModelId.Value;
        Assert.NotEqual(minf.Id.Value, bakedModelId);
        Assert.Equal(new NumVector3(2f, 6f, 12f), simp.Position);
        Assert.True(hopArchive.ContainsAsset(bakedModelId));
        Assert.Contains(bakedModelId, hopArchive.GetLayerAssetIDs(hopLayer));

        // Ctrl+Z reverts .hip entity AND removes baked model + layer entry from .hop in ONE step
        undoBuffer.Undo();
        Assert.False(hopArchive.ContainsAsset(bakedModelId));
        Assert.DoesNotContain(bakedModelId, hopArchive.GetLayerAssetIDs(hopLayer));
        Assert.True(hipArchive.TryGetHost(simpHost.AssetID, out var undoneSimpHost));
        var undoneSimp = Assert.IsType<EvilSimpleObjectAsset>(undoneSimpHost.EvilHopAsset);
        Assert.Equal(minf.Id.Value, undoneSimp.Physical.ModelId.Value);
        Assert.Equal(new NumVector3(1f, 2f, 3f), undoneSimp.Position);

        // Ctrl+Y restores baked model + layer entry in .hop AND scaled entity in .hip in ONE step
        undoBuffer.Redo();
        Assert.True(hopArchive.TryGetHost(bakedModelId, out var redoneMinfHost));
        Assert.Contains(bakedModelId, hopArchive.GetLayerAssetIDs(hopLayer));
        var redoneMinf = Assert.IsType<EvilModelInfoAsset>(redoneMinfHost.EvilHopAsset);
        Assert.Contains(redoneMinf.Parameters, p => (uint)p.HashId == (uint)EMinfParamType.ScaleModel);

        Assert.True(hipArchive.TryGetHost(simpHost.AssetID, out var redoneSimpHost));
        var redoneSimp = Assert.IsType<EvilSimpleObjectAsset>(redoneSimpHost.EvilHopAsset);
        Assert.Equal(bakedModelId, redoneSimp.Physical.ModelId.Value);
        Assert.Equal(new NumVector3(2f, 6f, 12f), redoneSimp.Position);
    }

    [Fact]
    public void UndoBuffer_HasActiveTransaction_TracksSingleMultiNullAndExceptionUnwoundScopes()
    {
        var undoBuffer = new UndoBuffer();
        using var harnessA = new HeadlessArchiveEditorHarness(CreateArchive(), undoBuffer);
        using var harnessB = new HeadlessArchiveEditorHarness(CreateArchive(), undoBuffer);

        Assert.False(undoBuffer.HasActiveTransaction(harnessA.Editor));
        Assert.False(undoBuffer.HasActiveTransaction(harnessB.Editor));
        Assert.False(undoBuffer.HasActiveTransaction(null));

        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using (undoBuffer.BeginTransactionScope(harnessA.Editor))
            {
                Assert.True(undoBuffer.HasActiveTransaction(harnessA.Editor));
                Assert.False(undoBuffer.HasActiveTransaction(harnessB.Editor));
                throw new InvalidOperationException("simulated failure");
            }
        }));

        Assert.False(undoBuffer.HasActiveTransaction(harnessA.Editor));

        using (undoBuffer.BeginTransactionScope([harnessA.Editor, harnessB.Editor]))
        {
            Assert.True(undoBuffer.HasActiveTransaction(harnessA.Editor));
            Assert.True(undoBuffer.HasActiveTransaction(harnessB.Editor));
            Assert.False(undoBuffer.HasActiveTransaction(null));
        }

        Assert.False(undoBuffer.HasActiveTransaction(harnessA.Editor));
        Assert.False(undoBuffer.HasActiveTransaction(harnessB.Editor));

        using (undoBuffer.BeginTransactionScope((ArchiveEditor)null))
        {
            Assert.True(undoBuffer.HasActiveTransaction(null));
        }

        Assert.False(undoBuffer.HasActiveTransaction(null));
    }
}
