using EvilHop.Serialization;
using HipHopFile;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Dialogs;
using IndustrialPark.ArchiveEditors.Other;
using HipAssetType = HipHopFile.AssetType;
using HipPlatform = HipHopFile.Platform;

namespace IndustrialParkTest.Assets;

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

    private static Section_PACK BuildOraclePack(ArchivePackageMetadata package)
    {
        var pack = new Section_PACK
        {
            PVER = new Section_PVER(
                unchecked((int)package.SubVersion),
                unchecked((int)package.ClientVersion),
                unchecked((int)package.CompatVersion)),
            PFLG = new Section_PFLG(unchecked((int)package.Flags)),
            PCNT = new Section_PCNT(0, 0, 0, 0, 0),
            PCRT = new Section_PCRT(package.CreatedDate, package.CreatedDateString),
            PMOD = new Section_PMOD(package.ModifiedDate)
        };

        if (package.Platform != null)
        {
            pack.PLAT = new Section_PLAT
            {
                targetPlatform = package.Platform.PlatformId,
                targetPlatformName = package.Platform.PlatformName,
                regionFormat = package.Platform.Region,
                language = package.Platform.Language,
                targetGame = package.Platform.GameName
            };
        }

        return pack;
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
        var hipGame = ToHipGame(game);
        var hipPlatform = ToHipPlatform(platform);
        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var pack = BuildOraclePack(package);
        var dict = new Section_DICT();

        var customType = EvilHopExtensions.AssetTypeFromCode("X;Z ");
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

        var ahdrsById = dict.ATOC.AHDRList.ToDictionary(a => a.assetID);
        int expectedMaxAssetSize = dict.ATOC.AHDRList.Max(a => a.fileSize);
        int expectedMaxLayerSize = dict.LTOC.LHDRList.Max(l => l.assetIDlist.Sum(id => ahdrsById[id].fileSize + ahdrsById[id].plusValue));
        int expectedMaxXFormAssetSize = dict.ATOC.AHDRList
            .Where(a => (a.flags & AHDRFlags.READ_TRANSFORM) != 0)
            .Select(a => a.fileSize)
            .DefaultIfEmpty(0)
            .Max();
        PatchOraclePcnt(
            hipFileBytes,
            new Section_PCNT(
                dict.ATOC.AHDRList.Count,
                dict.LTOC.LHDRList.Count,
                expectedMaxAssetSize,
                expectedMaxLayerSize,
                expectedMaxXFormAssetSize));

        var textRecord = new AssetRecord("sample_text", AssetType.Text, AssetFlags.SourceFile, [0x01, 0x02, 0x03, 0x04, 0x05], game, platform);
        var customRecord = new AssetRecord("custom_asset", customType, AssetFlags.SourceFile, [0xAA, 0xBB, 0xCC], game, platform);
        var layers = new List<ArchiveLayerEntry>
        {
            new()
            {
                Type = LayerType.Default,
                AssetIds = [textRecord.AssetID, customRecord.AssetID],
                DebugValue = -1
            }
        };
        var containerHipb = new ArchiveHipbMetadata
        {
            HasNoLayers = 0,
            ScoobyPlatform = platform,
            IncrediblesGame = game,
            LayerNames = new Dictionary<int, string> { [0] = "MainLayer" }
        };

        var container = new ArchiveContainer(game, platform, package, [textRecord, customRecord], layers, hipb: containerHipb);
        var adapterBytes = adapter.SaveToBytes(container, includeHipb: true);

        Assert.Equal(hipFileBytes, adapterBytes);

        using var readStream = new MemoryStream(adapterBytes);
        var loaded = adapter.Load(
            readStream,
            resolveAmbiguousGame: game == GameVersion.Incredibles ? _ => GameVersion.Incredibles : null);
        Assert.Equal(game, loaded.Game);
        Assert.Equal(platform, loaded.Platform);
        Assert.Equal("MainLayer", loaded.Hipb.GetLayerName(0));
        Assert.Equal(2, loaded.Assets.Count);
        Assert.Equal((uint)expectedMaxAssetSize, loaded.Package.MaxAssetSize);
        Assert.Equal((uint)expectedMaxLayerSize, loaded.Package.MaxLayerSize);
        Assert.Equal((uint)expectedMaxXFormAssetSize, loaded.Package.MaxXFormAssetSize);

        var loadedCustom = Assert.Single(loaded.Assets, a => a.AssetID == customRecord.AssetID);
        Assert.Equal(customType, loadedCustom.AssetType);
        Assert.Equal("X;Z ", loadedCustom.GetAssetTypeCode());
        Assert.Equal(customRecord.Data, loadedCustom.Data);
    }

    [Fact]
    public void Ps2SramCommitLayoutOmitsHipHopFilePostSound2048Padding()
    {
        // Known AssetSession.Commit() layout difference vs HipHopFile:
        // On PS2 SRAM layers, HipHopFile inserts 2048-byte padding after the last Sound asset
        // whenever another asset follows it in the layer. EvilHop's AssetSession.Commit() aligns
        // each following asset by its own alignment (16 bytes for SoundInfo / default assets),
        // omitting HipHopFile's extra 2048-byte post-Sound gap while preserving exact asset payloads.
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            "test");

        byte[] soundBytes = [0x11, 0x22, 0x33, 0x44, 0x55];
        byte[] sndiBytes = [0xAA, 0xBB, 0xCC, 0xDD];

        var soundRecord = new AssetRecord("sfx_ps2", AssetType.Sound, AssetFlags.SourceFile, soundBytes, GameVersion.BFBB, Platform.PlayStation2);
        var sndiRecord = new AssetRecord("sndi_ps2", AssetType.SoundInfo, AssetFlags.SourceFile, sndiBytes, GameVersion.BFBB, Platform.PlayStation2);

        var layers = new List<ArchiveLayerEntry>
        {
            new()
            {
                Type = LayerType.SRAM,
                AssetIds = [soundRecord.AssetID, sndiRecord.AssetID],
                DebugValue = -1
            }
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            [soundRecord, sndiRecord],
            layers,
            hipb: new ArchiveHipbMetadata());

        byte[] evilHopBytes = adapter.SaveToBytes(container, includeHipb: false);

        // Build HipFile oracle for comparison.
        var pack = BuildOraclePack(package);
        var dict = new Section_DICT();
        var hipSound = new Section_AHDR("sfx_ps2", HipAssetType.Sound, AHDRFlags.SOURCE_FILE, soundBytes, Game.BFBB, HipPlatform.PS2);
        var hipSndi = new Section_AHDR("sndi_ps2", HipAssetType.SoundInfo, AHDRFlags.SOURCE_FILE, sndiBytes, Game.BFBB, HipPlatform.PS2);
        dict.ATOC.AHDRList.AddRange([hipSound, hipSndi]);
        dict.LTOC.LHDRList.Add(new Section_LHDR
        {
            layerType = LayerService.LayerTypeGenericToSpecific(LayerType.SRAM, GameVersion.BFBB),
            assetIDlist = [hipSound.assetID, hipSndi.assetID],
            LDBG = new Section_LDBG(-1)
        });
        _ = new HipFile(Game.BFBB, HipPlatform.PS2, pack, dict, new Section_HIPB()).ToBytes();

        var committedSound = Assert.Single(container.Assets, a => a.AssetID == soundRecord.AssetID);
        var committedSndi = Assert.Single(container.Assets, a => a.AssetID == sndiRecord.AssetID);

        // Sound sorts before SoundInfo in SRAM; EvilHop pads to 16 bytes (PlusValue = 11) rather than 2048 bytes (2043).
        Assert.Equal(11, committedSound.PlusValue);
        Assert.Equal(committedSound.FileOffset + 16, committedSndi.FileOffset);
        Assert.True(hipSound.plusValue == 2043 || hipSndi.fileOffset - hipSound.fileOffset == 2048);

        // Reloading the EvilHop-committed archive preserves exact bytes for both assets.
        using var ms = new MemoryStream(evilHopBytes);
        var reloaded = adapter.Load(ms);
        Assert.Equal(soundBytes, Assert.Single(reloaded.Assets, a => a.AssetID == soundRecord.AssetID).Data);
        Assert.Equal(sndiBytes, Assert.Single(reloaded.Assets, a => a.AssetID == sndiRecord.AssetID).Data);
    }

    [Theory]
    [InlineData("ABCD")]
    [InlineData("XYZ ")]
    [InlineData("\u00ffX\0 ")]
    public void ArchiveRoundTripPreservesCustomTypeCodesAndCustomDyna(string customCode)
    {
        var archive = new Archive(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", false, false, false);
        int layer = archive.AddLayer(LayerType.Default);

        var customType = EvilHopExtensions.AssetTypeFromCode(customCode);
        var customRecord = new AssetRecord("custom_asset", customType, AssetFlags.SourceFile, [1, 2, 3, 4, 5], GameVersion.BFBB, Platform.PlayStation2);
        archive.AddNewAsset(customRecord, layer);

        const uint unknownHash = 0x12345678;
        uint dynaId = AssetRecord.BKDRHash("custom_dyna");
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

        var dynaRecord = new AssetRecord("custom_dyna", AssetKind.FromDynamic((DynamicKind)unknownHash), AssetFlags.SourceFile, dynaBytes, GameVersion.BFBB, Platform.PlayStation2);
        archive.AddNewAsset(dynaRecord, layer);

        string hipPath = Path.Combine(directory, "custom.hip");
        archive.Save(hipPath);

        var loadedContainer = ArchiveContainerAdapter.Default.Load(hipPath);
        var reopened = new Archive(loadedContainer, hipPath, false, out _);

        var loadedCustom = Assert.IsType<AssetGeneric>(reopened.GetAsset(customRecord.AssetID));
        Assert.Equal(customType, loadedCustom.assetType);
        Assert.Equal(customCode, loadedCustom.assetType.GetCode());
        Assert.Equal(customRecord.Data, loadedCustom.Data);

        var loadedDyna = Assert.IsType<DynaGeneric>(reopened.GetAsset(dynaRecord.AssetID));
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

        var jspRecord = new AssetRecord("level_jsp", AssetType.JSP, AssetFlags.SourceFile, [0x10, 0x20, 0x30, 0x40], GameVersion.BFBB, Platform.GameCube);
        archive.AddNewAsset(jspRecord, bspLayer);

        string path = Path.Combine(directory, "jspinfo.hip");
        archive.Save(path);

        var loadedContainer = ArchiveContainerAdapter.Default.Load(path);
        var loadedJspInfoRecord = Assert.Single(loadedContainer.Assets, a => a.AssetID == jspInfo.assetID);
        var loadedJspRecord = Assert.Single(loadedContainer.Assets, a => a.AssetID == jspRecord.AssetID);

        Assert.Equal(AssetKind.JspInfo, loadedJspInfoRecord.AssetKind);
        Assert.Equal((AssetKind)AssetType.JSP, loadedJspRecord.AssetKind);

        var parsedJspInfo = Assert.IsType<AssetJSP_INFO>(AssetService.ConvertRecordToAsset(loadedJspInfoRecord, true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.Equal(jspInfo.assetID, parsedJspInfo.assetID);
    }

    [Fact]
    public void TypedDynaPassesBuildTestingThroughEvilHopRoundTrip()
    {
        var archive = new Archive(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", false, false, false);
        int layer = archive.AddLayer(LayerType.Default);

        var emptyRecord = new AssetRecord("typed_busstop", AssetKind.FromDynamic(DynamicKind.BusStop), AssetFlags.SourceFile, [], GameVersion.BFBB, Platform.PlayStation2);
        Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(emptyRecord, GameVersion.BFBB, Platform.PlayStation2, out var record));
        uint id = record.AssetID;
        byte[] bytes = record.Data;
        archive.AddNewAsset(record, layer);

        string path = Path.Combine(directory, "typed_dyna.hip");
        archive.Save(path);

        var container = ArchiveContainerAdapter.Default.Load(path);
        var loadedRecord = Assert.Single(container.Assets, a => a.AssetID == id);
        Assert.Equal(AssetKind.FromDynamic(DynamicKind.BusStop), loadedRecord.AssetKind);

        var host = Archive.CreateAssetHostForStorage(loadedRecord, GameVersion.BFBB, Platform.PlayStation2, testBuild: true, out var hostError);
        Assert.Equal(ErrorReason.NoError, hostError.reason);
        Assert.True(host.IsEvilHopBacked);
        Assert.Equal(bytes, host.ToAssetRecord(GameVersion.BFBB, Platform.PlayStation2).Data);

        var parsed = Assert.IsType<DynaGeneric>(AssetService.ConvertRecordToAsset(loadedRecord, true, out var error));
        Assert.Equal(ErrorReason.NotImplemented, error.reason);
        Assert.Equal(bytes, parsed.Serialize(Endianness.Little));
    }

    [Fact]
    public void HipbLayerNamesAutoLayersAndLegacySaveRoundTripCorrectly()
    {
        // 1. Custom layer names
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", false, false, false);
        int layer = archive.AddLayer(LayerType.Default);
        archive.RenameLayer(layer, "MyCustomLayer");
        archive.AddNewAsset(new AssetRecord("a1", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube), layer);

        string normalPath = Path.Combine(directory, "hipb_normal.hip");
        archive.Save(normalPath);

        var normalContainer = ArchiveContainerAdapter.Default.Load(normalPath);
        Assert.Equal(0, normalContainer.Hipb.HasNoLayers);
        Assert.Equal("MyCustomLayer", normalContainer.Hipb.GetLayerName(0));
        Assert.False(normalContainer.Hipb.VersionMismatch);

        // 2. LegacySave omits HIPB block completely
        archive.LegacySave = true;
        string legacyPath = Path.Combine(directory, "hipb_legacy.hip");
        archive.Save(legacyPath);

        byte[] legacyBytes = File.ReadAllBytes(legacyPath);
        Assert.DoesNotContain("HIPB", System.Text.Encoding.ASCII.GetString(legacyBytes));
        var legacyContainer = ArchiveContainerAdapter.Default.Load(legacyPath);
        Assert.Null(legacyContainer.Hipb.GetLayerName(0));
        Assert.Equal(0, legacyContainer.Hipb.HasNoLayers);

        // 3. AutoLayers sets HasNoLayers = 1
        var autoArchive = new Archive(Platform.PlayStation2, GameVersion.Incredibles, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", autoLayers: true, addDefaultAssets: false, subscriptions: false);
        autoArchive.AddNewAsset(new AssetRecord("a2", AssetType.Text, AssetFlags.SourceFile, [9, 8, 7], GameVersion.Incredibles, Platform.PlayStation2), -1);

        string autoPath = Path.Combine(directory, "hipb_auto.hip");
        autoArchive.Save(autoPath);

        var autoContainer = ArchiveContainerAdapter.Default.Load(autoPath, resolveAmbiguousGame: _ => GameVersion.Incredibles);
        Assert.Equal(1, autoContainer.Hipb.HasNoLayers);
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

        Assert.True(loaded.Hipb.VersionMismatch);
        Assert.Equal(4, loaded.Hipb.Version);
        Assert.Equal(1, loaded.Hipb.HasNoLayers);
    }

    [Fact]
    public void IniExportAndImportRoundTripThroughAdapter()
    {
        var archive = new Archive(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test", false, false, false);
        int layer = archive.AddLayer(LayerType.Default);
        var customType = EvilHopExtensions.AssetTypeFromCode("X;Z ");
        var custom = new AssetRecord("custom_ini", customType, AssetFlags.SourceFile, [4, 5, 6], GameVersion.BFBB, Platform.PlayStation2);
        archive.AddNewAsset(custom, layer);

        string unpackDir = Path.Combine(directory, "ini_out");
        archive.ExportToIni(unpackDir);

        string iniPath = Path.Combine(unpackDir, "Settings.ini");
        Assert.True(File.Exists(iniPath));

        var imported = ArchiveContainerAdapter.Default.LoadFromIni(iniPath);
        var loadedCustom = Assert.Single(imported.Assets, a => a.AssetID == custom.AssetID);
        Assert.Equal(customType, loadedCustom.AssetType);
        Assert.Equal("X;Z ", loadedCustom.GetAssetTypeCode());
        Assert.Equal(custom.Data, loadedCustom.Data);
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
        var hipGame = ToHipGame(game);
        var hipPlatform = ToHipPlatform(platform);
        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc), "Sat May 01 2004");
        var pack = BuildOraclePack(package);

        var dict = new Section_DICT();
        dict.ATOC.AINF = new Section_AINF(1);
        dict.LTOC.LINF = new Section_LINF(2);

        uint textId = AssetRecord.BKDRHash("zebra;text");
        var text = new Section_AHDR(
            textId,
            HipAssetType.Text,
            AHDRFlags.SOURCE_FILE,
            new Section_ADBG(16, "zebra;text", "levels/hb/hb01.hip", unchecked((int)0x1234ABCD)),
            [0x01, 0x02, 0x03, 0x04, 0x05],
            hipGame,
            hipPlatform);

        uint customId = AssetRecord.BKDRHash("alpha_custom");
        var customType = EvilHopExtensions.AssetTypeFromCode("X;Z ");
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

        uint dynaId = AssetRecord.BKDRHash("middle_dyna");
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

        var textRecord = new AssetRecord("zebra;text", AssetType.Text, AssetFlags.SourceFile, [0x01, 0x02, 0x03, 0x04, 0x05], game, platform, "levels/hb/hb01.hip", unchecked((int)0x1234ABCD), alignment: 16);
        var customRecord = new AssetRecord("alpha_custom", customType, AssetFlags.SourceVirtual, [0xAA, 0xBB, 0xCC], game, platform, "custom/asset.bin", 0x00ABCDEF, alignment: 32);
        var dynaRecord = new AssetRecord("middle_dyna", AssetKind.FromDynamic((DynamicKind)0x12345678u), AssetFlags.SourceFile, dynaData, game, platform, "dyna/custom.bin", 0x01020304, alignment: -1);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [textId, customId, dynaId], DebugValue = 42 },
            new() { Type = LayerType.Model, AssetIds = [], DebugValue = -1 }
        };
        var containerHipb = new ArchiveHipbMetadata
        {
            HasNoLayers = 0,
            ScoobyPlatform = platform,
            IncrediblesGame = game,
            LayerNames = new Dictionary<int, string> { [0] = "MainLayer" }
        };

        var container = new ArchiveContainer(game, platform, package, [textRecord, customRecord, dynaRecord], layers, assetTableInf: 1, layerTableInf: 2, hipb: containerHipb);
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
        Assert.Equal(FromHipPlatform(hipLoaded.platform), adapterLoaded.Platform);
        Assert.Equal(unchecked((uint)hipLoaded.PACK.PVER.subVersion), adapterLoaded.Package.SubVersion);
        Assert.Equal((ClientVersion)unchecked((uint)hipLoaded.PACK.PVER.clientVersion), adapterLoaded.Package.ClientVersion);
        Assert.Equal(unchecked((uint)hipLoaded.PACK.PVER.compatible), adapterLoaded.Package.CompatVersion);
        Assert.Equal((PackFlags)unchecked((uint)hipLoaded.PACK.PFLG.flags), adapterLoaded.Package.Flags);
        Assert.Equal(hipLoaded.PACK.PCRT.fileDate, adapterLoaded.Package.CreatedDate);
        Assert.Equal(hipLoaded.PACK.PCRT.dateString, adapterLoaded.Package.CreatedDateString);
        Assert.Equal(hipLoaded.PACK.PMOD.modDate, adapterLoaded.Package.ModifiedDate);

        if (hipLoaded.PACK.PLAT == null)
        {
            Assert.Null(adapterLoaded.Package.Platform);
        }
        else
        {
            Assert.NotNull(adapterLoaded.Package.Platform);
            Assert.Equal(hipLoaded.PACK.PLAT.targetPlatform, adapterLoaded.Package.Platform.PlatformId);
            Assert.Equal(hipLoaded.PACK.PLAT.targetPlatformName, adapterLoaded.Package.Platform.PlatformName);
            Assert.Equal(hipLoaded.PACK.PLAT.regionFormat, adapterLoaded.Package.Platform.Region);
            Assert.Equal(hipLoaded.PACK.PLAT.language, adapterLoaded.Package.Platform.Language);
            Assert.Equal(hipLoaded.PACK.PLAT.targetGame, adapterLoaded.Package.Platform.GameName);
        }

        Assert.Equal(hipLoaded.DICT.ATOC.AINF.value, adapterLoaded.AssetTableInf);
        Assert.Equal(hipLoaded.DICT.LTOC.LINF.value, adapterLoaded.LayerTableInf);
        Assert.Equal(hipLoaded.DICT.LTOC.LHDRList.Count, adapterLoaded.Layers.Count);
        for (int i = 0; i < hipLoaded.DICT.LTOC.LHDRList.Count; i++)
        {
            Assert.Equal(hipLoaded.DICT.LTOC.LHDRList[i].layerType, LayerService.LayerTypeGenericToSpecific(adapterLoaded.Layers[i].Type, game));
            Assert.Equal(hipLoaded.DICT.LTOC.LHDRList[i].LDBG.value, adapterLoaded.Layers[i].DebugValue);
            Assert.Equal(hipLoaded.DICT.LTOC.LHDRList[i].assetIDlist, adapterLoaded.Layers[i].AssetIds);
        }

        Assert.Equal(hipLoaded.DICT.ATOC.AHDRList.Count, adapterLoaded.Assets.Count);
        foreach (var expectedAhdr in hipLoaded.DICT.ATOC.AHDRList)
        {
            var actualRecord = Assert.Single(adapterLoaded.Assets, a => a.AssetID == expectedAhdr.assetID);
            Assert.Equal(AssetTypeFromAhdr(expectedAhdr), actualRecord.AssetType);
            if (expectedAhdr.assetType == HipAssetType.Custom)
                Assert.Equal(expectedAhdr.customAssetTypeCode, actualRecord.GetAssetTypeCode());
            Assert.Equal((AssetFlags)unchecked((uint)expectedAhdr.flags), actualRecord.Flags);
            Assert.Equal(expectedAhdr.ADBG.alignment, actualRecord.Alignment);
            Assert.Equal(expectedAhdr.ADBG.assetName, actualRecord.AssetName);
            Assert.Equal(expectedAhdr.ADBG.assetFileName, actualRecord.AssetFileName);
            Assert.Equal(expectedAhdr.ADBG.checksum, actualRecord.Checksum);
            Assert.Equal(expectedAhdr.data, actualRecord.Data);
        }

        // INI format does not store HIPB metadata; missing HIPB defaults cleanly.
        Assert.NotNull(adapterLoaded.Hipb);
        Assert.Equal(0, adapterLoaded.Hipb.HasNoLayers);
        Assert.False(adapterLoaded.Hipb.VersionMismatch);
        Assert.Empty(adapterLoaded.Hipb.LayerNames);

        // Legacy Settings.ini without FormatProfile.* keys leaves FormatProfile null.
        Assert.Null(adapterLoaded.FormatProfile);
    }

    [Theory]
    [InlineData(GameVersion.N100F, Platform.PlayStation2)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.Incredibles, Platform.Xbox)]
    public void ExportToIni_WithExplicitRetailDefaultFormatProfile_MatchesHipHopFileByteForByte(
        GameVersion game,
        Platform platform)
    {
        var adapter = new EvilHopContainerAdapter();
        var hipGame = ToHipGame(game);
        var hipPlatform = ToHipPlatform(platform);

        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2004, 1, 2, 3, 4, 5, DateTimeKind.Utc), "Fri Jan 02 03:04:05 2004");
        var pack = new Section_PACK
        {
            PVER = new Section_PVER(unchecked((int)package.SubVersion), unchecked((int)package.ClientVersion), unchecked((int)package.CompatVersion)),
            PFLG = new Section_PFLG(unchecked((int)package.Flags)),
            PCNT = new Section_PCNT(),
            PCRT = new Section_PCRT(package.CreatedDate, package.CreatedDateString),
            PMOD = new Section_PMOD(package.ModifiedDate),
            PLAT = package.Platform == null
                ? null
                : new Section_PLAT
                {
                    targetPlatform = package.Platform.PlatformId,
                    targetPlatformName = package.Platform.PlatformName,
                    regionFormat = package.Platform.Region,
                    language = package.Platform.Language,
                    targetGame = package.Platform.GameName
                }
        };

        var textRecord = new AssetRecord("retail_text", AssetType.Text, AssetFlags.SourceFile, [0x01, 0x02, 0x03], game, platform, "text/retail.txt", 0x12345678, alignment: 16);
        var dict = new Section_DICT
        {
            ATOC = new Section_ATOC
            {
                AINF = new Section_AINF(0),
                AHDRList =
                [
                    new Section_AHDR(
                        textRecord.AssetID,
                        HipAssetType.Text,
                        AHDRFlags.SOURCE_FILE,
                        new Section_ADBG(16, "retail_text", "text/retail.txt", 0x12345678),
                        textRecord.Data,
                        hipGame,
                        hipPlatform)
                ]
            },
            LTOC = new Section_LTOC
            {
                LINF = new Section_LINF(0),
                LHDRList =
                [
                    new Section_LHDR
                    {
                        layerType = LayerService.LayerTypeGenericToSpecific(LayerType.Default, game),
                        assetIDlist = [textRecord.AssetID],
                        LDBG = new Section_LDBG(-1)
                    }
                ]
            }
        };

        string hipDir = Path.Combine(directory, $"retail_hip_{game}_{platform}");
        string adapterDir = Path.Combine(directory, $"retail_adapter_{game}_{platform}");

        var hipFile = new HipFile(hipGame, hipPlatform, pack, dict, new Section_HIPB());
        hipFile.ToIni(hipDir, multiFolder: true, alphabetical: true);

        var retailProfile = Serializer.Create(game, platform).Profile;
        var container = new ArchiveContainer(
            game,
            platform,
            package,
            [textRecord],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [textRecord.AssetID], DebugValue = -1 }],
            formatProfile: retailProfile);

        adapter.ExportToIni(container, adapterDir, multiFolder: true, alphabetical: true);

        string hipIni = File.ReadAllText(Path.Combine(hipDir, "Settings.ini"));
        string adapterIni = File.ReadAllText(Path.Combine(adapterDir, "Settings.ini"));
        Assert.Equal(hipIni, adapterIni);
        Assert.DoesNotContain("FormatProfile.", adapterIni);
    }

    [Fact]
    public void LoadFromIni_FormatProfileOverridesBeforeGame_AndPlatformFieldOrder_AreApplied()
    {
        var adapter = new EvilHopContainerAdapter();
        string iniDir = Path.Combine(directory, "ini_profile_order");
        Directory.CreateDirectory(iniDir);
        string iniPath = Path.Combine(iniDir, "Settings.ini");

        File.WriteAllLines(iniPath,
        [
            "FormatProfile.PlatformFieldOrder=LanguageRegion",
            "FormatProfile.UIHasForceAlphaWrite=False",
            "FormatProfile.FlameEmitterHasSound=False",
            "Game=Incredibles",
            "IniVersion=2",
            "PACK.PVER=2;655375;1",
            "PACK.PFLG=46",
            "PACK.PCRT=0;test",
            "PACK.PLAT.Target=GC",
            "PACK.PLAT.RegionFormat=NTSC",
            "PACK.PLAT.Language=US Common",
            "PACK.PLAT.TargetGame=Incredibles",
            "DICT.ATOC.AINF=0",
            "DICT.LTOC.LINF=0",
        ]);

        var loaded = adapter.LoadFromIni(iniPath);
        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(GameVersion.Incredibles, loaded.Game);
        Assert.Equal(Platform.GameCube, loaded.Platform);

        var expected = Serializer.Create(GameVersion.Incredibles, Platform.GameCube).Profile with
        {
            PlatformFieldOrder = PlatformFieldOrder.LanguageRegion,
            UIHasForceAlphaWrite = false,
            FlameEmitterHasSound = false,
        };
        Assert.Equal(expected, loaded.FormatProfile);
    }

    [Fact]
    public void LoadFromIni_MalformedAndUnknownFormatProfileEntries_ReportDiagnosticsWithoutThrowing()
    {
        var adapter = new EvilHopContainerAdapter();
        string iniDir = Path.Combine(directory, "ini_profile_diagnostics");
        Directory.CreateDirectory(iniDir);
        string iniPath = Path.Combine(iniDir, "Settings.ini");

        File.WriteAllLines(iniPath,
        [
            "Game=Incredibles",
            "IniVersion=2",
            "PACK.PVER=2;655375;1",
            "PACK.PFLG=46",
            "PACK.PCRT=0;test",
            "PACK.PLAT.Target=GC",
            "PACK.PLAT.RegionFormat=NTSC",
            "PACK.PLAT.Language=US Common",
            "PACK.PLAT.TargetGame=Incredibles",
            "FormatProfile.MissingEquals",
            "FormatProfile.UnknownFlag=True",
            "FormatProfile.UIHasForceAlphaWrite=NotABool",
            "FormatProfile.PlatformFieldOrder=NotAnOrder",
            "FormatProfile.FlameEmitterHasSound=False",
            "DICT.ATOC.AINF=0",
            "DICT.LTOC.LINF=0",
        ]);

        var callbackDiagnostics = new List<ArchiveDiagnostic>();
        var loaded = adapter.LoadFromIni(iniPath, callbackDiagnostics.Add);

        Assert.Equal(4, callbackDiagnostics.Count);
        Assert.Equal(4, loaded.Diagnostics.Count);
        Assert.Contains(loaded.Diagnostics, d => d.Code == "INI_INVALID_FORMAT_PROFILE" && d.Message.Contains("MissingEquals"));
        Assert.Contains(loaded.Diagnostics, d => d.Code == "INI_UNKNOWN_FORMAT_PROFILE_KEY" && d.Message.Contains("UnknownFlag"));
        Assert.Contains(loaded.Diagnostics, d => d.Code == "INI_INVALID_FORMAT_PROFILE" && d.Message.Contains("UIHasForceAlphaWrite"));
        Assert.Contains(loaded.Diagnostics, d => d.Code == "INI_INVALID_FORMAT_PROFILE" && d.Message.Contains("PlatformFieldOrder"));

        var expected = Serializer.Create(GameVersion.Incredibles, Platform.GameCube).Profile with
        {
            FlameEmitterHasSound = false,
        };
        Assert.Equal(expected, loaded.FormatProfile);

        // When only invalid/unknown FormatProfile entries exist, FormatProfile stays null.
        string onlyBadDir = Path.Combine(directory, "ini_profile_only_bad");
        Directory.CreateDirectory(onlyBadDir);
        string onlyBadPath = Path.Combine(onlyBadDir, "Settings.ini");
        File.WriteAllLines(onlyBadPath,
        [
            "Game=BFBB",
            "IniVersion=2",
            "FormatProfile.UnknownFlag=True",
            "FormatProfile.StreamDataHasPaddingField=InvalidBool",
        ]);

        var onlyBadLoaded = adapter.LoadFromIni(onlyBadPath);
        Assert.Equal(2, onlyBadLoaded.Diagnostics.Count);
        Assert.Null(onlyBadLoaded.FormatProfile);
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
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var text = new AssetRecord("offset_text", AssetType.Text, AssetFlags.SourceFile, [0xDE, 0xAD, 0xBE, 0xEF, 0x42], GameVersion.BFBB, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };

        var container = new ArchiveContainer(GameVersion.BFBB, Platform.PlayStation2, package, [text], layers, hipb: new ArchiveHipbMetadata());
        byte[] archiveBytes = adapter.SaveToBytes(container, includeHipb: false);

        byte[] prefix = new byte[96];
        Array.Fill(prefix, (byte)0x55);
        byte[] combined = [.. prefix, .. archiveBytes];

        using var ms = new MemoryStream(combined);
        ms.Position = prefix.Length;

        var loaded = adapter.Load(ms);
        Assert.Equal(GameVersion.BFBB, loaded.Game);
        Assert.Equal(Platform.PlayStation2, loaded.Platform);
        var loadedAsset = Assert.Single(loaded.Assets, a => a.AssetID == text.AssetID);
        Assert.Equal(text.Data, loadedAsset.Data);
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
                    ahdr.Write((int)AssetFlags.SourceFile);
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
        Assert.Equal(Platform.PlayStation2, loaded.Platform);
        var loadedAsset = Assert.Single(loaded.Assets);
        Assert.Equal(assetId, loadedAsset.AssetID);
        Assert.Equal(assetPayload, loadedAsset.Data);
    }

    [Fact]
    public void LoadAndSavePreserveIncrediblesBspLayerWithUnknownClientVersion()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.Incredibles, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004") with
        {
            SubVersion = 2,
            ClientVersion = (ClientVersion)0x12345678u,
            CompatVersion = 1
        };

        var bsp = new AssetRecord("level_bsp", AssetType.BSP, AssetFlags.SourceFile, [0x01, 0x02, 0x03, 0x04], GameVersion.Incredibles, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.BSP, AssetIds = [bsp.AssetID], DebugValue = -1 }
        };

        var container = new ArchiveContainer(GameVersion.Incredibles, Platform.PlayStation2, package, [bsp], layers, hipb: new ArchiveHipbMetadata());
        byte[] originalBytes = adapter.SaveToBytes(container, includeHipb: false);

        using var ms = new MemoryStream(originalBytes);
        var loaded = adapter.Load(ms, resolveAmbiguousGame: _ => GameVersion.Incredibles);
        Assert.Equal(GameVersion.Incredibles, loaded.Game);
        Assert.Equal(Platform.PlayStation2, loaded.Platform);
        Assert.Equal(LayerType.BSP, Assert.Single(loaded.Layers).Type);

        byte[] resavedBytes = adapter.SaveToBytes(loaded, includeHipb: false);
        using var ms2 = new MemoryStream(resavedBytes);
        var reloaded = adapter.Load(ms2, resolveAmbiguousGame: _ => GameVersion.Incredibles);
        Assert.Equal(GameVersion.Incredibles, reloaded.Game);
        Assert.Equal(LayerType.BSP, Assert.Single(reloaded.Layers).Type);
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
            ResolveUnknownGame = _ => GameVersion.BFBB
        }));
    }

    [Fact]
    public void LoadPromptsWhenAmbiguousIncrediblesAndTssmTie()
    {
        // Incredibles/TSSM 2004 without HIPB sniffs as Ambiguous [Incredibles, TSSM],
        // which are distinct GameVersion values and must invoke resolveAmbiguousGame.
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        var text = new AssetRecord("tssm_inc_tie", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.TSSM, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };

        string path = Path.Combine(directory, "incredibles_tssm_tie.hip");
        adapter.Save(new ArchiveContainer(GameVersion.TSSM, Platform.PlayStation2, package, [text], layers, hipb: new ArchiveHipbMetadata()), path, includeHipb: false);

        // 1. Without callback or KnownGame: container.Game is null and Archive.Open throws.
        var unresolved = adapter.Load(path);
        Assert.Null(unresolved.Game);
        Assert.Throws<InvalidDataException>(() => Archive.Open(path));

        // 2. With ResolveUnknownGame selecting TSSM: callback is invoked with [Incredibles, TSSM] and TSSM is preserved.
        int promptCount = 0;
        IReadOnlyList<GameVersion> receivedCandidates = null;
        var promptedResult = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            ResolveUnknownGame = candidates =>
            {
                promptCount++;
                receivedCandidates = candidates;
                return GameVersion.TSSM;
            }
        });

        Assert.Equal(1, promptCount);
        Assert.NotNull(receivedCandidates);
        Assert.Equal(2, receivedCandidates.Count);
        Assert.Equal(
            new HashSet<GameVersion> { GameVersion.Incredibles, GameVersion.TSSM },
            receivedCandidates.ToHashSet());
        Assert.Equal(GameVersion.TSSM, promptedResult.Archive.Game);
        var promptedAsset = Assert.Single(promptedResult.Archive.Assets);
        Assert.Equal(GameVersion.TSSM, promptedAsset.game);

        // 3. With KnownGame = TSSM: callback is NOT invoked and TSSM is preserved on archive and assets.
        bool promptedWithKnownGame = false;
        var knownGameResult = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownGame = GameVersion.TSSM,
            ResolveUnknownGame = _ =>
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
        // sniffs as Ambiguous across all six games under EvilHop v0.9.0
        // (N100F, BFBB, Incredibles, TSSM, ROTU, and Ratatouille).
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.Ratatouille, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2000") with
        {
            Platform = null
        };
        var bsp = new AssetRecord("ambig_bsp", AssetType.BSP, AssetFlags.SourceFile, [0x10, 0x20, 0x30, 0x40], GameVersion.Ratatouille, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.BSP, AssetIds = [bsp.AssetID], DebugValue = -1 }
        };

        string ambiguousPath = Path.Combine(directory, "ambiguous_no_hipb.hip");
        adapter.Save(new ArchiveContainer(GameVersion.Ratatouille, Platform.PlayStation2, package, [bsp], layers, hipb: new ArchiveHipbMetadata()), ambiguousPath, includeHipb: false);

        // 1. Without KnownGame, HIPB, or ResolveUnknownGame: no silent fallback (null, and Archive.Open throws).
        var unresolvedContainer = adapter.Load(ambiguousPath);
        Assert.Null(unresolvedContainer.Game);
        Assert.Throws<InvalidDataException>(() => Archive.Open(ambiguousPath, new ArchiveOpenOptions
        {
            KnownPlatform = Platform.PlayStation2
        }));

        // 2. With ResolveUnknownGame: dialog callback is invoked with all 6 tied games and chosen game is used.
        int promptCount = 0;
        IReadOnlyList<GameVersion> receivedCandidates = null;
        var promptedResult = Archive.Open(ambiguousPath, new ArchiveOpenOptions
        {
            KnownPlatform = Platform.PlayStation2,
            ResolveUnknownGame = candidates =>
            {
                promptCount++;
                receivedCandidates = candidates;
                return GameVersion.Ratatouille;
            }
        });
        Assert.Equal(1, promptCount);
        Assert.NotNull(receivedCandidates);
        Assert.Equal(6, receivedCandidates.Count);
        Assert.Equal(
            new HashSet<GameVersion>
            {
                GameVersion.N100F,
                GameVersion.BFBB,
                GameVersion.Incredibles,
                GameVersion.TSSM,
                GameVersion.ROTU,
                GameVersion.Ratatouille
            },
            receivedCandidates.ToHashSet());
        Assert.Equal(GameVersion.Ratatouille, promptedResult.Archive.Game);
        Assert.Equal(LayerType.BSP, promptedResult.Archive.GetLayerTypeGeneric(0));

        // 3. With KnownGame: callback is NOT invoked and KnownGame is used.
        bool promptedWithKnownGame = false;
        var knownGameResult = Archive.Open(ambiguousPath, new ArchiveOpenOptions
        {
            KnownGame = GameVersion.Ratatouille,
            KnownPlatform = Platform.PlayStation2,
            ResolveUnknownGame = _ =>
            {
                promptedWithKnownGame = true;
                return GameVersion.ROTU;
            }
        });
        Assert.False(promptedWithKnownGame);
        Assert.Equal(GameVersion.Ratatouille, knownGameResult.Archive.Game);

        // 4. With HIPB naming the game: callback is NOT invoked and HIPB game is used.
        string withHipbPath = Path.Combine(directory, "ambiguous_with_hipb.hip");
        var hipb = new ArchiveHipbMetadata
        {
            ScoobyPlatform = Platform.PlayStation2,
            IncrediblesGame = GameVersion.Ratatouille
        };
        adapter.Save(new ArchiveContainer(GameVersion.Ratatouille, Platform.PlayStation2, package, [bsp], layers, hipb: hipb), withHipbPath, includeHipb: true);

        bool promptedWithHipb = false;
        var hipbResult = Archive.Open(withHipbPath, new ArchiveOpenOptions
        {
            ResolveUnknownGame = _ =>
            {
                promptedWithHipb = true;
                return GameVersion.ROTU;
            }
        });
        Assert.False(promptedWithHipb);
        Assert.Equal(GameVersion.Ratatouille, hipbResult.Archive.Game);
    }

    [Fact]
    public void LoadPassesFourWayTieCandidatesForMarkerlessArchiveWithPlatAndOutOfRangeDate()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(
            Platform.GameCube,
            GameVersion.ROTU,
            new DateTime(2020, 1, 15, 0, 0, 0, DateTimeKind.Utc),
            "2020/01/15");
        var text = new AssetRecord("four_way_tie", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.ROTU, Platform.GameCube);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };

        string path = Path.Combine(directory, "four_way_tie.hip");
        adapter.Save(new ArchiveContainer(GameVersion.ROTU, Platform.GameCube, package, [text], layers, hipb: new ArchiveHipbMetadata()), path, includeHipb: false);

        IReadOnlyList<GameVersion> receivedCandidates = null;
        int promptCount = 0;
        var loaded = adapter.Load(path, resolveAmbiguousGame: candidates =>
        {
            promptCount++;
            receivedCandidates = candidates;
            return GameVersion.ROTU;
        });

        Assert.Equal(1, promptCount);
        Assert.NotNull(receivedCandidates);
        Assert.Equal(4, receivedCandidates.Count);
        Assert.Equal(
            new HashSet<GameVersion> { GameVersion.Incredibles, GameVersion.TSSM, GameVersion.ROTU, GameVersion.Ratatouille },
            receivedCandidates.ToHashSet());
        Assert.Equal(GameVersion.ROTU, loaded.Game);
    }

    [Theory]
    [InlineData(GameVersion.N100F)]
    [InlineData(GameVersion.BFBB)]
    public void LoadPassesSixWayTieCandidatesAndAllowsSelectingN100FOrBfbb(GameVersion chosenGame)
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.Ratatouille, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2000") with
        {
            Platform = null
        };
        var text = new AssetRecord("six_way_tie", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.Ratatouille, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };

        string path = Path.Combine(directory, $"six_way_tie_{chosenGame}.hip");
        adapter.Save(new ArchiveContainer(GameVersion.Ratatouille, Platform.PlayStation2, package, [text], layers, hipb: new ArchiveHipbMetadata()), path, includeHipb: false);

        IReadOnlyList<GameVersion> receivedCandidates = null;
        int promptCount = 0;
        var result = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownPlatform = Platform.PlayStation2,
            ResolveUnknownGame = candidates =>
            {
                promptCount++;
                receivedCandidates = candidates;
                return chosenGame;
            }
        });

        Assert.Equal(1, promptCount);
        Assert.NotNull(receivedCandidates);
        Assert.Equal(6, receivedCandidates.Count);
        Assert.Contains(GameVersion.N100F, receivedCandidates);
        Assert.Contains(GameVersion.BFBB, receivedCandidates);
        Assert.Equal(chosenGame, result.Archive.Game);
    }

    [Fact]
    public void LoadAndArchiveOpenAbortWithOperationCanceledExceptionWhenResolverReturnsNull()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        var text = new AssetRecord("cancel_tie", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.TSSM, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };

        string path = Path.Combine(directory, "cancel_tie.hip");
        adapter.Save(new ArchiveContainer(GameVersion.TSSM, Platform.PlayStation2, package, [text], layers, hipb: new ArchiveHipbMetadata()), path, includeHipb: false);

        int adapterCalls = 0;
        Assert.Throws<OperationCanceledException>(() =>
            adapter.Load(path, resolveAmbiguousGame: _ =>
            {
                adapterCalls++;
                return null;
            }));
        Assert.Equal(1, adapterCalls);

        int openCalls = 0;
        Assert.Throws<OperationCanceledException>(() =>
            Archive.Open(path, new ArchiveOpenOptions
            {
                Subscriptions = false,
                ResolveUnknownGame = _ =>
                {
                    openCalls++;
                    return null;
                }
            }));
        Assert.Equal(1, openCalls);
    }

    [Fact]
    public async Task ArchiveIoCoordinatorMarksOpenCanceledWithoutErrorWhenGameResolverReturnsNull()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        var text = new AssetRecord("coordinator_cancel", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.TSSM, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };

        string path = Path.Combine(directory, "coordinator_cancel.hip");
        adapter.Save(new ArchiveContainer(GameVersion.TSSM, Platform.PlayStation2, package, [text], layers, hipb: new ArchiveHipbMetadata()), path, includeHipb: false);

        int resolverCalls = 0;
        using var coordinator = new ArchiveIoCoordinator();
        var outcome = await coordinator.RunAsync(
            "Opening coordinator_cancel.hip",
            (_, _) =>
            {
                var result = Archive.Open(path, new ArchiveOpenOptions
                {
                    Subscriptions = false,
                    ResolveUnknownGame = _ =>
                    {
                        resolverCalls++;
                        return null;
                    }
                });
                return Task.FromResult(result);
            },
            cancellable: false,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, resolverCalls);
        Assert.True(outcome.Executed);
        Assert.True(outcome.Canceled);
        Assert.Null(outcome.Error);
        Assert.Null(outcome.Result);
    }

    [Fact]
    public void LoadAmbiguousTssmWithHipbNarrowsCandidatesToIncrediblesAndTssm()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        var text = new AssetRecord("tssm_hipb_ambig", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.TSSM, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };
        var hipb = new ArchiveHipbMetadata
        {
            ScoobyPlatform = Platform.PlayStation2,
            IncrediblesGame = GameVersion.TSSM
        };

        string path = Path.Combine(directory, "tssm_hipb_ambig.hip");
        adapter.Save(new ArchiveContainer(GameVersion.TSSM, Platform.PlayStation2, package, [text], layers, hipb), path, includeHipb: true);

        // 1. Without resolver: container.Game is null and Archive.Open throws InvalidDataException.
        var unresolved = adapter.Load(path);
        Assert.Null(unresolved.Game);
        Assert.Throws<InvalidDataException>(() => { _ = Archive.Open(path); });

        // 2. With resolver selecting TSSM: invoked once with exact [Incredibles, TSSM] and TSSM is preserved.
        int selectCalls = 0;
        IReadOnlyList<GameVersion> receivedCandidates = null;
        var resolvedContainer = adapter.Load(path, resolveAmbiguousGame: candidates =>
        {
            selectCalls++;
            receivedCandidates = candidates;
            return GameVersion.TSSM;
        });

        Assert.Equal(1, selectCalls);
        Assert.Equal([GameVersion.Incredibles, GameVersion.TSSM], receivedCandidates);
        Assert.Equal(GameVersion.TSSM, resolvedContainer.Game);

        var openResult = Archive.Open(path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            ResolveUnknownGame = candidates =>
            {
                Assert.Equal([GameVersion.Incredibles, GameVersion.TSSM], candidates);
                return GameVersion.TSSM;
            }
        });
        Assert.Equal(GameVersion.TSSM, openResult.Archive.Game);
        Assert.Equal(GameVersion.TSSM, Assert.Single(openResult.Archive.Assets).game);

        // 3. With resolver returning null: throws OperationCanceledException after 1 call.
        int cancelCalls = 0;
        Assert.Throws<OperationCanceledException>(() =>
        {
            _ = adapter.Load(path, resolveAmbiguousGame: _ =>
            {
                cancelCalls++;
                return null;
            });
        });
        Assert.Equal(1, cancelCalls);
    }

    [Fact]
    public void LoadResolvedTssmWithHipbAndUnambiguousHipbGamesDoNotInvokeResolver()
    {
        var adapter = new EvilHopContainerAdapter();

        // 1. Unambiguous HIPBGame values resolve directly without calling resolveAmbiguousGame.
        GameVersion[] unambiguousGames =
        [
            GameVersion.N100F,
            GameVersion.BFBB,
            GameVersion.ROTU,
            GameVersion.Ratatouille
        ];

        foreach (var game in unambiguousGames)
        {
            var package = ArchiveService.GeneratePackage(Platform.PlayStation2, game, new DateTime(2004, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2004");
            var text = new AssetRecord($"unambig_{game}", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], game, Platform.PlayStation2);
            var layers = new List<ArchiveLayerEntry>
            {
                new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
            };
            var hipb = new ArchiveHipbMetadata
            {
                ScoobyPlatform = Platform.PlayStation2,
                IncrediblesGame = game
            };

            string path = Path.Combine(directory, $"unambig_hipb_{game}.hip");
            adapter.Save(new ArchiveContainer(game, Platform.PlayStation2, package, [text], layers, hipb), path, includeHipb: true);

            bool resolverCalled = false;
            var loaded = adapter.Load(path, resolveAmbiguousGame: _ =>
            {
                resolverCalled = true;
                return GameVersion.BFBB;
            });

            Assert.False(resolverCalled, $"Resolver should not be invoked for unambiguous HIPB game {game}.");
            Assert.Equal(game, loaded.Game);
        }

        // 2. Resolved TSSM sniff with HIPB resolves directly to TSSM without calling resolveAmbiguousGame.
        // JAW (AssetType.JawDataTable) is a TSSM asset-type marker absent from Incredibles, so a 2004 TSSM archive
        // containing a JawDataTable record sniffs as SniffConfidence.Resolved for GameVersion.TSSM.
        var tssmPackage = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        var tssmMarkerAsset = new AssetRecord("resolved_tssm_marker", AssetType.JawDataTable, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.TSSM, Platform.PlayStation2);
        var tssmLayers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [tssmMarkerAsset.AssetID], DebugValue = -1 }
        };
        var tssmHipb = new ArchiveHipbMetadata
        {
            ScoobyPlatform = Platform.PlayStation2,
            IncrediblesGame = GameVersion.TSSM
        };

        string resolvedTssmPath = Path.Combine(directory, "resolved_tssm_hipb.hip");
        adapter.Save(new ArchiveContainer(GameVersion.TSSM, Platform.PlayStation2, tssmPackage, [tssmMarkerAsset], tssmLayers, tssmHipb), resolvedTssmPath, includeHipb: true);

        using (var sniffStream = File.OpenRead(resolvedTssmPath))
        {
            var sniff = EvilHop.Serialization.Serializer.Sniff(sniffStream);
            Assert.Equal(EvilHop.Serialization.Sniffing.SniffConfidence.Resolved, sniff.Confidence);
            Assert.Equal(GameVersion.TSSM, sniff.Profile.Game);
        }

        bool tssmResolverCalled = false;
        var loadedTssm = adapter.Load(resolvedTssmPath, resolveAmbiguousGame: _ =>
        {
            tssmResolverCalled = true;
            return GameVersion.Incredibles;
        });

        Assert.False(tssmResolverCalled);
        Assert.Equal(GameVersion.TSSM, loadedTssm.Game);
    }

    [Fact]
    public async Task ArchiveOpenAndCoordinatorCancelOnceWhenResolveUnknownPlatformReturnsNull()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.N100F, new DateTime(2002, 5, 1, 0, 0, 0, DateTimeKind.Utc), "2002") with
        {
            Platform = null
        };
        var text = new AssetRecord("scooby_no_plat", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.N100F, Platform.GameCube);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };

        string path = Path.Combine(directory, "scooby_cancel_platform.hip");
        adapter.Save(new ArchiveContainer(GameVersion.N100F, Platform.GameCube, package, [text], layers, hipb: null), path, includeHipb: false);

        int openCalls = 0;
        Assert.Throws<OperationCanceledException>(() =>
        {
            _ = Archive.Open(path, new ArchiveOpenOptions
            {
                Subscriptions = false,
                KnownGame = GameVersion.N100F,
                ResolveUnknownPlatform = () =>
                {
                    openCalls++;
                    return null;
                }
            });
        });
        Assert.Equal(1, openCalls);

        int coordinatorCalls = 0;
        using var coordinator = new ArchiveIoCoordinator();
        var outcome = await coordinator.RunAsync(
            "Opening scooby_cancel_platform.hip",
            (_, _) =>
            {
                var result = Archive.Open(path, new ArchiveOpenOptions
                {
                    Subscriptions = false,
                    KnownGame = GameVersion.N100F,
                    ResolveUnknownPlatform = () =>
                    {
                        coordinatorCalls++;
                        return null;
                    }
                });
                return Task.FromResult(result);
            },
            cancellable: false,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, coordinatorCalls);
        Assert.True(outcome.Executed);
        Assert.True(outcome.Canceled);
        Assert.Null(outcome.Error);
        Assert.Null(outcome.Result);
    }

    [Fact]
    public void ImportHelpersAndTransformerDisambiguateAmbiguousArchivesAndRejectNullGame()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        byte[] emptyTextBytes = [0, 0, 0, 0, 0, 0, 0, 0];
        var text = new AssetRecord("ambig_import_text", AssetType.Text, AssetFlags.SourceFile, emptyTextBytes, GameVersion.TSSM, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };
        var hipb = new ArchiveHipbMetadata
        {
            ScoobyPlatform = Platform.PlayStation2,
            IncrediblesGame = GameVersion.TSSM
        };

        string hopPath = Path.Combine(directory, "ambig_import.hop");
        adapter.Save(new ArchiveContainer(GameVersion.TSSM, Platform.PlayStation2, package, [text], layers, hipb), hopPath, includeHipb: true);

        // 1. LoadArchiveContainerForImport / LoadArchiveContainersForImport disambiguate and propagate cancellation.
        int helperCalls = 0;
        var loadedSingle = ArchiveEditorLayerAndImportHelper.LoadArchiveContainerForImport(
            hopPath,
            adapter,
            resolveAmbiguousGame: candidates =>
            {
                helperCalls++;
                Assert.Equal([GameVersion.Incredibles, GameVersion.TSSM], candidates);
                return GameVersion.TSSM;
            });
        Assert.Equal(1, helperCalls);
        Assert.Equal(GameVersion.TSSM, loadedSingle.Game);

        var loadedBatch = ArchiveEditorLayerAndImportHelper.LoadArchiveContainersForImport(
            [hopPath],
            adapter,
            cancellationToken: TestContext.Current.CancellationToken,
            resolveAmbiguousGame: _ => GameVersion.TSSM);
        Assert.Equal(GameVersion.TSSM, Assert.Single(loadedBatch).Game);

        Assert.Throws<OperationCanceledException>(() =>
        {
            _ = ArchiveEditorLayerAndImportHelper.LoadArchiveContainersForImport(
                [hopPath],
                adapter,
                cancellationToken: TestContext.Current.CancellationToken,
                resolveAmbiguousGame: _ => null);
        });

        // 2. ArchiveTransformer.ImportHip disambiguates via callback, aborts on cancel, and rejects null Game containers.
        var targetArchive = new Archive(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "2003", autoLayers: false, addDefaultAssets: false, subscriptions: false);

        int transformerCancelCalls = 0;
        Assert.Throws<OperationCanceledException>(() =>
        {
            _ = targetArchive.Transformer.ImportHip(
                hopPath,
                forceOverwrite: true,
                resolveAmbiguousGame: _ =>
                {
                    transformerCancelCalls++;
                    return null;
                });
        });
        Assert.Equal(1, transformerCancelCalls);
        Assert.Equal(0, targetArchive.AssetCount);

        int transformerSelectCalls = 0;
        var importedIds = targetArchive.Transformer.ImportHip(
            hopPath,
            forceOverwrite: true,
            resolveAmbiguousGame: candidates =>
            {
                transformerSelectCalls++;
                Assert.Equal([GameVersion.Incredibles, GameVersion.TSSM], candidates);
                return GameVersion.TSSM;
            }).ToList();
        Assert.Equal(1, transformerSelectCalls);
        Assert.Equal([text.AssetID], importedIds);

        var unresolvedContainer = adapter.Load(hopPath);
        Assert.Null(unresolvedContainer.Game);
        Assert.Throws<InvalidDataException>(() => { _ = targetArchive.Transformer.ImportHip(unresolvedContainer, forceOverwrite: true); });
    }

    [Fact]
    public void GetDistinctCandidateGamesDeduplicatesRepeatedGameVersions()
    {
        var candidates = new List<EvilHop.Serialization.Sniffing.SniffCandidate>
        {
            new(GameVersion.Incredibles, 1.0, null),
            new(GameVersion.TSSM, 1.0, null),
            new(GameVersion.Incredibles, 1.0, null),
            new(GameVersion.ROTU, 1.0, null),
            new(GameVersion.TSSM, 1.0, null)
        };

        var distinct = EvilHopContainerAdapter.GetDistinctCandidateGames(candidates);

        Assert.Equal([GameVersion.Incredibles, GameVersion.TSSM, GameVersion.ROTU], distinct);
    }

    [Fact]
    public void ChooseGameBuildChoicesFiltersByCandidatesAndFallsBackToAllSixGames()
    {
        GameVersion[] allSix =
        [
            GameVersion.N100F,
            GameVersion.BFBB,
            GameVersion.TSSM,
            GameVersion.Incredibles,
            GameVersion.ROTU,
            GameVersion.Ratatouille
        ];

        Assert.Equal(allSix, ChooseGame.BuildChoices(null).Select(c => c.Game).ToArray());
        Assert.Equal(allSix, ChooseGame.BuildChoices([]).Select(c => c.Game).ToArray());
        Assert.Equal(allSix, ChooseGame.BuildChoices(allSix).Select(c => c.Game).ToArray());

        var fourWay = ChooseGame.BuildChoices([GameVersion.Incredibles, GameVersion.TSSM, GameVersion.ROTU, GameVersion.Ratatouille]);
        Assert.Equal([GameVersion.TSSM, GameVersion.Incredibles, GameVersion.ROTU, GameVersion.Ratatouille], fourWay.Select(c => c.Game).ToArray());

        var twoWayWithDuplicates = ChooseGame.BuildChoices([GameVersion.Incredibles, GameVersion.TSSM, GameVersion.Incredibles]);
        Assert.Equal([GameVersion.TSSM, GameVersion.Incredibles], twoWayWithDuplicates.Select(c => c.Game).ToArray());

        var n100fAndBfbb = ChooseGame.BuildChoices([GameVersion.N100F, GameVersion.BFBB]);
        Assert.Equal([GameVersion.N100F, GameVersion.BFBB], n100fAndBfbb.Select(c => c.Game).ToArray());
    }

    [Fact]
    public void ChooseGameDialogPopulatesDropdownWithFilteredCandidates()
    {
        using (var allDialog = new ChooseGame())
        {
            Assert.Equal(6, allDialog.DisplayedGames.Count);
            Assert.Contains(GameVersion.N100F, allDialog.DisplayedGames);
            Assert.Contains(GameVersion.BFBB, allDialog.DisplayedGames);
            Assert.Equal(allDialog.DisplayedGames[0], allDialog.SelectedGame);
        }

        using (var filteredDialog = new ChooseGame([GameVersion.Incredibles, GameVersion.TSSM, GameVersion.ROTU, GameVersion.Ratatouille]))
        {
            Assert.Equal(4, filteredDialog.DisplayedGames.Count);
            Assert.DoesNotContain(GameVersion.N100F, filteredDialog.DisplayedGames);
            Assert.DoesNotContain(GameVersion.BFBB, filteredDialog.DisplayedGames);
            Assert.Equal(filteredDialog.DisplayedGames[0], filteredDialog.SelectedGame);
        }
    }

    [Fact]
    public void ArchiveSoakDistinguishesSingleFilePromptCancelFromFullSoakCancel()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        var text = new AssetRecord("soak_tie", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.TSSM, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };

        string firstPath = Path.Combine(directory, "01_ambiguous.hip");
        string secondPath = Path.Combine(directory, "02_ambiguous.hip");
        adapter.Save(new ArchiveContainer(GameVersion.TSSM, Platform.PlayStation2, package, [text], layers, hipb: new ArchiveHipbMetadata()), firstPath, includeHipb: false);
        adapter.Save(new ArchiveContainer(GameVersion.TSSM, Platform.PlayStation2, package, [text], layers, hipb: new ArchiveHipbMetadata()), secondPath, includeHipb: false);

        // 1. Canceling a single file's prompt (returning null) records an error for that file and continues to the second file.
        int promptCount = 0;
        string singleCancelReport = ArchiveSoak.Run(
            progress: null,
            paths: [firstPath, secondPath],
            selectGame: candidates =>
            {
                promptCount++;
                Assert.Equal(2, candidates.Count);
                return promptCount == 1 ? null : GameVersion.TSSM;
            },
            selectPlatform: () => Platform.PlayStation2,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2, promptCount);
        Assert.Contains("OperationCanceledException", singleCancelReport);

        // 2. Canceling the soak's CancellationToken aborts the soak loop cleanly.
        using var cts = new CancellationTokenSource();
        int fullCancelPromptCount = 0;
        string fullCancelReport = ArchiveSoak.Run(
            progress: null,
            paths: [firstPath, secondPath],
            selectGame: _ =>
            {
                fullCancelPromptCount++;
                cts.Cancel();
                return null;
            },
            selectPlatform: () => Platform.PlayStation2,
            cancellationToken: cts.Token);

        Assert.Equal(1, fullCancelPromptCount);
        Assert.DoesNotContain("OperationCanceledException", fullCancelReport);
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
                    ahdr.Write((int)AssetFlags.SourceFile);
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
        Assert.Equal(Platform.PlayStation2, loaded.Platform);
        Assert.Equal(assetPayload, Assert.Single(loaded.Assets).Data);
    }

    [Fact]
    public void SaveSelectsTssmSerializerForTssmAndIncrediblesSerializerForIncredibles()
    {
        Assert.IsType<EvilHop.Serialization.TSSMSerializer>(EvilHopContainerAdapter.CreateSerializer(GameVersion.TSSM));
        Assert.IsType<EvilHop.Serialization.IncrediblesSerializer>(EvilHopContainerAdapter.CreateSerializer(GameVersion.Incredibles));

        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        var text = new AssetRecord("tssm_text", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4], GameVersion.TSSM, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };

        var container = new ArchiveContainer(GameVersion.TSSM, Platform.PlayStation2, package, [text], layers, hipb: new ArchiveHipbMetadata());
        Assert.Equal(GameVersion.TSSM, container.Game);
        Assert.Equal(GameVersion.TSSM, text.Game);

        byte[] saved = adapter.SaveToBytes(container, includeHipb: false);
        using var ms = new MemoryStream(saved);
        var reloaded = adapter.Load(ms, knownGame: GameVersion.TSSM);
        Assert.Equal(GameVersion.TSSM, reloaded.Game);
        Assert.Equal(Platform.PlayStation2, reloaded.Platform);
        Assert.Equal(text.Data, Assert.Single(reloaded.Assets).Data);
    }

    [Fact]
    public void IniExportAndImportRoundTripTssmAndParseAllSupportedGameNames()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "Fri Oct 01 2004");
        var text = new AssetRecord("tssm_ini_text", AssetType.Text, AssetFlags.SourceFile, [0x11, 0x22, 0x33], GameVersion.TSSM, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [text.AssetID], DebugValue = -1 }
        };

        var container = new ArchiveContainer(GameVersion.TSSM, Platform.PlayStation2, package, [text], layers, hipb: new ArchiveHipbMetadata());
        string exportDir = Path.Combine(directory, "tssm_ini");
        adapter.ExportToIni(container, exportDir);

        string iniPath = Path.Combine(exportDir, "Settings.ini");
        string iniContent = File.ReadAllText(iniPath);
        Assert.Contains("Game=TSSM", iniContent);

        var imported = adapter.LoadFromIni(iniPath);
        Assert.Equal(GameVersion.TSSM, imported.Game);
        Assert.Equal(Platform.PlayStation2, imported.Platform);
        var importedRecord = Assert.Single(imported.Assets);
        Assert.Equal(GameVersion.TSSM, importedRecord.Game);
        Assert.Equal(text.Data, importedRecord.Data);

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
            AssetID = AssetRecord.BKDRHash("tssm_record"),
            AssetKind = new AssetKind(AssetType.Text),
            Flags = AssetFlags.SourceFile,
            AssetName = "tssm_record",
            AssetFileName = "",
            Checksum = 0,
            Data = emptyTextBytes,
            Game = GameVersion.TSSM,
            Platform = Platform.PlayStation2
        };
        var fromRecord = AssetService.ConvertRecordToAsset(record, false, out _);
        Assert.Equal(GameVersion.TSSM, fromRecord.game);

        // 2. BuildAssetRecord + ConvertRecordToAsset preserve TSSM
        var roundTrippedRecord = AssetService.BuildAssetRecord(fromRecord, Platform.PlayStation2);
        Assert.Equal(GameVersion.TSSM, roundTrippedRecord.Game);
        var fromGameOverride = AssetService.ConvertRecordToAsset(roundTrippedRecord with { Game = GameVersion.Incredibles }, false, out _, GameVersion.TSSM);
        Assert.Equal(GameVersion.TSSM, fromGameOverride.game);

        // 3. AddNewAsset + SetAssetData preserve TSSM
        archive.AddNewAsset(fromRecord, layerIndex);
        archive.SetAssetData(fromRecord.assetID, emptyTextBytes, GameVersion.TSSM, Platform.PlayStation2);
        Assert.Equal(GameVersion.TSSM, archive.GetHost(fromRecord.assetID).Game);

        // 4. DuplicateAssetHosts preserves TSSM
        var duplicated = AssetService.DuplicateAssetHosts(
            [archive.GetHost(fromRecord.assetID)],
            _ => layerIndex,
            archive.ContainsAsset,
            updateReferences: false).ToList();
        Assert.Equal(GameVersion.TSSM, Assert.Single(duplicated).host.Game);

        // 5. AssetHostsToClipboard + ClipboardToAssetHosts preserve TSSM
        var clipboard = AssetService.AssetHostsToClipboard(
            [archive.GetHost(fromRecord.assetID)],
            Platform.PlayStation2,
            (_, data) => data);
        var pasted = AssetService.ClipboardToAssetHosts(
            Platform.PlayStation2,
            GameVersion.TSSM,
            updateRefs: false,
            replaceExisting: false,
            archive.ContainsAsset,
            isTemplate: false,
            clipboard);
        Assert.Equal(GameVersion.TSSM, Assert.Single(pasted).Game);

        // 6. ArchiveTransformer.ImportHip preserves TSSM
        var importPackage = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.TSSM, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "import");
        var importRecord = new AssetRecord("tssm_imported", AssetType.Text, AssetFlags.SourceFile, emptyTextBytes, GameVersion.TSSM, Platform.PlayStation2);
        var importLayers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [importRecord.AssetID], DebugValue = -1 }
        };
        var importContainer = new ArchiveContainer(GameVersion.TSSM, Platform.PlayStation2, importPackage, [importRecord], importLayers, hipb: new ArchiveHipbMetadata());
        var importedIds = archive.Transformer.ImportHip(importContainer, forceOverwrite: true).ToList();
        uint importedId = Assert.Single(importedIds);
        Assert.Equal(GameVersion.TSSM, archive.GetHost(importedId).Game);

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

    private static void PatchOraclePcnt(byte[] hipBytes, Section_PCNT pcnt)
    {
        byte[] pcntTag = System.Text.Encoding.ASCII.GetBytes("PCNT");
        int pcntIndex = hipBytes.AsSpan().IndexOf(pcntTag);
        Assert.True(pcntIndex >= 0, "Oracle HIP bytes are missing a PCNT block.");

        using var writer = new BigEndianBinaryWriter();
        pcnt.Serialize(Game.BFBB, HipPlatform.PS2, writer);
        byte[] payload = writer.ToArray();
        Assert.Equal(20, payload.Length);
        Buffer.BlockCopy(payload, 0, hipBytes, pcntIndex + 8, payload.Length);
    }

    [Fact]
    public void SavePopulatesPackageMaxSizesIncludingPaddingAndReadTransform()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");

        // Layer 0: two assets where the first gets 16-byte alignment padding (PlusValue).
        // Unpadded sum = 5 + 40 = 45 (< 50), padded sum = (5 + 11) + 40 = 56 (> 50) or (40 + 8) + 5 = 53 (> 50).
        // Layer 1: one large non-ReadTransform asset (50 bytes) -> Layer 1 = 50.
        // Layer 2: one ReadTransform asset (19 bytes) + padding + tail (3 bytes) -> Layer 2 < 50.
        var assetA = new AssetRecord("asset_a", AssetType.Text, AssetFlags.SourceFile | AssetFlags.ReadTransform, new byte[5], GameVersion.BFBB, Platform.PlayStation2);
        var assetB = new AssetRecord("asset_b", AssetType.Text, AssetFlags.SourceFile, new byte[40], GameVersion.BFBB, Platform.PlayStation2);
        var assetLarge = new AssetRecord("asset_large", AssetType.Text, AssetFlags.SourceFile, new byte[50], GameVersion.BFBB, Platform.PlayStation2);
        var assetXForm = new AssetRecord("asset_xform", AssetType.Text, AssetFlags.SourceFile | AssetFlags.ReadTransform, new byte[19], GameVersion.BFBB, Platform.PlayStation2);
        var assetTail = new AssetRecord("asset_tail", AssetType.Text, AssetFlags.SourceFile, new byte[3], GameVersion.BFBB, Platform.PlayStation2);

        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [assetA.AssetID, assetB.AssetID], DebugValue = -1 },
            new() { Type = LayerType.Default, AssetIds = [assetLarge.AssetID], DebugValue = -1 },
            new() { Type = LayerType.Default, AssetIds = [assetXForm.AssetID, assetTail.AssetID], DebugValue = -1 }
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            [assetA, assetB, assetLarge, assetXForm, assetTail],
            layers,
            hipb: new ArchiveHipbMetadata());

        byte[] saved = adapter.SaveToBytes(container, includeHipb: false);

        // Compute expected max layer size from the saved records' actual FileSize + PlusValue.
        var byId = container.Assets.ToDictionary(a => a.AssetID);
        uint expectedMaxLayerSize = container.Layers
            .Select(l => (uint)l.AssetIds.Sum(id => byId[id].FileSize + byId[id].PlusValue))
            .Max();

        Assert.Equal(5u, container.Package.AssetCount);
        Assert.Equal(3u, container.Package.LayerCount);
        Assert.Equal(50u, container.Package.MaxAssetSize);
        Assert.Equal(expectedMaxLayerSize, container.Package.MaxLayerSize);
        Assert.Equal(19u, container.Package.MaxXFormAssetSize);

        // Verify padding caused Layer 0 (FileSize + PlusValue) to exceed Layer 1's 50-byte asset.
        Assert.True(expectedMaxLayerSize > 50u);
        Assert.True(byId[assetA.AssetID].PlusValue > 0 || byId[assetB.AssetID].PlusValue > 0);

        using var ms = new MemoryStream(saved);
        var loaded = adapter.Load(ms);
        Assert.Equal(5u, loaded.Package.AssetCount);
        Assert.Equal(3u, loaded.Package.LayerCount);
        Assert.Equal(50u, loaded.Package.MaxAssetSize);
        Assert.Equal(expectedMaxLayerSize, loaded.Package.MaxLayerSize);
        Assert.Equal(19u, loaded.Package.MaxXFormAssetSize);
    }

    [Fact]
    public void SaveComputesMaxLayerSizeIncludingPaddingAndRepeatedAssetIds()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");

        // 5-byte asset listed twice in a single layer:
        // Single AHDR + single payload (FileSize = 5, PlusValue = 0), with both LHDR listings preserved.
        // MaxLayerSize sums Size + Plus across each LHDR listing: 5 + 5 = 10 (greater than distinct asset size 5).
        var repeated = new AssetRecord("repeated_text", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3, 4, 5], GameVersion.BFBB, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [repeated.AssetID, repeated.AssetID], DebugValue = -1 }
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            [repeated],
            layers,
            hipb: new ArchiveHipbMetadata());

        byte[] saved = adapter.SaveToBytes(container, includeHipb: false);

        Assert.Equal(1u, container.Package.AssetCount);
        Assert.Equal(1u, container.Package.LayerCount);
        Assert.Equal(5u, container.Package.MaxAssetSize);
        Assert.Equal(10u, container.Package.MaxLayerSize);
        Assert.Equal(0u, container.Package.MaxXFormAssetSize);

        using var ms = new MemoryStream(saved);
        var loaded = adapter.Load(ms);
        Assert.Equal(1u, loaded.Package.AssetCount);
        Assert.Equal(5u, loaded.Package.MaxAssetSize);
        Assert.Equal(10u, loaded.Package.MaxLayerSize);
        Assert.Equal(0u, loaded.Package.MaxXFormAssetSize);
        var loadedAsset = Assert.Single(loaded.Assets);
        Assert.Equal(repeated.AssetID, loadedAsset.AssetID);
        Assert.Equal(repeated.Data, loadedAsset.Data);
        Assert.Equal([repeated.AssetID, repeated.AssetID], Assert.Single(loaded.Layers).AssetIds);
    }

    [Fact]
    public void SaveWithManyDuplicateListingsOnGameCubeShiftsOffsetsWhenDpakWrapsAlignment()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");

        // On GameCube (32-byte DPAK alignment), 12 duplicate listings add 48 bytes (> 32) to LHDR,
        // forcing DPAK data start and AHDR.Offset to shift forward cleanly.
        var repeated = new AssetRecord("gc_dup_text", AssetType.Text, AssetFlags.SourceFile, [0x10, 0x20, 0x30, 0x40, 0x50], GameVersion.BFBB, Platform.GameCube);
        var trailing = new AssetRecord("gc_other_text", AssetType.Text, AssetFlags.SourceFile, [0xAA, 0xBB, 0xCC], GameVersion.BFBB, Platform.GameCube);
        var duplicateIds = Enumerable.Repeat(repeated.AssetID, 12).Append(trailing.AssetID).ToList();
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = duplicateIds, DebugValue = -1 }
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.GameCube,
            package,
            [repeated, trailing],
            layers,
            hipb: new ArchiveHipbMetadata());

        byte[] saved = adapter.SaveToBytes(container, includeHipb: false);

        Assert.Equal(2u, container.Package.AssetCount);

        using var ms = new MemoryStream(saved);
        var loaded = adapter.Load(ms);
        Assert.Equal(2, loaded.Assets.Count);
        Assert.Equal(13, Assert.Single(loaded.Layers).AssetIds.Count);
        Assert.Equal(repeated.Data, Assert.Single(loaded.Assets, a => a.AssetID == repeated.AssetID).Data);
        Assert.Equal(trailing.Data, Assert.Single(loaded.Assets, a => a.AssetID == trailing.AssetID).Data);
    }

    [Fact]
    public void SaveEmptyArchiveRecordsZeroPackageMaxSizes()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            [],
            [],
            hipb: new ArchiveHipbMetadata());

        byte[] saved = adapter.SaveToBytes(container, includeHipb: false);

        Assert.Equal(0u, container.Package.AssetCount);
        Assert.Equal(0u, container.Package.LayerCount);
        Assert.Equal(0u, container.Package.MaxAssetSize);
        Assert.Equal(0u, container.Package.MaxLayerSize);
        Assert.Equal(0u, container.Package.MaxXFormAssetSize);

        using var ms = new MemoryStream(saved);
        var loaded = adapter.Load(ms);
        Assert.Equal(0u, loaded.Package.AssetCount);
        Assert.Equal(0u, loaded.Package.LayerCount);
        Assert.Equal(0u, loaded.Package.MaxAssetSize);
        Assert.Equal(0u, loaded.Package.MaxLayerSize);
        Assert.Equal(0u, loaded.Package.MaxXFormAssetSize);
        Assert.Empty(loaded.Assets);
        Assert.Empty(loaded.Layers);
    }

    [Fact]
    public void LoadHandlesZeroLengthAssetAndThrowsInvalidDataExceptionWhenSliceIsOutOfRange()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");

        var emptyAsset = new AssetRecord("empty_text", AssetType.Text, AssetFlags.SourceFile, [], GameVersion.BFBB, Platform.PlayStation2);
        var validAsset = new AssetRecord("valid_text", AssetType.Text, AssetFlags.SourceFile, [0x10, 0x20, 0x30, 0x40], GameVersion.BFBB, Platform.PlayStation2);
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [emptyAsset.AssetID, validAsset.AssetID], DebugValue = -1 }
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            [emptyAsset, validAsset],
            layers,
            hipb: new ArchiveHipbMetadata());

        byte[] saved = adapter.SaveToBytes(container, includeHipb: false);

        // 1. Valid archive with a 0-byte asset loads cleanly via MeasureAssetData/TryGetBytes.
        using (var validStream = new MemoryStream(saved))
        {
            var loaded = adapter.Load(validStream);
            var loadedEmpty = Assert.Single(loaded.Assets, a => a.AssetID == emptyAsset.AssetID);
            Assert.Empty(loadedEmpty.Data);
            var loadedValid = Assert.Single(loaded.Assets, a => a.AssetID == validAsset.AssetID);
            Assert.Equal(validAsset.Data, loadedValid.Data);
        }

        // Locate validAsset's AHDR block: "AHDR" (4) + blockSize (4) + assetID (4) + type (4) + offset (4) + size (4)
        int ahdrIndex = -1;
        for (int i = 0; i <= saved.Length - 24; i++)
        {
            if (saved[i] == (byte)'A' && saved[i + 1] == (byte)'H' && saved[i + 2] == (byte)'D' && saved[i + 3] == (byte)'R')
            {
                uint id = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(saved.AsSpan(i + 8, 4));
                if (id == validAsset.AssetID)
                {
                    ahdrIndex = i;
                    break;
                }
            }
        }
        Assert.True(ahdrIndex >= 0, "Could not locate AHDR for validAsset.");

        // 2. Offset past the end of DPAK throws InvalidDataException mentioning the asset ID.
        byte[] pastEnd = (byte[])saved.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(pastEnd.AsSpan(ahdrIndex + 16, 4), (uint)(pastEnd.Length + 0x1000));
        using (var pastEndStream = new MemoryStream(pastEnd))
        {
            var ex = Assert.Throws<InvalidDataException>(() => adapter.Load(pastEndStream));
            Assert.Contains($"{validAsset.AssetID:X8}", ex.Message);
        }

        // 3. Offset before DPAK start throws InvalidDataException mentioning the asset ID.
        byte[] beforeStart = (byte[])saved.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(beforeStart.AsSpan(ahdrIndex + 16, 4), 4u);
        using (var beforeStartStream = new MemoryStream(beforeStart))
        {
            var ex = Assert.Throws<InvalidDataException>(() => adapter.Load(beforeStartStream));
            Assert.Contains($"{validAsset.AssetID:X8}", ex.Message);
        }
    }

    [Fact]
    public void OverlappingAhdrSlicesExceedingDpakBoundsThrowInvalidDataException()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 9, 1, 0, 0, 0, DateTimeKind.Utc), "test");

        var payload = new byte[4096];
        for (int i = 0; i < payload.Length; i++)
            payload[i] = (byte)(i & 0xFF);

        var firstAsset = new AssetRecord
        {
            AssetID = 0x10000001,
            AssetKind = new AssetKind(AssetType.Portal),
            Flags = AssetFlags.SourceFile,
            AssetName = "FIRST_PORTAL",
            Data = payload,
            Game = GameVersion.BFBB,
            Platform = Platform.PlayStation2
        };
        var overlappingAsset = new AssetRecord
        {
            AssetID = 0x10000002,
            AssetKind = new AssetKind(AssetType.Portal),
            Flags = AssetFlags.SourceFile,
            AssetName = "OVERLAPPING_PORTAL",
            Data = [0x01, 0x02, 0x03, 0x04],
            Game = GameVersion.BFBB,
            Platform = Platform.PlayStation2
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            [firstAsset, overlappingAsset],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [firstAsset.AssetID, overlappingAsset.AssetID], DebugValue = -1 }],
            hipb: new ArchiveHipbMetadata());

        byte[] saved = adapter.SaveToBytes(container, includeHipb: false);

        int firstAhdr = FindAhdrIndex(saved, firstAsset.AssetID);
        int overlappingAhdr = FindAhdrIndex(saved, overlappingAsset.AssetID);
        Assert.True(firstAhdr >= 0, "Could not locate AHDR for firstAsset.");
        Assert.True(overlappingAhdr >= 0, "Could not locate AHDR for overlappingAsset.");

        // Point overlappingAsset's AHDR to the same 256-byte STRM/DPAK slice as firstAsset.
        uint firstOffset = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(saved.AsSpan(firstAhdr + 16, 4));
        uint firstSize = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(saved.AsSpan(firstAhdr + 20, 4));
        byte[] crafted = (byte[])saved.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crafted.AsSpan(overlappingAhdr + 16, 4), firstOffset);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crafted.AsSpan(overlappingAhdr + 20, 4), firstSize);

        using var stream = new MemoryStream(crafted);
        var ex = Assert.Throws<InvalidDataException>(() => adapter.Load(stream));
        Assert.Contains($"{overlappingAsset.AssetID:X8}", ex.Message);
    }

    [Fact]
    public void MultipleZeroByteAssetsSharingOffsetZeroLoadNormally()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(Platform.PlayStation2, GameVersion.BFBB, new DateTime(2003, 9, 1, 0, 0, 0, DateTimeKind.Utc), "test");

        var empty1 = new AssetRecord
        {
            AssetID = 0x10000011,
            AssetKind = new AssetKind(AssetType.Text),
            Flags = AssetFlags.SourceFile,
            AssetName = "EMPTY_1",
            Data = [],
            Game = GameVersion.BFBB,
            Platform = Platform.PlayStation2
        };
        var empty2 = new AssetRecord
        {
            AssetID = 0x10000012,
            AssetKind = new AssetKind(AssetType.Text),
            Flags = AssetFlags.SourceFile,
            AssetName = "EMPTY_2",
            Data = [],
            Game = GameVersion.BFBB,
            Platform = Platform.PlayStation2
        };
        var empty3 = new AssetRecord
        {
            AssetID = 0x10000013,
            AssetKind = new AssetKind(AssetType.Text),
            Flags = AssetFlags.SourceFile,
            AssetName = "EMPTY_3",
            Data = [],
            Game = GameVersion.BFBB,
            Platform = Platform.PlayStation2
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            [empty1, empty2, empty3],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [empty1.AssetID, empty2.AssetID, empty3.AssetID], DebugValue = -1 }],
            hipb: new ArchiveHipbMetadata());

        byte[] saved = adapter.SaveToBytes(container, includeHipb: false);
        foreach (uint id in new[] { empty1.AssetID, empty2.AssetID, empty3.AssetID })
        {
            int ahdr = FindAhdrIndex(saved, id);
            Assert.True(ahdr >= 0, $"Could not locate AHDR for {id:X8}.");
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(saved.AsSpan(ahdr + 16, 4), 0u);
        }

        using var stream = new MemoryStream(saved);
        var loaded = adapter.Load(stream);
        Assert.Equal(3, loaded.Assets.Count);
        Assert.All(loaded.Assets, a => Assert.Empty(a.Data));
    }

    private static int FindAhdrIndex(byte[] archiveBytes, uint assetId)
    {
        for (int i = 0; i <= archiveBytes.Length - 24; i++)
        {
            if (archiveBytes[i] == (byte)'A' && archiveBytes[i + 1] == (byte)'H' && archiveBytes[i + 2] == (byte)'D' && archiveBytes[i + 3] == (byte)'R')
            {
                uint id = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(archiveBytes.AsSpan(i + 8, 4));
                if (id == assetId)
                    return i;
            }
        }

        return -1;
    }

    [Theory]
    [InlineData(GameVersion.Incredibles, Platform.PlayStation2)]
    [InlineData(GameVersion.TSSM, Platform.PlayStation2)]
    [InlineData(GameVersion.ROTU, Platform.PlayStation2)]
    [InlineData(GameVersion.Ratatouille, Platform.PlayStation2)]
    public void CutsceneTableLayerDoesNotMisclassifyJspAsJspInfo(GameVersion game, Platform platform)
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2004, 10, 1, 0, 0, 0, DateTimeKind.Utc), "test");

        var cutsceneJsp = new AssetRecord("cutscene_jsp", AssetType.JSP, AssetFlags.SourceFile, [0x01, 0x02, 0x03, 0x04], game, platform);
        var jspInfo = new AssetRecord("level_jspinfo", AssetKind.JspInfo, AssetFlags.SourceFile, [0x05, 0x06, 0x07, 0x08], game, platform);

        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.CutsceneTable, AssetIds = [cutsceneJsp.AssetID], DebugValue = -1 },
            new() { Type = LayerType.JSPInfo, AssetIds = [jspInfo.AssetID], DebugValue = -1 }
        };

        var container = new ArchiveContainer(
            game,
            platform,
            package,
            [cutsceneJsp, jspInfo],
            layers,
            hipb: new ArchiveHipbMetadata());

        byte[] saved = adapter.SaveToBytes(container, includeHipb: false);

        using var readStream = new MemoryStream(saved);
        var loaded = adapter.Load(readStream, knownGame: game);

        Assert.Collection(
            loaded.Layers,
            layer => Assert.Equal(LayerType.CutsceneTable, layer.Type),
            layer => Assert.Equal(LayerType.JSPInfo, layer.Type));

        var loadedCutsceneJsp = Assert.Single(loaded.Assets, a => a.AssetID == cutsceneJsp.AssetID);
        Assert.Equal(new AssetKind(AssetType.JSP), loadedCutsceneJsp.AssetKind);
        Assert.False(loadedCutsceneJsp.AssetKind.IsJspInfo);

        var loadedJspInfo = Assert.Single(loaded.Assets, a => a.AssetID == jspInfo.AssetID);
        Assert.Equal(AssetKind.JspInfo, loadedJspInfo.AssetKind);
    }

    [Fact]
    public void SaveAndLoadRoundTripPreservesLatin1BytesInArchiveStrings()
    {
        var adapter = new EvilHopContainerAdapter();
        const string latin1AssetName = "asset_\u0080\u00A9caf\u00E9_\u00FE\u00FF";
        const string latin1FileName = "levels/\u00C0\u00E0\u00F1_\u00DF.hip";
        const string latin1LayerName = "Layer_\u0080\u009F\u00C9\u00E9\u00FF";
        const string latin1CreatedDate = "Date_\u0080\u00A0\u00E9\u00FF";
        const string latin1PlatformName = "PS2_\u0080\u00E9\u00FF";
        const string latin1Region = "EU\u00A9";
        const string latin1Language = "FR\u00E9";
        const string latin1GameName = "BFBB_\u00FF";

        var basePackage = ArchiveService.GeneratePackage(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            latin1CreatedDate);

        Assert.NotNull(basePackage.Platform);
        var package = basePackage with
        {
            CreatedDateString = latin1CreatedDate,
            Platform = basePackage.Platform with
            {
                PlatformName = latin1PlatformName,
                Region = latin1Region,
                Language = latin1Language,
                GameName = latin1GameName
            }
        };

        var asset = new AssetRecord(
            latin1AssetName,
            AssetType.Text,
            AssetFlags.SourceFile,
            [0x01, 0x02, 0x03, 0x04],
            GameVersion.BFBB,
            Platform.PlayStation2,
            latin1FileName);

        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [asset.AssetID], DebugValue = -1 }
        };

        var hipb = new ArchiveHipbMetadata
        {
            HasNoLayers = 0,
            ScoobyPlatform = Platform.PlayStation2,
            IncrediblesGame = GameVersion.BFBB,
            LayerNames = new Dictionary<int, string> { [0] = latin1LayerName }
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.PlayStation2,
            package,
            [asset],
            layers,
            hipb: hipb);

        string path = Path.Combine(directory, "latin1_roundtrip.hip");
        adapter.Save(container, path, includeHipb: true);

        var loaded = adapter.Load(path);

        var loadedAsset = Assert.Single(loaded.Assets, a => a.AssetID == asset.AssetID);
        Assert.Equal(latin1AssetName, loadedAsset.AssetName);
        Assert.Equal(latin1FileName, loadedAsset.AssetFileName);
        Assert.Equal(latin1LayerName, loaded.Hipb.GetLayerName(0));
        Assert.Equal(latin1CreatedDate, loaded.Package.CreatedDateString);
        Assert.NotNull(loaded.Package.Platform);
        Assert.Equal(latin1PlatformName, loaded.Package.Platform.PlatformName);
        Assert.Equal(latin1Region, loaded.Package.Platform.Region);
        Assert.Equal(latin1Language, loaded.Package.Platform.Language);
        Assert.Equal(latin1GameName, loaded.Package.Platform.GameName);
    }

    [Fact]
    public void SaveWithReusedHostAssetsDetachesAllHostsAndRestoresChecksumsAcrossLayouts()
    {
        var adapter = new EvilHopContainerAdapter();
        const GameVersion game = GameVersion.BFBB;
        const Platform platform = Platform.GameCube;

        static (AssetRecord Record, AssetHost Host, EvilHop.Assets.TimerAsset Backing, uint OriginalChecksum) MakeTimerHost(
            uint id,
            string name,
            float seconds,
            uint originalChecksum)
        {
            var backing = new EvilHop.Assets.TimerAsset
            {
                Id = new AssetId(id),
                Name = name,
                Seconds = seconds
            };
            backing.Physical.Checksum = originalChecksum;

            var host = AssetHost.FromEvilHop(backing, game, platform);
            var record = new AssetRecord(
                host.AssetName,
                AssetType.Timer,
                host.Flags,
                null,
                game,
                platform)
            {
                AssetID = id,
                Checksum = unchecked((int)originalChecksum)
            };
            return (record, host, backing, originalChecksum);
        }

        static void AssertHostsDetachedWithOriginalChecksums(
            IEnumerable<(AssetRecord Record, AssetHost Host, EvilHop.Assets.TimerAsset Backing, uint OriginalChecksum)> items)
        {
            foreach (var (_, _, backing, originalChecksum) in items)
            {
                Assert.Null(backing.Layer);
                Assert.Equal(originalChecksum, backing.Physical.Checksum);
            }
        }

        // 1. Single-layer archive: fresh save and re-save with compatible EvilHopArchive.
        var singleItems = Enumerable.Range(0, 8)
            .Select(i => MakeTimerHost(0x11000000u + (uint)i, $"SINGLE_TIMR_{i}", 1.5f + i, 0xCAFE0000u + (uint)i))
            .ToList();
        var singlePackage = ArchiveService.GeneratePackage(platform, game, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "single");
        var singleContainer = new ArchiveContainer(
            game,
            platform,
            singlePackage,
            singleItems.Select(x => x.Record).ToList(),
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = singleItems.Select(x => x.Record.AssetID).ToList(), DebugValue = -1 }],
            hipb: new ArchiveHipbMetadata())
        {
            AssetHosts = singleItems.Select(x => x.Host).ToList()
        };

        byte[] singleSaved = adapter.SaveToBytes(singleContainer, includeHipb: false);
        AssertHostsDetachedWithOriginalChecksums(singleItems);

        using (var singleLoadStream = new MemoryStream(singleSaved))
        {
            var loaded = adapter.Load(singleLoadStream, knownGame: game);
            Assert.Equal(singleItems.Count, loaded.Assets.Count);
            singleContainer.EvilHopArchive = loaded.EvilHopArchive;
            singleContainer.FormatProfile = loaded.FormatProfile;
        }

        byte[] singleResaved = adapter.SaveToBytes(singleContainer, includeHipb: false);
        AssertHostsDetachedWithOriginalChecksums(singleItems);
        Assert.Equal(singleSaved, singleResaved);

        // 2. Multi-layer archive.
        var multiLayer0 = Enumerable.Range(0, 4)
            .Select(i => MakeTimerHost(0x12000000u + (uint)i, $"MULTI_L0_{i}", 2.0f + i, 0xBEEF0000u + (uint)i))
            .ToList();
        var multiLayer1 = Enumerable.Range(0, 4)
            .Select(i => MakeTimerHost(0x12000100u + (uint)i, $"MULTI_L1_{i}", 3.0f + i, 0xBEEF0100u + (uint)i))
            .ToList();
        var multiAll = multiLayer0.Concat(multiLayer1).ToList();
        var multiPackage = ArchiveService.GeneratePackage(platform, game, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "multi");
        var multiContainer = new ArchiveContainer(
            game,
            platform,
            multiPackage,
            multiAll.Select(x => x.Record).ToList(),
            [
                new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = multiLayer0.Select(x => x.Record.AssetID).ToList(), DebugValue = -1 },
                new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = multiLayer1.Select(x => x.Record.AssetID).ToList(), DebugValue = -1 }
            ],
            hipb: new ArchiveHipbMetadata())
        {
            AssetHosts = multiAll.Select(x => x.Host).ToList()
        };

        byte[] multiSaved = adapter.SaveToBytes(multiContainer, includeHipb: false);
        AssertHostsDetachedWithOriginalChecksums(multiAll);

        using (var multiLoadStream = new MemoryStream(multiSaved))
        {
            var loaded = adapter.Load(multiLoadStream, knownGame: game);
            Assert.Equal(multiAll.Count, loaded.Assets.Count);
            Assert.Equal(2, loaded.Layers.Count);
            Assert.Equal(multiLayer0.Count, loaded.Layers[0].AssetIds.Count);
            Assert.Equal(multiLayer1.Count, loaded.Layers[1].AssetIds.Count);
        }

        // 3. Duplicate-listing archive (within a layer and across layers).
        var dupHostA = MakeTimerHost(0x13000001u, "DUP_TIMR_A", 4.5f, 0xD00D0001u);
        var dupHostB = MakeTimerHost(0x13000002u, "DUP_TIMR_B", 5.5f, 0xD00D0002u);
        var dupItems = new[] { dupHostA, dupHostB };
        var dupPackage = ArchiveService.GeneratePackage(platform, game, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "dup");
        var dupContainer = new ArchiveContainer(
            game,
            platform,
            dupPackage,
            [dupHostA.Record, dupHostB.Record],
            [
                new ArchiveLayerEntry
                {
                    Type = LayerType.Default,
                    AssetIds = [dupHostA.Record.AssetID, dupHostB.Record.AssetID, dupHostA.Record.AssetID],
                    DebugValue = -1,
                    KeepsOpenedOrder = true
                },
                new ArchiveLayerEntry
                {
                    Type = LayerType.Default,
                    AssetIds = [dupHostA.Record.AssetID],
                    DebugValue = -1,
                    KeepsOpenedOrder = true
                }
            ],
            hipb: new ArchiveHipbMetadata())
        {
            AssetHosts = [dupHostA.Host, dupHostB.Host]
        };

        byte[] dupSaved = adapter.SaveToBytes(dupContainer, includeHipb: false);
        AssertHostsDetachedWithOriginalChecksums(dupItems);

        using (var dupLoadStream = new MemoryStream(dupSaved))
        {
            var loaded = adapter.Load(dupLoadStream, knownGame: game);
            Assert.Equal(2, loaded.Assets.Count);
            Assert.Equal([dupHostA.Record.AssetID, dupHostB.Record.AssetID, dupHostA.Record.AssetID], loaded.Layers[0].AssetIds);
            Assert.Equal([dupHostA.Record.AssetID], loaded.Layers[1].AssetIds);
        }

        // 4. Mixed host + EmptyAsset layer: verify detachment, checksum restoration, and output parity vs detached snapshot save.
        var mixedHosts = Enumerable.Range(0, 5)
            .Select(i => MakeTimerHost(0x14000000u + (uint)i, $"MIXED_TIMR_{i}", 6.0f + i, 0xABCD0000u + (uint)i))
            .ToList();
        var mixedEmptyRecords = Enumerable.Range(0, 5)
            .Select(i => new AssetRecord($"MIXED_TEXT_{i}", AssetType.Text, AssetFlags.SourceFile, [(byte)(i + 1), 0x10, 0x20, 0x30], game, platform)
            {
                AssetID = 0x14000100u + (uint)i
            })
            .ToList();

        var interleavedIds = new List<uint>();
        for (int i = 0; i < 5; i++)
        {
            interleavedIds.Add(mixedHosts[i].Record.AssetID);
            interleavedIds.Add(mixedEmptyRecords[i].AssetID);
        }

        var mixedPackageHost = ArchiveService.GeneratePackage(platform, game, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "mixed");
        var mixedHostContainer = new ArchiveContainer(
            game,
            platform,
            mixedPackageHost,
            mixedHosts.Select(x => x.Record).Concat(mixedEmptyRecords).ToList(),
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [.. interleavedIds], DebugValue = -1, KeepsOpenedOrder = true }],
            hipb: new ArchiveHipbMetadata())
        {
            AssetHosts = mixedHosts.Select(x => x.Host).ToList()
        };

        byte[] mixedHostSaved = adapter.SaveToBytes(mixedHostContainer, includeHipb: false);
        AssertHostsDetachedWithOriginalChecksums(mixedHosts);

        // Build an equivalent detached snapshot container (AssetHosts == null) with serialized host records and verify byte parity.
        var detachedRecords = mixedHosts.Select(x => x.Host.ToAssetRecord(game, platform))
            .Concat(mixedEmptyRecords)
            .ToList();
        var mixedPackageDetached = ArchiveService.GeneratePackage(platform, game, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "mixed");
        var mixedDetachedContainer = new ArchiveContainer(
            game,
            platform,
            mixedPackageDetached,
            detachedRecords,
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [.. interleavedIds], DebugValue = -1, KeepsOpenedOrder = true }],
            hipb: new ArchiveHipbMetadata());

        byte[] mixedDetachedSaved = adapter.SaveToBytes(mixedDetachedContainer, includeHipb: false);
        Assert.Equal(ZeroPmodTimestamp(mixedDetachedSaved), ZeroPmodTimestamp(mixedHostSaved));
    }

    [Fact]
    public void SaveFailureDuringSyncOrCommitDetachesAllReusedHostAssetsAndRestoresChecksums()
    {
        var adapter = new EvilHopContainerAdapter();
        const GameVersion game = GameVersion.BFBB;
        const Platform platform = Platform.GameCube;

        static (AssetRecord Record, AssetHost Host, EvilHop.Assets.TimerAsset Backing, uint OriginalChecksum) MakeTimerHost(
            uint id,
            string name,
            uint originalChecksum)
        {
            var backing = new EvilHop.Assets.TimerAsset
            {
                Id = new AssetId(id),
                Name = name,
                Seconds = 2.5f
            };
            backing.Physical.Checksum = originalChecksum;

            var host = AssetHost.FromEvilHop(backing, game, platform);
            var record = new AssetRecord(
                host.AssetName,
                AssetType.Timer,
                host.Flags,
                null,
                game,
                platform)
            {
                AssetID = id,
                Checksum = unchecked((int)originalChecksum)
            };
            return (record, host, backing, originalChecksum);
        }

        // 1. Failure mid-SyncSessionLayersAndAssets (layer 0 synced; layer 1 prepares one host then throws on missing record).
        var syncLayer0 = Enumerable.Range(0, 4)
            .Select(i => MakeTimerHost(0x21000000u + (uint)i, $"SYNC_L0_{i}", 0xA1000000u + (uint)i))
            .ToList();
        var syncLayer1Host = MakeTimerHost(0x21000100u, "SYNC_L1_0", 0xA1000100u);
        var syncAll = syncLayer0.Append(syncLayer1Host).ToList();

        var syncPackage = ArchiveService.GeneratePackage(platform, game, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "sync_fail");
        var syncFailContainer = new ArchiveContainer(
            game,
            platform,
            syncPackage,
            syncAll.Select(x => x.Record).ToList(),
            [
                new ArchiveLayerEntry
                {
                    Type = LayerType.Default,
                    AssetIds = syncLayer0.Select(x => x.Record.AssetID).ToList(),
                    DebugValue = -1,
                    KeepsOpenedOrder = true
                },
                new ArchiveLayerEntry
                {
                    Type = LayerType.Default,
                    AssetIds = [syncLayer1Host.Record.AssetID, 0xDEADBEEFu],
                    DebugValue = -1,
                    KeepsOpenedOrder = true
                }
            ],
            hipb: new ArchiveHipbMetadata())
        {
            AssetHosts = syncAll.Select(x => x.Host).ToList()
        };

        Assert.Throws<KeyNotFoundException>(() => adapter.SaveToBytes(syncFailContainer, includeHipb: false));

        foreach (var (_, _, backing, originalChecksum) in syncAll)
        {
            Assert.Null(backing.Layer);
            Assert.Equal(originalChecksum, backing.Physical.Checksum);
        }

        // 2. Failure during assetSession.Commit() (unsupported alignment > AssetSession.MaxAlignment).
        var commitHosts = Enumerable.Range(0, 6)
            .Select(i => MakeTimerHost(0x22000000u + (uint)i, $"COMMIT_TIMR_{i}", 0xB2000000u + (uint)i))
            .ToList();
        var invalidAlignmentEmpty = new AssetRecord("BAD_ALIGN_TEXT", AssetType.Text, AssetFlags.SourceFile, [0x01, 0x02, 0x03, 0x04], game, platform)
        {
            AssetID = 0x22000100u,
            Alignment = EvilHop.Assets.AssetSession.MaxAlignment + 1
        };

        var commitPackage = ArchiveService.GeneratePackage(platform, game, new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc), "commit_fail");
        var commitFailContainer = new ArchiveContainer(
            game,
            platform,
            commitPackage,
            commitHosts.Select(x => x.Record).Append(invalidAlignmentEmpty).ToList(),
            [
                new ArchiveLayerEntry
                {
                    Type = LayerType.Default,
                    AssetIds = commitHosts.Take(3).Select(x => x.Record.AssetID).Append(invalidAlignmentEmpty.AssetID).ToList(),
                    DebugValue = -1,
                    KeepsOpenedOrder = true
                },
                new ArchiveLayerEntry
                {
                    Type = LayerType.Default,
                    AssetIds = commitHosts.Skip(3).Select(x => x.Record.AssetID).ToList(),
                    DebugValue = -1,
                    KeepsOpenedOrder = true
                }
            ],
            hipb: new ArchiveHipbMetadata())
        {
            AssetHosts = commitHosts.Select(x => x.Host).ToList()
        };

        Assert.Throws<InvalidOperationException>(() => adapter.SaveToBytes(commitFailContainer, includeHipb: false));

        foreach (var (_, _, backing, originalChecksum) in commitHosts)
        {
            Assert.Null(backing.Layer);
            Assert.Equal(originalChecksum, backing.Physical.Checksum);
        }
    }

    [Fact]
    public void NonClosingStream_DelegatesReadByteWriteByteAndCopyTo_AndLeavesInnerStreamOpen()
    {
        using var backing = new MemoryStream();
        using var counting = new CountingStream(backing);

        byte[] payload = [0x10, 0x20, 0x7F, 0x80, 0xFF];

        using (var wrapper = new EvilHopContainerAdapter.NonClosingStream(counting))
        {
            foreach (byte b in payload)
                wrapper.WriteByte(b);

            Assert.Equal(payload.Length, counting.WriteByteCalls);
            Assert.Equal(0, counting.WriteArrayCalls);
            Assert.Equal(0, counting.WriteSpanCalls);

            wrapper.Position = 0;
            for (int i = 0; i < payload.Length; i++)
                Assert.Equal(payload[i], wrapper.ReadByte());

            Assert.Equal(-1, wrapper.ReadByte());
            Assert.Equal(payload.Length + 1, counting.ReadByteCalls);
            Assert.Equal(0, counting.ReadArrayCalls);
            Assert.Equal(0, counting.ReadSpanCalls);

            wrapper.Position = 0;
            using var defaultCopyDest = new MemoryStream();
            wrapper.CopyTo(defaultCopyDest);
            Assert.Equal(payload, defaultCopyDest.ToArray());
            Assert.Equal(1, counting.CopyToCalls);

            wrapper.Position = 0;
            using var sizedCopyDest = new MemoryStream();
            wrapper.CopyTo(sizedCopyDest, 64);
            Assert.Equal(payload, sizedCopyDest.ToArray());
            Assert.Equal(2, counting.CopyToCalls);
            Assert.Equal(64, counting.LastCopyToBufferSize);
            Assert.Equal(0, counting.ReadArrayCalls);
            Assert.Equal(0, counting.ReadSpanCalls);
        }

        Assert.Equal(0, counting.DisposeCalls);
        Assert.True(counting.CanRead);
        Assert.True(counting.CanWrite);
        Assert.True(counting.CanSeek);

        counting.Position = 0;
        Assert.Equal(payload[0], counting.ReadByte());
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void NonClosingStream_ReadByteWriteByteAndCopyTo_AllocateZeroBytesOnMemoryStream()
    {
        byte[] payload = new byte[256];
        for (int i = 0; i < payload.Length; i++)
            payload[i] = (byte)i;

        using var readSource = new MemoryStream(payload, writable: false);
        using var readWrapper = new EvilHopContainerAdapter.NonClosingStream(readSource);

        int checksum = 0;
        AllocationAssert.ZeroBytes(
            action: () =>
            {
                int sum = 0;
                int value;
                while ((value = readWrapper.ReadByte()) != -1)
                    sum += value;
                checksum = sum;
            },
            beforeEach: () => readWrapper.Position = 0);
        Assert.Equal(payload.Length * (payload.Length - 1) / 2, checksum);

        using var writeTarget = new MemoryStream(payload.Length);
        using var writeWrapper = new EvilHopContainerAdapter.NonClosingStream(writeTarget);

        AllocationAssert.ZeroBytes(
            action: () =>
            {
                for (int i = 0; i < payload.Length; i++)
                    writeWrapper.WriteByte(payload[i]);
            },
            beforeEach: () => writeWrapper.Position = 0);
        Assert.Equal(payload, writeTarget.ToArray());

        using var copySource = new MemoryStream(payload, writable: false);
        using var copyWrapper = new EvilHopContainerAdapter.NonClosingStream(copySource);
        using var copyDest = new MemoryStream(payload.Length);

        AllocationAssert.ZeroBytes(
            action: () => copyWrapper.CopyTo(copyDest, 128),
            beforeEach: () =>
            {
                copyWrapper.Position = 0;
                copyDest.Position = 0;
            });
        Assert.Equal(payload, copyDest.ToArray());
    }

    [Fact]
    public void NonClosingStream_PreservesExceptionsFromInnerStream()
    {
        using var backing = new MemoryStream([0x01, 0x02, 0x03], writable: true);
        using var nonReadable = new CountingStream(backing, canRead: false, canWrite: true);
        using var nonReadableWrapper = new EvilHopContainerAdapter.NonClosingStream(nonReadable);
        using var dest = new MemoryStream();

        Assert.Throws<NotSupportedException>(() => { _ = nonReadableWrapper.ReadByte(); });
        Assert.Throws<NotSupportedException>(() => nonReadableWrapper.CopyTo(dest, 64));

        using var nonWritable = new CountingStream(backing, canRead: true, canWrite: false);
        using var nonWritableWrapper = new EvilHopContainerAdapter.NonClosingStream(nonWritable);

        Assert.Throws<NotSupportedException>(() => nonWritableWrapper.WriteByte(0x42));
        Assert.Throws<ArgumentNullException>(() => nonWritableWrapper.CopyTo(null!, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() => nonWritableWrapper.CopyTo(dest, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => nonWritableWrapper.CopyTo(dest, -16));
    }

    [Fact]
    public void AdapterLoadAndSave_DelegateReadByte_RoundTripIdentically_AndLeaveCallerStreamOpen()
    {
        var adapter = new EvilHopContainerAdapter();
        const GameVersion game = GameVersion.BFBB;
        const Platform platform = Platform.GameCube;
        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc), "stream_test");

        var records = new List<AssetRecord>();
        var assetIds = new List<uint>();
        for (int i = 0; i < 16; i++)
        {
            byte[] data = Enumerable.Range(0, 24 + i).Select(b => (byte)((i * 13 + b) & 0xFF)).ToArray();
            var record = new AssetRecord($"stream_asset_{i:D2}", AssetType.Text, AssetFlags.SourceFile, data, game, platform);
            records.Add(record);
            assetIds.Add(record.AssetID);
        }

        var container = new ArchiveContainer(
            game,
            platform,
            package,
            records,
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = assetIds, DebugValue = -1 }],
            hipb: new ArchiveHipbMetadata());

        using var backing = new MemoryStream();
        using var counting = new CountingStream(backing);

        adapter.Save(container, counting, includeHipb: true);
        Assert.Equal(0, counting.DisposeCalls);
        Assert.True(counting.CanSeek);
        Assert.True(counting.Length > 0);
        byte[] savedBytes = backing.ToArray();

        counting.Position = 0;
        var loaded = adapter.Load(counting);
        Assert.Equal(0, counting.DisposeCalls);
        Assert.True(counting.CanRead);
        Assert.True(counting.ReadByteCalls > 0);
        Assert.Equal(records.Count, loaded.Assets.Count);

        byte[] roundTrippedBytes = adapter.SaveToBytes(loaded, includeHipb: true);
        Assert.Equal(savedBytes, roundTrippedBytes);
    }

    private sealed class CountingStream(Stream inner, bool canRead = true, bool canWrite = true) : Stream
    {
        public int ReadByteCalls { get; private set; }
        public int WriteByteCalls { get; private set; }
        public int CopyToCalls { get; private set; }
        public int LastCopyToBufferSize { get; private set; }
        public int ReadArrayCalls { get; private set; }
        public int ReadSpanCalls { get; private set; }
        public int WriteArrayCalls { get; private set; }
        public int WriteSpanCalls { get; private set; }
        public int DisposeCalls { get; private set; }

        public override bool CanRead => canRead && inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => canWrite && inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!CanRead)
                throw new NotSupportedException();
            ReadArrayCalls++;
            return inner.Read(buffer, offset, count);
        }

        public override int Read(Span<byte> buffer)
        {
            if (!CanRead)
                throw new NotSupportedException();
            ReadSpanCalls++;
            return inner.Read(buffer);
        }

        public override int ReadByte()
        {
            if (!CanRead)
                throw new NotSupportedException();
            ReadByteCalls++;
            return inner.ReadByte();
        }

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (!CanWrite)
                throw new NotSupportedException();
            WriteArrayCalls++;
            inner.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (!CanWrite)
                throw new NotSupportedException();
            WriteSpanCalls++;
            inner.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            if (!CanWrite)
                throw new NotSupportedException();
            WriteByteCalls++;
            inner.WriteByte(value);
        }

        public override void CopyTo(Stream destination, int bufferSize)
        {
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferSize);
            if (!CanRead)
                throw new NotSupportedException();
            CopyToCalls++;
            LastCopyToBufferSize = bufferSize;
            inner.CopyTo(destination, bufferSize);
        }

        protected override void Dispose(bool disposing)
        {
            DisposeCalls++;
            base.Dispose(disposing);
        }
    }

    private static HipHopFile.Game ToHipGame(GameVersion game) => game switch
    {
        GameVersion.N100F => HipHopFile.Game.Scooby,
        GameVersion.BFBB => HipHopFile.Game.BFBB,
        GameVersion.Incredibles or GameVersion.TSSM => HipHopFile.Game.Incredibles,
        GameVersion.ROTU => HipHopFile.Game.ROTU,
        GameVersion.Ratatouille => HipHopFile.Game.RatProto,
        _ => throw new ArgumentOutOfRangeException(nameof(game), game, "Unsupported GameVersion.")
    };

    private static HipPlatform ToHipPlatform(Platform platform) => platform switch
    {
        Platform.PlayStation2 => HipPlatform.PS2,
        Platform.GameCube => HipPlatform.GameCube,
        Platform.Xbox => HipPlatform.Xbox,
        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "Unsupported Platform.")
    };

    private static Platform? FromHipPlatform(HipPlatform platform) => platform switch
    {
        HipPlatform.Unknown => null,
        HipPlatform.PS2 => Platform.PlayStation2,
        HipPlatform.GameCube => Platform.GameCube,
        HipPlatform.Xbox => Platform.Xbox,
        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, "Unsupported HipHopFile.Platform.")
    };

    private static AssetType AssetTypeFromAhdr(Section_AHDR ahdr)
    {
        if (ahdr.assetType == HipAssetType.Custom)
            return EvilHopExtensions.AssetTypeFromCode(ahdr.customAssetTypeCode);
        if (ahdr.assetType == HipAssetType.JSPInfo)
            return AssetType.JSP;
        if (ahdr.assetType == HipAssetType.CustomDyna)
            return AssetType.Dynamic;
        if (LegacyAssetNameTable.TryParse(ahdr.assetType.ToString(), out AssetKind kind))
            return kind.AssetType;
        throw new ArgumentOutOfRangeException(nameof(ahdr), ahdr.assetType, "Unsupported HipHopFile.AssetType.");
    }

    private static byte[] ZeroPmodTimestamp(byte[] archiveBytes)
    {
        byte[] copy = (byte[])archiveBytes.Clone();
        // PMOD block: 4-byte tag 'P','M','O','D' + 4-byte length (4) + 4-byte Unix timestamp.
        for (int i = 0; i <= copy.Length - 12; i++)
        {
            if (copy[i] == (byte)'P' &&
                copy[i + 1] == (byte)'M' &&
                copy[i + 2] == (byte)'O' &&
                copy[i + 3] == (byte)'D')
            {
                copy[i + 8] = 0;
                copy[i + 9] = 0;
                copy[i + 10] = 0;
                copy[i + 11] = 0;
                break;
            }
        }

        return copy;
    }
}
