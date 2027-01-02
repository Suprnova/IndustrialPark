using IndustrialPark;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.MainWindow.Forms;

namespace IndustrialParkTest.MainWindow;

public class BuildIsoAndOpenLevelHardeningTests
{
    [Fact]
    public void BuildISO_FormatSize_HandlesSizesOverTwoGiBWithoutIntOverflow()
    {
        long checkedBytes = 3L * 1024 * 1024 * 1024; // 3 GiB (> int.MaxValue)
        long totalBytes = (long)(4.5 * 1024 * 1024 * 1024); // 4.5 GiB PS2 DVD

        Assert.Equal("3 GiB", ArchiveSizeFormatter.FormatSize(checkedBytes));
        Assert.Equal("4.5 GiB", ArchiveSizeFormatter.FormatSize(totalBytes));
        Assert.Equal("3 GiB/4.5 GiB", BuildISOHelper.FormatIsoSizeSummary(checkedBytes, totalBytes));
    }

    [Fact]
    public void BuildISO_RelativePathKeying_AvoidsSubdirectoryFilenameCollisions()
    {
        var tree = new TreeView();
        try
        {
            var root = new TreeNode("Game") { Tag = string.Empty };
            var dirA = new TreeNode("dirA") { Tag = "dirA" };
            var fileA = new TreeNode("level.hip") { Tag = Path.Combine("dirA", "level.hip") };
            dirA.Nodes.Add(fileA);

            var dirB = new TreeNode("dirB") { Tag = "dirB" };
            var fileB = new TreeNode("level.hip") { Tag = Path.Combine("dirB", "level.hip") };
            dirB.Nodes.Add(fileB);

            root.Nodes.Add(dirA);
            root.Nodes.Add(dirB);
            tree.Nodes.Add(root);

            // Renaming dirA\level.hip must only rename fileA and leave dirB\level.hip untouched.
            bool renamed = BuildISOHelper.TryRenameNodeByRelativePath(
                tree.Nodes,
                Path.Combine("dirA", "level.hip"),
                Path.Combine("dirA", "level_renamed.hip"));

            Assert.True(renamed);
            Assert.Equal("level_renamed.hip", fileA.Text);
            Assert.Equal(Path.Combine("dirA", "level_renamed.hip"), fileA.Tag);
            Assert.Equal("level.hip", fileB.Text);
            Assert.Equal(Path.Combine("dirB", "level.hip"), fileB.Tag);

            // Renaming dirA updates descendant relative paths too.
            bool dirRenamed = BuildISOHelper.TryRenameNodeByRelativePath(tree.Nodes, "dirA", "dirA2");
            Assert.True(dirRenamed);
            Assert.Equal("dirA2", dirA.Text);
            Assert.Equal("dirA2", dirA.Tag);
            Assert.Equal(Path.Combine("dirA2", "level_renamed.hip"), fileA.Tag);

            // Deleting dirB\level.hip removes only fileB.
            bool deleted = BuildISOHelper.TryDeleteNodeByRelativePath(tree.Nodes, Path.Combine("dirB", "level.hip"));
            Assert.True(deleted);
            Assert.Empty(dirB.Nodes);
            Assert.Single(dirA.Nodes);
        }
        finally
        {
            tree.Dispose();
        }
    }

    [Fact]
    public void BuildISO_FileSystemEventDebouncer_CoalescesBurstIntoSingleFlush()
    {
        int flushCount = 0;
        FileSystemRefreshKind lastKind = FileSystemRefreshKind.None;
        using var flushedEvent = new ManualResetEventSlim(false);

        using var debouncer = new FileSystemEventDebouncer(
            TimeSpan.FromMilliseconds(40),
            kind =>
            {
                Interlocked.Increment(ref flushCount);
                lastKind = kind;
                flushedEvent.Set();
            });

        // Fire a burst of mixed events; FullRebuild must take precedence and fire once.
        for (int i = 0; i < 10; i++)
            debouncer.Schedule(FileSystemRefreshKind.SizeOnly);
        debouncer.Schedule(FileSystemRefreshKind.FullRebuild);
        for (int i = 0; i < 5; i++)
            debouncer.Schedule(FileSystemRefreshKind.SizeOnly);

        Assert.True(flushedEvent.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken), "Debouncer did not flush within timeout.");
        debouncer.Dispose();

