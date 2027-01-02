using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.Other
{
    internal static class DolphinGameIniPatcher
    {
        private static readonly HashSet<string> ValidIniFileNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "sb.ini",
            "sb04.ini",
            "sd2.ini",
            "in.ini",
            "in2.ini",
            "rats.ini",
        };

        internal static string GetLevelNameFromHipPath(string hipFileName)
        {
            if (string.IsNullOrWhiteSpace(hipFileName))
                throw new InvalidOperationException("Could not determine level name from HIP file path.");

            var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(hipFileName);
            if (string.IsNullOrWhiteSpace(fileNameWithoutExtension))
                throw new InvalidOperationException($"Could not determine level name from HIP file path '{hipFileName}'.");

            return fileNameWithoutExtension.ToUpperInvariant();
        }

        internal static string ResolveGameRootDirectory(string hipFileName)
        {
            if (string.IsNullOrWhiteSpace(hipFileName))
                throw new InvalidOperationException("Could not determine game root folder from HIP file path.");

            var levelDirectory = Path.GetDirectoryName(hipFileName);
            if (string.IsNullOrEmpty(levelDirectory))
                throw new InvalidOperationException($"Could not determine game root folder from HIP file path '{hipFileName}'. Expected a path at least three directory levels deep.");

            var filesDirectory = Path.GetDirectoryName(levelDirectory);
            if (string.IsNullOrEmpty(filesDirectory))
                throw new InvalidOperationException($"Could not determine game root folder from HIP file path '{hipFileName}'. Expected a path at least three directory levels deep.");

            var rootFolderName = Path.GetDirectoryName(filesDirectory);
            if (string.IsNullOrEmpty(rootFolderName))
                throw new InvalidOperationException($"Could not determine game root folder from HIP file path '{hipFileName}'. Expected a path at least three directory levels deep.");

            return rootFolderName;
        }

        internal static string FindGameIniFile(IEnumerable<string> candidateFilePaths) =>
            candidateFilePaths?.FirstOrDefault(f => !string.IsNullOrEmpty(f) && ValidIniFileNames.Contains(Path.GetFileName(f)));

        internal static string[] ApplyBootLevelToIniLines(string[] iniLines, string levelName)
        {
            ArgumentNullException.ThrowIfNull(iniLines);

            var updated = (string[])iniLines.Clone();
            for (int i = 0; i < updated.Length; i++)
            {
                if (updated[i] != null && updated[i].TrimStart().StartsWith("BOOT=", StringComparison.OrdinalIgnoreCase))
                {
                    updated[i] = "BOOT=" + levelName;
                    break;
                }
            }

            return updated;
        }

        internal static byte[] ApplyBootLevelToIniWithBackup(string levelName, string iniFileName)
        {
            byte[] originalBytes = File.ReadAllBytes(iniFileName);
            string[] ini = File.ReadAllLines(iniFileName);
            string[] updated = ApplyBootLevelToIniLines(ini, levelName);
            File.WriteAllLines(iniFileName, updated);
            return originalBytes;
        }

        internal static void TryRestoreIni(string iniFileName, byte[] originalBytes)
        {
            if (originalBytes == null)
                return;

            try
            {
                File.WriteAllBytes(iniFileName, originalBytes);
            }
            catch
            {
                // Best-effort rollback only; preserve the original launch failure.
            }
        }
    }
}
