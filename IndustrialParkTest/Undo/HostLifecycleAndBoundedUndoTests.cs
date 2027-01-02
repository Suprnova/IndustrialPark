using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using IndustrialPark.Undo.Actions;
using IndustrialPark.AssetEditors;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest.Undo;

public sealed class HostLifecycleAndBoundedUndoTests
{
    private static Archive CreateArchive(
        GameVersion game = GameVersion.Incredibles,
        Platform platform = Platform.GameCube) =>
        new(
            platform,
            game,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2026-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

    private static AssetRecord CreateSlideRecord(string name, bool isEnabled, GameVersion game = GameVersion.Incredibles, Platform platform = Platform.GameCube)
    {
        var slide = (SlidePropertyAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, game, platform);
        slide.Name = name;
        slide.Id = new AssetId(new AssetID(name));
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

    private sealed class RecordingUndoAction(string name, Action onUndo, Action onRedo) : IReversibleAction
    {
        public void Undo() => onUndo?.Invoke();
        public void Redo() => onRedo?.Invoke();
        public override string ToString() => name;
    }

    private sealed class HeadlessUndoHost(UndoBuffer undoBuffer) : IUndoTransactionHost
    {
        public object GetTransactionOwner(IndustrialPark.Assets.Asset asset) => null;
        public object GetTransactionOwner(AssetHost host) => null;
        public void BeginTransaction(object owner) => undoBuffer.BeginTransaction(null);
        public void EndTransaction(object owner) => undoBuffer.EndTransaction(null);
        public void AddActionToTransaction(object owner, IReversibleAction action) => undoBuffer.AddActionToTransaction(null, action);
    }

    [Fact]
    public void HostPropertySubscriptions_TrackUntrackAndClear_PreventDetachedHostNotifications()
    {
        var archive = CreateArchive();
        int layer = archive.AddLayer(LayerType.Default);

        var evilHost = archive.AddNewAssetHost(CreateSlideRecord("SUB_EVIL_SLIDE", isEnabled: true), layer);
        Assert.True(evilHost.IsEvilHopBacked);
        Assert.Null(evilHost.LegacyAsset);

        var legacyCounter = new DynaEnemyIN2Rat("SUB_LEGACY_SIMP", SharpDX.Vector3.Zero);
        legacyCounter.SetGame(GameVersion.Incredibles);
        var legacyHost = AssetHost.FromLegacy(legacyCounter, Platform.GameCube);

        var subscriptions = new Dictionary<AssetHost, Action>(ReferenceEqualityComparer.Instance);
        var notified = new List<(AssetHost Host, bool Hard)>();

        ArchiveEditor.TrackHostPropertySubscription(subscriptions, evilHost, (h, hard) => notified.Add((h, hard)));
        // Re-tracking the same host replaces prior subscription without double-firing
        ArchiveEditor.TrackHostPropertySubscription(subscriptions, evilHost, (h, hard) => notified.Add((h, hard)));
        ArchiveEditor.TrackHostPropertySubscription(subscriptions, legacyHost, (h, hard) => notified.Add((h, hard)));

        evilHost.NotifyAssetChanged(hard: true);
        legacyHost.NotifyAssetChanged(hard: false);
        Assert.Equal(2, notified.Count);
        Assert.Same(evilHost, notified[0].Host);
        Assert.True(notified[0].Hard);
        Assert.Same(legacyHost, notified[1].Host);
        Assert.False(notified[1].Hard);

        // Removing the EvilHop host unsubscribes it so detached notifications are ignored
        Assert.True(ArchiveEditor.UntrackHostPropertySubscription(subscriptions, evilHost));
        Assert.False(ArchiveEditor.UntrackHostPropertySubscription(subscriptions, evilHost));
        evilHost.NotifyAssetChanged(hard: true);
        Assert.Equal(2, notified.Count);

        // Clearing remaining subscriptions unsubscribes legacy host too
        ArchiveEditor.ClearHostPropertySubscriptions(subscriptions);
        Assert.Empty(subscriptions);
        legacyCounter.InvokePropertyChanged(true);
        legacyHost.NotifyAssetChanged(true);
        Assert.Equal(2, notified.Count);
    }

    [Fact]
    public void AssetHistoryManager_RefreshesSnapshotsOnUndoAndRedo_WithoutArchiveEditor()
    {
        var archive = CreateArchive();
        int layer = archive.AddLayer(LayerType.Default);

        var initialHost = archive.AddNewAssetHost(CreateSlideRecord("HIST_SYNC_SLIDE", isEnabled: true), layer);
        var undoBuffer = new UndoBuffer();
        using var historyManager = new AssetHistoryManager(archive, undoBuffer);
        historyManager.AddAsset(initialHost);

        // Edit 1: true -> false
        var slide1 = Assert.IsType<SlidePropertyAsset>(initialHost.EvilHopAsset);
        slide1.IsEnabled = false;
        historyManager.FlushChangesToUndoBuffer(null, initialHost, hard: true);
        Assert.Equal(1, undoBuffer.ActionCount);

        // Undo Edit 1 -> host is replaced in repository with IsEnabled == true, history must refresh to true
        undoBuffer.Undo();
        Assert.True(archive.TryGetHost(initialHost.AssetID, out var undoneHost));
        Assert.NotSame(initialHost, undoneHost);
        var undoneSlide = Assert.IsType<SlidePropertyAsset>(undoneHost.EvilHopAsset);
        Assert.True(undoneSlide.IsEnabled);

        // Re-apply the exact same edit (true -> false) on the undone host; must NOT be dropped as unchanged
        undoneSlide.IsEnabled = false;
        historyManager.FlushChangesToUndoBuffer(null, undoneHost, hard: true);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);
        Assert.Equal(1, undoBuffer.ActionCount);

        // Undo again -> back to true
        undoBuffer.Undo();
        Assert.True(archive.TryGetHost(initialHost.AssetID, out var undoneHost2));
        Assert.True(Assert.IsType<SlidePropertyAsset>(undoneHost2.EvilHopAsset).IsEnabled);

        // Redo -> back to false, history must refresh to false
        undoBuffer.Redo();
        Assert.True(archive.TryGetHost(initialHost.AssetID, out var redoneHost));
        var redoneSlide = Assert.IsType<SlidePropertyAsset>(redoneHost.EvilHopAsset);
        Assert.False(redoneSlide.IsEnabled);

        // Mutating from redone state (false -> true) must record a new swap action
        redoneSlide.IsEnabled = true;
        historyManager.FlushChangesToUndoBuffer(null, redoneHost, hard: true);
        Assert.Equal(2, undoBuffer.ActionCount);

        // Undo newest edit restores false
        undoBuffer.Undo();
        Assert.True(archive.TryGetHost(initialHost.AssetID, out var afterSecondUndo));
        Assert.False(Assert.IsType<SlidePropertyAsset>(afterSecondUndo.EvilHopAsset).IsEnabled);
    }

    [Fact]
    public void AssetHistoryManager_SyncsAssetAddedActionOnUndoAndRedo_AndIsolatesArchives()
    {
        var archiveA = CreateArchive();
        var archiveB = CreateArchive();
        int layerA = archiveA.AddLayer(LayerType.Default);
        int layerB = archiveB.AddLayer(LayerType.Default);

        var undoBuffer = new UndoBuffer();
        var undoHost = new HeadlessUndoHost(undoBuffer);
        archiveA.Subscriber.SetupUndoBuffer(owner: null, undoHost);

        using var historyA = new AssetHistoryManager(archiveA, undoBuffer);
        using var historyB = new AssetHistoryManager(archiveB, undoBuffer);

        // Seed archiveB with an asset of the exact same ID to ensure archive isolation
        var recordB = CreateSlideRecord("SHARED_SLIDE_ID", isEnabled: true);
        var hostB = archiveB.AddNewAssetHost(recordB, layerB);
        historyB.AddAsset(hostB);

        // Add asset to archiveA inside a transaction so AssetAddedAction is recorded in undoBuffer
        undoBuffer.BeginTransaction(null);
        var hostA = archiveA.AddNewAssetHost(CreateSlideRecord("SHARED_SLIDE_ID", isEnabled: true), layerA);
        undoBuffer.EndTransaction(null);
        Assert.Equal(1, undoBuffer.ActionCount);

        // Undo addition in archiveA -> asset removed from archiveA and historyA, archiveB untouched
        undoBuffer.Undo();
        Assert.False(archiveA.ContainsAsset(hostA.AssetID));
        Assert.True(archiveB.ContainsAsset(hostB.AssetID));

        // Redo addition in archiveA -> asset restored and historyA snapshot refreshed
        undoBuffer.Redo();
        Assert.True(archiveA.TryGetHost(hostA.AssetID, out var redoneHostA));
        var redoneSlideA = Assert.IsType<SlidePropertyAsset>(redoneHostA.EvilHopAsset);
        redoneSlideA.IsEnabled = false;
        historyA.FlushChangesToUndoBuffer(null, redoneHostA, hard: true);
        Assert.Equal(2, undoBuffer.ActionCount);

        // Now remove asset from archiveA inside transaction
        undoBuffer.BeginTransaction(null);
        archiveA.RemoveAsset(hostA.AssetID);
        undoBuffer.EndTransaction(null);
        Assert.False(archiveA.ContainsAsset(hostA.AssetID));
        Assert.Equal(3, undoBuffer.ActionCount);

        // Undo removal -> asset restored with IsEnabled == false and historyA tracks it again
        undoBuffer.Undo();
        Assert.True(archiveA.TryGetHost(hostA.AssetID, out var restoredAfterDeleteUndo));
        var restoredSlide = Assert.IsType<SlidePropertyAsset>(restoredAfterDeleteUndo.EvilHopAsset);
        Assert.False(restoredSlide.IsEnabled);

        restoredSlide.IsEnabled = true;
        historyA.FlushChangesToUndoBuffer(null, restoredAfterDeleteUndo, hard: true);
        Assert.Equal(3, undoBuffer.ActionCount);

        // ArchiveB snapshot is still intact and unaffected by archiveA's undo/redo
        var slideB = Assert.IsType<SlidePropertyAsset>(hostB.EvilHopAsset);
        slideB.IsEnabled = false;
        historyB.FlushChangesToUndoBuffer(null, hostB, hard: true);
        Assert.Equal(4, undoBuffer.ActionCount);
    }

    [Fact]
    public void InternalMultiAssetEditor_ReplaceMatchingHosts_RebindsMatchingSlotsAndRebuildsDescriptors()
    {
        var slide1Old = (SlidePropertyAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube);
        slide1Old.Name = "MULTI_SLIDE_1";
        slide1Old.Id = new AssetId(0x11110001u);
        slide1Old.IsEnabled = true;
        var host1Old = AssetHost.FromEvilHop(slide1Old, GameVersion.Incredibles, Platform.GameCube);

        var slide2 = (SlidePropertyAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube);
        slide2.Name = "MULTI_SLIDE_2";
        slide2.Id = new AssetId(0x11110002u);
        var host2 = AssetHost.FromEvilHop(slide2, GameVersion.Incredibles, Platform.GameCube);

        var hosts = new[] { host1Old, host2 };

        // Replacement with matching ID and AssetType
        var slide1New = (SlidePropertyAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube);
        slide1New.Name = "MULTI_SLIDE_1_REBOUND";
        slide1New.Id = new AssetId(0x11110001u);
        slide1New.IsEnabled = false;
        var host1New = AssetHost.FromEvilHop(slide1New, GameVersion.Incredibles, Platform.GameCube);

        Assert.True(InternalMultiAssetEditor.ReplaceMatchingHosts(hosts, host1New));
        Assert.Same(host1New, hosts[0]);
        Assert.Same(host2, hosts[1]);

        // Descriptors and title label reflect the rebound host
        var descriptors = InternalMultiAssetEditor.CreateDescriptors(hosts);
        Assert.Equal(2, descriptors.Length);
        var d0 = Assert.IsType<DynamicTypeDescriptor>(descriptors[0]);
        var d1 = Assert.IsType<DynamicTypeDescriptor>(descriptors[1]);
        Assert.Same(slide1New, d0.Component);
        Assert.Same(slide2, d1.Component);
        Assert.Equal("MULTI_SLIDE_1_REBOUND | MULTI_SLIDE_2", InternalMultiAssetEditor.FormatTitleLabel(hosts));

        // Non-matching ID returns false and leaves slots unchanged
        var unrelated = AssetHost.FromEvilHop(
            new MarkerAsset { Id = new AssetId(0x99999999u), Name = "UNRELATED" },
            GameVersion.Incredibles,
            Platform.GameCube);
        Assert.False(InternalMultiAssetEditor.ReplaceMatchingHosts(hosts, unrelated));

        // Same ID but different AssetType returns false and leaves slots unchanged
        var mismatchedType = AssetHost.FromEvilHop(
            new MarkerAsset { Id = new AssetId(0x11110001u), Name = "WRONG_TYPE" },
            GameVersion.Incredibles,
            Platform.GameCube);
        Assert.False(InternalMultiAssetEditor.ReplaceMatchingHosts(hosts, mismatchedType));
        Assert.Same(host1New, hosts[0]);
    }

    [Fact]
    public void UndoBuffer_NestedTransactions_MergeIntoSingleCommitAndUseDiagnosticCallbackOnUnmatchedEnd()
    {
        var diagnostics = new List<string>();
        var events = new List<string>();
        var undoBuffer = new UndoBuffer(diagnosticCallback: diagnostics.Add);

        // Unmatched EndTransaction reports via diagnostic callback instead of throwing or showing UI
        undoBuffer.EndTransaction(null);
        Assert.Single(diagnostics);
        Assert.False(undoBuffer.CanUndo);

        // Outer transaction with nested inner transaction commits once at depth 0
        undoBuffer.BeginTransaction(null);
        undoBuffer.AddActionToTransaction(null, new RecordingUndoAction("outer-1", () => events.Add("undo:outer-1"), () => events.Add("redo:outer-1")));

        undoBuffer.BeginTransaction(null);
        undoBuffer.AddActionToTransaction(null, new RecordingUndoAction("inner-1", () => events.Add("undo:inner-1"), () => events.Add("redo:inner-1")));
        undoBuffer.EndTransaction(null);

        // Still inside outer transaction; nothing committed yet
        Assert.Equal(0, undoBuffer.ActionCount);
        Assert.False(undoBuffer.CanUndo);

        undoBuffer.AddActionToTransaction(null, new RecordingUndoAction("outer-2", () => events.Add("undo:outer-2"), () => events.Add("redo:outer-2")));
        undoBuffer.EndTransaction(null);

        // Committed as a single consolidated MultiAction
        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.True(undoBuffer.CanUndo);
        Assert.Single(diagnostics);

        undoBuffer.Undo();
        Assert.Equal(["undo:outer-2", "undo:inner-1", "undo:outer-1"], events);
        Assert.False(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);

        events.Clear();
        undoBuffer.Redo();
        Assert.Equal(["redo:outer-1", "redo:inner-1", "redo:outer-2"], events);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);
    }

