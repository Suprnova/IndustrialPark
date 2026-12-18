using EvilHop.Assets;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class AssetWithData : Asset, IPayloadBackedAsset
    {
        private readonly EvilHopPayloadAsset payload;

        internal PayloadAsset Payload => payload;

        PayloadAsset IPayloadBackedAsset.BackingPayloadAsset => payload;

        [Browsable(false)]
        public byte[] Data
        {
            get => payload.IsNull ? null : payload.GetBytes();
            set => payload.SetBytes(value);
        }

        public override string AssetInfo => payload.ByteLength.ToString() + " B";

        public AssetWithData(string assetName, AssetType assetType, byte[] data)
            : this(assetName, assetType, GameVersion.BFBB, Platform.GameCube, data)
        {
        }

        public AssetWithData(string assetName, AssetType assetType, GameVersion game, Platform platform, byte[] data)
            : base(assetName, assetType, game, platform)
        {
            payload = new EvilHopPayloadAsset(assetType, data);
        }

        public AssetWithData(AssetRecord record) : base(record)
        {
            payload = new EvilHopPayloadAsset(record.AssetType, record.Data);
        }

        public override void Serialize(EndianWriter writer)
        {
            payload.SaveTo(writer.BaseStream);
        }
    }
}