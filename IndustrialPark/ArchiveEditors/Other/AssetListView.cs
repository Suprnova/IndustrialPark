using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors.Other;

/// <summary>
/// A list of assets that Windows only asks for the rows it draws. Filling it takes the same short time whatever
/// the number of assets, and however slowly other programs on the desktop react to changes in lists.
/// </summary>
/// <remarks>
/// Windows doesn't manage check boxes or type-to-find in such a list, so this control does. A row is checked
/// when <see cref="IsRowChecked"/> says so; <see cref="CheckRequested"/> reports the user's wish to change that.
/// </remarks>
internal sealed class AssetListView : ListView
{
    private readonly Dictionary<uint, AssetListRow> rowsByAssetID = [];
    private readonly HashSet<uint> selectionWithoutHandle = [];
    private AssetListRow[] rows = [];
    private ImageList indexedImageList;
    private int indexedImageCount = -1;
    private AssetIconKeyIndex imageKeyIndex = AssetIconKeyIndex.Empty;

    public AssetListView()
    {
        VirtualMode = true;
        CheckBoxes = true;
    }

    /// <summary>The rows in the order they are shown.</summary>
    [Browsable(false)]
    public IReadOnlyList<AssetListRow> Rows => rows;

    /// <summary>The rows by the ID of their asset.</summary>
    [Browsable(false)]
    public IReadOnlyDictionary<uint, AssetListRow> RowsByAssetID => rowsByAssetID;

    /// <summary>The selected rows in the order they are shown.</summary>
    [Browsable(false)]
    public IEnumerable<AssetListRow> SelectedRows => IsHandleCreated
        ? SelectedIndices.Cast<int>().Select(index => rows[index])
        : rows.Where(row => selectionWithoutHandle.Contains(row.AssetID));

    /// <summary>The number of selected rows.</summary>
    [Browsable(false)]
    public int SelectedRowCount => IsHandleCreated ? SelectedIndices.Count : selectionWithoutHandle.Count;

    /// <summary>Tells whether the row of the asset with the given ID is checked.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<uint, bool> IsRowChecked { get; set; } = static _ => true;

    /// <summary>Occurs when the user checks or unchecks rows, with the rows and whether to check them.</summary>
    public event Action<IReadOnlyList<AssetListRow>, bool> CheckRequested;

    /// <summary>Replaces all rows and scrolls to the top.</summary>
    /// <param name="newRows">The rows to show.</param>
    /// <param name="selectedIDs">The assets to select, or <see langword="null"/> for none.</param>
    /// <param name="sorter">The order of the rows, or <see langword="null"/> to keep the order given.</param>
    public void SetRows(IEnumerable<AssetListRow> newRows, IReadOnlySet<uint> selectedIDs = null, IComparer<AssetListRow> sorter = null)
    {
        VirtualListSize = 0;
        ShowRows(newRows, selectedIDs ?? new HashSet<uint>(), sorter);
        if (rows.Length != 0)
            EnsureVisible(0);
    }

    /// <summary>Adds rows after the existing ones, which stay selected.</summary>
    /// <param name="newRows">The rows to add. Their assets must not be listed yet.</param>
    /// <param name="selectedIDs">The added assets to select.</param>
    /// <param name="sorter">The order of all rows, or <see langword="null"/> to keep the added rows last.</param>
    public void AddRows(IReadOnlyCollection<AssetListRow> newRows, IReadOnlySet<uint> selectedIDs, IComparer<AssetListRow> sorter)
    {
        HashSet<uint> selection = GetSelectedIDs();
        selection.UnionWith(newRows.Select(row => row.AssetID).Where(selectedIDs.Contains));
        ShowRows(rows.Concat(newRows), selection, sorter);
    }

    /// <summary>Removes the rows of the assets with the given IDs. The other rows stay selected.</summary>
    /// <returns><see langword="true"/> if any of the assets was listed.</returns>
    public bool RemoveRows(IReadOnlySet<uint> assetIDs)
    {
        if (!assetIDs.Any(rowsByAssetID.ContainsKey))
            return false;

        ShowRows(rows.Where(row => !assetIDs.Contains(row.AssetID)), GetSelectedIDs(), null);
        return true;
    }

    /// <summary>Sorts the rows. The same assets stay selected.</summary>
    public void SortRows(IComparer<AssetListRow> sorter) => ShowRows(rows, GetSelectedIDs(), sorter);

    /// <summary>Selects the listed rows among the assets with the given IDs, and no others.</summary>
    public void SelectRows(IEnumerable<uint> assetIDs)
    {
        var selected = assetIDs.Where(rowsByAssetID.ContainsKey).ToHashSet();
        if (!IsHandleCreated)
        {
            selectionWithoutHandle.Clear();
            selectionWithoutHandle.UnionWith(selected);
            return;
        }

        if (SelectedIndices.Count != 0)
            SelectedIndices.Clear();
        foreach (uint assetID in selected)
            SelectedIndices.Add(rowsByAssetID[assetID].Index);
    }

