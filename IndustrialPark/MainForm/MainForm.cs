using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Gizmos;
using IndustrialPark.SoundUtility;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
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
    private readonly MainFormAsyncLifecycleCoordinator lifecycleCoordinator = new();
    private readonly ArchiveIoCoordinator ioCoordinator;
    private readonly SettingsAndProjectCoordinator settingsAndProjectCoordinator = new();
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
    private ScrollableMessageBox soakResultsBox;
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
            string label = MainFormWorkspaceCoordinator.GetTemplateCaseLabel(templateCase);
            var item = new ToolStripMenuItem(label) { Tag = templateCase };
            item.Click += templateCaseToolStripMenuItem_Click;
            templateCaseToolStripMenuItem.DropDownItems.Add(item);
        }

        try
        {
            renderer = rendererFactory != null
                ? rendererFactory(renderPanel, this)
                : new SharpRenderer(renderPanel, this.textureProvider, this);
        }
        catch
        {
            statusBarTimer?.Stop();
            renderWakeupTimer?.Stop();
            ioCoordinator?.Dispose();
            Dispose();
            throw;
        }
        Program.Renderer = renderer;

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

    internal CancellationToken GetShutdownToken() =>
        lifecycleCoordinator?.GetShutdownToken() ?? new CancellationToken(canceled: true);

    private bool IsShutdownRequested => lifecycleCoordinator?.IsShutdownRequested ?? true;

    private System.Threading.Tasks.Task<WorkspaceActionStatus> RunUpdateCheckAsync(
        Func<CancellationToken, System.Threading.Tasks.Task> action,
        Action<Exception> onError)
    {
        return lifecycleCoordinator.RunUpdateCheckAsync(
            action,
            isUiDisposed: () => IsDisposed || Disposing,
            onError: onError);
    }

    private System.Threading.Tasks.Task CheckForUpdatesOnStartupAsync()
    {
        return RunUpdateCheckAsync(
            async ct =>
            {
                var status = await AutomaticUpdater.CheckForUpdatesAsync(true, ct, owner: this);
                if (status != UpdateStatus.Downloaded)
                    return;

                if (ct.IsCancellationRequested || IsDisposed || Disposing || IsShutdownRequested)
                {
                    AutomaticUpdater.DiscardPendingRelease();
                    return;
                }

                AutomaticUpdater.CloseForUpdate(this, lifecycleCoordinator, owner: this);
            },
            onError: ex => Program.Logger?.Log($"Failed to check for updates on startup: {ex.Message}"));
    }

    private UnsavedChangesPromptChoice PromptUnsavedChangesBeforeClosing()
    {
        DialogResult result = MessageBox.Show(
            "You appear to have unsaved changes in one of your Archive Editors. Do you wish to save them before closing?",
            "Warning",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Warning);

        return result switch
        {
            DialogResult.Yes => UnsavedChangesPromptChoice.SaveAndClose,
            DialogResult.No => UnsavedChangesPromptChoice.CloseWithoutSaving,
            _ => UnsavedChangesPromptChoice.CancelClose
        };
    }

    private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
    {
        CloseDecision decision = lifecycleCoordinator.EvaluateFormClosing(
            isOsShutdown: e.CloseReason == CloseReason.WindowsShutDown,
            hasUnsavedChanges: UnsavedChanges(),
            promptUser: PromptUnsavedChangesBeforeClosing);

        if (decision == CloseDecision.CancelClose || decision == CloseDecision.CancelAndWaitForPendingSave)
        {
            e.Cancel = true;
            return;
        }

        if (decision == CloseDecision.CancelAndRunDeferredSave)
        {
            e.Cancel = true;
            _ = lifecycleCoordinator.CompleteDeferredCloseSaveAsync(
                ct => SaveAllChangesAsync(ct),
                invokeClose: () =>
                {
                    if (!IsDisposed && !Disposing)
                        Close();
                },
                isUiDisposed: () => IsDisposed || Disposing,
                onError: ex =>
                {
                    if (!IsDisposed && !Disposing)
                        MessageBox.Show($"Failed to save changes before closing: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
            return;
        }

        StopRenderer();
        ioCoordinator.Cancel();
        ioCoordinator.Dispose();
        lifecycleCoordinator.CancelShutdown();
        statusBarTimer?.Stop();

        TextureIOHelper.closeConverter();

        PersistShutdownState(
            autoSaveProject: projectAutoSaveOnClosingToolStripMenuItem.Checked,
            saveProject: () => SaveProject(currentProjectPath),
            saveSettings: () =>
            {
                IPSettings settings = SettingsFromCurrentInstance();
                string settingsDirectory = Path.GetDirectoryName(PathToSettings);
                if (!string.IsNullOrEmpty(settingsDirectory))
                    Directory.CreateDirectory(settingsDirectory);
                File.WriteAllText(PathToSettings, JsonConvert.SerializeObject(settings, Formatting.Indented));
            },
            saveNameRepository: () => Program.NameRepository?.Save(),
            logError: message => Program.Logger?.Log(message));
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        CleanupMainFormSubscriptionsAndWindows();
        StopAndDisposeRenderer();
        SoundUtility_vgmstream.Dispose();
        base.OnFormClosed(e);
        lifecycleCoordinator?.TryLaunchPendingUpdate(
            AutomaticUpdater.StartApplyUpdateProcess,
            onError: ex => MessageBox.Show("Failed to start the update: " + ex.Message, "Update Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    internal void CleanupMainFormSubscriptionsAndWindows()
    {
        if (Program.UndoBuffer != null)
        {
            Program.UndoBuffer.Changed -= UpdateToolbarUndoButtons;
            Program.UndoBuffer.ActionUndone -= OnUndoOrRedoAction;
            Program.UndoBuffer.ActionRedone -= OnUndoOrRedoAction;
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

        if (soakResultsBox != null)
        {
            if (!soakResultsBox.IsDisposed)
                soakResultsBox.Dispose();
            soakResultsBox = null;
        }

        if (markerConnector != null)
        {
            if (!markerConnector.IsDisposed)
                markerConnector.Dispose();
            markerConnector = null;
        }

        DisposeToolbarAssetTypeChooser();

        DiscordRPCController.CleanupResources();
        lifecycleCoordinator?.Dispose();
    }

    private void OnUndoOrRedoAction(Undo.MultiAction _) => gizmoManager?.InvalidatePlacementCache();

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
            onFileError: (_, ex) => MessageBox.Show("Error opening file: " + ex.Message),
            isUiDisposed: () => IsDisposed || Disposing,
            onGateError: ex => MessageBox.Show("Error opening file: " + ex.Message));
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
            onError: ex => MessageBox.Show($"Error closing editors: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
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
            onError: ex => MessageBox.Show($"Failed to create new project: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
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
                return openFile.ShowDialog(this) == DialogResult.OK ? openFile.FileName : null;
            },
            applyProjectFromPathAsync: (path, ct) =>
                ApplyProjectAsync(path, projectShowEditorsWhenLoadingToolStripMenuItem.Checked, ct),
            isUiDisposed: () => IsDisposed || Disposing,
            onError: ex => MessageBox.Show($"Failed to open project: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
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

    private static string SelectSaveProjectPath()
    {
        using SaveFileDialog saveFile = new SaveFileDialog() { Filter = "JSON files|*.json" };
        return saveFile.ShowDialog() == DialogResult.OK ? saveFile.FileName : null;
    }

    internal static void MarshalToUiThread(Control control, Action action) =>
        UiThreadMarshaler.Post(control, action);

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
