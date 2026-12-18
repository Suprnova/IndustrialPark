using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class DynaLogicReference : AssetDYNA
    {
        private const string dynaCategoryName = "logic:reference";
        public override string TypeString => dynaCategoryName;
        public override string AssetInfo => HexUIntTypeConverter.StringFromAssetID(Initial);

        protected override short constVersion => 1;

        [Category(dynaCategoryName), ValidReferenceRequired]
        public AssetID Initial { get; set; }

        public DynaLogicReference(AssetRecord record, EndianReader reader) : base(record, DynamicKind.LogicReference, reader)
        {
            Initial = reader.ReadUInt32();
        }

        protected override void SerializeDyna(EndianWriter writer)
        {
            writer.Write(Initial);
        }
    }
}