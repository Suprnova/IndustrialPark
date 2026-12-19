using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveEditor
{
    private async void importTexturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (asyncOperationHost.IsRunning || !CanContinueAsyncOperation(requireArchive: true))
            return;

        Archive targetArchive = archive;
        await asyncOperationHost.RunGuardedAsync(async () =>
        {
            var (records, overwrite) = await ImportTextures.GetAssetsAsync(targetArchive.Game, targetArchive.Platform, this);

            if (records != null && CanContinueAsyncOperation(targetArchive))
            {
                var (hosts, layerIndex, newLayerCreated) = ArchiveEditorLayerAndImportHelper.ExecuteTextureImport(
                    targetArchive.AutoLayers,
                    SelectedLayerIndex,
                    targetArchive.LayerCount,
                    targetArchive.GetLayerTypeGeneric,
                    targetArchive.CreateNewTextureLayer,
                    BeginTransactionScope,
                    targetLayerIndex => targetArchive.ImportAssetHosts(records, targetLayerIndex, overwrite),
                    PopulateLayerComboBox,
                    () => comboBoxLayers.Items.Count,
                    targetLayerIndex => comboBoxLayers.Items[targetLayerIndex] = targetArchive.LayerToString(targetLayerIndex));

                if (!CanContinueAsyncOperation(targetArchive))
                    return;

                if (!targetArchive.AutoLayers &&
                    ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                        targetArchive.AutoLayers,
                        layerIndex,
                        comboBoxLayers.Items.Count,
                        out int safeLayerIndex))
                {
                    refreshCoordinator.RequestedLayerIndex = safeLayerIndex;
                    SelectedLayerIndex = safeLayerIndex;
                }

                OnEditorUpdate(EditorUpdateKind.WorkspaceUi);
                SetSelectedHosts(hosts);
                refreshCoordinator.SkipNextSelectionRefresh = hosts.Count != 0;
                if (newLayerCreated && CanContinueAsyncOperation(targetArchive))
                    MessageBox.Show("Since your previously selected layer was not a texture layer, a new texture layer was created for the imported textures.", "New Layer Created", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }, operationName: "Import Textures");
    }

    private async void exportAllTexturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Export All Textures", async () =>
        {
            if (!TryPromptWithArchiveGuard(
                    _ =>
                    {
                        using var saveFileDialog = new FolderBrowserDialog();
                        return saveFileDialog.ShowDialog(this) == DialogResult.OK
                            ? (true, saveFileDialog.SelectedPath)
                            : (false, (string)null);
                    },
                    out Archive targetArchive,
                    out string outputFolder))
                return;

            TexturePngExportSnapshot textureSnapshot = TextureConverter.CapturePngExportSnapshot(
                targetArchive.Assets.OfType<AssetRWTX>());

            AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
                "Export All Textures",
                (progress, ct) =>
                {
                    TextureConverter.ExportTexturesAsPng(textureSnapshot, outputFolder, progress, ct);
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Create(0, textureSnapshot.Count, "Exporting textures..."));

            if (!CanContinueAsyncOperation(targetArchive))
                return;

            if (outcome.Error != null)
                MessageBox.Show($"Error exporting textures: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else if (outcome.Succeeded && textureSnapshot.Warnings.Count > 0)
                MessageBox.Show(string.Join("\n", textureSnapshot.Warnings), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }, requireArchive: true);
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
        await RunGuardedAsyncHandlerAsync("Export All (Wav)", async () =>
        {
            if (!TryPromptWithArchiveGuard(
                    currentArchive =>
                    {
                        if (!currentArchive.ContainsAssetWithType(AssetType.Sound) && !currentArchive.ContainsAssetWithType(AssetType.StreamingSound))
                            return (false, (string)null);

                        using var saveFileDialog = new FolderBrowserDialog();
                        return saveFileDialog.ShowDialog(this) == DialogResult.OK
                            ? (true, saveFileDialog.SelectedPath)
                            : (false, (string)null);
                    },
                    confirmStep: (_, _) => SoundService.ConfirmVgmstreamToolsOnUiThread(),
                    out Archive targetArchive,
                    out string outputFolder))
                return;

            var soundsToExport = targetArchive.Assets
                .OfType<AssetSound>()
                .Select(asset => (asset.assetID, asset.assetName, Data: targetArchive.GetSoundData(asset.assetID, asset.Data)))
                .ToList();

            var errors = new List<string>();
            AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
                "Export All (Wav)",
                async (progress, ct) =>
                {
                    for (int i = 0; i < soundsToExport.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();

                        var item = soundsToExport[i];
                        progress.Report(OperationProgress.Create(i, soundsToExport.Count, item.assetName));

                        try
                        {
                            await SoundUtility_vgmstream.ExportToFileAsync(
                                item.Data,
                                Path.Combine(outputFolder, item.assetName + ".wav"),
                                progress,
                                ct).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"Unable to export [{item.assetID:X8}] {item.assetName}: {ex.Message}");
                        }

                        progress.Report(OperationProgress.Create(i + 1, soundsToExport.Count, item.assetName));
                    }
                },
                cancellable: true,
                initialProgress: OperationProgress.Create(0, soundsToExport.Count, "Exporting sounds..."));

            if (!CanContinueAsyncOperation(targetArchive))
                return;

            if (outcome.Error != null)
                MessageBox.Show($"Error exporting sounds: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else if (outcome.Succeeded && errors.Count > 0)
                MessageBox.Show(string.Join("\n", errors), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }, requireArchive: true);
    }

    private async void exportAllRawToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Export All (Raw)", async () =>
        {
            if (!TryPromptWithArchiveGuard(
                    currentArchive =>
                    {
                        if (!currentArchive.ContainsAssetWithType(AssetType.Sound) && !currentArchive.ContainsAssetWithType(AssetType.StreamingSound))
                            return (false, (string)null);

                        using var saveFileDialog = new FolderBrowserDialog();
                        return saveFileDialog.ShowDialog(this) == DialogResult.OK
                            ? (true, saveFileDialog.SelectedPath)
                            : (false, (string)null);
                    },
                    out Archive targetArchive,
                    out string outputFolder))
                return;

            Platform platform = targetArchive.Platform;
            var soundsToExport = targetArchive.Assets
                .OfType<AssetWithData>()
                .Where(asset => asset.assetType == AssetType.Sound || asset.assetType == AssetType.StreamingSound)
                .Select(asset => (
                    DisplayName: asset.ToString(),
                    FileName: ArchiveEditorMenuStateCoordinator.ResolveRawSoundExportFileName(asset.assetName, platform, asset.game),
                    Data: targetArchive.GetSoundData(asset.assetID, asset.Data)))
                .ToList();

            var errors = new List<string>();
            AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
                "Export All (Raw)",
                (progress, ct) =>
                {
                    for (int i = 0; i < soundsToExport.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var item = soundsToExport[i];
                        progress.Report(OperationProgress.Create(i, soundsToExport.Count, item.FileName));
                        try
                        {
                            File.WriteAllBytes(Path.Combine(outputFolder, item.FileName), item.Data);
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"Unable to export {item.DisplayName}: {ex.Message}");
                        }
                        progress.Report(OperationProgress.Create(i + 1, soundsToExport.Count, item.FileName));
                    }
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Create(0, soundsToExport.Count, "Exporting raw sounds..."));

            if (!CanContinueAsyncOperation(targetArchive))
                return;

            if (outcome.Error != null)
                MessageBox.Show($"Error exporting raw sounds: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else if (errors.Count > 0)
                MessageBox.Show(string.Join("\n", errors), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }, requireArchive: true);
    }

    private async Task ImportTXDAsync()
    {
        if (!TryPromptWithArchiveGuard(
                _ =>
                {
                    using OpenFileDialog openTXD = new OpenFileDialog() { Filter = "TXD archives|*.txd" };
                    return openTXD.ShowDialog(this) == DialogResult.OK
                        ? (true, openTXD.FileName)
                        : (false, (string)null);
                },
                out Archive targetArchive,
                out string fileName))
            return;

        GameVersion game = targetArchive.Game;
        AsyncOperationOutcome<List<AssetRWTX>> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Import TXD",
            (_, _) => Task.FromResult(TextureConverter.ImportTXD(fileName, game)),
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate($"Importing {Path.GetFileName(fileName)}..."));

        if (!outcome.Executed || outcome.Canceled || !CanContinueAsyncOperation(targetArchive))
            return;

        if (outcome.Error != null)
        {
            MessageBox.Show($"Error importing TXD: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (outcome.Result == null)
            return;

        try
        {
            List<AssetHost> hosts;
            using (BeginTransactionScope())
            {
                hosts = targetArchive.AddMultipleAssetHosts(
                    outcome.Result.Select(asset => Archive.CreateAssetHostForStorage(asset, targetArchive.Game, targetArchive.Platform, targetArchive.FormatProfile)),
                    SelectedLayerIndex,
                    true);
            }

            if (hosts.Count > 0 && CanContinueAsyncOperation(targetArchive))
            {
                if (!targetArchive.AutoLayers)
                {
                    int targetLayerIndex = targetArchive.GetLayerFromAssetID(hosts[0].AssetID);
                    if (targetLayerIndex < 0)
                        targetLayerIndex = SelectedLayerIndex >= 0 ? SelectedLayerIndex : 0;

                    if (ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                        targetArchive.AutoLayers,
                        targetLayerIndex,
                        targetArchive.LayerCount,
                        out int safeLayerIndex))
                    {
                        refreshCoordinator.RequestedLayerIndex = safeLayerIndex;
                    }
                }

                refreshCoordinator.RequestSelection(hosts.Select(host => host.AssetID));
                OnEditorUpdate(EditorUpdateKind.WorkspaceUi);
            }
        }
        catch (Exception ex)
        {
            if (CanContinueAsyncOperation(targetArchive))
                MessageBox.Show($"Error importing TXD: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task ExportTXDAsync()
    {
        if (!TryPromptWithArchiveGuard(
                _ =>
                {
                    using SaveFileDialog saveTXD = new SaveFileDialog() { Filter = "TXD archives|*.txd" };
                    return saveTXD.ShowDialog(this) == DialogResult.OK
                        ? (true, saveTXD.FileName)
                        : (false, (string)null);
                },
                out Archive targetArchive,
                out string fileName))
            return;

        TextureTxdExportSnapshot txdSnapshot = TextureConverter.CaptureTxdExportSnapshot(
            targetArchive.Assets.OfType<AssetRWTX>());
        var promptCollector = new CollectingPromptService();

        AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Export TXD",
            (_, _) =>
            {
                TextureConverter.ExportTXD(txdSnapshot, fileName, promptCollector);
                return Task.CompletedTask;
            },
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate($"Exporting {Path.GetFileName(fileName)}..."));

        if (!CanContinueAsyncOperation(targetArchive))
            return;

        if (outcome.Error != null)
            MessageBox.Show($"Error exporting TXD: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        else if (promptCollector.Messages.Count > 0)
            MessageBox.Show(string.Join("\n", promptCollector.Messages), "Export TXD Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private async Task ImportSoundsAsync(bool raw, AssetType assetType)
    {
        if (!TryPromptWithArchiveGuard(
                _ =>
                {
                    using OpenFileDialog openFile = new OpenFileDialog()
                    {
                        Filter = "Audio files|*",
                        Multiselect = true
                    };
                    return openFile.ShowDialog(this) == DialogResult.OK
                        ? (true, openFile.FileNames)
                        : (false, (string[])null);
                },
                confirmStep: (currentArchive, _) => raw || SoundService.ConfirmRequiredEncodeToolsOnUiThread(currentArchive.Game, currentArchive.Platform),
                out Archive targetArchive,
                out string[] fileNames))
            return;

        GameVersion game = targetArchive.Game;
        Platform platform = targetArchive.Platform;
        bool overwrite = overwriteSoundsOnImportToolStripMenuItem.Checked;

        AsyncOperationOutcome<List<AssetSound>> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Import Sounds",
            (progress, ct) => SoundService.CreateSoundsAsync(game, platform, assetType, raw, fileNames, progress, ct),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, fileNames.Length, "Importing sounds..."));

        if (!CanContinueAsyncOperation(targetArchive))
            return;

        if (outcome.Error != null)
        {
            MessageBox.Show($"Error importing sounds: {outcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (outcome.Succeeded && CanContinueAsyncOperation(targetArchive))
        {
            try
            {
                List<AssetHost> hosts;
                using (BeginTransactionScope())
                {
                    hosts = targetArchive.ImportSoundHosts(outcome.Result, overwrite);
                }

                if (hosts.Count > 0 && CanContinueAsyncOperation(targetArchive))
                {
                    OnEditorUpdate(EditorUpdateKind.WorkspaceUi);
                    if (!targetArchive.AutoLayers)
                    {
                        int sramLayerIndex = targetArchive.GetOrCreateLayerOfType(LayerType.SRAM);
                        if (comboBoxLayers.Items.Count != targetArchive.LayerCount)
                            PopulateLayerComboBox();
                        if (ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                            targetArchive.AutoLayers,
                            sramLayerIndex,
                            comboBoxLayers.Items.Count,
                            out int safeLayerIndex))
                        {
                            refreshCoordinator.RequestedLayerIndex = safeLayerIndex;
                            SelectedLayerIndex = safeLayerIndex;
                        }
                    }
                    SetSelectedHosts(hosts);
                    refreshCoordinator.SkipNextSelectionRefresh = true;
                }
            }
            catch (Exception ex)
            {
                if (CanContinueAsyncOperation(targetArchive))
                    MessageBox.Show($"Error importing sounds: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    internal sealed record RawAssetExportItem(string FileName, byte[] Data, string CaptureError = null);

    internal static List<RawAssetExportItem> CaptureRawAssetExportSnapshot(
        IEnumerable<AssetHost> hosts,
        GameVersion game,
        Platform platform)
    {
        var items = new List<RawAssetExportItem>();
        foreach (var host in hosts)
        {
            string fileName = ArchiveEditorMenuStateCoordinator.ResolveRawAssetExportFileName(host.AssetName, host.AssetFileName);
            try
            {
                byte[] raw = host.ToAssetRecord(game, platform).Data;
                byte[] detached = raw != null ? (byte[])raw.Clone() : [];
                items.Add(new RawAssetExportItem(fileName, detached));
            }
            catch (Exception ex)
            {
                items.Add(new RawAssetExportItem(fileName, null, $"Unable to export {fileName}: {ex.Message}"));
            }
        }
        return items;
    }

    internal static List<string> ExportRawAssetSnapshot(
        IReadOnlyList<RawAssetExportItem> exportItems,
        string outputFolder,
        IProgress<OperationProgress> progress = null,
        System.Threading.CancellationToken cancellationToken = default)
    {
        var errors = new List<string>();
        for (int i = 0; i < exportItems.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = exportItems[i];
            progress?.Report(OperationProgress.Create(i, exportItems.Count, item.FileName));
            if (item.CaptureError != null)
            {
                errors.Add(item.CaptureError);
            }
            else
            {
                try
                {
                    File.WriteAllBytes(Path.Combine(outputFolder, item.FileName), item.Data ?? []);
                }
                catch (Exception ex)
                {
                    errors.Add($"Unable to export {item.FileName}: {ex.Message}");
                }
            }
            progress?.Report(OperationProgress.Create(i + 1, exportItems.Count, item.FileName));
        }
        return errors;
    }

    private async void buttonExportRaw_Click(object sender, EventArgs e)
    {
        await RunGuardedAsyncHandlerAsync("Export Raw Assets", async () =>
        {
            if (listViewAssets.SelectedItems.Count == 0)
                return;

            var selected = selectionManager.SelectedHosts.ToList();
            if (selected.Count == 0)
                return;

            if (selected.Count == 1)
            {
                var host = selected[0];
                var assetFileName = ArchiveEditorMenuStateCoordinator.ResolveRawAssetExportFileName(host.AssetName, host.AssetFileName);

                if (!TryPromptWithArchiveGuard(
                        _ =>
                        {
                            using SaveFileDialog saveFileDialog = new SaveFileDialog()
                            {
                                FileName = assetFileName
                            };
                            return saveFileDialog.ShowDialog(this) == DialogResult.OK
                                ? (true, saveFileDialog.FileName)
                                : (false, (string)null);
                        },
                        out Archive targetArchive,
                        out string targetFileName))
                    return;

                GameVersion game = targetArchive.Game;
                Platform platform = targetArchive.Platform;
                byte[] detachedData;
                try
                {
                    byte[] raw = host.ToAssetRecord(game, platform).Data;
                    detachedData = raw != null ? (byte[])raw.Clone() : [];
                }
                catch (Exception ex)
                {
                    if (CanContinueAsyncOperation(targetArchive))
                        MessageBox.Show("Unable to export asset raw data: " + ex.Message);
                    return;
                }

                AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
                    "Export Raw Asset",
                    (_, _) =>
                    {
                        File.WriteAllBytes(targetFileName, detachedData);
                        return Task.CompletedTask;
                    },
                    cancellable: false,
                    initialProgress: OperationProgress.Indeterminate($"Exporting {assetFileName}..."));

                if (outcome.Error != null && CanContinueAsyncOperation(targetArchive))
                    MessageBox.Show("Unable to export asset raw data: " + outcome.Error.Message);
            }
            else
            {
                if (!TryPromptWithArchiveGuard(
                        _ =>
                        {
                            using FolderBrowserDialog folderBrowserDialog = new FolderBrowserDialog();
                            return folderBrowserDialog.ShowDialog(this) == DialogResult.OK
                                ? (true, folderBrowserDialog.SelectedPath)
                                : (false, (string)null);
                        },
                        out Archive targetArchive,
                        out string outputFolder))
                    return;

                GameVersion game = targetArchive.Game;
                Platform platform = targetArchive.Platform;
                List<RawAssetExportItem> exportItems = CaptureRawAssetExportSnapshot(selected, game, platform);

                AsyncOperationOutcome<List<string>> outcome = await asyncOperationHost.RunWithProgressAsync(
                    "Export Raw Assets",
                    (progress, ct) => Task.FromResult(ExportRawAssetSnapshot(exportItems, outputFolder, progress, ct)),
                    cancellable: true,
                    initialProgress: OperationProgress.Create(0, exportItems.Count, "Exporting raw assets..."));

                if (!CanContinueAsyncOperation(targetArchive))
                    return;

                if (outcome.Error != null)
                    MessageBox.Show("Unable to export asset raw data: " + outcome.Error.Message);
                else if (outcome.Succeeded && outcome.Result is { Count: > 0 })
                    MessageBox.Show(string.Join("\n", outcome.Result), "Export Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }, requireArchive: true);
    }
}
