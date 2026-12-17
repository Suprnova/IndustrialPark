using System.Collections.Generic;

namespace IndustrialPark;

internal sealed class TextureReplacementBatch<TTexture> where TTexture : class
{
    private readonly Dictionary<TTexture, TTexture> replacements = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> pendingNames = new();

    public bool HasPendingNames => pendingNames.Count > 0;

    public void Record(string textureName, TTexture oldTexture, TTexture newTexture)
    {
        if (textureName != null)
            pendingNames.Add(textureName);
        if (oldTexture != null && !ReferenceEquals(oldTexture, newTexture))
            replacements[oldTexture] = newTexture;
    }

    public bool ContainsPendingName(string textureName) =>
        textureName != null && pendingNames.Contains(textureName);

    public TTexture Resolve(TTexture texture) =>
        Resolve(texture, out _);

    public TTexture Resolve(TTexture texture, out bool cycleDetected)
    {
        cycleDetected = false;
        if (texture == null || replacements.Count == 0 || !replacements.TryGetValue(texture, out var next))
            return texture;

        if (next == null || !replacements.ContainsKey(next))
            return next;

        var visited = new HashSet<TTexture>(ReferenceEqualityComparer.Instance) { texture };
        var current = texture;
        while (current != null && replacements.TryGetValue(current, out next))
        {
            if (next == null)
                return null;

            if (!visited.Add(next))
            {
                cycleDetected = true;
                return current;
            }

            current = next;
        }

        return current;
    }

    public void Clear()
    {
        replacements.Clear();
        pendingNames.Clear();
    }
}
