using HipHopFile;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class AssetMODL : AssetRenderWareModel
    {
        public AssetMODL(string assetName, byte[] data) : base(assetName, AssetType.Model, data) { }

        public AssetMODL(Section_AHDR AHDR) : base(AHDR) { }

        [Browsable(false)]
        public string fileNameWithoutExtension => assetName.Replace(".dff", "");
    }
}
