using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public abstract class InternalEditor : OwnerFocusForm
{
    public static bool EnableAssetToolButtons = false;

    protected readonly ArchiveEditor archiveEditor;
    protected AssetHost assetHost;
    protected Asset asset;

    public bool IsDocked = false;
    public bool CanBeDocked => CanDockAssetEditor(assetHost);
    public static bool CanDockAssetEditor(Asset asset) => asset is not (AssetSound or AssetRenderWareModel);
    public static bool CanDockAssetEditor(AssetHost host) => host?.LegacyAsset is not (AssetSound or AssetRenderWareModel);

    public InternalEditor(AssetHost assetHost, ArchiveEditor archiveEditor)
    {
        this.assetHost = assetHost ?? throw new ArgumentNullException(nameof(assetHost));
        this.asset = assetHost.LegacyAsset;
        this.archiveEditor = archiveEditor;

        SubscribeAssetChanged();
    }

    public InternalEditor(Asset asset, ArchiveEditor archiveEditor)
        : this(ResolveAssetHost(asset, archiveEditor), archiveEditor)
    {
    }

    protected static AssetHost ResolveAssetHost(Asset asset, ArchiveEditor archiveEditor)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (archiveEditor?.archive != null &&
            archiveEditor.archive.TryGetHost(asset.assetID, out var existingHost) &&
            ReferenceEquals(existingHost.LegacyAsset, asset))
        {
            return existingHost;
        }

        return AssetHost.FromLegacy(asset, archiveEditor?.archive?.Platform ?? Platform.GameCube, asset.alignment);
    }

    public AssetHost GetAssetHost() => assetHost;
    public Asset GetAsset() => asset;
    public uint GetAssetID() => assetHost.AssetID;
    public bool IsForArchive(Archive archive) => ReferenceEquals(archiveEditor?.archive, archive);

    public virtual void SetAsset(AssetHost newHost)
    {
        ArgumentNullException.ThrowIfNull(newHost);
        if (assetHost.AssetID != newHost.AssetID || assetHost.AssetType != newHost.AssetType)
            throw new ArgumentException("Cannot change the asset identity or type of an InternalEditor.");

        UnsubscribeAssetChanged();
        assetHost = newHost;
        asset = newHost.LegacyAsset;
        SubscribeAssetChanged();
        Text = newHost.AssetName;
        OnAssetReplaced();
        if (IsHandleCreated)
            RefreshPropertyGrid();
    }

    public virtual void SetAsset(Asset newAsset)
    {
        SetAsset(ResolveAssetHost(newAsset, archiveEditor));
    }

    private void SubscribeAssetChanged()
    {
        if (asset != null)
            asset.PropertyChanged += RefreshPropertyGridDelegate;
        else if (assetHost != null)
            assetHost.AssetPropertyChanged += RefreshPropertyGridDelegate;
    }

    private void UnsubscribeAssetChanged()
    {
        if (asset != null)
            asset.PropertyChanged -= RefreshPropertyGridDelegate;
        else if (assetHost != null)
            assetHost.AssetPropertyChanged -= RefreshPropertyGridDelegate;
    }

    protected virtual void OnAssetReplaced()
    {
    }

    public virtual void RefreshPropertyGrid()
    {
    }

    protected void RefreshPropertyGridDelegate(bool propertyChanged) => RefreshPropertyGrid();

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel)
            UnsubscribeAssetChanged();
    }

    public event EventHandler FormDropped;
    private const int WM_MOVING = 0x0216;
    private const int WM_EXITSIZEMOVE = 0x0232;
    private bool isInDockingZone;
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        if (IsDocked || this.Owner is not MainForm mainForm)
            return;

        if (m.Msg == WM_MOVING)
        {
            isInDockingZone = mainForm.IsPointerInDockingZone();
        }
        else if (m.Msg == WM_EXITSIZEMOVE)
        {
            if (isInDockingZone)
            {
                isInDockingZone = false;
                FormDropped?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public static string[] GetPropertyPath(GridItem item)
    {
        var path = new List<string>();
        while (item != null)
        {
            if (item.GridItemType == GridItemType.Property)
                path.Add(item.PropertyDescriptor.Name);
            item = item.Parent;
        }
        path.Reverse();
        return path.ToArray();
    }

    public static void SelectFirstProperty(GridItem gridItem)
    {
        if (gridItem == null)
            return;

        var root = gridItem;
        while (root.Parent != null)
            root = root.Parent;
        FindFirstPropertyRecursive(root)?.Select();
    }

    public static GridItem FindFirstPropertyRecursive(GridItem item)
    {
        if (item?.GridItems == null)
            return null;

        foreach (GridItem child in item.GridItems)
        {
            if (child.GridItemType == GridItemType.Property)
                return child;
            if (child.GridItemType == GridItemType.Category && child.GridItems.Count > 0)
            {
                var nested = FindFirstPropertyRecursive(child);
                if (nested != null)
                    return nested;
            }
        }
        return null;
    }

    public void OpenWikiPage()
    {
        // todo: add more options of wiki pages
        var code = assetHost.AssetType.GetCode();
        if (assetHost.AssetType == AssetType.Dynamic)
        {
            var typeString = asset?.TypeString ?? assetHost.AssetKind.DynamicKind?.ToString();
            if (!string.IsNullOrEmpty(typeString))
                code += $"/{typeString}";
        }
        using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo() { FileName = AboutBox.WikiLink + code, UseShellExecute = true });
    }

    protected void buttonFindCallers_Click(object sender, EventArgs e)
    {
        Program.EditorManager.OpenWhoTargetsAssetEditors(GetAssetID());
    }

    protected void buttonHelp_Click(object sender, EventArgs e)
    {
        OpenWikiPage();
    }

    protected void editHeaderToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asset != null && archiveEditor.EditHeader(asset) is Asset newAsset)
            Program.EditorManager.OpenAssetEditor(newAsset, MousePosition);
    }

    protected void viewToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asset is IPositionableAsset pos && asset is not AssetSFX { PlayIn3D: false })
            Program.Renderer.Camera.ShowAssetOnViewport(pos, Program.Renderer.Assets);
    }

    protected void copyToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asset == null || archiveEditor?.archive == null)
            return;
        try
        {
            var clipboard = AssetService.AssetsToClipboard([asset], archiveEditor.archive.Platform, archiveEditor.archive.GetSoundData);
            Clipboard.SetText(JsonConvert.SerializeObject(clipboard, Formatting.None));
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Unable to copy asset to clipboard: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    protected void copyHierarchyToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asset == null || archiveEditor?.archive == null)
            return;
        try
        {
            List<Asset> assets = [asset];
            assets = [.. AssetService.GetAssetsAndHierarchy(assets)];
            var clipboard = AssetService.AssetsToClipboard(assets, archiveEditor.archive.Platform, archiveEditor.archive.GetSoundData);
            Clipboard.SetText(JsonConvert.SerializeObject(clipboard, Formatting.None));
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Unable to copy asset hierarchy to clipboard: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    protected void removeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var result = MessageBox.Show($"Are you sure you want to delete asset [{assetHost.AssetID:X8}] {assetHost.AssetName} ({AssetTypeContainer.AssetTypeToString(assetHost.AssetType)})?", "Confirm asset removal", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (result == DialogResult.Yes)
        {
            using (archiveEditor.BeginTransactionScope())
            {
                archiveEditor.RemoveAssets([assetHost.AssetID]);
            }
        }
    }
}