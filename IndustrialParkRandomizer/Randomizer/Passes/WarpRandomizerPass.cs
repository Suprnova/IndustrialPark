using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using static IndustrialPark.Randomizer.RandomizerHelper;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Randomizes inter-level warp portals (PORT) and warp destination markers.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class WarpRandomizerPass
    {
        private readonly IRandomizerArchiveContext context;

        public WarpRandomizerPass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public List<(AssetHost Host, PortalAsset Portal)> ValidWarpHosts(List<string> toSkip) =>
            context.GetEvilHopHostsByType<PortalAsset>(AssetType.Portal)
                .Where(p => !IsWarpToSameLevel(context.LevelName, p.Asset.SceneId) &&
                            !PortInToSkip(context.Game, context.LevelName, p.Host.AssetName, p.Asset.SceneId, toSkip))
                .ToList();

        public List<string> GetWarpNames(List<string> toSkip) =>
            ValidWarpHosts(toSkip).Select(p => p.Portal.SceneId).ToList();

        public bool ShouldFillWithUnique(List<string> items)
        {
            if (items.Count == 0)
                return true;
            for (int i = 0; i < items.Count; i++)
                if (!IsWarpToSameLevel(context.LevelName, items[i]))
                    return false;
            return true;
        }

        public bool SetWarpNames(
            List<string> toSkip,
            ref List<string> warpNames,
            ref List<(string, string, string)> warpRandomizerOutput,
            HashSet<string> unique,
            ref Dictionary<string, List<string>> markerNames)
        {
            var warpsRandomizer = ValidWarpHosts(toSkip);
            var modifiedHosts = new List<AssetHost>(warpsRandomizer.Count);

            if (warpsRandomizer.Count > 0)
            {
                var pool = new IndexedWarpPool(warpNames, context.LevelName);
                string[] sortedUnique = null;

                foreach (var (host, port) in warpsRandomizer)
                {
                    if (pool.EligibleCount == 0 && unique.Count > 0)
                    {
                        sortedUnique ??= unique.OrderBy(x => x).ToArray();
                        pool.AppendRange(sortedUnique);
                    }

                    if (pool.EligibleCount == 0)
                        continue;

                    int index = context.Random.Next(0, pool.EligibleCount);
                    string chosenWarp = pool.GetEligibleByRank(index);

                    warpRandomizerOutput.Add((context.LevelName.ToUpper(), port.SceneId.ToUpper(), chosenWarp.ToUpper()));

                    port.SceneId = chosenWarp;
                    port.Angle = NextRandomFloat(context.Random, 0f, 360f);
                    port.MarkerId = default;

                    if (markerNames.TryGetValue(port.SceneId.ToLower(), out var localMarkerNames))
                    {
                        if (localMarkerNames.Count == 0 && context.Game == GameVersion.N100F)
                            localMarkerNames.AddRange(GetMarkerNamesScooby(chosenWarp));

                        if (localMarkerNames.Count > 0)
                        {
                            var mrkrIndex = context.Random.Next(0, localMarkerNames.Count);
                            port.MarkerId = new AssetId(BKDRHash.Calculate(localMarkerNames[mrkrIndex]));
                            localMarkerNames.RemoveAt(mrkrIndex);
                        }
                    }

                    pool.RemoveFirstOccurrence(chosenWarp);
                    modifiedHosts.Add(host);
                }

                pool.CompactInto(warpNames);
            }

            context.CommitAssetHosts(modifiedHosts);

            if (context.Game == GameVersion.N100F && context.LevelName == "w026")
            {
                context.RemoveAsset(new AssetID("BLOCKER_SO"));
                context.RemoveAsset(new AssetID("GUM_COND"));
            }

            return modifiedHosts.Count != 0;
        }

        private sealed class IndexedWarpPool
        {
            private readonly string levelName;
            private readonly Dictionary<string, Queue<int>> eligibleSlotsByName;
            private string[] entries;
            private bool[] active;
            private int[] bit;
            private int count;
            private int activeCount;
            private int eligibleCount;
            private int highestPowerOfTwo;

            public int EligibleCount => eligibleCount;

            public IndexedWarpPool(List<string> initialWarpNames, string levelName)
            {
                this.levelName = levelName;
                int initialCount = initialWarpNames.Count;
                count = initialCount;
                activeCount = initialCount;
                highestPowerOfTwo = ComputeHighestPowerOfTwo(initialCount);

                entries = initialCount > 0 ? new string[initialCount] : Array.Empty<string>();
                active = initialCount > 0 ? new bool[initialCount] : Array.Empty<bool>();
                bit = new int[initialCount + 1];
                eligibleSlotsByName = new Dictionary<string, Queue<int>>(StringComparer.Ordinal);

                for (int slot = 0; slot < initialCount; slot++)
                {
                    string name = initialWarpNames[slot];
                    entries[slot] = name;
                    active[slot] = true;

                    if (!IsWarpToSameLevel(levelName, name))
                    {
                        eligibleCount++;
                        bit[slot + 1] = 1;
                        EnqueueEligibleSlot(name, slot);
                    }
                }

                for (int i = 1; i <= initialCount; i++)
                {
                    int parent = i + (i & -i);
                    if (parent <= initialCount)
                        bit[parent] += bit[i];
                }
            }

            public void AppendRange(string[] items)
            {
                if (items.Length == 0)
                    return;

                int oldCount = count;
                int newCount = oldCount + items.Length;
                EnsureCapacity(newCount);

                count = newCount;
                activeCount += items.Length;
                highestPowerOfTwo = ComputeHighestPowerOfTwo(newCount);

                for (int i = 0; i < items.Length; i++)
                {
                    int slot = oldCount + i;
                    string name = items[i];
                    entries[slot] = name;
                    active[slot] = true;

                    if (!IsWarpToSameLevel(levelName, name))
                    {
                        eligibleCount++;
                        EnqueueEligibleSlot(name, slot);
                        AddToFenwick(slot + 1, 1);
                    }
                }
            }

            public string GetEligibleByRank(int rank)
            {
                int pos = 0;
                int remaining = rank;
                for (int step = highestPowerOfTwo; step != 0; step >>= 1)
                {
                    int next = pos + step;
                    if (next <= count && bit[next] <= remaining)
                    {
                        pos = next;
                        remaining -= bit[next];
                    }
                }

                return entries[pos];
            }

            public void RemoveFirstOccurrence(string warpName)
            {
                var queue = eligibleSlotsByName[warpName];
                int slot = queue.Dequeue();
                active[slot] = false;
                activeCount--;
                eligibleCount--;
                AddToFenwick(slot + 1, -1);
            }

            public void CompactInto(List<string> destination)
            {
                destination.Clear();
                if (destination.Capacity < activeCount)
                    destination.Capacity = activeCount;

                for (int slot = 0; slot < count; slot++)
                {
                    if (active[slot])
                        destination.Add(entries[slot]);
                }
            }

            private void EnqueueEligibleSlot(string name, int slot)
            {
                if (!eligibleSlotsByName.TryGetValue(name, out var queue))
                {
                    queue = new Queue<int>();
                    eligibleSlotsByName[name] = queue;
                }

                queue.Enqueue(slot);
            }

            private void EnsureCapacity(int requiredCount)
            {
                if (requiredCount <= entries.Length)
                    return;

                int newCapacity = entries.Length == 0 ? 4 : entries.Length * 2;
                if (newCapacity < requiredCount)
                    newCapacity = requiredCount;

                Array.Resize(ref entries, newCapacity);
                Array.Resize(ref active, newCapacity);

                if (eligibleCount == 0)
                {
                    bit = new int[newCapacity + 1];
                }
                else
                {
                    bit = new int[newCapacity + 1];
                    foreach (var queue in eligibleSlotsByName.Values)
                    {
                        foreach (int slot in queue)
                            bit[slot + 1] = 1;
                    }

                    for (int i = 1; i <= requiredCount; i++)
                    {
                        int parent = i + (i & -i);
                        if (parent <= requiredCount)
                            bit[parent] += bit[i];
                    }
                }
            }

            private void AddToFenwick(int index, int delta)
            {
                for (int i = index; i <= count; i += i & -i)
                    bit[i] += delta;
            }

            private static int ComputeHighestPowerOfTwo(int value)
            {
                if (value <= 0)
                    return 0;

                return 1 << (31 - BitOperations.LeadingZeroCount((uint)value));
            }
        }
    }
}
