using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public class ArchiveEditorManager : IAssetReferenceNotifier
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

    public ArchiveEditor GetTargetArchiveEditor() =>
        GetTargetArchiveEditor(ArchiveEditors, ae => ae.Targeted, ae => ae.archive != null);

    internal static TEditor GetTargetArchiveEditor<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> isTargeted,
        Func<TEditor, bool> hasArchive)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(isTargeted);
        ArgumentNullException.ThrowIfNull(hasArchive);

        if (editors == null)
            return null;

        return editors.FirstOrDefault(ae => ae != null && isTargeted(ae) && hasArchive(ae));
    }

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
        SetSelectedHosts(
            ArchiveEditors,
            hosts,
            clearIfEmpty,
            ae => ae.archive != null,
            (ae, host) => ae.archive.TryGetHost(host.AssetID, out var found) && ReferenceEquals(found, host),
            (ae, matchingHosts, clear) => ae.SetSelectedHosts(matchingHosts, clear));
    }

    internal static void SetSelectedHosts<TEditor>(
        IEnumerable<TEditor> editors,
        IEnumerable<AssetHost> hosts,
        bool clearIfEmpty,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, AssetHost, bool> containsHost,
        Action<TEditor, IReadOnlyList<AssetHost>, bool> setSelectedHosts)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(hasArchive);
        ArgumentNullException.ThrowIfNull(containsHost);
        ArgumentNullException.ThrowIfNull(setSelectedHosts);

        if (editors == null)
            return;

        var hostList = hosts?.Where(h => h != null).ToList() ?? [];
        foreach (var ae in editors)
        {
            if (ae == null || !hasArchive(ae))
                continue;

            var matchingHosts = hostList.Where(host => containsHost(ae, host)).ToList();
            setSelectedHosts(ae, matchingHosts, clearIfEmpty);
        }
    }

    public void SetSelectedAssets(List<Asset> assets, bool clearIfEmpty = true)
    {
        SetSelectedAssets(
            ArchiveEditors,
            assets,
            clearIfEmpty,
            ae => ae.archive != null,
            (ae, asset) => ae.archive.TryGetHost(asset.assetID, out var found) && ReferenceEquals(found.LegacyAsset, asset) ? found : null,
            (ae, matchingHosts, clear) => ae.SetSelectedHosts(matchingHosts, clear));
    }

    internal static void SetSelectedAssets<TEditor>(
        IEnumerable<TEditor> editors,
        IEnumerable<Asset> assets,
        bool clearIfEmpty,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, Asset, AssetHost> resolveOwnedHost,
        Action<TEditor, IReadOnlyList<AssetHost>, bool> setSelectedHosts)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(hasArchive);
        ArgumentNullException.ThrowIfNull(resolveOwnedHost);
        ArgumentNullException.ThrowIfNull(setSelectedHosts);

        if (editors == null)
            return;

        var assetList = assets?.Where(a => a != null).ToList() ?? [];
        foreach (var ae in editors)
        {
            if (ae == null || !hasArchive(ae))
                continue;

            var matchingHosts = new List<AssetHost>();
            foreach (var asset in assetList)
            {
                var host = resolveOwnedHost(ae, asset);
                if (host != null)
                    matchingHosts.Add(host);
            }

            setSelectedHosts(ae, matchingHosts, clearIfEmpty);
        }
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

        if (!TryWriteClipboardPayload(clipboard, out string errorMessage))
        {
            Program.Logger?.Log($"Unable to copy selected assets: {errorMessage}");
            MessageBox.Show("Unable to copy selected assets: " + errorMessage);
        }
    }

    internal static bool TryWriteClipboardPayload(
        IReadOnlyCollection<AssetClipboard> clipboard,
        out string errorMessage,
        Action<string> clipboardSetter = null)
    {
        errorMessage = null;
        if (clipboard == null || clipboard.Count == 0)
            return true;

        string serialized = JsonConvert.SerializeObject(clipboard, Formatting.None);
        return ArchiveEditorAsyncGuard.TrySetClipboardText(serialized, out errorMessage, clipboardSetter);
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

    public void DropSelectedAssets()
    {
        try
        {
            DropSelectedAssets(
                ArchiveEditors,
                ae => ae.BeginPropertyChangeBatch(),
                ae => ae.SelectedHosts,
                hosts => AssetTransformer.DropAssets(
                    WinFormsArchiveHost.Instance.Raycast,
                    WinFormsArchiveHost.Instance.Undo,
                    hosts),
                () => Program.MainForm?.gizmoManager?.InvalidatePlacementCache());
        }
        catch (Exception ex)
        {
            MessageBox.Show("An error occurred while dropping the selected assets: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal static void DropSelectedAssets<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, IDisposable> beginPropertyChangeBatch,
        Func<TEditor, IEnumerable<AssetHost>> getSelectedHosts,
        Action<IEnumerable<AssetHost>> dropHosts,
        Action invalidatePlacementCache = null)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(beginPropertyChangeBatch);
        ArgumentNullException.ThrowIfNull(getSelectedHosts);
        ArgumentNullException.ThrowIfNull(dropHosts);

        if (editors == null)
            return;

        var openEditors = editors.Where(ae => ae != null).ToList();
        var batchScopes = new List<IDisposable>(openEditors.Count);
        try
        {
            foreach (var editor in openEditors)
            {
                var scope = beginPropertyChangeBatch(editor);
                if (scope != null)
                    batchScopes.Add(scope);
            }

            dropHosts(openEditors.SelectMany(ae => getSelectedHosts(ae) ?? Enumerable.Empty<AssetHost>()));
        }
        finally
        {
            List<Exception> disposeExceptions = null;
            for (int i = batchScopes.Count - 1; i >= 0; i--)
            {
                try
                {
                    batchScopes[i].Dispose();
                }
                catch (Exception ex)
                {
                    disposeExceptions ??= [];
                    disposeExceptions.Add(ex);
                }
            }

            if (disposeExceptions != null)
            {
                if (disposeExceptions.Count == 1)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(disposeExceptions[0]).Throw();
                throw new AggregateException(disposeExceptions);
            }
        }

        invalidatePlacementCache?.Invoke();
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

    public bool UnhideAllAssets()
    {
        bool unhid = false;
        foreach (var ae in ArchiveEditors)
            if (ae?.archive != null)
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
        return PlaceTemplatesAt(
            ArchiveEditors,
            template,
            positions,
            GetTargetArchiveEditor,
            () => MessageBox.Show($"The template could not be placed because no Archive Editor is selected as the target.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning),
            (ae, tmpl, pos) => ae.PlaceTemplateHostsAt(tmpl, pos),
            ae => ae.archive != null,
            ae => ae.SetSelectedHosts([], clearIfEmpty: true));
    }

    internal static bool PlaceTemplatesAt<TEditor>(
        IEnumerable<TEditor> editors,
        AssetTemplate template,
        IReadOnlyList<Vector3> positions,
        Func<TEditor> getTargetEditor,
        Action showNoTargetWarning,
        Func<TEditor, AssetTemplate, IReadOnlyList<Vector3>, List<AssetHost>> placeTemplateHostsAt,
        Func<TEditor, bool> hasArchive,
        Action<TEditor> clearSelection)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(getTargetEditor);
        ArgumentNullException.ThrowIfNull(placeTemplateHostsAt);
        ArgumentNullException.ThrowIfNull(hasArchive);
        ArgumentNullException.ThrowIfNull(clearSelection);

        if (template == AssetTemplate.Null || positions == null || positions.Count == 0)
            return false;

        TEditor targetEditor = getTargetEditor();
        if (targetEditor == null)
        {
            showNoTargetWarning?.Invoke();
            return false;
        }

        List<AssetHost> placed = placeTemplateHostsAt(targetEditor, template, positions);
        if (placed == null || placed.Count == 0)
            return false;

        if (editors != null)
        {
            foreach (TEditor editor in editors)
            {
                if (editor != null && !ReferenceEquals(editor, targetEditor) && hasArchive(editor))
                    clearSelection(editor);
            }
        }

        return true;
    }
}
