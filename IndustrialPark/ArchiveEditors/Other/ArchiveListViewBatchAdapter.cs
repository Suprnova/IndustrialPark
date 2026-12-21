using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors;

public sealed class ListedAssetIdSet<TItem>(IReadOnlyDictionary<uint, TItem> itemsByAssetId) : IReadOnlySet<uint>
{
    public int Count => itemsByAssetId.Count;
    public bool Contains(uint item) => itemsByAssetId.ContainsKey(item);
    public IEnumerator<uint> GetEnumerator() => itemsByAssetId.Keys.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public bool IsProperSubsetOf(IEnumerable<uint> other) => itemsByAssetId.Keys.ToHashSet().IsProperSubsetOf(other);
    public bool IsProperSupersetOf(IEnumerable<uint> other) => itemsByAssetId.Keys.ToHashSet().IsProperSupersetOf(other);
    public bool IsSubsetOf(IEnumerable<uint> other) => itemsByAssetId.Keys.ToHashSet().IsSubsetOf(other);
    public bool IsSupersetOf(IEnumerable<uint> other) => itemsByAssetId.Keys.ToHashSet().IsSupersetOf(other);
    public bool Overlaps(IEnumerable<uint> other) => other.Any(itemsByAssetId.ContainsKey);
    public bool SetEquals(IEnumerable<uint> other) => itemsByAssetId.Keys.ToHashSet().SetEquals(other);
}

public sealed class ArchiveListViewBatchAdapter
{
    private readonly Action<Action> runUiMutation;
    private readonly Action beginUpdate;
    private readonly Action endUpdate;

    public ArchiveListViewBatchAdapter(
        Action<Action> runUiMutation,
        Action beginUpdate,
        Action endUpdate)
    {
        ArgumentNullException.ThrowIfNull(runUiMutation);
        ArgumentNullException.ThrowIfNull(beginUpdate);
        ArgumentNullException.ThrowIfNull(endUpdate);

        this.runUiMutation = runUiMutation;
        this.beginUpdate = beginUpdate;
        this.endUpdate = endUpdate;
    }

    public void RunUiMutation(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        runUiMutation(action);
    }

    public void RunBatchedUpdate(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        beginUpdate();
        try
        {
            action();
        }
        finally
        {
            endUpdate();
        }
    }

    public void RunBatchedUiMutation(Action action, bool useBeginUpdate = true)
    {
        ArgumentNullException.ThrowIfNull(action);

        runUiMutation(() =>
        {
            if (useBeginUpdate)
                RunBatchedUpdate(action);
            else
                action();
        });
    }

    public static int GetLastSelectedIndex<TCollection>(
        TCollection selectedIndices,
        int selectedCount,
        Func<TCollection, int, int> getSelectedIndexAt)
    {
        ArgumentNullException.ThrowIfNull(getSelectedIndexAt);
        if (selectedIndices is null || selectedCount <= 0)
            return -1;

        return getSelectedIndexAt(selectedIndices, selectedCount - 1);
    }

    public static int GetLastSelectedIndex(IReadOnlyList<int> selectedIndices)
    {
        if (selectedIndices == null || selectedIndices.Count == 0)
            return -1;

        return selectedIndices[selectedIndices.Count - 1];
    }

    public static (string AssetInfo, string AssetInfoLinks) FormatHostListInfo(AssetHost host)
    {
        if (host == null)
            return (string.Empty, "-");

        string assetInfo = AssetHostDisplayMetadata.FormatInfo(host, id => HexUIntTypeConverter.StringFromAssetID(id));
        string assetInfoLinks = AssetHostDisplayMetadata.FormatLinkCount(host);

        return (AssetListSortHelper.TruncateInfo(assetInfo), assetInfoLinks);
    }

