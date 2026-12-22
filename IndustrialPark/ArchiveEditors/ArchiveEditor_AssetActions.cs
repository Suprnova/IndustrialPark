using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    private int currentView = -1;

    internal static AssetRecord ResolveAssetHeaderWithArchiveGuard(
        Func<bool> canContinue,
        Func<AssetRecord> showInitialHeaderDialog,
        Func<AssetRecord, bool> requiresOverwriteConfirmation,
        Func<AssetRecord, DialogResult> showOverwriteDialog,
        Func<AssetRecord, AssetRecord> showRetryHeaderDialog,
        Func<AssetRecord, bool> confirmAssetTypes) =>
        ArchiveEditorPromptWorkflows.ResolveAssetHeaderWithArchiveGuard(
            canContinue, showInitialHeaderDialog, requiresOverwriteConfirmation,
            showOverwriteDialog, showRetryHeaderDialog, confirmAssetTypes);

    private void buttonImportAsset_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        Archive targetArchive = archive;
        AssetHost host = ArchiveAssetMutationCoordinator.ExecuteImportAsset(
            targetArchive,
            SelectedLayerIndex,
            canContinue: () => !IsBusyOrClosing && CanContinueAsyncOperation(targetArchive),
            showInitialHeaderDialog: () => AssetHeader.GetAsset(targetArchive.Game, targetArchive.Platform, owner: this),
            showOverwriteDialog: r => MessageBox.Show(
                ModalOwnerResolver.Resolve(this),
                $"Archive already contains asset with id [{r.AssetID:X8}]. Do you wish to overwrite it? Select 'No' to try again, or 'Cancel' to discard changes.",
                "Asset already exists",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Warning),
            showRetryHeaderDialog: r => AssetHeader.GetAsset(r.Game ?? targetArchive.Game, r.Platform ?? targetArchive.Platform, r, this),
            confirmAssetType: kind => ConfirmAssetTypes([kind]),
            beginTransactionScope: BeginTransactionScope);

        if (host != null)
            SetSelectedHost(host);
    }

    private void buttonDuplicate_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously() || selectionManager.SelectedAssetCount == 0)
            return;

        ArchiveAssetMutationCoordinator.ExecuteDuplicateAssetHosts(
            archive,
            clipboardAndTemplateCoordinator,
            selectionManager.SelectedHosts,
            UpdateReferencesOnCopy,
            BeginMutationBatch,
            BeginTransactionScope,
            hosts => SetSelectedHosts(hosts));
    }

    private void buttonCopy_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        if (!HasSelectedAssets)
            return;

        clipboardAndTemplateCoordinator.CopyAssetHostsToClipboard(
            selectionManager.SelectedHosts,
            ArchiveEditorShortcutRouter.ShouldCopyHeaders(Control.ModifierKeys),
            archive.Platform,
            archive.GetSoundData,
            WinFormsArchiveHost.Instance.Workspace);
    }

    private void buttonPaste_Click(object sender, EventArgs e) => PasteAssets();

    private void ButtonRemoveAsset_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        using (BeginTransactionScope())
        {
            RemoveAssets(selectionManager.SelectedAssetIDs);
        }
    }

    internal static bool IsViewablePositionableHost(AssetHost host) =>
        ArchiveAssetMutationCoordinator.IsViewablePositionableHost(host);

    private void buttonView_Click(object sender, EventArgs e)
    {
        AssetHost host = ArchiveAssetMutationCoordinator.GetNextViewableHost(
            selectionManager.SelectedHosts,
            ref currentView);
        if (host != null)
            Program.Renderer.Camera.ShowAssetOnViewport(host, Program.Renderer.Assets);
    }

    private void buttonEditHeader_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        var host = selectionManager.SelectedHosts.FirstOrDefault();
        if (host != null)
            EditHeader(host);
    }

    private void buttonEditData_Click(object sender, EventArgs e) => OpenInternalEditors();

    private void buttonMultiEdit_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        Program.EditorManager.OpenMultiAssetEditor(selectionManager.SelectedHosts, MousePosition, archive);
    }

    private void TemplateToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        var template = (AssetTemplate)((ToolStripItem)sender).Tag;
        Vector3 Position = Program.Renderer.Camera.Position + 3 * Program.Renderer.Camera.Forward;
        PlaceTemplateHosts(template, Position);
    }

    internal static AssetHost CreateGroupHost(Archive archive, int layerIndex, IEnumerable<uint> selectedAssetIds) =>
        ArchiveAssetMutationCoordinator.CreateGroupHost(archive, layerIndex, selectedAssetIds);

    private void ToolStripMenuItem_CreateGroup_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        AssetHost groupHost;
        using (BeginTransactionScope())
        {
            var ids = selectionManager.SelectedAssetIDs.ToList();
            groupHost = CreateGroupHost(archive, SelectedLayerIndex, ids);
        }
        SetSelectedHost(groupHost);
    }

    private void copyAssetNamesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var assetNames = SelectedHosts.Select(h => h.AssetName).ToList();
        if (assetNames.Count == 0)
            return;

        string formatted = ArchiveEditorMenuStateCoordinator.FormatCopyAssetNames(assetNames);
        if (!ShellAndClipboardHelper.TrySetClipboardText(formatted, out string errorMessage))
            MessageBox.Show(ModalOwnerResolver.Resolve(this), "Unable to copy asset names: " + errorMessage);
    }

    public void PasteAssets()
    {
        if (!CanMutateSynchronously())
            return;

        Archive targetArchive = archive;
        PasteHostPreparationResult result = clipboardAndTemplateCoordinator.PreparePasteHosts(
            targetArchive.AutoLayers, SelectedLayerIndex, targetArchive.Platform, targetArchive.Game,
            UpdateReferencesOnCopy, ReplaceAssetsOnPaste, targetArchive.ContainsAsset,
            () => MessageBox.Show(this,
                "Some pasted assets already exist in this archive. Replace them?\n\nYes: replace existing assets.\nNo: paste copies with new names and IDs.\nCancel: cancel the paste.",
                "Replace Assets on Paste", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3) switch
            {
                DialogResult.Yes => OverwritePromptChoice.Yes,
                DialogResult.No => OverwritePromptChoice.No,
                _ => OverwritePromptChoice.Cancel,
            },
            formatProfile: targetArchive.FormatProfile);

        if (result.Canceled)
            return;

        if (!result.Succeeded)
        {
            if (!IsBusyOrClosing && CanContinueAsyncOperation(targetArchive))
                MessageBox.Show(ModalOwnerResolver.Resolve(this), result.ErrorMessage);
            return;
        }

        if (!CanMutateSynchronously() || !CanContinueAsyncOperation(targetArchive))
            return;

        AddMultipleAssetHosts(result.Hosts, result.OverwriteExisting);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<IEnumerable<AssetKind>, bool> ConfirmAssetTypesOverride { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<string, string> ShowPlacementErrorOverride { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal AssetClipboardAndTemplateCoordinator ClipboardAndTemplateCoordinatorOverride { get; set; }

    private bool ConfirmAssetTypes(IEnumerable<AssetKind> types)
    {
        if (ConfirmAssetTypesOverride != null)
            return ConfirmAssetTypesOverride(types);

        if (archive == null)
            return false;

        var warning = GetAssetTypeWarning(archive.Game, types);
        return warning == null || MessageBox.Show(this, warning + "\n\nDo you want to proceed anyway?", "Asset type compatibility",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    }

    private bool AddMultipleAssetHosts(IEnumerable<AssetHost> hosts, bool replaceExisting = false) =>
        AddMultipleAssetHosts(hosts, replaceExisting, out _);

    private bool AddMultipleAssetHosts(IEnumerable<AssetHost> hosts, bool replaceExisting, out List<AssetHost> addedHosts)
    {
        Archive targetArchive = archive;
        return ArchiveAssetMutationCoordinator.TryAddMultipleAssetHosts(
            targetArchive, hosts, SelectedLayerIndex, replaceExisting, ConfirmAssetTypes,
            BeginMutationBatch, BeginTransactionScope, OnHostsAdded, out addedHosts,
            canContinue: () => !IsBusyOrClosing && CanContinueAsyncOperation(targetArchive));
    }

    private void OnHostsAdded(List<AssetHost> result)
    {
        SetSelectedHosts(result);
        refreshCoordinator.SkipNextSelectionRefresh = result.Count != 0;
    }

    private bool AddMultipleAssets(IEnumerable<Asset> assets, bool replaceExisting = false) =>
        AddMultipleAssetHosts(
            assets.Select(asset => AssetHost.FromLegacy(asset, archive.Platform, asset.alignment)),
            replaceExisting);

    public void RemoveAssets(IEnumerable<uint> assetIDs)
    {
        if (!CanMutateSynchronously() || assetIDs == null)
            return;

        var textureManager = Program.TextureManager;
        using (BeginUiMutation())
        using (BeginMutationBatch())
        {
            if (!ArchiveAssetMutationCoordinator.TryRemoveAssetHosts(
                assetIDs,
                ids => archive.RemoveAssets(ids),
                out HashSet<uint> removedIds,
                beginTextureUpdates: textureManager != null ? textureManager.BeginTextureUpdates : null,
                endTextureUpdates: textureManager != null ? textureManager.EndTextureUpdates : null))
            {
                return;
            }

            if (!archive.AutoLayers && SelectedLayerIndex != -1)
                comboBoxLayers.Items[SelectedLayerIndex] = archive.LayerToString(SelectedLayerIndex);

            ClearListItems(removedIds);
        }
    }

    internal static List<TEditor> FilterEligibleReferenceEditors<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, bool> hasArchive,
        Func<TEditor, bool> isDisposed,
        Func<TEditor, bool> isDisposing,
        Func<TEditor, bool> isBusyOrClosing)
        where TEditor : class
    {
        ArgumentNullException.ThrowIfNull(hasArchive);
        ArgumentNullException.ThrowIfNull(isDisposed);
        ArgumentNullException.ThrowIfNull(isDisposing);
        ArgumentNullException.ThrowIfNull(isBusyOrClosing);

        if (editors == null)
            return [];

        return editors
            .Where(editor => editor != null
                && hasArchive(editor)
                && !isDisposed(editor)
                && !isDisposing(editor)
                && !isBusyOrClosing(editor))
            .ToList();
    }

    internal static AssetHost ApplyHeaderEditRecord(
        Archive archive,
        uint oldAssetID,
        int layerIndex,
        AssetRecord record,
        bool updateReferences = false,
        IEnumerable<Archive> referenceArchives = null,
        Func<Archive, IDisposable> beginPropertyChangeBatchForArchive = null) =>
        ArchiveAssetMutationCoordinator.ApplyHeaderEditRecord(
            archive, oldAssetID, layerIndex, record, updateReferences,
            referenceArchives, beginPropertyChangeBatchForArchive);

    public Asset EditHeader(Asset asset)
    {
        if (asset == null || !CanMutateSynchronously())
            return null;

        var host = archive.TryGetHost(asset.assetID, out var existingHost)
            ? existingHost
            : AssetHost.FromLegacy(asset, archive.Platform, asset.alignment);
        return EditHeader(host)?.LegacyAsset;
    }

    public AssetHost EditHeader(AssetHost host)
    {
        if (host == null || !CanMutateSynchronously())
            return null;

        Archive targetArchive = archive;
        try
        {
            List<ArchiveEditor> openEditors = null;
            HeaderEditResult? editResult = ArchiveAssetMutationCoordinator.ExecuteHeaderEdit(
                targetArchive,
                host,
                canContinue: () => !IsBusyOrClosing && CanContinueAsyncOperation(targetArchive),
                showInitialHeaderDialog: initialRecord => AssetHeader.GetAsset(
                    targetArchive.Game,
                    targetArchive.Platform,
                    initialRecord,
                    this),
                showOverwriteDialog: r => MessageBox.Show(
                    ModalOwnerResolver.Resolve(this),
                    $"Archive already contains asset with id [{r.AssetID:X8}]: {targetArchive.GetHost(r.AssetID).AssetName}. Do you wish to overwrite it? Select 'Yes' to overwrite, 'No' to return to the previous dialog, or 'Cancel' to discard the change.",
                    "Asset already exists",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Warning),
                showRetryHeaderDialog: r => AssetHeader.GetAsset(targetArchive.Game, targetArchive.Platform, r, this),
                confirmAssetType: kind => ConfirmAssetTypes([kind]),
                beginTransactionScope: BeginTransactionScope,
                updateReferences: UpdateReferencesOnCopy,
                getReferenceArchives: () =>
                {
                    openEditors = FilterEligibleReferenceEditors(
                        Program.ArchiveEditors,
                        ae => ae.archive != null,
                        ae => ae.IsDisposed,
                        ae => ae.Disposing,
                        ae => ae.IsBusyOrClosing);
                    return openEditors.Select(ae => ae.archive);
                },
                beginPropertyChangeBatchForArchive: target =>
                    openEditors?.FirstOrDefault(ae => ReferenceEquals(ae.archive, target))?.BeginPropertyChangeBatch());

            if (editResult is not { } result)
                return null;

            using (BeginUiMutation())
                listViewAssets.RemoveRows(new HashSet<uint> { result.OldAssetID });

            SetSelectedHost(result.UpdatedHost);
            return result.UpdatedHost;
        }
        catch (Exception ex)
        {
            if (CanContinueAsyncOperation())
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Unable to edit asset: " + ex.Message);
        }

        return null;
    }

    public void OpenInternalEditors()
    {
        if (CanMutateSynchronously())
            Program.EditorManager.OpenAssetEditors(selectionManager.SelectedHosts, false, MousePosition);
    }

    public void OpenInternalEditors(IEnumerable<AssetHost> hosts, bool openAnyway)
    {
        if (CanMutateSynchronously())
            Program.EditorManager.OpenAssetEditors(hosts, openAnyway, MousePosition);
    }

    public void OpenInternalEditors(IEnumerable<Asset> assets, bool openAnyway)
    {
        if (CanMutateSynchronously())
            Program.EditorManager.OpenAssetEditors(assets, openAnyway, MousePosition);
    }

    public void DeleteSelectedAssets()
    {
        if (!CanMutateSynchronously())
            return;

        ButtonRemoveAsset_Click(null, null);
        SyncSelectionMutation(
            () => listViewAssets.SelectRows([]),
            clearSelection: true);
    }

    public List<AssetHost> PlaceTemplateHosts(AssetTemplate template, Vector3 position) =>
        PlaceTemplateHostsAt(template, [position]);

    public List<AssetHost> PlaceTemplateHostsAt(AssetTemplate template, IReadOnlyList<Vector3> positions)
    {
        if (!CanMutateSynchronously() || positions == null || positions.Count == 0)
            return null;

        Archive targetArchive = archive;
        return ArchiveAssetMutationCoordinator.ExecuteTemplatePlacement(
            targetArchive,
            ClipboardAndTemplateCoordinatorOverride ?? clipboardAndTemplateCoordinator,
            template, positions, comboBoxLayers.SelectedIndex, ConfirmAssetTypes,
            BeginMutationBatch, BeginTransactionScope, OnHostsAdded, ShowPlacementError,
            canContinue: () => !IsBusyOrClosing && CanContinueAsyncOperation(targetArchive));
    }

    private void ShowPlacementError(string errorMessage, string errorTitle)
    {
        if (ShowPlacementErrorOverride != null)
            ShowPlacementErrorOverride(errorMessage, errorTitle);
        else if (!string.IsNullOrEmpty(errorTitle))
            MessageBox.Show(ModalOwnerResolver.Resolve(this), errorMessage, errorTitle, MessageBoxButtons.OK);
        else if (!string.IsNullOrEmpty(errorMessage))
            MessageBox.Show(ModalOwnerResolver.Resolve(this), errorMessage);
    }

    public List<Asset> PlaceTemplate(AssetTemplate template, Vector3 position) =>
        PlaceTemplateHosts(template, position)?
            .Where(h => h.LegacyAsset != null)
            .Select(h => h.LegacyAsset)
            .ToList();
}
