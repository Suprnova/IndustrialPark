using IndustrialPark.Assets;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace IndustrialPark;

internal sealed class PickupTableSceneStore : IPickupTableLookup
{
    private readonly object syncLock = new();
    private readonly Dictionary<uint, uint> pickEntries = new();
    private readonly Dictionary<uint, uint> unscopedPickEntries = new();
    private readonly List<object> pickSourceOrder = new();
    private readonly Dictionary<object, PickupTableEntry[]> pickSources = new();
    private volatile FrozenDictionary<uint, uint> readSnapshot = FrozenDictionary<uint, uint>.Empty;
    private int pickupTableVersion;

    public int PickupTableVersion => Volatile.Read(ref pickupTableVersion);

    /// <summary>
    /// Legacy mutable backing dictionary exposed for <see cref="AssetPICK.pickEntries"/> compatibility.
    /// Direct writes to this dictionary bypass <see cref="PickupTableVersion"/> and the lock-free read snapshot;
    /// callers should prefer <see cref="SetPickEntry"/>, <see cref="RegisterPickEntries(IEnumerable{PickupTableEntry}, bool)"/>,
    /// or <see cref="ClearPickEntries"/>.
    /// </summary>
    public Dictionary<uint, uint> PickEntriesBacking => pickEntries;

    public void RegisterPickEntries(IEnumerable<EntryPICK> entries, bool clearExisting = true) =>
        RegisterPickEntries(
            entries?.Select(e => new PickupTableEntry(e.PickupHash, e.Model)),
            clearExisting);

    public void RegisterPickEntries(IEnumerable<PickupTableEntry> entries, bool clearExisting = true)
    {
        lock (syncLock)
        {
            if (clearExisting)
                unscopedPickEntries.Clear();

            if (entries != null)
            {
                foreach (PickupTableEntry entry in entries)
                    unscopedPickEntries[entry.PickupHash] = entry.ModelAssetId;
            }

            RebuildPickEntriesLocked();
        }
    }

    public void RegisterPickEntries(object source, IEnumerable<EntryPICK> entries) =>
        RegisterPickEntries(
            source,
            entries?.Select(e => new PickupTableEntry(e.PickupHash, e.Model)));

    public void RegisterPickEntries(object source, IEnumerable<PickupTableEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(source);

        PickupTableEntry[] snapshot = entries != null ? entries.ToArray() : Array.Empty<PickupTableEntry>();
        lock (syncLock)
        {
            if (!pickSources.ContainsKey(source))
                pickSourceOrder.Add(source);
            pickSources[source] = snapshot;
            RebuildPickEntriesLocked();
        }
    }

    public void UnregisterPickEntries(IEnumerable<EntryPICK> entries) =>
        UnregisterPickEntries(entries?.Select(e => new PickupTableEntry(e.PickupHash, e.Model)));

    public void UnregisterPickEntries(IEnumerable<PickupTableEntry> entries)
    {
        if (entries == null)
            return;

        lock (syncLock)
        {
            foreach (PickupTableEntry entry in entries)
                unscopedPickEntries.Remove(entry.PickupHash);

            RebuildPickEntriesLocked();
        }
    }

    public void UnregisterPickEntries(object source)
    {
        if (source == null)
            return;

        lock (syncLock)
        {
            if (!pickSources.Remove(source))
                return;

            pickSourceOrder.Remove(source);
            RebuildPickEntriesLocked();
        }
    }

    public void SetPickEntry(uint pickupHash, uint modelId)
    {
        lock (syncLock)
        {
            unscopedPickEntries[pickupHash] = modelId;
            RebuildPickEntriesLocked();
        }
    }

    public void ClearPickEntries()
    {
        lock (syncLock)
        {
            unscopedPickEntries.Clear();
            pickSources.Clear();
            pickSourceOrder.Clear();
            pickEntries.Clear();
            readSnapshot = FrozenDictionary<uint, uint>.Empty;
            Interlocked.Increment(ref pickupTableVersion);
        }
    }

    public bool TryGetPickupModel(uint pickupHash, out uint modelId) =>
        readSnapshot.TryGetValue(pickupHash, out modelId);

    public bool ContainsPickupEntry(uint pickupHash) =>
        readSnapshot.ContainsKey(pickupHash);

    private void RebuildPickEntriesLocked()
    {
        pickEntries.Clear();
        foreach (KeyValuePair<uint, uint> pair in unscopedPickEntries)
            pickEntries[pair.Key] = pair.Value;

        for (int i = 0; i < pickSourceOrder.Count; i++)
        {
            PickupTableEntry[] sourceEntries = pickSources[pickSourceOrder[i]];
            for (int j = 0; j < sourceEntries.Length; j++)
            {
                PickupTableEntry entry = sourceEntries[j];
                pickEntries[entry.PickupHash] = entry.ModelAssetId;
            }
        }

        readSnapshot = pickEntries.Count == 0
            ? FrozenDictionary<uint, uint>.Empty
            : pickEntries.ToFrozenDictionary();
        Interlocked.Increment(ref pickupTableVersion);
    }
}
