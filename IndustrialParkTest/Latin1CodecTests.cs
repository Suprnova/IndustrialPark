using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Linq;
using System.Text;
using Xunit;

namespace IndustrialParkTest;

public class Latin1CodecTests
{
    [Theory]
    [InlineData(AssetType.Sound)]
    [InlineData(AssetType.StreamingSound)]
    public void EvilHopSoundInfoAdapterPs2RoundTripsLatin1TrackName(AssetType assetType)
    {
        const uint soundId = 0x12345678u;
        const string latin1Track = "v\u0080\u009F\u00A9\u00C0\u00E9\u00FE\u00FF";
        byte[] expectedNameBytes = Encoding.Latin1.GetBytes(latin1Track.PadRight(16, '\0'));

        var vag = new SoundInfoAsset.VagHeader
        {
            Magic = 0x70474156u, // "VAGp"
            Version = 3,
            SoundAssetId = new AssetId(soundId),
            DataSize = 0x400,
            SampleRate = 44100
        };
        vag.Unknown.Clear();
        for (int i = 0; i < 12; i++)
            vag.Unknown.Add(0);
        vag.Name.Clear();
        foreach (byte b in expectedNameBytes)
            vag.Name.Add(b);

        var soundInfo = new SoundInfoAsset();
        if (assetType == AssetType.Sound)
            soundInfo.Effects.Add(vag);
        else
            soundInfo.Streams.Add(vag);

        var legacy = EvilHopSoundInfoAdapter.GetPs2Entry(soundInfo, soundId, assetType);
        Assert.Equal(latin1Track, legacy.TrackName);

        const string updatedTrack = "\u0080\u00A0\u00C9\u00E0\u00EF\u00F8\u00FF_16b";
        legacy.TrackName = updatedTrack;
        EvilHopSoundInfoAdapter.SetPs2Entry(soundInfo, legacy, assetType);

        var list = assetType == AssetType.Sound ? soundInfo.Effects : soundInfo.Streams;
        var updatedVag = Assert.IsType<SoundInfoAsset.VagHeader>(Assert.Single(list));
        Assert.Equal(16, updatedVag.Name.Count);
        Assert.Equal(Encoding.Latin1.GetBytes(updatedTrack.PadRight(16, '\0')), updatedVag.Name.ToArray());

        var reloaded = EvilHopSoundInfoAdapter.GetPs2Entry(soundInfo, soundId, assetType);
        Assert.Equal(updatedTrack, reloaded.TrackName);

        Assert.True(EvilHopSoundInfoAdapter.TryGetHeaderBytes(
            soundInfo,
            GameVersion.BFBB,
            Platform.PlayStation2,
            soundId,
            assetType,
            out byte[] headerBytes));
        Assert.Equal(EntrySoundInfo_PS2.StructSize, headerBytes.Length);
        Assert.Equal(Encoding.Latin1.GetBytes(updatedTrack.PadRight(16, '\0')), headerBytes[32..48]);
    }

