using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest.Infrastructure;

public class ExternalProcessRunnerTests
{
    private static ExternalProcessRequest CreateShellRequest(
        string windowsCommand,
        string unixCommand,
        TimeSpan? timeout = null)
    {
        if (OperatingSystem.IsWindows())
        {
            return new ExternalProcessRequest(
                FileName: "cmd.exe",
                Arguments: ["/c", windowsCommand],
                Timeout: timeout);
        }

        return new ExternalProcessRequest(
            FileName: "/bin/sh",
            Arguments: ["-c", unixCommand],
            Timeout: timeout);
    }

    [Fact]
    public async Task RunAsync_CapturesExitCodeAndStandardOutput()
    {
        var runner = new ExternalProcessRunner();
        var request = CreateShellRequest(
            windowsCommand: "echo hello-world",
            unixCommand: "echo hello-world");

        ExternalProcessResult result = await runner.RunAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("hello-world", result.StandardOutput);
    }

    [Fact]
    public async Task RunAsync_CapturesNonZeroExitCodeAndStandardError()
    {
        var runner = new ExternalProcessRunner();
        var request = CreateShellRequest(
            windowsCommand: "echo failure-detail 1>&2 & exit /b 5",
            unixCommand: "echo failure-detail 1>&2; exit 5");

        ExternalProcessResult result = await runner.RunAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(5, result.ExitCode);
        Assert.Contains("failure-detail", result.StandardError);
    }

