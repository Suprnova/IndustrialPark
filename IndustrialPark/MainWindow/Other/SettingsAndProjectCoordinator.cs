using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow.Other;

public interface ISettingsWorkspaceTarget
{
    bool ShowAboutOnStartup { get; }
    bool AutosaveOnClose { get; set; }
    bool AutoloadOnStartup { get; set; }
    string CurrentProjectPath { get; }

    bool? CreateBackupWhenSaving { get; set; }
    bool? ReplaceAssetsOnPaste { get; set; }

    bool CheckForUpdatesOnStartup { get; set; }
    DateTime LastCheckedForUpdate { get; set; }

    bool DrawOnlyFirstMinf { get; set; }
    bool RenderBasedOnLodt { get; set; }
    bool RenderBasedOnPipt { get; set; }
    bool DrawMvptsAsPoints { get; set; }
    bool DontDrawInvisible { get; set; }

    bool ShowToolbar { get; set; }
    string[] ToolbarAssetTypes { get; }
    void ApplyToolbarAssetTypes(string[] toolbarAssetTypes);

    bool PersistentShinies { get; set; }
    TemplateNameCase TemplateCase { get; set; }

    bool LegacyAssetIDFormat { get; set; }
    bool LegacyAssetTypeFormat { get; set; }

    bool DiscordRichPresence { get; set; }
    bool AlwaysListAllAssets { get; set; }
    bool RotationGizmoLocalAxis { get; set; }
    bool EnableAssetToolButtons { get; set; }

    bool AutoDockArchiveEditors { get; set; }
    bool AutoDockAssetEditors { get; set; }
    bool AutoDockSelectedAssetEditors { get; set; }

    bool GizmoCones { get; set; }
    bool WireframeWidgets { get; set; }
    bool Fog { get; set; }

    RendererColors Colors { get; set; }

    int DockLeftSizeInit { set; }
    int DockRightSizeInit { set; }
    int DockLeftSizeSave { get; }
    int DockRightSizeSave { get; }

    string Pcsx2Path { get; set; }
    string[] RecentBuildIsoGamePaths { get; set; }
    string DolphinPath { get; set; }

    float CameraSpeed { get; set; }
    float CameraSpeedRot { get; set; }

    bool ShowEditorsWhenLoadingProject { get; set; }
    int FlyModeCursor { get; set; }
    bool TranslucentWhenOutOfFocus { get; set; }
    SystemColorMode ColorMode { get; set; }

    bool PersistentNameRepository { get; set; }
    void LoadNameRepository();

    IReadOnlyList<(KeyboardAction Action, MainForm.KeyBinding Binding)> DefaultKeyBindings { get; }
    List<(KeyboardAction Action, MainForm.KeyBinding Binding)> GetUserKeyBindings();
    void SetKeyBinding(KeyboardAction action, MainForm.KeyBinding binding);

    string[] RecentArchivePaths { get; }
    void AddRecentArchivePath(string path);

    void OpenStartupArchive(string archivePath);
    void OpenStartupBanner(string bannerPath);
    void OnProjectNetworkPathBlocked(string projectPath) { }
}

public interface IProjectWorkspaceTarget
{
    IEnumerable<IArchiveSession> OpenSessions { get; }
    IAssetVisibilityRegistry VisibilityRegistry { get; }
    bool IsDisposed { get; }

    void ClearTextures();
    bool PauseMatrixRecalculation { get; set; }
    IDisposable BeginPauseMatrixRecalculation() => new LegacyPauseScope(this);
    void RecalculateAllMatrices();
    Task OpenArchiveAsync(string path, Platform? scoobyPlatform, bool showEditors, CancellationToken cancellationToken);

    void OnProjectVersionMismatch(int projectVersion, int currentVersion);
    void OnArchiveFileNotFound(string path);
    void OnArchiveNetworkPathBlocked(string path) { }

    Vector3 CameraPosition { get; set; }
    float CameraYaw { get; set; }
    float CameraPitch { get; set; }
    float CameraFieldOfView { get; set; }
    float CameraFarPlane { get; set; }
    Color4 BackgroundColor { get; set; }
    RendererColors Colors { get; set; }
    Vector3 Grid { get; set; }
    bool IsDrawingUI { get; set; }

    void SyncVisibilityUi();

    private sealed class LegacyPauseScope : IDisposable
    {
        private IProjectWorkspaceTarget target;
        private readonly bool previousPause;

