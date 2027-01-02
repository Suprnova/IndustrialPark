using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using IndustrialPark.ArchiveEditors;

namespace IndustrialPark.AssetEditors;

public partial class AssetEditorManager
{
    public void OpenMultiAssetEditor(IEnumerable<Asset> list, Point? location)
    {
        if (list == null)
            return;

        OpenMultiAssetEditor(list.Select(a => AssetEditorFactory.ResolveHostForAsset(a)), location, archive: null);
    }

    public void OpenMultiAssetEditor(IEnumerable<AssetHost> list, Point? location)
    {
        OpenMultiAssetEditor(list, location, archive: null);
    }

    internal static bool CanOpenMultiAssetEditorForArchives(
        IReadOnlyList<AssetHost> hosts,
        Archive explicitArchive,
        ArchiveEditorManager archiveManager)
    {
        if (archiveManager == null)
            return true;

        if (explicitArchive != null && archiveManager.ArchiveEditors != null)
        {
            foreach (var ae in archiveManager.ArchiveEditors)
            {
                if (ae != null && ae.IsSameArchive(explicitArchive) && !AssetEditorLifecycleHelper.CanOpenEditorForArchive(ae))
                    return false;
            }
        }

        if (hosts == null)
            return true;

        for (int i = 0; i < hosts.Count; i++)
        {
            var host = hosts[i];
            if (host == null)
                continue;

            var archiveEditor = archiveManager.ArchiveEditorContainingAsset(host);
            if (archiveEditor != null && !AssetEditorLifecycleHelper.CanOpenEditorForArchive(archiveEditor))
                return false;
        }

        return true;
    }

    public void OpenMultiAssetEditor(IEnumerable<AssetHost> list, Point? location, Archive archive)
    {
        if (list == null)
            return;

        var hosts = list as IList<AssetHost> ?? list.ToList();
        if (hosts.Count == 0)
            return;

        var mainForm = Program.MainForm;
        if (AssetEditorWindowHelper.EvaluateMultiEditorShowAction(mainForm) == MultiEditorShowAction.Abort)
            return;

        var hostList = hosts as IReadOnlyList<AssetHost> ?? hosts.ToArray();
        var archiveManager = Program.ArchiveManager;
        if (!CanOpenMultiAssetEditorForArchives(hostList, archive, archiveManager))
            return;

        var ownerArchives = MultiAssetEditorSession.ResolveOwnerArchives(
            hostList,
            archive,
            host => archiveManager?.ArchiveEditorContainingAsset(host)?.archive);

        foreach (var host in hosts)
            CloseEditor(host);

        if (AssetEditorWindowHelper.EvaluateMultiEditorShowAction(mainForm) == MultiEditorShowAction.Abort)
            return;

        var editor = new InternalMultiAssetEditor([.. hosts], ownerArchives);
        AssetEditorWindowHelper.ConfigureEditorWindow(editor, location);

        void UnregisterEditor()
        {
            multiInternalEditors.Remove(editor);
        }
        editor.FormClosed += (_, _) => UnregisterEditor();
        editor.Disposed += (_, _) => UnregisterEditor();

        var showAction = AssetEditorWindowHelper.EvaluateMultiEditorShowAction(mainForm);
        if (showAction == MultiEditorShowAction.Abort)
        {
            UnregisterEditor();
            if (!editor.IsDisposed)
                editor.Dispose();
            return;
        }

        AssetEditorLifecycleHelper.OpenWithRollback(
            editor,
            dockAndShow: ed =>
            {
                if (showAction == MultiEditorShowAction.ShowOwned)
                    ed.Show(mainForm);
                else
                    ed.Show();
            },
            register: ed => multiInternalEditors.Add(ed),
            cleanupOnFailure: _ => UnregisterEditor(),
            isDisposed: ed => ed.IsDisposed,
            disposeEditor: ed => ed.Dispose());
    }

    private void CloseMatchingMultiEditors(Func<InternalMultiAssetEditor, bool> predicate) =>
        AssetEditorWindowHelper.CloseAndRemoveMatching(
            multiInternalEditors,
            IsEditorAlive,
            predicate,
            static multiEditor => multiEditor.Close());
}
