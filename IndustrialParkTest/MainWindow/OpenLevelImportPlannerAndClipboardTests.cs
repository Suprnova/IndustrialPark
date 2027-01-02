using IndustrialPark;
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Xunit;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class OpenLevelImportPlannerAndClipboardTests
{
    [Fact]
    public void MergeLocalizationPaths_DeduplicatesCaseInsensitivelyAndSkipsBlankEntries()
    {
        var added = OpenLevelImportPlanner.MergeLocalizationPaths(
            existingPaths: new[] { @"C:\game\hb01_us.hip", "   " },
            candidatePaths: new[] { @"c:\game\HB01_US.HIP", @"  C:\game\hb01_fr.hip  ", @"C:\game\HB01_FR.HIP", null, "" });

        Assert.Single(added);
        Assert.Equal(@"C:\game\hb01_fr.hip", added[0].FilePath);
    }

    [Fact]
    public void HasDuplicateImportTargets_DetectsCaseInsensitiveDuplicatesAcrossCheckedSelectionsOnly()
    {
        var uncheckedDuplicate = new OpenLevelImportSelection(
            HipChecked: true,
            HipPath: @"C:\game\hb01.hip",
            HopChecked: false,
            HopPath: @"c:\game\HB01.HIP",
            BootChecked: false,
            BootPath: null,
            CheckedLocalizationPaths: Array.Empty<string>());

        Assert.False(OpenLevelImportPlanner.HasDuplicateImportTargets(uncheckedDuplicate));

        var checkedDuplicate = new OpenLevelImportSelection(
            HipChecked: true,
            HipPath: @"C:\game\hb01.hip",
            HopChecked: true,
            HopPath: @"C:\game\hb01.hop",
            BootChecked: false,
            BootPath: null,
            CheckedLocalizationPaths: new[] { @"c:\game\HB01.HIP" });

        Assert.True(OpenLevelImportPlanner.HasDuplicateImportTargets(checkedDuplicate));
        Assert.False(OpenLevelImportPlanner.HasDuplicateImportTargets((string[])null));
    }

    [Fact]
    public void BuildImportEntries_PreservesOrderTrimsPathsAndMarksOnlyHipForCloseAllUpdate()
    {
        var selection = new OpenLevelImportSelection(
            HipChecked: true,
            HipPath: @"  C:\game\hb01.hip  ",
            HopChecked: true,
            HopPath: @"C:\game\hb01.hop",
            BootChecked: true,
            BootPath: @"C:\game\BOOT.HIP",
            CheckedLocalizationPaths: new[] { " ", @" C:\game\hb01_us.hip " });

        var entries = OpenLevelImportPlanner.BuildImportEntries(selection);

        Assert.Equal(4, entries.Count);
        Assert.Equal(new OpenLevelImportEntry(@"C:\game\hb01.hip", "HIP", UpdateCloseAll: true), entries[0]);
        Assert.Equal(new OpenLevelImportEntry(@"C:\game\hb01.hop", "HOP", UpdateCloseAll: false), entries[1]);
        Assert.Equal(new OpenLevelImportEntry(@"C:\game\BOOT.HIP", "BOOT.HIP", UpdateCloseAll: false), entries[2]);
        Assert.Equal(new OpenLevelImportEntry(@"C:\game\hb01_us.hip", "Localization file", UpdateCloseAll: false), entries[3]);
    }

    [Theory]
    [InlineData(true, "a.hip", false, "", false, "", 0, nameof(OpenLevelCheckTransition.None), true)]
    [InlineData(false, "a.hip", true, "a.hop", false, "", 0, nameof(OpenLevelCheckTransition.None), true)]
    [InlineData(false, "", false, "", true, "BOOT.HIP", 0, nameof(OpenLevelCheckTransition.None), true)]
    [InlineData(false, "", false, "", false, "", 0, nameof(OpenLevelCheckTransition.Checking), true)]
    [InlineData(false, "", false, "", false, "", 1, nameof(OpenLevelCheckTransition.Unchecking), false)]
    [InlineData(false, "", false, "", false, "", 0, nameof(OpenLevelCheckTransition.Unchecking), false)]
    [InlineData(false, "", false, "", false, "", 2, nameof(OpenLevelCheckTransition.Unchecking), true)]
    public void CanImport_EvaluatesCheckboxesAndLocalizationTransitions(
        bool hipChecked,
        string hipPath,
        bool hopChecked,
        string hopPath,
        bool bootChecked,
        string bootPath,
        int checkedLocCount,
        string transitionName,
        bool expected)
    {
        var transition = Enum.Parse<OpenLevelCheckTransition>(transitionName);
        Assert.Equal(
            expected,
            OpenLevelImportPlanner.CanImport(
                hipChecked,
                hipPath,
                hopChecked,
                hopPath,
                bootChecked,
                bootPath,
                checkedLocCount,
                transition));
    }

    [Fact]
    public void ClipboardHelper_TryCopyAndTryRead_SanitizeAndContainExternalAndThreadStateExceptions()
    {
        Assert.False(OpenLevelClipboardHelper.TrySanitizeClipboardPath("   ", out string emptyPath));
        Assert.Equal(string.Empty, emptyPath);

        string written = null;
        Assert.True(OpenLevelClipboardHelper.TryCopySelectedPath(
            new[] { "  C:\\levels\\hb01.hip  " },
            text => written = text,
            out string copyErr));
        Assert.Equal(@"C:\levels\hb01.hip", written);
        Assert.Null(copyErr);

        Assert.False(OpenLevelClipboardHelper.TryCopySelectedPath(
            new[] { @"C:\levels\hb01.hip" },
            _ => throw new ExternalException("clipboard locked"),
            out copyErr));
        Assert.Equal("clipboard locked", copyErr);

        Assert.False(OpenLevelClipboardHelper.TryCopySelectedPath(
            new[] { @"C:\levels\hb01.hip" },
            _ => throw new ThreadStateException("non-sta"),
            out copyErr));
        Assert.Equal("non-sta", copyErr);

        Assert.True(OpenLevelClipboardHelper.TryReadClipboardPath(
            () => "  C:\\levels\\hb01_fr.hip\r\n",
            out string readPath,
            out string readErr));
        Assert.Equal(@"C:\levels\hb01_fr.hip", readPath);
        Assert.Null(readErr);

        Assert.False(OpenLevelClipboardHelper.TryReadClipboardPath(
            () => throw new ExternalException("ole fail"),
            out readPath,
            out readErr));
        Assert.Equal(string.Empty, readPath);
        Assert.Equal("ole fail", readErr);

        Assert.False(OpenLevelClipboardHelper.TryReadClipboardPath(
            () => throw new ThreadStateException("sta fail"),
            out readPath,
            out readErr));
        Assert.Equal(string.Empty, readPath);
        Assert.Equal("sta fail", readErr);
    }
}
