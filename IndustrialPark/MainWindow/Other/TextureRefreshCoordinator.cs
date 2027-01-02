using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialPark.MainWindow.Other;

public static class TextureRefreshCoordinator
{
    public static async Task<ArchiveIoOutcome<PreDecodedTextureBatch>> RefreshAsync(
        ArchiveIoCoordinator ioCoordinator,
        IReadOnlyList<AssetRWTX> textures,
        Func<IEnumerable<AssetRWTX>, CancellationToken, PreDecodedTextureBatch> preDecode,
        Action clearTextures,
        Action<PreDecodedTextureBatch> uploadTextures,
        Action recalculateMatrices,
        Func<bool> isDisposed = null,
        Action<IReadOnlyList<TextureDecodeError>> onDecodeErrors = null,
        Action<Exception> onError = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ioCoordinator);
        ArgumentNullException.ThrowIfNull(textures);
        ArgumentNullException.ThrowIfNull(preDecode);
        ArgumentNullException.ThrowIfNull(clearTextures);
        ArgumentNullException.ThrowIfNull(uploadTextures);
        ArgumentNullException.ThrowIfNull(recalculateMatrices);

        if (ioCoordinator.IsRunning)
            return new ArchiveIoOutcome<PreDecodedTextureBatch>(Executed: false, Canceled: false, Result: null, Error: null);

        ArchiveIoOutcome<PreDecodedTextureBatch> outcome = await ioCoordinator.RunAsync(
            "Refreshing Textures",
            (_, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(preDecode(textures, ct));
            },
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Refreshing textures..."),
            cancellationToken: cancellationToken);

        if (!outcome.Executed || outcome.Canceled)
        {
            outcome.Result?.ReleaseBuffers();
            return outcome;
        }

        if (outcome.Error != null)
        {
            outcome.Result?.ReleaseBuffers();
            if (isDisposed?.Invoke() != true)
                onError?.Invoke(outcome.Error);
            return outcome;
        }

        if (isDisposed?.Invoke() == true)
        {
            outcome.Result?.ReleaseBuffers();
            return outcome;
        }

        Exception commitError = null;
        try
        {
            clearTextures();
            uploadTextures(outcome.Result);
            recalculateMatrices();

            if (outcome.Result?.Errors is { Count: > 0 } errors)
                onDecodeErrors?.Invoke(errors);
        }
        catch (Exception ex)
        {
            commitError = ex;
        }
        finally
        {
            outcome.Result?.ReleaseBuffers();
        }

        if (commitError != null)
        {
            if (isDisposed?.Invoke() != true)
                onError?.Invoke(commitError);
            return outcome with { Error = commitError };
        }

        return outcome;
    }
}
