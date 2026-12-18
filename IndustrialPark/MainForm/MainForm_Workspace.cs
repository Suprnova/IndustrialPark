using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class MainForm
{
    private WorkspaceBatchCoordinator workspaceBatchCoordinator;
    private Dictionary<ArchiveEditor, ToolStripMenuItem> archiveEditorMenuItems;

    private Dictionary<ArchiveEditor, ToolStripMenuItem> ArchiveEditorMenuItems =>
        archiveEditorMenuItems ??= new Dictionary<ArchiveEditor, ToolStripMenuItem>();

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
        return WorkspaceWorkflowCoordinator.RunAddArchiveEditorAsync(
            filePath: filePath,
            createEditor: () => new ArchiveEditor(),
            registerEditor: ae => RegisterArchiveEditor(ae, hasFilePath: false, show: show, recalculateMatrices: false),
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

        ae.Show(this);

        // Cannot select assets if the editor isn't shown first?
        if (!show)
            ae.Hide();

        if (recalculateMatrices)
            Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);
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
                                MessageBox.Show("File does not exist", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    },
                    isUiDisposed: () => IsDisposed || Disposing,
                    onError: ex => MessageBox.Show($"Unable to open archive \"{filepath}\": {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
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

    // Close all forms that are not Archive Editors
    private static void CloseMostForms()
    {
        var openForms = Application.OpenForms;
        var formsToClose = new List<Form>();

        for (int i = 0; i < openForms.Count; i++)
            if (openForms[i].GetType() != typeof(MainForm) && openForms[i].GetType() != typeof(ArchiveEditor))
                formsToClose.Add(openForms[i]);

        foreach (Form form in formsToClose)
            form.Close();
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

    public void SetupAssetVisibilityButtons()
    {
        var assetTypes = new HashSet<AssetKind>();
        foreach (var session in archiveSessionsProvider().Where(s => s.HasArchive))
            foreach (var assetType in session.AssetTypes)
                assetTypes.Add(assetType);

        var entries = MainFormWorkspaceCoordinator.BuildVisibilityMenuEntries(assetTypes, visibilityRegistry);
        var currentEntries = assetViewToolStripMenuItems == null
            ? null
            : Array.ConvertAll(assetViewToolStripMenuItems, item => new AssetVisibilityMenuEntry(
                (AssetKind)item.Tag,
                item.Text,
                item.Checked));

        var diff = MainFormWorkspaceCoordinator.DiffVisibilityMenuEntries(currentEntries, entries);
        if (diff == AssetVisibilityMenuDiffKind.Unchanged)
            return;

        if (diff == AssetVisibilityMenuDiffKind.UpdateVisibilityOnly)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                bool isVisible = entries[i].IsVisible;
                var item = assetViewToolStripMenuItems[i];
                if (item.Checked != isVisible)
                    item.Checked = isVisible;
                CheckState expectedState = isVisible ? CheckState.Checked : CheckState.Unchecked;
                if (item.CheckState != expectedState)
                    item.CheckState = expectedState;
            }
            return;
        }

        assetTypesToolStripMenuItem.DropDown.SuspendLayout();
        try
        {
            var itemsToDispose = new List<ToolStripItem>();
            foreach (ToolStripItem item in assetTypesToolStripMenuItem.DropDownItems)
            {
                if (item != enableAllToolStripMenuItem &&
                    item != disableAllToolStripMenuItem &&
                    item != toolStripSeparatorAssetTypes)
                    itemsToDispose.Add(item);
            }

            assetTypesToolStripMenuItem.DropDownItems.Clear();
            foreach (var item in itemsToDispose)
                item.Dispose();

            assetTypesToolStripMenuItem.DropDownItems.AddRange(new ToolStripItem[] {
                enableAllToolStripMenuItem,
                disableAllToolStripMenuItem,
                toolStripSeparatorAssetTypes
            });

            assetViewToolStripMenuItems = CreateAssetViewToolStripMenuItems(entries);
            if (assetViewToolStripMenuItems.Length > 0)
                assetTypesToolStripMenuItem.DropDownItems.AddRange(assetViewToolStripMenuItems);
        }
        finally
        {
            assetTypesToolStripMenuItem.DropDown.ResumeLayout();
        }
    }

    private ToolStripMenuItem[] assetViewToolStripMenuItems;

    private ToolStripMenuItem[] CreateAssetViewToolStripMenuItems(IReadOnlyList<AssetVisibilityMenuEntry> entries)
    {
        var items = new ToolStripMenuItem[entries.Count];

        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            ToolStripMenuItem item = new ToolStripMenuItem(entry.Label)
            {
                Checked = entry.IsVisible,
                CheckState = entry.IsVisible ? CheckState.Checked : CheckState.Unchecked,
                Tag = entry.Kind
            };
            item.Click += (object sender, EventArgs e) =>
            {
                item.Checked = !item.Checked;
                visibilityRegistry.SetVisible(entry.Kind, item.Checked);
                SyncAssetVisibilityMenuCheckStates();
                UpdateToolbarVisibilityButtons();
                ShowDropDowns();
            };
            items[i] = item;
        }

        return items;
    }

    private void SyncAssetVisibilityMenuCheckStates()
    {
        if (assetViewToolStripMenuItems == null)
            return;

        for (int i = 0; i < assetViewToolStripMenuItems.Length; i++)
        {
            var item = assetViewToolStripMenuItems[i];
            bool isVisible = visibilityRegistry.IsVisible((AssetKind)item.Tag);
            if (item.Checked != isVisible)
                item.Checked = isVisible;
            CheckState expectedState = isVisible ? CheckState.Checked : CheckState.Unchecked;
            if (item.CheckState != expectedState)
                item.CheckState = expectedState;
        }
    }

    private void ApplyBatchedAssetVisibilityUpdate(BulkAssetVisibilityAction action)
    {
        var displayedKinds = assetViewToolStripMenuItems == null
            ? Array.Empty<AssetKind>()
            : Array.ConvertAll(assetViewToolStripMenuItems, item => (AssetKind)item.Tag);

        MainFormWorkspaceCoordinator.ApplyBulkVisibilityUpdate(
            action,
            displayedKinds,
            visibilityRegistry,
            SyncAssetVisibilityMenuCheckStates,
            UpdateToolbarVisibilityButtons,
            ShowDropDowns);
    }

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

    private void UnselectTemplateButtons()
    {
        foreach (var i in templateButtons)
            i.Checked = false;
    }

    private void SelectPreviousTemplate()
    {
        if (CurrentAssetTemplate == AssetTemplate.User_Template)
        {
            int nextIndex = MainFormWorkspaceCoordinator.GetPreviousTemplateIndex(
                toolStripComboBoxUserTemplate.SelectedIndex,
                toolStripComboBoxUserTemplate.Items.Count);
            if (nextIndex >= 0)
                toolStripComboBoxUserTemplate.SelectedIndex = nextIndex;
        }
        else if (templateButtons != null && templateButtons.Count > 0)
        {
            int checkedIndex = templateButtons.FindIndex(b => b.Checked);
            int targetIndex = MainFormWorkspaceCoordinator.GetPreviousTemplateIndex(checkedIndex, templateButtons.Count);
            if (targetIndex >= 0)
                templateButtons[targetIndex].PerformClick();
        }
    }

    private void SelectNextTemplate()
    {
        if (CurrentAssetTemplate == AssetTemplate.User_Template)
        {
            int nextIndex = MainFormWorkspaceCoordinator.GetNextTemplateIndex(
                toolStripComboBoxUserTemplate.SelectedIndex,
                toolStripComboBoxUserTemplate.Items.Count);
            if (nextIndex >= 0)
                toolStripComboBoxUserTemplate.SelectedIndex = nextIndex;
        }
        else if (templateButtons != null && templateButtons.Count > 0)
        {
            int checkedIndex = templateButtons.FindIndex(b => b.Checked);
            int targetIndex = MainFormWorkspaceCoordinator.GetNextTemplateIndex(checkedIndex, templateButtons.Count);
            if (targetIndex >= 0)
                templateButtons[targetIndex].PerformClick();
        }
    }

    private void TemplateToolStripItemClick(object sender, EventArgs e)
    {
        var item = (ToolStripMenuItem)sender;
        var template = (AssetTemplate)item.Tag;

        UnselectTemplateButtons();

        CurrentAssetTemplate = template;
        toolStripStatusLabelTemplate.Text = "Template: " + item.Text;
        toolStripComboBoxUserTemplate.SelectedItem = null;
        item.Checked = true;
    }

    public void UpdateUserTemplateComboBox()
    {
        if (IsDisposed || Disposing || toolStripComboBoxUserTemplate == null || toolStripComboBoxUserTemplate.IsDisposed)
            return;

        toolStripComboBoxUserTemplate.BeginUpdate();
        try
        {
            toolStripComboBoxUserTemplate.Items.Clear();

            var listResult = UserTemplateManager.TryListTemplateNames(UserTemplateManager.UserTemplatesFolder);
            if (!listResult.Success)
                return;

            foreach (string fileName in listResult.Value)
            {
                toolStripComboBoxUserTemplate.Items.Add(fileName);

                if (toolStripComboBoxUserTemplate.Size.Width < 8 * fileName.Length)
                    toolStripComboBoxUserTemplate.Size = new Size(8 * fileName.Length, toolStripComboBoxUserTemplate.Size.Height);
            }
        }
        finally
        {
            toolStripComboBoxUserTemplate.EndUpdate();
        }
    }

    private void SetTemplateCase(TemplateNameCase templateCase)
    {
        AssetFactory.TemplateCase = templateCase;
        foreach (ToolStripMenuItem item in templateCaseToolStripMenuItem.DropDownItems)
            item.Checked = (TemplateNameCase)item.Tag == templateCase;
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
        Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);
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
            recalculateMatrices: () => Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer),
            isDisposed: () => IsDisposed || Disposing,
            onDecodeErrors: errors =>
            {
                string message = errors.Count == 1
                    ? errors[0].Message
                    : $"{errors.Count} texture(s) could not be added to texture display:\n{string.Join("\n", errors.Select(e => e.Message))}";
                MessageBox.Show(message, "Texture Display Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            },
            onError: ex => MessageBox.Show($"Error refreshing textures: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
            cancellationToken: cancellationToken);
    }

    public void UnhideAllAssets()
    {
        bool unhid = Program.ArchiveManager.UnhideAllAssets();
        if (!unhid)
            ApplyBatchedAssetVisibilityUpdate(BulkAssetVisibilityAction.UnhideAll);
    }
}
