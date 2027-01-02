using System;
using System.Collections.Generic;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.MainWindow.Forms
{
    internal enum OpenLevelCheckTransition
    {
        None,
        Checking,
        Unchecking,
    }

    internal sealed record OpenLevelLocalizationEntry(
        string FilePath,
        string ImageKey);

    internal readonly record struct OpenLevelImportSelection(
        bool HipChecked,
        string HipPath,
        bool HopChecked,
        string HopPath,
        bool BootChecked,
        string BootPath,
        IReadOnlyList<string> CheckedLocalizationPaths);

    /// <summary>
    /// Pure planning helpers for Open Level localization merging, duplicate checks, import entry building, and import readiness.
    /// </summary>
    internal static class OpenLevelImportPlanner
    {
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
    }
}
