using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Patches non-level special archives: boot.hip, player sound HOPs (sppa/spsb/spsc),
    /// mnu5.hip, and mnu4.hip.
    /// </summary>
    public sealed class RandomizerSpecialArchivePatcher
    {
        private static readonly string[] PlayerSoundHopNames = ["sppa.hop", "spsb.hop", "spsc.hop"];

        public void PatchAll(
            string backupDir,
            string destinationDir,
            RandomizerSettings settings,
            RandomizerRunSettings runSettings,
            GameVersion? game,
            Dictionary<uint, uint> pickEntries,
            Func<string, Func<AssetKind, bool>, RandomizableArchive> openHipFile,
            IProgressBar progressBar)
        {
            progressBar.PerformStep(" | Patching boot.hip...");
            PatchBootHip(backupDir, destinationDir, settings, runSettings, game, pickEntries, openHipFile);

            if (settings.PlayerSounds)
                PatchPlayerSoundHops(backupDir, destinationDir, openHipFile);

            progressBar.PerformStep(" | Patching mnu5.hip...");
            PatchMnu5Hip(backupDir, destinationDir, settings, openHipFile);

            progressBar.PerformStep(" | Patching mnu4.hip...");
            PatchMnu4Hip(backupDir, destinationDir, settings, openHipFile);
        }

        public void PatchBootHip(
            string backupDir,
            string destinationDir,
            RandomizerSettings settings,
            RandomizerRunSettings runSettings,
            GameVersion? game,
            Dictionary<uint, uint> pickEntries,
            Func<string, Func<AssetKind, bool>, RandomizableArchive> openHipFile)
        {
            string bootPath = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "boot.hip");
            if (!File.Exists(bootPath))
                return;

            using var boot = openHipFile(bootPath, null);
            boot.GetPickEntries(pickEntries);

            bool shouldSave = false;

            if (settings.Music)
            {
                if (game == GameVersion.N100F)
                    shouldSave |= boot.RandomizeSounds(false, true);
                else
                    shouldSave |= boot.RandomizePlaylist();
            }

            if (settings.bootHipLodtMulti)
                shouldSave |= boot.MultiplyLODT(settings.lodtValue);

            if (runSettings.UnlockCharacters)
            {
                boot.ProgImportHip("Utility", "patrick.hip");
                boot.ProgImportHip("Utility", "sandy.hip");
                shouldSave = true;
            }

            if (settings.RandomCharacters)
                shouldSave |= boot.RandomizePlayerOnSpawn();

            if (game == GameVersion.BFBB && settings.Textures)
            {
                boot.RemoveAsset(new AssetID("tiki_wooden.RW3"));
                shouldSave = true;
            }

            if (settings.PlayerSounds)
                shouldSave |= boot.RandomizeSounds(false, limited: true);

            if (shouldSave)
                SaveToDestination(backupDir, destinationDir, boot);
        }

        public void PatchPlayerSoundHops(
            string backupDir,
            string destinationDir,
            Func<string, Func<AssetKind, bool>, RandomizableArchive> openHipFile)
        {
            foreach (string hopName in PlayerSoundHopNames)
            {
                string hopPath = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "sp", hopName);
                if (!File.Exists(hopPath))
                    continue;

                using var hop = openHipFile(hopPath, null);
                hop.RandomizeSounds(false, limited: true);
                SaveToDestination(backupDir, destinationDir, hop);
            }
        }

        public void PatchMnu5Hip(
            string backupDir,
            string destinationDir,
            RandomizerSettings settings,
            Func<string, Func<AssetKind, bool>, RandomizableArchive> openHipFile)
        {
            if (!settings.restoreRobotLaugh && !settings.PlayerSounds)
                return;

            string mnu5Path = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "mn", "mnu5.hip");
            if (!File.Exists(mnu5Path))
                return;

            using var mnu5 = openHipFile(mnu5Path, null);

            if (settings.restoreRobotLaugh)
                mnu5.RestoreRobotLaugh();

            if (settings.PlayerSounds)
                mnu5.RandomizeSounds(false, limited: true);

            SaveToDestination(backupDir, destinationDir, mnu5);
        }

        public void PatchMnu4Hip(
            string backupDir,
            string destinationDir,
            RandomizerSettings settings,
            Func<string, Func<AssetKind, bool>, RandomizableArchive> openHipFile)
        {
            if (!settings.widescreen && !settings.PlayerSounds)
                return;

            string mnu4Path = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "mn", "mnu4.hip");
            if (!File.Exists(mnu4Path))
                return;

            using var mnu4 = openHipFile(mnu4Path, null);

            if (settings.widescreen)
                mnu4.WidescreenMenu();

            if (settings.PlayerSounds)
                mnu4.RandomizeSounds(false, limited: true);

            SaveToDestination(backupDir, destinationDir, mnu4);
        }

        private static void SaveToDestination(string backupDir, string destinationDir, RandomizableArchive archive)
        {
            var destPath = RandomizerPathMapper.MapToDestination(backupDir, destinationDir, archive.CurrentFilePath);
            var destDir = Path.GetDirectoryName(destPath);
            if (!Directory.Exists(destDir))
                Directory.CreateDirectory(destDir);
            archive.Save(destPath);
        }
    }
}
