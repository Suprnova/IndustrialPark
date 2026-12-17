using HipHopFile;
using SharpDX;
using System.Collections.Generic;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class DynaCameraPreset : RenderableRotatableDynaBase
    {
        private const string dynaCategoryName = "camera:preset";
        public override string TypeString => dynaCategoryName;
        public override string AssetInfo => HexUIntTypeConverter.StringFromAssetID(Checkpoint);

        protected override short constVersion => 1;

        [Category(dynaCategoryName)]
        public FlagBitmask CameraPresetFlags { get; set; } = IntFlagsDescriptor();
        [Category(dynaCategoryName)]
        public AssetID Checkpoint { get; set; }


        public DynaCameraPreset(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, DynamicKind.CameraPreset, reader)
        {

            CameraPresetFlags.FlagValueInt = reader.ReadUInt32();
            Checkpoint = reader.ReadUInt32();

            _position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            _yaw = reader.ReadSingle();
            _pitch = reader.ReadSingle();
            _roll = reader.ReadSingle();
        }

        protected override void SerializeDyna(EndianBinaryWriter writer)
        {
            writer.Write(CameraPresetFlags.FlagValueInt);
            writer.Write(Checkpoint);
            writer.Write(_position.X);
            writer.Write(_position.Y);
            writer.Write(_position.Z);
            writer.Write(_yaw);
            writer.Write(_pitch);
            writer.Write(_roll);
        }



    }
}