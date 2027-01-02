using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Xunit;
using IndustrialPark.Other;

namespace IndustrialParkTest.Rendering;

public class NavigationMeshTests
{
    [Fact]
    public void ReadsAnEmptyMesh()
    {
        uint assetId = EvilHop.Common.BKDRHash.Calculate("nav");
        using var writer = new EndianBinaryWriter(Endianness.Little);
        writer.Write(assetId);
        writer.Write((byte)BaseAssetType.RotuNGMS);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write(0);
        writer.Write(0x12345678);
        writer.Write(0x23456789);
        byte[] source = writer.ToArray();
        var record = new AssetRecord
        {
            AssetID = assetId,
            AssetKind = new AssetKind(AssetType.NavigationMesh),
            Flags = 0,
            AssetName = "nav",
            AssetFileName = "",
            Checksum = 0,
            Data = source,
            Game = GameVersion.ROTU,
            Platform = Platform.PlayStation2,
            FileSize = source.Length
        };
        var host = AssetHost.FromRecord(record, preferEvilHop: true);
        Assert.True(host.TryGetEvilHopAsset<NavigationMeshAsset>(out var asset));
        Assert.Empty(asset.SubMeshes);
        Assert.Equal(source, host.ToAssetRecord().Data);
    }
}
