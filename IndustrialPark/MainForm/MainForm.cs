using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using IndustrialPark.Async;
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

public partial class MainForm : Form, IViewportHost
{
    public static string PathToUserFolder => Path.Combine(Application.StartupPath, "User");
    public static string PathToSettings => Path.Combine(PathToUserFolder, "ip_settings.json");
    public static string PathToDefaultProject => Path.Combine(PathToUserFolder, "default_project.json");

    private readonly IPSettings settings;
    private readonly IAssetVisibilityRegistry visibilityRegistry;
    private readonly ITextureProvider textureProvider;
    private readonly Func<IEnumerable<IArchiveSession>> archiveSessionsProvider;
    private readonly System.Windows.Forms.Timer statusBarTimer;
    private readonly System.Windows.Forms.Timer renderWakeupTimer;
    private readonly CancellationTokenSource formClosingCts = new();
    private readonly ArchiveIoCoordinator ioCoordinator;
    private readonly SettingsAndProjectCoordinator settingsAndProjectCoordinator = new();
    private StatusBarSnapshot? lastStatusBarSnapshot;
    private float uiCursorX;
    private float uiCursorY;
    private bool hasUiCursorPosition;
    private bool rendererStarted;
    private bool isRenderingFrame;
    private bool isCheckingForUpdates;
    private ToolStripStatusLabel toolStripStatusResetDeviceLink;
    private ToolStripMenuItem reset3DDeviceToolStripMenuItem;
    private ScrollableMessageBox undoBox;
    private Action undoBoxChangedHandler;
    private Logger.OutputHandler loggerOutputHandler;
    private string currentProjectPath;
    private int lastProjectStatusLabelWidth = -1;
    public SharpRenderer renderer { get; }
    public readonly GizmoManager gizmoManager;
    private List<ArchiveEditor> ArchiveEditors => Program.ArchiveManager.ArchiveEditors;
    private List<ToolStripMenuItem> templateButtons;
    public AssetTemplate CurrentAssetTemplate = AssetTemplate.Null;
    public string CurrentUserTemplate = "";
    public ConnectMarkers markerConnector;

    string IViewportHost.ResourcesFolder => Program.ResourcesFolder;
    void IViewportHost.ProcessKeyboardInput() => KeyboardController();
    void IViewportHost.RenderOverlays(SharpRenderer activeRenderer)
    {
        gizmoManager.RenderGizmos(activeRenderer);
        markerConnector.Draw(activeRenderer);
    }

    private readonly record struct StatusBarSnapshot(
        bool IsUiMode,
        float X,
        float Y,
        float Z,
        float Yaw,
        float Pitch,
        float Roll,
        int Fps);

    public MainForm(
        IPSettings settings,
        IAssetVisibilityRegistry visibilityRegistry = null,
        ITextureProvider textureProvider = null,
        Func<IEnumerable<IArchiveSession>> archiveSessionsProvider = null,
        Func<Control, IViewportHost, SharpRenderer> rendererFactory = null)
    {
        StartPosition = FormStartPosition.CenterScreen;
        this.settings = settings;
        this.visibilityRegistry = visibilityRegistry ?? LegacyAssetVisibilityRegistry.Instance;
        this.textureProvider = textureProvider ?? Program.TextureManager;
        this.archiveSessionsProvider = archiveSessionsProvider ?? (() => ArchiveEditors);
        _viewportInput = new ViewportInputController(new MainFormCursorHost(this));
        InitializeComponent();
        InitializeDeviceRecoveryUi();
        ioCoordinator = new ArchiveIoCoordinator(
            setUiInteractive: enabled =>
            {
                if (!IsDisposed)
                    Enabled = enabled;
            },
            createProgressSession: (title, cancellable) => new WinFormsProgressSession(this, title, cancellable));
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

        templateButtons = TemplateMenuBuilder.PopulateTemplateMenusAt(contextTemplatesToolStripMenuItem, TemplateToolStripItemClick, true);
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

        renderer = rendererFactory != null
            ? rendererFactory(renderPanel, this)
            : new SharpRenderer(renderPanel, this.textureProvider, this);
        Program.Renderer = renderer;

        gizmoManager = new GizmoManager(
            () => ArchiveEditors.SelectMany(ae => ae.SelectedAssets),
            renderContext: renderer,
            getArchiveSessions: this.archiveSessionsProvider);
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
        ioCoordinator.Cancel();
        ioCoordinator.Dispose();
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
        CleanupMainFormSubscriptionsAndWindows();
        StopAndDisposeRenderer();
        SoundUtility_vgmstream.Dispose();
        base.OnFormClosed(e);
    }

    internal void CleanupMainFormSubscriptionsAndWindows()
    {
        if (Program.UndoBuffer != null)
        {
            Program.UndoBuffer.Changed -= UpdateToolbarUndoButtons;
            if (undoBoxChangedHandler != null)
            {
                Program.UndoBuffer.Changed -= undoBoxChangedHandler;
                undoBoxChangedHandler = null;
            }
        }

        if (Program.Logger != null && loggerOutputHandler != null)
        {
            Program.Logger.Unsubscribe(loggerOutputHandler);
            loggerOutputHandler = null;
        }

        if (undoBox != null)
        {
            if (!undoBox.IsDisposed)
                undoBox.Dispose();
            undoBox = null;
        }

        if (loggerBox != null)
        {
            if (!loggerBox.IsDisposed)
                loggerBox.Dispose();
            loggerBox = null;
        }
    }

