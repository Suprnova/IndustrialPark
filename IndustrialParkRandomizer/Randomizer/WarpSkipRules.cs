using System;
using System.Collections.Generic;

namespace IndustrialPark.Randomizer
{
    public static class WarpSkipRules
    {
        public static bool IsWarpToSameLevel(string levelName, string warpName)
        {
            if (levelName.Length != warpName.Length)
                return false;

            if (string.Equals(levelName, warpName, StringComparison.OrdinalIgnoreCase))
                return true;

            int len = levelName.Length;
            for (int i = 0; i < len; i++)
            {
                if (char.ToLowerInvariant(levelName[i]) != char.ToLowerInvariant(warpName[len - 1 - i]))
                    return false;
            }

            return true;
        }

        public static bool PortInToSkip(GameVersion game, string LevelName, string portAssetName, string destinationLevel, List<string> toSkip)
        {
            ReadOnlySpan<char> dest = destinationLevel.AsSpan();

            if (game == GameVersion.BFBB)
                switch (LevelName)
                {
                    case "bb01":
                        if (portAssetName == "TOHB01")
                            return true;
                        else if (dest.Equals("bb03", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "bc01":
                        if (dest.Equals("hb01", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "bc02":
                        if (dest.Equals("bc04", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "hb01":
                        if (dest.Equals("tl01", StringComparison.OrdinalIgnoreCase))
                            return true;
                        else if (portAssetName == "TOJF01")
                            return true;
                        else if (portAssetName == "TOBB01")
                            return true;
                        else if (portAssetName == "TOGL01")
                            return true;
                        else if (portAssetName == "TOBC01")
                            return true;
                        break;
                    case "jf01":
                        if (portAssetName == "TAXISTAND_PORTAL_01")
                            return true;
                        break;
                    case "jf02":
                        if (dest.Equals("jf04", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "jf04":
                        if (dest.Equals("jf02", StringComparison.OrdinalIgnoreCase))
                            return true;
                        else if (dest.Equals("jf80", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "rb01":
                        if (portAssetName == "TOHUB_PORTAL")
                            return true;
                        break;
                    case "sm01":
                        if (portAssetName == "TOHB01")
                            return true;
                        break;
                }
            else if (game == GameVersion.N100F)
                switch (LevelName)
                {
                    case "g001":
                        if (dest.Equals("h001", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "h001":
                        if (dest.Equals("b001", StringComparison.OrdinalIgnoreCase) ||
                            dest.Equals("c001", StringComparison.OrdinalIgnoreCase) ||
                            dest.Equals("g001", StringComparison.OrdinalIgnoreCase) ||
                            dest.Equals("l011", StringComparison.OrdinalIgnoreCase) ||
                            dest.Equals("mnu5", StringComparison.OrdinalIgnoreCase) ||
                            dest.Equals("o001", StringComparison.OrdinalIgnoreCase) ||
                            dest.Equals("p001", StringComparison.OrdinalIgnoreCase) ||
                            dest.Equals("r001", StringComparison.OrdinalIgnoreCase) ||
                            dest.Equals("s001", StringComparison.OrdinalIgnoreCase) ||
                            dest.Equals("w020", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "h002":
                        if (!dest.Equals("h001", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "i001":
                        if (portAssetName is "TOS005" or "TOE001" or "T0F001")
                            return true;
                        break;
                    case "i020":
                        if (dest.Equals("i003", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "i005":
                        if (dest.Equals("r001", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "i006":
                        if (dest.Equals("i004", StringComparison.OrdinalIgnoreCase) || portAssetName == "TOR001A")
                            return true;
                        break;
                    case "o006":
                        if (dest.Equals("h001", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "p001":
                        if (dest.Equals("unti", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "p004":
                        if (portAssetName == "TOP005A")
                            return true;
                        break;
                    case "p005":
                        if (portAssetName == "TOP004A")
                            return true;
                        break;
                    case "r001":
                        if (portAssetName == "TOI005A")
                            return true;
                        break;
                    case "r020":
                        if (dest.Equals("r003", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "r021":
                        if (dest.Equals("r001", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "w027":
                    case "w028":
                        if (dest.Equals("w024", StringComparison.OrdinalIgnoreCase))
                            return true;
                        break;
                    case "s005":
                        return true;
                }
            else if (game.IsIncrediblesOrTssm())
                switch (LevelName)
                {
                    case "b402":
                        if (portAssetName == "B402_PORTAL")
                            return true;
                        break;
                    case "jk01":
                        if (portAssetName == "FB03_PORTAL")
                            return true;
                        break;
                    case "jk02":
                        if (portAssetName == "MINDY_PORTAL_01")
                            return true;
                        if (portAssetName == "RINGRACE_PORTAL")
                            return true;
                        break;
                    case "pt01":
                        if (portAssetName == "PT02_PORTAL_01")
                            return true;
                        break;
                    case "pt02":
                        if (portAssetName == "PORTAL_TO_PT01")
                            return true;
                        break;
                    case "sc02":
                    case "tr01":
                        if (portAssetName == "TO_FINISH_PORTAL")
                            return true;
                        if (portAssetName == "TO_MINDY_PORTAL")
                            return true;
                        if (portAssetName == "TO_NEUTRAL_PORTAL")
                            return true;
                        if (portAssetName == "TO_START_PORTAL")
                            return true;
                        break;
                }

            if (toSkip != null && toSkip.Count > 0)
            {
                Span<char> reversedBuffer = dest.Length <= 64
                    ? stackalloc char[dest.Length]
                    : new char[dest.Length];

                for (int i = 0; i < dest.Length; i++)
                    reversedBuffer[i] = dest[dest.Length - 1 - i];

                ReadOnlySpan<char> reversedDest = reversedBuffer;
                foreach (string s in toSkip)
                {
                    if (string.IsNullOrEmpty(s))
                        continue;

                    ReadOnlySpan<char> skipEntry = s.AsSpan();
                    if (dest.Contains(skipEntry, StringComparison.OrdinalIgnoreCase) ||
                        reversedDest.Contains(skipEntry, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }

            return false;
        }
    }
}
