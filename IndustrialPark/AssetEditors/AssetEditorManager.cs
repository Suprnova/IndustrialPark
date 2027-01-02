using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.MainWindow;

namespace IndustrialPark.AssetEditors;

public partial class AssetEditorManager
{
    private readonly List<InternalEditor> internalEditors;
    private readonly List<InternalMultiAssetEditor> multiInternalEditors;
    private readonly AssetDataSwapRebinder dataSwapRebinder;

    private static bool IsEditorAlive(Control editor) =>
        editor != null && !editor.IsDisposed && !editor.Disposing;

    public bool AutoDockAssetEditors;
    public bool AutoDockSelectedAssetEditors;

    public AssetEditorManager()
    {
        internalEditors = new List<InternalEditor>();
        multiInternalEditors = new List<InternalMultiAssetEditor>();
        dataSwapRebinder = new AssetDataSwapRebinder();
    }

    public void SetAssetData(Archive archive, uint assetID, byte[] data, GameVersion game, Platform platform) =>
        dataSwapRebinder.SetAssetData(archive, assetID, data, game, platform);

    public bool IsAssetDataSwap(Archive archive, Asset asset) =>
        dataSwapRebinder.IsAssetDataSwap(archive, asset);

    public bool IsAssetDataSwap(Archive archive, AssetHost host) =>
        dataSwapRebinder.IsAssetDataSwap(archive, host);

    public bool TryRebindAssetEditor(Archive archive, Asset asset) =>
        dataSwapRebinder.TryRebindAssetEditor(archive, asset, internalEditors, multiInternalEditors, IsEditorAlive);

    public bool TryRebindAssetEditor(Archive archive, AssetHost host) =>
        dataSwapRebinder.TryRebindAssetEditor(archive, host, internalEditors, multiInternalEditors, IsEditorAlive);

    internal static void HandleEditorActivate(InternalEditor editor)
    {
        if (editor == null || editor.IsDisposed || editor.Disposing)
            return;

        editor.Opacity = 1f;
        if (editor.OwnedForms is { } ownedForms)
        {
            foreach (var child in ownedForms)
            {
                if (child != null && !child.IsDisposed && !child.Disposing)
                    child.SendToBack();
            }
        }

        if (!editor.IsDisposed && !editor.Disposing)
            editor.BringToFront();
    }

    internal static void HandleEditorDeactivate(InternalEditor editor, MainForm mainForm)
    {
        if (editor == null || editor.IsDisposed || editor.Disposing)
            return;
        if (mainForm == null || mainForm.IsDisposed || mainForm.Disposing)
            return;
        if (mainForm.TranslucentWhenOutOfFocus && editor.CanFocus && !editor.OwnedForms.Any())
            editor.Opacity = 0.5f;
    }

    public void SetAllOpacity(bool translucentEnabled)
    {
        foreach (var ie in AssetEditorLifecycleHelper.GetLive(internalEditors, IsEditorAlive))
            ie.Opacity = (translucentEnabled && !ie.OwnedForms.Any() && !ie.Focused) ? 0.5f : 1.0f;
    }

    public void ClearModelTemplateFocus(InternalModelEditor except)
    {
        foreach (var ime in AssetEditorLifecycleHelper.GetLive(internalEditors, IsEditorAlive).OfType<InternalModelEditor>().Where(ime => ime != except))
            ime.ClearModelTemplateFocus();
    }

    public void OpenWhoTargetsAssetEditors(uint assetID)
    {
        OpenAssetEditors(AssetService.FindWhoTargetsHosts(assetID));
    }
}
