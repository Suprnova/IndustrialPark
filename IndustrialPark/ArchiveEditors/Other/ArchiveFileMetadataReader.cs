using IndustrialPark.Archives;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

public interface IArchiveFileMetadataReader
{
    Task<long?> TryGetFileSizeAsync(string filePath, CancellationToken cancellationToken = default);
}

public sealed class FileSystemArchiveFileMetadataReader : IArchiveFileMetadataReader
{
    public static FileSystemArchiveFileMetadataReader Instance { get; } = new();

    public Task<long?> TryGetFileSizeAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return Task.FromResult<long?>(null);

        return Task.Run<long?>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!File.Exists(filePath))
                    return null;

                return new FileInfo(filePath).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                return null;
            }
        }, cancellationToken);
    }
}

public static class ArchiveFilesizeStatusHelper
{
    public const string DefaultUnavailableText = "Unavailable";

    public static async Task<string> FormatFilesizeStatusAsync(
        string filePath,
        IArchiveFileMetadataReader metadataReader,
        string fallbackText = DefaultUnavailableText,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadataReader);

        if (string.IsNullOrWhiteSpace(filePath) || string.Equals(filePath, "Empty", StringComparison.Ordinal))
            return string.Empty;

        long? filesizeBytes;
        try
        {
            filesizeBytes = await metadataReader.TryGetFileSizeAsync(filePath, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return fallbackText ?? string.Empty;
        }

        return filesizeBytes.HasValue
            ? ArchiveSizeFormatter.FormatSize(filesizeBytes.Value)
            : (fallbackText ?? string.Empty);
    }
}

public sealed class ArchiveFilesizeStatusUpdater
{
    private readonly IArchiveFileMetadataReader metadataReader;
    private int generation;

    public ArchiveFilesizeStatusUpdater(IArchiveFileMetadataReader metadataReader = null)
    {
        this.metadataReader = metadataReader ?? FileSystemArchiveFileMetadataReader.Instance;
    }

    public int Invalidate() => Interlocked.Increment(ref generation);

    public async Task UpdateAsync(
        Func<string> getCurrentFilePath,
        Func<bool> isDisposedOrDisposing,
        Action<string> setStatusText,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(getCurrentFilePath);
        ArgumentNullException.ThrowIfNull(setStatusText);

        isDisposedOrDisposing ??= () => false;

        int currentGeneration = Interlocked.Increment(ref generation);
        string currentPath = getCurrentFilePath();
        if (string.IsNullOrWhiteSpace(currentPath) || string.Equals(currentPath, "Empty", StringComparison.Ordinal))
        {
            if (!isDisposedOrDisposing())
                setStatusText(string.Empty);
            return;
        }

        try
        {
            string formattedSize = await ArchiveFilesizeStatusHelper.FormatFilesizeStatusAsync(
                currentPath,
                metadataReader,
                cancellationToken: cancellationToken);

            if (isDisposedOrDisposing())
                return;

            if (currentGeneration != Volatile.Read(ref generation))
                return;

            if (!string.Equals(getCurrentFilePath(), currentPath, StringComparison.Ordinal))
                return;

            setStatusText(formattedSize);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (!isDisposedOrDisposing() && currentGeneration == Volatile.Read(ref generation))
                setStatusText(ArchiveFilesizeStatusHelper.DefaultUnavailableText);
        }
    }
}