    private void MainForm_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
            e.Effect = DragDropEffects.Copy;
    }

    private async void MainForm_DragDrop(object sender, DragEventArgs e)
    {
        if (ioCoordinator.IsRunning)
            return;

        string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
        if (files == null || files.Length == 0)
            return;

        bool previousPause = Program.Renderer.Assets.PauseMatrixRecalculation;
        Program.Renderer.Assets.PauseMatrixRecalculation = true;
        try
        {
            foreach (string file in files)
            {
                if (IsDisposed)
                    return;
#if !DEBUG
                try
                {
#endif
                await AddArchiveEditorAsync(file, recalculateMatrices: false, cancellationToken: formClosingCts.Token);
#if !DEBUG
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Error opening file: " + ex.Message);
                }
#endif
            }
        }
        finally
        {
            Program.Renderer.Assets.PauseMatrixRecalculation = previousPause;
            if (!IsDisposed)
                Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);
        }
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
        MenuToolTipConfigurator.TryConfigureMenuToolTips(menuStrip1);
    }

    private void newEditorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        HandleAction(KeyboardAction.NewArchiveEditor);
    }

    private void openLevelToolStripMenuItem_Click(object sender, EventArgs e)
    {
        HandleAction(KeyboardAction.OpenLevel);
    }

    private async void closeAllEditorsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (UnsavedChanges())
        {
            DialogResult result = MessageBox.Show("You appear to have unsaved changes in one of your Archive Editors. Do you wish to save them before closing?", "Warning", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

            if (result == DialogResult.Yes && !await SaveAllChangesAsync())
                return;
            else if (result == DialogResult.Cancel)
                return;
        }

        if (IsDisposed)
            return;

        ArchiveEditor[] editorsToClose = ArchiveEditors.ToArray();

        // close all editors
        foreach (var editor in editorsToClose)
        {
            editor.CloseArchiveEditor();
        }

        closeAllEditorsToolStripMenuItem.Enabled = false;
        SetAllAssetTypesVisible();
    }

    private async void projectNewToolStripMenuItem1_Click(object sender, EventArgs e)
    {
        if (UnsavedChanges())
        {
            DialogResult result = MessageBox.Show("You appear to have unsaved changes in one of your Archive Editors. Do you wish to save them before closing?", "Warning", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

            if (result == DialogResult.Yes && !await SaveAllChangesAsync())
                return;
            else if (result == DialogResult.Cancel)
                return;
        }

        if (IsDisposed)
            return;

        // updates presence so that it doesn't get stuck on the previously focused window name
        DiscordRPCController.SetPresence(idling: true);

        currentProjectPath = null;
        await ApplyProjectAsync(new ProjectJson());
        if (!IsDisposed)
        {
            SetProjectToolStripStatusLabel();
            SetAllAssetTypesVisible();
        }
    }

    private async void projectOpenToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (UnsavedChanges())
        {
            DialogResult result = MessageBox.Show("You appear to have unsaved changes in one of your Archive Editors. Do you wish to save them before closing?", "Warning", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

            if (result == DialogResult.Yes && !await SaveAllChangesAsync())
                return;
            else if (result == DialogResult.Cancel)
                return;
        }

        if (IsDisposed)
            return;

        // updates presence so that it doesn't get stuck on the previously focused window name
        DiscordRPCController.SetPresence(idling: true);

        using OpenFileDialog openFile = new OpenFileDialog()
        { Filter = "JSON files|*.json" };

        if (openFile.ShowDialog(this) == DialogResult.OK)
            await ApplyProjectAsync(openFile.FileName, projectShowEditorsWhenLoadingToolStripMenuItem.Checked);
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
        using SaveFileDialog saveFile = new SaveFileDialog()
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
        renderer.Visibility.LightKitHidden = !lightKitToolStripMenuItem.Checked;
    }

    private void fogToolStripMenuItem_Click(object sender, EventArgs e)
    {
        renderer.Visibility.FogHidden = !fogToolStripMenuItem.Checked;
        if (renderer.Visibility.FogHidden)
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

    private async void saveAllOpenHIPsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await SaveAllChangesAsync();
    }

    private bool isLaunchingGame;

    private async void launchGameToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (isLaunchingGame || IsDisposed || Disposing)
            return;

        var ae = ArchiveEditors.FirstOrDefault(ae => ae.archive?.LevelName.Length == 4 && ae.archive?.LevelName is not ("boot" or "font" or "plat"));
        if (ae == null)
        {
            MessageBox.Show("Failed to run game:\nNo Archive Editor containing a stage found.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var game = ae.archive.Game;
        var platform = ae.archive.Platform;
        var filePath = ae.GetCurrentFilePath();

        isLaunchingGame = true;
        try
        {
            await Task.Run(() => RemoteControl.RunGameAsync(game, platform, filePath));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
                MessageBox.Show("Failed to run game:\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            isLaunchingGame = false;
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

    private async void exportSceneToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (ioCoordinator.IsRunning)
            return;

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

        if (format == null)
            return;

        using FolderBrowserDialog a = new FolderBrowserDialog();
        if (a.ShowDialog(this) != DialogResult.OK)
            return;

        string outputFolder = a.SelectedPath;
        ArchiveIoOutcome<SceneExportResult> sceneOutcome = await ioCoordinator.RunAsync(
            "Export Scene",
            (progress, ct) => Task.FromResult(
                Program.Renderer.Assets.ExportScene(outputFolder, format, textureExtension, progress, ct)),
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate("Exporting scene..."),
            cancellationToken: formClosingCts.Token);

        if (!sceneOutcome.Executed || sceneOutcome.Canceled || IsDisposed)
            return;

        if (sceneOutcome.Error != null)
        {
            MessageBox.Show($"Error exporting scene: {sceneOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (sceneOutcome.Result.Warnings.Count > 0)
            MessageBox.Show(string.Join("\n\n", sceneOutcome.Result.Warnings), "Export Scene Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        if (MessageBox.Show("Do you also wish to export textures?", "Export Textures", MessageBoxButtons.YesNo) == DialogResult.Yes)
        {
            var archivesSnapshot = ArchiveEditors.Where(ae => ae.archive != null).Select(ae => ae.archive).ToList();
            string[] textureNames = sceneOutcome.Result.TextureNames;

            ArchiveIoOutcome<bool> textureOutcome = await ioCoordinator.RunAsync(
                "Export Scene Textures",
                (progress, ct) =>
                {
                    RenderWareFile.ReadFileMethods.treatStuffAsByteArray = false;
                    TextureConverter.ExportTexturesAsPng(archivesSnapshot, textureNames, outputFolder, progress, ct);
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate("Exporting scene textures..."),
                cancellationToken: formClosingCts.Token);

            if (textureOutcome.Error != null && !IsDisposed)
                MessageBox.Show($"Error exporting textures: {textureOutcome.Error.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void archiveComparerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var comparer = new ArchiveComparerForm(Program.ArchiveManager);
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
        using var coordinator = WinFormsAsyncProgress.CreateCoordinator(
            this,
            setEnabled: enabled => downloadVgmstreamToolStripMenuItem.Enabled = enabled);

        await coordinator.RunAsync(
            "Downloading vgmstream",
            async (p, ct) => await SoundUtility_vgmstream.DownloadVgmstreamAsync(p, ct).ConfigureAwait(false),
            cancellable: true,
            initialProgress: IndustrialPark.Async.OperationProgress.Indeterminate("Downloading vgmstream..."),
            cancellationToken: formClosingCts.Token,
            onSuccess: () => MessageBox.Show("Downloaded vgmstream successfully.", "vgmstream", MessageBoxButtons.OK, MessageBoxIcon.Information),
            onError: ex => MessageBox.Show($"Failed to download vgmstream:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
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
        using var openFile = new OpenFileDialog()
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
        if (loggerBox == null || loggerBox.IsDisposed)
            return;

        if (!loggerBox.Visible)
            loggerBox.Show(this);
        loggerBox.Activate();
    }

    private void viewUndoBufferToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (undoBox == null || undoBox.IsDisposed)
        {
            undoBox = new ScrollableMessageBox("Undo Buffer", Program.UndoBuffer.ToString(), true);
            if (undoBoxChangedHandler != null)
                Program.UndoBuffer.Changed -= undoBoxChangedHandler;
            undoBoxChangedHandler = OnUndoBufferChanged;
            Program.UndoBuffer.Changed += undoBoxChangedHandler;
        }
        if (!undoBox.Visible)
            undoBox.Show(this);
        undoBox.Activate();
        undoBox.richTextBox1.Text = Program.UndoBuffer.ToString();
    }

    private void OnUndoBufferChanged()
    {
        if (IsDisposed || Disposing || undoBox == null || undoBox.IsDisposed)
            return;

        string text = Program.UndoBuffer.ToString();
        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(() =>
                {
                    if (!IsDisposed && !Disposing && undoBox != null && !undoBox.IsDisposed)
                        undoBox.richTextBox1.Text = text;
                });
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            return;
        }

        undoBox.richTextBox1.Text = text;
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
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
                MessageBox.Show($"Soak failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
            SetToolStripStatusLabel(RenderLoopPolicy.GetRecoveryStatusMessage(renderer.RecoveryState));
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
        renderer.RecoveryStateChanged += OnRendererRecoveryStateChanged;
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
        {
            renderer.DeviceLost -= OnRendererDeviceLost;
            renderer.RecoveryStateChanged -= OnRendererRecoveryStateChanged;
        }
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

    private void InitializeDeviceRecoveryUi()
    {
        toolStripStatusResetDeviceLink = new ToolStripStatusLabel("Reset 3D Device")
        {
            Name = "toolStripStatusResetDeviceLink",
            IsLink = true,
            Visible = false,
            ToolTipText = "Recreate the Direct3D 11 device and reload open archive resources.",
        };
        toolStripStatusResetDeviceLink.Click += (_, _) => Reset3DDevice();

        int mainLabelIndex = statusStrip1.Items.IndexOf(toolStripStatusLabelMain);
        if (mainLabelIndex >= 0)
            statusStrip1.Items.Insert(mainLabelIndex + 1, toolStripStatusResetDeviceLink);
        else
            statusStrip1.Items.Add(toolStripStatusResetDeviceLink);

        reset3DDeviceToolStripMenuItem = new ToolStripMenuItem("Reset 3D Device")
        {
            Name = "reset3DDeviceToolStripMenuItem",
            ToolTipText = "Recreate the Direct3D 11 device and reload textures and models from open archives.",
        };
        reset3DDeviceToolStripMenuItem.Click += (_, _) => Reset3DDevice();

        int refreshIndex = displayToolStripMenuItem.DropDownItems.IndexOf(refreshTexturesAndModelsToolStripMenuItem);
        if (refreshIndex >= 0)
            displayToolStripMenuItem.DropDownItems.Insert(refreshIndex + 1, reset3DDeviceToolStripMenuItem);
        else
            displayToolStripMenuItem.DropDownItems.Add(reset3DDeviceToolStripMenuItem);
    }

    private void Reset3DDevice()
    {
        if (IsDisposed || Disposing || renderer == null || renderer.IsDisposed)
            return;

        renderer.RequestManualDeviceReset();
        ScheduleRenderWakeup(1);
    }

    private void OnRendererDeviceLost(DxgiDeviceLossKind reason)
    {
        lastStatusBarSnapshot = null;

        if (IsDisposed || Disposing || renderer == null)
            return;

        var recoveryState = renderer.RecoveryState;
        SetToolStripStatusLabel(RenderLoopPolicy.GetRecoveryStatusMessage(recoveryState));

        if (recoveryState.NextRetryDelayMs is int retryDelayMs)
            ScheduleRenderWakeup(retryDelayMs);
    }

    private void OnRendererRecoveryStateChanged(DeviceRecoverySnapshot state)
    {
        lastStatusBarSnapshot = null;

        if (IsDisposed || Disposing)
            return;

        switch (state.State)
        {
            case DeviceRecoveryState.Active:
                if (toolStripStatusResetDeviceLink != null)
                    toolStripStatusResetDeviceLink.Visible = false;
                ScheduleRenderWakeup(1);
                break;

            case DeviceRecoveryState.Recovering:
                if (toolStripStatusResetDeviceLink != null)
                    toolStripStatusResetDeviceLink.Visible = false;
                SetToolStripStatusLabel(RenderLoopPolicy.GetRecoveryStatusMessage(state));
                if (state.NextRetryDelayMs is int retryDelayMs)
                    ScheduleRenderWakeup(retryDelayMs);
                break;

            case DeviceRecoveryState.RecoveryFailed:
                renderWakeupTimer?.Stop();
                SetToolStripStatusLabel(RenderLoopPolicy.GetRecoveryStatusMessage(state));
                if (toolStripStatusResetDeviceLink != null)
                    toolStripStatusResetDeviceLink.Visible = true;
                break;
        }
    }

    private void ApplyIPSettings(IPSettings settings)
    {
        settingsAndProjectCoordinator.ApplySettings(
            settings,
            new MainFormSettingsWorkspaceTarget(this),
            Environment.GetCommandLineArgs(),
            File.Exists,
            ApplyProject);
    }

    private IPSettings SettingsFromCurrentInstance() =>
        settingsAndProjectCoordinator.CaptureSettings(new MainFormSettingsWorkspaceTarget(this));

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

    public ProjectJson FromCurrentInstance() =>
        settingsAndProjectCoordinator.CaptureProject(new MainFormProjectWorkspaceTarget(this));

    private async Task ApplyProjectAsync(string projectPath, bool showEditors = true)
    {
        try
        {
            string json = await File.ReadAllTextAsync(projectPath, formClosingCts.Token);
            if (IsDisposed || Disposing || formClosingCts.IsCancellationRequested)
                return;

            ProjectJson project = JsonConvert.DeserializeObject<ProjectJson>(json);
            if (project == null)
                throw new InvalidDataException("Project file is empty or invalid.");

            currentProjectPath = projectPath;
            SetProjectToolStripStatusLabel();
            await ApplyProjectAsync(project, showEditors);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
                MessageBox.Show($"Failed to load project \"{projectPath}\": {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyProject(string projectPath, bool showEditors = true)
    {
        _ = ApplyProjectAsync(projectPath, showEditors);
    }

    private async Task ApplyProjectAsync(ProjectJson project, bool showEditors = true)
    {
        await settingsAndProjectCoordinator.ApplyProjectAsync(
            project,
            new MainFormProjectWorkspaceTarget(this),
            showEditors,
            File.Exists,
            formClosingCts.Token);
    }

    internal static void ApplyProjectHiddenAssets(IEnumerable<ArchiveEditor> editors, IReadOnlyCollection<uint> hiddenAssetIDs)
    {
        SettingsAndProjectCoordinator.ApplyHiddenAssets(editors, hiddenAssetIDs);
    }

    private sealed class MainFormSettingsWorkspaceTarget(MainForm form) : ISettingsWorkspaceTarget
    {
        public bool ShowAboutOnStartup => Program.AboutBox.ShowOnStartup;

        public bool AutosaveOnClose
        {
            get => form.projectAutoSaveOnClosingToolStripMenuItem.Checked;
            set => form.projectAutoSaveOnClosingToolStripMenuItem.Checked = value;
        }

        public bool AutoloadOnStartup
        {
            get => form.projetcAutoLoadOnStartupToolStripMenuItem.Checked;
            set => form.projetcAutoLoadOnStartupToolStripMenuItem.Checked = value;
        }

        public string CurrentProjectPath => form.currentProjectPath;

        public bool? CreateBackupWhenSaving
        {
            get => ArchiveEditor.CreateBackupWhenSaving;
            set => form.SetCreateBackupWhenSaving(value);
        }

        public bool? ReplaceAssetsOnPaste
        {
            get => ArchiveEditor.ReplaceAssetsOnPaste;
            set => form.SetReplaceAssetsOnPaste(value);
        }

        public bool CheckForUpdatesOnStartup
        {
            get => form.checkForUpdatesDailyToolStripMenuItem.Checked;
            set => form.checkForUpdatesDailyToolStripMenuItem.Checked = value;
        }

        public DateTime LastCheckedForUpdate
        {
            get => AutomaticUpdater.LastCheckedForUpdate;
            set => AutomaticUpdater.LastCheckedForUpdate = value;
        }

        public bool DrawOnlyFirstMinf
        {
            get => AssetMINF.drawOnlyFirst;
            set
            {
                form.drawOnlyFirstMINFReferenceToolStripMenuItem.Checked = value;
                AssetMINF.drawOnlyFirst = value;
            }
        }

        public bool RenderBasedOnLodt
        {
            get => form.renderer.SceneState.RenderBasedOnLodt;
            set
            {
                form.useLODTForRenderingToolStripMenuItem.Checked = value;
                form.renderer.SceneState.RenderBasedOnLodt = value;
            }
        }

        public bool RenderBasedOnPipt
        {
            get => form.renderer.SceneState.RenderBasedOnPipt;
            set
            {
                form.usePIPTForRenderingToolStripMenuItem.Checked = value;
                form.renderer.SceneState.RenderBasedOnPipt = value;
            }
        }

        public bool DrawMvptsAsPoints
        {
            get => AssetMVPT.DrawAllAsPoints;
            set
            {
                form.allMovePointsArePointsToolStripMenuItem.Checked = value;
                AssetMVPT.DrawAllAsPoints = value;
            }
        }

        public bool DontDrawInvisible
        {
            get => RenderWareModelFile.dontDrawInvisible;
            set
            {
                form.hideInvisibleGeometryToolStripMenuItem.Checked = value;
                RenderWareModelFile.dontDrawInvisible = value;
            }
        }

        public bool ShowToolbar
        {
            get => form.showToolbarToolStripMenuItem.Checked;
            set => form.SetToolbarVisible(value);
        }

        public string[] ToolbarAssetTypes => form.toolbarAssetTypes.Select(t => t.ToString()).ToArray();

        public void ApplyToolbarAssetTypes(string[] toolbarAssetTypes) =>
            form.SetToolbarAssetTypes(ParseToolbarAssetTypes(toolbarAssetTypes));

        public bool PersistentShinies
        {
            get => AssetPKUP.persistentShinies;
            set
            {
                form.templatesPersistentShiniesToolStripMenuItem.Checked = value;
                AssetPKUP.persistentShinies = value;
            }
        }

        public TemplateNameCase TemplateCase
        {
            get => AssetFactory.TemplateCase;
            set => form.SetTemplateCase(value);
        }

        public bool LegacyAssetIDFormat
        {
            get => HexUIntTypeConverter.Legacy;
            set
            {
                form.useLegacyAssetIDFormatToolStripMenuItem.Checked = value;
                HexUIntTypeConverter.Legacy = value;
            }
        }

        public bool LegacyAssetTypeFormat
        {
            get => AssetTypeContainer.LegacyAssetNameFormat;
            set
            {
                form.useLegacyAssetTypeFormatToolStripMenuItem.Checked = value;
                AssetTypeContainer.LegacyAssetNameFormat = value;
            }
        }

        public bool DiscordRichPresence
        {
            get => form.discordRichPresenceToolStripMenuItem.Checked;
            set
            {
                form.discordRichPresenceToolStripMenuItem.Checked = value;
                DiscordRPCController.ToggleDiscordRichPresence(value);
            }
        }

        public bool AlwaysListAllAssets
        {
            get => ArchiveEditor.AlwaysListAllAssets;
            set
            {
                ArchiveEditor.AlwaysListAllAssets = value;
                form.defaultToAllAssetsToolStripMenuItem.Checked = value;
            }
        }

        public bool RotationGizmoLocalAxis
        {
            get => form.gizmoManager.RotationGizmoLocalAxis;
            set
            {
                form.gizmoManager.RotationGizmoLocalAxis = value;
                form.rotationGizmoLocalAxisToolStripMenuItem.Checked = value;
            }
        }

        public bool EnableAssetToolButtons
        {
            get => InternalEditor.EnableAssetToolButtons;
            set
            {
                form.enableAssetToolButtonsToolStripMenuItem.Checked = value;
                InternalEditor.EnableAssetToolButtons = value;
            }
        }

        public bool AutoDockArchiveEditors
        {
            get => form.AutoDockArchiveEditors;
            set
            {
                form.AutoDockArchiveEditors = value;
                form.dockTargetArchiveEditorToolStripMenuItem.Checked = form.ShowToolbar && form.AutoDockArchiveEditors;
            }
        }

        public bool AutoDockAssetEditors
        {
            get => Program.EditorManager.AutoDockAssetEditors;
            set
            {
                form.dockNewAssetEditorsToolStripMenuItem.Checked = value;
                Program.EditorManager.AutoDockAssetEditors = value;
            }
        }

        public bool AutoDockSelectedAssetEditors
        {
            get => Program.EditorManager.AutoDockSelectedAssetEditors;
            set
            {
                form.openDockedEditorOnSelectionToolStripMenuItem.Checked = value;
                Program.EditorManager.AutoDockSelectedAssetEditors = value;
            }
        }

        public bool GizmoCones
        {
            get => GizmoBase.UseCones;
            set
            {
                form.gizmoConesToolStripMenuItem.Checked = value;
                GizmoBase.UseCones = value;
            }
        }

        public bool WireframeWidgets
        {
            get => form.renderer.WireframeWidgets;
            set
            {
                form.wireframeWidgetsToolStripMenuItem.Checked = value;
                form.renderer.WireframeWidgets = value;
            }
        }

        public bool Fog
        {
            get => !form.renderer.Visibility.FogHidden;
            set
            {
                form.fogToolStripMenuItem.Checked = value;
                form.renderer.Visibility.FogHidden = !value;
            }
        }

        public RendererColors Colors
        {
            get => form.renderer.colors;
            set => form.renderer.colors = value;
        }

        public int DockLeftSizeInit { set => form.dockLeftSizeInit = value; }
        public int DockRightSizeInit { set => form.dockRightSizeInit = value; }
        public int DockLeftSizeSave => form.dockLeftSizeSave;
        public int DockRightSizeSave => form.dockRightSizeSave;

        public string Pcsx2Path
        {
            get => BuildISO.PCSX2Path;
            set => BuildISO.PCSX2Path = value;
        }

        public string[] RecentBuildIsoGamePaths
        {
            get => BuildISO.recentGameDirPaths;
            set => BuildISO.recentGameDirPaths = value;
        }

        public string DolphinPath
        {
            get => RemoteControl.DolphinPath;
            set => RemoteControl.DolphinPath = value;
        }

        public float CameraSpeed
        {
            get => form.renderer.Camera.Speed;
            set => form.renderer.Camera.Speed = value;
        }

        public float CameraSpeedRot
        {
            get => form.renderer.Camera.SpeedRot;
            set => form.renderer.Camera.SpeedRot = value;
        }

        public bool ShowEditorsWhenLoadingProject
        {
            get => form.projectShowEditorsWhenLoadingToolStripMenuItem.Checked;
            set => form.projectShowEditorsWhenLoadingToolStripMenuItem.Checked = value;
        }

        public int FlyModeCursor
        {
            get => (int)form._viewportInput.FlyModeCursor;
            set => form.setFlyCursor(value);
        }

        public bool TranslucentWhenOutOfFocus
        {
            get => form.TranslucentWhenOutOfFocus;
            set
            {
                form.TranslucentWhenOutOfFocus = value;
                form.translucentToolStripMenuItem.Checked = form.TranslucentWhenOutOfFocus;
            }
        }

        public SystemColorMode ColorMode
        {
            get => form.SystemColorMode;
            set => form.SystemColorMode = value;
        }

        public bool PersistentNameRepository
        {
            get => Program.NameRepository.Persistent;
            set
            {
                Program.NameRepository.Persistent = value;
                form.persistentAssetNameRepositoryToolStripMenuItem.Checked = Program.NameRepository.Persistent;
            }
        }

        public void LoadNameRepository() => Program.NameRepository.Load();

        public IReadOnlyList<(KeyboardAction Action, KeyBinding Binding)> DefaultKeyBindings => IpModernBindings;

        public List<(KeyboardAction Action, KeyBinding Binding)> GetUserKeyBindings() => form._keybindRegistry.GetUserBindings();

        public void SetKeyBinding(KeyboardAction action, KeyBinding binding) => form.SetKeyBind(action, binding, false);

        public string[] RecentArchivePaths =>
            form.recentArchivesToolStripMenuItem.DropDownItems.Cast<ToolStripMenuItem>().Select(x => x.Text).ToArray();

        public void AddRecentArchivePath(string path) => form.SetRecentOpenedArchives(path);

        public void OpenStartupArchive(string archivePath)
        {
            form.AddArchiveEditor(archivePath);
            form.SetProjectToolStripStatusLabel();
        }

        public void OpenStartupBanner(string bannerPath)
        {
            CreateGameCubeBanner b = new CreateGameCubeBanner(bannerPath);
            b.Show(form);
        }
    }

    private sealed class MainFormProjectWorkspaceTarget(MainForm form) : IProjectWorkspaceTarget
    {
        public IEnumerable<IArchiveSession> OpenSessions => form.archiveSessionsProvider();
        public IAssetVisibilityRegistry VisibilityRegistry => form.visibilityRegistry;
        public bool IsDisposed => form.IsDisposed;

        public void ClearTextures() => Program.TextureManager.ClearTextures();

        public bool PauseMatrixRecalculation
        {
            get => Program.Renderer.Assets.PauseMatrixRecalculation;
            set => Program.Renderer.Assets.PauseMatrixRecalculation = value;
        }

        public void RecalculateAllMatrices() => Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);

        public Task OpenArchiveAsync(string path, Platform? scoobyPlatform, bool showEditors, CancellationToken cancellationToken) =>
            form.AddArchiveEditorAsync(path, scoobyPlatform, showEditors, recalculateMatrices: false, cancellationToken: cancellationToken);

        public void OnProjectVersionMismatch(int projectVersion, int currentVersion) =>
            MessageBox.Show(
                "You are trying to open a project file made with a different version of Industrial Park. The program will attempt to load the project, but there is a chance it will not load properly.",
                "Warning",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);

        public void OnArchiveFileNotFound(string path) =>
            MessageBox.Show(
                "Error opening " + path + ": file not found",
                "File not Found",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);

        public SharpDX.Vector3 CameraPosition
        {
            get => form.renderer.Camera.Position;
            set => form.renderer.Camera.SetPosition(value);
        }

        public float CameraYaw
        {
            get => form.renderer.Camera.Yaw;
            set => form.renderer.Camera.Yaw = value;
        }

        public float CameraPitch
        {
            get => form.renderer.Camera.Pitch;
            set => form.renderer.Camera.Pitch = value;
        }

        public float CameraFieldOfView
        {
            get => form.renderer.Camera.FieldOfView;
            set => form.renderer.Camera.FieldOfView = value;
        }

        public float CameraFarPlane
        {
            get => form.renderer.Camera.FarPlane;
            set => form.renderer.Camera.FarPlane = value;
        }

        public SharpDX.Color4 BackgroundColor
        {
            get => Program.Renderer.backgroundColor;
            set => form.renderer.backgroundColor = value;
        }

        public RendererColors Colors
        {
            get => form.renderer.colors;
            set => form.renderer.colors = value;
        }

        public SharpDX.Vector3 Grid
        {
            get => form.gizmoManager.Grid;
            set => form.gizmoManager.Grid = value;
        }

        public bool IsDrawingUI
        {
            get => form.renderer.isDrawingUI;
            set
            {
                form.uIModeToolStripMenuItem.Checked = value;
                form.renderer.isDrawingUI = value;
            }
        }

        public void SyncVisibilityUi()
        {
            if (form.assetViewToolStripMenuItems != null)
            {
                for (int i = 0; i < form.assetViewToolStripMenuItems.Length; i++)
                {
                    AssetKind kind = (AssetKind)form.assetViewToolStripMenuItems[i].Tag;
                    form.assetViewToolStripMenuItems[i].Checked = form.visibilityRegistry.IsVisible(kind);
                }
            }

            form.UpdateToolbarVisibilityButtons();
        }
    }

    private void SetProjectToolStripStatusLabel()
    {
        lastProjectStatusLabelWidth = toolStripStatusLabelProject.Width;
        StatusPathText.Set(toolStripStatusLabelProject, "Project: ", currentProjectPath);
    }

    public ArchiveEditor AddArchiveEditor(string filePath = null, Platform? scoobyPlatform = null, bool show = true, bool recalculateMatrices = true)
    {
        var ae = new ArchiveEditor(filePath, scoobyPlatform);
        RegisterArchiveEditor(ae, filePath != null, show, recalculateMatrices);
        return ae;
    }

    public async Task<ArchiveEditor> AddArchiveEditorAsync(
        string filePath = null,
        Platform? scoobyPlatform = null,
        bool show = true,
        bool recalculateMatrices = true,
        CancellationToken cancellationToken = default)
    {
        var ae = new ArchiveEditor(null, null);
        RegisterArchiveEditor(ae, hasFilePath: false, show: show, recalculateMatrices: false);

        if (!string.IsNullOrWhiteSpace(filePath))
        {
            await ae.OpenFileAsync(filePath, scoobyPlatform, notifyEditorUpdate: false, cancellationToken: cancellationToken);
            if (!IsDisposed)
            {
                UpdateTitleBar();
                SetupAssetVisibilityButtons();
                UpdateToolbarArchives();
            }
        }

        if (recalculateMatrices && !IsDisposed)
            Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);

        return ae;
    }

    private void RegisterArchiveEditor(ArchiveEditor ae, bool hasFilePath, bool show, bool recalculateMatrices)
    {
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

    public void EditorUpdate()
    {
        closeAllEditorsToolStripMenuItem.Enabled = ArchiveEditors.Count > 0;
        Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);
        SetupAssetVisibilityButtons();
    }

    public void SetToolStripItemName(ArchiveEditor sender, string newName)
    {
        int index = ArchiveEditors.IndexOf(sender);
        int menuItemIndex = index + 5;
        if (index >= 0 && menuItemIndex < archiveEditorToolStripMenuItem.DropDownItems.Count)
            archiveEditorToolStripMenuItem.DropDownItems[menuItemIndex].Text = newName;
        UpdateToolbarArchives();
    }

    public void SetRecentOpenedArchives(string filepath)
    {
        if (!recentArchivesToolStripMenuItem.DropDownItems.Cast<ToolStripMenuItem>().Any(x => x.Text == filepath))
        {
            ToolStripMenuItem item = new ToolStripMenuItem(filepath);
            item.Click += async (s, e) =>
            {
                recentArchivesToolStripMenuItem.DropDownItems.Remove(item);
                if (File.Exists(filepath))
                {
                    recentArchivesToolStripMenuItem.DropDownItems.Add(item);
                    try
                    {
                        await AddArchiveEditorAsync(filepath);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        if (!IsDisposed && !Disposing)
                            MessageBox.Show($"Unable to open archive \"{filepath}\": {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
                else
                {
                    MessageBox.Show("File does not exist", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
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

        Program.ArchiveManager?.OnArchiveEditorClosed(sender);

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

    private async Task<bool> SaveAllChangesAsync()
    {
        foreach (var ae in ArchiveEditors.ToList())
        {
            if (IsDisposed)
                return false;
            if (ae.UnsavedChanges && !await ae.SaveAsync(formClosingCts.Token))
                return false;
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
        foreach (var session in archiveSessionsProvider().Where(s => s.HasArchive))
            foreach (var assetType in session.AssetTypes)
                assetTypes.Add(assetType);

        assetViewToolStripMenuItems = GetAssetViewToolStripMenuItems(assetTypes);
        assetTypesToolStripMenuItem.DropDownItems.AddRange(assetViewToolStripMenuItems);
    }

    private ToolStripMenuItem[] assetViewToolStripMenuItems;

    private ToolStripMenuItem[] GetAssetViewToolStripMenuItems(IEnumerable<AssetKind> assetTypes)
    {
        var items = new List<ToolStripMenuItem>();
        var names = new Dictionary<AssetKind, string>();

        foreach (var assetType in assetTypes)
        {
            if (!visibilityRegistry.Contains(assetType))
                continue;

            var text = AssetTypeContainer.AssetTypeToString(assetType);
            if (assetType == new AssetKind(AssetType.Villain) && assetTypes.Contains(AssetType.Duplicator))
                text = $"{AssetTypeContainer.AssetTypeToString(AssetType.Villain)}/{AssetTypeContainer.AssetTypeToString(AssetType.Duplicator)}";

            names.Add(assetType, text);
        }

        foreach ((var key, var value) in names.OrderBy(f => f.Value))
        {
            var isHidden = visibilityRegistry.IsHidden(key);

            ToolStripMenuItem item = new ToolStripMenuItem(value)
            {
                Checked = !isHidden,
                CheckState = isHidden ? CheckState.Unchecked : CheckState.Checked,
                Tag = key
            };
            item.Click += (object sender, EventArgs e) =>
            {
                item.Checked = !item.Checked;
                visibilityRegistry.SetVisible(key, item.Checked);
                ShowDropDowns();
            };
            items.Add(item);
        }

        return items.ToArray();
    }

    private void SetAllAssetTypesVisible()
    {
        visibilityRegistry.SetAllVisible();
        UpdateToolbarVisibilityButtons();
    }

    private void SetUiAssetsVisibility(bool value)
    {
        autoShowDropDowns = false;

        visibilityRegistry.SetVisible(AssetType.UI, value);
        visibilityRegistry.SetVisible(AssetType.UIFont, value);

        var clickThis = new AssetKind[] { AssetType.UI, AssetType.UIFont };
        if (assetViewToolStripMenuItems != null)
            foreach (var item in assetViewToolStripMenuItems)
                if (clickThis.Contains((AssetKind)item.Tag))
                    item.Checked = visibilityRegistry.IsVisible((AssetKind)item.Tag);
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
            int count = toolStripComboBoxUserTemplate.Items.Count;
            if (count == 0)
                return;

            if (toolStripComboBoxUserTemplate.SelectedIndex <= 0)
                toolStripComboBoxUserTemplate.SelectedIndex = count - 1;
            else
                toolStripComboBoxUserTemplate.SelectedIndex -= 1;
        }
        else if (templateButtons != null && templateButtons.Count > 0)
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
            int count = toolStripComboBoxUserTemplate.Items.Count;
            if (count == 0)
                return;

            if (toolStripComboBoxUserTemplate.SelectedIndex < 0 || toolStripComboBoxUserTemplate.SelectedIndex >= count - 1)
                toolStripComboBoxUserTemplate.SelectedIndex = 0;
            else
                toolStripComboBoxUserTemplate.SelectedIndex += 1;
        }
        else if (templateButtons != null && templateButtons.Count > 0)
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
        toolStripComboBoxUserTemplate.BeginUpdate();
        try
        {
            toolStripComboBoxUserTemplate.Items.Clear();

            foreach (string s in Directory.GetFiles(UserTemplateManager.UserTemplatesFolder))
            {
                string fileName = Path.GetFileName(s);
                toolStripComboBoxUserTemplate.Items.Add(fileName);

                if (toolStripComboBoxUserTemplate.Size.Width < 8 * fileName.Length)
                    toolStripComboBoxUserTemplate.Size = new System.Drawing.Size(8 * fileName.Length, toolStripComboBoxUserTemplate.Size.Height);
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
        _viewportInput.SetFlyModeCursor((FlyModeCursor)flyModeCursor);

        // Updaate the toolstrip dropdown items
        foreach (ToolStripMenuItem item in cursorInFlyModeToolStripMenuItem.DropDownItems)
            item.Checked = Convert.ToInt32(item.Tag) == flyModeCursor;
    }

    private ScrollableMessageBox loggerBox;

    internal static void MarshalToUiThread(Control control, Action action)
    {
        if (control == null || action == null || control.IsDisposed || control.Disposing)
            return;

        if (control.InvokeRequired)
        {
            if (!control.IsHandleCreated)
                return;

            try
            {
                control.BeginInvoke(() =>
                {
                    if (!control.IsDisposed && !control.Disposing)
                        action();
                });
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            return;
        }

        action();
    }

    private void SetupLogger()
    {
        loggerBox = new ScrollableMessageBox("Log", "", true);
        loggerOutputHandler = (text, important) =>
        {
            MarshalToUiThread(this, () =>
            {
                if (loggerBox == null || loggerBox.IsDisposed)
                    return;

                loggerBox.richTextBox1.Text = text;
                if (important)
                    viewLogToolStripMenuItem.PerformClick();
            });
        };
        Program.Logger.Subscribe(loggerOutputHandler);
    }
}