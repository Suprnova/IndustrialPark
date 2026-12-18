using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class AssetCNTR : BaseAsset
    {
        public override string AssetInfo => $"Count: {Count}";

        [Category("Counter")]
        public short Count { get; set; }

        public AssetCNTR(string assetName) : base(assetName, AssetType.Counter, BaseAssetType.Counter)
        {
        }

        public AssetCNTR(AssetRecord record, EndianReader reader) : base(record, reader)
        {
            Count = reader.ReadInt16();
        }

        public override void Serialize(EndianWriter writer)
        {
            base.Serialize(writer);
            writer.Write(Count);
            writer.Write((short)0);
            SerializeLinks(writer);
        }
    }
}