        public LegacyPauseScope(IProjectWorkspaceTarget target)
        {
            this.target = target;
            previousPause = target.PauseMatrixRecalculation;
            target.PauseMatrixRecalculation = true;
        }

        public void Dispose()
        {
            var current = Interlocked.Exchange(ref target, null);
            if (current != null)
                current.PauseMatrixRecalculation = previousPause;
        }
    }
}

public sealed class SettingsAndProjectCoordinator
{
    public void ApplySettings(
        IPSettings settings,
        ISettingsWorkspaceTarget target,
        string[] commandLineArgs = null,
        Func<string, bool> fileExists = null,
        Action<string, bool> applyProject = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(target);

        target.ColorMode = settings.ColorMode;
        target.CreateBackupWhenSaving = settings.CreateBackupWhenSaving;
        target.ReplaceAssetsOnPaste = settings.ReplaceAssetsOnPaste;

        target.AutosaveOnClose = settings.AutosaveOnClose;
        target.AutoloadOnStartup = settings.AutoloadOnStartup;

        target.CheckForUpdatesOnStartup = settings.CheckForUpdatesOnStartup;
        target.LastCheckedForUpdate = settings.LastCheckedForUpdate;

        target.DrawOnlyFirstMinf = settings.drawOnlyFirstMinf;
        target.RenderBasedOnLodt = settings.renderBasedOnLodt;
        target.RenderBasedOnPipt = settings.renderBasedOnPipt;
        target.DrawMvptsAsPoints = settings.drawMvptsAsPoints;
        target.DontDrawInvisible = settings.dontDrawInvisible;

        target.ShowToolbar = settings.showToolbar;
        if (settings.toolbarAssetTypes != null)
            target.ApplyToolbarAssetTypes(settings.toolbarAssetTypes);

        target.PersistentShinies = settings.persistentShinies;
        target.TemplateCase = settings.TemplateCase;

        target.LegacyAssetIDFormat = settings.LegacyAssetIDFormat;
        target.LegacyAssetTypeFormat = settings.LegacyAssetTypeFormat;

        target.DiscordRichPresence = settings.discordRichPresence;
        target.AlwaysListAllAssets = settings.AlwaysListAllAssets;
        target.RotationGizmoLocalAxis = settings.RotationGizmoLocalAxis;
        target.EnableAssetToolButtons = settings.EnableAssetToolButtons;

        target.AutoDockArchiveEditors = settings.AutoDockArchiveEditor;
        target.AutoDockAssetEditors = settings.AutoDockAssetEditors;
        target.AutoDockSelectedAssetEditors = settings.AutoDockSelectedAssetEditors;

        target.GizmoCones = settings.GizmoCones;
        target.WireframeWidgets = settings.WireframeWidgets;
        target.Fog = settings.fog;

        target.Colors = settings.Colors;

        target.DockLeftSizeInit = settings.dockLeftSize;
        target.DockRightSizeInit = settings.dockRightSize;

        target.Pcsx2Path = settings.pcsx2Path;
        target.RecentBuildIsoGamePaths = settings.recentBuildIsoGamePaths;
        target.DolphinPath = settings.DolphinPath;

        target.CameraSpeed = settings.Speed > 0 ? settings.Speed : SharpCamera.DEFAULT_SPEED;
        target.CameraSpeedRot = settings.SpeedRot > 0 ? settings.SpeedRot : SharpCamera.DEFAULT_SPEED_ROT;

        bool showEditorsWhenLoadingProject = settings.showEditorsWhenLoadingProject;
        target.ShowEditorsWhenLoadingProject = showEditorsWhenLoadingProject;

        target.FlyModeCursor = settings.flyModeCursor;
        target.TranslucentWhenOutOfFocus = settings.translucentEditor;

        target.PersistentNameRepository = settings.PersistentNameRepository;
        target.LoadNameRepository();

        IReadOnlyList<(KeyboardAction Action, MainForm.KeyBinding Binding)> keybinds =
            settings.UserKeyBindings != null && settings.UserKeyBindings.Count > 0
                ? settings.UserKeyBindings
                : target.DefaultKeyBindings;

        if (keybinds != null)
        {
            foreach (var kb in keybinds)
                target.SetKeyBinding(kb.Action, kb.Binding);
        }

        if (settings.recentArchivePaths != null)
        {
            foreach (string filepath in settings.recentArchivePaths)
                target.AddRecentArchivePath(filepath);
        }

        string[] args = commandLineArgs ?? [];
        if (args.Length > 1 && !string.IsNullOrEmpty(args[1]))
        {
            string extension = Path.GetExtension(args[1]).ToLowerInvariant();
            if (extension is ".hip" or ".hop")
            {
                target.OpenStartupArchive(args[1]);
                return;
            }

            if (extension == GameCubeBanner.DEFAULT_FILE_EXTENSION)
            {
                target.OpenStartupBanner(args[1]);
                return;
            }
        }

        Func<string, bool> exists = fileExists ?? File.Exists;
        if (settings.AutoloadOnStartup &&
            !string.IsNullOrEmpty(settings.LastProjectPath))
        {
            if (ProjectJson.IsNetworkOrUncPath(settings.LastProjectPath))
            {
                target.OnProjectNetworkPathBlocked(settings.LastProjectPath);
            }
            else if (exists(settings.LastProjectPath))
            {
                applyProject?.Invoke(settings.LastProjectPath, showEditorsWhenLoadingProject);
            }
        }
    }

