using IndustrialPark.Archives;
using IndustrialPark.Assets;

namespace IndustrialPark.Undo;

public class AssetAddedAction : IReversibleAction
{
    public uint AssetID => Record.AssetID;
    public bool AssetRemoved => assetRemoved;
    public byte[] AssetData => Record.Data;

    private AssetRepository assetRepository;
    public AssetRecord Record { get; private set; }
    private bool assetRemoved;

    public AssetAddedAction(ArchiveSession session, AssetRepository assetRepository, Asset asset, bool assetRemoved = false)
    {
        this.assetRepository = assetRepository;
        Record = AssetService.BuildAssetRecord(asset, session.Platform);
        this.assetRemoved = assetRemoved;
    }

    public void Undo()
    {
        if (assetRemoved)
            AddAsset();
        else
            RemoveAsset();
    }

    public void Redo()
    {
        if (assetRemoved)
            RemoveAsset();
        else
            AddAsset();
    }

    private void AddAsset()
    {
        var asset = AssetService.ConvertRecordToAsset(Record, false, out _);
        assetRepository.Add(asset);
    }

    private void RemoveAsset()
    {
        assetRepository.Remove(Record.AssetID);
    }

    public override string ToString()
    {
        return $"Asset [{Record.AssetID:X8}] {Record.AssetName} ({AssetTypeContainer.AssetTypeToString(Record.AssetType)}) {(assetRemoved ? "removed" : "added")}";
    }

    public void UpdateAssetData(byte[] data)
    {
        Record = Record with { Data = data };
    }
}
