using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class DynaHudModel : DynaHud
    {
        private const string dynaCategoryName = "hud:model";
        public override string TypeString => dynaCategoryName;
        public override string AssetInfo => HexUIntTypeConverter.StringFromAssetID(Model);

        protected override short constVersion => 1;

        [Category(dynaCategoryName),
            Description("It needs to be a hash of the model's name without the .dff or else it won't play the spinning animation for some reason"),
            ValidReferenceRequired]
        public AssetID Model { get; set; }

        public DynaHudModel(AssetRecord record, EndianReader reader) : base(record, DynamicKind.HUDModel, reader)
        {
            Model = reader.ReadUInt32();
        }

        protected override void SerializeDyna(EndianWriter writer)
        {
            SerializeDynaHud(writer);
            writer.Write(Model);
        }
    }
}