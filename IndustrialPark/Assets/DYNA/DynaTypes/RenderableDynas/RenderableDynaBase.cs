using HipHopFile;
using IndustrialPark.ArchiveEditors;
using SharpDX;
using System.Collections.Generic;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public abstract class RenderableDynaBase : AssetDYNA, IPositionableAsset, IAssetCopyPasteTransformation
    {
        private const string dynaCategoryName = "Placement";

        protected Vector3 _position;
        [Category(dynaCategoryName)]
        public virtual AssetSingle PositionX
        {
            get => _position.X;
            set => _position.X = value;
        }
        [Category(dynaCategoryName)]
        public virtual AssetSingle PositionY
        {
            get => _position.Y;
            set => _position.Y = value;
        }
        [Category(dynaCategoryName)]
        public virtual AssetSingle PositionZ
        {
            get => _position.Z;
            set => _position.Z = value;
        }

        public RenderableDynaBase(string assetName, DynamicKind dynaType, Vector3 position) : base(assetName, dynaType)
        {
            _position = position;
        }

        public RenderableDynaBase(Section_AHDR AHDR, DynamicKind type, EndianBinaryReader reader) : base(AHDR, type, reader) { }

        public virtual AssetTransformation GetTransformation() => new AssetTransformation()
        {
            _positionX = _position.X,
            _positionY = _position.Y,
            _positionZ = _position.Z,
        };

        public virtual void SetTransformation(AssetTransformation transformation)
        {
            _position.X = transformation._positionX;
            _position.Y = transformation._positionY;
            _position.Z = transformation._positionZ;
        }
    }
}