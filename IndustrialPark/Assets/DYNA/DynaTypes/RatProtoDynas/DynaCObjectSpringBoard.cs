using HipHopFile;
using SharpDX;
using System.Collections.Generic;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public enum DynaSpringBoardType
    {
        Idle = 0,
        Compressing = 1,
        Compressed = 2,
        Launching = 3
    }

    public class DynaCObjectSpringBoard : RenderableRotatableDynaBase
    {
        private const string dynaCategoryName = "Context Object:SpringBoard";
        public override string TypeString => dynaCategoryName;
        public override string AssetInfo => HexUIntTypeConverter.StringFromAssetID(ModelID);

        protected override short constVersion => 4;

        [Category(dynaCategoryName)]
        public AssetID ModelID { get; set; }
        [Category(dynaCategoryName)]
        public AssetSingle Adjustment { get; set; }
        [Category(dynaCategoryName)]
        public AssetByte Top { get; set; }
        [Category(dynaCategoryName)]
        public DynaSpringBoardType SpringboardType { get; set; }
        [Category(dynaCategoryName)]
        public AssetByte Size { get; set; }

        public DynaCObjectSpringBoard(string assetName, Vector3 position) : base(assetName, DynamicKind.ContextObjectSpringboard, position)
        {
        }

        public DynaCObjectSpringBoard(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, DynamicKind.ContextObjectSpringboard, reader)
        {
            _position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            _yaw = reader.ReadSingle();
            _pitch = reader.ReadSingle();
            _roll = reader.ReadSingle();
            ModelID = reader.ReadUInt32();
            Adjustment = reader.ReadSingle();
            Top = reader.ReadByte();
            SpringboardType = (DynaSpringBoardType)reader.ReadByte();
            Size = reader.ReadByte();

            reader.BaseStream.Position += 1;
        }

        protected override void SerializeDyna(EndianBinaryWriter writer)
        {
            writer.Write(_position.X);
            writer.Write(_position.Y);
            writer.Write(_position.Z);
            writer.Write(_yaw);
            writer.Write(_pitch);
            writer.Write(_roll);
            writer.Write(ModelID);
            writer.Write(Adjustment);
            writer.Write(Top);
            writer.Write((byte)SpringboardType);
            writer.Write(Size);
            writer.Write((byte)0);
        }
    }
}