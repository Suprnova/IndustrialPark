using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using NumericVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Randomizer
{
    public readonly record struct ScoobyPowerupSlot(
        string ArchivePath,
        string LevelName,
        uint PickupAssetId,
        NumericVector3 Position);

    public sealed class ScoobyPowerupPlanResult
    {
        private ScoobyPowerupPlanResult(
            bool isSuccess,
            IReadOnlyDictionary<string, Dictionary<uint, uint>> assignmentsByArchive,
            IReadOnlyList<uint> unplacedPowerups,
            RandomizerDiagnostic failureDiagnostic)
        {
            IsSuccess = isSuccess;
            AssignmentsByArchive = assignmentsByArchive;
            UnplacedPowerups = unplacedPowerups;
            FailureDiagnostic = failureDiagnostic;
        }

        public bool IsSuccess { get; }

        public IReadOnlyDictionary<string, Dictionary<uint, uint>> AssignmentsByArchive { get; }

        public IReadOnlyList<uint> UnplacedPowerups { get; }

        public RandomizerDiagnostic FailureDiagnostic { get; }

        public static ScoobyPowerupPlanResult Success(
            Dictionary<string, Dictionary<uint, uint>> assignmentsByArchive,
            IReadOnlyList<uint> unplacedPowerups) =>
            new(true, assignmentsByArchive, unplacedPowerups, failureDiagnostic: null);

        public static ScoobyPowerupPlanResult Failure(RandomizerDiagnostic failureDiagnostic) =>
            new(
                false,
                new Dictionary<string, Dictionary<uint, uint>>(StringComparer.OrdinalIgnoreCase),
                Array.Empty<uint>(),
                failureDiagnostic ?? throw new ArgumentNullException(nameof(failureDiagnostic)));
    }

    public static class ScoobyPowerupAssignmentPlanner
    {
        public static ScoobyPowerupPlanResult Plan(
            IReadOnlyList<ScoobyPowerupSlot> slots,
            IReadOnlyList<uint> powerupsTo,
            Random random,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(slots);
            ArgumentNullException.ThrowIfNull(random);

            cancellationToken.ThrowIfCancellationRequested();

            int slotCount = slots.Count;
            int itemCount = powerupsTo?.Count ?? 0;

            if (slotCount == 0)
            {
                var unplacedAll = itemCount == 0 ? Array.Empty<uint>() : powerupsTo.ToArray();
                return ScoobyPowerupPlanResult.Success(
                    new Dictionary<string, Dictionary<uint, uint>>(StringComparer.OrdinalIgnoreCase),
                    unplacedAll);
            }

            if (itemCount == 0)
            {
                var firstSlot = slots[0];
                string message = string.Format(
                    CultureInfo.InvariantCulture,
                    "Scooby power-up placement is unsatisfiable: the candidate pool is empty, leaving room '{0}' (pickup 0x{1:X8} at ({2:F2}, {3:F2}, {4:F2})) and {5} total slot(s) without valid placements.",
                    firstSlot.LevelName,
                    firstSlot.PickupAssetId,
                    firstSlot.Position.X,
                    firstSlot.Position.Y,
                    firstSlot.Position.Z,
                    slotCount);

                return ScoobyPowerupPlanResult.Failure(new RandomizerDiagnostic(
                    RandomizerDiagnosticCodes.UnsatisfiableScoobyPowerups,
                    message,
                    RandomizerDiagnosticSeverity.Error,
                    [firstSlot.PickupAssetId]));
            }

            if (itemCount < slotCount)
            {
                var rooms = slots.Select(s => s.LevelName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                string message = string.Format(
                    CultureInfo.InvariantCulture,
                    "Scooby power-up placement is unsatisfiable: {0} pickup slot(s) across room(s) [{1}] require more power-ups than the {2} item(s) available in the pool.",
                    slotCount,
                    string.Join(", ", rooms),
                    itemCount);

                return ScoobyPowerupPlanResult.Failure(new RandomizerDiagnostic(
                    RandomizerDiagnosticCodes.UnsatisfiableScoobyPowerups,
                    message,
                    RandomizerDiagnosticSeverity.Error,
                    slots.Select(s => s.PickupAssetId).ToArray()));
            }

            // Precompute valid candidate pool indices for every slot.
            var candidatesBySlot = new int[slotCount][];
            var candidateScratch = new List<int>(itemCount);
            var allowedCache = new Dictionary<uint, bool>();

            for (int slotIndex = 0; slotIndex < slotCount; slotIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var slot = slots[slotIndex];
                var sharpPos = new Vector3(slot.Position.X, slot.Position.Y, slot.Position.Z);
                candidateScratch.Clear();
                allowedCache.Clear();

                for (int itemIndex = 0; itemIndex < itemCount; itemIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    uint pickupId = powerupsTo[itemIndex];
                    if (!allowedCache.TryGetValue(pickupId, out bool isAllowed))
                    {
                        isAllowed = RandomizerHelper.ReplacementAllowed(slot.LevelName, (PickupReference)pickupId, sharpPos);
                        allowedCache[pickupId] = isAllowed;
                    }

                    if (isAllowed)
                        candidateScratch.Add(itemIndex);
                }

                if (candidateScratch.Count == 0)
                {
                    string message = string.Format(
                        CultureInfo.InvariantCulture,
                        "Scooby power-up placement is unsatisfiable: room '{0}' (pickup 0x{1:X8} at ({2:F2}, {3:F2}, {4:F2})) has no allowed power-up candidates in the pool of {5} item(s).",
                        slot.LevelName,
                        slot.PickupAssetId,
                        slot.Position.X,
                        slot.Position.Y,
                        slot.Position.Z,
                        itemCount);

                    return ScoobyPowerupPlanResult.Failure(new RandomizerDiagnostic(
                        RandomizerDiagnosticCodes.UnsatisfiableScoobyPowerups,
                        message,
                        RandomizerDiagnosticSeverity.Error,
                        [slot.PickupAssetId]));
                }

                var candidates = candidateScratch.ToArray();
                Shuffle(candidates, random);
                candidatesBySlot[slotIndex] = candidates;
            }

            // Order slots by fewest valid candidates first (MRV), with deterministic seeded tie-breaking.
            var slotOrder = new int[slotCount];
            var tieBreaker = new int[slotCount];
            for (int i = 0; i < slotCount; i++)
                slotOrder[i] = i;

            Shuffle(slotOrder, random);
            for (int i = 0; i < slotCount; i++)
                tieBreaker[slotOrder[i]] = i;

            Array.Sort(slotOrder, (a, b) =>
            {
                int cmp = candidatesBySlot[a].Length.CompareTo(candidatesBySlot[b].Length);
                return cmp != 0 ? cmp : tieBreaker[a].CompareTo(tieBreaker[b]);
            });

            // Exact randomized maximum bipartite matching via Kuhn's augmenting-path DFS.
            var matchedSlotForItem = new int[itemCount];
            Array.Fill(matchedSlotForItem, -1);

            var matchedItemForSlot = new int[slotCount];
            Array.Fill(matchedItemForSlot, -1);

            var visitedItemGeneration = new int[itemCount];
            int generation = 0;

            bool TryAugment(int slotIndex, int currentGen)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int[] candidates = candidatesBySlot[slotIndex];

                // Fast greedy pass: prefer any currently unmatched candidate.
                for (int i = 0; i < candidates.Length; i++)
                {
                    int itemIndex = candidates[i];
                    if (matchedSlotForItem[itemIndex] == -1)
                    {
                        matchedSlotForItem[itemIndex] = slotIndex;
                        matchedItemForSlot[slotIndex] = itemIndex;
                        return true;
                    }
                }

                // Augmenting-path pass: reassign already-matched items to free a slot.
                for (int i = 0; i < candidates.Length; i++)
                {
                    int itemIndex = candidates[i];
                    if (visitedItemGeneration[itemIndex] == currentGen)
                        continue;

                    visitedItemGeneration[itemIndex] = currentGen;
                    int occupyingSlot = matchedSlotForItem[itemIndex];
                    if (occupyingSlot == -1 || TryAugment(occupyingSlot, currentGen))
                    {
                        matchedSlotForItem[itemIndex] = slotIndex;
                        matchedItemForSlot[slotIndex] = itemIndex;
                        return true;
                    }
                }

                return false;
            }

            for (int orderIndex = 0; orderIndex < slotCount; orderIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int slotIndex = slotOrder[orderIndex];
                generation++;

                if (!TryAugment(slotIndex, generation))
                {
                    var blockedSlot = slots[slotIndex];
                    var bottleneckRooms = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { blockedSlot.LevelName };
                    var bottleneckAssetIds = new List<uint> { blockedSlot.PickupAssetId };
                    int reachableItems = 0;

                    for (int itemIndex = 0; itemIndex < itemCount; itemIndex++)
                    {
                        if (visitedItemGeneration[itemIndex] == generation)
                        {
                            reachableItems++;
                            int ownerSlot = matchedSlotForItem[itemIndex];
                            if (ownerSlot >= 0)
                            {
                                bottleneckRooms.Add(slots[ownerSlot].LevelName);
                                bottleneckAssetIds.Add(slots[ownerSlot].PickupAssetId);
                            }
                        }
                    }

                    string message = string.Format(
                        CultureInfo.InvariantCulture,
                        "Scooby power-up placement is unsatisfiable: room '{0}' (pickup 0x{1:X8} at ({2:F2}, {3:F2}, {4:F2})) could not be assigned without violating room rules (constrained room(s) [{5}] compete for only {6} compatible pool item(s)).",
                        blockedSlot.LevelName,
                        blockedSlot.PickupAssetId,
                        blockedSlot.Position.X,
                        blockedSlot.Position.Y,
                        blockedSlot.Position.Z,
                        string.Join(", ", bottleneckRooms.OrderBy(r => r, StringComparer.OrdinalIgnoreCase)),
                        reachableItems);

                    return ScoobyPowerupPlanResult.Failure(new RandomizerDiagnostic(
                        RandomizerDiagnosticCodes.UnsatisfiableScoobyPowerups,
                        message,
                        RandomizerDiagnosticSeverity.Error,
                        bottleneckAssetIds));
                }
            }

            var assignmentsByArchive = new Dictionary<string, Dictionary<uint, uint>>(StringComparer.OrdinalIgnoreCase);
            for (int slotIndex = 0; slotIndex < slotCount; slotIndex++)
            {
                var slot = slots[slotIndex];
                uint assignedPickupId = powerupsTo[matchedItemForSlot[slotIndex]];

                if (!assignmentsByArchive.TryGetValue(slot.ArchivePath, out var archiveAssignments))
                {
                    archiveAssignments = new Dictionary<uint, uint>();
                    assignmentsByArchive[slot.ArchivePath] = archiveAssignments;
                }

                archiveAssignments[slot.PickupAssetId] = assignedPickupId;
            }

            var unplacedPowerups = new List<uint>(Math.Max(0, itemCount - slotCount));
            for (int itemIndex = 0; itemIndex < itemCount; itemIndex++)
            {
                if (matchedSlotForItem[itemIndex] == -1)
                    unplacedPowerups.Add(powerupsTo[itemIndex]);
            }

            return ScoobyPowerupPlanResult.Success(assignmentsByArchive, unplacedPowerups);
        }

        private static void Shuffle(int[] values, Random random)
        {
            for (int i = values.Length - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (values[i], values[j]) = (values[j], values[i]);
            }
        }
    }
}
