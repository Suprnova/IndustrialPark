using SharpDX.Direct3D11;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

internal sealed class TextureSubsetIndex
{
    private readonly Dictionary<string, List<SharpSubSet>> subsetsByDiffuseName = new();
    private readonly Dictionary<string, HashSet<SharpSubSet>> subsetsByTextureName = new();
    private readonly List<SharpSubSet> nullDiffuseSubsets = new();
    private ModelMeshRegistry indexedRegistry;
    private long indexedRegistryVersion = -1;
    private bool subsetIndexDirty;
    private bool hasAnimatedSubsets;

    public int RebuildCount { get; private set; }
    public int SubsetsTouchedCount { get; private set; }

    public void Reset()
    {
        subsetsByDiffuseName.Clear();
        subsetsByTextureName.Clear();
        nullDiffuseSubsets.Clear();
        (indexedRegistry, indexedRegistryVersion, subsetIndexDirty, hasAnimatedSubsets) = (null, -1, false, false);
    }

    public void ReapplyAll(IEnumerable<SharpMesh> meshes, TextureCatalog catalog, ShaderResourceView whiteDefault)
    {
        bool clearedAnyAnimated = false;
        if (meshes is ModelMeshRegistry registry)
            foreach (SharpMesh mesh in registry.GetSnapshot())
                clearedAnyAnimated |= ReapplyMeshTextures(mesh, catalog, whiteDefault);
        else if (meshes != null)
            foreach (SharpMesh mesh in meshes)
                clearedAnyAnimated |= ReapplyMeshTextures(mesh, catalog, whiteDefault);

        if (clearedAnyAnimated || hasAnimatedSubsets)
        {
            hasAnimatedSubsets = false;
            if (indexedRegistry != null)
                subsetIndexDirty = true;
        }
    }

    public void ApplyReplace(IEnumerable<SharpMesh> meshes, string textureName, ShaderResourceView texture, ShaderResourceView whiteDefault)
    {
        if (TryEnsureIndex(meshes))
        {
            ApplyReplaceIndexed(textureName, texture, whiteDefault);
            return;
        }

        if (meshes == null)
            return;
        foreach (SharpMesh mesh in meshes)
            if (mesh?.SubSets != null)
                for (int s = 0; s < mesh.SubSets.Count; s++)
                    if (mesh.SubSets[s] != null)
                        UpdateSubsetForReplace(mesh.SubSets[s], textureName, texture, whiteDefault);
    }

    public void SetTextureForAnimation(IEnumerable<SharpMesh> meshes, string diffuseMapName, string newMapName, ShaderResourceView texture)
    {
        if (TryEnsureIndex(meshes))
        {
            List<SharpSubSet> subsets = diffuseMapName == null
                ? nullDiffuseSubsets
                : (subsetsByDiffuseName.TryGetValue(diffuseMapName, out List<SharpSubSet> found) ? found : null);
            if (subsets == null)
                return;

            for (int i = 0; i < subsets.Count; i++)
            {
                SubsetsTouchedCount++;
                UpdateSubsetAnimatedTexture(subsets[i], newMapName, texture);
            }
            return;
        }

        if (meshes == null)
            return;
        foreach (SharpMesh mesh in meshes)
            if (mesh?.SubSets != null)
                for (int s = 0; s < mesh.SubSets.Count; s++)
                {
                    SharpSubSet sub = mesh.SubSets[s];
                    if (sub != null && sub.DiffuseMapName == diffuseMapName)
                    {
                        sub.AnimatedTextureName = newMapName;
                        sub.DiffuseMap = texture;
                    }
                }
    }

    public bool TryApplyDispose(IEnumerable<SharpMesh> meshes, string textureName, ShaderResourceView oldTexture,
        bool oldTextureHasZeroRefs, TextureCatalog catalog, ShaderResourceView whiteDefault)
    {
        if (!TryEnsureIndex(meshes))
            return false;

        ApplyDisposeIndexed(textureName, oldTexture, oldTextureHasZeroRefs, catalog, whiteDefault);
        return true;
    }

    public bool TryApplyBatch(
        IEnumerable<SharpMesh> meshes,
        TextureUpdateBatcher batcher,
        TextureCatalog catalog,
        TextureRetirementTracker retirementTracker,
        ShaderResourceView whiteDefault)
    {
        if (!TryEnsureIndex(meshes))
            return false;

        using (Dictionary<string, ShaderResourceView>.Enumerator removals = batcher.GetPendingRemovalsEnumerator())
        {
            while (removals.MoveNext())
            {
                KeyValuePair<string, ShaderResourceView> entry = removals.Current;
                ShaderResourceView oldTexture = entry.Value;
                bool oldTextureHasZeroRefs = oldTexture != null && !retirementTracker.HasActiveReferences(oldTexture);
                ApplyDisposeIndexed(entry.Key, oldTexture, oldTextureHasZeroRefs, catalog, whiteDefault);
            }
        }

        using (Dictionary<string, ShaderResourceView>.Enumerator replacements = batcher.GetPendingReplacementsEnumerator())
        {
            while (replacements.MoveNext())
            {
                KeyValuePair<string, ShaderResourceView> entry = replacements.Current;
                ApplyReplaceIndexed(entry.Key, entry.Value, whiteDefault);
            }
        }

        return true;
    }

