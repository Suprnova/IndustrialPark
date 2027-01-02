using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using IndustrialPark.Gizmos;
using System;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    #region Color Mode
    private SystemColorMode SystemColorMode
    {
        get;
        set
        {
            field = value;
            systemDefaultToolStripMenuItem.Checked = value == SystemColorMode.System;
            darkModeToolStripMenuItem.Checked = value == SystemColorMode.Dark;
            lightModeToolStripMenuItem.Checked = value == SystemColorMode.Classic;
        }
    }

    private void darkModeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SystemColorMode = SystemColorMode.Dark;
    }

    private void systemDefaultToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SystemColorMode = SystemColorMode.System;
    }

    private void lightModeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SystemColorMode = SystemColorMode.Classic;
    }
    #endregion

    private void enableAllToolStripMenuItem_Click(object sender, EventArgs e)
    {
        ApplyBatchedAssetVisibilityUpdate(BulkAssetVisibilityAction.EnableAll);
    }

    private void disableAllToolStripMenuItem_Click(object sender, EventArgs e)
    {
        ApplyBatchedAssetVisibilityUpdate(BulkAssetVisibilityAction.DisableAll);
    }

    private void viewConfigToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.ViewConfig = ToolWindowPresenter.ShowOrActivateSingleton(Program.ViewConfig, () => new ViewConfig(), this);
    }

    private async void refreshTexturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await lifecycleCoordinator.RunWorkspaceActionAsync(
            ct => RefreshTexturesAndModelsAsync(ct),
            isUiDisposed: () => IsDisposed || Disposing,
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error refreshing textures: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private void uIModeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryApplyManualToggle(
            IsRendererLive && renderer.Camera != null,
            () => uIModeToolStripMenuItem.Checked,
            value => uIModeToolStripMenuItem.Checked = value,
            isDrawingUi =>
            {
                renderer.isDrawingUI = isDrawingUi;
                SetUiAssetsVisibility(isDrawingUi);
                renderer.Camera.Reset();
                _viewportInput?.ExitFlyMode();
            });
    }

    private void toolStripMenuItem116_Click(object sender, EventArgs e)
    {
        SetViewAspect(656f / 565f);
    }

    private void toolStripMenuItem43_Click(object sender, EventArgs e)
    {
        SetViewAspect(4f / 3f);
    }

    private void toolStripMenuItem169_Click(object sender, EventArgs e)
    {
        SetViewAspect(16f / 9f);
    }

    private void changeFlyModeCursor(object sender, EventArgs e)
    {
        setFlyCursor(Convert.ToInt32(((ToolStripMenuItem)sender).Tag));
    }

    private void setFlyCursor(int flyModeCursor)
    {
        _viewportInput.SetFlyModeCursor((FlyModeCursor)flyModeCursor);

        // Update the toolstrip dropdown items
        foreach (ToolStripMenuItem item in cursorInFlyModeToolStripMenuItem.DropDownItems)
            item.Checked = Convert.ToInt32(item.Tag) == flyModeCursor;
    }

    private void resetColorsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!IsRendererLive)
            return;

        _viewportInput?.ReconcileModifiers(ModifierKeys);
        renderer.ResetColors();
        if (_viewportInput?.IsShiftPressed == true)
            renderer.colors = RendererColors.Classic;
    }

    internal static bool EvaluateRendererLive(bool formDisposed, bool formDisposing, SharpRenderer renderer) =>
        LiveFormGuard.IsLiveState(true, formDisposed, formDisposing) && renderer != null && !renderer.IsDisposed;

    internal static bool EvaluateRendererDeviceReady(bool formDisposed, bool formDisposing, SharpRenderer renderer) =>
        EvaluateRendererLive(formDisposed, formDisposing, renderer) && !renderer.IsDeviceLost && renderer.device != null;

    internal static bool TryApplyCheckOnClickToggle(
        bool isAvailable,
        Func<bool> getChecked,
        Action<bool> setChecked,
        Action<bool> apply)
    {
        if (!isAvailable)
        {
            setChecked(!getChecked());
            return false;
        }

        apply(getChecked());
        return true;
    }

    internal static bool TryApplyManualToggle(
        bool isAvailable,
        Func<bool> getChecked,
        Action<bool> setChecked,
        Action<bool> apply)
    {
        if (!isAvailable)
            return false;

        bool nextChecked = !getChecked();
        setChecked(nextChecked);
        apply(nextChecked);
        return true;
    }

    internal static bool TryPickAndApplyRendererColorCore(
        Func<bool> isRendererLive,
        Func<SharpRenderer> getRenderer,
        IWin32Window owner,
        Func<SharpRenderer, SharpDX.Vector4> getInitialColor,
        Func<SharpDX.Vector4, IWin32Window, (DialogResult Result, System.Drawing.Color Color)> pickColor,
        Action<SharpRenderer, System.Drawing.Color> applyColor)
    {
        if (!isRendererLive())
            return false;

        SharpDX.Vector4 initialColor = getInitialColor(getRenderer());
        var colorDialog = pickColor(initialColor, owner);
        if (colorDialog.Result != DialogResult.OK || !isRendererLive())
            return false;

        applyColor(getRenderer(), colorDialog.Color);
        return true;
    }

    internal bool TryPickAndApplyRendererColor(
        Func<SharpRenderer, SharpDX.Vector4> getInitialColor,
        Func<SharpDX.Vector4, IWin32Window, (DialogResult Result, System.Drawing.Color Color)> pickColor,
        Action<SharpRenderer, System.Drawing.Color> applyColor)
    {
        return TryPickAndApplyRendererColorCore(
            () => IsRendererLive,
            () => renderer,
            this,
            getInitialColor,
            pickColor,
            applyColor);
    }

    private void PickAndApplyRendererColor(
        Func<SharpRenderer, SharpDX.Vector4> getInitialColor,
        Action<SharpRenderer, System.Drawing.Color> applyColor)
    {
        TryPickAndApplyRendererColor(
            getInitialColor,
            AssetColorEditor.GetColorFromDialog,
            applyColor);
    }

    private void backgroundColorToolStripMenuItem1_Click(object sender, EventArgs e)
    {
        PickAndApplyRendererColor(
            r => r.backgroundColor.ToVector4(),
            (r, color) => r.backgroundColor = new SharpDX.Color(color.R, color.G, color.B, color.A));
    }

    private void selectionColorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        PickAndApplyRendererColor(
            r => r.selectedColor,
            (r, color) => r.SetSelectionColor(color));
    }

    private void widgetColorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        PickAndApplyRendererColor(
            r => r.normalColor,
            (r, color) => r.SetWidgetColor(color));
    }

    private void mVPTColorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        PickAndApplyRendererColor(
            r => r.mvptColor,
            (r, color) => r.SetMvptColor(color));
    }

    private void tRIGColorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        PickAndApplyRendererColor(
            r => r.trigColor,
            (r, color) => r.SetTrigColor(color));
    }

    private void sFXColorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        PickAndApplyRendererColor(
            r => r.sfxColor,
            (r, color) => r.SetSfxColor(color));
    }

    internal bool IsRendererLive =>
        EvaluateRendererLive(IsDisposed, Disposing, renderer);

    internal bool IsRendererDeviceReady =>
        EvaluateRendererDeviceReady(IsDisposed, Disposing, renderer);

    private void backfaceCullingToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!IsRendererDeviceReady)
            return;

        backfaceCullingToolStripMenuItem.Checked = !backfaceCullingToolStripMenuItem.Checked;
        renderer.device.SetNormalCullMode(backfaceCullingToolStripMenuItem.Checked ? SharpDX.Direct3D11.CullMode.None : SharpDX.Direct3D11.CullMode.Back);
    }

    private void wireframeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!IsRendererDeviceReady)
            return;

        wireframeToolStripMenuItem.Checked = !wireframeToolStripMenuItem.Checked;
        renderer.device.SetNormalFillMode(wireframeToolStripMenuItem.Checked ? SharpDX.Direct3D11.FillMode.Wireframe : SharpDX.Direct3D11.FillMode.Solid);
        toolStripButtonWireframe.Checked = wireframeToolStripMenuItem.Checked;
    }

    private void lowerQualityGraphicsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!IsRendererDeviceReady)
            return;

        DxgiDeviceLossKind loss = renderer.device.SetGraphicsMode(!renderer.device.currentMode);
        if (loss != DxgiDeviceLossKind.None)
        {
            renderer.HandleDeviceLoss(loss);
            return;
        }
        lowerQualityGraphicsToolStripMenuItem.Checked = !renderer.device.currentMode;
    }

    private void vSyncToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!IsRendererDeviceReady)
            return;

        renderer.device.VSync = !renderer.device.VSync;
        vSyncToolStripMenuItem.Checked = renderer.device.VSync;
    }

    private void texturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!IsRendererDeviceReady)
        {
            texturesToolStripMenuItem.Checked = !texturesToolStripMenuItem.Checked;
            return;
        }

        renderer.device.RenderTextures = texturesToolStripMenuItem.Checked;
    }

    private void vertexColorsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryApplyCheckOnClickToggle(
            IsRendererLive,
            () => vertexColorsToolStripMenuItem.Checked,
            value => vertexColorsToolStripMenuItem.Checked = value,
            isChecked => renderer.RenderVertexColors = isChecked);
    }

    private void lightKitToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryApplyCheckOnClickToggle(
            IsRendererLive && renderer.Visibility != null,
            () => lightKitToolStripMenuItem.Checked,
            value => lightKitToolStripMenuItem.Checked = value,
            isChecked => renderer.Visibility.LightKitHidden = !isChecked);
    }

    private void fogToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryApplyCheckOnClickToggle(
            IsRendererLive && renderer.Visibility != null,
            () => fogToolStripMenuItem.Checked,
            value => fogToolStripMenuItem.Checked = value,
            isChecked => renderer.Visibility.FogHidden = !isChecked);
    }

    private void movementPreviewToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var archiveManager = Program.ArchiveManager;
        TryApplyManualToggle(
            IsRendererLive && archiveManager != null,
            () => movementPreviewToolStripMenuItem.Checked,
            value => movementPreviewToolStripMenuItem.Checked = value,
            isChecked =>
            {
                EntityRenderAdapterHelpers.MovementPreview = isChecked;
                archiveManager.ResetMovementPreview();
            });
    }

    private void hideInvisibleGeometryToolStripMenuItem_Click(object sender, EventArgs e)
    {
        hideInvisibleGeometryToolStripMenuItem.Checked = !hideInvisibleGeometryToolStripMenuItem.Checked;
        RenderWareModelFile.dontDrawInvisible = hideInvisibleGeometryToolStripMenuItem.Checked;
    }

    private void useLODTForRenderingToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryApplyManualToggle(
            IsRendererLive && renderer.SceneState != null,
            () => useLODTForRenderingToolStripMenuItem.Checked,
            value => useLODTForRenderingToolStripMenuItem.Checked = value,
            isChecked => renderer.SceneState.RenderBasedOnLodt = isChecked);
    }

    private void UsePIPTForRenderingToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryApplyManualToggle(
            IsRendererLive && renderer.SceneState != null,
            () => usePIPTForRenderingToolStripMenuItem.Checked,
            value => usePIPTForRenderingToolStripMenuItem.Checked = value,
            isChecked => renderer.SceneState.RenderBasedOnPipt = isChecked);
    }

    private void drawOnlyFirstMINFReferenceToolStripMenuItem_Click(object sender, EventArgs e)
    {
        drawOnlyFirstMINFReferenceToolStripMenuItem.Checked = !drawOnlyFirstMINFReferenceToolStripMenuItem.Checked;
        (IsRendererLive && renderer.SceneState != null ? renderer.SceneState : SceneStateService.Default).DrawOnlyFirstMinf = drawOnlyFirstMINFReferenceToolStripMenuItem.Checked;
    }

    private void allMovePointsArePointsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryApplyManualToggle(
            IsRendererLive && renderer.Assets != null,
            () => allMovePointsArePointsToolStripMenuItem.Checked,
            value => allMovePointsArePointsToolStripMenuItem.Checked = value,
            isChecked =>
            {
                SceneStateService.Default.DrawMovePointsAsPoints = isChecked;
                renderer.Assets.RecalculateAllMatrices(renderer);
            });
    }

    private void wireframeWidgetsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryApplyCheckOnClickToggle(
            IsRendererLive,
            () => wireframeWidgetsToolStripMenuItem.Checked,
            value => wireframeWidgetsToolStripMenuItem.Checked = value,
            isChecked => renderer.WireframeWidgets = isChecked);
    }

    private void gizmoConeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        gizmoConesToolStripMenuItem.Checked = !gizmoConesToolStripMenuItem.Checked;
        GizmoBase.UseCones = gizmoConesToolStripMenuItem.Checked;
    }
}
