using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Forms
{
    internal static class BuildIsoRequestBuilder
    {
        private const int MaxSupportedPathLength = 32767;
        private static readonly char[] AdditionalInvalidPathChars = ['<', '>', '"', '|', '*'];

        private delegate bool EntryPathResolver<in TItem>(
            string normalizedRoot,
            TItem item,
            out string candidateFullPath,
            out string displayLabel);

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
            out string errorMessage) =>
            TryPrepareRequestCore(
                rootDirectory,
                outputPath,
                checkedRelativeKeys,
                TryResolveRelativeKeyPath,
                out request,
                out errorMessage);

        public static bool TryPrepareRequest(
            string rootDirectory,
            string outputPath,
            IEnumerable<TreeNode> checkedNodes,
            out BuildIsoRequest request,
            out string errorMessage) =>
            TryPrepareRequestCore(
                rootDirectory,
                outputPath,
                checkedNodes,
                TryResolveTreeNodePath,
                out request,
                out errorMessage);

        public static BuildIsoRequest PrepareRequest(
            string rootDirectory,
            string outputPath,
            IEnumerable<string> checkedRelativeKeys) =>
            PrepareRequestCore(rootDirectory, outputPath, checkedRelativeKeys, TryResolveRelativeKeyPath);

        public static BuildIsoRequest PrepareRequest(
            string rootDirectory,
            string outputPath,
            IEnumerable<TreeNode> checkedNodes) =>
            PrepareRequestCore(rootDirectory, outputPath, checkedNodes, TryResolveTreeNodePath);

        private static BuildIsoRequest PrepareRequestCore<TItem>(
            string rootDirectory,
            string outputPath,
            IEnumerable<TItem> items,
            EntryPathResolver<TItem> resolveEntryPath)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
                throw new ArgumentException("Root directory must be specified.", nameof(rootDirectory));
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("Output ISO path must be specified.", nameof(outputPath));

            if (!TryPrepareRequestCore(rootDirectory, outputPath, items, resolveEntryPath, out BuildIsoRequest request, out string errorMessage))
                throw new ArgumentException(errorMessage);

            return request;
        }

        private static bool TryPrepareRequestCore<TItem>(
            string rootDirectory,
            string outputPath,
            IEnumerable<TItem> items,
            EntryPathResolver<TItem> resolveEntryPath,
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

                if (items != null)
                {
                    foreach (TItem item in items)
                    {
                        if (!resolveEntryPath(normalizedRoot, item, out string candidateFullPath, out string displayLabel))
                            continue;

                        if (!TryNormalizePath(candidateFullPath, out string normalizedFullPath, out string entryError))
                        {
                            errorMessage = $"Invalid entry path \"{displayLabel}\": {entryError}";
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

        private static bool TryResolveRelativeKeyPath(
            string normalizedRoot,
            string rawKey,
            out string candidateFullPath,
            out string displayLabel)
        {
            string normalizedKey = BuildIsoDirectoryScanner.NormalizeRelativePath(rawKey);
            if (string.IsNullOrEmpty(normalizedKey) || normalizedKey == ".")
            {
                candidateFullPath = null;
                displayLabel = null;
                return false;
            }

            candidateFullPath = Path.Combine(normalizedRoot, normalizedKey);
            displayLabel = rawKey;
            return true;
        }

        private static bool TryResolveTreeNodePath(
            string normalizedRoot,
            TreeNode node,
            out string candidateFullPath,
            out string displayLabel)
        {
            if (node == null || node.Parent == null)
            {
                candidateFullPath = null;
                displayLabel = null;
                return false;
            }

            string fullPath = BuildIsoTreeNodeHelper.ResolveNodeAbsolutePath(normalizedRoot, node);
            if (string.IsNullOrEmpty(fullPath))
            {
                candidateFullPath = null;
                displayLabel = null;
                return false;
            }

            candidateFullPath = fullPath;
            displayLabel = fullPath;
            return true;
        }

        internal static bool TryComputeSafeRelativePath(string normalizedRoot, string normalizedFullPath, out string relativePath)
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
    }
}