    /// <summary>Assigns <see cref="ListView.SmallImageList"/> and synchronizes the O(1) icon key index.</summary>
    public void SetSmallImageList(ImageList imageList, AssetIconKeyIndex keyIndex = null)
    {
        SmallImageList = imageList;
        if (imageList == null)
        {
            indexedImageList = null;
            indexedImageCount = -1;
            imageKeyIndex = AssetIconKeyIndex.Empty;
            return;
        }

        int currentCount = imageList.Images.Count;
        indexedImageList = imageList;
        indexedImageCount = currentCount;
        imageKeyIndex = keyIndex != null && keyIndex.ImageCount == currentCount
            ? keyIndex
            : AssetIconKeyIndex.FromImageList(imageList);
    }

    /// <summary>
    /// Invalidates the cached icon key index so it is rebuilt on next retrieval
    /// (useful after in-place key renames that preserve <see cref="ImageList.ImageCollection.Count"/>).
    /// </summary>
    public void InvalidateImageKeyIndex()
    {
        indexedImageCount = -1;
        imageKeyIndex = AssetIconKeyIndex.Empty;
    }

    protected override void OnRetrieveVirtualItem(RetrieveVirtualItemEventArgs e)
    {
        AssetListRow row = rows[e.ItemIndex];

        // A new item has no check box at all until it has been checked once. The list ignores image keys.
        var item = new ListViewItem(row.Texts, row.ResolveImageIndex(EnsureImageKeyIndex())) { Checked = true };
        if (!IsRowChecked(row.AssetID))
            item.Checked = false;
        e.Item = item;

        base.OnRetrieveVirtualItem(e);
    }

    private AssetIconKeyIndex EnsureImageKeyIndex()
    {
        ImageList current = SmallImageList;
        if (current == null)
        {
            if (indexedImageList != null || !ReferenceEquals(imageKeyIndex, AssetIconKeyIndex.Empty))
            {
                indexedImageList = null;
                indexedImageCount = -1;
                imageKeyIndex = AssetIconKeyIndex.Empty;
            }

            return imageKeyIndex;
        }

        int currentCount = current.Images.Count;
        if (!ReferenceEquals(current, indexedImageList) || currentCount != indexedImageCount)
        {
            indexedImageList = current;
            indexedImageCount = currentCount;
            imageKeyIndex = ReferenceEquals(current, AssetIconPackLoader.Shared.ImageList)
                && AssetIconPackLoader.Shared.ImageKeyIndex.ImageCount == currentCount
                ? AssetIconPackLoader.Shared.ImageKeyIndex
                : AssetIconKeyIndex.FromImageList(current);
        }

        return imageKeyIndex;
    }

    protected override void OnSearchForVirtualItem(SearchForVirtualItemEventArgs e)
    {
        for (int i = 0; i < rows.Length; i++)
        {
            int index = (e.StartIndex + i) % rows.Length;
            if (rows[index].Texts[0].StartsWith(e.Text, StringComparison.CurrentCultureIgnoreCase))
            {
                e.Index = index;
                break;
            }
        }

        base.OnSearchForVirtualItem(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button == MouseButtons.Left && HitTest(e.Location) is { Location: ListViewHitTestLocations.StateImage, Item: { } item })
            RequestToggle(rows[item.Index], [rows[item.Index]]);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (!e.Handled && e.KeyData == Keys.Space && FocusedItem is { } item)
            RequestToggle(rows[item.Index], item.Selected ? [.. SelectedRows] : [rows[item.Index]]);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SelectRows([.. selectionWithoutHandle]);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        HashSet<uint> selection = GetSelectedIDs();
        selectionWithoutHandle.Clear();
        selectionWithoutHandle.UnionWith(selection);
        base.OnHandleDestroyed(e);
    }

    private HashSet<uint> GetSelectedIDs() => SelectedRows.Select(row => row.AssetID).ToHashSet();

    private void RequestToggle(AssetListRow row, IReadOnlyList<AssetListRow> affected)
    {
        CheckRequested?.Invoke(affected, !IsRowChecked(row.AssetID));
        Invalidate();
    }

    private void ShowRows(IEnumerable<AssetListRow> newRows, IEnumerable<uint> selectedIDs, IComparer<AssetListRow> sorter)
    {
        uint? focusedID = IsHandleCreated && FocusedItem is { Index: >= 0 } focused && focused.Index < rows.Length
            ? rows[focused.Index].AssetID
            : null;

        rows = sorter == null ? [.. newRows] : [.. newRows.Order(sorter)];
        rowsByAssetID.Clear();
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i].Index = i;
            rowsByAssetID[rows[i].AssetID] = rows[i];
        }

        VirtualListSize = rows.Length;
        SelectRows(selectedIDs);
        if (focusedID is { } id && rowsByAssetID.TryGetValue(id, out AssetListRow row))
            Items[row.Index].Focused = true;
        Invalidate();
    }
}
