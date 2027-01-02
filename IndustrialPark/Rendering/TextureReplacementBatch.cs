using System.Collections.Generic;

namespace IndustrialPark.Rendering;

internal sealed class TextureReplacementBatch<TTexture> where TTexture : class
{
    private readonly Dictionary<string, TTexture> pendingByName = new();

    public bool HasPendingNames => pendingByName.Count > 0;

    public void Record(string textureName, TTexture newTexture)
    {
        if (textureName != null)
            pendingByName[textureName] = newTexture;
    }

    public bool Remove(string textureName) =>
        textureName != null && pendingByName.Remove(textureName);

    public bool ContainsPendingName(string textureName) =>
        textureName != null && pendingByName.ContainsKey(textureName);

    public Dictionary<string, TTexture>.Enumerator GetEnumerator() =>
        pendingByName.GetEnumerator();

    public bool TryResolve(string textureName, out TTexture texture)
    {
        if (textureName != null && pendingByName.TryGetValue(textureName, out texture))
            return true;

        texture = null;
        return false;
    }

    public TTexture Resolve(string textureName, TTexture current) =>
        TryResolve(textureName, out TTexture resolved) ? resolved : current;

    public void Clear() => pendingByName.Clear();
}
