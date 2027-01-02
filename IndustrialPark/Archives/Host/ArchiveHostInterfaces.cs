using IndustrialPark.Assets;
using IndustrialPark.Undo;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Archives;

public enum ArchivePromptIcon
{
    None,
    Information,
    Warning,
    Error,
    Question
}

public readonly record struct ArchiveHeaderEditResult(
    Platform Platform,
    GameVersion Game,
    DateTime FileDate,
    string DateString);

public readonly record struct ArchivePromptMessage(
    string Message,
    string Title,
    ArchivePromptIcon Icon);

public interface IArchivePromptService
{
    void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None);

    bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question);

    ArchiveHeaderEditResult? PromptEditArchiveHeader(
        Platform currentPlatform,
        GameVersion currentGame,
        int currentCreatedDate,
        string currentCreatedDateString);

    byte[] PromptChangeRenderWareVersion(
        string assetName,
        byte[] data,
        ref RWVersion? targetVersion,
        ref bool rememberForAll);
}

public interface IArchiveWorkspaceHost
{
    IEnumerable<Archive> OpenArchives { get; }

    Archive FindArchiveContainingAsset(uint assetID);

    Archive FindArchiveContainingAsset(Asset asset);

    void CloseAssetEditor(Asset asset);

    void CloseAssetEditor(AssetHost host) => CloseAssetEditor(host?.LegacyAsset);

    void RegisterArchiveSubscriptions(Archive archive);

    void UnregisterArchiveSubscriptions(Archive archive) { }
}

public interface IArchiveDisplaySink
{
    void BeginTextureUpdates();

    void EndTextureUpdates();

    void AddTextureMipmaps(
        string textureName,
        TextureNativeStruct_0001 textureNativeStruct,
        int width,
        int height,
        byte[][] mipmaps);

    void AddToJspNodeInfos(uint jspAssetID, xJSPNodeInfo[] nodeInfo);

    void RegisterArchiveSubscriptions(Archive archive);

    void UnregisterArchiveSubscriptions(Archive archive) { }
}

public interface IRaycastProvider
{
    Vector3 GetRayIntersectionPosition(Ray ray, uint ignoreAssetID);
}

public interface IUndoTransactionHost
{
    object GetTransactionOwner(Asset asset);

    object GetTransactionOwner(AssetHost host) =>
        host?.LegacyAsset != null ? GetTransactionOwner(host.LegacyAsset) : null;

    object GetTransactionOwner(Archive archive) => null;

    void BeginTransaction(object owner);

    void EndTransaction(object owner);

    IDisposable BeginMultiArchiveTransactionScope(IEnumerable<object> owners)
    {
        if (owners == null)
            return null;

        object firstOwner = null;
        foreach (var owner in owners)
        {
            if (owner != null)
            {
                firstOwner = owner;
                break;
            }
        }

        if (firstOwner == null)
            return null;

        BeginTransaction(firstOwner);
        return new SingleOwnerTransactionScope(this, firstOwner);
    }

    void AddActionToTransaction(object owner, IReversibleAction action);

    private sealed class SingleOwnerTransactionScope(IUndoTransactionHost host, object owner) : IDisposable
    {
        private bool disposed;

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            host.EndTransaction(owner);
        }
    }
}

public interface IResourcePathProvider
{
    string ResourcesFolder { get; }
}

public interface IArchiveHost
{
    IArchivePromptService Prompts { get; }
    IArchiveWorkspaceHost Workspace { get; }
    IArchiveDisplaySink Display { get; }
    IRaycastProvider Raycast { get; }
    IUndoTransactionHost Undo { get; }
    IResourcePathProvider Resources { get; }
}
