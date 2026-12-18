#nullable enable
using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Link = IndustrialPark.Assets.Link;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using Xunit;

namespace IndustrialParkTest;

public class CodecLinkAndEndiannessRoundTripTests
{
    private static Link CreateLink(GameVersion game, ushort recvEvent, ushort sendEvent, uint targetAsset, uint param1, float param2) =>
        new(game)
        {
            EventReceiveID = recvEvent,
            EventSendID = sendEvent,
            TargetAsset = targetAsset,
            Parameter1 = param1,
            FloatParameter2 = param2,
            Parameter3 = 0x13579BDFu,
            FloatParameter4 = -4.5f,
            ArgumentAsset = 0xCAFEBABEu,
            SourceCheckAsset = 0xDEADBEEFu
        };

    private static void AssertLinksEqual(Link[] expected, Link[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].EventReceiveID, actual[i].EventReceiveID);
            Assert.Equal(expected[i].EventSendID, actual[i].EventSendID);
            Assert.Equal(expected[i].TargetAsset, actual[i].TargetAsset);
            Assert.Equal(expected[i].Parameter1, actual[i].Parameter1);
            Assert.Equal(expected[i].Parameter2, actual[i].Parameter2);
            Assert.Equal(expected[i].Parameter3, actual[i].Parameter3);
            Assert.Equal(expected[i].Parameter4, actual[i].Parameter4);
            Assert.Equal(expected[i].ArgumentAsset, actual[i].ArgumentAsset);
            Assert.Equal(expected[i].SourceCheckAsset, actual[i].SourceCheckAsset);
        }
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void AssetCCRV_RoundTripsMultipleLinks(Platform platform)
    {
        const GameVersion game = GameVersion.ROTU;
        Endianness endianness = platform.Endianness();

        var original = new AssetCCRV("TEST_CCRV_LINKS");
        original.SetGame(game);
        original.BaseFlags = 0x001D;
        original.mVersion = 4;
        original.mCameraType = 2;
        original.mFlags.FlagValueInt = 0x000000A5u;
        original.mTransitionType = 1;
        original.mTransitionTime = 1.75f;
        original.mCurveID = 0x10203040u;
        original.mCurveID2 = 0x50607080u;
        original.CurveBeads =
        [
            new CameraCurveBead
            {
                mCurveU = 0.25f,
                mCurveU2 = 0.75f,
                mDistanceAdjust = 2.5f,
                mPitchOffset = -0.5f,
                mTargetRadius = 4.0f,
                mTargetMarginAngle = 0.125f,
                mLeadOffset = 1.0f,
                mYOffset = 0.5f,
                mNearWallAdjust = 0.75f,
                mFarWallAdjust = 1.25f
            }
        ];
        original.Links =
        [
            CreateLink(game, 0x0001, 0x0002, 0x11223344u, 0x01020304u, 1.5f),
            CreateLink(game, 0x0010, 0x0020, 0x55667788u, 0x05060708u, -3.25f)
        ];

        byte[] serialized = original.Serialize(endianness);
        Assert.Equal(8 + 32 + 40 + 2 * Link.sizeOfStruct, serialized.Length);
        Assert.Equal((byte)2, serialized[5]);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        var parsed = Assert.IsType<AssetCCRV>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Equal(original.assetID, parsed.assetID);
        Assert.Equal(original.BaseFlags, parsed.BaseFlags);
        Assert.Equal(original.mVersion, parsed.mVersion);
        Assert.Equal(original.mCameraType, parsed.mCameraType);
        Assert.Equal(original.mFlags.FlagValueInt, parsed.mFlags.FlagValueInt);
        Assert.Equal(original.mTransitionType, parsed.mTransitionType);
        Assert.Equal(original.mTransitionTime, parsed.mTransitionTime);
        Assert.Equal(original.mCurveID, parsed.mCurveID);
        Assert.Equal(original.mCurveID2, parsed.mCurveID2);
        Assert.Single(parsed.CurveBeads);
        Assert.Equal(original.CurveBeads[0].mCurveU, parsed.CurveBeads[0].mCurveU);
        Assert.Equal(original.CurveBeads[0].mFarWallAdjust, parsed.CurveBeads[0].mFarWallAdjust);
        AssertLinksEqual(original.Links, parsed.Links);

        byte[] reserialized = parsed.Serialize(endianness);
        Assert.Equal(serialized, reserialized);
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void AssetCCRV_ZeroLinks_RoundTripsWithoutExtraBytes(Platform platform)
    {
        const GameVersion game = GameVersion.ROTU;
        Endianness endianness = platform.Endianness();

        var original = new AssetCCRV("TEST_CCRV_NOLINKS");
        original.SetGame(game);
        original.Links = [];

        byte[] serialized = original.Serialize(endianness);
        Assert.Equal(8 + 32, serialized.Length);
        Assert.Equal((byte)0, serialized[5]);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        var parsed = Assert.IsType<AssetCCRV>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Empty(parsed.Links);
        Assert.Equal(serialized, parsed.Serialize(endianness));
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void AssetSPLP_RoundTripsMultipleLinks(Platform platform)
    {
        const GameVersion game = GameVersion.Incredibles;
        Endianness endianness = platform.Endianness();

        var original = new AssetSPLP("TEST_SPLP_LINKS");
        original.SetGame(game);
        original.BaseFlags = 0x001D;
        original.Exclusive = true;
        original.Used = 0x4D;
        original.HasHover = true;
        original.UnknownByte = 0x53;
        original.Speed = 12.5f;
        original.HoverTime = 2.25f;
        original.HoverPoint_X = 1.5f;
        original.HoverPoint_Y = -2.5f;
        original.HoverPoint_Z = 3.75f;
        original.SplineID = 0xAABBCCDDu;
        original.ForwardPath = 0x11112222u;
        original.BackwardsPath = 0x33334444u;
        original.ForwardIDs = [0x01010101u, 0x02020202u];
        original.BackwardsIDs = [0x03030303u];
        original.Links =
        [
            CreateLink(game, 0x0003, 0x0004, 0x22334455u, 0x10203040u, 2.5f),
            CreateLink(game, 0x0030, 0x0040, 0x66778899u, 0x50607080u, -6.75f)
        ];

        byte[] serialized = original.Serialize(endianness);
        Assert.Equal(8 + 40 + (2 + 1) * 4 + 2 * Link.sizeOfStruct, serialized.Length);
        Assert.Equal((byte)2, serialized[5]);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        var parsed = Assert.IsType<AssetSPLP>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Equal(original.assetID, parsed.assetID);
        Assert.Equal(original.BaseFlags, parsed.BaseFlags);
        Assert.Equal(original.Exclusive, parsed.Exclusive);
        Assert.Equal(original.Used, parsed.Used);
        Assert.Equal(original.HasHover, parsed.HasHover);
        Assert.Equal(original.UnknownByte, parsed.UnknownByte);
        Assert.Equal(original.Speed, parsed.Speed);
        Assert.Equal(original.HoverTime, parsed.HoverTime);
        Assert.Equal(original.HoverPoint_X, parsed.HoverPoint_X);
        Assert.Equal(original.HoverPoint_Y, parsed.HoverPoint_Y);
        Assert.Equal(original.HoverPoint_Z, parsed.HoverPoint_Z);
        Assert.Equal(original.SplineID, parsed.SplineID);
        Assert.Equal(original.ForwardPath, parsed.ForwardPath);
        Assert.Equal(original.BackwardsPath, parsed.BackwardsPath);
        Assert.Equal(original.ForwardIDs, parsed.ForwardIDs);
        Assert.Equal(original.BackwardsIDs, parsed.BackwardsIDs);
        AssertLinksEqual(original.Links, parsed.Links);

        byte[] reserialized = parsed.Serialize(endianness);
        Assert.Equal(serialized, reserialized);
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void AssetSPLP_ZeroLinks_RoundTripsWithoutExtraBytes(Platform platform)
    {
        const GameVersion game = GameVersion.Incredibles;
        Endianness endianness = platform.Endianness();

        var original = new AssetSPLP("TEST_SPLP_NOLINKS");
        original.SetGame(game);
        original.Links = [];

        byte[] serialized = original.Serialize(endianness);
        Assert.Equal(8 + 40, serialized.Length);
        Assert.Equal((byte)0, serialized[5]);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        var parsed = Assert.IsType<AssetSPLP>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Empty(parsed.Links);
        Assert.Equal(serialized, parsed.Serialize(endianness));
    }

    [Theory]
    [InlineData(Platform.GameCube)]
    [InlineData(Platform.PlayStation2)]
    public void AssetSUBT_RoundTripsBaseFlagsLinesAndLinksWithSymmetricEndianness(Platform platform)
    {
        const GameVersion game = GameVersion.Incredibles;
        Endianness endianness = platform.Endianness();
        const uint assetId = 0x12345678u;
        const ushort baseFlags = 0x1A2B;

        Link[] expectedLinks =
        [
            CreateLink(game, 0x0102, 0x0304, 0x11223344u, 0x55667788u, 1.25f),
            CreateLink(game, 0x0506, 0x0708, 0x99AABBCCu, 0xDDEEFF00u, -7.5f)
        ];

        string[] expectedTexts = ["Hello", "World!"];
        float[] startTimes = [0.5f, 2.25f];
        float[] stopTimes = [1.75f, 4.5f];

        byte[] initialBytes;
        int stringPoolBytes = 0;
        foreach (string text in expectedTexts)
            stringPoolBytes += Encoding.Latin1.GetByteCount(text) + 1;
        int padBytes = (4 - (stringPoolBytes % 4)) % 4;
        ushort expectedByteCount = (ushort)(expectedTexts.Length * 12 + stringPoolBytes + padBytes);

        using (var writer = new EndianBinaryWriter(endianness))
        {
            // BaseAsset header in platform endianness
            writer.Write(assetId);
            writer.Write((byte)0); // BaseAssetType
            writer.Write((byte)expectedLinks.Length);
            writer.Write(baseFlags);

            // Subtitle payload in platform endianness
            writer.Write((ushort)expectedTexts.Length);
            writer.Write(expectedByteCount);

            uint offset = 0;
            for (int i = 0; i < expectedTexts.Length; i++)
            {
                writer.Write(startTimes[i]);
                writer.Write(stopTimes[i]);
                writer.Write(offset);
                offset += (uint)Encoding.Latin1.GetByteCount(expectedTexts[i]) + 1;
            }
            foreach (string text in expectedTexts)
            {
                writer.Write(Encoding.Latin1.GetBytes(text));
                writer.Write((byte)0);
            }
            for (int i = 0; i < padBytes; i++)
                writer.Write((byte)0);

            // Trailing links in platform endianness
            foreach (var link in expectedLinks)
                link.Serialize(LinkType.Normal, writer);

            initialBytes = writer.ToArray();
        }

        var record = new AssetRecord
        {
            AssetID = assetId,
            AssetKind = new AssetKind(AssetType.Subtitles),
            Flags = AssetService.AssetFlagsFromAssetType(new AssetKind(AssetType.Subtitles)),
            AssetName = "TEST_SUBT",
            AssetFileName = "",
            Checksum = 0,
            Data = initialBytes,
            Game = game,
            Platform = platform,
            FileSize = initialBytes.Length
        };

        var parsed = Assert.IsType<AssetSUBT>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Equal(assetId, parsed.assetID);
        Assert.Equal(baseFlags, parsed.BaseFlags);
        Assert.Equal(expectedTexts.Length, parsed.Lines.Length);
        for (int i = 0; i < expectedTexts.Length; i++)
        {
            Assert.Equal(startTimes[i], (float)parsed.Lines[i].StartTime);
            Assert.Equal(stopTimes[i], (float)parsed.Lines[i].StopTime);
            Assert.Equal(expectedTexts[i], parsed.Lines[i].Text);
        }
        AssertLinksEqual(expectedLinks, parsed.Links);

        byte[] reserialized;
        using (var writer = new EndianBinaryWriter(endianness))
        {
            parsed.Serialize(writer);
            Assert.Equal(endianness, writer.endianness);
            reserialized = writer.ToArray();
        }

        Assert.Equal(initialBytes, reserialized);

        int linkTableStart = reserialized.Length - expectedLinks.Length * Link.sizeOfStruct;
        // Verify 4-byte zero padding immediately before trailing links ("Hello\0World!\0" = 13 bytes -> 3 pad bytes)
        Assert.Equal(3, padBytes);
        for (int i = 0; i < padBytes; i++)
            Assert.Equal((byte)0, reserialized[linkTableStart - padBytes + i]);

        // Verify platform-endian header, payload, and link bytes directly on GameCube
        if (platform == Platform.GameCube)
        {
            Assert.Equal(assetId, BinaryPrimitives.ReadUInt32BigEndian(reserialized.AsSpan(0, 4)));
            Assert.Equal(baseFlags, BinaryPrimitives.ReadUInt16BigEndian(reserialized.AsSpan(6, 2)));

            // Payload count (2), full padded byteCount (40), and first line StartTime (0.5f) are big-endian
            Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16BigEndian(reserialized.AsSpan(8, 2)));
            Assert.Equal(expectedByteCount, BinaryPrimitives.ReadUInt16BigEndian(reserialized.AsSpan(10, 2)));
            Assert.Equal(startTimes[0], BinaryPrimitives.ReadSingleBigEndian(reserialized.AsSpan(12, 4)));

            // First link's EventReceiveID (0x0102) at link table start is big-endian
            Assert.Equal((ushort)0x0102, BinaryPrimitives.ReadUInt16BigEndian(reserialized.AsSpan(linkTableStart, 2)));
        }
    }

    [Theory]
    [InlineData(Platform.GameCube)]
    [InlineData(Platform.PlayStation2)]
    public void AssetSUBT_RoundTripsLatin1NonAsciiCharactersAndMatchesEvilHop(Platform platform)
    {
        const GameVersion game = GameVersion.Incredibles;
        Endianness endianness = platform.Endianness();

        var evilSubtitles = new SubtitlesAsset
        {
            Id = new AssetId(0x23456789u),
            Name = "TEST_SUBT_LATIN1",
            IsEnabled = true
        };
        evilSubtitles.Lines.Add(new SubtitlesAsset.Line
        {
            StartTime = 0.25f,
            StopTime = 1.5f,
            Text = "Café naïve"
        });
        evilSubtitles.Lines.Add(new SubtitlesAsset.Line
        {
            StartTime = 2.0f,
            StopTime = 4.25f,
            Text = "¡Hola, señor! «100°»"
        });

        var profile = Serializer.Create(game, platform).Profile;
        byte[] evilBytes = AssetCodec.Write(evilSubtitles, profile);

        var record = new AssetRecord
        {
            AssetID = evilSubtitles.Id.Value,
            AssetKind = new AssetKind(AssetType.Subtitles),
            Flags = AssetService.AssetFlagsFromAssetType(new AssetKind(AssetType.Subtitles)),
            AssetName = evilSubtitles.Name,
            AssetFileName = "",
            Checksum = 0,
            Data = evilBytes,
            Game = game,
            Platform = platform,
            FileSize = evilBytes.Length
        };

        var parsed = Assert.IsType<AssetSUBT>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.Equal(2, parsed.Lines.Length);
        Assert.Equal("Café naïve", parsed.Lines[0].Text);
        Assert.Equal("¡Hola, señor! «100°»", parsed.Lines[1].Text);

        byte[] reserialized = parsed.Serialize(endianness);
        Assert.Equal(evilBytes, reserialized);
    }

    [Theory]
    [InlineData(Platform.GameCube, false)]
    [InlineData(Platform.GameCube, true)]
    [InlineData(Platform.PlayStation2, false)]
    [InlineData(Platform.PlayStation2, true)]
    public void AssetSUBT_RoundTripsZeroLineSubtitlesWithAndWithoutLinks(Platform platform, bool includeLinks)
    {
        const GameVersion game = GameVersion.Incredibles;
        Endianness endianness = platform.Endianness();
        const uint assetId = 0x3456789Au;
        Link[] expectedLinks = includeLinks
            ? [CreateLink(game, 0x0102, 0x0304, 0x11223344u, 0x55667788u, 2.5f)]
            : [];

        byte[] initialBytes;
        using (var writer = new EndianBinaryWriter(endianness))
        {
            writer.Write(assetId);
            writer.Write((byte)0);
            writer.Write((byte)expectedLinks.Length);
            writer.Write((ushort)0x001D);
            writer.Write((ushort)0); // count
            writer.Write((ushort)0); // byteCount
            foreach (var link in expectedLinks)
                link.Serialize(LinkType.Normal, writer);
            initialBytes = writer.ToArray();
        }

        Assert.Equal(12 + expectedLinks.Length * Link.sizeOfStruct, initialBytes.Length);

        var record = new AssetRecord
        {
            AssetID = assetId,
            AssetKind = new AssetKind(AssetType.Subtitles),
            Flags = AssetService.AssetFlagsFromAssetType(new AssetKind(AssetType.Subtitles)),
            AssetName = "TEST_SUBT_EMPTY",
            AssetFileName = "",
            Checksum = 0,
            Data = initialBytes,
            Game = game,
            Platform = platform,
            FileSize = initialBytes.Length
        };

        var parsed = Assert.IsType<AssetSUBT>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.Empty(parsed.Lines);
        AssertLinksEqual(expectedLinks, parsed.Links);

        byte[] reserialized = parsed.Serialize(endianness);
        Assert.Equal(initialBytes, reserialized);
    }

    [Theory]
    [InlineData(Platform.GameCube, "abc", 16, 0)] // "abc\0" = 4 bytes (already 4-byte aligned, no extra pad)
    [InlineData(Platform.PlayStation2, "abc", 16, 0)]
    [InlineData(Platform.GameCube, "a", 16, 2)]   // "a\0" = 2 bytes -> 2 zero pad bytes
    [InlineData(Platform.PlayStation2, "a", 16, 2)]
    public void AssetSUBT_HandlesAlignedAndUnalignedStringPoolsWithoutExtraPadding(
        Platform platform,
        string text,
        ushort expectedByteCount,
        int expectedPadBytes)
    {
        const GameVersion game = GameVersion.Incredibles;
        Endianness endianness = platform.Endianness();

        var evilSubtitles = new SubtitlesAsset
        {
            Id = new AssetId(0x456789ABu),
            Name = "TEST_SUBT_ALIGN",
            IsEnabled = true
        };
        evilSubtitles.Lines.Add(new SubtitlesAsset.Line
        {
            StartTime = 1.0f,
            StopTime = 2.0f,
            Text = text
        });

        var profile = Serializer.Create(game, platform).Profile;
        byte[] evilBytes = AssetCodec.Write(evilSubtitles, profile);

        var record = new AssetRecord
        {
            AssetID = evilSubtitles.Id.Value,
            AssetKind = new AssetKind(AssetType.Subtitles),
            Flags = AssetService.AssetFlagsFromAssetType(new AssetKind(AssetType.Subtitles)),
            AssetName = evilSubtitles.Name,
            AssetFileName = "",
            Checksum = 0,
            Data = evilBytes,
            Game = game,
            Platform = platform,
            FileSize = evilBytes.Length
        };

        var parsed = Assert.IsType<AssetSUBT>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.Single(parsed.Lines);
        Assert.Equal(text, parsed.Lines[0].Text);

        byte[] reserialized = parsed.Serialize(endianness);
        Assert.Equal(evilBytes, reserialized);
        Assert.Equal(12 + expectedByteCount, reserialized.Length);

        ushort actualByteCount = platform == Platform.GameCube
            ? BinaryPrimitives.ReadUInt16BigEndian(reserialized.AsSpan(10, 2))
            : BinaryPrimitives.ReadUInt16LittleEndian(reserialized.AsSpan(10, 2));
        Assert.Equal(expectedByteCount, actualByteCount);

        for (int i = 0; i < expectedPadBytes; i++)
            Assert.Equal((byte)0, reserialized[reserialized.Length - expectedPadBytes + i]);
    }

    [Theory]
    [InlineData(Platform.GameCube)]
    [InlineData(Platform.PlayStation2)]
    public void AssetSUBT_RejectsByteCountSmallerThanDescriptorTable(Platform platform)
    {
        Endianness endianness = platform.Endianness();
        byte[] invalidBytes;
        using (var writer = new EndianBinaryWriter(endianness))
        {
            writer.Write(0x56789ABCu);
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)0x001D);
            writer.Write((ushort)2);  // count = 2 (requires at least 24 descriptor bytes)
            writer.Write((ushort)12); // invalid byteCount < count * 12
            invalidBytes = writer.ToArray();
        }

        var record = new AssetRecord
        {
            AssetID = 0x56789ABCu,
            AssetKind = new AssetKind(AssetType.Subtitles),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "BAD_SUBT_BYTECOUNT",
            Data = invalidBytes,
            Game = GameVersion.Incredibles,
            Platform = platform,
            FileSize = invalidBytes.Length
        };
        var asset = AssetService.ConvertRecordToAsset(record, testBuild: false, out var error);
        Assert.Equal(ErrorReason.ParseException, error.reason);
        Assert.IsType<AssetGeneric>(asset);
    }

    [Theory]
    [InlineData(Platform.GameCube)]
    [InlineData(Platform.PlayStation2)]
    public void AssetSUBT_RejectsUnterminatedSubtitleString(Platform platform)
    {
        Endianness endianness = platform.Endianness();
        byte[] invalidBytes;
        using (var writer = new EndianBinaryWriter(endianness))
        {
            writer.Write(0x6789ABCDu);
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)0x001D);
            writer.Write((ushort)1);  // count = 1
            writer.Write((ushort)16); // byteCount = 12 descriptor + 4 string bytes
            writer.Write(0.5f);
            writer.Write(1.5f);
            writer.Write(0u);
            writer.Write(Encoding.Latin1.GetBytes("ABCD")); // no null terminator within budget
            invalidBytes = writer.ToArray();
        }

        var record = new AssetRecord
        {
            AssetID = 0x6789ABCDu,
            AssetKind = new AssetKind(AssetType.Subtitles),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "BAD_SUBT_UNTERM",
            Data = invalidBytes,
            Game = GameVersion.Incredibles,
            Platform = platform,
            FileSize = invalidBytes.Length
        };
        var asset = AssetService.ConvertRecordToAsset(record, testBuild: false, out var error);
        Assert.Equal(ErrorReason.ParseException, error.reason);
        Assert.IsType<AssetGeneric>(asset);
    }
}
