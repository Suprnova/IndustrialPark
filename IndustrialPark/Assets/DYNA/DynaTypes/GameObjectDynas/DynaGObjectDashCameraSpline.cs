using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class DynaGObjectDashCameraSpline : AssetDYNA
    {
        private const string dynaCategoryName = "game_object:dash_camera_spline";
        public override string TypeString => dynaCategoryName;
        public override string AssetInfo => HexUIntTypeConverter.StringFromAssetID(Spline);

        protected override short constVersion => 2;

        [Category(dynaCategoryName), ValidReferenceRequired]
        public AssetID Spline { get; set; }

        public DynaGObjectDashCameraSpline(AssetRecord record, EndianReader reader) : base(record, DynamicKind.DashCameraSpline, reader)
        {
            Spline = reader.ReadUInt32();
        }

        protected override void SerializeDyna(EndianWriter writer)
        {
            writer.Write(Spline);
        }
    }
}