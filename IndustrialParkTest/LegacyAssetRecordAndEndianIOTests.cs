#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Mappers;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using Xunit;
using Endianness = IndustrialPark.Endianness;

namespace IndustrialParkTest;

public class LegacyAssetRecordAndEndianIOTests
{
    private static readonly Encoding Encoding1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    [Theory]
    [InlineData(Endianness.Little)]
    [InlineData(Endianness.Big)]
    public void EndianIOExtensions_MatchesLegacyEndianBinaryReaderWriter_Parity(Endianness endianness)
    {
        const string sampleText = "Caf\u00e9 \u20ac \u00f1 \u2014 100%";
        var color = new AssetColor(0x11, 0x22, 0x33, 0x44);

        byte[] legacyBytes;
        using (var legacyWriter = new EndianBinaryWriter(endianness))
        {
            legacyWriter.Write(0x12345678u);
            legacyWriter.Write((short)-1234);
            legacyWriter.Write((ushort)0xBEEF);
            legacyWriter.Write(3.25f);
            legacyWriter.Write(color);
            legacyWriter.WriteMagic("PORT");
            legacyWriter.WritePaddedString("HELLO", 8);
            legacyWriter.WriteRawOrLegacy(sampleText);
            legacyWriter.WritePadding(0, 1, [0xAA, 0xBB, 0xCC]);
            legacyBytes = legacyWriter.ToArray();
        }

        byte[] newBytes;
        using (var writer = EndianIO.CreateWriter(endianness))
        {
            writer.Write(0x12345678u);
            writer.Write((short)-1234);
            writer.Write((ushort)0xBEEF);
            writer.Write(3.25f);
            writer.WriteColor(color);
            writer.WriteMagic("PORT");
            writer.WritePaddedString("HELLO", 8);
            writer.WriteRawString(sampleText);
            writer.WritePadding(0, 1, [0xAA, 0xBB, 0xCC]);
            newBytes = writer.ToArray();
        }

        Assert.Equal(legacyBytes, newBytes);

        // Verify WriteRawString wrote raw Windows-1252 bytes, not 7-bit length-prefixed UTF-8.
        byte[] expected1252 = Encoding1252.GetBytes(sampleText);
        using var reader = EndianIO.CreateReader(newBytes, endianness);
        Assert.False(reader.IsEndOfStream());
        Assert.Equal(0x12345678u, reader.PeekUInt32());
        Assert.Equal(0x12345678u, reader.ReadUInt32());
        Assert.Equal((short)-1234, reader.ReadInt16());
        Assert.Equal((ushort)0xBEEF, reader.ReadUInt16());
        Assert.Equal(3.25f, reader.ReadSingle());
        AssetColor readColor = reader.ReadColor();
        Assert.Equal(color.R, readColor.R);
        Assert.Equal(color.G, readColor.G);
        Assert.Equal(color.B, readColor.B);
        Assert.Equal(color.A, readColor.A);

        byte[] magicBytes = reader.ReadBytes(4);
        string magic = Encoding.ASCII.GetString(endianness == Endianness.Little ? magicBytes : magicBytes.Reverse().ToArray());
        Assert.Equal("PORT", magic);

        Assert.Equal("HELLO\0\0\0", reader.ReadString(8));
        Assert.Equal(sampleText, reader.ReadString(expected1252.Length));

        byte[] padding = reader.ReadPadding(0, newBytes.Length);
        Assert.Equal((4 - (int)(newBytes.Length - padding.Length) % 4) % 4, padding.Length);
        Assert.True(reader.IsEndOfStream());
    }

    [Fact]
    public void WithEndianness_LeavesUnderlyingStreamOpen_AndSwitchesByteOrder()
    {
        byte[] bytes;
        using (var writer = EndianIO.CreateWriter(Endianness.Big))
        {
            writer.Write(0x01020304u);
            using (var leWriter = writer.WithEndianness(Endianness.Little))
            {
                leWriter.Write(0x05060708u);
            }
            writer.Write(0x090A0B0Cu);
            bytes = writer.ToArray();
        }

        Assert.Equal(
            [0x01, 0x02, 0x03, 0x04, 0x08, 0x07, 0x06, 0x05, 0x09, 0x0A, 0x0B, 0x0C],
            bytes);

        using var reader = EndianIO.CreateReader(bytes, Endianness.Big);
        Assert.Equal(0x01020304u, reader.ReadUInt32());
        using (var leReader = reader.WithEndianness(Endianness.Little))
        {
            Assert.Equal(0x05060708u, leReader.ReadUInt32());
        }
        Assert.Equal(0x090A0B0Cu, reader.ReadUInt32());
        Assert.True(reader.IsEndOfStream());
    }

