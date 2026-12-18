using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class DynaHudText : DynaHud
    {
        protected override short constVersion => 1;

        private const string dynaCategoryName = "hud:text";
        public override string TypeString => dynaCategoryName;
        public override string AssetInfo => $"{HexUIntTypeConverter.StringFromAssetID(TextBox)} {HexUIntTypeConverter.StringFromAssetID(Text)}";

        [Category(dynaCategoryName), ValidReferenceRequired]
        public AssetID TextBox { get; set; }
        [Category(dynaCategoryName), ValidReferenceRequired]
        public AssetID Text { get; set; }

        public DynaHudText(AssetRecord record, EndianReader reader) : base(record, DynamicKind.HUDText, reader)
        {
            TextBox = reader.ReadUInt32();
            Text = reader.ReadUInt32();
        }

        protected override void SerializeDyna(EndianWriter writer)
        {
            SerializeDynaHud(writer);
            writer.Write(TextBox);
            writer.Write(Text);
        }
    }
}