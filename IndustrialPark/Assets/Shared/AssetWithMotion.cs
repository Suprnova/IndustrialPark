using HipHopFile;
using SharpDX;

namespace IndustrialPark.Assets
{
    public abstract class AssetWithMotion : EntityAsset
    {
        public AssetWithMotion(string assetName, AssetType assetType, BaseAssetType baseAssetType, Vector3 position) : base(assetName, assetType, baseAssetType, position) { }

        public AssetWithMotion(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader) { }

        public DynamicTypeDescriptor MotionDescriptor => DynamicTypeDescriptor.Create(Motion);
        public Motion Motion { get; set; }
    }
}