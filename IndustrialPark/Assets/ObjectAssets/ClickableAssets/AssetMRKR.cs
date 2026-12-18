using HipHopFile;
using IndustrialPark.ArchiveEditors;
using SharpDX;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class AssetMRKR : Asset, IPositionableAsset, IAssetCopyPasteTransformation
    {
        private const string categoryName = "Marker";

        private Vector3 _position;
        [Category(categoryName)]
        public virtual AssetSingle PositionX
        {
            get => _position.X;
            set => _position.X = value;
        }
        [Category(categoryName)]
        public virtual AssetSingle PositionY
        {
            get => _position.Y;
            set => _position.Y = value;
        }
        [Category(categoryName)]
        public virtual AssetSingle PositionZ
        {
            get => _position.Z;
            set => _position.Z = value;
        }

        public AssetMRKR(string assetName, Vector3 position) : base(assetName, AssetType.Marker)
        {
            _position = position;
        }

        public AssetMRKR(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR)
        {
            _position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }

        public override void Serialize(EndianBinaryWriter writer)
        {
            writer.Write(_position.X);
            writer.Write(_position.Y);
            writer.Write(_position.Z);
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