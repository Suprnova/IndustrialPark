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
    private readonly CancellationTokenSource formClosingCts = new();
    private bool formClosingCtsDisposed;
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

        renderer = rendererFactory != null
            ? rendererFactory(renderPanel, this)
            : new SharpRenderer(renderPanel, this.textureProvider, this);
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

    private async System.Threading.Tasks.Task CheckForUpdatesOnStartupAsync()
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
        if (!formClosingCtsDisposed)
            formClosingCts.Cancel();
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

        if (formClosingCts != null && !formClosingCtsDisposed)
        {
            formClosingCtsDisposed = true;
            formClosingCts.Dispose();
        }
    }

    private void OnUndoOrRedoAction(Undo.MultiAction _) => gizmoManager?.InvalidatePlacementCache();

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

        var pauseScope = Program.Renderer.Assets.BeginPauseMatrixRecalculation();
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
            pauseScope.Dispose();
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
            await editor.CloseArchiveEditorAsync();
        }

        if (IsDisposed)
            return;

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
