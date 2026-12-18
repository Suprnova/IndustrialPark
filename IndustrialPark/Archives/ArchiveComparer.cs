using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Archives;

public readonly record struct ArchiveAssetKey(uint AssetID, AssetType AssetType);

public class ArchiveComparer
{
    private readonly Archive source;
    private readonly Archive destination;

    public ArchiveComparer(Archive source, Archive destination)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.destination = destination ?? throw new ArgumentNullException(nameof(destination));
    }

    public static ArchiveComparisonResult CompareArchives(Archive source, Archive destination) =>
        new ArchiveComparer(source, destination).Compare();

    public static Archive CreateDeltaArchive(Archive source, Archive destination) =>
        new ArchiveComparer(source, destination).CreateDeltaArchive();

    public ArchiveComparisonResult Compare()
    {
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

    public Archive CreateDeltaArchive()
    {
        var comparison = Compare();
        var delta = new Archive(
            destination.Platform,
            destination.Game,
            destination.FileDate,
            destination.DateString,
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: false);

        foreach (var assetComparison in comparison.AssetsOnlyInDestination.Concat(comparison.ModifiedAssets))
        {
            if (assetComparison.DestinationHost != null)
            {
                var record = assetComparison.DestinationHost.ToAssetRecord(destination.Game, destination.Platform);
                var clonedHost = Archive.CreateAssetHostForStorage(
                    record,
                    destination.Game,
                    destination.Platform,
                    testBuild: false,
                    out _,
                    destination.FormatProfile);
                delta.AddNewAssetHost(clonedHost, -1);
            }
            else if (assetComparison.DestinationAsset != null)
            {
                var record = AssetService.BuildAssetRecord(assetComparison.DestinationAsset, destination.Platform);
                var clonedHost = Archive.CreateAssetHostForStorage(
                    record,
                    destination.Game,
                    destination.Platform,
                    testBuild: false,
                    out _,
                    destination.FormatProfile);
                delta.AddNewAssetHost(clonedHost, -1);
            }
        }

        foreach (var assetComparison in comparison.AssetsOnlyInSource)
        {
            var sourceHost = assetComparison.SourceHost;
            var removedAsset = sourceHost != null
                ? new AssetGeneric(sourceHost.AssetName, sourceHost.AssetType, []) { assetID = sourceHost.AssetID }
                : new AssetGeneric(assetComparison.SourceAsset.assetName, assetComparison.SourceAsset.assetType, []) { assetID = assetComparison.SourceAsset.assetID };
            delta.AddNewAsset(removedAsset, -1);
        }
        
        // identical assets: skip

        return delta;
    }

    private static ArchiveAssetKey GetAssetKey(AssetHost host) => new(host.AssetID, host.AssetType);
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
}
