using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow;
using IndustrialPark.Undo;

namespace IndustrialPark.ArchiveEditors;

public class ArchiveEditorManager : IAssetReferenceNotifier
{
    public readonly List<ArchiveEditor> ArchiveEditors;
    private readonly ArchiveWorkspaceVisibilityCoordinator visibilityCoordinator = new();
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
            MessageBox.Show(ModalOwnerResolver.Resolve(Program.MainForm), $"There was an error setting up the asset type icons: {ex.Message}");
        }
    }

    private static bool EditorContainsExactHost(ArchiveEditor ae, AssetHost host) =>
        ae.archive != null && ae.archive.TryGetHost(host.AssetID, out var found) && ReferenceEquals(found, host);

    public ArchiveEditor GetTargetArchiveEditor() =>
        ArchiveWorkspaceCoordinator.GetTargetArchiveEditor(
            ArchiveEditors,
            ae => ae.Targeted,
            ae => ae.HasArchive,
            ae => ae.IsBusyOrClosing);

    internal static TEditor GetTargetArchiveEditor<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> isTargeted,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class =>
        ArchiveWorkspaceCoordinator.GetTargetArchiveEditor(editors, isTargeted, hasArchive, isBusyOrClosing);

    public void ShowArchiveEditor(ArchiveEditor ae, MainForm mainForm)
    {
        if (ae.AssetListDocked)
            return;

        if (ae.WindowState == FormWindowState.Minimized)
            ae.WindowState = FormWindowState.Normal;

        if (!ae.Visible)
            ae.ShowDrawn(mainForm);
        ae.Activate();
        ae.ActiveControl = null;
    }

    public ArchiveEditor ArchiveEditorContainingAsset(Asset asset) =>
        ArchiveWorkspaceCoordinator.FindEditorContainingAsset(ArchiveEditors, ae => ae.ContainsAsset(asset));

    public ArchiveEditor ArchiveEditorContainingAsset(AssetHost host) =>
        ArchiveWorkspaceCoordinator.FindEditorContainingHost(
            ArchiveEditors,
            host,
            EditorContainsExactHost,
            (ae, assetId) => ae.ContainsAsset(assetId));

    public ArchiveEditor ArchiveEditorContainingAsset(uint asset) =>
        ArchiveWorkspaceCoordinator.FindEditorContainingAsset(ArchiveEditors, ae => ae.ContainsAsset(asset));

    public void SetSelectedAssets(List<uint> assetIDs, bool clearIfEmpty = true) =>
        ArchiveWorkspaceCoordinator.SetSelectedAssetIds(
            ArchiveEditors,
            assetIDs,
            clearIfEmpty,
            ae => ae.HasArchive,
            (ae, id) => ae.archive.TryGetHost(id, out var found) ? found : null,
            (ae, matchingHosts, clear) => ae.SetSelectedHosts(matchingHosts, clear));

    public void SetSelectedHosts(IEnumerable<AssetHost> hosts, bool clearIfEmpty = true) =>
        ArchiveWorkspaceCoordinator.SetSelectedHosts(
            ArchiveEditors,
            hosts,
            clearIfEmpty,
            ae => ae.HasArchive,
            EditorContainsExactHost,
            (ae, matchingHosts, clear) => ae.SetSelectedHosts(matchingHosts, clear));

    internal static void SetSelectedHosts<TEditor>(
        IEnumerable<TEditor> editors,
        IEnumerable<AssetHost> hosts,
        bool clearIfEmpty,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, AssetHost, bool> containsHost,
        Action<TEditor, IReadOnlyList<AssetHost>, bool> setSelectedHosts)
        where TEditor : class =>
        ArchiveWorkspaceCoordinator.SetSelectedHosts(editors, hosts, clearIfEmpty, hasArchive, containsHost, setSelectedHosts);

    public void SetSelectedAssets(List<Asset> assets, bool clearIfEmpty = true) =>
        ArchiveWorkspaceCoordinator.SetSelectedAssets(
            ArchiveEditors,
            assets,
            clearIfEmpty,
            ae => ae.HasArchive,
            (ae, asset) => ae.archive.TryGetHost(asset.assetID, out var found) && ReferenceEquals(found.LegacyAsset, asset) ? found : null,
            (ae, matchingHosts, clear) => ae.SetSelectedHosts(matchingHosts, clear));

    internal static void SetSelectedAssets<TEditor>(
        IEnumerable<TEditor> editors,
        IEnumerable<Asset> assets,
        bool clearIfEmpty,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, Asset, AssetHost> resolveOwnedHost,
        Action<TEditor, IReadOnlyList<AssetHost>, bool> setSelectedHosts)
        where TEditor : class =>
        ArchiveWorkspaceCoordinator.SetSelectedAssets(editors, assets, clearIfEmpty, hasArchive, resolveOwnedHost, setSelectedHosts);

    public int GetNumberOfSelectedAssets() =>
        ArchiveWorkspaceCoordinator.GetNumberOfSelectedAssets(ArchiveEditors, ae => ae.SelectedHosts);

    public void CopySelectedAssets(bool hierarchy)
    {
        var clipboard = ArchiveWorkspaceMutationCoordinator.BuildClipboardForSelectedEditors(
            ArchiveEditors,
            ae => ae.archive,
            ae => ae.SelectedHosts,
            archive => archive.Platform,
            archive => archive.GetSoundData,
            ae => ae.IsBusyOrClosing,
            hierarchy ? hosts => AssetService.GetAssetHostsAndHierarchy(hosts, WinFormsArchiveHost.Instance.Workspace) : null,
            hierarchy ? host => ArchiveEditorContainingAsset(host)?.archive : null);

        if (!ArchiveWorkspaceMutationCoordinator.TryWriteClipboardPayload(clipboard, out string errorMessage))
        {
            Program.Logger?.Log($"Unable to copy selected assets: {errorMessage}");
            MessageBox.Show(ModalOwnerResolver.Resolve(Program.MainForm), "Unable to copy selected assets: " + errorMessage);
        }
    }

    internal static bool TryWriteClipboardPayload(
        IReadOnlyCollection<AssetClipboard> clipboard,
        out string errorMessage,
        Action<string> clipboardSetter = null) =>
        ArchiveWorkspaceMutationCoordinator.TryWriteClipboardPayload(clipboard, out errorMessage, clipboardSetter);

    internal static List<AssetClipboard> BuildClipboardForHosts<TArchive>(
        IEnumerable<AssetHost> hosts,
        Func<AssetHost, TArchive> resolveArchive,
        Func<TArchive, Platform> getPlatform,
        Func<TArchive, Func<uint, byte[], byte[]>> getSoundDataProvider)
        where TArchive : class =>
        ArchiveWorkspaceMutationCoordinator.BuildClipboardForHosts(hosts, resolveArchive, getPlatform, getSoundDataProvider);

    internal static List<AssetClipboard> BuildClipboardForSelectedEditors<TEditor, TArchive>(
        IEnumerable<TEditor> editors,
        Func<TEditor, TArchive> getArchive,
        Func<TEditor, IEnumerable<AssetHost>> getSelectedHosts,
        Func<TArchive, Platform> getPlatform,
        Func<TArchive, Func<uint, byte[], byte[]>> getSoundDataProvider,
        Func<TEditor, bool> isBusyOrClosing = null,
        Func<IReadOnlyList<AssetHost>, IEnumerable<AssetHost>> expandHierarchy = null,
        Func<AssetHost, TArchive> resolveFallbackArchive = null)
        where TEditor : class
        where TArchive : class =>
        ArchiveWorkspaceMutationCoordinator.BuildClipboardForSelectedEditors(
            editors,
            getArchive,
            getSelectedHosts,
            getPlatform,
            getSoundDataProvider,
            isBusyOrClosing,
            expandHierarchy,
            resolveFallbackArchive);

    private bool HasBusyTargetedArchiveEditor() =>
        ArchiveEditors.Any(ae => ae.Targeted && ae.HasArchive && ae.IsBusyOrClosing);

    public void PasteAssets()
    {
        if (HasBusyTargetedArchiveEditor())
            return;

        ArchiveWorkspaceMutationCoordinator.PasteToTargetEditor(
            GetTargetArchiveEditor,
            ae => ae.PasteAssets(),
            () => MessageBox.Show(ModalOwnerResolver.Resolve(Program.MainForm), "Nothing was pasted because no Archive Editor is selected as the target.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning),
            ae => ae.IsBusyOrClosing);
    }

    public void OpenSelectedAssetArchiveEditor(MainForm mainForm)
    {
        foreach (ArchiveEditor ae in ArchiveEditors)
            if (ae.HasSelectedAssets)
                ShowArchiveEditor(ae, mainForm);
    }

    public void OpenHeaderEditor() =>
        ArchiveWorkspaceMutationCoordinator.OpenHeaderEditor(
            ArchiveEditors,
            ae => ae.HasSelectedAssets,
            ae => ae.SelectedHosts,
            (ae, host) => ae.EditHeader(host),
            ae => ae.IsBusyOrClosing);

    internal static bool OpenHeaderEditor<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> hasSelectedAssets,
        Func<TEditor, IEnumerable<AssetHost>> getSelectedHosts,
        Action<TEditor, AssetHost> editHeader,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class =>
        ArchiveWorkspaceMutationCoordinator.OpenHeaderEditor(editors, hasSelectedAssets, getSelectedHosts, editHeader, isBusyOrClosing);

    private static IDisposable BeginMultiArchiveTransactionScope(IReadOnlyList<ArchiveEditor> archives) =>
        BeginMultiArchiveTransactionScope(archives, Program.UndoBuffer);

    internal static IDisposable BeginMultiArchiveTransactionScope(
        IReadOnlyList<ArchiveEditor> archives,
        UndoBuffer undoBuffer)
    {
        if (archives == null || archives.Count == 0)
            return null;

        if (archives.Count == 1)
            return archives[0]?.BeginTransactionScope();

        return undoBuffer?.BeginTransactionScope(archives);
    }

    public void DeleteSelectedAssets() =>
        ArchiveWorkspaceMutationCoordinator.DeleteSelectedAssets(
            ArchiveEditors,
            ae => ae.HasSelectedAssets,
            ae => ae.DeleteSelectedAssets(),
            BeginMultiArchiveTransactionScope,
            ae => ae.IsBusyOrClosing);

    internal static void DeleteSelectedAssets<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> hasSelectedAssets,
        Action<TEditor> deleteSelectedAssets,
        Func<IReadOnlyList<TEditor>, IDisposable> beginTransactionScope = null,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class =>
        ArchiveWorkspaceMutationCoordinator.DeleteSelectedAssets(
            editors,
            hasSelectedAssets,
            deleteSelectedAssets,
            beginTransactionScope,
            isBusyOrClosing);

    public void DeleteHosts(IEnumerable<AssetHost> hosts) =>
        ArchiveWorkspaceMutationCoordinator.DeleteHosts(
            hosts,
            ArchiveEditorContainingAsset,
            ae => ae.BeginTransactionScope(),
            (ae, assetIDs) => ae.RemoveAssets(assetIDs),
            ae => ae.IsBusyOrClosing,
            BeginMultiArchiveTransactionScope);

    internal static void DeleteHosts<TArchive>(
        IEnumerable<AssetHost> hosts,
        Func<AssetHost, TArchive> resolveArchive,
        Func<TArchive, IDisposable> beginTransactionScope,
        Action<TArchive, IReadOnlyList<uint>> removeAssets,
        Func<TArchive, bool> isBusyOrClosing = null,
        Func<IReadOnlyList<TArchive>, IDisposable> beginMultiArchiveTransactionScope = null)
        where TArchive : class =>
        ArchiveWorkspaceMutationCoordinator.DeleteHosts(
            hosts,
            resolveArchive,
            beginTransactionScope,
            removeAssets,
            isBusyOrClosing,
            beginMultiArchiveTransactionScope);

    public void DropSelectedAssets()
    {
        try
        {
            ArchiveWorkspaceMutationCoordinator.DropSelectedAssets(
                ArchiveEditors,
                ae => ae.BeginPropertyChangeBatch(),
                ae => ae.SelectedHosts,
                hosts => AssetTransformer.DropAssets(
                    WinFormsArchiveHost.Instance.Raycast,
                    WinFormsArchiveHost.Instance.Undo,
                    hosts),
                () => Program.MainForm?.gizmoManager?.InvalidatePlacementCache(),
                ae => ae.IsBusyOrClosing);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ModalOwnerResolver.Resolve(Program.MainForm), "An error occurred while dropping the selected assets: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal static void DropSelectedAssets<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, IDisposable> beginPropertyChangeBatch,
        Func<TEditor, IEnumerable<AssetHost>> getSelectedHosts,
        Action<IEnumerable<AssetHost>> dropHosts,
        Action invalidatePlacementCache = null,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class =>
        ArchiveWorkspaceMutationCoordinator.DropSelectedAssets(editors, beginPropertyChangeBatch, getSelectedHosts, dropHosts, invalidatePlacementCache, isBusyOrClosing);

    public void HideSelectedAssets() =>
        visibilityCoordinator.ToggleHideSelectedHosts(
            ArchiveEditors,
            ae => ae.SelectedHosts,
            EditorContainsExactHost,
            (ae, hosts) => ae.HideAssets(hosts),
            (ae, hosts) => ae.Unhide(hosts),
            (ae, hosts) => ae.SetSelectedHosts(hosts, false),
            ae => ae.IsBusyOrClosing);

    public void OnArchiveEditorClosed(ArchiveEditor closedEditor) =>
        visibilityCoordinator.PruneClosedEditorHiddenHosts(
            ArchiveEditors,
            closedEditor,
            EditorContainsExactHost);

    internal static void ToggleHideSelectedHosts<TArchive>(
        IReadOnlyList<TArchive> editors,
        ref HashSet<AssetHost> latestHiddenHosts,
        Func<TArchive, IEnumerable<AssetHost>> getSelectedHosts,
        Func<TArchive, AssetHost, bool> containsHost,
        Action<TArchive, HashSet<AssetHost>> hideHosts,
        Action<TArchive, HashSet<AssetHost>> unhideHosts,
        Action<TArchive, IReadOnlyList<AssetHost>> setSelectedHosts,
        Func<TArchive, bool> isBusyOrClosing = null)
        where TArchive : class =>
        ArchiveWorkspaceVisibilityCoordinator.ToggleHideSelectedHosts(editors, ref latestHiddenHosts, getSelectedHosts, containsHost, hideHosts, unhideHosts, setSelectedHosts, isBusyOrClosing);

    internal static void PruneClosedEditorHiddenHosts<TArchive>(
        IReadOnlyList<TArchive> openEditors,
        TArchive closedEditor,
        ref HashSet<AssetHost> latestHiddenHosts,
        Func<TArchive, AssetHost, bool> containsHost)
        where TArchive : class =>
        ArchiveWorkspaceVisibilityCoordinator.PruneClosedEditorHiddenHosts(openEditors, closedEditor, ref latestHiddenHosts, containsHost);

    public bool UnhideAllAssets() =>
        ArchiveWorkspaceVisibilityCoordinator.UnhideAllAssets(
            ArchiveEditors,
            ae => ae.HasArchive,
            ae => ae.UnhideAllAssets(),
            ae => ae.IsBusyOrClosing);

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
        if (HasBusyTargetedArchiveEditor())
            return false;

        return ArchiveWorkspaceMutationCoordinator.PlaceTemplatesAt(
            ArchiveEditors,
            template,
            positions,
            GetTargetArchiveEditor,
            () => MessageBox.Show(ModalOwnerResolver.Resolve(Program.MainForm), "The template could not be placed because no Archive Editor is selected as the target.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning),
            (ae, tmpl, pos) => ae.PlaceTemplateHostsAt(tmpl, pos),
            ae => ae.HasArchive,
            ae => ae.SetSelectedHosts([], clearIfEmpty: true),
            ae => ae.IsBusyOrClosing);
    }

    internal static bool PlaceTemplatesAt<TEditor>(
        IEnumerable<TEditor> editors,
        AssetTemplate template,
        IReadOnlyList<Vector3> positions,
        Func<TEditor> getTargetEditor,
        Action showNoTargetWarning,
        Func<TEditor, AssetTemplate, IReadOnlyList<Vector3>, List<AssetHost>> placeTemplateHostsAt,
        Func<TEditor, bool> hasArchive,
        Action<TEditor> clearSelection,
        Func<TEditor, bool> isBusyOrClosing = null)
        where TEditor : class =>
        ArchiveWorkspaceMutationCoordinator.PlaceTemplatesAt(editors, template, positions, getTargetEditor, showNoTargetWarning, placeTemplateHostsAt, hasArchive, clearSelection, isBusyOrClosing);
}
