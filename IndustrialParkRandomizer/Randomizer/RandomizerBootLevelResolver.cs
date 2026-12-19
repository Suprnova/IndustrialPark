using IndustrialPark.Archives;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Randomizer
{
    public static class RandomizerBootLevelResolver
    {
        private static readonly HashSet<string> DisallowedBootLevels = new(StringComparer.OrdinalIgnoreCase)
        {
            "BC05",
            "GY04",
            "B302",
            "B303",
            "PG12",
            "S005",
            "S006"
        };

        public static bool IsDisallowedBootLevel(string levelName) =>
            !string.IsNullOrWhiteSpace(levelName) && DisallowedBootLevels.Contains(levelName);

        public static List<string> FilterCandidates(IEnumerable<string> levelNames)
        {
            var filtered = new List<string>();
            if (levelNames == null)
                return filtered;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string levelName in levelNames)
            {
                if (string.IsNullOrWhiteSpace(levelName))
                    continue;

                if (DisallowedBootLevels.Contains(levelName))
                    continue;

                if (seen.Add(levelName))
                    filtered.Add(levelName);
            }

            return filtered;
        }

        public static string ResolveBootLevel(
            BootLevelMode mode,
            string configuredBootLevel,
            GameVersion game,
            bool effectiveUnlockCharacters,
            IEnumerable<string> bootCandidates,
            Random random)
        {
            if (game == GameVersion.BFBB && mode == BootLevelMode.Default && effectiveUnlockCharacters)
                return "HB02";

            if (mode == BootLevelMode.Random)
            {
                var filteredCandidates = FilterCandidates(bootCandidates);
                if (filteredCandidates.Count == 0)
                    return null;

                ArgumentNullException.ThrowIfNull(random);
                return filteredCandidates[random.Next(0, filteredCandidates.Count)];
            }

            if (mode == BootLevelMode.Set)
            {
                string effectiveBootLevel = configuredBootLevel;
                if (string.Equals(effectiveBootLevel, "HB00", StringComparison.OrdinalIgnoreCase))
                    effectiveBootLevel = "HB02";
                if (game.IsIncrediblesOrTssm() && string.Equals(effectiveBootLevel, "HB01", StringComparison.OrdinalIgnoreCase))
                    effectiveBootLevel = "BB02";

                if (!string.Equals(effectiveBootLevel, "HB01", StringComparison.OrdinalIgnoreCase) || game == GameVersion.BFBB)
                    return effectiveBootLevel;
            }

            return null;
        }

        public static string ResolveBootIniLine(
            BootLevelMode mode,
            string configuredBootLevel,
            GameVersion game,
            bool effectiveUnlockCharacters,
            IEnumerable<string> bootCandidates,
            Random random)
        {
            string resolved = ResolveBootLevel(
                mode,
                configuredBootLevel,
                game,
                effectiveUnlockCharacters,
                bootCandidates,
                random);

            return string.IsNullOrEmpty(resolved) ? null : "BOOT=" + resolved;
        }
    }
}
