using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow;

public partial class MainForm : Form, IViewportHost
{
    public static string PathToUserFolder => Path.Combine(Application.StartupPath, "User");
    public static string PathToSettings => Path.Combine(PathToUserFolder, "ip_settings.json");
    public static string PathToDefaultProject => Path.Combine(PathToUserFolder, "default_project.json");

    private readonly IPSettings settings;
    private readonly IAssetVisibilityRegistry visibilityRegistry;
    private readonly ITextureProvider textureProvider;
    private readonly Func<IEnumerable<IArchiveSession>> archiveSessionsProvider;
    private System.Windows.Forms.Timer statusBarTimer;
    private System.Windows.Forms.Timer renderWakeupTimer;
    private readonly MainFormAsyncLifecycleCoordinator lifecycleCoordinator = new();
    private ArchiveIoCoordinator ioCoordinator;
    private readonly SettingsAndProjectCoordinator settingsAndProjectCoordinator = new();
    private MainWindowDockingCoordinator _dockingCoordinator;
    private StatusBarSnapshot? lastStatusBarSnapshot;
    private float uiCursorX;
    private float uiCursorY;
    private bool hasUiCursorPosition;
    private bool rendererStarted;
    private bool isRenderingFrame;
    private ToolStripStatusLabel toolStripStatusResetDeviceLink;
    private ToolStripMenuItem reset3DDeviceToolStripMenuItem;
    private ScrollableMessageBox undoBox;
    private Action undoBoxChangedHandler;
    private ScrollableMessageBox loggerBox;
    private Logger.OutputHandler loggerOutputHandler;
    private LoggerViewSyncCoordinator loggerSyncCoordinator;
    private Action<string, bool> loggerEntryLoggedHandler;
    private Action loggerClearedHandler;
    private EventHandler loggerBoxVisibleChangedHandler;
    private ScrollableMessageBox soakResultsBox;
    private string currentProjectPath;
    private int lastProjectStatusLabelWidth = -1;
    public SharpRenderer renderer { get; private set; }
    public GizmoManager gizmoManager { get; private set; }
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
        markerConnector?.Draw(activeRenderer);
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
        _dockingCoordinator = new MainWindowDockingCoordinator(new MainFormDockHost(this), Win32WindowDragService.Instance);
        InitializeComponent();
        MainFormStartupTeardownCoordinator.RunStartupWithRollback(
            startupSteps:
            [
                InitializeDeviceRecoveryUi,
                () => ioCoordinator = new ArchiveIoCoordinator(
                    setUiInteractive: enabled =>
                    {
                        if (!IsDisposed)
                            Enabled = enabled;
                    },
                    createProgressSession: (title, cancellable) => new WinFormsProgressSession(this, title, cancellable)),
                () =>
                {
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
                        string label = MainFormWorkspaceCoordinator.GetTemplateCaseLabel(templateCase);
                        var item = new ToolStripMenuItem(label) { Tag = templateCase };
                        item.Click += templateCaseToolStripMenuItem_Click;
                        templateCaseToolStripMenuItem.DropDownItems.Add(item);
                    }
                },
                () =>
                {
                    renderer = rendererFactory != null
                        ? rendererFactory(renderPanel, this)
                        : new SharpRenderer(renderPanel, this.textureProvider, this);
                    Program.Renderer = renderer;
                },
                () =>
                {
                    gizmoManager = new GizmoManager(
                        () => ArchiveEditors.SelectMany(ae => ae.SelectedHosts),
                        renderContext: renderer,
                        getArchiveSessions: this.archiveSessionsProvider);
                    if (Program.UndoBuffer != null)
                    {
                        Program.UndoBuffer.ActionUndone += OnUndoOrRedoAction;
                        Program.UndoBuffer.ActionRedone += OnUndoOrRedoAction;
                    }
                    markerConnector = new ConnectMarkers(() => ArchiveEditors.SelectMany(ae => ae.SelectedHosts).Where(h => Archives.EvilHopHostLookups.TryExtractMarkerPosition(h, out _)));

                    SetupToolbar();
                    SetupLogger();
                    ConfigureMenuToolTips();

                    if (!Directory.Exists(PathToUserFolder))
                        Directory.CreateDirectory(PathToUserFolder);
                }
            ],
            rollbackSteps:
            [
                () =>
                {
                    if (renderer != null && ReferenceEquals(Program.Renderer, renderer))
                        Program.Renderer = null;
                },
                CleanupMainFormSubscriptionsAndWindows,
                StopAndDisposeRenderer,
                Dispose
            ]);
    }

    internal static bool TryExtractDroppedFiles(IDataObject data, out string[] files) =>
        MainFormDragDropCoordinator.TryExtractDroppedFiles(data, out files);

    private void MainForm_DragEnter(object sender, DragEventArgs e)
    {
        if (IsDisposed || Disposing || e?.Data == null)
            return;

        DragDropEffects? effect = MainFormDragDropCoordinator.ResolveDragEnterEffect(e.Data);
        if (effect.HasValue)
            e.Effect = effect.Value;
    }

    private async void MainForm_DragDrop(object sender, DragEventArgs e)
    {
        if (IsDisposed || Disposing)
            return;

        if (!TryExtractDroppedFiles(e?.Data, out string[] files))
            return;

        await MainFormDragDropCoordinator.RunDroppedFilesImportAsync(
            lifecycleCoordinator,
            files,
            isIoCoordinatorRunning: () => ioCoordinator.IsRunning,
            beginPauseMatrixRecalculation: () => Program.Renderer != null && !Program.Renderer.IsDisposed
                ? Program.Renderer.Assets.BeginPauseMatrixRecalculation()
                : null,
            openFileAsync: (file, ct) => AddArchiveEditorAsync(file, recalculateMatrices: false, cancellationToken: ct),
            recalculateMatricesAfterImport: () =>
            {
                if (Program.Renderer != null && !Program.Renderer.IsDisposed)
                    Program.Renderer.Assets.RecalculateAllMatrices(Program.Renderer);
            },
            onFileError: (_, ex) => MessageBox.Show(ModalOwnerResolver.Resolve(this), "Error opening file: " + ex.Message),
            isUiDisposed: () => IsDisposed || Disposing,
            onGateError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), "Error opening file: " + ex.Message));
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
        await ProjectCommandController.RunCloseAllEditorsAsync(
            lifecycleCoordinator,
            hasUnsavedChanges: UnsavedChanges,
            promptUnsavedChanges: PromptUnsavedChangesBeforeClosing,
            saveAllChangesAsync: ct => SaveAllChangesAsync(ct),
            snapshotEditors: () => ArchiveEditors.ToArray(),
            beginWorkspaceBatch: () => BeginWorkspaceBatch(),
            closeEditorAsync: (editor, ct) => editor.CloseArchiveEditorAsync(ct),
            onAllClosed: () =>
            {
                closeAllEditorsToolStripMenuItem.Enabled = false;
                SetAllAssetTypesVisible();
            },
            isUiDisposed: () => IsDisposed || Disposing,
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error closing editors: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private async void projectNewToolStripMenuItem1_Click(object sender, EventArgs e)
    {
        await ProjectCommandController.RunNewProjectAsync(
            lifecycleCoordinator,
            hasUnsavedChanges: UnsavedChanges,
            promptUnsavedChanges: PromptUnsavedChangesBeforeClosing,
            saveAllChangesAsync: ct => SaveAllChangesAsync(ct),
            setIdlePresence: () => DiscordRPCController.SetPresence(idling: true),
            clearCurrentProjectPath: () => currentProjectPath = null,
            applyEmptyProjectAsync: ct => ApplyProjectAsync(new ProjectJson(), cancellationToken: ct),
            onCompleted: () =>
            {
                SetProjectToolStripStatusLabel();
                SetAllAssetTypesVisible();
            },
            isUiDisposed: () => IsDisposed || Disposing,
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Failed to create new project: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private async void projectOpenToolStripMenuItem_Click(object sender, EventArgs e)
    {
        await ProjectCommandController.RunOpenProjectAsync(
            lifecycleCoordinator,
            hasUnsavedChanges: UnsavedChanges,
            promptUnsavedChanges: PromptUnsavedChangesBeforeClosing,
            saveAllChangesAsync: ct => SaveAllChangesAsync(ct),
            setIdlePresence: () => DiscordRPCController.SetPresence(idling: true),
            selectProjectFilePath: () =>
            {
                using OpenFileDialog openFile = new OpenFileDialog() { Filter = "JSON files|*.json" };
                return openFile.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK ? openFile.FileName : null;
            },
            applyProjectFromPathAsync: (path, ct) =>
                ApplyProjectAsync(path, projectShowEditorsWhenLoadingToolStripMenuItem.Checked, ct),
            isUiDisposed: () => IsDisposed || Disposing,
            onError: ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Failed to open project: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    private void projectSaveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        ProjectCommandController.RunSaveProject(
            currentProjectPath,
            TrySaveProjectInteractive,
            SelectSaveProjectPath);
    }

    private void projectSaveAsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        ProjectCommandController.RunSaveProjectAs(
            SelectSaveProjectPath,
            TrySaveProjectInteractive);
    }

    private string SelectSaveProjectPath()
    {
        using SaveFileDialog saveFile = new SaveFileDialog() { Filter = "JSON files|*.json" };
        return saveFile.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK ? saveFile.FileName : null;
    }

    internal static void MarshalToUiThread(Control control, Action action) =>
        UiThreadMarshaler.Post(control, action);

    private void SetupLogger()
    {
        loggerBox = new ScrollableMessageBox("Log", "", true);
        loggerSyncCoordinator = new LoggerViewSyncCoordinator();
        loggerBoxVisibleChangedHandler = (_, _) =>
        {
            if (loggerBox == null || loggerBox.IsDisposed || loggerSyncCoordinator == null)
                return;

            loggerSyncCoordinator.SetVisible(loggerBox.Visible);
            if (loggerBox.Visible)
                FlushLoggerBox();
        };
        loggerBox.VisibleChanged += loggerBoxVisibleChangedHandler;

        loggerEntryLoggedHandler = (_, important) =>
        {
            if (loggerSyncCoordinator != null && loggerSyncCoordinator.NotifyEntryLogged(important))
                ScheduleLoggerBoxFlush();
        };
        loggerClearedHandler = () =>
        {
            if (loggerSyncCoordinator != null && loggerSyncCoordinator.NotifyCleared())
                ScheduleLoggerBoxFlush();
        };

        if (Program.Logger != null)
        {
            Program.Logger.EntryLogged += loggerEntryLoggedHandler;
            Program.Logger.Cleared += loggerClearedHandler;
        }
    }

    private void ScheduleLoggerBoxFlush()
    {
        if (!UiThreadMarshaler.Post(this, FlushLoggerBox))
            loggerSyncCoordinator?.CancelScheduledFlush();
    }

    private void FlushLoggerBox()
    {
        if (loggerBox == null || loggerBox.IsDisposed || loggerSyncCoordinator == null || Program.Logger == null)
            return;

        loggerSyncCoordinator.Flush(
            Program.Logger,
            replaceText: text => loggerBox.richTextBox1.Text = text,
            appendText: delta => loggerBox.richTextBox1.AppendText(delta),
            showWindow: () => viewLogToolStripMenuItem.PerformClick());
    }
}
