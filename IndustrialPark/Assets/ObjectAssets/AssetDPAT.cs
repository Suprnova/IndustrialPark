
namespace IndustrialPark.Assets
{
    public class AssetDPAT : BaseAsset
    {
        public AssetDPAT(string assetName) : base(assetName, AssetType.Dispatcher, BaseAssetType.Dispatcher) { }

        public AssetDPAT(AssetRecord record, EndianReader reader) : base(record, reader) { }

        public override void Serialize(EndianWriter writer)
        {
            base.Serialize(writer);
            SerializeLinks(writer);
        }
    }
}