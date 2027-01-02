#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Xunit;
using IndustrialPark.Other;
using Endianness = IndustrialPark.Other.Endianness;

namespace IndustrialParkTest.Assets;

public class AssetCSNOffsetValidationTests
{
    private const int SectorSize = 0x800;
    private const int BaseHeaderSize = 0x50;
    private const int ChunkHeaderSize = 16;
    private const int EntryHeaderSize = 16;
    private const long MaxAllowedCraftedAllocationBytes = 1 << 20;

    [Fact]
    public void AssetCSN_OverlappingCutsceneDataOffsets_ThrowsInvalidDataExceptionWithBoundedAllocation()
    {
        // 64 KB CSN buffer with numData = 2000, each descriptor: DataType=0, chunkSize=65536, fileOffset=0
        const int bufferSize = 65536;
        const uint numData = 2000;
        byte[] buffer = new byte[bufferSize];
        WriteV1Header(buffer, numData: numData, numTime: 0);

        for (int i = 0; i < numData; i++)
        {
            int offset = BaseHeaderSize + i * EntryHeaderSize;
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset, 4), (uint)CutsceneDataType.Null);
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset + 4, 4), (uint)(i + 1));
            BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(offset + 8, 4), bufferSize);
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset + 12, 4), 0u);
        }

        // timeChunksEnd at end of CutsceneData table
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + (int)numData * EntryHeaderSize, 4), (uint)bufferSize);

        var record = CreateAssetRecord("CraftedCSN_OverlappingCutsceneData", buffer);

        AssertThrowsInvalidDataWithBoundedAllocation(() =>
        {
            using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);
            _ = new AssetCSN(record, reader);
        });
    }

    [Fact]
    public void AssetCSN_CutsceneDataExceedingCumulativeBudgetAcrossTwoEntries_ThrowsInvalidDataException()
    {
        const int bufferSize = 4096;
        byte[] buffer = new byte[bufferSize];
        WriteV1Header(buffer, numData: 2, numTime: 0);

        for (int i = 0; i < 2; i++)
        {
            int offset = BaseHeaderSize + i * EntryHeaderSize;
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset, 4), (uint)CutsceneDataType.Sound);
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset + 4, 4), (uint)(i + 1));
            BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(offset + 8, 4), 3000);
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset + 12, 4), 0x400u);
        }

        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + 2 * EntryHeaderSize, 4), (uint)bufferSize);

        var record = CreateAssetRecord("CraftedCSN_CumulativeBudget", buffer);
        using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);

        Assert.Throws<InvalidDataException>(() => new AssetCSN(record, reader));
    }

    [Fact]
    public void AssetCSN_AlternatingCutsceneTimeOffsets_ThrowsInvalidDataExceptionWithBoundedAllocation()
    {
        // 64 KB CSN buffer with numTime = 2000 alternating CutsceneTime offsets to reuse one 50,000-byte TimeChunk
        const int bufferSize = 65536;
        const uint numTime = 2000;
        const uint chunkOffsetA = 0x2800;
        const uint chunkOffsetB = 0xF000;
        byte[] buffer = new byte[bufferSize];
        WriteV1Header(buffer, numData: 0, numTime: numTime);

        for (int i = 0; i < numTime; i++)
        {
            uint targetOffset = (i % 2 == 0) ? chunkOffsetA : chunkOffsetB;
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + i * 4, 4), targetOffset);
        }

        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + (int)numTime * 4, 4), (uint)bufferSize);

        // Write a 50,000-byte entry inside chunkOffsetA
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan((int)chunkOffsetA + 8, 4), 1u);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan((int)chunkOffsetA + 16, 4), (uint)CutsceneDataType.Sound);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan((int)chunkOffsetA + 24, 4), 50000);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan((int)chunkOffsetA + 28, 4), 0u);

        var record = CreateAssetRecord("CraftedCSN_AlternatingTimeChunks", buffer);

        AssertThrowsInvalidDataWithBoundedAllocation(() =>
        {
            using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);
            _ = new AssetCSN(record, reader);
        });
    }

    [Theory]
    [InlineData(0x800u, 0x800u, 0x1000u)]  // Duplicate offsets
    [InlineData(0x1000u, 0x800u, 0x1800u)] // Backward offsets
    [InlineData(0x20u, 0x800u, 0x1000u)]   // First offset inside header
    [InlineData(0x800u, 0x1800u, 0x1800u)] // Last offset equals timeChunksEnd
    [InlineData(0x800u, 0x1900u, 0x1800u)] // Second offset exceeds timeChunksEnd
    public void AssetCSN_InvalidCutsceneTimeOffsets_ThrowsInvalidDataException(uint offset0, uint offset1, uint timeChunksEnd)
    {
        byte[] buffer = new byte[0x1800];
        WriteV1Header(buffer, numData: 0, numTime: 2);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize, 4), offset0);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + 4, 4), offset1);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + 8, 4), timeChunksEnd);

        var record = CreateAssetRecord("CraftedCSN_InvalidCutsceneTime", buffer);
        using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);

        Assert.Throws<InvalidDataException>(() => new AssetCSN(record, reader));
    }

    [Theory]
    [InlineData(0u, 0x2000u)]
    [InlineData(1u, 0x2000u)]
    public void AssetCSN_TimeChunksEndExceedsStreamLength_ThrowsInvalidDataException(uint numTime, uint timeChunksEnd)
    {
        byte[] buffer = new byte[0x1000];
        WriteV1Header(buffer, numData: 0, numTime: numTime);

        int cursor = BaseHeaderSize;
        if (numTime == 1)
        {
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(cursor, 4), 0x800u);
            cursor += 4;
        }
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(cursor, 4), timeChunksEnd);

        var record = CreateAssetRecord("CraftedCSN_TimeChunksEndOOB", buffer);
        using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);

        Assert.Throws<InvalidDataException>(() => new AssetCSN(record, reader));
    }

    [Theory]
    [InlineData(0x2000u, 16)]               // fileOffset > streamLength
    [InlineData(0x800u, -1)]                // negative chunkSize
    [InlineData(0x800u, int.MinValue)]      // int.MinValue chunkSize
    [InlineData(uint.MaxValue, 16)]         // fileOffset + chunkSize overflow
    [InlineData(0x800u, int.MaxValue)]      // fileOffset + int.MaxValue overflow
    [InlineData(0x0FF0u, 32)]               // fileOffset + chunkSize > streamLength
    public void AssetCSN_CutsceneDataInvalidOffsetOrSize_ThrowsInvalidDataException(uint fileOffset, int chunkSize)
    {
        byte[] buffer = new byte[0x1000];
        WriteV1Header(buffer, numData: 1, numTime: 0);

        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize, 4), (uint)CutsceneDataType.Sound);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + 4, 4), 0x1111u);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(BaseHeaderSize + 8, 4), chunkSize);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + 12, 4), fileOffset);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + 16, 4), (uint)buffer.Length);

        var record = CreateAssetRecord("CraftedCSN_CutsceneDataOOB", buffer);
        using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);

        Assert.Throws<InvalidDataException>(() => new AssetCSN(record, reader));
    }

    [Theory]
    [InlineData(0x800u, 16)]           // relative fileOffset jumps past chunkEnd (0x1000) into next chunk
    [InlineData(0u, 0x800)]            // chunkSize spills past chunkEnd (0x1000) into next chunk
    [InlineData(0u, -16)]              // negative chunkSize inside time chunk
    [InlineData(uint.MaxValue, 16)]    // relative fileOffset overflow
    public void AssetCSN_TimeChunkEntryRelativeSeekOrSizeExceedsChunkEnd_ThrowsInvalidDataException(uint relativeOffset, int chunkSize)
    {
        byte[] buffer = new byte[0x1800];
        WriteV1Header(buffer, numData: 0, numTime: 2);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize, 4), 0x800u);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + 4, 4), 0x1000u);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + 8, 4), 0x1800u);

        // Chunk 0 at 0x800..0x1000 with 1 entry whose relative seek or size escapes 0x1000
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(0x808, 4), 1u);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(0x810, 4), (uint)CutsceneDataType.Sound);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(0x818, 4), chunkSize);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(0x81C, 4), relativeOffset);

        var record = CreateAssetRecord("CraftedCSN_TimeChunkRelativeOOB", buffer);
        using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);

        Assert.Throws<InvalidDataException>(() => new AssetCSN(record, reader));
    }

    [Fact]
    public void AssetCSN_EmptyTimeChunkWithExcessiveNumData_ThrowsInvalidDataExceptionWithBoundedAllocation()
    {
        // Chunk 0 is only 16 bytes long (0x800..0x810), followed by 60 KB of remaining stream.
        // Declaring numData = 3000 must fail against the chunk bound instead of allocating 3000 empty CutsceneData objects.
        byte[] buffer = new byte[65536];
        WriteV1Header(buffer, numData: 0, numTime: 2);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize, 4), 0x800u);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + 4, 4), 0x810u);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(BaseHeaderSize + 8, 4), (uint)buffer.Length);

        // Chunk 0 header at 0x800..0x810 declares 3000 entries despite 0 remaining chunk bytes
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(0x808, 4), 3000u);

        var record = CreateAssetRecord("CraftedCSN_EmptyTimeChunkNumData", buffer);

        AssertThrowsInvalidDataWithBoundedAllocation(() =>
        {
            using var reader = EndianIO.CreateReader(buffer, Platform.GameCube);
            _ = new AssetCSN(record, reader);
        });
    }

    [Fact]
    public void TimeChunk_DirectConstructorWithOutOfBoundsOrTruncatedEnd_ThrowsInvalidDataException()
    {
        byte[] buffer = new byte[64];

        using (var reader = EndianIO.CreateReader(buffer, Platform.GameCube))
        {
            Assert.Throws<InvalidDataException>(() => new TimeChunk(reader, GameVersion.BFBB, end: 128));
        }

        using (var reader = EndianIO.CreateReader(buffer, Platform.GameCube))
        {
            Assert.Throws<InvalidDataException>(() => new TimeChunk(reader, GameVersion.BFBB, end: 8));
        }
    }

    [Fact]
    public void AssetCSN_ValidSequentialWithEmptyCutsceneDataAndEmptyTrailingTimeChunkEntry_ParsesAndRoundTrips()
    {
        byte[] modelPayload = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        byte[] soundPayload = Enumerable.Range(0, SectorSize - ChunkHeaderSize - EntryHeaderSize)
            .Select(i => (byte)(i & 0xFF))
            .ToArray();

        // Layout:
        // 0x0000..0x07FF: Header (2 CutsceneData entries: 1 empty + 1 non-empty, 1 TimeChunk)
        // 0x0800..0x0FFF: CutsceneData[1] payload (32 bytes, padded to 0x800)
        // 0x1000..0x17FF: TimeChunk[0] (numData=2: 1 full-sector Sound entry + 1 unwritten empty trailing entry)
        const int numData = 2;
        const int numTime = 1;
        int headerSize = BaseHeaderSize + numData * EntryHeaderSize + numTime * 4 + 4;

        using var writer = EndianIO.CreateWriter(Endianness.Big);
        writer.WriteMagic("CTSN");
        writer.Write(0x12345678u);
        writer.Write(numData);
        writer.Write(numTime);
        writer.Write(SectorSize); // maxModel
        writer.Write(SectorSize); // maxBufEven
        writer.Write(0);          // maxBufOdd
        writer.Write(headerSize);
        writer.Write(new byte[BaseHeaderSize - (int)writer.BaseStream.Position]);

        // CutsceneData[0]: empty entry (chunkSize == 0 && fileOffset == 0)
        writer.Write((uint)CutsceneDataType.Model);
        writer.Write(0xAAAABBBBu);
        writer.Write(0);
        writer.Write(0);

        // CutsceneData[1]: non-empty sequential payload at 0x800
        writer.Write((uint)CutsceneDataType.Model);
        writer.Write(0xCCCCDDDDu);
        writer.Write(modelPayload.Length);
        writer.Write(SectorSize);

        // CutsceneTime[0] and timeChunksEnd
        writer.Write(SectorSize * 2);
        writer.Write(SectorSize * 3);

        // Pad header to 0x800
        writer.Write(new byte[SectorSize - headerSize]);

        // Write CutsceneData[1] payload and pad to 0x1000
        writer.Write(modelPayload);
        writer.Write(new byte[SectorSize - modelPayload.Length]);

        // Write TimeChunk[0] at 0x1000..0x1800 with 1 written entry + 1 empty trailing entry
        writer.Write(0f);
        writer.Write(1f);
        writer.Write(2); // numData = 2 (second entry falls at 0x1800 == end)
        writer.Write(0);
        writer.Write((uint)CutsceneDataType.Sound);
        writer.Write(0x55556666u);
        writer.Write(soundPayload.Length);
        writer.Write(0);
        writer.Write(soundPayload);

        byte[] expected = writer.ToArray();
        Assert.Equal(SectorSize * 3, expected.Length);

        var record = CreateAssetRecord("ValidSequentialCSN", expected);
        using var reader = EndianIO.CreateReader(expected, Platform.GameCube);
        var csn = new AssetCSN(record, reader);

        Assert.Equal(2, csn.CutsceneData.Length);
        Assert.Empty(Assert.IsType<CutsceneDataGeneric>(csn.CutsceneData[0].Data).Data);
        Assert.Equal(modelPayload, Assert.IsType<CutsceneDataGeneric>(csn.CutsceneData[1].Data).Data);

        Assert.Single(csn.TimeChunks);
        Assert.Equal(
            [CutsceneDataType.Sound, CutsceneDataType.Null],
            csn.TimeChunks[0].CutsceneData.Select(entry => entry.DataType));
        Assert.Equal(soundPayload, Assert.IsType<CutsceneDataGeneric>(csn.TimeChunks[0].CutsceneData[0].Data).Data);
        Assert.Empty(Assert.IsType<CutsceneDataGeneric>(csn.TimeChunks[0].CutsceneData[1].Data).Data);

        Assert.Equal(expected, csn.Serialize(Endianness.Big));
    }

    private static void WriteV1Header(byte[] buffer, uint numData, uint numTime)
    {
        buffer[0] = (byte)'C';
        buffer[1] = (byte)'T';
        buffer[2] = (byte)'S';
        buffer[3] = (byte)'N';
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(4, 4), 0x12345678u);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(8, 4), numData);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(12, 4), numTime);
        uint headerSize = checked((uint)BaseHeaderSize + numData * 16u + numTime * 4u + 4u);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(28, 4), headerSize);
    }

    private static AssetRecord CreateAssetRecord(string name, byte[] data) => new()
    {
        AssetID = 0x12345678u,
        AssetKind = new AssetKind(AssetType.Cutscene),
        Flags = AssetFlags.SourceFile,
        AssetName = name,
        AssetFileName = "",
        Data = data,
        Game = GameVersion.BFBB,
        Platform = Platform.GameCube,
        FileSize = data.Length
    };

    private static void AssertThrowsInvalidDataWithBoundedAllocation(Action parse)
    {
        // Warm up JIT and static initializers before measuring steady-state allocation.
        Assert.Throws<InvalidDataException>(parse);

        long before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<InvalidDataException>(parse);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, MaxAllowedCraftedAllocationBytes);
    }
}
