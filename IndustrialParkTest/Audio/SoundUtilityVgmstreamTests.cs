using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest.Audio;

[CollectionDefinition("SoundUtilityVgmstream", DisableParallelization = true)]
public sealed class SoundUtilityVgmstreamCollectionDefinition;

[Collection("SoundUtilityVgmstream")]
public class SoundUtilityVgmstreamTests
{
    [Fact]
    public async Task ConvertVgmstreamAsync_SucceedsOnZeroExitCode_AndPassesExpectedRequest()
    {
        string tempResources = CreateTempDirectory("ip_vgm_ok");
        try
        {
            ExternalProcessRequest capturedRequest = null;
            var runner = new FakeProcessRunner((request, _) =>
            {
                capturedRequest = request;
                return Task.FromResult(new ExternalProcessResult(0, "ok", string.Empty));
            });
            var resources = new TempResourcePathProvider(tempResources);

            await SoundUtility_vgmstream.ConvertVgmstreamAsync(
                inPath: "in.dsp",
                outPath: "out.wav",
                processRunner: runner,
                resourcePathProvider: resources,
                loopCount: 2,
                fadeTime: 1.5,
                fadeDelay: 0.5,
                ignoreLooping: true,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.NotNull(capturedRequest);
            Assert.Equal(Path.Combine(tempResources, "vgmstream", "vgmstream-cli.exe"), capturedRequest.FileName);
            Assert.Equal(Path.Combine(tempResources, "vgmstream"), capturedRequest.WorkingDirectory);
            Assert.Equal(["-l", "2", "-f", "1.5", "-d", "0.5", "-i", "-o", "out.wav", "in.dsp"], capturedRequest.Arguments);
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    [Fact]
    public async Task ConvertVgmstreamAsync_ThrowsInvalidOperationExceptionWithExitCodeAndTrimmedStderr_OnNonZeroExitCode()
    {
        string tempResources = CreateTempDirectory("ip_vgm_err");
        try
        {
            var runner = new FakeProcessRunner((_, _) =>
                Task.FromResult(new ExternalProcessResult(2, string.Empty, "  unsupported codec header \r\n")));
            var resources = new TempResourcePathProvider(tempResources);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                SoundUtility_vgmstream.ConvertVgmstreamAsync(
                    inPath: "bad.dsp",
                    outPath: "out.wav",
                    processRunner: runner,
                    resourcePathProvider: resources,
                    cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal("vgmstream exited with code 2: unsupported codec header", ex.Message);
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \r\n  ")]
    public async Task ConvertVgmstreamAsync_ThrowsInvalidOperationExceptionWithExitCode_WhenStderrIsEmpty(string stderr)
    {
        string tempResources = CreateTempDirectory("ip_vgm_empty_err");
        try
        {
            var runner = new FakeProcessRunner((_, _) =>
                Task.FromResult(new ExternalProcessResult(7, string.Empty, stderr)));
            var resources = new TempResourcePathProvider(tempResources);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                SoundUtility_vgmstream.ConvertVgmstreamAsync(
                    inPath: "bad.dsp",
                    outPath: "out.wav",
                    processRunner: runner,
                    resourcePathProvider: resources,
                    cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal("vgmstream exited with code 7.", ex.Message);
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    [Fact]
    public async Task ExportToFileAsync_DeletesPartialOutputFile_WhenVgmstreamExitsNonZero()
    {
        string tempResources = CreateInstalledVgmstreamResources("ip_vgm_export_fail");
        string tempOutDir = CreateTempDirectory("ip_vgm_export_out");
        string outputPath = Path.Combine(tempOutDir, "exported.wav");
        string capturedTempOutPath = null;

        try
        {
            var runner = new FakeProcessRunner(async (request, ct) =>
            {
                capturedTempOutPath = GetOutputPathArgument(request);
                await File.WriteAllBytesAsync(capturedTempOutPath, [0x52, 0x49, 0x46, 0x46], ct);
                return new ExternalProcessResult(1, string.Empty, "  truncated stream  \n");
            });
            var resources = new TempResourcePathProvider(tempResources);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                SoundUtility_vgmstream.ExportToFileAsync(
                    soundData: [1, 2, 3, 4],
                    fileName: outputPath,
                    processRunner: runner,
                    resourcePathProvider: resources,
                    cancellationToken: TestContext.Current.CancellationToken));

            Assert.Contains("1", ex.Message);
            Assert.Contains("truncated stream", ex.Message);
            Assert.False(File.Exists(outputPath));
            Assert.NotNull(capturedTempOutPath);
            Assert.False(Directory.Exists(Path.GetDirectoryName(capturedTempOutPath)));
        }
        finally
        {
            TryDeleteDirectory(tempResources);
            TryDeleteDirectory(tempOutDir);
        }
    }

    [Fact]
    public async Task ExportToFileAsync_DeletesPartialOutputFile_WhenCancelled()
    {
        string tempResources = CreateInstalledVgmstreamResources("ip_vgm_export_cancel");
        string tempOutDir = CreateTempDirectory("ip_vgm_export_cancel_out");
        string outputPath = Path.Combine(tempOutDir, "cancelled.wav");
        string capturedTempOutPath = null;

        try
        {
            using var cts = new CancellationTokenSource();
            var runner = new FakeProcessRunner(async (request, ct) =>
            {
                capturedTempOutPath = GetOutputPathArgument(request);
                await File.WriteAllBytesAsync(capturedTempOutPath, [0x52, 0x49, 0x46, 0x46], ct);
                cts.Cancel();
                ct.ThrowIfCancellationRequested();
                return new ExternalProcessResult(0, string.Empty, string.Empty);
            });
            var resources = new TempResourcePathProvider(tempResources);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                SoundUtility_vgmstream.ExportToFileAsync(
                    soundData: [1, 2, 3, 4],
                    fileName: outputPath,
                    processRunner: runner,
                    resourcePathProvider: resources,
                    cancellationToken: cts.Token));

            Assert.False(File.Exists(outputPath));
            Assert.NotNull(capturedTempOutPath);
            Assert.False(Directory.Exists(Path.GetDirectoryName(capturedTempOutPath)));
        }
        finally
        {
            TryDeleteDirectory(tempResources);
            TryDeleteDirectory(tempOutDir);
        }
    }

    [Fact]
    public async Task ExportToFileAsync_RetainsOutputFile_WhenVgmstreamSucceeds()
    {
        string tempResources = CreateInstalledVgmstreamResources("ip_vgm_export_ok");
        string tempOutDir = CreateTempDirectory("ip_vgm_export_ok_out");
        string outputPath = Path.Combine(tempOutDir, "good.wav");
        byte[] expectedWav = [0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00];
        string capturedTempOutPath = null;

        try
        {
            var runner = new FakeProcessRunner(async (request, ct) =>
            {
                capturedTempOutPath = GetOutputPathArgument(request);
                await File.WriteAllBytesAsync(capturedTempOutPath, expectedWav, ct);
                return new ExternalProcessResult(0, string.Empty, string.Empty);
            });
            var resources = new TempResourcePathProvider(tempResources);

            await SoundUtility_vgmstream.ExportToFileAsync(
                soundData: [1, 2, 3, 4],
                fileName: outputPath,
                processRunner: runner,
                resourcePathProvider: resources,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(File.Exists(outputPath));
            Assert.Equal(expectedWav, await File.ReadAllBytesAsync(outputPath, TestContext.Current.CancellationToken));
            Assert.NotNull(capturedTempOutPath);
            Assert.False(Directory.Exists(Path.GetDirectoryName(capturedTempOutPath)));
        }
        finally
        {
            TryDeleteDirectory(tempResources);
            TryDeleteDirectory(tempOutDir);
        }
    }

    [Fact]
    public async Task ExportToFileAsync_PreservesPreExistingTargetFile_WhenVgmstreamFails()
    {
        string tempResources = CreateInstalledVgmstreamResources("ip_vgm_export_preserve_fail");
        string tempOutDir = CreateTempDirectory("ip_vgm_export_preserve_fail_out");
        string outputPath = Path.Combine(tempOutDir, "existing.wav");
        byte[] originalContents = Encoding.ASCII.GetBytes("ORIGINAL_WAV_DATA");
        string capturedTempOutPath = null;

        try
        {
            await File.WriteAllBytesAsync(outputPath, originalContents, TestContext.Current.CancellationToken);

            var runner = new FakeProcessRunner(async (request, ct) =>
            {
                capturedTempOutPath = GetOutputPathArgument(request);
                await File.WriteAllBytesAsync(capturedTempOutPath, [0x00, 0x01, 0x02], ct);
                return new ExternalProcessResult(3, string.Empty, "decode error");
            });
            var resources = new TempResourcePathProvider(tempResources);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                SoundUtility_vgmstream.ExportToFileAsync(
                    soundData: [1, 2, 3, 4],
                    fileName: outputPath,
                    processRunner: runner,
                    resourcePathProvider: resources,
                    cancellationToken: TestContext.Current.CancellationToken));

            Assert.True(File.Exists(outputPath));
            Assert.Equal(originalContents, await File.ReadAllBytesAsync(outputPath, TestContext.Current.CancellationToken));
            Assert.NotNull(capturedTempOutPath);
            Assert.NotEqual(outputPath, capturedTempOutPath);
            Assert.False(Directory.Exists(Path.GetDirectoryName(capturedTempOutPath)));
        }
        finally
        {
            TryDeleteDirectory(tempResources);
            TryDeleteDirectory(tempOutDir);
        }
    }

    [Fact]
    public async Task ExportToFileAsync_PreservesPreExistingTargetFile_WhenCancelled()
    {
        string tempResources = CreateInstalledVgmstreamResources("ip_vgm_export_preserve_cancel");
        string tempOutDir = CreateTempDirectory("ip_vgm_export_preserve_cancel_out");
        string outputPath = Path.Combine(tempOutDir, "existing.wav");
        byte[] originalContents = Encoding.ASCII.GetBytes("ORIGINAL_WAV_DATA");
        string capturedTempOutPath = null;

        try
        {
            await File.WriteAllBytesAsync(outputPath, originalContents, TestContext.Current.CancellationToken);
            using var cts = new CancellationTokenSource();

            var runner = new FakeProcessRunner(async (request, ct) =>
            {
                capturedTempOutPath = GetOutputPathArgument(request);
                await File.WriteAllBytesAsync(capturedTempOutPath, [0x00, 0x01, 0x02], ct);
                cts.Cancel();
                ct.ThrowIfCancellationRequested();
                return new ExternalProcessResult(0, string.Empty, string.Empty);
            });
            var resources = new TempResourcePathProvider(tempResources);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                SoundUtility_vgmstream.ExportToFileAsync(
                    soundData: [1, 2, 3, 4],
                    fileName: outputPath,
                    processRunner: runner,
                    resourcePathProvider: resources,
                    cancellationToken: cts.Token));

            Assert.True(File.Exists(outputPath));
            Assert.Equal(originalContents, await File.ReadAllBytesAsync(outputPath, TestContext.Current.CancellationToken));
            Assert.NotNull(capturedTempOutPath);
            Assert.False(Directory.Exists(Path.GetDirectoryName(capturedTempOutPath)));
        }
        finally
        {
            TryDeleteDirectory(tempResources);
            TryDeleteDirectory(tempOutDir);
        }
    }

    [Fact]
    public async Task ExportToFileAsync_ForwardsResourcePathProvider_ToInstallAndRunVgmstream()
    {
        string tempResources = CreateTempDirectory("ip_vgm_export_custom_res");
        string tempOutDir = CreateTempDirectory("ip_vgm_export_custom_out");
        string outputPath = Path.Combine(tempOutDir, "exported.wav");
        byte[] expectedWav = [0x52, 0x49, 0x46, 0x46, 0x99, 0x88];
        ExternalProcessRequest capturedRunRequest = null;
        string capturedDownloadDest = null;

        try
        {
            WriteZipArchive(
                Path.Combine(tempResources, "vgmstream_ip_fix.zip"),
                ("vgmstream-cli.exe", "patched-exe"));

            var runner = new FakeProcessRunner(
                runAsync: async (request, ct) =>
                {
                    capturedRunRequest = request;
                    await File.WriteAllBytesAsync(GetOutputPathArgument(request), expectedWav, ct);
                    return new ExternalProcessResult(0, string.Empty, string.Empty);
                },
                downloadFileAsync: (_, destinationPath, _, _) =>
                {
                    capturedDownloadDest = destinationPath;
                    WriteZipArchive(destinationPath, ("vgmstream-cli.exe", "unpatched-exe"));
                    return Task.CompletedTask;
                });

            var resources = new TempResourcePathProvider(tempResources);
            Assert.False(SoundUtility_vgmstream.IsInstalled(resources));

            await SoundUtility_vgmstream.ExportToFileAsync(
                soundData: [10, 20, 30],
                fileName: outputPath,
                processRunner: runner,
                resourcePathProvider: resources,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(SoundUtility_vgmstream.IsInstalled(resources));
            Assert.NotNull(capturedDownloadDest);
            Assert.StartsWith(tempResources, capturedDownloadDest, StringComparison.Ordinal);
            Assert.NotNull(capturedRunRequest);
            Assert.Equal(Path.Combine(tempResources, "vgmstream", "vgmstream-cli.exe"), capturedRunRequest.FileName);
            Assert.Equal(Path.Combine(tempResources, "vgmstream"), capturedRunRequest.WorkingDirectory);
            Assert.Equal("patched-exe", await File.ReadAllTextAsync(Path.Combine(tempResources, "vgmstream", "vgmstream-cli.exe"), TestContext.Current.CancellationToken));
            Assert.Equal(expectedWav, await File.ReadAllBytesAsync(outputPath, TestContext.Current.CancellationToken));
        }
        finally
        {
            TryDeleteDirectory(tempResources);
            TryDeleteDirectory(tempOutDir);
        }
    }

    [Fact]
    public async Task PlaySoundAsync_DiscardsStaleDecode_WhenSupersededByNewerPlayback()
    {
        string tempResources = CreateInstalledVgmstreamResources("ip_vgm_play_supersede");
        SoundUtility_vgmstream.ResetPlaybackStateForTests();

        try
        {
            var firstDecodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirstDecode = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int decodeCount = 0;

            var runner = new FakeProcessRunner(async (request, ct) =>
            {
                int call = Interlocked.Increment(ref decodeCount);
                string outPath = GetOutputPathArgument(request);
                if (call == 1)
                {
                    firstDecodeStarted.TrySetResult();
                    await releaseFirstDecode.Task.WaitAsync(ct);
                    await File.WriteAllBytesAsync(outPath, [0x01, 0x01], ct);
                }
                else
                {
                    await File.WriteAllBytesAsync(outPath, [0x02, 0x02], ct);
                }

                return new ExternalProcessResult(0, string.Empty, string.Empty);
            });

            var createdPlayers = new List<RecordingSoundPlayer>();
            Func<byte[], IVgmstreamSoundPlayer> playerFactory = bytes =>
            {
                var p = new RecordingSoundPlayer(bytes);
                lock (createdPlayers)
                    createdPlayers.Add(p);
                return p;
            };

            var resources = new TempResourcePathProvider(tempResources);

            Task firstPlay = SoundUtility_vgmstream.PlaySoundAsync(
                assetId: 1,
                soundData: [1, 2, 3],
                processRunner: runner,
                resourcePathProvider: resources,
                playerFactory: playerFactory,
                cancellationToken: TestContext.Current.CancellationToken);

            await firstDecodeStarted.Task.WaitAsync(TestContext.Current.CancellationToken);

            await SoundUtility_vgmstream.PlaySoundAsync(
                assetId: 2,
                soundData: [4, 5, 6],
                processRunner: runner,
                resourcePathProvider: resources,
                playerFactory: playerFactory,
                cancellationToken: TestContext.Current.CancellationToken);

            releaseFirstDecode.TrySetResult();
            await firstPlay;

            Assert.Equal(2, createdPlayers.Count);
            var stalePlayer = createdPlayers.Single(p => p.WavBytes.SequenceEqual(new byte[] { 0x01, 0x01 }));
            var activePlayer = createdPlayers.Single(p => p.WavBytes.SequenceEqual(new byte[] { 0x02, 0x02 }));

            Assert.Equal(0, stalePlayer.PlayCount);
            Assert.Equal(1, stalePlayer.DisposeCount);

            Assert.Equal(1, activePlayer.PlayCount);
            Assert.Equal(0, activePlayer.DisposeCount);
        }
        finally
        {
            SoundUtility_vgmstream.ResetPlaybackStateForTests();
            TryDeleteDirectory(tempResources);
        }
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("clear")]
    [InlineData("dispose")]
    public async Task PlaySoundAsync_DiscardsInFlightDecode_WhenTeardownMethodIsCalled(string action)
    {
        string tempResources = CreateInstalledVgmstreamResources($"ip_vgm_play_{action}");
        SoundUtility_vgmstream.ResetPlaybackStateForTests();

        try
        {
            var decodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseDecode = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var runner = new FakeProcessRunner(async (request, ct) =>
            {
                decodeStarted.TrySetResult();
                await releaseDecode.Task.WaitAsync(ct);
                await File.WriteAllBytesAsync(GetOutputPathArgument(request), [0xAA, 0xBB], ct);
                return new ExternalProcessResult(0, string.Empty, string.Empty);
            });

            var createdPlayers = new List<RecordingSoundPlayer>();
            var resources = new TempResourcePathProvider(tempResources);

            Task playTask = SoundUtility_vgmstream.PlaySoundAsync(
                assetId: 42,
                soundData: [7, 8, 9],
                processRunner: runner,
                resourcePathProvider: resources,
                playerFactory: bytes =>
                {
                    var p = new RecordingSoundPlayer(bytes);
                    createdPlayers.Add(p);
                    return p;
                },
                cancellationToken: TestContext.Current.CancellationToken);

            await decodeStarted.Task.WaitAsync(TestContext.Current.CancellationToken);

            switch (action)
            {
                case "stop":
                    SoundUtility_vgmstream.StopSound();
                    break;
                case "clear":
                    SoundUtility_vgmstream.ClearSound();
                    break;
                case "dispose":
                    SoundUtility_vgmstream.Dispose();
                    break;
            }

            releaseDecode.TrySetResult();
            await playTask;

            var player = Assert.Single(createdPlayers);
            Assert.Equal(0, player.PlayCount);
            Assert.Equal(1, player.DisposeCount);

            if (action == "dispose")
            {
                int postDisposeDecodes = 0;
                var postDisposeRunner = new FakeProcessRunner((_, _) =>
                {
                    Interlocked.Increment(ref postDisposeDecodes);
                    return Task.FromResult(new ExternalProcessResult(0, string.Empty, string.Empty));
                });

                await SoundUtility_vgmstream.PlaySoundAsync(
                    assetId: 43,
                    soundData: [1, 1, 1],
                    processRunner: postDisposeRunner,
                    resourcePathProvider: resources,
                    playerFactory: bytes =>
                    {
                        var p = new RecordingSoundPlayer(bytes);
                        createdPlayers.Add(p);
                        return p;
                    },
                    cancellationToken: TestContext.Current.CancellationToken);

                Assert.Equal(0, postDisposeDecodes);
                Assert.Single(createdPlayers);
            }
        }
        finally
        {
            SoundUtility_vgmstream.ResetPlaybackStateForTests();
            TryDeleteDirectory(tempResources);
        }
    }

    [Fact]
    public async Task PlaySoundAsync_CachesByAssetIdAndContentHash_InvalidatingOnDifferentSoundBytes()
    {
        string tempResources = CreateInstalledVgmstreamResources("ip_vgm_play_cache");
        SoundUtility_vgmstream.ResetPlaybackStateForTests();

        try
        {
            int decodeCount = 0;
            var runner = new FakeProcessRunner(async (request, ct) =>
            {
                int call = Interlocked.Increment(ref decodeCount);
                await File.WriteAllBytesAsync(GetOutputPathArgument(request), [(byte)call, 0xEE], ct);
                return new ExternalProcessResult(0, string.Empty, string.Empty);
            });

            var createdPlayers = new List<RecordingSoundPlayer>();
            Func<byte[], IVgmstreamSoundPlayer> playerFactory = bytes =>
            {
                var p = new RecordingSoundPlayer(bytes);
                createdPlayers.Add(p);
                return p;
            };
            var resources = new TempResourcePathProvider(tempResources);

            // First play: decodes and caches.
            await SoundUtility_vgmstream.PlaySoundAsync(
                assetId: 0x12345678,
                soundData: [1, 2, 3, 4],
                processRunner: runner,
                resourcePathProvider: resources,
                playerFactory: playerFactory,
                cancellationToken: TestContext.Current.CancellationToken);

            // Same assetId + identical bytes: cache hit (no decode, replays existing player).
            await SoundUtility_vgmstream.PlaySoundAsync(
                assetId: 0x12345678,
                soundData: [1, 2, 3, 4],
                processRunner: runner,
                resourcePathProvider: resources,
                playerFactory: playerFactory,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(1, decodeCount);
            Assert.Single(createdPlayers);
            Assert.Equal(2, createdPlayers[0].PlayCount);
            Assert.Equal(0, createdPlayers[0].DisposeCount);

            // Same assetId + different bytes (e.g., from another archive): cache miss, re-decodes and disposes previous player.
            await SoundUtility_vgmstream.PlaySoundAsync(
                assetId: 0x12345678,
                soundData: [9, 8, 7, 6],
                processRunner: runner,
                resourcePathProvider: resources,
                playerFactory: playerFactory,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(2, decodeCount);
            Assert.Equal(2, createdPlayers.Count);
            Assert.Equal(1, createdPlayers[0].DisposeCount);
            Assert.Equal(1, createdPlayers[1].PlayCount);
            Assert.Equal(0, createdPlayers[1].DisposeCount);
            Assert.Equal(new byte[] { 2, 0xEE }, createdPlayers[1].WavBytes);
        }
        finally
        {
            SoundUtility_vgmstream.ResetPlaybackStateForTests();
            TryDeleteDirectory(tempResources);
        }
    }

    [Fact]
    public async Task DownloadVgmstreamAsync_MissingPatch_LeavesUninstalledFalseAndPreservesExistingInstall()
    {
        string freshResourcesDir = CreateTempDirectory("ip_vgm_missing_patch_fresh");
        string existingResourcesDir = CreateInstalledVgmstreamResources("ip_vgm_missing_patch_existing");

        try
        {
            var runner = new FakeProcessRunner(
                runAsync: (_, _) => throw new NotSupportedException(),
                downloadFileAsync: (_, destinationPath, _, _) =>
                {
                    WriteZipArchive(destinationPath, ("vgmstream-cli.exe", "unpatched-binary"));
                    return Task.CompletedTask;
                });

            var freshResources = new TempResourcePathProvider(freshResourcesDir);
            await Assert.ThrowsAsync<FileNotFoundException>(() =>
                SoundUtility_vgmstream.DownloadVgmstreamAsync(
                    progress: null,
                    resourcePathProvider: freshResources,
                    processRunner: runner,
                    cancellationToken: TestContext.Current.CancellationToken));

            Assert.False(SoundUtility_vgmstream.IsInstalled(freshResources));
            Assert.Empty(Directory.GetDirectories(freshResourcesDir, "vgmstream-*"));

            string existingExe = Path.Combine(existingResourcesDir, "vgmstream", "vgmstream-cli.exe");
            await File.WriteAllTextAsync(existingExe, "existing-good-binary", TestContext.Current.CancellationToken);
            var existingResources = new TempResourcePathProvider(existingResourcesDir);

            await Assert.ThrowsAsync<FileNotFoundException>(() =>
                SoundUtility_vgmstream.DownloadVgmstreamAsync(
                    progress: null,
                    resourcePathProvider: existingResources,
                    processRunner: runner,
                    cancellationToken: TestContext.Current.CancellationToken));

            Assert.True(SoundUtility_vgmstream.IsInstalled(existingResources));
            Assert.Equal("existing-good-binary", await File.ReadAllTextAsync(existingExe, TestContext.Current.CancellationToken));
            Assert.Empty(Directory.GetDirectories(existingResourcesDir, "vgmstream-*"));
        }
        finally
        {
            TryDeleteDirectory(freshResourcesDir);
            TryDeleteDirectory(existingResourcesDir);
        }
    }

    [Fact]
    public async Task DownloadVgmstreamAsync_CorruptPatch_PreservesPriorInstallAndCleansUpTempDirectories()
    {
        string tempResources = CreateInstalledVgmstreamResources("ip_vgm_corrupt_patch");
        string existingExe = Path.Combine(tempResources, "vgmstream", "vgmstream-cli.exe");

        try
        {
            await File.WriteAllTextAsync(existingExe, "existing-good-binary", TestContext.Current.CancellationToken);
            await File.WriteAllBytesAsync(
                Path.Combine(tempResources, "vgmstream_ip_fix.zip"),
                Encoding.ASCII.GetBytes("not-a-valid-zip"),
                TestContext.Current.CancellationToken);

            var runner = new FakeProcessRunner(
                runAsync: (_, _) => throw new NotSupportedException(),
                downloadFileAsync: (_, destinationPath, _, _) =>
                {
                    WriteZipArchive(destinationPath, ("vgmstream-cli.exe", "unpatched-binary"));
                    return Task.CompletedTask;
                });

            var resources = new TempResourcePathProvider(tempResources);

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                SoundUtility_vgmstream.DownloadVgmstreamAsync(
                    progress: null,
                    resourcePathProvider: resources,
                    processRunner: runner,
                    cancellationToken: TestContext.Current.CancellationToken));

            Assert.True(SoundUtility_vgmstream.IsInstalled(resources));
            Assert.Equal("existing-good-binary", await File.ReadAllTextAsync(existingExe, TestContext.Current.CancellationToken));
            Assert.Empty(Directory.GetDirectories(tempResources, "vgmstream-*"));
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    [Fact]
    public async Task DownloadVgmstreamAsync_ValidArchives_InstallsPatchedBinaryAndCleansUpStagingDirectories()
    {
        string tempResources = CreateInstalledVgmstreamResources("ip_vgm_valid_install");
        string existingExe = Path.Combine(tempResources, "vgmstream", "vgmstream-cli.exe");

        try
        {
            await File.WriteAllTextAsync(existingExe, "old-binary", TestContext.Current.CancellationToken);
            WriteZipArchive(
                Path.Combine(tempResources, "vgmstream_ip_fix.zip"),
                ("vgmstream-cli.exe", "patched-binary"));

            var runner = new FakeProcessRunner(
                runAsync: (_, _) => throw new NotSupportedException(),
                downloadFileAsync: (_, destinationPath, _, _) =>
                {
                    WriteZipArchive(
                        destinationPath,
                        ("vgmstream-cli.exe", "unpatched-binary"),
                        ("libvorbis.dll", "vorbis-payload"));
                    return Task.CompletedTask;
                });

            var resources = new TempResourcePathProvider(tempResources);

            await SoundUtility_vgmstream.DownloadVgmstreamAsync(
                progress: null,
                resourcePathProvider: resources,
                processRunner: runner,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(SoundUtility_vgmstream.IsInstalled(resources));
            Assert.Equal("patched-binary", await File.ReadAllTextAsync(existingExe, TestContext.Current.CancellationToken));
            Assert.Equal("vorbis-payload", await File.ReadAllTextAsync(Path.Combine(tempResources, "vgmstream", "libvorbis.dll"), TestContext.Current.CancellationToken));
            Assert.Empty(Directory.GetDirectories(tempResources, "vgmstream-*"));
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    [Fact]
    public async Task DownloadVgmstreamAsync_And_EnsureInstalledAsync_SerializeThroughInitializationLock()
    {
        string tempResources = CreateTempDirectory("ip_vgm_lock_serialize");

        try
        {
            WriteZipArchive(
                Path.Combine(tempResources, "vgmstream_ip_fix.zip"),
                ("vgmstream-cli.exe", "patched-binary"));

            var firstDownloadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirstDownload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int activeDownloads = 0;
            int maxConcurrentDownloads = 0;
            int totalDownloads = 0;

            var runner = new FakeProcessRunner(
                runAsync: (_, _) => throw new NotSupportedException(),
                downloadFileAsync: async (_, destinationPath, _, ct) =>
                {
                    int current = Interlocked.Increment(ref activeDownloads);
                    int observedMax;
                    do
                    {
                        observedMax = maxConcurrentDownloads;
                        if (current <= observedMax)
                            break;
                    }
                    while (Interlocked.CompareExchange(ref maxConcurrentDownloads, current, observedMax) != observedMax);

                    Interlocked.Increment(ref totalDownloads);
                    try
                    {
                        firstDownloadEntered.TrySetResult();
                        await releaseFirstDownload.Task.WaitAsync(ct);
                        WriteZipArchive(destinationPath, ("vgmstream-cli.exe", "unpatched-binary"));
                    }
                    finally
                    {
                        Interlocked.Decrement(ref activeDownloads);
                    }
                });

            var resources = new TempResourcePathProvider(tempResources);

            Task manualDownload = SoundUtility_vgmstream.DownloadVgmstreamAsync(
                progress: null,
                resourcePathProvider: resources,
                processRunner: runner,
                cancellationToken: TestContext.Current.CancellationToken);

            await firstDownloadEntered.Task.WaitAsync(TestContext.Current.CancellationToken);

            Task<bool> autoInstall = SoundUtility_vgmstream.EnsureInstalledAsync(
                progress: null,
                resourcePathProvider: resources,
                processRunner: runner,
                cancellationToken: TestContext.Current.CancellationToken);

            // Give autoInstall a moment to contend on initializationLock while manualDownload holds it.
            await Task.Delay(50, TestContext.Current.CancellationToken);
            Assert.False(autoInstall.IsCompleted);

            releaseFirstDownload.TrySetResult();
            await manualDownload;
            bool installed = await autoInstall;

            Assert.True(installed);
            Assert.Equal(1, maxConcurrentDownloads);
            Assert.Equal(1, totalDownloads);
            Assert.True(SoundUtility_vgmstream.IsInstalled(resources));
            Assert.Equal(
                "patched-binary",
                await File.ReadAllTextAsync(Path.Combine(tempResources, "vgmstream", "vgmstream-cli.exe"), TestContext.Current.CancellationToken));
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    private static string GetOutputPathArgument(ExternalProcessRequest request)
    {
        for (int i = 0; i < request.Arguments.Count - 1; i++)
        {
            if (request.Arguments[i] == "-o")
                return request.Arguments[i + 1];
        }

        throw new InvalidOperationException("Expected -o argument in vgmstream request.");
    }

    private static void WriteZipArchive(string zipPath, params (string EntryName, string Content)[] entries)
    {
        using var fs = File.Create(zipPath);
        using var archive = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (var (entryName, content) in entries)
        {
            var entry = archive.CreateEntry(entryName);
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write(content);
        }
    }

    private static string CreateTempDirectory(string prefix)
    {
        string path = Path.Combine(Path.GetTempPath(), $"{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static string CreateInstalledVgmstreamResources(string prefix)
    {
        string resourcesDir = CreateTempDirectory(prefix);
        string vgmDir = Path.Combine(resourcesDir, "vgmstream");
        Directory.CreateDirectory(vgmDir);
        File.WriteAllText(Path.Combine(vgmDir, "vgmstream-cli.exe"), "stub");
        return resourcesDir;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }

    private sealed class TempResourcePathProvider(string resourcesFolder) : IResourcePathProvider
    {
        public string ResourcesFolder { get; } = resourcesFolder;
    }

    private sealed class RecordingSoundPlayer(byte[] wavBytes) : IVgmstreamSoundPlayer
    {
        public byte[] WavBytes { get; } = wavBytes;
        public int PlayCount { get; private set; }
        public int StopCount { get; private set; }
        public int DisposeCount { get; private set; }

        public void Play() => PlayCount++;
        public void Stop() => StopCount++;
        public void Dispose() => DisposeCount++;
    }

    private sealed class FakeProcessRunner(
        Func<ExternalProcessRequest, CancellationToken, Task<ExternalProcessResult>> runAsync,
        Func<string, string, IProgress<OperationProgress>, CancellationToken, Task> downloadFileAsync = null) : IExternalProcessRunner
    {
        public Task<ExternalProcessResult> RunAsync(ExternalProcessRequest request, CancellationToken cancellationToken = default) =>
            runAsync(request, cancellationToken);

        public Task<string> DownloadStringAsync(string url, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DownloadFileAsync(
            string url,
            string destinationPath,
            IProgress<OperationProgress> progress = null,
            CancellationToken cancellationToken = default) =>
            downloadFileAsync != null
                ? downloadFileAsync(url, destinationPath, progress, cancellationToken)
                : throw new NotSupportedException();
    }
}
