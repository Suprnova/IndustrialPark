using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed record RawAssetFileLoadEntry(string FilePath, byte[] Data);

public sealed record RawAssetFileLoadError(string FilePath, Exception Error);

public sealed record RawAssetFileLoadResult(
    IReadOnlyList<RawAssetFileLoadEntry> LoadedFiles,
    IReadOnlyList<RawAssetFileLoadError> Errors);

public interface IRawAssetFileLoader
{
    Task<byte[]> ReadAllBytesAsync(string filePath, CancellationToken cancellationToken = default);
}

public sealed class FileSystemRawAssetFileLoader : IRawAssetFileLoader
{
    public static FileSystemRawAssetFileLoader Instance { get; } = new();

    public Task<byte[]> ReadAllBytesAsync(string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return File.ReadAllBytesAsync(filePath, cancellationToken);
    }
}

public static class RawAssetFileLoaderHelper
{
    public static async Task<RawAssetFileLoadResult> LoadFilesAsync(
        IEnumerable<string> filePaths,
        IRawAssetFileLoader loader,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        ArgumentNullException.ThrowIfNull(loader);

        var loadedFiles = new List<RawAssetFileLoadEntry>();
        var errors = new List<RawAssetFileLoadError>();

        foreach (string filePath in filePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                byte[] data = await loader.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
                loadedFiles.Add(new RawAssetFileLoadEntry(filePath, data));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add(new RawAssetFileLoadError(filePath, ex));
            }
        }

        return new RawAssetFileLoadResult(loadedFiles, errors);
    }
}
