using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class DynaHudImage : DynaHud
    {
        private const string dynaCategoryName = "hud:image";
        public override string TypeString => dynaCategoryName;
        public override string AssetInfo => HexUIntTypeConverter.StringFromAssetID(Texture);

        protected override short constVersion => 1;

        [Category(dynaCategoryName), ValidReferenceRequired]
        public AssetID Texture { get; set; }

        public DynaHudImage(AssetRecord record, EndianReader reader) : base(record, DynamicKind.HUDImage, reader)
        {
            Texture = reader.ReadUInt32();
        }

        protected override void SerializeDyna(EndianWriter writer)
        {
            SerializeDynaHud(writer);
            writer.Write(Texture);
        }
    }
}