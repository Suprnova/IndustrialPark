using SharpDX.Direct3D11;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

internal sealed class TextureRetirementTracker
{
    private readonly HashSet<ShaderResourceView> retiredTextures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ShaderResourceView, int> activeTextureRefCounts = new(ReferenceEqualityComparer.Instance);
    private readonly List<ShaderResourceView> retiredScratch = new();

    public int RetiredCount => retiredTextures.Count;

    public bool HasActiveReferences(ShaderResourceView texture) =>
        texture != null && activeTextureRefCounts.TryGetValue(texture, out int count) && count > 0;

    public int GetActiveRefCount(ShaderResourceView texture) =>
        texture != null && activeTextureRefCounts.TryGetValue(texture, out int count) ? count : 0;

    public void TrackAssignment(
        bool hadOld,
        ShaderResourceView oldTexture,
        ShaderResourceView newTexture,
        ShaderResourceView defaultWhiteTexture)
    {
        if (!hadOld || !ReferenceEquals(oldTexture, newTexture))
        {
            if (hadOld)
            {
                DecrementActiveRefCount(oldTexture);
                Retire(oldTexture, defaultWhiteTexture);
            }

            IncrementActiveRefCount(newTexture);
        }
    }

    public void IncrementActiveRefCount(ShaderResourceView texture)
    {
        if (texture == null)
            return;

        activeTextureRefCounts.TryGetValue(texture, out int count);
        activeTextureRefCounts[texture] = count + 1;
    }

    public void DecrementActiveRefCount(ShaderResourceView texture)
    {
        if (texture == null)
            return;

        if (activeTextureRefCounts.TryGetValue(texture, out int count))
        {
            if (count <= 1)
                activeTextureRefCounts.Remove(texture);
            else
                activeTextureRefCounts[texture] = count - 1;
        }
    }

    public void Retire(ShaderResourceView texture, ShaderResourceView defaultWhiteTexture)
    {
        if (texture != null && texture != defaultWhiteTexture && !texture.IsDisposed)
            retiredTextures.Add(texture);
    }

    public void ClearActiveRefCounts() => activeTextureRefCounts.Clear();

    public void DisposeRetired(SharpDevice device)
    {
        if (retiredTextures.Count == 0)
            return;

        retiredScratch.Clear();
        try
        {
            foreach (ShaderResourceView texture in retiredTextures)
            {
                if (texture == null || !activeTextureRefCounts.TryGetValue(texture, out int count) || count <= 0)
                    retiredScratch.Add(texture);
            }

            if (retiredScratch.Count == 0)
                return;

            for (int i = 0; i < retiredScratch.Count; i++)
            {
                ShaderResourceView texture = retiredScratch[i];
                retiredTextures.Remove(texture);
                if (texture != null)
                {
                    device?.EvictPixelShaderResource(texture);
                    if (!texture.IsDisposed)
                        texture.Dispose();
                }
            }
        }
        finally
        {
            retiredScratch.Clear();
        }
    }
}
