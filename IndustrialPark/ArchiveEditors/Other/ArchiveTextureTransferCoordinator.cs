using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed class ArchiveTextureTransferCoordinator
{
    private readonly ArchiveMediaTransferGuard guard;
    private readonly IArchiveMediaEditorHost editorHost;
    private readonly ITextureTransferBackend backend;

    public ArchiveTextureTransferCoordinator(
        ArchiveMediaTransferGuard guard,
        IArchiveMediaEditorHost editorHost,
        ITextureTransferBackend backend = null)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(editorHost);

        this.guard = guard;
        this.editorHost = editorHost;
        this.backend = backend ?? TextureConverterTransferBackend.Instance;
    }

    public Task<bool> ImportTexturesAsync(
        Func<Archive, Task<(List<AssetRecord> Records, bool Overwrite)>> getAssetsAsync)
    {
        ArgumentNullException.ThrowIfNull(getAssetsAsync);
        return ImportTexturesAsync((targetArchive, _) => getAssetsAsync(targetArchive));
    }

    public async Task<bool> ImportTexturesAsync(
        Func<Archive, CancellationToken, Task<(List<AssetRecord> Records, bool Overwrite)>> getAssetsAsync)
    {
        ArgumentNullException.ThrowIfNull(getAssetsAsync);

        if (!guard.TryCaptureArchive(out Archive targetArchive))
            return false;

        bool imported = false;
        await guard.AsyncOperationHost.RunGuardedAsync(async ct =>
        {
            var (records, overwrite) = await getAssetsAsync(targetArchive, ct);
            if (ct.IsCancellationRequested || records == null || !guard.CanContinue(targetArchive))
                return;

            var (hosts, layerIndex, newLayerCreated) = ArchiveEditorLayerAndImportHelper.ExecuteTextureImport(
                targetArchive.AutoLayers,
                editorHost.SelectedLayerIndex,
                targetArchive.LayerCount,
                targetArchive.GetLayerTypeGeneric,
                targetArchive.CreateNewTextureLayer,
                editorHost.BeginTransactionScope,
                targetLayerIndex => targetArchive.ImportAssetHosts(records, targetLayerIndex, overwrite),
                editorHost.PopulateLayerComboBox,
                () => editorHost.LayerComboItemCount,
                targetLayerIndex => editorHost.UpdateLayerLabel(targetLayerIndex, targetArchive.LayerToString(targetLayerIndex)));

            if (ct.IsCancellationRequested || !guard.CanContinue(targetArchive))
                return;

            if (!targetArchive.AutoLayers &&
                ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                    targetArchive.AutoLayers,
                    layerIndex,
                    editorHost.LayerComboItemCount,
                    out int safeLayerIndex))
            {
                editorHost.SetRequestedAndSelectedLayerIndex(safeLayerIndex);
            }

            editorHost.OnEditorUpdate(EditorUpdateKind.WorkspaceUi);
            editorHost.SetSelectedHosts(hosts);
            editorHost.SetSkipNextSelectionRefresh(hosts.Count != 0);
            if (newLayerCreated && !ct.IsCancellationRequested && guard.CanContinue(targetArchive))
                editorHost.ShowNewLayerCreatedNotice();
            imported = true;
        }, operationName: "Import Textures");

        return imported;
    }

    public async Task<bool> ExportAllTexturesAsync(
        Func<Archive, (bool Confirmed, string Folder)> selectOutputFolder)
    {
        ArgumentNullException.ThrowIfNull(selectOutputFolder);

        if (!guard.TryPromptWithGuard(selectOutputFolder, out Archive targetArchive, out string outputFolder))
            return false;

        TexturePngReferenceSnapshot referenceSnapshot = backend.CapturePngReferenceSnapshot(targetArchive);

        AsyncOperationOutcome<IReadOnlyList<string>> outcome = await guard.AsyncOperationHost.RunWithProgressAsync(
            "Export All Textures",
            (progress, ct) => Task.FromResult(backend.ExportTexturesAsPng(referenceSnapshot, outputFolder, progress, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, referenceSnapshot.Count, "Exporting textures..."));

        return guard.CompleteOutcome(
            targetArchive,
            outcome,
            "Error exporting textures: ",
            message => editorHost.ShowError(message),
            warnings =>
            {
                if (warnings is { Count: > 0 })
                    editorHost.ShowWarnings("Export Warnings", warnings);
            });
    }

    public async Task<bool> ImportTxdAsync(
        Func<Archive, (bool Confirmed, string FileName)> selectTxdFile)
    {
        ArgumentNullException.ThrowIfNull(selectTxdFile);

        if (!guard.TryPromptWithGuard(selectTxdFile, out Archive targetArchive, out string fileName))
            return false;

        GameVersion game = targetArchive.Game;

        AsyncOperationOutcome<List<AssetRWTX>> outcome = await guard.AsyncOperationHost.RunWithProgressAsync(
            "Import TXD",
            (_, _) => Task.FromResult(backend.ImportTxd(fileName, game)),
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate($"Importing {Path.GetFileName(fileName)}..."));

        if (!guard.TryCompleteOutcome(
                targetArchive,
                outcome,
                "Error importing TXD: ",
                message => editorHost.ShowError(message),
                out List<AssetRWTX> importedTextures) ||
            importedTextures == null)
        {
            return false;
        }

        try
        {
            List<AssetHost> hosts;
            using (editorHost.BeginTransactionScope())
            {
                hosts = targetArchive.AddMultipleAssetHosts(
                    importedTextures.Select(asset => Archive.CreateAssetHostForStorage(asset, targetArchive.Game, targetArchive.Platform, targetArchive.FormatProfile)),
                    editorHost.SelectedLayerIndex,
                    true);
            }

            if (hosts.Count > 0 && guard.CanContinue(targetArchive))
            {
                if (!targetArchive.AutoLayers)
                {
                    int targetLayerIndex = targetArchive.GetLayerFromAssetID(hosts[0].AssetID);
                    if (targetLayerIndex < 0)
                    {
                        int selected = editorHost.SelectedLayerIndex;
                        targetLayerIndex = selected >= 0 ? selected : 0;
                    }

                    if (ArchiveEditorLayerAndImportHelper.TryResolveSafeLayerSelectionIndex(
                        targetArchive.AutoLayers,
                        targetLayerIndex,
                        targetArchive.LayerCount,
                        out int safeLayerIndex))
                    {
                        editorHost.SetRequestedLayerIndex(safeLayerIndex);
                    }
                }

                editorHost.RequestSelection(hosts.Select(host => host.AssetID));
                editorHost.OnEditorUpdate(EditorUpdateKind.WorkspaceUi);
            }
            return true;
        }
        catch (Exception ex)
        {
            if (guard.CanContinue(targetArchive))
                editorHost.ShowError($"Error importing TXD: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> ExportTxdAsync(
        Func<Archive, (bool Confirmed, string FileName)> selectOutputFile)
    {
        ArgumentNullException.ThrowIfNull(selectOutputFile);

        if (!guard.TryPromptWithGuard(selectOutputFile, out Archive targetArchive, out string fileName))
            return false;

        var promptCollector = new CollectingPromptService();
        TextureTxdReferenceSnapshot referenceSnapshot = backend.CaptureTxdReferenceSnapshot(targetArchive);

        AsyncOperationOutcome<bool> outcome = await guard.AsyncOperationHost.RunWithProgressAsync(
            "Export TXD",
            (_, ct) =>
            {
                backend.ExportTxd(referenceSnapshot, fileName, promptCollector, ct);
                return Task.CompletedTask;
            },
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate($"Exporting {Path.GetFileName(fileName)}..."));

        return guard.CompleteOutcome(
            targetArchive,
            outcome,
            "Error exporting TXD: ",
            message => editorHost.ShowError(message),
            _ =>
            {
                if (promptCollector.Messages.Count > 0)
                    editorHost.ShowWarnings("Export TXD Warnings", promptCollector.Messages);
            });
    }
}
