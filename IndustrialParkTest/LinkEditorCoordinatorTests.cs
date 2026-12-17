using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest;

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

    [Fact]
    public void FinalizeLinks_SortsTimedLinksByTimeAndPreservesNormalOrder()
    {
        var first = new Link(GameVersion.BFBB) { Time = 3.5f };
        var second = new Link(GameVersion.BFBB) { Time = 1.0f };
        var third = new Link(GameVersion.BFBB) { Time = 2.0f };

        var timed = LinkEditorCoordinator.FinalizeLinks([first, second, third], LinkType.Timed);
        Assert.Equal([1.0f, 2.0f, 3.5f], [timed[0].Time, timed[1].Time, timed[2].Time]);

        var normal = LinkEditorCoordinator.FinalizeLinks([first, second, third], LinkType.Normal);
        Assert.Equal([3.5f, 1.0f, 2.0f], [normal[0].Time, normal[1].Time, normal[2].Time]);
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

        var pastedNormal = LinkEditorCoordinator.DeserializeAndNormalizeLinks(json, LinkType.Normal);
        Assert.Single(pastedNormal);
        Assert.Equal(0f, pastedNormal[0].Time);
        Assert.Equal(0, pastedNormal[0].Flags);
        Assert.Equal(42, pastedNormal[0].EventReceiveID);

        var pastedRotu = LinkEditorCoordinator.DeserializeAndNormalizeLinks(json, LinkType.TimedRotu);
        Assert.Single(pastedRotu);
        Assert.Equal(0, pastedRotu[0].EventReceiveID);
        Assert.True(pastedRotu[0].Enabled);

        Assert.Throws<InvalidOperationException>((Action)(() =>
            LinkEditorCoordinator.DeserializeAndNormalizeLinks("null", LinkType.Normal)));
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
}
