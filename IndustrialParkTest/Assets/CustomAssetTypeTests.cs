using System;
using System.Collections.Generic;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using Xunit;
using IndustrialPark.Other;

namespace IndustrialParkTest.Assets;

public class CustomAssetTypeTests
{
    [Theory]
    [InlineData("ABCD")]
    [InlineData("XYZ ")]
    [InlineData("\u00ffX\0 ")]
    public void CustomAssetCodeSurvivesRecordAssetAndClipboardRoundTrips(string code)
    {
        byte[] data = [1, 2, 3, 4, 5];
        var customType = EvilHopExtensions.AssetTypeFromCode(code);
        var record = new AssetRecord("custom", customType, AssetFlags.None, data, GameVersion.BFBB, Platform.PlayStation2);
        Assert.Equal(code, record.GetAssetTypeCode());
        Assert.Equal(customType, record.AssetType);
        Assert.Equal(data, record.Data);

        var asset = Assert.IsType<AssetGeneric>(AssetService.ConvertRecordToAsset(record, true, out _));
        Assert.Equal(code.TrimEnd(' '), asset.AssetInfo);
        var host = AssetHost.FromLegacy(asset, Platform.PlayStation2);
        var clipboard = AssetService.AssetHostsToClipboard([host], Platform.PlayStation2, null);
        var json = JsonConvert.SerializeObject(clipboard);
        var restored = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);
        var pasted = Assert.Single(AssetService.ClipboardToAssetHosts(Platform.PlayStation2, GameVersion.BFBB, false, false, _ => false, false, restored));
        var rebuilt = pasted.ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2);
        Assert.Equal(customType, rebuilt.AssetType);
        Assert.Equal(code, rebuilt.GetAssetTypeCode());
        Assert.Equal(data, rebuilt.Data);
    }

    [Theory]
    [InlineData(Platform.PlayStation2, Endianness.Little)]
    [InlineData(Platform.GameCube, Endianness.Big)]
    public void UnknownDynaHashUsesGenericEditorAndSurvivesRoundTrip(Platform platform, Endianness endianness)
    {
        const uint hash = 0x12345678;
        uint id = AssetRecord.BKDRHash("dynamic");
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
        var record = new AssetRecord("dynamic", AssetKind.FromDynamic((DynamicKind)hash), AssetFlags.None, data, GameVersion.BFBB, platform);
        Assert.True(record.IsDyna);
        var asset = Assert.IsType<DynaGeneric>(AssetService.ConvertRecordToAsset(record, true, out _));
        Assert.Equal(hash, (uint)asset.Type);
        Assert.Equal("0x12345678", asset.AssetInfo);
        Assert.Equal("Custom Dyna", asset.TypeString);
        Assert.Equal(data, asset.Serialize(endianness));
        var rebuilt = AssetService.BuildAssetRecord(asset, platform);
        Assert.Equal(AssetType.Dynamic, rebuilt.AssetType);
        Assert.Equal((DynamicKind)hash, rebuilt.AssetKind.DynamicKind);
        Assert.Equal(data, rebuilt.Data);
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
        var record = new AssetRecord("renamed", AssetKind.FromDynamic((DynamicKind)0x12345678u), AssetFlags.None, source, GameVersion.BFBB, platform);

        var asset = Assert.IsType<DynaGeneric>(AssetService.ConvertRecordToAsset(record, true, out _));
        Assert.Equal("0x12345678", asset.AssetInfo);
        byte[] built = asset.Serialize(endianness);
        using var reader = new EndianBinaryReader(built, endianness);
        Assert.Equal(record.AssetID, reader.ReadUInt32());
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
            writer.Write(AssetRecord.BKDRHash("dynamic"));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)0x1D);
            writer.Write(0x12345678u);
            writer.Write((short)1);
            writer.Write((short)2);
            byte[] dynaData = writer.ToArray();
            var dynaRecord = new AssetRecord("dynamic", AssetKind.FromDynamic((DynamicKind)0x12345678u), AssetFlags.None, dynaData, GameVersion.BFBB, Platform.PlayStation2);
            var dynaAsset = AssetService.ConvertRecordToAsset(dynaRecord, true, out _);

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
        writer.Write(AssetRecord.BKDRHash("dynamic"));
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write((uint)EvilHopExtensions.DynamicKindWaterHose);
        writer.Write((short)1);
        writer.Write((short)0);
        var record = new AssetRecord("dynamic", AssetKind.FromDynamic(EvilHopExtensions.DynamicKindWaterHose), AssetFlags.None, writer.ToArray(), GameVersion.BFBB, Platform.PlayStation2);
        var dyna = Assert.IsType<DynaGeneric>(AssetService.ConvertRecordToAsset(record, false, out _));
        Assert.Equal("", dyna.AssetInfo);
        Assert.Equal("WaterHose", dyna.TypeString);
    }

    [Fact]
    public void KnownTypesAndUnknownHashesAreDistinguished()
    {
        Assert.True(DynamicKind.TextBox.IsKnownDynamicKind());
        Assert.False(((DynamicKind)0x12345678u).IsKnownDynamicKind());
        var record = new AssetRecord("known", AssetType.Text, AssetFlags.None, [1], GameVersion.BFBB, Platform.PlayStation2);
        Assert.Equal(AssetType.Text, record.AssetType);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ABCDE")]
    public void InvalidCustomCodesAreRejectedByEvilHopExtensions(string code)
    {
        Assert.False(EvilHopExtensions.TryAssetTypeFromCode(code, out _));
        Assert.Throws<ArgumentException>(() => { _ = EvilHopExtensions.AssetTypeFromCode(code); });
    }

    [Theory]
    [InlineData("ABCDE")]
    [InlineData("\u0100")]
    public void InvalidCustomCodesCannotBeSerialized(string code)
    {
        var record = new AssetRecord(
            "invalid",
            AssetType.RawImage,
            AssetFlags.None,
            [1],
            GameVersion.BFBB,
            Platform.PlayStation2,
            customAssetTypeCode: code);
        Assert.Throws<System.IO.InvalidDataException>(() => { _ = record.GetAssetTypeCode(); });

        var package = ArchiveService.GeneratePackage(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test");
        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            [record],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [record.AssetID], DebugValue = -1 }]);
        var adapter = new EvilHopContainerAdapter();
        using var stream = new System.IO.MemoryStream();
        Assert.Throws<System.IO.InvalidDataException>(() => adapter.Save(container, stream));
    }
}
