using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

internal sealed class TextureUpdateBatcher
{
    private readonly TextureReplacementBatch<ShaderResourceView> pendingBatch = new();
    private bool hasPendingRemovals;
    private int updateDepth;

    public bool IsBatching => updateDepth != 0;
    public int UpdateDepth => updateDepth;
    public bool HasPendingNames => pendingBatch.HasPendingNames;
    public bool HasPendingRemovals => hasPendingRemovals;

    public void Begin() => updateDepth++;

    public bool End()
    {
        if (updateDepth == 0)
            throw new InvalidOperationException("No texture update batch is active.");

        return --updateDepth == 0;
    }

    public void RecordReplacement(string textureName, ShaderResourceView texture) =>
        pendingBatch.Record(textureName, texture);

    public void MarkPendingRemoval() => hasPendingRemovals = true;

    public bool ConsumePendingRemovals()
    {
        if (!hasPendingRemovals)
            return false;

        hasPendingRemovals = false;
        return true;
    }

    public bool ContainsPendingName(string textureName) =>
        pendingBatch.ContainsPendingName(textureName);

    public ShaderResourceView ResolvePendingTexture(
        ShaderResourceView current,
        string textureName,
        TextureCatalog catalog,
        ShaderResourceView defaultTexture)
    {
        if (textureName == null || !pendingBatch.ContainsPendingName(textureName))
            return current;

        return catalog.TryGetTexture(textureName, out ShaderResourceView active)
            ? active
            : defaultTexture;
    }

    public void ApplyPendingMeshes(
        IEnumerable<SharpMesh> meshes,
        TextureCatalog catalog,
        ShaderResourceView whiteDefault)
    {
        if (meshes is ModelMeshRegistry registry)
        {
            SharpMesh[] snapshot = registry.GetSnapshot();
            for (int m = 0; m < snapshot.Length; m++)
                ApplyPendingMeshTextures(snapshot[m], catalog, whiteDefault);
        }
        else if (meshes != null)
        {
            foreach (SharpMesh mesh in meshes)
                ApplyPendingMeshTextures(mesh, catalog, whiteDefault);
        }
    }

    public void ClearPending()
    {
        pendingBatch.Clear();
        hasPendingRemovals = false;
    }

    public void Reset()
    {
        pendingBatch.Clear();
        hasPendingRemovals = false;
        updateDepth = 0;
    }

    private void ApplyPendingMeshTextures(
        SharpMesh mesh,
        TextureCatalog catalog,
        ShaderResourceView whiteDefault)
    {
        List<SharpSubSet> subsets = mesh?.SubSets;
        if (subsets == null)
            return;

        for (int s = 0; s < subsets.Count; s++)
        {
            SharpSubSet sub = subsets[s];
            if (sub == null)
                continue;

            string name = sub.AnimatedTextureName ?? sub.DiffuseMapName;
            sub.DiffuseMap = ResolvePendingTexture(sub.DiffuseMap, name, catalog, whiteDefault);

            if (sub.LightmapName != null)
                sub.Lightmap = ResolvePendingTexture(sub.Lightmap, sub.LightmapName, catalog, whiteDefault);

            string dualName = sub.DualTextureEffect?.Texture?.DiffuseTextureName;
            if (dualName != null)
                sub.DualTextureMap = ResolvePendingTexture(sub.DualTextureMap, dualName, catalog, defaultTexture: null);

            string jspDualName = sub.JspDualTextureEffect?.Texture?.DiffuseTextureName;
            if (jspDualName != null)
                sub.JspDualTextureMap = ResolvePendingTexture(sub.JspDualTextureMap, jspDualName, catalog, defaultTexture: null);
        }
    }
}
