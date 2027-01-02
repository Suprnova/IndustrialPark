using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.AssetEditors;

public class LinkEditorStateTests
{
    private static Link CreateLink(uint targetAsset = 0x1000u) =>
        new(GameVersion.BFBB)
        {
            TargetAsset = targetAsset,
        };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ApplyParameterText_HexMode_UpdatesRequestedParameterSlot(int parameterIndex)
    {
        var link = CreateLink();
        var state = new LinkEditorState([link]);

        LinkParameterEditResult result = state.ApplyParameterText(
            parameterIndex,
            "DEADBEEF",
            isHexMode: true,
            selectedIndices: [0],
            parseAssetId: text => Convert.ToUInt32(text, 16));

        Assert.True(result.Succeeded);
        Assert.True(result.IsHexMode);
        Assert.Equal(new AssetID(0xDEADBEEFu), result.ParsedAssetId);
        Assert.Equal(new AssetID(0xDEADBEEFu), LinkEditorState.GetParameterAssetId(link, parameterIndex));

        for (int i = 0; i < LinkEditorState.ParameterCount; i++)
        {
            if (i != parameterIndex)
                Assert.Equal(new AssetID(0u), LinkEditorState.GetParameterAssetId(link, i));
        }
    }

    [Theory]
    [InlineData(0, 1.5f)]
    [InlineData(1, -2.25f)]
    [InlineData(2, 0.125f)]
    [InlineData(3, 42.75f)]
    public void ApplyParameterText_FloatMode_UpdatesRequestedParameterSlot(int parameterIndex, float expected)
    {
        var link = CreateLink();
        var state = new LinkEditorState([link]);

        LinkParameterEditResult result = state.ApplyParameterText(
            parameterIndex,
            expected.ToString(System.Globalization.CultureInfo.InvariantCulture),
            isHexMode: false,
            selectedIndices: [0],
            parseFloat: text => float.Parse(text, System.Globalization.CultureInfo.InvariantCulture));

        Assert.True(result.Succeeded);
        Assert.False(result.IsHexMode);
        Assert.Equal(expected, result.ParsedFloat);
        Assert.Equal(expected, LinkEditorState.GetParameterFloat(link, parameterIndex));
    }

