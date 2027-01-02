using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.MainWindow;

public class SettingsAndProjectCoordinatorTests
{
    private sealed class FakeSettingsTarget : ISettingsWorkspaceTarget
    {
        public bool ShowAboutOnStartup { get; set; }
        public bool AutosaveOnClose { get; set; }
        public bool AutoloadOnStartup { get; set; }
        public string CurrentProjectPath { get; set; } = string.Empty;

        public bool? CreateBackupWhenSaving { get; set; }
        public bool? ReplaceAssetsOnPaste { get; set; }

        public bool CheckForUpdatesOnStartup { get; set; }
        public DateTime LastCheckedForUpdate { get; set; }

        public bool DrawOnlyFirstMinf { get; set; }
        public bool RenderBasedOnLodt { get; set; }
        public bool RenderBasedOnPipt { get; set; }
        public bool DrawMvptsAsPoints { get; set; }
        public bool DontDrawInvisible { get; set; }

        public bool ShowToolbar { get; set; }
        public string[] ToolbarAssetTypes { get; set; } = [];
        public void ApplyToolbarAssetTypes(string[] toolbarAssetTypes) => ToolbarAssetTypes = [.. toolbarAssetTypes];

        public bool PersistentShinies { get; set; }
        public TemplateNameCase TemplateCase { get; set; }

        public bool LegacyAssetIDFormat { get; set; }
        public bool LegacyAssetTypeFormat { get; set; }

        public bool DiscordRichPresence { get; set; }
        public bool AlwaysListAllAssets { get; set; }
        public bool RotationGizmoLocalAxis { get; set; }
        public bool EnableAssetToolButtons { get; set; }

        public bool AutoDockArchiveEditors { get; set; }
        public bool AutoDockAssetEditors { get; set; }
        public bool AutoDockSelectedAssetEditors { get; set; }

        public bool GizmoCones { get; set; }
        public bool WireframeWidgets { get; set; }
        public bool Fog { get; set; }

        public RendererColors Colors { get; set; } = new();

        public int DockLeftSizeInit { get; set; }
        public int DockRightSizeInit { get; set; }
        public int DockLeftSizeSave { get; set; }
        public int DockRightSizeSave { get; set; }

        public string Pcsx2Path { get; set; } = string.Empty;
        public string[] RecentBuildIsoGamePaths { get; set; } = [];
        public string DolphinPath { get; set; } = string.Empty;

        public float CameraSpeed { get; set; }
        public float CameraSpeedRot { get; set; }

        public bool ShowEditorsWhenLoadingProject { get; set; }
        public int FlyModeCursor { get; set; }
        public bool TranslucentWhenOutOfFocus { get; set; }
        public SystemColorMode ColorMode { get; set; }

        public bool PersistentNameRepository { get; set; }
        public int LoadNameRepositoryCalls { get; private set; }
        public void LoadNameRepository() => LoadNameRepositoryCalls++;

        public IReadOnlyList<(KeyboardAction Action, MainForm.KeyBinding Binding)> DefaultKeyBindings { get; set; } =
            [(KeyboardAction.Copy, new MainForm.KeyBinding(Keys.C, Keys.Control))];

        public List<(KeyboardAction Action, MainForm.KeyBinding Binding)> AppliedKeyBindings { get; } = [];
        public List<(KeyboardAction Action, MainForm.KeyBinding Binding)> GetUserKeyBindings() => [.. AppliedKeyBindings];
        public void SetKeyBinding(KeyboardAction action, MainForm.KeyBinding binding) => AppliedKeyBindings.Add((action, binding));

        public List<string> AddedRecentArchives { get; } = [];
        public string[] RecentArchivePaths => [.. AddedRecentArchives];
        public void AddRecentArchivePath(string path) => AddedRecentArchives.Add(path);

        public string OpenedStartupArchive { get; private set; }
        public string OpenedStartupBanner { get; private set; }
        public List<string> BlockedProjectNetworkPaths { get; } = [];
        public void OpenStartupArchive(string archivePath) => OpenedStartupArchive = archivePath;
        public void OpenStartupBanner(string bannerPath) => OpenedStartupBanner = bannerPath;
        public void OnProjectNetworkPathBlocked(string projectPath) => BlockedProjectNetworkPaths.Add(projectPath);
    }

    private sealed class FakeArchiveSession : IArchiveSession
    {
        public bool HasArchive { get; set; } = true;
        public string CurrentFilePath { get; set; } = string.Empty;
        public string LevelName { get; set; } = string.Empty;
        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public bool AutoLayers { get; set; }
        public bool UnsavedChanges { get; set; }
        public bool Targeted { get; set; }
        public bool HasSelectedAssets { get; set; }
        public int SelectedLayerIndex { get; set; }

        public List<Asset> AssetList { get; } = [];
        public IEnumerable<AssetHost> Hosts => AssetList.Select(a => AssetHost.FromLegacy(a, Platform, a.alignment));
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<AssetHost> SelectedHosts => [];
        public IEnumerable<uint> SelectedAssetIDs => [];

        public bool Closed { get; private set; }
        public Action OnClose { get; set; }
        public List<uint[]> HideAssetsCalls { get; } = [];

