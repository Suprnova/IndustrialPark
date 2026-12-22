using IndustrialPark.Assets;
using IndustrialPark.Undo;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Archives;

public sealed class HeadlessArchivePromptService : IArchivePromptService
{
    private readonly ConcurrentQueue<ArchivePromptMessage> diagnostics = new();
    private readonly bool defaultConfirmResult;

    public HeadlessArchivePromptService(bool defaultConfirmResult = false)
    {
        this.defaultConfirmResult = defaultConfirmResult;
    }

    public IReadOnlyList<ArchivePromptMessage> Diagnostics => diagnostics.ToArray();

    public void ClearDiagnostics()
    {
        while (diagnostics.TryDequeue(out _)) { }
    }

    public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None)
    {
        diagnostics.Enqueue(new ArchivePromptMessage(message, title, icon));
    }

    public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question)
    {
        diagnostics.Enqueue(new ArchivePromptMessage(message, title, icon));
        return defaultConfirmResult;
    }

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

public sealed class HeadlessArchiveWorkspaceHost : IArchiveWorkspaceHost
{
    public static HeadlessArchiveWorkspaceHost Instance { get; } = new();

    public IEnumerable<Archive> OpenArchives => Array.Empty<Archive>();

    public Archive FindArchiveContainingAsset(uint assetID) => null;

    public Archive FindArchiveContainingAsset(Asset asset) => null;

    public void CloseAssetEditor(Asset asset) { }

    public void CloseAssetEditor(AssetHost host) { }

    public void RegisterArchiveSubscriptions(Archive archive) { }

    public void UnregisterArchiveSubscriptions(Archive archive) { }
}

public sealed class HeadlessArchiveDisplaySink : IArchiveDisplaySink
{
    public static HeadlessArchiveDisplaySink Instance { get; } = new();

    public void BeginTextureUpdates() { }

    public void EndTextureUpdates() { }

    public void AddTextureMipmaps(
        string textureName,
        TextureNativeStruct_0001 textureNativeStruct,
        int width,
        int height,
        byte[][] mipmaps)
    { }

    public void AddToJspNodeInfos(uint jspAssetID, xJSPNodeInfo[] nodeInfo) { }

    public void RegisterArchiveSubscriptions(Archive archive) { }

    public void UnregisterArchiveSubscriptions(Archive archive) { }
}

public sealed class HeadlessRaycastProvider : IRaycastProvider
{
    public static HeadlessRaycastProvider Instance { get; } = new();

    public Vector3 GetRayIntersectionPosition(Ray ray, uint ignoreAssetID) => ray.Position;
}

public sealed class HeadlessUndoTransactionHost : IUndoTransactionHost
{
    public static HeadlessUndoTransactionHost Instance { get; } = new();

    public object GetTransactionOwner(Asset asset) => null;

    public object GetTransactionOwner(AssetHost host) => null;

    public void BeginTransaction(object owner) { }

    public void EndTransaction(object owner) { }

    public void AddActionToTransaction(object owner, IReversibleAction action) { }
}

public sealed class DefaultResourcePathProvider : IResourcePathProvider
{
    public static DefaultResourcePathProvider Instance { get; } = new();

    private readonly string customResourcesFolder;

    public DefaultResourcePathProvider(string resourcesFolder = null)
    {
        customResourcesFolder = resourcesFolder;
    }

    public string ResourcesFolder => customResourcesFolder ?? Path.Combine(AppContext.BaseDirectory, "Resources");
}

public sealed class HeadlessArchiveHost : IArchiveHost
{
    public static HeadlessArchiveHost Instance { get; } = new();

    private readonly HeadlessArchivePromptService headlessPrompts;

    public HeadlessArchiveHost(
        IArchivePromptService prompts = null,
        IArchiveWorkspaceHost workspace = null,
        IArchiveDisplaySink display = null,
        IRaycastProvider raycast = null,
        IUndoTransactionHost undo = null,
        IResourcePathProvider resources = null)
    {
        if (prompts == null)
        {
            headlessPrompts = new HeadlessArchivePromptService();
            Prompts = headlessPrompts;
        }
        else
        {
            headlessPrompts = prompts as HeadlessArchivePromptService;
            Prompts = prompts;
        }

        Workspace = workspace ?? HeadlessArchiveWorkspaceHost.Instance;
        Display = display ?? HeadlessArchiveDisplaySink.Instance;
        Raycast = raycast ?? HeadlessRaycastProvider.Instance;
        Undo = undo ?? HeadlessUndoTransactionHost.Instance;
        Resources = resources ?? DefaultResourcePathProvider.Instance;
    }

    public IArchivePromptService Prompts { get; }
    public IArchiveWorkspaceHost Workspace { get; }
    public IArchiveDisplaySink Display { get; }
    public IRaycastProvider Raycast { get; }
    public IUndoTransactionHost Undo { get; }
    public IResourcePathProvider Resources { get; }

    public IReadOnlyList<ArchivePromptMessage> Diagnostics =>
        headlessPrompts?.Diagnostics ?? Array.Empty<ArchivePromptMessage>();
}

public static class ArchiveHostDefaults
{
    private static volatile IArchiveHost current = HeadlessArchiveHost.Instance;

    public static IArchiveHost Current
    {
        get => current;
        set => current = value ?? HeadlessArchiveHost.Instance;
    }
}
