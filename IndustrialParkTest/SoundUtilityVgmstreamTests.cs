using IndustrialPark.Archives;
using IndustrialPark.Async;
using IndustrialPark.SoundUtility;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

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

        try
        {
            var runner = new FakeProcessRunner(async (request, ct) =>
            {
                await File.WriteAllBytesAsync(outputPath, [0x52, 0x49, 0x46, 0x46], ct);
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

        try
        {
            using var cts = new CancellationTokenSource();
            var runner = new FakeProcessRunner(async (_, ct) =>
            {
                await File.WriteAllBytesAsync(outputPath, [0x52, 0x49, 0x46, 0x46], ct);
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

        try
        {
            var runner = new FakeProcessRunner(async (_, ct) =>
            {
                await File.WriteAllBytesAsync(outputPath, expectedWav, ct);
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
        }
        finally
        {
            TryDeleteDirectory(tempResources);
            TryDeleteDirectory(tempOutDir);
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

    private sealed class FakeProcessRunner(
        Func<ExternalProcessRequest, CancellationToken, Task<ExternalProcessResult>> runAsync) : IExternalProcessRunner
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
            throw new NotSupportedException();
    }
}
