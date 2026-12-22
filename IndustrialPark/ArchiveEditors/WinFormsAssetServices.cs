using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public sealed class WinFormsArchiveContext : IArchiveContext
{
    public static WinFormsArchiveContext Instance { get; } = new();

    public bool AssetExists(uint assetID) =>
        Program.NameRepository?.AssetExists(assetID) ?? false;

    public string GetAssetName(uint assetID) =>
        Program.NameRepository != null ? Program.NameRepository.Get(assetID) : $"0x{assetID:X8}";

    public bool TryGetHost(uint assetID, out Archives.AssetHost host)
    {
        var ae = Program.ArchiveManager?.ArchiveEditorContainingAsset(assetID);
        if (ae?.archive != null && ae.archive.TryGetHost(assetID, out host))
            return true;

        host = null;
        return false;
    }

    public bool TryGetAsset(uint assetID, out Asset asset)
    {
        var ae = Program.ArchiveManager?.ArchiveEditorContainingAsset(assetID);
        if (ae?.archive != null && ae.archive.TryGetAsset(assetID, out asset))
            return true;

        asset = null;
        return false;
    }

    public bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset
    {
        if (TryGetAsset(assetID, out Asset raw) && raw is T typed)
        {
            asset = typed;
            return true;
        }

        asset = null;
        return false;
    }

    public bool ContainsAssetInOpenArchives(uint assetID) =>
        Program.ArchiveManager?.ArchiveEditorContainingAsset(assetID) != null;
}

public sealed class WinFormsAssetEditorService : IAssetEditorService
{
    public static WinFormsAssetEditorService Instance { get; } = new();

    public void OpenAssetEditor(uint assetID)
    {
        Program.EditorManager?.OpenInternalEditor(assetID);
    }
}

public sealed class WinFormsLinkEditorService : ILinkEditorService
{
    public static WinFormsLinkEditorService Instance { get; } = new();

    public Link[] EditLinks(GameVersion game, Link[] currentLinks, LinkType linkType, uint ownerAssetID) =>
        LinkEditor.GetLinks(game, currentLinks, linkType, ownerAssetID);
}

public sealed class WinFormsAssetRenderInvalidator : IAssetRenderInvalidator
{
    public static WinFormsAssetRenderInvalidator Instance { get; } = new();

    public void NotifyFogBackgroundColorChanged(AssetFOG fog)
    {
        if (Program.Renderer != null && Program.Renderer.Fog == fog)
            Program.Renderer.backgroundColor = new SharpDX.Color4(fog.BackgroundColor.ToVector4());
    }

    public void SetupAsset(Asset asset)
    {
        if (Program.Renderer == null || asset == null)
            return;

        if (asset is ISetupableAsset setupable)
            setupable.Setup(Program.Renderer);
        else
            Program.Renderer.Assets.SetupAssetById(asset);
    }

    public void RecalculateTransformation(Asset asset)
    {
        if (Program.Renderer == null || asset == null)
            return;

        if (Program.Renderer.Assets.TryGetRenderAdapter(asset.assetID, out var adapter))
            adapter.CalculateTransformation(Program.Renderer);
        else if (asset is IRenderableAsset renderable)
            renderable.CalculateTransformation(Program.Renderer);
    }

    public void RecalculateTransformation(uint assetID)
    {
        Program.Renderer?.Assets?.RecalculateTransformation(assetID);
    }
}

internal static class WinFormsAssetServicesInitializer
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Initialize()
    {
        AssetServices.Configure(
            archiveContext: WinFormsArchiveContext.Instance,
            editorService: WinFormsAssetEditorService.Instance,
            linkEditorService: WinFormsLinkEditorService.Instance,
            renderInvalidator: WinFormsAssetRenderInvalidator.Instance,
            isDarkModeProvider: static () => Program.IsDarkMode,
            warningNotifier: ShowWarning);

        AssetMetadataRegistration.EnsureRegistered();
    }

    internal static void ShowWarning(string message) =>
        ShowWarning(message, Program.MainForm);

    internal static void ShowWarning(
        string message,
        IWin32Window preferredOwner,
        Func<IWin32Window, IWin32Window> ownerResolver = null)
    {
        IWin32Window ResolveOwner() => ownerResolver != null
            ? ownerResolver(preferredOwner)
            : ModalOwnerResolver.Resolve(preferredOwner);

        if (preferredOwner is Form mainForm)
            UiThreadMarshaler.Invoke(mainForm, () => MessageBox.Show(ResolveOwner(), message));
        else
            MessageBox.Show(ResolveOwner(), message);
    }
}
