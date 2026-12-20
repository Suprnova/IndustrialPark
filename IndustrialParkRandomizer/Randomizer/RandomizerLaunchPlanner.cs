using IndustrialParkRandomizer.Helpers;
using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Randomizer
{
    public sealed record RandomizerLaunchPlan(
        bool IsHmm,
        string GameFolderName,
        string GameIniName,
        string BackupDir,
        string DestinationDir,
        string ModDir,
        Mod Mod,
        IReadOnlyList<string> UnsupportedCodes);

    public sealed record RandomizerLaunchPlanResult(
        bool Succeeded,
        RandomizerLaunchPlan Plan = null,
        string ErrorMessage = null)
    {
        public static RandomizerLaunchPlanResult Ok(RandomizerLaunchPlan plan) => new(true, plan);
        public static RandomizerLaunchPlanResult Fail(string errorMessage) => new(false, null, errorMessage);
    }

    public static class RandomizerLaunchPlanner
    {
        private const string SkipSpatulaAnimsArCode =
            "$skip spatula anims\n040634F8 60000000\n0406363C 60000000\n04076A38 60000000\n04076A4C 60000000\n040640A0 60000000";

        private const string WidescreenGeckoCode =
            "$16x9 aspect\n043d07e0 3f400000\n043d07e4 3f800000\n043d07e8 3f800000\n043d07f0 80134030\n043d07f8 41000000\nc2134024 00000003\n3c808032 38600003\n38844258 38a00006\n60000000 00000000\n04134028 48000005\nc213402c 00000002\n7e2802a6 3a310008\n7e2803a6 00000000\nc2134030 00000013\nc222be60 c262be64\nfe409890 ee529024\nfc119800 41800010\nee319824 ee528824\nfe209890 c262be68\nee3104f2 ee5204f2\n8a22be6c 2c110001\n40820020 8a22be74\n2c110001 41820014\nee318824 ee529024\n3a200000 9a22be6c\n8a22be74 2c110001\n4182002c 3e20802b\nd2317dd0 fe208850\nd2317dbc d2517dc4\nc262bddc ee73982a\nee5204f2 fe409050\nd242bdb4 4e800020\n60000000 00000000\nc213403c 00000004\n3a200001 9a22be6c\n8222be70 7e2903a6\n4e800421 e3e10058\n60000000 00000000\nc20209ac 00000002\n3883e178 38600003\n60000000 00000000\n040209b0 48113681\nc20209b8 00000004\n7c000278 3a200001\n9a22be6c 8222be70\n7e2903a6 4e800421\n60000000 00000000\nc2020a84 00000002\n3884e178 38a00078\n60000000 00000000\n04020a88 481135a9\nc2020a90 00000004\n7c000278 3a200001\n9a22be6c 8222be70\n7e2903a6 4e800421\n60000000 00000000\nc20bab60 00000002\n38600003 38e00006\n60000000 00000000\n040bab64 480794cd\nc20bacfc 00000004\n3a200001 9a22be6c\n8222be70 7e2903a6\n4e800421 e3e100f8\n60000000 00000000\nc20c3ca4 00000002\nc0c29710 3a200001\n9a22be74 00000000\nc21d0ab4 00000008\ned090024 8a22be74\n2c110001 4082002c\nc222be60 fe404890\nfc114800 4180000c\nfe408890 fe204890\ned089024 ed4a0472\n3a200000 9a22be74\n60000000 00000000\nc2245d4c 00000007\n3a200001 9a22be74\n8222be70 7e2903a6\n4e800421 3a200000\n9a22be74 ec0004b2\nd003000c c0030004\nec000472 d0030004\n60000000 00000000\n042363f0 c082be78\n0423642c c022be78\nc209913c 00000003\nd0a10068 8222be70\n7e2903a6 4e800421\n60000000 00000000\nc2099168 00000004\n3c608026 3a200001\n9a22be6c 8222be70\n7e2903a6 4e800421\n60000000 00000000\n043cd04c 00000000";

        public static RandomizerLaunchPlanResult CreatePlan(
            Randomizer randomizer,
            bool isHmm,
            string heavyModManagerPath,
            string mainDolPath,
            Func<string, bool> directoryExists = null,
            DateTime? now = null)
        {
            if (randomizer == null || randomizer.settings == null)
                return RandomizerLaunchPlanResult.Fail("Randomizer settings are not initialized.");

            if (!TryGetGameMetadata(randomizer.game, out string gameFolderName, out HMM_Game hmmGame, out string gameIniName))
                return RandomizerLaunchPlanResult.Fail("Please select a valid game before randomizing.");

            directoryExists ??= Directory.Exists;

            if (isHmm)
            {
                if (string.IsNullOrWhiteSpace(heavyModManagerPath))
                    return RandomizerLaunchPlanResult.Fail("Heavy Mod Manager path is not set.");

                string hmmDir;
                try
                {
                    hmmDir = Path.GetDirectoryName(heavyModManagerPath);
                }
                catch (ArgumentException ex)
                {
                    return RandomizerLaunchPlanResult.Fail($"Invalid Heavy Mod Manager path: {ex.Message}");
                }

                if (string.IsNullOrEmpty(hmmDir))
                    return RandomizerLaunchPlanResult.Fail("Invalid Heavy Mod Manager path. Please select HeavyModManager.exe inside its installation folder.");

                string backupDir = Path.Combine(hmmDir, "Games", "gc", gameFolderName, "backup", "files");
                if (!directoryExists(backupDir))
                    return RandomizerLaunchPlanResult.Fail("Game backup not found. Please create a backup for this game in Heavy Mod Manager before randomizing it.");

                DateTime createdAt = now ?? DateTime.Now;
                var mod = new Mod
                {
                    Game = hmmGame,
                    CreatedAt = createdAt,
                    UpdatedAt = createdAt,
                    ModName = $"Randomized Game {createdAt.Year:D4}-{createdAt.Month:D2}-{createdAt.Day:D2} {createdAt.Hour:D2}:{createdAt.Minute:D2}:{createdAt.Second:D2} [{randomizer.seed}]",
                    Author = "Industrial Park Randomizer",
                    Description = "This is a randomized game generated by Industrial Park's randomizer. You can find the settings file inside the mod's files folder.",
                    ModId = $"{gameFolderName}-randomizer-{randomizer.seed}-{randomizer.settings.ComputeDeterministicHash()}"
                };

                if (randomizer.settings.skipSpatulaAnims)
                    mod.ArCodes += SkipSpatulaAnimsArCode;

                if (randomizer.settings.widescreen)
                    mod.GeckoCodes += WidescreenGeckoCode;

                string modDir = Path.Combine(hmmDir, "Mods", mod.ModId);
                string destinationDir = Path.Combine(modDir, "files");

                return RandomizerLaunchPlanResult.Ok(new RandomizerLaunchPlan(
                    IsHmm: true,
                    GameFolderName: gameFolderName,
                    GameIniName: gameIniName,
                    BackupDir: backupDir,
                    DestinationDir: destinationDir,
                    ModDir: modDir,
                    Mod: mod,
                    UnsupportedCodes: Array.Empty<string>()));
            }
            else
            {
                if (string.IsNullOrWhiteSpace(mainDolPath))
                    return RandomizerLaunchPlanResult.Fail("main.dol path is not set.");

                string sysFolder;
                string parentFolder;
                try
                {
                    sysFolder = Path.GetDirectoryName(mainDolPath);
                    parentFolder = string.IsNullOrEmpty(sysFolder) ? null : Path.GetDirectoryName(sysFolder);
                }
                catch (ArgumentException ex)
                {
                    return RandomizerLaunchPlanResult.Fail($"Invalid main.dol path: {ex.Message}");
                }

                if (string.IsNullOrEmpty(sysFolder) || string.IsNullOrEmpty(parentFolder))
                    return RandomizerLaunchPlanResult.Fail("Invalid main.dol path. Please select main.dol inside your extracted files sys folder.");

                var unsupported = new List<string>();
                if (randomizer.settings.skipSpatulaAnims)
                    unsupported.Add("Skip Spatula Animations AR Code");
                if (randomizer.settings.widescreen)
                    unsupported.Add("Widescreen Gecko Code");

                string filesFolder = Path.Combine(parentFolder, "files");

                return RandomizerLaunchPlanResult.Ok(new RandomizerLaunchPlan(
                    IsHmm: false,
                    GameFolderName: gameFolderName,
                    GameIniName: gameIniName,
                    BackupDir: filesFolder,
                    DestinationDir: filesFolder,
                    ModDir: null,
                    Mod: null,
                    UnsupportedCodes: unsupported));
            }
        }

        private static bool TryGetGameMetadata(
            int game,
            out string gameFolderName,
            out HMM_Game hmmGame,
            out string gameIniName)
        {
            switch (game)
            {
                case 0:
                    gameFolderName = "bfbb";
                    hmmGame = HMM_Game.BFBB;
                    gameIniName = "sb.ini";
                    return true;
                case 1:
                    gameFolderName = "scooby";
                    hmmGame = HMM_Game.Scooby;
                    gameIniName = "sd2.ini";
                    return true;
                case 2:
                    gameFolderName = "movie";
                    hmmGame = HMM_Game.Movie;
                    gameIniName = "sb04.ini";
                    return true;
                default:
                    gameFolderName = null;
                    hmmGame = HMM_Game.Null;
                    gameIniName = null;
                    return false;
            }
        }
    }
}
