namespace IndustrialPark.Assets
{
    public interface ISoundInfoAsset<T> where T : ISoundInfoAsset<T>
    {
        uint assetID { get; }
        AssetRecord BuildAssetRecord(Platform platform);
        void Merge(T asset);
    }
}
