using HipHopFile;
using IndustrialPark.ArchiveEditors;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.ComponentModel;
using System.Windows.Forms;

namespace IndustrialPark.Assets
{
    public class AssetZLIN : BaseAsset, IPositionableAsset, IAssetCopyPasteTransformation
    {
        private const string categoryName = "Zip Line";
        public override string AssetInfo => HexUIntTypeConverter.StringFromAssetID(Spline);

        [Category(categoryName)]
        public AssetByte DismountType { get; set; }

        private Vector3 _position;
        [Category(categoryName)]
        public AssetSingle PositionX
        {
            get => _position.X;
            set => _position.X = value;
        }
        [Category(categoryName)]
        public AssetSingle PositionY
        {
            get => _position.Y;
            set => _position.Y = value;
        }
        [Category(categoryName)]
        public AssetSingle PositionZ
        {
            get => _position.Z;
            set => _position.Z = value;
        }

        [Category(categoryName)]
        public AssetSingle HangLength { get; set; }

        [Category(categoryName), ValidReferenceRequired]
        public AssetID Spline { get; set; }

        [Category(categoryName), ValidReferenceRequired]
        public AssetID Entity { get; set; }

        [Category(categoryName)]
        public AssetSingle Speed { get; set; }

        [Category(categoryName)]
        public FlagBitmask ZipLineFlags { get; set; } = IntFlagsDescriptor();

        public AssetZLIN(string assetName, Vector3 position) : base(assetName, AssetType.ZipLine, BaseAssetType.ZipLine)
        {
            _position = position;
        }

        public AssetZLIN(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader)
        {
            DismountType = reader.ReadByte();
            reader.BaseStream.Position += 3;
            _position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            HangLength = reader.ReadSingle();
            Spline = reader.ReadUInt32();
            Entity = reader.ReadUInt32();
            Speed = reader.ReadSingle();
            ZipLineFlags.FlagValueInt = reader.ReadUInt32();
        }

        public override void Serialize(EndianBinaryWriter writer)
        {
            base.Serialize(writer);

            writer.Write(DismountType);
            writer.Write(new byte[3]);
            writer.Write(_position.X);
            writer.Write(_position.Y);
            writer.Write(_position.Z);
            writer.Write(HangLength);
            writer.Write(Spline);
            writer.Write(Entity);
            writer.Write(Speed);
            writer.Write(ZipLineFlags.FlagValueInt);

            SerializeLinks(writer);
        }

        public AssetTransformation GetTransformation() => new AssetTransformation()
        {
            _positionX = _position.X,
            _positionY = _position.Y,
            _positionZ = _position.Z,
        };

        public void SetTransformation(AssetTransformation transformation)
        {
            _position.X = transformation._positionX;
            _position.Y = transformation._positionY;
            _position.Z = transformation._positionZ;
        }
    }
}