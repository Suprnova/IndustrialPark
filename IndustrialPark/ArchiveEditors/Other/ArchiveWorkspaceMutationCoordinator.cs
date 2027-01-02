using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;

namespace IndustrialPark.ArchiveEditors.Other;

public static class ArchiveWorkspaceMutationCoordinator
{
    public static bool TryWriteClipboardPayload(
        IReadOnlyCollection<AssetClipboard> clipboard,
        out string errorMessage,
        Action<string> clipboardSetter = null)
    {
        errorMessage = null;
        if (clipboard == null || clipboard.Count == 0)
            return true;

        string serialized = JsonConvert.SerializeObject(clipboard, Formatting.None);
        return ShellAndClipboardHelper.TrySetClipboardText(serialized, out errorMessage, clipboardSetter);
    }

    private sealed class ClipboardArchiveBatch<TArchive>(TArchive archive, int initialCapacity = 0)
        where TArchive : class
    {
        public TArchive Archive { get; } = archive;
        public List<AssetHost> Hosts { get; } = initialCapacity > 0 ? new List<AssetHost>(initialCapacity) : [];
        public List<int> Indices { get; set; }
    }

    private static ClipboardArchiveBatch<TArchive> GetOrAddBatchForArchive<TArchive>(
        Dictionary<TArchive, ClipboardArchiveBatch<TArchive>> batches,
        List<ClipboardArchiveBatch<TArchive>> archiveOrder,
        ref TArchive previousArchive,
        ref bool isContiguous,
        TArchive archive,
        int initialCapacity = 0)
        where TArchive : class
    {
        if (!batches.TryGetValue(archive, out var batch))
        {
            batch = new ClipboardArchiveBatch<TArchive>(archive, initialCapacity);
            if (!isContiguous)
                batch.Indices = new List<int>(initialCapacity > 0 ? initialCapacity : 4);
            batches[archive] = batch;
            archiveOrder.Add(batch);
        }
        else if (isContiguous && !EqualityComparer<TArchive>.Default.Equals(archive, previousArchive))
        {
            isContiguous = false;
            int offset = 0;
            foreach (var existing in archiveOrder)
            {
                existing.Indices = new List<int>(existing.Hosts.Count);
                for (int i = 0; i < existing.Hosts.Count; i++)
                    existing.Indices.Add(offset++);
            }
        }

        previousArchive = archive;
        return batch;
    }

    private static List<AssetClipboard> BuildClipboardFromBatches<TArchive>(
        List<ClipboardArchiveBatch<TArchive>> archiveOrder,
        int totalResolved,
        bool isContiguous,
        Func<TArchive, Platform> getPlatform,
        Func<TArchive, Func<uint, byte[], byte[]>> getSoundDataProvider)
        where TArchive : class
    {
        if (totalResolved == 0)
            return [];

        if (isContiguous)
        {
            if (archiveOrder.Count == 1)
            {
                var onlyBatch = archiveOrder[0];
                return AssetService.AssetHostsToClipboard(
                    onlyBatch.Hosts,
                    getPlatform(onlyBatch.Archive),
                    getSoundDataProvider(onlyBatch.Archive));
            }

            var clipboard = new List<AssetClipboard>(totalResolved);
            foreach (var batch in archiveOrder)
            {
                clipboard.AddRange(AssetService.AssetHostsToClipboard(
                    batch.Hosts,
                    getPlatform(batch.Archive),
                    getSoundDataProvider(batch.Archive)));
            }

            return clipboard;
        }

        var ordered = new AssetClipboard[totalResolved];
        foreach (var batch in archiveOrder)
        {
            var batchClipboard = AssetService.AssetHostsToClipboard(
                batch.Hosts,
                getPlatform(batch.Archive),
                getSoundDataProvider(batch.Archive));

            int count = Math.Min(batchClipboard.Count, batch.Indices.Count);
            for (int i = 0; i < count; i++)
                ordered[batch.Indices[i]] = batchClipboard[i];
        }

        return [.. ordered];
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

        if (hosts == null)
            return [];

        var archiveOrder = new List<ClipboardArchiveBatch<TArchive>>();
        var batches = new Dictionary<TArchive, ClipboardArchiveBatch<TArchive>>();
        TArchive previousArchive = null;
        bool isContiguous = true;
        int totalResolved = 0;

        foreach (var host in hosts)
        {
            if (host == null)
                continue;

            var archive = resolveArchive(host);
            if (archive == null)
                continue;

            var batch = GetOrAddBatchForArchive(
                batches,
                archiveOrder,
                ref previousArchive,
                ref isContiguous,
                archive);

            batch.Hosts.Add(host);
            if (!isContiguous)
                batch.Indices.Add(totalResolved);
            totalResolved++;
        }

        return BuildClipboardFromBatches(archiveOrder, totalResolved, isContiguous, getPlatform, getSoundDataProvider);
    }

