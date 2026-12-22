using EvilHop.Assets;
using EvilHop.Blocks;
using EvilHop.Primitives;
using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using Archive = IndustrialPark.Archives.Archive;

namespace IndustrialParkTest;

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
}
