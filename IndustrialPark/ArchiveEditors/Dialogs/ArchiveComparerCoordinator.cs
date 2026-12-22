using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public enum ArchiveComparerCloseAction
{
    AllowClose,
    CancelOperationAndDeferClose,
    CancelOperationAndAllowClose
}

public readonly record struct ArchiveComparerSelectionDefaults(
    int SourceIndex,
    int DestinationIndex,
    bool ActionsEnabled);

public readonly record struct ArchiveComparerValidationResult(
    bool IsValid,
    string WarningMessage);

public readonly record struct ArchiveComparerEditorState(
    object Archive,
    bool IsBusyOrClosing = false,
    bool IsDisposed = false);

public readonly record struct DeltaSaveDialogDefaults(
    string DefaultExtension,
    string FileName);

public static class ArchiveComparerCoordinator
{
    public static ArchiveComparerCloseAction EvaluateCloseAction(bool isOperationRunning, CloseReason closeReason)
    {
        if (!isOperationRunning)
            return ArchiveComparerCloseAction.AllowClose;

        if (closeReason == CloseReason.UserClosing)
            return ArchiveComparerCloseAction.CancelOperationAndDeferClose;

        return ArchiveComparerCloseAction.CancelOperationAndAllowClose;
    }

    public static ArchiveComparerSelectionDefaults ComputeSelectionDefaults(int archiveCount)
    {
        if (archiveCount <= 0)
            return new ArchiveComparerSelectionDefaults(-1, -1, false);

        if (archiveCount == 1)
            return new ArchiveComparerSelectionDefaults(0, 0, false);

        return new ArchiveComparerSelectionDefaults(0, 1, true);
    }

    public static bool IsEditorSelectable(ArchiveComparerEditorState state) =>
        state.Archive != null && !state.IsBusyOrClosing && !state.IsDisposed;

    public static ArchiveComparerValidationResult ValidateSelection(object source, object destination)
    {
        if (source == null || destination == null)
            return new ArchiveComparerValidationResult(false, "Select both a source archive and a destination archive.");

        if (ReferenceEquals(source, destination))
            return new ArchiveComparerValidationResult(false, "The source and destination archives must be different.");

        return new ArchiveComparerValidationResult(true, null);
    }

    public static ArchiveComparerValidationResult ValidateSelection(
        ArchiveComparerEditorState source,
        ArchiveComparerEditorState destination)
    {
        if (source.IsDisposed || destination.IsDisposed)
            return new ArchiveComparerValidationResult(
                false,
                "One or more selected archive editors have been closed. Reopen the Archive Comparer to refresh the archive list.");

        if (source.IsBusyOrClosing || destination.IsBusyOrClosing)
            return new ArchiveComparerValidationResult(
                false,
                "One or more selected archive editors are busy or closing. Wait for the current operation to finish and try again.");

        return ValidateSelection(source.Archive, destination.Archive);
    }

    public static ArchiveComparerValidationResult RevalidateSelectionAfterDialog(
        bool isOperationRunning,
        object expectedSourceArchive,
        ArchiveComparerEditorState currentSource,
        object expectedDestinationArchive,
        ArchiveComparerEditorState currentDestination)
    {
        if (isOperationRunning)
            return new ArchiveComparerValidationResult(
                false,
                "An archive comparison or delta export is already in progress.");

        if (currentSource.IsDisposed || currentDestination.IsDisposed)
            return new ArchiveComparerValidationResult(
                false,
                "One or more selected archive editors were closed while the dialog was open.");

        if (currentSource.IsBusyOrClosing || currentDestination.IsBusyOrClosing)
            return new ArchiveComparerValidationResult(
                false,
                "One or more selected archive editors became busy or started closing while the dialog was open.");

        if (expectedSourceArchive == null ||
            expectedDestinationArchive == null ||
            currentSource.Archive == null ||
            currentDestination.Archive == null)
            return new ArchiveComparerValidationResult(
                false,
                "One or more selected archives are no longer open.");

        if (!ReferenceEquals(currentSource.Archive, expectedSourceArchive) ||
            !ReferenceEquals(currentDestination.Archive, expectedDestinationArchive))
            return new ArchiveComparerValidationResult(
                false,
                "One or more selected archives changed while the dialog was open. Try again with the updated selection.");

        if (ReferenceEquals(currentSource.Archive, currentDestination.Archive))
            return new ArchiveComparerValidationResult(
                false,
                "The source and destination archives must be different.");

        return new ArchiveComparerValidationResult(true, null);
    }

    public static DeltaSaveDialogDefaults BuildDeltaSaveDefaults(string currentFilePath, string levelName)
    {
        string defaultExt = string.IsNullOrEmpty(currentFilePath)
            ? string.Empty
            : Path.GetExtension(currentFilePath).Trim('.');
        string safeLevelName = string.IsNullOrEmpty(levelName) ? "archive" : levelName;
        return new DeltaSaveDialogDefaults(defaultExt, $"{safeLevelName}_delta");
    }