    private void ApplyReplaceIndexed(string textureName, ShaderResourceView texture, ShaderResourceView whiteDefault)
    {
        if (textureName != null && subsetsByTextureName.TryGetValue(textureName, out HashSet<SharpSubSet> subsets))
            foreach (SharpSubSet sub in subsets)
            {
                SubsetsTouchedCount++;
                UpdateSubsetForReplace(sub, textureName, texture, whiteDefault);
            }
    }

    private void ApplyDisposeIndexed(string textureName, ShaderResourceView oldTexture,
        bool oldTextureHasZeroRefs, TextureCatalog catalog, ShaderResourceView whiteDefault)
    {
        if (textureName != null && subsetsByTextureName.TryGetValue(textureName, out HashSet<SharpSubSet> subsets))
            foreach (SharpSubSet sub in subsets)
            {
                SubsetsTouchedCount++;
                if (UpdateSubsetForDispose(sub, textureName, oldTexture, oldTextureHasZeroRefs, catalog, whiteDefault)
                    && !SubsetReferencesTextureName(sub, textureName))
                    subsets.Remove(sub);
            }
    }

    private bool TryEnsureIndex(IEnumerable<SharpMesh> meshes)
    {
        if (meshes is not ModelMeshRegistry registry)
            return false;

        if (!ReferenceEquals(indexedRegistry, registry) || indexedRegistryVersion != registry.Version || subsetIndexDirty)
            Rebuild(registry);
        return true;
    }

    private void Rebuild(ModelMeshRegistry registry)
    {
        SharpMesh[] snapshot = registry.GetSnapshot(out long version);
        subsetsByDiffuseName.Clear();
        subsetsByTextureName.Clear();
        nullDiffuseSubsets.Clear();
        hasAnimatedSubsets = false;

        for (int m = 0; m < snapshot.Length; m++)
        {
            List<SharpSubSet> subsets = snapshot[m]?.SubSets;
            if (subsets == null)
                continue;
            for (int s = 0; s < subsets.Count; s++)
                if (subsets[s] != null)
                    IndexSubset(subsets[s]);
        }

        indexedRegistry = registry;
        indexedRegistryVersion = version;
        subsetIndexDirty = false;
        RebuildCount++;
    }

    private void IndexSubset(SharpSubSet sub)
    {
        string diffuseName = sub.DiffuseMapName;
        if (diffuseName != null)
        {
            AddSubsetToIndex(subsetsByDiffuseName, diffuseName, sub);
            AddSubsetToIndex(subsetsByTextureName, diffuseName, sub);
        }
        else
            nullDiffuseSubsets.Add(sub);

        string animName = sub.AnimatedTextureName;
        if (animName != null)
        {
            hasAnimatedSubsets = true;
            if (animName != diffuseName)
                AddSubsetToIndex(subsetsByTextureName, animName, sub);
        }

        string lightmapName = sub.LightmapName;
        if (lightmapName != null && lightmapName != diffuseName && lightmapName != animName)
            AddSubsetToIndex(subsetsByTextureName, lightmapName, sub);

        string dualName = sub.DualTextureEffect?.Texture?.DiffuseTextureName;
        if (dualName != null && dualName != diffuseName && dualName != animName && dualName != lightmapName)
            AddSubsetToIndex(subsetsByTextureName, dualName, sub);

        string jspDualName = sub.JspDualTextureEffect?.Texture?.DiffuseTextureName;
        if (jspDualName != null && jspDualName != diffuseName && jspDualName != animName && jspDualName != lightmapName && jspDualName != dualName)
            AddSubsetToIndex(subsetsByTextureName, jspDualName, sub);
    }

    private static bool ReapplyMeshTextures(SharpMesh mesh, TextureCatalog catalog, ShaderResourceView whiteDefault)
    {
        List<SharpSubSet> subsets = mesh?.SubSets;
        if (subsets == null)
            return false;

        bool clearedAnyAnimated = false;
        for (int s = 0; s < subsets.Count; s++)
        {
            SharpSubSet sub = subsets[s];
            if (sub == null)
                continue;
            if (sub.AnimatedTextureName != null)
            {
                sub.AnimatedTextureName = null;
                clearedAnyAnimated = true;
            }

            ShaderResourceView diffuse = ResolveOrDefault(catalog, sub.DiffuseMapName, whiteDefault);
            if (sub.DiffuseMap != diffuse)
                sub.DiffuseMap = diffuse;
            sub.Lightmap = sub.LightmapName != null ? ResolveOrDefault(catalog, sub.LightmapName, whiteDefault) : null;
            sub.DualTextureMap = ResolveOrDefault(catalog, sub.DualTextureEffect?.Texture?.DiffuseTextureName, null);
            sub.JspDualTextureMap = ResolveOrDefault(catalog, sub.JspDualTextureEffect?.Texture?.DiffuseTextureName, null);
        }
        return clearedAnyAnimated;
    }

