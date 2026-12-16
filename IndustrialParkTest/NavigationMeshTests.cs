using HipHopFile;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Mappers;
using IndustrialPark.Assets;
using Xunit;

namespace IndustrialParkTest;

public class NavigationMeshTests
{
    [Fact]
    public void ReadsAnEmptyMesh()
    {
        using var writer = new EndianBinaryWriter(Endianness.Little);
        writer.Write(HipHopFile.Functions.BKDRHash("nav"));
        writer.Write((byte)BaseAssetType.RotuNGMS);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write(0);
        writer.Write(0x12345678);
        writer.Write(0x23456789);
        byte[] source = writer.ToArray();
        var header = HipHopFileEnumMapper.CreateAHDR("nav", AssetType.NavigationMesh, 0, source, GameVersion.ROTU, Platform.PlayStation2);
        var asset = Assert.IsType<AssetNGMS>(AssetService.ConvertHeaderToAsset(header, true, out _));
        Assert.Empty(asset.SubMeshes);
        Assert.Equal(source, asset.Serialize(Endianness.Little));
    }
}
