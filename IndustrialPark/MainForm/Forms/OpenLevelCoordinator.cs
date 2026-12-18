using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark
{
    internal enum OpenLevelDiscoveryStatus
    {
        Completed,
        Canceled,
        Stale,
        AccessDenied,
        IoError,
        DirectoryNotFound,
    }

    internal enum OpenLevelCheckTransition
    {
        None,
        Checking,
        Unchecking,
    }

    internal sealed record OpenLevelLocalizationEntry(
        string FilePath,
        string ImageKey);

    internal sealed record OpenLevelDiscoveryResult(
        long Generation,
        OpenLevelDiscoveryStatus Status,
        string HipPath,
        string HopPath,
        string BootHipPath,
        IReadOnlyList<OpenLevelLocalizationEntry> LocalizationEntries,
        string ErrorMessage = null)
    {
        public bool IsApplicable =>
            Status != OpenLevelDiscoveryStatus.Canceled &&
            Status != OpenLevelDiscoveryStatus.Stale;

        public bool HasWarning =>
            Status is OpenLevelDiscoveryStatus.AccessDenied
                or OpenLevelDiscoveryStatus.IoError
                or OpenLevelDiscoveryStatus.DirectoryNotFound;
    }

    internal readonly record struct OpenLevelImportSelection(
        bool HipChecked,
        string HipPath,
        bool HopChecked,
        string HopPath,
        bool BootChecked,
        string BootPath,
        IReadOnlyList<string> CheckedLocalizationPaths);

    internal sealed class OpenLevelCoordinator : IDisposable
    {
        private readonly Func<string, bool> fileExists;
        private readonly Func<string, bool> directoryExists;
        private readonly Func<string, string[]> getFiles;
        private readonly object scanLock = new();

        private long generation;
        private CancellationTokenSource activeScanCts;
        private bool lastInvalidationWasCancel;
        private bool disposed;

        public OpenLevelCoordinator(
            Func<string, bool> fileExists = null,
            Func<string, bool> directoryExists = null,
            Func<string, string[]> getFiles = null)
        {
            this.fileExists = fileExists ?? File.Exists;
            this.directoryExists = directoryExists ?? Directory.Exists;
            this.getFiles = getFiles ?? Directory.GetFiles;
        }

        public long CurrentGeneration => Volatile.Read(ref generation);

        public bool IsCurrentGeneration(long scanGeneration) =>
            !Volatile.Read(ref disposed) && Volatile.Read(ref generation) == scanGeneration;

        public long CancelActiveScan()
        {
            CancellationTokenSource previousCts;
            long newGeneration;

            lock (scanLock)
            {
                newGeneration = ++generation;
                lastInvalidationWasCancel = true;
                previousCts = activeScanCts;
                activeScanCts = null;
            }

            CancelAndDispose(previousCts);
            return newGeneration;
        }

        public async Task<OpenLevelDiscoveryResult> DiscoverCorrespondingFilesAsync(
            string filePath,
            bool findHip,
            bool findHop,
            CancellationToken cancellationToken = default)
        {
            CancellationTokenSource previousCts;
            CancellationTokenSource localCts;
            CancellationToken scanToken;
            long myGeneration;

            lock (scanLock)
            {
                if (disposed)
                {
                    return CreateInactiveResult(generation, OpenLevelDiscoveryStatus.Canceled);
                }

                myGeneration = ++generation;
                lastInvalidationWasCancel = false;
                previousCts = activeScanCts;
                localCts = cancellationToken.CanBeCanceled
                    ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                    : new CancellationTokenSource();
                scanToken = localCts.Token;
                activeScanCts = localCts;
            }

            CancelAndDispose(previousCts);

            if (string.IsNullOrWhiteSpace(filePath))
            {
                ReleaseScanCts(localCts);
                if (cancellationToken.IsCancellationRequested)
                    return CreateInactiveResult(myGeneration, OpenLevelDiscoveryStatus.Canceled);

                return IsCurrentGeneration(myGeneration)
                    ? new OpenLevelDiscoveryResult(
                        myGeneration,
                        OpenLevelDiscoveryStatus.Completed,
                        null,
                        null,
                        null,
                        Array.Empty<OpenLevelLocalizationEntry>())
                    : CreateInactiveResult(myGeneration, OpenLevelDiscoveryStatus.Stale);
            }

            try
            {
                OpenLevelDiscoveryResult result = await Task.Run(
                    () => ExecuteDiscovery(myGeneration, filePath, findHip, findHop, scanToken),
                    scanToken).ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested || Volatile.Read(ref disposed))
                    return CreateInactiveResult(myGeneration, OpenLevelDiscoveryStatus.Canceled);

                if (!IsCurrentGeneration(myGeneration))
                {
                    return CreateInactiveResult(
                        myGeneration,
                        WasCanceledExternallyOrExplicitly(cancellationToken)
                            ? OpenLevelDiscoveryStatus.Canceled
                            : OpenLevelDiscoveryStatus.Stale);
                }

                return result;
            }
            catch (OperationCanceledException)
            {
                return CreateInactiveResult(
                    myGeneration,
                    WasCanceledExternallyOrExplicitly(cancellationToken)
                        ? OpenLevelDiscoveryStatus.Canceled
                        : OpenLevelDiscoveryStatus.Stale);
            }
            finally
            {
                ReleaseScanCts(localCts);
            }
        }

        public static IReadOnlyList<OpenLevelLocalizationEntry> MergeLocalizationPaths(
            IEnumerable<string> existingPaths,
            IEnumerable<string> candidatePaths)
        {
            if (candidatePaths == null)
                return Array.Empty<OpenLevelLocalizationEntry>();

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (existingPaths != null)
            {
                foreach (string existing in existingPaths)
                {
                    if (!string.IsNullOrWhiteSpace(existing))
                        seen.Add(existing.Trim());
                }
            }

            var added = new List<OpenLevelLocalizationEntry>();
            foreach (string candidate in candidatePaths)
            {
                if (string.IsNullOrWhiteSpace(candidate))
                    continue;

                string trimmed = candidate.Trim();
                if (seen.Add(trimmed))
                {
                    added.Add(new OpenLevelLocalizationEntry(
                        trimmed,
                        OpenLevelHelper.GetLocalizationImageKeyFromFilename(trimmed)));
                }
            }

            return added;
        }

        public static bool HasDuplicateImportTargets(IEnumerable<string> filePaths)
        {
            if (filePaths == null)
                return false;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in filePaths)
            {
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                if (!seen.Add(path.Trim()))
                    return true;
            }

            return false;
        }

        public static bool HasDuplicateImportTargets(OpenLevelImportSelection selection)
        {
            var targets = new List<string>();
            if (selection.HipChecked && !string.IsNullOrWhiteSpace(selection.HipPath))
                targets.Add(selection.HipPath);
            if (selection.HopChecked && !string.IsNullOrWhiteSpace(selection.HopPath))
                targets.Add(selection.HopPath);
            if (selection.BootChecked && !string.IsNullOrWhiteSpace(selection.BootPath))
                targets.Add(selection.BootPath);

            if (selection.CheckedLocalizationPaths != null)
            {
                foreach (string path in selection.CheckedLocalizationPaths)
                {
                    if (!string.IsNullOrWhiteSpace(path))
                        targets.Add(path);
                }
            }

            return HasDuplicateImportTargets(targets);
        }

        public static IReadOnlyList<OpenLevelImportEntry> BuildImportEntries(OpenLevelImportSelection selection)
        {
            var entries = new List<OpenLevelImportEntry>();
            if (selection.HipChecked && !string.IsNullOrWhiteSpace(selection.HipPath))
                entries.Add(new OpenLevelImportEntry(selection.HipPath.Trim(), "HIP", UpdateCloseAll: true));
            if (selection.HopChecked && !string.IsNullOrWhiteSpace(selection.HopPath))
                entries.Add(new OpenLevelImportEntry(selection.HopPath.Trim(), "HOP", UpdateCloseAll: false));
            if (selection.BootChecked && !string.IsNullOrWhiteSpace(selection.BootPath))
                entries.Add(new OpenLevelImportEntry(selection.BootPath.Trim(), "BOOT.HIP", UpdateCloseAll: false));

            if (selection.CheckedLocalizationPaths != null)
            {
                foreach (string path in selection.CheckedLocalizationPaths)
                {
                    if (!string.IsNullOrWhiteSpace(path))
                        entries.Add(new OpenLevelImportEntry(path.Trim(), "Localization file", UpdateCloseAll: false));
                }
            }

            return entries;
        }

        public static bool CanImport(
            bool hipChecked,
            string hipPath,
            bool hopChecked,
            string hopPath,
            bool bootChecked,
            string bootPath,
            int checkedLocalizationCount,
            OpenLevelCheckTransition localizationItemTransition = OpenLevelCheckTransition.None)
        {
            if (hipChecked && !string.IsNullOrWhiteSpace(hipPath))
                return true;
            if (hopChecked && !string.IsNullOrWhiteSpace(hopPath))
                return true;
            if (bootChecked && !string.IsNullOrWhiteSpace(bootPath))
                return true;

            int effectiveCheckedCount = localizationItemTransition switch
            {
                OpenLevelCheckTransition.Checking => checkedLocalizationCount + 1,
                OpenLevelCheckTransition.Unchecking => Math.Max(0, checkedLocalizationCount - 1),
                _ => checkedLocalizationCount,
            };

            return effectiveCheckedCount > 0;
        }

        public static bool TrySanitizeClipboardPath(string clipboardText, out string sanitizedPath)
        {
            if (string.IsNullOrWhiteSpace(clipboardText))
            {
                sanitizedPath = string.Empty;
                return false;
            }

            sanitizedPath = clipboardText.Trim();
            return sanitizedPath.Length > 0;
        }

        public static bool TryCopySelectedPath(
            IReadOnlyList<string> selectedPaths,
            Action<string> setClipboardText,
            out string errorMessage)
        {
            errorMessage = null;
            if (selectedPaths == null || selectedPaths.Count == 0 || setClipboardText == null)
                return false;

            if (!TrySanitizeClipboardPath(selectedPaths[0], out string sanitizedPath))
                return false;

            try
            {
                setClipboardText(sanitizedPath);
                return true;
            }
            catch (ExternalException ex)
            {
                errorMessage = ex.Message;
                return false;
            }
            catch (ThreadStateException ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        public static bool TryReadClipboardPath(
            Func<string> getClipboardText,
            out string sanitizedPath,
            out string errorMessage)
        {
            sanitizedPath = string.Empty;
            errorMessage = null;
            if (getClipboardText == null)
                return false;

            string rawText;
            try
            {
                rawText = getClipboardText();
            }
            catch (ExternalException ex)
            {
                errorMessage = ex.Message;
                return false;
            }
            catch (ThreadStateException ex)
            {
                errorMessage = ex.Message;
                return false;
            }

            return TrySanitizeClipboardPath(rawText, out sanitizedPath);
        }

        private OpenLevelDiscoveryResult ExecuteDiscovery(
            long scanGeneration,
            string filePath,
            bool findHip,
            bool findHop,
            CancellationToken cancellationToken)
        {
            string hipPath = null;
            string hopPath = null;
            string bootHipPath = null;
            var matchedLocalizationPaths = new List<string>();

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                string directory = Path.GetDirectoryName(filePath);
                string baseName = Path.GetFileNameWithoutExtension(filePath);

                if (findHip && !string.IsNullOrEmpty(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string candidateHip = Path.Combine(directory, baseName + ".HIP");
                    if (fileExists(candidateHip))
                        hipPath = candidateHip;
                }

                if (findHop && !string.IsNullOrEmpty(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string candidateHop = Path.Combine(directory, baseName + ".HOP");
                    if (fileExists(candidateHop))
                        hopPath = candidateHop;
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (OpenLevelHelper.TryGetBootHipPath(filePath, fileExists, out string discoveredBoot))
                    bootHipPath = discoveredBoot;

                cancellationToken.ThrowIfCancellationRequested();
                if (!string.IsNullOrEmpty(directory) && directoryExists(directory))
                {
                    Regex regex = OpenLevelHelper.CreateLocalizationRegex(filePath);
                    string[] files = getFiles(directory) ?? Array.Empty<string>();
                    foreach (string candidateFile in files)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (OpenLevelHelper.IsMatchingLocalizationFile(regex, candidateFile))
                            matchedLocalizationPaths.Add(candidateFile);
                    }
                }

                return new OpenLevelDiscoveryResult(
                    scanGeneration,
                    OpenLevelDiscoveryStatus.Completed,
                    hipPath,
                    hopPath,
                    bootHipPath,
                    MergeLocalizationPaths(existingPaths: null, matchedLocalizationPaths));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (UnauthorizedAccessException ex)
            {
                return new OpenLevelDiscoveryResult(
                    scanGeneration,
                    OpenLevelDiscoveryStatus.AccessDenied,
                    hipPath,
                    hopPath,
                    bootHipPath,
                    MergeLocalizationPaths(existingPaths: null, matchedLocalizationPaths),
                    ex.Message);
            }
            catch (DirectoryNotFoundException ex)
            {
                return new OpenLevelDiscoveryResult(
                    scanGeneration,
                    OpenLevelDiscoveryStatus.DirectoryNotFound,
                    hipPath,
                    hopPath,
                    bootHipPath,
                    MergeLocalizationPaths(existingPaths: null, matchedLocalizationPaths),
                    ex.Message);
            }
            catch (IOException ex)
            {
                return new OpenLevelDiscoveryResult(
                    scanGeneration,
                    OpenLevelDiscoveryStatus.IoError,
                    hipPath,
                    hopPath,
                    bootHipPath,
                    MergeLocalizationPaths(existingPaths: null, matchedLocalizationPaths),
                    ex.Message);
            }
        }

        private bool WasCanceledExternallyOrExplicitly(CancellationToken externalToken)
        {
            if (externalToken.IsCancellationRequested || Volatile.Read(ref disposed))
                return true;

            lock (scanLock)
            {
                return lastInvalidationWasCancel;
            }
        }

        private void ReleaseScanCts(CancellationTokenSource cts)
        {
            bool shouldDispose = false;
            lock (scanLock)
            {
                if (ReferenceEquals(activeScanCts, cts))
                {
                    activeScanCts = null;
                    shouldDispose = true;
                }
            }

            if (shouldDispose)
                cts.Dispose();
        }

        private static void CancelAndDispose(CancellationTokenSource cts)
        {
            if (cts == null)
                return;

            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                cts.Dispose();
            }
        }

        private static OpenLevelDiscoveryResult CreateInactiveResult(
            long scanGeneration,
            OpenLevelDiscoveryStatus status) =>
            new(
                scanGeneration,
                status,
                null,
                null,
                null,
                Array.Empty<OpenLevelLocalizationEntry>());

        public void Dispose()
        {
            CancellationTokenSource previousCts;
            lock (scanLock)
            {
                if (disposed)
                    return;

                disposed = true;
                generation++;
                lastInvalidationWasCancel = true;
                previousCts = activeScanCts;
                activeScanCts = null;
            }

            CancelAndDispose(previousCts);
        }
    }
}
