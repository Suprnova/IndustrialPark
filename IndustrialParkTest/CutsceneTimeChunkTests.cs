#nullable enable
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Xunit;
using Endianness = IndustrialPark.Endianness;

namespace IndustrialParkTest;

public class CutsceneTimeChunkTests
{
    private const int HeaderSize = 0x58;
    private const int ChunkOffset = 0x800;
    private const int CutsceneSize = 0x1000;
    private const int FlyFrameSize = 64;

    [Fact]
    public void AssetCSN_BFBBTimeChunkCamera_ReadsFlyFramesAndRoundTripsExactly()
    {
        // Arrange
        byte[] expected = CreateCutscene();
        var record = new AssetRecord
        {
            AssetID = 0x12345678u,
            AssetKind = new AssetKind(AssetType.Cutscene),
            Flags = AssetFlags.SourceFile,
            AssetName = "BFBB_GC_CAM_CSN",
            Data = expected,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube,
            FileSize = expected.Length
        };

        // Act
        Asset asset = AssetService.ConvertRecordToAsset(record, testBuild: true, out var error);

        // Assert
        Assert.Equal(ErrorReason.NoError, error.reason);
        var csn = Assert.IsType<AssetCSN>(asset);
        var chunk = Assert.Single(csn.TimeChunks);
        var camera = Assert.IsType<CutsceneDataCamera>(Assert.Single(chunk.CutsceneData).Data);
        Assert.Equal(2, camera.Frames.Length);
        Assert.Equal(expected, csn.Serialize(Endianness.Big));
    }

    private static byte[] CreateCutscene()
    {
        using var writer = EndianIO.CreateWriter(Endianness.Big);

        writer.WriteMagic("CTSN");
        writer.Write(0x12345678u);
        writer.Write(0);
        writer.Write(1);
        writer.Write(0);
        writer.Write(CutsceneSize - ChunkOffset);
        writer.Write(0);
        writer.Write(HeaderSize);
        writer.Write(new byte[0x50 - (int)writer.BaseStream.Position]);
        writer.Write(ChunkOffset);
        writer.Write(CutsceneSize);
        writer.Write(new byte[ChunkOffset - HeaderSize]);

        writer.Write(0f);
        writer.Write(1f);
        writer.Write(1);
        writer.Write(0);

        writer.Write((uint)CutsceneDataType.Camera);
        writer.Write(0u);
        writer.Write(4 + 2 * FlyFrameSize);
        writer.Write(0);

        writer.Write(2);
        for (int frame = 0; frame < 2; frame++)
        {
            writer.Write(frame);
            for (int value = 1; value < FlyFrameSize / 4; value++)
                writer.Write(frame + value / 4f);
        }

        writer.Write(new byte[CutsceneSize - (int)writer.BaseStream.Position]);
        return writer.ToArray();
    }
}
