using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;

namespace IndustrialPark.ArchiveEditors;

public sealed class ArchiveWorkspaceCoordinator
{
    private HashSet<AssetHost> latestHiddenHosts;

    public bool HasLatestHiddenHosts => latestHiddenHosts is { Count: > 0 };

    public static TEditor GetTargetArchiveEditor<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> isTargeted,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(isTargeted);
        ArgumentNullException.ThrowIfNull(hasArchive);

        if (editors == null)
            return null;

        return editors.FirstOrDefault(ae =>
            ae != null &&
            isTargeted(ae) &&
            hasArchive(ae) &&
            (isBusyOrClosing == null || !isBusyOrClosing(ae)));
    }

    public static TEditor FindEditorContainingAsset<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> containsAsset)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(containsAsset);

        if (editors == null)
            return null;

        return editors.FirstOrDefault(ae => ae != null && containsAsset(ae));
    }

    public static TEditor FindEditorContainingHost<TEditor>(
        IEnumerable<TEditor> editors,
        AssetHost host,
        Func<TEditor, AssetHost, bool> containsExactHost,
        Func<TEditor, uint, bool> containsAssetId)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(containsExactHost);
        ArgumentNullException.ThrowIfNull(containsAssetId);

        if (editors == null || host == null)
            return null;

        var editorList = editors as IReadOnlyList<TEditor> ?? editors.ToList();
        return editorList.FirstOrDefault(ae => ae != null && containsExactHost(ae, host))
            ?? editorList.FirstOrDefault(ae => ae != null && containsAssetId(ae, host.AssetID));
    }

    public static void SetSelectedAssetIds<TEditor>(
        IEnumerable<TEditor> editors,
        IEnumerable<uint> assetIDs,
        bool clearIfEmpty,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, uint, AssetHost> resolveHostById,
        Action<TEditor, IReadOnlyList<AssetHost>, bool> setSelectedHosts)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(hasArchive);
        ArgumentNullException.ThrowIfNull(resolveHostById);
        ArgumentNullException.ThrowIfNull(setSelectedHosts);

        if (editors == null)
            return;

        var idList = assetIDs?.ToList() ?? [];
        foreach (var ae in editors)
        {
            if (ae == null || !hasArchive(ae))
                continue;

            var matchingHosts = new List<AssetHost>();
            foreach (uint id in idList)
            {
                AssetHost host = resolveHostById(ae, id);
                if (host != null)
                    matchingHosts.Add(host);
            }

            setSelectedHosts(ae, matchingHosts, clearIfEmpty);
        }
    }

    public static void SetSelectedHosts<TEditor>(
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

    public static void SetSelectedAssets<TEditor>(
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

    public static int GetNumberOfSelectedAssets<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, IEnumerable<AssetHost>> getSelectedHosts)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(getSelectedHosts);

        if (editors == null)
            return 0;

        return editors.Where(ae => ae != null).Sum(ae => getSelectedHosts(ae)?.Count() ?? 0);
    }

    public static bool TryWriteClipboardPayload(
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

    public static List<AssetClipboard> BuildClipboardForHosts<TArchive>(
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

    public static bool PasteToTargetEditor<TEditor>(
        Func<TEditor> getTargetEditor,
        Action<TEditor> pasteAssets,
        Action showNoTargetWarning = null,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(getTargetEditor);
        ArgumentNullException.ThrowIfNull(pasteAssets);

        TEditor targetEditor = getTargetEditor();
        if (targetEditor == null)
        {
            showNoTargetWarning?.Invoke();
            return false;
        }

        if (isBusyOrClosing != null && isBusyOrClosing(targetEditor))
            return false;

        pasteAssets(targetEditor);
        return true;
    }

    public static bool OpenHeaderEditor<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> hasSelectedAssets,
        Func<TEditor, IEnumerable<AssetHost>> getSelectedHosts,
        Action<TEditor, AssetHost> editHeader,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(editors);
        ArgumentNullException.ThrowIfNull(hasSelectedAssets);
        ArgumentNullException.ThrowIfNull(getSelectedHosts);
        ArgumentNullException.ThrowIfNull(editHeader);

        var editor = editors.FirstOrDefault(ae =>
            ae != null &&
            (isBusyOrClosing == null || !isBusyOrClosing(ae)) &&
            hasSelectedAssets(ae));
        var host = editor != null ? getSelectedHosts(editor)?.FirstOrDefault(h => h != null) : null;
        if (host == null)
            return false;

        editHeader(editor, host);
        return true;
    }

    public static void DeleteHosts<TArchive>(
        IEnumerable<AssetHost> hosts,
        Func<AssetHost, TArchive> resolveArchive,
        Func<TArchive, IDisposable> beginTransactionScope,
        Action<TArchive, IReadOnlyList<uint>> removeAssets,
        Func<TArchive, bool> isBusyOrClosing = null)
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
            if (archive == null || (isBusyOrClosing != null && isBusyOrClosing(archive)))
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

    public static void DropSelectedAssets<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, IDisposable> beginPropertyChangeBatch,
        Func<TEditor, IEnumerable<AssetHost>> getSelectedHosts,
        Action<IEnumerable<AssetHost>> dropHosts,
        Action invalidatePlacementCache = null,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(beginPropertyChangeBatch);
        ArgumentNullException.ThrowIfNull(getSelectedHosts);
        ArgumentNullException.ThrowIfNull(dropHosts);

        if (editors == null)
            return;

        var openEditors = editors.Where(ae => ae != null && (isBusyOrClosing == null || !isBusyOrClosing(ae))).ToList();
        if (openEditors.Count == 0)
            return;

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
                    ExceptionDispatchInfo.Capture(disposeExceptions[0]).Throw();
                throw new AggregateException(disposeExceptions);
            }
        }

        invalidatePlacementCache?.Invoke();
    }

    public void ToggleHideSelectedHosts<TArchive>(
        IReadOnlyList<TArchive> editors,
        Func<TArchive, IEnumerable<AssetHost>> getSelectedHosts,
        Func<TArchive, AssetHost, bool> containsHost,
        Action<TArchive, HashSet<AssetHost>> hideHosts,
        Action<TArchive, HashSet<AssetHost>> unhideHosts,
        Action<TArchive, IReadOnlyList<AssetHost>> setSelectedHosts,
        Func<TArchive, bool> isBusyOrClosing = null)
        where TArchive : class =>
        ToggleHideSelectedHosts(editors, ref latestHiddenHosts, getSelectedHosts, containsHost, hideHosts, unhideHosts, setSelectedHosts, isBusyOrClosing);

    public void PruneClosedEditorHiddenHosts<TArchive>(
        IReadOnlyList<TArchive> openEditors,
        TArchive closedEditor,
        Func<TArchive, AssetHost, bool> containsHost)
        where TArchive : class =>
        PruneClosedEditorHiddenHosts(openEditors, closedEditor, ref latestHiddenHosts, containsHost);

    public static void ToggleHideSelectedHosts<TArchive>(
        IReadOnlyList<TArchive> editors,
        ref HashSet<AssetHost> latestHiddenHosts,
        Func<TArchive, IEnumerable<AssetHost>> getSelectedHosts,
        Func<TArchive, AssetHost, bool> containsHost,
        Action<TArchive, HashSet<AssetHost>> hideHosts,
        Action<TArchive, HashSet<AssetHost>> unhideHosts,
        Action<TArchive, IReadOnlyList<AssetHost>> setSelectedHosts,
        Func<TArchive, bool> isBusyOrClosing = null)
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(editors);
        ArgumentNullException.ThrowIfNull(getSelectedHosts);
        ArgumentNullException.ThrowIfNull(containsHost);
        ArgumentNullException.ThrowIfNull(hideHosts);
        ArgumentNullException.ThrowIfNull(unhideHosts);
        ArgumentNullException.ThrowIfNull(setSelectedHosts);

        var activeEditors = editors.Where(ae => ae != null && (isBusyOrClosing == null || !isBusyOrClosing(ae))).ToList();
        var hosts = activeEditors.SelectMany(ae => getSelectedHosts(ae) ?? Enumerable.Empty<AssetHost>()).Where(h => h != null).ToHashSet();
        if (hosts.Count > 0)
        {
            foreach (var host in hosts) host.IsInvisible = true;
            foreach (var ae in activeEditors) hideHosts(ae, hosts);
            latestHiddenHosts = hosts;
        }
        else if (latestHiddenHosts is { Count: > 0 })
        {
            HashSet<AssetHost> hostsToUnhide = isBusyOrClosing == null
                ? latestHiddenHosts
                : latestHiddenHosts.Where(host => activeEditors.Any(ae => containsHost(ae, host))).ToHashSet();

            if (hostsToUnhide.Count == 0)
                return;

            foreach (var host in hostsToUnhide) host.IsInvisible = false;
            foreach (var ae in activeEditors)
            {
                unhideHosts(ae, hostsToUnhide);
                var matchingHosts = hostsToUnhide.Where(host => containsHost(ae, host)).ToList();
                if (matchingHosts.Count > 0) setSelectedHosts(ae, matchingHosts);
            }

            if (isBusyOrClosing == null)
            {
                latestHiddenHosts = null;
            }
            else
            {
                latestHiddenHosts.ExceptWith(hostsToUnhide);
                if (latestHiddenHosts.Count == 0)
                    latestHiddenHosts = null;
            }
        }
    }

    public static void PruneClosedEditorHiddenHosts<TArchive>(
        IReadOnlyList<TArchive> openEditors,
        TArchive closedEditor,
        ref HashSet<AssetHost> latestHiddenHosts,
        Func<TArchive, AssetHost, bool> containsHost)
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(containsHost);
        if (latestHiddenHosts is not { Count: > 0 }) return;
        if (openEditors is not { Count: > 0 }) { latestHiddenHosts = null; return; }

        latestHiddenHosts.RemoveWhere(host =>
            host == null ||
            (closedEditor != null && containsHost(closedEditor, host)) ||
            !openEditors.Any(ae => ae != null && !ReferenceEquals(ae, closedEditor) && containsHost(ae, host)));

        if (latestHiddenHosts.Count == 0)
            latestHiddenHosts = null;
    }

    public static bool UnhideAllAssets<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, bool> unhideAllAssets,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(hasArchive);
        ArgumentNullException.ThrowIfNull(unhideAllAssets);

        if (editors == null)
            return false;

        bool unhid = false;
        foreach (var ae in editors)
            if (ae != null && hasArchive(ae) && (isBusyOrClosing == null || !isBusyOrClosing(ae)))
                unhid |= unhideAllAssets(ae);
        return unhid;
    }

    public static bool PlaceTemplatesAt<TEditor>(
        IEnumerable<TEditor> editors,
        AssetTemplate template,
        IReadOnlyList<Vector3> positions,
        Func<TEditor> getTargetEditor,
        Action showNoTargetWarning,
        Func<TEditor, AssetTemplate, IReadOnlyList<Vector3>, List<AssetHost>> placeTemplateHostsAt,
        Func<TEditor, bool> hasArchive,
        Action<TEditor> clearSelection,
        Func<TEditor, bool> isBusyOrClosing = null)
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

        if (isBusyOrClosing != null && isBusyOrClosing(targetEditor))
            return false;

        List<AssetHost> placed = placeTemplateHostsAt(targetEditor, template, positions);
        if (placed == null || placed.Count == 0)
            return false;

        if (editors != null)
        {
            foreach (TEditor editor in editors)
            {
                if (editor != null &&
                    !ReferenceEquals(editor, targetEditor) &&
                    hasArchive(editor) &&
                    (isBusyOrClosing == null || !isBusyOrClosing(editor)))
                {
                    clearSelection(editor);
                }
            }
        }

        return true;
    }
}
