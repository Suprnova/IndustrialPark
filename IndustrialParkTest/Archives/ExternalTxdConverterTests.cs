using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest.Archives;

public class ExternalTxdConverterTests
{
    [Fact]
    public void ExternalTxdConverter_ImplementsIDisposable_AndHoldsNoProcessField()
    {
        Assert.True(typeof(IDisposable).IsAssignableFrom(typeof(ExternalTxdConverter)));

        var processFields = typeof(ExternalTxdConverter)
            .GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => f.FieldType == typeof(Process))
            .ToArray();

        Assert.Empty(processFields);
    }

    [Fact]
    public void Convert_Sync_RoutesThroughProcessRunner_WritesIni_AndThrowsIOExceptionOnNonZeroExitCode()
    {
        string tempResources = CreateTempDirectory("ip_txd_sync");
        try
        {
            ExternalProcessRequest capturedRequest = null;
            var runner = new FakeProcessRunner((request, _) =>
            {
                capturedRequest = request;
                return Task.FromResult(new ExternalProcessResult(4, string.Empty, "  invalid txd raster  \r\n"));
            });

            using var converter = new ExternalTxdConverter(() => tempResources, runner);

            var ex = Assert.Throws<IOException>(() => converter.Convert(compress: true, generateMipmaps: true, waitMilliseconds: 15000));

            Assert.Equal("Texture conversion failed with exit code 4: invalid txd raster", ex.Message);
            Assert.NotNull(capturedRequest);
            Assert.Equal(Path.Combine(converter.TxdGenFolder, "txdgen.exe"), capturedRequest.FileName);
            Assert.Equal(converter.TxdGenFolder, capturedRequest.WorkingDirectory);
            Assert.Equal(TimeSpan.FromMilliseconds(15000), capturedRequest.Timeout);
            Assert.True(File.Exists(Path.Combine(converter.TxdGenFolder, "txdgen.ini")));
            string ini = File.ReadAllText(Path.Combine(converter.TxdGenFolder, "txdgen.ini"));
            Assert.Contains("compressTextures=true", ini);
            Assert.Contains("generateMipmaps=true", ini);
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    [Fact]
    public async Task ConvertAsync_RoutesThroughProcessRunner_AndThrowsIOExceptionOnNonZeroExitCode()
    {
        string tempResources = CreateTempDirectory("ip_txd_async");
        try
        {
            var runner = new FakeProcessRunner((_, _) =>
                Task.FromResult(new ExternalProcessResult(9, string.Empty, "  corrupt input  ")));

            using var converter = new ExternalTxdConverter(() => tempResources, runner);

            var ex = await Assert.ThrowsAsync<IOException>(() =>
                converter.ConvertAsync(waitMilliseconds: 12000, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal("Texture conversion failed with exit code 9: corrupt input", ex.Message);
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    [Fact]
    public async Task Close_CancelsActiveAsyncConversion_WithoutAcquiringConverterLock()
    {
        string tempResources = CreateTempDirectory("ip_txd_close_async");
        try
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var runner = new FakeProcessRunner(async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return new ExternalProcessResult(0, string.Empty, string.Empty);
            });

            using var converter = new ExternalTxdConverter(() => tempResources, runner);

            Task conversionTask = converter.ConvertAsync(cancellationToken: TestContext.Current.CancellationToken);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // ConverterLock is held by ConvertAsync; Close() must return immediately without deadlocking.
            Assert.Equal(0, converter.ConverterLock.CurrentCount);
            converter.Close();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                conversionTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.Equal(1, converter.ConverterLock.CurrentCount);
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    [Fact]
    public async Task Close_CancelsActiveSyncConversion_WithoutDeadlocking()
    {
        string tempResources = CreateTempDirectory("ip_txd_close_sync");
        try
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var runner = new FakeProcessRunner(async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return new ExternalProcessResult(0, string.Empty, string.Empty);
            });

            using var converter = new ExternalTxdConverter(() => tempResources, runner);

            Task syncTask = Task.Run(() => converter.Convert(), TestContext.Current.CancellationToken);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.Equal(0, converter.ConverterLock.CurrentCount);
            converter.Close();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                syncTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.Equal(1, converter.ConverterLock.CurrentCount);
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    [Fact]
    public async Task Dispose_CancelsActiveAsyncConversion_WithoutAcquiringConverterLock()
    {
        string tempResources = CreateTempDirectory("ip_txd_dispose_async");
        try
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var runner = new FakeProcessRunner(async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return new ExternalProcessResult(0, string.Empty, string.Empty);
            });

            var converter = new ExternalTxdConverter(() => tempResources, runner);

            Task conversionTask = converter.ConvertAsync(cancellationToken: TestContext.Current.CancellationToken);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.Equal(0, converter.ConverterLock.CurrentCount);
            converter.Dispose();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                conversionTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.Equal(1, converter.ConverterLock.CurrentCount);
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    [Fact]
    public void Close_And_Dispose_AreIdempotent_AndNeverThrow()
    {
        string tempResources = CreateTempDirectory("ip_txd_idempotent");
        try
        {
            var converter = new ExternalTxdConverter(() => tempResources, new FakeProcessRunner((_, _) =>
                Task.FromResult(new ExternalProcessResult(0, string.Empty, string.Empty))));

            // Repeated Close before Initialize
            converter.Close();
            converter.Close();

            // Re-initialize and close repeatedly
            converter.Initialize();
            converter.Close();
            converter.Close();

            // Repeated Dispose and Close after Dispose
            converter.Dispose();
            converter.Dispose();
            converter.Close();
            converter.Initialize();
            converter.CheckProcessState();
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    [Fact]
    public async Task CheckProcessState_IsSafeAcrossUninitializedActiveFailedTimedOutAndClosedStates()
    {
        string tempResources = CreateTempDirectory("ip_txd_state");
        try
        {
            var activeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseActive = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int mode = 0;

            var runner = new FakeProcessRunner(async (_, ct) =>
            {
                if (mode == 0)
                {
                    activeStarted.TrySetResult();
                    await releaseActive.Task.WaitAsync(ct);
                    return new ExternalProcessResult(0, string.Empty, string.Empty);
                }
                if (mode == 1)
                {
                    return new ExternalProcessResult(3, string.Empty, "decode error");
                }

                throw new TimeoutException("Process timed out.");
            });

            using var converter = new ExternalTxdConverter(() => tempResources, runner);

            // 1. Uninitialized state: must not throw NullReferenceException.
            converter.CheckProcessState();

            // 2. Active state: must not throw NullReferenceException or InvalidOperationException.
            Task activeRun = converter.ConvertAsync(cancellationToken: TestContext.Current.CancellationToken);
            await activeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            converter.CheckProcessState();
            releaseActive.TrySetResult();
            await activeRun;

            // Succeeded state: must not throw.
            converter.CheckProcessState();

            // 3. Failed state: CheckProcessState surfaces IOException until cleared by Initialize/Close.
            mode = 1;
            await Assert.ThrowsAsync<IOException>(() =>
                converter.ConvertAsync(cancellationToken: TestContext.Current.CancellationToken));
            var failedStateEx = Assert.Throws<IOException>(() => converter.CheckProcessState());
            Assert.Contains("3", failedStateEx.Message);
            Assert.Contains("decode error", failedStateEx.Message);

            converter.Initialize();
            converter.CheckProcessState();

            // 4. Timed-out state: CheckProcessState surfaces TimeoutException until cleared by Close.
            mode = 2;
            await Assert.ThrowsAsync<TimeoutException>(() =>
                converter.ConvertAsync(cancellationToken: TestContext.Current.CancellationToken));
            Assert.Throws<TimeoutException>(() => converter.CheckProcessState());

            // 5. Closed state: must not throw.
            converter.Close();
            converter.CheckProcessState();
        }
        finally
        {
            TryDeleteDirectory(tempResources);
        }
    }

    private static string CreateTempDirectory(string prefix)
    {
        string path = Path.Combine(Path.GetTempPath(), $"{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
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
