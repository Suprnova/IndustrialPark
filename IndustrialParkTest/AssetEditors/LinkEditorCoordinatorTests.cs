using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.AssetEditors;

public class LinkEditorCoordinatorTests
{
    [Fact]
    public void GetLayoutConfig_ReturnsDistinctLayoutsPerLinkType()
    {
        var timed = LinkEditorCoordinator.GetLayoutConfig(LinkType.Timed);
        Assert.Equal("Time", timed.SourceEventLabel);
        Assert.True(timed.ShowTimeNumeric);
        Assert.False(timed.ShowEnabledCheckBox);
        Assert.False(timed.ShowReceiveEventCombo);

        var timedRotu = LinkEditorCoordinator.GetLayoutConfig(LinkType.TimedRotu);
        Assert.Equal("Time", timedRotu.SourceEventLabel);
        Assert.True(timedRotu.ShowEnabledCheckBox);

        var progress = LinkEditorCoordinator.GetLayoutConfig(LinkType.Progress);
        Assert.Equal("Percent", progress.SourceEventLabel);
        Assert.Equal("Flags", progress.SourceCheckOrFlagsLabel);
        Assert.True(progress.ShowSourceCheckOrFlags);

        var normal = LinkEditorCoordinator.GetLayoutConfig(LinkType.Normal);
        Assert.True(normal.ShowReceiveEventCombo);
        Assert.False(normal.ShowTimeNumeric);
    }

    [Theory]
    [InlineData(LinkType.Normal)]
    [InlineData(LinkType.Timed)]
    [InlineData(LinkType.Progress)]
    [InlineData(LinkType.TimedRotu)]
    public void CreateDefaultLink_SetsLinkTypeAndFormatsToStringPerLinkType(LinkType linkType)
    {
        Link link = LinkEditorCoordinator.CreateDefaultLink(GameVersion.BFBB, linkType);

        Assert.Equal(GameVersion.BFBB, link.game);
        Assert.Equal(linkType, link.LinkType);
        Assert.True(link.Enabled);

        string display = link.ToString();
        if (linkType == LinkType.Normal)
        {
            Assert.StartsWith("Unknown => Unknown => ", display);
        }
        else
        {
            Assert.StartsWith("0 => Unknown => ", display);
        }

        if (linkType == LinkType.TimedRotu)
        {
            link.Enabled = false;
            Assert.StartsWith("[DISABLED] 0 => Unknown => ", link.ToString());
        }
    }

    [Fact]
    public void FinalizeLinks_SortsTimedLinksByTimeAndNormalizesLinkTypeForAllTypes()
    {
        var first = new Link(GameVersion.BFBB) { Time = 3.5f, LinkType = LinkType.Normal };
        var second = new Link(GameVersion.BFBB) { Time = 1.0f, LinkType = LinkType.Progress };
        var third = new Link(GameVersion.BFBB) { Time = 2.0f, LinkType = LinkType.TimedRotu };

        var timed = LinkEditorCoordinator.FinalizeLinks([first, second, third], LinkType.Timed);
        Assert.Equal([1.0f, 2.0f, 3.5f], [timed[0].Time, timed[1].Time, timed[2].Time]);
        Assert.All(timed, link => Assert.Equal(LinkType.Timed, link.LinkType));

        var timedRotu = LinkEditorCoordinator.FinalizeLinks([first, second, third], LinkType.TimedRotu);
        Assert.Equal([1.0f, 2.0f, 3.5f], [timedRotu[0].Time, timedRotu[1].Time, timedRotu[2].Time]);
        Assert.All(timedRotu, link => Assert.Equal(LinkType.TimedRotu, link.LinkType));

        var progress = LinkEditorCoordinator.FinalizeLinks([first, second, third], LinkType.Progress);
        Assert.Equal([3.5f, 1.0f, 2.0f], [progress[0].Time, progress[1].Time, progress[2].Time]);
        Assert.All(progress, link => Assert.Equal(LinkType.Progress, link.LinkType));

        var normal = LinkEditorCoordinator.FinalizeLinks([first, second, third], LinkType.Normal);
        Assert.Equal([3.5f, 1.0f, 2.0f], [normal[0].Time, normal[1].Time, normal[2].Time]);
        Assert.All(normal, link => Assert.Equal(LinkType.Normal, link.LinkType));
    }

