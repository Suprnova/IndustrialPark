using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using Xunit;
using IndustrialPark.Undo.Actions;

namespace IndustrialParkTest.Undo;

public sealed class MultiActionConsolidationTests
{
    private sealed class TestArchive : Archive
    {
        public TestArchive(GameVersion game = GameVersion.Incredibles, Platform platform = Platform.GameCube)
            : base(
                platform,
                game,
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                "2026-01-01",
                autoLayers: false,
                addDefaultAssets: false,
                subscriptions: false,
                host: HeadlessArchiveHost.Instance)
        {
        }

        public ArchiveSession TestSession => session;
        public AssetRepository TestRepository => assetRepository;
    }

    private sealed class HeadlessUndoHost(UndoBuffer undoBuffer) : IUndoTransactionHost
    {
        public object GetTransactionOwner(IndustrialPark.Assets.Asset asset) => null;
        public object GetTransactionOwner(AssetHost host) => null;
        public void BeginTransaction(object owner) => undoBuffer.BeginTransaction(null);
        public void EndTransaction(object owner) => undoBuffer.EndTransaction(null);
        public void AddActionToTransaction(object owner, IReversibleAction action) => undoBuffer.AddActionToTransaction(null, action);
    }

    private sealed class DummyAction(string label) : IReversibleAction
    {
        public void Undo() { }
        public void Redo() { }
        public override string ToString() => label;
    }

    private static (AssetHost Host, byte[] Bytes) CreateSlideHost(
        string name,
        float unknown1,
        bool isEnabled = true,
        GameVersion game = GameVersion.Incredibles,
        Platform platform = Platform.GameCube)
    {
        var slide = (SlidePropertyAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, game, platform);
        slide.Name = name;
        slide.Id = new AssetId(AssetRecord.BKDRHash(name));
        slide.IsEnabled = isEnabled;
        ((Physical.ISlidePropertyAsset)slide).Unknown1 = unknown1;

        var profile = Serializer.Create(game, platform).Profile;
        byte[] bytes = AssetCodec.Write(slide, profile);

        var record = new AssetRecord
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

        var host = Archive.CreateAssetHostForStorage(record, game, platform, testBuild: false, out _, profile);
        return (host, bytes);
    }

    private static AssetAddedAction MakeAdd(TestArchive archive, AssetHost host) =>
        new(archive.TestSession, archive.TestRepository, host, assetRemoved: false);

    private static AssetAddedAction MakeRemove(TestArchive archive, AssetHost host) =>
        new(archive.TestSession, archive.TestRepository, host, assetRemoved: true);

    private static AssetDataSwappedAction MakeSwap(TestArchive archive, uint assetID, byte[] prev, byte[] next) =>
        new(archive, assetID, prev, next, archive.Game, archive.Platform);

    private static byte[] GetCurrentBytes(TestArchive archive, uint assetID)
    {
        Assert.True(archive.TryGetHost(assetID, out var host));
        return host.ToAssetRecord(archive.Game, archive.Platform).Data;
    }

    private static void ExecuteUndo(List<IReversibleAction> actions)
    {
        for (int i = actions.Count - 1; i >= 0; i--)
            actions[i].Undo();
    }

    private static void ExecuteRedo(List<IReversibleAction> actions)
    {
        for (int i = 0; i < actions.Count; i++)
            actions[i].Redo();
    }

