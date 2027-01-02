using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SharpDX;
using System;
using System.Collections.Generic;
using Xunit;
using IndustrialPark.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class PasteAssetsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void ReplacementSettingRoundTrips(bool? value)
    {
        var settings = new IPSettings { ReplaceAssetsOnPaste = value };

        var loaded = JsonConvert.DeserializeObject<IPSettings>(JsonConvert.SerializeObject(settings));

        Assert.Equal(value, loaded.ReplaceAssetsOnPaste);
    }

    [Fact]
    public void MissingReplacementSettingDefaultsToAsk()
    {
        Assert.Null(JsonConvert.DeserializeObject<IPSettings>("{}").ReplaceAssetsOnPaste);
    }

    [Theory]
    [InlineData("{\"ReplaceAssetsOnPaste\":true}", true)]
    [InlineData("{\"ReplaceAssetsOnPaste\":false}", false)]
    public void BooleanReplacementSettingsLoad(string json, bool expected)
    {
        Assert.Equal(expected, JsonConvert.DeserializeObject<IPSettings>(json).ReplaceAssetsOnPaste);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PasteReplacementChoicePreservesReferences(bool replaceExisting)
    {
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "test", false, false, false);
        int layer = archive.AddLayer();
        var existing = new AssetGeneric("target", AssetType.RawImage, [1]);
        var source = new AssetGeneric("target", AssetType.RawImage, [2]);
        var group = AssetHost.FromEvilHop(
            new EvilHop.Assets.GroupAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("group")),
                Name = "group",
                Items = { new EvilHop.Common.AssetId(source.assetID) }
            },
            GameVersion.BFBB,
            Platform.GameCube);
        existing.SetGame(GameVersion.BFBB);
        source.SetGame(GameVersion.BFBB);
        archive.AddNewAsset(existing, layer);

        var clipboard = AssetService.AssetHostsToClipboard(
            [AssetHost.FromLegacy(source, Platform.GameCube), group],
            Platform.GameCube,
            null);
        var converted = AssetService.ClipboardToAssetHosts(Platform.GameCube, GameVersion.BFBB, true,
            replaceExisting, archive.ContainsAsset, false, clipboard);
        var pasted = archive.AddMultipleAssetHosts(converted, layer, replaceExisting);

        var pastedTarget = Assert.IsType<AssetGeneric>(pasted[0].LegacyAsset);
        var pastedGroup = Assert.IsType<EvilHop.Assets.GroupAsset>(pasted[1].EvilHopAsset);
        Assert.Equal(pastedTarget.assetID, pastedGroup.Items[0].Value);
        Assert.Equal(replaceExisting, pastedTarget.assetID == existing.assetID);
        Assert.Equal(new byte[] { 2 }, pastedTarget.Data);
        Assert.Equal(replaceExisting ? 2 : 3, archive.AssetCount);
        if (!replaceExisting)
            Assert.Same(existing, archive.GetAsset(existing.assetID));
    }

    [Theory]
    [InlineData("NPC", AssetType.Villain)]
    [InlineData("Fog", AssetType.Fog)]
    [InlineData("Text", AssetType.Text)]
    [InlineData("Fly", AssetType.Fly)]
    [InlineData("SIMP", AssetType.SimpleObject)]
    [InlineData("NPC ", AssetType.NPC)]
    [InlineData("JSP ", AssetType.JSP)]
    [InlineData("VIL ", AssetType.Villain)]
    [InlineData("FOG ", AssetType.Fog)]
    public void ClipboardAssetTypeParser_ResolvesShortLegacyNamesAndFourLetterCodes(string rawType, AssetType expected)
    {
        AssetKind parsed = ClipboardAssetTypeJsonConverter.ParseAssetKind(new JValue(rawType));
        Assert.Equal(new AssetKind(expected), parsed);

        string json = $$"""
        [
            {
                "AHDR": {
                    "assetID": 12345,
                    "assetType": {{JsonConvert.SerializeObject(rawType)}},
                    "flags": 0,
                    "assetName": "sample",
                    "assetFileName": "",
                    "checksum": 0,
                    "data": "AQID",
                    "game": "BFBB",
                    "platform": "GameCube"
                }
            }
        ]
        """;

        var clipboard = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);
        Assert.NotNull(clipboard);
        Assert.Single(clipboard);
        Assert.Equal(expected, clipboard[0].AHDR.assetType);
    }

    [Theory]
    [InlineData("Ring", DynamicKind.Ring)]
    [InlineData("Taxi", DynamicKind.Taxi)]
    [InlineData("Vent", DynamicKind.Vent)]
    [InlineData("Rat", DynamicKind.Unknown3)]
    public void ClipboardAssetTypeParser_ResolvesShortLegacyDynamicNames(string rawType, DynamicKind expected)
    {
        AssetKind parsed = ClipboardAssetTypeJsonConverter.ParseAssetKind(new JValue(rawType));
        Assert.Equal(AssetKind.FromDynamic(expected), parsed);
    }

    [Theory]
    [InlineData("null", "null")]
    [InlineData("\"Unknown\"", "\"Unknown\"")]
    [InlineData("0", "0")]
    public void ClipboardToAssets_CoalescesMissingGameAndPlatformToSessionDefaults(string rawGame, string rawPlatform)
    {
        string json = $$"""
        [
            {
                "AHDR": {
                    "assetID": 424242,
                    "assetType": "RAW ",
                    "flags": 0,
                    "assetName": "missing_meta_asset",
                    "assetFileName": "",
                    "checksum": 0,
                    "data": "AQID",
                    "game": {{rawGame}},
                    "platform": {{rawPlatform}}
                }
            }
        ]
        """;

        var clipboard = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);
        Assert.NotNull(clipboard);
        Assert.Single(clipboard);
        Assert.Null(clipboard[0].AHDR.game);
        Assert.Null(clipboard[0].AHDR.platform);

        var pasted = AssetService.ClipboardToAssetHosts(
            Platform.GameCube,
            GameVersion.BFBB,
            updateRefs: false,
            replaceExisting: true,
            exists: _ => false,
            isTemplate: false,
            clipboard: clipboard);

        Assert.Single(pasted);
        Assert.Equal(GameVersion.BFBB, pasted[0].Game);
        Assert.Equal(AssetType.RawImage, pasted[0].AssetType);
    }

    [Theory]
    [InlineData("null", "null")]
    [InlineData("\"Unknown\"", "\"Unknown\"")]
    [InlineData("0", "0")]
    public void ClipboardToAssetHosts_DecodesGameCubeDynaHashUsingSessionPlatformWhenClipboardPlatformIsNull(string rawGame, string rawPlatform)
    {
        var source = new EvilHop.Assets.PointerDynamicAsset
        {
            Id = new EvilHop.Common.AssetId(new AssetID("GC_POINTER")),
            Name = "GC_POINTER",
            Position = new System.Numerics.Vector3(1f, 2f, 3f)
        };
        var sourceHost = AssetHost.FromEvilHop(source, GameVersion.BFBB, Platform.GameCube);
        byte[] gcData = sourceHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data;

        string json = $$"""
        [
            {
                "AHDR": {
                    "assetID": {{sourceHost.AssetID}},
                    "assetType": "DYNA",
                    "flags": 0,
                    "assetName": "GC_POINTER",
                    "assetFileName": "",
                    "checksum": 0,
                    "data": {{JsonConvert.SerializeObject(Convert.ToBase64String(gcData))}},
                    "game": {{rawGame}},
                    "platform": {{rawPlatform}}
                }
            }
        ]
        """;

        var clipboard = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);
        Assert.NotNull(clipboard);
        Assert.Single(clipboard);
        Assert.Null(clipboard[0].AHDR.platform);
        Assert.Null(clipboard[0].AHDR.game);

        var record = clipboard[0].AHDR.ToAssetRecord(Platform.GameCube, GameVersion.BFBB);
        Assert.Equal(Platform.GameCube, record.Platform);
        Assert.Equal(GameVersion.BFBB, record.Game);
        Assert.Equal(AssetKind.FromDynamic(DynamicKind.Pointer), record.AssetKind);

        var pasted = AssetService.ClipboardToAssetHosts(
            Platform.GameCube,
            GameVersion.BFBB,
            updateRefs: false,
            replaceExisting: true,
            exists: _ => false,
            isTemplate: false,
            clipboard: clipboard);

        var pastedHost = Assert.Single(pasted);
        Assert.Equal(AssetKind.FromDynamic(DynamicKind.Pointer), pastedHost.AssetKind);
        Assert.Equal(GameVersion.BFBB, pastedHost.Game);
        var pastedPointer = Assert.IsType<EvilHop.Assets.PointerDynamicAsset>(pastedHost.EvilHopAsset);
        Assert.Equal(1f, pastedPointer.Position.X);
        Assert.Equal(2f, pastedPointer.Position.Y);
        Assert.Equal(3f, pastedPointer.Position.Z);
    }
}
