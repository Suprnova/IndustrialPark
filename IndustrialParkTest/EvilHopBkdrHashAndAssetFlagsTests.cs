using System;
using System.Collections.Generic;
using EvilHop.Assets;
using HipHopFile;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Mappers;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using Xunit;

namespace IndustrialParkTest;

public class EvilHopBkdrHashAndAssetFlagsTests
{
    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("Z")]
    [InlineData("sample_text")]
    [InlineData("UPPER_AND_lower_123")]
    [InlineData("fruit_throw.MINF")]
    [InlineData("fruit_freezy_bind.MINF")]
    [InlineData("trailer_hitch")]
    [InlineData("levels/hb/hb01.hip")]
    [InlineData("texture_01.RW3")]
    [InlineData(" !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_")]
    public void EvilHopBkdrHashMatchesHipHopFileForStandardAsciiAndMixedCase(string input)
    {
        uint expected = Functions.BKDRHash(input);
        uint actual = BKDRHash.Calculate(input);

        Assert.Equal(expected, actual);
        Assert.Equal(expected, AssetRecord.BKDRHash(input));
        Assert.Equal(expected, (uint)new AssetID(input));
        Assert.Equal(expected, (uint)(AssetID)input);
    }

    [Fact]
    public void EvilHopBkdrHashHandles0x60To0x7FRangeAccordingToEvilEngineSpec()
    {
        // 0x61..0x7A ('a'..'z') match HipHopFile uppercase behavior.
        for (char c = 'a'; c <= 'z'; c++)
        {
            string lower = c.ToString();
            string upper = char.ToUpperInvariant(c).ToString();
            Assert.Equal(Functions.BKDRHash(lower), BKDRHash.Calculate(lower));
            Assert.Equal(BKDRHash.Calculate(upper), BKDRHash.Calculate(lower));
        }

        // EvilEngine remaps 0x60 and 0x7B..0x7F into 0x40 and 0x5B..0x5F.
        foreach (int code in new[] { 0x60, 0x7B, 0x7C, 0x7D, 0x7E, 0x7F })
        {
            string original = ((char)code).ToString();
            string remapped = ((char)(code - 0x20)).ToString();
            Assert.Equal(BKDRHash.Calculate(remapped), BKDRHash.Calculate(original));
            Assert.Equal(Functions.BKDRHash(remapped), BKDRHash.Calculate(original));
        }
    }

    [Fact]
    public void EvilHopBkdrHashRemapsAll0xE0To0xFFCodePointsTo0xC0To0xDF()
    {
        for (int code = 0xE0; code <= 0xFF; code++)
        {
            string original = ((char)code).ToString();
            string remapped = ((char)(code - 0x20)).ToString();

            uint expected = BKDRHash.Calculate(remapped);
            uint actual = BKDRHash.Calculate(original);

            Assert.Equal(expected, actual);
            Assert.Equal(expected, AssetRecord.BKDRHash(original));
            Assert.Equal(expected, (uint)new AssetID(original));
            Assert.Equal(expected, (uint)(AssetID)original);
        }
    }

    [Theory]
    [InlineData("caf\u00E9_na\u00EFve_\u00FF", "CAF\u00C9_NA\u00CFVE_\u00DF")]
    [InlineData("\u00E0\u00E1\u00E2\u00E3\u00E4\u00E5\u00F0\u00F8\u00FE\u00FF", "\u00C0\u00C1\u00C2\u00C3\u00C4\u00C5\u00D0\u00D8\u00DE\u00DF")]
    [InlineData("track_\u0080\u009F\u00A9\u00BF_\u00E9", "TRACK_\u0080\u009F\u00A9\u00BF_\u00C9")]
    public void EvilHopBkdrHashHandlesLatin1Names(string latin1Lower, string latin1Remapped)
    {
        uint lowerHash = BKDRHash.Calculate(latin1Lower);
        uint remappedHash = BKDRHash.Calculate(latin1Remapped);

        Assert.Equal(remappedHash, lowerHash);
        Assert.Equal(remappedHash, AssetRecord.BKDRHash(latin1Lower));
        Assert.Equal(remappedHash, (uint)new AssetID(latin1Lower));
        Assert.Equal(remappedHash, (uint)(AssetID)latin1Lower);
    }

    [Fact]
    public void EvilHopBkdrHashNullHandlingAndCallerGuards()
    {
        Assert.Throws<ArgumentNullException>(() => BKDRHash.Calculate(null!));

        Assert.Equal(0u, BKDRHash.Calculate(""));
        Assert.Equal(0u, AssetRecord.BKDRHash(null));
        Assert.Equal(0u, (uint)new AssetID((string)null));
        Assert.Equal(0u, (uint)(AssetID)(string)null);

        var dsco = new AssetDSCO("test_dsco")
        {
            TileName_FirstWhite = null,
            TileName_FirstYellow = null,
            TileName_FirstRed = null
        };
        Assert.True(dsco.HasReference(0u));
        Assert.False(dsco.HasReference(0x12345678u));
    }

    [Fact]
    public void AssetFlagsNumericBitValuesMatchLegacyAHDRFlags()
    {
        Assert.Equal(0u, (uint)AssetFlags.None);
        Assert.Equal(1u, (uint)AssetFlags.SourceFile);
        Assert.Equal(2u, (uint)AssetFlags.SourceVirtual);
        Assert.Equal(4u, (uint)AssetFlags.ReadTransform);
        Assert.Equal(8u, (uint)AssetFlags.WriteTransform);

        Assert.Equal((uint)AHDRFlags.SOURCE_FILE, (uint)AssetFlags.SourceFile);
        Assert.Equal((uint)AHDRFlags.SOURCE_VIRTUAL, (uint)AssetFlags.SourceVirtual);
        Assert.Equal((uint)AHDRFlags.READ_TRANSFORM, (uint)AssetFlags.ReadTransform);
        Assert.Equal((uint)AHDRFlags.WRITE_TRANSFORM, (uint)AssetFlags.WriteTransform);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(4u)]
    [InlineData(8u)]
    [InlineData(5u)]  // SourceFile | ReadTransform
    [InlineData(6u)]  // SourceVirtual | ReadTransform
    [InlineData(9u)]  // SourceFile | WriteTransform
    [InlineData(13u)] // SourceFile | ReadTransform | WriteTransform
    [InlineData(15u)] // All bits
    public void HipHopFileEnumMapperRoundTripsAssetFlagsAndAHDRFlags(uint rawBits)
    {
        var evilFlags = (AssetFlags)rawBits;
        var hipFlags = HipHopFileEnumMapper.ToHipHop(evilFlags);

        Assert.Equal((AHDRFlags)(int)rawBits, hipFlags);
        Assert.Equal(evilFlags, HipHopFileEnumMapper.FromHipHop(hipFlags));
    }

    [Theory]
    [InlineData(AssetType.SimpleObject, AssetFlags.SourceVirtual)]
    [InlineData(AssetType.Text, AssetFlags.SourceVirtual)]
    [InlineData(AssetType.Trigger, AssetFlags.SourceVirtual)]
    [InlineData(AssetType.Cutscene, AssetFlags.SourceFile)]
    [InlineData(AssetType.RawImage, AssetFlags.SourceFile)]
    [InlineData(AssetType.Animation, AssetFlags.SourceFile | AssetFlags.WriteTransform)]
    [InlineData(AssetType.Sound, AssetFlags.SourceFile | AssetFlags.WriteTransform)]
    [InlineData(AssetType.BSP, AssetFlags.SourceFile | AssetFlags.ReadTransform)]
    [InlineData(AssetType.Model, AssetFlags.SourceFile | AssetFlags.ReadTransform)]
    [InlineData(AssetType.JSP, AssetFlags.SourceVirtual | AssetFlags.ReadTransform)]
    [InlineData(AssetType.Texture, AssetFlags.SourceVirtual | AssetFlags.ReadTransform)]
    [InlineData(AssetType.LightKit, AssetFlags.SourceFile | AssetFlags.ReadTransform | AssetFlags.WriteTransform)]
    public void AssetServiceDefaultFlagsMatchExpectedAssetFlags(AssetType assetType, AssetFlags expected)
    {
        Assert.Equal(expected, AssetService.AssetFlagsFromAssetType(assetType));
    }

    [Fact]
    public void AssetServiceDefaultFlagsHandleJspInfoAndUnknownCustomTypes()
    {
        var expectedJspInfoFlags = AssetFlags.SourceVirtual | AssetFlags.ReadTransform;
        Assert.Equal(expectedJspInfoFlags, AssetService.AssetFlagsFromAssetType(AssetKind.JspInfo));
        Assert.Equal(AssetFlags.None, AssetService.AssetFlagsFromAssetType(EvilHopExtensions.AssetTypeFromCode("Q1W2")));

        var jspInfo = new AssetJSP_INFO("test_jspinfo", GameVersion.BFBB, Platform.GameCube);
        Assert.Equal(expectedJspInfoFlags, jspInfo.flags);
    }

    [Fact]
    public void AssetServiceDefaultFlagsMatchEvilHopAssetDefaultsAcrossAll1692Combinations()
    {
        AssetType[] assetTypes = Enum.GetValues<AssetType>();
        GameVersion[] games = Enum.GetValues<GameVersion>();
        Platform[] platforms = Enum.GetValues<Platform>();

        Assert.Equal(94, assetTypes.Length);
        Assert.Equal(6, games.Length);
        Assert.Equal(3, platforms.Length);

        int combinationsChecked = 0;
        var unknownCustom = new AssetKind(EvilHopExtensions.AssetTypeFromCode("Q1W2"));

        foreach (GameVersion game in games)
        {
            foreach (Platform platform in platforms)
            {
                foreach (AssetType assetType in assetTypes)
                {
                    AssetFlags expected = AssetDefaults.FlagsOf(assetType, game, platform);
                    AssetFlags actual = AssetService.AssetFlagsFromAssetType(new AssetKind(assetType), game, platform);

                    Assert.Equal(expected, actual);
                    Assert.NotEqual(AssetFlags.None, actual);
                    combinationsChecked++;
                }

                // Dynamic and JSP_INFO AssetKinds keep their mapped defaults across all games and platforms.
                Assert.Equal(
                    AssetDefaults.FlagsOf(AssetType.Dynamic, game, platform),
                    AssetService.AssetFlagsFromAssetType(new AssetKind(AssetType.Dynamic), game, platform));
                Assert.Equal(
                    AssetFlags.SourceVirtual,
                    AssetService.AssetFlagsFromAssetType(new AssetKind(AssetType.Dynamic), game, platform));
                Assert.Equal(
                    AssetDefaults.FlagsOf(AssetType.JSP, game, platform),
                    AssetService.AssetFlagsFromAssetType(AssetKind.JspInfo, game, platform));
                Assert.Equal(
                    AssetFlags.SourceVirtual | AssetFlags.ReadTransform,
                    AssetService.AssetFlagsFromAssetType(AssetKind.JspInfo, game, platform));

                // Unknown custom four-letter codes return AssetFlags.None.
                Assert.Equal(AssetFlags.None, AssetService.AssetFlagsFromAssetType(unknownCustom, game, platform));
            }
        }

        Assert.Equal(1692, combinationsChecked);

        // Single-argument compatibility shim forwards to (BFBB, GameCube).
        foreach (AssetType assetType in assetTypes)
        {
            Assert.Equal(
                AssetDefaults.FlagsOf(assetType, GameVersion.BFBB, Platform.GameCube),
                AssetService.AssetFlagsFromAssetType(new AssetKind(assetType)));
        }
    }

    [Theory]
    [InlineData(AssetType.BSP)]
    [InlineData(AssetType.Sound)]
    [InlineData(AssetType.StreamingSound)]
    public void AssetHeaderPreserves32BitUpperFlagsIncludingN100FGameCubeBit(AssetType assetType)
    {
        const AssetFlags n100fGameCubeBit = (AssetFlags)0x80000000u;

        AssetFlags n100fFlags = AssetService.AssetFlagsFromAssetType(new AssetKind(assetType), GameVersion.N100F, Platform.GameCube);
        Assert.NotEqual(AssetFlags.None, n100fFlags & n100fGameCubeBit);
        Assert.Equal(0x80000000u, (uint)(n100fFlags & n100fGameCubeBit));

        AssetFlags preserved = IndustrialPark.ArchiveEditors.AssetHeader.ExtractPreservedFlags(n100fFlags);
        Assert.Equal(n100fGameCubeBit, preserved);

        // Recombining unchanged checkbox bits yields the exact original 32-bit flags.
        AssetFlags recombined = IndustrialPark.ArchiveEditors.AssetHeader.CombineFlags(
            sourceFile: (n100fFlags & AssetFlags.SourceFile) != 0,
            sourceVirtual: (n100fFlags & AssetFlags.SourceVirtual) != 0,
            readTransform: (n100fFlags & AssetFlags.ReadTransform) != 0,
            writeTransform: (n100fFlags & AssetFlags.WriteTransform) != 0,
            preservedNonCheckboxFlags: preserved);
        Assert.Equal(n100fFlags, recombined);

        // Toggling checkboxes preserves the 0x80000000 bit while updating only the 4 checkbox bits.
        AssetFlags toggled = IndustrialPark.ArchiveEditors.AssetHeader.CombineFlags(
            sourceFile: false,
            sourceVirtual: true,
            readTransform: false,
            writeTransform: true,
            preservedNonCheckboxFlags: preserved);
        Assert.Equal(
            n100fGameCubeBit | AssetFlags.SourceVirtual | AssetFlags.WriteTransform,
            toggled);

        // Arbitrary extra non-checkbox bits are preserved without leaking checkbox bits from preservedNonCheckboxFlags.
        var extraBits = (AssetFlags)0x80010010u;
        AssetFlags combinedWithExtra = IndustrialPark.ArchiveEditors.AssetHeader.CombineFlags(
            sourceFile: true,
            sourceVirtual: false,
            readTransform: false,
            writeTransform: false,
            preservedNonCheckboxFlags: extraBits | AssetFlags.WriteTransform);
        Assert.Equal(extraBits | AssetFlags.SourceFile, combinedWithExtra);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.TSSM, Platform.GameCube)]
    [InlineData(GameVersion.N100F, Platform.GameCube)]
    public void TableAssetManagerAssignsArchiveAccurateSoundInfoFlags(GameVersion game, Platform platform)
    {
        var archive = new Archive(
            platform,
            game,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "sndi_flags_test",
            false,
            false,
            false,
            HeadlessArchiveHost.Instance);

        AssetHost sndiHost = archive.TableManager.GetSNDIHost(create: true);
        AssetFlags expectedFlags = AssetDefaults.FlagsOf(AssetType.SoundInfo, game, platform);

        Assert.NotNull(sndiHost);
        Assert.Equal(expectedFlags, sndiHost.Flags);
        if (sndiHost.EvilHopAsset != null)
            Assert.Equal(expectedFlags, sndiHost.EvilHopAsset.Physical.Flags);
        if (sndiHost.LegacyAsset != null)
            Assert.Equal(expectedFlags, sndiHost.LegacyAsset.flags);
    }

    [Fact]
    public void AssetFlagsRoundTripThroughAssetBuildAHDRAndAssetService()
    {
        var textAsset = new AssetTEXT("flags_roundtrip_text")
        {
            flags = AssetFlags.SourceFile | AssetFlags.ReadTransform | AssetFlags.WriteTransform
        };

        Section_AHDR ahdr = textAsset.BuildAHDR(Platform.PlayStation2);
        Assert.Equal(
            AHDRFlags.SOURCE_FILE | AHDRFlags.READ_TRANSFORM | AHDRFlags.WRITE_TRANSFORM,
            ahdr.flags);

        var restoredRecord = AssetService.FromAHDR(ahdr);
        Assert.Equal(textAsset.flags, restoredRecord.Flags);

        var rebuiltAhdr = AssetService.ToAHDR(restoredRecord);
        Assert.Equal(ahdr.flags, rebuiltAhdr.flags);

        var builtRecord = AssetService.BuildAssetRecord(textAsset, Platform.PlayStation2);
        Assert.Equal(textAsset.flags, builtRecord.Flags);
    }

    [Fact]
    public void AssetClipboardJsonRoundTripsAssetFlagsAndLegacyFormats()
    {
        var expectedFlags = AssetFlags.SourceFile | AssetFlags.ReadTransform | AssetFlags.WriteTransform;
        var record = new AssetRecord("clipboard_lkit", AssetType.LightKit, expectedFlags, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);
        var clipboard = new List<AssetClipboard> { new(record, null, null, GameVersion.BFBB) };

        string json = JsonConvert.SerializeObject(clipboard);
        var roundTripped = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);

        Assert.NotNull(roundTripped);
        Assert.Single(roundTripped);
        Assert.Equal(expectedFlags, roundTripped[0].AHDR.flags);
        Assert.Equal(expectedFlags, roundTripped[0].AHDR.ToAssetRecord().Flags);

        const string legacyJson = """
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
                    "assetType": "MODL",
                    "flags": "SOURCE_FILE, READ_TRANSFORM",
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
                    "assetType": "LKIT",
                    "flags": "SourceFile, ReadTransform, WriteTransform",
                    "assetName": "evilhop_string_flags",
                    "assetFileName": "",
                    "checksum": 0,
                    "data": "AQID",
                    "game": "TSSM",
                    "platform": "Xbox"
                }
            }
        ]
        """;

        var parsed = JsonConvert.DeserializeObject<List<AssetClipboard>>(legacyJson);
        Assert.NotNull(parsed);
        Assert.Equal(3, parsed.Count);

        Assert.Equal(AssetFlags.SourceVirtual | AssetFlags.ReadTransform, parsed[0].AHDR.flags);
        Assert.Equal(AssetFlags.SourceFile | AssetFlags.ReadTransform, parsed[1].AHDR.flags);
        Assert.Equal(AssetFlags.SourceFile | AssetFlags.ReadTransform | AssetFlags.WriteTransform, parsed[2].AHDR.flags);

        Assert.Equal(AssetFlags.SourceVirtual | AssetFlags.ReadTransform, parsed[0].AHDR.ToAssetRecord().Flags);
        Assert.Equal(AssetFlags.SourceFile | AssetFlags.ReadTransform, parsed[1].AHDR.ToAssetRecord().Flags);
        Assert.Equal(AssetFlags.SourceFile | AssetFlags.ReadTransform | AssetFlags.WriteTransform, parsed[2].AHDR.ToAssetRecord().Flags);
    }
}
