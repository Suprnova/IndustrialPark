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

    private void buttonImportAsset_Click(object sender, EventArgs e)
    {
        if (!archive.AutoLayers && SelectedLayerIndex == -1)
            return;

        AssetRecord record = AssetHeader.GetAsset(archive.Game, archive.Platform);

        if (record != null)
        {
            while (archive.ContainsAsset(record.AssetID))
            {
                var result = MessageBox.Show($"Archive already contains asset with id [{record.AssetID:X8}]. Do you wish to overwrite it? Select 'No' to try again, or 'Cancel' to discard changes.", "Asset already exists", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (result == DialogResult.Yes)
                    break;
                else if (result == DialogResult.No)
                    record = AssetHeader.GetAsset(record.Game ?? archive.Game, record.Platform ?? archive.Platform, record);
                else if (result == DialogResult.Cancel)
                    return;
                if (record == null)
                    return;
            }

            if (!ConfirmAssetTypes([record.AssetKind]))
                return;

            var asset = AssetService.ConvertRecordToAsset(record, true, out _);

            using (BeginTransactionScope())
            {
                archive.AddNewAsset(asset, SelectedLayerIndex);
            }

            SetSelectedAsset(asset);
        }
    }

    private void buttonDuplicate_Click(object sender, EventArgs e)
    {
        if (selectionManager.SelectedAssetCount == 0)
            return;

        var duplicated = clipboardAndTemplateCoordinator.PrepareDuplicateAssets(
            selectionManager.SelectedAssets,
            archive.Platform,
            archive.GetLayerFromAssetID,
            archive.ContainsAsset,
            UpdateReferencesOnCopy);

        using (BeginTransactionScope())
        {
            foreach (var (asset, layerIndex) in duplicated)
                archive.AddNewAsset(asset, layerIndex);
        }
        SetSelectedAssets(duplicated.Select(d => d.asset));
    }

    private void buttonCopy_Click(object sender, EventArgs e)
    {
        if (!HasSelectedAssets)
            return;

        clipboardAndTemplateCoordinator.CopyAssetsToClipboard(
            selectionManager.SelectedAssets,
            PressedKeys.Contains(Keys.ShiftKey),
            archive.Platform,
            archive.GetSoundData);
    }

    private void buttonPaste_Click(object sender, EventArgs e) => PasteAssets();

    private void ButtonRemoveAsset_Click(object sender, EventArgs e)
    {
        using (BeginTransactionScope())
        {
            RemoveAssets(selectionManager.SelectedAssetIDs);
        }
    }

    private void buttonView_Click(object sender, EventArgs e)
    {
        var assets = selectionManager.SelectedAssets.OfType<IPositionableAsset>()
            .Where(asset => asset is not AssetSFX { PlayIn3D: false })
            .ToArray();
        if (assets.Length == 0)
            return;
        currentView++;
        if (currentView >= assets.Length)
            currentView = 0;
        Program.Renderer.Camera.ShowAssetOnViewport(assets[currentView], Program.Renderer.Assets);
    }

    private void buttonEditHeader_Click(object sender, EventArgs e)
    {
        var host = selectionManager.SelectedHosts.FirstOrDefault();
        if (host != null)
            EditHeader(host);
    }

    private void buttonEditData_Click(object sender, EventArgs e) => OpenInternalEditors();

    private void buttonMultiEdit_Click(object sender, EventArgs e) =>
        Program.EditorManager.OpenMultiAssetEditor(selectionManager.SelectedAssets, MousePosition);

    private void TemplateToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var template = (AssetTemplate)((ToolStripItem)sender).Tag;
        Vector3 Position = Program.Renderer.Camera.Position + 3 * Program.Renderer.Camera.Forward;
        PlaceTemplate(template, Position);
    }

    private void ToolStripMenuItem_CreateGroup_Click(object sender, EventArgs e)
    {
        AssetGRUP group;
        using (BeginTransactionScope())
        {
            var ids = selectionManager.SelectedAssetIDs.ToList();
            group = (AssetGRUP)AssetFactory.GenerateTemplate(archive.Game, archive.Platform, archive.ContainsAsset, AssetTemplate.Group, position: new Vector3())[0];
            group.AddItems([.. ids]);
            archive.AddNewAsset(group, SelectedLayerIndex);
        }
        SetSelectedAsset(group);
    }

    private void copyAssetNamesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Clipboard.SetText(ArchiveEditorMenuStateCoordinator.FormatCopyAssetNames(SelectedHosts.Select(h => h.AssetName)));
    }

    public void PasteAssets()
    {
        PastePreparationResult result = clipboardAndTemplateCoordinator.PreparePaste(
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
            });

        if (result.Canceled)
            return;

        if (!result.Succeeded)
        {
            MessageBox.Show(result.ErrorMessage);
            return;
        }

        AddMultipleAssets(result.Assets, result.OverwriteExisting);
    }

    private bool ConfirmAssetTypes(IEnumerable<AssetKind> types)
    {
        var warning = GetAssetTypeWarning(archive.Game, types);
        return warning == null || System.Windows.Forms.MessageBox.Show(this, warning + "\n\nDo you want to proceed anyway?", "Asset type compatibility",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    }

    private bool AddMultipleAssets(IEnumerable<Asset> assets, bool replaceExisting = false)
    {
        var assetList = assets.ToList();
        if (!ConfirmAssetTypes(assetList.Select(asset => asset.AssetKind)))
            return false;

        List<Asset> result;
        using (BeginTransactionScope())
        {
            result = archive.AddMultipleAssets(assetList, SelectedLayerIndex, replaceExisting);
        }

        SetSelectedAssets(result);
        refreshCoordinator.SkipNextSelectionRefresh = result.Count != 0;
        return true;
    }

    public void RemoveAssets(IEnumerable<uint> assetIDs)
    {
        if (archive == null || assetIDs == null)
            return;

        var ids = assetIDs as HashSet<uint> ?? assetIDs.ToHashSet();
        if (ids.Count == 0)
            return;

        using (BeginUiMutation())
        {
            archive.RemoveAssets(ids);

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
        IEnumerable<Archive> referenceArchives = null)
    {
        archive.RemoveAsset(oldAssetID, false);

        var result = archive.AddNewAssetHost(record, layerIndex);

        if (updateReferences && oldAssetID != result.AssetID && referenceArchives != null)
            foreach (var targetArchive in referenceArchives)
                targetArchive?.Transformer.ReplaceReferences(oldAssetID, result.AssetID);

        return result;
    }

    public Asset EditHeader(Asset asset)
    {
        if (asset == null)
            return null;

        var host = archive.TryGetHost(asset.assetID, out var existingHost)
            ? existingHost
            : AssetHost.FromLegacy(asset, archive.Platform, asset.alignment);
        return EditHeader(host)?.LegacyAsset;
    }

    public AssetHost EditHeader(AssetHost host)
    {
        try
        {
            var oldLayer = archive.GetLayerFromAssetID(host.AssetID);
            var oldAssetID = host.AssetID;

            AssetRecord record = AssetHeader.GetAsset(archive.Game, archive.Platform, host.ToAssetRecord(archive.Game, archive.Platform));

            if (record == null)
                return null;

            while (oldAssetID != record.AssetID && archive.ContainsAsset(record.AssetID))
            {
                var dr = MessageBox.Show($"Archive already contains asset with id [{record.AssetID:X8}]: {archive.GetHost(record.AssetID).AssetName}. Do you wish to overwrite it? Select 'Yes' to overwrite, 'No' to return to the previous dialog, or 'Cancel' to discard the change.", "Asset already exists", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (dr == DialogResult.Yes)
                    break;
                else if (dr == DialogResult.No)
                    record = AssetHeader.GetAsset(archive.Game, archive.Platform, record);
                else if (dr == DialogResult.Cancel)
                    return null;
                if (record == null)
                    return null;
            }

            if (record.AssetKind != host.AssetKind && !ConfirmAssetTypes([record.AssetKind]))
                return null;

            AssetHost result;
            using (BeginTransactionScope())
            {
                result = ApplyHeaderEditRecord(
                    archive,
                    oldAssetID,
                    oldLayer,
                    record,
                    UpdateReferencesOnCopy,
                    Program.ArchiveEditors.Select(ae => ae.archive));
            }

            for (int i = 0; i < listViewAssets.Items.Count; i++)
                if ((uint)listViewAssets.Items[i].Tag == oldAssetID)
                {
                    listViewAssets.Items.RemoveAt(i);
                    listViewItemsByAssetId.Remove(oldAssetID);
                    break;
                }

            SetSelectedHost(result);

            return result;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Unable to edit asset: " + ex.Message);
        }

        return null;
    }

    public void OpenInternalEditors() =>
        Program.EditorManager.OpenAssetEditors(selectionManager.SelectedAssets, false, MousePosition);

    public void OpenInternalEditors(IEnumerable<Asset> assets, bool openAnyway) =>
        Program.EditorManager.OpenAssetEditors(assets, openAnyway, MousePosition);

    public void DeleteSelectedAssets()
    {
        ButtonRemoveAsset_Click(null, null);
        foreach (ListViewItem v in listViewAssets.Items)
            if (v.Selected)
                v.Selected = false;
    }

    public List<Asset> PlaceTemplate(AssetTemplate template, Vector3 position)
    {
        TemplatePlacementResult placement = clipboardAndTemplateCoordinator.PrepareTemplatePlacement(
            template,
            position,
            archive.AutoLayers,
            comboBoxLayers.SelectedIndex,
            archive.Game,
            archive.Platform,
            archive.ContainsAsset);

        if (!placement.Succeeded)
        {
            if (!string.IsNullOrEmpty(placement.ErrorTitle))
                MessageBox.Show(placement.ErrorMessage, placement.ErrorTitle, MessageBoxButtons.OK);
            else if (!string.IsNullOrEmpty(placement.ErrorMessage))
                MessageBox.Show(placement.ErrorMessage);
            return null;
        }

        if (placement.Assets == null || !AddMultipleAssets(placement.Assets))
            return null;

        return placement.Assets;
    }
}
