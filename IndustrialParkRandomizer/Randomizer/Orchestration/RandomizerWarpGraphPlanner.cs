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
    /// Handles pass-1 metadata scanning (warps, marker names, monster tokens, Scooby pickup/powerup slots),
    /// warp pool normalization, and Neo4j Cypher warp log generation.
    /// </summary>
    public sealed class RandomizerWarpGraphPlanner
    {
        internal static readonly Func<AssetKind, bool> MetadataOnlyFilter = static _ => false;
        private static readonly Func<AssetKind, bool> Pass1WarpsOnlyFilter = static kind => kind.AssetType == AssetType.Portal;
        private static readonly Func<AssetKind, bool> Pass1TokensOnlyFilter = static kind =>
            kind.AssetType == AssetType.Model || kind.AssetType == AssetType.Texture;
        private static readonly Func<AssetKind, bool> Pass1PickupsOnlyFilter = static kind => kind.AssetType == AssetType.Pickup;
        private static readonly Func<AssetKind, bool> Pass1WarpsAndTokensFilter = static kind =>
            kind.AssetType == AssetType.Portal ||
            kind.AssetType == AssetType.Model ||
            kind.AssetType == AssetType.Texture;
        private static readonly Func<AssetKind, bool> Pass1WarpsAndPickupsFilter = static kind =>
            kind.AssetType == AssetType.Portal ||
            kind.AssetType == AssetType.Pickup;
        private static readonly Func<AssetKind, bool> Pass1TokensAndPickupsFilter = static kind =>
            kind.AssetType == AssetType.Model ||
            kind.AssetType == AssetType.Texture ||
            kind.AssetType == AssetType.Pickup;
        private static readonly Func<AssetKind, bool> Pass1WarpsTokensAndPickupsFilter = static kind =>
            kind.AssetType == AssetType.Portal ||
            kind.AssetType == AssetType.Model ||
            kind.AssetType == AssetType.Texture ||
            kind.AssetType == AssetType.Pickup;

        public sealed class Pass1ScanResult
        {
            public GameVersion? Game { get; set; }
            public Platform? Platform { get; set; }
            public List<string> WarpNames { get; } = new();
            public HashSet<string> UniqueWarpNames { get; } = new();
            public Dictionary<string, List<string>> MarkerNames { get; } = new();
            public Dictionary<uint, List<AssetHost>> Tokens { get; set; }
            public List<ScoobyPowerupSlot> ScoobyPowerupSlots { get; set; }
            public Dictionary<string, Dictionary<uint, Vector3>> PrecomputedScoobyPickupPositions { get; set; }
        }

        public static Func<AssetKind, bool> SelectPass1Filter(bool needsWarps, bool needsTokens, bool needsScoobyPowerups) =>
            (needsWarps, needsTokens, needsScoobyPowerups) switch
            {
                (true, true, true) => Pass1WarpsTokensAndPickupsFilter,
                (true, true, false) => Pass1WarpsAndTokensFilter,
                (true, false, true) => Pass1WarpsAndPickupsFilter,
                (true, false, false) => Pass1WarpsOnlyFilter,
                (false, true, true) => Pass1TokensAndPickupsFilter,
                (false, true, false) => Pass1TokensOnlyFilter,
                (false, false, true) => Pass1PickupsOnlyFilter,
                (false, false, false) => MetadataOnlyFilter
            };

        public Pass1ScanResult ScanPass1Metadata(
            IReadOnlyList<string> hipPaths,
            RandomizerSettings settings,
            RandomizerRunSettings runSettings,
            List<string> toSkip,
            HashSet<PickupReference> powerupsFrom,
            RandomizerDirectoryScanner scanner,
            Func<string, Func<AssetKind, bool>, RandomizableArchive> openHipFile,
            IProgressBar progressBar,
            CancellationToken cancellationToken)
        {
            var result = new Pass1ScanResult
            {
                ScoobyPowerupSlots = settings.Power_Up_Levels_Scooby ? new List<ScoobyPowerupSlot>() : null,
                PrecomputedScoobyPickupPositions = settings.Power_Up_Levels_Scooby && settings.Pickups
                    ? new Dictionary<string, Dictionary<uint, Vector3>>(StringComparer.OrdinalIgnoreCase)
                    : null
            };

            bool platformVerified = false;

            foreach (string hipPath in hipPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(hipPath);
                string levelName = fileNameWithoutExtension.ToLowerInvariant();
                bool needsWarps = settings.Warps && !scanner.IsWarpExcludedFile(hipPath, runSettings.SkipFilesWarps);
                bool needsTokens = settings.Include_MonsterTokens && (!platformVerified || result.Game == GameVersion.N100F) && levelName != "h003";
                bool needsScoobyPowerups = settings.Power_Up_Levels_Scooby && (!platformVerified || result.Game == GameVersion.N100F) && levelName != "s005";

                if (!needsWarps && !needsTokens && !needsScoobyPowerups && platformVerified)
                {
                    progressBar.PerformStep($" | Skipping {fileNameWithoutExtension}...");
                    continue;
                }

                var pass1Filter = SelectPass1Filter(needsWarps, needsTokens, needsScoobyPowerups);
                using var hip = openHipFile(hipPath, pass1Filter);

                progressBar.PerformStep($" | Opening {Path.GetFileNameWithoutExtension(hip.CurrentFilePath)}...");

                if (!platformVerified)
                {
                    result.Game = hip.Game;
                    result.Platform = hip.Platform;
                    platformVerified = true;
                    if (result.Game == GameVersion.N100F)
                        result.Tokens = new Dictionary<uint, List<AssetHost>>();
                }

                if (needsWarps)
                {
                    result.WarpNames.AddRange(hip.GetWarpNames(toSkip));
                    var localMarkerNames =
                        result.Game == GameVersion.BFBB ? RandomizerHelper.GetMarkerNamesBfbb(levelName) :
                        result.Game == GameVersion.N100F ? RandomizerHelper.GetMarkerNamesScooby(levelName) :
                        [];
                    if (localMarkerNames.Length != 0)
                    {
                        if (!result.MarkerNames.ContainsKey(levelName))
                            result.MarkerNames[levelName] = [];
                        result.MarkerNames[levelName].AddRange(localMarkerNames);
                    }
                }

                if (needsTokens)
                    hip.GetMonsterTokens(result.Tokens);

                if (needsScoobyPowerups && result.Game == GameVersion.N100F)
                {
                    Dictionary<uint, Vector3> plannedPositions = null;
                    if (result.PrecomputedScoobyPickupPositions != null)
                    {
                        plannedPositions = hip.PlanScoobyPickupPositions(settings.Skip_Springs, cancellationToken);
                        if (plannedPositions != null)
                            result.PrecomputedScoobyPickupPositions[hipPath] = plannedPositions;
                    }

                    hip.CollectScoobyPowerupSlots(powerupsFrom, plannedPositions, result.ScoobyPowerupSlots, cancellationToken);
                }
            }

            if (settings.Warps)
                NormalizeWarpNames(result.WarpNames, result.UniqueWarpNames);

            return result;
        }

        public static void NormalizeWarpNames(List<string> warpNames, HashSet<string> uniqueWarpNames)
        {
            foreach (string s in warpNames)
                uniqueWarpNames.Add(s);
            warpNames.Clear();
            warpNames.AddRange(uniqueWarpNames.OrderBy(w => w, StringComparer.Ordinal));
        }

        public static void WriteWarpLog(
            IReadOnlyList<(string SourceLevel, string OriginalDestination, string NewDestination)> warpRandomizerOutput,
            string destinationDir)
        {
            Directory.CreateDirectory(destinationDir);
            using StreamWriter streamWriter = new StreamWriter(new FileStream(Path.Combine(destinationDir, "warps_log.txt"), FileMode.Create));
            HashSet<string> uniqueNames = new HashSet<string>();
            foreach (var s in warpRandomizerOutput)
                uniqueNames.Add(s.SourceLevel);

            streamWriter.WriteLine($"// Warps randomizer log:");
            streamWriter.WriteLine($"// Format is: (Level)-[Default Warp Destination]->(New Warp Destination)");
            streamWriter.WriteLine($"// This log is actually a script in the Cypher Query Language, which can be used to generate a graph in Neo4j.");
            streamWriter.WriteLine();
            streamWriter.WriteLine($"// Total amount of rooms: {uniqueNames.Count}");
            streamWriter.WriteLine($"// Total amount of warps: {warpRandomizerOutput.Count}");

            var roomsPerWarpCount = GetRoomsPerWarpCount(warpRandomizerOutput);
            foreach (var key in roomsPerWarpCount.Keys.OrderBy(k => k))
                streamWriter.WriteLine($"// Number of rooms reached by {key} warps: {roomsPerWarpCount[key]}");
            streamWriter.WriteLine();

            streamWriter.WriteLine($"CREATE");
            foreach (var s in uniqueNames)
                streamWriter.WriteLine($"({s}: Level {{ name: '{s}'}} ),");
            for (int i = 0; i < warpRandomizerOutput.Count - 1; i++)
            {
                var s = warpRandomizerOutput[i];
                streamWriter.WriteLine($"({s.SourceLevel})-[:{s.OriginalDestination}]->({s.NewDestination}),");
            }
            var c = warpRandomizerOutput[warpRandomizerOutput.Count - 1];
            streamWriter.WriteLine($"({c.SourceLevel})-[:{c.OriginalDestination}]->({c.NewDestination})");
        }

        public static Dictionary<int, int> GetRoomsPerWarpCount(
            IReadOnlyList<(string SourceLevel, string OriginalDestination, string NewDestination)> warpRandomizerOutput)
        {
            var step1 = new Dictionary<string, int>();
            foreach ((_, _, var dest) in warpRandomizerOutput)
            {
                if (!step1.ContainsKey(dest))
                    step1[dest] = 0;
                step1[dest]++;
            }
            var step2 = new Dictionary<int, int>();
            foreach (var count in step1.Values)
            {
                if (!step2.ContainsKey(count))
                    step2[count] = 0;
                step2[count]++;
            }
            return step2;
        }
    }
}
