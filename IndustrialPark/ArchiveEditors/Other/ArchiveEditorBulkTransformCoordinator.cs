using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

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

    public static bool TryResolveScaleTransactionParticipants(
        ArchiveEditor targetEditor,
        ArchiveModelTransformer.PreparedApplyScale prepared,
        IEnumerable<ArchiveEditor> openEditors,
        out List<ArchiveEditor> participants,
        Func<ArchiveEditor, bool> isBusyOrClosing = null)
    {
        participants = new List<ArchiveEditor>();
        if (targetEditor == null)
            return false;

        var busyCheck = isBusyOrClosing ?? (static ae => ae.IsBusyOrClosing);
        participants.Add(targetEditor);

        if (prepared?.BakedModels == null || prepared.BakedModels.Count == 0)
            return true;

        var editors = openEditors?.Where(ae => ae != null).ToArray() ?? Array.Empty<ArchiveEditor>();
        foreach (var baked in prepared.BakedModels)
        {
            Archive ownerArchive = baked?.OwnerArchive;
            if (ownerArchive == null || targetEditor.IsSameArchive(ownerArchive))
                continue;

            ArchiveEditor ownerEditor = editors.FirstOrDefault(ae => ae.IsSameArchive(ownerArchive));
            if (ownerEditor == null || busyCheck(ownerEditor))
            {
                participants.Clear();
                return false;
            }

            if (!participants.Contains(ownerEditor))
                participants.Add(ownerEditor);
        }

        return true;
    }

    public async Task<AsyncOperationOutcome<bool>> ApplyScaleAsync<TSnapshot, TPrepared>(
        Func<Archive, ApplyScaleRequest> promptScale,
        Func<Archive, ApplyScaleRequest, TSnapshot> captureSnapshot,
        Func<TSnapshot, TPrepared> prepareScale,
        Func<Archive, TPrepared, List<AssetHost>> applyPreparedScale,
        Action<IReadOnlyList<AssetHost>> commitAssetPropertyChanges,
        Action recalculateAllMatrices = null,
        Action<TPrepared> onCompleted = null,
        Func<Archive, TPrepared, bool> canCommitPrepared = null,
        Func<Archive, TPrepared, IDisposable> beginPreparedTransactionScope = null)
    {
        ArgumentNullException.ThrowIfNull(promptScale);
        ArgumentNullException.ThrowIfNull(captureSnapshot);
        ArgumentNullException.ThrowIfNull(prepareScale);
        ArgumentNullException.ThrowIfNull(applyPreparedScale);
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

        if (request == null || !CanContinueWhenIdle(targetArchive))
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: null);

        TSnapshot snapshot;
        try
        {
            snapshot = captureSnapshot(targetArchive, request);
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

        if (!CanContinueWhenIdle(targetArchive))
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: null);

        List<AssetHost> mutatedHosts = [];
        try
        {
            AsyncOperationOutcome<TPrepared> prepareOutcome = await asyncOperationHost.RunWithProgressAsync(
                ApplyScaleOperationName,
                (_, _) => Task.FromResult(prepareScale(snapshot)),
                cancellable: false,
                initialProgress: OperationProgress.Indeterminate("Applying scale..."),
                reportError: false);

            if (!prepareOutcome.Executed)
                return NotExecutedOutcome;

            if (prepareOutcome.Canceled)
                return new AsyncOperationOutcome<bool>(Executed: true, Canceled: true, Result: false, Error: null);

            if (prepareOutcome.Error != null)
            {
                ReportErrorIfAvailable(ApplyScaleOperationName, prepareOutcome.Error);
                return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: prepareOutcome.Error);
            }

            if (!CanContinueWhenIdle(targetArchive))
                return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: null);

            TPrepared prepared = prepareOutcome.Result;
            if (canCommitPrepared != null && !canCommitPrepared(targetArchive, prepared))
                return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: null);

            using (beginPreparedTransactionScope != null
                ? beginPreparedTransactionScope(targetArchive, prepared)
                : beginTransactionScope())
            {
                mutatedHosts = applyPreparedScale(targetArchive, prepared) ?? [];
                if (mutatedHosts.Count > 0 && CanContinue(targetArchive))
                    commitAssetPropertyChanges(mutatedHosts);
            }

            if (mutatedHosts.Count > 0 && CanContinue(targetArchive))
                recalculateAllMatrices?.Invoke();

            if (CanContinue(targetArchive))
                onCompleted?.Invoke(prepared);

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

    public async Task<AsyncOperationOutcome<bool>> ConvertArchiveAsync<TSnapshot, TPrepared>(
        Func<Archive, ArchiveHeaderEditResult?> promptArchiveHeader,
        Func<Archive, ArchiveHeaderEditResult, TSnapshot> captureSnapshot,
        Func<TSnapshot, TPrepared> prepareConversion,
        Func<Archive, TPrepared, IReadOnlyList<string>> applyPreparedConversion,
        Action<Archive, IReadOnlyList<string>> onConverted = null)
    {
        ArgumentNullException.ThrowIfNull(promptArchiveHeader);
        ArgumentNullException.ThrowIfNull(captureSnapshot);
        ArgumentNullException.ThrowIfNull(prepareConversion);
        ArgumentNullException.ThrowIfNull(applyPreparedConversion);

        if (!TryCaptureTargetArchive(out Archive targetArchive))
            return NotExecutedOutcome;

        ArchiveHeaderEditResult? headerEdit;
        try
        {
            headerEdit = promptArchiveHeader(targetArchive);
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

        if (!headerEdit.HasValue || !CanContinueWhenIdle(targetArchive))
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: null);

        TSnapshot snapshot;
        try
        {
            snapshot = captureSnapshot(targetArchive, headerEdit.Value);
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

        if (!CanContinueWhenIdle(targetArchive))
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: null);

        IReadOnlyList<string> unconvertableList;
        try
        {
            AsyncOperationOutcome<TPrepared> prepareOutcome = await asyncOperationHost.RunWithProgressAsync(
                ConvertArchiveOperationName,
                (_, _) => Task.FromResult(prepareConversion(snapshot)),
                cancellable: false,
                initialProgress: OperationProgress.Indeterminate("Converting archive..."),
                reportError: false);

            if (!prepareOutcome.Executed)
                return NotExecutedOutcome;

            if (prepareOutcome.Canceled)
                return new AsyncOperationOutcome<bool>(Executed: true, Canceled: true, Result: false, Error: null);

            if (prepareOutcome.Error != null)
            {
                ReportErrorIfAvailable(ConvertArchiveOperationName, prepareOutcome.Error);
                return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: prepareOutcome.Error);
            }

            if (!CanContinueWhenIdle(targetArchive))
                return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: null);

            using (beginTransactionScope())
            {
                unconvertableList = applyPreparedConversion(targetArchive, prepareOutcome.Result) ?? Array.Empty<string>();
            }

            if (CanContinue(targetArchive))
                onConverted?.Invoke(targetArchive, unconvertableList);

            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: true, Error: null);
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

    public async Task<AsyncOperationOutcome<bool>> MergeSimilarAssetsAsync<TSnapshot, TPrepared>(
        Func<Archive, TSnapshot> captureSnapshot,
        Func<TSnapshot, TPrepared> prepareMerge,
        Action<Archive, TPrepared> applyPreparedMerge)
    {
        ArgumentNullException.ThrowIfNull(captureSnapshot);
        ArgumentNullException.ThrowIfNull(prepareMerge);
        ArgumentNullException.ThrowIfNull(applyPreparedMerge);

        if (!TryCaptureTargetArchive(out Archive targetArchive))
            return NotExecutedOutcome;

        TSnapshot snapshot;
        try
        {
            snapshot = captureSnapshot(targetArchive);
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

        if (!CanContinue(targetArchive))
            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: null);

        try
        {
            AsyncOperationOutcome<TPrepared> prepareOutcome = await asyncOperationHost.RunWithProgressAsync(
                MergeSimilarAssetsOperationName,
                (_, _) => Task.FromResult(prepareMerge(snapshot)),
                cancellable: false,
                initialProgress: OperationProgress.Indeterminate("Merging similar assets..."),
                reportError: false);

            if (!prepareOutcome.Executed)
                return NotExecutedOutcome;

            if (prepareOutcome.Canceled)
                return new AsyncOperationOutcome<bool>(Executed: true, Canceled: true, Result: false, Error: null);

            if (prepareOutcome.Error != null)
            {
                ReportErrorIfAvailable(MergeSimilarAssetsOperationName, prepareOutcome.Error);
                return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: prepareOutcome.Error);
            }

            if (!CanContinue(targetArchive))
                return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: false, Error: null);

            using (beginTransactionScope())
            {
                applyPreparedMerge(targetArchive, prepareOutcome.Result);
            }

            return new AsyncOperationOutcome<bool>(Executed: true, Canceled: false, Result: true, Error: null);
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

    private bool CanContinueWhenIdle(Archive expectedArchive) =>
        ArchiveEditorAsyncGuard.CanContinueWhenIdle(
            isIoRunning() || asyncOperationHost.IsRunning,
            isDisposed(),
            isDisposing(),
            isClosing(),
            requireArchive: true,
            archive: getCurrentArchive(),
            expectedArchive: expectedArchive);
}
