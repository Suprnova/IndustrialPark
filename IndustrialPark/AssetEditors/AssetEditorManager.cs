using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public enum ExistingEditorAction
{
    None,
    Activate,
    SelectDockedTabAndActivate,
    Dock,
    DockAndActivate,
}

public enum EditorCloseMode
{
    None,
    Close,
    ForceClose,
}

public enum DockedEvictionStepAction
{
    Stop,
    EvictOldest,
}

internal static class AssetEditorLifecycleHelper
{
    public static ExistingEditorAction EvaluateExistingEditorAction(
        bool isDocked,
        bool canBeDocked,
        bool forceDock,
        bool activateExisting,
        bool hasLiveMainForm)
    {
        if (!isDocked && canBeDocked && forceDock && hasLiveMainForm)
            return activateExisting
                ? ExistingEditorAction.DockAndActivate
                : ExistingEditorAction.Dock;

        if (!activateExisting)
            return ExistingEditorAction.None;

        if (isDocked && hasLiveMainForm)
            return ExistingEditorAction.SelectDockedTabAndActivate;

        return ExistingEditorAction.Activate;
    }

    public static EditorCloseMode EvaluateCloseMode(bool isAlive, bool isInternalEditor, bool isProgrammaticClose)
    {
        if (!isAlive)
            return EditorCloseMode.None;

        return isProgrammaticClose && isInternalEditor
            ? EditorCloseMode.ForceClose
            : EditorCloseMode.Close;
    }

    public static void CloseFormProgrammatically(Form form)
    {
        bool isAlive = form != null && !form.IsDisposed && !form.Disposing;
        switch (EvaluateCloseMode(isAlive, form is InternalEditor, isProgrammaticClose: true))
        {
            case EditorCloseMode.ForceClose:
                ((InternalEditor)form).ForceClose();
                break;
            case EditorCloseMode.Close:
                form.Close();
                break;
        }
    }

    public static DockedEvictionStepAction EvaluateEvictionStep(
        int currentCount,
        int maxDockedEditors,
        bool oldestTabHasClosableForm)
    {
        if (maxDockedEditors < 0 || currentCount <= maxDockedEditors || !oldestTabHasClosableForm)
            return DockedEvictionStepAction.Stop;

        return DockedEvictionStepAction.EvictOldest;
    }

    public static bool ShouldStopEvictionAfterClose(int countBefore, int countAfter, int maxDockedEditors) =>
        maxDockedEditors < 0 || countAfter <= maxDockedEditors || countAfter >= countBefore;

    public static int PruneDead<TEditor>(List<TEditor> editors, Func<TEditor, bool> isAlive)
    {
        ArgumentNullException.ThrowIfNull(editors);
        ArgumentNullException.ThrowIfNull(isAlive);

        int removed = 0;
        for (int i = editors.Count - 1; i >= 0; i--)
        {
            if (!isAlive(editors[i]))
            {
                editors.RemoveAt(i);
                removed++;
            }
        }
        return removed;
    }

    public static TEditor FindLive<TEditor>(
        List<TEditor> editors,
        Func<TEditor, bool> isAlive,
        Func<TEditor, bool> predicate)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(predicate);
        PruneDead(editors, isAlive);

