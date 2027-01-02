using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.MainWindow;

namespace IndustrialPark.AssetEditors;

public partial class AssetEditorManager
{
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

    public void OpenAssetEditors(IEnumerable<Asset> assets, bool openAnyway = false, Point? location = null, bool forceDock = false)
    {
        var assetList = assets as IList<Asset> ?? assets.ToList();
        OpenAssetEditors(assetList.Select(a => AssetEditorFactory.ResolveHostForAsset(a)), openAnyway, location, forceDock);
    }

    public void OpenAssetEditors(IEnumerable<AssetHost> hosts, bool openAnyway = false, Point? location = null, bool forceDock = false)
    {
        var hostList = hosts as IList<AssetHost> ?? hosts.ToList();
        OpenAssetEditorsCore(hostList, openAnyway, location, forceDock, activateExisting: true);
    }

    private void OpenAssetEditorsCore(IList<AssetHost> hostList, bool openAnyway, Point? location, bool forceDock, bool activateExisting)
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

    public void OpenAssetEditor(Asset asset, Point? location = null, bool forceDock = false)
    {
        ArgumentNullException.ThrowIfNull(asset);
        OpenAssetEditor(AssetEditorFactory.ResolveHostForAsset(asset), location, forceDock);
    }

    public void OpenAssetEditor(AssetHost host, Point? location = null, bool forceDock = false)
    {
        OpenAssetEditorCore(host, location, forceDock, activateExisting: true);
    }

    private void OpenAssetEditorCore(AssetHost host, Point? location, bool forceDock, bool activateExisting)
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
        editor.Activated += (_, _) => HandleEditorActivate(editor);
        editor.Deactivate += (_, _) => HandleEditorDeactivate(editor, Program.MainForm);
        AssetEditorWindowHelper.ConfigureEditorWindow(editor, location);

        void UnregisterEditor()
        {
            if (mainForm != null)
                editor.FormDropped -= mainForm.editor_FormDropped;
            CloseEditor(editor);
        }
        editor.FormClosing += (_, e) =>
        {
            if (!e.Cancel)
                UnregisterEditor();
        };
        editor.Disposed += (_, _) => UnregisterEditor();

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

        CloseMatchingMultiEditors(e => e.ContainsAsset(asset));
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

        CloseMatchingMultiEditors(e => e.ContainsHost(host));
    }
}
