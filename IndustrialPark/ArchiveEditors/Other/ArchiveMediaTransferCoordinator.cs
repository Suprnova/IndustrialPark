using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors;

public sealed partial class ArchiveMediaTransferCoordinator
{
    private readonly AsyncProgressOperationHost asyncOperationHost;
    private readonly Func<bool> isDisposed;
    private readonly Func<bool> isDisposing;
    private readonly Func<bool> isClosing;
    private readonly Func<Archive> getCurrentArchive;
    private readonly Func<IDisposable> beginTransactionScope;

    public ArchiveMediaTransferCoordinator(
        AsyncProgressOperationHost asyncOperationHost,
        Func<bool> isDisposed,
        Func<bool> isDisposing,
        Func<bool> isClosing,
        Func<Archive> getCurrentArchive,
        Func<IDisposable> beginTransactionScope)
    {
        ArgumentNullException.ThrowIfNull(asyncOperationHost);
        ArgumentNullException.ThrowIfNull(getCurrentArchive);
        ArgumentNullException.ThrowIfNull(beginTransactionScope);

        this.asyncOperationHost = asyncOperationHost;
        this.isDisposed = isDisposed ?? (() => false);
        this.isDisposing = isDisposing ?? (() => false);
        this.isClosing = isClosing ?? (() => false);
        this.getCurrentArchive = getCurrentArchive;
        this.beginTransactionScope = beginTransactionScope;
    }

    internal readonly record struct RawAssetExportReferenceItem(AssetHost Host, string FileName);

    internal static List<RawAssetExportReferenceItem> CaptureRawAssetExportReferences(
        IEnumerable<AssetHost> hosts)
    {
        if (hosts == null)
            return [];

        var items = hosts.TryGetNonEnumeratedCount(out int count)
            ? new List<RawAssetExportReferenceItem>(count)
            : new List<RawAssetExportReferenceItem>();

        foreach (var host in hosts)
        {
            if (host == null)
                continue;

            string fileName = ArchiveEditorMenuStateCoordinator.ResolveRawAssetExportFileName(host.AssetName, host.AssetFileName);
            items.Add(new RawAssetExportReferenceItem(host, fileName));
        }

        return items;
    }

    internal static List<string> ExportRawAssetReferences(
        IReadOnlyList<RawAssetExportReferenceItem> exportItems,
        GameVersion game,
        Platform platform,
        string outputFolder,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default,
        Action<string, byte[]> writeBytes = null)
    {
        writeBytes ??= File.WriteAllBytes;
        var errors = new List<string>();
        var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < exportItems.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = exportItems[i];
            progress?.Report(OperationProgress.Create(i, exportItems.Count, item.FileName));

            try
            {
                // Stream one serialized AssetHost payload at a time instead of retaining all byte arrays in memory.
                byte[] detached = item.Host.ToAssetRecord(game, platform).Data ?? [];
                string destinationPath = ExportPathSanitizer.CombineSafeUniquePath(outputFolder, item.FileName, usedFileNames);
                writeBytes(destinationPath, detached);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add($"Unable to export {item.FileName}: {ex.Message}");
            }

            progress?.Report(OperationProgress.Create(i + 1, exportItems.Count, item.FileName));
        }

