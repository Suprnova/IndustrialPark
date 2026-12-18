using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class DynaNPCGroup : AssetDYNA
    {
        private const string dynaCategoryName = "npc:group";
        public override string TypeString => dynaCategoryName;

        protected override short constVersion => 1;

        [Category(dynaCategoryName)]
        public int MaxAttackers { get; set; }

        public DynaNPCGroup(AssetRecord record, EndianReader reader) : base(record, DynamicKind.NPCGroup, reader)
        {
            MaxAttackers = reader.ReadInt32();
        }

        protected override void SerializeDyna(EndianWriter writer)
        {
            writer.Write(MaxAttackers);
        }
    }
}