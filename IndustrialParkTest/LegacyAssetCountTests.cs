using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

public class LegacyAssetCountTests
{
    /// <summary>
    /// Bytes that give every 32-bit count the value 16,843,009, in either byte order.
    /// </summary>
    private static readonly byte[] GarbageCounts = [.. Enumerable.Repeat((byte)1, 256)];

    public delegate Asset AssetReader(AssetRecord record, EndianReader reader);

    public static TheoryData<string, AssetReader> Readers => new()
    {
        { nameof(AssetCOLL), (record, reader) => new AssetCOLL(record, reader) },
        { nameof(AssetDEST), (record, reader) => new AssetDEST(record, reader) },
        { nameof(AssetJAW), (record, reader) => new AssetJAW(record, reader) },
        { nameof(AssetLKIT), (record, reader) => new AssetLKIT(record, reader) },
        { nameof(AssetLODT), (record, reader) => new AssetLODT(record, reader) },
        { nameof(AssetMINF), (record, reader) => new AssetMINF(record, reader) },
        { nameof(AssetONEL), (record, reader) => new AssetONEL(record, reader) },
        { nameof(AssetPIPT), (record, reader) => new AssetPIPT(record, reader) },
        { nameof(AssetSHDW), (record, reader) => new AssetSHDW(record, reader) },
        { nameof(AssetSHRP), (record, reader) => new AssetSHRP(record, reader) },
        { nameof(AssetSNDI_GCN_V1), (record, reader) => new AssetSNDI_GCN_V1(record, reader) },
        { nameof(AssetSNDI_PS2), (record, reader) => new AssetSNDI_PS2(record, reader) },
        { nameof(AssetSNDI_XBOX), (record, reader) => new AssetSNDI_XBOX(record, reader) },
        { nameof(AssetTPIK), (record, reader) => new AssetTPIK(record, reader) },
    };

    [Theory]
    [MemberData(nameof(Readers))]
    public void Read_WhenTheDataCannotHoldItsCount_ThrowsBeforeAllocating(string name, AssetReader read)
    {
        var record = new AssetRecord
        {
            AssetID = 0x1234,
            AssetName = name,
            AssetFileName = "",
            Data = GarbageCounts,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        using var reader = EndianIO.CreateReader(GarbageCounts, Platform.GameCube);
        long before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<InvalidDataException>(() => read(record, reader));

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 20);
    }

    [Theory]
    [InlineData(3, 4)]
    [InlineData(0, 100)]
    [InlineData(12, 1)]
    public void RequireEntries_WhenTheEntriesFit_ReturnsTheCount(int count, int minimumSize)
    {
        using var reader = EndianIO.CreateReader(new byte[16], Platform.GameCube);
        reader.ReadInt32();

        Assert.Equal(count, reader.RequireEntries(count, minimumSize));
    }

    [Theory]
    [InlineData(-1, 4)]
    [InlineData(4, 4)]
    [InlineData(uint.MaxValue, 16)]
    public void RequireEntries_WhenTheEntriesDoNotFit_Throws(long count, int minimumSize)
    {
        using var reader = EndianIO.CreateReader(new byte[16], Platform.GameCube);
        reader.ReadInt32();

        Assert.Throws<InvalidDataException>(() => reader.RequireEntries(count, minimumSize));
    }
}
