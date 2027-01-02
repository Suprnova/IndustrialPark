namespace IndustrialPark.ArchiveEditors.Other;

/// <summary>
/// One asset's row in an <see cref="AssetListView"/>.
/// </summary>
internal sealed class AssetListRow(uint assetID, string imageKey, string name, string type, string info, string links)
{
    private long cachedImageIndexVersion;
    private int cachedImageIndex = -1;

    /// <summary>The ID of the asset this row shows.</summary>
    public uint AssetID => assetID;

    /// <summary>The key of the row's icon in the list's image list, or <see langword="null"/> for no icon.</summary>
    public string ImageKey => imageKey;

    /// <summary>The row's position in the list that shows it.</summary>
    public int Index { get; internal set; }

    /// <summary>The text of each column: name, ID, type, info and links.</summary>
    public string[] Texts { get; } = [name, assetID.ToString("X8"), type, info, links];

    /// <summary>The pre-parsed link count for sorting column 4 (<c>-1</c> when absent or non-numeric).</summary>
    public int LinkCount { get; private set; } = AssetListSortHelper.ParseLinkCount(links);

    /// <summary>
    /// Resolves and caches this row's image index for the given <see cref="AssetIconKeyIndex"/> version.
    /// </summary>
    internal int ResolveImageIndex(AssetIconKeyIndex keyIndex)
    {
        if (keyIndex == null || keyIndex.ImageCount == 0)
            return -1;

        long version = keyIndex.Version;
        if (cachedImageIndexVersion == version)
            return cachedImageIndex;

        int resolved = keyIndex.IndexOfKey(imageKey);
        cachedImageIndex = resolved;
        cachedImageIndexVersion = version;
        return resolved;
    }

    /// <summary>Replaces the text of the info and links columns.</summary>
    public void SetInfo(string info, string links)
    {
        Texts[3] = info;
        Texts[4] = links;
        LinkCount = AssetListSortHelper.ParseLinkCount(links);
    }
}
