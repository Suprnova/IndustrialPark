namespace IndustrialPark.Assets;

public interface IPositionableAsset
{
    AssetSingle PositionX { get; set; }
    AssetSingle PositionY { get; set; }
    AssetSingle PositionZ { get; set; }
    uint assetID { get; }
    bool isSelected { get; }
}
