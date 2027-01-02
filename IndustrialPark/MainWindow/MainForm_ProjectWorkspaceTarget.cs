using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    internal IProjectWorkspaceTarget CreateProjectWorkspaceTarget() => new MainFormProjectWorkspaceTarget(this);

    private sealed class MainFormProjectWorkspaceTarget(MainForm form) : IProjectWorkspaceTarget
    {
        public IEnumerable<IArchiveSession> OpenSessions => form.archiveSessionsProvider();
        public IAssetVisibilityRegistry VisibilityRegistry => form.visibilityRegistry;
        public bool IsDisposed => form.IsDisposed || form.Disposing;

        public void ClearTextures() => Program.TextureManager.ClearTextures();

        public bool PauseMatrixRecalculation
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Assets != null
                && activeRenderer.Assets.PauseMatrixRecalculation;
            set
            {
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Assets != null)
                    activeRenderer.Assets.PauseMatrixRecalculation = value;
            }
        }

        public IDisposable BeginPauseMatrixRecalculation() => form.BeginWorkspaceBatch(flushMatricesOnExit: false);

        public void RecalculateAllMatrices()
        {
            if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Assets != null)
                activeRenderer.Assets.RecalculateAllMatrices(activeRenderer);
        }

        public Task OpenArchiveAsync(string path, Platform? scoobyPlatform, bool showEditors, CancellationToken cancellationToken) =>
            form.AddArchiveEditorAsync(path, scoobyPlatform, showEditors, recalculateMatrices: false, cancellationToken: cancellationToken);

        public void OnProjectVersionMismatch(int projectVersion, int currentVersion) =>
            MessageBox.Show(
                ModalOwnerResolver.Resolve(form),
                "You are trying to open a project file made with a different version of Industrial Park. The program will attempt to load the project, but there is a chance it will not load properly.",
                "Warning",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);

        public void OnArchiveFileNotFound(string path) =>
            MessageBox.Show(
                ModalOwnerResolver.Resolve(form),
                "Error opening " + path + ": file not found",
                "File not Found",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);

        public void OnArchiveNetworkPathBlocked(string path) =>
            MessageBox.Show(
                ModalOwnerResolver.Resolve(form),
                $"Blocked opening archive from network/UNC path \"{path}\". Network paths are not allowed when loading projects.",
                "Blocked Network Path",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);

        public SharpDX.Vector3 CameraPosition
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null
                ? activeRenderer.Camera.Position
                : SharpDX.Vector3.Zero;
            set
            {
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null)
                    activeRenderer.Camera.SetPosition(value);
            }
        }

        public float CameraYaw
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null
                ? activeRenderer.Camera.Yaw
                : 0f;
            set
            {
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null)
                    activeRenderer.Camera.Yaw = value;
            }
        }

        public float CameraPitch
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null
                ? activeRenderer.Camera.Pitch
                : 0f;
            set
            {
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null)
                    activeRenderer.Camera.Pitch = value;
            }
        }

        public float CameraFieldOfView
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null
                ? activeRenderer.Camera.FieldOfView
                : SharpCamera.DEFAULT_FOV;
            set
            {
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null)
                    activeRenderer.Camera.FieldOfView = value;
            }
        }

        public float CameraFarPlane
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null
                ? activeRenderer.Camera.FarPlane
                : SharpCamera.DEFAULT_FAR_PLANE;
            set
            {
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.Camera != null)
                    activeRenderer.Camera.FarPlane = value;
            }
        }

        public SharpDX.Color4 BackgroundColor
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer)
                ? activeRenderer.backgroundColor
                : SharpRenderer.defaultBackgroundColor;
            set
            {
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer))
                    activeRenderer.backgroundColor = value;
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

        public SharpDX.Vector3 Grid
        {
            get => form.gizmoManager.Grid;
            set => form.gizmoManager.Grid = value;
        }

        public bool IsDrawingUI
        {
            get => form.TryGetLiveRenderer(out SharpRenderer activeRenderer) && activeRenderer.isDrawingUI;
            set
            {
                if (form.uIModeToolStripMenuItem != null)
                    form.uIModeToolStripMenuItem.Checked = value;
                if (form.TryGetLiveRenderer(out SharpRenderer activeRenderer))
                    activeRenderer.isDrawingUI = value;
            }
        }

        public void SyncVisibilityUi()
        {
            form.SyncAssetVisibilityMenuCheckStates();
            form.UpdateToolbarVisibilityButtons();
        }
    }
}
