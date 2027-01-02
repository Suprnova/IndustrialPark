using EvilHop.Assets;
using EvilHop.Blocks;
using EvilHop.Primitives;
using EvilHop.Serialization;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;
using Archive = IndustrialPark.Archives.Archive;

namespace IndustrialParkTest.Archives;

public sealed class ArchiveLayerOrderTests : IDisposable
{
    private static readonly uint[] OpenedOrder = [0x300, 0x100, 0x400, 0x200];

    private readonly string directory = Directory.CreateTempSubdirectory("IndustrialParkLayerOrder").FullName;

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private static AssetRecord MakeRecord(uint id, AssetType type, GameVersion game, Platform platform, byte[] data = null) => new()
    {
        AssetID = id,
        AssetName = $"{type}_{id:X}",
        AssetFileName = "",
        AssetKind = new AssetKind(type),
        Flags = AssetFlags.SourceVirtual,
        Data = data ?? new byte[32],
        Game = game,
        Platform = platform
    };

    private static AssetRecord MakeCounter(uint id)
    {
        var counter = new CounterAsset { Id = new AssetId(id), Name = $"Counter_{id:X}" };
        byte[] data = AssetCodec.Write(counter, Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile);
        return MakeRecord(id, AssetType.Counter, GameVersion.BFBB, Platform.GameCube, data);
    }

    private static AssetRecord MakeTimer(uint id)
    {
        var timer = new TimerAsset { Id = new AssetId(id), Name = $"Timer_{id:X}" };
        byte[] data = AssetCodec.Write(timer, Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile);
        return MakeRecord(id, AssetType.Timer, GameVersion.BFBB, Platform.GameCube, data);
    }

    private string WriteFile(GameVersion game, Platform platform, LayerType layerType, params AssetRecord[] records)
    {
        var layer = new ArchiveLayerEntry
        {
            Type = layerType,
            AssetIds = [.. records.Select(record => record.AssetID)],
            KeepsOpenedOrder = true
        };
        var container = new ArchiveContainer(game, platform, new ArchivePackageMetadata(), [.. records], [layer]);
        string path = Path.Combine(directory, "level.HIP");
        ArchiveContainerAdapter.Default.Save(container, path, includeHipb: false);
        return path;
    }

    private static Archive Open(string path, GameVersion game, Platform platform) =>
        Archive.Open(path, new() { KnownGame = game, KnownPlatform = platform }).Archive;