    [Fact]
    public void ApplyParameterText_OutOfRangeIndex_ThrowsArgumentOutOfRangeException()
    {
        var state = new LinkEditorState([CreateLink()]);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            state.ApplyParameterText(-1, "0", isHexMode: true, selectedIndices: [0]));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            state.ApplyParameterText(4, "0", isHexMode: false, selectedIndices: [0]));
    }

    [Fact]
    public void ApplyParameterText_InvalidInput_ReturnsFailureWithoutMutatingLinks()
    {
        var link = CreateLink();
        link.Parameter2 = 0x12345678u;
        var state = new LinkEditorState([link]);

        LinkParameterEditResult hexFail = state.ApplyParameterText(
            1,
            "not-hex",
            isHexMode: true,
            selectedIndices: [0],
            parseAssetId: _ => throw new FormatException("bad hex"));

        Assert.False(hexFail.Succeeded);
        Assert.Equal(new AssetID(0x12345678u), link.Parameter2);

        LinkParameterEditResult floatFail = state.ApplyParameterText(
            1,
            "not-a-float",
            isHexMode: false,
            selectedIndices: [0],
            parseFloat: _ => throw new FormatException("bad float"));

        Assert.False(floatFail.Succeeded);
        Assert.Equal(new AssetID(0x12345678u), link.Parameter2);
    }

    [Fact]
    public void ApplyParameterText_MultiSelection_UpdatesAllSelectedLinksOnly()
    {
        var link0 = CreateLink(0x1u);
        var link1 = CreateLink(0x2u);
        var link2 = CreateLink(0x3u);
        var state = new LinkEditorState([link0, link1, link2]);

        LinkParameterEditResult result = state.ApplyParameterText(
            2,
            "CAFEBABE",
            isHexMode: true,
            selectedIndices: [2, 0],
            parseAssetId: text => Convert.ToUInt32(text, 16));

        Assert.True(result.Succeeded);
        Assert.Equal(new AssetID(0xCAFEBABEu), link0.Parameter3);
        Assert.Equal(new AssetID(0u), link1.Parameter3);
        Assert.Equal(new AssetID(0xCAFEBABEu), link2.Parameter3);
    }

    [Fact]
    public void ApplySourceCheckOrFlagsText_HandlesNormalProgressAndInvalidInput()
    {
        var link0 = CreateLink(0x1u);
        var link1 = CreateLink(0x2u);
        var state = new LinkEditorState([link0, link1]);

        LinkSourceCheckOrFlagsEditResult normalResult = state.ApplySourceCheckOrFlagsText(
            "00AABBCC",
            LinkType.Normal,
            selectedIndices: [0, 1],
            parseAssetId: text => Convert.ToUInt32(text, 16));

        Assert.True(normalResult.Succeeded);
        Assert.True(normalResult.UpdatedSourceCheckReference);
        Assert.Equal(new AssetID(0x00AABBCCu), link0.SourceCheckAsset);
        Assert.Equal(new AssetID(0x00AABBCCu), link1.SourceCheckAsset);

        LinkSourceCheckOrFlagsEditResult progressResult = state.ApplySourceCheckOrFlagsText(
            "7",
            LinkType.Progress,
            selectedIndices: [1],
            parseFlags: int.Parse);

        Assert.True(progressResult.Succeeded);
        Assert.False(progressResult.UpdatedSourceCheckReference);
        Assert.Equal(0, link0.Flags);
        Assert.Equal(7, link1.Flags);

        LinkSourceCheckOrFlagsEditResult invalidResult = state.ApplySourceCheckOrFlagsText(
            "bad",
            LinkType.Progress,
            selectedIndices: [1],
            parseFlags: _ => throw new FormatException("bad flags"));

        Assert.False(invalidResult.Succeeded);
        Assert.Equal(7, link1.Flags);
    }

    [Fact]
    public void MoveUpAndMoveDown_ReordersLinksAndClampsAtBoundaries()
    {
        var linkA = CreateLink(0xAu);
        var linkB = CreateLink(0xBu);
        var linkC = CreateLink(0xCu);
        var state = new LinkEditorState([linkA, linkB, linkC]);

        // Move middle item up
        LinkReorderResult upResult = state.MoveUp([1]);
        Assert.True(upResult.Changed);
        Assert.Equal(0, upResult.NewSelectedIndex);
        Assert.Equal([linkB, linkA, linkC], state.Links);

        // At top boundary: no-op, keeps index 0
        LinkReorderResult topResult = state.MoveUp([0]);
        Assert.False(topResult.Changed);
        Assert.Equal(0, topResult.NewSelectedIndex);
        Assert.Equal([linkB, linkA, linkC], state.Links);

        // Move index 1 down to 2
        LinkReorderResult downResult = state.MoveDown([1]);
        Assert.True(downResult.Changed);
        Assert.Equal(2, downResult.NewSelectedIndex);
        Assert.Equal([linkB, linkC, linkA], state.Links);

        // At bottom boundary: no-op, keeps index 2
        LinkReorderResult bottomResult = state.MoveDown([2]);
        Assert.False(bottomResult.Changed);
        Assert.Equal(2, bottomResult.NewSelectedIndex);

        // Multi-selection is a no-op
        LinkReorderResult multiResult = state.MoveUp([0, 1]);
        Assert.False(multiResult.Changed);
        Assert.Equal(-1, multiResult.NewSelectedIndex);
    }

    [Fact]
    public void GetSortedSelectionIndices_FiltersOutOfBoundsAndSortsAscending()
    {
        var state = new LinkEditorState([CreateLink(1u), CreateLink(2u), CreateLink(3u)]);

        IReadOnlyList<int> indices = state.GetSortedSelectionIndices([2, -1, 5, 0, 1]);

        Assert.Equal([0, 1, 2], indices);
    }

    [Fact]
    public void UiMutationScope_RestoresFlagOnNormalExitExceptionAndNesting()
    {
        bool flag = false;

        using (UiMutationScope.Enter(ref flag))
        {
            Assert.True(flag);

            using (UiMutationScope.Enter(ref flag))
            {
                Assert.True(flag);
            }

            // Inner scope must restore previous value (true), not prematurely clear to false.
            Assert.True(flag);
        }

        Assert.False(flag);

        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using (UiMutationScope.Enter(ref flag))
            {
                Assert.True(flag);
                throw new InvalidOperationException("boom");
            }
        }));

        Assert.False(flag);
    }

    [Fact]
    public void ApplyEnabledState_UpdatesOnlySelectedLinksAndRespectsReentrancyGuard()
    {
        var link0 = CreateLink(0x1u);
        link0.Enabled = false;
        var link1 = CreateLink(0x2u);
        link1.Enabled = false;
        var state = new LinkEditorState([link0, link1]);

        bool programIsChangingStuff = false;
        using (UiMutationScope.Enter(ref programIsChangingStuff))
        {
            // Simulates enabledcheckBox_CheckedChanged firing while listBoxEvents_SelectedIndexChanged is populating UI.
            if (!programIsChangingStuff)
                state.ApplyEnabledState(true, [0, 1]);

            Assert.True(programIsChangingStuff);
            Assert.False(link0.Enabled);
            Assert.False(link1.Enabled);
        }

        Assert.False(programIsChangingStuff);

        bool changed = state.ApplyEnabledState(true, [1]);
        Assert.True(changed);
        Assert.False(link0.Enabled);
        Assert.True(link1.Enabled);

        Assert.False(state.ApplyEnabledState(false, [-1, 5]));
        Assert.True(link1.Enabled);
    }

    [Theory]
    [InlineData(0, 10, 0)]
    [InlineData(9, 10, 9)]
    [InlineData(10, 10, -1)]
    [InlineData(65535, 10, -1)]
    [InlineData(-1, 10, -1)]
    [InlineData(0, 0, -1)]
    public void ClampEventIndex_ValidatesBoundsAgainstComboBoxItemCount(int eventId, int itemCount, int expected)
    {
        Assert.Equal(expected, LinkEditorState.ClampEventIndex(eventId, itemCount));
    }

    [Fact]
    public void ClampTimeValue_HandlesNaNInfinityOverflowAndRangeBounds()
    {
        Assert.Equal(0m, LinkEditorState.ClampTimeValue(float.NaN, decimal.MinValue, decimal.MaxValue));
        Assert.Equal(0m, LinkEditorState.ClampTimeValue(float.PositiveInfinity, decimal.MinValue, decimal.MaxValue));
        Assert.Equal(0m, LinkEditorState.ClampTimeValue(float.NegativeInfinity, decimal.MinValue, decimal.MaxValue));

        // Non-finite value clamps 0m into [min, max] when 0 is outside the control range.
        Assert.Equal(5m, LinkEditorState.ClampTimeValue(float.NaN, 5m, 10m));

        // Extreme finite floats overflow decimal and must clamp to control bounds without throwing.
        Assert.Equal(decimal.MaxValue, LinkEditorState.ClampTimeValue(float.MaxValue, decimal.MinValue, decimal.MaxValue));
        Assert.Equal(decimal.MinValue, LinkEditorState.ClampTimeValue(float.MinValue, decimal.MinValue, decimal.MaxValue));

        // Finite values outside custom bounds clamp cleanly.
        Assert.Equal(100m, LinkEditorState.ClampTimeValue(250.5f, -50m, 100m));
        Assert.Equal(-50m, LinkEditorState.ClampTimeValue(-999f, -50m, 100m));
        Assert.Equal(12.5m, LinkEditorState.ClampTimeValue(12.5f, -50m, 100m));
    }

    [Fact]
    public void DefaultParsersAndFormatter_UseInvariantCultureUnderCommaDecimalLocale()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            var link = CreateLink();
            var state = new LinkEditorState([link]);

            LinkParameterEditResult dotDecimal = state.ApplyParameterText(
                0,
                "1.5",
                isHexMode: false,
                selectedIndices: [0]);
            Assert.True(dotDecimal.Succeeded);
            Assert.Equal(1.5f, dotDecimal.ParsedFloat);
            Assert.Equal(1.5f, link.FloatParameter1);
            Assert.Equal(LinkParameterKind.Float, link.ParameterKind1);

            LinkParameterEditResult negativeWithWhitespace = state.ApplyParameterText(
                1,
                "  -2.25  ",
                isHexMode: false,
                selectedIndices: [0]);
            Assert.True(negativeWithWhitespace.Succeeded);
            Assert.Equal(-2.25f, negativeWithWhitespace.ParsedFloat);
            Assert.Equal(-2.25f, link.FloatParameter2);

            Assert.Equal("1.5000", LinkEditorState.FormatParameterText(link, 0, isHexMode: false));
            Assert.Equal("-2.2500", LinkEditorState.FormatParameterText(link, 1, isHexMode: false));

            LinkParameterEditResult commaDecimal = state.ApplyParameterText(
                0,
                "1,5",
                isHexMode: false,
                selectedIndices: [0]);
            Assert.False(commaDecimal.Succeeded);
            Assert.Equal(1.5f, link.FloatParameter1);

            LinkParameterEditResult invalidFloat = state.ApplyParameterText(
                1,
                "not-a-float",
                isHexMode: false,
                selectedIndices: [0]);
            Assert.False(invalidFloat.Succeeded);
            Assert.Equal(-2.25f, link.FloatParameter2);

            LinkSourceCheckOrFlagsEditResult validFlags = state.ApplySourceCheckOrFlagsText(
                " 42 ",
                LinkType.Progress,
                selectedIndices: [0]);
            Assert.True(validFlags.Succeeded);
            Assert.Equal(42, validFlags.ParsedFlags);
            Assert.Equal(42, link.Flags);

            LinkSourceCheckOrFlagsEditResult invalidFlags = state.ApplySourceCheckOrFlagsText(
                "1,5",
                LinkType.Progress,
                selectedIndices: [0]);
            Assert.False(invalidFlags.Succeeded);
            Assert.Equal(42, link.Flags);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void FieldValidationTracking_TracksErrorsClearsAndGatesConfirmation()
    {
        var link0 = CreateLink(0x1u);
        var link1 = CreateLink(0x2u);
        var state = new LinkEditorState([link0, link1]);

        Assert.False(state.HasInvalidFields);
        Assert.True(state.CanConfirm);
        Assert.False(state.TryGetFirstInvalidField(out _));

        // Invalid multi-selection parameter edit blocks confirmation and preserves prior values
        LinkParameterEditResult badParam = state.ApplyParameterText(
            2,
            "not-a-float",
            isHexMode: false,
            selectedIndices: [0, 1],
            parseFloat: _ => throw new FormatException("bad float"));
        Assert.False(badParam.Succeeded);
        Assert.True(state.HasInvalidFields);
        Assert.False(state.CanConfirm);
        Assert.True(state.IsFieldInvalid(LinkEditorField.Parameter3));
        Assert.True(state.TryGetFirstInvalidField(out LinkEditorField firstInvalid));
        Assert.Equal(LinkEditorField.Parameter3, firstInvalid);

        // Adding an earlier field error makes TryGetFirstInvalidField return the topmost invalid field
        state.MarkFieldInvalid(LinkEditorField.TargetAsset);
        Assert.True(state.IsFieldInvalid(LinkEditorField.TargetAsset));
        Assert.True(state.TryGetFirstInvalidField(out firstInvalid));
        Assert.Equal(LinkEditorField.TargetAsset, firstInvalid);

        // ClearParameterErrors clears only parameter errors and keeps non-parameter errors intact
        state.ClearParameterErrors();
        Assert.False(state.IsFieldInvalid(LinkEditorField.Parameter3));
        Assert.True(state.IsFieldInvalid(LinkEditorField.TargetAsset));
        Assert.False(state.CanConfirm);

        // Marking TargetAsset valid restores confirmation
        state.MarkFieldValid(LinkEditorField.TargetAsset);
        Assert.False(state.HasInvalidFields);
        Assert.True(state.CanConfirm);

        // Invalid source check / flags edit in multi-selection blocks confirmation until fixed
        LinkSourceCheckOrFlagsEditResult badFlags = state.ApplySourceCheckOrFlagsText(
            "bad-flags",
            LinkType.Progress,
            selectedIndices: [0, 1],
            parseFlags: _ => throw new FormatException("bad flags"));
        Assert.False(badFlags.Succeeded);
        Assert.True(state.IsFieldInvalid(LinkEditorField.SourceCheckOrFlags));
        Assert.False(state.CanConfirm);

        LinkSourceCheckOrFlagsEditResult goodFlags = state.ApplySourceCheckOrFlagsText(
            "9",
            LinkType.Progress,
            selectedIndices: [0, 1],
            parseFlags: int.Parse);
        Assert.True(goodFlags.Succeeded);
        Assert.False(state.IsFieldInvalid(LinkEditorField.SourceCheckOrFlags));
        Assert.True(state.CanConfirm);
        Assert.Equal(9, link0.Flags);
        Assert.Equal(9, link1.Flags);

        // Time and ArgumentAsset errors are cleared together by ClearFieldErrors (selection change / clear)
        state.SetFieldValidity(LinkEditorField.ArgumentAsset, false);
        state.SetFieldValidity(LinkEditorField.Time, false);
        Assert.True(state.TryGetFirstInvalidField(out firstInvalid));
        Assert.Equal(LinkEditorField.Time, firstInvalid);

        state.ClearFieldErrors();
        Assert.False(state.HasInvalidFields);
        Assert.True(state.CanConfirm);
        Assert.False(state.TryGetFirstInvalidField(out _));
    }
}
