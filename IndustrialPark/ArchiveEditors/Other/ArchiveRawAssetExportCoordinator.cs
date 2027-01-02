using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark.Other;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed class ArchiveRawAssetExportCoordinator
{
    private readonly ArchiveMediaTransferGuard guard;
    private readonly IArchiveMediaEditorHost editorHost;
    private readonly IRawAssetExportWriter writer;

    public ArchiveRawAssetExportCoordinator(
        ArchiveMediaTransferGuard guard,
        IArchiveMediaEditorHost editorHost,
        IRawAssetExportWriter writer = null)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(editorHost);

        this.guard = guard;
        this.editorHost = editorHost;
        this.writer = writer ?? FileRawAssetExportWriter.Instance;
    }

    internal readonly record struct RawAssetExportReferenceItem(AssetHost Host, string FileName);

    internal readonly record struct RawAssetExportOptions(
        GameVersion Game,
        Platform Platform,
        string OutputFolder,
        IRawAssetExportWriter Writer = null);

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
        RawAssetExportOptions options,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        IRawAssetExportWriter exportWriter = options.Writer ?? FileRawAssetExportWriter.Instance;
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
                byte[] detached = item.Host.ToAssetRecord(options.Game, options.Platform).Data ?? [];
                string destinationPath = ExportPathSanitizer.CombineSafeUniquePath(options.OutputFolder, item.FileName, usedFileNames);
                exportWriter.WriteAllBytes(destinationPath, detached);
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

    public async Task<bool> ExportRawAssetsAsync(
        IReadOnlyList<AssetHost> selectedHosts,
        Func<Archive, string, (bool Confirmed, string FileName)> selectSingleSaveFile,
        Func<Archive, (bool Confirmed, string Folder)> selectOutputFolder)
    {
        if (selectedHosts == null || selectedHosts.Count == 0)
            return false;

        if (selectedHosts.Count == 1)
            return await ExportSingleRawAssetAsync(selectedHosts[0], selectSingleSaveFile);

        return await ExportMultipleRawAssetsAsync(selectedHosts, selectOutputFolder);
    }

    private async Task<bool> ExportSingleRawAssetAsync(
        AssetHost host,
        Func<Archive, string, (bool Confirmed, string FileName)> selectSingleSaveFile)
    {
        ArgumentNullException.ThrowIfNull(selectSingleSaveFile);

        string assetFileName = ArchiveEditorMenuStateCoordinator.ResolveRawAssetExportFileName(host.AssetName, host.AssetFileName);

        if (!guard.TryPromptWithGuard(arch => selectSingleSaveFile(arch, assetFileName), out Archive targetArchive, out string targetFileName))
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
            if (guard.CanContinue(targetArchive))
                editorHost.ShowError("Unable to export asset raw data: " + ex.Message, title: null);
            return false;
        }

        AsyncOperationOutcome<bool> outcome = await guard.AsyncOperationHost.RunWithProgressAsync(
            "Export Raw Asset",
            (_, _) =>
            {
                writer.WriteAllBytes(targetFileName, detachedData);
                return Task.CompletedTask;
            },
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate($"Exporting {assetFileName}..."));

        return guard.CompleteOutcome(
            targetArchive,
            outcome,
            "Unable to export asset raw data: ",
            message => editorHost.ShowError(message, title: null));
    }

    private async Task<bool> ExportMultipleRawAssetsAsync(
        IReadOnlyList<AssetHost> selectedHosts,
        Func<Archive, (bool Confirmed, string Folder)> selectOutputFolder)
    {
        ArgumentNullException.ThrowIfNull(selectOutputFolder);

        if (!guard.TryPromptWithGuard(selectOutputFolder, out Archive targetArchive, out string outputFolder))
            return false;

        GameVersion game = targetArchive.Game;
        Platform platform = targetArchive.Platform;
        List<RawAssetExportReferenceItem> exportItems = CaptureRawAssetExportReferences(selectedHosts);
        var options = new RawAssetExportOptions(game, platform, outputFolder, writer);

        AsyncOperationOutcome<List<string>> outcome = await guard.AsyncOperationHost.RunWithProgressAsync(
            "Export Raw Assets",
            (progress, ct) => Task.FromResult(ExportRawAssetReferences(exportItems, options, progress, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, exportItems.Count, "Exporting raw assets..."));

        return guard.CompleteOutcome(
            targetArchive,
            outcome,
            "Unable to export asset raw data: ",
            message => editorHost.ShowError(message, title: null),
            warnings =>
            {
                if (warnings is { Count: > 0 })
                    editorHost.ShowWarnings("Export Warnings", warnings);
            });
    }
}
