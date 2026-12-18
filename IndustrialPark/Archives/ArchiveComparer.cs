using EvilHop.Serialization;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Archives;

public readonly record struct ArchiveAssetKey(uint AssetID, AssetType AssetType);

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

    public static ArchiveComparisonSnapshot Capture(Archive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);

        var records = new List<AssetRecord>();
        foreach (AssetHost host in archive.Hosts)
        {
            AssetRecord record = host.ToAssetRecord(archive.Game, archive.Platform, includePayload: true);
            if (record.Data != null)
                record = record with { Data = (byte[])record.Data.Clone() };
            records.Add(record);
        }

        return new ArchiveComparisonSnapshot(
            archive.Game,
            archive.Platform,
            archive.FileDate,
            archive.DateString,
            archive.FormatProfile,
            records);
    }
}

public class ArchiveComparer
{
    private readonly Archive source;
    private readonly Archive destination;
    private readonly ArchiveComparisonSnapshot sourceSnapshot;
    private readonly ArchiveComparisonSnapshot destinationSnapshot;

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
        new ArchiveComparer(source, destination).Compare();

    public static Archive CreateDeltaArchive(Archive source, Archive destination) =>
        new ArchiveComparer(source, destination).CreateDeltaArchive();

    public static Archive CreateDeltaArchive(ArchiveComparisonSnapshot source, ArchiveComparisonSnapshot destination) =>
        new ArchiveComparer(source, destination).CreateDeltaArchive();

    public ArchiveComparisonResult Compare()
    {
        if (sourceSnapshot != null && destinationSnapshot != null)
            return CompareFromSnapshots(sourceSnapshot, destinationSnapshot);

        var sourceHosts = source.Hosts.ToDictionary(GetAssetKey);
        var destinationHosts = destination.Hosts.ToDictionary(GetAssetKey);

        var sourceOnly = new List<ArchiveAssetComparison>();
        var destinationOnly = new List<ArchiveAssetComparison>();
        var identical = new List<ArchiveAssetComparison>();
        var modified = new List<ArchiveAssetComparison>();

        foreach (var key in sourceHosts.Keys.Concat(destinationHosts.Keys).Distinct())
        {
            sourceHosts.TryGetValue(key, out var sourceHost);
            destinationHosts.TryGetValue(key, out var destinationHost);

            if (sourceHost == null)
            {
                destinationOnly.Add(new ArchiveAssetComparison(null, destinationHost, null,
                    destinationHost.ToAssetRecord(destination.Game, destination.Platform).Data));
                continue;
            }

            if (destinationHost == null)
            {
                sourceOnly.Add(new ArchiveAssetComparison(sourceHost, null,
                    sourceHost.ToAssetRecord(source.Game, source.Platform).Data, null));
                continue;
            }

            var sourceData = sourceHost.ToAssetRecord(source.Game, source.Platform).Data;
            var destinationData = destinationHost.ToAssetRecord(destination.Game, destination.Platform).Data;
            var comparison = new ArchiveAssetComparison(sourceHost, destinationHost, sourceData, destinationData);

            if (sourceData.SequenceEqual(destinationData))
                identical.Add(comparison);
            else
                modified.Add(comparison);
        }

        return new ArchiveComparisonResult(sourceOnly, destinationOnly, identical, modified);
    }

    private static ArchiveComparisonResult CompareFromSnapshots(
        ArchiveComparisonSnapshot src,
        ArchiveComparisonSnapshot dst)
    {
        var sourceRecords = src.Records.ToDictionary(GetAssetKey);
        var destinationRecords = dst.Records.ToDictionary(GetAssetKey);

        var sourceOnly = new List<ArchiveAssetComparison>();
        var destinationOnly = new List<ArchiveAssetComparison>();
        var identical = new List<ArchiveAssetComparison>();
        var modified = new List<ArchiveAssetComparison>();

        foreach (var key in sourceRecords.Keys.Concat(destinationRecords.Keys).Distinct())
        {
            sourceRecords.TryGetValue(key, out var sourceRecord);
            destinationRecords.TryGetValue(key, out var destinationRecord);

            if (sourceRecord == null)
            {
                destinationOnly.Add(new ArchiveAssetComparison(null, destinationRecord, null, destinationRecord.Data ?? []));
                continue;
            }

            if (destinationRecord == null)
            {
                sourceOnly.Add(new ArchiveAssetComparison(sourceRecord, null, sourceRecord.Data ?? [], null));
                continue;
            }

            byte[] sourceData = sourceRecord.Data ?? [];
            byte[] destinationData = destinationRecord.Data ?? [];
            var comparison = new ArchiveAssetComparison(sourceRecord, destinationRecord, sourceData, destinationData);

            if (sourceData.SequenceEqual(destinationData))
                identical.Add(comparison);
            else
                modified.Add(comparison);
        }

        return new ArchiveComparisonResult(sourceOnly, destinationOnly, identical, modified);
    }

    public Archive CreateDeltaArchive()
    {
        var comparison = Compare();
        Platform dstPlatform = destinationSnapshot?.Platform ?? destination.Platform;
        GameVersion dstGame = destinationSnapshot?.Game ?? destination.Game;
        DateTime dstFileDate = destinationSnapshot?.FileDate ?? destination.FileDate;
        string dstDateString = destinationSnapshot?.DateString ?? destination.DateString;
        FormatProfile dstFormatProfile = destinationSnapshot?.FormatProfile ?? destination.FormatProfile;

        var delta = new Archive(
            dstPlatform,
            dstGame,
            dstFileDate,
            dstDateString,
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: false,
            formatProfile: dstFormatProfile);

        foreach (var assetComparison in comparison.AssetsOnlyInDestination.Concat(comparison.ModifiedAssets))
        {
            if (assetComparison.DestinationRecord != null)
            {
                var record = assetComparison.DestinationRecord;
                if (record.Data != null)
                    record = record with { Data = (byte[])record.Data.Clone() };
                var clonedHost = Archive.CreateAssetHostForStorage(
                    record,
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
