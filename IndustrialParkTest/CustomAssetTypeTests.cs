using System;
using System.Collections.Generic;
using HipHopFile;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Archives.Mappers;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using Xunit;

namespace IndustrialParkTest;

public class CustomAssetTypeTests
{
    private static Section_AHDR RoundTripHeader(Section_AHDR header, Platform platform)
    {
        header.fileOffset = 256;
        header.fileSize = header.data.Length;
        using var writer = new BigEndianBinaryWriter();
        header.Write(HipHopFileEnumMapper.ToHipHop(GameVersion.BFBB), HipHopFileEnumMapper.ToHipHop(platform), writer);
        writer.BaseStream.Position = header.fileOffset;
        writer.Write(header.data);
        using var reader = new BigEndianBinaryReader(writer.ToArray());
        var result = new Section_AHDR(reader, HipHopFileEnumMapper.ToHipHop(platform))
        {
            Game = HipHopFileEnumMapper.ToHipHop(GameVersion.BFBB),
            Platform = HipHopFileEnumMapper.ToHipHop(platform)
        };
        return result;
    }

    [Theory]
    [InlineData("ABCD")]
    [InlineData("XYZ ")]
    [InlineData("\u00ffX\0 ")]
    public void CustomAssetCodeSurvivesHeaderAssetAndClipboardRoundTrips(string code)
    {
        byte[] data = [1, 2, 3, 4, 5];
        var customType = EvilHopExtensions.AssetTypeFromCode(code);
        var header = HipHopFileEnumMapper.CreateAHDR("custom", customType, 0, data, GameVersion.BFBB, Platform.PlayStation2);
        var read = RoundTripHeader(header, Platform.PlayStation2);
        Assert.Equal(HipHopFile.AssetType.Custom, read.assetType);
        Assert.Equal(code, read.customAssetTypeCode);
        Assert.Equal(customType, HipHopFileEnumMapper.KindFromAHDR(read).AssetType);
        Assert.Equal(data, read.data);

        var asset = Assert.IsType<AssetGeneric>(AssetService.ConvertHeaderToAsset(read, true, out _));
        Assert.Equal(code.TrimEnd(' '), asset.AssetInfo);
        var clipboard = AssetService.AssetsToClipboard([asset], Platform.PlayStation2, null);
        var json = JsonConvert.SerializeObject(clipboard);
        var restored = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);
        var pasted = Assert.Single(AssetService.ClipboardToAssets(Platform.PlayStation2, GameVersion.BFBB, false, false, _ => false, false, restored));
        var reread = RoundTripHeader(pasted.BuildAHDR(Platform.PlayStation2), Platform.PlayStation2);
        Assert.Equal(code, reread.customAssetTypeCode);
        Assert.Equal(data, reread.data);
    }

    [Theory]
    [InlineData(Platform.PlayStation2, Endianness.Little)]
    [InlineData(Platform.GameCube, Endianness.Big)]
    public void UnknownDynaHashUsesGenericEditorAndSurvivesRoundTrip(Platform platform, Endianness endianness)
    {
        const uint hash = 0x12345678;
        uint id = HipHopFile.Functions.BKDRHash("dynamic");
        using var writer = new EndianBinaryWriter(endianness);
        writer.Write(id);
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write(hash);
        writer.Write((short)3);
        writer.Write((short)7);
        writer.Write(0x10203040);
        byte[] data = writer.ToArray();
        var header = HipHopFileEnumMapper.CreateAHDR("dynamic", AssetType.Dynamic, 0, data, GameVersion.BFBB, platform);
        var read = RoundTripHeader(header, platform);
        Assert.Equal(HipHopFile.AssetType.CustomDyna, read.assetType);
        Assert.True(read.IsDyna);
        var asset = Assert.IsType<DynaGeneric>(AssetService.ConvertHeaderToAsset(read, true, out _));
        Assert.Equal(hash, (uint)asset.Type);
        Assert.Equal("0x12345678", asset.AssetInfo);
        Assert.Equal("Custom Dyna", asset.TypeString);
        Assert.Equal(data, asset.Serialize(endianness));
        var rebuilt = RoundTripHeader(asset.BuildAHDR(platform), platform);
        Assert.Equal(HipHopFile.AssetType.CustomDyna, rebuilt.assetType);
        Assert.Equal(data, rebuilt.data);
    }

    [Theory]
    [InlineData(Platform.PlayStation2, Endianness.Little)]
    [InlineData(Platform.GameCube, Endianness.Big)]
    public void ImportedCustomDynaWithDifferentEmbeddedIdUsesGenericEditor(Platform platform, Endianness endianness)
    {
        using var writer = new EndianBinaryWriter(endianness);
        writer.Write(0x87654321u);
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write(0x12345678u);
        writer.Write((short)3);
        writer.Write((short)7);
        writer.Write(0x10203040);
        byte[] source = writer.ToArray();
        var header = HipHopFileEnumMapper.CreateAHDR("renamed", AssetType.Dynamic, 0, source, GameVersion.BFBB, platform);

        var asset = Assert.IsType<DynaGeneric>(AssetService.ConvertHeaderToAsset(header, true, out _));
        Assert.Equal("0x12345678", asset.AssetInfo);
        byte[] built = asset.Serialize(endianness);
        using var reader = new EndianBinaryReader(built, endianness);
        Assert.Equal(header.assetID, reader.ReadUInt32());
        Assert.Equal(source[4..], built[4..]);
        Assert.Equal(0x87654321u, new EndianBinaryReader(source, endianness).ReadUInt32());
    }

    [Fact]
    public void HipAndIniRoundTripPreserveCustomAssetAndDyna()
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "IndustrialParkCustomTest-" + Guid.NewGuid());
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            var customType = EvilHopExtensions.AssetTypeFromCode("X;Z ");
            byte[] customData = [1, 2, 3];
            var customAsset = new AssetGeneric("custom", customType, customData);

            using var writer = new EndianBinaryWriter(Endianness.Little);
            writer.Write(HipHopFile.Functions.BKDRHash("dynamic"));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)0x1D);
            writer.Write(0x12345678u);
            writer.Write((short)1);
            writer.Write((short)2);
            byte[] dynaData = writer.ToArray();
            var dynaHeader = HipHopFileEnumMapper.CreateAHDR("dynamic", AssetType.Dynamic, 0, dynaData, GameVersion.BFBB, Platform.PlayStation2);
            var dynaAsset = AssetService.ConvertHeaderToAsset(dynaHeader, true, out _);

            var archive = new Archive(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", autoLayers: false, addDefaultAssets: false, subscriptions: false);
            int layer = archive.AddLayer(LayerType.Default);
            archive.AddNewAsset(customAsset, layer);
            archive.AddNewAsset(dynaAsset, layer);

            string path = System.IO.Path.Combine(folder, "test.hip");
            archive.Save(path);

            var opened = Archive.Open(path, new ArchiveOpenOptions { Subscriptions = false });
            Assert.NotNull(opened.Archive);
            Assert.All(opened.Errors, e => Assert.Equal(ErrorReason.NotImplemented, e.reason));
            opened.Archive.ExportToIni(System.IO.Path.Combine(folder, "unpacked"));

            string iniPath = System.IO.Path.Combine(folder, "unpacked", "Settings.ini");
            string ini = System.IO.File.ReadAllText(iniPath);
            Assert.Contains(";CustomDyna;", ini);

            var imported = ArchiveContainerAdapter.Default.LoadFromIni(iniPath);
            var importedDyna = Assert.Single(imported.Assets, h => h.AssetID == dynaAsset.assetID);
            Assert.Equal(AssetType.Dynamic, importedDyna.AssetType);
            Assert.False(importedDyna.AssetKind.DynamicKind.HasValue && importedDyna.AssetKind.DynamicKind.Value.IsKnownDynamicKind());
            Assert.Equal(dynaData, importedDyna.Data);

            ArchiveContainerAdapter.Default.Save(imported, path);
            var reread = ArchiveContainerAdapter.Default.Load(path);
            var customRead = Assert.Single(reread.Assets, h => h.AssetID == customAsset.assetID);
            var dynaRead = Assert.Single(reread.Assets, h => h.AssetID == dynaAsset.assetID);
            Assert.Equal(customType, customRead.AssetType);
            Assert.Equal("X;Z ", customRead.GetAssetTypeCode());
            Assert.Equal(customData, customRead.Data);
            Assert.Equal(AssetType.Dynamic, dynaRead.AssetType);
            Assert.Equal((DynamicKind)0x12345678u, dynaRead.AssetKind.DynamicKind);
            Assert.Equal(dynaData, dynaRead.Data);
        }
        finally
        {
            System.IO.Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void KnownGenericAssetsKeepTheirExistingListInfo()
    {
        var ordinary = new AssetGeneric("ordinary", AssetType.RawImage, [1]);
        Assert.Equal("", ordinary.AssetInfo);

        using var writer = new EndianBinaryWriter(Endianness.Little);
        writer.Write(HipHopFile.Functions.BKDRHash("dynamic"));
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write((uint)EvilHopExtensions.DynamicKindWaterHose);
        writer.Write((short)1);
        writer.Write((short)0);
        var header = HipHopFileEnumMapper.CreateAHDR("dynamic", AssetType.Dynamic, 0, writer.ToArray(), GameVersion.BFBB, Platform.PlayStation2);
        var dyna = Assert.IsType<DynaGeneric>(AssetService.ConvertHeaderToAsset(header, false, out _));
        Assert.Equal("", dyna.AssetInfo);
        Assert.Equal("WaterHose", dyna.TypeString);
    }

    [Fact]
    public void KnownTypesAndUnknownHashesAreDistinguished()
    {
        Assert.True(DynamicKind.TextBox.IsKnownDynamicKind());
        Assert.False(((DynamicKind)0x12345678u).IsKnownDynamicKind());
        var header = HipHopFileEnumMapper.CreateAHDR("known", AssetType.Text, 0, [1], GameVersion.BFBB, Platform.PlayStation2);
        Assert.Equal(AssetType.Text, HipHopFileEnumMapper.KindFromAHDR(RoundTripHeader(header, Platform.PlayStation2)).AssetType);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ABCDE")]
    [InlineData("\u0100")]
    public void InvalidCustomCodesCannotBeSerialized(string code)
    {
        var header = new Section_AHDR(
            HipHopFile.Functions.BKDRHash("invalid"),
            HipHopFile.AssetType.Custom,
            0,
            new Section_ADBG(0, "invalid", "", 0),
            [1],
            HipHopFileEnumMapper.ToHipHop(GameVersion.BFBB),
            HipHopFileEnumMapper.ToHipHop(Platform.PlayStation2))
        {
            customAssetTypeCode = code
        };
        Assert.Throws<System.IO.InvalidDataException>(() => RoundTripHeader(header, Platform.PlayStation2));
    }
}
