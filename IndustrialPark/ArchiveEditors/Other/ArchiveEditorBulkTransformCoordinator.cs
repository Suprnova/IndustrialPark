using IndustrialPark.Archives;
using IndustrialPark.Async;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors;

public sealed record ApplyScaleRequest(
    Vector3 Scale,
    IReadOnlyCollection<AssetType> AssetTypes,
    bool BakeEntityUnproportionalScales,
    bool BakeNpcVilScales);

public sealed class ArchiveEditorBulkTransformCoordinator
{
    private const string ApplyScaleOperationName = "Apply Scale";
    private const string ConvertArchiveOperationName = "Convert Archive";
    private const string MergeSimilarAssetsOperationName = "Merge Similar Assets";

    private static readonly AsyncOperationOutcome<bool> NotExecutedOutcome =
        new(Executed: false, Canceled: false, Result: false, Error: null);

    private readonly AsyncProgressOperationHost asyncOperationHost;
    private readonly Func<bool> isIoRunning;
    private readonly Func<bool> isDisposed;
    private readonly Func<bool> isDisposing;
    private readonly Func<bool> isClosing;
    private readonly Func<Archive> getCurrentArchive;
    private readonly Func<IDisposable> beginTransactionScope;

    public ArchiveEditorBulkTransformCoordinator(
        AsyncProgressOperationHost asyncOperationHost,
        Func<bool> isIoRunning,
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
        this.isIoRunning = isIoRunning ?? (() => false);
        this.isDisposed = isDisposed ?? (() => false);
        this.isDisposing = isDisposing ?? (() => false);
        this.isClosing = isClosing ?? (() => false);
        this.getCurrentArchive = getCurrentArchive;
        this.beginTransactionScope = beginTransactionScope;
    }

