using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark.Other;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed class ArchiveSoundTransferCoordinator
{
    private readonly ArchiveMediaTransferGuard guard;
    private readonly IArchiveMediaEditorHost editorHost;
    private readonly ISoundTransferBackend backend;

    public ArchiveSoundTransferCoordinator(
        ArchiveMediaTransferGuard guard,
        IArchiveMediaEditorHost editorHost,
        ISoundTransferBackend backend = null)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(editorHost);

        this.guard = guard;
        this.editorHost = editorHost;
        this.backend = backend ?? SoundServiceTransferBackend.Instance;
    }

    public async Task<bool> ImportSoundsAsync(
        bool raw,
        AssetType assetType,
        Func<Archive, (bool Confirmed, string[] FileNames)> selectSoundFiles,
        Func<Archive, string[], bool> confirmTools,
        Func<bool> getOverwrite)
    {
        ArgumentNullException.ThrowIfNull(selectSoundFiles);
        ArgumentNullException.ThrowIfNull(getOverwrite);

        if (!guard.TryPromptWithGuard(selectSoundFiles, confirmTools, out Archive targetArchive, out string[] fileNames))
            return false;

        var request = new SoundImportRequest(targetArchive.Game, targetArchive.Platform, assetType, raw, fileNames);
        bool overwrite = getOverwrite();

        AsyncOperationOutcome<List<AssetSound>> outcome = await guard.AsyncOperationHost.RunWithProgressAsync(
            "Import Sounds",
            (progress, ct) => backend.CreateSoundsAsync(request, progress, ct),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, fileNames.Length, "Importing sounds..."));

        if (!guard.TryCompleteOutcome(
                targetArchive,
                outcome,
                "Error importing sounds: ",
                message => editorHost.ShowError(message),
                out List<AssetSound> createdSounds))
        {
            return false;
        }

        try
        {
            List<AssetHost> hosts;
            using (editorHost.BeginTransactionScope())
            {
                hosts = targetArchive.ImportSoundHosts(createdSounds, overwrite);
            }

            if (hosts.Count > 0 && guard.CanContinue(targetArchive))
            {
                editorHost.OnEditorUpdate(EditorUpdateKind.WorkspaceUi);
                if (!targetArchive.AutoLayers)
                {
                    int sramLayerIndex = targetArchive.GetOrCreateLayerOfType(LayerType.SRAM);
                    if (editorHost.LayerComboItemCount != targetArchive.LayerCount)
                        editorHost.PopulateLayerComboBox();
                    if (ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                        targetArchive.AutoLayers,
                        sramLayerIndex,
                        editorHost.LayerComboItemCount,
                        out int safeLayerIndex))
                    {
                        editorHost.SetRequestedAndSelectedLayerIndex(safeLayerIndex);
                    }
                }
                editorHost.SetSelectedHosts(hosts);
                editorHost.SetSkipNextSelectionRefresh(true);
            }
            return true;
        }
        catch (Exception ex)
        {
            if (guard.CanContinue(targetArchive))
                editorHost.ShowError($"Error importing sounds: {ex.Message}");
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
        ISoundTransferBackend backend = null,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        ISoundTransferBackend transferBackend = backend ?? SoundServiceTransferBackend.Instance;
        var errors = new List<string>();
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
                await transferBackend.ExportSoundToWavAsync(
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
        ISoundTransferBackend backend = null,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        ISoundTransferBackend transferBackend = backend ?? SoundServiceTransferBackend.Instance;
        var errors = new List<string>();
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
                transferBackend.WriteRawSoundBytes(destinationPath, soundData);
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
        Func<Archive, string, bool> confirmVgmstream)
    {
        ArgumentNullException.ThrowIfNull(selectOutputFolder);

        if (!guard.TryPromptWithGuard(selectOutputFolder, confirmVgmstream, out Archive targetArchive, out string outputFolder))
            return false;

        SoundWavExportSnapshot snapshot = CaptureSoundWavExportSnapshot(targetArchive);

        AsyncOperationOutcome<List<string>> outcome = await guard.AsyncOperationHost.RunWithProgressAsync(
            "Export All (Wav)",
            (progress, ct) => ExportSoundWavSnapshotAsync(snapshot, outputFolder, backend, progress, ct),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, snapshot.Items.Count, "Exporting sounds..."));

        return guard.CompleteOutcome(
            targetArchive,
            outcome,
            "Error exporting sounds: ",
            message => editorHost.ShowError(message),
            warnings =>
            {
                if (warnings is { Count: > 0 })
                    editorHost.ShowWarnings("Export Warnings", warnings);
            });
    }

    public async Task<bool> ExportAllSoundsRawAsync(
        Func<Archive, (bool Confirmed, string Folder)> selectOutputFolder)
    {
        ArgumentNullException.ThrowIfNull(selectOutputFolder);

        if (!guard.TryPromptWithGuard(selectOutputFolder, out Archive targetArchive, out string outputFolder))
            return false;

        SoundRawExportSnapshot snapshot = CaptureSoundRawExportSnapshot(targetArchive);

        AsyncOperationOutcome<List<string>> outcome = await guard.AsyncOperationHost.RunWithProgressAsync(
            "Export All (Raw)",
            (progress, ct) => Task.FromResult(ExportSoundRawSnapshot(snapshot, outputFolder, backend, progress, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, snapshot.Items.Count, "Exporting raw sounds..."));

        return guard.CompleteOutcome(
            targetArchive,
            outcome,
            "Error exporting raw sounds: ",
            message => editorHost.ShowError(message),
            warnings =>
            {
                if (warnings is { Count: > 0 })
                    editorHost.ShowWarnings("Export Warnings", warnings);
            });
    }
}
