using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Other.Async;

public sealed record ExternalProcessRequest(
    string FileName,
    IReadOnlyList<string> Arguments = null,
    string RawArguments = null,
    string WorkingDirectory = null,
    TimeSpan? Timeout = null,
    bool CaptureOutput = true);

public sealed record ExternalProcessResult(
    int ExitCode,
    string StandardOutput,
    string StandardError);

public interface IExternalProcessRunner
{
    Task<ExternalProcessResult> RunAsync(
        ExternalProcessRequest request,
        CancellationToken cancellationToken = default);

    Task<string> DownloadStringAsync(
        string url,
        CancellationToken cancellationToken = default);

    Task<byte[]> DownloadBytesAsync(
        string url,
        CancellationToken cancellationToken = default);

    Task DownloadFileAsync(
        string url,
        string destinationPath,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default);
}
