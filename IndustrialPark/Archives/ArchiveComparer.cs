using EvilHop.Serialization;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace IndustrialPark.Archives;

public readonly record struct ArchiveAssetKey(uint AssetID, AssetType AssetType);

/// <summary>
/// Lightweight UI-thread capture of an <see cref="Archive"/>'s immutable metadata and host list,
/// suitable for off-thread serialization into an <see cref="ArchiveComparisonSnapshot"/>.
/// </summary>
public sealed class ArchiveComparisonSnapshotInput
{
    public GameVersion Game { get; }
    public Platform Platform { get; }
    public DateTime FileDate { get; }
    public string DateString { get; }
    public FormatProfile FormatProfile { get; }
    public IReadOnlyList<AssetHost> Hosts { get; }

    public ArchiveComparisonSnapshotInput(
        GameVersion game,
        Platform platform,
        DateTime fileDate,
        string dateString,
        FormatProfile formatProfile,
        IReadOnlyList<AssetHost> hosts)
    {
        Game = game;
        Platform = platform;
        FileDate = fileDate;
        DateString = dateString;
        FormatProfile = formatProfile;
        Hosts = hosts ?? throw new ArgumentNullException(nameof(hosts));
    }

    public ArchiveComparisonSnapshot Materialize(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var records = new List<AssetRecord>(Hosts.Count);
        for (int i = 0; i < Hosts.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // AssetHost.ToAssetRecord always allocates a fresh detached byte[] payload.
            records.Add(Hosts[i].ToAssetRecord(Game, Platform, includePayload: true));
        }

        return new ArchiveComparisonSnapshot(
            Game,
            Platform,
            FileDate,
            DateString,
            FormatProfile,
            records);
    }
}

/// <summary>
/// Immutable point-in-time snapshot of an <see cref="Archive"/> used for archive comparison and delta creation.
/// </summary>
/// <remarks>
/// Snapshot <see cref="AssetRecord"/> instances own their detached <see cref="AssetRecord.Data"/> payloads
/// allocated by <see cref="AssetHost.ToAssetRecord"/>; callers must treat snapshot <see cref="AssetRecord.Data"/>
/// arrays as read-only. If a caller builds a delta archive from a snapshot and subsequently mutates a
/// non-payload-backed legacy <see cref="AssetGeneric.Data"/> buffer in place, that caller must not reuse the
/// same snapshot.
/// </remarks>
public sealed class ArchiveComparisonSnapshot
{
    public GameVersion Game { get; }
    public Platform Platform { get; }
    public DateTime FileDate { get; }
    public string DateString { get; }
    public FormatProfile FormatProfile { get; }
    public IReadOnlyList<AssetRecord> Records { get; }

    public ArchiveComparisonSnapshot(
        GameVersion game,
        Platform platform,
        DateTime fileDate,
        string dateString,
        FormatProfile formatProfile,
        IReadOnlyList<AssetRecord> records)
    {
        Game = game;
        Platform = platform;
        FileDate = fileDate;
        DateString = dateString;
        FormatProfile = formatProfile;
        Records = records ?? throw new ArgumentNullException(nameof(records));
    }

    public static ArchiveComparisonSnapshotInput CaptureInput(Archive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);

        var hosts = archive.Hosts.TryGetNonEnumeratedCount(out int count)
            ? new List<AssetHost>(count)
            : new List<AssetHost>();
        foreach (AssetHost host in archive.Hosts)
            hosts.Add(host);

        return new ArchiveComparisonSnapshotInput(
            archive.Game,
            archive.Platform,
            archive.FileDate,
            archive.DateString,
            archive.FormatProfile,
            hosts);
    }

    public static ArchiveComparisonSnapshot Capture(Archive archive) =>
        CaptureInput(archive).Materialize(CancellationToken.None);
}

public class ArchiveComparer
{
    private readonly Archive source;
    private readonly Archive destination;
    private readonly ArchiveComparisonSnapshot sourceSnapshot;
    private readonly ArchiveComparisonSnapshot destinationSnapshot;
    private ArchiveComparisonResult cachedSnapshotComparison;

