
namespace IndustrialPark.Assets
{
    public class DynaUIController : DynaUI
    {
        private const string dynaCategoryName = "ui:controller";
        public override string TypeString => dynaCategoryName;

        protected override short constVersion => 0;

        public DynaUIController(AssetRecord record, EndianReader reader) : base(record, DynamicKind.UIController, reader)
        {
        }

        protected override void SerializeDyna(EndianWriter writer)
        {
            SerializeDynaUI(writer);
        }
    }
}