    private static List<uint> SaveAndReadLayer(Archive archive, string path, bool useSnapshot)
    {
        archive.LegacySave = true;
        if (useSnapshot)
            Archive.WriteSaveSnapshot(archive.CaptureSaveSnapshot(path));
        else
            archive.Save(path);
        return ArchiveContainerAdapter.Default.Load(path, archive.Game).Layers.Single().AssetIds;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_WhenNothingWasAddedToALayer_KeepsItsOrder(bool useSnapshot)
    {
        string path = WriteFile(GameVersion.BFBB, Platform.GameCube, LayerType.Default,
            MakeCounter(0x300), MakeTimer(0x100), MakeCounter(0x400), MakeTimer(0x200));
        using var archive = Open(path, GameVersion.BFBB, Platform.GameCube);

        var saved = SaveAndReadLayer(archive, path, useSnapshot);

        Assert.Equal(OpenedOrder, saved);
    }

    [Fact]
    public void Save_WhenAnAssetWasRemovedFromALayer_KeepsTheOrderOfTheRest()
    {
        string path = WriteFile(GameVersion.BFBB, Platform.GameCube, LayerType.Default,
            MakeCounter(0x300), MakeTimer(0x100), MakeCounter(0x400), MakeTimer(0x200));
        using var archive = Open(path, GameVersion.BFBB, Platform.GameCube);
        archive.RemoveAsset(0x100);

        var saved = SaveAndReadLayer(archive, path, useSnapshot: true);

        Assert.Equal([0x300, 0x400, 0x200], saved);
    }

    [Fact]
    public void Save_WhenAnAssetWasAddedToALayer_SortsItByAssetType()
    {
        string path = WriteFile(GameVersion.BFBB, Platform.GameCube, LayerType.Default,
            MakeCounter(0x300), MakeTimer(0x100), MakeCounter(0x400), MakeTimer(0x200));
        using var archive = Open(path, GameVersion.BFBB, Platform.GameCube);
        archive.AddNewAssetHost(MakeTimer(0x050), 0);

        var saved = SaveAndReadLayer(archive, path, useSnapshot: true);

        Assert.Equal([0x100, 0x200, 0x050, 0x300, 0x400], saved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_WhenAnEmptyAssetIsListedAtZero_KeepsItThere(bool useSnapshot)
    {
        string path = WriteFile(GameVersion.BFBB, Platform.GameCube, LayerType.SRAM,
            MakeRecord(0x100, AssetType.Sound, GameVersion.BFBB, Platform.GameCube),
            MakeRecord(0x200, AssetType.Sound, GameVersion.BFBB, Platform.GameCube, []));
        var shipped = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB).EvilHopArchive;
        shipped.Roots.OfType<Dictionary>().Single().AssetTable.Headers.Single(header => header.Size == 0).Offset = 0;
        using (var stream = File.Create(path))
            shipped.Save(stream);
        using var archive = Open(path, GameVersion.BFBB, Platform.GameCube);

        SaveAndReadLayer(archive, path, useSnapshot);

        var saved = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB).Assets;
        Assert.Equal(0, saved.Single(record => record.AssetID == 0x200).FileOffset);
        Assert.NotEqual(0, saved.Single(record => record.AssetID == 0x100).FileOffset);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_WhenAnEmptyAssetHasNonZeroOffset_KeepsItThere(bool useSnapshot)
    {
        const uint customOffset = 0x1234u;
        string path = WriteFile(GameVersion.BFBB, Platform.GameCube, LayerType.SRAM,
            MakeRecord(0x100, AssetType.Sound, GameVersion.BFBB, Platform.GameCube),
            MakeRecord(0x200, AssetType.Sound, GameVersion.BFBB, Platform.GameCube, []));
        var shipped = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB).EvilHopArchive;
        shipped.Roots.OfType<Dictionary>().Single().AssetTable.Headers.Single(header => header.Size == 0).Offset = customOffset;
        using (var stream = File.Create(path))
            shipped.Save(stream);
        using var archive = Open(path, GameVersion.BFBB, Platform.GameCube);

        SaveAndReadLayer(archive, path, useSnapshot);

        var saved = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB).Assets;
        Assert.Equal((int)customOffset, saved.Single(record => record.AssetID == 0x200).FileOffset);
        Assert.NotEqual(0, saved.Single(record => record.AssetID == 0x100).FileOffset);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_WithAutoLayers_PreservesZeroAndNonZeroEmptyAssetOffsets(bool useSnapshot)
    {
        const uint nonZeroOffset = 0x2468u;
        string path = WriteFile(GameVersion.BFBB, Platform.GameCube, LayerType.SRAM,
            MakeRecord(0x100, AssetType.Sound, GameVersion.BFBB, Platform.GameCube),
            MakeRecord(0x200, AssetType.Sound, GameVersion.BFBB, Platform.GameCube, []),
            MakeRecord(0x300, AssetType.Sound, GameVersion.BFBB, Platform.GameCube, []));
        var shipped = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB).EvilHopArchive;
        var headers = shipped.Roots.OfType<Dictionary>().Single().AssetTable.Headers;
        headers.Single(header => header.Id == 0x200).Offset = 0;
        headers.Single(header => header.Id == 0x300).Offset = nonZeroOffset;
        using (var stream = File.Create(path))
            shipped.Save(stream);
        using var archive = Open(path, GameVersion.BFBB, Platform.GameCube);
        archive.Transformer.SetAutoLayers(true);
        Assert.True(archive.AutoLayers);

        if (useSnapshot)
            Archive.WriteSaveSnapshot(archive.CaptureSaveSnapshot(path));
        else
            archive.Save(path);

        var saved = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB).Assets;
        Assert.Equal(0, saved.Single(record => record.AssetID == 0x200).FileOffset);
        Assert.Equal((int)nonZeroOffset, saved.Single(record => record.AssetID == 0x300).FileOffset);
        Assert.NotEqual(0, saved.Single(record => record.AssetID == 0x100).FileOffset);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_OfAPs2SoundLayer_KeepsItsOrder(bool useSnapshot)
    {
        string path = WriteFile(GameVersion.BFBB, Platform.PlayStation2, LayerType.SRAM,
            [.. OpenedOrder.Select(id => MakeRecord(id, AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2))]);
        using var archive = Open(path, GameVersion.BFBB, Platform.PlayStation2);

        var saved = SaveAndReadLayer(archive, path, useSnapshot);

        Assert.Equal(OpenedOrder, saved);
    }

