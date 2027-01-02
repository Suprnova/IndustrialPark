#nullable enable
using System.Linq;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Xunit;
using IndustrialPark.Other;
using Endianness = IndustrialPark.Other.Endianness;

namespace IndustrialParkTest.Assets;

public class CutsceneTimeChunkTests
{
    private const int SectorSize = 0x800;
    private const int ChunkHeaderSize = 16;
    private const int EntryHeaderSize = 16;
    private const int FlyFrameSize = 64;

    [Fact]
    public void AssetCSN_BFBBTimeChunkCamera_ReadsFlyFramesAndRoundTripsExactly()
    {
        // Arrange
        byte[] expected = CreateCutscene(new Chunk(1, new Entry(CutsceneDataType.Camera, CreateFlyFrames(2))));

        // Act
        AssetCSN csn = ReadCutscene(expected);

        // Assert
        var camera = Assert.IsType<CutsceneDataCamera>(csn.TimeChunks.Single().CutsceneData.Single().Data);
        Assert.Equal(2, camera.Frames.Length);
        Assert.Equal(expected, csn.Serialize(Endianness.Big));
    }

    [Fact]
    public void AssetCSN_BFBBTimeChunkCameraInScoobyLayout_ReadsAnimationAndRoundTripsExactly()
    {
        // Arrange
        byte[] expected = CreateCutscene(new Chunk(1, new Entry(CutsceneDataType.Camera, CreateScoobyCamera())));

        // Act
        AssetCSN csn = ReadCutscene(expected);

        // Assert
        var camera = Assert.IsType<CutsceneDataCameraScooby>(csn.TimeChunks.Single().CutsceneData.Single().Data);
        Assert.Equal(2, camera.Frames.Length);
        Assert.Single(camera.Animation.KeyFrames);
        Assert.Equal(expected, csn.Serialize(Endianness.Big));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(12)]
    [InlineData(15)]
    public void AssetCSN_LastEntryEndsJustBeforeSector_RoundTripsExactly(int bytesShort)
    {
        // Arrange
        byte[] sound = new byte[SectorSize - ChunkHeaderSize - EntryHeaderSize - bytesShort];
        byte[] expected = CreateCutscene(new Chunk(1, new Entry(CutsceneDataType.Sound, sound)));

        // Act
        byte[] actual = ReadCutscene(expected).Serialize(Endianness.Big);

        // Assert
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void AssetCSN_CountedEmptyEntryFallsOnNextSector_ReadsItAsEmptyAndRoundTripsExactly()
    {
        // Arrange
        byte[] sound = new byte[SectorSize - ChunkHeaderSize - EntryHeaderSize];
        var chunk = new Chunk(2, new Entry(CutsceneDataType.Sound, sound));
        byte[] expected = CreateCutscene(chunk, chunk);

        // Act
        AssetCSN csn = ReadCutscene(expected);

        // Assert
        Assert.All(csn.TimeChunks, timeChunk => Assert.Equal(
            [CutsceneDataType.Sound, CutsceneDataType.Null],
            timeChunk.CutsceneData.Select(entry => entry.DataType)));
        Assert.Equal(expected, csn.Serialize(Endianness.Big));
    }

    private static AssetCSN ReadCutscene(byte[] data)
    {
        var record = new AssetRecord
        {
            AssetID = 0x12345678u,
            AssetKind = new AssetKind(AssetType.Cutscene),
            Flags = AssetFlags.SourceFile,
            AssetName = "BFBB_GC_CSN",
            Data = data,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube,
            FileSize = data.Length
        };

        Asset asset = AssetService.ConvertRecordToAsset(record, testBuild: true, out var error);

        Assert.Equal(ErrorReason.NoError, error.reason);
        return Assert.IsType<AssetCSN>(asset);
    }

    private static byte[] CreateFlyFrames(int count)
    {
        using var writer = EndianIO.CreateWriter(Endianness.Big);
        writer.Write(count);
        for (int frame = 0; frame < count; frame++)
        {
            writer.Write(frame);
            for (int value = 1; value < FlyFrameSize / 4; value++)
                writer.Write(frame + value / 4f);
        }
        return writer.ToArray();
    }

    private static byte[] CreateScoobyCamera()
    {
        using var writer = EndianIO.CreateWriter(Endianness.Big);
        writer.Write(0);
        writer.Write(1.5f);
        writer.Write(2.5f);
        writer.Write(3.5f);

        writer.Write(2);
        for (int frame = 0; frame < 2; frame++)
        {
            writer.Write(33f);
            writer.Write(frame / 30f);
        }

        writer.WriteMagic("SKB1");
        writer.Write(0);
        writer.Write((ushort)1);
        writer.Write((ushort)1);
        writer.Write(1);
        writer.Write(0.25f);
        writer.Write(0.5f);
        writer.Write(0.75f);
        writer.Write(Enumerable.Range(1, 16).Select(value => (byte)value).ToArray());
        writer.Write(0f);
        return writer.ToArray();
    }

    private static byte[] CreateCutscene(params Chunk[] chunks)
    {
        byte[][] sectors = [.. chunks.Select((chunk, index) => CreateChunk(chunk, index))];
        int headerSize = 0x50 + 4 * chunks.Length + 4;

        using var writer = EndianIO.CreateWriter(Endianness.Big);
        writer.WriteMagic("CTSN");
        writer.Write(0x12345678u);
        writer.Write(0);
        writer.Write(chunks.Length);
        writer.Write(0);
        writer.Write(sectors.Where((_, index) => index % 2 == 0).Max(sector => sector.Length));
        writer.Write(sectors.Where((_, index) => index % 2 != 0).Select(sector => sector.Length).DefaultIfEmpty().Max());
        writer.Write(headerSize);
        writer.Write(new byte[0x50 - (int)writer.BaseStream.Position]);

        int offset = SectorSize;
        foreach (byte[] sector in sectors)
        {
            writer.Write(offset);
            offset += sector.Length;
        }
        writer.Write(offset);
        writer.Write(new byte[SectorSize - headerSize]);

        foreach (byte[] sector in sectors)
            writer.Write(sector);
        return writer.ToArray();
    }

    private static byte[] CreateChunk(Chunk chunk, int index)
    {
        using var writer = EndianIO.CreateWriter(Endianness.Big);
        writer.Write((float)index);
        writer.Write(index + 1f);
        writer.Write(chunk.EntryCount);
        writer.Write(index);

        foreach (Entry entry in chunk.Entries)
        {
            writer.Write((uint)entry.Type);
            writer.Write(0u);
            writer.Write(entry.Data.Length);
            writer.Write(0);
            writer.Write(entry.Data);
            PadTo(writer, 16);
        }

        PadTo(writer, SectorSize);
        return writer.ToArray();
    }

    private static void PadTo(EndianWriter writer, int alignment)
    {
        while (writer.BaseStream.Position % alignment != 0)
            writer.Write((byte)0);
    }

    private sealed record Entry(CutsceneDataType Type, byte[] Data);

    private sealed record Chunk(int EntryCount, params Entry[] Entries);
}
