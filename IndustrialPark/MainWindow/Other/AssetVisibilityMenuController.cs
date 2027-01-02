using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// Builds, diffs, and synchronizes the Display -> Asset Types visibility menu items
/// through <see cref="IAssetVisibilityRegistry"/> and <see cref="MainFormWorkspaceCoordinator"/>.
/// </summary>
internal sealed class AssetVisibilityMenuController
{
    private readonly ToolStripMenuItem assetTypesMenu;
    private readonly ToolStripItem enableAllItem;
    private readonly ToolStripItem disableAllItem;
    private readonly ToolStripItem separatorItem;
    private readonly IAssetVisibilityRegistry visibilityRegistry;
    private readonly Action updateToolbarVisibilityButtons;
    private readonly Action showDropDowns;

    internal ToolStripMenuItem[] Items { get; private set; }

    public AssetVisibilityMenuController(
        ToolStripMenuItem assetTypesMenu,
        ToolStripItem enableAllItem,
        ToolStripItem disableAllItem,
        ToolStripItem separatorItem,
        IAssetVisibilityRegistry visibilityRegistry,
        Action updateToolbarVisibilityButtons,
        Action showDropDowns)
    {
        this.assetTypesMenu = assetTypesMenu ?? throw new ArgumentNullException(nameof(assetTypesMenu));
        this.enableAllItem = enableAllItem ?? throw new ArgumentNullException(nameof(enableAllItem));
        this.disableAllItem = disableAllItem ?? throw new ArgumentNullException(nameof(disableAllItem));
        this.separatorItem = separatorItem ?? throw new ArgumentNullException(nameof(separatorItem));
        this.visibilityRegistry = visibilityRegistry ?? throw new ArgumentNullException(nameof(visibilityRegistry));
        this.updateToolbarVisibilityButtons = updateToolbarVisibilityButtons;
        this.showDropDowns = showDropDowns;
    }

    public void Setup(IEnumerable<IArchiveSession> archiveSessions)
    {
        var assetTypes = new HashSet<AssetKind>();
        if (archiveSessions != null)
        {
            foreach (var session in archiveSessions.Where(s => s.HasArchive))
                foreach (var assetType in session.AssetTypes)
                    assetTypes.Add(assetType);
        }

        var entries = MainFormWorkspaceCoordinator.BuildVisibilityMenuEntries(assetTypes, visibilityRegistry);
        var currentEntries = Items == null
            ? null
            : Array.ConvertAll(Items, item => new AssetVisibilityMenuEntry(
                (AssetKind)item.Tag,
                item.Text,
                item.Checked));

        var diff = MainFormWorkspaceCoordinator.DiffVisibilityMenuEntries(currentEntries, entries);
        if (diff == AssetVisibilityMenuDiffKind.Unchanged)
            return;

        if (diff == AssetVisibilityMenuDiffKind.UpdateVisibilityOnly)
        {
            for (int i = 0; i < entries.Count; i++)
                ApplyCheckState(Items[i], entries[i].IsVisible);
            return;
        }

        assetTypesMenu.DropDown.SuspendLayout();
        try
        {
            var itemsToDispose = new List<ToolStripItem>();
            foreach (ToolStripItem item in assetTypesMenu.DropDownItems)
            {
                if (item != enableAllItem && item != disableAllItem && item != separatorItem)
                    itemsToDispose.Add(item);
            }

            assetTypesMenu.DropDownItems.Clear();
            foreach (var item in itemsToDispose)
                item.Dispose();

            assetTypesMenu.DropDownItems.AddRange(new[]
            {
                enableAllItem,
                disableAllItem,
                separatorItem
            });

            Items = CreateMenuItems(entries);
            if (Items.Length > 0)
                assetTypesMenu.DropDownItems.AddRange(Items);
        }
        finally
        {
            assetTypesMenu.DropDown.ResumeLayout();
        }
    }

    public void SyncCheckStates()
    {
        if (Items == null)
            return;

        for (int i = 0; i < Items.Length; i++)
        {
            var item = Items[i];
            ApplyCheckState(item, visibilityRegistry.IsVisible((AssetKind)item.Tag));
        }
    }

    public void SetKindChecked(AssetKind kind, bool isVisible)
    {
        if (Items == null)
            return;

        for (int i = 0; i < Items.Length; i++)
        {
            if ((AssetKind)Items[i].Tag == kind)
                ApplyCheckState(Items[i], isVisible);
        }
    }

    public void ApplyBulkUpdate(BulkAssetVisibilityAction action)
    {
        var displayedKinds = Items == null
            ? Array.Empty<AssetKind>()
            : Array.ConvertAll(Items, item => (AssetKind)item.Tag);

        MainFormWorkspaceCoordinator.ApplyBulkVisibilityUpdate(
            action,
            displayedKinds,
            visibilityRegistry,
            SyncCheckStates,
            updateToolbarVisibilityButtons,
            showDropDowns);
    }

    private ToolStripMenuItem[] CreateMenuItems(IReadOnlyList<AssetVisibilityMenuEntry> entries)
    {
        var items = new ToolStripMenuItem[entries.Count];

        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var item = new ToolStripMenuItem(entry.Label)
            {
                Checked = entry.IsVisible,
                CheckState = entry.IsVisible ? CheckState.Checked : CheckState.Unchecked,
                Tag = entry.Kind
            };
            item.Click += (_, _) =>
            {
                item.Checked = !item.Checked;
                visibilityRegistry.SetVisible(entry.Kind, item.Checked);
                SyncCheckStates();
                updateToolbarVisibilityButtons?.Invoke();
                showDropDowns?.Invoke();
            };
            items[i] = item;
        }

        return items;
    }

    private static void ApplyCheckState(ToolStripMenuItem item, bool isVisible)
    {
        if (item.Checked != isVisible)
            item.Checked = isVisible;
        CheckState expectedState = isVisible ? CheckState.Checked : CheckState.Unchecked;
        if (item.CheckState != expectedState)
            item.CheckState = expectedState;
    }
}