    [Fact]
    public void SerializeAndDeserializeLinks_NormalizesFieldsByTargetLinkType()
    {
        var source = new Link(GameVersion.BFBB)
        {
            EventReceiveID = 42,
            Time = 5.0f,
            Flags = 7,
            Enabled = false
        };

        string json = LinkEditorCoordinator.SerializeLinks([source]);

        var pastedNormal = LinkEditorCoordinator.DeserializeAndNormalizeLinks(json, GameVersion.BFBB, LinkType.Normal);
        Assert.Single(pastedNormal);
        Assert.Equal(GameVersion.BFBB, pastedNormal[0].game);
        Assert.Equal(LinkType.Normal, pastedNormal[0].LinkType);
        Assert.Equal(0f, pastedNormal[0].Time);
        Assert.Equal(0, pastedNormal[0].Flags);
        Assert.Equal(42, pastedNormal[0].EventReceiveID);

        var pastedRotu = LinkEditorCoordinator.DeserializeAndNormalizeLinks(json, GameVersion.ROTU, LinkType.TimedRotu);
        Assert.Single(pastedRotu);
        Assert.Equal(GameVersion.ROTU, pastedRotu[0].game);
        Assert.Equal(LinkType.TimedRotu, pastedRotu[0].LinkType);
        Assert.Equal(0, pastedRotu[0].EventReceiveID);
        Assert.True(pastedRotu[0].Enabled);

        Assert.Throws<InvalidOperationException>((Action)(() =>
            LinkEditorCoordinator.DeserializeAndNormalizeLinks("null", GameVersion.BFBB, LinkType.Normal)));
    }

    [Fact]
    public void ShouldUseHexParameters_AndFormatParameters_RespectMode()
    {
        var link = new Link(GameVersion.BFBB)
        {
            Parameter1 = 0x10,
            Parameter2 = 0x20,
            Parameter3 = 0x30,
            Parameter4 = 0x40
        };

        Assert.False(LinkEditorCoordinator.ShouldUseHexParameters(link, id => $"0x{(uint)id:X8}"));
        Assert.True(LinkEditorCoordinator.ShouldUseHexParameters(link, id => (uint)id == 0x20 ? "TARGET_ASSET" : $"0x{(uint)id:X8}"));

        var hexFormatted = LinkEditorCoordinator.FormatParameters(link, hexMode: true, id => $"ID_{(uint)id:X}");
        Assert.Equal(("ID_10", "ID_20", "ID_30", "ID_40"), hexFormatted);

        link.FloatParameter1 = 1.5f;
        link.FloatParameter2 = 2.25f;
        link.FloatParameter3 = 0f;
        link.FloatParameter4 = -3f;
        var floatFormatted = LinkEditorCoordinator.FormatParameters(link, hexMode: false, id => id.ToString());
        Assert.Equal(("1.5000", "2.2500", "0.0000", "-3.0000"), floatFormatted);
    }

    [Theory]
    [InlineData("TRIG_01", true, "TRIG_02")]
    [InlineData("TRIG_009", true, "TRIG_010")]
    [InlineData("TRIG_99", true, "TRIG_100")]
    [InlineData("TRIG_NO_DIGITS", false, null)]
    [InlineData("", false, null)]
    [InlineData(null, false, null)]
    public void TryIncrementSequenceName_IncrementsZeroPaddedTrailingDigits(string input, bool expectedSuccess, string expectedOutput)
    {
        bool success = LinkEditorCoordinator.TryIncrementSequenceName(input, out string incremented);
        Assert.Equal(expectedSuccess, success);
        Assert.Equal(expectedOutput, incremented);
    }

