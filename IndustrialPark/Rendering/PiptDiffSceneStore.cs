using IndustrialPark.Assets;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

internal sealed class PiptDiffSceneStore
{
    private readonly object syncLock = new();
    private readonly List<object> piptSourceOrder = new();
    private readonly Dictionary<object, Dictionary<uint, List<PipeInfo>>> piptSources = new();

    public PiptStateDiff RegisterPiptEntries(object source, IReadOnlyDictionary<uint, List<PipeInfo>> entries)
    {
        ArgumentNullException.ThrowIfNull(source);

        var snapshot = new Dictionary<uint, List<PipeInfo>>();
        if (entries != null)
        {
            foreach (KeyValuePair<uint, List<PipeInfo>> pair in entries)
            {
                if (pair.Value != null && pair.Value.Count > 0)
                    snapshot[pair.Key] = new List<PipeInfo>(pair.Value);
            }
        }

        lock (syncLock)
        {
            var affectedModelIds = new HashSet<uint>();
            if (piptSources.TryGetValue(source, out Dictionary<uint, List<PipeInfo>> previous))
            {
                foreach (uint modelId in previous.Keys)
                    affectedModelIds.Add(modelId);
            }
            else
            {
                piptSourceOrder.Add(source);
            }

            foreach (uint modelId in snapshot.Keys)
                affectedModelIds.Add(modelId);

            piptSources[source] = snapshot;
            return ComputePiptDiffLocked(affectedModelIds);
        }
    }

    public PiptStateDiff UnregisterPiptEntries(object source)
    {
        if (source == null)
            return PiptStateDiff.Empty;

        lock (syncLock)
        {
            if (!piptSources.Remove(source, out Dictionary<uint, List<PipeInfo>> removed))
                return PiptStateDiff.Empty;

            piptSourceOrder.Remove(source);
            if (removed.Count == 0)
                return PiptStateDiff.Empty;

            var affectedModelIds = new HashSet<uint>(removed.Keys);
            return ComputePiptDiffLocked(affectedModelIds);
        }
    }

    public bool TryGetEffectivePiptEntries(uint modelId, out IReadOnlyList<PipeInfo> entries)
    {
        lock (syncLock)
        {
            List<PipeInfo> effective = FindEffectivePiptEntriesLocked(modelId);
            if (effective != null)
            {
                entries = new List<PipeInfo>(effective);
                return true;
            }

            entries = null;
            return false;
        }
    }

    private PiptStateDiff ComputePiptDiffLocked(HashSet<uint> affectedModelIds)
    {
        if (affectedModelIds.Count == 0)
            return PiptStateDiff.Empty;

        var applyEntries = new Dictionary<uint, List<PipeInfo>>();
        var resetModelIds = new List<uint>();

        foreach (uint modelId in affectedModelIds)
        {
            List<PipeInfo> effective = FindEffectivePiptEntriesLocked(modelId);
            if (effective != null)
                applyEntries[modelId] = new List<PipeInfo>(effective);
            else
                resetModelIds.Add(modelId);
        }

        return new PiptStateDiff(applyEntries, resetModelIds);
    }

    private List<PipeInfo> FindEffectivePiptEntriesLocked(uint modelId)
    {
        for (int i = piptSourceOrder.Count - 1; i >= 0; i--)
        {
            Dictionary<uint, List<PipeInfo>> sourceEntries = piptSources[piptSourceOrder[i]];
            if (sourceEntries.TryGetValue(modelId, out List<PipeInfo> list))
                return list;
        }

        return null;
    }
}
