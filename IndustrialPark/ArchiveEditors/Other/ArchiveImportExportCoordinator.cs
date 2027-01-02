using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed partial class ArchiveImportExportCoordinator
{
    private readonly AsyncProgressOperationHost asyncOperationHost;
    private readonly Func<bool> isDisposed;
    private readonly Func<bool> isDisposing;
    private readonly Func<bool> isClosing;
    private readonly Func<Archive> getCurrentArchive;
    private readonly Func<IDisposable> beginTransactionScope;

    public ArchiveImportExportCoordinator(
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

    public async Task<bool> ImportHipArchivesAsync(
        Func<string[]> selectFiles,
        Func<IEnumerable<AssetKind>, bool> confirmAssetTypes,
        Func<bool> getOverwrite,
        Action<string> showInvalidFile,
        Action<string> showError,
        Action onEditorUpdate,
        Func<IReadOnlyList<GameVersion>, GameVersion?> resolveAmbiguousGame = null,
        Func<string, IEnumerable<AssetKind>> inspectManifest = null,
        Func<IReadOnlyList<string>, IProgress<OperationProgress>, CancellationToken, List<ArchiveContainer>> loadContainers = null,
        Action<Archive, ArchiveContainer, bool> applyImportedContainer = null)
    {
        ArgumentNullException.ThrowIfNull(selectFiles);
        ArgumentNullException.ThrowIfNull(confirmAssetTypes);
        ArgumentNullException.ThrowIfNull(getOverwrite);

        if (!TryCaptureArchive(out Archive targetArchive))
            return false;

        string[] fileNames = selectFiles();
        if (fileNames == null || fileNames.Length == 0 || !CanContinueWhenIdle(targetArchive))
            return false;

        foreach (string fileName in fileNames)
        {
            if (!Archive.IsSupportedArchiveImportExtension(fileName))
            {
                showInvalidFile?.Invoke("Invalid file: " + fileName);
                return false;
            }
        }

        inspectManifest ??= path => Archive.InspectManifest(path).Select(entry => entry.AssetType);
        loadContainers ??= (paths, progress, ct) =>
            ArchiveEditorLayerAndImportHelper.LoadArchiveContainersForImport(
                paths,
                progress: progress,
                cancellationToken: ct,
                resolveAmbiguousGame: resolveAmbiguousGame);
        applyImportedContainer ??= (arch, container, overwrite) => arch.Transformer.ImportHip(container, overwrite);

        AsyncOperationOutcome<List<AssetKind>> inspectOutcome = await asyncOperationHost.RunWithProgressAsync(
            "Inspecting Archives",
            (progress, ct) =>
            {
                var types = new List<AssetKind>();
                for (int i = 0; i < fileNames.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    string fileName = fileNames[i];
                    progress.Report(OperationProgress.Create(i, fileNames.Length, Path.GetFileName(fileName)));
                    types.AddRange(inspectManifest(fileName));
                    progress.Report(OperationProgress.Create(i + 1, fileNames.Length, Path.GetFileName(fileName)));
                }
                return Task.FromResult(types);
            },
            cancellable: true,
            initialProgress: OperationProgress.Create(0, fileNames.Length, "Inspecting archives..."));

        if (!inspectOutcome.Executed || inspectOutcome.Canceled || !CanContinue(targetArchive))
            return false;

        if (inspectOutcome.Error != null)
        {
            showError?.Invoke($"Error inspecting archive: {inspectOutcome.Error.Message}");
            return false;
        }

        if (!confirmAssetTypes(inspectOutcome.Result) || !CanContinueWhenIdle(targetArchive))
            return false;

        bool overwrite = getOverwrite();
        AsyncOperationOutcome<List<ArchiveContainer>> loadOutcome = await asyncOperationHost.RunWithProgressAsync(
            "Importing Archives",
            (progress, ct) => Task.FromResult(loadContainers(fileNames, progress, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, fileNames.Length, "Importing archives..."));

        if (!loadOutcome.Executed || loadOutcome.Canceled || !CanContinue(targetArchive))
            return false;

        if (loadOutcome.Error != null)
        {
            showError?.Invoke($"Error importing archive: {loadOutcome.Error.Message}");
            return false;
        }

        if (!CanContinueWhenIdle(targetArchive))
            return false;

        bool imported = false;
        try
        {
            using (beginTransactionScope())
            {
                ArchiveEditorLayerAndImportHelper.ApplyImportedHipContainers(
                    loadOutcome.Result,
                    container => applyImportedContainer(targetArchive, container, overwrite));
            }
            imported = true;
        }
        catch (Exception ex)
        {
            if (CanContinue(targetArchive))
                showError?.Invoke($"Error importing archive: {ex.Message}");
        }

        if (CanContinue(targetArchive))
            onEditorUpdate?.Invoke();

        return imported;
    }

    public async Task<bool> ExportAssetsIniAsync(
        Func<Archive, (bool Confirmed, string Path)> selectOutputFolder,
        Action<string> showError,
        Func<Archive, ArchiveContainer> captureSnapshot = null,
        Action<ArchiveContainer, string> exportToIni = null)
    {
        ArgumentNullException.ThrowIfNull(selectOutputFolder);

        if (!TryPromptWithGuard(selectOutputFolder, out Archive targetArchive, out string outputPath))
            return false;

        captureSnapshot ??= arch => arch.CaptureIniExportSnapshot();
        exportToIni ??= (container, path) => Archive.ExportContainerToIni(container, path);

        ArchiveContainer containerSnapshot;
        try
        {
            containerSnapshot = captureSnapshot(targetArchive);
        }
        catch (Exception ex)
        {
            if (CanContinue(targetArchive))
                showError?.Invoke($"Error exporting INI: {ex.Message}");
            return false;
        }

        AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Export Assets (INI)",
            (_, _) =>
            {
                exportToIni(containerSnapshot, outputPath);
                return Task.CompletedTask;
            },
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate("Exporting assets to INI..."));

        if (!CanContinue(targetArchive))
            return false;

        if (outcome.Error != null)
        {
            showError?.Invoke($"Error exporting INI: {outcome.Error.Message}");
            return false;
        }

        return outcome.Succeeded;
    }

    public Task<bool> ImportModelsAsync(
        Func<Archive, Task<ImportModelResult>> getImportDataAsync,
        Func<int> getSelectedLayerIndex,
        Action<IEnumerable<uint>> removeAssets,
        Action<string> showLayerWarning,
        Action<List<AssetHost>> setSelectedHosts,
        Action<bool> setSkipNextSelectionRefresh,
        Action<EditorUpdateKind> onEditorUpdate)
    {
        ArgumentNullException.ThrowIfNull(getImportDataAsync);

        return ImportModelsAsync(
            (targetArchive, _) => getImportDataAsync(targetArchive),
            getSelectedLayerIndex,
            removeAssets,
            showLayerWarning,
            setSelectedHosts,
            setSkipNextSelectionRefresh,
            onEditorUpdate);
    }

    public async Task<bool> ImportModelsAsync(
        Func<Archive, CancellationToken, Task<ImportModelResult>> getImportDataAsync,
        Func<int> getSelectedLayerIndex,
        Action<IEnumerable<uint>> removeAssets,
        Action<string> showLayerWarning,
        Action<List<AssetHost>> setSelectedHosts,
        Action<bool> setSkipNextSelectionRefresh,
        Action<EditorUpdateKind> onEditorUpdate)
    {
        ArgumentNullException.ThrowIfNull(getImportDataAsync);
        ArgumentNullException.ThrowIfNull(getSelectedLayerIndex);
        ArgumentNullException.ThrowIfNull(removeAssets);

        if (!TryCaptureArchive(out Archive targetArchive))
            return false;

        bool imported = false;
        await asyncOperationHost.RunGuardedAsync(async ct =>
        {
            ImportModelResult result = await getImportDataAsync(targetArchive, ct);
            if (ct.IsCancellationRequested || result == null || !CanContinue(targetArchive))
                return;

            List<AssetHost> hosts;
            string layerWarningMessage = null;
            using (beginTransactionScope())
            {
                if (result.AssetType == AssetType.JSP)
                {
                    if (targetArchive.Game == GameVersion.BFBB)
                    {
                        var assetsToRemove = targetArchive.Hosts
                            .Where(h => h.AssetType is AssetType.BSP or AssetType.JSP)
                            .Select(h => h.AssetID);
                        removeAssets(assetsToRemove);
                        if (!targetArchive.AutoLayers)
                        {
                            targetArchive.RemoveLayerOfType(LayerType.BSP);
                            targetArchive.RemoveLayerOfType(LayerType.JSPInfo);
                        }
                    }

                    var jspAssets = targetArchive.Transformer.CreateJSPInfoAndBSPLayers(
                        result.AssetCollections,
                        result.Overwrite,
                        targetArchive.ContainsAsset);
                    hosts = jspAssets.Select(a => targetArchive.GetHost(a.assetID)).Where(h => h != null).ToList();
                }
                else
                {
                    int layerIndex = getSelectedLayerIndex();
                    LayerType requiredType = result.AssetType == AssetType.Model ? LayerType.Model : LayerType.BSP;
                    if (!targetArchive.AutoLayers && targetArchive.GetLayerTypeGeneric(layerIndex) != requiredType)
                    {
                        layerWarningMessage = $"You do not have a {requiredType} layer selected! Moving imported assets to a {requiredType} layer.";
                        layerIndex = targetArchive.GetOrCreateLayerOfType(requiredType);
                    }

                    hosts = targetArchive.ImportAssetHosts([.. result.AssetCollections.SelectMany(list => list)], layerIndex, result.Overwrite);

                    if (result.AssetType == AssetType.Model)
                    {
                        if (result.PiptVColors)
                            targetArchive.Transformer.MakePiptVcolors(hosts.Where(h => h.LegacyAsset != null).Select(h => h.LegacyAsset).ToList());
                        if (result.GenerateSimps)
                            hosts.AddRange(targetArchive.Transformer.MakeSimpHosts(hosts, result.VisibleSimps, result.SolidSimps, result.LedgeGrabSimps));
                    }
                }
            }

            if (ct.IsCancellationRequested || !CanContinue(targetArchive))
                return;

            setSelectedHosts?.Invoke(hosts);
            setSkipNextSelectionRefresh?.Invoke(hosts.Count != 0);
            EditorUpdateKind updateKind = EditorUpdateClassifier.ClassifyHosts(hosts);
            if (result.AssetType == AssetType.JSP)
                updateKind |= EditorUpdateKind.WorkspaceUi | EditorUpdateKind.SceneMatrices;
            onEditorUpdate?.Invoke(updateKind);
            if (layerWarningMessage != null && !ct.IsCancellationRequested && CanContinue(targetArchive))
                showLayerWarning?.Invoke(layerWarningMessage);
            imported = true;
        }, operationName: "Import Models");

        return imported;
    }

    public async Task<bool> ImportMultipleAssetsAsync(
        Func<Archive, (List<AssetRecord> Records, bool Overwrite)> promptRecords,
        Func<IEnumerable<AssetKind>, bool> confirmAssetTypes,
        Func<int> getSelectedLayerIndex,
        Action<string> showError,
        Action<EditorUpdateKind> onEditorUpdate,
        Action<List<AssetHost>> setSelectedHosts,
        Action<bool> setSkipNextSelectionRefresh)
    {
        ArgumentNullException.ThrowIfNull(promptRecords);
        ArgumentNullException.ThrowIfNull(confirmAssetTypes);
        ArgumentNullException.ThrowIfNull(getSelectedLayerIndex);

        if (!TryCaptureArchive(out Archive targetArchive))
            return false;

        var (records, overwrite) = promptRecords(targetArchive);
        if (records == null || records.Count == 0 || !CanContinueWhenIdle(targetArchive))
            return false;

        AsyncOperationOutcome<ArchiveEditorLayerAndImportHelper.PreparedAssetRecordImport> prepareOutcome =
            await asyncOperationHost.RunWithProgressAsync(
                "Preparing Assets for Import",
                (progress, ct) => Task.FromResult(
                    ArchiveEditorLayerAndImportHelper.PrepareAssetRecordsForImport(records, progress, ct)),
                cancellable: true,
                initialProgress: OperationProgress.Create(0, records.Count, "Preparing assets for import..."));

        if (!prepareOutcome.Executed || prepareOutcome.Canceled || !CanContinue(targetArchive))
            return false;

        if (prepareOutcome.Error != null)
        {
            showError?.Invoke($"Error preparing assets for import: {prepareOutcome.Error.Message}");
            return false;
        }

        if (prepareOutcome.Result.Records.Count == 0 ||
            !confirmAssetTypes(prepareOutcome.Result.AssetKinds) ||
            !CanContinueWhenIdle(targetArchive))
            return false;

        List<AssetHost> hosts;
        try
        {
            using (beginTransactionScope())
            {
                hosts = targetArchive.ImportAssetHosts(prepareOutcome.Result.Records, getSelectedLayerIndex(), overwrite);
            }
        }
        catch (Exception ex)
        {
            if (CanContinue(targetArchive))
                showError?.Invoke($"Error importing assets: {ex.Message}");
            return false;
        }

        if (!CanContinue(targetArchive))
            return false;

        onEditorUpdate?.Invoke(EditorUpdateClassifier.ClassifyHosts(hosts));
        setSelectedHosts?.Invoke(hosts);
        setSkipNextSelectionRefresh?.Invoke(hosts.Count != 0);
        return true;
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

    private bool CanContinue(Archive expectedArchive) =>
        ArchiveEditorAsyncGuard.CanContinue(
            isDisposed(),
            isDisposing(),
            isClosing(),
            requireArchive: true,
            archive: getCurrentArchive(),
            expectedArchive: expectedArchive);

    private bool CanContinueWhenIdle(Archive expectedArchive) =>
        ArchiveEditorAsyncGuard.CanContinueWhenIdle(
            asyncOperationHost.IsRunning,
            isDisposed(),
            isDisposing(),
            isClosing(),
            requireArchive: true,
            archive: getCurrentArchive(),
            expectedArchive: expectedArchive);
}
