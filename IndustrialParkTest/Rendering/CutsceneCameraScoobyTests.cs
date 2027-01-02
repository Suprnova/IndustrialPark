#nullable enable
using System;
using System.Security.Cryptography;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Xunit;
using IndustrialPark.Other;
using Endianness = IndustrialPark.Other.Endianness;

namespace IndustrialParkTest.Rendering;

public class CutsceneCameraScoobyTests
{
    private const string ExpectedCameraTrackSha1 = "534541d0c4562331a71ba165f97b9d2b47e48652";
    private const string ExpectedCutsceneSha1 = "64baee3bdbf7f85dd065c029de2433ba793dce46";

    private static byte[] CreateCameraTrackFixture()
    {
        const string hex =
            "00000000600F0143ED6E12424C66B6C2" +
            "2000000000000000B5F504428988083D" +
            "B5F504428888883DB5F50442CECCCC3D" +
            "B5F504428988083EB5F50442ABAA2A3E" +
            "B5F50442CDCC4C3EB5F50442F0EE6E3E" +
            "B5F504428988883EB5F504429A99993E" +
            "B5F50442ABAAAA3EB5F50442BCBBBB3E" +
            "B5F50442CDCCCC3EB5F50442DEDDDD3E" +
            "B5F50442EFEEEE3EB5F504420000003F" +
            "B5F504428888083FB5F504421111113F" +
            "B5F504429999193FB5F504422222223F" +
            "B5F50442AAAA2A3FB5F504423333333F" +
            "B5F50442BBBB3B3FB5F504424444443F" +
            "B5F50442CCCC4C3FB5F504425555553F" +
            "B5F50442DDDD5D3FB5F504426666663F" +
            "B5F50442EEEE6E3FB5F504427777773F" +
            "B5F50442FFFF7F3FB5F504424544843F" +
            "B5F50442534B4231CDCDCDCD01002000" +
            "2000000040F71F37DD792E370B4E8537" +
            "0000EF03B97BE611311BFD7F276FFE7F" +
            "0100EF03B97BE611311BFD7F276FFE7F" +
            "0200EF03B97BE611311BFD7F276FFE7F" +
            "0300EF03B97BE611311BFD7F276FFE7F" +
            "0400EF03B97BE611311BFD7F276FFE7F" +
            "0500EF03B97BE611311BFD7F276FFE7F" +
            "0600EF03B97BE611311BFD7F276FFE7F" +
            "0700EF03B97BE611311BFD7F276FFE7F" +
            "0800EF03B97BE611311BFD7F276FFE7F" +
            "0900EF03B97BE611311BFD7F276FFE7F" +
            "0A00EF03B97BE611311BFD7F276FFE7F" +
            "0B00EF03B97BE611311BFD7F276FFE7F" +
            "0C00EF03B97BE611311BFD7F276FFE7F" +
            "0D00EF03B97BE611311BFD7F276FFE7F" +
            "0E00EF03B97BE611311BFD7F276FFE7F" +
            "0F00EF03B97BE611311BFD7F276FFE7F" +
            "1000EF03B97BE611311BFD7F276FFE7F" +
            "1100EF03B97BE611311BFD7F276FFE7F" +
            "1200EF03B97BE611311BFD7F276FFE7F" +
            "1300EF03B97BE611311BFD7F276FFE7F" +
            "1400EF03B97BE611311BFD7F276FFE7F" +
            "1500EF03B97BE611311BFD7F276FFE7F" +
            "1600EF03B97BE611311BFD7F276FFE7F" +
            "1700EF03B97BE611311BFD7F276FFE7F" +
            "1800EF03B97BE611311BFD7F276FFE7F" +
            "1900EF03B97BE611311BFD7F276FFE7F" +
            "1A00EF03B97BE611311BFD7F276FFE7F" +
            "1B00EF03B97BE611311BFD7F276FFE7F" +
            "1C00EF03B97BE611311BFD7F276FFE7F" +
            "1D00EF03B97BE611311BFD7F276FFE7F" +
            "1E00EF03B97BE611311BFD7F276FFE7F" +
            "1F00EF03B97BE611311BFD7F276FFE7F" +
            "000000008988083D8888883DCECCCC3D" +
            "8988083EABAA2A3ECDCC4C3EF0EE6E3E" +
            "8988883E9A99993EABAAAA3EBCBBBB3E" +
            "CDCCCC3EDEDDDD3EEFEEEE3E0000003F" +
            "8888083F1111113F9999193F2222223F" +
            "AAAA2A3F3333333FBBBB3B3F4444443F" +
            "CCCC4C3F5555553FDDDD5D3F6666663F" +
            "EEEE6E3F7777773FFFFF7F3F3A6D803F" +
            "00000100020003000400050006000700" +
            "080009000A000B000C000D000E000F00" +
            "10001100120013001400150016001700" +
            "180019001A001B001C001D001E00CDCD";

        byte[] data = Convert.FromHexString(hex);
        Assert.Equal(1008, data.Length);
        Assert.Equal(ExpectedCameraTrackSha1, Convert.ToHexStringLower(SHA1.HashData(data)));
        return data;
    }

    private static byte[] CreateSyntheticCutsceneFixture()
    {
        byte[] data = new byte[4096];

        // 0x0000..0x0057: header (88 bytes; 0x0020..0x004F remains zeroed)
        Convert.FromHexString("4354534E785634120000000001000000").CopyTo(data, 0x0000);
        Convert.FromHexString("00000000000800000000000058000000").CopyTo(data, 0x0010);
        Convert.FromHexString("0008000000100000").CopyTo(data, 0x0050);

        // 0x0800..0x080F: time chunk header (startTime 0.0, endTime 1.0, 1 entry, chunkIndex 0)
        Convert.FromHexString("000000000000803F0100000000000000").CopyTo(data, 0x0800);

        // 0x0810..0x081F: camera entry header (type 3 camera, assetId 0, size 1008, skip 0)
        Convert.FromHexString("0300000000000000F003000000000000").CopyTo(data, 0x0810);

        // 0x0820..0x0C0F: 1008-byte camera track
        CreateCameraTrackFixture().CopyTo(data, 0x0820);

        Assert.Equal(ExpectedCutsceneSha1, Convert.ToHexStringLower(SHA1.HashData(data)));
        return data;
    }

    [Fact]
    public void CutsceneDataCameraScooby_Serialize_DoesNotDuplicateAnimationPadding()
    {
        byte[] expected = CreateCameraTrackFixture();

        using var reader = EndianIO.CreateReader(expected, Endianness.Little);
        var camera = new CutsceneDataCameraScooby(reader, expected.Length);

        using var writer = EndianIO.CreateWriter(Endianness.Little);
        camera.Serialize(writer);
        byte[] actual = writer.ToArray();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void AssetCSN_N100FXboxCameraTrack_PassesBuildTestAndRoundTripsExactly()
    {
        byte[] expected = CreateSyntheticCutsceneFixture();

        var record = new AssetRecord
        {
            AssetID = 0x12345678u,
            AssetKind = new AssetKind(AssetType.Cutscene),
            Flags = AssetFlags.SourceFile,
            AssetName = "N100F_XBOX_CAM_CSN",
            Data = expected,
            Game = GameVersion.N100F,
            Platform = Platform.Xbox,
            FileSize = expected.Length
        };

        Asset asset = AssetService.ConvertRecordToAsset(record, testBuild: true, out var error);

        Assert.Equal(ErrorReason.NoError, error.reason);
        var csn = Assert.IsType<AssetCSN>(asset);
        Assert.Equal(expected, csn.Serialize(Endianness.Little));
    }
}
