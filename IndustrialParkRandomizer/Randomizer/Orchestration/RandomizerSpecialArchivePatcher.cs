using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using IndustrialPark.ArchiveEditors.Other;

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
            IProgressBar progressBar,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progressBar.PerformStep(" | Patching boot.hip...");
            PatchBootHip(backupDir, destinationDir, settings, runSettings, game, pickEntries, openHipFile, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            if (settings.PlayerSounds)
                PatchPlayerSoundHops(backupDir, destinationDir, openHipFile, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            progressBar.PerformStep(" | Patching mnu5.hip...");
            PatchMnu5Hip(backupDir, destinationDir, settings, openHipFile, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            progressBar.PerformStep(" | Patching mnu4.hip...");
            PatchMnu4Hip(backupDir, destinationDir, settings, openHipFile, cancellationToken);
        }

        public void PatchBootHip(
            string backupDir,
            string destinationDir,
            RandomizerSettings settings,
            RandomizerRunSettings runSettings,
            GameVersion? game,
            Dictionary<uint, uint> pickEntries,
            Func<string, Func<AssetKind, bool>, RandomizableArchive> openHipFile,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string bootPath = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "boot.hip");
            if (!File.Exists(bootPath))
                return;

            cancellationToken.ThrowIfCancellationRequested();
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
            {
                cancellationToken.ThrowIfCancellationRequested();
                SaveToDestination(backupDir, destinationDir, boot, cancellationToken);
            }
        }

        public void PatchPlayerSoundHops(
            string backupDir,
            string destinationDir,
            Func<string, Func<AssetKind, bool>, RandomizableArchive> openHipFile,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (string hopName in PlayerSoundHopNames)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string hopPath = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "sp", hopName);
                if (!File.Exists(hopPath))
                    continue;

                cancellationToken.ThrowIfCancellationRequested();
                using var hop = openHipFile(hopPath, null);
                hop.RandomizeSounds(false, limited: true);

                cancellationToken.ThrowIfCancellationRequested();
                SaveToDestination(backupDir, destinationDir, hop, cancellationToken);
            }
        }

        public void PatchMnu5Hip(
            string backupDir,
            string destinationDir,
            RandomizerSettings settings,
            Func<string, Func<AssetKind, bool>, RandomizableArchive> openHipFile,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!settings.restoreRobotLaugh && !settings.PlayerSounds)
                return;

            string mnu5Path = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "mn", "mnu5.hip");
            if (!File.Exists(mnu5Path))
                return;

            cancellationToken.ThrowIfCancellationRequested();
            using var mnu5 = openHipFile(mnu5Path, null);

            if (settings.restoreRobotLaugh)
                mnu5.RestoreRobotLaugh();

            if (settings.PlayerSounds)
                mnu5.RandomizeSounds(false, limited: true);

            cancellationToken.ThrowIfCancellationRequested();
            SaveToDestination(backupDir, destinationDir, mnu5, cancellationToken);
        }

        public void PatchMnu4Hip(
            string backupDir,
            string destinationDir,
            RandomizerSettings settings,
            Func<string, Func<AssetKind, bool>, RandomizableArchive> openHipFile,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!settings.widescreen && !settings.PlayerSounds)
                return;

            string mnu4Path = RandomizerPathMapper.ResolveSourceFile(backupDir, destinationDir, "mn", "mnu4.hip");
            if (!File.Exists(mnu4Path))
                return;

            cancellationToken.ThrowIfCancellationRequested();
            using var mnu4 = openHipFile(mnu4Path, null);

            if (settings.widescreen)
                mnu4.WidescreenMenu();

            if (settings.PlayerSounds)
                mnu4.RandomizeSounds(false, limited: true);

            cancellationToken.ThrowIfCancellationRequested();
            SaveToDestination(backupDir, destinationDir, mnu4, cancellationToken);
        }

        private static void SaveToDestination(
            string backupDir,
            string destinationDir,
            RandomizableArchive archive,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destPath = RandomizerPathMapper.MapToDestination(backupDir, destinationDir, archive.CurrentFilePath);
            var destDir = Path.GetDirectoryName(destPath);
            if (!Directory.Exists(destDir))
                Directory.CreateDirectory(destDir);
            archive.Save(destPath);
        }
    }
}
