using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Other.Updating
{
    /// <summary>
    /// Downloads and extracts ZIP archives atomically into a target directory using
    /// per-destination serialization, unique temp/staging paths, Zip-Slip validation,
    /// cancellable per-entry extraction, and sibling backup/rollback swaps.
    /// </summary>
    internal sealed class AtomicArchiveInstaller
    {
        private const int CopyBufferSize = 81920;

        private static readonly StringComparer PathComparer =
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        private static readonly StringComparison PathComparison =
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        internal static AtomicArchiveInstaller Default { get; } = new();

        private readonly ConcurrentDictionary<string, SemaphoreSlim> destinationLocks = new(PathComparer);

        internal Task<bool> DownloadAndInstallAsync(
            string zipUrl,
            string destZipPath,
            string destFolder,
            string downloadName,
            Func<string, string, CancellationToken, Task> downloadToFileAsync,
            Action<string> showMessage = null,
            Action<string> showError = null,
            Action<string> deleteTempFile = null,
            CancellationToken cancellationToken = default,
            Action<ZipArchiveEntry, int> onBeforeExtractEntry = null,
            Action<string, string> moveDirectory = null)
        {
            ArgumentNullException.ThrowIfNull(downloadToFileAsync);

            if (string.IsNullOrWhiteSpace(destFolder))
                throw new ArgumentException("Destination folder must not be null or whitespace.", nameof(destFolder));

            return DownloadAndInstallCoreAsync(
                zipUrl,
                destZipPath,
                destFolder,
                downloadName,
                downloadToFileAsync,
                showMessage,
                showError,
                deleteTempFile,
                cancellationToken,
                onBeforeExtractEntry,
                moveDirectory);
        }

        private async Task<bool> DownloadAndInstallCoreAsync(
            string zipUrl,
            string destZipPath,
            string destFolder,
            string downloadName,
            Func<string, string, CancellationToken, Task> downloadToFileAsync,
            Action<string> showMessage,
            Action<string> showError,
            Action<string> deleteTempFile,
            CancellationToken cancellationToken,
            Action<ZipArchiveEntry, int> onBeforeExtractEntry,
            Action<string, string> moveDirectory)
        {
            if (cancellationToken.IsCancellationRequested)
                return false;

            string normalizedDestFolder = NormalizeDirectoryPath(destFolder);
            string destParentDir = Path.GetDirectoryName(normalizedDestFolder);
            string destFolderName = Path.GetFileName(normalizedDestFolder);
            if (string.IsNullOrEmpty(destParentDir) || string.IsNullOrEmpty(destFolderName))
                throw new ArgumentException("Destination folder must have a valid parent directory and name.", nameof(destFolder));

            SemaphoreSlim destinationLock = destinationLocks.GetOrAdd(normalizedDestFolder, _ => new SemaphoreSlim(1, 1));

            try
            {
                await destinationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }

            string tempZipPath = BuildUniqueTempZipPath(destZipPath, destParentDir, destFolderName);
            string stagingDir = Path.Combine(destParentDir, $".{destFolderName}.staging-{Guid.NewGuid():N}");
            string backupDir = Path.Combine(destParentDir, $".{destFolderName}.backup-{Guid.NewGuid():N}");

            try
            {
                if (cancellationToken.IsCancellationRequested)
                    return false;

                showMessage?.Invoke(
                    "Will begin download of " + downloadName + " from GitHub to " + destFolder +
                    ". Please wait as this might take a while. Any previously existing files in the folder will be overwritten.");

                string tempZipParentDir = Path.GetDirectoryName(tempZipPath);
                if (!string.IsNullOrEmpty(tempZipParentDir))
                    Directory.CreateDirectory(tempZipParentDir);
                Directory.CreateDirectory(destParentDir);

                await downloadToFileAsync(zipUrl, tempZipPath, cancellationToken).ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();

                await Task.Run(
                    () => ExtractArchiveToStaging(tempZipPath, stagingDir, cancellationToken, onBeforeExtractEntry),
                    cancellationToken).ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();

                SwapStagingIntoPlace(stagingDir, normalizedDestFolder, backupDir, moveDirectory ?? Directory.Move);

                if (!cancellationToken.IsCancellationRequested)
                    showMessage?.Invoke("Downloaded " + downloadName + " from " + zipUrl + " to " + destFolder);

                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                if (!cancellationToken.IsCancellationRequested)
                    showError?.Invoke("Failed to download:\n" + ex.Message);
                return false;
            }
            finally
            {
                AppUpdateProcessCoordinator.TryDeleteFile(tempZipPath, deleteTempFile);
                TryDeleteDirectory(stagingDir);
                if (Directory.Exists(normalizedDestFolder))
                    TryDeleteDirectory(backupDir);
                destinationLock.Release();
            }
        }

        internal static void ExtractArchiveToStaging(
            string zipPath,
            string stagingDir,
            CancellationToken cancellationToken,
            Action<ZipArchiveEntry, int> onBeforeExtractEntry = null)
        {
            Directory.CreateDirectory(stagingDir);
            string fullStagingRootTrimmed = NormalizeDirectoryPath(stagingDir);
            string fullStagingRootWithSep = fullStagingRootTrimmed + Path.DirectorySeparatorChar;
            var createdDirs = new HashSet<string>(PathComparer) { fullStagingRootTrimmed };

            using ZipArchive archive = ZipFile.OpenRead(zipPath);
            byte[] copyBuffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
            try
            {
                int entryIndex = 0;
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    onBeforeExtractEntry?.Invoke(entry, entryIndex++);

                    string destinationPath = ResolveSafeEntryPath(entry.FullName, fullStagingRootTrimmed, fullStagingRootWithSep);

                    bool isDirectoryEntry =
                        string.IsNullOrEmpty(entry.Name) ||
                        entry.FullName.EndsWith('/') ||
                        entry.FullName.EndsWith('\\');

                    if (isDirectoryEntry)
                    {
                        string normalizedDir = destinationPath.TrimEnd('/', '\\');
                        if (!string.IsNullOrEmpty(normalizedDir) && createdDirs.Add(normalizedDir))
                            Directory.CreateDirectory(normalizedDir);
                        continue;
                    }

                    string entryDirectory = Path.GetDirectoryName(destinationPath)?.TrimEnd('/', '\\');
                    if (!string.IsNullOrEmpty(entryDirectory) && createdDirs.Add(entryDirectory))
                        Directory.CreateDirectory(entryDirectory);

                    using Stream source = entry.Open();
                    using FileStream destination = new(
                        destinationPath,
                        FileMode.Create,
                        FileAccess.Write,
                        FileShare.None,
                        bufferSize: 0,
                        FileOptions.SequentialScan);
                    CopyStreamWithCancellation(source, destination, copyBuffer, cancellationToken);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(copyBuffer);
            }
        }

        internal static string ResolveSafeEntryPath(
            string entryFullName,
            string fullStagingRootTrimmed,
            string fullStagingRootWithSep)
        {
            if (string.IsNullOrEmpty(entryFullName))
                throw new InvalidDataException("Archive contains an entry with an empty path.");

            if (entryFullName.StartsWith('/') || entryFullName.StartsWith('\\'))
                throw new InvalidDataException($"Archive entry '{entryFullName}' uses a rooted path.");

            string normalizedEntry = entryFullName
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);

            if (Path.IsPathRooted(normalizedEntry) ||
                (normalizedEntry.Length >= 2 && normalizedEntry[1] == ':'))
            {
                throw new InvalidDataException($"Archive entry '{entryFullName}' uses a rooted path.");
            }

            string combined = Path.GetFullPath(Path.Combine(fullStagingRootTrimmed, normalizedEntry));
            string combinedTrimmed = combined.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            bool isRootDir = string.Equals(combinedTrimmed, fullStagingRootTrimmed, PathComparison);
            bool isInsideRoot = combined.StartsWith(fullStagingRootWithSep, PathComparison);

            if (!isInsideRoot && !isRootDir)
                throw new InvalidDataException($"Archive entry '{entryFullName}' resolves outside the destination directory.");

            return combined;
        }

        private static void CopyStreamWithCancellation(Stream source, Stream destination, byte[] buffer, CancellationToken cancellationToken)
        {
            int bytesRead;
            while ((bytesRead = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                destination.Write(buffer, 0, bytesRead);
            }
        }

        private static void SwapStagingIntoPlace(
            string stagingDir,
            string destFolder,
            string backupDir,
            Action<string, string> moveDirectory)
        {
            bool movedLiveToBackup = false;
            if (Directory.Exists(destFolder))
            {
                moveDirectory(destFolder, backupDir);
                movedLiveToBackup = true;
            }

            try
            {
                moveDirectory(stagingDir, destFolder);
            }
            catch
            {
                if (movedLiveToBackup && Directory.Exists(backupDir) && !Directory.Exists(destFolder))
                {
                    try
                    {
                        moveDirectory(backupDir, destFolder);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Preserve original swap failure if rollback also fails.
                    }
                }

                throw;
            }
        }

        private static string BuildUniqueTempZipPath(string destZipPath, string destParentDir, string destFolderName)
        {
            string tempParentDir = destParentDir;
            string baseName = destFolderName;
            string extension = ".zip";

            if (!string.IsNullOrWhiteSpace(destZipPath))
            {
                string fullZipPath = Path.GetFullPath(destZipPath);
                string configuredParent = Path.GetDirectoryName(fullZipPath);
                if (!string.IsNullOrEmpty(configuredParent))
                    tempParentDir = configuredParent;

                string configuredBase = Path.GetFileNameWithoutExtension(fullZipPath);
                if (!string.IsNullOrEmpty(configuredBase))
                    baseName = configuredBase;

                string configuredExt = Path.GetExtension(fullZipPath);
                if (!string.IsNullOrEmpty(configuredExt))
                    extension = configuredExt;
            }

            return Path.Combine(tempParentDir, $"{baseName}.{Guid.NewGuid():N}{extension}");
        }

        private static string NormalizeDirectoryPath(string path) =>
            Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        internal static bool TryDeleteDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return true;

            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
