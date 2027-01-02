using IndustrialPark.Archives;
using IndustrialPark.AssetEditors;
using IndustrialPark.Assets;
using IndustrialPark.Properties;
using System;
using System.Collections.Generic;
using System.Windows.Forms;
using IndustrialPark.Rendering;

namespace IndustrialPark.AssetEditors;

public partial class InternalAssetEditor
{
    internal bool CanRunToolAction(bool requireArchive = false) =>
        AssetEditorToolHelper.CanRunToolAction(
            Lifecycle.IsClosed,
            IsDisposed,
            Disposing,
            assetHost,
            archiveEditor?.archive,
            requireArchive,
            isBusy: IsModalActionBusy);

    private void ShowToolError(string message, bool showErrorIcon = true)
    {
        if (!AssetEditorToolHelper.CanShowToolError(Lifecycle.IsClosed, IsDisposed, Disposing))
            return;

        if (showErrorIcon)
            MessageBox.Show(this, message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        else
            MessageBox.Show(this, message);
    }

    internal static bool TryApplyCameraViewPosition(AssetHost host, SharpCamera camera) =>
        AssetEditorToolHelper.TryApplyCameraViewPosition(host, camera);

    internal static bool TryApplyCameraViewDirection(AssetHost host, SharpCamera camera) =>
        AssetEditorToolHelper.TryApplyCameraViewDirection(host, camera);

    internal static bool TrySelectHostItems(AssetHost host, Action<List<uint>, bool> setSelectedAssets) =>
        AssetEditorToolHelper.TrySelectHostItems(host, setSelectedAssets);

    internal static bool TryAddSelectedItemsToHost(AssetHost host, IEnumerable<uint> selectedAssetIds) =>
        AssetEditorToolHelper.TryAddSelectedItemsToHost(host, selectedAssetIds);

    internal static bool TryPreviewFog(AssetHost host, Asset legacyAsset, SharpRenderer renderer) =>
        AssetEditorToolHelper.TryPreviewFog(host, legacyAsset, renderer);

    internal static bool TryConvertScriptToTimerGroup(
        AssetHost host,
        Archive archive,
        Func<IDisposable> beginTransactionScope,
        Action<IReadOnlyList<AssetHost>> selectHosts) =>
        AssetEditorToolHelper.TryConvertScriptToTimerGroup(host, archive, beginTransactionScope, selectHosts);

    private void SetupForCam()
    {
        AddRow();

        AddTool("Get View Position", (_, _) =>
        {
            if (!CanRunToolAction())
                return;

            TryApplyCameraViewPosition(assetHost, Program.Renderer?.Camera);
        });

        AddTool("Get View Direction", (_, _) =>
        {
            if (!CanRunToolAction())
                return;

            TryApplyCameraViewDirection(assetHost, Program.Renderer?.Camera);
        });
    }

    private void SetupForAddSelected()
    {
        AddRow();
        string itemsText = EvilHopAddSelectedAdapter.GetItemsText(assetHost);
        AddTool($"Select {itemsText} assets", (_, _) =>
        {
            if (!CanRunToolAction() || Program.ArchiveManager == null)
                return;

            TrySelectHostItems(assetHost, Program.ArchiveManager.SetSelectedAssets);
        });
        AddTool($"Add selected to {itemsText}", (_, _) =>
        {
            if (!CanRunToolAction() || archiveEditor == null)
                return;

            TryAddSelectedItemsToHost(assetHost, archiveEditor.SelectedAssetIDs);
        });
    }

    private void SetupForFog()
    {
        AddRow();
        AddTool("Preview Fog", (_, _) =>
        {
            if (!CanRunToolAction())
                return;

            TryPreviewFog(assetHost, asset, Program.Renderer);
        }, true);
    }

    private void SetupForScrp()
    {
        AddRow();
        AddTool("Convert to group of timers", (_, _) =>
        {
            if (!CanRunToolAction(requireArchive: true))
                return;

            Archive archive = archiveEditor.archive;
            TryConvertScriptToTimerGroup(
                assetHost,
                archive,
                archiveEditor.BeginTransactionScope,
                Program.ArchiveManager != null ? hosts => Program.ArchiveManager.SetSelectedHosts(hosts) : null);
        }, true);
    }

    private void SetupForCopyPasteTransformation()
    {
        AddRow();

        AddTool("Copy Transformation", (_, _) =>
        {
            if (!CanRunToolAction())
                return;

            if (!AssetTransformationCoordinator.Default.TryCopyHostTransformation(assetHost, Clipboard.SetText, out var error) &&
                error != null)
            {
                ShowToolError($"Unable to copy transformation to clipboard: {error.Message}");
            }
        });

        AddTool("Paste Transformation", (_, _) =>
        {
            if (!CanRunToolAction())
                return;

            if (!AssetTransformationCoordinator.Default.TryPasteHostTransformation(assetHost, Clipboard.GetText, out var error) &&
                error != null)
            {
                ShowToolError(AssetTransformationCoordinator.FormatPasteTransformationError(error.Message), showErrorIcon: false);
            }
        });
    }

    internal static IWin32Window ResolveToolTipTarget(Button button, ToolStripMenuItem menuItem, IWin32Window fallbackWindow) =>
        (IWin32Window)button ?? menuItem?.GetCurrentParent() ?? menuItem?.Owner ?? fallbackWindow;

    internal bool TryRunBakeToolWithModalGuard(
        Func<bool> confirm,
        Action<AssetHost> applyBake,
        Action<Exception> onError = null)
    {
        EditorModalContext context = default;
        return InternalEditorActionHelper.TryRunConfirmedAction(
            canStart: () =>
            {
                if (!InternalEditorActionHelper.CanStartModalAction(
                        Lifecycle.IsClosed,
                        IsDisposed || Disposing,
                        IsModalActionBusy,
                        assetHost))
                {
                    return false;
                }

                context = CaptureModalContext();
                return true;
            },
            confirm: confirm,
            canApplyAfterConfirm: () => CanContinueModalAction(context, requireArchive: context.ExpectedArchive != null),
            apply: () => applyBake(context.ExpectedHost),
            onError: onError);
    }

    private void SetupForBakeScaleRot()
    {
        AddRow();

        components ??= new System.ComponentModel.Container();
        var toolTip = new ToolTip(components);

        void AddBakeTool(string label, string description, string errorAction, Action<AssetHost> applyBake)
        {
            (var button, var menuItem) = AddTool(label, (_, _) =>
            {
                TryRunBakeToolWithModalGuard(
                    confirm: () => MessageBox.Show(this, description, label, MessageBoxButtons.OKCancel) == DialogResult.OK,
                    applyBake: applyBake,
                    onError: ex => ShowToolError($"Unable to {errorAction}: {ex.Message}"));
            });
            if (button != null)
                button.MouseHover += (_, _) => toolTip.Show(description, button);
            if (menuItem != null)
                menuItem.MouseHover += (_, _) =>
                {
                    var target = ResolveToolTipTarget(button, menuItem, this);
                    if (target != null)
                        toolTip.Show(description, target);
                };
        }

        AddBakeTool("Bake Rotation", Resources.BakeRotationDescription, "bake rotation", host => AssetEditorSceneActions.ApplyHostBakeRotation(host, archiveEditor?.archive?.Host));
        AddBakeTool("Bake Scale", Resources.BakeScaleDescription, "bake scale", host => AssetEditorSceneActions.ApplyHostBakeScale(host, archiveEditor?.archive?.Host));
    }
}
