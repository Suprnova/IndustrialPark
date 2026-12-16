using HipHopFile;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Archives.Mappers;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using HipAssetType = HipHopFile.AssetType;
using HipPlatform = HipHopFile.Platform;

namespace IndustrialParkTest;

public class EvilHopContainerAdapterTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "IndustrialParkEvilHopTests_" + Guid.NewGuid().ToString("N"));

    public EvilHopContainerAdapterTests()
    {
        Directory.CreateDirectory(directory);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, true);
    }

    private static byte[] BuildTypedDynaTextBoxBytes(uint assetId, Platform platform)
    {
        using var writer = new EndianBinaryWriter(platform.Endianness());
        // BaseAsset header: assetID (4), baseType (1), linkCount (1), baseFlags (2)
        writer.Write(assetId);
        writer.Write((byte)0x1D);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        // AssetDYNA header: type hash (4), version (2), handle (2)
        writer.Write((uint)DynamicKind.TextBox);
        writer.Write((short)3);
        writer.Write((short)0);
        // DynaGObjectTextBox v3 payload:
        writer.Write(0u); // DefaultTextID
        writer.Write(0f); writer.Write(0f); writer.Write(1f); writer.Write(1f); // XPosition, YPosition, Width, Height
        writer.Write(0); // Font
        writer.Write(16f); writer.Write(16f); // TextWidth, TextHeight
        writer.Write(0f); writer.Write(0f); // CharSpacingX, CharSpacingY
        writer.Write((byte)0xFF); writer.Write((byte)0xFF); writer.Write((byte)0xFF); writer.Write((byte)0xFF); // Color
        writer.Write(0f); writer.Write(0f); writer.Write(0f); writer.Write(0f); // LeftMargin, TopMargin, RightMargin, BottomMargin
        writer.Write((int)XJustify.XJ_LEFT); // XAlignment
        writer.Write((int)YJustify.YJ_TOP); // YAlignment (Version >= 3)
        writer.Write((int)Expand.EX_UP); // ExpandMode
        writer.Write(100f); // MaxHeight
        writer.Write(0); // BackgroundMode
        writer.Write((byte)0x00); writer.Write((byte)0x00); writer.Write((byte)0x00); writer.Write((byte)0x00); // BackdropColor
        writer.Write(0u); // BackgroundTextureID
        writer.Write(0f); writer.Write(0f); writer.Write(0f); writer.Write(0f); // BackgroundBorderU, V, Width, Height (Version >= 3)
        writer.Write((byte)0x00); writer.Write((byte)0x00); writer.Write((byte)0x00); writer.Write((byte)0x80); // ShadowColor (Version >= 3)
        writer.Write(1f); writer.Write(1f); // ShadowOffsetX, ShadowOffsetY (Version >= 3)
        return writer.ToArray();
    }

    [Theory]
    [InlineData(GameVersion.N100F, Platform.PlayStation2)]
    [InlineData(GameVersion.N100F, Platform.GameCube)]
    [InlineData(GameVersion.N100F, Platform.Xbox)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2)]
    [InlineData(GameVersion.BFBB, Platform.Xbox)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube)]
    [InlineData(GameVersion.Incredibles, Platform.PlayStation2)]
    [InlineData(GameVersion.Incredibles, Platform.Xbox)]
    [InlineData(GameVersion.ROTU, Platform.GameCube)]
    [InlineData(GameVersion.ROTU, Platform.PlayStation2)]
    [InlineData(GameVersion.Ratatouille, Platform.PlayStation2)]
    public void AdapterMatchesHipFileByteForByteAcrossGamesAndPlatforms(GameVersion game, Platform platform)
    {
        var adapter = new EvilHopContainerAdapter();
        var hipGame = HipHopFileEnumMapper.ToHipHop(game);
        var hipPlatform = HipHopFileEnumMapper.ToHipHop(platform);
        var pack = ArchiveService.GeneratePACK(platform, game, new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var dict = new Section_DICT();

        var text = new Section_AHDR("sample_text", HipAssetType.Text, AHDRFlags.SOURCE_FILE, [0x01, 0x02, 0x03, 0x04, 0x05], hipGame, hipPlatform);
        var custom = new Section_AHDR("custom_asset", HipAssetType.Custom, AHDRFlags.SOURCE_FILE, [0xAA, 0xBB, 0xCC], hipGame, hipPlatform)
        {
            customAssetTypeCode = "X;Z "
        };
        dict.ATOC.AHDRList.AddRange([text, custom]);
        dict.LTOC.LHDRList.Add(new Section_LHDR
        {
            layerType = LayerService.LayerTypeGenericToSpecific(LayerType.Default, game),
            assetIDlist = [text.assetID, custom.assetID],
            LDBG = new Section_LDBG(-1)
        });

        var hipb = new Section_HIPB
        {
            HasNoLayers = 0,
            ScoobyPlatform = hipPlatform,
            IncrediblesGame = hipGame,
            LayerNames = new Dictionary<int, string> { [0] = "MainLayer" }
        };

        var hipFileBytes = new HipFile(hipGame, hipPlatform, pack, dict, hipb).ToBytes();
        var container = new ArchiveContainer(hipGame, hipPlatform, pack, dict, hipb);
        var adapterBytes = adapter.SaveToBytes(container, includeHipb: true);

        Assert.Equal(hipFileBytes, adapterBytes);

        using var readStream = new MemoryStream(adapterBytes);
        var loaded = adapter.Load(readStream);
        Assert.Equal(hipGame, loaded.Game);
        Assert.Equal(hipPlatform, loaded.Platform);
        Assert.Equal("MainLayer", loaded.HIPB.GetLayerName(0));
        Assert.Equal(2, loaded.DICT.ATOC.AHDRList.Count);

        var loadedCustom = Assert.Single(loaded.DICT.ATOC.AHDRList, a => a.assetID == custom.assetID);
        Assert.Equal(HipAssetType.Custom, loadedCustom.assetType);
        Assert.Equal("X;Z ", loadedCustom.customAssetTypeCode);
        Assert.Equal(custom.data, loadedCustom.data);
    }

    [Theory]
    [InlineData("ABCD")]
    [InlineData("XYZ ")]
    [InlineData("\u00ffX\0 ")]
    public void ArchiveRoundTripPreservesCustomTypeCodesAndCustomDyna(string customCode)
    {
        var archive = new Archive(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", false, false, false);
        int layer = archive.AddLayer(LayerType.Default);

        var customAhdr = new Section_AHDR("custom_asset", HipAssetType.Custom, AHDRFlags.SOURCE_FILE, [1, 2, 3, 4, 5], Game.BFBB, HipPlatform.PS2)
        {
            customAssetTypeCode = customCode
        };
        archive.AddNewAsset(customAhdr, layer);

        const uint unknownHash = 0x12345678;
        uint dynaId = HipHopFile.Functions.BKDRHash("custom_dyna");
        using var writer = new EndianBinaryWriter(Endianness.Little);
        writer.Write(dynaId);
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write(unknownHash);
        writer.Write((short)2);
        writer.Write((short)5);
        writer.Write(0x11223344);
        byte[] dynaBytes = writer.ToArray();

        var dynaAhdr = new Section_AHDR("custom_dyna", HipAssetType.CustomDyna, AHDRFlags.SOURCE_FILE, dynaBytes, Game.BFBB, HipPlatform.PS2);
        archive.AddNewAsset(dynaAhdr, layer);

        string hipPath = Path.Combine(directory, "custom.hip");
        archive.Save(hipPath);

        var loadedContainer = ArchiveContainerAdapter.Default.Load(hipPath);
        var reopened = new Archive(loadedContainer, hipPath, false, out _);

        var loadedCustom = Assert.IsType<AssetGeneric>(reopened.GetAsset(customAhdr.assetID));
        Assert.Equal(EvilHopExtensions.AssetTypeFromCode(customCode), loadedCustom.assetType);
        Assert.Equal(customCode, loadedCustom.assetType.GetCode());
        Assert.Equal(customAhdr.data, loadedCustom.Data);

        var loadedDyna = Assert.IsType<DynaGeneric>(reopened.GetAsset(dynaAhdr.assetID));
        Assert.Equal(AssetType.Dynamic, loadedDyna.assetType);
        Assert.Equal(unknownHash, (uint)loadedDyna.Type);
        Assert.Equal(dynaBytes, loadedDyna.Serialize(Endianness.Little));
    }

    [Fact]
    public void JspInfoIsDistinguishedFromJspAndPassesBuildTesting()
    {
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", false, false, false);
        int bspLayer = archive.AddLayer(LayerType.BSP);
        int jspInfoLayer = archive.AddLayer(LayerType.JSPInfo);

        var jspInfo = new AssetJSP_INFO("level_jspinfo", GameVersion.BFBB, Platform.GameCube)
        {
            JSP_AssetIDs = []
        };
        archive.AddNewAsset(jspInfo, jspInfoLayer);

        var jspAhdr = new Section_AHDR("level_jsp", HipAssetType.JSP, AHDRFlags.SOURCE_FILE, [0x10, 0x20, 0x30, 0x40], Game.BFBB, HipPlatform.GameCube);
        archive.AddNewAsset(jspAhdr, bspLayer);

        string path = Path.Combine(directory, "jspinfo.hip");
        archive.Save(path);

        var loadedContainer = ArchiveContainerAdapter.Default.Load(path);
        var loadedJspInfoAhdr = Assert.Single(loadedContainer.DICT.ATOC.AHDRList, a => a.assetID == jspInfo.assetID);
        var loadedJspAhdr = Assert.Single(loadedContainer.DICT.ATOC.AHDRList, a => a.assetID == jspAhdr.assetID);

        Assert.Equal(HipAssetType.JSPInfo, loadedJspInfoAhdr.assetType);
        Assert.Equal(HipAssetType.JSP, loadedJspAhdr.assetType);

        var parsedJspInfo = Assert.IsType<AssetJSP_INFO>(AssetService.ConvertHeaderToAsset(loadedJspInfoAhdr, true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.Equal(jspInfo.assetID, parsedJspInfo.assetID);
    }

    [Fact]
    public void TypedDynaPassesBuildTestingThroughEvilHopRoundTrip()
    {
        var archive = new Archive(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", false, false, false);
        int layer = archive.AddLayer(LayerType.Default);

        uint id = HipHopFile.Functions.BKDRHash("typed_textbox");
        byte[] bytes = BuildTypedDynaTextBoxBytes(id, Platform.PlayStation2);
        var ahdr = new Section_AHDR("typed_textbox", HipAssetType.TextBox, AHDRFlags.SOURCE_FILE, bytes, Game.BFBB, HipPlatform.PS2);
        archive.AddNewAsset(ahdr, layer);

        string path = Path.Combine(directory, "typed_dyna.hip");
        archive.Save(path);

        var container = ArchiveContainerAdapter.Default.Load(path);
        var loadedAhdr = Assert.Single(container.DICT.ATOC.AHDRList, a => a.assetID == id);
        Assert.Equal(HipAssetType.TextBox, loadedAhdr.assetType);

        var parsed = Assert.IsType<DynaGObjectTextBox>(AssetService.ConvertHeaderToAsset(loadedAhdr, true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.Equal(bytes, parsed.Serialize(Endianness.Little));
    }

    [Fact]
    public void HipbLayerNamesAutoLayersAndLegacySaveRoundTripCorrectly()
    {
        // 1. Custom layer names
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", false, false, false);
        int layer = archive.AddLayer(LayerType.Default);
        archive.RenameLayer(layer, "MyCustomLayer");
        archive.AddNewAsset(new Section_AHDR("a1", HipAssetType.Text, AHDRFlags.SOURCE_FILE, [1, 2, 3, 4], Game.BFBB, HipPlatform.GameCube), layer);

        string normalPath = Path.Combine(directory, "hipb_normal.hip");
        archive.Save(normalPath);

        var normalContainer = ArchiveContainerAdapter.Default.Load(normalPath);
        Assert.Equal(0, normalContainer.HIPB.HasNoLayers);
        Assert.Equal("MyCustomLayer", normalContainer.HIPB.GetLayerName(0));
        Assert.False(normalContainer.HIPB.VersionMismatch);

        // 2. LegacySave omits HIPB block completely
        archive.LegacySave = true;
        string legacyPath = Path.Combine(directory, "hipb_legacy.hip");
        archive.Save(legacyPath);

        byte[] legacyBytes = File.ReadAllBytes(legacyPath);
        Assert.DoesNotContain("HIPB", System.Text.Encoding.ASCII.GetString(legacyBytes));
        var legacyContainer = ArchiveContainerAdapter.Default.Load(legacyPath);
        Assert.Null(legacyContainer.HIPB.GetLayerName(0));
        Assert.Equal(0, legacyContainer.HIPB.HasNoLayers);

        // 3. AutoLayers sets HasNoLayers = 1
        var autoArchive = new Archive(Platform.PlayStation2, GameVersion.Incredibles, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", autoLayers: true, addDefaultAssets: false, subscriptions: false);
        autoArchive.AddNewAsset(new Section_AHDR("a2", HipAssetType.Text, AHDRFlags.SOURCE_FILE, [9, 8, 7], Game.Incredibles, HipPlatform.PS2), -1);

        string autoPath = Path.Combine(directory, "hipb_auto.hip");
        autoArchive.Save(autoPath);

        var autoContainer = ArchiveContainerAdapter.Default.Load(autoPath);
        Assert.Equal(1, autoContainer.HIPB.HasNoLayers);
        Assert.Equal(Game.Incredibles, autoContainer.Game);
        var reopenedAuto = new Archive(autoContainer, autoPath, false, out _);
        Assert.True(reopenedAuto.AutoLayers);
    }

    [Fact]
    public void NewerHipbVersionSetsVersionMismatchAndSkipsUnknownTrailingData()
    {
        var archive = new Archive(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", false, false, false)
        {
            LegacySave = true
        };
        string path = Path.Combine(directory, "hipb_v4.hip");
        archive.Save(path);

        using var extra = new BigEndianBinaryWriter();
        extra.Write("HIPB".Select(c => (byte)c).ToArray());
        extra.Write(24); // block size
        extra.Write(4);  // future version
        extra.Write(1);  // HasNoLayers
        extra.Write((int)HipPlatform.PS2);
        extra.Write(0);  // LayerNames count
        extra.Write((int)Game.BFBB);
        extra.Write(0x12345678); // extra trailing field

        var combined = File.ReadAllBytes(path).Concat(extra.ToArray()).ToArray();
        using var ms = new MemoryStream(combined);
        var loaded = ArchiveContainerAdapter.Default.Load(ms);

        Assert.True(loaded.HIPB.VersionMismatch);
        Assert.Equal(4, loaded.HIPB.Version);
        Assert.Equal(1, loaded.HIPB.HasNoLayers);
    }

    [Fact]
    public void IniExportAndImportRoundTripThroughAdapter()
    {
        var archive = new Archive(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", false, false, false);
        int layer = archive.AddLayer(LayerType.Default);
        var custom = new Section_AHDR("custom_ini", HipAssetType.Custom, AHDRFlags.SOURCE_FILE, [4, 5, 6], Game.BFBB, HipPlatform.PS2)
        {
            customAssetTypeCode = "X;Z "
        };
        archive.AddNewAsset(custom, layer);

        string unpackDir = Path.Combine(directory, "ini_out");
        archive.ExportToIni(unpackDir);

        string iniPath = Path.Combine(unpackDir, "Settings.ini");
        Assert.True(File.Exists(iniPath));

        var imported = ArchiveContainerAdapter.Default.LoadFromIni(iniPath);
        var loadedCustom = Assert.Single(imported.DICT.ATOC.AHDRList, a => a.assetID == custom.assetID);
        Assert.Equal(HipAssetType.Custom, loadedCustom.assetType);
        Assert.Equal("X;Z ", loadedCustom.customAssetTypeCode);
        Assert.Equal(custom.data, loadedCustom.data);
    }
}
