using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using IndustrialPark.SoundUtility;
using RenderWareFile;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest.Audio;

public class SoundUtilityFfmpegTests
{
    private const string InertTestVersion = "../../../../example-org/example-repo/releases/download/v1/marker.zip#";
    private const string ExpectedPrefix = "https://github.com/GyanD/codexffmpeg/releases/download/";

    [Theory]
    [InlineData("7.1")]
    [InlineData("7.1.1")]
    [InlineData("8.0")]
    [InlineData("7.1.1.2")]
    public void ValidateVersion_And_GetDownloadUri_AcceptValidReleaseVersions(string version)
    {
        var validated = SoundUtility_ffmpeg.ValidateVersion(version);
        Assert.Equal(version, validated);

        var uri = SoundUtility_ffmpeg.GetDownloadUri(version);
        var expectedUrl = $"{ExpectedPrefix}{version}/ffmpeg-{version}-essentials_build.zip";

        Assert.Equal(Uri.UriSchemeHttps, uri.Scheme);
        Assert.Equal("github.com", uri.Host);
        Assert.True(uri.IsDefaultPort);
        Assert.Equal(string.Empty, uri.Query);
        Assert.Equal(string.Empty, uri.Fragment);
        Assert.StartsWith("/GyanD/codexffmpeg/releases/download/", uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(expectedUrl, uri.AbsoluteUri);
        Assert.Equal(expectedUrl, SoundUtility_ffmpeg.ffmpegDownloadUrl(version));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n")]
    [InlineData("7")]
    [InlineData("1.2.3.4.5")]
    [InlineData(".7.1")]
    [InlineData("7.1.")]
    [InlineData("7..1")]
    [InlineData("..")]
    [InlineData(" 7.1")]
    [InlineData("7.1 ")]
    [InlineData("7.1\n")]
    [InlineData("7. 1")]
    [InlineData("v7.1")]
    [InlineData("7.1-beta")]
    [InlineData("7.1/foo")]
    [InlineData("7.1\\foo")]
    [InlineData("7.1?foo=bar")]
    [InlineData("7.1#frag")]
    [InlineData("7.1%2f..")]
    [InlineData("\u0667.\u0661")]
    [InlineData(InertTestVersion)]
    public void ValidateVersion_And_DownloadUrl_RejectInvalidVersions(string invalidVersion)
    {
        Assert.Throws<InvalidDataException>((Action)(() => SoundUtility_ffmpeg.ValidateVersion(invalidVersion)));
        Assert.Throws<InvalidDataException>((Action)(() => SoundUtility_ffmpeg.GetDownloadUri(invalidVersion)));
        Assert.Throws<InvalidDataException>((Action)(() => SoundUtility_ffmpeg.ffmpegDownloadUrl(invalidVersion)));
    }

    [Fact]
    public void ValidateVersion_RejectsOverlongNumericVersion()
    {
        var overlong = "1." + new string('0', SoundUtility_ffmpeg.MaxVersionLength);

        Assert.Throws<InvalidDataException>((Action)(() => SoundUtility_ffmpeg.ValidateVersion(overlong)));
        Assert.Throws<InvalidDataException>((Action)(() => SoundUtility_ffmpeg.GetDownloadUri(overlong)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/GyanD/codexffmpeg/releases/download/7.1/ffmpeg-7.1-essentials_build.zip")]
    [InlineData("http://github.com/GyanD/codexffmpeg/releases/download/7.1/ffmpeg-7.1-essentials_build.zip")]
    [InlineData("https://evil.example/GyanD/codexffmpeg/releases/download/7.1/ffmpeg-7.1-essentials_build.zip")]
    [InlineData("https://github.com.evil.example/GyanD/codexffmpeg/releases/download/7.1/ffmpeg-7.1-essentials_build.zip")]
    [InlineData("https://github.com@evil.example/GyanD/codexffmpeg/releases/download/7.1/ffmpeg-7.1-essentials_build.zip")]
    [InlineData("https://github.com:8443/GyanD/codexffmpeg/releases/download/7.1/ffmpeg-7.1-essentials_build.zip")]
    [InlineData("https://github.com/example-org/example-repo/releases/download/v1/marker.zip")]
    [InlineData("https://github.com/GyanD/codexffmpeg/releases/download/../../../../example-org/example-repo/releases/download/v1/marker.zip#")]
    [InlineData("https://github.com/GyanD/codexffmpeg/releases/download/%2e%2e/%2e%2e/example-org/example-repo/marker.zip")]
    [InlineData("https://github.com/GyanD/codexffmpeg/releases/download/7.1/ffmpeg-7.1-essentials_build.zip?token=123")]
    [InlineData("https://github.com/GyanD/codexffmpeg/releases/download/7.1/ffmpeg-7.1-essentials_build.zip#fragment")]
    [InlineData("https://github.com/GyanD/codexffmpeg/releases/download/7.1\\..\\..\\evil.zip")]
    public void ValidateDownloadUri_RejectsUntrustedOrMalformedUris(string invalidUrl)
    {
        Assert.Throws<InvalidDataException>((Action)(() => SoundUtility_ffmpeg.ValidateDownloadUri(invalidUrl)));
    }

    [Fact]
    public async Task GetLatestVersionAsync_TrimsAndValidatesValidRemoteVersion()
    {
        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("  7.1.1\r\n", Encoding.UTF8, "text/plain")
            }));
        using var httpClient = new HttpClient(handler);
        var runner = new ExternalProcessRunner(httpClient);

        var version = await SoundUtility_ffmpeg.GetLatestVersionAsync(runner, TestContext.Current.CancellationToken);

        Assert.Equal("7.1.1", version);
    }

    [Fact]
    public async Task GetLatestVersionAsync_RejectsMaliciousRemoteVersion()
    {
        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(InertTestVersion, Encoding.UTF8, "text/plain")
            }));
        using var httpClient = new HttpClient(handler);
        var runner = new ExternalProcessRunner(httpClient);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            SoundUtility_ffmpeg.GetLatestVersionAsync(runner, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void UpdateFfmpeg_RejectsMaliciousVersionWithoutDownloadOrModifyingExistingInstall()
    {
        var tempResources = Path.Combine(Path.GetTempPath(), $"ip_ffmpeg_reject_{Guid.NewGuid():N}");
        var existingBinDir = Path.Combine(tempResources, "ffmpeg", "bin");
        var existingExe = Path.Combine(existingBinDir, "ffmpeg.exe");
        var existingVersionFile = Path.Combine(tempResources, "ffmpeg", "version.txt");
        var capturedRequests = new List<Uri>();

        try
        {
            Directory.CreateDirectory(existingBinDir);
            File.WriteAllText(existingExe, "existing-ffmpeg-binary");
            File.WriteAllText(existingVersionFile, "7.0");

            using var handler = new StubHttpMessageHandler((request, _) =>
            {
                capturedRequests.Add(request.RequestUri);
                if (string.Equals(request.RequestUri?.AbsoluteUri, SoundUtility_ffmpeg.ReleaseVersionUrl, StringComparison.Ordinal))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(InertTestVersion, Encoding.UTF8, "text/plain")
                    });
                }

                throw new InvalidOperationException($"Unexpected download request to {request.RequestUri}");
            });
            using var httpClient = new HttpClient(handler);
            var runner = new ExternalProcessRunner(httpClient);
            var prompts = new RecordingPromptService();
            var resources = new TempResourcePathProvider(tempResources);

