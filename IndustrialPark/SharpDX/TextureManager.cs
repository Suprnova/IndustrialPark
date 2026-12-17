using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Diagnostics;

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

public class TextureManager : ITextureProvider, IGpuResourceOwner
{
    private IRenderContext renderContext;
    private readonly Func<IEnumerable<IArchiveSession>> archiveSessionsProvider;
    private readonly Action<IEnumerable<AssetRWTX>, IArchiveDisplaySink, IArchivePromptService> textureDisplaySetup;
    private Dictionary<string, ShaderResourceView> Textures = new Dictionary<string, ShaderResourceView>();
    private readonly Dictionary<uint, List<string>> textureNamesByHash = new();
    private readonly HashSet<ShaderResourceView> retiredTextures = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ShaderResourceView> activeTexturesScratch = new(ReferenceEqualityComparer.Instance);
    private readonly TextureReplacementBatch<ShaderResourceView> pendingBatch = new();
    private bool hasPendingRemovals;
    private int updateDepth;

    internal int ReapplyTexturesCallCount { get; private set; }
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
        if (updateDepth != 0)
        {
            hasPendingRemovals = true;
            return;
        }

        ReapplyTextures();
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
        textureNamesByHash.Clear();
        pendingBatch.Clear();
        hasPendingRemovals = false;
        updateDepth = 0;

        var meshes = TrackedMeshes;
        if (meshes != null)
        {
            foreach (SharpMesh mesh in meshes)
            {
                if (mesh?.SubSets == null)
                    continue;
                foreach (SharpSubSet sub in mesh.SubSets)
                {
                    if (sub == null)
                        continue;
                    sub.AnimatedTextureName = null;
                    sub.DiffuseMap = null;
                    sub.Lightmap = null;
                    sub.DualTextureMap = null;
                    sub.JspDualTextureMap = null;
                }
            }
        }

        DisposeRetiredTextures();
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

    private sealed class TextureRebuildDisplaySink(TextureManager owner) : IArchiveDisplaySink
    {
        public void BeginTextureUpdates() => owner.BeginTextureUpdates();
        public void EndTextureUpdates() => owner.EndTextureUpdates();
        public void AddTextureMipmaps(
            string textureName,
            TextureNativeStruct_0001 textureNativeStruct,
            int width,
            int height,
            byte[][] mipmaps) =>
            owner.AddTextureMipmaps(textureName, textureNativeStruct, width, height, mipmaps);
        public void AddToJspNodeInfos(uint jspAssetID, xJSPNodeInfo[] nodeInfo) { }
        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    private sealed class SilentRecoveryPromptService : IArchivePromptService
    {
        public static SilentRecoveryPromptService Instance { get; } = new();

        public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None)
        {
            Trace.TraceWarning($"Texture rebuild message: {message}");
        }

        public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question) => false;

        public ArchiveHeaderEditResult? PromptEditArchiveHeader(
            Platform currentPlatform,
            GameVersion currentGame,
            int currentCreatedDate,
            string currentCreatedDateString) => null;

        public byte[] PromptChangeRenderWareVersion(
            string assetName,
            byte[] data,
            ref RWVersion? targetVersion,
            ref bool rememberForAll) => data;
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
        var meshes = TrackedMeshes;
        if (meshes != null)
            foreach (SharpMesh mesh in meshes)
                if (mesh?.SubSets != null)
                    foreach (SharpSubSet sub in mesh.SubSets)
                    {
                        if (sub == null)
                            continue;

                        sub.AnimatedTextureName = null;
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

        DisposeRetiredTextures();
        pendingBatch.Clear();
        hasPendingRemovals = false;
    }

    internal void ReplaceTexture(string textureName, ShaderResourceView texture)
    {
        Textures.TryGetValue(textureName, out ShaderResourceView oldTexture);
        if (oldTexture != texture)
            RetireTexture(oldTexture);

        Textures[textureName] = texture;
        AddTextureNameToHashIndex(textureName);
        if (updateDepth != 0)
        {
            pendingBatch.Record(textureName, oldTexture, texture);
            return;
        }

        ShaderResourceView whiteDefault = DefaultWhiteTexture;
        var meshes = TrackedMeshes;
        if (meshes != null)
            foreach (SharpMesh mesh in meshes)
                if (mesh?.SubSets != null)
                    foreach (SharpSubSet sub in mesh.SubSets)
                    {
                        if (sub == null)
                            continue;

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
        DisposeRetiredTextures();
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
        if (meshes != null)
            foreach (SharpMesh mesh in meshes)
                if (mesh?.SubSets != null)
                    foreach (SharpSubSet sub in mesh.SubSets)
                    {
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

        DisposeRetiredTextures();
        pendingBatch.Clear();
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

        activeTexturesScratch.Clear();
        try
        {
            foreach (ShaderResourceView activeTexture in Textures.Values)
                activeTexturesScratch.Add(activeTexture);

            retiredTextures.RemoveWhere(texture =>
            {
                if (activeTexturesScratch.Contains(texture))
                    return false;

                if (texture != null && !texture.IsDisposed)
                    texture.Dispose();
                return true;
            });
        }
        finally
        {
            activeTexturesScratch.Clear();
        }
    }

    public void SetTextureForAnimation(string diffuseMapName, string newMapName)
    {
        ShaderResourceView texture = TryGetTexture(newMapName, out ShaderResourceView foundTexture)
            ? foundTexture
            : DefaultWhiteTexture;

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

    public void DisposeTexture(string textureName)
    {
        if (Textures.Remove(textureName, out ShaderResourceView texture))
        {
            RemoveTextureNameFromHashIndex(textureName);
            RetireTexture(texture);
        }
    }

    public void DisposeTextures()
    {
        foreach (ShaderResourceView texture in Textures.Values)
            RetireTexture(texture);

        Textures.Clear();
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