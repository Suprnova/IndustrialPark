using IndustrialPark.Archives;
using System;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed class ArchiveMediaTransferGuard
{
    private readonly AsyncProgressOperationHost asyncOperationHost;
    private readonly Func<bool> isDisposed;
    private readonly Func<bool> isDisposing;
    private readonly Func<bool> isClosing;
    private readonly Func<Archive> getCurrentArchive;

    public ArchiveMediaTransferGuard(
        AsyncProgressOperationHost asyncOperationHost,
        Func<bool> isDisposed,
        Func<bool> isDisposing,
        Func<bool> isClosing,
        Func<Archive> getCurrentArchive)
    {
        ArgumentNullException.ThrowIfNull(asyncOperationHost);
        ArgumentNullException.ThrowIfNull(getCurrentArchive);

        this.asyncOperationHost = asyncOperationHost;
        this.isDisposed = isDisposed ?? (() => false);
        this.isDisposing = isDisposing ?? (() => false);
        this.isClosing = isClosing ?? (() => false);
        this.getCurrentArchive = getCurrentArchive;
    }

    public AsyncProgressOperationHost AsyncOperationHost => asyncOperationHost;

    public bool TryCaptureArchive(out Archive targetArchive)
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

    public bool TryPromptWithGuard<TResult>(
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

    public bool TryPromptWithGuard<TResult>(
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

    public bool CanContinue(Archive expectedArchive) =>
        ArchiveEditorAsyncGuard.CanContinue(
            isDisposed(),
            isDisposing(),
            isClosing(),
            requireArchive: true,
            archive: getCurrentArchive(),
            expectedArchive: expectedArchive);

    public bool TryCompleteOutcome<TResult>(
        Archive targetArchive,
        AsyncOperationOutcome<TResult> outcome,
        string errorPrefix,
        Action<string> showError,
        out TResult result)
    {
        result = default;
        if (!CanContinue(targetArchive))
            return false;

        if (!outcome.Executed || outcome.Canceled)
            return false;

        if (outcome.Error != null)
        {
            showError?.Invoke($"{errorPrefix}{outcome.Error.Message}");
            return false;
        }

        if (!outcome.Succeeded)
            return false;

        result = outcome.Result;
        return true;
    }

    public bool CompleteOutcome<TResult>(
        Archive targetArchive,
        AsyncOperationOutcome<TResult> outcome,
        string errorPrefix,
        Action<string> showError,
        Action<TResult> onSucceeded = null)
    {
        if (!TryCompleteOutcome(targetArchive, outcome, errorPrefix, showError, out TResult result))
            return false;

        onSucceeded?.Invoke(result);
        return true;
    }
}
