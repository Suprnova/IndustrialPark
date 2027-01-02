using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors;

public static class SoundTransferWorkflowCoordinator
{
    public static bool CanStartTransfer(bool isClosed, bool isDisposed, bool isBusy, Archive archive) =>
        !isClosed && !isDisposed && !isBusy && archive != null;

    public static bool TryCaptureSoundData(
        Archive archive,
        AssetSound asset,
        out byte[] soundData,
        out Exception error)
    {
        if (asset == null)
        {
            soundData = null;
            error = new ArgumentNullException(nameof(asset));
            return false;
        }

        return SoundEditorCoordinator.TrySnapshotRawSoundData(
            () => SoundEditorCoordinator.GetRequiredSoundData(archive, asset.assetID, asset.Data),
            out soundData,
            out error);
    }

    public static async Task WriteRawSoundFileAsync(string filePath, byte[] soundData, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(soundData);
        cancellationToken.ThrowIfCancellationRequested();
        await File.WriteAllBytesAsync(filePath, soundData, cancellationToken).ConfigureAwait(false);
    }
    public static bool ApplyRawImport(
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
        if (archive == null || asset == null)
            return false;

        using (suppressTableSync?.Invoke())
        using (beginTransactionScope?.Invoke())
        {
            asset.Data = file;

            if (sendToSndi)
            {
                try
                {
                    archive.SoundManager.AddToSoundInfo(asset);

                    var data = asset.Data;
                    if (ps2Looping && data != null && data.Length >= 32)
                    {
                        Ps2AdpcmHelper.SetLoopingRange(ref data);
                        asset.Data = data;
                    }
                }
                catch (Exception ex)
                {
                    onSndiError?.Invoke(ex);
                }
            }

            asset.InvokePropertyChanged(false);
            SoundEditorCoordinator.TryGetSndiHost(archive)?.NotifyAssetChanged(false);
        }

        onAfterCommit?.Invoke();
        return true;
    }

    public static bool ApplyEncodedSoundImport(
        Archive archive,
        AssetSound asset,
        byte[] encodedData,
        Func<IDisposable> suppressTableSync = null,
        Func<IDisposable> beginTransactionScope = null,
        Action onAfterCommit = null)
    {
        if (archive == null || asset == null || encodedData == null)
            return false;

        using (suppressTableSync?.Invoke())
        using (beginTransactionScope?.Invoke())
        {
            asset.Data = encodedData;
            archive.SoundManager.AddToSoundInfo(asset);

            asset.InvokePropertyChanged(false);
            SoundEditorCoordinator.TryGetSndiHost(archive)?.NotifyAssetChanged(false);
        }

        onAfterCommit?.Invoke();
        return true;
    }

    public static bool ApplyJawData(
        Archive archive,
        AssetSound asset,
        byte[] jawData,
        Func<IDisposable> beginTransactionScope = null,
        Action<Exception> onError = null)
    {
        if (archive == null || asset == null || jawData == null)
            return false;

        try
        {
            using (beginTransactionScope?.Invoke())
            {
                return SoundEditorCoordinator.TryApplyJawData(archive, asset, jawData);
            }
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex);
            return false;
        }
    }

    public static async Task<bool> ExecutePlaybackAsync(
        AsyncOperationRunner operationRunner,
        Func<bool> canBeginPlayback,
        Func<bool> isAssetCurrent,
        Func<bool> shouldRestoreActions,
        Action<bool> setActionsEnabled,
        Func<IProgress<OperationProgress>, CancellationToken, Task> playAsync,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(operationRunner);
        ArgumentNullException.ThrowIfNull(canBeginPlayback);
        ArgumentNullException.ThrowIfNull(isAssetCurrent);
        ArgumentNullException.ThrowIfNull(shouldRestoreActions);
        ArgumentNullException.ThrowIfNull(setActionsEnabled);
        ArgumentNullException.ThrowIfNull(playAsync);

        if (!canBeginPlayback())
            return false;

        setActionsEnabled(false);
        try
        {
            await operationRunner.RunAsync(playAsync);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            if (isAssetCurrent())
                onError?.Invoke(ex);
            return false;
        }
        finally
        {
            if (shouldRestoreActions())
                setActionsEnabled(true);
        }
    }

    public static async Task<AsyncProgressResult<byte[]>> ExecuteEncodedImportAsync(
        Func<bool> canBeginImport,
        Func<bool> isClosed,
        Func<bool> isDisposed,
        Action<SoundEditorImportLabelState> applyLabelState,
        Func<Action, Task<AsyncProgressResult<byte[]>>> runGuardedAsync)
    {
        ArgumentNullException.ThrowIfNull(canBeginImport);
        ArgumentNullException.ThrowIfNull(isClosed);
        ArgumentNullException.ThrowIfNull(isDisposed);
        ArgumentNullException.ThrowIfNull(applyLabelState);
        ArgumentNullException.ThrowIfNull(runGuardedAsync);

        if (!canBeginImport())
            return new AsyncProgressResult<byte[]>(Executed: false, Canceled: false, Value: null, Error: null);

        SoundEditorImportLabelState labelState = SoundEditorImportLabelState.InProgress;
        applyLabelState(labelState);

        bool onFinallyInvoked = false;
        AsyncProgressResult<byte[]> result = new(Executed: false, Canceled: false, Value: null, Error: null);
        try
        {
            result = await runGuardedAsync(() => onFinallyInvoked = true);
            return result;
        }
        finally
        {
            bool closed = isClosed();
            bool disposed = isDisposed();
            if (SoundEditorCoordinator.ShouldRestoreImportLabels(closed, disposed, result.Executed, onFinallyInvoked))
            {
                applyLabelState(SoundEditorCoordinator.ResolveImportLabelState(
                    labelState,
                    importCompleted: true,
                    executed: result.Executed,
                    isClosed: closed,
                    isDisposed: disposed));
            }
        }
    }
}
