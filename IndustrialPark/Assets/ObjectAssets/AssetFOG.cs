using IndustrialPark.Assets.Colors;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class AssetFOG : BaseAsset
    {
        private const string categoryName = "Fog";

        [Category(categoryName)]
        public AssetColor FogColor { get; set; }
        [Category(categoryName)]
        public AssetColor BackgroundColor { get; set; }
        [Category(categoryName)]
        public AssetSingle FogDensity { get; set; }
        [Category(categoryName)]
        public AssetSingle StartDistance { get; set; }
        [Category(categoryName)]
        public AssetSingle EndDistance { get; set; }
        [Category(categoryName)]
        public AssetSingle TransitionTime { get; set; }
        [Category(categoryName)]
        public byte FogType { get; set; }

        public AssetFOG(string assetName) : base(assetName, AssetType.Fog, BaseAssetType.Fog)
        {
            BackgroundColor = new AssetColor();
            FogColor = new AssetColor();
            FogDensity = 1;
            StartDistance = 100;
            EndDistance = 400;
        }

        public AssetFOG(AssetRecord record, EndianReader reader) : base(record, reader)
        {
            BackgroundColor = reader.ReadColor();
            FogColor = reader.ReadColor();
            FogDensity = reader.ReadSingle();
            StartDistance = reader.ReadSingle();
            EndDistance = reader.ReadSingle();
            TransitionTime = reader.ReadSingle();
            FogType = reader.ReadByte();
        }

        public override void Serialize(EndianWriter writer)
        {
            base.Serialize(writer);

            writer.WriteColor(BackgroundColor);
            writer.WriteColor(FogColor);
            writer.Write(FogDensity);
            writer.Write(StartDistance);
            writer.Write(EndDistance);
            writer.Write(TransitionTime);
            writer.Write(FogType);
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((byte)0);

            SerializeLinks(writer);
        }
    }
}