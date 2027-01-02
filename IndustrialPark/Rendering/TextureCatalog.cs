using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

internal sealed class TextureCatalog
{
    private readonly Dictionary<string, ShaderResourceView> textures = new();
    private readonly Dictionary<uint, List<string>> textureNamesByHash = new();

    public int Count => textures.Count;

    public bool TryGetTexture(string name, out ShaderResourceView texture)
    {
        if (name != null && textures.TryGetValue(name, out texture) && texture != null && !texture.IsDisposed)
            return true;
        texture = null;
        return false;
    }

    public bool TryGetTexture(uint assetID, out ShaderResourceView texture)
    {
        if (textureNamesByHash.TryGetValue(assetID, out List<string> names))
        {
            for (int i = 0; i < names.Count; i++)
            {
                if (textures.TryGetValue(names[i], out texture) && texture != null && !texture.IsDisposed)
                    return true;
            }
        }
        texture = null;
        return false;
    }

    public bool Set(string textureName, ShaderResourceView texture, out ShaderResourceView previousTexture)
    {
        bool hadOld = textures.TryGetValue(textureName, out previousTexture);
        textures[textureName] = texture;
        AddTextureNameToHashIndex(textureName);
        return hadOld;
    }

    public bool Remove(string textureName, out ShaderResourceView removedTexture)
    {
        if (textureName == null || !textures.Remove(textureName, out removedTexture))
        {
            removedTexture = null;
            return false;
        }

        RemoveTextureNameFromHashIndex(textureName);
        return true;
    }

    public void Clear(Action<ShaderResourceView> onRemoved = null)
    {
        if (onRemoved != null)
        {
            foreach (ShaderResourceView texture in textures.Values)
                onRemoved(texture);
        }

        textures.Clear();
        textureNamesByHash.Clear();
    }

    private void AddTextureNameToHashIndex(string textureName)
    {
        uint hash = BKDRHash.Calculate(textureName ?? "");
        if (!textureNamesByHash.TryGetValue(hash, out List<string> names))
        {
            names = new List<string>(1);
            textureNamesByHash[hash] = names;
        }

        if (!names.Contains(textureName))
            names.Add(textureName);
    }

    private void RemoveTextureNameFromHashIndex(string textureName)
    {
        uint hash = BKDRHash.Calculate(textureName ?? "");
        if (textureNamesByHash.TryGetValue(hash, out List<string> names))
        {
            names.Remove(textureName);
            if (names.Count == 0)
                textureNamesByHash.Remove(hash);
        }
    }
}
