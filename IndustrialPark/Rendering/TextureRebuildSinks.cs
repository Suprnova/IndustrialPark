using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using System.Diagnostics;

namespace IndustrialPark.Rendering;

internal sealed class TextureRebuildDisplaySink(TextureManager owner) : IArchiveDisplaySink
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
    public void UnregisterArchiveSubscriptions(Archive archive) { }
}

internal sealed class SilentRecoveryPromptService : IArchivePromptService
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
