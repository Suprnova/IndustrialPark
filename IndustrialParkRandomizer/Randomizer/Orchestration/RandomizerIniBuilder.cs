using IndustrialPark.Archives;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Builds the sb.ini / game INI override block for a randomizer run.
    /// </summary>
    public sealed class RandomizerIniBuilder
    {
        public string BuildIni(
            RandomizerSettings settings,
            IReadOnlyList<string> namesForBoot,
            GameVersion game,
            Random random,
            bool effectiveUnlockCharacters)
        {
            var replacements = new Dictionary<string, string>();
            replacements["ShowMenuOnBoot"] = settings.dontShowMenuOnBoot ? "0" : "1";

            if (settings.cheatInvincible)
            {
                replacements["G.TakeDamage"] = "0";
                replacements["TakeDamage"] = "0";
            }

            if (game == GameVersion.BFBB)
            {
                replacements["G.CheatPlayerSwitch"] = settings.PowerupCheatsBFBB.PlayerSwitch ? "1" : "0";
                replacements["G.BubbleBowl"] = settings.PowerupCheatsBFBB.BubbleBowl ? "1" : "0";
                replacements["G.CruiseBubble"] = settings.PowerupCheatsBFBB.CruiseBubble ? "1" : "0";
            }

            if (game == GameVersion.N100F)
            {
                replacements["eSPECIAL_Spring"] = settings.PowerupCheatsScooby.Spring ? "1" : "0";
                replacements["eSPECIAL_FootballHelmet"] = settings.PowerupCheatsScooby.Helmet ? "1" : "0";
                replacements["eSPECIAL_LightningBolt"] = settings.PowerupCheatsScooby.Smash ? "1" : "0";
                replacements["eSPECIAL_Umbrella"] = settings.PowerupCheatsScooby.Umbrella ? "1" : "0";
            }

            if (game.IsIncrediblesOrTssm())
            {
                replacements["G.KarateSpin"] = FormatEnumInt(settings.PowerupCheatsMovie.SB_KarateSpin);
                replacements["G.Bash"] = FormatEnumInt(settings.PowerupCheatsMovie.SB_Bash);
                replacements["G.MachoBowl"] = FormatEnumInt(settings.PowerupCheatsMovie.SB_Bowl);
                replacements["G.WaveGuitar"] = FormatEnumInt(settings.PowerupCheatsMovie.SB_Guitar);
                replacements["G.BellyBump"] = FormatEnumInt(settings.PowerupCheatsMovie.Pat_StarSpin);
                replacements["G.Cartwheel"] = FormatEnumInt(settings.PowerupCheatsMovie.Pat_Cartwheel);
                replacements["G.BellyFlop"] = FormatEnumInt(settings.PowerupCheatsMovie.Pat_BellyFlop);
                replacements["G.Throw"] = FormatEnumInt(settings.PowerupCheatsMovie.Pat_Throw);
                replacements["G.HealthSB"] = FormatEnumInt(settings.PowerupCheatsMovie.SB_Health);
                replacements["G.HealthPat"] = FormatEnumInt(settings.PowerupCheatsMovie.Pat_Health);
            }

            var ini = new List<string>();
            foreach (var entry in replacements)
                ini.Add($"{entry.Key}={entry.Value}");

            string bootIniLine = RandomizerBootLevelResolver.ResolveBootIniLine(
                settings.bootLevelMode,
                settings.BootLevel,
                game,
                effectiveUnlockCharacters,
                namesForBoot,
                random);
            if (!string.IsNullOrEmpty(bootIniLine))
                ini.Add(bootIniLine);

            if (settings.allMenuWarpsHB01 && game == GameVersion.BFBB)
                for (int i = 1; i <= 15; i++)
                    ini.Add($"Menu{i:D2}=HB 01 01 01 01 01 01 01 01");

            return string.Join("\n", ini);
        }

        private static string FormatEnumInt<T>(T status) where T : struct, IConvertible =>
            Convert.ToInt32(Enum.Parse<T>(status.ToString()) as Enum).ToString();
    }
}