    [Fact]
    public void DeserializeAndNormalizeLinks_RebindsTargetGameAndLinkType_WithoutMutatingOutOfRangeEvents()
    {
        var source = new Link(GameVersion.Incredibles)
        {
            LinkType = LinkType.Normal,
            EventReceiveID = 803,
            EventSendID = 804,
            TargetAsset = 0x12345678,
            Parameter1 = 10,
            ParameterKind1 = LinkParameterKind.Int,
            ParameterKind2 = LinkParameterKind.Float,
            ParameterKind3 = LinkParameterKind.AssetId,
            ParameterKind4 = LinkParameterKind.Raw,
            Time = 2.5f,
            Flags = 3
        };

        string clipboard = LinkEditorCoordinator.SerializeLinks([source]);

        // Paste into TSSM Normal editor: rebinds game to TSSM, keeps out-of-range event IDs intact for user inspection
        var pastedTssmNormal = LinkEditorCoordinator.DeserializeAndNormalizeLinks(clipboard, GameVersion.TSSM, LinkType.Normal);
        Assert.Single(pastedTssmNormal);
        Link normalLink = pastedTssmNormal[0];
        Assert.Equal(GameVersion.TSSM, normalLink.game);
        Assert.Equal(LinkType.Normal, normalLink.LinkType);
        Assert.Equal((ushort)803, normalLink.EventReceiveID);
        Assert.Equal((ushort)804, normalLink.EventSendID);
        Assert.Equal(LinkParameterKind.Int, normalLink.ParameterKind1);
        Assert.Equal(LinkParameterKind.Float, normalLink.ParameterKind2);
        Assert.Equal(LinkParameterKind.AssetId, normalLink.ParameterKind3);
        Assert.Equal(LinkParameterKind.Raw, normalLink.ParameterKind4);
        Assert.StartsWith("803 => 804 => ", normalLink.ToString());

        // Verification now evaluates against the target game (TSSM), catching 803 and 804
        var verifier = new DefaultAssetVerificationService(HeadlessArchiveContext.Instance, game: GameVersion.TSSM);
        var normalErrors = new List<string>();
        normalLink.Verify(verifier, normalErrors);
        Assert.Contains(normalErrors, e => e.Contains("receives event of unknown type: 803"));
        Assert.Contains(normalErrors, e => e.Contains("sends event of unknown type: 804"));

        // Paste into BFBB Progress editor: rebinds game to BFBB and LinkType to Progress, clears EventReceiveID and Flags, preserves EventSendID
        var pastedBfbbProgress = LinkEditorCoordinator.DeserializeAndNormalizeLinks(clipboard, GameVersion.BFBB, LinkType.Progress);
        Assert.Single(pastedBfbbProgress);
        Link progressLink = pastedBfbbProgress[0];
        Assert.Equal(GameVersion.BFBB, progressLink.game);
        Assert.Equal(LinkType.Progress, progressLink.LinkType);
        Assert.Equal((ushort)0, progressLink.EventReceiveID);
        Assert.Equal((ushort)804, progressLink.EventSendID);
        Assert.Equal(0, progressLink.Flags);
        Assert.Equal(2.5f, progressLink.Time);
    }

    [Fact]
    public void NumericParsingAndFormatting_UsesInvariantCultureUnderCommaDecimalLocale()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            Assert.Equal(1.5f, LinkEditorCoordinator.ParseLinkFloatParameter("1.5"));
            Assert.Equal(-2.25f, LinkEditorCoordinator.ParseLinkFloatParameter("  -2.25  "));
            Assert.Equal(1.5f, LinkEditor.ParseLinkFloatParameter("1.5"));
            Assert.Throws<FormatException>(() => LinkEditorCoordinator.ParseLinkFloatParameter("1,5"));
            Assert.Throws<FormatException>(() => LinkEditor.ParseLinkFloatParameter("1,5"));
            Assert.Throws<FormatException>(() => LinkEditorCoordinator.ParseLinkFloatParameter("not-a-float"));

            Assert.Equal(42, LinkEditorCoordinator.ParseLinkFlags(" 42 "));
            Assert.Equal(-7, LinkEditorCoordinator.ParseLinkFlags("-7"));
            Assert.Equal(42, LinkEditor.ParseLinkFlags("42"));
            Assert.Throws<FormatException>(() => LinkEditorCoordinator.ParseLinkFlags("1,5"));
            Assert.Throws<FormatException>(() => LinkEditorCoordinator.ParseLinkFlags("abc"));

            var link = new Link(GameVersion.BFBB)
            {
                FloatParameter1 = 1.5f,
                FloatParameter2 = -2.25f,
                FloatParameter3 = 0f,
                FloatParameter4 = 42.75f
            };
            var formatted = LinkEditorCoordinator.FormatParameters(link, hexMode: false, id => id.ToString());
            Assert.Equal(("1.5000", "-2.2500", "0.0000", "42.7500"), formatted);

            Assert.True(LinkEditorCoordinator.TryIncrementSequenceName("TRIG_009", out string incremented));
            Assert.Equal("TRIG_010", incremented);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }
}
