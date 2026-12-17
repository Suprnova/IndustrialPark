using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;

namespace IndustrialPark.ArchiveEditors;

public interface IArchiveSession
{
    bool HasArchive { get; }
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
    IEnumerable<AssetType> AssetTypes { get; }
    IEnumerable<Asset> SelectedAssets { get; }
    IEnumerable<uint> SelectedAssetIDs { get; }

    bool ContainsAsset(uint assetID);
    bool ContainsAsset(Asset asset);
    bool IsSameArchive(Archive other);

    void BeginTransaction();
    void EndTransaction();
    IDisposable BeginTransactionScope();
    void CommitAssetPropertyChanges(IEnumerable<Asset> assets, bool hard);
    void CollectReferencedTransformAssets(
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        ICollection<IRenderableAsset> destination);

    void HideAssets(IEnumerable<uint> assetIDs);
    void CloseArchiveEditor();
}
