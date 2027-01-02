using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors.Other;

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

    public static (string AssetInfo, string AssetInfoLinks) FormatHostListInfo(AssetHost host)
    {
        if (host == null)
            return (string.Empty, "-");

        string assetInfo = AssetHostDisplayMetadata.FormatInfo(host, id => HexUIntTypeConverter.StringFromAssetID(id));
        string assetInfoLinks = AssetHostDisplayMetadata.FormatLinkCount(host);

        return (AssetListSortHelper.TruncateInfo(assetInfo), assetInfoLinks);
    }
}
