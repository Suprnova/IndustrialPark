using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveComparerCoordinatorTests
{
    [Fact]
    public void ComputeSelectionDefaults_HandlesZeroOneAndMultipleArchives()
    {
        Assert.Equal(new ArchiveComparerSelectionDefaults(-1, -1, false),
            ArchiveComparerCoordinator.ComputeSelectionDefaults(0));

        Assert.Equal(new ArchiveComparerSelectionDefaults(0, 0, false),
            ArchiveComparerCoordinator.ComputeSelectionDefaults(1));

        Assert.Equal(new ArchiveComparerSelectionDefaults(0, 1, true),
            ArchiveComparerCoordinator.ComputeSelectionDefaults(2));

        Assert.Equal(new ArchiveComparerSelectionDefaults(0, 1, true),
            ArchiveComparerCoordinator.ComputeSelectionDefaults(5));
    }

    [Fact]
    public void ValidateSelection_RejectsNullOrSameArchiveAndAcceptsDistinctArchives()
    {
        var first = new object();
        var second = new object();

        var missingSource = ArchiveComparerCoordinator.ValidateSelection(null, second);
        Assert.False(missingSource.IsValid);
        Assert.Contains("Select both", missingSource.WarningMessage);

        var missingDest = ArchiveComparerCoordinator.ValidateSelection(first, null);
        Assert.False(missingDest.IsValid);

        var same = ArchiveComparerCoordinator.ValidateSelection(first, first);
        Assert.False(same.IsValid);
        Assert.Contains("must be different", same.WarningMessage);

        var valid = ArchiveComparerCoordinator.ValidateSelection(first, second);
        Assert.True(valid.IsValid);
        Assert.Null(valid.WarningMessage);
    }

    [Theory]
    [InlineData("C:\\levels\\hb01.hip", "hb01", "hip", "hb01_delta")]
    [InlineData("C:\\levels\\hb01.hop", "hb01", "hop", "hb01_delta")]
    [InlineData("", "", "", "archive_delta")]
    [InlineData(null, null, "", "archive_delta")]
    public void BuildDeltaSaveDefaults_ComputesExtensionAndDefaultFileName(
        string currentFilePath,
        string levelName,
        string expectedExt,
        string expectedFileName)
    {
        var defaults = ArchiveComparerCoordinator.BuildDeltaSaveDefaults(currentFilePath, levelName);
        Assert.Equal(expectedExt, defaults.DefaultExtension);
        Assert.Equal(expectedFileName, defaults.FileName);
    }

    [Fact]
    public void FormatArchiveLabel_FormatsLevelAndPath()
    {
        Assert.Equal("[hb01] C:\\hb01.hip", ArchiveComparerCoordinator.FormatArchiveLabel("hb01", "C:\\hb01.hip"));
        Assert.Equal("[hb01] ", ArchiveComparerCoordinator.FormatArchiveLabel("hb01", null));
    }

    [Fact]
    public void BuildReport_FormatsAllFourComparisonSections()
    {
        var sourceOnly = new AssetGeneric("SRC_ONLY", AssetType.Texture, [1, 2]) { assetID = 0x11111111 };
        var destOnly = new AssetGeneric("DST_ONLY", AssetType.Model, [3, 4]) { assetID = 0x22222222 };
        var modSrc = new AssetGeneric("MOD_ASSET", AssetType.SimpleObject, [5]) { assetID = 0x33333333 };
        var modDst = new AssetGeneric("MOD_ASSET", AssetType.SimpleObject, [6]) { assetID = 0x33333333 };
        var sameSrc = new AssetGeneric("SAME_ASSET", AssetType.Trigger, [7]) { assetID = 0x44444444 };
        var sameDst = new AssetGeneric("SAME_ASSET", AssetType.Trigger, [7]) { assetID = 0x44444444 };

        var comparison = new ArchiveComparisonResult(
            [new ArchiveAssetComparison(sourceOnly, null, [1, 2], null)],
            [new ArchiveAssetComparison(null, destOnly, null, [3, 4])],
            [new ArchiveAssetComparison(modSrc, modDst, [5], [6])],
            [new ArchiveAssetComparison(sameSrc, sameDst, [7], [7])]);

        string report = ArchiveComparerCoordinator.BuildReport(comparison);

        Assert.Contains("Assets present in source but not destination (1)", report);
        Assert.Contains("11111111 [Texture] SRC_ONLY", report);
        Assert.Contains("Assets present in destination but not source (1)", report);
        Assert.Contains("22222222 [Model] DST_ONLY", report);
        Assert.Contains("Assets present in both with modified data (1)", report);
        Assert.Contains("33333333 [SimpleObject] MOD_ASSET", report);
        Assert.Contains("Assets present in both with identical data (1)", report);
        Assert.Contains("44444444 [Trigger] SAME_ASSET", report);
    }

    [Fact]
    public void BuildReport_ThrowsOnNullComparison()
    {
        Assert.Throws<ArgumentNullException>((Action)(() => ArchiveComparerCoordinator.BuildReport(null)));
    }
}
