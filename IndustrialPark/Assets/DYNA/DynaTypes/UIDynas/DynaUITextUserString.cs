using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class DynaUITextUserString : DynaUIText
    {
        private const string dynaCategoryName = "ui:text:user string";
        public override string TypeString => dynaCategoryName;

        [Category(dynaCategoryName)]
        public byte hardMaxChars { get; set; }
        [Category(dynaCategoryName)]
        public byte softMaxChars { get; set; }

        public DynaUITextUserString(AssetRecord record, EndianReader reader) : base(record, DynamicKind.UITextUserString, reader)
        {
            hardMaxChars = reader.ReadByte();
            softMaxChars = reader.ReadByte();
        }

        protected override void SerializeDyna(EndianWriter writer)
        {
            base.SerializeDyna(writer);
            writer.Write(hardMaxChars);
            writer.Write(softMaxChars);
            writer.Write((short)0);
        }
    }
}