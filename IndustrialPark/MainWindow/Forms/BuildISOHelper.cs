using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Forms
{
    internal static class BuildISOHelper
    {
        public const int MaxRecentDirectories = 5;

        public static BuildIsoCloseAction EvaluateCloseAction(bool isBuilding, CloseReason closeReason)
        {
            if (!isBuilding)
                return BuildIsoCloseAction.AllowClose;

            if (closeReason == CloseReason.UserClosing)
                return BuildIsoCloseAction.CancelBuildAndDeferClose;

            return BuildIsoCloseAction.CancelBuildAndAllowClose;
        }

        public static string[] UpdateRecentDirectories(
            IEnumerable<string> existingDirectories,
            string selectedDirectory,
            int maxItems = MaxRecentDirectories)
        {
            if (maxItems <= 0)
                return Array.Empty<string>();

            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (existingDirectories != null)
            {
                foreach (string dir in existingDirectories)
                {
                    if (string.IsNullOrWhiteSpace(dir))
                        continue;

                    if (seen.Add(dir))
                        result.Add(dir);
                }
            }

            if (!string.IsNullOrWhiteSpace(selectedDirectory) && seen.Add(selectedDirectory))
                result.Add(selectedDirectory);

            if (result.Count > maxItems)
                result.RemoveRange(0, result.Count - maxItems);

            return result.ToArray();
        }

        public static string FormatIsoSizeSummary(long checkedBytes, long totalBytes) =>
            $"{ArchiveSizeFormatter.FormatSize(checkedBytes)}/{ArchiveSizeFormatter.FormatSize(totalBytes)}";

        public static string FormatFileSystemWatcherErrorMessage(Exception error)
        {
            string details = string.IsNullOrWhiteSpace(error?.Message)
                ? "Unknown filesystem watcher error."
                : error.Message.Trim();

            return $"Failed to watch for filesystem changes: {details}\nFileSystemWatcher is now disabled. Click Refresh to re-enable watching.";
        }

        public static BuildIsoOutcomeDisplay FormatBuildOutcome(BuildIsoResult result) =>
            result?.Outcome switch
            {
                BuildIsoOutcome.Succeeded => new BuildIsoOutcomeDisplay("ISO successfully built", TransientStatus: true),
                BuildIsoOutcome.Canceled => new BuildIsoOutcomeDisplay("ISO build cancelled", TransientStatus: true),
                BuildIsoOutcome.OutputPathInUse => new BuildIsoOutcomeDisplay(
                    "ISO build already in progress for this output path",
                    TransientStatus: false,
                    DialogMessage: "An ISO build is already in progress for the selected output path.",
                    DialogTitle: "Error"),
                BuildIsoOutcome.Failed => new BuildIsoOutcomeDisplay(
                    "ISO building failed!",
                    TransientStatus: false,
                    DialogMessage: result.Error?.Message ?? "ISO building failed!",
                    DialogTitle: "Exception"),
                _ => null,
            };

        public static string NormalizeRelativePath(string relativePath) =>
            BuildIsoDirectoryScanner.NormalizeRelativePath(relativePath);

        public static string GetRelativePathKey(string rootDirectory, string fullPath) =>
            BuildIsoDirectoryScanner.GetRelativePathKey(rootDirectory, fullPath);

        public static string ResolveNodeAbsolutePath(string gameDirectory, TreeNode node) =>
            BuildIsoTreeNodeHelper.ResolveNodeAbsolutePath(gameDirectory, node);

        public static string ResolveNodeAbsolutePath(string gameDirectory, string nodeFullPath) =>
            BuildIsoTreeNodeHelper.ResolveNodeAbsolutePath(gameDirectory, nodeFullPath);

        public static BuildIsoScanResult ScanDirectoryTree(string rootDirectory, CancellationToken cancellationToken = default) =>
            BuildIsoDirectoryScanner.ScanDirectoryTree(rootDirectory, cancellationToken);

        public static (long CheckedBytes, long TotalBytes) CalculateCachedIsoSizes(
            TreeNodeCollection nodes,
            IReadOnlyDictionary<string, long> cachedFileLengths) =>
            BuildIsoTreeNodeHelper.CalculateCachedIsoSizes(nodes, cachedFileLengths);

        public static Dictionary<string, long> RefreshCachedFileSizes(
            string rootDirectory,
            IEnumerable<string> relativeKeys,
            CancellationToken cancellationToken = default) =>
            BuildIsoDirectoryScanner.RefreshCachedFileSizes(rootDirectory, relativeKeys, cancellationToken);

        public static void MergeRefreshedFileSizes(
            Dictionary<string, long> cachedFileLengths,
            IEnumerable<string> dirtyRelativeKeys,
            IReadOnlyDictionary<string, long> refreshedSizes) =>
            BuildIsoDirectoryScanner.MergeRefreshedFileSizes(cachedFileLengths, dirtyRelativeKeys, refreshedSizes);

        public static void UpdateCachedFileLengthsOnRename(
            Dictionary<string, long> cachedFileLengths,
            string oldRelativePath,
            string newRelativePath) =>
            BuildIsoDirectoryScanner.UpdateCachedFileLengthsOnRename(cachedFileLengths, oldRelativePath, newRelativePath);

        public static void RemoveCachedFileLengths(
            Dictionary<string, long> cachedFileLengths,
            string relativePath) =>
            BuildIsoDirectoryScanner.RemoveCachedFileLengths(cachedFileLengths, relativePath);

        public static bool TryRenameNodeByRelativePath(TreeNodeCollection nodes, string oldRelativePath, string newRelativePath) =>
            BuildIsoTreeNodeHelper.TryRenameNodeByRelativePath(nodes, oldRelativePath, newRelativePath);

        public static bool TryDeleteNodeByRelativePath(TreeNodeCollection nodes, string relativePath) =>
            BuildIsoTreeNodeHelper.TryDeleteNodeByRelativePath(nodes, relativePath);

        public static TreeNode FindNodeByRelativePath(TreeNodeCollection nodes, string normalizedRelativePath) =>
            BuildIsoTreeNodeHelper.FindNodeByRelativePath(nodes, normalizedRelativePath);
    }
}