    private static void UpdateSubsetForReplace(SharpSubSet sub, string textureName, ShaderResourceView texture, ShaderResourceView whiteDefault)
    {
        if (textureName == null)
            return;

        ShaderResourceView resolvedTexture = texture != null && !texture.IsDisposed ? texture : null;
        ShaderResourceView resolvedDefaulted = resolvedTexture ?? whiteDefault;
        if ((sub.AnimatedTextureName ?? sub.DiffuseMapName) == textureName)
            sub.DiffuseMap = resolvedDefaulted;
        if (sub.LightmapName == textureName)
            sub.Lightmap = resolvedDefaulted;
        if (sub.DualTextureEffect?.Texture?.DiffuseTextureName == textureName)
            sub.DualTextureMap = resolvedTexture;
        if (sub.JspDualTextureEffect?.Texture?.DiffuseTextureName == textureName)
            sub.JspDualTextureMap = resolvedTexture;
    }

    private void UpdateSubsetAnimatedTexture(SharpSubSet sub, string newMapName, ShaderResourceView texture)
    {
        string oldAnimName = sub.AnimatedTextureName;
        sub.AnimatedTextureName = newMapName;
        sub.DiffuseMap = texture;
        if (newMapName != null)
            hasAnimatedSubsets = true;
        if (oldAnimName == newMapName)
            return;

        if (oldAnimName != null && !SubsetReferencesTextureName(sub, oldAnimName) &&
            subsetsByTextureName.TryGetValue(oldAnimName, out HashSet<SharpSubSet> oldBucket))
            oldBucket.Remove(sub);

        if (newMapName != null)
            GetOrCreateTextureBucket(subsetsByTextureName, newMapName).Add(sub);
    }

    private static bool UpdateSubsetForDispose(SharpSubSet sub, string textureName, ShaderResourceView oldTexture,
        bool oldTextureHasZeroRefs, TextureCatalog catalog, ShaderResourceView whiteDefault)
    {
        bool clearedAnimated = false;
        if (sub.AnimatedTextureName == textureName)
        {
            sub.AnimatedTextureName = null;
            clearedAnimated = true;
            sub.DiffuseMap = ResolveOrDefault(catalog, sub.DiffuseMapName, whiteDefault);
        }
        else if ((sub.AnimatedTextureName == null && sub.DiffuseMapName == textureName) ||
                 (oldTextureHasZeroRefs && ReferenceEquals(sub.DiffuseMap, oldTexture)))
            sub.DiffuseMap = ResolveOrDefault(catalog, sub.AnimatedTextureName ?? sub.DiffuseMapName, whiteDefault);

        if (sub.LightmapName == textureName || (oldTextureHasZeroRefs && ReferenceEquals(sub.Lightmap, oldTexture)))
            sub.Lightmap = sub.LightmapName != null ? ResolveOrDefault(catalog, sub.LightmapName, whiteDefault) : null;

        string dualName = sub.DualTextureEffect?.Texture?.DiffuseTextureName;
        if (dualName == textureName || (oldTextureHasZeroRefs && ReferenceEquals(sub.DualTextureMap, oldTexture)))
            sub.DualTextureMap = ResolveOrDefault(catalog, dualName, null);

        string jspDualName = sub.JspDualTextureEffect?.Texture?.DiffuseTextureName;
        if (jspDualName == textureName || (oldTextureHasZeroRefs && ReferenceEquals(sub.JspDualTextureMap, oldTexture)))
            sub.JspDualTextureMap = ResolveOrDefault(catalog, jspDualName, null);

        return clearedAnimated;
    }

    private static ShaderResourceView ResolveOrDefault(TextureCatalog catalog, string name, ShaderResourceView fallback) =>
        name != null && catalog.TryGetTexture(name, out ShaderResourceView tex) ? tex : fallback;

    private static void AddSubsetToIndex(Dictionary<string, List<SharpSubSet>> index, string name, SharpSubSet subset)
    {
        if (!index.TryGetValue(name, out List<SharpSubSet> list))
            index[name] = list = new List<SharpSubSet>(1);
        list.Add(subset);
    }

    private static void AddSubsetToIndex(Dictionary<string, HashSet<SharpSubSet>> index, string name, SharpSubSet subset) =>
        GetOrCreateTextureBucket(index, name).Add(subset);

    private static HashSet<SharpSubSet> GetOrCreateTextureBucket(Dictionary<string, HashSet<SharpSubSet>> index, string name)
    {
        if (!index.TryGetValue(name, out HashSet<SharpSubSet> set))
            index[name] = set = new HashSet<SharpSubSet>(ReferenceEqualityComparer.Instance);
        return set;
    }

    private static bool SubsetReferencesTextureName(SharpSubSet sub, string textureName) =>
        sub.DiffuseMapName == textureName || sub.AnimatedTextureName == textureName || sub.LightmapName == textureName
        || sub.DualTextureEffect?.Texture?.DiffuseTextureName == textureName
        || sub.JspDualTextureEffect?.Texture?.DiffuseTextureName == textureName;
}