    public const string ClosedArchiveLabel = "[Closed]";

    public static string FormatArchiveLabel(string levelName, string currentFilePath) =>
        $"[{levelName}] {currentFilePath ?? ""}";

    public static string FormatArchiveLabel(Archive archive) =>
        archive == null
            ? ClosedArchiveLabel
            : FormatArchiveLabel(archive.LevelName, archive.CurrentFilePath);

    public static string FormatAsset(Asset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return $"{asset.assetID:X8} [{asset.assetType}] {asset.assetName}";
    }

    public static string FormatAsset(AssetHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return $"{host.AssetID:X8} [{host.AssetType}] {host.AssetName}";
    }

    public static string FormatAsset(AssetRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return $"{record.AssetID:X8} [{record.AssetType}] {record.AssetName}";
    }

    public static string BuildReport(ArchiveComparisonResult comparison) =>
        BuildReportCancellable(comparison, CancellationToken.None);

    internal static string BuildReportCancellable(ArchiveComparisonResult comparison, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        cancellationToken.ThrowIfCancellationRequested();

        var report = new StringBuilder();
        AppendAssetSection(report, "Assets present in source but not destination", comparison.AssetsOnlyInSource,
            entry => FormatEntry(entry.SourceHost, entry.SourceAsset, entry.SourceRecord), cancellationToken);
        AppendAssetSection(report, "Assets present in destination but not source", comparison.AssetsOnlyInDestination,
            entry => FormatEntry(entry.DestinationHost, entry.DestinationAsset, entry.DestinationRecord), cancellationToken);
        AppendAssetSection(report, "Assets present in both with modified data", comparison.ModifiedAssets,
            entry => FormatEntry(entry.SourceHost, entry.SourceAsset, entry.SourceRecord), cancellationToken);
        AppendAssetSection(report, "Assets present in both with identical data", comparison.IdenticalAssets,
            entry => FormatEntry(entry.SourceHost, entry.SourceAsset, entry.SourceRecord), cancellationToken);
        return report.ToString();
    }

    private static string FormatEntry(AssetHost host, Asset legacyAsset, AssetRecord record)
    {
        if (record != null)
            return FormatAsset(record);
        if (host != null)
            return FormatAsset(host);
        return FormatAsset(legacyAsset);
    }

    private static void AppendAssetSection(
        StringBuilder report,
        string title,
        IEnumerable<ArchiveAssetComparison> assets,
        Func<ArchiveAssetComparison, string> format,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entries = assets.ToArray();
        report.AppendLine($"{title} ({entries.Length})");
        report.AppendLine(new string('-', title.Length + entries.Length.ToString().Length + 3));
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            report.AppendLine(format(entry));
        }
        report.AppendLine();
    }
}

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
                InvalidateCacheOnly();
            else
                Invalidate();
        };
    }

    private void InvalidateCacheOnly()
    {
        lock (stateLock)
        {
            version++;
            cachedEntry = null;
        }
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
        {
            version++;
            cachedEntry = null;
            oldSource = trackedSource;
            oldDestination = trackedDestination;
            trackedSource = null;
            trackedDestination = null;
        }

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

            version++;
            cachedEntry = null;
            oldSource = trackedSource;
            oldDestination = trackedDestination;
            trackedSource = null;
            trackedDestination = null;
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
                version++;
                cachedEntry = null;
                oldSource = trackedSource;
                oldDestination = trackedDestination;
                trackedSource = null;
                trackedDestination = null;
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

        using Archive deltaArchive = ArchiveComparer.CreateDeltaArchiveCancellable(
            effectiveDestinationSnapshot,
            effectiveComparison,
            cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        saveDelta(deltaArchive, cancellationToken);

        return new ArchiveDeltaExecutionResult(effectiveDestinationSnapshot, effectiveComparison, usedCached);
    }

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
                if (canCommitResult == null || canCommitResult())
                    TryStoreComparison(captureVersion, source, destination, result.DestinationSnapshot, result.Comparison);

                onSuccess?.Invoke(result);
            },
            onError: onError);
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

        using Archive deltaArchive = ArchiveComparer.CreateDeltaArchiveCancellable(
            effectiveDestinationSnapshot,
            effectiveComparison,
            cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        await saveDeltaAsync(deltaArchive, cancellationToken).ConfigureAwait(false);

        return new ArchiveDeltaExecutionResult(effectiveDestinationSnapshot, effectiveComparison, usedCached);
    }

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
            version++;
            cachedEntry = null;
            oldSource = trackedSource;
            oldDestination = trackedDestination;
            trackedSource = null;
            trackedDestination = null;
        }

        DetachArchiveSubscriptions(oldSource, oldDestination);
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
