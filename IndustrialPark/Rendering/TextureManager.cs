using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile.Sections;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

public class TextureManager : ITextureProvider, IGpuResourceOwner
{
    private IRenderContext renderContext;
    private readonly Func<IEnumerable<IArchiveSession>> archiveSessionsProvider;
    private readonly Action<IEnumerable<AssetRWTX>, IArchiveDisplaySink, IArchivePromptService> textureDisplaySetup;
    private readonly TextureCatalog catalog = new();
    private readonly TextureRetirementTracker retirementTracker = new();
    private readonly TextureSubsetIndex subsetIndex = new();
    private readonly TextureUpdateBatcher batcher = new();

    internal int ReapplyTexturesCallCount { get; private set; }
    internal int SubsetIndexRebuildCount => subsetIndex.RebuildCount;
    internal int IndexedSubsetsTouchedCount => subsetIndex.SubsetsTouchedCount;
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
    private ShaderResourceView DefaultWhiteTexture => renderContext?.WhiteDefault;

    public void AttachRenderContext(IRenderContext renderContext) => this.renderContext = renderContext;

    public ShaderResourceView GetTextureFromDictionary(Material_0007 material) =>
        GetTextureFromDictionary(material?.texture?.DiffuseTextureName);

    public ShaderResourceView GetTextureFromDictionary(string name) =>
        TryGetTexture(name, out ShaderResourceView texture) ? texture : DefaultWhiteTexture;

    public bool TryGetTexture(string name, out ShaderResourceView texture) =>
        catalog.TryGetTexture(name, out texture);

    public ShaderResourceView GetTextureFromDictionary(uint assetID) =>
        TryGetTexture(assetID, out ShaderResourceView texture) ? texture : DefaultWhiteTexture;

    public bool TryGetTexture(uint assetID, out ShaderResourceView texture) =>
        catalog.TryGetTexture(assetID, out texture);

    public void RemoveTexture(string textureName, Archive sender, uint assetID)
    {
        var sessions = archiveSessionsProvider?.Invoke();
        if (sessions != null)
            foreach (var session in sessions)
                if (session != null && session.HasArchive && !session.IsSameArchive(sender) && session.ContainsAsset(assetID))
                    return;

        DisposeTexture(textureName);
    }

    public void AddTextureMipmaps(string name, TextureNativeStruct_0001 texture, int width, int height, byte[][] mipmaps)
    {
        ShaderResourceView view = TextureFactory != null
            ? TextureFactory(name, texture, width, height, mipmaps)
            : (renderContext?.Device ?? throw new InvalidOperationException("Cannot create texture without an attached render device."))
                .CreateTextureFromBgraMipmaps(width, height, mipmaps, texture.addressModeU, texture.addressModeV);
        ReplaceTexture(name, view);
    }

    public void ReleaseGpuResources()
    {
        ShaderResourceView whiteDefault = DefaultWhiteTexture;
        catalog.Clear(texture => retirementTracker.Retire(texture, whiteDefault));
        retirementTracker.ClearActiveRefCounts();
        batcher.Reset();
        subsetIndex.Reset();

        var meshes = TrackedMeshes;
        if (meshes is ModelMeshRegistry registry)
        {
            SharpMesh[] snapshot = registry.GetSnapshot();
            for (int m = 0; m < snapshot.Length; m++)
                ClearMeshSubSetTextures(snapshot[m]);
        }
        else if (meshes != null)
            foreach (SharpMesh mesh in meshes)
                ClearMeshSubSetTextures(mesh);

        retirementTracker.DisposeRetired(renderContext?.Device);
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
            foreach (var session in sessions)
                if (session != null && session.HasArchive && session.Assets != null)
                    foreach (var asset in session.Assets)
                        if (asset is AssetRWTX rwtx)
                            rwtxAssets.Add(rwtx);

        if (rwtxAssets.Count > 0)
            textureDisplaySetup(rwtxAssets, new TextureRebuildDisplaySink(this), SilentRecoveryPromptService.Instance);

        ReapplyTextures();
    }

    public void BeginTextureUpdates() => batcher.Begin();

    public void EndTextureUpdates()
    {
        if (!batcher.End())
            return;

        if (!batcher.HasPendingChanges)
            return;

        if (subsetIndex.TryApplyBatch(TrackedMeshes, batcher, catalog, retirementTracker, DefaultWhiteTexture))
        {
            retirementTracker.DisposeRetired(renderContext?.Device);
            batcher.ClearPending();
            return;
        }

        if (batcher.HasPendingRemovals)
        {
            ReapplyTextures();
            return;
        }

        batcher.ApplyPendingMeshes(TrackedMeshes, catalog, DefaultWhiteTexture);
        retirementTracker.DisposeRetired(renderContext?.Device);
        batcher.ClearPending();
    }

    public void ReapplyTextures()
    {
        ReapplyTexturesCallCount++;
        subsetIndex.ReapplyAll(TrackedMeshes, catalog, DefaultWhiteTexture);
        retirementTracker.DisposeRetired(renderContext?.Device);
        batcher.ClearPending();
    }

    internal void ReplaceTexture(string textureName, ShaderResourceView texture)
    {
        bool hadOld = catalog.Set(textureName, texture, out ShaderResourceView oldTexture);
        retirementTracker.TrackAssignment(hadOld, oldTexture, texture, DefaultWhiteTexture);
        if (batcher.IsBatching)
        {
            batcher.RecordReplacement(textureName, texture);
            return;
        }

        subsetIndex.ApplyReplace(TrackedMeshes, textureName, texture, DefaultWhiteTexture);
        retirementTracker.DisposeRetired(renderContext?.Device);
    }

    public void SetTextureForAnimation(string diffuseMapName, string newMapName)
    {
        ShaderResourceView texture = catalog.TryGetTexture(newMapName, out ShaderResourceView foundTexture)
            ? foundTexture
            : DefaultWhiteTexture;
        subsetIndex.SetTextureForAnimation(TrackedMeshes, diffuseMapName, newMapName, texture);
    }

    public void DisposeTexture(string textureName)
    {
        if (!catalog.Remove(textureName, out ShaderResourceView texture))
            return;

        retirementTracker.DecrementActiveRefCount(texture);
        retirementTracker.Retire(texture, DefaultWhiteTexture);
        if (batcher.IsBatching)
        {
            batcher.RecordRemoval(textureName, texture);
            return;
        }

        bool oldTextureHasZeroRefs = texture != null && !retirementTracker.HasActiveReferences(texture);
        if (subsetIndex.TryApplyDispose(TrackedMeshes, textureName, texture, oldTextureHasZeroRefs, catalog, DefaultWhiteTexture))
        {
            retirementTracker.DisposeRetired(renderContext?.Device);
            return;
        }

        ReapplyTextures();
    }

    public void DisposeTextures()
    {
        ShaderResourceView whiteDefault = DefaultWhiteTexture;
        catalog.Clear(texture => retirementTracker.Retire(texture, whiteDefault));
        retirementTracker.ClearActiveRefCounts();
        ReapplyTextures();
    }

    public void ClearTextures() => DisposeTextures();

    public HashSet<string> SelectedTextures = new HashSet<string>();

    public bool IsSelected(string texture) => SelectedTextures.Count > 0 && SelectedTextures.Contains(texture);
}