        return errors;
    }

    internal static List<ArchiveEditor.RawAssetExportItem> CaptureRawAssetExportSnapshot(
        IEnumerable<AssetHost> hosts,
        GameVersion game,
        Platform platform)
    {
        if (hosts == null)
            return [];

        var items = hosts.TryGetNonEnumeratedCount(out int count)
            ? new List<ArchiveEditor.RawAssetExportItem>(count)
            : new List<ArchiveEditor.RawAssetExportItem>();

        foreach (var host in hosts)
        {
            string fileName = ArchiveEditorMenuStateCoordinator.ResolveRawAssetExportFileName(host.AssetName, host.AssetFileName);
            try
            {
                // AssetHost.ToAssetRecord always allocates a fresh detached byte[] payload.
                byte[] detached = host.ToAssetRecord(game, platform).Data ?? [];
                items.Add(new ArchiveEditor.RawAssetExportItem(fileName, detached));
            }
            catch (Exception ex)
            {
                items.Add(new ArchiveEditor.RawAssetExportItem(fileName, null, $"Unable to export {fileName}: {ex.Message}"));
            }
        }
        return items;
    }

    internal static List<string> ExportRawAssetSnapshot(
        IReadOnlyList<ArchiveEditor.RawAssetExportItem> exportItems,
        string outputFolder,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default,
        Action<string, byte[]> writeBytes = null)
    {
        writeBytes ??= File.WriteAllBytes;
        var errors = new List<string>();
        var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                    string destinationPath = ExportPathSanitizer.CombineSafeUniquePath(outputFolder, item.FileName, usedFileNames);
                    writeBytes(destinationPath, item.Data ?? []);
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

    public Task<bool> ImportTexturesAsync(
        Func<Archive, Task<(List<AssetRecord> Records, bool Overwrite)>> getAssetsAsync,
        Func<int> getSelectedLayerIndex,
        Action populateLayerComboBox,
        Func<int> getLayerComboItemCount,
        Action<int, string> updateLayerLabel,
        Action<int> setRequestedAndSelectedLayerIndex,
        Action<EditorUpdateKind> onEditorUpdate,
        Action<List<AssetHost>> setSelectedHosts,
        Action<bool> setSkipNextSelectionRefresh,
        Action showNewLayerCreatedNotice)
    {
        ArgumentNullException.ThrowIfNull(getAssetsAsync);

        return ImportTexturesAsync(
            (targetArchive, _) => getAssetsAsync(targetArchive),
            getSelectedLayerIndex,
            populateLayerComboBox,
            getLayerComboItemCount,
            updateLayerLabel,
            setRequestedAndSelectedLayerIndex,
            onEditorUpdate,
            setSelectedHosts,
            setSkipNextSelectionRefresh,
            showNewLayerCreatedNotice);
    }

    public async Task<bool> ImportTexturesAsync(
        Func<Archive, CancellationToken, Task<(List<AssetRecord> Records, bool Overwrite)>> getAssetsAsync,
        Func<int> getSelectedLayerIndex,
        Action populateLayerComboBox,
        Func<int> getLayerComboItemCount,
        Action<int, string> updateLayerLabel,
        Action<int> setRequestedAndSelectedLayerIndex,
        Action<EditorUpdateKind> onEditorUpdate,
        Action<List<AssetHost>> setSelectedHosts,
        Action<bool> setSkipNextSelectionRefresh,
        Action showNewLayerCreatedNotice)
    {
        ArgumentNullException.ThrowIfNull(getAssetsAsync);
        ArgumentNullException.ThrowIfNull(getSelectedLayerIndex);

        if (!TryCaptureArchive(out Archive targetArchive))
            return false;

        bool imported = false;
        await asyncOperationHost.RunGuardedAsync(async ct =>
        {
            var (records, overwrite) = await getAssetsAsync(targetArchive, ct);
            if (ct.IsCancellationRequested || records == null || !CanContinue(targetArchive))
                return;

            var (hosts, layerIndex, newLayerCreated) = ArchiveEditorLayerAndImportHelper.ExecuteTextureImport(
                targetArchive.AutoLayers,
                getSelectedLayerIndex(),
                targetArchive.LayerCount,
                targetArchive.GetLayerTypeGeneric,
                targetArchive.CreateNewTextureLayer,
                beginTransactionScope,
                targetLayerIndex => targetArchive.ImportAssetHosts(records, targetLayerIndex, overwrite),
                populateLayerComboBox ?? (() => { }),
                getLayerComboItemCount ?? (() => 0),
                targetLayerIndex => updateLayerLabel?.Invoke(targetLayerIndex, targetArchive.LayerToString(targetLayerIndex)));

            if (ct.IsCancellationRequested || !CanContinue(targetArchive))
                return;

            if (!targetArchive.AutoLayers &&
                ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                    targetArchive.AutoLayers,
                    layerIndex,
                    getLayerComboItemCount?.Invoke() ?? 0,
                    out int safeLayerIndex))
            {
                setRequestedAndSelectedLayerIndex?.Invoke(safeLayerIndex);
            }

            onEditorUpdate?.Invoke(EditorUpdateKind.WorkspaceUi);
            setSelectedHosts?.Invoke(hosts);
            setSkipNextSelectionRefresh?.Invoke(hosts.Count != 0);
            if (newLayerCreated && !ct.IsCancellationRequested && CanContinue(targetArchive))
                showNewLayerCreatedNotice?.Invoke();
            imported = true;
        }, operationName: "Import Textures");

        return imported;
    }

    public async Task<bool> ExportAllTexturesAsync(
        Func<Archive, (bool Confirmed, string Folder)> selectOutputFolder,
        Action<string> showError,
        Action<IReadOnlyList<string>> showWarnings,
        Func<Archive, TexturePngExportSnapshot> captureSnapshot = null,
        Action<TexturePngExportSnapshot, string, IProgress<OperationProgress>, CancellationToken> exportPngs = null,
        Func<Archive, TexturePngReferenceSnapshot> captureReferenceSnapshot = null,
        Func<TexturePngReferenceSnapshot, string, IProgress<OperationProgress>, CancellationToken, IReadOnlyList<string>> exportReferencePngs = null)
    {
        ArgumentNullException.ThrowIfNull(selectOutputFolder);

        if (!TryPromptWithGuard(selectOutputFolder, out Archive targetArchive, out string outputFolder))
            return false;

        if (captureSnapshot != null || exportPngs != null)
        {
            captureSnapshot ??= arch => TextureConverter.CapturePngExportSnapshot(arch.Assets.OfType<AssetRWTX>());
            exportPngs ??= TextureConverter.ExportTexturesAsPng;

            TexturePngExportSnapshot textureSnapshot = captureSnapshot(targetArchive);

            AsyncOperationOutcome<bool> legacyOutcome = await asyncOperationHost.RunWithProgressAsync(
                "Export All Textures",
                (progress, ct) =>
                {
                    exportPngs(textureSnapshot, outputFolder, progress, ct);
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Create(0, textureSnapshot.Count, "Exporting textures..."));

            if (!CanContinue(targetArchive))
                return false;

            if (legacyOutcome.Error != null)
            {
                showError?.Invoke($"Error exporting textures: {legacyOutcome.Error.Message}");
                return false;
            }

            if (legacyOutcome.Succeeded && textureSnapshot.Warnings.Count > 0)
                showWarnings?.Invoke(textureSnapshot.Warnings);

            return legacyOutcome.Succeeded;
        }

        captureReferenceSnapshot ??= arch => TextureConverter.CapturePngReferenceSnapshot(arch.Assets.OfType<AssetRWTX>());
        exportReferencePngs ??= TextureConverter.ExportTexturesAsPng;

        TexturePngReferenceSnapshot referenceSnapshot = captureReferenceSnapshot(targetArchive);

        AsyncOperationOutcome<IReadOnlyList<string>> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Export All Textures",
            (progress, ct) => Task.FromResult(exportReferencePngs(referenceSnapshot, outputFolder, progress, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, referenceSnapshot.Count, "Exporting textures..."));

        if (!CanContinue(targetArchive))
            return false;

        if (outcome.Error != null)
        {
            showError?.Invoke($"Error exporting textures: {outcome.Error.Message}");
            return false;
        }

        if (outcome.Succeeded && outcome.Result is { Count: > 0 })
            showWarnings?.Invoke(outcome.Result);

        return outcome.Succeeded;
    }

    public async Task<bool> ImportTxdAsync(
        Func<Archive, (bool Confirmed, string FileName)> selectTxdFile,
        Func<int> getSelectedLayerIndex,
        Action<int> setRequestedLayerIndex,
        Action<IEnumerable<uint>> requestSelection,
        Action<EditorUpdateKind> onEditorUpdate,
        Action<string> showError,
        Func<string, GameVersion, List<AssetRWTX>> importTxd = null)
    {
        ArgumentNullException.ThrowIfNull(selectTxdFile);
        ArgumentNullException.ThrowIfNull(getSelectedLayerIndex);

        if (!TryPromptWithGuard(selectTxdFile, out Archive targetArchive, out string fileName))
            return false;

        importTxd ??= TextureConverter.ImportTXD;
        GameVersion game = targetArchive.Game;

        AsyncOperationOutcome<List<AssetRWTX>> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Import TXD",
            (_, _) => Task.FromResult(importTxd(fileName, game)),
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate($"Importing {Path.GetFileName(fileName)}..."));

        if (!outcome.Executed || outcome.Canceled || !CanContinue(targetArchive))
            return false;

        if (outcome.Error != null)
        {
            showError?.Invoke($"Error importing TXD: {outcome.Error.Message}");
            return false;
        }

        if (outcome.Result == null)
            return false;

        try
        {
            List<AssetHost> hosts;
            using (beginTransactionScope())
            {
                hosts = targetArchive.AddMultipleAssetHosts(
                    outcome.Result.Select(asset => Archive.CreateAssetHostForStorage(asset, targetArchive.Game, targetArchive.Platform, targetArchive.FormatProfile)),
                    getSelectedLayerIndex(),
                    true);
            }

            if (hosts.Count > 0 && CanContinue(targetArchive))
            {
                if (!targetArchive.AutoLayers)
                {
                    int targetLayerIndex = targetArchive.GetLayerFromAssetID(hosts[0].AssetID);
                    if (targetLayerIndex < 0)
                    {
                        int selected = getSelectedLayerIndex();
                        targetLayerIndex = selected >= 0 ? selected : 0;
                    }

                    if (ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                        targetArchive.AutoLayers,
                        targetLayerIndex,
                        targetArchive.LayerCount,
                        out int safeLayerIndex))
                    {
                        setRequestedLayerIndex?.Invoke(safeLayerIndex);
                    }
                }

                requestSelection?.Invoke(hosts.Select(host => host.AssetID));
                onEditorUpdate?.Invoke(EditorUpdateKind.WorkspaceUi);
            }
            return true;
        }
        catch (Exception ex)
        {
            if (CanContinue(targetArchive))
                showError?.Invoke($"Error importing TXD: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> ExportTxdAsync(
        Func<Archive, (bool Confirmed, string FileName)> selectOutputFile,
        Action<string> showError,
        Action<IReadOnlyList<string>> showWarnings,
        Func<Archive, TextureTxdExportSnapshot> captureSnapshot = null,
        Action<TextureTxdExportSnapshot, string, IArchivePromptService> exportTxd = null,
        Func<Archive, TextureTxdReferenceSnapshot> captureReferenceSnapshot = null,
        Action<TextureTxdReferenceSnapshot, string, IArchivePromptService, CancellationToken> exportReferenceTxd = null)
    {
        ArgumentNullException.ThrowIfNull(selectOutputFile);

        if (!TryPromptWithGuard(selectOutputFile, out Archive targetArchive, out string fileName))
            return false;

        var promptCollector = new CollectingPromptService();
        AsyncOperationOutcome<bool> outcome;

        if (captureSnapshot != null || exportTxd != null)
        {
            captureSnapshot ??= arch => TextureConverter.CaptureTxdExportSnapshot(arch.Assets.OfType<AssetRWTX>());
            exportTxd ??= TextureConverter.ExportTXD;

            TextureTxdExportSnapshot txdSnapshot = captureSnapshot(targetArchive);

            outcome = await asyncOperationHost.RunWithProgressAsync(
                "Export TXD",
                (_, _) =>
                {
                    exportTxd(txdSnapshot, fileName, promptCollector);
                    return Task.CompletedTask;
                },
                cancellable: false,
                initialProgress: OperationProgress.Indeterminate($"Exporting {Path.GetFileName(fileName)}..."));
        }
        else
        {
            captureReferenceSnapshot ??= arch => TextureConverter.CaptureTxdReferenceSnapshot(arch.Assets.OfType<AssetRWTX>());
            exportReferenceTxd ??= TextureConverter.ExportTXD;

            TextureTxdReferenceSnapshot referenceSnapshot = captureReferenceSnapshot(targetArchive);

            outcome = await asyncOperationHost.RunWithProgressAsync(
                "Export TXD",
                (_, ct) =>
                {
                    exportReferenceTxd(referenceSnapshot, fileName, promptCollector, ct);
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Exporting {Path.GetFileName(fileName)}..."));
        }

        if (!CanContinue(targetArchive))
            return false;

        if (outcome.Error != null)
        {
            showError?.Invoke($"Error exporting TXD: {outcome.Error.Message}");
            return false;
        }

        if (outcome.Succeeded && promptCollector.Messages.Count > 0)
            showWarnings?.Invoke(promptCollector.Messages);

        return outcome.Succeeded;
    }

    public async Task<bool> ExportRawAssetsAsync(
        IReadOnlyList<AssetHost> selectedHosts,
        Func<Archive, string, (bool Confirmed, string FileName)> selectSingleSaveFile,
        Func<Archive, (bool Confirmed, string Folder)> selectOutputFolder,
        Action<string> showError,
        Action<IReadOnlyList<string>> showWarnings,
        Action<string, byte[]> writeBytes = null)
    {
        if (selectedHosts == null || selectedHosts.Count == 0)
            return false;

        writeBytes ??= File.WriteAllBytes;

        if (selectedHosts.Count == 1)
        {
            var host = selectedHosts[0];
            string assetFileName = ArchiveEditorMenuStateCoordinator.ResolveRawAssetExportFileName(host.AssetName, host.AssetFileName);

            if (!TryPromptWithGuard(arch => selectSingleSaveFile(arch, assetFileName), out Archive targetArchive, out string targetFileName))
                return false;

            if (!targetArchive.ContainsAsset(host.AssetID))
                return false;

            byte[] detachedData;
            try
            {
                // AssetHost.ToAssetRecord always allocates a fresh detached byte[] payload.
                detachedData = host.ToAssetRecord(targetArchive.Game, targetArchive.Platform).Data ?? [];
            }
            catch (Exception ex)
            {
                if (CanContinue(targetArchive))
                    showError?.Invoke("Unable to export asset raw data: " + ex.Message);
                return false;
            }

            AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
                "Export Raw Asset",
                (_, _) =>
                {
                    writeBytes(targetFileName, detachedData);
                    return Task.CompletedTask;
                },
                cancellable: false,
                initialProgress: OperationProgress.Indeterminate($"Exporting {assetFileName}..."));

            if (outcome.Error != null && CanContinue(targetArchive))
            {
                showError?.Invoke("Unable to export asset raw data: " + outcome.Error.Message);
                return false;
            }

            return outcome.Succeeded;
        }
        else
        {
            if (!TryPromptWithGuard(selectOutputFolder, out Archive targetArchive, out string outputFolder))
                return false;

            GameVersion game = targetArchive.Game;
            Platform platform = targetArchive.Platform;
            List<RawAssetExportReferenceItem> exportItems = CaptureRawAssetExportReferences(selectedHosts);

            AsyncOperationOutcome<List<string>> outcome = await asyncOperationHost.RunWithProgressAsync(
                "Export Raw Assets",
                (progress, ct) => Task.FromResult(ExportRawAssetReferences(exportItems, game, platform, outputFolder, progress, ct, writeBytes)),
                cancellable: true,
                initialProgress: OperationProgress.Create(0, exportItems.Count, "Exporting raw assets..."));

            if (!CanContinue(targetArchive))
                return false;

            if (outcome.Error != null)
            {
                showError?.Invoke("Unable to export asset raw data: " + outcome.Error.Message);
                return false;
            }

            if (outcome.Succeeded && outcome.Result is { Count: > 0 })
                showWarnings?.Invoke(outcome.Result);

            return outcome.Succeeded;
        }
    }

    private bool TryCaptureArchive(out Archive targetArchive)
    {
        targetArchive = null;
        if (asyncOperationHost.IsRunning)
            return false;

        Archive current = getCurrentArchive();
        if (!ArchiveEditorAsyncGuard.CanContinue(isDisposed(), isDisposing(), isClosing(), requireArchive: true, archive: current))
            return false;

        targetArchive = current;
        return true;
    }

    private bool TryPromptWithGuard<TResult>(
        Func<Archive, (bool Confirmed, TResult Value)> showDialog,
        out Archive targetArchive,
        out TResult dialogResult) =>
        ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => asyncOperationHost.IsRunning,
            isDisposed: isDisposed,
            isDisposing: isDisposing,
            isClosing: isClosing,
            getCurrentArchive: getCurrentArchive,
            showDialog: showDialog,
            out targetArchive,
            out dialogResult);

    private bool TryPromptWithGuard<TResult>(
        Func<Archive, (bool Confirmed, TResult Value)> showDialog,
        Func<Archive, TResult, bool> confirmStep,
        out Archive targetArchive,
        out TResult dialogResult) =>
        ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
            isBusy: () => asyncOperationHost.IsRunning,
            isDisposed: isDisposed,
            isDisposing: isDisposing,
            isClosing: isClosing,
            getCurrentArchive: getCurrentArchive,
            showDialog: showDialog,
            confirmStep: confirmStep,
            out targetArchive,
            out dialogResult);

    private bool CanContinue(Archive expectedArchive) =>
        ArchiveEditorAsyncGuard.CanContinue(
            isDisposed(),
            isDisposing(),
            isClosing(),
            requireArchive: true,
            archive: getCurrentArchive(),
            expectedArchive: expectedArchive);
}
