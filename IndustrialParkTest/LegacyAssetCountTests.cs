using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using Xunit;
using Endianness = IndustrialPark.Endianness;

namespace IndustrialParkTest;

public class LegacyAssetCountTests
{
    private const long MaxAllowedCraftedAllocationBytes = 1 << 20;

    /// <summary>
    /// Bytes that give every 32-bit count the value 16,843,009, in either byte order.
    /// </summary>
    private static readonly byte[] GarbageCounts = [.. Enumerable.Repeat((byte)1, 256)];

    public delegate Asset AssetReader(AssetRecord record, EndianReader reader);

    public static TheoryData<string, AssetReader> Readers => new()
    {
        { nameof(AssetLKIT), (record, reader) => new AssetLKIT(record, reader) },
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

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, MaxAllowedCraftedAllocationBytes);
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

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(12)]
    public void ReadBytesChecked_WhenBytesFit_ReturnsExpectedBytes(int count)
    {
        byte[] data = Enumerable.Range(0, 16).Select(i => (byte)(i + 1)).ToArray();
        byte[] expected = data.AsSpan(4, count).ToArray();

        using (var endianReader = EndianIO.CreateReader(data, Platform.GameCube))
        {
            endianReader.ReadInt32();
            Assert.Equal(expected, endianReader.ReadBytesChecked(count));
        }

        using (var stream = new MemoryStream(data, writable: false))
        using (var binaryReader = new BinaryReader(stream))
        {
            binaryReader.ReadInt32();
            Assert.Equal(expected, binaryReader.ReadBytesChecked(count));
        }
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(13L)]
    [InlineData((long)int.MaxValue + 1)]
    [InlineData(long.MaxValue)]
    public void ReadBytesChecked_WhenCountIsInvalidOrExceedsRemaining_Throws(long count)
    {
        byte[] data = new byte[16];

        using (var endianReader = EndianIO.CreateReader(data, Platform.GameCube))
        {
            endianReader.ReadInt32();
            Assert.Throws<InvalidDataException>(() => endianReader.ReadBytesChecked(count));
            Assert.Equal(4, endianReader.BaseStream.Position);
        }

        using (var stream = new MemoryStream(data, writable: false))
        using (var binaryReader = new BinaryReader(stream))
        {
            binaryReader.ReadInt32();
            Assert.Throws<InvalidDataException>(() => binaryReader.ReadBytesChecked(count));
            Assert.Equal(4, binaryReader.BaseStream.Position);
        }
    }

    [Fact]
    public void FSB3_File_WhenCompressedLengthExceedsStream_ThrowsBeforeAllocating()
    {
        byte[] buffer = CreateFsb3Payload(lengthCompressedBytes: 64 * 1024 * 1024, samplePayload: []);

        AssertThrowsInvalidDataWithBoundedAllocation(() =>
        {
            using var stream = new MemoryStream(buffer, writable: false);
            using var reader = new BinaryReader(stream);
            _ = new FSB3_File(reader);
        });
    }

    [Fact]
    public void FSB3_File_WhenCompressedLengthFitsStream_ReadsSampleData()
    {
        byte[] expectedPayload = [0xDE, 0xAD, 0xBE, 0xEF];
        byte[] buffer = CreateFsb3Payload(lengthCompressedBytes: expectedPayload.Length, samplePayload: expectedPayload);

        using var stream = new MemoryStream(buffer, writable: false);
        using var reader = new BinaryReader(stream);
        var fsb = new FSB3_File(reader);

        Assert.Single(fsb.SampleHeader);
        Assert.Equal(expectedPayload, fsb.SampleHeader[0].Data);
    }

    [Theory]
    [InlineData(1u, 16u * 1024u * 1024u)]
    [InlineData(1u, 0x40000000u)]
    public void AssetCSN_WhenVisibilitySizeExceedsStream_ThrowsBeforeAllocating(uint visCount, uint visSize)
    {
        byte[] buffer = new byte[88];
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(4, 4), 0x1234u);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(28, 4), unchecked(0x50u + visSize * 4u + 4u));
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(32, 4), visCount);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(36, 4), visSize);

        var record = CreateAssetRecord("CraftedCSN_Visibility", buffer);

        AssertThrowsInvalidDataWithBoundedAllocation(() =>
        {
            using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);
            _ = new AssetCSN(record, reader);
        });
    }

    [Fact]
    public void AssetCSN_WhenCutsceneDataGenericChunkSizeExceedsStream_ThrowsBeforeAllocating()
    {
        byte[] buffer = new byte[100];
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(4, 4), 0x1234u);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(8, 4), 1u);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(28, 4), 0x50u + 16u + 4u);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(80, 4), (uint)CutsceneDataType.Sound);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(88, 4), 64 * 1024 * 1024);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(92, 4), 0u);

        var record = CreateAssetRecord("CraftedCSN_CutsceneDataGeneric", buffer);

        AssertThrowsInvalidDataWithBoundedAllocation(() =>
        {
            using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);
            _ = new AssetCSN(record, reader);
        });
    }

    [Fact]
    public void HI_Tags_BEEF02_WhenVertDataSizeExceedsStream_ThrowsBeforeAllocating()
    {
        byte[] buffer = CreateBeef02V5Payload(vertDataFlags: 1, vertDataStride: ushort.MaxValue, stripVecCount: 1024, trailingVertData: []);

        AssertThrowsInvalidDataWithBoundedAllocation(() =>
        {
            using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);
            _ = new HI_Tags_BEEF02(reader, Endianness.Big);
        });
    }

    [Fact]
    public void HI_Tags_BEEF02_WhenVertDataMultiplicationOverflowsInt32_ThrowsInvalidDataException()
    {
        // In unchecked 32-bit int arithmetic, 65535 * 65538 wraps around to +65534.
        // Even with 65534 trailing bytes present, 64-bit math must reject the 4 GiB product.
        byte[] buffer = CreateBeef02V5Payload(
            vertDataFlags: 1,
            vertDataStride: ushort.MaxValue,
            stripVecCount: 65538,
            trailingVertData: new byte[65534]);

        using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);
        Assert.Throws<InvalidDataException>(() => new HI_Tags_BEEF02(reader, Endianness.Big));
    }

    [Fact]
    public void HI_Tags_BEEF02_WhenVertDataFitsStream_ReadsVertData()
    {
        byte[] expectedVertData = [1, 2, 3, 4, 5, 6, 7, 8];
        byte[] buffer = CreateBeef02V5Payload(
            vertDataFlags: 1,
            vertDataStride: 4,
            stripVecCount: 2,
            trailingVertData: expectedVertData);

        using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);
        var section = new HI_Tags_BEEF02(reader, Endianness.Big);

        Assert.Equal(5, section.Version);
        Assert.Equal(2, section.stripVecList.Length);
        Assert.Equal(expectedVertData, section.VertData);
    }

    private static void AssertThrowsInvalidDataWithBoundedAllocation(Action parse)
    {
        // Warm up JIT and static initializers before measuring steady-state allocation.
        Assert.Throws<InvalidDataException>(parse);

        long before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<InvalidDataException>(parse);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, MaxAllowedCraftedAllocationBytes);
    }

    private static AssetRecord CreateAssetRecord(string name, byte[] data) => new()
    {
        AssetID = 0x1234,
        AssetName = name,
        AssetFileName = "",
        Data = data,
        Game = GameVersion.BFBB,
        Platform = Platform.GameCube
    };

    private static byte[] CreateFsb3Payload(int lengthCompressedBytes, byte[] samplePayload)
    {
        byte[] buffer = new byte[104 + samplePayload.Length];
        buffer[0] = (byte)'F';
        buffer[1] = (byte)'S';
        buffer[2] = (byte)'B';
        buffer[3] = (byte)'3';
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(8, 4), 80);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(12, 4), lengthCompressedBytes);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(16, 4), 196609);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(20, 4), 0u);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(24, 2), 80);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(56, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(60, 4), lengthCompressedBytes);
        samplePayload.CopyTo(buffer, 104);
        return buffer;
    }

    private static byte[] CreateBeef02V5Payload(ushort vertDataFlags, ushort vertDataStride, int stripVecCount, byte[] trailingVertData)
    {
        int vertListBytes = stripVecCount * 12;
        byte[] buffer = new byte[76 + vertListBytes + trailingVertData.Length];
        buffer[12] = (byte)'J';
        buffer[13] = (byte)'S';
        buffer[14] = (byte)'P';
        buffer[15] = 0;
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(16, 4), 5);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(20, 4), 0);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(44, 2), vertDataFlags);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(46, 2), vertDataStride);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(56, 4), 0);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(64, 4), 0);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(72, 4), stripVecCount);
        trailingVertData.CopyTo(buffer, 76 + vertListBytes);
        return buffer;
    }
}