    public IPSettings CaptureSettings(ISettingsWorkspaceTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        return new IPSettings
        {
            ShowAboutOnStartup = target.ShowAboutOnStartup,
            AutosaveOnClose = target.AutosaveOnClose,
            AutoloadOnStartup = target.AutoloadOnStartup,
            LastProjectPath = target.CurrentProjectPath,
            CreateBackupWhenSaving = target.CreateBackupWhenSaving,
            ReplaceAssetsOnPaste = target.ReplaceAssetsOnPaste,
            CheckForUpdatesOnStartup = target.CheckForUpdatesOnStartup,
            LastCheckedForUpdate = target.LastCheckedForUpdate,
            drawOnlyFirstMinf = target.DrawOnlyFirstMinf,
            renderBasedOnLodt = target.RenderBasedOnLodt,
            renderBasedOnPipt = target.RenderBasedOnPipt,
            drawMvptsAsPoints = target.DrawMvptsAsPoints,
            discordRichPresence = target.DiscordRichPresence,
            dontDrawInvisible = target.DontDrawInvisible,
            showToolbar = target.ShowToolbar,
            toolbarAssetTypes = target.ToolbarAssetTypes,
            persistentShinies = target.PersistentShinies,
            TemplateCase = target.TemplateCase,
            LegacyAssetIDFormat = target.LegacyAssetIDFormat,
            LegacyAssetTypeFormat = target.LegacyAssetTypeFormat,
            pcsx2Path = target.Pcsx2Path,
            recentBuildIsoGamePaths = target.RecentBuildIsoGamePaths,
            recentArchivePaths = target.RecentArchivePaths,
            flyModeCursor = target.FlyModeCursor,
            translucentEditor = target.TranslucentWhenOutOfFocus,
            showEditorsWhenLoadingProject = target.ShowEditorsWhenLoadingProject,
            ColorMode = target.ColorMode,
            AlwaysListAllAssets = target.AlwaysListAllAssets,
            RotationGizmoLocalAxis = target.RotationGizmoLocalAxis,
            EnableAssetToolButtons = target.EnableAssetToolButtons,
            AutoDockArchiveEditor = target.AutoDockArchiveEditors,
            AutoDockAssetEditors = target.AutoDockAssetEditors,
            AutoDockSelectedAssetEditors = target.AutoDockSelectedAssetEditors,
            GizmoCones = target.GizmoCones,
            WireframeWidgets = target.WireframeWidgets,
            dockLeftSize = target.DockLeftSizeSave,
            dockRightSize = target.DockRightSizeSave,
            Speed = target.CameraSpeed,
            SpeedRot = target.CameraSpeedRot,
            fog = target.Fog,
            DolphinPath = target.DolphinPath,
            Colors = target.Colors,
            UserKeyBindings = target.GetUserKeyBindings(),
            PersistentNameRepository = target.PersistentNameRepository,
        };
    }

