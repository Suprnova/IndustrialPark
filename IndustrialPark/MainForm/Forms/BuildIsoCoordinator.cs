using IndustrialPark.Async;
using Ps2IsoTools.UDF;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark
{
    internal sealed record BuildIsoEntry(string FullPath, string RelativePath);

    internal sealed record BuildIsoRequest(
        string RootDirectory,
        string OutputPath,
        string VolumeIdentifier,
        IReadOnlyList<BuildIsoEntry> Entries);

    internal enum BuildIsoOutcome
    {
        Succeeded,
        Canceled,
        Failed,
        Busy,
        OutputPathInUse,
    }

    internal sealed record BuildIsoResult(
        BuildIsoOutcome Outcome,
        string OutputPath,
        Exception Error = null)
    {
        public bool Succeeded => Outcome == BuildIsoOutcome.Succeeded;
    }

    internal interface IUdfIsoBuilder
    {
        string VolumeIdentifier { get; set; }
        void AddDirectory(string path);
        void AddFile(string path, string sourcePath);
        void Build(string outputPath);
    }

    internal sealed class Ps2UdfIsoBuilder : IUdfIsoBuilder
    {
        private readonly UdfBuilder inner = new();

        public string VolumeIdentifier
        {
            get => inner.VolumeIdentifier;
            set => inner.VolumeIdentifier = value;
        }

        public void AddDirectory(string path) => inner.AddDirectory(path);

        public void AddFile(string path, string sourcePath) => inner.AddFile(path, sourcePath);

        public void Build(string outputPath) => inner.Build(outputPath);
    }

    internal sealed class ActiveIsoOutputRegistry
    {
        public static ActiveIsoOutputRegistry Shared { get; } = new();

        private readonly ConcurrentDictionary<string, byte> activePaths = new(StringComparer.OrdinalIgnoreCase);

        public bool TryAcquire(string outputPath, out string normalizedPath)
        {
            normalizedPath = NormalizePath(outputPath);
            if (string.IsNullOrEmpty(normalizedPath))
                return false;

            return activePaths.TryAdd(normalizedPath, 0);
        }

        public void Release(string normalizedPath)
        {
            if (string.IsNullOrEmpty(normalizedPath))
                return;

            activePaths.TryRemove(normalizedPath, out _);
        }

        public bool IsActive(string outputPath)
        {
            string normalized = NormalizePath(outputPath);
            return !string.IsNullOrEmpty(normalized) && activePaths.ContainsKey(normalized);
        }

        internal static string NormalizePath(string path)
        {
            return BuildIsoCoordinator.TryNormalizePath(path, out string normalizedPath, out _)
                ? normalizedPath
                : string.Empty;
        }
    }

    internal sealed class FileExtensionIconCache
    {
        private readonly HashSet<string> failedExtensions = new(StringComparer.OrdinalIgnoreCase);

        public bool IsFailedExtension(string extension) =>
            failedExtensions.Contains(extension ?? string.Empty);

        public bool TryEnsureIcon<TIcon>(
            string extension,
            string filePath,
            Func<string, bool> hasCachedIcon,
            Func<string, TIcon> extractIcon,
            Action<string, TIcon> storeIcon) where TIcon : class, IDisposable
        {
            ArgumentNullException.ThrowIfNull(hasCachedIcon);
            ArgumentNullException.ThrowIfNull(extractIcon);
            ArgumentNullException.ThrowIfNull(storeIcon);

            string normalizedExtension = extension ?? string.Empty;
            if (hasCachedIcon(normalizedExtension))
                return true;

            if (failedExtensions.Contains(normalizedExtension))
                return false;

            try
            {
                using TIcon icon = extractIcon(filePath);
                if (icon != null)
                {
                    storeIcon(normalizedExtension, icon);
                    return true;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (ArgumentException)
            {
            }

            failedExtensions.Add(normalizedExtension);
            return false;
        }
    }

    internal sealed class BuildIsoCoordinator : IDisposable
    {
        private readonly AsyncProgressCoordinator progressCoordinator;
        private readonly bool ownsProgressCoordinator;
        private readonly Func<IUdfIsoBuilder> builderFactory;
        private readonly ActiveIsoOutputRegistry activeOutputRegistry;
        private readonly Func<string, bool> isDirectoryPredicate;

        private int activeBuildCount;
        private bool disposed;

        public BuildIsoCoordinator(
            AsyncProgressCoordinator progressCoordinator = null,
            Func<IUdfIsoBuilder> builderFactory = null,
            ActiveIsoOutputRegistry activeOutputRegistry = null,
            Func<string, bool> isDirectoryPredicate = null,
            bool ownsProgressCoordinator = false)
        {
            if (progressCoordinator != null)
            {
                this.progressCoordinator = progressCoordinator;
                this.ownsProgressCoordinator = ownsProgressCoordinator;
            }
            else
            {
                this.progressCoordinator = new AsyncProgressCoordinator();
                this.ownsProgressCoordinator = true;
            }

            this.builderFactory = builderFactory ?? (() => new Ps2UdfIsoBuilder());
            this.activeOutputRegistry = activeOutputRegistry ?? ActiveIsoOutputRegistry.Shared;
            this.isDirectoryPredicate = isDirectoryPredicate ?? DefaultIsDirectory;
        }

        public bool IsBuilding =>
            Volatile.Read(ref activeBuildCount) > 0 ||
            progressCoordinator.IsRunning;

        public void RequestCancel()
        {
            progressCoordinator.Cancel();
        }

        private const int MaxSupportedPathLength = 32767;
        private static readonly char[] AdditionalInvalidPathChars = ['<', '>', '"', '|', '*'];

        public static bool TryNormalizePath(string path, out string normalizedPath, out string errorMessage) =>
            TryNormalizePath(path, Path.GetFullPath, out normalizedPath, out errorMessage);

        internal static bool TryNormalizePath(
            string path,
            Func<string, string> fullPathResolver,
            out string normalizedPath,
            out string errorMessage)
        {
            normalizedPath = null;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(path))
            {
                errorMessage = "Path must be specified.";
                return false;
            }

            if (path.Length > MaxSupportedPathLength)
            {
                errorMessage = $"Path exceeds maximum supported length of {MaxSupportedPathLength} characters.";
                return false;
            }

            if (path.IndexOf('\0') >= 0 ||
                path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
                path.IndexOfAny(AdditionalInvalidPathChars) >= 0)
            {
                errorMessage = "Path contains invalid characters.";
                return false;
            }

            try
            {
                string resolved = (fullPathResolver ?? Path.GetFullPath)(path);
                if (string.IsNullOrWhiteSpace(resolved))
                {
                    errorMessage = "Path could not be normalized.";
                    return false;
                }

                normalizedPath = resolved;
                return true;
            }
            catch (ArgumentException ex)
            {
                errorMessage = $"Path is invalid: {ex.Message}";
                return false;
            }
            catch (NotSupportedException ex)
            {
                errorMessage = $"Path format is not supported: {ex.Message}";
                return false;
            }
            catch (PathTooLongException ex)
            {
                errorMessage = $"Path is too long: {ex.Message}";
                return false;
            }
        }

        public static bool TryPrepareRequest(
            string rootDirectory,
            string outputPath,
            IEnumerable<string> checkedRelativeKeys,
            out BuildIsoRequest request,
            out string errorMessage)
        {
            request = null;
            errorMessage = null;

            if (!TryNormalizePath(rootDirectory, out string normalizedRoot, out string rootError))
            {
                errorMessage = $"Invalid root directory: {rootError}";
                return false;
            }

            if (!TryNormalizePath(outputPath, out string normalizedOutput, out string outputError))
            {
                errorMessage = $"Invalid output ISO path: {outputError}";
                return false;
            }

            try
            {
                string volumeIdentifier = new DirectoryInfo(normalizedRoot).Name;
                var entries = new List<BuildIsoEntry>();

                if (checkedRelativeKeys != null)
                {
                    foreach (string rawKey in checkedRelativeKeys)
                    {
                        string normalizedKey = BuildISOHelper.NormalizeRelativePath(rawKey);
                        if (string.IsNullOrEmpty(normalizedKey) || normalizedKey == ".")
                            continue;

                        string combinedPath = Path.Combine(normalizedRoot, normalizedKey);
                        if (!TryNormalizePath(combinedPath, out string fullPath, out string entryError))
                        {
                            errorMessage = $"Invalid entry path \"{rawKey}\": {entryError}";
                            return false;
                        }

                        if (TryComputeSafeRelativePath(normalizedRoot, fullPath, out string relativePath))
                            entries.Add(new BuildIsoEntry(fullPath, relativePath));
                    }
                }

                request = new BuildIsoRequest(normalizedRoot, normalizedOutput, volumeIdentifier, entries);
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                errorMessage = $"Invalid build path configuration: {ex.Message}";
                return false;
            }
        }

        public static bool TryPrepareRequest(
            string rootDirectory,
            string outputPath,
            IEnumerable<TreeNode> checkedNodes,
            out BuildIsoRequest request,
            out string errorMessage)
        {
            request = null;
            errorMessage = null;

            if (!TryNormalizePath(rootDirectory, out string normalizedRoot, out string rootError))
            {
                errorMessage = $"Invalid root directory: {rootError}";
                return false;
            }

            if (!TryNormalizePath(outputPath, out string normalizedOutput, out string outputError))
            {
                errorMessage = $"Invalid output ISO path: {outputError}";
                return false;
            }

            try
            {
                string volumeIdentifier = new DirectoryInfo(normalizedRoot).Name;
                var entries = new List<BuildIsoEntry>();

                if (checkedNodes != null)
                {
                    foreach (TreeNode node in checkedNodes)
                    {
                        if (node == null || node.Parent == null)
                            continue;

                        string fullPath = BuildISOHelper.ResolveNodeAbsolutePath(normalizedRoot, node);
                        if (string.IsNullOrEmpty(fullPath))
                            continue;

                        if (!TryNormalizePath(fullPath, out string normalizedFullPath, out string entryError))
                        {
                            errorMessage = $"Invalid entry path \"{fullPath}\": {entryError}";
                            return false;
                        }

                        if (TryComputeSafeRelativePath(normalizedRoot, normalizedFullPath, out string relativePath))
                            entries.Add(new BuildIsoEntry(normalizedFullPath, relativePath));
                    }
                }

                request = new BuildIsoRequest(normalizedRoot, normalizedOutput, volumeIdentifier, entries);
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                errorMessage = $"Invalid build path configuration: {ex.Message}";
                return false;
            }
        }

        public static BuildIsoRequest PrepareRequest(
            string rootDirectory,
            string outputPath,
            IEnumerable<string> checkedRelativeKeys)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
                throw new ArgumentException("Root directory must be specified.", nameof(rootDirectory));
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("Output ISO path must be specified.", nameof(outputPath));

            string normalizedRoot = Path.GetFullPath(rootDirectory);
            string normalizedOutput = Path.GetFullPath(outputPath);
            string volumeIdentifier = new DirectoryInfo(normalizedRoot).Name;
            var entries = new List<BuildIsoEntry>();

            if (checkedRelativeKeys != null)
            {
                foreach (string rawKey in checkedRelativeKeys)
                {
                    string normalizedKey = BuildISOHelper.NormalizeRelativePath(rawKey);
                    if (string.IsNullOrEmpty(normalizedKey) || normalizedKey == ".")
                        continue;

                    string fullPath = Path.GetFullPath(Path.Combine(normalizedRoot, normalizedKey));
                    if (TryComputeSafeRelativePath(normalizedRoot, fullPath, out string relativePath))
                        entries.Add(new BuildIsoEntry(fullPath, relativePath));
                }
            }

            return new BuildIsoRequest(normalizedRoot, normalizedOutput, volumeIdentifier, entries);
        }

        public static BuildIsoRequest PrepareRequest(
            string rootDirectory,
            string outputPath,
            IEnumerable<TreeNode> checkedNodes)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
                throw new ArgumentException("Root directory must be specified.", nameof(rootDirectory));
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("Output ISO path must be specified.", nameof(outputPath));

            string normalizedRoot = Path.GetFullPath(rootDirectory);
            string normalizedOutput = Path.GetFullPath(outputPath);
            string volumeIdentifier = new DirectoryInfo(normalizedRoot).Name;
            var entries = new List<BuildIsoEntry>();

            if (checkedNodes != null)
            {
                foreach (TreeNode node in checkedNodes)
                {
                    if (node == null || node.Parent == null)
                        continue;

                    string fullPath = BuildISOHelper.ResolveNodeAbsolutePath(normalizedRoot, node);
                    if (string.IsNullOrEmpty(fullPath))
                        continue;

                    string normalizedFullPath = Path.GetFullPath(fullPath);
                    if (TryComputeSafeRelativePath(normalizedRoot, normalizedFullPath, out string relativePath))
                        entries.Add(new BuildIsoEntry(normalizedFullPath, relativePath));
                }
            }

            return new BuildIsoRequest(normalizedRoot, normalizedOutput, volumeIdentifier, entries);
        }

        public async Task<BuildIsoResult> BuildAsync(
            BuildIsoRequest request,
            Action<OperationProgress> onProgress = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ObjectDisposedException.ThrowIf(disposed, this);

            if (string.IsNullOrWhiteSpace(request.OutputPath))
                throw new ArgumentException("Output ISO path must be specified.", nameof(request));

            if (IsBuilding)
                return new BuildIsoResult(BuildIsoOutcome.Busy, request.OutputPath);

            if (!activeOutputRegistry.TryAcquire(request.OutputPath, out string normalizedOutputPath))
                return new BuildIsoResult(BuildIsoOutcome.OutputPathInUse, request.OutputPath);

            Interlocked.Increment(ref activeBuildCount);
            try
            {
                AsyncProgressResult<bool> progressResult = await progressCoordinator.RunAsync(
                    "Building PS2 ISO",
                    (progress, ct) =>
                    {
                        ExecuteBuildCore(request, normalizedOutputPath, progress, ct);
                        return Task.CompletedTask;
                    },
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate("Preparing ISO build..."),
                    cancellationToken: cancellationToken,
                    onProgress: onProgress);

                if (progressResult.Canceled || (disposed && !progressResult.Executed))
                    return new BuildIsoResult(BuildIsoOutcome.Canceled, normalizedOutputPath);

                if (!progressResult.Executed)
                    return new BuildIsoResult(BuildIsoOutcome.Busy, normalizedOutputPath);

                if (progressResult.Error != null)
                    return new BuildIsoResult(BuildIsoOutcome.Failed, normalizedOutputPath, progressResult.Error);

                return new BuildIsoResult(BuildIsoOutcome.Succeeded, normalizedOutputPath);
            }
            finally
            {
                Interlocked.Decrement(ref activeBuildCount);
                activeOutputRegistry.Release(normalizedOutputPath);
            }
        }

        private void ExecuteBuildCore(
            BuildIsoRequest request,
            string normalizedOutputPath,
            IProgress<OperationProgress> progress,
            CancellationToken cancellationToken)
        {
            string targetDirectory = Path.GetDirectoryName(normalizedOutputPath);
            if (string.IsNullOrEmpty(targetDirectory) || !Directory.Exists(targetDirectory))
                throw new DirectoryNotFoundException($"Output directory does not exist: \"{targetDirectory}\"");

            string tempOutputPath = CreateTempOutputPath(normalizedOutputPath);
            bool promoted = false;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                IUdfIsoBuilder builder = builderFactory();
                builder.VolumeIdentifier = request.VolumeIdentifier;

                IReadOnlyList<BuildIsoEntry> entries = request.Entries ?? Array.Empty<BuildIsoEntry>();
                int totalEntries = entries.Count;
                int totalSteps = Math.Max(1, totalEntries + 2);

                progress?.Report(OperationProgress.Create(0, totalSteps, "Preparing ISO entries..."));

                for (int i = 0; i < totalEntries; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    BuildIsoEntry entry = entries[i];
                    if (isDirectoryPredicate(entry.FullPath))
                        builder.AddDirectory(entry.RelativePath);
                    else
                        builder.AddFile(entry.RelativePath, entry.FullPath);

                    progress?.Report(OperationProgress.Create(
                        i + 1,
                        totalSteps,
                        $"Adding {entry.RelativePath} ({i + 1}/{totalEntries})..."));
                }

                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(OperationProgress.Create(totalEntries, totalSteps, "Writing ISO image..."));

                builder.Build(tempOutputPath);

                // UdfBuilder.Build is synchronous; re-check cancellation before promoting the staged file.
                cancellationToken.ThrowIfCancellationRequested();

                progress?.Report(OperationProgress.Create(totalEntries + 1, totalSteps, "Finalizing ISO..."));
                File.Move(tempOutputPath, normalizedOutputPath, overwrite: true);
                promoted = true;

                progress?.Report(OperationProgress.Create(totalSteps, totalSteps, "ISO successfully built"));
            }
            finally
            {
                if (!promoted)
                    TryDeleteTempFile(tempOutputPath);
            }
        }

        internal static string CreateTempOutputPath(string normalizedOutputPath)
        {
            string targetDirectory = Path.GetDirectoryName(normalizedOutputPath);
            string fileName = Path.GetFileName(normalizedOutputPath);
            return Path.Combine(targetDirectory, $".{fileName}.{Guid.NewGuid():N}.tmp");
        }

        private static void TryDeleteTempFile(string tempOutputPath)
        {
            if (string.IsNullOrEmpty(tempOutputPath))
                return;

            try
            {
                if (File.Exists(tempOutputPath))
                    File.Delete(tempOutputPath);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static bool TryComputeSafeRelativePath(string normalizedRoot, string normalizedFullPath, out string relativePath)
        {
            relativePath = Path.GetRelativePath(normalizedRoot, normalizedFullPath);
            if (string.IsNullOrEmpty(relativePath) || relativePath == ".")
                return false;

            if (string.Equals(relativePath, "..", StringComparison.Ordinal) ||
                relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                relativePath.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
            {
                return false;
            }

            return true;
        }

        private static bool DefaultIsDirectory(string fullPath) =>
            (File.GetAttributes(fullPath) & FileAttributes.Directory) != 0;

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            progressCoordinator.Cancel();
            if (ownsProgressCoordinator)
                progressCoordinator.Dispose();
        }
    }
}
