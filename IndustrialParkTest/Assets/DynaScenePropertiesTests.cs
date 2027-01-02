#nullable enable
using System.Linq;
using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Xunit;
using IndustrialPark.Other;
using Asset = IndustrialPark.Assets.Asset;
using Endianness = IndustrialPark.Other.Endianness;

namespace IndustrialParkTest.Assets;

public class DynaScenePropertiesTests
{
    private const uint SceneId = 0x8F34AA67u;
    private const int ShortHeaderSize = 0x34;
    private const int LongHeaderSize = 0x58;

    [Theory]
    [InlineData(ShortHeaderSize, 0, 0, EVersionIncrediblesOthers.Others)]
    [InlineData(ShortHeaderSize, 1, 1, EVersionIncrediblesOthers.Others)]
    [InlineData(ShortHeaderSize, 10, 2, EVersionIncrediblesOthers.Others)]
    [InlineData(LongHeaderSize, 0, 0, EVersionIncrediblesOthers.Incredibles)]
    [InlineData(LongHeaderSize, 11, 6, EVersionIncrediblesOthers.Incredibles)]
    public void Constructor_HeaderSizeFromExtrasOffset_ReadsExtrasAndRoundTripsExactly(
        int headerSize, int idle03Count, int idle04Count, EVersionIncrediblesOthers expectedVersion)
    {
        // Arrange
        byte[] expected = CreateSceneProperties(headerSize, idle03Count, idle04Count);
        var record = new AssetRecord
        {
            AssetID = SceneId,
            AssetKind = AssetKind.FromDynamic(DynamicKind.Unknown1),
            AssetName = "SCENE SETTINGS",
            Data = expected,
            Game = GameVersion.Incredibles,
            Platform = Platform.GameCube,
            FileSize = expected.Length
        };

        // Act
        Asset asset = AssetService.ConvertRecordToAsset(record, testBuild: true, out var error);

        // Assert
        Assert.Equal(ErrorReason.NoError, error.reason);
        var scene = Assert.IsType<DynaSceneProperties>(asset);
        Assert.Equal(expectedVersion, scene.AssetVersion);
        Assert.Equal(CreateExtras(0x100, idle03Count), scene.idle03Extras.Select(id => (uint)id));
        Assert.Equal(CreateExtras(0x200, idle04Count), scene.idle04Extras.Select(id => (uint)id));
        Assert.Equal(expected, scene.Serialize(Endianness.Big));
    }

    private static uint[] CreateExtras(uint first, int count) =>
        [.. Enumerable.Range(0, count).Select(i => first + (uint)i)];

    private static byte[] CreateSceneProperties(int headerSize, int idle03Count, int idle04Count)
    {
        using var writer = EndianIO.CreateWriter(Endianness.Big);

        writer.Write(SceneId);
        writer.Write((byte)BaseAssetType.Unknown_Other);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write((uint)DynamicKind.Unknown1);
        writer.Write((ushort)1);
        writer.Write((ushort)0);

        long start = writer.BaseStream.Position;
        writer.Write(idle03Count);
        writer.Write(headerSize);
        writer.Write(idle04Count);
        writer.Write(headerSize + idle03Count * 4);
        writer.Write(new byte[] { 0x14, 0x05, 0x0A, 0x50 });
        writer.Write(0x102FEE8Cu);
        writer.Write(new byte[headerSize - (int)(writer.BaseStream.Position - start)]);

        foreach (uint extra in CreateExtras(0x100, idle03Count).Concat(CreateExtras(0x200, idle04Count)))
            writer.Write(extra);
        return writer.ToArray();
    }
}