    public ArchiveComparer(Archive source, Archive destination)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.destination = destination ?? throw new ArgumentNullException(nameof(destination));
    }

    public ArchiveComparer(ArchiveComparisonSnapshot sourceSnapshot, ArchiveComparisonSnapshot destinationSnapshot)
    {
        this.sourceSnapshot = sourceSnapshot ?? throw new ArgumentNullException(nameof(sourceSnapshot));
        this.destinationSnapshot = destinationSnapshot ?? throw new ArgumentNullException(nameof(destinationSnapshot));
    }

    public static ArchiveComparisonResult CompareArchives(Archive source, Archive destination) =>
        new ArchiveComparer(source, destination).Compare();

    public static ArchiveComparisonResult CompareSnapshots(ArchiveComparisonSnapshot source, ArchiveComparisonSnapshot destination) =>
        CompareSnapshotsCancellable(source, destination, CancellationToken.None);

    internal static ArchiveComparisonResult CompareSnapshotsCancellable(
        ArchiveComparisonSnapshot source,
        ArchiveComparisonSnapshot destination,
        CancellationToken cancellationToken) =>
        new ArchiveComparer(source, destination).CompareCancellable(cancellationToken);

    public static Archive CreateDeltaArchive(Archive source, Archive destination) =>
        new ArchiveComparer(source, destination).CreateDeltaArchive();

    public static Archive CreateDeltaArchive(ArchiveComparisonSnapshot source, ArchiveComparisonSnapshot destination) =>
        new ArchiveComparer(source, destination).CreateDeltaArchive();

    /// <summary>
    /// Creates a delta archive from a precomputed <see cref="ArchiveComparisonResult"/> and destination snapshot
    /// metadata without re-running <see cref="Compare"/>.
    /// </summary>
    /// <remarks>
    /// Snapshot <see cref="AssetRecord.Data"/> payloads are passed directly to storage without cloning; callers must
    /// treat snapshot payloads as read-only and must not reuse a snapshot after mutating a non-payload-backed
    /// legacy <see cref="AssetGeneric.Data"/> buffer in place on the resulting delta archive.
    /// </remarks>
    public static Archive CreateDeltaArchive(ArchiveComparisonSnapshot destination, ArchiveComparisonResult comparison) =>
        CreateDeltaArchiveCancellable(destination, comparison, CancellationToken.None);

    internal static Archive CreateDeltaArchiveCancellable(
        ArchiveComparisonSnapshot destination,
        ArchiveComparisonResult comparison,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(comparison);

        return BuildDeltaArchive(
            comparison,
            destination.Platform,
            destination.Game,
            destination.FileDate,
            destination.DateString,
            destination.FormatProfile,
            cancellationToken);
    }

    public ArchiveComparisonResult Compare() => CompareCancellable(CancellationToken.None);

    internal ArchiveComparisonResult CompareCancellable(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (sourceSnapshot != null && destinationSnapshot != null)
            return cachedSnapshotComparison ??= CompareFromSnapshots(sourceSnapshot, destinationSnapshot, cancellationToken);

        var sourceHosts = source.Hosts.ToDictionary(GetAssetKey);
        var destinationHosts = destination.Hosts.ToDictionary(GetAssetKey);

        var sourceOnly = new List<ArchiveAssetComparison>();
        var destinationOnly = new List<ArchiveAssetComparison>();
        var identical = new List<ArchiveAssetComparison>();
        var modified = new List<ArchiveAssetComparison>();

        foreach (var (key, sourceHost) in sourceHosts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!destinationHosts.TryGetValue(key, out var destinationHost))
            {
                sourceOnly.Add(new ArchiveAssetComparison(sourceHost, null,
                    sourceHost.ToAssetRecord(source.Game, source.Platform).Data, null));
                continue;
            }

            var sourceData = sourceHost.ToAssetRecord(source.Game, source.Platform).Data;
            var destinationData = destinationHost.ToAssetRecord(destination.Game, destination.Platform).Data;
            var comparison = new ArchiveAssetComparison(sourceHost, destinationHost, sourceData, destinationData);

            if (sourceData.AsSpan().SequenceEqual(destinationData))
                identical.Add(comparison);
            else
                modified.Add(comparison);
        }

        foreach (var (key, destinationHost) in destinationHosts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!sourceHosts.ContainsKey(key))
            {
                destinationOnly.Add(new ArchiveAssetComparison(null, destinationHost, null,
                    destinationHost.ToAssetRecord(destination.Game, destination.Platform).Data));
            }
        }

        return new ArchiveComparisonResult(sourceOnly, destinationOnly, identical, modified);
    }

    private static ArchiveComparisonResult CompareFromSnapshots(
        ArchiveComparisonSnapshot src,
        ArchiveComparisonSnapshot dst,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sourceRecords = src.Records.ToDictionary(GetAssetKey);
        var destinationRecords = dst.Records.ToDictionary(GetAssetKey);

        var sourceOnly = new List<ArchiveAssetComparison>();
        var destinationOnly = new List<ArchiveAssetComparison>();
        var identical = new List<ArchiveAssetComparison>();
        var modified = new List<ArchiveAssetComparison>();

        foreach (var (key, sourceRecord) in sourceRecords)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!destinationRecords.TryGetValue(key, out var destinationRecord))
            {
                sourceOnly.Add(new ArchiveAssetComparison(sourceRecord, null, sourceRecord.Data ?? [], null));
                continue;
            }

            byte[] sourceData = sourceRecord.Data ?? [];
            byte[] destinationData = destinationRecord.Data ?? [];
            var comparison = new ArchiveAssetComparison(sourceRecord, destinationRecord, sourceData, destinationData);

            if (sourceData.AsSpan().SequenceEqual(destinationData))
                identical.Add(comparison);
            else
                modified.Add(comparison);
        }

        foreach (var (key, destinationRecord) in destinationRecords)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!sourceRecords.ContainsKey(key))
            {
                destinationOnly.Add(new ArchiveAssetComparison(null, destinationRecord, null, destinationRecord.Data ?? []));
            }
        }

        return new ArchiveComparisonResult(sourceOnly, destinationOnly, identical, modified);
    }

    public Archive CreateDeltaArchive() => CreateDeltaArchiveCancellable(Compare(), CancellationToken.None);

    /// <summary>
    /// Creates a delta archive from a precomputed <see cref="ArchiveComparisonResult"/> without re-running
    /// <see cref="Compare"/>.
    /// </summary>
    /// <remarks>
    /// Snapshot <see cref="AssetRecord.Data"/> payloads are passed directly to storage without cloning; callers must
    /// treat snapshot payloads as read-only and must not reuse a snapshot after mutating a non-payload-backed
    /// legacy <see cref="AssetGeneric.Data"/> buffer in place on the resulting delta archive.
    /// </remarks>
    public Archive CreateDeltaArchive(ArchiveComparisonResult comparison) =>
        CreateDeltaArchiveCancellable(comparison, CancellationToken.None);

    internal Archive CreateDeltaArchiveCancellable(ArchiveComparisonResult comparison, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(comparison);

        Platform dstPlatform = destinationSnapshot?.Platform ?? destination.Platform;
        GameVersion dstGame = destinationSnapshot?.Game ?? destination.Game;
        DateTime dstFileDate = destinationSnapshot?.FileDate ?? destination.FileDate;
        string dstDateString = destinationSnapshot?.DateString ?? destination.DateString;
        FormatProfile dstFormatProfile = destinationSnapshot?.FormatProfile ?? destination.FormatProfile;

        return BuildDeltaArchive(comparison, dstPlatform, dstGame, dstFileDate, dstDateString, dstFormatProfile, cancellationToken);
    }

    private static Archive BuildDeltaArchive(
        ArchiveComparisonResult comparison,
        Platform dstPlatform,
        GameVersion dstGame,
        DateTime dstFileDate,
        string dstDateString,
        FormatProfile dstFormatProfile,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var delta = new Archive(
            dstPlatform,
            dstGame,
            dstFileDate,
            dstDateString,
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: false,
            formatProfile: dstFormatProfile);

        try
        {
            foreach (var assetComparison in comparison.AssetsOnlyInDestination.Concat(comparison.ModifiedAssets))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (assetComparison.DestinationRecord != null)
                {
                    var clonedHost = Archive.CreateAssetHostForStorage(
                        assetComparison.DestinationRecord,
                        dstGame,
                        dstPlatform,
                        testBuild: false,
                        out _,
                        dstFormatProfile);
                    delta.AddNewAssetHost(clonedHost, -1);
                }
                else if (assetComparison.DestinationHost != null)
                {
                    var record = assetComparison.DestinationHost.ToAssetRecord(dstGame, dstPlatform);
                    var clonedHost = Archive.CreateAssetHostForStorage(
                        record,
                        dstGame,
                        dstPlatform,
                        testBuild: false,
                        out _,
                        dstFormatProfile);
                    delta.AddNewAssetHost(clonedHost, -1);
                }
                else if (assetComparison.DestinationAsset != null)
                {
                    var record = AssetService.BuildAssetRecord(assetComparison.DestinationAsset, dstPlatform);
                    var clonedHost = Archive.CreateAssetHostForStorage(
                        record,
                        dstGame,
                        dstPlatform,
                        testBuild: false,
                        out _,
                        dstFormatProfile);
                    delta.AddNewAssetHost(clonedHost, -1);
                }
            }

            foreach (var assetComparison in comparison.AssetsOnlyInSource)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AssetGeneric removedAsset;
                if (assetComparison.SourceRecord != null)
                {
                    removedAsset = new AssetGeneric(assetComparison.SourceRecord.AssetName, assetComparison.SourceRecord.AssetType, [])
                    {
                        assetID = assetComparison.SourceRecord.AssetID
                    };
                }
                else if (assetComparison.SourceHost != null)
                {
                    removedAsset = new AssetGeneric(assetComparison.SourceHost.AssetName, assetComparison.SourceHost.AssetType, [])
                    {
                        assetID = assetComparison.SourceHost.AssetID
                    };
                }
                else
                {
                    removedAsset = new AssetGeneric(assetComparison.SourceAsset.assetName, assetComparison.SourceAsset.assetType, [])
                    {
                        assetID = assetComparison.SourceAsset.assetID
                    };
                }
                delta.AddNewAsset(removedAsset, -1);
            }

            // identical assets: skip

            return delta;
        }
        catch
        {
            delta.Dispose();
            throw;
        }
    }

    private static ArchiveAssetKey GetAssetKey(AssetHost host) => new(host.AssetID, host.AssetType);

    private static ArchiveAssetKey GetAssetKey(AssetRecord record) => new(record.AssetID, record.AssetType);
}

