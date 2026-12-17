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
        var container = new ArchiveContainer(game, hipPlatform, pack, dict, hipb);
        var adapterBytes = adapter.SaveToBytes(container, includeHipb: true);

        Assert.Equal(hipFileBytes, adapterBytes);

        using var readStream = new MemoryStream(adapterBytes);
        var loaded = adapter.Load(readStream);
        Assert.Equal(game, loaded.Game);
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
        Assert.Equal(GameVersion.Incredibles, autoContainer.Game);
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

    [Theory]
    [InlineData(GameVersion.N100F, Platform.PlayStation2, true, true)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, true, false)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, false, true)]
    [InlineData(GameVersion.Incredibles, Platform.PlayStation2, true, true)]
    [InlineData(GameVersion.ROTU, Platform.GameCube, false, false)]
    [InlineData(GameVersion.Ratatouille, Platform.PlayStation2, true, true)]
    public void AdapterIniExportMatchesHipFileAndLoadsHipFileIniAcrossGamesAndModes(
        GameVersion game,
        Platform platform,
        bool multiFolder,
        bool alphabetical)
    {
        var adapter = new EvilHopContainerAdapter();
        var hipGame = HipHopFileEnumMapper.ToHipHop(game);
        var hipPlatform = HipHopFileEnumMapper.ToHipHop(platform);
        var pack = ArchiveService.GeneratePACK(platform, game, new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc), "Sat May 01 2004");

        var dict = new Section_DICT();
        dict.ATOC.AINF = new Section_AINF(1);
        dict.LTOC.LINF = new Section_LINF(2);

        uint textId = HipHopFile.Functions.BKDRHash("zebra;text");
        var text = new Section_AHDR(
            textId,
            HipAssetType.Text,
            AHDRFlags.SOURCE_FILE,
            new Section_ADBG(16, "zebra;text", "levels/hb/hb01.hip", unchecked((int)0x1234ABCD)),
            [0x01, 0x02, 0x03, 0x04, 0x05],
            hipGame,
            hipPlatform);

        uint customId = HipHopFile.Functions.BKDRHash("alpha_custom");
        var custom = new Section_AHDR(
            customId,
            HipAssetType.Custom,
            AHDRFlags.SOURCE_VIRTUAL,
            new Section_ADBG(32, "alpha_custom", "custom/asset.bin", 0x00ABCDEF),
            [0xAA, 0xBB, 0xCC],
            hipGame,
            hipPlatform)
        {
            customAssetTypeCode = "X;Z "
        };

        uint dynaId = HipHopFile.Functions.BKDRHash("middle_dyna");
        using var dynaWriter = new EndianBinaryWriter(platform.Endianness());
        dynaWriter.Write(dynaId);
        dynaWriter.Write((byte)0);
        dynaWriter.Write((byte)0);
        dynaWriter.Write((ushort)0x1D);
        dynaWriter.Write(0x12345678u);
        dynaWriter.Write((short)1);
        dynaWriter.Write((short)2);
        byte[] dynaData = dynaWriter.ToArray();
        var dyna = new Section_AHDR(
            dynaId,
            HipAssetType.CustomDyna,
            AHDRFlags.SOURCE_FILE,
            new Section_ADBG(-1, "middle_dyna", "dyna/custom.bin", 0x01020304),
            dynaData,
            hipGame,
            hipPlatform);

        dict.ATOC.AHDRList.AddRange([text, custom, dyna]);
        dict.LTOC.LHDRList.Add(new Section_LHDR
        {
            layerType = LayerService.LayerTypeGenericToSpecific(LayerType.Default, game),
            assetIDlist = [text.assetID, custom.assetID, dyna.assetID],
            LDBG = new Section_LDBG(42)
        });
        dict.LTOC.LHDRList.Add(new Section_LHDR
        {
            layerType = LayerService.LayerTypeGenericToSpecific(LayerType.Model, game),
            assetIDlist = [],
            LDBG = new Section_LDBG(-1)
        });

        var hipb = new Section_HIPB
        {
            HasNoLayers = 0,
            ScoobyPlatform = hipPlatform,
            IncrediblesGame = hipGame,
            LayerNames = new Dictionary<int, string> { [0] = "MainLayer" }
        };

        string suffix = $"{game}_{platform}_{multiFolder}_{alphabetical}";
        string hipDir = Path.Combine(directory, "ini_hip_" + suffix);
        string adapterDir = Path.Combine(directory, "ini_adapter_" + suffix);

        var hipFile = new HipFile(hipGame, hipPlatform, pack, dict, hipb);
        hipFile.ToIni(hipDir, multiFolder, alphabetical);

        var container = new ArchiveContainer(game, hipPlatform, pack, dict, hipb);
        adapter.ExportToIni(container, adapterDir, multiFolder, alphabetical);

        string hipIniPath = Path.Combine(hipDir, "Settings.ini");
        string adapterIniPath = Path.Combine(adapterDir, "Settings.ini");
        string hipIni = File.ReadAllText(hipIniPath);
        string adapterIni = File.ReadAllText(adapterIniPath);

        Assert.Equal(hipIni, adapterIni);
        Assert.Contains("IniVersion=2", adapterIni);
        Assert.Contains(";zebra_text;", adapterIni);
        Assert.Contains(";583B5A20", adapterIni);
        Assert.Contains(";CustomDyna;", adapterIni);
        Assert.Contains("AssetAmount=0", adapterIni);

        string[] hipFiles = Directory.GetFiles(hipDir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(hipDir, f))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
        string[] adapterFiles = Directory.GetFiles(adapterDir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(adapterDir, f))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(hipFiles, adapterFiles);
        foreach (string relativePath in hipFiles)
        {
            Assert.Equal(
                File.ReadAllBytes(Path.Combine(hipDir, relativePath)),
                File.ReadAllBytes(Path.Combine(adapterDir, relativePath)));
        }

        // Verify adapter.LoadFromIni can load an INI folder written by HipHopFile
        var hipLoaded = HipFile.FromINI(hipIniPath);
        var adapterLoaded = adapter.LoadFromIni(hipIniPath);

        Assert.Equal(game, adapterLoaded.Game);
        Assert.Equal(hipLoaded.platform, adapterLoaded.Platform);
        Assert.Equal(hipLoaded.PACK.PVER.subVersion, adapterLoaded.PACK.PVER.subVersion);
        Assert.Equal(hipLoaded.PACK.PVER.clientVersion, adapterLoaded.PACK.PVER.clientVersion);
        Assert.Equal(hipLoaded.PACK.PVER.compatible, adapterLoaded.PACK.PVER.compatible);
        Assert.Equal(hipLoaded.PACK.PFLG.flags, adapterLoaded.PACK.PFLG.flags);
        Assert.Equal(hipLoaded.PACK.PCRT.fileDate, adapterLoaded.PACK.PCRT.fileDate);
        Assert.Equal(hipLoaded.PACK.PCRT.dateString, adapterLoaded.PACK.PCRT.dateString);
        Assert.Equal(hipLoaded.PACK.PMOD.modDate, adapterLoaded.PACK.PMOD.modDate);

        if (hipLoaded.PACK.PLAT == null)
        {
            Assert.Null(adapterLoaded.PACK.PLAT);
        }
        else
        {
            Assert.NotNull(adapterLoaded.PACK.PLAT);
            Assert.Equal(hipLoaded.PACK.PLAT.targetPlatform, adapterLoaded.PACK.PLAT.targetPlatform);
            Assert.Equal(hipLoaded.PACK.PLAT.targetPlatformName, adapterLoaded.PACK.PLAT.targetPlatformName);
            Assert.Equal(hipLoaded.PACK.PLAT.regionFormat, adapterLoaded.PACK.PLAT.regionFormat);
            Assert.Equal(hipLoaded.PACK.PLAT.language, adapterLoaded.PACK.PLAT.language);
            Assert.Equal(hipLoaded.PACK.PLAT.targetGame, adapterLoaded.PACK.PLAT.targetGame);
        }

        Assert.Equal(hipLoaded.DICT.ATOC.AINF.value, adapterLoaded.DICT.ATOC.AINF.value);
        Assert.Equal(hipLoaded.DICT.LTOC.LINF.value, adapterLoaded.DICT.LTOC.LINF.value);
        Assert.Equal(hipLoaded.DICT.LTOC.LHDRList.Count, adapterLoaded.DICT.LTOC.LHDRList.Count);
        for (int i = 0; i < hipLoaded.DICT.LTOC.LHDRList.Count; i++)
        {
            Assert.Equal(hipLoaded.DICT.LTOC.LHDRList[i].layerType, adapterLoaded.DICT.LTOC.LHDRList[i].layerType);
            Assert.Equal(hipLoaded.DICT.LTOC.LHDRList[i].LDBG.value, adapterLoaded.DICT.LTOC.LHDRList[i].LDBG.value);
            Assert.Equal(hipLoaded.DICT.LTOC.LHDRList[i].assetIDlist, adapterLoaded.DICT.LTOC.LHDRList[i].assetIDlist);
        }

        Assert.Equal(hipLoaded.DICT.ATOC.AHDRList.Count, adapterLoaded.DICT.ATOC.AHDRList.Count);
        foreach (var expectedAhdr in hipLoaded.DICT.ATOC.AHDRList)
        {
            var actualAhdr = Assert.Single(adapterLoaded.DICT.ATOC.AHDRList, a => a.assetID == expectedAhdr.assetID);
            Assert.Equal(expectedAhdr.assetType, actualAhdr.assetType);
            Assert.Equal(expectedAhdr.customAssetTypeCode, actualAhdr.customAssetTypeCode);
            Assert.Equal(expectedAhdr.flags, actualAhdr.flags);
            Assert.Equal(expectedAhdr.ADBG.alignment, actualAhdr.ADBG.alignment);
            Assert.Equal(expectedAhdr.ADBG.assetName, actualAhdr.ADBG.assetName);
            Assert.Equal(expectedAhdr.ADBG.assetFileName, actualAhdr.ADBG.assetFileName);
            Assert.Equal(expectedAhdr.ADBG.checksum, actualAhdr.ADBG.checksum);
            Assert.Equal(expectedAhdr.data, actualAhdr.data);
        }

        // INI format does not store HIPB metadata; missing HIPB defaults cleanly.
        Assert.NotNull(adapterLoaded.HIPB);
        Assert.Equal(0, adapterLoaded.HIPB.HasNoLayers);
        Assert.False(adapterLoaded.HIPB.VersionMismatch);
        Assert.Empty(adapterLoaded.HIPB.LayerNames);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void LoadFromIniRejectsUnsupportedIniVersion(int iniVersion)
    {
        var adapter = new EvilHopContainerAdapter();
        string iniDir = Path.Combine(directory, $"ini_v{iniVersion}");
        Directory.CreateDirectory(iniDir);
        string iniPath = Path.Combine(iniDir, "Settings.ini");
        File.WriteAllText(iniPath, $"Game=BFBB{Environment.NewLine}IniVersion={iniVersion}{Environment.NewLine}");

        Assert.Throws<InvalidDataException>(() => adapter.LoadFromIni(iniPath));
    }

    [Fact]
    public void LoadRebasesDpakOffsetWhenStreamStartsAtNonZeroPosition()
    {
        var adapter = new EvilHopContainerAdapter();
        var pack = ArchiveService.GeneratePACK(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var dict = new Section_DICT();
        var text = new Section_AHDR("offset_text", HipAssetType.Text, AHDRFlags.SOURCE_FILE, [0xDE, 0xAD, 0xBE, 0xEF, 0x42], Game.BFBB, HipPlatform.PS2);
        dict.ATOC.AHDRList.Add(text);
        dict.LTOC.LHDRList.Add(new Section_LHDR
        {
            layerType = LayerService.LayerTypeGenericToSpecific(LayerType.Default, GameVersion.BFBB),
            assetIDlist = [text.assetID],
            LDBG = new Section_LDBG(-1)
        });

        var container = new ArchiveContainer(GameVersion.BFBB, HipPlatform.PS2, pack, dict, new Section_HIPB());
        byte[] archiveBytes = adapter.SaveToBytes(container, includeHipb: false);

        byte[] prefix = new byte[96];
        Array.Fill(prefix, (byte)0x55);
        byte[] combined = [.. prefix, .. archiveBytes];

        using var ms = new MemoryStream(combined);
        ms.Position = prefix.Length;

        var loaded = adapter.Load(ms);
        Assert.Equal(GameVersion.BFBB, loaded.Game);
        Assert.Equal(HipPlatform.PS2, loaded.Platform);
        var loadedAsset = Assert.Single(loaded.DICT.ATOC.AHDRList, a => a.assetID == text.assetID);
        Assert.Equal(text.data, loadedAsset.data);
    }

    [Fact]
    public void LoadReadsN100FPrototypeArchiveWithoutDpakPaddingField()
    {
        static byte[] WriteBlock(string tag, Action<BigEndianBinaryWriter> writePayload)
        {
            using var payloadWriter = new BigEndianBinaryWriter();
            writePayload(payloadWriter);
            byte[] payload = payloadWriter.ToArray();

            using var blockWriter = new BigEndianBinaryWriter();
            blockWriter.Write(System.Text.Encoding.ASCII.GetBytes(tag));
            blockWriter.Write(payload.Length);
            blockWriter.Write(payload);
            return blockWriter.ToArray();
        }

        const uint assetId = 0x12345678;
        byte[] assetPayload = [0x11, 0x22, 0x33, 0x44, 0x55, 0x66];
        long createdUnix = new DateTimeOffset(2002, 4, 15, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

        byte[] hipa = WriteBlock("HIPA", _ => { });
        byte[] pack = WriteBlock("PACK", w =>
        {
            w.Write(WriteBlock("PVER", p => { p.Write(2); p.Write(1); p.Write(1); })); // ClientVersion.N100FPrototype = 1
            w.Write(WriteBlock("PFLG", p => p.Write(0x2E)));
            w.Write(WriteBlock("PCNT", p => { p.Write(1); p.Write(1); p.Write(0); p.Write(0); p.Write(0); }));
            w.Write(WriteBlock("PCRT", p =>
            {
                p.Write((int)createdUnix);
                p.Write(System.Text.Encoding.ASCII.GetBytes("Mon Apr 15 2002\0"));
            }));
            w.Write(WriteBlock("PMOD", p => p.Write((int)createdUnix)));
        });

        byte[] BuildDict(int assetOffset) => WriteBlock("DICT", w =>
        {
            w.Write(WriteBlock("ATOC", atoc =>
            {
                atoc.Write(WriteBlock("AINF", ainf => ainf.Write(0)));
                atoc.Write(WriteBlock("AHDR", ahdr =>
                {
                    ahdr.Write(assetId);
                    ahdr.Write(System.Text.Encoding.ASCII.GetBytes("TEXT"));
                    ahdr.Write(assetOffset);
                    ahdr.Write(assetPayload.Length);
                    ahdr.Write(0); // plus
                    ahdr.Write((int)AHDRFlags.SOURCE_FILE);
                    ahdr.Write(WriteBlock("ADBG", adbg =>
                    {
                        adbg.Write(0); // alignment
                        adbg.Write(System.Text.Encoding.ASCII.GetBytes("proto_text\0\0")); // 2-byte aligned
                        adbg.Write(new byte[] { 0, 0 }); // empty filename, 2-byte aligned
                        adbg.Write(0); // checksum
                    }));
                }));
            }));
            w.Write(WriteBlock("LTOC", ltoc =>
            {
                ltoc.Write(WriteBlock("LINF", linf => linf.Write(0)));
                ltoc.Write(WriteBlock("LHDR", lhdr =>
                {
                    lhdr.Write(0); // Default
                    lhdr.Write(1); // assetCount
                    lhdr.Write(assetId);
                    lhdr.Write(WriteBlock("LDBG", ldbg => ldbg.Write(-1)));
                }));
            }));
        });

        int preStrmLength = hipa.Length + pack.Length + BuildDict(0).Length;
        // STRM(8) + DHDR(12) + DPAK(8) = 28 bytes directly to payload (no padding-amount field)
        int dpakPayloadStart = preStrmLength + 28;
        byte[] dict = BuildDict(dpakPayloadStart);
        byte[] strm = WriteBlock("STRM", w =>
        {
            w.Write(WriteBlock("DHDR", dhdr => dhdr.Write(-1)));
            w.Write(WriteBlock("DPAK", dpak => dpak.Write(assetPayload)));
        });

        byte[] protoArchive = [.. hipa, .. pack, .. dict, .. strm];
        using var ms = new MemoryStream(protoArchive);
        var loaded = new EvilHopContainerAdapter().Load(ms);

        Assert.Equal(GameVersion.N100F, loaded.Game);
        Assert.Equal(HipPlatform.PS2, loaded.Platform);
        var loadedAsset = Assert.Single(loaded.DICT.ATOC.AHDRList);
        Assert.Equal(assetId, loadedAsset.assetID);
        Assert.Equal(assetPayload, loadedAsset.data);
    }

    [Fact]
    public void LoadAndSavePreserveIncrediblesBspLayerWithUnknownClientVersion()
    {
        var adapter = new EvilHopContainerAdapter();
        var pack = ArchiveService.GeneratePACK(Platform.PlayStation2, GameVersion.Incredibles, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        pack.PVER = new Section_PVER(2, 0x12345678, 1);

        var dict = new Section_DICT();
        var bsp = new Section_AHDR("level_bsp", HipAssetType.BSP, AHDRFlags.SOURCE_FILE, [0x01, 0x02, 0x03, 0x04], Game.Incredibles, HipPlatform.PS2);
        dict.ATOC.AHDRList.Add(bsp);
        int incrediblesBspLayerType = LayerService.LayerTypeGenericToSpecific(LayerType.BSP, GameVersion.Incredibles);
        Assert.Equal(3, incrediblesBspLayerType);
        dict.LTOC.LHDRList.Add(new Section_LHDR
        {
            layerType = incrediblesBspLayerType,
            assetIDlist = [bsp.assetID],
            LDBG = new Section_LDBG(-1)
        });

        var container = new ArchiveContainer(GameVersion.Incredibles, HipPlatform.PS2, pack, dict, new Section_HIPB());
        byte[] originalBytes = adapter.SaveToBytes(container, includeHipb: false);

        using var ms = new MemoryStream(originalBytes);
        var loaded = adapter.Load(ms, resolveAmbiguousGame: () => GameVersion.Incredibles);
        Assert.Equal(GameVersion.Incredibles, loaded.Game);
        Assert.Equal(HipPlatform.PS2, loaded.Platform);
        Assert.Equal(3, Assert.Single(loaded.DICT.LTOC.LHDRList).layerType);

        byte[] resavedBytes = adapter.SaveToBytes(loaded, includeHipb: false);
        using var ms2 = new MemoryStream(resavedBytes);
        var reloaded = adapter.Load(ms2, resolveAmbiguousGame: () => GameVersion.Incredibles);
        Assert.Equal(GameVersion.Incredibles, reloaded.Game);
        Assert.Equal(3, Assert.Single(reloaded.DICT.LTOC.LHDRList).layerType);
    }

    [Fact]
    public void LoadThrowsInvalidDataExceptionForUnrecognizedNonHipStream()
    {
        var adapter = new EvilHopContainerAdapter();
        byte[] notAHip = System.Text.Encoding.ASCII.GetBytes("NOT_A_HIP_ARCHIVE_AT_ALL");

        using var ms1 = new MemoryStream(notAHip);
        Assert.Throws<InvalidDataException>(() => adapter.Load(ms1));

        using var ms2 = new MemoryStream(notAHip);
        Assert.Throws<InvalidDataException>(() => adapter.Load(ms2, knownGame: GameVersion.BFBB));

        string badPath = Path.Combine(directory, "not_a_hip.hip");
        File.WriteAllBytes(badPath, notAHip);
        Assert.Throws<InvalidDataException>(() => Archive.Open(badPath, new ArchiveOpenOptions
        {
            ResolveUnknownGame = () => GameVersion.BFBB
        }));
    }

    [Fact]
    public void LoadPromptsWhenAmbiguousIncrediblesAndTssmTie()
    {
        // Incredibles/TSSM 2004 without HIPB sniffs as Ambiguous [Incredibles, TSSM],
        // which are distinct GameVersion values and must invoke resolveAmbiguousGame.
        var adapter = new EvilHopContainerAdapter();
        var pack = ArchiveService.GeneratePACK(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        var dict = new Section_DICT();
        var text = new Section_AHDR("tssm_inc_tie", HipAssetType.Text, AHDRFlags.SOURCE_FILE, [1, 2, 3, 4], Game.Incredibles, HipPlatform.PS2);
        dict.ATOC.AHDRList.Add(text);
        dict.LTOC.LHDRList.Add(new Section_LHDR
        {
            layerType = LayerService.LayerTypeGenericToSpecific(LayerType.Default, GameVersion.TSSM),
            assetIDlist = [text.assetID],
            LDBG = new Section_LDBG(-1)
        });

        string path = Path.Combine(directory, "incredibles_tssm_tie.hip");
        adapter.Save(new ArchiveContainer(GameVersion.TSSM, HipPlatform.PS2, pack, dict, new Section_HIPB()), path, includeHipb: false);

        // 1. Without callback or KnownGame: container.Game is null and Archive.Open throws.
        var unresolved = adapter.Load(path);
        Assert.Null(unresolved.Game);
        Assert.Throws<InvalidDataException>(() => Archive.Open(path));

        // 2. With ResolveUnknownGame selecting TSSM: callback is invoked and TSSM is preserved.
        int promptCount = 0;
        var promptedResult = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            ResolveUnknownGame = () =>
            {
                promptCount++;
                return GameVersion.TSSM;
            }
        });

        Assert.Equal(1, promptCount);
        Assert.Equal(GameVersion.TSSM, promptedResult.Archive.Game);
        var promptedAsset = Assert.Single(promptedResult.Archive.Assets);
        Assert.Equal(GameVersion.TSSM, promptedAsset.game);

        // 3. With KnownGame = TSSM: callback is NOT invoked and TSSM is preserved on archive and assets.
        bool promptedWithKnownGame = false;
        var knownGameResult = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownGame = GameVersion.TSSM,
            ResolveUnknownGame = () =>
            {
                promptedWithKnownGame = true;
                return GameVersion.Incredibles;
            }
        });

        Assert.False(promptedWithKnownGame);
        Assert.Equal(GameVersion.TSSM, knownGameResult.Archive.Game);
        var knownAsset = Assert.Single(knownGameResult.Archive.Assets);
        Assert.Equal(GameVersion.TSSM, knownAsset.game);
    }

    [Fact]
    public void LoadPromptsOnAmbiguousDistinctGamesUnlessKnownGameOrHipbProvidesIt()
    {
        // An archive with ClientVersion.Default, PackFlags.Default, no PLAT, year 2000, and no HIPB
        // sniffs as Ambiguous across distinct HipHopFile games (N100F vs Ratatouille).
        var adapter = new EvilHopContainerAdapter();
        var pack = ArchiveService.GeneratePACK(Platform.PlayStation2, GameVersion.Ratatouille, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2000");
        pack.PLAT = null;
        var dict = new Section_DICT();
        var bsp = new Section_AHDR("ambig_bsp", HipAssetType.BSP, AHDRFlags.SOURCE_FILE, [0x10, 0x20, 0x30, 0x40], Game.RatProto, HipPlatform.PS2);
        dict.ATOC.AHDRList.Add(bsp);
        int ratBspLayer = LayerService.LayerTypeGenericToSpecific(LayerType.BSP, GameVersion.Ratatouille);
        dict.LTOC.LHDRList.Add(new Section_LHDR
        {
            layerType = ratBspLayer,
            assetIDlist = [bsp.assetID],
            LDBG = new Section_LDBG(-1)
        });

        string ambiguousPath = Path.Combine(directory, "ambiguous_no_hipb.hip");
        adapter.Save(new ArchiveContainer(GameVersion.Ratatouille, HipPlatform.PS2, pack, dict, new Section_HIPB()), ambiguousPath, includeHipb: false);

        // 1. Without KnownGame, HIPB, or ResolveUnknownGame: no silent fallback (null, and Archive.Open throws).
        var unresolvedContainer = adapter.Load(ambiguousPath);
        Assert.Null(unresolvedContainer.Game);
        Assert.Throws<InvalidDataException>(() => Archive.Open(ambiguousPath, new ArchiveOpenOptions
        {
            KnownPlatform = Platform.PlayStation2
        }));

        // 2. With ResolveUnknownGame: dialog callback is invoked and chosen game is used.
        int promptCount = 0;
        var promptedResult = Archive.Open(ambiguousPath, new ArchiveOpenOptions
        {
            KnownPlatform = Platform.PlayStation2,
            ResolveUnknownGame = () =>
            {
                promptCount++;
                return GameVersion.Ratatouille;
            }
        });
        Assert.Equal(1, promptCount);
        Assert.Equal(GameVersion.Ratatouille, promptedResult.Archive.Game);
        Assert.Equal(LayerType.BSP, promptedResult.Archive.GetLayerTypeGeneric(0));

        // 3. With KnownGame: callback is NOT invoked and KnownGame is used.
        bool promptedWithKnownGame = false;
        var knownGameResult = Archive.Open(ambiguousPath, new ArchiveOpenOptions
        {
            KnownGame = GameVersion.Ratatouille,
            KnownPlatform = Platform.PlayStation2,
            ResolveUnknownGame = () =>
            {
                promptedWithKnownGame = true;
                return GameVersion.ROTU;
            }
        });
        Assert.False(promptedWithKnownGame);
        Assert.Equal(GameVersion.Ratatouille, knownGameResult.Archive.Game);

        // 4. With HIPB naming the game: callback is NOT invoked and HIPB game is used.
        string withHipbPath = Path.Combine(directory, "ambiguous_with_hipb.hip");
        var hipb = new Section_HIPB
        {
            ScoobyPlatform = HipPlatform.PS2,
            IncrediblesGame = Game.RatProto
        };
        adapter.Save(new ArchiveContainer(GameVersion.Ratatouille, HipPlatform.PS2, pack, dict, hipb), withHipbPath, includeHipb: true);

        bool promptedWithHipb = false;
        var hipbResult = Archive.Open(withHipbPath, new ArchiveOpenOptions
        {
            ResolveUnknownGame = () =>
            {
                promptedWithHipb = true;
                return GameVersion.ROTU;
            }
        });
        Assert.False(promptedWithHipb);
        Assert.Equal(GameVersion.Ratatouille, hipbResult.Archive.Game);
    }

    [Fact]
    public void LoadPreservesN100FPrototypeSniffOverridesWhenKnownGameIsProvided()
    {
        static byte[] WriteBlock(string tag, Action<BigEndianBinaryWriter> writePayload)
        {
            using var payloadWriter = new BigEndianBinaryWriter();
            writePayload(payloadWriter);
            byte[] payload = payloadWriter.ToArray();

            using var blockWriter = new BigEndianBinaryWriter();
            blockWriter.Write(System.Text.Encoding.ASCII.GetBytes(tag));
            blockWriter.Write(payload.Length);
            blockWriter.Write(payload);
            return blockWriter.ToArray();
        }

        const uint assetId = 0xCAFEBABE;
        byte[] assetPayload = [0xAA, 0xBB, 0xCC, 0xDD];
        long createdUnix = new DateTimeOffset(2002, 4, 15, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

        byte[] hipa = WriteBlock("HIPA", _ => { });
        byte[] pack = WriteBlock("PACK", w =>
        {
            w.Write(WriteBlock("PVER", p => { p.Write(2); p.Write(1); p.Write(1); })); // ClientVersion.N100FPrototype = 1
            w.Write(WriteBlock("PFLG", p => p.Write(0x2E)));
            w.Write(WriteBlock("PCNT", p => { p.Write(1); p.Write(1); p.Write(0); p.Write(0); p.Write(0); }));
            w.Write(WriteBlock("PCRT", p =>
            {
                p.Write((int)createdUnix);
                p.Write(System.Text.Encoding.ASCII.GetBytes("Mon Apr 15 2002\0"));
            }));
            w.Write(WriteBlock("PMOD", p => p.Write((int)createdUnix)));
        });

        byte[] BuildDict(int assetOffset) => WriteBlock("DICT", w =>
        {
            w.Write(WriteBlock("ATOC", atoc =>
            {
                atoc.Write(WriteBlock("AINF", ainf => ainf.Write(0)));
                atoc.Write(WriteBlock("AHDR", ahdr =>
                {
                    ahdr.Write(assetId);
                    ahdr.Write(System.Text.Encoding.ASCII.GetBytes("TEXT"));
                    ahdr.Write(assetOffset);
                    ahdr.Write(assetPayload.Length);
                    ahdr.Write(0);
                    ahdr.Write((int)AHDRFlags.SOURCE_FILE);
                    ahdr.Write(WriteBlock("ADBG", adbg =>
                    {
                        adbg.Write(0);
                        adbg.Write(System.Text.Encoding.ASCII.GetBytes("proto_known\0"));
                        adbg.Write(new byte[] { 0, 0 });
                        adbg.Write(0);
                    }));
                }));
            }));
            w.Write(WriteBlock("LTOC", ltoc =>
            {
                ltoc.Write(WriteBlock("LINF", linf => linf.Write(0)));
                ltoc.Write(WriteBlock("LHDR", lhdr =>
                {
                    lhdr.Write(0);
                    lhdr.Write(1);
                    lhdr.Write(assetId);
                    lhdr.Write(WriteBlock("LDBG", ldbg => ldbg.Write(-1)));
                }));
            }));
        });

        int dpakPayloadStart = hipa.Length + pack.Length + BuildDict(0).Length + 28;
        byte[] dict = BuildDict(dpakPayloadStart);
        byte[] strm = WriteBlock("STRM", w =>
        {
            w.Write(WriteBlock("DHDR", dhdr => dhdr.Write(-1)));
            w.Write(WriteBlock("DPAK", dpak => dpak.Write(assetPayload)));
        });

        using var ms = new MemoryStream([.. hipa, .. pack, .. dict, .. strm]);
        var loaded = new EvilHopContainerAdapter().Load(ms, knownGame: GameVersion.N100F);

        Assert.Equal(GameVersion.N100F, loaded.Game);
        Assert.Equal(HipPlatform.PS2, loaded.Platform);
        Assert.Equal(assetPayload, Assert.Single(loaded.DICT.ATOC.AHDRList).data);
    }

    [Fact]
    public void SaveSelectsTssmSerializerForTssmAndIncrediblesSerializerForIncredibles()
    {
        Assert.IsType<EvilHop.Serialization.TSSMSerializer>(EvilHopContainerAdapter.CreateSerializer(GameVersion.TSSM));
        Assert.IsType<EvilHop.Serialization.IncrediblesSerializer>(EvilHopContainerAdapter.CreateSerializer(GameVersion.Incredibles));

        var adapter = new EvilHopContainerAdapter();
        var pack = ArchiveService.GeneratePACK(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        var dict = new Section_DICT();
        var text = new Section_AHDR("tssm_text", HipAssetType.Text, AHDRFlags.SOURCE_FILE, [1, 2, 3, 4], Game.Incredibles, HipPlatform.PS2);
        dict.ATOC.AHDRList.Add(text);
        dict.LTOC.LHDRList.Add(new Section_LHDR
        {
            layerType = LayerService.LayerTypeGenericToSpecific(LayerType.Default, GameVersion.TSSM),
            assetIDlist = [text.assetID],
            LDBG = new Section_LDBG(-1)
        });

        var container = new ArchiveContainer(GameVersion.TSSM, HipPlatform.PS2, pack, dict, new Section_HIPB());
        Assert.Equal(GameVersion.TSSM, container.Game);
        Assert.Equal(Game.Incredibles, text.Game);

        byte[] saved = adapter.SaveToBytes(container, includeHipb: false);
        using var ms = new MemoryStream(saved);
        var reloaded = adapter.Load(ms, knownGame: GameVersion.TSSM);
        Assert.Equal(GameVersion.TSSM, reloaded.Game);
        Assert.Equal(HipPlatform.PS2, reloaded.Platform);
        Assert.Equal(text.data, Assert.Single(reloaded.DICT.ATOC.AHDRList).data);
    }

    [Fact]
    public void IniExportAndImportRoundTripTssmAndParseAllSupportedGameNames()
    {
        var adapter = new EvilHopContainerAdapter();
        var pack = ArchiveService.GeneratePACK(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        var dict = new Section_DICT();
        var text = new Section_AHDR("tssm_ini_text", HipAssetType.Text, AHDRFlags.SOURCE_FILE, [0x11, 0x22, 0x33], Game.Incredibles, HipPlatform.PS2);
        dict.ATOC.AHDRList.Add(text);
        dict.LTOC.LHDRList.Add(new Section_LHDR
        {
            layerType = LayerService.LayerTypeGenericToSpecific(LayerType.Default, GameVersion.TSSM),
            assetIDlist = [text.assetID],
            LDBG = new Section_LDBG(-1)
        });

        var container = new ArchiveContainer(GameVersion.TSSM, HipPlatform.PS2, pack, dict, new Section_HIPB());
        string exportDir = Path.Combine(directory, "tssm_ini");
        adapter.ExportToIni(container, exportDir);

        string iniPath = Path.Combine(exportDir, "Settings.ini");
        string iniContent = File.ReadAllText(iniPath);
        Assert.Contains("Game=TSSM", iniContent);

        var imported = adapter.LoadFromIni(iniPath);
        Assert.Equal(GameVersion.TSSM, imported.Game);
        Assert.Equal(HipPlatform.PS2, imported.Platform);
        var importedAhdr = Assert.Single(imported.DICT.ATOC.AHDRList);
        Assert.Equal(Game.Incredibles, importedAhdr.Game);
        Assert.Equal(text.data, importedAhdr.data);

        // Verify legacy and EvilHop game names all parse cleanly
        var cases = new (string IniName, GameVersion Expected)[]
        {
            ("Scooby", GameVersion.N100F),
            ("N100F", GameVersion.N100F),
            ("BFBB", GameVersion.BFBB),
            ("Incredibles", GameVersion.Incredibles),
            ("TSSM", GameVersion.TSSM),
            ("ROTU", GameVersion.ROTU),
            ("RatProto", GameVersion.Ratatouille),
            ("Ratatouille", GameVersion.Ratatouille),
        };

        foreach (var (iniName, expected) in cases)
        {
            string caseDir = Path.Combine(directory, "ini_parse_" + iniName);
            Directory.CreateDirectory(caseDir);
            string caseIni = Path.Combine(caseDir, "Settings.ini");
            string platLine = expected == GameVersion.N100F ? "" : $"PACK.PLAT.Target=PS2{Environment.NewLine}";
            File.WriteAllText(caseIni, $"Game={iniName}{Environment.NewLine}IniVersion=2{Environment.NewLine}{platLine}");

            var parsed = adapter.LoadFromIni(caseIni);
            Assert.Equal(expected, parsed.Game);
        }
    }

    [Fact]
    public void TssmGameVersionIsPreservedAcrossAssetServiceAndArchiveWorkflows()
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.TSSM,
            new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "Fri Oct 01 2004",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        int layerIndex = archive.AddLayer(LayerType.Default);

        // 1. ConvertRecordToAsset preserves TSSM
        byte[] emptyTextBytes = [0, 0, 0, 0, 0, 0, 0, 0];
        var record = new AssetRecord
        {
            AssetID = HipHopFile.Functions.BKDRHash("tssm_record"),
            AssetKind = new AssetKind(AssetType.Text),
            Flags = AHDRFlags.SOURCE_FILE,
            AssetName = "tssm_record",
            AssetFileName = "",
            Checksum = 0,
            Data = emptyTextBytes,
            Game = GameVersion.TSSM,
            Platform = Platform.PlayStation2
        };
        var fromRecord = AssetService.ConvertRecordToAsset(record, false, out _);
        Assert.Equal(GameVersion.TSSM, fromRecord.game);

        // 2. FromAHDR preserves TSSM via gameOverride
        var ahdr = AssetService.ToAHDR(record);
        var roundTrippedRecord = AssetService.FromAHDR(ahdr, GameVersion.TSSM);
        Assert.Equal(GameVersion.TSSM, roundTrippedRecord.Game);

        // 3. AddNewAsset + SetAssetData preserve TSSM
        archive.AddNewAsset(fromRecord, layerIndex);
        archive.SetAssetData(fromRecord.assetID, emptyTextBytes, GameVersion.TSSM, Platform.PlayStation2);
        Assert.Equal(GameVersion.TSSM, archive.GetAsset(fromRecord.assetID).game);

        // 4. DuplicateAssets preserves TSSM
        var duplicated = AssetService.DuplicateAssets(
            [archive.GetAsset(fromRecord.assetID)],
            Platform.PlayStation2,
            _ => layerIndex,
            archive.ContainsAsset,
            updateReferences: false).ToList();
        Assert.Equal(GameVersion.TSSM, Assert.Single(duplicated).asset.game);

        // 5. AssetsToClipboard + ClipboardToAssets preserve TSSM
        var clipboard = AssetService.AssetsToClipboard(
            [archive.GetAsset(fromRecord.assetID)],
            Platform.PlayStation2,
            (_, data) => data);
        var pasted = AssetService.ClipboardToAssets(
            Platform.PlayStation2,
            GameVersion.TSSM,
            updateRefs: false,
            replaceExisting: false,
            archive.ContainsAsset,
            isTemplate: false,
            clipboard);
        Assert.Equal(GameVersion.TSSM, Assert.Single(pasted).game);

        // 6. ArchiveTransformer.ImportHip preserves TSSM
        var importPack = ArchiveService.GeneratePACK(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "import");
        var importDict = new Section_DICT();
        var importAhdr = new Section_AHDR("tssm_imported", HipAssetType.Text, AHDRFlags.SOURCE_FILE, emptyTextBytes, Game.Incredibles, HipPlatform.PS2);
        importDict.ATOC.AHDRList.Add(importAhdr);
        importDict.LTOC.LHDRList.Add(new Section_LHDR
        {
            layerType = LayerService.LayerTypeGenericToSpecific(LayerType.Default, GameVersion.TSSM),
            assetIDlist = [importAhdr.assetID],
            LDBG = new Section_LDBG(-1)
        });
        var importContainer = new ArchiveContainer(GameVersion.TSSM, HipPlatform.PS2, importPack, importDict, new Section_HIPB());
        var importedIds = archive.Transformer.ImportHip(importContainer, forceOverwrite: true).ToList();
        uint importedId = Assert.Single(importedIds);
        Assert.Equal(GameVersion.TSSM, archive.GetAsset(importedId).game);

        // 7. Archive.Save builds an ArchiveContainer with Game == GameVersion.TSSM
        string savedPath = Path.Combine(directory, "tssm_workflow.hip");
        archive.Save(savedPath);
        var reopened = Archive.Open(savedPath, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownGame = GameVersion.TSSM
        });
        Assert.Equal(GameVersion.TSSM, reopened.Archive.Game);
        Assert.All(reopened.Archive.Assets, a => Assert.Equal(GameVersion.TSSM, a.game));
    }
}
