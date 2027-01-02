using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Dialogs;

public readonly record struct ArchiveComparisonExecutionResult(
    ArchiveComparisonSnapshot DestinationSnapshot,
    ArchiveComparisonResult Comparison,
    string Report);

public readonly record struct ArchiveDeltaExecutionResult(
    ArchiveComparisonSnapshot DestinationSnapshot,
    ArchiveComparisonResult Comparison,
    bool UsedCachedComparison);

/// <summary>
/// Manages off-thread archive comparison execution and validated comparison caching for delta export.
/// </summary>
public sealed class ArchiveComparerSession : IDisposable
{
    private readonly record struct ArchiveHeaderSignature(
        GameVersion Game,
        Platform Platform,
        DateTime FileDate,
        string DateString,
        FormatProfile FormatProfile)
    {
        public static ArchiveHeaderSignature FromArchive(Archive archive) =>
            new(archive.Game, archive.Platform, archive.FileDate, archive.DateString, archive.FormatProfile);

        public bool Matches(Archive archive) =>
            archive != null &&
            Game == archive.Game &&
            Platform == archive.Platform &&
            FileDate == archive.FileDate &&
            string.Equals(DateString, archive.DateString, StringComparison.Ordinal) &&
            Equals(FormatProfile, archive.FormatProfile);
    }

    private sealed class CachedComparisonEntry(
        long version,
        Archive sourceArchive,
        Archive destinationArchive,
        ArchiveHeaderSignature sourceHeader,
        ArchiveHeaderSignature destinationHeader,
        ArchiveComparisonSnapshot destinationSnapshot,
        ArchiveComparisonResult comparison)
    {
        public long Version { get; } = version;
        public Archive SourceArchive { get; } = sourceArchive;
        public Archive DestinationArchive { get; } = destinationArchive;
        public ArchiveHeaderSignature SourceHeader { get; } = sourceHeader;
        public ArchiveHeaderSignature DestinationHeader { get; } = destinationHeader;
        public ArchiveComparisonSnapshot DestinationSnapshot { get; } = destinationSnapshot;
        public ArchiveComparisonResult Comparison { get; } = comparison;
    }

    private readonly object stateLock = new();
    private readonly Action<AssetHost> onHostAdded;
    private readonly AssetRepository.HostRemovedHandler onHostRemoved;

    private Archive trackedSource;
    private Archive trackedDestination;
    private CachedComparisonEntry cachedEntry;
    private long version;
    private bool disposed;

    public ArchiveComparerSession()
    {
        onHostAdded = _ => Invalidate();
        onHostRemoved = (_, isDisposingArchive) =>
        {
            if (isDisposingArchive)
                InvalidateOnArchiveDisposal();
            else
                Invalidate();
        };
    }

    private void InvalidateOnArchiveDisposal()
    {
        Archive oldSource;
        Archive oldDestination;
        lock (stateLock)
            ClearTrackingLocked(out oldSource, out oldDestination);

        if (oldSource != null && !oldSource.IsDisposed)
            DetachSingleArchive(oldSource);
        if (oldDestination != null && !ReferenceEquals(oldSource, oldDestination) && !oldDestination.IsDisposed)
            DetachSingleArchive(oldDestination);
    }

    internal (Archive Source, Archive Destination) GetTrackedArchives()
    {
        lock (stateLock)
            return (trackedSource, trackedDestination);
    }

    public bool HasCachedComparison
    {
        get
        {
            lock (stateLock)
                return !disposed && cachedEntry != null && cachedEntry.Version == version;
        }
    }

    public long Version
    {
        get
        {
            lock (stateLock)
                return version;
        }
    }

    public void Invalidate()
    {
        Archive oldSource;
        Archive oldDestination;
        lock (stateLock)
            ClearTrackingLocked(out oldSource, out oldDestination);

        DetachArchiveSubscriptions(oldSource, oldDestination);
    }

    public void InvalidateIfTracked(Archive archive)
    {
        if (archive == null)
            return;

        Archive oldSource = null;
        Archive oldDestination = null;
        lock (stateLock)
        {
            bool isTracked =
                ReferenceEquals(trackedSource, archive) ||
                ReferenceEquals(trackedDestination, archive) ||
                (cachedEntry != null &&
                 (ReferenceEquals(cachedEntry.SourceArchive, archive) ||
                  ReferenceEquals(cachedEntry.DestinationArchive, archive)));
            if (!isTracked)
                return;

            ClearTrackingLocked(out oldSource, out oldDestination);
        }

        DetachArchiveSubscriptions(oldSource, oldDestination);
    }