        public bool ContainsAsset(uint assetID) => false;
        public bool IsSameArchive(Archive other) => false;
        public void BeginTransaction() { }
        public void EndTransaction() { }
        public IDisposable BeginTransactionScope() => null;
        public void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard) { }
        public void CollectReferencedTransformHosts(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs, ICollection<AssetHost> destination) { }
        public void HideAssets(IEnumerable<uint> assetIDs) => HideAssetsCalls.Add([.. assetIDs]);
        public void CloseArchiveEditor()
        {
            Closed = true;
            OnClose?.Invoke();
        }
    }

    private sealed class FakeVisibilityRegistry : IAssetVisibilityRegistry
    {
        public Dictionary<string, bool> ExportedFlags { get; set; } = new() { ["TRIG"] = true };
        public IReadOnlyDictionary<string, bool> ImportedFlags { get; private set; }

        public IReadOnlyCollection<AssetKind> RegisteredAssetKinds => [];
        public bool Contains(AssetKind assetKind) => false;
        public bool IsHidden(AssetKind assetKind) => false;
        public bool IsVisible(AssetKind assetKind) => true;
        public void SetHidden(AssetKind assetKind, bool hidden) { }
        public void SetVisible(AssetKind assetKind, bool visible) { }
        public bool ToggleHidden(AssetKind assetKind) => false;
        public void SetAllVisible() { }
        public Dictionary<string, bool> ExportDontRenderFlags() => new(ExportedFlags);
        public void ImportDontRenderFlags(IReadOnlyDictionary<string, bool> dontRenderFlags, bool defaultHidden = true) =>
            ImportedFlags = dontRenderFlags;
    }

    private sealed class FakeProjectTarget : IProjectWorkspaceTarget
    {
        public List<FakeArchiveSession> Sessions { get; } = [];
        public IEnumerable<IArchiveSession> OpenSessions => Sessions;

        public FakeVisibilityRegistry FakeVisibility { get; } = new();
        public IAssetVisibilityRegistry VisibilityRegistry => FakeVisibility;
        public bool IsDisposed { get; set; }

        public int ClearTexturesCalls { get; private set; }
        public bool PauseMatrixRecalculation { get; set; }
        public List<bool> PauseTransitions { get; } = [];
        public List<string> LifecycleEvents { get; } = [];
        public int RecalculateAllMatricesCalls { get; private set; }
        public int SyncVisibilityUiCalls { get; private set; }
        public List<(int ProjectVersion, int CurrentVersion)> VersionMismatches { get; } = [];
        public List<string> MissingFiles { get; } = [];
        public List<string> BlockedNetworkPaths { get; } = [];
        public List<(string Path, Platform? Platform, bool ShowEditors)> OpenedArchives { get; } = [];

        public Func<string, Platform?, bool, FakeArchiveSession> OnOpenArchive { get; set; }

        public void ClearTextures() => ClearTexturesCalls++;

        public IDisposable BeginPauseMatrixRecalculation()
        {
            PauseMatrixRecalculation = true;
            PauseTransitions.Add(true);
            LifecycleEvents.Add("pause:begin");
            return new CallbackDisposable(() =>
            {
                PauseMatrixRecalculation = false;
                PauseTransitions.Add(false);
                LifecycleEvents.Add("pause:end");
            });
        }

        public void RecalculateAllMatrices()
        {
            RecalculateAllMatricesCalls++;
            LifecycleEvents.Add("recalculate");
        }

        public Task OpenArchiveAsync(string path, Platform? scoobyPlatform, bool showEditors, CancellationToken cancellationToken)
        {
            LifecycleEvents.Add($"open:{path}:paused={PauseMatrixRecalculation}");
            OpenedArchives.Add((path, scoobyPlatform, showEditors));
            if (OnOpenArchive != null)
            {
                FakeArchiveSession created = OnOpenArchive(path, scoobyPlatform, showEditors);
                if (created != null)
                    Sessions.Add(created);
            }
            return Task.CompletedTask;
        }

        private sealed class CallbackDisposable(Action onDispose) : IDisposable
        {
            private Action onDispose = onDispose;

            public void Dispose() => Interlocked.Exchange(ref onDispose, null)?.Invoke();
        }

        public void OnProjectVersionMismatch(int projectVersion, int currentVersion) =>
            VersionMismatches.Add((projectVersion, currentVersion));

        public void OnArchiveFileNotFound(string path) => MissingFiles.Add(path);

        public void OnArchiveNetworkPathBlocked(string path) => BlockedNetworkPaths.Add(path);

        public Vector3 CameraPosition { get; set; }
        public float CameraYaw { get; set; }
        public float CameraPitch { get; set; }
        public float CameraFieldOfView { get; set; }
        public float CameraFarPlane { get; set; }
        public Color4 BackgroundColor { get; set; }
        public RendererColors Colors { get; set; } = new();
        public Vector3 Grid { get; set; }
        public bool IsDrawingUI { get; set; }

        public void SyncVisibilityUi() => SyncVisibilityUiCalls++;
    }

    [Fact]
    public void ApplySettings_AndCaptureSettings_RoundTripValues()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var target = new FakeSettingsTarget
        {
            ShowAboutOnStartup = true,
            CurrentProjectPath = "/projects/level.json",
        };
        var timestamp = new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
        var input = new IPSettings
        {
            AutosaveOnClose = true,
            AutoloadOnStartup = true,
            LastProjectPath = "/projects/level.json",
            CreateBackupWhenSaving = true,
            ReplaceAssetsOnPaste = false,
            CheckForUpdatesOnStartup = false,
            LastCheckedForUpdate = timestamp,
            drawOnlyFirstMinf = true,
            renderBasedOnLodt = true,
            renderBasedOnPipt = false,
            drawMvptsAsPoints = true,
            dontDrawInvisible = true,
            showToolbar = false,
            toolbarAssetTypes = ["TRIG", "PLAT"],
            persistentShinies = true,
            TemplateCase = TemplateNameCase.Pascal,
            LegacyAssetIDFormat = true,
            LegacyAssetTypeFormat = true,
            discordRichPresence = false,
            AlwaysListAllAssets = true,
            RotationGizmoLocalAxis = true,
            EnableAssetToolButtons = false,
            AutoDockArchiveEditor = true,
            AutoDockAssetEditors = true,
            AutoDockSelectedAssetEditors = false,
            GizmoCones = false,
            WireframeWidgets = true,
            fog = false,
            dockLeftSize = 240,
            dockRightSize = 310,
            pcsx2Path = "/emu/pcsx2",
            recentBuildIsoGamePaths = ["/games/bfbb.iso"],
            DolphinPath = "/emu/dolphin",
            Speed = 42.5f,
            SpeedRot = 7.25f,
            showEditorsWhenLoadingProject = false,
            flyModeCursor = 2,
            translucentEditor = true,
            ColorMode = SystemColorMode.Dark,
            PersistentNameRepository = true,
            UserKeyBindings = [(KeyboardAction.Paste, new MainForm.KeyBinding(Keys.V, Keys.Control))],
            recentArchivePaths = ["/levels/hb01.hip", "/levels/hb02.hip"],
        };

        string loadedProjectPath = null;
        bool? loadedShowEditors = null;

        coordinator.ApplySettings(
            input,
            target,
            commandLineArgs: ["IndustrialPark.exe"],
            fileExists: p => p == "/projects/level.json",
            applyProject: (path, showEditors) =>
            {
                loadedProjectPath = path;
                loadedShowEditors = showEditors;
            });

        Assert.Equal("/projects/level.json", loadedProjectPath);
        Assert.False(loadedShowEditors);
        Assert.Equal(1, target.LoadNameRepositoryCalls);
        Assert.Equal(input.dockLeftSize, target.DockLeftSizeInit);
        Assert.Equal(input.dockRightSize, target.DockRightSizeInit);
        Assert.Equal(0, target.DockLeftSizeSave);
        Assert.Equal(0, target.DockRightSizeSave);

        target.DockLeftSizeSave = 265;
        target.DockRightSizeSave = 335;

        IPSettings captured = coordinator.CaptureSettings(target);
        Assert.True(captured.ShowAboutOnStartup);
        Assert.Equal(input.AutosaveOnClose, captured.AutosaveOnClose);
        Assert.Equal(input.AutoloadOnStartup, captured.AutoloadOnStartup);
        Assert.Equal("/projects/level.json", captured.LastProjectPath);
        Assert.Equal(input.CreateBackupWhenSaving, captured.CreateBackupWhenSaving);
        Assert.Equal(input.ReplaceAssetsOnPaste, captured.ReplaceAssetsOnPaste);
        Assert.Equal(input.LastCheckedForUpdate, captured.LastCheckedForUpdate);
        Assert.Equal(input.toolbarAssetTypes, captured.toolbarAssetTypes);
        Assert.Equal(input.Speed, captured.Speed);
        Assert.Equal(input.SpeedRot, captured.SpeedRot);
        Assert.Equal(265, captured.dockLeftSize);
        Assert.Equal(335, captured.dockRightSize);
        Assert.Equal(input.ColorMode, captured.ColorMode);
        Assert.Equal(input.UserKeyBindings, captured.UserKeyBindings);
        Assert.Equal(input.recentArchivePaths, captured.recentArchivePaths);
    }

    private sealed class DockForwardingSettingsTarget(ISettingsWorkspaceTarget dockTarget) : ISettingsWorkspaceTarget
    {
        private readonly FakeSettingsTarget fallback = new();

        public bool ShowAboutOnStartup => fallback.ShowAboutOnStartup;
        public bool AutosaveOnClose { get => fallback.AutosaveOnClose; set => fallback.AutosaveOnClose = value; }
        public bool AutoloadOnStartup { get => fallback.AutoloadOnStartup; set => fallback.AutoloadOnStartup = value; }
        public string CurrentProjectPath => fallback.CurrentProjectPath;
        public bool? CreateBackupWhenSaving { get => fallback.CreateBackupWhenSaving; set => fallback.CreateBackupWhenSaving = value; }
        public bool? ReplaceAssetsOnPaste { get => fallback.ReplaceAssetsOnPaste; set => fallback.ReplaceAssetsOnPaste = value; }
        public bool CheckForUpdatesOnStartup { get => fallback.CheckForUpdatesOnStartup; set => fallback.CheckForUpdatesOnStartup = value; }
        public DateTime LastCheckedForUpdate { get => fallback.LastCheckedForUpdate; set => fallback.LastCheckedForUpdate = value; }
        public bool DrawOnlyFirstMinf { get => fallback.DrawOnlyFirstMinf; set => fallback.DrawOnlyFirstMinf = value; }
        public bool RenderBasedOnLodt { get => fallback.RenderBasedOnLodt; set => fallback.RenderBasedOnLodt = value; }
        public bool RenderBasedOnPipt { get => fallback.RenderBasedOnPipt; set => fallback.RenderBasedOnPipt = value; }
        public bool DrawMvptsAsPoints { get => fallback.DrawMvptsAsPoints; set => fallback.DrawMvptsAsPoints = value; }
        public bool DontDrawInvisible { get => fallback.DontDrawInvisible; set => fallback.DontDrawInvisible = value; }
        public bool ShowToolbar { get => fallback.ShowToolbar; set => fallback.ShowToolbar = value; }
        public string[] ToolbarAssetTypes => fallback.ToolbarAssetTypes;
        public void ApplyToolbarAssetTypes(string[] toolbarAssetTypes) => fallback.ApplyToolbarAssetTypes(toolbarAssetTypes);
        public bool PersistentShinies { get => fallback.PersistentShinies; set => fallback.PersistentShinies = value; }
        public TemplateNameCase TemplateCase { get => fallback.TemplateCase; set => fallback.TemplateCase = value; }
        public bool LegacyAssetIDFormat { get => fallback.LegacyAssetIDFormat; set => fallback.LegacyAssetIDFormat = value; }
        public bool LegacyAssetTypeFormat { get => fallback.LegacyAssetTypeFormat; set => fallback.LegacyAssetTypeFormat = value; }
        public bool DiscordRichPresence { get => fallback.DiscordRichPresence; set => fallback.DiscordRichPresence = value; }
        public bool AlwaysListAllAssets { get => fallback.AlwaysListAllAssets; set => fallback.AlwaysListAllAssets = value; }
        public bool RotationGizmoLocalAxis { get => fallback.RotationGizmoLocalAxis; set => fallback.RotationGizmoLocalAxis = value; }
        public bool EnableAssetToolButtons { get => fallback.EnableAssetToolButtons; set => fallback.EnableAssetToolButtons = value; }
        public bool AutoDockArchiveEditors { get => fallback.AutoDockArchiveEditors; set => fallback.AutoDockArchiveEditors = value; }
        public bool AutoDockAssetEditors { get => fallback.AutoDockAssetEditors; set => fallback.AutoDockAssetEditors = value; }
        public bool AutoDockSelectedAssetEditors { get => fallback.AutoDockSelectedAssetEditors; set => fallback.AutoDockSelectedAssetEditors = value; }
        public bool GizmoCones { get => fallback.GizmoCones; set => fallback.GizmoCones = value; }
        public bool WireframeWidgets { get => fallback.WireframeWidgets; set => fallback.WireframeWidgets = value; }
        public bool Fog { get => fallback.Fog; set => fallback.Fog = value; }
        public RendererColors Colors { get => fallback.Colors; set => fallback.Colors = value; }

        public int DockLeftSizeInit { set => dockTarget.DockLeftSizeInit = value; }
        public int DockRightSizeInit { set => dockTarget.DockRightSizeInit = value; }
        public int DockLeftSizeSave => dockTarget.DockLeftSizeSave;
        public int DockRightSizeSave => dockTarget.DockRightSizeSave;

        public string Pcsx2Path { get => fallback.Pcsx2Path; set => fallback.Pcsx2Path = value; }
        public string[] RecentBuildIsoGamePaths { get => fallback.RecentBuildIsoGamePaths; set => fallback.RecentBuildIsoGamePaths = value; }
        public string DolphinPath { get => fallback.DolphinPath; set => fallback.DolphinPath = value; }
        public float CameraSpeed { get => fallback.CameraSpeed; set => fallback.CameraSpeed = value; }
        public float CameraSpeedRot { get => fallback.CameraSpeedRot; set => fallback.CameraSpeedRot = value; }
        public bool ShowEditorsWhenLoadingProject { get => fallback.ShowEditorsWhenLoadingProject; set => fallback.ShowEditorsWhenLoadingProject = value; }
        public int FlyModeCursor { get => fallback.FlyModeCursor; set => fallback.FlyModeCursor = value; }
        public bool TranslucentWhenOutOfFocus { get => fallback.TranslucentWhenOutOfFocus; set => fallback.TranslucentWhenOutOfFocus = value; }
        public SystemColorMode ColorMode { get => fallback.ColorMode; set => fallback.ColorMode = value; }
        public bool PersistentNameRepository { get => fallback.PersistentNameRepository; set => fallback.PersistentNameRepository = value; }
        public void LoadNameRepository() => fallback.LoadNameRepository();
        public IReadOnlyList<(KeyboardAction Action, MainForm.KeyBinding Binding)> DefaultKeyBindings => fallback.DefaultKeyBindings;
        public List<(KeyboardAction Action, MainForm.KeyBinding Binding)> GetUserKeyBindings() => fallback.GetUserKeyBindings();
        public void SetKeyBinding(KeyboardAction action, MainForm.KeyBinding binding) => fallback.SetKeyBinding(action, binding);
        public string[] RecentArchivePaths => fallback.RecentArchivePaths;
        public void AddRecentArchivePath(string path) => fallback.AddRecentArchivePath(path);
        public void OpenStartupArchive(string archivePath) => fallback.OpenStartupArchive(archivePath);
        public void OpenStartupBanner(string bannerPath) => fallback.OpenStartupBanner(bannerPath);
    }

    [Fact]
    public void ApplySettings_AndCaptureSettings_RealMainFormSettingsTarget_SeedsSavedDockWidthsAndClampsNegatives()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
        ISettingsWorkspaceTarget realTarget = mainForm.CreateSettingsWorkspaceTarget();
        var target = new DockForwardingSettingsTarget(realTarget);

        coordinator.ApplySettings(
            new IPSettings
            {
                dockLeftSize = 240,
                dockRightSize = 310,
            },
            target,
            commandLineArgs: []);

        IPSettings captured = coordinator.CaptureSettings(target);
        Assert.Equal(240, captured.dockLeftSize);
        Assert.Equal(310, captured.dockRightSize);

        coordinator.ApplySettings(
            new IPSettings
            {
                dockLeftSize = -40,
                dockRightSize = -120,
            },
            target,
            commandLineArgs: []);

        IPSettings clamped = coordinator.CaptureSettings(target);
        Assert.Equal(0, clamped.dockLeftSize);
        Assert.Equal(0, clamped.dockRightSize);
    }

    [Fact]
    public void ApplySettings_NonPositiveSpeedsAndEmptyKeybinds_FallbackToDefaults()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var target = new FakeSettingsTarget();
        var settings = new IPSettings
        {
            Speed = 0f,
            SpeedRot = -3f,
            UserKeyBindings = [],
        };

        coordinator.ApplySettings(settings, target, commandLineArgs: []);

        Assert.Equal(SharpCamera.DEFAULT_SPEED, target.CameraSpeed);
        Assert.Equal(SharpCamera.DEFAULT_SPEED_ROT, target.CameraSpeedRot);
        Assert.Equal(target.DefaultKeyBindings, target.AppliedKeyBindings);
    }

    [Fact]
    public void ApplySettings_CommandLineHipOrBanner_OpensTargetAndSkipsProjectAutoload()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var settings = new IPSettings
        {
            AutoloadOnStartup = true,
            LastProjectPath = "/projects/level.json",
        };

        var hipTarget = new FakeSettingsTarget();
        bool autoloadCalled = false;
        coordinator.ApplySettings(
            settings,
            hipTarget,
            commandLineArgs: ["IndustrialPark.exe", "/levels/bb01.HIP"],
            fileExists: _ => true,
            applyProject: (_, _) => autoloadCalled = true);

        Assert.Equal("/levels/bb01.HIP", hipTarget.OpenedStartupArchive);
        Assert.Null(hipTarget.OpenedStartupBanner);
        Assert.False(autoloadCalled);

        var bannerTarget = new FakeSettingsTarget();
        coordinator.ApplySettings(
            settings,
            bannerTarget,
            commandLineArgs: ["IndustrialPark.exe", "/banners/opening" + GameCubeBanner.DEFAULT_FILE_EXTENSION],
            fileExists: _ => true,
            applyProject: (_, _) => autoloadCalled = true);

        Assert.Null(bannerTarget.OpenedStartupArchive);
        Assert.Equal("/banners/opening" + GameCubeBanner.DEFAULT_FILE_EXTENSION, bannerTarget.OpenedStartupBanner);
        Assert.False(autoloadCalled);
    }

    [Fact]
    public async Task ApplyProjectAsync_ClosesOldSessions_AndHidesAssetsOnlyOnNewlyOpenedSessions()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var oldSession = new FakeArchiveSession { CurrentFilePath = "/levels/old.hip" };
        var newSession = new FakeArchiveSession { CurrentFilePath = "/levels/new.hip" };

        var target = new FakeProjectTarget();
        target.Sessions.Add(oldSession);
        target.OnOpenArchive = (path, platform, showEditors) =>
        {
            // Simulate old sessions already removed when closed and new session registered.
            target.Sessions.RemoveAll(s => s.Closed);
            return newSession;
        };

        var project = new ProjectJson
        {
            version = ProjectJson.getCurrentVersion - 1,
            hipPaths = ["Empty", "/levels/new.hip", "/levels/missing.hip"],
            scoobyPlatforms = [null, Platform.Xbox, Platform.GameCube],
            hiddenAssets = [0x11111111u, 0x22222222u],
            CamPos = new Vector3(1, 2, 3),
            Yaw = 15f,
            Pitch = -10f,
            FieldOfView = 65f,
            FarPlane = 5000f,
            Grid = new Vector3(0.5f, 0.5f, 0.5f),
            BackgroundColor = new Color4(0.1f, 0.2f, 0.3f, 1f),
            isDrawingUI = true,
            dontRender = new Dictionary<string, bool> { ["CAM "] = true },
        };

        await coordinator.ApplyProjectAsync(
            project,
            target,
            showEditors: false,
            fileExists: path => path == "/levels/new.hip",
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Single(target.VersionMismatches);
        Assert.Equal(1, target.ClearTexturesCalls);
        Assert.True(oldSession.Closed);
        Assert.Empty(oldSession.HideAssetsCalls);

        Assert.Single(target.OpenedArchives);
        Assert.Equal(("/levels/new.hip", Platform.Xbox, false), target.OpenedArchives[0]);
        Assert.Equal(["/levels/missing.hip"], target.MissingFiles);

        Assert.Single(newSession.HideAssetsCalls);
        Assert.Equal([0x11111111u, 0x22222222u], newSession.HideAssetsCalls[0]);

        Assert.False(target.PauseMatrixRecalculation);
        Assert.Equal(1, target.RecalculateAllMatricesCalls);
        Assert.Equal(project.CamPos, target.CameraPosition);
        Assert.Equal(project.Yaw, target.CameraYaw);
        Assert.Equal(project.Pitch, target.CameraPitch);
        Assert.Equal(project.FieldOfView, target.CameraFieldOfView);
        Assert.Equal(project.FarPlane, target.CameraFarPlane);
        Assert.Equal(project.Grid, target.Grid);
        Assert.Equal(project.BackgroundColor, target.BackgroundColor);
        Assert.True(target.IsDrawingUI);
        Assert.Same(project.dontRender, target.FakeVisibility.ImportedFlags);
        Assert.Equal(1, target.SyncVisibilityUiCalls);
    }

    [Fact]
    public void CaptureProject_CapturesOpenArchivesCameraAndVisibilityFlags()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var target = new FakeProjectTarget
        {
            CameraPosition = new Vector3(10, 20, 30),
            CameraYaw = 90f,
            CameraPitch = -5f,
            CameraFieldOfView = 70f,
            CameraFarPlane = 8000f,
            Grid = new Vector3(1, 2, 3),
            BackgroundColor = new Color4(0.2f, 0.3f, 0.4f, 1f),
            IsDrawingUI = true,
        };

        var loadedSession = new FakeArchiveSession
        {
            HasArchive = true,
            CurrentFilePath = "/levels/hb01.hip",
            Platform = Platform.Xbox,
        };
        var emptySession = new FakeArchiveSession
        {
            HasArchive = false,
            CurrentFilePath = string.Empty,
        };
        target.Sessions.Add(loadedSession);
        target.Sessions.Add(emptySession);

        ProjectJson captured = coordinator.CaptureProject(target);

        Assert.Equal(["/levels/hb01.hip"], captured.hipPaths);
        Assert.Equal([Platform.Xbox], captured.scoobyPlatforms);
        Assert.Equal(target.CameraPosition, captured.CamPos);
        Assert.Equal(target.CameraYaw, captured.Yaw);
        Assert.Equal(target.CameraPitch, captured.Pitch);
        Assert.Equal(target.CameraFieldOfView, captured.FieldOfView);
        Assert.Equal(target.CameraFarPlane, captured.FarPlane);
        Assert.Equal(target.Grid, captured.Grid);
        Assert.Equal(target.BackgroundColor, captured.BackgroundColor);
        Assert.True(captured.isDrawingUI);
        Assert.True(captured.dontRender["TRIG"]);
    }

    [Fact]
    public async Task ApplyProjectAsync_PausesMatrixRecalculationBeforeClosingSessions_AndRecalculatesOnce()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var target = new FakeProjectTarget();

        var oldSessionA = new FakeArchiveSession
        {
            CurrentFilePath = "/levels/oldA.hip",
            OnClose = () => target.LifecycleEvents.Add($"close:oldA:paused={target.PauseMatrixRecalculation}")
        };
        var oldSessionB = new FakeArchiveSession
        {
            CurrentFilePath = "/levels/oldB.hip",
            OnClose = () => target.LifecycleEvents.Add($"close:oldB:paused={target.PauseMatrixRecalculation}")
        };
        target.Sessions.Add(oldSessionA);
        target.Sessions.Add(oldSessionB);

        var project = new ProjectJson
        {
            version = ProjectJson.getCurrentVersion,
            hipPaths = ["/levels/newA.hip", "/levels/newB.hip"],
            scoobyPlatforms = [null, null],
        };

        await coordinator.ApplyProjectAsync(
            project,
            target,
            showEditors: false,
            fileExists: _ => true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                "pause:begin",
                "close:oldA:paused=True",
                "close:oldB:paused=True",
                "open:/levels/newA.hip:paused=True",
                "open:/levels/newB.hip:paused=True",
                "pause:end",
                "recalculate",
            ],
            target.LifecycleEvents);
        Assert.False(target.PauseMatrixRecalculation);
        Assert.Equal(1, target.RecalculateAllMatricesCalls);
    }

    [Fact]
    public async Task ApplyProjectAsync_RestoresPauseAndRecalculatesOnceOnSessionCloseException()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var target = new FakeProjectTarget();

        var failingSession = new FakeArchiveSession
        {
            CurrentFilePath = "/levels/failing.hip",
            OnClose = () =>
            {
                target.LifecycleEvents.Add($"close:failing:paused={target.PauseMatrixRecalculation}");
                throw new InvalidOperationException("close failed");
            }
        };
        target.Sessions.Add(failingSession);

        var project = new ProjectJson
        {
            version = ProjectJson.getCurrentVersion,
            hipPaths = ["/levels/new.hip"],
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.ApplyProjectAsync(
            project,
            target,
            showEditors: false,
            fileExists: _ => true,
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.False(target.PauseMatrixRecalculation);
        Assert.Equal(1, target.RecalculateAllMatricesCalls);
        Assert.Equal(
            [
                "pause:begin",
                "close:failing:paused=True",
                "pause:end",
                "recalculate",
            ],
            target.LifecycleEvents);
    }

    private sealed class AsyncFakeArchiveSession : IArchiveSession
    {
        public bool HasArchive { get; set; } = true;
        public string CurrentFilePath { get; set; } = string.Empty;
        public string LevelName { get; set; } = string.Empty;
        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public bool AutoLayers { get; set; }
        public bool UnsavedChanges { get; set; }
        public bool Targeted { get; set; }
        public bool HasSelectedAssets { get; set; }
        public int SelectedLayerIndex { get; set; }

        public IEnumerable<AssetHost> Hosts => [];
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<AssetHost> SelectedHosts => [];
        public IEnumerable<uint> SelectedAssetIDs => [];

        public Func<CancellationToken, Task> OnCloseAsync { get; set; }
        public int SyncCloseCalls { get; private set; }
        public int AsyncCloseCalls { get; private set; }
        public CancellationToken LastCloseToken { get; private set; }

        public bool ContainsAsset(uint assetID) => false;
        public bool IsSameArchive(Archive other) => false;
        public void BeginTransaction() { }
        public void EndTransaction() { }
        public IDisposable BeginTransactionScope() => null;
        public void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard) { }
        public void CollectReferencedTransformHosts(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs, ICollection<AssetHost> destination) { }
        public void HideAssets(IEnumerable<uint> assetIDs) { }
        public void CloseArchiveEditor() => SyncCloseCalls++;

        public Task CloseArchiveEditorAsync(CancellationToken cancellationToken = default)
        {
            AsyncCloseCalls++;
            LastCloseToken = cancellationToken;
            return OnCloseAsync != null ? OnCloseAsync(cancellationToken) : Task.CompletedTask;
        }
    }

    private sealed class AsyncSessionProjectTarget : IProjectWorkspaceTarget
    {
        public List<IArchiveSession> Sessions { get; } = [];
        public IEnumerable<IArchiveSession> OpenSessions => Sessions;
        public FakeVisibilityRegistry FakeVisibility { get; } = new();
        public IAssetVisibilityRegistry VisibilityRegistry => FakeVisibility;
        public bool IsDisposed { get; set; }
        public int ClearTexturesCalls { get; private set; }
        public bool PauseMatrixRecalculation { get; set; }
        public List<string> LifecycleEvents { get; } = [];
        public int RecalculateAllMatricesCalls { get; private set; }
        public int SyncVisibilityUiCalls { get; private set; }
        public List<(int ProjectVersion, int CurrentVersion)> VersionMismatches { get; } = [];
        public List<string> MissingFiles { get; } = [];
        public List<string> OpenedArchives { get; } = [];

        public void ClearTextures() => ClearTexturesCalls++;

        public IDisposable BeginPauseMatrixRecalculation()
        {
            PauseMatrixRecalculation = true;
            LifecycleEvents.Add("pause:begin");
            return new CallbackDisposable(() =>
            {
                PauseMatrixRecalculation = false;
                LifecycleEvents.Add("pause:end");
            });
        }

        public void RecalculateAllMatrices()
        {
            RecalculateAllMatricesCalls++;
            LifecycleEvents.Add("recalculate");
        }

        public Task OpenArchiveAsync(string path, Platform? scoobyPlatform, bool showEditors, CancellationToken cancellationToken)
        {
            OpenedArchives.Add(path);
            LifecycleEvents.Add($"open:{path}");
            return Task.CompletedTask;
        }

        public void OnProjectVersionMismatch(int projectVersion, int currentVersion) =>
            VersionMismatches.Add((projectVersion, currentVersion));

        public void OnArchiveFileNotFound(string path) => MissingFiles.Add(path);

        public Vector3 CameraPosition { get; set; }
        public float CameraYaw { get; set; }
        public float CameraPitch { get; set; }
        public float CameraFieldOfView { get; set; }
        public float CameraFarPlane { get; set; }
        public Color4 BackgroundColor { get; set; }
        public RendererColors Colors { get; set; } = new();
        public Vector3 Grid { get; set; }
        public bool IsDrawingUI { get; set; }

        public void SyncVisibilityUi() => SyncVisibilityUiCalls++;

        private sealed class CallbackDisposable(Action onDispose) : IDisposable
        {
            private Action onDispose = onDispose;
            public void Dispose() => Interlocked.Exchange(ref onDispose, null)?.Invoke();
        }
    }

    [Fact]
    public async Task ApplyProjectAsync_AwaitsAsyncSessionCloseBeforeOpeningNewArchives()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var target = new AsyncSessionProjectTarget();
        var closeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowCloseFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var asyncSession = new AsyncFakeArchiveSession
        {
            CurrentFilePath = "/levels/old.hip",
            OnCloseAsync = async _ =>
            {
                target.LifecycleEvents.Add("close-async:begin");
                closeEntered.SetResult();
                await allowCloseFinish.Task;
                target.LifecycleEvents.Add("close-async:end");
            }
        };
        target.Sessions.Add(asyncSession);

        var project = new ProjectJson
        {
            version = ProjectJson.getCurrentVersion,
            hipPaths = ["/levels/new.hip"],
        };

        using var cts = new CancellationTokenSource();
        Task applyTask = coordinator.ApplyProjectAsync(
            project,
            target,
            showEditors: false,
            fileExists: _ => true,
            cancellationToken: cts.Token);

        await closeEntered.Task;
        Assert.Empty(target.OpenedArchives);
        Assert.Equal(0, asyncSession.SyncCloseCalls);
        Assert.Equal(1, asyncSession.AsyncCloseCalls);
        Assert.Equal(cts.Token, asyncSession.LastCloseToken);

        allowCloseFinish.SetResult();
        await applyTask;

        Assert.Equal(
            [
                "pause:begin",
                "close-async:begin",
                "close-async:end",
                "open:/levels/new.hip",
                "pause:end",
                "recalculate",
            ],
            target.LifecycleEvents);
        Assert.False(target.PauseMatrixRecalculation);
        Assert.Equal(1, target.RecalculateAllMatricesCalls);
    }

    [Fact]
    public async Task ApplyProjectAsync_CanceledDuringTeardown_SuppressesMissingFileDialogAndPostLoadUpdates()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var target = new AsyncSessionProjectTarget
        {
            CameraPosition = new Vector3(9, 9, 9),
            CameraYaw = 45f,
            IsDrawingUI = false,
        };

        using var cts = new CancellationTokenSource();
        var asyncSession = new AsyncFakeArchiveSession
        {
            CurrentFilePath = "/levels/old.hip",
            OnCloseAsync = _ =>
            {
                cts.Cancel();
                return Task.CompletedTask;
            }
        };
        target.Sessions.Add(asyncSession);

        var project = new ProjectJson
        {
            version = ProjectJson.getCurrentVersion,
            hipPaths = ["/levels/missing.hip", "/levels/also_missing.hip"],
            CamPos = new Vector3(1, 2, 3),
            Yaw = 15f,
            isDrawingUI = true,
            dontRender = new Dictionary<string, bool> { ["CAM "] = true },
        };

        await coordinator.ApplyProjectAsync(
            project,
            target,
            showEditors: false,
            fileExists: _ => false,
            cancellationToken: cts.Token);

        Assert.Empty(target.MissingFiles);
        Assert.Empty(target.OpenedArchives);
        Assert.False(target.PauseMatrixRecalculation);
        Assert.Equal(0, target.RecalculateAllMatricesCalls);
        Assert.Equal(0, target.SyncVisibilityUiCalls);
        Assert.Null(target.FakeVisibility.ImportedFlags);
        Assert.Equal(new Vector3(9, 9, 9), target.CameraPosition);
        Assert.Equal(45f, target.CameraYaw);
        Assert.False(target.IsDrawingUI);
    }

    [Fact]
    public async Task ApplyProjectAsync_PreCanceledToken_SkipsPromptsAndUpdates()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var target = new AsyncSessionProjectTarget();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var project = new ProjectJson
        {
            version = ProjectJson.getCurrentVersion - 1,
            hipPaths = ["/levels/missing.hip"],
        };

        await coordinator.ApplyProjectAsync(
            project,
            target,
            showEditors: false,
            fileExists: _ => false,
            cancellationToken: cts.Token);

        Assert.Empty(target.VersionMismatches);
        Assert.Equal(0, target.ClearTexturesCalls);
        Assert.Empty(target.MissingFiles);
        Assert.Equal(0, target.RecalculateAllMatricesCalls);
        Assert.Equal(0, target.SyncVisibilityUiCalls);
    }

    [Theory]
    [InlineData(@"\\server\share\a.hip")]
    [InlineData("//server/share/a.hip")]
    [InlineData(@"\/server\share\a.hip")]
    [InlineData(@"/\server\share\a.hip")]
    [InlineData(@"\\?\UNC\server\share\a.hip")]
    [InlineData(@"\\.\UNC\server\share\a.hip")]
    [InlineData(@"\\?\unc\server\share\a.hip")]
    [InlineData(@"\\.\unc\server\share\a.hip")]
    [InlineData("//?/UNC/server/share/a.hip")]
    [InlineData(@"\/.\unc\server/share/a.hip")]
    [InlineData(@"\??\UNC\server\share\a.hip")]
    [InlineData(@"\??/unc/server/share/a.hip")]
    [InlineData("file://server/share/a.hip")]
    [InlineData("FILE://server/share/a.hip")]
    [InlineData(@"   \\server\share\a.hip   ")]
    [InlineData("\t //server/share/a.hip \r\n")]
    [InlineData("  file://server/share/a.hip  ")]
    public void IsNetworkOrUncPath_RejectsUncAndNetworkPaths(string path)
    {
        Assert.True(ProjectJson.IsNetworkOrUncPath(path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"C:\Mods\a.hip")]
    [InlineData(@"Z:\Mods\a.hip")]
    [InlineData(@"relative\a.hip")]
    [InlineData("relative/a.hip")]
    [InlineData("/levels/a.hip")]
    [InlineData("file:///C:/Mods/a.hip")]
    public void IsNetworkOrUncPath_AllowsLocalMappedRelativeAndEmptyPaths(string path)
    {
        Assert.False(ProjectJson.IsNetworkOrUncPath(path));
    }

    [Fact]
    public async Task ApplyProjectAsync_SkipsUncEntriesWithoutTouchingFilesystem_AndLoadsValidEntries()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var target = new FakeProjectTarget();
        var fileExistsCalls = new List<string>();

        var project = new ProjectJson
        {
            version = ProjectJson.getCurrentVersion,
            hipPaths =
            [
                @"\\attacker\share\evil.hip",
                "Empty",
                @"C:\Mods\valid.hip",
                "//attacker/share/evil2.hip",
                @"\\?\UNC\attacker\share\evil3.hip",
                "file://attacker/share/evil4.hip",
                @"Z:\Mapped\valid2.hip",
            ],
            scoobyPlatforms = [null, null, Platform.GameCube, null, null, null, Platform.Xbox],
        };

        await coordinator.ApplyProjectAsync(
            project,
            target,
            showEditors: true,
            fileExists: path =>
            {
                fileExistsCalls.Add(path);
                return true;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                @"\\attacker\share\evil.hip",
                "//attacker/share/evil2.hip",
                @"\\?\UNC\attacker\share\evil3.hip",
                "file://attacker/share/evil4.hip",
            ],
            target.BlockedNetworkPaths);
        Assert.Equal([@"C:\Mods\valid.hip", @"Z:\Mapped\valid2.hip"], fileExistsCalls);
        Assert.Equal(
            [
                (@"C:\Mods\valid.hip", (Platform?)Platform.GameCube, true),
                (@"Z:\Mapped\valid2.hip", (Platform?)Platform.Xbox, true),
            ],
            target.OpenedArchives);
        Assert.Empty(target.MissingFiles);
    }

    [Fact]
    public async Task ApplyProjectAsync_NullHipPaths_DoesNotThrow_AndAppliesProjectState()
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var target = new FakeProjectTarget();

        var project = new ProjectJson
        {
            version = ProjectJson.getCurrentVersion,
            hipPaths = null,
            scoobyPlatforms = null,
            CamPos = new Vector3(4, 5, 6),
            isDrawingUI = true,
        };

        await coordinator.ApplyProjectAsync(
            project,
            target,
            showEditors: true,
            fileExists: _ => throw new InvalidOperationException("fileExists should not be called when hipPaths is null"),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(target.OpenedArchives);
        Assert.Empty(target.MissingFiles);
        Assert.Empty(target.BlockedNetworkPaths);
        Assert.Equal(new Vector3(4, 5, 6), target.CameraPosition);
        Assert.True(target.IsDrawingUI);
        Assert.Equal(1, target.RecalculateAllMatricesCalls);
        Assert.Equal(1, target.SyncVisibilityUiCalls);
    }

    [Theory]
    [InlineData(@"\\attacker\share\project.json")]
    [InlineData("//attacker/share/project.json")]
    [InlineData(@"\\?\UNC\attacker\share\project.json")]
    [InlineData("file://attacker/share/project.json")]
    [InlineData(@"  \/attacker\share\project.json  ")]
    public void ApplySettings_AutoloadUncLastProjectPath_BlocksWithoutCallingFileExistsOrApplyProject(string uncProjectPath)
    {
        var coordinator = new SettingsAndProjectCoordinator();
        var target = new FakeSettingsTarget();
        var settings = new IPSettings
        {
            AutoloadOnStartup = true,
            LastProjectPath = uncProjectPath,
        };

        bool fileExistsCalled = false;
        bool applyProjectCalled = false;

        coordinator.ApplySettings(
            settings,
            target,
            commandLineArgs: ["IndustrialPark.exe"],
            fileExists: _ =>
            {
                fileExistsCalled = true;
                return true;
            },
            applyProject: (_, _) => applyProjectCalled = true);

        Assert.False(fileExistsCalled);
        Assert.False(applyProjectCalled);
        Assert.Equal([uncProjectPath], target.BlockedProjectNetworkPaths);
    }
}
