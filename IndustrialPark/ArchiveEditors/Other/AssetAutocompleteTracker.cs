using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed record AssetAutocompleteDiff(
    bool ShouldRebuild,
    IReadOnlyList<string> NamesToAdd,
    IReadOnlyList<string> NamesToRemove,
    string[] FullRebuildNames);

public sealed class AssetAutocompleteTracker
{
    public const int DefaultRebuildRemovalThreshold = 64;

    private readonly Dictionary<string, int> nameCounts = new(StringComparer.Ordinal);
    private readonly int rebuildRemovalThreshold;

    public AssetAutocompleteTracker(int rebuildRemovalThreshold = DefaultRebuildRemovalThreshold)
    {
        if (rebuildRemovalThreshold <= 0)
            throw new ArgumentOutOfRangeException(nameof(rebuildRemovalThreshold), "Rebuild threshold must be positive.");

        this.rebuildRemovalThreshold = rebuildRemovalThreshold;
    }

    public int UniqueNameCount => nameCounts.Count;

    public int GetCount(string name) =>
        !string.IsNullOrEmpty(name) && nameCounts.TryGetValue(name, out int count) ? count : 0;

    public void Clear() => nameCounts.Clear();

    public string[] Reset(IEnumerable<string> names)
    {
        nameCounts.Clear();
        if (names != null)
        {
            foreach (string name in names)
            {
                if (string.IsNullOrEmpty(name))
                    continue;

                nameCounts.TryGetValue(name, out int count);
                nameCounts[name] = count + 1;
            }
        }

        return nameCounts.Count == 0 ? [] : nameCounts.Keys.ToArray();
    }

    public AssetAutocompleteDiff ApplyChanges(
        IEnumerable<string> addedNames,
        IEnumerable<string> removedNames)
    {
        var deltas = new Dictionary<string, int>(StringComparer.Ordinal);

        if (addedNames != null)
        {
            foreach (string name in addedNames)
            {
                if (string.IsNullOrEmpty(name))
                    continue;

                deltas.TryGetValue(name, out int delta);
                deltas[name] = delta + 1;
            }
        }

        if (removedNames != null)
        {
            foreach (string name in removedNames)
            {
                if (string.IsNullOrEmpty(name))
                    continue;

                deltas.TryGetValue(name, out int delta);
                deltas[name] = delta - 1;
            }
        }

        if (deltas.Count == 0)
            return new AssetAutocompleteDiff(false, [], [], null);

        var namesToAdd = new List<string>();
        var namesToRemove = new List<string>();

        foreach (var (name, delta) in deltas)
        {
            if (delta == 0)
                continue;

            nameCounts.TryGetValue(name, out int currentCount);
            int newCount = currentCount + delta;

            if (currentCount == 0 && newCount > 0)
            {
                nameCounts[name] = newCount;
                namesToAdd.Add(name);
            }
            else if (newCount > 0)
            {
                nameCounts[name] = newCount;
            }
            else
            {
                nameCounts.Remove(name);
                if (currentCount > 0)
                    namesToRemove.Add(name);
            }
        }

        if (namesToRemove.Count >= rebuildRemovalThreshold)
        {
            return new AssetAutocompleteDiff(
                ShouldRebuild: true,
                NamesToAdd: [],
                NamesToRemove: [],
                FullRebuildNames: nameCounts.Count == 0 ? [] : nameCounts.Keys.ToArray());
        }

        return new AssetAutocompleteDiff(
            ShouldRebuild: false,
            NamesToAdd: namesToAdd,
            NamesToRemove: namesToRemove,
            FullRebuildNames: null);
    }
}
