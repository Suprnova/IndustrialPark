using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using Xunit;
using IndustrialPark.Other;

namespace IndustrialParkTest.Archives;

[Collection("Asset reference display")]
public class ArchiveContainerModelTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "IndustrialParkContainerModels_" + Guid.NewGuid().ToString("N"));

    public ArchiveContainerModelTests()
    {
        Directory.CreateDirectory(directory);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, true);
    }

    [Fact]
    public void ArchiveContainerGameAndPlatformMutationPropagatesAndResolvesDynaKind()
    {
        uint dynaId = AssetRecord.BKDRHash("deferred_textbox");
        using var writer = new EndianBinaryWriter(Endianness.Big);
        writer.Write(dynaId);
        writer.Write((byte)0x1D);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write((uint)DynamicKind.TextBox);
        writer.Write((short)3);
        writer.Write((short)0);
        byte[] dynaPayload = writer.ToArray();

        // Start with null game & null platform (e.g., N100F archive loaded before user selects platform)
        var textRecord = new AssetRecord("plain_text", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3], game: null, platform: null);
        var dynaRecord = new AssetRecord("deferred_textbox", AssetType.Dynamic, AssetFlags.SourceFile, dynaPayload, game: null, platform: null);

        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.N100F, new DateTime(2002, 5, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var container = new ArchiveContainer(
            game: null,
            platform: null,
            package: package,
            assets: [textRecord, dynaRecord],
            layers: [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [textRecord.AssetID, dynaRecord.AssetID] }]);

        Assert.Null(container.Game);
        Assert.Null(container.Platform);
        Assert.Null(container.Assets[1].AssetKind.DynamicKind);

        container.Game = GameVersion.N100F;
        Assert.All(container.Assets, a => Assert.Equal(GameVersion.N100F, a.Game));
        Assert.Null(container.Assets[1].AssetKind.DynamicKind);

        // Setting Platform from null to GameCube must propagate Platform AND decode big-endian DynamicKind
        container.Platform = Platform.GameCube;
        Assert.All(container.Assets, a => Assert.Equal(Platform.GameCube, a.Platform));
        Assert.Equal(AssetKind.FromDynamic(DynamicKind.TextBox), container.Assets[1].AssetKind);
        Assert.Equal(DynamicKind.TextBox, container.Assets[1].AssetKind.DynamicKind);
    }

    [Fact]
    public void ArchiveContainerPreservesReferencesWhenMetadataMatches()
    {
        uint dynaId = AssetRecord.BKDRHash("matching_textbox");
        using var writer = new EndianBinaryWriter(Endianness.Big);
        writer.Write(dynaId);
        writer.Write((byte)0x1D);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write((uint)DynamicKind.TextBox);
        writer.Write((short)3);
        writer.Write((short)0);
        byte[] dynaPayload = writer.ToArray();

        var textRecord = new AssetRecord("matching_text", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3], GameVersion.BFBB, Platform.GameCube);
        var dynaRecord = new AssetRecord("matching_textbox", AssetKind.FromDynamic(DynamicKind.TextBox), AssetFlags.SourceFile, dynaPayload, GameVersion.BFBB, Platform.GameCube);
        var shortDynaRecord = new AssetRecord("short_dyna", AssetType.Dynamic, AssetFlags.SourceFile, [1, 2, 3], GameVersion.BFBB, Platform.GameCube);
        var originalAssets = new List<AssetRecord> { textRecord, dynaRecord, shortDynaRecord };

        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 1, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var profile = EvilHop.Serialization.Serializer.Create(GameVersion.BFBB).Profile with { Platform = Platform.GameCube };
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [textRecord.AssetID, dynaRecord.AssetID, shortDynaRecord.AssetID] }
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.GameCube,
            package,
            originalAssets,
            layers,
            formatProfile: profile);

        Assert.Same(profile, container.FormatProfile);
        Assert.Same(textRecord, container.Assets[0]);
        Assert.Same(dynaRecord, container.Assets[1]);
        Assert.Same(shortDynaRecord, container.Assets[2]);

        // Matching setter reassignments must also be no-ops
        container.Game = GameVersion.BFBB;
        container.Platform = Platform.GameCube;

        Assert.Same(profile, container.FormatProfile);
        Assert.Same(textRecord, container.Assets[0]);
        Assert.Same(dynaRecord, container.Assets[1]);
        Assert.Same(shortDynaRecord, container.Assets[2]);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ArchiveContainerAvoidsCloningAllocationsWhenMetadataMatches()
    {
        uint dynaId = AssetRecord.BKDRHash("matching_textbox");
        using var writer = new EndianBinaryWriter(Endianness.Big);
        writer.Write(dynaId);
        writer.Write((byte)0x1D);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write((uint)DynamicKind.TextBox);
        writer.Write((short)3);
        writer.Write((short)0);
        byte[] dynaPayload = writer.ToArray();

        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 1, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var profile = EvilHop.Serialization.Serializer.Create(GameVersion.BFBB).Profile with { Platform = Platform.GameCube };
        var layers = new List<ArchiveLayerEntry>();

        var bulkAssets = new List<AssetRecord>(500);
        for (int i = 0; i < 500; i++)
        {
            bulkAssets.Add(i % 7 == 0
                ? new AssetRecord($"dyna_{i}", AssetKind.FromDynamic(DynamicKind.TextBox), AssetFlags.SourceFile, dynaPayload, GameVersion.BFBB, Platform.GameCube)
                : new AssetRecord($"text_{i}", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3], GameVersion.BFBB, Platform.GameCube));
        }

        // Warmup once before measuring allocations
        _ = new ArchiveContainer(GameVersion.BFBB, Platform.GameCube, package, bulkAssets, layers, formatProfile: profile);

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var bulkContainer = new ArchiveContainer(GameVersion.BFBB, Platform.GameCube, package, bulkAssets, layers, formatProfile: profile);
        bulkContainer.Game = GameVersion.BFBB;
        bulkContainer.Platform = Platform.GameCube;
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        Assert.Same(profile, bulkContainer.FormatProfile);
        Assert.True(allocatedBytes < 1024, $"Expected < 1024 B allocated for no-op construction and reassignment of 500 matching assets, got {allocatedBytes} B.");
    }

    [Fact]
    public void ArchiveContainerPlatformNullToGameCubeReDecodesTentativeLittleEndianDynaKind()
    {
        uint dynaId = AssetRecord.BKDRHash("tentative_textbox");
        using var writer = new EndianBinaryWriter(Endianness.Big);
        writer.Write(dynaId);
        writer.Write((byte)0x1D);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write((uint)DynamicKind.TextBox);
        writer.Write((short)3);
        writer.Write((short)0);
        byte[] dynaPayload = writer.ToArray();

        // Simulate EvilHopContainerAdapter.Load when platform == null:
        // MapDictionaryFromEvilHop populates a tentative little-endian DynamicKind while leaving Platform == null.
        DynamicKind? tentativeLeKind = ArchiveContainer.ResolveDynamicKind(dynaPayload, Platform.PlayStation2);
        Assert.NotNull(tentativeLeKind);
        Assert.NotEqual(DynamicKind.TextBox, tentativeLeKind.Value);

        var dynaRecord = new AssetRecord(
            "tentative_textbox",
            AssetKind.FromDynamic(tentativeLeKind.Value),
            AssetFlags.SourceFile,
            dynaPayload,
            game: GameVersion.BFBB,
            platform: null);

        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 1, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var container = new ArchiveContainer(
            GameVersion.BFBB,
            platform: null,
            package,
            [dynaRecord],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [dynaRecord.AssetID] }]);

        Assert.Same(dynaRecord, container.Assets[0]);

        container.Platform = Platform.GameCube;

        Assert.NotSame(dynaRecord, container.Assets[0]);
        Assert.Equal(Platform.GameCube, container.Assets[0].Platform);
        Assert.Equal(AssetKind.FromDynamic(DynamicKind.TextBox), container.Assets[0].AssetKind);
        Assert.Equal(DynamicKind.TextBox, container.Assets[0].AssetKind.DynamicKind);
    }

    [Fact]
    public void ArchiveContainerResolvesMissingDynaKindEvenWhenRecordPlatformAlreadyMatches()
    {
        uint dynaId = AssetRecord.BKDRHash("missing_kind_textbox");
        using var writer = new EndianBinaryWriter(Endianness.Big);
        writer.Write(dynaId);
        writer.Write((byte)0x1D);
        writer.Write((byte)0);
        writer.Write((ushort)0x1D);
        writer.Write((uint)DynamicKind.TextBox);
        writer.Write((short)3);
        writer.Write((short)0);
        byte[] dynaPayload = writer.ToArray();

        var textRecord = new AssetRecord("matching_text", AssetType.Text, AssetFlags.SourceFile, [1, 2, 3], GameVersion.BFBB, Platform.GameCube);
        var missingKindDyna = new AssetRecord("missing_kind_textbox", AssetType.Dynamic, AssetFlags.SourceFile, dynaPayload, GameVersion.BFBB, Platform.GameCube);

        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 1, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.GameCube,
            package,
            [textRecord, missingKindDyna],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [textRecord.AssetID, missingKindDyna.AssetID] }]);

        Assert.Same(textRecord, container.Assets[0]);
        Assert.NotSame(missingKindDyna, container.Assets[1]);
        Assert.Equal(DynamicKind.TextBox, container.Assets[1].AssetKind.DynamicKind);
    }

    [Fact]
    public void ArchiveContainerMixedAssetsOnlyCloneMismatchedRecordsAndPropagateProfileUpdates()
    {
        var matchingRecord = new AssetRecord("matching", AssetType.Text, AssetFlags.SourceFile, [1], GameVersion.BFBB, Platform.GameCube);
        var wrongGameRecord = new AssetRecord("wrong_game", AssetType.Text, AssetFlags.SourceFile, [2], GameVersion.TSSM, Platform.GameCube);
        var wrongPlatformRecord = new AssetRecord("wrong_platform", AssetType.Text, AssetFlags.SourceFile, [3], GameVersion.BFBB, Platform.PlayStation2);
        var nullMetadataRecord = new AssetRecord("null_meta", AssetType.Text, AssetFlags.SourceFile, [4], game: null, platform: null);

        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.BFBB, new DateTime(2003, 1, 1, 0, 0, 0, DateTimeKind.Utc), "test");
        var profile = EvilHop.Serialization.Serializer.Create(GameVersion.BFBB).Profile with { Platform = Platform.GameCube };
        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.GameCube,
            package,
            [matchingRecord, wrongGameRecord, wrongPlatformRecord, nullMetadataRecord],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [matchingRecord.AssetID, wrongGameRecord.AssetID, wrongPlatformRecord.AssetID, nullMetadataRecord.AssetID] }],
            formatProfile: profile);

        Assert.Same(profile, container.FormatProfile);
        Assert.Same(matchingRecord, container.Assets[0]);
        Assert.NotSame(wrongGameRecord, container.Assets[1]);
        Assert.NotSame(wrongPlatformRecord, container.Assets[2]);
        Assert.NotSame(nullMetadataRecord, container.Assets[3]);
        Assert.All(container.Assets, a =>
        {
            Assert.Equal(GameVersion.BFBB, a.Game);
            Assert.Equal(Platform.GameCube, a.Platform);
        });

        // Changing Platform clones FormatProfile and all mismatched records
        var beforePlatformChange = container.Assets.ToArray();
        container.Platform = Platform.PlayStation2;

        Assert.NotNull(container.FormatProfile);
        Assert.NotSame(profile, container.FormatProfile);
        Assert.Equal(Platform.PlayStation2, container.FormatProfile.Platform);
        for (int i = 0; i < container.Assets.Count; i++)
        {
            Assert.NotSame(beforePlatformChange[i], container.Assets[i]);
            Assert.Equal(Platform.PlayStation2, container.Assets[i].Platform);
        }

        // Changing Game to a mismatched game clears FormatProfile and clones all records
        var beforeGameChange = container.Assets.ToArray();
        container.Game = GameVersion.TSSM;

        Assert.Null(container.FormatProfile);
        for (int i = 0; i < container.Assets.Count; i++)
        {
            Assert.NotSame(beforeGameChange[i], container.Assets[i]);
            Assert.Equal(GameVersion.TSSM, container.Assets[i].Game);
        }
    }

    [Fact]
    public void LoadFromIniEmitsStructuredDiagnosticsToContainerAndCallback()
    {
        var adapter = new EvilHopContainerAdapter();
        string iniDir = Path.Combine(directory, "ini_diag");
        Directory.CreateDirectory(iniDir);

        string iniPath = Path.Combine(iniDir, "Settings.ini");
        uint missingId = AssetRecord.BKDRHash("missing_asset");

        // Create a malformed asset filename in the layer directory to trigger INI_ASSET_FILE_ERROR
        string layerDir = Path.Combine(iniDir, "00_Default");
        Directory.CreateDirectory(layerDir);
        string badFilePath = Path.Combine(layerDir, "bad_name.bin");
        File.WriteAllBytes(badFilePath, [1, 2, 3, 4]);

        string iniContent = string.Join(Environment.NewLine,
            "Game=BFBB",
            "IniVersion=2",
            "PACK.PLAT.Target=PS2",
            "LayerCount=1",
            "LayerType=0",
            "AssetAmount=1",
            $"Asset={missingId:X8};Text;1;0;missing_asset;;00000000",
            "EndLayer",
            "");
        File.WriteAllText(iniPath, iniContent);

        var callbackDiagnostics = new List<ArchiveDiagnostic>();
        var container = adapter.LoadFromIni(iniPath, d => callbackDiagnostics.Add(d));

        Assert.Equal(2, container.Diagnostics.Count);
        Assert.Equal(container.Diagnostics, callbackDiagnostics);

        var missingDiag = Assert.Single(container.Diagnostics, d => d.Code == "INI_MISSING_ASSET_DATA");
        Assert.Equal(missingId, missingDiag.AssetId);
        Assert.Contains($"{missingId:X8}", missingDiag.Message);

        var fileErrorDiag = Assert.Single(container.Diagnostics, d => d.Code == "INI_ASSET_FILE_ERROR");
        Assert.Equal("bad_name.bin", fileErrorDiag.FileName);
        Assert.Contains("bad_name.bin", fileErrorDiag.Message);
    }

    [Fact]
    public void AssetClipboardDeserializesLegacyNumericAndStringFlagsAndEvilHopFlagNames()
    {
        const string json = """
        [
            {
                "AHDR": {
                    "assetID": 1001,
                    "assetType": "TEXT",
                    "flags": 6,
                    "assetName": "numeric_flags",
                    "assetFileName": "",
                    "checksum": 0,
                    "data": "AQID",
                    "game": "BFBB",
                    "platform": "PlayStation2"
                }
            },
            {
                "AHDR": {
                    "assetID": 1002,
                    "assetType": "TEXT",
                    "flags": "SOURCE_VIRTUAL, READ_TRANSFORM",
                    "assetName": "legacy_string_flags",
                    "assetFileName": "",
                    "checksum": 0,
                    "data": "AQID",
                    "game": "BFBB",
                    "platform": "GameCube"
                }
            },
            {
                "AHDR": {
                    "assetID": 1003,
                    "assetType": "TEXT",
                    "flags": "SourceFile, WriteTransform",
                    "assetName": "evilhop_string_flags",
                    "assetFileName": "",
                    "checksum": 0,
                    "data": "AQID",
                    "game": "Incredibles",
                    "platform": "Xbox"
                }
            }
        ]
        """;

        var restored = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);
        Assert.NotNull(restored);
        Assert.Equal(3, restored.Count);

        Assert.Equal(AssetFlags.SourceVirtual | AssetFlags.ReadTransform, restored[0].AHDR.flags);
        Assert.Equal(AssetFlags.SourceVirtual | AssetFlags.ReadTransform, restored[1].AHDR.flags);
        Assert.Equal(AssetFlags.SourceFile | AssetFlags.WriteTransform, restored[2].AHDR.flags);

        var record0 = restored[0].AHDR.ToAssetRecord();
        Assert.Equal(AssetFlags.SourceVirtual | AssetFlags.ReadTransform, record0.Flags);
        Assert.Equal(GameVersion.BFBB, record0.Game);
        Assert.Equal(Platform.PlayStation2, record0.Platform);
    }

    [Theory]
    [InlineData("")]
    [InlineData("sample_text")]
    [InlineData("UPPER_AND_lower_123")]
    [InlineData("levels/hb/hb01.hip")]
    [InlineData("X;Z \t!@#$%")]
    public void AssetRecordBkdrHashMatchesHipHopFileBkdrHash(string input)
    {
        Assert.Equal(HipHopFile.Functions.BKDRHash(input), AssetRecord.BKDRHash(input));
    }

    [Fact]
    public void AssetServiceEdgeConversionRoundTripsMetadataFlagsCustomCodeAndTssm()
    {
        var customType = EvilHopExtensions.AssetTypeFromCode("Q1W2");
        var original = new AssetRecord
        {
            AssetID = AssetRecord.BKDRHash("edge_custom"),
            AssetKind = customType,
            Flags = AssetFlags.SourceVirtual | AssetFlags.ReadTransform,
            AssetName = "edge_custom",
            AssetFileName = "custom/file.bin",
            Checksum = 0x00112233,
            Data = [10, 20, 30, 40],
            Game = GameVersion.TSSM,
            Platform = Platform.GameCube,
            Alignment = 16,
            FileOffset = 512,
            FileSize = 4,
            PlusValue = 2
        };

        var asset = Assert.IsType<AssetGeneric>(AssetService.ConvertRecordToAsset(original, testBuild: false, out _));
        Assert.Equal(original.AssetID, asset.assetID);
        Assert.Equal(customType, asset.assetType);
        Assert.Equal(original.Flags, asset.flags);
        Assert.Equal(16, asset.alignment);
        Assert.Equal(GameVersion.TSSM, asset.game);
        Assert.Equal(original.Data, asset.Data);

        var roundTripped = AssetService.BuildAssetRecord(asset, Platform.GameCube);
        Assert.Equal(original.AssetID, roundTripped.AssetID);
        Assert.Equal(customType, roundTripped.AssetType);
        Assert.Equal("Q1W2", roundTripped.GetAssetTypeCode());
        Assert.Equal(original.Flags, roundTripped.Flags);
        Assert.Equal(original.Alignment, roundTripped.Alignment);
        Assert.Equal(original.FileSize, roundTripped.FileSize);
        Assert.Equal(GameVersion.TSSM, roundTripped.Game);
        Assert.Equal(Platform.GameCube, roundTripped.Platform);
        Assert.Equal(original.Data, roundTripped.Data);
    }

    [Fact]
    public void JspServiceGetDefaultJspAssetIdsReadsPrecedingBspLayerFromArchiveContainer()
    {
        var jsp1 = new AssetRecord("jsp_a", AssetType.JSP, AssetFlags.SourceFile, [1], GameVersion.BFBB, Platform.GameCube);
        var bsp = new AssetRecord("bsp_a", AssetType.BSP, AssetFlags.SourceFile, [2], GameVersion.BFBB, Platform.GameCube);
        var jsp2 = new AssetRecord("jsp_b", AssetType.JSP, AssetFlags.SourceFile, [3], GameVersion.BFBB, Platform.GameCube);
        var jspInfo = new AssetRecord("jsp_info", AssetKind.JspInfo, AssetFlags.SourceFile, [4], GameVersion.BFBB, Platform.GameCube);

        var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "test");
        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.GameCube,
            package,
            [jsp1, bsp, jsp2, jspInfo],
            [
                new ArchiveLayerEntry { Type = LayerType.BSP, AssetIds = [jsp1.AssetID, bsp.AssetID, jsp2.AssetID] },
                new ArchiveLayerEntry { Type = LayerType.JSPInfo, AssetIds = [jspInfo.AssetID] }
            ]);

        var ids = JSPService.GetDefaultJspAssetIds(container, jspInfoLayerIndex: 1);
        Assert.Equal([jsp1.AssetID, jsp2.AssetID], ids);
        Assert.Empty(JSPService.GetDefaultJspAssetIds(container, jspInfoLayerIndex: 0));
    }
}
