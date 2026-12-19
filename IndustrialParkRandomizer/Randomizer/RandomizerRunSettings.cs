using System;
using System.Collections.Generic;

namespace IndustrialPark.Randomizer
{
    public sealed class RandomizerRunSettings
    {
        public bool UnlockCharacters { get; }
        public IReadOnlyList<string> SkipFiles { get; }
        public IReadOnlyList<string> SkipFilesWarps { get; }
        public IReadOnlyList<string> CombinedWarpSkipFiles { get; }

        private RandomizerRunSettings(
            bool unlockCharacters,
            IReadOnlyList<string> skipFiles,
            IReadOnlyList<string> skipFilesWarps,
            IReadOnlyList<string> combinedWarpSkipFiles)
        {
            UnlockCharacters = unlockCharacters;
            SkipFiles = skipFiles;
            SkipFilesWarps = skipFilesWarps;
            CombinedWarpSkipFiles = combinedWarpSkipFiles;
        }

        public static RandomizerRunSettings From(RandomizerSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);

            bool effectiveUnlockCharacters = settings.UnlockCharacters || settings.PlayerCharacters;

            var seenSkipFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var skipFiles = new List<string>();
            if (settings.skipFiles != null)
            {
                foreach (string entry in settings.skipFiles)
                {
                    if (!string.IsNullOrEmpty(entry) && seenSkipFiles.Add(entry))
                        skipFiles.Add(entry);
                }
            }

            if (effectiveUnlockCharacters && seenSkipFiles.Add("hb05"))
                skipFiles.Add("hb05");

            var seenSkipFilesWarps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var skipFilesWarps = new List<string>();
            if (settings.skipFilesWarps != null)
            {
                foreach (string entry in settings.skipFilesWarps)
                {
                    if (!string.IsNullOrEmpty(entry) && seenSkipFilesWarps.Add(entry))
                        skipFilesWarps.Add(entry);
                }
            }

            var combined = new List<string>(skipFiles.Count + skipFilesWarps.Count);
            combined.AddRange(skipFiles);
            combined.AddRange(skipFilesWarps);

            return new RandomizerRunSettings(
                effectiveUnlockCharacters,
                skipFiles,
                skipFilesWarps,
                combined);
        }
    }
}
