using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using IndustrialPark.Gizmos;
using System;
using System.Windows.Forms;

namespace IndustrialPark;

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
        if (Program.ViewConfig == null || Program.ViewConfig.IsDisposed || Program.ViewConfig.Disposing)
            Program.ViewConfig = new ViewConfig();

        if (Program.ViewConfig.WindowState == FormWindowState.Minimized)
            Program.ViewConfig.WindowState = FormWindowState.Normal;

        if (!Program.ViewConfig.Visible)
            Program.ViewConfig.Show(this);
        Program.ViewConfig.Activate();
    }

    private async void refreshTexturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await lifecycleCoordinator.RunWorkspaceActionAsync(
            ct => RefreshTexturesAndModelsAsync(ct),
            isUiDisposed: () => IsDisposed || Disposing,
            onError: ex => MessageBox.Show($"Error refreshing textures: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private void uIModeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        uIModeToolStripMenuItem.Checked = !uIModeToolStripMenuItem.Checked;
        renderer.isDrawingUI = uIModeToolStripMenuItem.Checked;
        SetUiAssetsVisibility(renderer.isDrawingUI);
        renderer.Camera.Reset();
        _viewportInput.ExitFlyMode();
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
        _viewportInput.ReconcileModifiers(ModifierKeys);
        renderer.ResetColors();
        if (PressedKeys.Contains(Keys.ShiftKey))
            renderer.colors = RendererColors.Classic;
    }

    private void backgroundColorToolStripMenuItem1_Click(object sender, EventArgs e)
    {
        var colorDialog = AssetColorEditor.GetColorFromDialog(renderer.backgroundColor.ToVector4());
        if (colorDialog.Result == DialogResult.OK)
            renderer.backgroundColor = new SharpDX.Color(colorDialog.Color.R, colorDialog.Color.G, colorDialog.Color.B, colorDialog.Color.A);
    }

    private void selectionColorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var colorDialog = AssetColorEditor.GetColorFromDialog(renderer.selectedColor);
        if (colorDialog.Result == DialogResult.OK)
            renderer.SetSelectionColor(colorDialog.Color);
    }

    private void widgetColorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var colorDialog = AssetColorEditor.GetColorFromDialog(renderer.normalColor);
        if (colorDialog.Result == DialogResult.OK)
            renderer.SetWidgetColor(colorDialog.Color);
    }

    private void mVPTColorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var colorDialog = AssetColorEditor.GetColorFromDialog(renderer.mvptColor);
        if (colorDialog.Result == DialogResult.OK)
            renderer.SetMvptColor(colorDialog.Color);
    }

    private void tRIGColorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var colorDialog = AssetColorEditor.GetColorFromDialog(renderer.trigColor);
        if (colorDialog.Result == DialogResult.OK)
            renderer.SetTrigColor(colorDialog.Color);
    }

    private void sFXColorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var colorDialog = AssetColorEditor.GetColorFromDialog(renderer.sfxColor);
        if (colorDialog.Result == DialogResult.OK)
            renderer.SetSfxColor(colorDialog.Color);
    }

    internal bool IsRendererDeviceReady =>
        renderer != null && !renderer.IsDisposed && !renderer.IsDeviceLost && renderer.device != null;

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
        renderer.RenderVertexColors = vertexColorsToolStripMenuItem.Checked;
    }

    private void lightKitToolStripMenuItem_Click(object sender, EventArgs e)
    {
        renderer.Visibility.LightKitHidden = !lightKitToolStripMenuItem.Checked;
    }

    private void fogToolStripMenuItem_Click(object sender, EventArgs e)
    {
        renderer.Visibility.FogHidden = !fogToolStripMenuItem.Checked;
    }

    private void movementPreviewToolStripMenuItem_Click(object sender, EventArgs e)
    {
        movementPreviewToolStripMenuItem.Checked = !movementPreviewToolStripMenuItem.Checked;
        EntityAsset.movementPreview = movementPreviewToolStripMenuItem.Checked;
        Program.ArchiveManager.ResetMovementPreview();
    }

    private void hideInvisibleGeometryToolStripMenuItem_Click(object sender, EventArgs e)
    {
        hideInvisibleGeometryToolStripMenuItem.Checked = !hideInvisibleGeometryToolStripMenuItem.Checked;
        RenderWareModelFile.dontDrawInvisible = hideInvisibleGeometryToolStripMenuItem.Checked;
    }

    private void useLODTForRenderingToolStripMenuItem_Click(object sender, EventArgs e)
    {
        useLODTForRenderingToolStripMenuItem.Checked = !useLODTForRenderingToolStripMenuItem.Checked;
        renderer.SceneState.RenderBasedOnLodt = useLODTForRenderingToolStripMenuItem.Checked;
    }

    private void UsePIPTForRenderingToolStripMenuItem_Click(object sender, EventArgs e)
    {
        usePIPTForRenderingToolStripMenuItem.Checked = !usePIPTForRenderingToolStripMenuItem.Checked;
        renderer.SceneState.RenderBasedOnPipt = usePIPTForRenderingToolStripMenuItem.Checked;
    }

    private void drawOnlyFirstMINFReferenceToolStripMenuItem_Click(object sender, EventArgs e)
    {
        drawOnlyFirstMINFReferenceToolStripMenuItem.Checked = !drawOnlyFirstMINFReferenceToolStripMenuItem.Checked;
        AssetMINF.drawOnlyFirst = drawOnlyFirstMINFReferenceToolStripMenuItem.Checked;
    }

    private void allMovePointsArePointsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        allMovePointsArePointsToolStripMenuItem.Checked = !allMovePointsArePointsToolStripMenuItem.Checked;
        AssetMVPT.DrawAllAsPoints = allMovePointsArePointsToolStripMenuItem.Checked;
        Program.Renderer.Assets.RecalculateAllMatrices(renderer);
    }

    private void wireframeWidgetsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        renderer.WireframeWidgets = wireframeWidgetsToolStripMenuItem.Checked;
    }

    private void gizmoConeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        gizmoConesToolStripMenuItem.Checked = !gizmoConesToolStripMenuItem.Checked;
        GizmoBase.UseCones = gizmoConesToolStripMenuItem.Checked;
    }
}