    private string WriteMultiLayerFile(GameVersion game, Platform platform, params (LayerType Type, AssetRecord[] Records)[] layers)
    {
        var allRecords = layers.SelectMany(l => l.Records).ToList();
        var layerEntries = layers.Select(l => new ArchiveLayerEntry
        {
            Type = l.Type,
            AssetIds = [.. l.Records.Select(r => r.AssetID)],
            KeepsOpenedOrder = true
        }).ToList();
        var container = new ArchiveContainer(game, platform, new ArchivePackageMetadata(), allRecords, layerEntries);
        string path = Path.Combine(directory, $"multi_{Guid.NewGuid():N}.HIP");
        ArchiveContainerAdapter.Default.Save(container, path, includeHipb: false);
        return path;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_AfterHeaderEditSameId_KeepsOpenedOrder(bool useSnapshot)
    {
        string path = WriteFile(GameVersion.BFBB, Platform.GameCube, LayerType.Default,
            MakeCounter(0x300), MakeTimer(0x100), MakeCounter(0x400), MakeTimer(0x200));
        using var archive = Open(path, GameVersion.BFBB, Platform.GameCube);

        var edited = MakeTimer(0x100) with { AssetName = "Timer_100_Edited", Flags = AssetFlags.SourceFile };
        ArchiveAssetMutationCoordinator.ApplyHeaderEditRecord(archive, 0x100, 0, edited);

        var saved = SaveAndReadLayer(archive, path, useSnapshot);

        Assert.Equal(OpenedOrder, saved);
        Assert.Equal("Timer_100_Edited", archive.GetHost(0x100).AssetName);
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
    public void Save_AfterHeaderEditRenameAndUndoRedo_KeepsOpenedOrder()
    {
        string path = WriteFile(GameVersion.BFBB, Platform.GameCube, LayerType.Default,
            MakeCounter(0x300), MakeTimer(0x100), MakeCounter(0x400), MakeTimer(0x200));
        using var archive = Open(path, GameVersion.BFBB, Platform.GameCube);

        var undoBuffer = new UndoBuffer();
        var undoHost = new HeadlessUndoHost(undoBuffer);
        archive.Subscriber.SetupUndoBuffer(owner: null, undoHost);

        var renamed = MakeTimer(0x500) with { AssetName = "Timer_Renamed" };
        undoBuffer.BeginTransaction(null);
        ArchiveAssetMutationCoordinator.ApplyHeaderEditRecord(archive, 0x100, 0, renamed);
        undoBuffer.EndTransaction(null);

        Assert.Equal([0x300u, 0x500u, 0x400u, 0x200u], SaveAndReadLayer(archive, path, useSnapshot: true));

        undoBuffer.Undo();
        Assert.Equal(OpenedOrder, SaveAndReadLayer(archive, path, useSnapshot: true));
        Assert.True(archive.ContainsAsset(0x100));
        Assert.False(archive.ContainsAsset(0x500));

        undoBuffer.Redo();
        Assert.Equal([0x300u, 0x500u, 0x400u, 0x200u], SaveAndReadLayer(archive, path, useSnapshot: true));
        Assert.False(archive.ContainsAsset(0x100));
        Assert.True(archive.ContainsAsset(0x500));
    }

    [Fact]
    public void Save_AfterHeaderEditRenameCollidingWithExistingAsset_RemovesCollisionAndKeepsOpenedOrder()
    {
        string path = WriteFile(GameVersion.BFBB, Platform.GameCube, LayerType.Default,
            MakeCounter(0x300), MakeTimer(0x100), MakeCounter(0x400), MakeTimer(0x200));
        using var archive = Open(path, GameVersion.BFBB, Platform.GameCube);

        var collidingRename = MakeTimer(0x400) with { AssetName = "Timer_Replaced_400" };
        ArchiveAssetMutationCoordinator.ApplyHeaderEditRecord(archive, 0x100, 0, collidingRename);

        Assert.Equal([0x300u, 0x400u, 0x200u], archive.GetLayerAssetIDs(0));
        Assert.False(archive.ContainsAsset(0x100));
        Assert.Equal("Timer_Replaced_400", archive.GetHost(0x400).AssetName);

        var saved = SaveAndReadLayer(archive, path, useSnapshot: true);
        Assert.Equal([0x300u, 0x400u, 0x200u], saved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_AfterImportAssetHostsSameLayerOverwrite_KeepsOpenedOrder(bool useSnapshot)
    {
        string path = WriteFile(GameVersion.BFBB, Platform.GameCube, LayerType.Default,
            MakeCounter(0x300), MakeTimer(0x100), MakeCounter(0x400), MakeTimer(0x200));
        using var archive = Open(path, GameVersion.BFBB, Platform.GameCube);

        var replacement = MakeTimer(0x100) with { AssetName = "Timer_100_Imported" };
        archive.ImportAssetHosts([replacement], layerIndex: 0, overwrite: true);

        var saved = SaveAndReadLayer(archive, path, useSnapshot);

        Assert.Equal(OpenedOrder, saved);
        Assert.Equal("Timer_100_Imported", archive.GetHost(0x100).AssetName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_AfterAddMultipleAssetHostsSameLayerOverwrite_KeepsOpenedOrder(bool useSnapshot)
    {
        string path = WriteFile(GameVersion.BFBB, Platform.GameCube, LayerType.Default,
            MakeCounter(0x300), MakeTimer(0x100), MakeCounter(0x400), MakeTimer(0x200));
        using var archive = Open(path, GameVersion.BFBB, Platform.GameCube);

        var replacementCounter = new TimerAsset { Id = new AssetId(0x100), Name = "Timer_100_Pasted" };
        var replacementHost = AssetHost.FromEvilHop(replacementCounter, GameVersion.BFBB, Platform.GameCube);
        archive.AddMultipleAssetHosts([replacementHost], layerIndex: 0, overwrite: true);

        var saved = SaveAndReadLayer(archive, path, useSnapshot);

        Assert.Equal(OpenedOrder, saved);
        Assert.Equal("Timer_100_Pasted", archive.GetHost(0x100).AssetName);
    }

    [Fact]
    public void Save_AfterCrossLayerOverwrite_MovesAssetToTargetLayerAndSortsTargetLayer()
    {
        string path = WriteMultiLayerFile(
            GameVersion.BFBB,
            Platform.GameCube,
            (LayerType.Default, [MakeCounter(0x300), MakeTimer(0x100), MakeCounter(0x400), MakeTimer(0x200)]),
            (LayerType.Default, [MakeCounter(0x600), MakeTimer(0x500)]));

        using var archive = Open(path, GameVersion.BFBB, Platform.GameCube);

        // Overwrite 0x100 (currently in layer 0) into layer 1
        archive.ImportAssetHosts([MakeTimer(0x100)], layerIndex: 1, overwrite: true);
        // Overwrite 0x400 (currently in layer 0) into layer 1 via AddMultipleAssetHosts
        var movedHost = AssetHost.FromEvilHop(
            new CounterAsset { Id = new AssetId(0x400), Name = "Counter_400_Moved" },
            GameVersion.BFBB,
            Platform.GameCube);
        archive.AddMultipleAssetHosts([movedHost], layerIndex: 1, overwrite: true);

        archive.LegacySave = true;
        Archive.WriteSaveSnapshot(archive.CaptureSaveSnapshot(path));

        var savedLayers = ArchiveContainerAdapter.Default.Load(path, GameVersion.BFBB).Layers;
        Assert.Equal(2, savedLayers.Count);
        // Layer 0 only had assets removed -> keeps opened order of remaining assets
        Assert.Equal([0x300u, 0x200u], savedLayers[0].AssetIds);
        // Layer 1 received moved assets -> sorted by asset type (Timers before Counters)
        Assert.Equal([0x500u, 0x100u, 0x600u, 0x400u], savedLayers[1].AssetIds);
    }

    [Fact]
    public void SyncSessionLayersAndAssets_ReconcilesMatchingLayersWithLayerReplaceAndHandlesConflicts()
    {
        var serializer = Serializer.Create(GameVersion.BFBB, Platform.GameCube);
        var evilArchive = EvilHop.Archive.Create(serializer);
        using var session = evilArchive.OpenAssets(Platform.GameCube);

        var evilLayer0 = session.InsertLayer(0, LayerType.Default);
        var evilLayer1 = session.InsertLayer(1, LayerType.Default);

        var counterA = new CounterAsset { Id = new AssetId(0x300), Name = "Counter_300" };
        var timerB = new TimerAsset { Id = new AssetId(0x100), Name = "Timer_100" };
        var counterC = new CounterAsset { Id = new AssetId(0x400), Name = "Counter_400" };
        var timerD = new TimerAsset { Id = new AssetId(0x200), Name = "Timer_200" };

        evilLayer0.Add(counterA);
        evilLayer0.Add(timerB);
        evilLayer0.Add(counterC);
        evilLayer1.Add(timerD);

        var timerBReplacement = new TimerAsset { Id = new AssetId(0x100), Name = "Timer_100_New" };

        var hostA = AssetHost.FromEvilHop(counterA, GameVersion.BFBB, Platform.GameCube);
        var hostBNew = AssetHost.FromEvilHop(timerBReplacement, GameVersion.BFBB, Platform.GameCube);
        var hostC = AssetHost.FromEvilHop(counterC, GameVersion.BFBB, Platform.GameCube);
        var hostD = AssetHost.FromEvilHop(timerD, GameVersion.BFBB, Platform.GameCube);

        var assetDict = new Dictionary<uint, AssetRecord>
        {
            [0x300] = MakeCounter(0x300),
            [0x100] = MakeTimer(0x100),
            [0x400] = MakeCounter(0x400),
            [0x200] = MakeTimer(0x200)
        };
        var hostById = new Dictionary<uint, AssetHost>
        {
            [0x300] = hostA,
            [0x100] = hostBNew,
            [0x400] = hostC,
            [0x200] = hostD
        };
        var layerEntries = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [0x300, 0x100, 0x400], DebugValue = -1 },
            new() { Type = LayerType.Default, AssetIds = [0x200], DebugValue = -1 }
        };
        var reused = new List<(EvilHop.Assets.Asset Asset, uint OriginalChecksum)>();

        // 1. Matching layer with unchanged count replaces only changed slot in place via Layer.Replace
        var (layersRecreated, hasDuplicates) = EvilHopContainerAdapter.SyncSessionLayersAndAssets(
            session, layerEntries, assetDict, hostById, reused, GameVersion.BFBB, Platform.GameCube);

        Assert.False(layersRecreated);
        Assert.False(hasDuplicates);
        Assert.Same(counterA, evilLayer0.Assets[0]);
        Assert.Same(timerBReplacement, evilLayer0.Assets[1]);
        Assert.Same(counterC, evilLayer0.Assets[2]);
        Assert.Null(timerB.Layer);
        Assert.Same(evilLayer0, timerBReplacement.Layer);
        Assert.Same(timerD, evilLayer1.Assets[0]);

        // 2. Cross-layer replacement detaches timerD from evilLayer1 before Layer.Replace into evilLayer0
        var timerE = new TimerAsset { Id = new AssetId(0x500), Name = "Timer_500" };
        var hostE = AssetHost.FromEvilHop(timerE, GameVersion.BFBB, Platform.GameCube);
        assetDict[0x500] = MakeTimer(0x500);
        hostById[0x500] = hostE;
        var crossLayerEntries = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [0x300, 0x200, 0x400], DebugValue = -1 },
            new() { Type = LayerType.Default, AssetIds = [0x500], DebugValue = -1 }
        };
        reused.Clear();

        (layersRecreated, hasDuplicates) = EvilHopContainerAdapter.SyncSessionLayersAndAssets(
            session, crossLayerEntries, assetDict, hostById, reused, GameVersion.BFBB, Platform.GameCube);

        Assert.False(layersRecreated);
        Assert.False(hasDuplicates);
        Assert.Same(counterA, evilLayer0.Assets[0]);
        Assert.Same(timerD, evilLayer0.Assets[1]);
        Assert.Same(counterC, evilLayer0.Assets[2]);
        Assert.Null(timerBReplacement.Layer);
        Assert.Same(evilLayer0, timerD.Layer);
        Assert.Single(evilLayer1.Assets);
        Assert.Same(timerE, evilLayer1.Assets[0]);

        // 3. Same-layer reorder attachment conflict falls back cleanly to rebuilding the layer
        var reorderedEntries = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [0x400, 0x200, 0x300], DebugValue = -1 },
            new() { Type = LayerType.Default, AssetIds = [0x500], DebugValue = -1 }
        };
        reused.Clear();

        (layersRecreated, hasDuplicates) = EvilHopContainerAdapter.SyncSessionLayersAndAssets(
            session, reorderedEntries, assetDict, hostById, reused, GameVersion.BFBB, Platform.GameCube);

        Assert.False(layersRecreated);
        Assert.False(hasDuplicates);
        Assert.Same(counterC, evilLayer0.Assets[0]);
        Assert.Same(timerD, evilLayer0.Assets[1]);
        Assert.Same(counterA, evilLayer0.Assets[2]);
    }
}
