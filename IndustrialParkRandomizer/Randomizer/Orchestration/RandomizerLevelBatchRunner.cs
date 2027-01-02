using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Executes the per-level randomization batch loop: companion HOP import, pre-pass hooks,
    /// warp/Scooby progression passes, archive randomization, saving, in-place HOP cleanup,
    /// and unplaced Scooby powerup diagnostics.
    /// </summary>
    public sealed class RandomizerLevelBatchRunner
    {
        public sealed class BatchRunResult
        {
            public List<(string SourceLevel, string OriginalDestination, string NewDestination)> WarpRandomizerOutput { get; } = new();
            public List<string> ImportedRelativeHops { get; } = new();
        }

        public BatchRunResult RunBatch(
            IReadOnlyList<string> hipPaths,
            string backupDir,
            string destinationDir,
            RandomizerSettings settings,
            RandomizerRunSettings runSettings,
            GameVersion? game,
            List<string> toSkip,
            List<string> warpNames,
            HashSet<string> uniqueWarpNames,
            Dictionary<string, List<string>> markerNames,
            HashSet<PickupReference> powerupsFrom,
            List<uint> powerupsTo,
            Dictionary<uint, List<AssetHost>> tokens,
            Dictionary<uint, uint> pickEntries,
            IReadOnlyDictionary<string, Dictionary<uint, Vector3>> precomputedScoobyPickupPositions,
            IReadOnlyDictionary<string, Dictionary<uint, uint>> plannedScoobyPowerupAssignments,
            RandomizerDirectoryScanner scanner,
            Func<string, Func<AssetKind, bool>, RandomizableArchive> openHipFile,
            IProgressBar progressBar,
            IRandomizerHost host,
            CancellationToken cancellationToken)
        {
            var result = new BatchRunResult();
            var warpRandomizerOutput = result.WarpRandomizerOutput;
            bool isInPlace = RandomizerPathMapper.IsInPlace(backupDir, destinationDir);

            foreach (string hipPath in hipPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var hip = openHipFile(hipPath, null);

                progressBar.PerformStep($" | Randomizing {Path.GetFileNameWithoutExtension(hip.CurrentFilePath)}...");

                string hopPath = Path.ChangeExtension(hipPath, ".HOP");

                if (File.Exists(hopPath))
                {
                    hip.Transformer.ImportHip(hopPath, true, knownGame: hip.Game);
                    result.ImportedRelativeHops.Add(RandomizerPathMapper.GetRelativePathFromSource(backupDir, destinationDir, hopPath));
                }

                if (runSettings.UnlockCharacters)
                {
                    hip.UnimportCharacters();
                    hip.FixTreedome();
                }

                if (game == GameVersion.BFBB && (runSettings.UnlockCharacters || settings.disableCutscenes))
                    hip.KillFinalBossCutscenes();

                if (settings.Warps && !scanner.IsWarpExcludedFile(hip.CurrentFilePath, runSettings.SkipFilesWarps))
                    hip.SetWarpNames(toSkip, ref warpNames, ref warpRandomizerOutput, uniqueWarpNames, ref markerNames);

                if (game == GameVersion.N100F)
                {
                    if (settings.Hedge1_UnlockGate)
                        hip.Hedge1_UnlockGate();
                    if (settings.Wreck1_Softlock)
                        hip.Wreck1_Softlock();
                    if (settings.Aghast1_PlungersWork)
                        hip.Aghast1_PlungersOnDeck();
                    if (settings.Cellar1_UnlockDoor)
                        hip.UnlockCellar1Door();
                    if (settings.Unlock_Groundskeeper)
                        hip.UnlockGroundskeeper();

                    if (settings.Pickups) // scooby pickup positions should be before power ups
                    {
                        if (precomputedScoobyPickupPositions != null &&
                            precomputedScoobyPickupPositions.TryGetValue(hipPath, out var plannedPositions))
                        {
                            hip.ApplyScoobyPickupPositions(plannedPositions, cancellationToken);
                        }
                        else
                        {
                            hip.RandomizePickupPositions(settings.Skip_Springs);
                        }
                    }

                    if (settings.Power_Up_Levels_Scooby)
                    {
                        Dictionary<uint, uint> archiveAssignments = null;
                        plannedScoobyPowerupAssignments?.TryGetValue(hipPath, out archiveAssignments);
                        hip.RandomizePowerupLevels(
                            powerupsFrom,
                            powerupsTo,
                            settings.Power_Up_Levels_Scooby_Hints,
                            tokens,
                            pickEntries,
                            archiveAssignments,
                            cancellationToken);
                    }

                    if (settings.DontLookDown_Softlock)
                        hip.AddWarpGateToDontLookDown2();
                    if (settings.Redbeard_Softlock)
                        hip.AddWarpGateToRedbeard();
                }

                hip.Randomize(settings);

                progressBar.PerformStep($" | Saving {Path.GetFileNameWithoutExtension(hip.CurrentFilePath)}...");

                var destPath = RandomizerPathMapper.MapToDestination(backupDir, destinationDir, hip.CurrentFilePath);
                var destDir = Path.GetDirectoryName(destPath);
                if (!Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);
                hip.Save(destPath);

                if (isInPlace && File.Exists(hopPath))
                    File.Delete(hopPath);
            }

            if (settings.Power_Up_Levels_Scooby && powerupsTo != null && powerupsTo.Count != 0)
            {
                var unplaced = powerupsTo.ToArray();
                var message = $"There was an error with the Scooby Powerups randomizer: {string.Join(", ", unplaced.Select(a => $"0x{a:X8}"))} were not placed.";
                host.ReportDiagnostic(new RandomizerDiagnostic(
                    RandomizerDiagnosticCodes.UnplacedScoobyPowerups,
                    message,
                    RandomizerDiagnosticSeverity.Warning,
                    unplaced));
            }

            return result;
        }
    }
}