    [Fact]
    public void ReadCount_ThrowsInvalidDataException_OnNegativeCount()
    {
        byte[] negativeBytes;
        using (var writer = EndianIO.CreateWriter(Endianness.Little))
        {
            writer.Write(-1);
            negativeBytes = writer.ToArray();
        }

        using var reader = EndianIO.CreateReader(negativeBytes, Endianness.Little);
        Assert.Throws<InvalidDataException>(() => reader.ReadCount());
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void AssetTEXT_RoundTrips_Windows1252Text_ViaAssetRecord(Platform platform)
    {
        var original = new AssetTEXT("TEXT_TEST")
        {
            Text = "Caf\u00e9 \u20ac \u00f1 \u2014 Ready!"
        };
        original.SetGame(GameVersion.BFBB);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        Asset parsed = AssetService.ConvertRecordToAsset(record, testBuild: true, out AssetError error);

        Assert.Equal(ErrorReason.NoError, error.reason);
        var textAsset = Assert.IsType<AssetTEXT>(parsed);
        Assert.Equal(original.Text, textAsset.Text);
        Assert.Equal(record.Data, textAsset.Serialize(platform.Endianness()));
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.ROTU, Platform.PlayStation2)]
    [InlineData(GameVersion.ROTU, Platform.GameCube)]
    public void AssetPORT_RoundTrips_DestinationLevelEndianness_ViaAssetRecord(GameVersion game, Platform platform)
    {
        var original = new AssetPORT("PORT_TEST")
        {
            Camera = 0x11223344u,
            DestinationMarker = 0x55667788u,
            Rotation = 90.0f,
            DestinationLevel = "HB01"
        };
        original.SetGame(game);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        Asset parsed = AssetService.ConvertRecordToAsset(record, testBuild: true, out AssetError error);

        Assert.Equal(ErrorReason.NoError, error.reason);
        var portAsset = Assert.IsType<AssetPORT>(parsed);
        Assert.Equal("HB01", portAsset.DestinationLevel);
        Assert.Equal(0x11223344u, (uint)portAsset.Camera);
        Assert.Equal(0x55667788u, (uint)portAsset.DestinationMarker);
        Assert.Equal(90.0f, (float)portAsset.Rotation);
        Assert.Equal(record.Data, portAsset.Serialize(platform.Endianness()));
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void AssetFLY_RoundTrips_LittleEndianFrames_OnBothPlatforms(Platform platform)
    {
        var original = new AssetFLY("FLY_TEST")
        {
            Frames =
            [
                new FlyFrame
                {
                    FrameNumber = 1,
                    CameraNormalizedRight = new WireVector(1, 0, 0),
                    CameraNormalizedUp = new WireVector(0, 1, 0),
                    CameraNormalizedBackward = new WireVector(0, 0, 1),
                    CameraPosition = new WireVector(10.5f, -2.25f, 3.75f),
                    ApertureX = 1.25f,
                    ApertureY = 0.75f,
                    Focal = 50.0f
                }
            ]
        };
        original.SetGame(GameVersion.BFBB);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        Asset parsed = AssetService.ConvertRecordToAsset(record, testBuild: true, out AssetError error);

        Assert.Equal(ErrorReason.NoError, error.reason);
        var flyAsset = Assert.IsType<AssetFLY>(parsed);
        Assert.Single(flyAsset.Frames);
        Assert.Equal(1, flyAsset.Frames[0].FrameNumber);
        Assert.Equal(10.5f, (float)flyAsset.Frames[0].CameraPosition.X);
        Assert.Equal(50.0f, (float)flyAsset.Frames[0].Focal);
        Assert.Equal(record.Data, flyAsset.Serialize(platform.Endianness()));
    }

    [Fact]
    public void AssetSound_EmptyGameCubeIncredibles_PreservesPlatformFromAssetRecord()
    {
        var record = new AssetRecord(
            "EMPTY_GCN_SND",
            new AssetKind(AssetType.Sound),
            AssetFlags.None,
            [],
            GameVersion.Incredibles,
            Platform.GameCube);

        Asset parsed = AssetService.ConvertRecordToAsset(record, testBuild: true, out AssetError error);

        Assert.Equal(ErrorReason.NoError, error.reason);
        var soundAsset = Assert.IsType<AssetSound>(parsed);
        Assert.Contains("GameCube FSB3", soundAsset.AssetInfo);
        Assert.Empty(soundAsset.Data);
    }

    [Fact]
    public void AssetService_ConvertRecordToAsset_NullData_ReturnsNoDataAndAssetGeneric()
    {
        var record = new AssetRecord
        {
            AssetID = new AssetID("NULL_DATA_ASSET"),
            AssetKind = new AssetKind(AssetType.Counter),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "NULL_DATA_ASSET",
            AssetFileName = "",
            Data = null!,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };

        Asset parsed = AssetService.ConvertRecordToAsset(record, testBuild: false, out AssetError error);

        Assert.Equal(ErrorReason.NoData, error.reason);
        var generic = Assert.IsType<AssetGeneric>(parsed);
        Assert.Empty(generic.Data);
    }

    [Fact]
    public void AssetService_ConvertHeaderToAsset_BridgeMatchesConvertRecordToAsset()
    {
        var original = new AssetTEXT("BRIDGE_TEXT") { Text = "Bridge parity check" };
        original.SetGame(GameVersion.BFBB);

        var ahdr = original.BuildAHDR(Platform.GameCube);
        Asset fromHeader = AssetService.ConvertHeaderToAsset(ahdr, testBuild: true, out AssetError error);

        Assert.Equal(ErrorReason.NoError, error.reason);
        var parsed = Assert.IsType<AssetTEXT>(fromHeader);
        Assert.Equal(original.Text, parsed.Text);
    }
}

file static class LegacyWriterTestExtensions
{
    public static void WriteRawOrLegacy(this EndianBinaryWriter writer, string value) => writer.Write(value);
}
