using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    private sealed class MainFormCursorHost(MainForm owner) : IViewportCursorHost
    {
        public System.Drawing.Point CursorPosition
        {
            get => Cursor.Position;
            set => Cursor.Position = value;
        }

        public void SetCursorShape(ViewportCursorShape shape) =>
            TryApplyCursorShape(
                LiveFormGuard.IsLive(owner),
                shape,
                () => Cursors.Default,
                () => Cursors.Cross,
                () => owner.Cursor,
                cursor => owner.Cursor = cursor);

        public void HideCursor() => Cursor.Hide();

        public void ShowCursor() => Cursor.Show();
    }

    internal static bool TryApplyCursorShape<TCursor>(
        bool isOwnerLive,
        ViewportCursorShape shape,
        Func<TCursor> getDefaultCursor,
        Func<TCursor> getCrosshairCursor,
        Func<TCursor> getCurrentCursor,
        Action<TCursor> setCursor)
    {
        if (!isOwnerLive)
            return false;

        TCursor target = shape == ViewportCursorShape.Crosshair ? getCrosshairCursor() : getDefaultCursor();
        if (!EqualityComparer<TCursor>.Default.Equals(getCurrentCursor(), target))
            setCursor(target);
        return true;
    }

    internal static bool EvaluateRendererCameraReady(bool formDisposed, bool formDisposing, SharpRenderer renderer) =>
        EvaluateRendererLive(formDisposed, formDisposing, renderer) && renderer.Camera != null;

    internal static bool EvaluateRendererAssetsReady(bool formDisposed, bool formDisposing, SharpRenderer renderer) =>
        EvaluateRendererLive(formDisposed, formDisposing, renderer) && renderer.Assets != null;

    internal static bool EvaluateViewportInputReady(
        bool formDisposed,
        bool formDisposing,
        bool renderPanelHandleReady,
        SharpRenderer renderer,
        GizmoManager gizmoManager) =>
        renderPanelHandleReady && EvaluateRendererLive(formDisposed, formDisposing, renderer) && gizmoManager != null;

    internal static void CompleteScreenUnclicked(
        bool hasGizmoManager,
        Func<bool> isMovingGizmo,
        Action finishGizmoMovement,
        bool isFlyMode,
        bool canResumeFlyMode,
        Action resumeFlyMode)
    {
        if (!hasGizmoManager)
            return;

        bool wasMovingGizmo = isMovingGizmo();
        finishGizmoMovement();

        if (wasMovingGizmo && isFlyMode && canResumeFlyMode)
            resumeFlyMode();
    }

    private bool IsRenderPanelHandleReady => LiveFormGuard.IsHandleReady(renderPanel);

    private bool IsRendererCameraReady => EvaluateRendererCameraReady(IsDisposed, Disposing, renderer);

    private bool IsRendererAssetsReady => EvaluateRendererAssetsReady(IsDisposed, Disposing, renderer);

    private bool IsViewportInputReady =>
        EvaluateViewportInputReady(IsDisposed, Disposing, IsRenderPanelHandleReady, renderer, gizmoManager);

    private readonly ViewportInputController _viewportInput;
    private System.Drawing.Point MouseCenter;
    public bool TranslucentWhenOutOfFocus;

    private void renderPanel_MouseClick(object sender, MouseEventArgs e)
    {
        if (!LiveFormGuard.IsLive(this) || !IsRenderPanelHandleReady)
            return;

        _viewportInput.ReconcileModifiers(ModifierKeys);

        if (e.Button == MouseButtons.Left)
        {
            ScreenClicked(ViewRectangle, e.X, e.Y, false);
        }
        else if (e.Button == MouseButtons.Right && PressedKeys.Contains(Keys.ShiftKey))
        {
            ArchiveEditor target = Program.ArchiveManager.GetTargetArchiveEditor();
            TemplatePlacementDecision decision = ViewportContextMenuCoordinator.EvaluateTemplatePlacement(
                isRendererAssetsReady: IsRendererAssetsReady,
                hasTargetArchiveEditor: target != null,
                targetHasArchive: target?.HasArchive == true,
                targetIsBusyOrClosing: target?.IsBusyOrClosing == true,
                hasBusyOrClosingTargetedArchive: ArchiveEditors.Any(ae => ae.Targeted && ae.HasArchive && ae.IsBusyOrClosing));

            switch (decision)
            {
                case TemplatePlacementDecision.PlaceTemplate:
                    Vector3 position = GetScreenClickedPosition(ViewRectangle, e.X, e.Y);
                    target.PlaceTemplateHosts(CurrentAssetTemplate, position);
                    break;
                case TemplatePlacementDecision.WarnNoTargetArchive:
                    _viewportInput.ClearTransientModifiers();
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), $"The template could not be placed because no Archive Editor is selected as the target.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    break;
            }
        }
        else if (e.Button == MouseButtons.Right)
        {
            ArchiveEditor target = Program.ArchiveManager.GetTargetArchiveEditor();
            ViewportContextMenuState menuState = ViewportContextMenuCoordinator.EvaluateContextMenuState(
                new ViewportContextMenuInput(
                    CanUndo: Program.UndoBuffer.CanUndo,
                    CanRedo: Program.UndoBuffer.CanRedo,
                    HasSelectedAssetsInIdleEditor: ArchiveEditors.Any(ae => !ae.IsBusyOrClosing && ae.HasSelectedAssets),
                    HasTargetArchiveEditor: target != null,
                    TargetHasArchive: target?.HasArchive == true,
                    TargetIsBusyOrClosing: target?.IsBusyOrClosing == true,
                    TargetAutoLayers: target?.AutoLayers == true,
                    TargetSelectedLayerIndex: target?.SelectedLayerIndex ?? -1));

            contextUndoToolStripMenuItem.Enabled = menuState.UndoEnabled;
            contextRedoToolStripMenuItem.Enabled = menuState.RedoEnabled;
            contextHideToolStripMenuItem.Enabled = menuState.HideEnabled;
            contextCopyToolStripMenuItem.Enabled = menuState.CopyEnabled;
            contextPasteToolStripMenuItem.Enabled = menuState.PasteEnabled;
            contextEditDataToolStripMenuItem.Enabled = menuState.EditDataEnabled;
            contextRemoveToolStripMenuItem.Enabled = menuState.RemoveEnabled;

            _viewportInput.ClearTransientModifiers();
            contextMenuStripMain.Show(renderPanel.PointToScreen(e.Location));
        }
    }

    private void renderPanel_MouseMove(object sender, MouseEventArgs e)
    {
        if (!IsViewportInputReady)
            return;

        if (renderer.isDrawingUI && renderPanel.ClientRectangle.Width > 0 && renderPanel.ClientRectangle.Height > 0)
        {
            uiCursorX = (e.X - renderPanel.ClientRectangle.X) * 640f / renderPanel.ClientRectangle.Width;
            uiCursorY = (e.Y - renderPanel.ClientRectangle.Y) * 480f / renderPanel.ClientRectangle.Height;
            hasUiCursorPosition = true;
        }

        ViewportMouseMoveResult moveResult = _viewportInput.HandleMouseMove(
            e.X,
            e.Y,
            e.Button,
            ModifierKeys,
            renderer.isDrawingUI,
            MouseCenter,
            renderer.Camera,
            gizmoManager.IsMovingGizmo);

        if (moveResult.ShouldFinishGizmoMovement)
            ScreenUnclicked();

        if (gizmoManager.IsMovingGizmo)
        {
            var grid = _keybindRegistry.IsSnapToGridPressed(PressedKeys);

            gizmoManager.MouseMoveGizmos(renderer.viewProjection, moveResult.PointerDeltaX, moveResult.PointerDeltaY, grid);
        }
    }

    private void MainForm_MouseWheel(object sender, MouseEventArgs e)
    {
        if (!IsRendererCameraReady)
            return;

        _viewportInput.HandleMouseWheel(e.Delta, renderer.isDrawingUI, renderer.Camera);
    }

    private void renderPanel_MouseDown(object sender, MouseEventArgs e)
    {
        if (!LiveFormGuard.IsLive(this) || !IsRenderPanelHandleReady)
            return;

        _viewportInput.ReconcileModifiers(ModifierKeys);
        _viewportInput.SyncPointerPosition(e.X, e.Y);

        if (e.Button == MouseButtons.Left)
            ScreenClicked(ViewRectangle, e.X, e.Y, true);
    }

    private void renderPanel_MouseEnter(object sender, EventArgs e)
    {
        if (!LiveFormGuard.IsLive(this) || !IsRenderPanelHandleReady)
            return;

        var pointer = renderPanel.PointToClient(Cursor.Position);
        _viewportInput.SyncPointerPosition(pointer.X, pointer.Y);
    }

    private void renderPanel_MouseUp(object sender, MouseEventArgs e)
    {
        if (ViewportInputController.ShouldFinishGizmoMovementOnMouseUp(e.Button))
            ScreenUnclicked();
    }

    private void renderPanel_MouseLeave(object sender, EventArgs e)
    {
        ScreenUnclicked();
    }

    public void ScreenClicked(Rectangle viewRectangle, int X, int Y, bool isMouseDown)
    {
        if (!IsRendererLive || gizmoManager == null)
            return;

        if (!isMouseDown && renderer.Assets == null)
            return;

        if (gizmoManager.IsMovingGizmo)
            return;

        bool addToSelection = PressedKeys.Contains(Keys.ShiftKey);
        bool toggleSelection = PressedKeys.Contains(Keys.ControlKey);

        Ray ray = Ray.GetPickRay(X, Y, new Viewport(viewRectangle), renderer.viewProjection);

        if (isMouseDown)
        {
            if (!addToSelection && !toggleSelection)
                gizmoManager.TrySelectGizmo(ray);
        }
        else
        {
            // asset previous selection state must be equal to this, ignored if null
            bool? alreadySelectedFilter = ViewportPickingDispatcher.GetSelectionFilter(addToSelection, toggleSelection);

            bool hasHit = renderer.Assets.TryGetClickedHost(
                renderer,
                ray,
                alreadySelectedFilter,
                out uint clickedAssetID,
                out AssetHost clickedHost,
                out Asset clickedLegacyAsset);

            bool dispatched = ViewportPickingDispatcher.DispatchClickSelection(
                new ViewportPickResult(hasHit, clickedAssetID, clickedHost, clickedLegacyAsset),
                addToSelection,
                toggleSelection,
                ArchiveEditors,
                host => Program.ArchiveManager.ArchiveEditorContainingAsset(host),
                asset => Program.ArchiveManager.ArchiveEditorContainingAsset(asset),
                id => Program.ArchiveManager.ArchiveEditorContainingAsset(id),
                (ae, id) => ae.archive != null && ae.archive.TryGetHost(id, out AssetHost host) ? host : null,
                (ae, id) => ae.RemoveFromSelection(id),
                (ae, host, add, toggle) => ae.SetSelectedHost(host, add, toggle));

            if (dispatched && Program.EditorManager.AutoDockSelectedAssetEditors && IsRenderPanelHandleReady)
                renderPanel.Focus();
        }
    }

    public Vector3 GetScreenClickedPosition(Rectangle viewRectangle, int X, int Y)
    {
        if (!IsRendererAssetsReady)
            return Vector3.Zero;

        return renderer.Assets.GetRayIntersectionPosition(renderer, Ray.GetPickRay(X, Y, new Viewport(viewRectangle), renderer.viewProjection));
    }

    public void ScreenUnclicked()
    {
        CompleteScreenUnclicked(
            hasGizmoManager: gizmoManager != null,
            isMovingGizmo: () => gizmoManager.IsMovingGizmo,
            finishGizmoMovement: () => gizmoManager.FinishGizmoMovement(),
            isFlyMode: _viewportInput?.IsFlyMode == true,
            canResumeFlyMode: LiveFormGuard.IsLive(this) && IsRenderPanelHandleReady,
            resumeFlyMode: () => _viewportInput.ResumeFlyModeAfterGizmoDrag(
                MouseCenter,
                renderPanel.PointToClient(MouseCenter)));
    }

    private void MouseModeToggle()
    {
        if (gizmoManager != null && gizmoManager.IsMovingGizmo)
            gizmoManager.FinishGizmoMovement();

        if (!IsRendererLive)
            return;

        _viewportInput.ToggleFlyMode(renderer.isDrawingUI, MouseCenter);
    }

    private void ResetMouseCenter(object sender, EventArgs e)
    {
        if (!LiveFormGuard.IsLive(this) || !IsRenderPanelHandleReady)
            return;

        MouseCenter = renderPanel.PointToScreen(new System.Drawing.Point(renderPanel.Width / 2, renderPanel.Height / 2));
    }
}