            var updated = SoundUtility_ffmpeg.UpdateFfmpeg(prompts, resources, runner);

            Assert.False(updated);
            var onlyRequest = Assert.Single(capturedRequests);
            Assert.Equal(SoundUtility_ffmpeg.ReleaseVersionUrl, onlyRequest.AbsoluteUri);
            Assert.DoesNotContain(capturedRequests, uri =>
                !string.Equals(uri.AbsoluteUri, SoundUtility_ffmpeg.ReleaseVersionUrl, StringComparison.Ordinal) &&
                !uri.AbsoluteUri.StartsWith(ExpectedPrefix, StringComparison.Ordinal));

            var errorPrompt = Assert.Single(prompts.Messages);
            Assert.Equal("FFmpeg installation failed", errorPrompt.Title);
            Assert.Equal(ArchivePromptIcon.Error, errorPrompt.Icon);
            Assert.Contains("Invalid FFmpeg version string", errorPrompt.Message);

            Assert.Equal("existing-ffmpeg-binary", File.ReadAllText(existingExe));
            Assert.Equal("7.0", File.ReadAllText(existingVersionFile));
        }
        finally
        {
            if (Directory.Exists(tempResources))
                Directory.Delete(tempResources, recursive: true);
        }
    }

    [Fact]
    public async Task UpdateFfmpegAsync_DownloadsValidReleaseFromExpectedOriginAndWritesValidatedVersion()
    {
        var tempResources = Path.Combine(Path.GetTempPath(), $"ip_ffmpeg_ok_{Guid.NewGuid():N}");
        var capturedRequests = new List<Uri>();
        var zipBytes = CreateFakeFfmpegArchiveBytes("7.1.1", "new-ffmpeg-binary");

        try
        {
            Directory.CreateDirectory(tempResources);

            using var handler = new StubHttpMessageHandler((request, _) =>
            {
                capturedRequests.Add(request.RequestUri);
                if (string.Equals(request.RequestUri?.AbsoluteUri, SoundUtility_ffmpeg.ReleaseVersionUrl, StringComparison.Ordinal))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("7.1.1\n", Encoding.UTF8, "text/plain")
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zipBytes)
                });
            });
            using var httpClient = new HttpClient(handler);
            var runner = new FakeVerifyProcessRunner(new ExternalProcessRunner(httpClient));
            var resources = new TempResourcePathProvider(tempResources);

            await SoundUtility_ffmpeg.UpdateFfmpegAsync(
                progress: null,
                resourcePathProvider: resources,
                processRunner: runner,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(2, capturedRequests.Count);
            Assert.Equal(SoundUtility_ffmpeg.ReleaseVersionUrl, capturedRequests[0].AbsoluteUri);
            Assert.Equal(
                $"{ExpectedPrefix}7.1.1/ffmpeg-7.1.1-essentials_build.zip",
                capturedRequests[1].AbsoluteUri);

            Assert.Equal("new-ffmpeg-binary", File.ReadAllText(Path.Combine(tempResources, "ffmpeg", "bin", "ffmpeg.exe")));
            Assert.Equal("7.1.1", File.ReadAllText(Path.Combine(tempResources, "ffmpeg", "version.txt")));
        }
        finally
        {
            if (Directory.Exists(tempResources))
                Directory.Delete(tempResources, recursive: true);
        }
    }

    private static byte[] CreateFakeFfmpegArchiveBytes(string version, string exeContent)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry($"ffmpeg-{version}-essentials_build/bin/ffmpeg.exe");
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write(exeContent);
        }
        return ms.ToArray();
    }

    private sealed class TempResourcePathProvider(string resourcesFolder) : IResourcePathProvider
    {
        public string ResourcesFolder { get; } = resourcesFolder;
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private sealed class FakeVerifyProcessRunner(IExternalProcessRunner inner) : IExternalProcessRunner
    {
        public Task<ExternalProcessResult> RunAsync(ExternalProcessRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExternalProcessResult(0, "ffmpeg version 7.1.1", string.Empty));

        public Task<string> DownloadStringAsync(string url, CancellationToken cancellationToken = default) =>
            inner.DownloadStringAsync(url, cancellationToken);

        public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default) =>
            inner.DownloadBytesAsync(url, cancellationToken);

        public Task DownloadFileAsync(
            string url,
            string destinationPath,
            IProgress<OperationProgress> progress = null,
            CancellationToken cancellationToken = default) =>
            inner.DownloadFileAsync(url, destinationPath, progress, cancellationToken);
    }

    private sealed class RecordingPromptService : IArchivePromptService
    {
        public List<ArchivePromptMessage> Messages { get; } = [];

        public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None) =>
            Messages.Add(new ArchivePromptMessage(message, title, icon));

        public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question) => false;

        public ArchiveHeaderEditResult? PromptEditArchiveHeader(
            Platform currentPlatform,
            GameVersion currentGame,
            int currentCreatedDate,
            string currentCreatedDateString) => null;

        public byte[] PromptChangeRenderWareVersion(
            string assetName,
            byte[] data,
            ref RWVersion? targetVersion,
            ref bool rememberForAll) => data;
    }
}
