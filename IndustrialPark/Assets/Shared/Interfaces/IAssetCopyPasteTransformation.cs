using IndustrialPark.ArchiveEditors;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Assets;

public interface IAssetCopyPasteTransformation
{
    AssetTransformation GetTransformation();
    void SetTransformation(AssetTransformation transformation);
}