    [Fact]
    public void ModifiedThenRemoved_PreservesPreTransactionDataAndRestoresOnUndo()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);

        var (hostV0, v0) = CreateSlideHost("CONSOL_MOD_REM", unknown1: 10f, isEnabled: true);
        var (hostV1, v1) = CreateSlideHost("CONSOL_MOD_REM", unknown1: 20f, isEnabled: false);
        uint id = hostV0.AssetID;

        archive.AddNewAssetHost(hostV0.ToAssetRecord(archive.Game, archive.Platform), layer);
        archive.SetAssetData(id, v1, archive.Game, archive.Platform);
        archive.RemoveAsset(id);

        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeSwap(archive, id, v0, v1),
            MakeRemove(archive, hostV1)
        ]);

        var single = Assert.Single(consolidated);
        var removed = Assert.IsType<AssetAddedAction>(single);
        Assert.True(removed.AssetRemoved);
        Assert.Equal(v0, removed.AssetData);
        Assert.Equal(v0.Length, removed.Record.FileSize);

        ExecuteUndo(consolidated);
        Assert.Equal(v0, GetCurrentBytes(archive, id));

        ExecuteRedo(consolidated);
        Assert.False(archive.ContainsAsset(id));
    }

    [Fact]
    public void ModifiedThenRemovedThenAdded_WithArchive_ConsolidatesToSingleSwapFromV0ToV2()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);

        var (hostV0, v0) = CreateSlideHost("CONSOL_MOD_REM_ADD", unknown1: 10f);
        var (hostV1, v1) = CreateSlideHost("CONSOL_MOD_REM_ADD", unknown1: 20f);
        var (hostV2, v2) = CreateSlideHost("CONSOL_MOD_REM_ADD", unknown1: 30f);
        uint id = hostV0.AssetID;

        archive.AddNewAssetHost(hostV0.ToAssetRecord(archive.Game, archive.Platform), layer);
        archive.SetAssetData(id, v1, archive.Game, archive.Platform);
        archive.RemoveAsset(id);
        archive.AddNewAssetHost(hostV2.ToAssetRecord(archive.Game, archive.Platform), layer);

        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeSwap(archive, id, v0, v1),
            MakeRemove(archive, hostV1),
            MakeAdd(archive, hostV2)
        ]);

        var single = Assert.Single(consolidated);
        var swap = Assert.IsType<AssetDataSwappedAction>(single);
        Assert.Equal(v0, swap.PreviousData);
        Assert.Equal(v2, swap.NewData);

        ExecuteUndo(consolidated);
        Assert.Equal(v0, GetCurrentBytes(archive, id));

        ExecuteRedo(consolidated);
        Assert.Equal(v2, GetCurrentBytes(archive, id));
    }

    [Fact]
    public void RemovedThenAdded_WithArchive_ConsolidatesToSingleSwap()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);

        var (hostV0, v0) = CreateSlideHost("CONSOL_REM_ADD", unknown1: 10f);
        var (hostV1, v1) = CreateSlideHost("CONSOL_REM_ADD", unknown1: 20f);
        uint id = hostV0.AssetID;

        archive.AddNewAssetHost(hostV1.ToAssetRecord(archive.Game, archive.Platform), layer);

        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, hostV0),
            MakeAdd(archive, hostV1)
        ]);

        var single = Assert.Single(consolidated);
        var swap = Assert.IsType<AssetDataSwappedAction>(single);
        Assert.Equal(v0, swap.PreviousData);
        Assert.Equal(v1, swap.NewData);

        ExecuteUndo(consolidated);
        Assert.Equal(v0, GetCurrentBytes(archive, id));

        ExecuteRedo(consolidated);
        Assert.Equal(v1, GetCurrentBytes(archive, id));
    }

    [Fact]
    public void RemovedThenAddedThenModified_WithArchive_ConsolidatesToSingleSwapFromV0ToV2()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);

        var (hostV0, v0) = CreateSlideHost("CONSOL_REM_ADD_MOD", unknown1: 10f);
        var (hostV1, v1) = CreateSlideHost("CONSOL_REM_ADD_MOD", unknown1: 20f);
        var (_, v2) = CreateSlideHost("CONSOL_REM_ADD_MOD", unknown1: 30f);
        uint id = hostV0.AssetID;

        archive.AddNewAssetHost(hostV1.ToAssetRecord(archive.Game, archive.Platform), layer);
        archive.SetAssetData(id, v2, archive.Game, archive.Platform);

        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, hostV0),
            MakeAdd(archive, hostV1),
            MakeSwap(archive, id, v1, v2)
        ]);

        var single = Assert.Single(consolidated);
        var swap = Assert.IsType<AssetDataSwappedAction>(single);
        Assert.Equal(v0, swap.PreviousData);
        Assert.Equal(v2, swap.NewData);

        ExecuteUndo(consolidated);
        Assert.Equal(v0, GetCurrentBytes(archive, id));

        ExecuteRedo(consolidated);
        Assert.Equal(v2, GetCurrentBytes(archive, id));
    }

    [Fact]
    public void RemovedThenAddedThenRemoved_WithArchive_ConsolidatesToSingleRemovalWithV0()
    {
        var archive = new TestArchive();

        var (hostV0, v0) = CreateSlideHost("CONSOL_REM_ADD_REM", unknown1: 10f);
        var (hostV1, _) = CreateSlideHost("CONSOL_REM_ADD_REM", unknown1: 20f);
        uint id = hostV0.AssetID;

        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, hostV0),
            MakeAdd(archive, hostV1),
            MakeRemove(archive, hostV1)
        ]);

        var single = Assert.Single(consolidated);
        var removed = Assert.IsType<AssetAddedAction>(single);
        Assert.True(removed.AssetRemoved);
        Assert.Equal(v0, removed.AssetData);

        ExecuteUndo(consolidated);
        Assert.Equal(v0, GetCurrentBytes(archive, id));

        ExecuteRedo(consolidated);
        Assert.False(archive.ContainsAsset(id));
    }

    [Fact]
    public void AddedThenRemoved_AndAddedThenModifiedThenRemoved_ConsolidateToEmpty()
    {
        var archive = new TestArchive();

        var (hostV1, v1) = CreateSlideHost("CONSOL_ADD_REM", unknown1: 15f);
        var (hostV2, v2) = CreateSlideHost("CONSOL_ADD_REM", unknown1: 25f);
        uint id = hostV1.AssetID;

        var twoStep = MultiAction.ConsolidateActions(archive, [
            MakeAdd(archive, hostV1),
            MakeRemove(archive, hostV1)
        ]);
        Assert.Empty(twoStep);

        var threeStep = MultiAction.ConsolidateActions(archive, [
            MakeAdd(archive, hostV1),
            MakeSwap(archive, id, v1, v2),
            MakeRemove(archive, hostV2)
        ]);
        Assert.Empty(threeStep);
    }

    [Fact]
    public void AddedThenRemovedThenAdded_ConsolidatesToSingleAddWithV2()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);

        var (hostV1, _) = CreateSlideHost("CONSOL_ADD_REM_ADD", unknown1: 15f);
        var (hostV2, v2) = CreateSlideHost("CONSOL_ADD_REM_ADD", unknown1: 25f);
        uint id = hostV1.AssetID;

        archive.AddNewAssetHost(hostV2.ToAssetRecord(archive.Game, archive.Platform), layer);

        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeAdd(archive, hostV1),
            MakeRemove(archive, hostV1),
            MakeAdd(archive, hostV2)
        ]);

        var single = Assert.Single(consolidated);
        var added = Assert.IsType<AssetAddedAction>(single);
        Assert.False(added.AssetRemoved);
        Assert.Equal(v2, added.AssetData);

        ExecuteUndo(consolidated);
        Assert.False(archive.ContainsAsset(id));

        ExecuteRedo(consolidated);
        Assert.Equal(v2, GetCurrentBytes(archive, id));
    }

    [Fact]
    public void AddedThenAdded_ReplacesWithNewerAdd()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);

        var (hostV1, _) = CreateSlideHost("CONSOL_ADD_ADD", unknown1: 10f);
        var (hostV2, v2) = CreateSlideHost("CONSOL_ADD_ADD", unknown1: 20f);
        uint id = hostV1.AssetID;

        archive.AddNewAssetHost(hostV2.ToAssetRecord(archive.Game, archive.Platform), layer);

        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeAdd(archive, hostV1),
            MakeAdd(archive, hostV2)
        ]);

        var single = Assert.Single(consolidated);
        var added = Assert.IsType<AssetAddedAction>(single);
        Assert.False(added.AssetRemoved);
        Assert.Equal(v2, added.AssetData);

        ExecuteUndo(consolidated);
        Assert.False(archive.ContainsAsset(id));

        ExecuteRedo(consolidated);
        Assert.Equal(v2, GetCurrentBytes(archive, id));
    }

    [Fact]
    public void ExistingValidTransitions_RemainIntact()
    {
        var archive = new TestArchive();
        var (hostV0, v0) = CreateSlideHost("CONSOL_EXISTING", unknown1: 10f);
        var (hostV1, v1) = CreateSlideHost("CONSOL_EXISTING", unknown1: 20f);
        var (hostV2, v2) = CreateSlideHost("CONSOL_EXISTING", unknown1: 30f);
        uint id = hostV0.AssetID;

        // Added -> Modified
        var addMod = MultiAction.ConsolidateActions(archive, [
            MakeAdd(archive, hostV1),
            MakeSwap(archive, id, v1, v2)
        ]);
        var addModSingle = Assert.IsType<AssetAddedAction>(Assert.Single(addMod));
        Assert.False(addModSingle.AssetRemoved);
        Assert.Equal(v2, addModSingle.AssetData);
        Assert.Equal(v2.Length, addModSingle.Record.FileSize);

        // Removed -> Modified
        var remMod = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, hostV0),
            MakeSwap(archive, id, v0, v1)
        ]);
        var remModSingle = Assert.IsType<AssetAddedAction>(Assert.Single(remMod));
        Assert.True(remModSingle.AssetRemoved);
        Assert.Equal(v0, remModSingle.AssetData);

        // Modified -> Modified
        var modMod = MultiAction.ConsolidateActions(archive, [
            MakeSwap(archive, id, v0, v1),
            MakeSwap(archive, id, v1, v2)
        ]);
        var modModSingle = Assert.IsType<AssetDataSwappedAction>(Assert.Single(modMod));
        Assert.Equal(v0, modModSingle.PreviousData);
        Assert.Equal(v2, modModSingle.NewData);

        // Modified -> Added
        var modAdd = MultiAction.ConsolidateActions(archive, [
            MakeSwap(archive, id, v0, v1),
            MakeAdd(archive, hostV2)
        ]);
        var modAddSingle = Assert.IsType<AssetDataSwappedAction>(Assert.Single(modAdd));
        Assert.Equal(v0, modAddSingle.PreviousData);
        Assert.Equal(v2, modAddSingle.NewData);

        // Removed -> Removed
        var remRem = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, hostV0),
            MakeRemove(archive, hostV1)
        ]);
        var remRemSingle = Assert.IsType<AssetAddedAction>(Assert.Single(remRem));
        Assert.True(remRemSingle.AssetRemoved);
        Assert.Equal(v0, remRemSingle.AssetData);
    }

    [Fact]
    public void NullArchive_RemovedThenAdded_ConsolidatesWithoutThrowingAndRoundTripsUndoRedo()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);

        var (hostV0, v0) = CreateSlideHost("CONSOL_NULL_REM_ADD", unknown1: 10f);
        var (hostV1, v1) = CreateSlideHost("CONSOL_NULL_REM_ADD", unknown1: 20f);
        uint id = hostV0.AssetID;

        archive.AddNewAssetHost(hostV1.ToAssetRecord(archive.Game, archive.Platform), layer);

        var consolidated = MultiAction.ConsolidateActions(null, [
            MakeRemove(archive, hostV0),
            MakeAdd(archive, hostV1)
        ]);

        Assert.Equal(2, consolidated.Count);
        var removed = Assert.IsType<AssetAddedAction>(consolidated[0]);
        var added = Assert.IsType<AssetAddedAction>(consolidated[1]);
        Assert.True(removed.AssetRemoved);
        Assert.Equal(v0, removed.AssetData);
        Assert.False(added.AssetRemoved);
        Assert.Equal(v1, added.AssetData);

        ExecuteUndo(consolidated);
        Assert.Equal(v0, GetCurrentBytes(archive, id));

        ExecuteRedo(consolidated);
        Assert.Equal(v1, GetCurrentBytes(archive, id));
    }

    [Fact]
    public void NullArchive_RemovedThenAddedThenModified_ConsolidatesWithoutThrowingAndRoundTripsUndoRedo()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);

        var (hostV0, v0) = CreateSlideHost("CONSOL_NULL_REM_ADD_MOD", unknown1: 10f);
        var (hostV1, v1) = CreateSlideHost("CONSOL_NULL_REM_ADD_MOD", unknown1: 20f);
        var (_, v2) = CreateSlideHost("CONSOL_NULL_REM_ADD_MOD", unknown1: 30f);
        uint id = hostV0.AssetID;

        archive.AddNewAssetHost(hostV1.ToAssetRecord(archive.Game, archive.Platform), layer);
        archive.SetAssetData(id, v2, archive.Game, archive.Platform);

        var consolidated = MultiAction.ConsolidateActions(null, [
            MakeRemove(archive, hostV0),
            MakeAdd(archive, hostV1),
            MakeSwap(archive, id, v1, v2)
        ]);

        Assert.Equal(2, consolidated.Count);
        var removed = Assert.IsType<AssetAddedAction>(consolidated[0]);
        var added = Assert.IsType<AssetAddedAction>(consolidated[1]);
        Assert.True(removed.AssetRemoved);
        Assert.Equal(v0, removed.AssetData);
        Assert.False(added.AssetRemoved);
        Assert.Equal(v2, added.AssetData);

        ExecuteUndo(consolidated);
        Assert.Equal(v0, GetCurrentBytes(archive, id));

        ExecuteRedo(consolidated);
        Assert.Equal(v2, GetCurrentBytes(archive, id));
    }

    [Fact]
    public void NullArchive_RemovedThenAddedThenRemoved_ConsolidatesToSingleRemovalAndRoundTripsUndoRedo()
    {
        var archive = new TestArchive();

        var (hostV0, v0) = CreateSlideHost("CONSOL_NULL_REM_ADD_REM", unknown1: 10f);
        var (hostV1, _) = CreateSlideHost("CONSOL_NULL_REM_ADD_REM", unknown1: 20f);
        uint id = hostV0.AssetID;

        var consolidated = MultiAction.ConsolidateActions(null, [
            MakeRemove(archive, hostV0),
            MakeAdd(archive, hostV1),
            MakeRemove(archive, hostV1)
        ]);

        var single = Assert.Single(consolidated);
        var removed = Assert.IsType<AssetAddedAction>(single);
        Assert.True(removed.AssetRemoved);
        Assert.Equal(v0, removed.AssetData);

        ExecuteUndo(consolidated);
        Assert.Equal(v0, GetCurrentBytes(archive, id));

        ExecuteRedo(consolidated);
        Assert.False(archive.ContainsAsset(id));
    }

    [Fact]
    public void NullArchive_UndoBufferTransaction_RemovedAddedModified_SyncsArchiveAndHistoryManager()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);
        var undoBuffer = new UndoBuffer();
        var undoHost = new HeadlessUndoHost(undoBuffer);
        archive.Subscriber.SetupUndoBuffer(owner: null, undoHost);

        using var history = new AssetHistoryManager(archive, undoBuffer);

        var (hostV0, v0) = CreateSlideHost("CONSOL_NULL_TX", unknown1: 10f, isEnabled: true);
        var (hostV1, v1) = CreateSlideHost("CONSOL_NULL_TX", unknown1: 20f, isEnabled: false);
        var (_, v2) = CreateSlideHost("CONSOL_NULL_TX", unknown1: 30f, isEnabled: true);
        uint id = hostV0.AssetID;

        var seeded = archive.AddNewAssetHost(hostV0.ToAssetRecord(archive.Game, archive.Platform), layer);
        history.AddAsset(seeded);

        undoBuffer.BeginTransaction(null);
        archive.RemoveAsset(id);
        archive.AddNewAssetHost(hostV1.ToAssetRecord(archive.Game, archive.Platform), layer);
        archive.SetAssetData(id, v2, archive.Game, archive.Platform);
        undoBuffer.AddActionToTransaction(null, MakeSwap(archive, id, v1, v2));
        undoBuffer.EndTransaction(null);

        Assert.Equal(1, undoBuffer.ActionCount);
        Assert.Equal(v2, GetCurrentBytes(archive, id));

        undoBuffer.Undo();
        Assert.Equal(v0, GetCurrentBytes(archive, id));

        undoBuffer.Redo();
        Assert.Equal(v2, GetCurrentBytes(archive, id));

        // Verify AssetHistoryManager tracks the redone state so a subsequent edit records a change.
        Assert.True(archive.TryGetHost(id, out var redoneHost));
        var redoneSlide = Assert.IsType<SlidePropertyAsset>(redoneHost.EvilHopAsset);
        ((Physical.ISlidePropertyAsset)redoneSlide).Unknown1 = 40f;
        history.FlushChangesToUndoBuffer(null, redoneHost, hard: true);
        Assert.Equal(2, undoBuffer.ActionCount);
    }

    [Fact]
    public void AssetAddedAction_UpdateAssetData_SynchronizesFileSizeWithoutMutatingOriginalRecord()
    {
        var archive = new TestArchive();
        var (host, v0) = CreateSlideHost("CONSOL_FILESIZE", unknown1: 10f);
        var action = MakeAdd(archive, host);
        var originalRecord = action.Record;

        Assert.Equal(v0.Length, originalRecord.FileSize);

        byte[] resized = [1, 2, 3, 4, 5, 6, 7];
        action.UpdateAssetData(resized);

        Assert.NotSame(originalRecord, action.Record);
        Assert.Equal(v0, originalRecord.Data);
        Assert.Equal(v0.Length, originalRecord.FileSize);
        Assert.Equal(resized, action.Record.Data);
        Assert.Equal(resized.Length, action.Record.FileSize);

        action.UpdateAssetData(null);
        Assert.Null(action.Record.Data);
        Assert.Equal(0, action.Record.FileSize);
    }

    [Fact]
    public void NonAssetActions_ArePreservedAlongsideConsolidatedAssetActions()
    {
        var archive = new TestArchive();
        var (hostV0, v0) = CreateSlideHost("CONSOL_NON_ASSET", unknown1: 10f);
        var (hostV1, v1) = CreateSlideHost("CONSOL_NON_ASSET", unknown1: 20f);
        uint id = hostV0.AssetID;

        var before = new DummyAction("before");
        var after = new DummyAction("after");

        var consolidated = MultiAction.ConsolidateActions(archive, [
            before,
            MakeSwap(archive, id, v0, v1),
            MakeRemove(archive, hostV1),
            after
        ]);

        Assert.Equal(3, consolidated.Count);
        Assert.Same(before, consolidated[0]);
        var removed = Assert.IsType<AssetAddedAction>(consolidated[1]);
        Assert.True(removed.AssetRemoved);
        Assert.Equal(v0, removed.AssetData);
        Assert.Same(after, consolidated[2]);
    }

    private static (AssetHost Host, byte[] Bytes) CreateSlideHostWithMetadata(
        uint assetID,
        string name,
        float unknown1,
        AssetFlags flags = AssetFlags.SourceVirtual,
        string assetFileName = "",
        int checksum = 0,
        string customAssetTypeCode = null,
        int alignment = 0,
        GameVersion game = GameVersion.Incredibles,
        Platform platform = Platform.GameCube)
    {
        var slide = (SlidePropertyAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, game, platform);
        slide.Name = name;
        slide.Id = new AssetId(assetID);
        slide.IsEnabled = true;
        ((Physical.ISlidePropertyAsset)slide).Unknown1 = unknown1;

        var profile = Serializer.Create(game, platform).Profile;
        byte[] bytes = AssetCodec.Write(slide, profile);

        var record = new AssetRecord
        {
            AssetID = assetID,
            AssetKind = new AssetKind(AssetType.SlideProperty),
            Flags = flags,
            AssetName = name,
            AssetFileName = assetFileName,
            Checksum = checksum,
            CustomAssetTypeCode = customAssetTypeCode,
            Data = bytes,
            Game = game,
            Platform = platform,
            Alignment = alignment,
            FileSize = bytes.Length
        };

        var host = Archive.CreateAssetHostForStorage(record, game, platform, testBuild: false, out _, profile);
        return (host, bytes);
    }

    private static (AssetHost Host, byte[] Bytes) CreateGenericHostWithMetadata(
        uint assetID,
        string name,
        byte[] bytes,
        AssetKind assetKind,
        AssetFlags flags = AssetFlags.SourceVirtual,
        string assetFileName = "",
        int checksum = 0,
        string customAssetTypeCode = null,
        int alignment = 0,
        GameVersion game = GameVersion.Incredibles,
        Platform platform = Platform.GameCube)
    {
        var profile = Serializer.Create(game, platform).Profile;
        var record = new AssetRecord
        {
            AssetID = assetID,
            AssetKind = assetKind,
            Flags = flags,
            AssetName = name,
            AssetFileName = assetFileName,
            Checksum = checksum,
            CustomAssetTypeCode = customAssetTypeCode,
            Data = bytes,
            Game = game,
            Platform = platform,
            Alignment = alignment,
            FileSize = bytes.Length
        };

        var host = Archive.CreateAssetHostForStorage(record, game, platform, testBuild: false, out _, profile);
        return (host, bytes);
    }

    private static AssetRecord GetCurrentRecord(TestArchive archive, uint assetID)
    {
        Assert.True(archive.TryGetHost(assetID, out var host));
        return host.ToAssetRecord(archive.Game, archive.Platform);
    }

    [Theory]
    [InlineData("AssetName")]
    [InlineData("Flags")]
    [InlineData("Alignment")]
    [InlineData("AssetFileName")]
    [InlineData("Checksum")]
    [InlineData("CustomAssetTypeCode")]
    public void RemovedThenAdded_WithDifferingMetadata_RetainsPairAndRestoresMetadataOnUndoRedo(string differingField)
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);
        uint id = AssetRecord.BKDRHash($"CONSOL_META_{differingField}");

        var (origHost, origBytes) = CreateSlideHostWithMetadata(
            id,
            "ORIG_NAME",
            unknown1: 10f,
            flags: AssetFlags.SourceVirtual,
            assetFileName: "orig.dat",
            checksum: 111,
            customAssetTypeCode: differingField == "CustomAssetTypeCode" ? "AAA1" : null,
            alignment: 16);

        var (replHost, replBytes) = differingField switch
        {
            "AssetName" => CreateSlideHostWithMetadata(id, "REPL_NAME", unknown1: 20f, flags: AssetFlags.SourceVirtual, assetFileName: "orig.dat", checksum: 111, alignment: 16),
            "Flags" => CreateSlideHostWithMetadata(id, "ORIG_NAME", unknown1: 20f, flags: AssetFlags.SourceFile, assetFileName: "orig.dat", checksum: 111, alignment: 16),
            "Alignment" => CreateSlideHostWithMetadata(id, "ORIG_NAME", unknown1: 20f, flags: AssetFlags.SourceVirtual, assetFileName: "orig.dat", checksum: 111, alignment: 64),
            "AssetFileName" => CreateSlideHostWithMetadata(id, "ORIG_NAME", unknown1: 20f, flags: AssetFlags.SourceVirtual, assetFileName: "repl.dat", checksum: 111, alignment: 16),
            "Checksum" => CreateSlideHostWithMetadata(id, "ORIG_NAME", unknown1: 20f, flags: AssetFlags.SourceVirtual, assetFileName: "orig.dat", checksum: 222, alignment: 16),
            "CustomAssetTypeCode" => CreateSlideHostWithMetadata(id, "ORIG_NAME", unknown1: 20f, flags: AssetFlags.SourceVirtual, assetFileName: "orig.dat", checksum: 111, customAssetTypeCode: "BBB2", alignment: 16),
            _ => throw new ArgumentOutOfRangeException(nameof(differingField))
        };

        var origRecord = origHost.ToAssetRecord(archive.Game, archive.Platform);
        var replRecord = replHost.ToAssetRecord(archive.Game, archive.Platform);

        archive.AddNewAssetHost(replRecord, layer);

        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, origHost),
            MakeAdd(archive, replHost)
        ]);

        Assert.Equal(2, consolidated.Count);
        var removed = Assert.IsType<AssetAddedAction>(consolidated[0]);
        var added = Assert.IsType<AssetAddedAction>(consolidated[1]);
        Assert.True(removed.AssetRemoved);
        Assert.False(added.AssetRemoved);

        ExecuteUndo(consolidated);
        var restored = GetCurrentRecord(archive, id);
        Assert.Equal(origBytes, restored.Data);
        Assert.Equal(origRecord.AssetName, restored.AssetName);
        Assert.Equal(origRecord.Flags, restored.Flags);
        Assert.Equal(origRecord.Alignment, restored.Alignment);
        Assert.Equal(origRecord.AssetFileName, restored.AssetFileName);
        Assert.Equal(origRecord.Checksum, restored.Checksum);
        Assert.Equal(origRecord.CustomAssetTypeCode, restored.CustomAssetTypeCode);

        ExecuteRedo(consolidated);
        var redone = GetCurrentRecord(archive, id);
        Assert.Equal(replBytes, redone.Data);
        Assert.Equal(replRecord.AssetName, redone.AssetName);
        Assert.Equal(replRecord.Flags, redone.Flags);
        Assert.Equal(replRecord.Alignment, redone.Alignment);
        Assert.Equal(replRecord.AssetFileName, redone.AssetFileName);
        Assert.Equal(replRecord.Checksum, redone.Checksum);
        Assert.Equal(replRecord.CustomAssetTypeCode, redone.CustomAssetTypeCode);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.Incredibles, Platform.PlayStation2)]
    public void RemovedThenAdded_WithDifferingGameOrPlatform_RetainsPair(GameVersion otherGame, Platform otherPlatform)
    {
        var archive = new TestArchive(GameVersion.Incredibles, Platform.GameCube);
        var otherArchive = new TestArchive(otherGame, otherPlatform);
        uint id = AssetRecord.BKDRHash("CONSOL_META_GAME_PLAT");

        var (origHost, origBytes) = CreateGenericHostWithMetadata(id, "SAME_NAME", [1, 2, 3, 4], new AssetKind(AssetType.RawImage), customAssetTypeCode: "RAW1", game: GameVersion.Incredibles, platform: Platform.GameCube);
        var (replHost, replBytes) = CreateGenericHostWithMetadata(id, "SAME_NAME", [5, 6, 7, 8], new AssetKind(AssetType.RawImage), customAssetTypeCode: "RAW1", game: otherGame, platform: otherPlatform);

        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, origHost),
            MakeAdd(otherArchive, replHost)
        ]);

        Assert.Equal(2, consolidated.Count);
        var removed = Assert.IsType<AssetAddedAction>(consolidated[0]);
        var added = Assert.IsType<AssetAddedAction>(consolidated[1]);
        Assert.True(removed.AssetRemoved);
        Assert.Equal(origBytes, removed.AssetData);
        Assert.False(added.AssetRemoved);
        Assert.Equal(replBytes, added.AssetData);
    }

    [Fact]
    public void RemovedThenAdded_WithDifferingAssetKind_RetainsPairAndRestoresAssetKindOnUndoRedo()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);
        uint id = AssetRecord.BKDRHash("CONSOL_DIFF_KIND");

        var (origHost, origBytes) = CreateSlideHostWithMetadata(id, "CONSOL_DIFF_KIND", unknown1: 10f);
        var (replHost, replBytes) = CreateGenericHostWithMetadata(
            id,
            "CONSOL_DIFF_KIND",
            [0x11, 0x22, 0x33, 0x44],
            new AssetKind(AssetType.RawImage));

        archive.AddNewAssetHost(replHost.ToAssetRecord(archive.Game, archive.Platform), layer);

        var between = new DummyAction("layer-action");
        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, origHost),
            between,
            MakeAdd(archive, replHost)
        ]);

        Assert.Equal(3, consolidated.Count);
        Assert.True(Assert.IsType<AssetAddedAction>(consolidated[0]).AssetRemoved);
        Assert.Same(between, consolidated[1]);
        Assert.False(Assert.IsType<AssetAddedAction>(consolidated[2]).AssetRemoved);

        ExecuteUndo(consolidated);
        var restored = GetCurrentRecord(archive, id);
        Assert.Equal(new AssetKind(AssetType.SlideProperty), restored.AssetKind);
        Assert.Equal(origBytes, restored.Data);

        ExecuteRedo(consolidated);
        var redone = GetCurrentRecord(archive, id);
        Assert.Equal(new AssetKind(AssetType.RawImage), redone.AssetKind);
        Assert.Equal(replBytes, redone.Data);
    }

    [Fact]
    public void RemovedThenAdded_WithAllMetadataMatching_CollapsesToAssetDataSwappedAction()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);
        uint id = AssetRecord.BKDRHash("CONSOL_MATCH_ALL_META");

        var (origHost, origBytes) = CreateSlideHostWithMetadata(
            id, "CONSOL_MATCH_ALL_META", unknown1: 10f,
            flags: AssetFlags.SourceFile, assetFileName: "same.dat", checksum: 42, alignment: 32);
        var (replHost, replBytes) = CreateSlideHostWithMetadata(
            id, "CONSOL_MATCH_ALL_META", unknown1: 20f,
            flags: AssetFlags.SourceFile, assetFileName: "same.dat", checksum: 42, alignment: 32);

        archive.AddNewAssetHost(replHost.ToAssetRecord(archive.Game, archive.Platform), layer);

        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, origHost),
            MakeAdd(archive, replHost)
        ]);

        var swap = Assert.IsType<AssetDataSwappedAction>(Assert.Single(consolidated));
        Assert.Equal(origBytes, swap.PreviousData);
        Assert.Equal(replBytes, swap.NewData);

        ExecuteUndo(consolidated);
        Assert.Equal(origBytes, GetCurrentBytes(archive, id));

        ExecuteRedo(consolidated);
        Assert.Equal(replBytes, GetCurrentBytes(archive, id));
    }

    [Fact]
    public void UnconsolidatedOverwrite_RemovedAddedModified_UpdatesActiveAddedAndKeepsOriginalRemoved()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);
        uint id = AssetRecord.BKDRHash("CONSOL_PAIRED_REM_ADD_MOD");

        var (origHost, v0) = CreateSlideHostWithMetadata(id, "ORIG_NAME", unknown1: 10f, alignment: 16);
        var (replHost, v1) = CreateSlideHostWithMetadata(id, "REPL_NAME", unknown1: 20f, alignment: 64);
        var (_, v2) = CreateSlideHostWithMetadata(id, "REPL_NAME", unknown1: 30f, alignment: 64);

        archive.AddNewAssetHost(replHost.ToAssetRecord(archive.Game, archive.Platform), layer);
        archive.SetAssetData(id, v2, archive.Game, archive.Platform);

        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, origHost),
            MakeAdd(archive, replHost),
            MakeSwap(archive, id, v1, v2)
        ]);

        Assert.Equal(2, consolidated.Count);
        var removed = Assert.IsType<AssetAddedAction>(consolidated[0]);
        var added = Assert.IsType<AssetAddedAction>(consolidated[1]);
        Assert.True(removed.AssetRemoved);
        Assert.Equal(v0, removed.AssetData);
        Assert.Equal("ORIG_NAME", removed.Record.AssetName);
        Assert.Equal(16, removed.Record.Alignment);
        Assert.False(added.AssetRemoved);
        Assert.Equal(v2, added.AssetData);
        Assert.Equal("REPL_NAME", added.Record.AssetName);
        Assert.Equal(64, added.Record.Alignment);

        ExecuteUndo(consolidated);
        var restored = GetCurrentRecord(archive, id);
        Assert.Equal(v0, restored.Data);
        Assert.Equal("ORIG_NAME", restored.AssetName);
        Assert.Equal(16, restored.Alignment);

        ExecuteRedo(consolidated);
        var redone = GetCurrentRecord(archive, id);
        Assert.Equal(v2, redone.Data);
        Assert.Equal("REPL_NAME", redone.AssetName);
        Assert.Equal(64, redone.Alignment);
    }

    [Fact]
    public void UnconsolidatedOverwrite_RemovedAddedRemoved_AndSubsequentAdded_RevertsToOriginalRemoved()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);
        uint id = AssetRecord.BKDRHash("CONSOL_PAIRED_REM_ADD_REM_ADD");

        var (origHost, v0) = CreateSlideHostWithMetadata(id, "ORIG_NAME", unknown1: 10f, alignment: 16);
        var (replHostDiff, _) = CreateSlideHostWithMetadata(id, "REPL_DIFF", unknown1: 20f, alignment: 64);
        var (replHostMatch, v2) = CreateSlideHostWithMetadata(id, "ORIG_NAME", unknown1: 30f, alignment: 16);
        var (replHostDiff2, v3) = CreateSlideHostWithMetadata(id, "REPL_DIFF_2", unknown1: 40f, alignment: 128);

        // 3-step: Removed -> Added(diff) -> Removed -> single original removal
        var threeStep = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, origHost),
            MakeAdd(archive, replHostDiff),
            MakeRemove(archive, replHostDiff)
        ]);
        var singleRemoved = Assert.IsType<AssetAddedAction>(Assert.Single(threeStep));
        Assert.True(singleRemoved.AssetRemoved);
        Assert.Equal(v0, singleRemoved.AssetData);
        Assert.Equal("ORIG_NAME", singleRemoved.Record.AssetName);
        Assert.Equal(16, singleRemoved.Record.Alignment);

        // 4-step: Removed -> Added(diff) -> Removed -> Added(matching orig metadata) -> collapses to AssetDataSwappedAction
        archive.AddNewAssetHost(replHostMatch.ToAssetRecord(archive.Game, archive.Platform), layer);
        var fourStepMatch = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, origHost),
            MakeAdd(archive, replHostDiff),
            MakeRemove(archive, replHostDiff),
            MakeAdd(archive, replHostMatch)
        ]);
        var swap = Assert.IsType<AssetDataSwappedAction>(Assert.Single(fourStepMatch));
        Assert.Equal(v0, swap.PreviousData);
        Assert.Equal(v2, swap.NewData);
        ExecuteUndo(fourStepMatch);
        Assert.Equal(v0, GetCurrentBytes(archive, id));
        ExecuteRedo(fourStepMatch);
        Assert.Equal(v2, GetCurrentBytes(archive, id));

        // 4-step: Removed -> Added(diff) -> Removed -> Added(diff2) -> retains [origRemoved, diff2Added]
        archive.RemoveAsset(id);
        archive.AddNewAssetHost(replHostDiff2.ToAssetRecord(archive.Game, archive.Platform), layer);
        var fourStepDiff = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, origHost),
            MakeAdd(archive, replHostDiff),
            MakeRemove(archive, replHostDiff),
            MakeAdd(archive, replHostDiff2)
        ]);
        Assert.Equal(2, fourStepDiff.Count);
        var removed4 = Assert.IsType<AssetAddedAction>(fourStepDiff[0]);
        var added4 = Assert.IsType<AssetAddedAction>(fourStepDiff[1]);
        Assert.True(removed4.AssetRemoved);
        Assert.Equal(v0, removed4.AssetData);
        Assert.Equal("ORIG_NAME", removed4.Record.AssetName);
        Assert.False(added4.AssetRemoved);
        Assert.Equal(v3, added4.AssetData);
        Assert.Equal("REPL_DIFF_2", added4.Record.AssetName);

        ExecuteUndo(fourStepDiff);
        var restored = GetCurrentRecord(archive, id);
        Assert.Equal(v0, restored.Data);
        Assert.Equal("ORIG_NAME", restored.AssetName);
        Assert.Equal(16, restored.Alignment);

        ExecuteRedo(fourStepDiff);
        var redone = GetCurrentRecord(archive, id);
        Assert.Equal(v3, redone.Data);
        Assert.Equal("REPL_DIFF_2", redone.AssetName);
        Assert.Equal(128, redone.Alignment);
    }

    [Fact]
    public void NullArchive_RemovedAddedRemovedAdded_RevertsToOriginalRemovedAndTracksPair()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);

        var (hostV0, v0) = CreateSlideHost("CONSOL_NULL_4STEP", unknown1: 10f);
        var (hostV1, _) = CreateSlideHost("CONSOL_NULL_4STEP", unknown1: 20f);
        var (hostV2, v2) = CreateSlideHost("CONSOL_NULL_4STEP", unknown1: 30f);
        uint id = hostV0.AssetID;

        archive.AddNewAssetHost(hostV2.ToAssetRecord(archive.Game, archive.Platform), layer);

        // 4-step with null archive: Removed(v0) -> Added(v1) -> Removed(v1) -> Added(v2)
        var fourStep = MultiAction.ConsolidateActions(null, [
            MakeRemove(archive, hostV0),
            MakeAdd(archive, hostV1),
            MakeRemove(archive, hostV1),
            MakeAdd(archive, hostV2)
        ]);

        Assert.Equal(2, fourStep.Count);
        var removed = Assert.IsType<AssetAddedAction>(fourStep[0]);
        var added = Assert.IsType<AssetAddedAction>(fourStep[1]);
        Assert.True(removed.AssetRemoved);
        Assert.Equal(v0, removed.AssetData);
        Assert.False(added.AssetRemoved);
        Assert.Equal(v2, added.AssetData);

        ExecuteUndo(fourStep);
        Assert.Equal(v0, GetCurrentBytes(archive, id));
        ExecuteRedo(fourStep);
        Assert.Equal(v2, GetCurrentBytes(archive, id));

        // 5-step with null archive: ... -> Removed(v2) still reverts to single original removal(v0)
        var fiveStep = MultiAction.ConsolidateActions(null, [
            MakeRemove(archive, hostV0),
            MakeAdd(archive, hostV1),
            MakeRemove(archive, hostV1),
            MakeAdd(archive, hostV2),
            MakeRemove(archive, hostV2)
        ]);
        var single = Assert.IsType<AssetAddedAction>(Assert.Single(fiveStep));
        Assert.True(single.AssetRemoved);
        Assert.Equal(v0, single.AssetData);
    }

    [Fact]
    public void UnconsolidatedOverwrite_RemovedAddedAdded_ReplacesActiveAddedOrCollapsesWhenMetadataMatches()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);
        uint id = AssetRecord.BKDRHash("CONSOL_PAIRED_REM_ADD_ADD");

        var (origHost, v0) = CreateSlideHostWithMetadata(id, "ORIG_NAME", unknown1: 10f, alignment: 16);
        var (replDiff1, _) = CreateSlideHostWithMetadata(id, "DIFF_1", unknown1: 20f, alignment: 32);
        var (replDiff2, v2) = CreateSlideHostWithMetadata(id, "DIFF_2", unknown1: 30f, alignment: 64);
        var (replMatch, v3) = CreateSlideHostWithMetadata(id, "ORIG_NAME", unknown1: 40f, alignment: 16);

        // Differing metadata -> differing metadata: replaces active added slot
        var stillDiff = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, origHost),
            MakeAdd(archive, replDiff1),
            MakeAdd(archive, replDiff2)
        ]);
        Assert.Equal(2, stillDiff.Count);
        var removed = Assert.IsType<AssetAddedAction>(stillDiff[0]);
        var added = Assert.IsType<AssetAddedAction>(stillDiff[1]);
        Assert.True(removed.AssetRemoved);
        Assert.Equal(v0, removed.AssetData);
        Assert.Equal("ORIG_NAME", removed.Record.AssetName);
        Assert.False(added.AssetRemoved);
        Assert.Equal(v2, added.AssetData);
        Assert.Equal("DIFF_2", added.Record.AssetName);

        // Differing metadata -> matching original metadata with archive != null: collapses to AssetDataSwappedAction
        archive.AddNewAssetHost(replMatch.ToAssetRecord(archive.Game, archive.Platform), layer);
        var collapsed = MultiAction.ConsolidateActions(archive, [
            MakeRemove(archive, origHost),
            MakeAdd(archive, replDiff1),
            MakeAdd(archive, replMatch)
        ]);
        var swap = Assert.IsType<AssetDataSwappedAction>(Assert.Single(collapsed));
        Assert.Equal(v0, swap.PreviousData);
        Assert.Equal(v3, swap.NewData);

        ExecuteUndo(collapsed);
        Assert.Equal(v0, GetCurrentBytes(archive, id));
        ExecuteRedo(collapsed);
        Assert.Equal(v3, GetCurrentBytes(archive, id));
    }

    [Fact]
    public void ModifiedThenRemovedThenAdded_WithDifferingMetadata_PreservesPreTransactionBytesAndMetadata()
    {
        var archive = new TestArchive();
        int layer = archive.AddLayer(LayerType.Default);
        uint id = AssetRecord.BKDRHash("CONSOL_MOD_REM_ADD_DIFF");

        var (hostV0, v0) = CreateSlideHostWithMetadata(id, "ORIG_NAME", unknown1: 10f, flags: AssetFlags.SourceVirtual, alignment: 16);
        var (hostV1, v1) = CreateSlideHostWithMetadata(id, "ORIG_NAME", unknown1: 20f, flags: AssetFlags.SourceVirtual, alignment: 16);
        var (hostV2, v2) = CreateSlideHostWithMetadata(id, "REPL_NAME", unknown1: 30f, flags: AssetFlags.SourceFile, alignment: 64);

        archive.AddNewAssetHost(hostV0.ToAssetRecord(archive.Game, archive.Platform), layer);
        archive.SetAssetData(id, v1, archive.Game, archive.Platform);
        archive.RemoveAsset(id);
        archive.AddNewAssetHost(hostV2.ToAssetRecord(archive.Game, archive.Platform), layer);

        var consolidated = MultiAction.ConsolidateActions(archive, [
            MakeSwap(archive, id, v0, v1),
            MakeRemove(archive, hostV1),
            MakeAdd(archive, hostV2)
        ]);

        Assert.Equal(2, consolidated.Count);
        var removed = Assert.IsType<AssetAddedAction>(consolidated[0]);
        var added = Assert.IsType<AssetAddedAction>(consolidated[1]);
        Assert.True(removed.AssetRemoved);
        Assert.Equal(v0, removed.AssetData);
        Assert.Equal(v0.Length, removed.Record.FileSize);
        Assert.Equal("ORIG_NAME", removed.Record.AssetName);
        Assert.Equal(AssetFlags.SourceVirtual, removed.Record.Flags);
        Assert.Equal(16, removed.Record.Alignment);

        Assert.False(added.AssetRemoved);
        Assert.Equal(v2, added.AssetData);
        Assert.Equal("REPL_NAME", added.Record.AssetName);
        Assert.Equal(AssetFlags.SourceFile, added.Record.Flags);
        Assert.Equal(64, added.Record.Alignment);

        ExecuteUndo(consolidated);
        var restored = GetCurrentRecord(archive, id);
        Assert.Equal(v0, restored.Data);
        Assert.Equal("ORIG_NAME", restored.AssetName);
        Assert.Equal(AssetFlags.SourceVirtual, restored.Flags);
        Assert.Equal(16, restored.Alignment);

        ExecuteRedo(consolidated);
        var redone = GetCurrentRecord(archive, id);
        Assert.Equal(v2, redone.Data);
        Assert.Equal("REPL_NAME", redone.AssetName);
        Assert.Equal(AssetFlags.SourceFile, redone.Flags);
        Assert.Equal(64, redone.Alignment);
    }
}
