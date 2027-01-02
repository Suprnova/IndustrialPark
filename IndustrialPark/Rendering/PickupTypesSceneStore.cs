using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Rendering;

internal sealed class PickupTypesSceneStore
{
    private readonly object syncLock = new();
    private readonly Dictionary<uint, PickupTypeRenderEntry> unscopedEntries = new();
    private readonly List<object> sourceOrder = new();
    private readonly Dictionary<object, PickupTypeRenderEntry[]> sources = new();
    private volatile FrozenDictionary<uint, PickupTypeRenderEntry> readSnapshot = FrozenDictionary<uint, PickupTypeRenderEntry>.Empty;

    public void RegisterPickupTypeEntries(IEnumerable<PickupTypeRenderEntry> entries, bool clearExisting = true)
    {
        lock (syncLock)
        {
            if (clearExisting)
                unscopedEntries.Clear();

            if (entries != null)
            {
                foreach (PickupTypeRenderEntry entry in entries)
                    unscopedEntries[entry.PickupHash] = entry;
            }

            RebuildEntriesLocked();
        }
    }

    public void RegisterPickupTypeEntries(object source, IEnumerable<PickupTypeRenderEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(source);

        PickupTypeRenderEntry[] snapshot = entries != null ? entries.ToArray() : Array.Empty<PickupTypeRenderEntry>();
        lock (syncLock)
        {
            if (!sources.ContainsKey(source))
                sourceOrder.Add(source);
            sources[source] = snapshot;
            RebuildEntriesLocked();
        }
    }

    public void UnregisterPickupTypeEntries(IEnumerable<PickupTypeRenderEntry> entries)
    {
        if (entries == null)
            return;

        lock (syncLock)
        {
            foreach (PickupTypeRenderEntry entry in entries)
                unscopedEntries.Remove(entry.PickupHash);

            RebuildEntriesLocked();
        }
    }

    public void UnregisterPickupTypeEntries(object source)
    {
        if (source == null)
            return;

        lock (syncLock)
        {
            if (!sources.Remove(source))
                return;

            sourceOrder.Remove(source);
            RebuildEntriesLocked();
        }
    }

    public void SetPickupTypeEntry(PickupTypeRenderEntry entry)
    {
        lock (syncLock)
        {
            unscopedEntries[entry.PickupHash] = entry;
            RebuildEntriesLocked();
        }
    }

    public void ClearPickupTypeEntries()
    {
        lock (syncLock)
        {
            unscopedEntries.Clear();
            sources.Clear();
            sourceOrder.Clear();
            readSnapshot = FrozenDictionary<uint, PickupTypeRenderEntry>.Empty;
        }
    }

    public bool TryGetPickupType(uint pickupHash, out PickupTypeRenderEntry entry) =>
        readSnapshot.TryGetValue(pickupHash, out entry);

    public bool ContainsPickupTypeEntry(uint pickupHash) =>
        readSnapshot.ContainsKey(pickupHash);

    private void RebuildEntriesLocked()
    {
        int estimatedCount = unscopedEntries.Count;
        for (int i = 0; i < sourceOrder.Count; i++)
            estimatedCount += sources[sourceOrder[i]].Length;

        if (estimatedCount == 0)
        {
            readSnapshot = FrozenDictionary<uint, PickupTypeRenderEntry>.Empty;
            return;
        }

        var rebuilt = new Dictionary<uint, PickupTypeRenderEntry>(estimatedCount);
        foreach (KeyValuePair<uint, PickupTypeRenderEntry> pair in unscopedEntries)
            rebuilt[pair.Key] = pair.Value;

        for (int i = 0; i < sourceOrder.Count; i++)
        {
            PickupTypeRenderEntry[] sourceEntries = sources[sourceOrder[i]];
            for (int j = 0; j < sourceEntries.Length; j++)
            {
                PickupTypeRenderEntry entry = sourceEntries[j];
                rebuilt[entry.PickupHash] = entry;
            }
        }

        readSnapshot = rebuilt.Count == 0
            ? FrozenDictionary<uint, PickupTypeRenderEntry>.Empty
            : rebuilt.ToFrozenDictionary();
    }
}
