using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors;

public sealed class InternalEditorAsyncGuardRunner
{
    private readonly Func<bool> isClosed;
    private readonly Func<bool> isDisposedOrDisposing;
    private readonly Func<bool> isModalActionBusy;
    private readonly Func<long> getAssetGeneration;
    private readonly Func<AssetHost> getAssetHost;
    private readonly Func<Archive> getArchive;

    public InternalEditorAsyncGuardRunner(
        Func<bool> isClosed,
        Func<bool> isDisposedOrDisposing,
        Func<bool> isModalActionBusy,
        Func<long> getAssetGeneration,
        Func<AssetHost> getAssetHost,
        Func<Archive> getArchive)
    {
        this.isClosed = isClosed ?? throw new ArgumentNullException(nameof(isClosed));
        this.isDisposedOrDisposing = isDisposedOrDisposing ?? throw new ArgumentNullException(nameof(isDisposedOrDisposing));
        this.isModalActionBusy = isModalActionBusy ?? throw new ArgumentNullException(nameof(isModalActionBusy));
        this.getAssetGeneration = getAssetGeneration ?? throw new ArgumentNullException(nameof(getAssetGeneration));
        this.getAssetHost = getAssetHost ?? throw new ArgumentNullException(nameof(getAssetHost));
        this.getArchive = getArchive ?? throw new ArgumentNullException(nameof(getArchive));
    }

    public EditorModalContext CaptureModalContext() =>
        new(getAssetGeneration(), getAssetHost(), getArchive());

    public bool CanContinueModalAction(
        EditorModalContext context,
        bool requireArchive = false,
        bool? isBusyOverride = null) =>
        InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed(),
            isDisposedOrDisposing(),
            isBusyOverride ?? isModalActionBusy(),
            getAssetGeneration(),
            getAssetHost(),
            getArchive(),
            requireArchive);

    public bool IsAssetCurrent(long capturedGeneration, AssetHost expectedHost) =>
        !isClosed() &&
        !isDisposedOrDisposing() &&
        getAssetGeneration() == capturedGeneration &&
        ReferenceEquals(getAssetHost(), expectedHost);

    public Task<AsyncProgressResult<bool>> RunAssetGuardedAsync(
        AsyncProgressCoordinator coordinator,
        string title,
        Func<IProgress<OperationProgress>, CancellationToken, Task> work,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default,
        Action<OperationProgress> onProgress = null,
        Action onSuccess = null,
        Action<Exception> onError = null,
        Action onFinally = null,
        Archive expectedArchive = null,
        EditorModalContext? modalContext = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(work);

        return RunAssetGuardedAsync<bool>(
            coordinator,
            title,
            async (progress, ct) =>
            {
                await work(progress, ct).ConfigureAwait(false);
                return true;
            },
            cancellable: cancellable,
            initialProgress: initialProgress,
            cancellationToken: cancellationToken,
            onProgress: onProgress,
            onSuccess: onSuccess != null ? _ => onSuccess() : null,
            onError: onError,
            onFinally: onFinally,
            expectedArchive: expectedArchive,
            modalContext: modalContext);
    }

    public Task<AsyncProgressResult<T>> RunAssetGuardedAsync<T>(
        AsyncProgressCoordinator coordinator,
        string title,
        Func<IProgress<OperationProgress>, CancellationToken, Task<T>> work,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default,
        Action<OperationProgress> onProgress = null,
        Action<T> onSuccess = null,
        Action<Exception> onError = null,
        Action onFinally = null,
        Archive expectedArchive = null,
        EditorModalContext? modalContext = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(work);

        long capturedGeneration = modalContext?.Generation ?? getAssetGeneration();
        AssetHost expectedHost = modalContext.HasValue ? modalContext.Value.ExpectedHost : getAssetHost();
        Archive resolvedExpectedArchive = expectedArchive ?? modalContext?.ExpectedArchive;
        bool IsStillCurrent() =>
            IsAssetCurrent(capturedGeneration, expectedHost) &&
            (resolvedExpectedArchive == null || ReferenceEquals(getArchive(), resolvedExpectedArchive));

        if (modalContext.HasValue && !IsStillCurrent())
            return Task.FromResult(new AsyncProgressResult<T>(Executed: false, Canceled: false, Value: default, Error: null));

        return coordinator.RunAsync(
            title,
            work,
            cancellable: cancellable,
            initialProgress: initialProgress,
            cancellationToken: cancellationToken,
            onProgress: onProgress != null
                ? report =>
                {
                    if (IsStillCurrent())
                        onProgress(report);
                }
                : null,
            onSuccess: onSuccess != null
                ? result =>
                {
                    if (IsStillCurrent())
                        onSuccess(result);
                }
                : null,
            onError: onError != null
                ? ex =>
                {
                    if (IsStillCurrent())
                        onError(ex);
                }
                : null,
            onFinally: onFinally != null
                ? () =>
                {
                    if (!isClosed() && !isDisposedOrDisposing())
                        onFinally();
                }
                : null);
    }
}