    public async Task<AsyncOperationOutcome<bool>> ApplyScaleAsync(
        Func<Archive, ApplyScaleRequest> promptScale,
        Func<Archive, ApplyScaleRequest, List<AssetHost>> applyScale,
        Action<IReadOnlyList<AssetHost>> commitAssetPropertyChanges,
        Action recalculateAllMatrices = null)
    {
        ArgumentNullException.ThrowIfNull(promptScale);
        ArgumentNullException.ThrowIfNull(applyScale);
        ArgumentNullException.ThrowIfNull(commitAssetPropertyChanges);

        if (!TryCaptureTargetArchive(out Archive targetArchive))
            return NotExecutedOutcome;

        ApplyScaleRequest request;
        try
        {
            request = promptScale(targetArchive);
        }
        catch (OperationCanceledException)
        {
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: true, Result: false, Error: null);
        }
        catch (Exception ex)
        {
            ReportErrorIfAvailable(ApplyScaleOperationName, ex);
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: ex);
        }

        if (request == null || !CanContinue(targetArchive))
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: null);

        List<AssetHost> mutatedHosts = [];
        try
        {
            using (beginTransactionScope())
            {
                AsyncOperationOutcome<List<AssetHost>> scaleOutcome = await asyncOperationHost.RunWithProgressAsync(
                    ApplyScaleOperationName,
                    (_, _) => Task.FromResult(applyScale(targetArchive, request) ?? []),
                    cancellable: false,
                    initialProgress: OperationProgress.Indeterminate("Applying scale..."),
                    reportError: false);

                if (!scaleOutcome.Executed)
                    return NotExecutedOutcome;

                if (scaleOutcome.Canceled)
                    return new AsyncOperationOutcome<bool>(Executed: true, Canceled: true, Result: false, Error: null);

                if (scaleOutcome.Error != null)
                {
                    ReportErrorIfAvailable(ApplyScaleOperationName, scaleOutcome.Error);
                    return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: scaleOutcome.Error);
                }

                mutatedHosts = scaleOutcome.Result ?? [];
                if (mutatedHosts.Count > 0 && CanContinue(targetArchive))
                    commitAssetPropertyChanges(mutatedHosts);
            }

            if (mutatedHosts.Count > 0 && CanContinue(targetArchive))
                recalculateAllMatrices?.Invoke();

            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: true, Error: null);
        }
        catch (OperationCanceledException)
        {
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: true, Result: false, Error: null);
        }
        catch (Exception ex)
        {
            ReportErrorIfAvailable(ApplyScaleOperationName, ex);
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: ex);
        }
    }

    public async Task<AsyncOperationOutcome<bool>> ConvertArchiveAsync(
        Func<Archive, (bool Converted, IEnumerable<string> Unconvertable)> convertArchive,
        Action<Archive, IReadOnlyList<string>> onConverted = null)
    {
        ArgumentNullException.ThrowIfNull(convertArchive);

        if (!TryCaptureTargetArchive(out Archive targetArchive))
            return NotExecutedOutcome;

        bool converted;
        IReadOnlyList<string> unconvertableList;
        try
        {
            using (beginTransactionScope())
            {
                AsyncOperationOutcome<(bool Converted, IReadOnlyList<string> Unconvertable)> convertOutcome =
                    await asyncOperationHost.RunWithProgressAsync(
                        ConvertArchiveOperationName,
                        (_, _) =>
                        {
                            var (isConverted, unconvertable) = convertArchive(targetArchive);
                            IReadOnlyList<string> materialized = unconvertable != null
                                ? unconvertable.ToArray()
                                : Array.Empty<string>();
                            return Task.FromResult((isConverted, materialized));
                        },
                        cancellable: false,
                        initialProgress: OperationProgress.Indeterminate("Converting archive..."),
                        reportError: false);

                if (!convertOutcome.Executed)
                    return NotExecutedOutcome;

                if (convertOutcome.Canceled)
                    return new AsyncOperationOutcome<bool>(Executed: true, Canceled: true, Result: false, Error: null);

                if (convertOutcome.Error != null)
                {
                    ReportErrorIfAvailable(ConvertArchiveOperationName, convertOutcome.Error);
                    return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: convertOutcome.Error);
                }

                converted = convertOutcome.Result.Converted;
                unconvertableList = convertOutcome.Result.Unconvertable ?? Array.Empty<string>();
            }

            if (converted && CanContinue(targetArchive))
                onConverted?.Invoke(targetArchive, unconvertableList);

            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: converted, Error: null);
        }
        catch (OperationCanceledException)
        {
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: true, Result: false, Error: null);
        }
        catch (Exception ex)
        {
            ReportErrorIfAvailable(ConvertArchiveOperationName, ex);
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: ex);
        }
    }

    public async Task<AsyncOperationOutcome<bool>> MergeSimilarAssetsAsync(
        Action<Archive> mergeSimilarAssets)
    {
        ArgumentNullException.ThrowIfNull(mergeSimilarAssets);

        if (!TryCaptureTargetArchive(out Archive targetArchive))
            return NotExecutedOutcome;

        try
        {
            AsyncOperationOutcome<bool> mergeOutcome;
            using (beginTransactionScope())
            {
                mergeOutcome = await asyncOperationHost.RunWithProgressAsync(
                    MergeSimilarAssetsOperationName,
                    (_, _) =>
                    {
                        mergeSimilarAssets(targetArchive);
                        return Task.CompletedTask;
                    },
                    cancellable: false,
                    initialProgress: OperationProgress.Indeterminate("Merging similar assets..."),
                    reportError: false);
            }

            if (mergeOutcome.Error != null)
                ReportErrorIfAvailable(MergeSimilarAssetsOperationName, mergeOutcome.Error);

            return mergeOutcome;
        }
        catch (OperationCanceledException)
        {
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: true, Result: false, Error: null);
        }
        catch (Exception ex)
        {
            ReportErrorIfAvailable(MergeSimilarAssetsOperationName, ex);
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: ex);
        }
    }

    private void ReportErrorIfAvailable(string operationName, Exception error)
    {
        if (error == null || isDisposed() || isDisposing() || isClosing())
            return;

        asyncOperationHost.ReportError(operationName, error);
    }

    private bool TryCaptureTargetArchive(out Archive targetArchive)
    {
        targetArchive = null;

        if (isIoRunning() || asyncOperationHost.IsRunning)
            return false;

        Archive currentArchive = getCurrentArchive();
        if (!ArchiveEditorAsyncGuard.CanContinue(
                isDisposed(),
                isDisposing(),
                isClosing(),
                requireArchive: true,
                archive: currentArchive))
        {
            return false;
        }

        targetArchive = currentArchive;
        return true;
    }

    private bool CanContinue(Archive expectedArchive) =>
        ArchiveEditorAsyncGuard.CanContinue(
            isDisposed(),
            isDisposing(),
            isClosing(),
            requireArchive: true,
            archive: getCurrentArchive(),
            expectedArchive: expectedArchive);
}
