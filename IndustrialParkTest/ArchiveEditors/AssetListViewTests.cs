using IndustrialPark.ArchiveEditors;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class AssetListViewTests
{
    private const int WM_KEYDOWN = 0x100;
    private const int WM_CHAR = 0x102;
    private const int WM_LBUTTONDOWN = 0x201;
    private const int WM_LBUTTONUP = 0x202;

    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, int message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint window, int message, nint wParam, nint lParam);

    public static TheoryData<bool> HandleStates => [true, false];

    [Theory]
    [MemberData(nameof(HandleStates))]
    public void SetRows_WithSelectionAndSorter_ShowsSortedRowsAndSelects(bool createHandle) => RunWithList(createHandle, list =>
    {
        list.SetRows([Row(1, "cat"), Row(2, "ant"), Row(3, "bee")], new HashSet<uint> { 1, 2 }, new AssetListViewSorter(0, reverseSorting: false));

        Assert.Equal(["ant", "bee", "cat"], list.Rows.Select(row => row.Texts[0]));
        Assert.Equal([0, 1, 2], list.Rows.Select(row => row.Index));
        Assert.Equal([2u, 1u], list.SelectedRows.Select(row => row.AssetID));
        Assert.Equal(3, list.Items.Count);
        Assert.Equal(["ant", "00000002", "Type", "info", "3"], list.Items[0].SubItems.Cast<ListViewItem.ListViewSubItem>().Select(item => item.Text));
    });

    [Theory]
    [MemberData(nameof(HandleStates))]
    public void SetRows_WhenRowsWereSelected_ForgetsThem(bool createHandle) => RunWithList(createHandle, list =>
    {
        list.SetRows([Row(1, "ant"), Row(2, "bee")], new HashSet<uint> { 2 });

        list.SetRows([Row(2, "bee"), Row(5, "cat"), Row(6, "dog")]);

        Assert.Equal(0, list.SelectedRowCount);
        Assert.False(list.RowsByAssetID.ContainsKey(1));
    });

    [Fact]
    public void SetRows_WhenScrolledDown_ScrollsToTop() => RunWithList(createHandle: true, list =>
    {
        list.SetRows(Enumerable.Range(1, 500).Select(i => Row((uint)i, $"asset {i}")));
        list.EnsureVisible(400);

        list.SetRows(Enumerable.Range(1, 300).Select(i => Row((uint)i, $"asset {i}")));

        Assert.Equal(0, list.TopItem.Index);
    });

    [Theory]
    [MemberData(nameof(HandleStates))]
    public void SortRows_WithSelection_KeepsTheSameAssetsSelected(bool createHandle) => RunWithList(createHandle, list =>
    {
        list.SetRows([Row(1, "ant"), Row(2, "bee"), Row(3, "cat")], new HashSet<uint> { 1 });

        list.SortRows(new AssetListViewSorter(0, reverseSorting: true));

        Assert.Equal([3u, 2u, 1u], list.Rows.Select(row => row.AssetID));
        Assert.Equal(1u, Assert.Single(list.SelectedRows).AssetID);
    });

    [Theory]
    [MemberData(nameof(HandleStates))]
    public void AddRows_WithoutSorter_AddsLastAndKeepsSelection(bool createHandle) => RunWithList(createHandle, list =>
    {
        list.SetRows([Row(1, "dog"), Row(2, "cat")], new HashSet<uint> { 2 });

        list.AddRows([Row(3, "bee"), Row(4, "ant")], new HashSet<uint> { 4 }, sorter: null);

        Assert.Equal([1u, 2u, 3u, 4u], list.Rows.Select(row => row.AssetID));
        Assert.Equal([2u, 4u], list.SelectedRows.Select(row => row.AssetID));
    });

    [Theory]
    [MemberData(nameof(HandleStates))]
    public void RemoveRows_BeforeSelectedRow_KeepsItSelected(bool createHandle) => RunWithList(createHandle, list =>
    {
        list.SetRows([Row(1, "ant"), Row(2, "bee"), Row(3, "cat")], new HashSet<uint> { 1, 3 });

        Assert.True(list.RemoveRows(new HashSet<uint> { 1, 99 }));

        Assert.Equal([2u, 3u], list.Rows.Select(row => row.AssetID));
        Assert.Equal(3u, Assert.Single(list.SelectedRows).AssetID);
        Assert.Equal(1, list.RowsByAssetID[3].Index);
        Assert.False(list.RemoveRows(new HashSet<uint> { 1 }));
    });

    [Fact]
    public void SelectRows_BeforeAndAcrossHandles_KeepsSelection() => RunWithList(createHandle: false, list =>
    {
        list.SetRows([Row(1, "ant"), Row(2, "bee"), Row(3, "cat")]);
        list.SelectRows([2, 77]);

        _ = list.Handle;
        Assert.Equal(2u, Assert.Single(list.SelectedRows).AssetID);

        list.RightToLeftLayout = true;
        list.RightToLeft = RightToLeft.Yes;
        Assert.Equal(2u, Assert.Single(list.SelectedRows).AssetID);
    });

    [Fact]
    public void ClickOnCheckBox_RequestsToggleOfThatRowOnly() => RunWithList(createHandle: true, list =>
    {
        HashSet<uint> hidden = TrackHidden(list);
        list.SetRows([Row(1, "ant"), Row(2, "bee"), Row(3, "cat")], new HashSet<uint> { 1, 2 });

        ClickCheckBox(list, 1);
        Assert.Equal([2u], hidden);
        Assert.False(list.Items[1].Checked);
        Assert.True(list.Items[0].Checked);

        ClickCheckBox(list, 1);
        Assert.Empty(hidden);
        Assert.Equal([1u, 2u], list.SelectedRows.Select(row => row.AssetID));
    });

    [Fact]
    public void SpaceKey_OnSelectedRow_SetsAllSelectedRowsAlike() => RunWithList(createHandle: true, list =>
    {
        HashSet<uint> hidden = TrackHidden(list);
        hidden.Add(3);
        list.SetRows([Row(1, "ant"), Row(2, "bee"), Row(3, "cat")], new HashSet<uint> { 1, 3 });
        list.Items[0].Focused = true;

        SendMessageW(list.Handle, WM_KEYDOWN, (nint)Keys.Space, 1);
        Assert.Equal([1u, 3u], hidden.Order());

        SendMessageW(list.Handle, WM_KEYDOWN, (nint)Keys.Space, 1);
        Assert.Empty(hidden);
    });

    [Fact]
    public void TypingAName_SelectsTheNextRowThatStartsWithIt() => RunWithList(createHandle: true, list =>
    {
        list.SetRows([Row(1, "ant"), Row(2, "bee"), Row(3, "Bat")]);
        list.Items[0].Focused = true;

        SendMessageW(list.Handle, WM_CHAR, 'b', 1);
        SendMessageW(list.Handle, WM_CHAR, 'a', 1);

        Assert.Equal(3u, Assert.Single(list.SelectedRows).AssetID);
    });

    [Fact]
    public void VirtualItemIconResolution_MatchesImageListIndexOfKeyAcrossReloadsAndMutations() => RunWithList(createHandle: true, list =>
    {
        AssetListRow[] rows =
        [
            new(1, "Default", "a", "Type", "info", "0"),
            new(2, "trigger", "b", "Type", "info", "0"),
            new(3, "Missing", "c", "Type", "info", "0"),
            new(4, null, "d", "Type", "info", "0"),
            new(5, "", "e", "Type", "info", "0"),
        ];
        list.SetRows(rows);

        // No SmallImageList assigned -> all items resolve to -1.
        for (int i = 0; i < rows.Length; i++)
            Assert.Equal(-1, list.Items[i].ImageIndex);

        using var bmp = new Bitmap(16, 16);
        using var pack1 = new ImageList { ImageSize = new Size(16, 16) };
        pack1.Images.Add(bmp);                 // 0: unnamed ("")
        pack1.Images.Add("Default", bmp);      // 1
        pack1.Images.Add("Trigger", bmp);      // 2 (first match)
        pack1.Images.Add("trigger", bmp);      // 3 (duplicate case variant)

        list.SmallImageList = pack1;
        for (int i = 0; i < rows.Length; i++)
            Assert.Equal(pack1.Images.IndexOfKey(rows[i].ImageKey), list.Items[i].ImageIndex);

        // In-place addition detected automatically via Images.Count change.
        pack1.Images.Add("Missing", bmp);      // 4
        for (int i = 0; i < rows.Length; i++)
            Assert.Equal(pack1.Images.IndexOfKey(rows[i].ImageKey), list.Items[i].ImageIndex);

        // In-place removal shifts indices and is detected automatically.
        pack1.Images.RemoveAt(0);
        for (int i = 0; i < rows.Length; i++)
            Assert.Equal(pack1.Images.IndexOfKey(rows[i].ImageKey), list.Items[i].ImageIndex);

        // In-place key rename preserving Count updates after InvalidateImageKeyIndex().
        pack1.Images.SetKeyName(0, "RenamedDefault");
        list.InvalidateImageKeyIndex();
        for (int i = 0; i < rows.Length; i++)
            Assert.Equal(pack1.Images.IndexOfKey(rows[i].ImageKey), list.Items[i].ImageIndex);

        // Pack switch via SetSmallImageList with prebuilt index.
        using var pack2 = new ImageList { ImageSize = new Size(16, 16) };
        pack2.Images.Add("Missing", bmp);      // 0
        pack2.Images.Add("Default", bmp);      // 1
        list.SetSmallImageList(pack2, AssetIconKeyIndex.FromImageList(pack2));
        for (int i = 0; i < rows.Length; i++)
            Assert.Equal(pack2.Images.IndexOfKey(rows[i].ImageKey), list.Items[i].ImageIndex);

        // Clear all images in-place.
        pack2.Images.Clear();
        for (int i = 0; i < rows.Length; i++)
            Assert.Equal(-1, list.Items[i].ImageIndex);

        // Detach SmallImageList.
        list.SetSmallImageList(null);
        for (int i = 0; i < rows.Length; i++)
            Assert.Equal(-1, list.Items[i].ImageIndex);
    });

    private static AssetListRow Row(uint assetID, string name) => new(assetID, imageKey: null, name, "Type", "info", "3");

    private static HashSet<uint> TrackHidden(AssetListView list)
    {
        var hidden = new HashSet<uint>();
        list.IsRowChecked = assetID => !hidden.Contains(assetID);
        list.CheckRequested += (rows, isChecked) =>
        {
            foreach (AssetListRow row in rows)
                _ = isChecked ? hidden.Remove(row.AssetID) : hidden.Add(row.AssetID);
        };
        return hidden;
    }

    private static void ClickCheckBox(AssetListView list, int index)
    {
        Rectangle bounds = list.GetItemRect(index);
        nint position = ((bounds.Top + bounds.Height / 2) << 16) | (bounds.Left + 10);

        // The button is released in advance, or the list would wait for the user to do it.
        PostMessageW(list.Handle, WM_LBUTTONUP, 0, position);
        SendMessageW(list.Handle, WM_LBUTTONDOWN, 1, position);
    }

    private static void RunWithList(bool createHandle, Action<AssetListView> test)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var list = new AssetListView { View = View.Details, UseCompatibleStateImageBehavior = false, Size = new Size(620, 300) };
                foreach (string column in new[] { "Name", "ID", "Type", "Info", "Links" })
                    list.Columns.Add(column, 100);
                if (createHandle)
                    _ = list.Handle;
                test(list);
            }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        if (failure != null)
            ExceptionDispatchInfo.Throw(failure);
    }
}