    [Fact]
    public void EvilHopSoundInfoAdapterPs2HandlesNullOverlongAndNonLatin1TrackNames()
    {
        const uint soundId = 0xAABBCCDDu;
        var soundInfo = new SoundInfoAsset();
        soundInfo.Effects.Add(new SoundInfoAsset.VagHeader
        {
            Magic = 0x70474156u,
            SoundAssetId = new AssetId(soundId)
        });

        // Null TrackName -> 16 zero bytes, reads back as empty string.
        EvilHopSoundInfoAdapter.SetPs2Entry(soundInfo, new EntrySoundInfo_PS2
        {
            SoundAssetID = soundId,
            TrackName = null
        }, AssetType.Sound);

        var nullVag = Assert.IsType<SoundInfoAsset.VagHeader>(Assert.Single(soundInfo.Effects));
        Assert.Equal(16, nullVag.Name.Count);
        Assert.All(nullVag.Name, b => Assert.Equal((byte)0, b));
        Assert.Equal("", EvilHopSoundInfoAdapter.GetPs2Entry(soundInfo, soundId, AssetType.Sound).TrackName);

        // Overlong (>16 chars) Latin-1 TrackName -> clamped to 16 bytes.
        const string overlong = "\u0080\u0081\u0082\u0083\u0084\u0085\u0086\u0087\u0088\u0089\u008A\u008B\u008C\u008D\u008E\u008FEXTRA";
        EvilHopSoundInfoAdapter.SetPs2Entry(soundInfo, new EntrySoundInfo_PS2
        {
            SoundAssetID = soundId,
            TrackName = overlong
        }, AssetType.Sound);

        var overlongVag = Assert.IsType<SoundInfoAsset.VagHeader>(Assert.Single(soundInfo.Effects));
        Assert.Equal(16, overlongVag.Name.Count);
        Assert.Equal(overlong[..16], EvilHopSoundInfoAdapter.GetPs2Entry(soundInfo, soundId, AssetType.Sound).TrackName);

        // Non-Latin-1 Unicode (> 0xFF) -> mapped to '?' (0x3F) without overflowing 16 bytes.
        EvilHopSoundInfoAdapter.SetPs2Entry(soundInfo, new EntrySoundInfo_PS2
        {
            SoundAssetID = soundId,
            TrackName = "A\u20AC\u3042\u00E9"
        }, AssetType.Sound);

        var unicodeVag = Assert.IsType<SoundInfoAsset.VagHeader>(Assert.Single(soundInfo.Effects));
        Assert.Equal(16, unicodeVag.Name.Count);
        Assert.Equal("A??\u00E9", EvilHopSoundInfoAdapter.GetPs2Entry(soundInfo, soundId, AssetType.Sound).TrackName);
    }

    [Theory]
    [InlineData("ASCII_TRACK_01")]
    [InlineData("\u0080\u009F\u00A0\u00C9\u00E9\u00FE\u00FF")]
    [InlineData("\u00F0\u00F1\u00F2\u00F3\u00F4\u00F5\u00F6\u00F7\u00F8\u00F9\u00FA\u00FB\u00FC\u00FD\u00FE\u00FF")]
    public void EntrySoundInfoPs2RoundTripsLatin1AndAsciiTrackNames(string trackName)
    {
        var entry = new EntrySoundInfo_PS2
        {
            Version = 3,
            SoundAssetID = 0x11223344u,
            DataSize = 0x200,
            SampleRate = 22050,
            StreamInterleaveSize = 0x1000,
            StreamInterleaveCount = 2,
            reserved2 = 0,
            TrackName = trackName
        };

        byte[] serialized = entry.Serialize();
        Assert.Equal(EntrySoundInfo_PS2.StructSize, serialized.Length);
        Assert.Equal(Encoding.Latin1.GetBytes(trackName.PadRight(16, '\0')), serialized[32..48]);

        var restored = new EntrySoundInfo_PS2(serialized);
        Assert.Equal(trackName, restored.TrackName);
        Assert.Equal(entry.SoundAssetID, restored.SoundAssetID);
        Assert.Equal(entry.SampleRate, restored.SampleRate);
    }

