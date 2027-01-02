using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// Encapsulates the scrollable <see cref="CheckedListBox"/> popup hosted inside the toolbar's
/// asset-type visibility chooser dropdown, including sizing, item-check synchronization, and idempotent disposal.
/// </summary>
internal sealed class ToolbarAssetTypeChooserController : IDisposable
{
    internal const int ListMaxHeight = 400;
    private const int HorizontalChromePadding = 12;

    private readonly ToolStripDropDownButton dropDownButton;
    private readonly Func<IReadOnlyList<AssetKind>> getSelectedAssetTypes;
    private readonly Action<IEnumerable<AssetKind>> applySelectedAssetTypes;
    private readonly Func<IEnumerable<AssetKind>> getRegisteredAssetKinds;
    private readonly Func<bool> isUpdatingToolbar;
    private readonly Action<bool> setUpdatingToolbar;
    private readonly List<AssetKind> choices = new();

    internal ToolStripDropDown DropDown { get; private set; }
    internal CheckedListBox List { get; private set; }
    internal ToolStripControlHost ListHost { get; private set; }
    internal ToolStripLabel CountLabel { get; private set; }

    public ToolbarAssetTypeChooserController(
        ToolStripDropDownButton dropDownButton,
        Func<IReadOnlyList<AssetKind>> getSelectedAssetTypes,
        Action<IEnumerable<AssetKind>> applySelectedAssetTypes,
        Func<IEnumerable<AssetKind>> getRegisteredAssetKinds,
        Func<bool> isUpdatingToolbar,
        Action<bool> setUpdatingToolbar)
    {
        this.dropDownButton = dropDownButton;
        this.getSelectedAssetTypes = getSelectedAssetTypes ?? throw new ArgumentNullException(nameof(getSelectedAssetTypes));
        this.applySelectedAssetTypes = applySelectedAssetTypes ?? throw new ArgumentNullException(nameof(applySelectedAssetTypes));
        this.getRegisteredAssetKinds = getRegisteredAssetKinds ?? throw new ArgumentNullException(nameof(getRegisteredAssetKinds));
        this.isUpdatingToolbar = isUpdatingToolbar ?? throw new ArgumentNullException(nameof(isUpdatingToolbar));
        this.setUpdatingToolbar = setUpdatingToolbar ?? throw new ArgumentNullException(nameof(setUpdatingToolbar));

        List = new CheckedListBox
        {
            CheckOnClick = true,
            BorderStyle = BorderStyle.None,
            IntegralHeight = false,
        };
        List.ItemCheck += OnListItemCheck;

        ListHost = new ToolStripControlHost(List)
        {
            AutoSize = false,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };

        CountLabel = new ToolStripLabel { Margin = new Padding(4, 2, 4, 2) };

        DropDown = new ToolStripDropDown { Padding = new Padding(1) };
        DropDown.Items.AddRange(new ToolStripItem[] { ListHost, CountLabel });
        DropDown.Opened += OnDropDownOpened;

        if (dropDownButton != null && !dropDownButton.IsDisposed)
            dropDownButton.DropDown = DropDown;
    }

    internal static Size ComputePopupSize(
        int maxTextWidth,
        int itemCount,
        int itemHeight,
        int checkWidth,
        int scrollBarWidth,
        int maxHeight = ListMaxHeight)
    {
        int safeItemHeight = Math.Max(1, itemHeight);
        int safeMaxHeight = Math.Max(safeItemHeight, maxHeight);
        int width = Math.Max(0, maxTextWidth) + Math.Max(0, checkWidth) + Math.Max(0, scrollBarWidth) + HorizontalChromePadding;
        int height = Math.Max(safeItemHeight, Math.Min(Math.Max(0, itemCount) * safeItemHeight, safeMaxHeight));
        return new Size(width, height);
    }

    public void PopulateOnDropDownOpening()
    {
        if (List == null || List.IsDisposed || ListHost == null || ListHost.IsDisposed)
            return;

        var registered = getRegisteredAssetKinds?.Invoke() ?? Enumerable.Empty<AssetKind>();
        var selectedTypes = getSelectedAssetTypes();
        var sortedChoices = registered
            .Select(t => (assetType: t, name: AssetTypeContainer.AssetTypeToString(t)))
            .OrderBy(t => t.name)
            .ToList();

        setUpdatingToolbar(true);
        try
        {
            choices.Clear();
            List.BeginUpdate();
            try
            {
                List.Items.Clear();
                foreach (var (assetType, name) in sortedChoices)
                {
                    choices.Add(assetType);
                    List.Items.Add(name, selectedTypes.Contains(assetType));
                }
            }
            finally
            {
                List.EndUpdate();
            }
        }
        finally
        {
            setUpdatingToolbar(false);
        }

        // Wide enough for the longest name plus the check box and scroll bar; tall enough for every item up to the maximum height
        int textWidth = sortedChoices.Count > 0
            ? sortedChoices.Max(t => TextRenderer.MeasureText(t.name, List.Font).Width)
            : TextRenderer.MeasureText("No asset types", List.Font).Width;

        ListHost.Size = ComputePopupSize(
            textWidth,
            sortedChoices.Count,
            List.ItemHeight,
            SystemInformation.MenuCheckSize.Width,
            SystemInformation.VerticalScrollBarWidth,
            ListMaxHeight);

        UpdateCountLabel();
    }

    public void UpdateCountLabel()
    {
        if (CountLabel != null && !CountLabel.IsDisposed)
            CountLabel.Text = ToolbarStateCoordinator.FormatAssetTypeCountLabel(getSelectedAssetTypes().Count);
    }

    private void OnDropDownOpened(object sender, EventArgs e)
    {
        if (List != null && !List.IsDisposed && !List.Disposing)
            List.Focus(); // so the mouse wheel scrolls the list
    }

    private void OnListItemCheck(object sender, ItemCheckEventArgs e)
    {
        if (isUpdatingToolbar())
            return;

        if (e.Index < 0 || e.Index >= choices.Count)
            return;

        var assetType = choices[e.Index];
        if (ToolbarStateCoordinator.TryToggleToolbarAssetType(
            getSelectedAssetTypes(),
            assetType,
            e.NewValue != CheckState.Unchecked,
            out var updatedTypes))
        {
            applySelectedAssetTypes(updatedTypes);
        }
        else
        {
            e.NewValue = CheckState.Unchecked; // the toolbar is full
        }

        UpdateCountLabel();
    }

    public void Dispose()
    {
        if (DropDown != null)
            DropDown.Opened -= OnDropDownOpened;

        if (List != null)
            List.ItemCheck -= OnListItemCheck;

        if (dropDownButton != null && !dropDownButton.IsDisposed && ReferenceEquals(dropDownButton.DropDown, DropDown))
            dropDownButton.DropDown = null;

        if (DropDown != null)
        {
            if (!DropDown.IsDisposed)
                DropDown.Dispose();
            DropDown = null;
        }

        if (ListHost != null)
        {
            if (!ListHost.IsDisposed)
                ListHost.Dispose();
            ListHost = null;
        }

        if (List != null)
        {
            if (!List.IsDisposed)
                List.Dispose();
            List = null;
        }

        if (CountLabel != null)
        {
            if (!CountLabel.IsDisposed)
                CountLabel.Dispose();
            CountLabel = null;
        }

        choices.Clear();
    }
}
