using System;
using System.Collections.Generic;
using IndustrialPark.Archives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace IndustrialParkTest.ArchiveEditors;

public class AssetClipboardJsonConverterTests
{
    [Theory]
    [InlineData("SIMP", AssetType.SimpleObject)]
    [InlineData("DYNA", AssetType.Dynamic)]
    [InlineData("JSP ", AssetType.JSP)]
    [InlineData("RAW ", AssetType.RawImage)]
    [InlineData("TRIG", AssetType.Trigger)]
    [InlineData("MODL", AssetType.Model)]
    public void ReadJson_ParsesFourLetterAssetTypeCodes(string code, AssetType expected)
    {
        string json = $$"""
        {
            "assetID": 305419896,
            "assetType": {{JsonConvert.SerializeObject(code)}},
            "isJspInfo": false,
            "flags": 1,
            "assetName": "TEST_ASSET",
            "assetFileName": "test.dat",
            "checksum": -42,
            "data": "AQIDBA==",
            "game": "BFBB",
            "platform": "GameCube"
        }
        """;

        var ahdr = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>(json);
        Assert.NotNull(ahdr);
        Assert.Equal(305419896u, ahdr.assetID);
        Assert.Equal(expected, ahdr.assetType);
        Assert.False(ahdr.isJspInfo);
        Assert.Equal(AssetFlags.SourceFile, ahdr.flags);
        Assert.Equal("TEST_ASSET", ahdr.assetName);
        Assert.Equal("test.dat", ahdr.assetFileName);
        Assert.Equal(-42, ahdr.checksum);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, ahdr.data);
        Assert.Equal(GameVersion.BFBB, ahdr.game);
        Assert.Equal(Platform.GameCube, ahdr.platform);
    }

    [Theory]
    [InlineData(7, AssetType.BSP, false)]
    [InlineData(34, AssetType.JSP, false)]
    [InlineData(35, AssetType.JSP, true)]
    [InlineData(42, AssetType.Model, false)]
    public void ReadJson_ParsesLegacyAssetTypeOrdinals(int ordinal, AssetType expectedType, bool expectedJspInfo)
    {
        string json = $$"""
        {
            "assetID": 100,
            "assetType": {{ordinal}},
            "isJspInfo": false,
            "flags": 0,
            "assetName": "LEGACY_ORDINAL"
        }
        """;

        var ahdr = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>(json);
        Assert.NotNull(ahdr);
        Assert.Equal(expectedType, ahdr.assetType);
        Assert.Equal(expectedJspInfo, ahdr.isJspInfo);
    }

    [Fact]
    public void ReadJson_ParsesRawFourCCAssetTypeInteger()
    {
        uint rawFourCC = (uint)AssetType.SimpleObject;
        string json = $$"""
        {
            "assetID": 101,
            "assetType": {{rawFourCC}},
            "flags": 0
        }
        """;

        var ahdr = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>(json);
        Assert.NotNull(ahdr);
        Assert.Equal(AssetType.SimpleObject, ahdr.assetType);
        Assert.False(ahdr.isJspInfo);
    }

    [Theory]
    [InlineData("""{"isJspInfo": false, "assetType": "JSPInfo"}""")]
    [InlineData("""{"assetType": "JSPInfo", "isJspInfo": false}""")]
    [InlineData("""{"assetType": "JSPInfo"}""")]
    [InlineData("""{"assetType": 35, "isJspInfo": false}""")]
    [InlineData("""{"isJspInfo": false, "assetType": 35}""")]
    [InlineData("""{"assetType": "JSP ", "isJspInfo": true}""")]
    [InlineData("""{"isJspInfo": true, "assetType": "JSP "}""")]
    public void ReadJson_PreservesIsJspInfoRegardlessOfPropertyOrder(string json)
    {
        var ahdr = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>(json);
        Assert.NotNull(ahdr);
        Assert.Equal(AssetType.JSP, ahdr.assetType);
        Assert.True(ahdr.isJspInfo);
    }

    [Theory]
    [InlineData("0", AssetFlags.None)]
    [InlineData("1", AssetFlags.SourceFile)]
    [InlineData("5", AssetFlags.SourceFile | AssetFlags.ReadTransform)]
    [InlineData("\"0\"", AssetFlags.None)]
    [InlineData("\"15\"", AssetFlags.SourceFile | AssetFlags.SourceVirtual | AssetFlags.ReadTransform | AssetFlags.WriteTransform)]
    [InlineData("\"\"", AssetFlags.None)]
    [InlineData("\"   \"", AssetFlags.None)]
    [InlineData("\"None\"", AssetFlags.None)]
    [InlineData("\"SOURCE_FILE\"", AssetFlags.SourceFile)]
    [InlineData("\"SourceFile, ReadTransform\"", AssetFlags.SourceFile | AssetFlags.ReadTransform)]
    [InlineData("\"SOURCE_VIRTUAL, , WRITE_TRANSFORM\"", AssetFlags.SourceVirtual | AssetFlags.WriteTransform)]
    [InlineData("\"sourcefile, writetransform\"", AssetFlags.SourceFile | AssetFlags.WriteTransform)]
    [InlineData("\"SOURCE_FILE, None, 0\"", AssetFlags.SourceFile)]
    [InlineData("null", AssetFlags.None)]
    public void ReadJson_ParsesNumericAndCommaSeparatedFlags(string rawFlagsJson, AssetFlags expected)
    {
        string json = $$"""{"flags": {{rawFlagsJson}}}""";
        var ahdr = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>(json);
        Assert.NotNull(ahdr);
        Assert.Equal(expected, ahdr.flags);

        // Verify JToken overload parity as well.
        JToken token = JToken.Parse(rawFlagsJson);
        Assert.Equal(expected, SectionAhdrClipboardJsonConverter.ParseAssetFlags(token));
    }

    [Theory]
    [InlineData("null", null)]
    [InlineData("\"\"", null)]
    [InlineData("\"Unknown\"", null)]
    [InlineData("\"N100F\"", GameVersion.N100F)]
    [InlineData("\"Scooby\"", GameVersion.N100F)]
    [InlineData("\"BFBB\"", GameVersion.BFBB)]
    [InlineData("\"Incredibles\"", GameVersion.Incredibles)]
    [InlineData("\"TSSM\"", GameVersion.TSSM)]
    [InlineData("\"ROTU\"", GameVersion.ROTU)]
    [InlineData("\"Ratatouille\"", GameVersion.Ratatouille)]
    [InlineData("\"RatProto\"", GameVersion.Ratatouille)]
    [InlineData("0", null)]
    [InlineData("1", GameVersion.N100F)]
    [InlineData("2", GameVersion.BFBB)]
    [InlineData("3", GameVersion.Incredibles)]
    [InlineData("4", GameVersion.ROTU)]
    [InlineData("5", GameVersion.Ratatouille)]
    public void ReadJson_ParsesLegacyGameOrdinalsAndAliases(string rawGameJson, GameVersion? expected)
    {
        string json = $$"""{"game": {{rawGameJson}}}""";
        var ahdr = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>(json);
        Assert.NotNull(ahdr);
        Assert.Equal(expected, ahdr.game);
    }

    [Theory]
    [InlineData("null", null)]
    [InlineData("\"\"", null)]
    [InlineData("\"Unknown\"", null)]
    [InlineData("\"GameCube\"", Platform.GameCube)]
    [InlineData("\"Xbox\"", Platform.Xbox)]
    [InlineData("\"PlayStation2\"", Platform.PlayStation2)]
    [InlineData("\"PS2\"", Platform.PlayStation2)]
    [InlineData("0", null)]
    [InlineData("1", Platform.PlayStation2)]
    [InlineData("2", Platform.GameCube)]
    [InlineData("3", Platform.Xbox)]
    public void ReadJson_ParsesLegacyPlatformOrdinalsAndAliases(string rawPlatformJson, Platform? expected)
    {
        string json = $$"""{"platform": {{rawPlatformJson}}}""";
        var ahdr = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>(json);
        Assert.NotNull(ahdr);
        Assert.Equal(expected, ahdr.platform);
    }

    [Fact]
    public void ReadJson_ParsesDataAsBase64JsonByteArrayEmptyAndNull()
    {
        var fromBase64 = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>("""{"data": "AQID/w=="}""");
        Assert.NotNull(fromBase64);
        Assert.Equal(new byte[] { 1, 2, 3, 255 }, fromBase64.data);

        var fromEmptyBase64 = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>("""{"data": ""}""");
        Assert.NotNull(fromEmptyBase64);
        Assert.NotNull(fromEmptyBase64.data);
        Assert.Empty(fromEmptyBase64.data);

        var fromArray = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>("""{"data": [0, 1, 2, 128, 255]}""");
        Assert.NotNull(fromArray);
        Assert.Equal(new byte[] { 0, 1, 2, 128, 255 }, fromArray.data);

        var fromEmptyArray = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>("""{"data": []}""");
        Assert.NotNull(fromEmptyArray);
        Assert.NotNull(fromEmptyArray.data);
        Assert.Empty(fromEmptyArray.data);

        var fromNull = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>("""{"data": null}""");
        Assert.NotNull(fromNull);
        Assert.Null(fromNull.data);
    }

    [Fact]
    public void ReadJson_HandlesNullRootAndAllNullFieldsGracefully()
    {
        Assert.Null(JsonConvert.DeserializeObject<Section_AHDR_Clipboard>("null"));

        const string allNulls = """
        {
            "assetID": null,
            "assetType": null,
            "customAssetTypeCode": null,
            "isJspInfo": null,
            "flags": null,
            "assetName": null,
            "assetFileName": null,
            "checksum": null,
            "data": null,
            "game": null,
            "platform": null
        }
        """;

        var ahdr = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>(allNulls);
        Assert.NotNull(ahdr);
        Assert.Equal(0u, ahdr.assetID);
        Assert.Equal(default, ahdr.assetType);
        Assert.Null(ahdr.customAssetTypeCode);
        Assert.False(ahdr.isJspInfo);
        Assert.Equal(AssetFlags.None, ahdr.flags);
        Assert.Null(ahdr.assetName);
        Assert.Null(ahdr.assetFileName);
        Assert.Equal(0, ahdr.checksum);
        Assert.Null(ahdr.data);
        Assert.Null(ahdr.game);
        Assert.Null(ahdr.platform);
    }

    [Fact]
    public void ReadJson_SkipsUnknownScalarAndNestedProperties()
    {
        const string json = """
        {
            "unknownScalar": 12345,
            "assetID": 777,
            "unknownObject": { "nested": [1, 2, { "deep": true }], "flag": "ok" },
            "assetType": "SIMP",
            "unknownArray": [ { "a": 1 }, [2, 3], null, "str" ],
            "assetName": "AFTER_UNKNOWN",
            "data": "AQID",
            "game": "BFBB",
            "platform": "Xbox"
        }
        """;

        var ahdr = JsonConvert.DeserializeObject<Section_AHDR_Clipboard>(json);
        Assert.NotNull(ahdr);
        Assert.Equal(777u, ahdr.assetID);
        Assert.Equal(AssetType.SimpleObject, ahdr.assetType);
        Assert.Equal("AFTER_UNKNOWN", ahdr.assetName);
        Assert.Equal(new byte[] { 1, 2, 3 }, ahdr.data);
        Assert.Equal(GameVersion.BFBB, ahdr.game);
        Assert.Equal(Platform.Xbox, ahdr.platform);
    }

    [Theory]
    [InlineData("[1, 2, 3]")]
    [InlineData("42")]
    [InlineData("\"not-an-object\"")]
    [InlineData("true")]
    [InlineData("""{"flags": true}""")]
    [InlineData("""{"flags": [1, 2]}""")]
    [InlineData("""{"flags": "NOT_A_REAL_FLAG"}""")]
    [InlineData("""{"game": true}""")]
    [InlineData("""{"game": "NotAGame"}""")]
    [InlineData("""{"game": 99}""")]
    [InlineData("""{"platform": false}""")]
    [InlineData("""{"platform": "NotAPlatform"}""")]
    [InlineData("""{"platform": 99}""")]
    [InlineData("""{"data": true}""")]
    [InlineData("""{"data": {"nested": 1}}""")]
    [InlineData("""{"data": [256]}""")]
    [InlineData("""{"data": "not_valid_base64!!!"}""")]
    public void ReadJson_ThrowsJsonSerializationExceptionOnInvalidTokens(string json)
    {
        Assert.Throws<JsonSerializationException>(() =>
            JsonConvert.DeserializeObject<Section_AHDR_Clipboard>(json));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void Deserialize2500SmallAssets_MaintainsStreamingAllocationInvariant()
    {
        const int assetCount = 2500;
        var items = new List<AssetClipboard>(assetCount);
        var rng = new Random(42);
        AssetType[] types =
        [
            AssetType.SimpleObject,
            AssetType.Dynamic,
            AssetType.Trigger,
            AssetType.Model,
            AssetType.JSP,
            AssetType.RawImage
        ];

        for (int i = 0; i < assetCount; i++)
        {
            byte[] payload = new byte[128];
            rng.NextBytes(payload);
            var record = new AssetRecord
            {
                AssetID = (uint)(0x10000000 + i),
                AssetKind = new AssetKind(types[i % types.Length], null, i % 17 == 0),
                Flags = AssetFlags.SourceFile | AssetFlags.ReadTransform,
                AssetName = $"SMALL_ASSET_{i:D4}",
                AssetFileName = $"small_{i:D4}.dat",
                Checksum = i * 31,
                Data = payload,
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube,
                FileSize = payload.Length,
            };
            items.Add(new AssetClipboard(record, null, null, GameVersion.BFBB));
        }

        string json = JsonConvert.SerializeObject(items, Formatting.None);

        // Warm up serializer metadata and caches.
        var warmup = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);
        Assert.NotNull(warmup);
        Assert.Equal(assetCount, warmup.Count);

        long before = GC.GetAllocatedBytesForCurrentThread();
        var deserialized = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.NotNull(deserialized);
        Assert.Equal(assetCount, deserialized.Count);
        Assert.Equal("SMALL_ASSET_0000", deserialized[0].AHDR.assetName);
        Assert.Equal("SMALL_ASSET_2499", deserialized[assetCount - 1].AHDR.assetName);

        // Baseline JObject.Load allocated ~14-15 MB; streaming JsonReader stays well under 4 MB.
        const long maxAllowedBytes = 4L * 1024 * 1024;
        Assert.True(
            allocatedBytes < maxAllowedBytes,
            $"Expected streaming deserialization of {assetCount} small assets to allocate < {maxAllowedBytes:N0} bytes, but allocated {allocatedBytes:N0} bytes.");
    }
}
