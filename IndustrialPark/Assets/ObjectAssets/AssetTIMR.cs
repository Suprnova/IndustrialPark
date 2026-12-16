using HipHopFile;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class AssetTIMR : BaseAsset
    {
        private const string categoryName = "Timer";
        public override string AssetInfo => $"Time: {Time}";

        [Category(categoryName)]
        public AssetSingle Time { get; set; }
        [Category(categoryName)]
        public AssetSingle RandomRange { get; set; }

        public AssetTIMR(string assetName) : base(assetName, AssetType.Timer, BaseAssetType.Timer)
        {
            Time = 1;
        }

        public AssetTIMR(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader)
        {
            Time = reader.ReadSingle();

            if (game != GameVersion.N100F)
                RandomRange = reader.ReadSingle();
        }

        public override void Serialize(EndianBinaryWriter writer)
        {

            base.Serialize(writer);
            writer.Write(Time);

            if (game != GameVersion.N100F)
                writer.Write(RandomRange);
            SerializeLinks(writer);


        }

        public override void SetDynamicProperties(DynamicTypeDescriptor dt)
        {
            if (game == GameVersion.N100F)
                dt.RemoveProperty("RandomRange");
            base.SetDynamicProperties(dt);
        }
    }
}