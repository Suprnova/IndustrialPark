using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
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
        ArchiveEditorAsyncGuard.ResolveAssetHeaderWithArchiveGuard(
            canContinue,
            showInitialHeaderDialog,
            requiresOverwriteConfirmation,
            showOverwriteDialog,
            showRetryHeaderDialog,
            confirmAssetTypes);

    private void buttonImportAsset_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        Archive targetArchive = archive;
        if (!targetArchive.AutoLayers && SelectedLayerIndex == -1)
            return;

        AssetRecord record = ResolveAssetHeaderWithArchiveGuard(
            canContinue: () => !IsBusyOrClosing && CanContinueAsyncOperation(targetArchive),
            showInitialHeaderDialog: () => AssetHeader.GetAsset(targetArchive.Game, targetArchive.Platform),
            requiresOverwriteConfirmation: r => targetArchive.ContainsAsset(r.AssetID),
            showOverwriteDialog: r => MessageBox.Show(
                $"Archive already contains asset with id [{r.AssetID:X8}]. Do you wish to overwrite it? Select 'No' to try again, or 'Cancel' to discard changes.",
                "Asset already exists",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Warning),
            showRetryHeaderDialog: r => AssetHeader.GetAsset(r.Game ?? targetArchive.Game, r.Platform ?? targetArchive.Platform, r),
            confirmAssetTypes: r => ConfirmAssetTypes([r.AssetKind]));

        if (record == null)
            return;

        AssetHost host;
        using (BeginTransactionScope())
        {
            host = targetArchive.AddNewAssetHost(record, SelectedLayerIndex);
        }

        SetSelectedHost(host);
    }

    private void buttonDuplicate_Click(object sender, EventArgs e)
    {
        if (!CanMutateSynchronously())
            return;

        if (selectionManager.SelectedAssetCount == 0)
            return;

        var duplicated = clipboardAndTemplateCoordinator.PrepareDuplicateAssetHosts(
            selectionManager.SelectedHosts,
            archive.GetLayerFromAssetID,
            archive.ContainsAsset,
            UpdateReferencesOnCopy);

        using (BeginMutationBatch())
        {
            using (BeginTransactionScope())
            {
                foreach (var (host, layerIndex) in duplicated)
                    archive.AddNewAssetHost(host, layerIndex);
            }
            SetSelectedHosts(duplicated.Select(d => d.host));
        }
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

    internal static bool IsViewablePositionableHost(AssetHost host)
    {
        if (host == null)
            return false;
        if (host.LegacyAsset is AssetSFX { PlayIn3D: false })
            return false;
        if (host.EvilHopAsset is EvilHop.Assets.SoundFXAsset { Positional: false })
            return false;

        var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
        return adapter != null && adapter.IsPositionable;
    }

    private void buttonView_Click(object sender, EventArgs e)
    {
        var hosts = selectionManager.SelectedHosts
            .Where(IsViewablePositionableHost)
            .ToArray();
        if (hosts.Length == 0)
            return;
        currentView++;
        if (currentView >= hosts.Length)
            currentView = 0;
        Program.Renderer.Camera.ShowAssetOnViewport(hosts[currentView], Program.Renderer.Assets);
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

    internal static AssetHost CreateGroupHost(Archive archive, int layerIndex, IEnumerable<uint> selectedAssetIds)
    {
        ArgumentNullException.ThrowIfNull(archive);

        Asset groupTemplate = AssetFactory.GenerateTemplate(
            archive.Game,
            archive.Platform,
            archive.ContainsAsset,
            AssetTemplate.Group,
            position: new Vector3())[0];
        AssetHost groupHost = Archive.CreateAssetHostForStorage(groupTemplate, archive.Game, archive.Platform, archive.FormatProfile);
        EvilHopAddSelectedAdapter.AddItems(groupHost, selectedAssetIds);
        return archive.AddNewAssetHost(groupHost, layerIndex);
    }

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
        if (!ArchiveEditorAsyncGuard.TrySetClipboardText(formatted, out string errorMessage))
            MessageBox.Show("Unable to copy asset names: " + errorMessage);
    }

    public void PasteAssets()
    {
        if (!CanMutateSynchronously())
            return;

        PasteHostPreparationResult result = clipboardAndTemplateCoordinator.PreparePasteHosts(
            archive.AutoLayers,
            SelectedLayerIndex,
            archive.Platform,
            archive.Game,
            UpdateReferencesOnCopy,
            ReplaceAssetsOnPaste,
            archive.ContainsAsset,
            () =>
            {
                var answer = System.Windows.Forms.MessageBox.Show(this,
                    "Some pasted assets already exist in this archive. Replace them?\n\nYes: replace existing assets.\nNo: paste copies with new names and IDs.\nCancel: cancel the paste.",
                    "Replace Assets on Paste", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
                return answer switch
                {
                    DialogResult.Yes => OverwritePromptChoice.Yes,
                    DialogResult.No => OverwritePromptChoice.No,
                    _ => OverwritePromptChoice.Cancel,
                };
            },
            formatProfile: archive.FormatProfile);

        if (result.Canceled)
            return;

        if (!result.Succeeded)
        {
            MessageBox.Show(result.ErrorMessage);
            return;
        }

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

        var warning = GetAssetTypeWarning(archive.Game, types);
        return warning == null || System.Windows.Forms.MessageBox.Show(this, warning + "\n\nDo you want to proceed anyway?", "Asset type compatibility",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    }

    private bool AddMultipleAssetHosts(IEnumerable<AssetHost> hosts, bool replaceExisting = false) =>
        AddMultipleAssetHosts(hosts, replaceExisting, out _);

    private bool AddMultipleAssetHosts(IEnumerable<AssetHost> hosts, bool replaceExisting, out List<AssetHost> addedHosts)
    {
        var hostList = hosts.ToList();
        if (!ConfirmAssetTypes(hostList.Select(host => host.AssetKind)))
        {
            addedHosts = null;
            return false;
        }

        List<AssetHost> result;
        using (BeginMutationBatch())
        {
            using (BeginTransactionScope())
            {
                result = archive.AddMultipleAssetHosts(hostList, SelectedLayerIndex, replaceExisting);
            }

            SetSelectedHosts(result);
            refreshCoordinator.SkipNextSelectionRefresh = result.Count != 0;
        }

        addedHosts = result;
        return true;
    }

    private bool AddMultipleAssets(IEnumerable<Asset> assets, bool replaceExisting = false) =>
        AddMultipleAssetHosts(
            assets.Select(asset => AssetHost.FromLegacy(asset, archive.Platform, asset.alignment)),
            replaceExisting);

    public void RemoveAssets(IEnumerable<uint> assetIDs)
    {
        if (!CanMutateSynchronously() || assetIDs == null)
            return;

        var ids = assetIDs as HashSet<uint> ?? assetIDs.ToHashSet();
        if (ids.Count == 0)
            return;

        using (BeginUiMutation())
        using (BeginMutationBatch())
        {
            var textureManager = Program.TextureManager;
            bool textureUpdatesBegun = false;
            try
            {
                if (textureManager != null)
                {
                    textureManager.BeginTextureUpdates();
                    textureUpdatesBegun = true;
                }

                archive.RemoveAssets(ids);
            }
            finally
            {
                if (textureUpdatesBegun)
                    textureManager.EndTextureUpdates();
            }

            if (!archive.AutoLayers && SelectedLayerIndex != -1)
                comboBoxLayers.Items[SelectedLayerIndex] = archive.LayerToString(SelectedLayerIndex);

            ClearListItems(ids);
        }
    }

    internal static AssetHost ApplyHeaderEditRecord(
        Archive archive,
        uint oldAssetID,
        int layerIndex,
        AssetRecord record,
        bool updateReferences = false,
        IEnumerable<Archive> referenceArchives = null,
        Func<Archive, IDisposable> beginPropertyChangeBatchForArchive = null)
    {
        archive.RemoveAsset(oldAssetID, false);

        var result = archive.AddNewAssetHost(record, layerIndex);

        if (oldAssetID != result.AssetID)
            result.SyncEmbeddedSelfIds(force: true);

        if (updateReferences && oldAssetID != result.AssetID && referenceArchives != null)
        {
            foreach (var targetArchive in referenceArchives)
            {
                if (targetArchive == null)
                    continue;

                using (beginPropertyChangeBatchForArchive?.Invoke(targetArchive))
                {
                    targetArchive.Transformer.ReplaceReferences(oldAssetID, result.AssetID);
                }
            }
        }

        return result;
    }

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
            var oldLayer = targetArchive.GetLayerFromAssetID(host.AssetID);
            var oldAssetID = host.AssetID;

            AssetRecord record = ResolveAssetHeaderWithArchiveGuard(
                canContinue: () => !IsBusyOrClosing && CanContinueAsyncOperation(targetArchive),
                showInitialHeaderDialog: () => AssetHeader.GetAsset(
                    targetArchive.Game,
                    targetArchive.Platform,
                    host.ToAssetRecord(targetArchive.Game, targetArchive.Platform)),
                requiresOverwriteConfirmation: r => oldAssetID != r.AssetID && targetArchive.ContainsAsset(r.AssetID),
                showOverwriteDialog: r => MessageBox.Show(
                    $"Archive already contains asset with id [{r.AssetID:X8}]: {targetArchive.GetHost(r.AssetID).AssetName}. Do you wish to overwrite it? Select 'Yes' to overwrite, 'No' to return to the previous dialog, or 'Cancel' to discard the change.",
                    "Asset already exists",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Warning),
                showRetryHeaderDialog: r => AssetHeader.GetAsset(targetArchive.Game, targetArchive.Platform, r),
                confirmAssetTypes: r => r.AssetKind == host.AssetKind || ConfirmAssetTypes([r.AssetKind]));

            if (record == null)
                return null;

            AssetHost result;
            var openEditors = Program.ArchiveEditors.Where(ae => ae?.archive != null).ToList();
            using (BeginTransactionScope())
            {
                result = ApplyHeaderEditRecord(
                    targetArchive,
                    oldAssetID,
                    oldLayer,
                    record,
                    UpdateReferencesOnCopy,
                    openEditors.Select(ae => ae.archive),
                    target => openEditors.FirstOrDefault(ae => ReferenceEquals(ae.archive, target))?.BeginPropertyChangeBatch());
            }

            if (listViewItemsByAssetId.Remove(oldAssetID, out ListViewItem oldItem))
            {
                using (BeginUiMutation())
                    listViewAssets.Items.Remove(oldItem);
            }

            SetSelectedHost(result);

            return result;
        }
        catch (Exception ex)
        {
            if (CanContinueAsyncOperation())
                MessageBox.Show("Unable to edit asset: " + ex.Message);
        }

        return null;
    }

    public void OpenInternalEditors()
    {
        if (!CanMutateSynchronously())
            return;

        Program.EditorManager.OpenAssetEditors(selectionManager.SelectedHosts, false, MousePosition);
    }

    public void OpenInternalEditors(IEnumerable<AssetHost> hosts, bool openAnyway)
    {
        if (!CanMutateSynchronously())
            return;

        Program.EditorManager.OpenAssetEditors(hosts, openAnyway, MousePosition);
    }

    public void OpenInternalEditors(IEnumerable<Asset> assets, bool openAnyway)
    {
        if (!CanMutateSynchronously())
            return;

        Program.EditorManager.OpenAssetEditors(assets, openAnyway, MousePosition);
    }

    public void DeleteSelectedAssets()
    {
        if (!CanMutateSynchronously())
            return;

        ButtonRemoveAsset_Click(null, null);
        SyncSelectionMutation(
            () => listViewAssets.SelectedIndices.Clear(),
            clearSelection: true,
            useBeginUpdate: false);
    }

    public List<AssetHost> PlaceTemplateHosts(AssetTemplate template, Vector3 position) =>
        PlaceTemplateHostsAt(template, [position]);

    public List<AssetHost> PlaceTemplateHostsAt(AssetTemplate template, IReadOnlyList<Vector3> positions)
    {
        if (!CanMutateSynchronously() || positions == null || positions.Count == 0)
            return null;

        var coordinator = ClipboardAndTemplateCoordinatorOverride ?? clipboardAndTemplateCoordinator;
        TemplateHostPlacementResult placement = coordinator.PrepareTemplatePlacementHostsBatch(
            template,
            positions,
            archive.AutoLayers,
            comboBoxLayers.SelectedIndex,
            archive.Game,
            archive.Platform,
            archive.ContainsAsset,
            formatProfile: archive.FormatProfile);

        if (!placement.Succeeded)
        {
            if (ShowPlacementErrorOverride != null)
            {
                ShowPlacementErrorOverride(placement.ErrorMessage, placement.ErrorTitle);
            }
            else if (!string.IsNullOrEmpty(placement.ErrorTitle))
            {
                MessageBox.Show(placement.ErrorMessage, placement.ErrorTitle, MessageBoxButtons.OK);
            }
            else if (!string.IsNullOrEmpty(placement.ErrorMessage))
            {
                MessageBox.Show(placement.ErrorMessage);
            }
            return null;
        }

        if (placement.Hosts == null || placement.Hosts.Count == 0 || !AddMultipleAssetHosts(placement.Hosts, replaceExisting: false, out List<AssetHost> addedHosts))
            return null;

        return addedHosts;
    }

    public List<Asset> PlaceTemplate(AssetTemplate template, Vector3 position) =>
        PlaceTemplateHosts(template, position)?
            .Where(h => h.LegacyAsset != null)
            .Select(h => h.LegacyAsset)
            .ToList();
}
