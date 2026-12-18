using IndustrialPark.Archives;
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

    public Task<AsyncOperationOutcome<bool>> ApplyScaleAsync(
        Func<Archive, ApplyScaleRequest> promptScale,
        Func<Archive, ApplyScaleRequest, List<AssetHost>> applyScale,
        Action<IReadOnlyList<AssetHost>> commitAssetPropertyChanges,
        Action recalculateAllMatrices = null)
    {
        ArgumentNullException.ThrowIfNull(promptScale);
        ArgumentNullException.ThrowIfNull(applyScale);
        ArgumentNullException.ThrowIfNull(commitAssetPropertyChanges);

        if (!TryCaptureTargetArchive(out Archive targetArchive))
            return Task.FromResult(NotExecutedOutcome);

        return asyncOperationHost.RunGuardedAsync(() =>
        {
            if (!CanContinue(targetArchive))
                return Task.FromResult(false);

            ApplyScaleRequest request = promptScale(targetArchive);
            if (request == null || !CanContinue(targetArchive))
                return Task.FromResult(false);

            List<AssetHost> mutatedHosts;
            using (beginTransactionScope())
            {
                mutatedHosts = applyScale(targetArchive, request) ?? [];
                if (mutatedHosts.Count > 0)
                    commitAssetPropertyChanges(mutatedHosts);
            }

            if (mutatedHosts.Count > 0 && CanContinue(targetArchive))
                recalculateAllMatrices?.Invoke();

            return Task.FromResult(true);
        });
    }

    public Task<AsyncOperationOutcome<bool>> ConvertArchiveAsync(
        Func<Archive, (bool Converted, IEnumerable<string> Unconvertable)> convertArchive,
        Action<Archive, IReadOnlyList<string>> onConverted = null)
    {
        ArgumentNullException.ThrowIfNull(convertArchive);

        if (!TryCaptureTargetArchive(out Archive targetArchive))
            return Task.FromResult(NotExecutedOutcome);

        return asyncOperationHost.RunGuardedAsync(() =>
        {
            if (!CanContinue(targetArchive))
                return Task.FromResult(false);

            bool converted;
            IReadOnlyList<string> unconvertableList = Array.Empty<string>();
            using (beginTransactionScope())
            {
                var (isConverted, unconvertable) = convertArchive(targetArchive);
                converted = isConverted;
                if (unconvertable != null)
                    unconvertableList = unconvertable.ToArray();
            }

            if (converted && CanContinue(targetArchive))
                onConverted?.Invoke(targetArchive, unconvertableList);

            return Task.FromResult(converted);
        });
    }

    public Task<AsyncOperationOutcome<bool>> MergeSimilarAssetsAsync(
        Action<Archive> mergeSimilarAssets)
    {
        ArgumentNullException.ThrowIfNull(mergeSimilarAssets);

        if (!TryCaptureTargetArchive(out Archive targetArchive))
            return Task.FromResult(NotExecutedOutcome);

        return asyncOperationHost.RunGuardedAsync(() =>
        {
            if (!CanContinue(targetArchive))
                return Task.FromResult(false);

            using (beginTransactionScope())
            {
                mergeSimilarAssets(targetArchive);
            }

            return Task.FromResult(true);
        });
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
