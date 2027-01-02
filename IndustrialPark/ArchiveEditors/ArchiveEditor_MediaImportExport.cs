using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    private sealed class MediaEditorHost(ArchiveEditor editor) : IArchiveMediaEditorHost
    {
        public IDisposable BeginTransactionScope() => editor.BeginTransactionScope();
        public int SelectedLayerIndex => editor.SelectedLayerIndex;
        public int LayerComboItemCount => editor.comboBoxLayers.Items.Count;
        public void PopulateLayerComboBox() => editor.PopulateLayerComboBox();
        public void UpdateLayerLabel(int layerIndex, string label) => editor.comboBoxLayers.Items[layerIndex] = label;
        public void SetRequestedLayerIndex(int layerIndex) => editor.refreshCoordinator.RequestedLayerIndex = layerIndex;
        public void SetRequestedAndSelectedLayerIndex(int layerIndex)
        {
            editor.refreshCoordinator.RequestedLayerIndex = layerIndex;
            editor.SelectedLayerIndex = layerIndex;
        }
        public void RequestSelection(IEnumerable<uint> assetIds) => editor.refreshCoordinator.RequestSelection(assetIds);
        public void SetSelectedHosts(List<AssetHost> hosts) => editor.SetSelectedHosts(hosts);
        public void SetSkipNextSelectionRefresh(bool skip) => editor.refreshCoordinator.SkipNextSelectionRefresh = skip;
        public void OnEditorUpdate(EditorUpdateKind updateKind) => editor.OnEditorUpdate(updateKind);
        public void ShowNewLayerCreatedNotice() =>
            MessageBox.Show(
                ModalOwnerResolver.Resolve(editor),
                "Since your previously selected layer was not a texture layer, a new texture layer was created for the imported textures.",
                "New Layer Created",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        public void ShowError(string message, string title = "Error")
        {
            if (title == null)
                MessageBox.Show(ModalOwnerResolver.Resolve(editor), message);
            else
                MessageBox.Show(ModalOwnerResolver.Resolve(editor), message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        public void ShowWarnings(string title, IReadOnlyList<string> warnings) =>
            MessageBox.Show(ModalOwnerResolver.Resolve(editor), string.Join("\n", warnings), title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private async void importTexturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Import Textures", () =>
            textureTransferCoordinator.ImportTexturesAsync(
                getAssetsAsync: (targetArchive, ct) => ImportTextures.GetAssetsAsync(
                    targetArchive.Game,
                    targetArchive.Platform,
                    this,
                    ct,
                    canShowUi: () => CanContinueAsyncOperation(targetArchive))),
            requireArchive: true);
    }

    private async void exportAllTexturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Export All Textures", () =>
            textureTransferCoordinator.ExportAllTexturesAsync(
                selectOutputFolder: _ =>
                {
                    using var saveFileDialog = new FolderBrowserDialog();
                    return saveFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                        ? (true, saveFileDialog.SelectedPath)
                        : (false, (string)null);
                }),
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
            soundTransferCoordinator.ExportAllSoundsWavAsync(
                selectOutputFolder: currentArchive =>
                {
                    if (!currentArchive.ContainsAssetWithType(AssetType.Sound) && !currentArchive.ContainsAssetWithType(AssetType.StreamingSound))
                        return (false, (string)null);

                    using var saveFileDialog = new FolderBrowserDialog();
                    return saveFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                        ? (true, saveFileDialog.SelectedPath)
                        : (false, (string)null);
                },
                confirmVgmstream: (_, _) => SoundService.ConfirmVgmstreamToolsOnUiThread()),
            requireArchive: true);
    }

    private async void exportAllRawToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Export All (Raw)", () =>
            soundTransferCoordinator.ExportAllSoundsRawAsync(
                selectOutputFolder: currentArchive =>
                {
                    if (!currentArchive.ContainsAssetWithType(AssetType.Sound) && !currentArchive.ContainsAssetWithType(AssetType.StreamingSound))
                        return (false, (string)null);

                    using var saveFileDialog = new FolderBrowserDialog();
                    return saveFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                        ? (true, saveFileDialog.SelectedPath)
                        : (false, (string)null);
                }),
            requireArchive: true);
    }

    private Task ImportTXDAsync() =>
        textureTransferCoordinator.ImportTxdAsync(
            selectTxdFile: _ =>
            {
                using OpenFileDialog openTXD = new OpenFileDialog() { Filter = "TXD archives|*.txd" };
                return openTXD.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                    ? (true, openTXD.FileName)
                    : (false, (string)null);
            });

    private Task ExportTXDAsync() =>
        textureTransferCoordinator.ExportTxdAsync(
            selectOutputFile: _ =>
            {
                using SaveFileDialog saveTXD = new SaveFileDialog() { Filter = "TXD archives|*.txd" };
                return saveTXD.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK
                    ? (true, saveTXD.FileName)
                    : (false, (string)null);
            });

    private Task ImportSoundsAsync(bool raw, AssetType assetType) =>
        soundTransferCoordinator.ImportSoundsAsync(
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
            getOverwrite: () => overwriteSoundsOnImportToolStripMenuItem.Checked);

    private async void buttonExportRaw_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Export Raw Assets", async () =>
        {
            if (listViewAssets.SelectedRowCount == 0)
                return;

            var selected = selectionManager.SelectedHosts.ToList();
            if (selected.Count == 0)
                return;

            await rawAssetExportCoordinator.ExportRawAssetsAsync(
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
                });
        }, requireArchive: true);
    }
}
