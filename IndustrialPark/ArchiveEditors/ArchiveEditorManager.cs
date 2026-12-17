using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public class ArchiveEditorManager
{
    public readonly List<ArchiveEditor> ArchiveEditors;
    public event Action AssetReferencesChanged;

    internal void NotifyAssetReferencesChanged() => AssetReferencesChanged?.Invoke();

    public ArchiveEditorManager()
    {
        ArchiveEditors = new List<ArchiveEditor>();

        try
        {
            ArchiveEditor.InitializeAssetIcons();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"There was an error setting up the asset type icons: {ex.Message}");
        }
    }

    public ArchiveEditor GetTargetArchiveEditor() => ArchiveEditors.FirstOrDefault(ae => ae.Targeted);

    public void ShowArchiveEditor(ArchiveEditor ae, MainForm mainForm)
    {
        if (ae.AssetListDocked)
            return;

        if (ae.WindowState == FormWindowState.Minimized)
            ae.WindowState = FormWindowState.Normal;

        if (!ae.Visible)
            ae.Show(mainForm);
        ae.Activate();
        ae.ActiveControl = null;
    }

    public ArchiveEditor ArchiveEditorContainingAsset(Asset asset) => ArchiveEditors.FirstOrDefault(ae => ae.archive?.ContainsAsset(asset) ?? false);

    public ArchiveEditor ArchiveEditorContainingAsset(AssetHost host) =>
        host == null
            ? null
            : ArchiveEditors.FirstOrDefault(ae =>
                ae.archive != null &&
                ae.archive.TryGetHost(host.AssetID, out var found) &&
                ReferenceEquals(found, host))
              ?? ArchiveEditorContainingAsset(host.AssetID);

    public ArchiveEditor ArchiveEditorContainingAsset(uint asset) => ArchiveEditors.FirstOrDefault(ae => ae.archive?.ContainsAsset(asset) ?? false);

    public void SetSelectedAssets(List<uint> assetIDs, bool clearIfEmpty = true)
    {
        foreach (ArchiveEditor ae in ArchiveEditors)
            if (ae.archive != null)
                ae.SetSelectedHosts(assetIDs.Where(ae.archive.ContainsAsset).Select(ae.archive.GetHost), clearIfEmpty);
    }

    public void SetSelectedHosts(IEnumerable<AssetHost> hosts, bool clearIfEmpty = true)
    {
        var hostList = hosts?.ToList() ?? [];
        foreach (ArchiveEditor ae in ArchiveEditors)
            if (ae.archive != null)
                ae.SetSelectedHosts(hostList, clearIfEmpty);
    }

    public void SetSelectedAssets(List<Asset> assets, bool clearIfEmpty = true)
    {
        foreach (ArchiveEditor ae in ArchiveEditors)
            if (ae.archive != null)
                ae.SetSelectedAssets(assets, clearIfEmpty);
    }

    public int GetNumberOfSelectedAssets()
    {
        return ArchiveEditors.Sum(ae => ae.SelectedHosts.Count());
    }

    public void CopySelectedAssets(bool hierarchy)
    {
        var hosts = ArchiveEditors.SelectMany(ae => ae.SelectedHosts).ToList();

        if (hierarchy)
            hosts = [.. AssetService.GetAssetHostsAndHierarchy(hosts, WinFormsArchiveHost.Instance.Workspace)];

        var clipboard = BuildClipboardForHosts(
            hosts,
            host => ArchiveEditorContainingAsset(host)?.archive,
            archive => archive.Platform,
            archive => archive.GetSoundData);

        if (clipboard.Count != 0)
            Clipboard.SetText(JsonConvert.SerializeObject(clipboard, Formatting.None));
    }

    internal static List<AssetClipboard> BuildClipboardForHosts<TArchive>(
        IEnumerable<AssetHost> hosts,
        Func<AssetHost, TArchive> resolveArchive,
        Func<TArchive, Platform> getPlatform,
        Func<TArchive, Func<uint, byte[], byte[]>> getSoundDataProvider)
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(resolveArchive);
        ArgumentNullException.ThrowIfNull(getPlatform);
        ArgumentNullException.ThrowIfNull(getSoundDataProvider);

        var clipboard = new List<AssetClipboard>();
        if (hosts == null)
            return clipboard;

        foreach (var host in hosts)
        {
            if (host == null)
                continue;

            var archive = resolveArchive(host);
            if (archive == null)
                continue;

            clipboard.AddRange(AssetService.AssetHostsToClipboard([host], getPlatform(archive), getSoundDataProvider(archive)));
        }

        return clipboard;
    }

    internal static List<AssetClipboard> BuildClipboardForAssets<TArchive>(
        IEnumerable<Asset> assets,
        Func<Asset, TArchive> resolveArchive,
        Func<TArchive, Platform> getPlatform,
        Func<TArchive, Func<uint, byte[], byte[]>> getSoundDataProvider)
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(resolveArchive);
        ArgumentNullException.ThrowIfNull(getPlatform);
        ArgumentNullException.ThrowIfNull(getSoundDataProvider);

        var clipboard = new List<AssetClipboard>();
        if (assets == null)
            return clipboard;

        foreach (var asset in assets)
        {
            if (asset == null)
                continue;

            var archive = resolveArchive(asset);
            if (archive == null)
                continue;

            clipboard.AddRange(AssetService.AssetsToClipboard([asset], getPlatform(archive), getSoundDataProvider(archive)));
        }

        return clipboard;
    }

    public void PasteAssets()
    {
        if (GetTargetArchiveEditor() is ArchiveEditor archiveEditor)
            archiveEditor.PasteAssets();
        else
            MessageBox.Show($"Nothing was pasted because no Archive Editor is selected as the target.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    public void OpenSelectedAssetArchiveEditor(MainForm mainForm)
    {
        foreach (ArchiveEditor ae in ArchiveEditors)
            if (ae.HasSelectedAssets)
                ShowArchiveEditor(ae, mainForm);
    }

    public void OpenHeaderEditor()
    {
        OpenHeaderEditor(
            ArchiveEditors,
            ae => ae.HasSelectedAssets,
            ae => ae.SelectedHosts,
            (ae, host) => ae.EditHeader(host));
    }

    internal static bool OpenHeaderEditor<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> hasSelectedAssets,
        Func<TEditor, IEnumerable<AssetHost>> getSelectedHosts,
        Action<TEditor, AssetHost> editHeader)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(editors);
        ArgumentNullException.ThrowIfNull(hasSelectedAssets);
        ArgumentNullException.ThrowIfNull(getSelectedHosts);
        ArgumentNullException.ThrowIfNull(editHeader);

        var editor = editors.FirstOrDefault(ae => ae != null && hasSelectedAssets(ae));
        var host = editor != null ? getSelectedHosts(editor)?.FirstOrDefault(h => h != null) : null;
        if (host == null)
            return false;

        editHeader(editor, host);
        return true;
    }

    public void DeleteSelectedAssets()
    {
        foreach (ArchiveEditor ae in ArchiveEditors)
            ae.DeleteSelectedAssets();
    }

    public void DeleteAssets(IEnumerable<Asset> assets)
    {
        DeleteAssets(
            assets,
            ArchiveEditorContainingAsset,
            ae => ae.BeginTransactionScope(),
            (ae, assetIDs) => ae.RemoveAssets(assetIDs));
    }

    public void DeleteHosts(IEnumerable<AssetHost> hosts)
    {
        DeleteHosts(
            hosts,
            ArchiveEditorContainingAsset,
            ae => ae.BeginTransactionScope(),
            (ae, assetIDs) => ae.RemoveAssets(assetIDs));
    }

    internal static void DeleteHosts<TArchive>(
        IEnumerable<AssetHost> hosts,
        Func<AssetHost, TArchive> resolveArchive,
        Func<TArchive, IDisposable> beginTransactionScope,
        Action<TArchive, IReadOnlyList<uint>> removeAssets)
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(resolveArchive);
        ArgumentNullException.ThrowIfNull(beginTransactionScope);
        ArgumentNullException.ThrowIfNull(removeAssets);

        if (hosts == null)
            return;

        var archiveOrder = new List<TArchive>();
        var batches = new Dictionary<TArchive, (List<uint> AssetIDs, HashSet<uint> SeenIDs)>();

        foreach (var host in hosts)
        {
            if (host == null)
                continue;

            var archive = resolveArchive(host);
            if (archive == null)
                continue;

            if (!batches.TryGetValue(archive, out var batch))
            {
                batch = (new List<uint>(), new HashSet<uint>());
                batches[archive] = batch;
                archiveOrder.Add(archive);
            }

            if (batch.SeenIDs.Add(host.AssetID))
                batch.AssetIDs.Add(host.AssetID);
        }

        foreach (var archive in archiveOrder)
        {
            using (beginTransactionScope(archive))
            {
                removeAssets(archive, batches[archive].AssetIDs);
            }
        }
    }

    internal static void DeleteAssets<TArchive>(
        IEnumerable<Asset> assets,
        Func<Asset, TArchive> resolveArchive,
        Func<TArchive, IDisposable> beginTransactionScope,
        Action<TArchive, IReadOnlyList<uint>> removeAssets)
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(resolveArchive);
        ArgumentNullException.ThrowIfNull(beginTransactionScope);
        ArgumentNullException.ThrowIfNull(removeAssets);

        if (assets == null)
            return;

        var archiveOrder = new List<TArchive>();
        var batches = new Dictionary<TArchive, (List<uint> AssetIDs, HashSet<uint> SeenIDs)>();

        foreach (var asset in assets)
        {
            if (asset == null)
                continue;

            var archive = resolveArchive(asset);
            if (archive == null)
                continue;

            if (!batches.TryGetValue(archive, out var batch))
            {
                batch = (new List<uint>(), new HashSet<uint>());
                batches[archive] = batch;
                archiveOrder.Add(archive);
            }

            if (batch.SeenIDs.Add(asset.assetID))
                batch.AssetIDs.Add(asset.assetID);
        }

        foreach (var archive in archiveOrder)
        {
            using (beginTransactionScope(archive))
            {
                removeAssets(archive, batches[archive].AssetIDs);
            }
        }
    }

    public void DropSelectedAssets()
    {
        try
        {
            AssetTransformer.DropAssets(
                WinFormsArchiveHost.Instance.Raycast,
                WinFormsArchiveHost.Instance.Undo,
                ArchiveEditors.SelectMany(ae => ae.SelectedHosts));
            Program.MainForm?.gizmoManager?.InvalidatePlacementCache();
        }
        catch (Exception ex)
        {
            MessageBox.Show("An error occurred while dropping the selected assets: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private HashSet<AssetHost> latestHiddenHosts;

    public void HideSelectedAssets()
    {
        ToggleHideSelectedHosts(
            ArchiveEditors,
            ref latestHiddenHosts,
            ae => ae.SelectedHosts,
            (ae, host) => ae.archive != null && ae.archive.TryGetHost(host.AssetID, out var found) && ReferenceEquals(found, host),
            (ae, hosts) => ae.HideAssets(hosts),
            (ae, hosts) => ae.Unhide(hosts),
            (ae, hosts) => ae.SetSelectedHosts(hosts, false));
    }

    public void OnArchiveEditorClosed(ArchiveEditor closedEditor)
    {
        PruneClosedEditorHiddenHosts(
            ArchiveEditors,
            closedEditor,
            ref latestHiddenHosts,
            (ae, host) => ae.archive != null && ae.archive.TryGetHost(host.AssetID, out var found) && ReferenceEquals(found, host));
    }

    internal static void ToggleHideSelectedHosts<TArchive>(
        IReadOnlyList<TArchive> editors,
        ref HashSet<AssetHost> latestHiddenHosts,
        Func<TArchive, IEnumerable<AssetHost>> getSelectedHosts,
        Func<TArchive, AssetHost, bool> containsHost,
        Action<TArchive, HashSet<AssetHost>> hideHosts,
        Action<TArchive, HashSet<AssetHost>> unhideHosts,
        Action<TArchive, IReadOnlyList<AssetHost>> setSelectedHosts)
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(editors);
        ArgumentNullException.ThrowIfNull(getSelectedHosts);
        ArgumentNullException.ThrowIfNull(containsHost);
        ArgumentNullException.ThrowIfNull(hideHosts);
        ArgumentNullException.ThrowIfNull(unhideHosts);
        ArgumentNullException.ThrowIfNull(setSelectedHosts);

        var hosts = editors
            .Where(ae => ae != null)
            .SelectMany(ae => getSelectedHosts(ae) ?? Enumerable.Empty<AssetHost>())
            .Where(h => h != null)
            .ToHashSet();

        if (hosts.Count > 0)
        {
            foreach (var host in hosts)
                host.IsInvisible = true;
            foreach (var ae in editors)
                if (ae != null)
                    hideHosts(ae, hosts);

            latestHiddenHosts = hosts;
        }
        else if (latestHiddenHosts != null && latestHiddenHosts.Count > 0)
        {
            foreach (var host in latestHiddenHosts)
                host.IsInvisible = false;
            foreach (var ae in editors)
            {
                if (ae == null)
                    continue;

                unhideHosts(ae, latestHiddenHosts);
                var matchingHosts = latestHiddenHosts.Where(host => containsHost(ae, host)).ToList();
                if (matchingHosts.Count > 0)
                    setSelectedHosts(ae, matchingHosts);
            }
            latestHiddenHosts = null;
        }
    }

    internal static void PruneClosedEditorHiddenHosts<TArchive>(
        IReadOnlyList<TArchive> openEditors,
        TArchive closedEditor,
        ref HashSet<AssetHost> latestHiddenHosts,
        Func<TArchive, AssetHost, bool> containsHost)
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(containsHost);

        if (latestHiddenHosts == null || latestHiddenHosts.Count == 0)
            return;

        if (openEditors == null || openEditors.Count == 0)
        {
            latestHiddenHosts = null;
            return;
        }

        latestHiddenHosts.RemoveWhere(host =>
            host == null ||
            (closedEditor != null && containsHost(closedEditor, host)) ||
            !openEditors.Any(ae => ae != null && !ReferenceEquals(ae, closedEditor) && containsHost(ae, host)));

        if (latestHiddenHosts.Count == 0)
            latestHiddenHosts = null;
    }

    internal static void ToggleHideSelectedAssets<TArchive>(
        IReadOnlyList<TArchive> editors,
        ref HashSet<Asset> latestHiddenAssets,
        Func<TArchive, IEnumerable<Asset>> getSelectedAssets,
        Func<TArchive, Asset, bool> containsAsset,
        Action<TArchive, HashSet<Asset>> hideAssets,
        Action<TArchive, HashSet<Asset>> unhideAssets,
        Action<TArchive, IReadOnlyList<Asset>> setSelectedAssets)
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(editors);
        ArgumentNullException.ThrowIfNull(getSelectedAssets);
        ArgumentNullException.ThrowIfNull(containsAsset);
        ArgumentNullException.ThrowIfNull(hideAssets);
        ArgumentNullException.ThrowIfNull(unhideAssets);
        ArgumentNullException.ThrowIfNull(setSelectedAssets);

        var assets = editors
            .Where(ae => ae != null)
            .SelectMany(ae => getSelectedAssets(ae) ?? Enumerable.Empty<Asset>())
            .Where(a => a != null)
            .ToHashSet();

        if (assets.Count > 0)
        {
            // hide assets
            foreach (var asset in assets)
                asset.isInvisible = true;
            foreach (var ae in editors)
                if (ae != null)
                    hideAssets(ae, assets);

            latestHiddenAssets = assets;
        }
        else if (latestHiddenAssets != null && latestHiddenAssets.Count > 0)
        {
            // unhide latest hidden assets
            foreach (var asset in latestHiddenAssets)
                asset.isInvisible = false;
            foreach (var ae in editors)
            {
                if (ae == null)
                    continue;

                unhideAssets(ae, latestHiddenAssets);
                var matchingAssets = latestHiddenAssets.Where(asset => containsAsset(ae, asset)).ToList();
                if (matchingAssets.Count > 0)
                    setSelectedAssets(ae, matchingAssets);
            }
            latestHiddenAssets = null;
        }
    }

    internal static void PruneClosedEditorHiddenAssets<TArchive>(
        IReadOnlyList<TArchive> openEditors,
        TArchive closedEditor,
        ref HashSet<Asset> latestHiddenAssets,
        Func<TArchive, Asset, bool> containsAsset)
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(containsAsset);

        if (latestHiddenAssets == null || latestHiddenAssets.Count == 0)
            return;

        if (openEditors == null || openEditors.Count == 0)
        {
            latestHiddenAssets = null;
            return;
        }

        latestHiddenAssets.RemoveWhere(asset =>
            asset == null ||
            (closedEditor != null && containsAsset(closedEditor, asset)) ||
            !openEditors.Any(ae => ae != null && !ReferenceEquals(ae, closedEditor) && containsAsset(ae, asset)));

        if (latestHiddenAssets.Count == 0)
            latestHiddenAssets = null;
    }

    public bool UnhideAllAssets()
    {
        bool unhid = false;
        foreach (var ae in ArchiveEditors)
            unhid |= ae.UnhideAllAssets();
        return unhid;
    }

    public void ClearTemplateFocus()
    {
        foreach (ArchiveEditor archiveEditor in ArchiveEditors)
            archiveEditor.SetTargetedOff();
    }

    public void ResetMovementPreview()
    {
        Program.Renderer?.Assets?.ResetMovementPreviews();
    }

    public bool PlaceTemplatesAt(AssetTemplate template, List<Vector3> positions)
    {
        if (template == AssetTemplate.Null || positions == null || positions.Count == 0)
            return false;
        if (GetTargetArchiveEditor() is not ArchiveEditor ae)
        {
            MessageBox.Show($"The template could not be placed because no Archive Editor is selected as the target.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        var selected = new List<AssetHost>();
        foreach (Vector3 position in positions)
        {
            var placed = ae.PlaceTemplateHosts(template, position);
            if (placed == null || placed.Count == 0)
                return false;
            selected.AddRange(placed);
        }
        if (selected.Count != 0)
            SetSelectedHosts(selected);
        return true;
    }
}