        Assert.Equal(1, Volatile.Read(ref flushCount));
        Assert.Equal(FileSystemRefreshKind.FullRebuild, lastKind);
    }

    [Fact]
    public void BuildISO_ResolveNodeAbsolutePath_HandlesDriveRootWithoutThrowing()
    {
        string rootPath = Path.GetPathRoot(Environment.CurrentDirectory);
        Assert.False(string.IsNullOrEmpty(rootPath));

        var fileNode = new TreeNode("BOOT.HIP") { Tag = Path.Combine("sub", "BOOT.HIP") };
        string resolvedFromTag = BuildISOHelper.ResolveNodeAbsolutePath(rootPath, fileNode);
        Assert.Equal(Path.Combine(rootPath, "sub", "BOOT.HIP"), resolvedFromTag);

        string rootName = new DirectoryInfo(rootPath).Name;
        string resolvedFromFullPath = BuildISOHelper.ResolveNodeAbsolutePath(
            rootPath,
            rootName + Path.Combine("sub", "BOOT.HIP"));
        Assert.Equal(Path.Combine(rootPath, "sub", "BOOT.HIP"), resolvedFromFullPath);
    }

    [Theory]
    [InlineData("a.hip", "")]
    [InlineData("x.hop", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("hb01_en.hip", "en.png")]
    [InlineData(@"C:\game\hb01_fr.HOP", "fr.png")]
    public void OpenLevel_GetLocalizationImageKeyFromFilename_HandlesShortAndValidFilenames(string filename, string expected)
    {
        Assert.Equal(expected, OpenLevelHelper.GetLocalizationImageKeyFromFilename(filename));
    }

    [Fact]
    public void OpenLevel_LocalizationRegex_EscapesMetacharactersAndMatchesSafely()
    {
        string specialPath = Path.Combine("levels", "level[1](test)+a.hip");
        Regex regex = OpenLevelHelper.CreateLocalizationRegex(specialPath);

        Assert.True(OpenLevelHelper.IsMatchingLocalizationFile(regex, Path.Combine("levels", "level[1](test)+a_en.hip")));
        Assert.True(OpenLevelHelper.IsMatchingLocalizationFile(regex, Path.Combine("levels", "level[1](test)+a_DE.HOP")));
        Assert.False(OpenLevelHelper.IsMatchingLocalizationFile(regex, Path.Combine("levels", "level1testa_en.hip")));
        Assert.False(OpenLevelHelper.IsMatchingLocalizationFile(regex, Path.Combine("levels", "level[1](test)+a_en.hip.txt")));
    }

    [Fact]
    public void OpenLevel_TryGetBootHipPath_HandlesRootPathsWithoutThrowing()
    {
        string rootPath = Path.GetPathRoot(Environment.CurrentDirectory);
        string topLevelFile = Path.Combine(rootPath, "a.hip");

        Assert.False(OpenLevelHelper.TryGetBootHipPath(rootPath, _ => true, out string boot1));
        Assert.Null(boot1);

        Assert.False(OpenLevelHelper.TryGetBootHipPath(topLevelFile, _ => true, out string boot2));
        Assert.Null(boot2);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    public void OpenLevel_ComputeCloseAllArchivesEnabled_PreservesStateWhenOtherArchivesRemainOpen(
        bool importSuccessful,
        bool hasOpenArchives,
        bool expected)
    {
        Assert.Equal(expected, OpenLevelHelper.ComputeCloseAllArchivesEnabled(importSuccessful, hasOpenArchives));
    }
}
