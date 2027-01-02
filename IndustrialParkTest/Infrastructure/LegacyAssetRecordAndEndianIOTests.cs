#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using Xunit;
using IndustrialPark.Other;
using Endianness = IndustrialPark.Other.Endianness;

namespace IndustrialParkTest.Infrastructure;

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
    public void TextAsset_RoundTrips_Latin1Text_ViaAssetRecord(Platform platform)
    {
        // EvilHop TextAsset encodes strings as ISO-8859-1 (Latin-1); Windows-1252 EndianReader/EndianWriter
        // I/O is covered separately by EndianIOExtensions_MatchesLegacyEndianBinaryReaderWriter_Parity.
        const string sampleText = "Caf\u00e9 \u00a3 \u00f1 \u00df Ready!";
        var originalHost = LogicAssetHostTestFixtures.CreateTextHost("TEXT_TEST", sampleText, GameVersion.BFBB, platform);
        AssetRecord record = originalHost.ToAssetRecord();
        AssetHost parsed = AssetHost.FromRecord(record, preferEvilHop: true);

        var textAsset = Assert.IsType<EvilHop.Assets.TextAsset>(parsed.EvilHopAsset);
        Assert.Equal(sampleText, textAsset.Text);
        Assert.Equal(record.Data, parsed.ToAssetRecord().Data);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.ROTU, Platform.PlayStation2)]
    [InlineData(GameVersion.ROTU, Platform.GameCube)]
    public void PortalAsset_RoundTrips_DestinationLevelEndianness_ViaAssetRecord(GameVersion game, Platform platform)
    {
        var portal = new EvilHop.Assets.PortalAsset
        {
            Id = new EvilHop.Common.AssetId(new AssetID("PORT_TEST")),
            Name = "PORT_TEST",
            CameraId = new EvilHop.Common.AssetId(0x11223344u),
            MarkerId = new EvilHop.Common.AssetId(0x55667788u),
            Angle = 90.0f,
            SceneId = "HB01"
        };

        var originalHost = AssetHost.FromEvilHop(portal, game, platform);
        AssetRecord record = originalHost.ToAssetRecord(game, platform);
        AssetHost parsedHost = AssetHost.FromRecord(record, preferEvilHop: true);

        Assert.True(parsedHost.IsEvilHopBacked);
        Assert.Null(parsedHost.LoadDiagnostic);
        var portAsset = Assert.IsType<EvilHop.Assets.PortalAsset>(parsedHost.EvilHopAsset);
        Assert.Equal("HB01", portAsset.SceneId);
        Assert.Equal(0x11223344u, portAsset.CameraId.Value);
        Assert.Equal(0x55667788u, portAsset.MarkerId.Value);
        Assert.Equal(90.0f, portAsset.Angle);
        Assert.Equal(record.Data, parsedHost.ToAssetRecord(game, platform).Data);
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void FlyAsset_RoundTrips_LittleEndianFrames_OnBothPlatforms(Platform platform)
    {
        var host = LogicAssetHostTestFixtures.CreateFlyHost(
            "FLY_TEST",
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
            ],
            GameVersion.BFBB,
            platform);

        AssetRecord record = host.ToAssetRecord(GameVersion.BFBB, platform);
        AssetHost parsedHost = Archive.CreateAssetHostForStorage(record, GameVersion.BFBB, platform, testBuild: true, out AssetError error);

        Assert.Equal(ErrorReason.NoError, error.reason);
        var flyAsset = Assert.IsType<EvilHop.Assets.FlyAsset>(parsedHost.EvilHopAsset);
        FlyFrame[] frames = IndustrialPark.AssetEditors.FlyFrameHostCodec.GetFrames(parsedHost);
        Assert.Single(frames);
        Assert.Equal(1, frames[0].FrameNumber);
        Assert.Equal(10.5f, (float)frames[0].CameraPosition.X);
        Assert.Equal(50.0f, (float)frames[0].Focal);
        Assert.Equal(record.Data, parsedHost.ToAssetRecord(GameVersion.BFBB, platform).Data);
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
}

file static class LegacyWriterTestExtensions
{
    public static void WriteRawOrLegacy(this EndianBinaryWriter writer, string value) => writer.Write(value);
}
