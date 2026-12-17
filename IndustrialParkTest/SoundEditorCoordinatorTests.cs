using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using Xunit;

namespace IndustrialParkTest;

public class SoundEditorCoordinatorTests
{
    [Theory]
    [InlineData(GameVersion.BFBB, Platform.Xbox, AssetType.Sound, true, false, true)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, AssetType.StreamingSound, false, false, false)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, AssetType.StreamingSound, true, false, true)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, AssetType.Sound, false, false, true)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, AssetType.Sound, false, true, false)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, AssetType.StreamingSound, false, false, false)]
    public void GetCapabilities_ComputesPlatformAndGameRules(
        GameVersion game,
        Platform platform,
        AssetType assetType,
        bool expectedCompress,
        bool expectedPs2Loop,
        bool expectedForceMono)
    {
        var capabilities = SoundEditorCoordinator.GetCapabilities(game, platform, assetType);
        Assert.Equal(expectedCompress, capabilities.CompressEnabled);
        Assert.Equal(expectedPs2Loop, capabilities.Ps2LoopingEnabled);
        Assert.Equal(expectedForceMono, capabilities.ForceMonoEnabled);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.GameCube, ".DSP")]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, "")]
    [InlineData(GameVersion.BFBB, Platform.Xbox, ".WAV")]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, ".VAG")]
    public void GetRawExportExtension_ReturnsExpectedExtension(GameVersion game, Platform platform, string expected)
    {
        Assert.Equal(expected, SoundEditorCoordinator.GetRawExportExtension(game, platform));
    }

    [Fact]
    public void ResolveImportSampleRate_ReturnsZeroWhenUncheckedAndRateWhenChecked()
    {
        Assert.Equal(0, SoundEditorCoordinator.ResolveImportSampleRate(false, 44100m));
        Assert.Equal(32000, SoundEditorCoordinator.ResolveImportSampleRate(true, 32000m));
    }

    [Fact]
    public void TryCalculateDuration_HandlesValidAndInvalidInputs()
    {
        Assert.Equal(TimeSpan.FromSeconds(2.5), SoundEditorCoordinator.TryCalculateDuration(100000, 40000));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(100, 0));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(-1, 44100));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(double.NaN, 44100));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(100, double.PositiveInfinity));
    }

    [Fact]
    public void FormatSoundLength_FormatsDurationOrUnknown()
    {
        Assert.Equal("Length: Unknown", SoundEditorCoordinator.FormatSoundLength(null));
        Assert.Equal("Length: 01:05.250", SoundEditorCoordinator.FormatSoundLength(TimeSpan.FromMilliseconds(65250)));
    }
}
