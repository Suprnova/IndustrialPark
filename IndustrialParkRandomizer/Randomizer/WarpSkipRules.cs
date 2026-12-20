using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Randomizer
{
    public static class WarpSkipRules
    {
        public static bool IsWarpToSameLevel(string levelName, string warpName) =>
            levelName.ToLower().Equals(warpName.ToLower()) || new string(warpName.Reverse().ToArray()).ToLower().Equals(levelName.ToLower());

        public static bool PortInToSkip(GameVersion game, string LevelName, string portAssetName, string destinationLevel, List<string> toSkip)
        {
            string dest = (destinationLevel ?? "").ToLower();

            if (game == GameVersion.BFBB)
                switch (LevelName)
                {
                    case "bb01":
                        if (portAssetName == "TOHB01")
                            return true;
                        else if (dest == "bb03")
                            return true;
                        break;
                    case "bc01":
                        if (dest == "hb01")
                            return true;
                        break;
                    case "bc02":
                        if (dest == "bc04")
                            return true;
                        break;
                    case "hb01":
                        if (dest == "tl01")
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
                        if (dest == "jf04")
                            return true;
                        break;
                    case "jf04":
                        if (dest == "jf02")
                            return true;
                        else if (dest == "jf80")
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
                        if (dest == "h001")
                            return true;
                        break;
                    case "h001":
                        if (dest == "b001" || dest == "c001" || dest == "g001" || dest == "l011" || dest == "mnu5" ||
                            dest == "o001" || dest == "p001" || dest == "r001" || dest == "s001" || dest == "w020")
                            return true;
                        break;
                    case "h002":
                        if (dest != "h001")
                            return true;
                        break;
                    case "i001":
                        if (new string[] { "TOS005", "TOE001", "T0F001" }.Contains(portAssetName))
                            return true;
                        break;
                    case "i020":
                        if (dest == "i003")
                            return true;
                        break;
                    case "i005":
                        if (dest == "r001")
                            return true;
                        break;
                    case "i006":
                        if (dest == "i004" || portAssetName == "TOR001A")
                            return true;
                        break;
                    case "o006":
                        if (dest == "h001")
                            return true;
                        break;
                    case "p001":
                        if (dest == "unti")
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
                        if (dest == "r003")
                            return true;
                        break;
                    case "r021":
                        if (dest == "r001")
                            return true;
                        break;
                    case "w027":
                    case "w028":
                        if (dest == "w024")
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

            if (toSkip != null)
            {
                string reversedDest = new string(dest.Reverse().ToArray());
                foreach (string s in toSkip)
                {
                    if (string.IsNullOrEmpty(s))
                        continue;

                    string skipEntry = s.ToLower();
                    if (dest.Contains(skipEntry) || reversedDest.Contains(skipEntry))
                        return true;
                }
            }

            return false;
        }
    }
}
