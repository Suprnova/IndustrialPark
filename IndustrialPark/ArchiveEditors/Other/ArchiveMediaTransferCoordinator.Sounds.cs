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

    internal readonly record struct SoundWavExportItem(
        uint AssetId,
        AssetType AssetType,
        string AssetName,
        byte[] Payload);

    internal sealed class SoundWavExportSnapshot(
        IReadOnlyList<SoundWavExportItem> items,
        SoundHeaderIndex headerIndex)
    {
        public IReadOnlyList<SoundWavExportItem> Items { get; } = items;
        public SoundHeaderIndex HeaderIndex { get; } = headerIndex;
    }

    internal readonly record struct SoundRawExportItem(
        uint AssetId,
        AssetType AssetType,
        string DisplayName,
        string FileName,
        byte[] Payload);

    internal sealed class SoundRawExportSnapshot(
        IReadOnlyList<SoundRawExportItem> items,
        SoundHeaderIndex headerIndex)
    {
        public IReadOnlyList<SoundRawExportItem> Items { get; } = items;
        public SoundHeaderIndex HeaderIndex { get; } = headerIndex;
    }

    internal static SoundWavExportSnapshot CaptureSoundWavExportSnapshot(Archive targetArchive)
    {
        ArgumentNullException.ThrowIfNull(targetArchive);

        var items = new List<SoundWavExportItem>();
        foreach (Asset asset in targetArchive.Assets)
        {
            if (asset is AssetSound sound)
                items.Add(new SoundWavExportItem(sound.assetID, sound.assetType, sound.assetName, sound.Data));
        }

        SoundHeaderIndex headerIndex = items.Count > 0
            ? targetArchive.SoundManager.CreateHeaderIndex()
            : SoundHeaderIndex.Empty;

        return new SoundWavExportSnapshot(items, headerIndex);
    }

    internal static SoundRawExportSnapshot CaptureSoundRawExportSnapshot(Archive targetArchive)
    {
        ArgumentNullException.ThrowIfNull(targetArchive);

        Platform platform = targetArchive.Platform;
        var items = new List<SoundRawExportItem>();
        foreach (Asset asset in targetArchive.Assets)
        {
            if (asset is AssetWithData dataAsset &&
                (dataAsset.assetType == AssetType.Sound || dataAsset.assetType == AssetType.StreamingSound))
            {
                items.Add(new SoundRawExportItem(
                    dataAsset.assetID,
                    dataAsset.assetType,
                    dataAsset.ToString(),
                    ArchiveEditorMenuStateCoordinator.ResolveRawSoundExportFileName(dataAsset.assetName, platform, dataAsset.game),
                    dataAsset.Data));
            }
        }

        SoundHeaderIndex headerIndex = items.Count > 0
            ? targetArchive.SoundManager.CreateHeaderIndex()
            : SoundHeaderIndex.Empty;

        return new SoundRawExportSnapshot(items, headerIndex);
    }

    internal static async Task<List<string>> ExportSoundWavSnapshotAsync(
        SoundWavExportSnapshot snapshot,
        string outputFolder,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default,
        Func<byte[], string, IProgress<OperationProgress>, CancellationToken, Task> exportSoundToWavAsync = null,
        List<string> errors = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        exportSoundToWavAsync ??= SoundUtility_vgmstream.ExportToFileAsync;
        errors ??= [];
        var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < snapshot.Items.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = snapshot.Items[i];
            progress?.Report(OperationProgress.Create(i, snapshot.Items.Count, item.AssetName));

            try
            {
                byte[] soundData = snapshot.HeaderIndex.GetCompleteSoundData(item.AssetId, item.AssetType, item.Payload);
                string destinationPath = ExportPathSanitizer.CombineSafeUniquePath(
                    outputFolder,
                    item.AssetName,
                    usedFileNames,
                    ".wav");
                await exportSoundToWavAsync(
                    soundData,
                    destinationPath,
                    progress,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add($"Unable to export [{item.AssetId:X8}] {item.AssetName}: {ex.Message}");
            }

            progress?.Report(OperationProgress.Create(i + 1, snapshot.Items.Count, item.AssetName));
        }

        return errors;
    }

    internal static List<string> ExportSoundRawSnapshot(
        SoundRawExportSnapshot snapshot,
        string outputFolder,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default,
        Action<string, byte[]> writeBytes = null,
        List<string> errors = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        writeBytes ??= File.WriteAllBytes;
        errors ??= [];
        var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < snapshot.Items.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = snapshot.Items[i];
            progress?.Report(OperationProgress.Create(i, snapshot.Items.Count, item.FileName));

            try
            {
                byte[] soundData = snapshot.HeaderIndex.GetCompleteSoundData(item.AssetId, item.AssetType, item.Payload);
                string destinationPath = ExportPathSanitizer.CombineSafeUniquePath(outputFolder, item.FileName, usedFileNames);
                writeBytes(destinationPath, soundData);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add($"Unable to export {item.DisplayName}: {ex.Message}");
            }

            progress?.Report(OperationProgress.Create(i + 1, snapshot.Items.Count, item.FileName));
        }

        return errors;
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

        SoundWavExportSnapshot snapshot = CaptureSoundWavExportSnapshot(targetArchive);

        var errors = new List<string>();
        AsyncOperationOutcome<List<string>> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Export All (Wav)",
            (progress, ct) => ExportSoundWavSnapshotAsync(snapshot, outputFolder, progress, ct, exportSoundToWavAsync, errors),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, snapshot.Items.Count, "Exporting sounds..."));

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
        SoundRawExportSnapshot snapshot = CaptureSoundRawExportSnapshot(targetArchive);

        var errors = new List<string>();
        AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Export All (Raw)",
            (progress, ct) =>
            {
                ExportSoundRawSnapshot(snapshot, outputFolder, progress, ct, writeBytes, errors);
                return Task.CompletedTask;
            },
            cancellable: true,
            initialProgress: OperationProgress.Create(0, snapshot.Items.Count, "Exporting raw sounds..."));

        if (!CanContinue(targetArchive))
            return false;

        if (outcome.Error != null)
        {
            showError?.Invoke($"Error exporting raw sounds: {outcome.Error.Message}");
            return false;
        }

        if (outcome.Succeeded && errors.Count > 0)
            showWarnings?.Invoke(errors);

        return outcome.Succeeded;
    }
}