        for (int i = 0; i < editors.Count; i++)
        {
            var editor = editors[i];
            if (isAlive(editor) && predicate(editor))
                return editor;
        }
        return null;
    }

    public static List<TEditor> GetLive<TEditor>(List<TEditor> editors, Func<TEditor, bool> isAlive)
    {
        PruneDead(editors, isAlive);

        var live = new List<TEditor>(editors.Count);
        for (int i = 0; i < editors.Count; i++)
        {
            var editor = editors[i];
            if (isAlive(editor))
                live.Add(editor);
        }
        return live;
    }

    public static int CloseMatching<TEditor>(
        List<TEditor> editors,
        Func<TEditor, bool> isAlive,
        Func<TEditor, bool> predicate,
        Action<TEditor> closeEditor)
    {
        ArgumentNullException.ThrowIfNull(editors);
        ArgumentNullException.ThrowIfNull(isAlive);
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(closeEditor);

        PruneDead(editors, isAlive);

        List<TEditor> snapshot = null;
        for (int i = editors.Count - 1; i >= 0; i--)
        {
            var editor = editors[i];
            if (isAlive(editor) && predicate(editor))
            {
                snapshot ??= new List<TEditor>();
                snapshot.Add(editor);
            }
        }

        if (snapshot == null)
            return 0;

        int closed = 0;
        for (int i = 0; i < snapshot.Count; i++)
        {
            var editor = snapshot[i];
            if (isAlive(editor))
            {
                closeEditor(editor);
                closed++;
            }
        }

        return closed;
    }

    public static void OpenWithRollback<TEditor>(
        TEditor editor,
        Action<TEditor> dockAndShow,
        Action<TEditor> register,
        Action<TEditor> cleanupOnFailure,
        Func<TEditor, bool> isDisposed,
        Action<TEditor> disposeEditor)
    {
        ArgumentNullException.ThrowIfNull(dockAndShow);
        ArgumentNullException.ThrowIfNull(register);
        ArgumentNullException.ThrowIfNull(isDisposed);
        ArgumentNullException.ThrowIfNull(disposeEditor);

        bool opened = false;
        try
        {
            dockAndShow(editor);
            register(editor);
            opened = true;
        }
        finally
        {
            if (!opened)
            {
                cleanupOnFailure?.Invoke(editor);
                if (!isDisposed(editor))
                    disposeEditor(editor);
            }
        }
    }
}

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

    public void OpenInternalEditor(uint assetID)
    {
        var archiveManager = Program.ArchiveManager;
        if (archiveManager?.ArchiveEditors == null)
            return;

        foreach (ArchiveEditor ae in archiveManager.ArchiveEditors)
            if (ae.archive != null && ae.archive.TryGetHost(assetID, out AssetHost host))
                OpenAssetEditor(host, Control.MousePosition);
    }

    public void OpenInternalEditors()
    {
        var archiveManager = Program.ArchiveManager;
        if (archiveManager?.ArchiveEditors == null)
            return;

        OpenAssetEditors(archiveManager.ArchiveEditors.SelectMany(ae => ae.SelectedHosts), location: Control.MousePosition);
    }

    public void OpenAssetEditors(IEnumerable<Asset> assets, bool openAnyway = false, System.Drawing.Point? location = null, bool forceDock = false)
    {
        var assetList = assets as IList<Asset> ?? assets.ToList();
        OpenAssetEditors(assetList.Select(ResolveHostForAsset), openAnyway, location, forceDock);
    }

    public void OpenAssetEditors(IEnumerable<AssetHost> hosts, bool openAnyway = false, System.Drawing.Point? location = null, bool forceDock = false)
    {
        var hostList = hosts as IList<AssetHost> ?? hosts.ToList();
        OpenAssetEditorsCore(hostList, openAnyway, location, forceDock, activateExisting: true);
    }

    private void OpenAssetEditorsCore(IList<AssetHost> hostList, bool openAnyway, System.Drawing.Point? location, bool forceDock, bool activateExisting)
    {
        bool willOpen = true;
        if (hostList.Count > MainForm.MaxDockedEditors && !openAnyway)
            willOpen = MessageBox.Show($"Warning: you're going to open {hostList.Count} Asset Data Editor windows. Are you sure you want to do that?", "Warning", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;

        if (willOpen)
            foreach (var host in hostList)
                OpenAssetEditorCore(host, hostList.Count == 1 ? location : null, forceDock, activateExisting);
    }

    public void OpenAssetEditor(Asset asset, System.Drawing.Point? location = null, bool forceDock = false)
    {
        ArgumentNullException.ThrowIfNull(asset);
        OpenAssetEditor(ResolveHostForAsset(asset), location, forceDock);
    }

    public void OpenAssetEditor(AssetHost host, System.Drawing.Point? location = null, bool forceDock = false)
    {
        OpenAssetEditorCore(host, location, forceDock, activateExisting: true);
    }

    private void OpenAssetEditorCore(AssetHost host, System.Drawing.Point? location, bool forceDock, bool activateExisting)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (AssetEditorLifecycleHelper.FindLive(internalEditors, IsEditorAlive, e => MatchesHost(e, host)) is InternalEditor existing)
        {
            var existingMainForm = Program.MainForm;
            bool hasLiveMainForm = existingMainForm != null && !existingMainForm.IsDisposed && !existingMainForm.Disposing;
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

        CloseEditor(host);

        var archiveEditor = Program.ArchiveManager?.ArchiveEditorContainingAsset(host);
        var editor = CreateAssetEditor(host, archiveEditor);
        var mainForm = Program.MainForm;
        editor.Text = host.AssetName;
        editor.Activated += (sender, e) => HandleEditorActivate(editor);
        editor.Deactivate += (sender, e) => HandleEditorDeactivate(editor, Program.MainForm);
        editor.KeyPreview = true;
        editor.KeyDown += (sender, e) => HandleEditorKeyDown(editor, e, Program.UndoBuffer);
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
        if (mainForm != null && !mainForm.IsDisposed && !mainForm.Disposing)
            editor.Owner = mainForm;

        AssetEditorLifecycleHelper.OpenWithRollback(
            editor,
            dockAndShow: ed =>
            {
                if (ed.CanBeDocked && mainForm != null && !mainForm.IsDisposed && !mainForm.Disposing)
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
        TryDispatchUndoRedoKeyDown(e, IsTextInputFocused(editor), undoBuffer);

    internal static bool TryDispatchUndoRedoKeyDown(KeyEventArgs e, bool isTextInputFocused, UndoBuffer undoBuffer)
    {
        if (e == null || e.Handled || undoBuffer == null || isTextInputFocused)
            return false;

        if ((e.KeyCode == Keys.Y && e.Modifiers == Keys.Control) ||
            (e.KeyCode == Keys.Z && e.Modifiers == (Keys.Control | Keys.Shift)))
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            undoBuffer.Redo();
            return true;
        }
        else if (e.KeyCode == Keys.Z && e.Modifiers == Keys.Control)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            undoBuffer.Undo();
            return true;
        }

        return false;
    }

    private static bool IsTextInputFocused(Control editor)
    {
        Control current = editor;
        while (current != null)
        {
            if (current is TextBoxBase ||
                current is UpDownBase ||
                (current is ComboBox comboBox && comboBox.DropDownStyle != ComboBoxStyle.DropDownList))
            {
                return true;
            }

            if (current is not IContainerControl container)
                break;

            Control next = container.ActiveControl;
            if (next == null || ReferenceEquals(next, current))
                break;

            current = next;
        }

        return false;
    }

    internal static InternalEditor CreateAssetEditor(AssetHost host, ArchiveEditor ae)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (host.LegacyAsset != null)
        {
            return host.LegacyAsset switch
            {
                AssetRenderWareModel model when model.IsCollisionModel => new InternalCollModelEditor(model, ae),
                AssetRenderWareModel model => new InternalModelEditor(model, ae),
                AssetFLY => new InternalFlyEditor(host, ae),
                AssetRWTX rwtx => new InternalTextureEditor(rwtx, ae),
                AssetSound sound => new InternalSoundEditor(sound, ae),
                AssetTEXT => new InternalTextEditor(host, ae),
                _ => new InternalAssetEditor(host, ae),
            };
        }

        if (host.EvilHopAsset != null)
        {
            return host.EvilHopAsset switch
            {
                EvilHop.Assets.TextAsset => new InternalTextEditor(host, ae),
                EvilHop.Assets.FlyAsset => new InternalFlyEditor(host, ae),
                _ => new InternalAssetEditor(host, ae),
            };
        }

        return new InternalAssetEditor(host, ae);
    }

    private static AssetHost ResolveHostForAsset(Asset asset)
    {
        var ae = Program.ArchiveManager?.ArchiveEditorContainingAsset(asset);
        if (ae?.archive != null && ae.archive.TryGetHost(asset.assetID, out var existingHost) && ReferenceEquals(existingHost.LegacyAsset, asset))
            return existingHost;

        return AssetHost.FromLegacy(asset, ae?.archive?.Platform ?? Platform.GameCube, asset.alignment);
    }

    private static bool MatchesHost(InternalEditor editor, AssetHost host)
    {
        var editorHost = editor.GetAssetHost();
        if (ReferenceEquals(editorHost, host))
            return true;
        if (host.LegacyAsset != null && ReferenceEquals(editor.GetAsset(), host.LegacyAsset))
            return true;
        if (host.EvilHopAsset != null && ReferenceEquals(editorHost?.EvilHopAsset, host.EvilHopAsset))
            return true;
        return false;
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
            e => MatchesHost(e, host),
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
        OpenMultiAssetEditor(list.Select(ResolveHostForAsset), location, archive: null);
    }

    public void OpenMultiAssetEditor(IEnumerable<AssetHost> list, System.Drawing.Point? location)
    {
        OpenMultiAssetEditor(list, location, archive: null);
    }

    public void OpenMultiAssetEditor(IEnumerable<AssetHost> list, System.Drawing.Point? location, Archive archive)
    {
        var hosts = list as IList<AssetHost> ?? list.ToList();
        var ownerArchives = MultiAssetEditorSession.ResolveOwnerArchives(
            hosts as IReadOnlyList<AssetHost> ?? hosts.ToArray(),
            archive,
            host => Program.ArchiveManager?.ArchiveEditorContainingAsset(host)?.archive);

        foreach (var host in hosts)
            CloseEditor(host);

        var editor = new InternalMultiAssetEditor([.. hosts], ownerArchives);
        var mainForm = Program.MainForm;
        editor.KeyPreview = true;
        editor.KeyDown += (sender, e) => HandleEditorKeyDown(editor, e, Program.UndoBuffer);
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
                if (mainForm != null && !mainForm.IsDisposed && !mainForm.Disposing)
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
        int maxDockedEditors = MainForm.MaxDockedEditors)
    {
        if (hosts == null || maxDockedEditors <= 0)
            return Array.Empty<AssetHost>();

        var hostList = hosts as IReadOnlyList<AssetHost> ?? hosts.ToList();
        if (hostList.Count == 0)
            return Array.Empty<AssetHost>();

        var selected = new List<AssetHost>(Math.Min(hostList.Count, maxDockedEditors));
        var seenHosts = new HashSet<AssetHost>(ReferenceEqualityComparer.Instance);
        HashSet<Asset> seenLegacy = null;
        HashSet<EvilHop.Assets.Asset> seenEvilHop = null;

        for (int i = hostList.Count - 1; i >= 0 && selected.Count < maxDockedEditors; i--)
        {
            var host = hostList[i];
            if (!InternalEditor.CanDockAssetEditor(host))
                continue;

            if (!seenHosts.Add(host))
                continue;

            if (host.LegacyAsset != null)
            {
                seenLegacy ??= new HashSet<Asset>(ReferenceEqualityComparer.Instance);
                if (!seenLegacy.Add(host.LegacyAsset))
                    continue;
            }

            if (host.EvilHopAsset != null)
            {
                seenEvilHop ??= new HashSet<EvilHop.Assets.Asset>(ReferenceEqualityComparer.Instance);
                if (!seenEvilHop.Add(host.EvilHopAsset))
                    continue;
            }

            selected.Add(host);
        }

        selected.Reverse();
        return selected;
    }

    public void OpenAutoDockedEditors(IEnumerable<Asset> assets, ArchiveEditor archive)
    {
        if (assets == null)
            return;
        OpenAutoDockedEditors(assets.Select(ResolveHostForAsset), archive);
    }

    public void OpenAutoDockedEditors(IEnumerable<AssetHost> hosts, ArchiveEditor archive)
    {
        var mainForm = Program.MainForm;
        if (!AutoDockSelectedAssetEditors || hosts == null || mainForm == null || mainForm.IsDisposed || mainForm.Disposing)
            return;

        var plannedHosts = PlanAutoDockedHosts(hosts, MainForm.MaxDockedEditors);
        if (plannedHosts.Count == 0)
            return;

        InternalEditor finalEditor = null;
        mainForm.RunDockedBatchUpdate(() =>
        {
            mainForm.ClearDockedAssetEditors(except: plannedHosts);
            OpenAssetEditorsCore((IList<AssetHost>)plannedHosts, openAnyway: true, location: null, forceDock: true, activateExisting: false);

            var finalHost = plannedHosts[^1];
            finalEditor = internalEditors.LastOrDefault(ie => !ie.IsDisposed && !ie.Disposing && MatchesHost(ie, finalHost))
                ?? internalEditors.LastOrDefault(ie => !ie.IsDisposed && !ie.Disposing && plannedHosts.Any(h => MatchesHost(ie, h)));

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
