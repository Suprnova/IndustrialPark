using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class MainForm
{
    internal ISettingsWorkspaceTarget CreateSettingsWorkspaceTarget() => new MainFormSettingsWorkspaceTarget(this);

    internal static bool GetShowAboutOnStartup(AboutBox aboutBox) =>
        aboutBox != null && !aboutBox.IsDisposed && !aboutBox.Disposing && aboutBox.ShowOnStartup;

    internal static bool TryOpenStartupBanner(
        string bannerPath,
        IWin32Window owner,
        Action<GameCubeBanner, string> showBanner)
    {
        if (!GameCubeBannerDialogHelper.TryImportBanner(bannerPath, out GameCubeBanner banner, out string errorMessage))
        {
            MessageBox.Show(ModalOwnerResolver.Resolve(owner), errorMessage, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        try
        {
            showBanner(banner, bannerPath);
            return true;
        }
        catch
        {
            banner?.Image?.Dispose();
            throw;
        }
    }

    private sealed class MainFormSettingsWorkspaceTarget(MainForm form) : ISettingsWorkspaceTarget
    {
        public bool ShowAboutOnStartup => GetShowAboutOnStartup(Program.AboutBox);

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

        public int DockLeftSizeInit { set => form.SetDockLeftSizeInit(value); }
        public int DockRightSizeInit { set => form.SetDockRightSizeInit(value); }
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
            _ = form.OpenStartupArchiveWorkflowAsync(archivePath);
        }

        public void OpenStartupBanner(string bannerPath)
        {
            TryOpenStartupBanner(bannerPath, form, (banner, path) =>
            {
                if (form.IsDisposed || form.Disposing)
                {
                    banner.Image?.Dispose();
                    return;
                }

                CreateGameCubeBanner b = new CreateGameCubeBanner(banner, path);
                try
                {
                    b.Show(form);
                }
                catch
                {
                    b.Dispose();
                    throw;
                }
            });
        }

        public void OnProjectNetworkPathBlocked(string projectPath) =>
            MessageBox.Show(
                $"Blocked loading project from network/UNC path \"{projectPath}\". Network paths are not allowed when loading projects.",
                "Blocked Network Path",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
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

        public IDisposable BeginPauseMatrixRecalculation() => form.BeginWorkspaceBatch(flushMatricesOnExit: false);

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

        public void OnArchiveNetworkPathBlocked(string path) =>
            MessageBox.Show(
                $"Blocked opening archive from network/UNC path \"{path}\". Network paths are not allowed when loading projects.",
                "Blocked Network Path",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);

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
            form.SyncAssetVisibilityMenuCheckStates();
            form.UpdateToolbarVisibilityButtons();
        }
    }
}
