using IndustrialPark.Archives;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Dialogs;

public static class ArchiveComparerExecutor
{
    public static ArchiveComparisonExecutionResult ExecuteComparison(
        ArchiveComparisonSnapshotInput sourceInput,
        ArchiveComparisonSnapshotInput destinationInput,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceInput);
        ArgumentNullException.ThrowIfNull(destinationInput);

        cancellationToken.ThrowIfCancellationRequested();
        ArchiveComparisonSnapshot sourceSnapshot = sourceInput.Materialize(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        ArchiveComparisonSnapshot destinationSnapshot = destinationInput.Materialize(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        ArchiveComparisonResult comparison = ArchiveComparer.CompareSnapshotsCancellable(sourceSnapshot, destinationSnapshot, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        string report = ArchiveComparerCoordinator.BuildReportCancellable(comparison, cancellationToken);
        return new ArchiveComparisonExecutionResult(destinationSnapshot, comparison, report);
    }

    public static ArchiveDeltaExecutionResult ExecuteSaveDelta(
        ArchiveComparisonSnapshot cachedDestinationSnapshot,
        ArchiveComparisonResult cachedComparison,
        ArchiveComparisonSnapshotInput sourceInput,
        ArchiveComparisonSnapshotInput destinationInput,
        Action<Archive, CancellationToken> saveDelta,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(saveDelta);

        var (deltaArchive, destinationSnapshot, comparison, usedCached) = PrepareDeltaArchive(
            cachedDestinationSnapshot,
            cachedComparison,
            sourceInput,
            destinationInput,
            cancellationToken);

        using (deltaArchive)
            saveDelta(deltaArchive, cancellationToken);

        return new ArchiveDeltaExecutionResult(destinationSnapshot, comparison, usedCached);
    }

    public static async Task<ArchiveDeltaExecutionResult> ExecuteSaveDeltaAsync(
        ArchiveComparisonSnapshot cachedDestinationSnapshot,
        ArchiveComparisonResult cachedComparison,
        ArchiveComparisonSnapshotInput sourceInput,
        ArchiveComparisonSnapshotInput destinationInput,
        Func<Archive, CancellationToken, Task> saveDeltaAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(saveDeltaAsync);

        var (deltaArchive, destinationSnapshot, comparison, usedCached) = PrepareDeltaArchive(
            cachedDestinationSnapshot,
            cachedComparison,
            sourceInput,
            destinationInput,
            cancellationToken);

        using (deltaArchive)
            await saveDeltaAsync(deltaArchive, cancellationToken).ConfigureAwait(false);

        return new ArchiveDeltaExecutionResult(destinationSnapshot, comparison, usedCached);
    }

    private static (Archive DeltaArchive, ArchiveComparisonSnapshot DestinationSnapshot, ArchiveComparisonResult Comparison, bool UsedCachedComparison) PrepareDeltaArchive(
        ArchiveComparisonSnapshot cachedDestinationSnapshot,
        ArchiveComparisonResult cachedComparison,
        ArchiveComparisonSnapshotInput sourceInput,
        ArchiveComparisonSnapshotInput destinationInput,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        bool usedCached = cachedDestinationSnapshot != null && cachedComparison != null;
        ArchiveComparisonSnapshot effectiveDestinationSnapshot;
        ArchiveComparisonResult effectiveComparison;

        if (usedCached)
        {
            effectiveDestinationSnapshot = cachedDestinationSnapshot;
            effectiveComparison = cachedComparison;
        }
        else
        {
            ArgumentNullException.ThrowIfNull(sourceInput);
            ArgumentNullException.ThrowIfNull(destinationInput);

            ArchiveComparisonSnapshot sourceSnapshot = sourceInput.Materialize(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            effectiveDestinationSnapshot = destinationInput.Materialize(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            effectiveComparison = ArchiveComparer.CompareSnapshotsCancellable(sourceSnapshot, effectiveDestinationSnapshot, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }

        Archive deltaArchive = ArchiveComparer.CreateDeltaArchiveCancellable(
            effectiveDestinationSnapshot,
            effectiveComparison,
            cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return (deltaArchive, effectiveDestinationSnapshot, effectiveComparison, usedCached);
        }
        catch
        {
            deltaArchive.Dispose();
            throw;
        }
    }
}
