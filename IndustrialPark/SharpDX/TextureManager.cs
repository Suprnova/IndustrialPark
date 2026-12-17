using HipHopFile;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using RenderWareFile.Sections;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public class TextureManager : ITextureProvider
{
    private IRenderContext renderContext;
    private readonly Func<IEnumerable<IArchiveSession>> archiveSessionsProvider;
    private Dictionary<string, ShaderResourceView> Textures = new Dictionary<string, ShaderResourceView>();
    private readonly Dictionary<uint, List<string>> textureNamesByHash = new();
    private readonly HashSet<ShaderResourceView> retiredTextures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ShaderResourceView, ShaderResourceView> pendingReplacements = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> pendingNames = new();
    private int updateDepth;

    public TextureManager(
        IRenderContext renderContext = null,
        Func<IEnumerable<IArchiveSession>> archiveSessionsProvider = null)
    {
        this.renderContext = renderContext;
        this.archiveSessionsProvider = archiveSessionsProvider;
    }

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
        ReapplyTextures();
    }

    public void AddTextureMipmaps(string name, TextureNativeStruct_0001 texture, int width, int height, byte[][] mipmaps)
    {
        var device = renderContext?.Device
            ?? throw new InvalidOperationException("Cannot create texture without an attached render device.");
        var view = device.CreateTextureFromBgraMipmaps(width, height, mipmaps, texture.addressModeU, texture.addressModeV);
        ReplaceTexture(name, view);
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
        foreach (SharpMesh mesh in RenderWareModelFile.completeMeshList)
            if (mesh?.SubSets != null)
                foreach (SharpSubSet sub in mesh.SubSets)
                {
                    if (sub == null)
                        continue;

                    sub.AnimatedTextureName = null;
                    if (Textures.TryGetValue(sub.DiffuseMapName, out ShaderResourceView texture) && texture != null && !texture.IsDisposed)
                    {
                        if (sub.DiffuseMap != texture)
                            sub.DiffuseMap = texture;
                    }
                    else
                        sub.DiffuseMap = DefaultWhiteTexture;
                }

        DisposeRetiredTextures();
        pendingReplacements.Clear();
        pendingNames.Clear();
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
            pendingNames.Add(textureName);
            if (oldTexture != null && oldTexture != texture)
                pendingReplacements[oldTexture] = texture;
            return;
        }

        ShaderResourceView whiteDefault = DefaultWhiteTexture;
        foreach (SharpMesh mesh in RenderWareModelFile.completeMeshList)
            if (mesh?.SubSets != null)
                foreach (SharpSubSet sub in mesh.SubSets)
                    if (sub != null &&
                        ((oldTexture != null && sub.DiffuseMap == oldTexture) ||
                         ((sub.AnimatedTextureName ?? sub.DiffuseMapName) == textureName &&
                          sub.DiffuseMap == whiteDefault)))
                        sub.DiffuseMap = texture;
        DisposeRetiredTextures();
    }

    private void ApplyPendingTextures()
    {
        if (pendingNames.Count == 0)
            return;

        foreach (SharpMesh mesh in RenderWareModelFile.completeMeshList)
            if (mesh?.SubSets != null)
                foreach (SharpSubSet sub in mesh.SubSets)
                {
                    if (sub == null)
                        continue;
                    var texture = sub.DiffuseMap;
                    while (texture != null && pendingReplacements.TryGetValue(texture, out var replacement))
                        texture = replacement;
                    string name = sub.AnimatedTextureName ?? sub.DiffuseMapName;
                    if (texture == DefaultWhiteTexture && name != null &&
                        pendingNames.Contains(name) && Textures.TryGetValue(name, out var added))
                        texture = added;
                    sub.DiffuseMap = texture;
                }

        DisposeRetiredTextures();
        pendingReplacements.Clear();
        pendingNames.Clear();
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
        var currentTextures = new HashSet<ShaderResourceView>(Textures.Values, ReferenceEqualityComparer.Instance);
        retiredTextures.RemoveWhere(texture =>
        {
            if (currentTextures.Contains(texture))
                return false;

            if (texture != null && !texture.IsDisposed)
                texture.Dispose();
            return true;
        });
    }

    public void SetTextureForAnimation(string diffuseMapName, string newMapName)
    {
        ShaderResourceView texture = Textures.TryGetValue(newMapName, out ShaderResourceView foundTexture) && !foundTexture.IsDisposed
            ? foundTexture
            : DefaultWhiteTexture;

        foreach (SharpMesh mesh in RenderWareModelFile.completeMeshList)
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
        uint hash = Functions.BKDRHash(textureName);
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
        uint hash = Functions.BKDRHash(textureName);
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

    public bool IsSelected(string texture) => SelectedTextures.Contains(texture);
}