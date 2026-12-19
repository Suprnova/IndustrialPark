using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors;

public sealed partial class ArchiveMediaTransferCoordinator
{
    public async Task<bool> ImportSoundsAsync(
        bool raw,
        AssetType assetType,
        Func<Archive, (bool Confirmed, string[] FileNames)> selectSoundFiles,
        Func<Archive, string[], bool> confirmTools,
        Func<bool> getOverwrite,
        Func<int> getLayerComboItemCount,
        Action populateLayerComboBox,
        Action<int> setRequestedAndSelectedLayerIndex,
        Action<EditorUpdateKind> onEditorUpdate,
        Action<List<AssetHost>> setSelectedHosts,
        Action<bool> setSkipNextSelectionRefresh,
        Action<string> showError,
        Func<GameVersion, Platform, AssetType, bool, string[], IProgress<OperationProgress>, CancellationToken, Task<List<AssetSound>>> createSoundsAsync = null)
    {
        ArgumentNullException.ThrowIfNull(selectSoundFiles);
        ArgumentNullException.ThrowIfNull(getOverwrite);

        if (!TryPromptWithGuard(selectSoundFiles, confirmTools, out Archive targetArchive, out string[] fileNames))
            return false;

        createSoundsAsync ??= SoundService.CreateSoundsAsync;
        GameVersion game = targetArchive.Game;
        Platform platform = targetArchive.Platform;
        bool overwrite = getOverwrite();

        AsyncOperationOutcome<List<AssetSound>> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Import Sounds",
            (progress, ct) => createSoundsAsync(game, platform, assetType, raw, fileNames, progress, ct),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, fileNames.Length, "Importing sounds..."));

        if (!CanContinue(targetArchive))
            return false;

        if (outcome.Error != null)
        {
            showError?.Invoke($"Error importing sounds: {outcome.Error.Message}");
            return false;
        }

        if (!outcome.Succeeded || !CanContinue(targetArchive))
            return false;

        try
        {
            List<AssetHost> hosts;
            using (beginTransactionScope())
            {
                hosts = targetArchive.ImportSoundHosts(outcome.Result, overwrite);
            }

            if (hosts.Count > 0 && CanContinue(targetArchive))
            {
                onEditorUpdate?.Invoke(EditorUpdateKind.WorkspaceUi);
                if (!targetArchive.AutoLayers)
                {
                    int sramLayerIndex = targetArchive.GetOrCreateLayerOfType(LayerType.SRAM);
                    if ((getLayerComboItemCount?.Invoke() ?? 0) != targetArchive.LayerCount)
                        populateLayerComboBox?.Invoke();
                    if (ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                        targetArchive.AutoLayers,
                        sramLayerIndex,
                        getLayerComboItemCount?.Invoke() ?? 0,
                        out int safeLayerIndex))
                    {
                        setRequestedAndSelectedLayerIndex?.Invoke(safeLayerIndex);
                    }
                }
                setSelectedHosts?.Invoke(hosts);
                setSkipNextSelectionRefresh?.Invoke(true);
            }
            return true;
        }
        catch (Exception ex)
        {
            if (CanContinue(targetArchive))
                showError?.Invoke($"Error importing sounds: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> ExportAllSoundsWavAsync(
        Func<Archive, (bool Confirmed, string Folder)> selectOutputFolder,
        Func<Archive, string, bool> confirmVgmstream,
        Action<string> showError,
        Action<IReadOnlyList<string>> showWarnings,
        Func<byte[], string, IProgress<OperationProgress>, CancellationToken, Task> exportSoundToWavAsync = null)
    {
        ArgumentNullException.ThrowIfNull(selectOutputFolder);

        if (!TryPromptWithGuard(selectOutputFolder, confirmVgmstream, out Archive targetArchive, out string outputFolder))
            return false;

        exportSoundToWavAsync ??= SoundUtility_vgmstream.ExportToFileAsync;

        var soundsToExport = targetArchive.Assets
            .OfType<AssetSound>()
            .Select(asset => (asset.assetID, asset.assetName, Data: targetArchive.GetSoundData(asset.assetID, asset.Data)))
            .ToList();

        var errors = new List<string>();
        var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                        string destinationPath = ExportPathSanitizer.CombineSafeUniquePath(
                            outputFolder,
                            item.assetName,
                            usedFileNames,
                            ".wav");
                        await exportSoundToWavAsync(
                            item.Data,
                            destinationPath,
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

        if (!CanContinue(targetArchive))
            return false;

        if (outcome.Error != null)
        {
            showError?.Invoke($"Error exporting sounds: {outcome.Error.Message}");
            return false;
        }

        if (outcome.Succeeded && errors.Count > 0)
            showWarnings?.Invoke(errors);

        return outcome.Succeeded;
    }

    public async Task<bool> ExportAllSoundsRawAsync(
        Func<Archive, (bool Confirmed, string Folder)> selectOutputFolder,
        Action<string> showError,
        Action<IReadOnlyList<string>> showWarnings,
        Action<string, byte[]> writeBytes = null)
    {
        ArgumentNullException.ThrowIfNull(selectOutputFolder);

        if (!TryPromptWithGuard(selectOutputFolder, out Archive targetArchive, out string outputFolder))
            return false;

        writeBytes ??= File.WriteAllBytes;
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
        var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                        string destinationPath = ExportPathSanitizer.CombineSafeUniquePath(outputFolder, item.FileName, usedFileNames);
                        writeBytes(destinationPath, item.Data);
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

        if (!CanContinue(targetArchive))
            return false;

        if (outcome.Error != null)
        {
            showError?.Invoke($"Error exporting raw sounds: {outcome.Error.Message}");
            return false;
        }

        if (errors.Count > 0)
            showWarnings?.Invoke(errors);

        return outcome.Succeeded;
    }
}
