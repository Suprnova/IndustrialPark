namespace IndustrialPark.ArchiveEditors;

/// <summary>
/// One asset's row in an <see cref="AssetListView"/>.
/// </summary>
internal sealed class AssetListRow(uint assetID, string imageKey, string name, string type, string info, string links)
{
    /// <summary>The ID of the asset this row shows.</summary>
    public uint AssetID => assetID;

    /// <summary>The key of the row's icon in the list's image list, or <see langword="null"/> for no icon.</summary>
    public string ImageKey => imageKey;

    /// <summary>The row's position in the list that shows it.</summary>
    public int Index { get; internal set; }

    /// <summary>The text of each column: name, ID, type, info and links.</summary>
    public string[] Texts { get; } = [name, assetID.ToString("X8"), type, info, links];

    /// <summary>Replaces the text of the info and links columns.</summary>
    public void SetInfo(string info, string links) => (Texts[3], Texts[4]) = (info, links);
}
