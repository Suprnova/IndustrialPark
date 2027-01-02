using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Rendering;

internal sealed class LodTableSceneStore
{
    private static readonly Dictionary<uint, float> EmptyLodMaxDistances = new();
    private readonly object syncLock = new();
    private volatile Dictionary<uint, float> lodMaxDistances = EmptyLodMaxDistances;
    private readonly Dictionary<uint, float> unscopedLodMaxDistances = new();
    private readonly List<object> lodSourceOrder = new();
    private readonly Dictionary<object, LodTableEntry[]> lodSources = new();

    public void RegisterLodEntries(IEnumerable<EntryLODT> entries) =>
        RegisterLodEntries(entries?.Select(e => new LodTableEntry(e.BaseModel, e.MaxDistance)));

    public void RegisterLodEntries(IEnumerable<LodTableEntry> entries)
    {
        if (entries == null)
            return;

        lock (syncLock)
        {
            foreach (LodTableEntry entry in entries)
                unscopedLodMaxDistances[entry.BaseModelAssetId] = entry.MaxDistance;

            RebuildLodEntriesLocked();
        }
    }

    public void RegisterLodEntries(object source, IEnumerable<EntryLODT> entries) =>
        RegisterLodEntries(
            source,
            entries?.Select(e => new LodTableEntry(e.BaseModel, e.MaxDistance)));

    public void RegisterLodEntries(object source, IEnumerable<LodTableEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(source);

        LodTableEntry[] snapshot = entries != null ? entries.ToArray() : Array.Empty<LodTableEntry>();
        lock (syncLock)
        {
            if (!lodSources.ContainsKey(source))
                lodSourceOrder.Add(source);
            lodSources[source] = snapshot;
            RebuildLodEntriesLocked();
        }
    }

    public void UnregisterLodEntries(IEnumerable<EntryLODT> entries) =>
        UnregisterLodEntries(entries?.Select(e => new LodTableEntry(e.BaseModel, e.MaxDistance)));

    public void UnregisterLodEntries(IEnumerable<LodTableEntry> entries)
    {
        if (entries == null)
            return;

        lock (syncLock)
        {
            foreach (LodTableEntry entry in entries)
            {
                if (unscopedLodMaxDistances.TryGetValue(entry.BaseModelAssetId, out float distance) && distance == entry.MaxDistance)
                    unscopedLodMaxDistances.Remove(entry.BaseModelAssetId);
            }

            RebuildLodEntriesLocked();
        }
    }

    public void UnregisterLodEntries(object source)
    {
        if (source == null)
            return;

        lock (syncLock)
        {
            if (!lodSources.Remove(source))
                return;

            lodSourceOrder.Remove(source);
            RebuildLodEntriesLocked();
        }
    }

    public void SetLodMaxDistance(uint modelId, float maxDistance)
    {
        lock (syncLock)
        {
            unscopedLodMaxDistances[modelId] = maxDistance;
            RebuildLodEntriesLocked();
        }
    }

    public void ClearLodEntries()
    {
        lock (syncLock)
        {
            unscopedLodMaxDistances.Clear();
            lodSources.Clear();
            lodSourceOrder.Clear();
            lodMaxDistances = EmptyLodMaxDistances;
        }
    }

    public float GetMaxDistance(uint modelId, float defaultDistance = SharpRenderer.DefaultLODTDistance)
    {
        Dictionary<uint, float> snapshot = lodMaxDistances;
        return snapshot.TryGetValue(modelId, out float maxDistance) ? maxDistance : defaultDistance;
    }

    private void RebuildLodEntriesLocked()
    {
        int estimatedCount = unscopedLodMaxDistances.Count;
        for (int i = 0; i < lodSourceOrder.Count; i++)
            estimatedCount += lodSources[lodSourceOrder[i]].Length;

        if (estimatedCount == 0)
        {
            lodMaxDistances = EmptyLodMaxDistances;
            return;
        }

        var rebuilt = new Dictionary<uint, float>(estimatedCount);
        foreach (KeyValuePair<uint, float> pair in unscopedLodMaxDistances)
            rebuilt[pair.Key] = pair.Value;

        for (int i = 0; i < lodSourceOrder.Count; i++)
        {
            LodTableEntry[] sourceEntries = lodSources[lodSourceOrder[i]];
            for (int j = 0; j < sourceEntries.Length; j++)
            {
                LodTableEntry entry = sourceEntries[j];
                rebuilt[entry.BaseModelAssetId] = entry.MaxDistance;
            }
        }

        lodMaxDistances = rebuilt;
    }
}
