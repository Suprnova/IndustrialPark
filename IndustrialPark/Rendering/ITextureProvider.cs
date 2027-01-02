using RenderWareFile.Sections;
using SharpDX.Direct3D11;

namespace IndustrialPark.Rendering;

public interface ITextureProvider
{
    ShaderResourceView GetTextureFromDictionary(Material_0007 material);
    ShaderResourceView GetTextureFromDictionary(string name);
    ShaderResourceView GetTextureFromDictionary(uint assetID);
    bool TryGetTexture(string name, out ShaderResourceView texture);
    bool TryGetTexture(uint assetID, out ShaderResourceView texture);
    bool IsSelected(string texture);
    void DisposeTextures();
    void ClearTextures();
}