    /// <summary>
    /// Captures lightweight metadata and host-list inputs on the UI thread, invalidates any prior cache,
    /// and subscribes to structural archive mutations so stale results are never cached.
    /// </summary>
    public long PrepareComparison(
        Archive source,
        Archive destination,
        out ArchiveComparisonSnapshotInput sourceInput,
        out ArchiveComparisonSnapshotInput destinationInput)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);

        sourceInput = ArchiveComparisonSnapshot.CaptureInput(source);
        destinationInput = ArchiveComparisonSnapshot.CaptureInput(destination);

        Archive oldSource;
        Archive oldDestination;
        long captureVersion;
        lock (stateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            version++;
            captureVersion = version;
            cachedEntry = null;

            oldSource = trackedSource;
            oldDestination = trackedDestination;
            trackedSource = source;
            trackedDestination = destination;
        }

        DetachArchiveSubscriptions(oldSource, oldDestination);
        AttachArchiveSubscriptions(source, destination);
        return captureVersion;
    }

    public bool TryStoreComparison(
        long captureVersion,
        Archive source,
        Archive destination,
        ArchiveComparisonSnapshot destinationSnapshot,
        ArchiveComparisonResult comparison)
    {
        if (source == null || destination == null || destinationSnapshot == null || comparison == null)
            return false;

        lock (stateLock)
        {
            if (disposed || captureVersion != version)
                return false;

            if (source.IsDisposed || destination.IsDisposed)
                return false;

            if (!ReferenceEquals(trackedSource, source) || !ReferenceEquals(trackedDestination, destination))
                return false;

            var destinationHeader = new ArchiveHeaderSignature(
                destinationSnapshot.Game,
                destinationSnapshot.Platform,
                destinationSnapshot.FileDate,
                destinationSnapshot.DateString,
                destinationSnapshot.FormatProfile);
            if (!destinationHeader.Matches(destination))
                return false;

            cachedEntry = new CachedComparisonEntry(
                captureVersion,
                source,
                destination,
                ArchiveHeaderSignature.FromArchive(source),
                destinationHeader,
                destinationSnapshot,
                comparison);
            return true;
        }
    }

    public bool TryGetCachedComparison(
        Archive source,
        Archive destination,
        out ArchiveComparisonSnapshot destinationSnapshot,
        out ArchiveComparisonResult comparison)
    {
        destinationSnapshot = null;
        comparison = null;

        if (source == null || destination == null)
            return false;

        bool shouldClearStale = false;
        Archive oldSource = null;
        Archive oldDestination = null;

        lock (stateLock)
        {
            if (disposed || cachedEntry == null)
                return false;

            if (cachedEntry.Version != version ||
                !ReferenceEquals(cachedEntry.SourceArchive, source) ||
                !ReferenceEquals(cachedEntry.DestinationArchive, destination))
            {
                return false;
            }

            if (source.IsDisposed ||
                destination.IsDisposed ||
                !cachedEntry.SourceHeader.Matches(source) ||
                !cachedEntry.DestinationHeader.Matches(destination))
            {
                shouldClearStale = true;
                ClearTrackingLocked(out oldSource, out oldDestination);
            }
            else
            {
                destinationSnapshot = cachedEntry.DestinationSnapshot;
                comparison = cachedEntry.Comparison;
                return true;
            }
        }

        if (shouldClearStale)
            DetachArchiveSubscriptions(oldSource, oldDestination);

        return false;
    }

    public static ArchiveComparisonExecutionResult ExecuteComparison(
        ArchiveComparisonSnapshotInput sourceInput,
        ArchiveComparisonSnapshotInput destinationInput,
        CancellationToken cancellationToken = default) =>
        ArchiveComparerExecutor.ExecuteComparison(sourceInput, destinationInput, cancellationToken);

    public static ArchiveDeltaExecutionResult ExecuteSaveDelta(
        ArchiveComparisonSnapshot cachedDestinationSnapshot,
        ArchiveComparisonResult cachedComparison,
        ArchiveComparisonSnapshotInput sourceInput,
        ArchiveComparisonSnapshotInput destinationInput,
        Action<Archive, CancellationToken> saveDelta,
        CancellationToken cancellationToken = default) =>
        ArchiveComparerExecutor.ExecuteSaveDelta(
            cachedDestinationSnapshot,
            cachedComparison,
            sourceInput,
            destinationInput,
            saveDelta,
            cancellationToken);

    public Task<AsyncProgressResult<ArchiveComparisonExecutionResult>> RunCompareAsync(
        AsyncProgressCoordinator progressCoordinator,
        Archive source,
        Archive destination,
        Func<bool> canCommitResult = null,
        Action<ArchiveComparisonExecutionResult> onSuccess = null,
        Action<Exception> onError = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progressCoordinator);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);

        long captureVersion = PrepareComparison(source, destination, out var sourceInput, out var destinationInput);

        return progressCoordinator.RunAsync(
            "Comparing Archives",
            (_, ct) => Task.FromResult(ExecuteComparison(sourceInput, destinationInput, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Comparing archives..."),
            cancellationToken: cancellationToken,
            onSuccess: result =>
            {
                if (canCommitResult != null && !canCommitResult())
                    return;

                TryStoreComparison(captureVersion, source, destination, result.DestinationSnapshot, result.Comparison);
                onSuccess?.Invoke(result);
            },
            onError: onError);
    }

    public static Task<ArchiveDeltaExecutionResult> ExecuteSaveDeltaAsync(
        ArchiveComparisonSnapshot cachedDestinationSnapshot,
        ArchiveComparisonResult cachedComparison,
        ArchiveComparisonSnapshotInput sourceInput,
        ArchiveComparisonSnapshotInput destinationInput,
        Func<Archive, CancellationToken, Task> saveDeltaAsync,
        CancellationToken cancellationToken = default) =>
        ArchiveComparerExecutor.ExecuteSaveDeltaAsync(
            cachedDestinationSnapshot,
            cachedComparison,
            sourceInput,
            destinationInput,
            saveDeltaAsync,
            cancellationToken);

    public Task<AsyncProgressResult<ArchiveDeltaExecutionResult>> RunSaveDeltaAsync(
        AsyncProgressCoordinator progressCoordinator,
        Archive source,
        Archive destination,
        Action<Archive, CancellationToken> saveDelta,
        Func<bool> canCommitCache = null,
        Action<ArchiveDeltaExecutionResult> onSuccess = null,
        Action<Exception> onError = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(saveDelta);
        return RunSaveDeltaAsync(
            progressCoordinator,
            source,
            destination,
            (delta, ct) =>
            {
                saveDelta(delta, ct);
                return Task.CompletedTask;
            },
            canCommitCache,
            onSuccess,
            onError,
            cancellationToken);
    }

    public Task<AsyncProgressResult<ArchiveDeltaExecutionResult>> RunSaveDeltaAsync(
        AsyncProgressCoordinator progressCoordinator,
        Archive source,
        Archive destination,
        Func<Archive, CancellationToken, Task> saveDeltaAsync,
        Func<bool> canCommitCache = null,
        Action<ArchiveDeltaExecutionResult> onSuccess = null,
        Action<Exception> onError = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progressCoordinator);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(saveDeltaAsync);

        bool hasCached = TryGetCachedComparison(
            source,
            destination,
            out ArchiveComparisonSnapshot cachedDestinationSnapshot,
            out ArchiveComparisonResult cachedComparison);

        ArchiveComparisonSnapshotInput sourceInput = null;
        ArchiveComparisonSnapshotInput destinationInput = null;
        long captureVersion = 0;

        if (!hasCached)
            captureVersion = PrepareComparison(source, destination, out sourceInput, out destinationInput);

        return progressCoordinator.RunAsync(
            "Saving Delta Archive",
            (_, ct) => ExecuteSaveDeltaAsync(
                cachedDestinationSnapshot,
                cachedComparison,
                sourceInput,
                destinationInput,
                saveDeltaAsync,
                ct),
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Creating and saving delta archive..."),
            cancellationToken: cancellationToken,
            onSuccess: result =>
            {
                if (!result.UsedCachedComparison && (canCommitCache == null || canCommitCache()))
                    TryStoreComparison(captureVersion, source, destination, result.DestinationSnapshot, result.Comparison);

                onSuccess?.Invoke(result);
            },
            onError: onError);
    }

    public void Dispose()
    {
        Archive oldSource;
        Archive oldDestination;
        lock (stateLock)
        {
            if (disposed)
                return;

            disposed = true;
            ClearTrackingLocked(out oldSource, out oldDestination);
        }

        DetachArchiveSubscriptions(oldSource, oldDestination);
    }

    private void ClearTrackingLocked(out Archive oldSource, out Archive oldDestination)
    {
        version++;
        cachedEntry = null;
        oldSource = trackedSource;
        oldDestination = trackedDestination;
        trackedSource = null;
        trackedDestination = null;
    }

    private void AttachArchiveSubscriptions(Archive source, Archive destination)
    {
        AttachSingleArchive(source);
        if (!ReferenceEquals(source, destination))
            AttachSingleArchive(destination);
    }

    private void AttachSingleArchive(Archive archive)
    {
        if (archive?.Subscriber == null)
            return;

        archive.Subscriber.SubscribeToHostAdded(onHostAdded);
        archive.Subscriber.SubscribeToHostRemoved(onHostRemoved);
    }

    private void DetachArchiveSubscriptions(Archive source, Archive destination)
    {
        DetachSingleArchive(source);
        if (!ReferenceEquals(source, destination))
            DetachSingleArchive(destination);
    }

    private void DetachSingleArchive(Archive archive)
    {
        if (archive?.Subscriber == null)
            return;

        archive.Subscriber.UnsubscribeFromHostAdded(onHostAdded);
        archive.Subscriber.UnsubscribeFromHostRemoved(onHostRemoved);
    }
}
