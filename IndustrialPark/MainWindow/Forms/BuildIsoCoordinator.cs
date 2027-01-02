using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Forms
{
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

        public static bool TryNormalizePath(string path, out string normalizedPath, out string errorMessage) =>
            BuildIsoRequestBuilder.TryNormalizePath(path, out normalizedPath, out errorMessage);

        internal static bool TryNormalizePath(
            string path,
            Func<string, string> fullPathResolver,
            out string normalizedPath,
            out string errorMessage) =>
            BuildIsoRequestBuilder.TryNormalizePath(path, fullPathResolver, out normalizedPath, out errorMessage);

        public static bool TryPrepareRequest(
            string rootDirectory,
            string outputPath,
            IEnumerable<string> checkedRelativeKeys,
            out BuildIsoRequest request,
            out string errorMessage) =>
            BuildIsoRequestBuilder.TryPrepareRequest(rootDirectory, outputPath, checkedRelativeKeys, out request, out errorMessage);

        public static bool TryPrepareRequest(
            string rootDirectory,
            string outputPath,
            IEnumerable<TreeNode> checkedNodes,
            out BuildIsoRequest request,
            out string errorMessage) =>
            BuildIsoRequestBuilder.TryPrepareRequest(rootDirectory, outputPath, checkedNodes, out request, out errorMessage);

        public static BuildIsoRequest PrepareRequest(
            string rootDirectory,
            string outputPath,
            IEnumerable<string> checkedRelativeKeys) =>
            BuildIsoRequestBuilder.PrepareRequest(rootDirectory, outputPath, checkedRelativeKeys);

        public static BuildIsoRequest PrepareRequest(
            string rootDirectory,
            string outputPath,
            IEnumerable<TreeNode> checkedNodes) =>
            BuildIsoRequestBuilder.PrepareRequest(rootDirectory, outputPath, checkedNodes);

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
