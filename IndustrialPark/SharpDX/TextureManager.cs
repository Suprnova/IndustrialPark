using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile.Sections;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public class TextureManager : ITextureProvider, IGpuResourceOwner
{
    private IRenderContext renderContext;
    private readonly Func<IEnumerable<IArchiveSession>> archiveSessionsProvider;
    private readonly Action<IEnumerable<AssetRWTX>, IArchiveDisplaySink, IArchivePromptService> textureDisplaySetup;
    private Dictionary<string, ShaderResourceView> Textures = new Dictionary<string, ShaderResourceView>();
    private readonly Dictionary<uint, List<string>> textureNamesByHash = new();
    private readonly HashSet<ShaderResourceView> retiredTextures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ShaderResourceView, int> activeTextureRefCounts = new(ReferenceEqualityComparer.Instance);
    private readonly List<ShaderResourceView> retiredScratch = new();
    private readonly Dictionary<string, List<SharpSubSet>> subsetsByDiffuseName = new();
    private readonly Dictionary<string, List<SharpSubSet>> subsetsByTextureName = new();
    private readonly List<SharpSubSet> nullDiffuseSubsets = new();
    private ModelMeshRegistry indexedRegistry;
    private long indexedRegistryVersion = -1;
    private bool subsetIndexDirty;
    private bool hasAnimatedSubsets;
    private readonly TextureReplacementBatch<ShaderResourceView> pendingBatch = new();
    private bool hasPendingRemovals;
    private int updateDepth;

    internal int ReapplyTexturesCallCount { get; private set; }
    internal int SubsetIndexRebuildCount { get; private set; }
    internal int IndexedSubsetsTouchedCount { get; private set; }
    internal Func<string, TextureNativeStruct_0001, int, int, byte[][], ShaderResourceView> TextureFactory { get; set; }

    public TextureManager(
        IRenderContext renderContext = null,
        Func<IEnumerable<IArchiveSession>> archiveSessionsProvider = null,
        Action<IEnumerable<AssetRWTX>, IArchiveDisplaySink, IArchivePromptService> textureDisplaySetup = null)
    {
        this.renderContext = renderContext;
        this.archiveSessionsProvider = archiveSessionsProvider;
        this.textureDisplaySetup = textureDisplaySetup ?? TextureConverter.SetupTextureDisplay;
    }

    private IEnumerable<SharpMesh> TrackedMeshes => renderContext?.TrackedMeshes;

    public void AttachRenderContext(IRenderContext renderContext)
    {
        this.renderContext = renderContext;
    }

    private ShaderResourceView DefaultWhiteTexture => renderContext?.WhiteDefault;

    public ShaderResourceView GetTextureFromDictionary(Material_0007 material)
    {
        return GetTextureFromDictionary(material?.texture?.DiffuseTextureName);
    }

    public ShaderResourceView GetTextureFromDictionary(string name)
    {
        if (TryGetTexture(name, out ShaderResourceView texture))
            return texture;
        return DefaultWhiteTexture;
    }

    public bool TryGetTexture(string name, out ShaderResourceView texture)
    {
        if (name != null && Textures.TryGetValue(name, out texture) && texture != null && !texture.IsDisposed)
            return true;
        texture = null;
        return false;
    }

    public ShaderResourceView GetTextureFromDictionary(uint assetID)
    {
        if (TryGetTexture(assetID, out ShaderResourceView texture))
            return texture;
        return DefaultWhiteTexture;
    }

    public bool TryGetTexture(uint assetID, out ShaderResourceView texture)
    {
        if (textureNamesByHash.TryGetValue(assetID, out List<string> names))
        {
            for (int i = 0; i < names.Count; i++)
            {
                if (Textures.TryGetValue(names[i], out texture) && texture != null && !texture.IsDisposed)
                    return true;
            }
        }
        texture = null;
        return false;
    }

    public void RemoveTexture(string textureName, Archive sender, uint assetID)
    {
        var sessions = archiveSessionsProvider?.Invoke();
        if (sessions != null)
        {
            foreach (var session in sessions)
                if (session != null && session.HasArchive && !session.IsSameArchive(sender) && session.ContainsAsset(assetID))
                    return;
        }

        DisposeTexture(textureName);
    }

    public void AddTextureMipmaps(string name, TextureNativeStruct_0001 texture, int width, int height, byte[][] mipmaps)
    {
        ShaderResourceView view;
        if (TextureFactory != null)
        {
            view = TextureFactory(name, texture, width, height, mipmaps);
        }
        else
        {
            var device = renderContext?.Device
                ?? throw new InvalidOperationException("Cannot create texture without an attached render device.");
            view = device.CreateTextureFromBgraMipmaps(width, height, mipmaps, texture.addressModeU, texture.addressModeV);
        }
        ReplaceTexture(name, view);
    }

    public void ReleaseGpuResources()
    {
        foreach (ShaderResourceView texture in Textures.Values)
            RetireTexture(texture);

        Textures.Clear();
        activeTextureRefCounts.Clear();
        textureNamesByHash.Clear();
        pendingBatch.Clear();
        hasPendingRemovals = false;
        updateDepth = 0;
        ResetSubsetIndex();

        var meshes = TrackedMeshes;
        if (meshes is ModelMeshRegistry registry)
        {
            SharpMesh[] snapshot = registry.GetSnapshot();
            for (int m = 0; m < snapshot.Length; m++)
                ClearMeshSubSetTextures(snapshot[m]);
        }
        else if (meshes != null)
        {
            foreach (SharpMesh mesh in meshes)
                ClearMeshSubSetTextures(mesh);
        }

        DisposeRetiredTextures();
    }

    private static void ClearMeshSubSetTextures(SharpMesh mesh)
    {
        List<SharpSubSet> subsets = mesh?.SubSets;
        if (subsets == null)
            return;

        for (int s = 0; s < subsets.Count; s++)
        {
            SharpSubSet sub = subsets[s];
            if (sub == null)
                continue;
            sub.AnimatedTextureName = null;
            sub.DiffuseMap = null;
            sub.Lightmap = null;
            sub.DualTextureMap = null;
            sub.JspDualTextureMap = null;
        }
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        if (renderer != null)
            renderContext = renderer;

        var rwtxAssets = new List<AssetRWTX>();
        var sessions = archiveSessionsProvider?.Invoke();
        if (sessions != null)
        {
            foreach (var session in sessions)
            {
                if (session == null || !session.HasArchive || session.Assets == null)
                    continue;

                foreach (var asset in session.Assets)
                {
                    if (asset is AssetRWTX rwtx)
                        rwtxAssets.Add(rwtx);
                }
            }
        }

        if (rwtxAssets.Count > 0)
        {
            var sink = new TextureRebuildDisplaySink(this);
            textureDisplaySetup(rwtxAssets, sink, SilentRecoveryPromptService.Instance);
        }

        ReapplyTextures();
    }

    public void BeginTextureUpdates() => updateDepth++;

    public void EndTextureUpdates()
    {
        if (updateDepth == 0)
            throw new InvalidOperationException("No texture update batch is active.");
        if (--updateDepth == 0)
            ApplyPendingTextures();
    }

    public void ReapplyTextures()
    {
        ReapplyTexturesCallCount++;
        ShaderResourceView whiteDefault = DefaultWhiteTexture;
        bool clearedAnyAnimated = false;
        var meshes = TrackedMeshes;
        if (meshes is ModelMeshRegistry registry)
        {
            SharpMesh[] snapshot = registry.GetSnapshot();
            for (int m = 0; m < snapshot.Length; m++)
                clearedAnyAnimated |= ReapplyMeshTextures(snapshot[m], whiteDefault);
        }
        else if (meshes != null)
        {
            foreach (SharpMesh mesh in meshes)
                clearedAnyAnimated |= ReapplyMeshTextures(mesh, whiteDefault);
        }

        if (clearedAnyAnimated || hasAnimatedSubsets)
        {
            hasAnimatedSubsets = false;
            if (indexedRegistry != null)
                subsetIndexDirty = true;
        }

        DisposeRetiredTextures();
        pendingBatch.Clear();
        hasPendingRemovals = false;
    }

    private bool ReapplyMeshTextures(SharpMesh mesh, ShaderResourceView whiteDefault)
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

            if (TryGetTexture(sub.DiffuseMapName, out ShaderResourceView texture))
            {
                if (sub.DiffuseMap != texture)
                    sub.DiffuseMap = texture;
            }
            else
                sub.DiffuseMap = whiteDefault;

            if (sub.LightmapName != null)
                sub.Lightmap = TryGetTexture(sub.LightmapName, out ShaderResourceView lightmap) ? lightmap : whiteDefault;
            else
                sub.Lightmap = null;

            string dualName = sub.DualTextureEffect?.Texture?.DiffuseTextureName;
            sub.DualTextureMap = dualName != null && TryGetTexture(dualName, out ShaderResourceView dualTex) ? dualTex : null;

            string jspDualName = sub.JspDualTextureEffect?.Texture?.DiffuseTextureName;
            sub.JspDualTextureMap = jspDualName != null && TryGetTexture(jspDualName, out ShaderResourceView jspDualTex) ? jspDualTex : null;
        }

        return clearedAnyAnimated;
    }

    internal void ReplaceTexture(string textureName, ShaderResourceView texture)
    {
        bool hadOld = Textures.TryGetValue(textureName, out ShaderResourceView oldTexture);
        if (!hadOld || !ReferenceEquals(oldTexture, texture))
        {
            if (hadOld)
            {
                DecrementActiveRefCount(oldTexture);
                RetireTexture(oldTexture);
            }

            IncrementActiveRefCount(texture);
        }

        Textures[textureName] = texture;
        AddTextureNameToHashIndex(textureName);
        if (updateDepth != 0)
        {
            pendingBatch.Record(textureName, oldTexture, texture);
            return;
        }

        ShaderResourceView whiteDefault = DefaultWhiteTexture;
        if (TryEnsureSubsetIndex())
        {
            if (textureName != null && subsetsByTextureName.TryGetValue(textureName, out List<SharpSubSet> subsets))
            {
                for (int i = 0; i < subsets.Count; i++)
                {
                    IndexedSubsetsTouchedCount++;
                    UpdateSubsetForReplace(subsets[i], textureName, oldTexture, texture, whiteDefault);
                }
            }

            if (oldTexture != null && !ReferenceEquals(oldTexture, texture) && activeTextureRefCounts.ContainsKey(oldTexture))
            {
                foreach (KeyValuePair<string, ShaderResourceView> entry in Textures)
                {
                    if (entry.Key != textureName &&
                        ReferenceEquals(entry.Value, oldTexture) &&
                        subsetsByTextureName.TryGetValue(entry.Key, out List<SharpSubSet> sharedSubsets))
                    {
                        for (int i = 0; i < sharedSubsets.Count; i++)
                        {
                            IndexedSubsetsTouchedCount++;
                            UpdateSubsetForReplace(sharedSubsets[i], textureName, oldTexture, texture, whiteDefault);
                        }
                    }
                }
            }

            DisposeRetiredTextures();
            return;
        }

        var meshes = TrackedMeshes;
        if (meshes != null)
            foreach (SharpMesh mesh in meshes)
                if (mesh?.SubSets != null)
                    foreach (SharpSubSet sub in mesh.SubSets)
                        if (sub != null)
                            UpdateSubsetForReplace(sub, textureName, oldTexture, texture, whiteDefault);
        DisposeRetiredTextures();
    }

    private static void UpdateSubsetForReplace(
        SharpSubSet sub,
        string textureName,
        ShaderResourceView oldTexture,
        ShaderResourceView texture,
        ShaderResourceView whiteDefault)
    {
        if ((oldTexture != null && sub.DiffuseMap == oldTexture) ||
            ((sub.AnimatedTextureName ?? sub.DiffuseMapName) == textureName &&
             sub.DiffuseMap == whiteDefault))
            sub.DiffuseMap = texture;

        if (sub.LightmapName != null &&
            ((oldTexture != null && sub.Lightmap == oldTexture) ||
             (sub.LightmapName == textureName && (sub.Lightmap == whiteDefault || sub.Lightmap == null))))
            sub.Lightmap = texture;

        string dualName = sub.DualTextureEffect?.Texture?.DiffuseTextureName;
        if (dualName != null &&
            ((oldTexture != null && sub.DualTextureMap == oldTexture) ||
             (dualName == textureName && sub.DualTextureMap == null)))
            sub.DualTextureMap = texture;

        string jspDualName = sub.JspDualTextureEffect?.Texture?.DiffuseTextureName;
        if (jspDualName != null &&
            ((oldTexture != null && sub.JspDualTextureMap == oldTexture) ||
             (jspDualName == textureName && sub.JspDualTextureMap == null)))
            sub.JspDualTextureMap = texture;
    }

    private ShaderResourceView ResolvePendingTexture(
        ShaderResourceView current,
        string textureName,
        ShaderResourceView fallbackMatch,
        bool matchNull)
    {
        var resolved = pendingBatch.Resolve(current, out bool cycleDetected);
        if (textureName != null && pendingBatch.ContainsPendingName(textureName))
        {
            bool shouldLookupByName = cycleDetected
                || (fallbackMatch != null && ReferenceEquals(resolved, fallbackMatch))
                || (matchNull && resolved == null);
            if (shouldLookupByName && TryGetTexture(textureName, out var active))
                return active;
        }

        return resolved;
    }

    private void ApplyPendingTextures()
    {
        if (hasPendingRemovals)
        {
            hasPendingRemovals = false;
            ReapplyTextures();
            return;
        }

        if (!pendingBatch.HasPendingNames)
            return;

        ShaderResourceView whiteDefault = DefaultWhiteTexture;
        var meshes = TrackedMeshes;
        if (meshes is ModelMeshRegistry registry)
        {
            SharpMesh[] snapshot = registry.GetSnapshot();
            for (int m = 0; m < snapshot.Length; m++)
                ApplyPendingMeshTextures(snapshot[m], whiteDefault);
        }
        else if (meshes != null)
        {
            foreach (SharpMesh mesh in meshes)
                ApplyPendingMeshTextures(mesh, whiteDefault);
        }

        DisposeRetiredTextures();
        pendingBatch.Clear();
    }

    private void ApplyPendingMeshTextures(SharpMesh mesh, ShaderResourceView whiteDefault)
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
            sub.DiffuseMap = ResolvePendingTexture(sub.DiffuseMap, name, whiteDefault, matchNull: false);

            if (sub.LightmapName != null)
                sub.Lightmap = ResolvePendingTexture(sub.Lightmap, sub.LightmapName, whiteDefault, matchNull: true);

            string dualName = sub.DualTextureEffect?.Texture?.DiffuseTextureName;
            if (dualName != null)
                sub.DualTextureMap = ResolvePendingTexture(sub.DualTextureMap, dualName, fallbackMatch: null, matchNull: true);

            string jspDualName = sub.JspDualTextureEffect?.Texture?.DiffuseTextureName;
            if (jspDualName != null)
                sub.JspDualTextureMap = ResolvePendingTexture(sub.JspDualTextureMap, jspDualName, fallbackMatch: null, matchNull: true);
        }
    }

    private void IncrementActiveRefCount(ShaderResourceView texture)
    {
        if (texture == null)
            return;

        activeTextureRefCounts.TryGetValue(texture, out int count);
        activeTextureRefCounts[texture] = count + 1;
    }

    private void DecrementActiveRefCount(ShaderResourceView texture)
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

    private void RetireTexture(ShaderResourceView texture)
    {
        if (texture != null && texture != DefaultWhiteTexture && !texture.IsDisposed)
            retiredTextures.Add(texture);
    }

    private void DisposeRetiredTextures()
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

            var device = renderContext?.Device;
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

    private bool TryEnsureSubsetIndex()
    {
        if (TrackedMeshes is not ModelMeshRegistry registry)
            return false;

        long version = registry.Version;
        if (!ReferenceEquals(indexedRegistry, registry) || indexedRegistryVersion != version || subsetIndexDirty)
            RebuildSubsetIndex(registry);

        return true;
    }

    private void ResetSubsetIndex()
    {
        subsetsByDiffuseName.Clear();
        subsetsByTextureName.Clear();
        nullDiffuseSubsets.Clear();
        indexedRegistry = null;
        indexedRegistryVersion = -1;
        subsetIndexDirty = false;
        hasAnimatedSubsets = false;
    }

    private void RebuildSubsetIndex(ModelMeshRegistry registry)
    {
        SharpMesh[] snapshot = registry.GetSnapshot(out long version);

        subsetsByDiffuseName.Clear();
        subsetsByTextureName.Clear();
        nullDiffuseSubsets.Clear();
        hasAnimatedSubsets = false;

        for (int m = 0; m < snapshot.Length; m++)
        {
            SharpMesh mesh = snapshot[m];
            List<SharpSubSet> subsets = mesh?.SubSets;
            if (subsets == null)
                continue;

            for (int s = 0; s < subsets.Count; s++)
            {
                SharpSubSet sub = subsets[s];
                if (sub == null)
                    continue;

                string diffuseName = sub.DiffuseMapName;
                if (diffuseName != null)
                {
                    AddSubsetToIndex(subsetsByDiffuseName, diffuseName, sub);
                    AddSubsetToIndex(subsetsByTextureName, diffuseName, sub);
                }
                else
                {
                    nullDiffuseSubsets.Add(sub);
                }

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
        }

        indexedRegistry = registry;
        indexedRegistryVersion = version;
        subsetIndexDirty = false;
        SubsetIndexRebuildCount++;
    }

    private static void AddSubsetToIndex(Dictionary<string, List<SharpSubSet>> index, string name, SharpSubSet subset)
    {
        if (!index.TryGetValue(name, out List<SharpSubSet> list))
        {
            list = new List<SharpSubSet>(1);
            index[name] = list;
        }
        list.Add(subset);
    }

    private static bool SubsetReferencesTextureName(SharpSubSet sub, string textureName) =>
        sub.DiffuseMapName == textureName
        || sub.AnimatedTextureName == textureName
        || sub.LightmapName == textureName
        || sub.DualTextureEffect?.Texture?.DiffuseTextureName == textureName
        || sub.JspDualTextureEffect?.Texture?.DiffuseTextureName == textureName;

    public void SetTextureForAnimation(string diffuseMapName, string newMapName)
    {
        ShaderResourceView texture = TryGetTexture(newMapName, out ShaderResourceView foundTexture)
            ? foundTexture
            : DefaultWhiteTexture;

        if (TryEnsureSubsetIndex())
        {
            List<SharpSubSet> subsets;
            if (diffuseMapName == null)
                subsets = nullDiffuseSubsets;
            else if (!subsetsByDiffuseName.TryGetValue(diffuseMapName, out subsets))
                return;

            for (int i = 0; i < subsets.Count; i++)
            {
                IndexedSubsetsTouchedCount++;
                UpdateSubsetAnimatedTexture(subsets[i], newMapName, texture);
            }
            return;
        }

        var meshes = TrackedMeshes;
        if (meshes != null)
            foreach (SharpMesh mesh in meshes)
                if (mesh?.SubSets != null)
                    foreach (SharpSubSet sub in mesh.SubSets)
                    {
                        if (sub != null && sub.DiffuseMapName == diffuseMapName)
                        {
                            sub.AnimatedTextureName = newMapName;
                            sub.DiffuseMap = texture;
                        }
                    }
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

        if (oldAnimName != null && !SubsetReferencesTextureName(sub, oldAnimName))
        {
            if (subsetsByTextureName.TryGetValue(oldAnimName, out List<SharpSubSet> oldBucket))
                oldBucket.Remove(sub);
        }

        if (newMapName != null)
        {
            if (!subsetsByTextureName.TryGetValue(newMapName, out List<SharpSubSet> newBucket))
            {
                newBucket = new List<SharpSubSet>(1);
                subsetsByTextureName[newMapName] = newBucket;
            }

            if (!newBucket.Contains(sub))
                newBucket.Add(sub);
        }
    }

    public void DisposeTexture(string textureName)
    {
        if (textureName == null || !Textures.Remove(textureName, out ShaderResourceView texture))
            return;

        DecrementActiveRefCount(texture);
        RemoveTextureNameFromHashIndex(textureName);
        RetireTexture(texture);

        if (updateDepth != 0)
        {
            hasPendingRemovals = true;
            return;
        }

        if (TryEnsureSubsetIndex())
        {
            ShaderResourceView whiteDefault = DefaultWhiteTexture;
            if (subsetsByTextureName.TryGetValue(textureName, out List<SharpSubSet> subsets))
            {
                for (int i = subsets.Count - 1; i >= 0; i--)
                {
                    SharpSubSet sub = subsets[i];
                    IndexedSubsetsTouchedCount++;
                    bool clearedAnimated = UpdateSubsetForDispose(sub, textureName, texture, whiteDefault);
                    if (clearedAnimated && !SubsetReferencesTextureName(sub, textureName))
                        subsets.RemoveAt(i);
                }
            }

            DisposeRetiredTextures();
            return;
        }

        ReapplyTextures();
    }

    private bool UpdateSubsetForDispose(
        SharpSubSet sub,
        string textureName,
        ShaderResourceView oldTexture,
        ShaderResourceView whiteDefault)
    {
        bool clearedAnimated = false;

        if (sub.AnimatedTextureName == textureName)
        {
            sub.AnimatedTextureName = null;
            clearedAnimated = true;
            sub.DiffuseMap = TryGetTexture(sub.DiffuseMapName, out ShaderResourceView diffuseTex)
                ? diffuseTex
                : whiteDefault;
        }
        else if ((sub.AnimatedTextureName == null && sub.DiffuseMapName == textureName) ||
                 (oldTexture != null && ReferenceEquals(sub.DiffuseMap, oldTexture)))
        {
            string activeDiffuseName = sub.AnimatedTextureName ?? sub.DiffuseMapName;
            sub.DiffuseMap = TryGetTexture(activeDiffuseName, out ShaderResourceView diffuseTex)
                ? diffuseTex
                : whiteDefault;
        }

        if (sub.LightmapName == textureName ||
            (oldTexture != null && ReferenceEquals(sub.Lightmap, oldTexture)))
        {
            sub.Lightmap = sub.LightmapName != null
                ? (TryGetTexture(sub.LightmapName, out ShaderResourceView lightmap) ? lightmap : whiteDefault)
                : null;
        }

        string dualName = sub.DualTextureEffect?.Texture?.DiffuseTextureName;
        if (dualName == textureName ||
            (oldTexture != null && ReferenceEquals(sub.DualTextureMap, oldTexture)))
        {
            sub.DualTextureMap = dualName != null && TryGetTexture(dualName, out ShaderResourceView dualTex)
                ? dualTex
                : null;
        }

        string jspDualName = sub.JspDualTextureEffect?.Texture?.DiffuseTextureName;
        if (jspDualName == textureName ||
            (oldTexture != null && ReferenceEquals(sub.JspDualTextureMap, oldTexture)))
        {
            sub.JspDualTextureMap = jspDualName != null && TryGetTexture(jspDualName, out ShaderResourceView jspDualTex)
                ? jspDualTex
                : null;
        }

        return clearedAnimated;
    }

    public void DisposeTextures()
    {
        foreach (ShaderResourceView texture in Textures.Values)
            RetireTexture(texture);

        Textures.Clear();
        activeTextureRefCounts.Clear();
        textureNamesByHash.Clear();
        ReapplyTextures();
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

    public void ClearTextures()
    {
        DisposeTextures();
    }

    public HashSet<string> SelectedTextures = new HashSet<string>();

    public bool IsSelected(string texture) => SelectedTextures.Count > 0 && SelectedTextures.Contains(texture);
}