    public static List<(TItem Item, TSource Source)> CollectUniqueMatchingItems<TItem, TSource>(
        IEnumerable<TSource> sources,
        Func<TSource, uint> getAssetId,
        IReadOnlyDictionary<uint, TItem> itemsByAssetId)
        where TSource : class
    {
        var matches = new List<(TItem Item, TSource Source)>();
        if (sources == null || itemsByAssetId == null || itemsByAssetId.Count == 0)
            return matches;

        var seen = new HashSet<uint>();
        foreach (TSource source in sources)
        {
            if (source == null)
                continue;

            uint id = getAssetId(source);
            if (seen.Add(id) && itemsByAssetId.TryGetValue(id, out TItem item))
                matches.Add((item, source));
        }

        return matches;
    }

    public bool UpdateBatch<TItem, TSource>(
        IEnumerable<TSource> sources,
        Func<TSource, uint> getAssetId,
        IReadOnlyDictionary<uint, TItem> itemsByAssetId,
        Action<TItem, TSource> applyUpdate)
        where TSource : class
    {
        ArgumentNullException.ThrowIfNull(getAssetId);
        ArgumentNullException.ThrowIfNull(applyUpdate);

        var updates = CollectUniqueMatchingItems(sources, getAssetId, itemsByAssetId);
        if (updates.Count == 0)
            return false;

        RunBatchedUpdate(() =>
        {
            foreach (var (item, source) in updates)
                applyUpdate(item, source);
        });

        return true;
    }

    public bool ClearItems<TItem>(
        IEnumerable<uint> assetIDs,
        Dictionary<uint, TItem> itemsByAssetId,
        Action<TItem> removeSingleItem,
        Action<HashSet<uint>> rebuildWithoutIds)
    {
        ArgumentNullException.ThrowIfNull(itemsByAssetId);
        ArgumentNullException.ThrowIfNull(removeSingleItem);
        ArgumentNullException.ThrowIfNull(rebuildWithoutIds);

        if (assetIDs == null)
            return false;

        var ids = assetIDs as HashSet<uint> ?? assetIDs.ToHashSet();
        if (ids.Count == 0)
            return false;

        int presentCount = 0;
        uint singlePresentId = 0;
        TItem singlePresentItem = default;
        foreach (uint id in ids)
        {
            if (itemsByAssetId.TryGetValue(id, out TItem item))
            {
                presentCount++;
                if (presentCount == 1)
                {
                    singlePresentId = id;
                    singlePresentItem = item;
                }
                else
                {
                    break;
                }
            }
        }

        if (presentCount == 0)
            return false;

        RunBatchedUiMutation(() =>
        {
            if (presentCount == 1)
            {
                removeSingleItem(singlePresentItem);
                itemsByAssetId.Remove(singlePresentId);
            }
            else
            {
                rebuildWithoutIds(ids);
            }
        });

        return true;
    }

    public int AddMissingHostItems<TItem>(
        IEnumerable<AssetHost> hosts,
        IReadOnlySet<uint> selectedIDs,
        Dictionary<uint, TItem> itemsByAssetId,
        Func<AssetHost, bool, TItem> createItem,
        Action<TItem[]> addItemsAndSort)
    {
        ArgumentNullException.ThrowIfNull(itemsByAssetId);
        ArgumentNullException.ThrowIfNull(createItem);
        ArgumentNullException.ThrowIfNull(addItemsAndSort);

        if (hosts == null)
            return 0;

        var itemsToAdd = new List<TItem>();
        foreach (var host in hosts)
        {
            if (host != null && !itemsByAssetId.ContainsKey(host.AssetID))
            {
                TItem item = createItem(host, selectedIDs != null && selectedIDs.Contains(host.AssetID));
                itemsByAssetId[host.AssetID] = item;
                itemsToAdd.Add(item);
            }
        }

        if (itemsToAdd.Count == 0)
            return 0;

        RunBatchedUiMutation(() => addItemsAndSort(itemsToAdd.ToArray()));
        return itemsToAdd.Count;
    }
}
