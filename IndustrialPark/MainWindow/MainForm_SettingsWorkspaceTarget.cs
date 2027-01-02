using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    internal ISettingsWorkspaceTarget CreateSettingsWorkspaceTarget() => new MainFormSettingsWorkspaceTarget(this);

    private bool TryGetLiveRenderer(out SharpRenderer activeRenderer)
    {
        SharpRenderer current = renderer;
        if (current != null && !current.IsDisposed)
        {
            activeRenderer = current;
            return true;
        }

        activeRenderer = null;
        return false;
    }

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
            get => (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.SceneState != null
                ? activeRenderer.SceneState
                : SceneStateService.Default).DrawOnlyFirstMinf;
            set
            {
                if (form.drawOnlyFirstMINFReferenceToolStripMenuItem != null)
                    form.drawOnlyFirstMINFReferenceToolStripMenuItem.Checked = value;
                (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.SceneState != null
                    ? activeRenderer.SceneState
                    : SceneStateService.Default).DrawOnlyFirstMinf = value;
            }
        }

        public bool RenderBasedOnLodt
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.SceneState != null
                && activeRenderer.SceneState.RenderBasedOnLodt;
            set
            {
                if (form.useLODTForRenderingToolStripMenuItem != null)
                    form.useLODTForRenderingToolStripMenuItem.Checked = value;
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.SceneState != null)
                    activeRenderer.SceneState.RenderBasedOnLodt = value;
            }
        }

        public bool RenderBasedOnPipt
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.SceneState != null
                ? activeRenderer.SceneState.RenderBasedOnPipt
                : true;
            set
            {
                if (form.usePIPTForRenderingToolStripMenuItem != null)
                    form.usePIPTForRenderingToolStripMenuItem.Checked = value;
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.SceneState != null)
                    activeRenderer.SceneState.RenderBasedOnPipt = value;
            }
        }

        public bool DrawMvptsAsPoints
        {
            get => SceneStateService.Default.DrawMovePointsAsPoints;
            set
            {
                form.allMovePointsArePointsToolStripMenuItem.Checked = value;
                SceneStateService.Default.DrawMovePointsAsPoints = value;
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
            get => AssetFactory.PersistentShinies;
            set
            {
                form.templatesPersistentShiniesToolStripMenuItem.Checked = value;
                AssetFactory.PersistentShinies = value;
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
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.WireframeWidgets;
            set
            {
                if (form.wireframeWidgetsToolStripMenuItem != null)
                    form.wireframeWidgetsToolStripMenuItem.Checked = value;
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer))
                    activeRenderer.WireframeWidgets = value;
            }
        }

        public bool Fog
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Visibility != null
                ? !activeRenderer.Visibility.FogHidden
                : true;
            set
            {
                if (form.fogToolStripMenuItem != null)
                    form.fogToolStripMenuItem.Checked = value;
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Visibility != null)
                    activeRenderer.Visibility.FogHidden = !value;
            }
        }

        public RendererColors Colors
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer)
                ? activeRenderer.colors
                : default;
            set
            {
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer))
                    activeRenderer.colors = value;
            }
        }

        public int DockLeftSizeInit { set => form.SetDockLeftSizeInit(value); }
        public int DockRightSizeInit { set => form.SetDockRightSizeInit(value); }
        public int DockLeftSizeSave => form.DockLeftSizeSave;
        public int DockRightSizeSave => form.DockRightSizeSave;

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
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null
                ? activeRenderer.Camera.Speed
                : SharpCamera.DEFAULT_SPEED;
            set
            {
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null)
                    activeRenderer.Camera.Speed = value;
            }
        }

        public float CameraSpeedRot
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null
                ? activeRenderer.Camera.SpeedRot
                : SharpCamera.DEFAULT_SPEED_ROT;
            set
            {
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null)
                    activeRenderer.Camera.SpeedRot = value;
            }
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
                ModalOwnerResolver.Resolve(form),
                $"Blocked loading project from network/UNC path \"{projectPath}\". Network paths are not allowed when loading projects.",
                "Blocked Network Path",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
    }
}
