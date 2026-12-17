using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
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

    [Fact]
    public void TrySnapshotRawSoundData_ReturnsTrueWithBytes_AndCapturesErrorOnException()
    {
        byte[] expected = [0x10, 0x20, 0x30, 0x40];
        bool ok = SoundEditorCoordinator.TrySnapshotRawSoundData(() => expected, out byte[] actual, out Exception error);
        Assert.True(ok);
        Assert.Same(expected, actual);
        Assert.Null(error);

        bool failed = SoundEditorCoordinator.TrySnapshotRawSoundData(
            () => throw new InvalidOperationException("snapshot failed"),
            out byte[] failedBytes,
            out Exception failedError);
        Assert.False(failed);
        Assert.Null(failedBytes);
        var invalidOp = Assert.IsType<InvalidOperationException>(failedError);
        Assert.Equal("snapshot failed", invalidOp.Message);
    }

    [Fact]
    public async Task ExportRawSoundAsync_SnapshotsSynchronouslyOnCallerThreadBeforeAsyncWrite()
    {
        int callerThreadId = Environment.CurrentManagedThreadId;
        int snapshotThreadId = -1;
        int snapshotCallCount = 0;
        bool snapshotCompletedBeforeWriteStarted = false;
        Exception capturedError = null;
        byte[] expectedBytes = [1, 2, 3, 4, 5, 6, 7, 8];

        string tempFile = Path.Combine(Path.GetTempPath(), $"ip_raw_sound_export_{Guid.NewGuid():N}.bin");
        try
        {
            var ct = TestContext.Current.CancellationToken;
            bool exported = await SoundEditorCoordinator.ExportRawSoundAsync(
                () =>
                {
                    snapshotCallCount++;
                    snapshotThreadId = Environment.CurrentManagedThreadId;
                    return expectedBytes;
                },
                async (bytes, token) =>
                {
                    snapshotCompletedBeforeWriteStarted = snapshotCallCount == 1;
                    await Task.Run(async () =>
                    {
                        await File.WriteAllBytesAsync(tempFile, bytes, token).ConfigureAwait(false);
                    }, token).ConfigureAwait(false);
                },
                onError: ex => capturedError = ex,
                cancellationToken: ct);

            Assert.True(exported);
            Assert.Null(capturedError);
            Assert.Equal(1, snapshotCallCount);
            Assert.Equal(callerThreadId, snapshotThreadId);
            Assert.True(snapshotCompletedBeforeWriteStarted);
            Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(tempFile, ct));
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task ExportRawSoundAsync_WhenSnapshotThrows_InvokesOnErrorAndSkipsAsyncWrite()
    {
        bool writeCalled = false;
        Exception capturedError = null;

        bool exported = await SoundEditorCoordinator.ExportRawSoundAsync(
            () => throw new InvalidOperationException("SNDI entry missing"),
            (_, _) =>
            {
                writeCalled = true;
                return Task.CompletedTask;
            },
            onError: ex => capturedError = ex,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(exported);
        Assert.False(writeCalled);
        var invalidOp = Assert.IsType<InvalidOperationException>(capturedError);
        Assert.Equal("SNDI entry missing", invalidOp.Message);
    }
}
