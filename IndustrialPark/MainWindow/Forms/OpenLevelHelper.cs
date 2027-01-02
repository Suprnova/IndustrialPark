using System;
using System.IO;
using System.Text.RegularExpressions;

namespace IndustrialPark.MainWindow.Forms
{
    internal static class OpenLevelHelper
    {
        public static string GetLocalizationImageKeyFromFilename(string filename)
        {
            if (string.IsNullOrEmpty(filename))
                return string.Empty;

            string filenameWithoutExtension = Path.GetFileNameWithoutExtension(filename);
            if (string.IsNullOrEmpty(filenameWithoutExtension) || filenameWithoutExtension.Length < 2)
                return string.Empty;

            return filenameWithoutExtension.Substring(filenameWithoutExtension.Length - 2) + ".png";
        }

        public static string BuildLocalizationPattern(string filePath)
        {
            string baseName = Path.GetFileNameWithoutExtension(filePath) ?? string.Empty;
            return $"^{Regex.Escape(baseName)}_[a-z]{{2}}\\.h[io]p$";
        }

        public static Regex CreateLocalizationRegex(string filePath) =>
            new Regex(BuildLocalizationPattern(filePath), RegexOptions.IgnoreCase);

        public static bool IsMatchingLocalizationFile(Regex regex, string candidatePath)
        {
            if (regex == null || string.IsNullOrEmpty(candidatePath))
                return false;

            string fileName = Path.GetFileName(candidatePath);
            return !string.IsNullOrEmpty(fileName) && regex.IsMatch(fileName);
        }

        public static bool TryGetBootHipPath(string filePath, Func<string, bool> fileExists, out string bootHipPath)
        {
            bootHipPath = null;
            if (string.IsNullOrEmpty(filePath) || fileExists == null)
                return false;

            DirectoryInfo parent = Directory.GetParent(filePath);
            DirectoryInfo grandParent = parent?.Parent;
            if (grandParent == null)
                return false;

            string candidate = Path.Combine(grandParent.FullName, "BOOT.HIP");
            if (!fileExists(candidate))
                return false;

            bootHipPath = candidate;
            return true;
        }

        public static bool ComputeCloseAllArchivesEnabled(bool importSuccessful, bool hasOpenArchives) =>
            hasOpenArchives || importSuccessful;

        public static bool ShouldRecalculateMatricesAfterImport(bool mainFormIsNullOrDisposed, bool rendererIsNullOrDisposed) =>
            !mainFormIsNullOrDisposed && !rendererIsNullOrDisposed;

        public static bool TryRecalculateMatricesAfterImport(
            bool mainFormIsNullOrDisposed,
            bool rendererIsNullOrDisposed,
            Action recalculateMatrices)
        {
            if (!ShouldRecalculateMatricesAfterImport(mainFormIsNullOrDisposed, rendererIsNullOrDisposed))
                return false;

            recalculateMatrices?.Invoke();
            return true;
        }
    }
}