    public ProjectJson CaptureProject(IProjectWorkspaceTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        var hips = new List<string>();
        var platforms = new List<Platform?>();
        var hiddenAssets = new List<uint>();

        foreach (IArchiveSession session in target.OpenSessions ?? [])
        {
            if (session != null && session.HasArchive && !string.IsNullOrEmpty(session.CurrentFilePath))
            {
                hips.Add(session.CurrentFilePath);
                platforms.Add(session.Platform);
                hiddenAssets.AddRange((session.Hosts ?? Enumerable.Empty<AssetHost>())
                    .Where(h => h != null && h.IsInvisible)
                    .Select(h => h.AssetID));
            }
        }

        Dictionary<string, bool> dontRender = target.VisibilityRegistry?.ExportDontRenderFlags() ?? [];

        return new ProjectJson
        {
            hipPaths = hips,
            scoobyPlatforms = platforms,
            CamPos = target.CameraPosition,
            Yaw = target.CameraYaw,
            Pitch = target.CameraPitch,
            FieldOfView = target.CameraFieldOfView,
            FarPlane = target.CameraFarPlane,
            BackgroundColor = target.BackgroundColor,
            Colors = target.Colors,
            hiddenAssets = hiddenAssets,
            isDrawingUI = target.IsDrawingUI,
            Grid = target.Grid,
            dontRender = dontRender,
        };
    }

    public async Task ApplyProjectAsync(
        ProjectJson project,
        IProjectWorkspaceTarget target,
        bool showEditors = true,
        Func<string, bool> fileExists = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(target);

        if (target.IsDisposed || cancellationToken.IsCancellationRequested)
            return;

        if (project.version != ProjectJson.getCurrentVersion)
            target.OnProjectVersionMismatch(project.version, ProjectJson.getCurrentVersion);

        if (target.IsDisposed || cancellationToken.IsCancellationRequested)
            return;

        target.ClearTextures();

        List<IArchiveSession> existingSessions = [.. target.OpenSessions ?? []];
        Func<string, bool> exists = fileExists ?? File.Exists;
        var pauseScope = target.BeginPauseMatrixRecalculation();
        try
        {
            foreach (IArchiveSession session in existingSessions)
            {
                if (target.IsDisposed || cancellationToken.IsCancellationRequested)
                    return;

                if (session != null)
                    await session.CloseArchiveEditorAsync(cancellationToken);
            }

            List<string> hipPaths = project.hipPaths ?? [];
            List<Platform?> scoobyPlatforms = project.scoobyPlatforms ?? [];

            for (int i = 0; i < hipPaths.Count; i++)
            {
                if (target.IsDisposed || cancellationToken.IsCancellationRequested)
                    return;

                string hipPath = hipPaths[i];
                if (hipPath == "Empty")
                    continue;

                if (ProjectJson.IsNetworkOrUncPath(hipPath))
                {
                    if (target.IsDisposed || cancellationToken.IsCancellationRequested)
                        return;

                    target.OnArchiveNetworkPathBlocked(hipPath);
                    continue;
                }

                Platform? scoobyPlatform = i < scoobyPlatforms.Count ? scoobyPlatforms[i] : null;
                if (exists(hipPath))
                {
                    await target.OpenArchiveAsync(hipPath, scoobyPlatform, showEditors, cancellationToken);
                }
                else
                {
                    if (target.IsDisposed || cancellationToken.IsCancellationRequested)
                        return;

                    target.OnArchiveFileNotFound(hipPath);
                }
            }
        }
        finally
        {
            pauseScope?.Dispose();
            if (!target.IsDisposed && !cancellationToken.IsCancellationRequested)
                target.RecalculateAllMatrices();
        }

        if (target.IsDisposed || cancellationToken.IsCancellationRequested)
            return;

        // Target newly opened sessions from target.OpenSessions, never the closed existingSessions snapshot.
        ApplyHiddenAssets(target.OpenSessions, project.hiddenAssets);

        target.CameraPosition = project.CamPos;
        target.CameraYaw = project.Yaw;
        target.CameraPitch = project.Pitch;
        target.CameraFieldOfView = project.FieldOfView;
        target.CameraFarPlane = project.FarPlane;
        target.Grid = project.Grid;

        target.BackgroundColor = project.BackgroundColor;
        target.Colors = project.Colors;
        target.IsDrawingUI = project.isDrawingUI;

        target.VisibilityRegistry?.ImportDontRenderFlags(project.dontRender);
        target.SyncVisibilityUi();
    }

    public static void ApplyHiddenAssets(IEnumerable<IArchiveSession> sessions, IReadOnlyCollection<uint> hiddenAssetIDs)
    {
        if (sessions == null || hiddenAssetIDs == null || hiddenAssetIDs.Count == 0)
            return;

        foreach (IArchiveSession session in sessions)
        {
            if (session != null && session.HasArchive)
                session.HideAssets(hiddenAssetIDs);
        }
    }
}
