using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Other.Async;

public sealed class ExternalProcessRunner : IExternalProcessRunner
{
    private static readonly HttpClient SharedHttpClient = new();

    public static ExternalProcessRunner Default { get; } = new(SharedHttpClient);

    private readonly HttpClient httpClient;

    public ExternalProcessRunner(HttpClient httpClient = null)
    {
        this.httpClient = httpClient ?? SharedHttpClient;
    }

    public async Task<ExternalProcessResult> RunAsync(
        ExternalProcessRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.FileName))
            throw new ArgumentException("Process FileName must not be empty.", nameof(request));

        if (request.Timeout.HasValue && request.Timeout.Value <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(request), "Process timeout must be positive.");

        cancellationToken.ThrowIfCancellationRequested();

        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = request.FileName,
            WorkingDirectory = request.WorkingDirectory ?? string.Empty,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = request.CaptureOutput,
            RedirectStandardError = request.CaptureOutput,
        };

        if (request.Arguments != null && request.Arguments.Count > 0)
        {
            foreach (string arg in request.Arguments)
                process.StartInfo.ArgumentList.Add(arg);
        }
        else if (!string.IsNullOrEmpty(request.RawArguments))
        {
            process.StartInfo.Arguments = request.RawArguments;
        }

        if (!process.Start())
            throw new InvalidOperationException($"Unable to start process '{request.FileName}'.");

        Task<string> stdoutTask = request.CaptureOutput
            ? process.StandardOutput.ReadToEndAsync()
            : Task.FromResult(string.Empty);
        Task<string> stderrTask = request.CaptureOutput
            ? process.StandardError.ReadToEndAsync()
            : Task.FromResult(string.Empty);

        using var timeoutCts = request.Timeout.HasValue
            ? new CancellationTokenSource(request.Timeout.Value)
            : null;
        using var linkedCts = timeoutCts != null
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token)
            : null;

        CancellationToken waitToken = linkedCts?.Token ?? cancellationToken;

        try
        {
            await process.WaitForExitAsync(waitToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await TerminateProcessTreeAsync(process).ConfigureAwait(false);
            await DrainOutputQuietlyAsync(stdoutTask, stderrTask).ConfigureAwait(false);

            if (!cancellationToken.IsCancellationRequested && timeoutCts != null && timeoutCts.IsCancellationRequested)
                throw new TimeoutException($"Process '{request.FileName}' timed out after {request.Timeout.Value}.");

            throw new OperationCanceledException(cancellationToken);
        }

        string stdout = await stdoutTask.ConfigureAwait(false);
        string stderr = await stderrTask.ConfigureAwait(false);

        return new ExternalProcessResult(process.ExitCode, stdout, stderr);
    }

    public async Task<string> DownloadStringAsync(string url, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url))
            throw new ArgumentException("Download URL must not be empty.", nameof(url));

        using var response = await httpClient
            .GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url))
            throw new ArgumentException("Download URL must not be empty.", nameof(url));

        using var response = await httpClient
            .GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DownloadFileAsync(
        string url,
        string destinationPath,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url))
            throw new ArgumentException("Download URL must not be empty.", nameof(url));
        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("Destination path must not be empty.", nameof(destinationPath));

        string directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string fileName = Path.GetFileName(destinationPath);
        string tempPath = $"{destinationPath}.{Guid.NewGuid():N}.tmp";
        bool completed = false;

        try
        {
            using var response = await httpClient
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            long? contentLength = response.Content.Headers.ContentLength;
            int totalUnits = contentLength is > 0
                ? (int)Math.Min(contentLength.Value, int.MaxValue)
                : 0;

            await using var responseStream = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);

            await using (var fileStream = new FileStream(
                tempPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true))
            {
                byte[] buffer = new byte[81920];
                long totalRead = 0;
                int bytesRead;

                while ((bytesRead = await responseStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    totalRead += bytesRead;

                    if (progress != null)
                    {
                        if (totalUnits > 0)
                        {
                            int completedUnits = (int)Math.Min(totalRead, totalUnits);
                            progress.Report(OperationProgress.Create(completedUnits, totalUnits, $"Downloading {fileName}..."));
                        }
                        else
                        {
                            progress.Report(OperationProgress.Indeterminate($"Downloading {fileName}..."));
                        }
                    }
                }

                await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(tempPath, destinationPath, overwrite: true);
            completed = true;
        }
        finally
        {
            if (!completed)
                TryDeleteFile(tempPath);
        }
    }

    private static async Task TerminateProcessTreeAsync(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        catch (Win32Exception)
        {
        }

        try
        {
            using var killWaitCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(killWaitCts.Token).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private static async Task DrainOutputQuietlyAsync(Task<string> stdoutTask, Task<string> stderrTask)
    {
        try
        {
            await Task.WhenAll(stdoutTask, stderrTask).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }
}
