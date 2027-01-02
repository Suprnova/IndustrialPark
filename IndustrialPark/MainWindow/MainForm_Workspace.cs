using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    private WorkspaceBatchCoordinator workspaceBatchCoordinator;
    private Dictionary<ArchiveEditor, ToolStripMenuItem> archiveEditorMenuItems;

    private Dictionary<ArchiveEditor, ToolStripMenuItem> ArchiveEditorMenuItems =>
        archiveEditorMenuItems ??= new Dictionary<ArchiveEditor, ToolStripMenuItem>();

    internal static bool TryGetLiveRendererAssets(
        bool formDisposed,
        bool formDisposing,
        SharpRenderer candidateRenderer,
        out SharpRenderer activeRenderer)
    {
        if (EvaluateRendererAssetsReady(formDisposed, formDisposing, candidateRenderer))
        {
            activeRenderer = candidateRenderer;
            return true;
        }

        activeRenderer = null;
        return false;
    }

    private bool TryGetLiveRendererAssets(out SharpRenderer activeRenderer)
    {
        if (TryGetLiveRenderer(out SharpRenderer current) &&
            TryGetLiveRendererAssets(IsDisposed, Disposing, current, out activeRenderer))
            return true;

        activeRenderer = null;
        return false;
    }

    private void RecalculateLiveRendererMatrices()
    {
        if (TryGetLiveRendererAssets(out SharpRenderer activeRenderer))
            activeRenderer.Assets.RecalculateAllMatrices(activeRenderer);
    }

    private WorkspaceBatchCoordinator GetWorkspaceBatchCoordinator() =>
        workspaceBatchCoordinator ??= new WorkspaceBatchCoordinator(
            beginPauseMatrixRecalculation: () => Program.Renderer?.Assets.BeginPauseMatrixRecalculation(),
            isDisposed: () => IsDisposed || Disposing,
            isRendererDisposed: () => Program.Renderer == null || Program.Renderer.IsDisposed,
            updateCloseAllState: () => closeAllEditorsToolStripMenuItem.Enabled = ArchiveEditors.Count > 0,
            setupAssetVisibilityButtons: SetupAssetVisibilityButtons,
            updateToolbarArchives: UpdateToolbarArchives,
            updateSelectedAssetStatusBarItem: UpdateSelectedAssetStatusBarItem,
            refreshGizmoSelectedAssets: () => gizmoManager?.RefreshSelectedAssets(),
            recalculateAllMatrices: () => Program.Renderer?.Assets.RecalculateAllMatrices(Program.Renderer));

    public IDisposable BeginWorkspaceBatch(bool flushMatricesOnExit = true) =>
        GetWorkspaceBatchCoordinator().BeginBatch(flushMatricesOnExit);

    private bool IsClosingOrSaving => lifecycleCoordinator?.IsClosingOrSaving ?? true;

    internal Task<WorkspaceActionStatus> RunWorkspaceActionAsync(
        Func<CancellationToken, Task> action,
        Action<Exception> onError = null)
    {
        if (lifecycleCoordinator == null)
            return Task.FromResult(WorkspaceActionStatus.RejectedShuttingDown);

        return lifecycleCoordinator.RunWorkspaceActionAsync(
            action,
            isUiDisposed: () => IsDisposed || Disposing,
            onError: onError);
    }

    public ArchiveEditor AddArchiveEditor(bool show = true, bool recalculateMatrices = true)
    {
        var ae = new ArchiveEditor();
        RegisterArchiveEditor(ae, hasFilePath: false, show: show, recalculateMatrices: recalculateMatrices);
        return ae;
    }

    public Task<ArchiveEditor> AddArchiveEditorAsync(
        string filePath = null,
        Platform? scoobyPlatform = null,
        bool show = true,
        bool recalculateMatrices = true,
        CancellationToken cancellationToken = default)
    {
        bool hasFilePath = !string.IsNullOrWhiteSpace(filePath);
        ArchiveEditor editor = null;
        return WorkspaceWorkflowCoordinator.RunAddArchiveEditorAsync(
            filePath: filePath,
            createEditor: () => editor = new ArchiveEditor(),
            registerEditor: ae => RegisterArchiveEditor(ae, hasFilePath: false, show: show && !hasFilePath, recalculateMatrices: false),
            openFileAsync: (ae, path, ct) => ae.OpenFileAsync(path, scoobyPlatform, notifyEditorUpdate: false, cancellationToken: ct),
            rollbackEditorAsync: async ae =>
            {
                if (!IsDisposed && !Disposing && !ae.IsDisposed && !ae.Disposing)
                    await ae.CloseArchiveEditorAsync(CancellationToken.None);
            },
            refreshAfterOpen: () =>
            {
                if (hasFilePath)
                {
                    UpdateTitleBar();
                    SetupAssetVisibilityButtons();
                    UpdateToolbarArchives();

                    if (show)
                        Program.ArchiveManager.ShowArchiveEditor(editor, this);
                }

                if (recalculateMatrices && Program.Renderer != null && !Program.Renderer.IsDisposed)
                    Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);
            },
            isUiDisposed: () => IsDisposed || Disposing,
            cancellationToken: cancellationToken);
    }

    private void RegisterArchiveEditor(ArchiveEditor ae, bool hasFilePath, bool show, bool recalculateMatrices)
    {
        ArchiveEditors.Add(ae);
        Program.ArchiveManager.NotifyAssetReferencesChanged();
        gizmoManager.RefreshSelectedAssets();

        RegisterArchiveEditorMenuItem(
            ae,
            Path.GetFileName(ae.GetCurrentFilePath()),
            (object sender, EventArgs e) => Program.ArchiveManager.ShowArchiveEditor(ae, this));

        ae.ChangesMade += UpdateTitleBar;
        ae.ChangesMade += gizmoManager.InvalidatePlacementCache;
        ae.SubscribeToSelectionChanged(UpdateSelectedAssetStatusBarItem);
        ae.SubscribeToSelectionChanged(gizmoManager.RefreshSelectedAssets);
        ae.EditorUpdate += EditorUpdate;
        ae.ToolbarStateChanged += ArchiveEditor_ToolbarStateChanged;
        if (hasFilePath)
        {
            UpdateTitleBar();
            SetupAssetVisibilityButtons();
        }
        closeAllEditorsToolStripMenuItem.Enabled = true;
        UpdateToolbarArchives();

        // Work that finishes on another thread returns to the editor through its handle, shown or not.
        ae.Owner = this;
        _ = ae.Handle;
        if (show)
            ae.ShowDrawn(this);

        if (recalculateMatrices)
            RecalculateLiveRendererMatrices();
    }

    public void EditorUpdate() => EditorUpdate(EditorUpdateKind.All);

    public void EditorUpdate(EditorUpdateKind updateKind) =>
        GetWorkspaceBatchCoordinator().MarkEditorUpdate(updateKind);

    internal ToolStripMenuItem RegisterArchiveEditorMenuItem(ArchiveEditor editor, string label, EventHandler onClick = null)
    {
        ArgumentNullException.ThrowIfNull(editor);

        RemoveArchiveEditorMenuItem(editor);

        ToolStripMenuItem tempMenuItem = new ToolStripMenuItem(label);
        if (onClick != null)
            tempMenuItem.Click += onClick;

        archiveEditorToolStripMenuItem?.DropDownItems.Add(tempMenuItem);
        ArchiveEditorMenuItems[editor] = tempMenuItem;
        return tempMenuItem;
    }

    internal bool RenameArchiveEditorMenuItem(ArchiveEditor editor, string newName)
    {
        if (editor == null || !ArchiveEditorMenuItems.TryGetValue(editor, out ToolStripMenuItem menuItem))
            return false;

        if (!menuItem.IsDisposed)
            menuItem.Text = newName;

        return true;
    }

    internal bool RemoveArchiveEditorMenuItem(ArchiveEditor editor)
    {
        if (editor == null || !ArchiveEditorMenuItems.Remove(editor, out ToolStripMenuItem menuItem))
            return false;

        archiveEditorToolStripMenuItem?.DropDownItems.Remove(menuItem);
        menuItem.Dispose();
        return true;
    }

    public void SetToolStripItemName(ArchiveEditor sender, string newName)
    {
        RenameArchiveEditorMenuItem(sender, newName);
        UpdateToolbarArchives();
    }

    public void SetRecentOpenedArchives(string filepath)
    {
        if (!recentArchivesToolStripMenuItem.DropDownItems.Cast<ToolStripMenuItem>().Any(x => x.Text == filepath))
        {
            ToolStripMenuItem item = new ToolStripMenuItem(filepath);
            item.Click += async (s, e) =>
            {
                await lifecycleCoordinator.RunWorkspaceActionAsync(
                    async ct =>
                    {
                        recentArchivesToolStripMenuItem.DropDownItems.Remove(item);
                        if (File.Exists(filepath))
                        {
                            recentArchivesToolStripMenuItem.DropDownItems.Add(item);
                            await AddArchiveEditorAsync(filepath, cancellationToken: ct);
                        }
                        else
                        {
                            item.Dispose();
                            if (!IsDisposed && !Disposing)
                                MessageBox.Show(ModalOwnerResolver.Resolve(this), "File does not exist", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    },
                    isUiDisposed: () => IsDisposed || Disposing,
                    onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Unable to open archive \"{filepath}\": {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
            };
            recentArchivesToolStripMenuItem.DropDownItems.Add(item);
        }
        while (recentArchivesToolStripMenuItem.DropDownItems.Count > MainFormWorkspaceCoordinator.MaxRecentArchives)
        {
            var evicted = recentArchivesToolStripMenuItem.DropDownItems[0];
            recentArchivesToolStripMenuItem.DropDownItems.RemoveAt(0);
            evicted.Dispose();
        }
    }

    public void CloseArchiveEditor(ArchiveEditor sender)
    {
        sender.ChangesMade -= UpdateTitleBar;
        sender.ChangesMade -= gizmoManager.InvalidatePlacementCache;
        sender.EditorUpdate -= EditorUpdate;
        sender.ToolbarStateChanged -= ArchiveEditor_ToolbarStateChanged;
        sender.UnsubscribeFromSelectionChanged(UpdateSelectedAssetStatusBarItem);
        sender.UnsubscribeFromSelectionChanged(gizmoManager.RefreshSelectedAssets);

        RemoveArchiveEditorMenuItem(sender);
        ArchiveEditors.Remove(sender);

        Program.ArchiveManager?.OnArchiveEditorClosed(sender);

        GetWorkspaceBatchCoordinator().MarkDirty(
            WorkspaceBatchDirtyFlags.SelectedStatus |
            WorkspaceBatchDirtyFlags.GizmoSelection |
            WorkspaceBatchDirtyFlags.Toolbar |
            WorkspaceBatchDirtyFlags.CloseAllState |
            WorkspaceBatchDirtyFlags.VisibilityButtons |
            WorkspaceBatchDirtyFlags.SceneMatrices);
    }

    public void SetCloseAllArchivesEnabled(bool enabled)
    {
        closeAllEditorsToolStripMenuItem.Enabled = enabled;
    }

    private bool UnsavedChanges()
    {
        foreach (ArchiveEditor ae in ArchiveEditors)
            if (ae.UnsavedChanges)
                return true;

        return false;
    }

    private async Task<bool> SaveAllChangesAsync(CancellationToken? cancellationToken = null)
    {
        CancellationToken ct = cancellationToken ?? GetShutdownToken();
        foreach (var ae in ArchiveEditors.ToList())
        {
            if (IsDisposed || Disposing || ct.IsCancellationRequested)
                return false;

            if (ae.UnsavedChanges)
            {
                try
                {
                    if (!await ae.SaveAsync(ct))
                        return false;
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
            }
        }
        return true;
    }

    internal static bool ShouldCloseFormInCloseMostForms(Type formType, bool isDisposed, bool isDisposing)
    {
        if (formType == null || isDisposed || isDisposing)
            return false;

        return !typeof(MainForm).IsAssignableFrom(formType)
            && !typeof(ArchiveEditor).IsAssignableFrom(formType)
            && !typeof(IndustrialPark.MainWindow.Forms.ProgressBar).IsAssignableFrom(formType);
    }

    internal static bool ShouldCloseFormInCloseMostForms(Form form) =>
        form != null && ShouldCloseFormInCloseMostForms(form.GetType(), form.IsDisposed, form.Disposing);

    // Close all forms that are not MainForm, Archive Editors, or ProgressBar dialogs
    private static void CloseMostForms()
    {
        var openForms = Application.OpenForms;
        var formsToClose = new List<Form>();

        for (int i = 0; i < openForms.Count; i++)
        {
            Form form = openForms[i];
            if (ShouldCloseFormInCloseMostForms(form))
                formsToClose.Add(form);
        }

        foreach (Form form in formsToClose)
        {
            if (ShouldCloseFormInCloseMostForms(form))
                form.Close();
        }
    }

    /// <summary>
    /// Updates the status bar to show the number of selected assets.
    /// </summary>
    private void UpdateSelectedAssetStatusBarItem()
    {
        toolStripStatusLabelNumSelected.Text = $"{Program.ArchiveManager.GetNumberOfSelectedAssets()} selected";
    }

    private void ShowDropDowns()
    {
        UiThreadMarshaler.PostDeferred(this, () =>
        {
            displayToolStripMenuItem.ShowDropDown();
            assetTypesToolStripMenuItem.ShowDropDown();
        });
    }

    private AssetVisibilityMenuController assetVisibilityMenuController;

    private AssetVisibilityMenuController GetAssetVisibilityMenuController() =>
        assetVisibilityMenuController ??= new AssetVisibilityMenuController(
            assetTypesToolStripMenuItem,
            enableAllToolStripMenuItem,
            disableAllToolStripMenuItem,
            toolStripSeparatorAssetTypes,
            visibilityRegistry,
            UpdateToolbarVisibilityButtons,
            ShowDropDowns);

    public void SetupAssetVisibilityButtons() =>
        GetAssetVisibilityMenuController().Setup(archiveSessionsProvider());

    private void SyncAssetVisibilityMenuCheckStates() =>
        assetVisibilityMenuController?.SyncCheckStates();

    private void ApplyBatchedAssetVisibilityUpdate(BulkAssetVisibilityAction action) =>
        GetAssetVisibilityMenuController().ApplyBulkUpdate(action);

    private void SetAllAssetTypesVisible()
    {
        visibilityRegistry.SetAllVisible();
        UpdateToolbarVisibilityButtons();
    }

    private void SetUiAssetsVisibility(bool value)
    {
        ApplyBatchedAssetVisibilityUpdate(value
            ? BulkAssetVisibilityAction.EnableUiMode
            : BulkAssetVisibilityAction.DisableUiMode);
    }

    private void SetViewAspect(float aspect)
    {
        ClientSize = new Size((int)(renderPanel.Height * aspect), ClientSize.Height);
    }

    private void SetGizmoMode(GizmoMode mode)
    {
        gizmoManager.CurrentGizmoMode = mode;
        mode = gizmoManager.CurrentGizmoMode;

        positionToolStripMenuItem.Checked = mode == GizmoMode.Position;
        rotationToolStripMenuItem.Checked = mode == GizmoMode.Rotation;
        scaleToolStripMenuItem.Checked = mode == GizmoMode.Scale;
        positionLocalToolStripMenuItem.Checked = mode == GizmoMode.PositionLocal;
        noneToolStripMenuItem.Checked = mode == GizmoMode.None;
        UpdateToolbarGizmoButtons(mode);
    }

    public void RefreshTexturesAndModels()
    {
        var textures = ArchiveEditors.SelectMany(ae => ae.archive?.Assets.OfType<AssetRWTX>() ?? []).ToList();
        Program.TextureManager.ClearTextures();
        TextureConverter.SetupTextureDisplay(textures);
        RecalculateLiveRendererMatrices();
    }

    public Task RefreshTexturesAndModelsAsync(CancellationToken cancellationToken = default)
    {
        if (ioCoordinator.IsRunning)
            return Task.CompletedTask;

        var textures = ArchiveEditors.SelectMany(ae => ae.archive?.Assets.OfType<AssetRWTX>() ?? []).ToList();
        return TextureRefreshCoordinator.RefreshAsync(
            ioCoordinator,
            textures,
            (assets, ct) => TextureConverter.PreDecodeTexturesForDisplay(assets, ct),
            clearTextures: () => Program.TextureManager.ClearTextures(),
            uploadTextures: batch => TextureConverter.UploadPreDecodedTextures(batch),
            recalculateMatrices: RecalculateLiveRendererMatrices,
            isDisposed: () => IsDisposed || Disposing || !IsRendererLive,
            onDecodeErrors: errors =>
            {
                string message = errors.Count == 1
                    ? errors[0].Message
                    : $"{errors.Count} texture(s) could not be added to texture display:\n{string.Join("\n", errors.Select(e => e.Message))}";
                MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Texture Display Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            },
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error refreshing textures: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
            cancellationToken: cancellationToken);
    }

    public void UnhideAllAssets()
    {
        bool unhid = Program.ArchiveManager.UnhideAllAssets();
        if (!unhid)
            ApplyBatchedAssetVisibilityUpdate(BulkAssetVisibilityAction.UnhideAll);
    }
}
