using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class AssetWithData : Asset
    {
        [Browsable(false)]
        public byte[] Data { get; set; }

        public override string AssetInfo => Data.Length.ToString() + " B";

        public AssetWithData(string assetName, AssetType assetType, byte[] data) : base(assetName, assetType)
        {
            Data = data;
        }

        public AssetWithData(AssetRecord record) : base(record)
        {
            Data = record.Data;
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(Data);
        }
    }
}