    [Fact]
    public async Task RunAsync_CancelsAndTerminatesLongRunningProcess()
    {
        var runner = new ExternalProcessRunner();
        var request = CreateShellRequest(
            windowsCommand: "ping -n 30 127.0.0.1 > nul",
            unixCommand: "sleep 30");

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            runner.RunAsync(request, cts.Token));
    }

    [Fact]
    public async Task RunAsync_ThrowsTimeoutExceptionWhenProcessExceedsTimeout()
    {
        var runner = new ExternalProcessRunner();
        var request = CreateShellRequest(
            windowsCommand: "ping -n 30 127.0.0.1 > nul",
            unixCommand: "sleep 30",
            timeout: TimeSpan.FromMilliseconds(150));

        await Assert.ThrowsAsync<TimeoutException>(() =>
            runner.RunAsync(request, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DownloadStringAndBytesAsync_ReturnMockedHttpPayload()
    {
        const string expectedText = "release-v1.2.3";
        byte[] expectedBytes = Encoding.UTF8.GetBytes(expectedText);

        using var handler = new StubHttpMessageHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(expectedBytes)
            };
            return Task.FromResult(response);
        });
        using var httpClient = new HttpClient(handler);
        var runner = new ExternalProcessRunner(httpClient);

        string text = await runner.DownloadStringAsync("https://example.test/version", TestContext.Current.CancellationToken);
        byte[] bytes = await runner.DownloadBytesAsync("https://example.test/version", TestContext.Current.CancellationToken);

        Assert.Equal(expectedText, text);
        Assert.Equal(expectedBytes, bytes);
    }

    [Fact]
    public async Task DownloadFileAsync_WritesPayloadAndReportsProgress()
    {
        byte[] payload = new byte[128 * 1024];
        for (int i = 0; i < payload.Length; i++)
            payload[i] = (byte)(i % 251);

        using var handler = new StubHttpMessageHandler((_, _) =>
        {
            var content = new ByteArrayContent(payload);
            content.Headers.ContentLength = payload.Length;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        using var httpClient = new HttpClient(handler);
        var runner = new ExternalProcessRunner(httpClient);

        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_dl_test_{Guid.NewGuid():N}");
        string destination = Path.Combine(tempDir, "archive.bin");
        var reports = new List<OperationProgress>();
        var progress = new SynchronousProgress<OperationProgress>(p => reports.Add(p));

        try
        {
            await runner.DownloadFileAsync("https://example.test/archive.bin", destination, progress, TestContext.Current.CancellationToken);

            Assert.True(File.Exists(destination));
            byte[] written = await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken);
            Assert.Equal(payload, written);
            Assert.NotEmpty(reports);
            Assert.Equal(payload.Length, reports[^1].Completed);
            Assert.Equal(payload.Length, reports[^1].Total);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadFileAsync_DeletesPartialFileOnCancellation()
    {
        using var cts = new CancellationTokenSource();
        using var handler = new StubHttpMessageHandler((_, ct) =>
        {
            var stream = new CancelingReadStream(cts);
            var content = new StreamContent(stream);
            content.Headers.ContentLength = 1024 * 1024;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        using var httpClient = new HttpClient(handler);
        var runner = new ExternalProcessRunner(httpClient);

        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_dl_cancel_{Guid.NewGuid():N}");
        string destination = Path.Combine(tempDir, "partial.bin");

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                runner.DownloadFileAsync("https://example.test/partial.bin", destination, cancellationToken: cts.Token));

            Assert.False(File.Exists(destination));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadFileAsync_PreservesExistingFileOnHttpError()
    {
        byte[] existingContent = Encoding.UTF8.GetBytes("original-file-content");

        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        using var httpClient = new HttpClient(handler);
        var runner = new ExternalProcessRunner(httpClient);

        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_dl_http_err_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string destination = Path.Combine(tempDir, "existing.bin");
        await File.WriteAllBytesAsync(destination, existingContent, TestContext.Current.CancellationToken);

        try
        {
            await Assert.ThrowsAsync<HttpRequestException>(() =>
                runner.DownloadFileAsync("https://example.test/existing.bin", destination, cancellationToken: TestContext.Current.CancellationToken));

            Assert.True(File.Exists(destination));
            byte[] actual = await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken);
            Assert.Equal(existingContent, actual);
            Assert.Equal([destination], Directory.GetFiles(tempDir));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadFileAsync_PreservesExistingFileOnMidStreamIOException()
    {
        byte[] existingContent = Encoding.UTF8.GetBytes("original-file-content");

        using var handler = new StubHttpMessageHandler((_, _) =>
        {
            var stream = new FailingReadStream();
            var content = new StreamContent(stream);
            content.Headers.ContentLength = 1024;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        using var httpClient = new HttpClient(handler);
        var runner = new ExternalProcessRunner(httpClient);

        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_dl_io_err_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string destination = Path.Combine(tempDir, "existing.bin");
        await File.WriteAllBytesAsync(destination, existingContent, TestContext.Current.CancellationToken);

        try
        {
            await Assert.ThrowsAsync<IOException>(() =>
                runner.DownloadFileAsync("https://example.test/existing.bin", destination, cancellationToken: TestContext.Current.CancellationToken));

            Assert.True(File.Exists(destination));
            byte[] actual = await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken);
            Assert.Equal(existingContent, actual);
            Assert.Equal([destination], Directory.GetFiles(tempDir));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadFileAsync_PreservesExistingFileOnCancellation()
    {
        byte[] existingContent = Encoding.UTF8.GetBytes("original-file-content");

        using var cts = new CancellationTokenSource();
        using var handler = new StubHttpMessageHandler((_, _) =>
        {
            var stream = new CancelingReadStream(cts);
            var content = new StreamContent(stream);
            content.Headers.ContentLength = 1024 * 1024;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        using var httpClient = new HttpClient(handler);
        var runner = new ExternalProcessRunner(httpClient);

        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_dl_cancel_existing_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string destination = Path.Combine(tempDir, "existing.bin");
        await File.WriteAllBytesAsync(destination, existingContent, TestContext.Current.CancellationToken);

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                runner.DownloadFileAsync("https://example.test/existing.bin", destination, cancellationToken: cts.Token));

            Assert.True(File.Exists(destination));
            byte[] actual = await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken);
            Assert.Equal(existingContent, actual);
            Assert.Equal([destination], Directory.GetFiles(tempDir));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadFileAsync_OverwritesExistingFileOnSuccessAndLeavesNoTempFiles()
    {
        byte[] existingContent = Encoding.UTF8.GetBytes("original-file-content");
        byte[] newPayload = Encoding.UTF8.GetBytes("replacement-payload-with-new-data");

        using var handler = new StubHttpMessageHandler((_, _) =>
        {
            var content = new ByteArrayContent(newPayload);
            content.Headers.ContentLength = newPayload.Length;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        using var httpClient = new HttpClient(handler);
        var runner = new ExternalProcessRunner(httpClient);

        string tempDir = Path.Combine(Path.GetTempPath(), $"ip_dl_overwrite_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string destination = Path.Combine(tempDir, "existing.bin");
        await File.WriteAllBytesAsync(destination, existingContent, TestContext.Current.CancellationToken);

        var reports = new List<OperationProgress>();
        var progress = new SynchronousProgress<OperationProgress>(p => reports.Add(p));

        try
        {
            await runner.DownloadFileAsync("https://example.test/existing.bin", destination, progress, TestContext.Current.CancellationToken);

            Assert.True(File.Exists(destination));
            byte[] actual = await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken);
            Assert.Equal(newPayload, actual);
            Assert.Equal([destination], Directory.GetFiles(tempDir));
            Assert.NotEmpty(reports);
            Assert.All(reports, report => Assert.Equal("Downloading existing.bin...", report.Status));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private sealed class FailingReadStream : Stream
    {
        private int readCalls;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref readCalls) == 1)
            {
                int count = Math.Min(16, buffer.Length);
                buffer.Span[..count].Fill(0xCD);
                return ValueTask.FromResult(count);
            }

            throw new IOException("Simulated mid-stream read failure.");
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class CancelingReadStream(CancellationTokenSource cts) : Stream
    {
        private int readCalls;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref readCalls) == 1)
            {
                buffer.Span[..Math.Min(16, buffer.Length)].Fill(0xAB);
                return ValueTask.FromResult(Math.Min(16, buffer.Length));
            }

            cts.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(0);
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
