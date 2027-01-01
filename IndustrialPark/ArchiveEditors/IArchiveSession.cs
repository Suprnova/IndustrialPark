using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors;

public interface IArchiveSession
{
    bool HasArchive { get; }
    bool IsBusyOrClosing => false;
    string CurrentFilePath { get; }
    string LevelName { get; }
    GameVersion Game { get; }
    Platform Platform { get; }
    bool AutoLayers { get; }
    bool UnsavedChanges { get; set; }
    bool Targeted { get; }
    bool HasSelectedAssets { get; }
    int SelectedLayerIndex { get; set; }

    IEnumerable<AssetHost> Hosts { get; }
    IEnumerable<Asset> Assets => (Hosts ?? Enumerable.Empty<AssetHost>())
        .Where(h => h?.LegacyAsset != null)
        .Select(h => h.LegacyAsset);
    IEnumerable<AssetType> AssetTypes { get; }
    IEnumerable<AssetHost> SelectedHosts { get; }
    IEnumerable<Asset> SelectedAssets => (SelectedHosts ?? Enumerable.Empty<AssetHost>())
        .Where(h => h?.LegacyAsset != null)
        .Select(h => h.LegacyAsset);
    IEnumerable<uint> SelectedAssetIDs { get; }

    bool ContainsAsset(uint assetID);
    bool ContainsAsset(Asset asset) => asset != null && ContainsAsset(asset.assetID);
    bool IsSameArchive(Archive other);

    void BeginTransaction();
    void EndTransaction();
    IDisposable BeginTransactionScope();
    void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard);
    void CommitAssetPropertyChanges(IEnumerable<Asset> assets, bool hard)
    {
        if (assets == null)
            return;

        var requestedAssets = new HashSet<Asset>();
        var requestedIds = new HashSet<uint>();
        foreach (var asset in assets)
        {
            if (asset == null)
                continue;

            requestedAssets.Add(asset);
            requestedIds.Add(asset.assetID);
        }

        if (requestedAssets.Count == 0)
            return;

        var resolvedHosts = new List<AssetHost>();
        foreach (var host in Hosts ?? Enumerable.Empty<AssetHost>())
        {
            if (host == null)
                continue;

            if ((host.LegacyAsset != null && requestedAssets.Contains(host.LegacyAsset)) ||
                requestedIds.Contains(host.AssetID))
            {
                resolvedHosts.Add(host);
            }
        }

        if (resolvedHosts.Count > 0)
            CommitAssetPropertyChanges(resolvedHosts, hard);
    }

    void CollectReferencedTransformHosts(
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        ICollection<AssetHost> destination);

    void CollectReferencedTransformAssets(
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        ICollection<Asset> destination)
    {
        if (destination == null)
            return;

        var hostDestination = new List<AssetHost>();
        CollectReferencedTransformHosts(movedAssetIDs, movedMarkerIDs, hostDestination);
        for (int i = 0; i < hostDestination.Count; i++)
        {
            var legacyAsset = hostDestination[i]?.LegacyAsset;
            if (legacyAsset != null)
                destination.Add(legacyAsset);
        }
    }

    void HideAssets(IEnumerable<uint> assetIDs);
    void CloseArchiveEditor();
    Task CloseArchiveEditorAsync(CancellationToken cancellationToken = default)
    {
        CloseArchiveEditor();
        return Task.CompletedTask;
    }
}
