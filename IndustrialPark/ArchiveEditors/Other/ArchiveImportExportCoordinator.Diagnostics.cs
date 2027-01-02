using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark.Models.CollisionTree;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed partial class ArchiveImportExportCoordinator
{
    public static List<AssetMODL> ApplyBuiltCollisionTrees(
        Archive targetArchive,
        IEnumerable<(AssetMODL Asset, byte[] Data)> builtResults)
    {
        var appliedModels = new List<AssetMODL>();
        if (targetArchive == null || builtResults == null)
            return appliedModels;

        foreach (var (asset, newData) in builtResults)
        {
            if (asset == null || !targetArchive.ContainsAsset(asset))
                continue;

            asset.Data = newData;
            appliedModels.Add(asset);
        }

        return appliedModels;
    }

    public static bool TryParseCollTreeVersionTag(object tag, out CollTreeVersion version)
    {
        version = default;
        if (tag == null)
            return false;

        string tagText = tag.ToString();
        if (string.IsNullOrWhiteSpace(tagText))
            return false;

        if (!Enum.TryParse(tagText, ignoreCase: false, out CollTreeVersion parsed))
            return false;

        if (!Enum.IsDefined(parsed) || parsed == CollTreeVersion.NONE)
            return false;

        version = parsed;
        return true;
    }

    public async Task<bool> GenerateReportAsync(
        Func<bool> getUnsavedChanges,
        Action<string> showNoFileOpen,
        Action<string> showError,
        Func<string, bool> confirmOpenGeneratedReport,
        Func<string, (bool Opened, string Error)> openReportWithShell = null,
        Func<Archive, bool, ArchiveReportSnapshot> captureSnapshot = null,
        Func<ArchiveReportSnapshot, CancellationToken, string> generateReport = null)
    {
        ArgumentNullException.ThrowIfNull(getUnsavedChanges);

        if (!TryCaptureArchive(out Archive targetArchive))
            return false;

        if (string.IsNullOrEmpty(targetArchive.CurrentFilePath))
        {
            showNoFileOpen?.Invoke("No file is currently open.");
            return false;
        }

        captureSnapshot ??= (arch, unsaved) => ArchiveTransformer.CaptureDeferredReportSnapshot(arch, unsaved, arch.Host);
        generateReport ??= ArchiveTransformer.GenerateReportTxt;
        openReportWithShell ??= path => (ShellAndClipboardHelper.TryOpenFileWithShell(path, out string launchError), launchError);

        ArchiveReportSnapshot reportSnapshot;
        try
        {
            reportSnapshot = captureSnapshot(targetArchive, getUnsavedChanges());
        }
        catch (Exception ex)
        {
            if (CanContinue(targetArchive))
                showError?.Invoke($"Error generating report: {ex.Message}");
            return false;
        }

        AsyncOperationOutcome<string> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Generating Report",
            (_, ct) => Task.FromResult(generateReport(reportSnapshot, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Generating archive report..."));

        if (!CanContinue(targetArchive))
            return false;

        if (outcome.Error != null)
        {
            showError?.Invoke($"Error generating report: {outcome.Error.Message}");
            return false;
        }

        if (!outcome.Succeeded || string.IsNullOrEmpty(outcome.Result))
            return false;

        if (confirmOpenGeneratedReport != null && confirmOpenGeneratedReport(outcome.Result))
        {
            if (!CanContinue(targetArchive))
                return true;

            var (opened, launchError) = openReportWithShell(outcome.Result);
            if (!opened && CanContinue(targetArchive))
                showError?.Invoke($"Error opening report: {launchError}");
        }

        return true;
    }

    public async Task<bool> VerifyArchiveAsync(
        Action closeExistingResult,
        Action<string> showResult,
        Action<string> showError,
        Func<Archive, ArchiveVerificationSnapshot> captureSnapshot = null,
        Func<ArchiveVerificationSnapshot, IProgress<OperationProgress>, CancellationToken, string> verifyArchive = null)
    {
        if (!TryCaptureArchive(out Archive targetArchive))
            return false;

        closeExistingResult?.Invoke();

        captureSnapshot ??= arch => ArchiveTransformer.CaptureDeferredVerificationSnapshot(arch);
        verifyArchive ??= (snapshot, progress, ct) => ArchiveTransformer.VerifyArchive(snapshot, progress, ct);

        ArchiveVerificationSnapshot verificationSnapshot;
        try
        {
            verificationSnapshot = captureSnapshot(targetArchive);
        }
        catch (Exception ex)
        {
            if (CanContinue(targetArchive))
                showError?.Invoke($"Error verifying archive: {ex.Message}");
            return false;
        }

        AsyncOperationOutcome<string> outcome = await asyncOperationHost.RunWithProgressAsync(
            "Verify Archive",
            (progress, ct) => Task.FromResult(verifyArchive(verificationSnapshot, progress, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Verifying archive..."));

        if (!CanContinue(targetArchive))
            return false;

        if (outcome.Error != null)
        {
            showError?.Invoke($"Error verifying archive: {outcome.Error.Message}");
            return false;
        }

        if (!outcome.Succeeded)
            return false;

        showResult?.Invoke(outcome.Result);
        return true;
    }

    public async Task<bool> BuildCollisionTreesAsync(
        Func<(bool Valid, CollTreeVersion Version)> parseVersion,
        Action<string> logError,
        Action<string> showError,
        Action<string> showNotSupported,
        Action<IReadOnlyList<string>> showSkippedModels,
        Action<IReadOnlyList<AssetMODL>> commitAppliedModels,
        Func<byte[], GameVersion, bool, CollTreeVersion, CancellationToken, byte[]> buildModelCollisionData = null)
    {
        ArgumentNullException.ThrowIfNull(parseVersion);
        ArgumentNullException.ThrowIfNull(commitAppliedModels);

        if (!TryCaptureArchive(out Archive targetArchive))
            return false;

        CollTreeVersion collVer;
        List<(AssetMODL Asset, string Name, byte[] Data, GameVersion Game, bool IsNativeData)> models;
        try
        {
            var parsed = parseVersion();
            if (!parsed.Valid)
            {
                logError?.Invoke("Error building collision tree: invalid collision tree version menu tag.");
                if (CanContinue(targetArchive))
                    showError?.Invoke("Error building collision tree: invalid collision tree version.");
                return false;
            }

            collVer = parsed.Version;
            models = targetArchive.Assets
                .OfType<AssetMODL>()
                .Select(m => (Asset: m, Name: m.assetName, Data: m.Data, Game: m.game, IsNativeData: m.IsNativeData))
                .ToList();
        }
        catch (Exception ex)
        {
            logError?.Invoke($"Error preparing collision tree build: {ex.Message}");
            if (CanContinue(targetArchive))
                showError?.Invoke($"Error building collision tree: {ex.Message}");
            return false;
        }

        buildModelCollisionData ??= (data, game, isNative, version, ct) =>
            AssetRenderWareModel.BuildCollisionTreeData(data, game, isNative, version, ct).Data;

        AsyncOperationOutcome<(List<(AssetMODL Asset, byte[] Data)> BuiltResults, List<string> Skipped)> outcome =
            await asyncOperationHost.RunWithProgressAsync(
                "Building Collision PLG...",
                (progress, ct) =>
                {
                    var results = new List<(AssetMODL Asset, byte[] Data)>(models.Count);
                    var skippedModels = new List<string>();

                    for (int i = 0; i < models.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();

                        var item = models[i];
                        progress.Report(OperationProgress.Create(i, models.Count, item.Name));

                        try
                        {
                            byte[] newData = buildModelCollisionData(item.Data, item.Game, item.IsNativeData, collVer, ct);
                            results.Add((item.Asset, newData));
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (NotSupportedException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            skippedModels.Add($"{item.Name} | Reason: {ex.Message}");
                        }

                        progress.Report(OperationProgress.Create(i + 1, models.Count, item.Name));
                    }

                    return Task.FromResult((results, skippedModels));
                },
                cancellable: true,
                initialProgress: OperationProgress.Create(0, models.Count, "Building collision trees..."));

        if (!CanContinue(targetArchive))
            return false;

        if (outcome.Error is NotSupportedException notSupportedEx)
        {
            showNotSupported?.Invoke(notSupportedEx.Message);
            return false;
        }

        if (outcome.Error != null)
        {
            showError?.Invoke($"Error building collision tree: {outcome.Error.Message}");
            return false;
        }

        if (!outcome.Succeeded || !CanContinue(targetArchive))
            return false;

        try
        {
            var (builtResults, skipped) = outcome.Result;
            var liveResults = builtResults
                .Where(result => result.Asset != null && targetArchive.ContainsAsset(result.Asset))
                .ToList();

            if (liveResults.Count > 0)
            {
                using (beginTransactionScope())
                {
                    List<AssetMODL> appliedModels = ApplyBuiltCollisionTrees(targetArchive, liveResults);
                    if (appliedModels.Count > 0)
                        commitAppliedModels(appliedModels);
                }
            }

            if (skipped.Count > 0 && CanContinue(targetArchive))
                showSkippedModels?.Invoke(skipped);

            return true;
        }
        catch (Exception ex)
        {
            if (CanContinue(targetArchive))
                showError?.Invoke($"Error building collision tree: {ex.Message}");
            return false;
        }
    }
}
