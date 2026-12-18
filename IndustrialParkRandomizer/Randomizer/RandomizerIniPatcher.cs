using System;
using System.Collections.Generic;

namespace IndustrialPark.Randomizer
{
    public static class RandomizerIniPatcher
    {
        public static string[] Apply(string[] original, string replacementsText)
        {
            if (original == null)
                return [];

            if (string.IsNullOrEmpty(replacementsText))
                return (string[])original.Clone();

            return Apply(original, replacementsText.Split('\n'));
        }

        public static string[] Apply(string[] original, IEnumerable<string> replacements)
        {
            if (original == null)
                return [];

            var result = (string[])original.Clone();
            if (replacements == null)
                return result;

            var replacementMap = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var rawLine in replacements)
            {
                if (rawLine == null)
                    continue;

                var line = rawLine.TrimEnd('\r');
                if (!TryExtractKey(line, out string key))
                    continue;

                replacementMap[key] = line;
            }

            if (replacementMap.Count == 0)
                return result;

            for (int i = 0; i < result.Length; i++)
            {
                if (TryExtractKey(result[i], out string originalKey) &&
                    replacementMap.TryGetValue(originalKey, out string replacementLine))
                {
                    result[i] = replacementLine;
                }
            }

            return result;
        }

        private static bool TryExtractKey(string line, out string key)
        {
            key = null;
            if (string.IsNullOrWhiteSpace(line))
                return false;

            var trimmed = line.Trim();
            if (trimmed.StartsWith(";", StringComparison.Ordinal) ||
                trimmed.StartsWith("#", StringComparison.Ordinal) ||
                trimmed.StartsWith("//", StringComparison.Ordinal) ||
                trimmed.StartsWith("[", StringComparison.Ordinal))
            {
                return false;
            }

            int equalsIndex = trimmed.IndexOf('=');
            if (equalsIndex <= 0)
                return false;

            var extracted = trimmed.Substring(0, equalsIndex).Trim();
            if (string.IsNullOrEmpty(extracted))
                return false;

            key = extracted;
            return true;
        }
    }
}
