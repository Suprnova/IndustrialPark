using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public class AssetEditorManager
{
    private readonly List<InternalEditor> internalEditors;
    private readonly List<InternalMultiAssetEditor> multiInternalEditors;
    private Archive dataSwapArchive;
    private uint? dataSwapAssetID;

    private static bool IsEditorAlive(Control editor) =>
        editor != null && !editor.IsDisposed && !editor.Disposing;

    public bool AutoDockAssetEditors;
    public bool AutoDockSelectedAssetEditors;

    public AssetEditorManager()
    {
        internalEditors = new List<InternalEditor>();
        multiInternalEditors = new List<InternalMultiAssetEditor>();
    }

    public void SetAssetData(Archive archive, uint assetID, byte[] data, GameVersion game, Platform platform)
    {
        var previousArchive = dataSwapArchive;
        var previousAssetID = dataSwapAssetID;
        dataSwapArchive = archive;
        dataSwapAssetID = assetID;
        try
        {
            archive.SetAssetData(assetID, data, game, platform);
        }
        finally
        {
            dataSwapArchive = previousArchive;
            dataSwapAssetID = previousAssetID;
        }
    }

    public bool IsAssetDataSwap(Archive archive, Asset asset) =>
        asset != null && ReferenceEquals(dataSwapArchive, archive) && dataSwapAssetID == asset.assetID;

    public bool IsAssetDataSwap(Archive archive, AssetHost host) =>
        host != null && ReferenceEquals(dataSwapArchive, archive) && dataSwapAssetID == host.AssetID;

    public bool TryRebindAssetEditor(Archive archive, Asset asset)
    {
        if (asset == null)
            return false;

        if (archive != null && archive.TryGetHost(asset.assetID, out var host) && ReferenceEquals(host.LegacyAsset, asset))
            return TryRebindAssetEditor(archive, host);

        return TryRebindAssetEditor(archive, AssetHost.FromLegacy(asset, archive?.Platform ?? Platform.GameCube, asset.alignment));
    }

    public bool TryRebindAssetEditor(Archive archive, AssetHost host)
    {
        if (!IsAssetDataSwap(archive, host))
            return false;

        bool rebound = false;
        var editor = AssetEditorLifecycleHelper.FindLive(
            internalEditors,
            IsEditorAlive,
            e => e.IsForArchive(archive) && e.GetAssetID() == host.AssetID);
        if (editor != null)
        {
            editor.SetAsset(host);
            rebound = true;
        }

        foreach (var multiEditor in AssetEditorLifecycleHelper.GetLive(multiInternalEditors, IsEditorAlive))
        {
            if (multiEditor.TryRebindAsset(archive, host))
                rebound = true;
        }

        return rebound;
    }

    internal static IEnumerable<AssetHost> FindOpenableHostsByAssetId(IEnumerable<ArchiveEditor> archiveEditors, uint assetID)
    {
        if (archiveEditors == null)
            yield break;

        foreach (ArchiveEditor ae in archiveEditors)
        {
            if (ae != null && !ae.IsBusyOrClosing && ae.archive != null && ae.archive.TryGetHost(assetID, out AssetHost host))
                yield return host;
        }
    }

    public void OpenInternalEditor(uint assetID)
    {
        var archiveManager = Program.ArchiveManager;
        if (archiveManager?.ArchiveEditors == null)
            return;

        foreach (AssetHost host in FindOpenableHostsByAssetId(archiveManager.ArchiveEditors, assetID))
            OpenAssetEditor(host, Control.MousePosition);
    }

    public void OpenInternalEditors()
    {
        var archiveManager = Program.ArchiveManager;
        if (archiveManager?.ArchiveEditors == null)
            return;

        OpenAssetEditors(
            archiveManager.ArchiveEditors.Where(ae => !ae.IsBusyOrClosing).SelectMany(ae => ae.SelectedHosts),
            location: Control.MousePosition);
    }

    public void OpenAssetEditors(IEnumerable<Asset> assets, bool openAnyway = false, System.Drawing.Point? location = null, bool forceDock = false)
    {
        var assetList = assets as IList<Asset> ?? assets.ToList();
        OpenAssetEditors(assetList.Select(a => AssetEditorFactory.ResolveHostForAsset(a)), openAnyway, location, forceDock);
    }

    public void OpenAssetEditors(IEnumerable<AssetHost> hosts, bool openAnyway = false, System.Drawing.Point? location = null, bool forceDock = false)
    {
        var hostList = hosts as IList<AssetHost> ?? hosts.ToList();
        OpenAssetEditorsCore(hostList, openAnyway, location, forceDock, activateExisting: true);
    }

    private void OpenAssetEditorsCore(IList<AssetHost> hostList, bool openAnyway, System.Drawing.Point? location, bool forceDock, bool activateExisting)
    {
        bool requiresConfirmation = hostList.Count > MainForm.MaxDockedEditors && !openAnyway;
        AssetEditorLifecycleHelper.ExecuteBatchOpen(
            hostList,
            requiresConfirmation,
            confirmOpen: () => MessageBox.Show(
                ModalOwnerResolver.Resolve(),
                $"Warning: you're going to open {hostList.Count} Asset Data Editor windows. Are you sure you want to do that?",
                "Warning",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) == DialogResult.Yes,
            isMainFormLive: () => AssetEditorLifecycleHelper.IsMainFormLive(Program.MainForm),
            openHost: host => OpenAssetEditorCore(host, hostList.Count == 1 ? location : null, forceDock, activateExisting));
    }

    public void OpenAssetEditor(Asset asset, System.Drawing.Point? location = null, bool forceDock = false)
    {
        ArgumentNullException.ThrowIfNull(asset);
        OpenAssetEditor(AssetEditorFactory.ResolveHostForAsset(asset), location, forceDock);
    }

    public void OpenAssetEditor(AssetHost host, System.Drawing.Point? location = null, bool forceDock = false)
    {
        OpenAssetEditorCore(host, location, forceDock, activateExisting: true);
    }

    private void OpenAssetEditorCore(AssetHost host, System.Drawing.Point? location, bool forceDock, bool activateExisting)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (AssetEditorLifecycleHelper.FindLive(internalEditors, IsEditorAlive, e => AssetEditorFactory.MatchesHost(e, host)) is InternalEditor existing)
        {
            var existingMainForm = Program.MainForm;
            bool hasLiveMainForm = AssetEditorLifecycleHelper.IsMainFormLive(existingMainForm);
            switch (AssetEditorLifecycleHelper.EvaluateExistingEditorAction(
                existing.IsDocked,
                existing.CanBeDocked,
                forceDock,
                activateExisting,
                hasLiveMainForm))
            {
                case ExistingEditorAction.Dock:
                    existingMainForm.DockAssetEditor(existing);
                    break;
                case ExistingEditorAction.DockAndActivate:
                    existingMainForm.DockAssetEditor(existing);
                    existing.Activate();
                    break;
                case ExistingEditorAction.SelectDockedTabAndActivate:
                    existingMainForm.SelectDockedTab(existing);
                    existing.Activate();
                    break;
                case ExistingEditorAction.Activate:
                    existing.Activate();
                    break;
            }
            return;
        }

        var mainForm = Program.MainForm;
        if (mainForm != null && !AssetEditorLifecycleHelper.IsMainFormLive(mainForm))
            return;

        var archiveEditor = Program.ArchiveManager?.ArchiveEditorContainingAsset(host);
        if (!AssetEditorLifecycleHelper.CanOpenEditorForArchive(archiveEditor))
            return;

        CloseEditor(host);

        var editor = AssetEditorFactory.CreateAssetEditor(host, archiveEditor);
        editor.Text = host.AssetName;
        editor.Activated += (sender, e) => HandleEditorActivate(editor);
        editor.Deactivate += (sender, e) => HandleEditorDeactivate(editor, Program.MainForm);
        editor.KeyPreview = true;
        editor.KeyDown += (sender, e) => AssetEditorShortcutRouter.HandleEditorKeyDown(editor, e, Program.UndoBuffer);
        void UnregisterEditor()
        {
            if (mainForm != null)
                editor.FormDropped -= mainForm.editor_FormDropped;
            CloseEditor(editor);
        }
        editor.FormClosing += (sender, e) =>
        {
            if (!e.Cancel)
                UnregisterEditor();
        };
        editor.Disposed += (sender, e) => UnregisterEditor();
        if (location.HasValue)
        {
            editor.StartPosition = FormStartPosition.Manual;
            editor.Location = new System.Drawing.Point(Math.Max(0, location.Value.X - editor.Size.Width / 2), Math.Max(0, location.Value.Y - editor.Size.Height / 2));
        }
        if (AssetEditorLifecycleHelper.IsMainFormLive(mainForm))
            editor.Owner = mainForm;

        AssetEditorLifecycleHelper.OpenWithRollback(
            editor,
            dockAndShow: ed =>
            {
                if (ed.CanBeDocked && AssetEditorLifecycleHelper.IsMainFormLive(mainForm))
                {
                    ed.FormDropped += mainForm.editor_FormDropped;
                    if (forceDock || (AutoDockAssetEditors && mainForm.dockedEditorsCount < MainForm.MaxDockedEditors))
                        mainForm.DockAssetEditor(ed);
                }
                ed.Show();
            },
            register: ed => internalEditors.Add(ed),
            cleanupOnFailure: _ => UnregisterEditor(),
            isDisposed: ed => ed.IsDisposed,
            disposeEditor: ed => ed.Dispose());
    }

    internal static void HandleEditorActivate(InternalEditor editor)
    {
        if (editor == null || editor.IsDisposed || editor.Disposing)
            return;

        editor.Opacity = 1f;
        if (editor.OwnedForms is { } ownedForms)
        {
            foreach (var child in ownedForms)
            {
                if (child != null && !child.IsDisposed && !child.Disposing)
                    child.SendToBack();
            }
        }

        if (!editor.IsDisposed && !editor.Disposing)
            editor.BringToFront();
    }

    internal static void HandleEditorDeactivate(InternalEditor editor, MainForm mainForm)
    {
        if (editor == null || editor.IsDisposed || editor.Disposing)
            return;
        if (mainForm == null || mainForm.IsDisposed || mainForm.Disposing)
            return;
        if (mainForm.TranslucentWhenOutOfFocus && editor.CanFocus && !editor.OwnedForms.Any())
            editor.Opacity = 0.5f;
    }

    internal static void HandleEditorKeyDown(Control editor, KeyEventArgs e, UndoBuffer undoBuffer) =>
        AssetEditorShortcutRouter.HandleEditorKeyDown(editor, e, undoBuffer);

    internal static bool TryDispatchUndoRedoKeyDown(KeyEventArgs e, bool isTextInputFocused, UndoBuffer undoBuffer) =>
        AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(e, isTextInputFocused, undoBuffer);

    internal static InternalEditor CreateAssetEditor(AssetHost host, ArchiveEditor ae) =>
        AssetEditorFactory.CreateAssetEditor(host, ae);

    public void CloseEditor(InternalEditor editor)
    {
        if (editor == null)
            return;

        var mainForm = Program.MainForm;
        if (mainForm != null)
        {
            editor.FormDropped -= mainForm.editor_FormDropped;
            if (!mainForm.IsDisposed && !mainForm.Disposing)
                mainForm.CloseTab(editor);
        }
        internalEditors.Remove(editor);
    }

    private static void CloseInternalEditor(InternalEditor editor) =>
        AssetEditorLifecycleHelper.CloseFormProgrammatically(editor);

    public void CloseEditor(Asset asset)
    {
        if (asset == null)
            return;

        AssetEditorLifecycleHelper.CloseMatching(
            internalEditors,
            IsEditorAlive,
            e => ReferenceEquals(e.GetAsset(), asset),
            CloseInternalEditor);

        AssetEditorLifecycleHelper.CloseMatching(
            multiInternalEditors,
            IsEditorAlive,
            e => e.ContainsAsset(asset),
            multiEditor =>
            {
                multiEditor.Close();
                multiInternalEditors.Remove(multiEditor);
            });
    }

    public void CloseEditor(AssetHost host)
    {
        if (host == null)
            return;

        AssetEditorLifecycleHelper.CloseMatching(
            internalEditors,
            IsEditorAlive,
            e => AssetEditorFactory.MatchesHost(e, host),
            CloseInternalEditor);

        AssetEditorLifecycleHelper.CloseMatching(
            multiInternalEditors,
            IsEditorAlive,
            e => e.ContainsHost(host),
            multiEditor =>
            {
                multiEditor.Close();
                multiInternalEditors.Remove(multiEditor);
            });
    }

    public void OpenMultiAssetEditor(IEnumerable<Asset> list, System.Drawing.Point? location)
    {
        if (list == null)
            return;

        OpenMultiAssetEditor(list.Select(a => AssetEditorFactory.ResolveHostForAsset(a)), location, archive: null);
    }

    public void OpenMultiAssetEditor(IEnumerable<AssetHost> list, System.Drawing.Point? location)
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

    public void OpenMultiAssetEditor(IEnumerable<AssetHost> list, System.Drawing.Point? location, Archive archive)
    {
        if (list == null)
            return;

        var hosts = list as IList<AssetHost> ?? list.ToList();
        if (hosts.Count == 0)
            return;

        var mainForm = Program.MainForm;
        if (mainForm != null && !AssetEditorLifecycleHelper.IsMainFormLive(mainForm))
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

        var editor = new InternalMultiAssetEditor([.. hosts], ownerArchives);
        editor.KeyPreview = true;
        editor.KeyDown += (sender, e) => AssetEditorShortcutRouter.HandleEditorKeyDown(editor, e, Program.UndoBuffer);
        if (location.HasValue)
        {
            editor.StartPosition = FormStartPosition.Manual;
            editor.Location = new System.Drawing.Point(Math.Max(0, location.Value.X - editor.Size.Width / 2), Math.Max(0, location.Value.Y - editor.Size.Height / 2));
        }
        void UnregisterEditor()
        {
            multiInternalEditors.Remove(editor);
        }
        editor.FormClosed += (_, _) => UnregisterEditor();
        editor.Disposed += (_, _) => UnregisterEditor();

        AssetEditorLifecycleHelper.OpenWithRollback(
            editor,
            dockAndShow: ed =>
            {
                if (mainForm != null)
                    ed.Show(mainForm);
                else
                    ed.Show();
            },
            register: ed => multiInternalEditors.Add(ed),
            cleanupOnFailure: _ => UnregisterEditor(),
            isDisposed: ed => ed.IsDisposed,
            disposeEditor: ed => ed.Dispose());
    }

    public void SetAllOpacity(bool translucentEnabled)
    {
        foreach (var ie in AssetEditorLifecycleHelper.GetLive(internalEditors, IsEditorAlive))
            ie.Opacity = (translucentEnabled && !ie.OwnedForms.Any() && !ie.Focused) ? 0.5f : 1.0f;
    }

    public static IReadOnlyList<AssetHost> PlanAutoDockedHosts(
        IEnumerable<AssetHost> hosts,
        int maxDockedEditors = MainForm.MaxDockedEditors) =>
        AutoDockPlanner.PlanAutoDockedHosts(hosts, maxDockedEditors);

    public void OpenAutoDockedEditors(IEnumerable<Asset> assets, ArchiveEditor archive)
    {
        if (assets == null)
            return;
        OpenAutoDockedEditors(assets.Select(a => AssetEditorFactory.ResolveHostForAsset(a)), archive);
    }

    public void OpenAutoDockedEditors(IEnumerable<AssetHost> hosts, ArchiveEditor archive)
    {
        var mainForm = Program.MainForm;
        if (!AutoDockSelectedAssetEditors || hosts == null || !AssetEditorLifecycleHelper.IsMainFormLive(mainForm))
            return;

        var plannedHosts = AutoDockPlanner.PlanAutoDockedHosts(hosts, MainForm.MaxDockedEditors);
        if (plannedHosts.Count == 0)
            return;

        InternalEditor finalEditor = null;
        mainForm.RunDockedBatchUpdate(() =>
        {
            mainForm.ClearDockedAssetEditors(except: plannedHosts);
            OpenAssetEditorsCore((IList<AssetHost>)plannedHosts, openAnyway: true, location: null, forceDock: true, activateExisting: false);

            var finalHost = plannedHosts[^1];
            finalEditor = internalEditors.LastOrDefault(ie => !ie.IsDisposed && !ie.Disposing && AssetEditorFactory.MatchesHost(ie, finalHost))
                ?? internalEditors.LastOrDefault(ie => !ie.IsDisposed && !ie.Disposing && plannedHosts.Any(h => AssetEditorFactory.MatchesHost(ie, h)));

            if (finalEditor != null)
                mainForm.SelectDockedTab(finalEditor);

            mainForm.CloseDockPanelIfEmpty();
        });

        if (finalEditor != null && !finalEditor.IsDisposed && !finalEditor.Disposing)
            finalEditor.Activate();
    }

    public void ClearModelTemplateFocus(InternalModelEditor except)
    {
        foreach (var ime in AssetEditorLifecycleHelper.GetLive(internalEditors, IsEditorAlive).OfType<InternalModelEditor>().Where(ime => ime != except))
            ime.ClearModelTemplateFocus();
    }

    public void OpenWhoTargetsAssetEditors(uint assetID)
    {
        OpenAssetEditors(AssetService.FindWhoTargetsHosts(assetID));
    }
}
