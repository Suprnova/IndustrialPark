using HipHopFile;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using IndustrialPark.Gizmos;
using IndustrialPark.Scripting;
using IndustrialPark.SoundUtility;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class MainForm : Form
{
    public static string PathToUserFolder => Path.Combine(Application.StartupPath, "User");
    public static string PathToSettings => Path.Combine(PathToUserFolder, "ip_settings.json");
    public static string PathToDefaultProject => Path.Combine(PathToUserFolder, "default_project.json");

    private readonly IPSettings settings;
    private readonly System.Windows.Forms.Timer statusBarTimer;
    private readonly System.Windows.Forms.Timer renderWakeupTimer;
    private readonly CancellationTokenSource formClosingCts = new();
    private StatusBarSnapshot? lastStatusBarSnapshot;
    private float uiCursorX;
    private float uiCursorY;
    private bool hasUiCursorPosition;
    private bool rendererStarted;
    private bool isRenderingFrame;
    private bool deviceLossNoticeShown;
    private bool isCheckingForUpdates;
    private ScrollableMessageBox undoBox;
    private string currentProjectPath;
    private int lastProjectStatusLabelWidth = -1;
    public SharpRenderer renderer => Program.Renderer;
    public readonly GizmoManager gizmoManager;
    private List<ArchiveEditor> ArchiveEditors => Program.ArchiveManager.ArchiveEditors;
    private List<ToolStripMenuItem> templateButtons;
    public AssetTemplate CurrentAssetTemplate = AssetTemplate.Null;
    public string CurrentUserTemplate = "";
    public ConnectMarkers markerConnector;

    private readonly record struct StatusBarSnapshot(
        bool IsUiMode,
        float X,
        float Y,
        float Z,
        float Yaw,
        float Pitch,
        float Roll,
        int Fps);

    public MainForm(IPSettings settings)
    {
        StartPosition = FormStartPosition.CenterScreen;
        this.settings = settings;
        InitializeComponent();
        statusStrip1.LayoutCompleted += (sender, e) =>
        {
            if (toolStripStatusLabelProject.Width != lastProjectStatusLabelWidth)
                SetProjectToolStripStatusLabel();
        };
        SetProjectToolStripStatusLabel();
        statusBarTimer = new System.Windows.Forms.Timer(components) { Interval = 100 };
        statusBarTimer.Tick += StatusBarTimer_Tick;
        statusBarTimer.Start();
        renderWakeupTimer = new System.Windows.Forms.Timer(components) { Interval = 16 };
        renderWakeupTimer.Tick += RenderWakeupTimer_Tick;
        InitAdvancedDocking();

        SetUiAssetsVisibility(false);

        templateButtons = AssetFactoryService.PopulateTemplateMenusAt(contextTemplatesToolStripMenuItem, TemplateToolStripItemClick, true);
        foreach (TemplateNameCase templateCase in Enum.GetValues<TemplateNameCase>())
        {
            string label = templateCase switch
            {
                TemplateNameCase.ScreamingSnake => "SCREAMING_SNAKE_01 (default)",
                TemplateNameCase.Snake => "snake_case_01",
                TemplateNameCase.Camel => "camelCase01",
                TemplateNameCase.Pascal => "PascalCase01",
                TemplateNameCase.TitleSnake => "Title_Snake_01",
                _ => throw new ArgumentOutOfRangeException(nameof(templateCase)),
            };
            var item = new ToolStripMenuItem(label) { Tag = templateCase };
            item.Click += templateCaseToolStripMenuItem_Click;
            templateCaseToolStripMenuItem.DropDownItems.Add(item);
        }

        Program.Renderer = new SharpRenderer(renderPanel);

        gizmoManager = new GizmoManager(() => ArchiveEditors.SelectMany(ae => ae.SelectedAssets));
        markerConnector = new ConnectMarkers(() => ArchiveEditors.SelectMany(ae => ae.SelectedAssets).OfType<AssetMRKR>());

        SetupToolbar();
        SetupLogger();
        ConfigureMenuToolTips();

        if (!Directory.Exists(PathToUserFolder))
            Directory.CreateDirectory(PathToUserFolder);
    }

    private void MainForm_Load(object sender, EventArgs e)
    {
        UpdateUserTemplateComboBox();

        ApplyIPSettings(settings);
        Program.AboutBox.ApplySettings(settings);

        if (settings.ShowAboutOnStartup)
            Program.AboutBox.Show(this);

        SetProjectToolStripStatusLabel();
        StartRenderer();
        UpdateTitleBar();
        ResetMouseCenter(null, null);
        UpdateInitialDockingArea();

        if (settings.CheckForUpdatesOnStartup)
            _ = CheckForUpdatesOnStartupAsync();
    }

    private async Task CheckForUpdatesOnStartupAsync()
    {
        if (isCheckingForUpdates)
            return;

        isCheckingForUpdates = true;
        try
        {
            var status = await AutomaticUpdater.CheckForUpdatesAsync(true, formClosingCts.Token);
            if (IsDisposed || Disposing || formClosingCts.IsCancellationRequested)
                return;

            if (status == UpdateStatus.Downloaded)
                AutomaticUpdater.CloseForUpdate(this);
        }
        finally
        {
            isCheckingForUpdates = false;
        }
    }

    private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (UnsavedChanges())
        {
            DialogResult result = MessageBox.Show(
                "You appear to have unsaved changes in one of your Archive Editors. Do you wish to save them before closing?",
                "Warning",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Warning);

            if (result == DialogResult.Yes && !SaveAllChanges())
            {
                e.Cancel = true;
                return;
            }
            else if (result == DialogResult.Cancel)
            {
                e.Cancel = true;
                return;
            }
        }

        StopRenderer();
        formClosingCts.Cancel();
        statusBarTimer?.Stop();

        TextureIOHelper.closeConverter();

        if (projectAutoSaveOnClosingToolStripMenuItem.Checked)
            SaveProject(currentProjectPath);
        IPSettings settings = SettingsFromCurrentInstance();

        File.WriteAllText(PathToSettings, JsonConvert.SerializeObject(settings, Formatting.Indented));

        Program.NameRepository.Save();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        StopAndDisposeRenderer();
        base.OnFormClosed(e);
    }

    private void MainForm_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
            e.Effect = DragDropEffects.Copy;
    }

    private void MainForm_DragDrop(object sender, DragEventArgs e)
    {
        string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
        foreach (string file in files)
#if !DEBUG
            try
            {
#endif
            AddArchiveEditor(file, recalculateMatrices: false);
#if !DEBUG
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error opening file: " + ex.Message);
            }
#endif
        Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);
    }

    private void MainForm_Shown(object sender, EventArgs e)
    {
        foreach (Form form in Application.OpenForms)
        {
            if (form.GetType() == typeof(CreateGameCubeBanner))
            {
                form.BringToFront();
                form.Focus();
            }
        }
    }

    private void ConfigureMenuToolTips()
    {
        var toolTipProperty = typeof(ToolStrip)
            .GetProperty("ToolTip", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?? throw new InvalidOperationException("Unable to access the menu tooltip.");
        var handleProperty = typeof(ToolTip)
            .GetProperty("Handle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?? throw new InvalidOperationException("Unable to initialize the menu tooltip.");

        void ConfigureDropDowns(ToolStripItemCollection items)
        {
            foreach (ToolStripMenuItem menuItem in items.OfType<ToolStripMenuItem>())
            {
                if (!menuItem.HasDropDownItems)
                    continue;

                var dropDown = menuItem.DropDown;
                var toolTip = toolTipProperty.GetValue(dropDown) as ToolTip
                    ?? throw new InvalidOperationException("Unable to configure the menu tooltip.");
                if (handleProperty.GetValue(toolTip) is not IntPtr handle || handle == IntPtr.Zero)
                    throw new InvalidOperationException("Unable to initialize the menu tooltip window.");
                toolTip.AutoPopDelay = 20000;
                toolTip.InitialDelay = 200;
                toolTip.ReshowDelay = 100;
                ConfigureDropDowns(dropDown.Items);
            }
        }

        ConfigureDropDowns(menuStrip1.Items);
    }

    private void newEditorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        HandleAction(KeyboardAction.NewArchiveEditor);
    }

    private void openLevelToolStripMenuItem_Click(object sender, EventArgs e)
    {
        HandleAction(KeyboardAction.OpenLevel);
    }

    private void closeAllEditorsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (UnsavedChanges())
        {
            DialogResult result = MessageBox.Show("You appear to have unsaved changes in one of your Archive Editors. Do you wish to save them before closing?", "Warning", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

            if (result == DialogResult.Yes && !SaveAllChanges())
                return;
            else if (result == DialogResult.Cancel)
                return;
        }

        ArchiveEditor[] editorsToClose = ArchiveEditors.ToArray();

        // close all editors
        foreach (var editor in editorsToClose)
        {
            editor.CloseArchiveEditor();
        }

        closeAllEditorsToolStripMenuItem.Enabled = false;
        SetAllAssetTypesVisible();
    }

    private void projectNewToolStripMenuItem1_Click(object sender, EventArgs e)
    {
        if (UnsavedChanges())
        {
            DialogResult result = MessageBox.Show("You appear to have unsaved changes in one of your Archive Editors. Do you wish to save them before closing?", "Warning", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

            if (result == DialogResult.Yes && !SaveAllChanges())
                return;
            else if (result == DialogResult.Cancel)
                return;
        }

        // updates presence so that it doesn't get stuck on the previously focused window name
        DiscordRPCController.SetPresence(idling: true);

        currentProjectPath = null;
        ApplyProject(new ProjectJson());
        SetProjectToolStripStatusLabel();
        SetAllAssetTypesVisible();
    }

    private void projectOpenToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (UnsavedChanges())
        {
            DialogResult result = MessageBox.Show("You appear to have unsaved changes in one of your Archive Editors. Do you wish to save them before closing?", "Warning", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

            if (result == DialogResult.Yes && !SaveAllChanges())
                return;
            else if (result == DialogResult.Cancel)
                return;
        }

        // updates presence so that it doesn't get stuck on the previously focused window name
        DiscordRPCController.SetPresence(idling: true);

        OpenFileDialog openFile = new OpenFileDialog()
        { Filter = "JSON files|*.json" };

        if (openFile.ShowDialog() == DialogResult.OK)
            ApplyProject(openFile.FileName, projectShowEditorsWhenLoadingToolStripMenuItem.Checked);
    }

    private void projectSaveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(currentProjectPath))
            SaveProject();
        else
            projectSaveAsToolStripMenuItem_Click(null, null);
    }

    private void projectSaveAsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SaveFileDialog saveFile = new SaveFileDialog()
        { Filter = "JSON files|*.json" };

        if (saveFile.ShowDialog() == DialogResult.OK)
            SaveProject(saveFile.FileName);
    }

    private void updateReferencesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        updateReferencesToolStripMenuItem.Checked = !updateReferencesToolStripMenuItem.Checked;
        ArchiveEditor.UpdateReferencesOnCopy = updateReferencesToolStripMenuItem.Checked;
    }

    private void createBackupWhenSavingToolStripMenuItem_Click(object sender, EventArgs e)
    {
        bool? value = sender == alwaysCreateBackupToolStripMenuItem ? true :
            sender == neverCreateBackupToolStripMenuItem ? false : null;
        SetCreateBackupWhenSaving(value);
    }

    private void replaceAssetsOnPasteToolStripMenuItem_Click(object sender, EventArgs e)
    {
        bool? value = sender == alwaysReplaceAssetsOnPasteToolStripMenuItem ? true :
            sender == neverReplaceAssetsOnPasteToolStripMenuItem ? false : null;
        SetReplaceAssetsOnPaste(value);
    }

    private void useLegacyAssetTypeFormatToolStripMenuItem_Click(object sender, EventArgs e)
    {
        useLegacyAssetTypeFormatToolStripMenuItem.Checked = !useLegacyAssetTypeFormatToolStripMenuItem.Checked;
        AssetTypeContainer.LegacyAssetNameFormat = useLegacyAssetTypeFormatToolStripMenuItem.Checked;
        SetupAssetVisibilityButtons();
        UpdateToolbarVisibilityButtons();
        foreach (var ae in ArchiveEditors)
            ae.PopulateAssetListAndComboBox();
    }

    private void useLegacyAssetIDFormatToolStripMenuItem_Click(object sender, EventArgs e)
    {
        useLegacyAssetIDFormatToolStripMenuItem.Checked = !useLegacyAssetIDFormatToolStripMenuItem.Checked;
        HexUIntTypeConverter.Legacy = useLegacyAssetIDFormatToolStripMenuItem.Checked;
    }

    private void persistentAssetNameRepositoryToolStripMenuItem_Click(object sender, EventArgs e)
    {
        persistentAssetNameRepositoryToolStripMenuItem.Checked = !persistentAssetNameRepositoryToolStripMenuItem.Checked;
        Program.NameRepository.Persistent = persistentAssetNameRepositoryToolStripMenuItem.Checked;
        if (!Program.NameRepository.Persistent)
            Program.NameRepository.Reset();
    }

    private void clearStaleAssetNamesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.NameRepository.Reset();
    }

    private void defaultToAllAssetsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        defaultToAllAssetsToolStripMenuItem.Checked = !defaultToAllAssetsToolStripMenuItem.Checked;
        ArchiveEditor.AlwaysListAllAssets = defaultToAllAssetsToolStripMenuItem.Checked;
    }

    private void dockTargetArchiveEditorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        dockTargetArchiveEditorToolStripMenuItem.Checked = !dockTargetArchiveEditorToolStripMenuItem.Checked;
        AutoDockArchiveEditors = dockTargetArchiveEditorToolStripMenuItem.Checked;

        RefreshAssetListDock();
    }

    private void dockNewAssetEditorsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        dockNewAssetEditorsToolStripMenuItem.Checked = !dockNewAssetEditorsToolStripMenuItem.Checked;
        Program.EditorManager.AutoDockAssetEditors = dockNewAssetEditorsToolStripMenuItem.Checked;
    }

    private void openDockedEditorOnSelectionToolStripMenuItem_Click(object sender, EventArgs e)
    {
        openDockedEditorOnSelectionToolStripMenuItem.Checked = !openDockedEditorOnSelectionToolStripMenuItem.Checked;
        Program.EditorManager.AutoDockSelectedAssetEditors = openDockedEditorOnSelectionToolStripMenuItem.Checked;
    }

    private void enableAssetToolButtonsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        enableAssetToolButtonsToolStripMenuItem.Checked = !enableAssetToolButtonsToolStripMenuItem.Checked;
        InternalEditor.EnableAssetToolButtons = enableAssetToolButtonsToolStripMenuItem.Checked;
    }

    private void translucentToolStripMenuItem_Click(object sender, EventArgs e)
    {
        translucentToolStripMenuItem.Checked = !translucentToolStripMenuItem.Checked;
        TranslucentWhenOutOfFocus = translucentToolStripMenuItem.Checked;

        foreach (var ae in ArchiveEditors)
        {
            ae.Opacity = (TranslucentWhenOutOfFocus && !ae.OwnedForms.Any() && !ae.Focused) ? 0.5f : 1f;
        }
        Program.EditorManager.SetAllOpacity(TranslucentWhenOutOfFocus);
    }

    private void rotationGizmoLocalAxisToolStripMenuItem_Click(object sender, EventArgs e)
    {
        rotationGizmoLocalAxisToolStripMenuItem.Checked = !rotationGizmoLocalAxisToolStripMenuItem.Checked;
        gizmoManager.RotationGizmoLocalAxis = rotationGizmoLocalAxisToolStripMenuItem.Checked;
    }

    private void templatesPersistentShiniesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        templatesPersistentShiniesToolStripMenuItem.Checked = !templatesPersistentShiniesToolStripMenuItem.Checked;
        AssetPKUP.persistentShinies = templatesPersistentShiniesToolStripMenuItem.Checked;
    }

    private void templatesChainPointMVPTsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        templatesChainPointMVPTsToolStripMenuItem.Checked = !templatesChainPointMVPTsToolStripMenuItem.Checked;
        AssetMVPT.chainPointMVPTs = templatesChainPointMVPTsToolStripMenuItem.Checked;
    }

    private void manageUserTemplatesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!Program.UserTemplateManager.Visible)
            Program.UserTemplateManager.Show(this);
        Program.UserTemplateManager.Activate();
    }

    private void templateCaseToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SetTemplateCase((TemplateNameCase)((ToolStripMenuItem)sender).Tag);
    }

    public void checkForUpdatesDailyToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.AboutBox.SetCheckForUpdatesOnStartup(checkForUpdatesDailyToolStripMenuItem.Checked);
    }

    public void discordRichPresenceToolStripMenuItem_Click(object sender, EventArgs e)
    {
        discordRichPresenceToolStripMenuItem.Checked = !discordRichPresenceToolStripMenuItem.Checked;
        DiscordRPCController.ToggleDiscordRichPresence(discordRichPresenceToolStripMenuItem.Checked);
    }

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
        autoShowDropDowns = false;
        if (assetViewToolStripMenuItems != null)
            foreach (var item in assetViewToolStripMenuItems)
                if (!item.Checked)
                    item.PerformClick();
        autoShowDropDowns = true;
        ShowDropDowns();
    }

    private void disableAllToolStripMenuItem_Click(object sender, EventArgs e)
    {
        autoShowDropDowns = false;
        if (assetViewToolStripMenuItems != null)
            foreach (var item in assetViewToolStripMenuItems)
                if (item.Checked)
                    item.PerformClick();
        autoShowDropDowns = true;
        ShowDropDowns();
    }

    private void viewConfigToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (Program.ViewConfig.WindowState == FormWindowState.Minimized)
            Program.ViewConfig.WindowState = FormWindowState.Normal;

        if (!Program.ViewConfig.Visible)
            Program.ViewConfig.Show(this);
        Program.ViewConfig.Activate();
    }

    private void refreshTexturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        RefreshTexturesAndModels();
    }

    private void uIModeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        uIModeToolStripMenuItem.Checked = !uIModeToolStripMenuItem.Checked;
        renderer.isDrawingUI = uIModeToolStripMenuItem.Checked;
        SetUiAssetsVisibility(renderer.isDrawingUI);
        renderer.Camera.Reset();
        mouseMode = false;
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

    private void resetColorsToolStripMenuItem_Click(object sender, EventArgs e)
    {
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

    private void backfaceCullingToolStripMenuItem_Click(object sender, EventArgs e)
    {
        backfaceCullingToolStripMenuItem.Checked = !backfaceCullingToolStripMenuItem.Checked;
        renderer.device.SetNormalCullMode(backfaceCullingToolStripMenuItem.Checked ? SharpDX.Direct3D11.CullMode.None : SharpDX.Direct3D11.CullMode.Back);
    }

    private void wireframeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        wireframeToolStripMenuItem.Checked = !wireframeToolStripMenuItem.Checked;
        renderer.device.SetNormalFillMode(wireframeToolStripMenuItem.Checked ? SharpDX.Direct3D11.FillMode.Wireframe : SharpDX.Direct3D11.FillMode.Solid);
        toolStripButtonWireframe.Checked = wireframeToolStripMenuItem.Checked;
    }

    private void lowerQualityGraphicsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (renderer == null || renderer.IsDisposed || renderer.IsDeviceLost || renderer.device == null)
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
        if (renderer == null || renderer.IsDisposed || renderer.IsDeviceLost || renderer.device == null)
            return;

        renderer.device.VSync = !renderer.device.VSync;
        vSyncToolStripMenuItem.Checked = renderer.device.VSync;
    }

    private void texturesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        renderer.device.RenderTextures = texturesToolStripMenuItem.Checked;
    }

    private void vertexColorsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        renderer.RenderVertexColors = vertexColorsToolStripMenuItem.Checked;
    }

    private void lightKitToolStripMenuItem_Click(object sender, EventArgs e)
    {
        AssetLKIT.DontRender = !lightKitToolStripMenuItem.Checked;
    }

    private void fogToolStripMenuItem_Click(object sender, EventArgs e)
    {
        AssetFOG.DontRender = !fogToolStripMenuItem.Checked;
        if (AssetFOG.DontRender)
            renderer.Camera.FarPlane = SharpCamera.DEFAULT_FAR_PLANE;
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
        AssetMODL.renderBasedOnLodt = useLODTForRenderingToolStripMenuItem.Checked;
    }

    private void UsePIPTForRenderingToolStripMenuItem_Click(object sender, EventArgs e)
    {
        usePIPTForRenderingToolStripMenuItem.Checked = !usePIPTForRenderingToolStripMenuItem.Checked;
        AssetMODL.renderBasedOnPipt = usePIPTForRenderingToolStripMenuItem.Checked;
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

    private void saveAllOpenHIPsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SaveAllChanges();
    }

    private void launchGameToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var ae = ArchiveEditors.FirstOrDefault(ae => ae.archive?.LevelName.Length == 4 && ae.archive?.LevelName is not ("boot" or "font" or "plat"));
        try
        {
            if (ae == null)
                throw new Exception("No Archive Editor containing a stage found.");
            RemoteControl.RunGame(ae.archive.Game, ae.archive.Platform, ae.GetCurrentFilePath());
        }
        catch (Exception ex)
        {
            MessageBox.Show("Failed to run game:\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void buildAndRunPS2ISOToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.BuildISO ??= new BuildISO();
        if (!Program.BuildISO.Visible)
            Program.BuildISO.Show(this);
    }

    private void createGameCubeBannerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var bannerCreator = new CreateGameCubeBanner();
        bannerCreator.Show(this);
    }

    private void scriptEditorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        new ScriptEditorForm().Show(this);
    }

    private void stopSoundToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SoundUtility_vgmstream.StopSound();
    }

    private void exportSceneToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Assimp.ExportFormatDescription format = null;

        string textureExtension = null;
        while (format == null)
        {
            bool ok;
            (ok, format, textureExtension) = Models.ChooseTarget.GetTarget();

            if (!ok)
            {
                format = null;
                break;
            }

            if (format == null || textureExtension == null)
                MessageBox.Show("Unsupported format for exporting scene");
        }

        if (format != null)
            using (FolderBrowserDialog a = new FolderBrowserDialog())
                if (a.ShowDialog() == DialogResult.OK)
                {
                    Program.Renderer.Assets.ExportScene(a.SelectedPath, format, textureExtension, out string[] textureNames);

                    if (MessageBox.Show("Do you also wish to export textures?", "Export Textures", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    {
                        RenderWareFile.ReadFileMethods.treatStuffAsByteArray = false;
                        TextureConverter.ExportTexturesAsPng(
                            ArchiveEditors.Where(ae => ae.archive != null).Select(ae => ae.archive),
                            textureNames, a.SelectedPath);
                    }
                }
    }

    private void archiveComparerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var comparer = new ArchiveComparerForm(Program.ArchiveManager);
        comparer.ShowDialog();
    }

    private async void CheckForUpdatesNowToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (isCheckingForUpdates)
            return;

        isCheckingForUpdates = true;
        try
        {
            await AutomaticUpdater.CheckForUpdatesNowAsync(this, formClosingCts.Token);
        }
        finally
        {
            isCheckingForUpdates = false;
        }
    }

    private async void downloadOrUpdateEditorFilesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (isCheckingForUpdates)
            return;

        isCheckingForUpdates = true;
        try
        {
            var result = await AutomaticUpdater.CheckForUpdatesOnEditorFilesAsync(true, formClosingCts.Token);
            if (IsDisposed || Disposing || formClosingCts.IsCancellationRequested)
                return;

            switch (result)
            {
                case UpdateStatus.AlreadyUpToDate:
                    MessageBox.Show("Editor files are already up to date.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    break;
                case UpdateStatus.Error:
                    MessageBox.Show("Failed to download or update editor files.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    break;
            }
        }
        finally
        {
            isCheckingForUpdates = false;
        }
    }

    private async void downloadVgmstreamToolStripMenuItem_Click(object sender, EventArgs e)
    {
        downloadVgmstreamToolStripMenuItem.Enabled = false;
        using var runner = new IndustrialPark.Async.AsyncOperationRunner();
        using var progressBar = new ProgressBar("Downloading vgmstream", cancellable: true);
        progressBar.CancelRequested += (_, _) => runner.Cancel();
        progressBar.ReportProgress(IndustrialPark.Async.OperationProgress.Indeterminate("Downloading vgmstream..."));
        progressBar.Show(this);

        try
        {
            await runner.RunAsync(
                async (p, ct) => await SoundUtility_vgmstream.DownloadVgmstreamAsync(p, ct).ConfigureAwait(false),
                progressBar.CreateProgress(),
                progressBar.CancellationToken);

            if (!IsDisposed)
                MessageBox.Show("Downloaded vgmstream successfully.", "vgmstream", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                MessageBox.Show($"Failed to download vgmstream:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (!progressBar.IsDisposed)
                progressBar.Close();
            if (!IsDisposed)
                downloadVgmstreamToolStripMenuItem.Enabled = true;
        }
    }

    private void ensureAssociationsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (DialogResult.OK == MessageBox.Show(
            "Will set Industrial Park as default application for HIP, HOP and BNR (GameCube banner) file formats on registry.",
            "Associate HIP/HOP files",
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Information))
            FileAssociations.FileAssociations.EnsureAssociationsSet();
    }

    private void setDolphinPathToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var openFile = new OpenFileDialog()
        {
            Filter = "Executables|*.exe",
            Title = "Please select your Dolphin executable or a shortcut"
        };

        if (openFile.ShowDialog() == DialogResult.OK)
        {
            RemoteControl.DolphinPath = openFile.FileName;
            MessageBox.Show($"Dolphin path set successfully:\n{RemoteControl.DolphinPath}", "Dolphin path set", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void viewControlsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (Program.ViewControls.WindowState == FormWindowState.Minimized)
            Program.ViewControls.WindowState = FormWindowState.Normal;

        if (!Program.ViewControls.Visible)
            Program.ViewControls.Show(this);
        Program.ViewControls.Activate();
    }

    private void aboutToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!Program.AboutBox.Visible)
            Program.AboutBox.Show(this);
        Program.AboutBox.Activate();
    }

    private void viewLogToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!loggerBox.Visible)
            loggerBox.Show(this);
        loggerBox.Activate();
    }

    private void viewUndoBufferToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (undoBox == null)
        {
            undoBox = new ScrollableMessageBox("Undo Buffer", Program.UndoBuffer.ToString(), true);
            Program.UndoBuffer.Changed += () => undoBox.richTextBox1.Text = Program.UndoBuffer.ToString();
        }
        if (!undoBox.Visible)
            undoBox.Show(this);
        undoBox.Activate();
        undoBox.richTextBox1.Text = Program.UndoBuffer.ToString();
    }

    private void assetIDGeneratorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.AssetIDGenerator ??= new AssetIDGenerator();
        if (!Program.AssetIDGenerator.Visible)
            Program.AssetIDGenerator.Show(this);
    }

    private async void soakToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var openFolder = new FolderBrowserDialog() { Multiselect = true };
        if (openFolder.ShowDialog() != DialogResult.OK)
            return;

        string[] selectedPaths = openFolder.SelectedPaths;
        soakToolStripMenuItem.Enabled = false;
        using var progressBar = new ProgressBar("Soaking archives...");
        progressBar.Show(this);

        var progress = new Progress<ArchiveSoakProgress>(report =>
        {
            if (progressBar.IsDisposed)
                return;

            if (report.Completed == 0)
            {
                if (report.Total > 0)
                    progressBar.SetProgressBar(0, report.Total, 1);
            }
            else if (report.Total > 0)
            {
                progressBar.PerformStep(report.Message);
            }
        });

        Func<GameVersion?> selectGame = () => (GameVersion?)Invoke(ChooseGame.GetGame);
        Func<Platform?> selectPlatform = () => (Platform?)Invoke(ChoosePlatformDialog.GetPlatform);

        try
        {
            string result = await Task.Run(() => ArchiveSoak.Run(progress, selectedPaths, selectGame, selectPlatform, formClosingCts.Token));
            if (!progressBar.IsDisposed)
                progressBar.Close();
            if (!IsDisposed && !Disposing && !formClosingCts.IsCancellationRequested)
                new ScrollableMessageBox("Soak Results", result).Show(this);
        }
        finally
        {
            if (!progressBar.IsDisposed)
                progressBar.Close();
            if (!IsDisposed && !Disposing)
                soakToolStripMenuItem.Enabled = true;
        }
    }

    private void toolStripStatusLabel1_Click(object sender, EventArgs e)
    {
        viewConfigToolStripMenuItem.PerformClick();
    }

    private void positionToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SetGizmoMode(GizmoMode.Position);
    }

    private void rotationToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SetGizmoMode(GizmoMode.Rotation);
    }

    private void scaleToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SetGizmoMode(GizmoMode.Scale);
    }

    private void positionLocalToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SetGizmoMode(GizmoMode.PositionLocal);
    }

    private void noneToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SetGizmoMode(GizmoMode.None);
    }

    private void userTemplateToolStripMenuItem_Click(object sender, EventArgs e)
    {
        UpdateUserTemplateComboBox();
    }

    private void toolStripComboBoxUserTemplate_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (toolStripComboBoxUserTemplate.SelectedIndex != -1)
        {
            UnselectTemplateButtons();
            CurrentAssetTemplate = AssetTemplate.User_Template;
            CurrentUserTemplate = toolStripComboBoxUserTemplate.SelectedItem.ToString();
            toolStripStatusLabelTemplate.Text = $"Template: {toolStripComboBoxUserTemplate.SelectedItem} (User)";
        }
    }

    private void contextUndoToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.UndoBuffer.Undo();
    }

    private void contextRedoToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.UndoBuffer.Redo();
    }

    private void hideToolStripMenuItem_Click(object sender, EventArgs e)
    {
        HandleAction(KeyboardAction.HideSelectedAssets);
    }

    private void copyToolStripMenuItem_Click(object sender, EventArgs e)
    {
        HandleAction(KeyboardAction.Copy);
    }

    private void pasteToolStripMenuItem_Click(object sender, EventArgs e)
    {
        HandleAction(KeyboardAction.Paste);
    }

    private void contextEditToolStripMenuItem_Click(object sender, EventArgs e)
    {
        HandleAction(KeyboardAction.OpenInternalEditors);
    }

    private void removeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        HandleAction(KeyboardAction.Delete);
    }

    private void connectMarkersToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (markerConnector.SetupConnectMarkers())
        {
            if (!markerConnector.Visible)
                markerConnector.Show(this);
            markerConnector.Activate();
        }
        else
        {
            MessageBox.Show("You must have exactly 2 markers selected to use Connect Markers.");
            markerConnector.Hide();
        }
    }

    public void UpdateTitleBar()
    {
        if (IsDisposed)
            return;

        char startOfArchiveList = '[';
        char endOfArchiveList = ']';
        char archiveDelimiter = ',';
        char unsavedChanges = '*';

        StringBuilder builder = new StringBuilder();

        if (ArchiveEditors.Count > 0)
        {
            builder.Append(startOfArchiveList);
            for (int i = 0; i < ArchiveEditors.Count; i++)
            {
                builder.Append(Path.GetFileName(ArchiveEditors[i].GetCurrentFilePath()));

                // Unsaved changes
                if (ArchiveEditors[i].UnsavedChanges)
                    builder.Append(unsavedChanges);

                // Separator
                if (i < ArchiveEditors.Count - 1)
                    builder.Append(archiveDelimiter + " ");
            }
            builder.Append(endOfArchiveList);
            builder.Append(" - ");
        }

        // Program name and version
        builder.Append("Industrial Park ");
        builder.Append(new IPversion().version);

#if DEBUG
        builder.Append(" (Debug)");
#endif

        // Prevents a crash if form is updated from a different thread.
        if (InvokeRequired)
        {
            Action<string> updateTitleSafe = (string s) => Text = s;
            Invoke(updateTitleSafe, builder.ToString());
        }
        else
        {
            Text = builder.ToString();
        }
    }

    private void StatusBarTimer_Tick(object sender, EventArgs e)
    {
        if (IsDisposed || Disposing || WindowState == FormWindowState.Minimized || renderer == null || renderer.sharpFPS == null)
            return;

        if (renderer.IsDeviceLost)
        {
            SetToolStripStatusLabel(RenderLoopPolicy.GetDeviceLossStatusMessage(renderer.DeviceLossReason));
            return;
        }

        if (renderer.isDrawingUI)
        {
            if (!hasUiCursorPosition)
                return;

            var snapshot = new StatusBarSnapshot(true, uiCursorX, uiCursorY, 0f, 0f, 0f, 0f, renderer.sharpFPS.FPS);
            if (lastStatusBarSnapshot == snapshot)
                return;

            lastStatusBarSnapshot = snapshot;
            SetToolStripStatusLabel(string.Format("Position: [{0:0.0000}, {1:0.0000}] FPS: {2:0.0000}", uiCursorX, uiCursorY, renderer.sharpFPS.FPS));
        }
        else
        {
            var pos = renderer.Camera.Position;
            var snapshot = new StatusBarSnapshot(false, pos.X, pos.Y, pos.Z, renderer.Camera.Yaw, renderer.Camera.Pitch, renderer.Camera.Roll, renderer.sharpFPS.FPS);
            if (lastStatusBarSnapshot == snapshot)
                return;

            lastStatusBarSnapshot = snapshot;
            SetToolStripStatusLabel($"{renderer.Camera} | FPS: {renderer.sharpFPS.FPS}");
        }
    }

    public void SetToolStripStatusLabel(string Text)
    {
        if (toolStripStatusLabelMain.Text != Text)
            toolStripStatusLabelMain.Text = Text;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr Handle;
        public uint Message;
        public UIntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public Point Point;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(out NativeMessage message, IntPtr handle, uint filterMin, uint filterMax, uint removeFlags);

    private static bool IsApplicationIdle() =>
        !PeekMessage(out _, IntPtr.Zero, 0, 0, 0);

    private void StartRenderer()
    {
        if (rendererStarted || IsDisposed || renderer == null || renderer.IsDisposed)
            return;

        rendererStarted = true;
        renderer.DeviceLost += OnRendererDeviceLost;
        Application.Idle += OnApplicationIdle;
        ScheduleRenderWakeup(1);
    }

    private void StopRenderer()
    {
        renderWakeupTimer?.Stop();

        if (!rendererStarted)
            return;

        rendererStarted = false;
        Application.Idle -= OnApplicationIdle;
        if (renderer != null)
            renderer.DeviceLost -= OnRendererDeviceLost;
    }

    private void StopAndDisposeRenderer()
    {
        StopRenderer();
        renderer?.Dispose();
    }

    private void ScheduleRenderWakeup(int delayMs)
    {
        if (!rendererStarted || IsDisposed || Disposing || renderWakeupTimer == null)
            return;

        int clampedDelay = Math.Max(1, delayMs);
        if (renderWakeupTimer.Interval != clampedDelay)
            renderWakeupTimer.Interval = clampedDelay;
        if (!renderWakeupTimer.Enabled)
            renderWakeupTimer.Start();
    }

    private void RenderWakeupTimer_Tick(object sender, EventArgs e)
    {
        // Processing WM_TIMER ends with WinForms raising Application.Idle once the queue empties.
        renderWakeupTimer?.Stop();
    }

    private void OnApplicationIdle(object sender, EventArgs e)
    {
        if (!rendererStarted || isRenderingFrame || IsDisposed || Disposing ||
            renderPanel == null || renderPanel.IsDisposed || renderer == null || renderer.IsDisposed)
            return;

        renderWakeupTimer?.Stop();
        isRenderingFrame = true;
        try
        {
            while (rendererStarted && !IsDisposed && !Disposing && !renderPanel.IsDisposed && IsApplicationIdle())
            {
                int? nextDelayMs = renderer.StepFrame(renderPanel);
                if (nextDelayMs == null)
                    return;

                if (nextDelayMs.Value > 0)
                {
                    ScheduleRenderWakeup(nextDelayMs.Value);
                    return;
                }
            }
        }
        finally
        {
            isRenderingFrame = false;
        }
    }

    private void OnRendererDeviceLost(DxgiDeviceLossKind reason)
    {
        renderWakeupTimer?.Stop();
        lastStatusBarSnapshot = null;

        if (IsDisposed || Disposing)
            return;

        SetToolStripStatusLabel(RenderLoopPolicy.GetDeviceLossStatusMessage(reason));

        if (deviceLossNoticeShown)
            return;

        deviceLossNoticeShown = true;
        MessageBox.Show(
            RenderLoopPolicy.GetDeviceLossNoticeMessage(reason),
            "3D Device Lost",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }

    private void ApplyIPSettings(IPSettings settings)
    {
        SystemColorMode = settings.ColorMode;
        SetCreateBackupWhenSaving(settings.CreateBackupWhenSaving);
        SetReplaceAssetsOnPaste(settings.ReplaceAssetsOnPaste);

        projectAutoSaveOnClosingToolStripMenuItem.Checked = settings.AutosaveOnClose;
        projetcAutoLoadOnStartupToolStripMenuItem.Checked = settings.AutoloadOnStartup;

        checkForUpdatesDailyToolStripMenuItem.Checked = settings.CheckForUpdatesOnStartup;
        AutomaticUpdater.LastCheckedForUpdate = settings.LastCheckedForUpdate;

        drawOnlyFirstMINFReferenceToolStripMenuItem.Checked = settings.drawOnlyFirstMinf;
        AssetMINF.drawOnlyFirst = settings.drawOnlyFirstMinf;

        useLODTForRenderingToolStripMenuItem.Checked = settings.renderBasedOnLodt;
        AssetMODL.renderBasedOnLodt = settings.renderBasedOnLodt;

        usePIPTForRenderingToolStripMenuItem.Checked = settings.renderBasedOnPipt;
        AssetMODL.renderBasedOnPipt = settings.renderBasedOnPipt;

        allMovePointsArePointsToolStripMenuItem.Checked = settings.drawMvptsAsPoints;
        AssetMVPT.DrawAllAsPoints = settings.drawMvptsAsPoints;

        hideInvisibleGeometryToolStripMenuItem.Checked = settings.dontDrawInvisible;
        RenderWareModelFile.dontDrawInvisible = settings.dontDrawInvisible;

        SetToolbarVisible(settings.showToolbar);
        if (settings.toolbarAssetTypes != null)
            SetToolbarAssetTypes(ParseToolbarAssetTypes(settings.toolbarAssetTypes));

        templatesPersistentShiniesToolStripMenuItem.Checked = settings.persistentShinies;
        AssetPKUP.persistentShinies = settings.persistentShinies;
        SetTemplateCase(settings.TemplateCase);

        useLegacyAssetIDFormatToolStripMenuItem.Checked = settings.LegacyAssetIDFormat;
        HexUIntTypeConverter.Legacy = settings.LegacyAssetIDFormat;

        useLegacyAssetTypeFormatToolStripMenuItem.Checked = settings.LegacyAssetTypeFormat;
        AssetTypeContainer.LegacyAssetNameFormat = settings.LegacyAssetTypeFormat;

        discordRichPresenceToolStripMenuItem.Checked = settings.discordRichPresence;
        DiscordRPCController.ToggleDiscordRichPresence(discordRichPresenceToolStripMenuItem.Checked);

        ArchiveEditor.AlwaysListAllAssets = settings.AlwaysListAllAssets;
        defaultToAllAssetsToolStripMenuItem.Checked = settings.AlwaysListAllAssets;

        gizmoManager.RotationGizmoLocalAxis = settings.RotationGizmoLocalAxis;
        rotationGizmoLocalAxisToolStripMenuItem.Checked = settings.RotationGizmoLocalAxis;

        enableAssetToolButtonsToolStripMenuItem.Checked = settings.EnableAssetToolButtons;
        InternalEditor.EnableAssetToolButtons = settings.EnableAssetToolButtons;

        AutoDockArchiveEditors = settings.AutoDockArchiveEditor;
        dockTargetArchiveEditorToolStripMenuItem.Checked = ShowToolbar && AutoDockArchiveEditors;

        dockNewAssetEditorsToolStripMenuItem.Checked = settings.AutoDockAssetEditors;
        Program.EditorManager.AutoDockAssetEditors = settings.AutoDockAssetEditors;

        openDockedEditorOnSelectionToolStripMenuItem.Checked = settings.AutoDockSelectedAssetEditors;
        Program.EditorManager.AutoDockSelectedAssetEditors = settings.AutoDockSelectedAssetEditors;

        gizmoConesToolStripMenuItem.Checked = settings.GizmoCones;
        GizmoBase.UseCones = settings.GizmoCones;

        wireframeWidgetsToolStripMenuItem.Checked = settings.WireframeWidgets;
        renderer.WireframeWidgets = settings.WireframeWidgets;

        fogToolStripMenuItem.Checked = settings.fog;
        AssetFOG.DontRender = !settings.fog;

        renderer.colors = settings.Colors;

        dockLeftSizeInit = settings.dockLeftSize;
        dockRightSizeInit = settings.dockRightSize;

        BuildISO.PCSX2Path = settings.pcsx2Path;
        BuildISO.recentGameDirPaths = settings.recentBuildIsoGamePaths;
        RemoteControl.DolphinPath = settings.DolphinPath;

        renderer.Camera.Speed = settings.Speed > 0 ? settings.Speed : SharpCamera.DEFAULT_SPEED;
        renderer.Camera.SpeedRot = settings.SpeedRot > 0 ? settings.SpeedRot : SharpCamera.DEFAULT_SPEED_ROT;

        bool showEditorsWhenLoadingProject = settings.showEditorsWhenLoadingProject;
        projectShowEditorsWhenLoadingToolStripMenuItem.Checked = showEditorsWhenLoadingProject;

        setFlyCursor(settings.flyModeCursor);
        TranslucentWhenOutOfFocus = settings.translucentEditor;
        translucentToolStripMenuItem.Checked = TranslucentWhenOutOfFocus;

        Program.NameRepository.Persistent = settings.PersistentNameRepository;
        persistentAssetNameRepositoryToolStripMenuItem.Checked = Program.NameRepository.Persistent;
        Program.NameRepository.Load();

        var keybinds = settings.UserKeyBindings;
        if (keybinds == null || keybinds.Count == 0)
            keybinds = [.. IpModernBindings];
        foreach (var kb in keybinds)
            SetKeyBind(kb.Action, kb.Binding, false);

        if (settings.recentArchivePaths != null)
            foreach (string filepath in settings.recentArchivePaths)
                SetRecentOpenedArchives(filepath);

        string[] args = Environment.GetCommandLineArgs();
        if (args.Length > 1)
        {
            if (Path.GetExtension(args[1]).ToLower() == ".hip" || Path.GetExtension(args[1]).ToLower() == ".hop")
            {
                AddArchiveEditor(args[1]);
                SetProjectToolStripStatusLabel();
                return;
            }
            if (Path.GetExtension(args[1]).ToLower() == GameCubeBanner.DEFAULT_FILE_EXTENSION)
            {
                CreateGameCubeBanner b = new CreateGameCubeBanner(args[1]);
                b.Show(this);
                return;
            }
        }

        if (settings.AutoloadOnStartup && !string.IsNullOrEmpty(settings.LastProjectPath) && File.Exists(settings.LastProjectPath))
            ApplyProject(settings.LastProjectPath, showEditorsWhenLoadingProject);
    }

    private IPSettings SettingsFromCurrentInstance() => new IPSettings
    {
        ShowAboutOnStartup = Program.AboutBox.ShowOnStartup,
        AutosaveOnClose = projectAutoSaveOnClosingToolStripMenuItem.Checked,
        AutoloadOnStartup = projetcAutoLoadOnStartupToolStripMenuItem.Checked,
        LastProjectPath = currentProjectPath,
        CreateBackupWhenSaving = ArchiveEditor.CreateBackupWhenSaving,
        ReplaceAssetsOnPaste = ArchiveEditor.ReplaceAssetsOnPaste,
        CheckForUpdatesOnStartup = checkForUpdatesDailyToolStripMenuItem.Checked,
        LastCheckedForUpdate = AutomaticUpdater.LastCheckedForUpdate,
        drawOnlyFirstMinf = AssetMINF.drawOnlyFirst,
        renderBasedOnLodt = AssetMODL.renderBasedOnLodt,
        renderBasedOnPipt = AssetMODL.renderBasedOnPipt,
        drawMvptsAsPoints = AssetMVPT.DrawAllAsPoints,
        discordRichPresence = discordRichPresenceToolStripMenuItem.Checked,
        dontDrawInvisible = RenderWareModelFile.dontDrawInvisible,
        showToolbar = showToolbarToolStripMenuItem.Checked,
        toolbarAssetTypes = toolbarAssetTypes.Select(t => t.ToString()).ToArray(),
        persistentShinies = AssetPKUP.persistentShinies,
        TemplateCase = AssetFactory.TemplateCase,
        LegacyAssetIDFormat = HexUIntTypeConverter.Legacy,
        LegacyAssetTypeFormat = AssetTypeContainer.LegacyAssetNameFormat,
        pcsx2Path = BuildISO.PCSX2Path,
        recentBuildIsoGamePaths = BuildISO.recentGameDirPaths,
        recentArchivePaths = recentArchivesToolStripMenuItem.DropDownItems.Cast<ToolStripMenuItem>().Select(x => x.Text).ToArray(),
        flyModeCursor = (int)flyModeCursor,
        translucentEditor = TranslucentWhenOutOfFocus,
        showEditorsWhenLoadingProject = projectShowEditorsWhenLoadingToolStripMenuItem.Checked,
        ColorMode = SystemColorMode,
        AlwaysListAllAssets = ArchiveEditor.AlwaysListAllAssets,
        RotationGizmoLocalAxis = gizmoManager.RotationGizmoLocalAxis,
        EnableAssetToolButtons = InternalEditor.EnableAssetToolButtons,
        AutoDockArchiveEditor = AutoDockArchiveEditors,
        AutoDockAssetEditors = Program.EditorManager.AutoDockAssetEditors,
        AutoDockSelectedAssetEditors = Program.EditorManager.AutoDockSelectedAssetEditors,
        GizmoCones = GizmoBase.UseCones,
        WireframeWidgets = renderer.WireframeWidgets,
        dockLeftSize = dockLeftSizeSave,
        dockRightSize = dockRightSizeSave,
        Speed = renderer.Camera.Speed,
        SpeedRot = renderer.Camera.SpeedRot,
        fog = !AssetFOG.DontRender,
        DolphinPath = RemoteControl.DolphinPath,
        Colors = renderer.colors,
        UserKeyBindings = _keybindRegistry.GetUserBindings(),
        PersistentNameRepository = Program.NameRepository.Persistent,
    };

    internal void SetCheckForUpdatesOnStartup(bool value)
    {
        if (checkForUpdatesDailyToolStripMenuItem.Checked != value)
            checkForUpdatesDailyToolStripMenuItem.Checked = value;
    }

    private void SetCreateBackupWhenSaving(bool? value)
    {
        ArchiveEditor.CreateBackupWhenSaving = value;
        alwaysCreateBackupToolStripMenuItem.Checked = value == true;
        neverCreateBackupToolStripMenuItem.Checked = value == false;
        askCreateBackupToolStripMenuItem.Checked = !value.HasValue;
    }

    private void SetReplaceAssetsOnPaste(bool? value)
    {
        ArchiveEditor.ReplaceAssetsOnPaste = value;
        alwaysReplaceAssetsOnPasteToolStripMenuItem.Checked = value == true;
        neverReplaceAssetsOnPasteToolStripMenuItem.Checked = value == false;
        askReplaceAssetsOnPasteToolStripMenuItem.Checked = !value.HasValue;
    }

    private void SaveProject(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = PathToDefaultProject;
        currentProjectPath = fileName;
        SaveProject();
    }

    private void SaveProject()
    {
        File.WriteAllText(currentProjectPath, JsonConvert.SerializeObject(FromCurrentInstance(), Formatting.Indented));
        SetProjectToolStripStatusLabel();
    }

    public ProjectJson FromCurrentInstance()
    {
        List<string> hips = new List<string>();
        List<Platform?> platforms = new List<Platform?>();
        List<uint> hiddenAssets = new List<uint>();

        foreach (ArchiveEditor ae in ArchiveEditors)
            if (ae.archive != null && !string.IsNullOrEmpty(ae.GetCurrentFilePath()))
            {
                hips.Add(ae.GetCurrentFilePath());
                platforms.Add(ae.archive.Platform);
                hiddenAssets.AddRange(ae.archive.Assets.Where(a => a.isInvisible).Select(a => a.assetID));
            }

        var dontRender = new Dictionary<string, bool>();
        foreach (var assetKind in assetViewTypes.Keys)
        {
            var type = assetViewTypes[assetKind];
            var prop = type.GetField("dontRender");
            dontRender[LegacyAssetNameTable.GetLegacyName(assetKind)] = (bool)prop.GetValue(null);
        }

        return new ProjectJson()
        {
            hipPaths = hips,
            scoobyPlatforms = platforms,
            CamPos = renderer.Camera.Position,
            Yaw = renderer.Camera.Yaw,
            Pitch = renderer.Camera.Pitch,
            FieldOfView = renderer.Camera.FieldOfView,
            FarPlane = renderer.Camera.FarPlane,
            BackgroundColor = Program.Renderer.backgroundColor,
            Colors = renderer.colors,
            hiddenAssets = hiddenAssets,
            isDrawingUI = renderer.isDrawingUI,
            Grid = gizmoManager.Grid,
            dontRender = dontRender,
        };
    }

    private void ApplyProject(string projectPath, bool showEditors = true)
    {
        currentProjectPath = projectPath;
        SetProjectToolStripStatusLabel();
        ApplyProject(JsonConvert.DeserializeObject<ProjectJson>(File.ReadAllText(projectPath)), showEditors);
    }

    private void ApplyProject(ProjectJson project, bool showEditors = true)
    {
        if (project.version != ProjectJson.getCurrentVersion)
            MessageBox.Show("You are trying to open a project file made with a different version of Industrial Park. The program will attempt to load the project, but there is a chance it will not load properly.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        Program.TextureManager.ClearTextures();

        List<ArchiveEditor> archiveEditors = [.. this.ArchiveEditors];
        foreach (ArchiveEditor ae in archiveEditors)
            ae.CloseArchiveEditor();

        for (int i = 0; i < project.hipPaths.Count; i++)
            if (project.hipPaths[i] == "Empty")
                continue;
            else
            {
                if (File.Exists(project.hipPaths[i]))
                    AddArchiveEditor(project.hipPaths[i], project.scoobyPlatforms[i], showEditors, false);
                else
                {
                    MessageBox.Show("Error opening " + project.hipPaths[i] + ": file not found",
                        "File not Found",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }

        Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);

        if (project.hiddenAssets.Count != 0)
            foreach (var ae in archiveEditors)
                ae.HideAssets(project.hiddenAssets);

        renderer.Camera.SetPosition(project.CamPos);
        renderer.Camera.Yaw = project.Yaw;
        renderer.Camera.Pitch = project.Pitch;
        renderer.Camera.FieldOfView = project.FieldOfView;
        renderer.Camera.FarPlane = project.FarPlane;
        gizmoManager.Grid = project.Grid;

        renderer.backgroundColor = project.BackgroundColor;

        renderer.colors = project.Colors;

        uIModeToolStripMenuItem.Checked = project.isDrawingUI;
        renderer.isDrawingUI = project.isDrawingUI;

        if (assetViewToolStripMenuItems != null)
            for (int i = 0; i < assetViewToolStripMenuItems.Length; i++)
            {
                AssetKind kind = (AssetKind)assetViewToolStripMenuItems[i].Tag;
                var legacyKey = LegacyAssetNameTable.GetLegacyName(kind);
                var canonicalKey = LegacyAssetNameTable.GetCanonicalName(kind);
                bool value = project.dontRender.TryGetValue(legacyKey, out bool v) ? v
                    : project.dontRender.TryGetValue(canonicalKey, out v) ? v
                    : true;
                assetViewToolStripMenuItems[i].Checked = !value;
                assetViewTypes[kind].GetField("dontRender").SetValue(null, value);
            }

        UpdateToolbarVisibilityButtons();
    }

    private void SetProjectToolStripStatusLabel()
    {
        lastProjectStatusLabelWidth = toolStripStatusLabelProject.Width;
        StatusPathText.Set(toolStripStatusLabelProject, "Project: ", currentProjectPath);
    }

    public ArchiveEditor AddArchiveEditor(string filePath = null, Platform? scoobyPlatform = null, bool show = true, bool recalculateMatrices = true)
    {
        var ae = new ArchiveEditor(filePath, scoobyPlatform);
        ArchiveEditors.Add(ae);
        Program.ArchiveManager.NotifyAssetReferencesChanged();
        gizmoManager.RefreshSelectedAssets();

        ToolStripMenuItem tempMenuItem = new ToolStripMenuItem(Path.GetFileName(ae.GetCurrentFilePath()));
        tempMenuItem.Click += new EventHandler((object sender, EventArgs e) =>
        {
            Program.ArchiveManager.ShowArchiveEditor(ae, this);
        });
        archiveEditorToolStripMenuItem.DropDownItems.Add(tempMenuItem);

        ae.ChangesMade += UpdateTitleBar;
        ae.SubscribeToSelectionChanged(UpdateSelectedAssetStatusBarItem);
        ae.SubscribeToSelectionChanged(gizmoManager.RefreshSelectedAssets);
        ae.EditorUpdate += EditorUpdate;
        ae.ToolbarStateChanged += ArchiveEditor_ToolbarStateChanged;
        if (filePath != null)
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

        return ae;
    }

    public void EditorUpdate()
    {
        closeAllEditorsToolStripMenuItem.Enabled = ArchiveEditors.Count > 0;
        Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);
        SetupAssetVisibilityButtons();
    }

    public void SetToolStripItemName(ArchiveEditor sender, string newName)
    {
        archiveEditorToolStripMenuItem.DropDownItems[ArchiveEditors.IndexOf(sender) + 5].Text = newName;
        UpdateToolbarArchives();
    }

    public void SetRecentOpenedArchives(string filepath)
    {
        if (!recentArchivesToolStripMenuItem.DropDownItems.Cast<ToolStripMenuItem>().Any(x => x.Text == filepath))
        {
            ToolStripMenuItem item = new ToolStripMenuItem(filepath);
            item.Click += (s, e) =>
            {
                recentArchivesToolStripMenuItem.DropDownItems.Remove(item);
                if (File.Exists(filepath))
                {
                    recentArchivesToolStripMenuItem.DropDownItems.Add(item);
                    AddArchiveEditor(filepath);
                }
                else
                    MessageBox.Show("File does not exist", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            recentArchivesToolStripMenuItem.DropDownItems.Add(item);
        }
        while (recentArchivesToolStripMenuItem.DropDownItems.Count > 15)
            recentArchivesToolStripMenuItem.DropDownItems.RemoveAt(0);
    }

    public void CloseArchiveEditor(ArchiveEditor sender)
    {
        sender.ChangesMade -= UpdateTitleBar;
        sender.EditorUpdate -= EditorUpdate;
        sender.ToolbarStateChanged -= ArchiveEditor_ToolbarStateChanged;
        sender.UnsubscribeFromSelectionChanged(UpdateSelectedAssetStatusBarItem);
        sender.UnsubscribeFromSelectionChanged(gizmoManager.RefreshSelectedAssets);

        int index = ArchiveEditors.IndexOf(sender);
        if (index >= 0)
        {
            int menuItemIndex = index + 5;
            if (menuItemIndex < archiveEditorToolStripMenuItem.DropDownItems.Count)
            {
                var menuItem = archiveEditorToolStripMenuItem.DropDownItems[menuItemIndex];
                archiveEditorToolStripMenuItem.DropDownItems.RemoveAt(menuItemIndex);
                menuItem.Dispose();
            }
            ArchiveEditors.RemoveAt(index);
        }

        UpdateSelectedAssetStatusBarItem();
        gizmoManager.RefreshSelectedAssets();
        UpdateToolbarArchives();
        EditorUpdate();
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

    private bool SaveAllChanges()
    {
        foreach (var ae in ArchiveEditors)
            if (ae.UnsavedChanges && !ae.Save())
                return false;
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

    private SharpDX.Rectangle ViewRectangle => new SharpDX.Rectangle(
        renderPanel.ClientRectangle.X,
        renderPanel.ClientRectangle.Y,
        renderPanel.ClientRectangle.Width,
        renderPanel.ClientRectangle.Height);

    /// <summary>
    /// Updates the status bar to show the number of selected assets.
    /// </summary>
    private void UpdateSelectedAssetStatusBarItem()
    {
        toolStripStatusLabelNumSelected.Text = $"{Program.ArchiveManager.GetNumberOfSelectedAssets()} selected";
    }

    private bool autoShowDropDowns = true;

    private void ShowDropDowns()
    {
        UpdateToolbarVisibilityButtons();

        if (autoShowDropDowns)
            BeginInvoke(() =>
            {
                displayToolStripMenuItem.ShowDropDown();
                assetTypesToolStripMenuItem.ShowDropDown();
            });
    }

    public void SetupAssetVisibilityButtons()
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

        var assetTypes = new HashSet<AssetKind>();
        foreach (var ae in ArchiveEditors.Where(ae => ae.archive is not null))
            foreach (var assetType in ae.archive.AssetTypes)
                assetTypes.Add(assetType);

        assetViewToolStripMenuItems = GetAssetViewToolStripMenuItems(assetTypes);
        assetTypesToolStripMenuItem.DropDownItems.AddRange(assetViewToolStripMenuItems);
    }

    private static Dictionary<AssetKind, Type> assetViewTypes = new Dictionary<AssetKind, Type>
    {
        { AssetType.JSP, typeof(AssetJSP) },
        { AssetType.BSP, typeof(AssetJSP) },
        { AssetType.Button, typeof(AssetBUTN) },
        { AssetType.Boulder, typeof(AssetBOUL) },
        { AssetType.Camera, typeof(AssetCAM) },
        { AssetType.DestructibleObject, typeof(AssetDSTR) },
        { AssetType.DashTrack, typeof(AssetDTRK) },
        { AssetType.ElectricArcGenerator, typeof(AssetEGEN) },
        { AssetType.GrassMesh, typeof(AssetGRSM) },
        { AssetType.Hangable, typeof(AssetHANG) },
        { AssetType.Light, typeof(AssetLITE) },
        { AssetType.Marker, typeof(AssetMRKR) },
        { AssetType.MovePoint, typeof(AssetMVPT) },
        { AssetType.NavigationMesh, typeof(AssetNGMS) },
        { AssetType.NPC, typeof(AssetNPC) },
        { AssetType.Pendulum, typeof(AssetPEND) },
        { AssetType.Pickup, typeof(AssetPKUP) },
        { AssetType.Platform, typeof(AssetPLAT) },
        { AssetType.Player, typeof(AssetPLYR) },
        { AssetType.SoundFX, typeof(AssetSFX) },
        { AssetType.SoundEffect, typeof(AssetSDFX) },
        { AssetType.SimpleObject, typeof(AssetSIMP) },
        { EvilHopExtensions.AssetTypeTrack, typeof(AssetSIMP) },
        { AssetType.Spline, typeof(AssetSPLN) },
        { AssetType.Trigger, typeof(AssetTRIG) },
        { AssetType.UI, typeof(AssetUI) },
        { AssetType.UIFont, typeof(AssetUIFT) },
        { AssetType.Villain, typeof(AssetVIL) },
        { AssetType.Volume, typeof(AssetVOLU) },

        { DynamicKind.CameraPreset, typeof(DynaCameraPreset) },
        { DynamicKind.EffectLight, typeof(DynaEffectLight) },
        { DynamicKind.ContextObjectSpringboard, typeof(DynaCObjectSpringBoard) },
        { DynamicKind.EffectScreenWarp, typeof(DynaEffectScreenWarp) },
        { DynamicKind.FlameEmitter, typeof(DynaGObjectFlameEmitter) },
        { DynamicKind.EffectFlamethrower, typeof(DynaEffectFlamethrower) },
        { DynamicKind.IncrediblesIcon, typeof(DynaIncrediblesIcon) },
        { DynamicKind.INPickup, typeof(DynaGObjectInPickup) },
        { DynamicKind.InterestPointer, typeof(DynaInterestPointer) },
        { DynamicKind.NPCCoverPoint, typeof(DynaNPCCoverpoint) },
        { DynamicKind.HUDCompassObject, typeof(DynaHudCompassObject) },
        { DynamicKind.EffectLightning, typeof(DynaEffectLightning) },
        { DynamicKind.EffectParticleGenerator, typeof(DynaEffectParticleGenerator) },
        { DynamicKind.Pointer, typeof(DynaPointer) },
        { DynamicKind.Ring, typeof(DynaGObjectRing) },
        { DynamicKind.EffectRumbleSphericalEmitter, typeof(DynaEffectRumbleSphere) },
        { DynamicKind.EffectSmokeEmitter, typeof(DynaEffectSmokeEmitter) },
        { DynamicKind.EffectSparkEmitter, typeof(DynaEffectSparkEmitter) },
        { DynamicKind.Teleport, typeof(DynaGObjectTeleport) },
        { DynamicKind.Vent, typeof(DynaGObjectVent) },

        { DynamicKind.EnemySBBucketOTron, typeof(DynaEnemyBucketOTron) },
        { DynamicKind.EnemySBCastNCrew, typeof(DynaEnemyCastNCrew) },
        { DynamicKind.EnemySBCritter, typeof(DynaEnemyCritter) },
        { DynamicKind.EnemySBDennis, typeof(DynaEnemyDennis) },
        { DynamicKind.EnemySBFrogFish, typeof(DynaEnemyFrogFish) },
        { DynamicKind.EnemySBMindy, typeof(DynaEnemyMindy) },
        { DynamicKind.EnemySBNeptune, typeof(DynaEnemyNeptune) },
        { DynamicKind.EnemySBStandard, typeof(DynaEnemyStandard) },
        { DynamicKind.EnemySBSupplyCrate, typeof(DynaEnemySupplyCrate) },
        { DynamicKind.EnemySBTurret, typeof(DynaEnemyTurret) },
        { DynamicKind.TrainCar, typeof(DynaGObjectTrainCar) },

        { DynamicKind.EnemyIN2Bomber, typeof(DynaEnemyIN2Bomber) },
        { DynamicKind.EnemyIN2BossUnderminerDrill, typeof(DynaEnemyIN2BossUnderminerDrill) },
        { DynamicKind.EnemyIN2BossUnderminerUM, typeof(DynaEnemyIN2BossUnderminerUM) },
        { DynamicKind.EnemyIN2Chicken, typeof(DynaEnemyIN2Chicken) },
        { DynamicKind.EnemyIN2Driller, typeof(DynaEnemyIN2Driller) },
        { DynamicKind.EnemyIN2Enforcer, typeof(DynaEnemyIN2Enforcer) },
        { DynamicKind.EnemyIN2Humanoid, typeof(DynaEnemyIN2Humanoid) },
        { DynamicKind.Unknown3, typeof(DynaEnemyIN2Rat) },
        { DynamicKind.EnemyIN2RobotTank, typeof(DynaEnemyIN2RobotTank) },
        { DynamicKind.EnemyIN2Scientist, typeof(DynaEnemyIN2Scientist) },
        { DynamicKind.EnemyIN2Shooter, typeof(DynaEnemyIN2Shooter) },

        { DynamicKind.EnemyRATSLeftArm, typeof(DynaEnemyRATSLeftArm) },
        { DynamicKind.EnemyRATSRightArm, typeof(DynaEnemyRATSRightArm) },
        { DynamicKind.EnemyRATSSwarmBug, typeof(DynaEnemyRATSSwarmBug) },
        { DynamicKind.EnemyRATSSwarmOwl, typeof(DynaEnemyRATSSwarmOwl) },
        { DynamicKind.EnemyRATSThief, typeof(DynaEnemyRATSThief) },
        { DynamicKind.EnemyRATSWaiter, typeof(DynaEnemyRATSWaiter) },

        { DynamicKind.Unknown5, typeof(DynaEffectBossBrain) },
        { DynamicKind.FreezableObject, typeof(DynaGObjectFreezableObject) },
        { DynamicKind.InteractionSwitchLever, typeof(DynaInteractionSwitchLever) },
    };

    private ToolStripMenuItem[] assetViewToolStripMenuItems;

    private ToolStripMenuItem[] GetAssetViewToolStripMenuItems(IEnumerable<AssetKind> assetTypes)
    {
        var items = new List<ToolStripMenuItem>();
        var names = new Dictionary<AssetKind, string>();

        foreach (var assetType in assetTypes)
        {
            if (!assetViewTypes.ContainsKey(assetType))
                continue;

            var text = AssetTypeContainer.AssetTypeToString(assetType);
            if (assetType == new AssetKind(AssetType.Villain) && assetTypes.Contains(AssetType.Duplicator))
                text = $"{AssetTypeContainer.AssetTypeToString(AssetType.Villain)}/{AssetTypeContainer.AssetTypeToString(AssetType.Duplicator)}";

            names.Add(assetType, text);
        }

        foreach ((var key, var value) in names.OrderBy(f => f.Value))
        {
            var field = assetViewTypes[key].GetField("dontRender");
            var dontRender = (bool)field.GetValue(null);

            ToolStripMenuItem item = new ToolStripMenuItem(value)
            {
                Checked = !dontRender,
                CheckState = dontRender ? CheckState.Unchecked : CheckState.Checked,
                Tag = key
            };
            item.Click += (object sender, EventArgs e) =>
            {
                item.Checked = !item.Checked;
                field.SetValue(null, !item.Checked);
                ShowDropDowns();
            };
            items.Add(item);
        }

        return items.ToArray();
    }

    private void SetAllAssetTypesVisible()
    {
        foreach (var assetType in assetViewTypes.Values)
        {
            var field = assetType.GetField("dontRender");
            field.SetValue(null, false);
        }
        UpdateToolbarVisibilityButtons();
    }

    private void SetUiAssetsVisibility(bool value)
    {
        autoShowDropDowns = false;

        AssetUI.dontRender = !value;
        AssetUIFT.dontRender = !value;

        var clickThis = new AssetKind[] { AssetType.UI, AssetType.UIFont };
        if (assetViewToolStripMenuItems != null)
            foreach (var item in assetViewToolStripMenuItems)
                if (clickThis.Contains((AssetKind)item.Tag))
                    item.Checked = !(bool)assetViewTypes[(AssetKind)item.Tag].GetField("dontRender").GetValue(null);
                else if (item.Checked == value)
                    item.PerformClick();
        autoShowDropDowns = true;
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
            if (toolStripComboBoxUserTemplate.SelectedIndex == 0)
                toolStripComboBoxUserTemplate.SelectedIndex = toolStripComboBoxUserTemplate.Items.Count - 1;
            else
                toolStripComboBoxUserTemplate.SelectedIndex -= 1;
        }
        else
        {
            for (int i = 1; i < templateButtons.Count; i++)
            {
                if (templateButtons[i].Checked)
                {
                    templateButtons[i - 1].PerformClick();
                    return;
                }
            }
            templateButtons.Last().PerformClick();
        }
    }

    private void SelectNextTemplate()
    {
        if (CurrentAssetTemplate == AssetTemplate.User_Template)
        {
            if (toolStripComboBoxUserTemplate.SelectedIndex == toolStripComboBoxUserTemplate.Items.Count - 1)
                toolStripComboBoxUserTemplate.SelectedIndex = 0;
            else
                toolStripComboBoxUserTemplate.SelectedIndex += 1;
        }
        else
        {
            for (int i = 0; i < templateButtons.Count - 1; i++)
            {
                if (templateButtons[i].Checked)
                {
                    templateButtons[i + 1].PerformClick();
                    return;
                }
            }
            templateButtons[0].PerformClick();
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
        toolStripComboBoxUserTemplate.Items.Clear();

        foreach (string s in Directory.GetFiles(UserTemplateManager.UserTemplatesFolder))
        {
            toolStripComboBoxUserTemplate.Items.Add(Path.GetFileName(s));

            if (toolStripComboBoxUserTemplate.Size.Width < 8 * Path.GetFileName(s).Length)
                toolStripComboBoxUserTemplate.Size = new System.Drawing.Size(8 * Path.GetFileName(s).Length, toolStripComboBoxUserTemplate.Size.Height);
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

    public void UnhideAllAssets()
    {
        bool unhid = Program.ArchiveManager.UnhideAllAssets();
        if (!unhid)
        {
            autoShowDropDowns = false;
            if (assetViewToolStripMenuItems != null)
                foreach (var item in assetViewToolStripMenuItems)
                    if (!item.Checked)
                        item.PerformClick();
            autoShowDropDowns = true;
        }
    }

    private void setFlyCursor(int flyModeCursor)
    {
        this.flyModeCursor = (FlyModeCursor)flyModeCursor;

        // Updaate the toolstrip dropdown items
        foreach (ToolStripMenuItem item in cursorInFlyModeToolStripMenuItem.DropDownItems)
            item.Checked = Convert.ToInt32(item.Tag) == flyModeCursor;
    }

    private ScrollableMessageBox loggerBox;

    private void SetupLogger()
    {
        loggerBox = new ScrollableMessageBox("Log", "", true);
        Program.Logger.Subscribe((text, important) =>
        {
            loggerBox.richTextBox1.Text = text;
            if (important)
                viewLogToolStripMenuItem.PerformClick();
        });
    }
}