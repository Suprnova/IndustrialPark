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

    IEnumerable<Asset> Assets { get; }
    IEnumerable<AssetHost> Hosts => (Assets ?? Enumerable.Empty<Asset>())
        .Where(a => a != null)
        .Select(a => AssetHost.FromLegacy(a, Platform, a.alignment));
    IEnumerable<AssetType> AssetTypes { get; }
    IEnumerable<Asset> SelectedAssets { get; }
    IEnumerable<AssetHost> SelectedHosts => SelectedAssets
        .Where(a => a != null)
        .Select(a => AssetHost.FromLegacy(a, Platform, a.alignment));
    IEnumerable<uint> SelectedAssetIDs { get; }

    bool ContainsAsset(uint assetID);
    bool ContainsAsset(Asset asset);
    bool IsSameArchive(Archive other);

    void BeginTransaction();
    void EndTransaction();
    IDisposable BeginTransactionScope();
    void CommitAssetPropertyChanges(IEnumerable<Asset> assets, bool hard);
    void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard)
    {
        if (hosts == null)
            return;

        var legacyAssets = hosts
            .Where(h => h?.LegacyAsset != null)
            .Select(h => h.LegacyAsset)
            .ToList();

        if (legacyAssets.Count > 0)
            CommitAssetPropertyChanges(legacyAssets, hard);
    }

    void CollectReferencedTransformAssets(
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        ICollection<Asset> destination);

    void CollectReferencedTransformHosts(
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        ICollection<AssetHost> destination)
    {
        if (destination == null)
            return;

        var legacyDestination = new List<Asset>();
        CollectReferencedTransformAssets(movedAssetIDs, movedMarkerIDs, legacyDestination);
        for (int i = 0; i < legacyDestination.Count; i++)
        {
            var asset = legacyDestination[i];
            if (asset != null)
                destination.Add(AssetHost.FromLegacy(asset, Platform, asset.alignment));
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