    public static List<AssetClipboard> BuildClipboardForSelectedEditors<TEditor, TArchive>(
        IEnumerable<TEditor> editors,
        Func<TEditor, TArchive> getArchive,
        Func<TEditor, IEnumerable<AssetHost>> getSelectedHosts,
        Func<TArchive, Platform> getPlatform,
        Func<TArchive, Func<uint, byte[], byte[]>> getSoundDataProvider,
        Func<TEditor, bool> isBusyOrClosing = null,
        Func<IReadOnlyList<AssetHost>, IEnumerable<AssetHost>> expandHierarchy = null,
        Func<AssetHost, TArchive> resolveFallbackArchive = null)
        where TEditor : class
        where TArchive : class
    {
        ArgumentNullException.ThrowIfNull(getArchive);
        ArgumentNullException.ThrowIfNull(getSelectedHosts);
        ArgumentNullException.ThrowIfNull(getPlatform);
        ArgumentNullException.ThrowIfNull(getSoundDataProvider);

        if (editors == null)
            return [];

        if (expandHierarchy != null)
        {
            var selectedHosts = new List<AssetHost>();
            var hostOwners = new Dictionary<AssetHost, TArchive>(ReferenceEqualityComparer.Instance);

            foreach (var editor in editors)
            {
                if (editor == null || (isBusyOrClosing != null && isBusyOrClosing(editor)))
                    continue;

                var archive = getArchive(editor);
                if (archive == null)
                    continue;

                var selected = getSelectedHosts(editor);
                if (selected == null)
                    continue;

                foreach (var host in selected)
                {
                    if (host == null)
                        continue;

                    selectedHosts.Add(host);
                    hostOwners.TryAdd(host, archive);
                }
            }

            if (selectedHosts.Count == 0)
                return [];

            var expandedHosts = expandHierarchy(selectedHosts);
            return BuildClipboardForHosts(
                expandedHosts,
                host => hostOwners.TryGetValue(host, out var owner) ? owner : resolveFallbackArchive?.Invoke(host),
                getPlatform,
                getSoundDataProvider);
        }

        var archiveOrder = new List<ClipboardArchiveBatch<TArchive>>();
        var batches = new Dictionary<TArchive, ClipboardArchiveBatch<TArchive>>();
        TArchive previousArchive = null;
        bool isContiguous = true;
        int totalResolved = 0;

        foreach (var editor in editors)
        {
            if (editor == null || (isBusyOrClosing != null && isBusyOrClosing(editor)))
                continue;

            var archive = getArchive(editor);
            if (archive == null)
                continue;

            var selected = getSelectedHosts(editor);
            if (selected == null)
                continue;

            int initialCapacity = selected is ICollection<AssetHost> col ? col.Count
                : selected is IReadOnlyCollection<AssetHost> readOnlyCol ? readOnlyCol.Count
                : 0;

            ClipboardArchiveBatch<TArchive> batch = null;
            foreach (var host in selected)
            {
                if (host == null)
                    continue;

                batch ??= GetOrAddBatchForArchive(
                    batches,
                    archiveOrder,
                    ref previousArchive,
                    ref isContiguous,
                    archive,
                    initialCapacity);

                batch.Hosts.Add(host);
                if (!isContiguous)
                    batch.Indices.Add(totalResolved);
                totalResolved++;
            }
        }

        return BuildClipboardFromBatches(archiveOrder, totalResolved, isContiguous, getPlatform, getSoundDataProvider);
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

    public static void DeleteSelectedAssets<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> hasSelectedAssets,
        Action<TEditor> deleteSelectedAssets,
        Func<IReadOnlyList<TEditor>, IDisposable> beginTransactionScope = null,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(hasSelectedAssets);
        ArgumentNullException.ThrowIfNull(deleteSelectedAssets);

        if (editors == null)
            return;

        var participatingEditors = new List<TEditor>();
        foreach (var editor in editors)
        {
            if (editor == null || (isBusyOrClosing != null && isBusyOrClosing(editor)))
                continue;

            if (hasSelectedAssets(editor) && !participatingEditors.Contains(editor))
                participatingEditors.Add(editor);
        }

        if (participatingEditors.Count == 0)
            return;

        using (beginTransactionScope?.Invoke(participatingEditors))
        {
            foreach (var editor in participatingEditors)
                deleteSelectedAssets(editor);
        }
    }

    public static void DeleteHosts<TArchive>(
        IEnumerable<AssetHost> hosts,
        Func<AssetHost, TArchive> resolveArchive,
        Func<TArchive, IDisposable> beginTransactionScope,
        Action<TArchive, IReadOnlyList<uint>> removeAssets,
        Func<TArchive, bool> isBusyOrClosing = null,
        Func<IReadOnlyList<TArchive>, IDisposable> beginMultiArchiveTransactionScope = null)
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

        if (archiveOrder.Count == 0)
            return;

        using var outerTransactionScope = archiveOrder.Count > 1
            ? beginMultiArchiveTransactionScope?.Invoke(archiveOrder)
            : null;

        foreach (var archive in archiveOrder)
        {
            using (outerTransactionScope == null ? beginTransactionScope(archive) : null)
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