    [Fact]
    public void UndoBuffer_EvictsOldestEntriesByCountLimit_KeepingCurrentIndexValid()
    {
        var events = new List<string>();
        var undoBuffer = new UndoBuffer(maxActionCount: 3);

        for (int i = 1; i <= 5; i++)
        {
            int idx = i;
            undoBuffer.AddAction(new MultiAction(null, [
                new RecordingUndoAction($"a{idx}", () => events.Add($"undo:{idx}"), () => events.Add($"redo:{idx}"))
            ]));
        }

        Assert.Equal(3, undoBuffer.ActionCount);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);

        // Undoing 3 times should only undo actions 5, 4, 3 (1 and 2 were evicted)
        undoBuffer.Undo();
        undoBuffer.Undo();
        undoBuffer.Undo();

        Assert.False(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);
        Assert.Equal(["undo:5", "undo:4", "undo:3"], events);

        events.Clear();
        undoBuffer.Redo();
        undoBuffer.Redo();
        undoBuffer.Redo();

        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);
        Assert.Equal(["redo:3", "redo:4", "redo:5"], events);
    }

    [Fact]
    public void UndoBuffer_EvictsOldestEntriesBySerializedByteBudget_AndUpdatesBytesOnRedoTruncation()
    {
        var archive = CreateArchive();
        var undoBuffer = new UndoBuffer(maxActionCount: 10, maxSerializedBytes: 100);

        MultiAction CreateSwap(uint id, int prevLen, int newLen) =>
            new(null, [new AssetDataSwappedAction(archive, id, new byte[prevLen], new byte[newLen], GameVersion.Incredibles, Platform.GameCube)]);

        // Entry 1: 40 bytes (20 + 20)
        undoBuffer.AddAction(CreateSwap(1, 20, 20));
        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.Equal(40, undoBuffer.EstimatedSerializedBytes);

        // Entry 2: 40 bytes -> total 80 <= 100
        undoBuffer.AddAction(CreateSwap(2, 20, 20));
        Assert.Equal(2, undoBuffer.ActionCount);
        Assert.Equal(80, undoBuffer.EstimatedSerializedBytes);

        // Entry 3: 40 bytes -> total 120 > 100 -> Entry 1 evicted -> total 80 (entries 2, 3)
        undoBuffer.AddAction(CreateSwap(3, 20, 20));
        Assert.Equal(2, undoBuffer.ActionCount);
        Assert.Equal(80, undoBuffer.EstimatedSerializedBytes);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);

        // Undo Entry 3 (currentIndex points to Entry 2), then add Entry 4 (50 bytes)
        // Redo truncation drops Entry 3 (-40 bytes -> 40), adding Entry 4 (+50 -> 90 <= 100), no eviction!
        undoBuffer.Undo();
        Assert.True(undoBuffer.CanUndo);
        Assert.True(undoBuffer.CanRedo);

        undoBuffer.AddAction(CreateSwap(4, 25, 25));
        Assert.Equal(2, undoBuffer.ActionCount);
        Assert.Equal(90, undoBuffer.EstimatedSerializedBytes);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);

        // Adding a single oversized entry (150 bytes > 100) evicts all older entries but keeps the newest entry undoable
        undoBuffer.AddAction(CreateSwap(5, 75, 75));
        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.Equal(150, undoBuffer.EstimatedSerializedBytes);
        Assert.True(undoBuffer.CanUndo);
        Assert.False(undoBuffer.CanRedo);

        Assert.Throws<ArgumentOutOfRangeException>(() => new UndoBuffer(maxActionCount: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UndoBuffer(maxSerializedBytes: 0));
    }
}
