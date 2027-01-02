using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors;

public enum SoundEditorWorkflowState
{
    Idle,
    Playing,
    Importing,
    Closed
}

public sealed class SoundEditorWorkflowController
{
    private readonly Func<bool> isClosed;
    private readonly Func<bool> isDisposedOrDisposing;
    private readonly Func<bool> isOperationRunning;
    private readonly Func<bool> isProgressRunning;
    private readonly Func<Action> getStopSoundAction;
    private readonly Action<string> showError;
    private readonly Action<string> showWarning;
    private bool isPlaybackActive;
    private bool isEncodedImportActive;

    public SoundEditorWorkflowController(
        Func<bool> isClosed,
        Func<bool> isDisposedOrDisposing,
        Func<bool> isOperationRunning,
        Func<bool> isProgressRunning,
        Func<Action> getStopSoundAction = null,
        Action<string> showError = null,
        Action<string> showWarning = null)
    {
        this.isClosed = isClosed ?? throw new ArgumentNullException(nameof(isClosed));
        this.isDisposedOrDisposing = isDisposedOrDisposing ?? throw new ArgumentNullException(nameof(isDisposedOrDisposing));
        this.isOperationRunning = isOperationRunning ?? throw new ArgumentNullException(nameof(isOperationRunning));
        this.isProgressRunning = isProgressRunning ?? throw new ArgumentNullException(nameof(isProgressRunning));
        this.getStopSoundAction = getStopSoundAction;
        this.showError = showError;
        this.showWarning = showWarning;
    }

    public bool IsClosed => isClosed();
    public bool IsDisposedOrDisposing => isDisposedOrDisposing();
    public bool IsAlive => !IsClosed && !IsDisposedOrDisposing;
    public bool IsOperationRunning => isOperationRunning();
    public bool IsProgressRunning => isProgressRunning();
    public bool IsModalActionBusy => IsOperationRunning || IsProgressRunning;

    public SoundEditorWorkflowState WorkflowState =>
        !IsAlive ? SoundEditorWorkflowState.Closed :
        isEncodedImportActive ? SoundEditorWorkflowState.Importing :
        isPlaybackActive ? SoundEditorWorkflowState.Playing :
        SoundEditorWorkflowState.Idle;

    public bool CanStartTransfer(Archive archive, AssetHost assetHost) =>
        SoundTransferWorkflowCoordinator.CanStartTransfer(IsClosed, IsDisposedOrDisposing, IsModalActionBusy, archive) &&
        assetHost != null;

    public bool CanStartPlayback(Archive archive, AssetHost assetHost) =>
        CanBeginPlayback() && assetHost != null && archive != null;

    public bool CanBeginPlayback() =>
        SoundEditorCoordinator.CanBeginSoundPlayback(IsClosed, IsDisposedOrDisposing, IsModalActionBusy);

    public bool ShouldRestoreActionsAfterPlayback() =>
        SoundEditorCoordinator.ShouldRestoreSoundActionsAfterPlayback(IsClosed, IsDisposedOrDisposing, IsModalActionBusy);

    public bool CanBeginEncodedImport() =>
        SoundEditorCoordinator.CanBeginSoundImport(IsClosed, IsDisposedOrDisposing, IsModalActionBusy);

    public bool TryShowError(string message)
    {
        if (!IsAlive || string.IsNullOrEmpty(message))
            return false;

        showError?.Invoke(message);
        return true;
    }

    public bool TryShowWarning(string message)
    {
        if (!IsAlive || string.IsNullOrEmpty(message))
            return false;

        showWarning?.Invoke(message);
        return true;
    }

    public bool StopSound()
    {
        Action stopAction = getStopSoundAction?.Invoke();
        if (stopAction == null)
            return false;

        stopAction();
        return true;
    }

    public bool ApplyRawImport(
        Archive archive,
        AssetSound asset,
        byte[] file,
        bool sendToSndi,
        bool ps2Looping,
        Func<IDisposable> suppressTableSync = null,
        Func<IDisposable> beginTransactionScope = null,
        Action<Exception> onSndiError = null,
        Action onAfterCommit = null)
    {
        if (!IsAlive || archive == null || asset == null)
            return false;

        return SoundTransferWorkflowCoordinator.ApplyRawImport(
            archive,
            asset,
            file,
            sendToSndi,
            ps2Looping,
            suppressTableSync: suppressTableSync,
            beginTransactionScope: beginTransactionScope,
            onSndiError: ex =>
            {
                if (onSndiError != null)
                    onSndiError(ex);
                else
                    TryShowError(ex.Message);
            },
            onAfterCommit: onAfterCommit);
    }

    public bool ApplyJawData(
        Archive archive,
        AssetSound asset,
        byte[] jawData,
        Func<IDisposable> beginTransactionScope = null)
    {
        if (!IsAlive || jawData == null || archive == null || asset == null)
            return false;

        bool errorShown = false;
        bool applied = SoundTransferWorkflowCoordinator.ApplyJawData(
            archive,
            asset,
            jawData,
            beginTransactionScope: beginTransactionScope,
            onError: ex =>
            {
                errorShown = true;
                TryShowError($"Unable to apply JAW data: {ex.Message}");
            });

        if (!applied && !errorShown)
            TryShowError("Unable to apply JAW data because the archive's JAW table could not be parsed as an editable JAW asset.");

        return applied;
    }

    public async Task<bool> ExecutePlaybackAsync(
        AsyncOperationRunner operationRunner,
        Func<bool> isAssetCurrent,
        Action<bool> setActionsEnabled,
        Func<IProgress<OperationProgress>, CancellationToken, Task> playAsync,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(operationRunner);
        ArgumentNullException.ThrowIfNull(isAssetCurrent);
        ArgumentNullException.ThrowIfNull(setActionsEnabled);
        ArgumentNullException.ThrowIfNull(playAsync);

        return await SoundTransferWorkflowCoordinator.ExecutePlaybackAsync(
            operationRunner,
            canBeginPlayback: () => CanBeginPlayback() && isAssetCurrent(),
            isAssetCurrent: isAssetCurrent,
            shouldRestoreActions: ShouldRestoreActionsAfterPlayback,
            setActionsEnabled: setActionsEnabled,
            playAsync: async (progress, ct) =>
            {
                isPlaybackActive = true;
                try
                {
                    await playAsync(progress, ct);
                }
                finally
                {
                    isPlaybackActive = false;
                }
            },
            onError: onError);
    }

    public async Task<AsyncProgressResult<byte[]>> ExecuteEncodedImportAsync(
        Action<SoundEditorImportLabelState> applyLabelState,
        Func<Action, Task<AsyncProgressResult<byte[]>>> runGuardedAsync)
    {
        ArgumentNullException.ThrowIfNull(applyLabelState);
        ArgumentNullException.ThrowIfNull(runGuardedAsync);

        return await SoundTransferWorkflowCoordinator.ExecuteEncodedImportAsync(
            canBeginImport: CanBeginEncodedImport,
            isClosed: isClosed,
            isDisposed: isDisposedOrDisposing,
            applyLabelState: applyLabelState,
            runGuardedAsync: async markFinallyInvoked =>
            {
                isEncodedImportActive = true;
                try
                {
                    return await runGuardedAsync(markFinallyInvoked);
                }
                finally
                {
                    isEncodedImportActive = false;
                }
            });
    }
}