public class ArchiveComparisonResult
{
    public IReadOnlyList<ArchiveAssetComparison> AssetsOnlyInSource { get; }
    public IReadOnlyList<ArchiveAssetComparison> AssetsOnlyInDestination { get; }
    public IReadOnlyList<ArchiveAssetComparison> IdenticalAssets { get; }
    public IReadOnlyList<ArchiveAssetComparison> ModifiedAssets { get; }

    public ArchiveComparisonResult(
        IReadOnlyList<ArchiveAssetComparison> assetsOnlyInSource,
        IReadOnlyList<ArchiveAssetComparison> assetsOnlyInDestination,
        IReadOnlyList<ArchiveAssetComparison> identicalAssets,
        IReadOnlyList<ArchiveAssetComparison> modifiedAssets)
    {
        AssetsOnlyInSource = assetsOnlyInSource;
        AssetsOnlyInDestination = assetsOnlyInDestination;
        IdenticalAssets = identicalAssets;
        ModifiedAssets = modifiedAssets;
    }
}

public class ArchiveAssetComparison
{
    public AssetHost SourceHost { get; }
    public AssetHost DestinationHost { get; }
    public Asset SourceAsset { get; }
    public Asset DestinationAsset { get; }
    public AssetRecord SourceRecord { get; }
    public AssetRecord DestinationRecord { get; }
    public byte[] SourceData { get; }
    public byte[] DestinationData { get; }

    public ArchiveAssetComparison(AssetHost sourceHost, AssetHost destinationHost, byte[] sourceData, byte[] destinationData)
    {
        SourceHost = sourceHost;
        DestinationHost = destinationHost;
        SourceAsset = sourceHost?.LegacyAsset;
        DestinationAsset = destinationHost?.LegacyAsset;
        SourceData = sourceData;
        DestinationData = destinationData;
    }

    public ArchiveAssetComparison(Asset sourceAsset, Asset destinationAsset, byte[] sourceData, byte[] destinationData)
    {
        SourceAsset = sourceAsset;
        DestinationAsset = destinationAsset;
        SourceData = sourceData;
        DestinationData = destinationData;
    }

    public ArchiveAssetComparison(AssetRecord sourceRecord, AssetRecord destinationRecord, byte[] sourceData, byte[] destinationData)
    {
        SourceRecord = sourceRecord;
        DestinationRecord = destinationRecord;
        SourceData = sourceData;
        DestinationData = destinationData;
    }
}
