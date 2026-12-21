using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;

namespace IndustrialPark.ArchiveEditors;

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
