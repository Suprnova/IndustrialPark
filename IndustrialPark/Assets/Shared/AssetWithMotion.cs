using HipHopFile;
using SharpDX;

namespace IndustrialPark.Assets
{
    public abstract class AssetWithMotion : EntityAsset
    {
        public AssetWithMotion(string assetName, AssetType assetType, BaseAssetType baseAssetType, Vector3 position) : base(assetName, assetType, baseAssetType, position) { }

        public AssetWithMotion(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader) { }

        private Motion _motion;
        private DynamicTypeDescriptor _motionDescriptor;

        public DynamicTypeDescriptor MotionDescriptor
        {
            get
            {
                if (_motion == null)
                    return null;

                if (_motionDescriptor == null || !ReferenceEquals(_motionDescriptor.Component, _motion))
                    _motionDescriptor = DynamicTypeDescriptor.Create(_motion);

                return _motionDescriptor;
            }
        }

        public Motion Motion
        {
            get => _motion;
            set
            {
                if (!ReferenceEquals(_motion, value))
                {
                    _motion = value;
                    _motionDescriptor = null;
                }
            }
        }
    }
}