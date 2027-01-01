using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    private async void importTexturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Import Textures", () =>
            mediaTransferCoordinator.ImportTexturesAsync(
                getAssetsAsync: (targetArchive, ct) => ImportTextures.GetAssetsAsync(
                    targetArchive.Game,
                    targetArchive.Platform,
                    this,
                    ct,
                    canShowUi: () => CanContinueAsyncOperation(targetArchive)),
                getSelectedLayerIndex: () => SelectedLayerIndex,
                populateLayerComboBox: PopulateLayerComboBox,
                getLayerComboItemCount: () => comboBoxLayers.Items.Count,
                updateLayerLabel: (layerIndex, label) => comboBoxLayers.Items[layerIndex] = label,
                setRequestedAndSelectedLayerIndex: safeLayerIndex =>
                {
                    refreshCoordinator.RequestedLayerIndex = safeLayerIndex;
                    SelectedLayerIndex = safeLayerIndex;
                },
                onEditorUpdate: OnEditorUpdate,
                setSelectedHosts: hosts => SetSelectedHosts(hosts),
                setSkipNextSelectionRefresh: skip => refreshCoordinator.SkipNextSelectionRefresh = skip,
                showNewLayerCreatedNotice: () => MessageBox.Show(ModalOwnerResolver.Resolve(this), "Since your previously selected layer was not a texture layer, a new texture layer was created for the imported textures.", "New Layer Created", MessageBoxButtons.OK, MessageBoxIcon.Information)),
            requireArchive: true);
    }

    private async void exportAllTexturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Export All Textures", () =>
            mediaTransferCoordinator.ExportAllTexturesAsync(
                selectOutputFolder: _ =>
                {
                    using var saveFileDialog = new FolderBrowserDialog();
                    return saveFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                        ? (true, saveFileDialog.SelectedPath)
                        : (false, (string)null);
                },
                showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                showWarnings: warnings => MessageBox.Show(ModalOwnerResolver.Resolve(this), string.Join("\n", warnings), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning)),
            requireArchive: true);
    }

    private async void exportTxdToolStripMenuItem_Click(object sender, EventArgs e) =>
        await RunGuardedAsyncHandlerAsync("Export TXD", ExportTXDAsync, requireArchive: true);

    private async void importTxdToolStripMenuItem_Click(object sender, EventArgs e) =>
        await RunGuardedAsyncHandlerAsync("Import TXD", ImportTXDAsync, requireArchive: true);

    private async void importAsSoundToolStripMenuItem_Click(object sender, EventArgs e) =>
        await RunGuardedAsyncHandlerAsync("Import Sounds", () => ImportSoundsAsync(false, AssetType.Sound), requireArchive: true);

    private async void importAsSoundStreamToolStripMenuItem_Click(object sender, EventArgs e) =>
        await RunGuardedAsyncHandlerAsync("Import Sounds", () => ImportSoundsAsync(false, AssetType.StreamingSound), requireArchive: true);

    private async void importRawSoundToolStripMenuItem_Click(object sender, EventArgs e) =>
        await RunGuardedAsyncHandlerAsync("Import Sounds", () => ImportSoundsAsync(true, AssetType.Sound), requireArchive: true);

    private async void importRawSoundStreamToolStripMenuItem_Click(object sender, EventArgs e) =>
        await RunGuardedAsyncHandlerAsync("Import Sounds", () => ImportSoundsAsync(true, AssetType.StreamingSound), requireArchive: true);

    private async void exportAllWavToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Export All (Wav)", () =>
            mediaTransferCoordinator.ExportAllSoundsWavAsync(
                selectOutputFolder: currentArchive =>
                {
                    if (!currentArchive.ContainsAssetWithType(AssetType.Sound) && !currentArchive.ContainsAssetWithType(AssetType.StreamingSound))
                        return (false, (string)null);

                    using var saveFileDialog = new FolderBrowserDialog();
                    return saveFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                        ? (true, saveFileDialog.SelectedPath)
                        : (false, (string)null);
                },
                confirmVgmstream: (_, _) => SoundService.ConfirmVgmstreamToolsOnUiThread(),
                showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                showWarnings: errors => MessageBox.Show(ModalOwnerResolver.Resolve(this), string.Join("\n", errors), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning)),
            requireArchive: true);
    }

    private async void exportAllRawToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Export All (Raw)", () =>
            mediaTransferCoordinator.ExportAllSoundsRawAsync(
                selectOutputFolder: currentArchive =>
                {
                    if (!currentArchive.ContainsAssetWithType(AssetType.Sound) && !currentArchive.ContainsAssetWithType(AssetType.StreamingSound))
                        return (false, (string)null);

                    using var saveFileDialog = new FolderBrowserDialog();
                    return saveFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                        ? (true, saveFileDialog.SelectedPath)
                        : (false, (string)null);
                },
                showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                showWarnings: errors => MessageBox.Show(ModalOwnerResolver.Resolve(this), string.Join("\n", errors), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning)),
            requireArchive: true);
    }

    private Task ImportTXDAsync() =>
        mediaTransferCoordinator.ImportTxdAsync(
            selectTxdFile: _ =>
            {
                using OpenFileDialog openTXD = new OpenFileDialog() { Filter = "TXD archives|*.txd" };
                return openTXD.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                    ? (true, openTXD.FileName)
                    : (false, (string)null);
            },
            getSelectedLayerIndex: () => SelectedLayerIndex,
            setRequestedLayerIndex: safeLayerIndex => refreshCoordinator.RequestedLayerIndex = safeLayerIndex,
            requestSelection: ids => refreshCoordinator.RequestSelection(ids),
            onEditorUpdate: OnEditorUpdate,
            showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));

    private Task ExportTXDAsync() =>
        mediaTransferCoordinator.ExportTxdAsync(
            selectOutputFile: _ =>
            {
                using SaveFileDialog saveTXD = new SaveFileDialog() { Filter = "TXD archives|*.txd" };
                return saveTXD.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                    ? (true, saveTXD.FileName)
                    : (false, (string)null);
            },
            showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
            showWarnings: messages => MessageBox.Show(ModalOwnerResolver.Resolve(this), string.Join("\n", messages), "Export TXD Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning));

    private Task ImportSoundsAsync(bool raw, AssetType assetType) =>
        mediaTransferCoordinator.ImportSoundsAsync(
            raw: raw,
            assetType: assetType,
            selectSoundFiles: _ =>
            {
                using OpenFileDialog openFile = new OpenFileDialog()
                {
                    Filter = "Audio files|*",
                    Multiselect = true
                };
                return openFile.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                    ? (true, openFile.FileNames)
                    : (false, (string[])null);
            },
            confirmTools: (currentArchive, _) => raw || SoundService.ConfirmRequiredEncodeToolsOnUiThread(currentArchive.Game, currentArchive.Platform),
            getOverwrite: () => overwriteSoundsOnImportToolStripMenuItem.Checked,
            getLayerComboItemCount: () => comboBoxLayers.Items.Count,
            populateLayerComboBox: PopulateLayerComboBox,
            setRequestedAndSelectedLayerIndex: safeLayerIndex =>
            {
                refreshCoordinator.RequestedLayerIndex = safeLayerIndex;
                SelectedLayerIndex = safeLayerIndex;
            },
            onEditorUpdate: OnEditorUpdate,
            setSelectedHosts: hosts => SetSelectedHosts(hosts),
            setSkipNextSelectionRefresh: skip => refreshCoordinator.SkipNextSelectionRefresh = skip,
            showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));

    internal sealed record RawAssetExportItem(string FileName, byte[] Data, string CaptureError = null);

    internal static List<RawAssetExportItem> CaptureRawAssetExportSnapshot(
        IEnumerable<AssetHost> hosts,
        GameVersion game,
        Platform platform) =>
        ArchiveMediaTransferCoordinator.CaptureRawAssetExportSnapshot(hosts, game, platform);

    internal static List<string> ExportRawAssetSnapshot(
        IReadOnlyList<RawAssetExportItem> exportItems,
        string outputFolder,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        ArchiveMediaTransferCoordinator.ExportRawAssetSnapshot(exportItems, outputFolder, progress, cancellationToken);

    private async void buttonExportRaw_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Export Raw Assets", async () =>
        {
            if (listViewAssets.SelectedRowCount == 0)
                return;

            var selected = selectionManager.SelectedHosts.ToList();
            if (selected.Count == 0)
                return;

            await mediaTransferCoordinator.ExportRawAssetsAsync(
                selectedHosts: selected,
                selectSingleSaveFile: (_, defaultFileName) =>
                {
                    using SaveFileDialog saveFileDialog = new SaveFileDialog() { FileName = defaultFileName };
                    return saveFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                        ? (true, saveFileDialog.FileName)
                        : (false, (string)null);
                },
                selectOutputFolder: _ =>
                {
                    using FolderBrowserDialog folderBrowserDialog = new FolderBrowserDialog();
                    return folderBrowserDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                        ? (true, folderBrowserDialog.SelectedPath)
                        : (false, (string)null);
                },
                showError: message => MessageBox.Show(ModalOwnerResolver.Resolve(this), message),
                showWarnings: warnings => MessageBox.Show(ModalOwnerResolver.Resolve(this), string.Join("\n", warnings), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning));
        }, requireArchive: true);
    }
}
