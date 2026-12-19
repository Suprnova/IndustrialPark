using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Scans source directories for candidate level HIP files, applies exclusion filters,
    /// collects boot level names, and probes game/platform metadata when pass-1 scan is skipped.
    /// </summary>
    public sealed class RandomizerDirectoryScanner
    {
        private static readonly string[] DefaultSkipHips = ["mn", "sp", "pl"];

        public List<string> ScanHipPaths(string sourceRoot, IReadOnlyList<string> skipFiles)
        {
            var hipPaths = new List<string>();
            foreach (string dir in Directory.GetDirectories(sourceRoot))
            {
                foreach (string hipPath in Directory.GetFiles(dir))
                {
                    if (Path.GetExtension(hipPath).ToLower() != ".hip" ||
                        IsExcludedLevelFile(hipPath, skipFiles) ||
                        Path.GetFileNameWithoutExtension(hipPath).ToLower().Contains("us"))
                    {
                        continue;
                    }

                    hipPaths.Add(hipPath);
                }
            }

            return hipPaths;
        }

        public bool IsExcludedLevelFile(string levelPath, IReadOnlyList<string> skipFiles)
        {
            string fileName = Path.GetFileNameWithoutExtension(levelPath).ToLower();
            foreach (string s in DefaultSkipHips)
                if (fileName.Contains(s.ToLower()))
                    return true;
            if (skipFiles != null)
            {
                foreach (string s in skipFiles)
                    if (fileName.Contains(s.ToLower()))
                        return true;
            }
            return false;
        }

        public bool IsWarpExcludedFile(string levelPath, IReadOnlyList<string> skipFilesWarps)
        {
            if (skipFilesWarps == null)
                return false;

            string fileName = Path.GetFileNameWithoutExtension(levelPath).ToLower();
            foreach (string s in skipFilesWarps)
                if (fileName.Contains(s.ToLower()))
                    return true;
            return false;
        }

        public List<string> CollectBootLevelNames(IReadOnlyList<string> hipPaths)
        {
            var namesForBoot = new List<string>();
            foreach (string hipPath in hipPaths)
            {
                string levelName = Path.GetFileNameWithoutExtension(hipPath).ToLower();
                if (!namesForBoot.Contains(levelName))
                    namesForBoot.Add(levelName);
            }
            return namesForBoot;
        }

        public (GameVersion Game, Platform Platform) ProbeGameAndPlatform(
            string firstHipPath,
            Func<string, Func<AssetKind, bool>, RandomizableArchive> openHipFile)
        {
            using var probe = openHipFile(firstHipPath, RandomizerWarpGraphPlanner.MetadataOnlyFilter);
            return (probe.Game, probe.Platform);
        }
    }
}