    [Fact]
    public void EntrySoundInfoPs2ClampsNullOverlongAndNonLatin1TrackNamesTo48ByteStructSize()
    {
        // Null TrackName writes 16 zero bytes and maintains StructSize = 48.
        var nullEntry = new EntrySoundInfo_PS2 { SoundAssetID = 1u, TrackName = null };
        byte[] nullBytes = nullEntry.Serialize();
        Assert.Equal(EntrySoundInfo_PS2.StructSize, nullBytes.Length);
        Assert.All(nullBytes[32..48], b => Assert.Equal((byte)0, b));
        Assert.Equal("", new EntrySoundInfo_PS2(nullBytes).TrackName);

        // Overlong TrackName (>16 chars) clamps to 16 bytes and maintains StructSize = 48.
        const string overlong = "0123456789\u00C0\u00C9\u00E0\u00E9\u00FE\u00FF_OVERFLOW";
        var longEntry = new EntrySoundInfo_PS2 { SoundAssetID = 2u, TrackName = overlong };
        byte[] longBytes = longEntry.Serialize();
        Assert.Equal(EntrySoundInfo_PS2.StructSize, longBytes.Length);
        Assert.Equal(Encoding.Latin1.GetBytes(overlong[..16]), longBytes[32..48]);
        Assert.Equal(overlong[..16], new EntrySoundInfo_PS2(longBytes).TrackName);

        // Non-Latin-1 Unicode (> 0xFF) maps to '?' without overflowing 16 bytes.
        var unicodeEntry = new EntrySoundInfo_PS2 { SoundAssetID = 3u, TrackName = "X\u20AC\u3042\u00FF" };
        byte[] unicodeBytes = unicodeEntry.Serialize();
        Assert.Equal(EntrySoundInfo_PS2.StructSize, unicodeBytes.Length);
        Assert.Equal("X??\u00FF", new EntrySoundInfo_PS2(unicodeBytes).TrackName);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, "HB01", false)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, "HB01", true)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, "\u0080\u00C0\u00E9\u00FF", false)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, "\u0080\u00C0\u00E9\u00FF", true)]
    [InlineData(GameVersion.Incredibles, Platform.PlayStation2, "\u00A9\u00DF\u00F1\u00FE", true)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, "\u00A9\u00DF\u00F1\u00FE", false)]
    public void AssetPortRoundTripsAsciiAndLatin1DestinationLevelWithExpectedByteOrder(
        GameVersion game,
        Platform platform,
        string destinationLevel,
        bool expectedBackwards)
    {
        var endianness = platform.Endianness();
        Assert.Equal(expectedBackwards, AssetPORT.DestinationLevelIsBackwards(game, endianness));

        var portal = new AssetPORT("LATIN1_PORT")
        {
            Camera = 0x11111111u,
            DestinationMarker = 0x22222222u,
            Rotation = 1.5f,
            DestinationLevel = destinationLevel
        };
        portal.SetGame(game);

        byte[] serialized = portal.Serialize(endianness);

        // BaseAsset header (8 bytes) + Camera (4) + DestinationMarker (4) + Rotation (4) = offset 20.
        byte[] rawLevelBytes = serialized[20..24];
        byte[] expectedWireBytes = Encoding.Latin1.GetBytes(destinationLevel);
        if (expectedBackwards)
            Array.Reverse(expectedWireBytes);
        Assert.Equal(expectedWireBytes, rawLevelBytes);

        var record = new AssetRecord
        {
            AssetID = portal.assetID,
            AssetKind = new AssetKind(AssetType.Portal),
            Flags = AssetFlags.SourceVirtual,
            AssetName = portal.assetName,
            Data = serialized,
            Game = game,
            Platform = platform,
            FileSize = serialized.Length
        };

        var restored = Assert.IsType<AssetPORT>(AssetService.ConvertRecordToAsset(record, testBuild: false, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Equal(destinationLevel, restored.DestinationLevel);
        Assert.Equal(portal.Camera, restored.Camera);
        Assert.Equal(portal.DestinationMarker, restored.DestinationMarker);
        Assert.Equal(portal.Rotation, restored.Rotation);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ABC")]
    [InlineData("ABCDE")]
    [InlineData("\u0100ABC")]
    [InlineData("AB\u017F0")]
    [InlineData("A\u20AC01")]
    [InlineData("01\u3042Z")]
    public void AssetPortDestinationLevelRejectsNullWrongLengthAndCharsAbove0xFF(string invalidValue)
    {
        var portal = new AssetPORT("INVALID_PORT");

        Assert.Throws<ArgumentException>(() => { portal.DestinationLevel = invalidValue; });
    }
}
