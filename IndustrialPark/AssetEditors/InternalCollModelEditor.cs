using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.Models;
using RenderWareFile;
using SharpDX;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.ArchiveEditors;
using static IndustrialPark.Models.Assimp_IO;

namespace IndustrialPark.AssetEditors
{
    public partial class InternalCollModelEditor : InternalEditor
    {
        private readonly AsyncOperationRunner operationRunner = new();
        private readonly AsyncProgressCoordinator progressCoordinator;

        public InternalCollModelEditor(AssetRenderWareModel asset, ArchiveEditor archive) : base(asset, archive)
        {
            InitializeComponent();
            progressCoordinator = Lifecycle.Track(WinFormsAsyncProgress.CreateCoordinator(this, operationRunner));
            Lifecycle.Track(operationRunner);
            UpdateStats();
            SetupCollButton();
        }

        private new AssetRenderWareModel asset => (AssetRenderWareModel)base.asset;

        protected internal override bool IsModalActionBusy => progressCoordinator?.IsRunning ?? false;

        protected override void OnAssetReplaced()
        {
            UpdateStats();
            SetupCollButton();
        }

        public override void RefreshPropertyGrid()
        {
            MarshalToUiThread(() =>
            {
                if (Lifecycle.IsClosed || IsDisposed || Disposing)
                    return;

                UpdateStats();
                SetupCollButton();
            });
        }

        private async void exportButton_Click(object sender, EventArgs e)
        {
            if (!InternalEditorActionHelper.CanStartModalAction(
                    Lifecycle.IsClosed,
                    IsDisposed || Disposing,
                    IsModalActionBusy,
                    assetHost))
                return;

            EditorModalContext context = CaptureModalContext();

            (bool ok, ExportFormatDescription format, string textureExtension) = ChooseTarget.GetTarget(this);

            if (!ok || !CanContinueModalAction(context))
                return;

            using SaveFileDialog a = new SaveFileDialog()
            {
                FileName = asset.assetName,
                Filter = ModelExportAndCollisionCoordinator.BuildExportDialogFilter(format),
            };

            if (ShowModalDialog(a) != DialogResult.OK)
                return;

            if (!CanContinueModalAction(context))
                return;

            string fileName = a.FileName;
            string assetName = asset.assetName;
            byte[] assetData = asset.Data?.ToArray();
            AssetType assetType = asset.assetType;

            await RunExportCollisionModelAsync(
                assetName,
                (p, ct) => ModelExportAndCollisionCoordinator.ExportModelAsync(
                    fileName,
                    assetData,
                    assetType,
                    format,
                    textureExtension,
                    allowBspToObj: false,
                    progress: p,
                    cancellationToken: ct),
                ex => MessageBox.Show(this, $"Unable to export collision model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                modalContext: context);
        }

        internal Task<AsyncProgressResult<bool>> RunExportCollisionModelAsync(
            string assetName,
            Func<IProgress<OperationProgress>, CancellationToken, Task> exportAsync,
            Action<Exception> onError,
            EditorModalContext? modalContext = null) =>
            RunAssetGuardedAsync(
                progressCoordinator,
                "Exporting Collision Model",
                exportAsync,
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Exporting {assetName}..."),
                onError: onError,
                modalContext: modalContext);

        private async void importButton_Click(object sender, EventArgs e)
        {
            if (!InternalEditorActionHelper.CanStartModalAction(
                    Lifecycle.IsClosed,
                    IsDisposed || Disposing,
                    IsModalActionBusy,
                    assetHost))
                return;

            EditorModalContext context = CaptureModalContext();

            using OpenFileDialog openFile = new OpenFileDialog()
            {
                Filter = GetImportFilter(),
            };

            if (ShowModalDialog(openFile) != DialogResult.OK)
                return;

            if (!CanContinueModalAction(context))
                return;

            string fileName = openFile.FileName;
            RWVersion rwVersion = asset.RenderWareVersion;

            await RunImportCollisionModelAsync(
                Path.GetFileName(fileName),
                (_, ct) => ModelExportAndCollisionCoordinator.ConvertCollisionModelAsync(fileName, rwVersion, ct),
                ex => MessageBox.Show(this, $"Unable to import collision model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                modalContext: context);
        }

        internal Task<AsyncProgressResult<byte[]>> RunImportCollisionModelAsync(
            string displayName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<byte[]>> convertAsync,
            Action<Exception> onError,
            EditorModalContext? modalContext = null) =>
            RunAssetGuardedAsync(
                progressCoordinator,
                "Importing Collision Model",
                convertAsync,
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Converting {displayName}..."),
                onSuccess: newData =>
                {
                    asset.Data = newData;
                    asset.InvokePropertyChanged(true);
                    UpdateStats();
                    SetupCollButton();
                },
                onError: onError,
                modalContext: modalContext);

        private void SetupCollButton()
        {
            var states = ModelExportAndCollisionCoordinator.GetCollisionButtonStates(asset.IsNativeData, asset.HasCollisionPLG);
            buildCollTreeButton.Enabled = states.BuildEnabled;
            removeCollTreeButton.Enabled = states.RemoveEnabled;
        }

        private async void buildCollTreeButton_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    IsModalActionBusy,
                    assetHost))
                return;

            EditorModalContext context = CaptureModalContext();
            byte[] originalData = asset.Data?.ToArray();
            string assetName = asset.assetName;
            GameVersion game = asset.game;
            bool isNative = asset.IsNativeData;

            await RunBuildCollisionTreeAsync(
                assetName,
                (_, ct) => ModelExportAndCollisionCoordinator.BuildCollisionTreeAsync(originalData, game, isNative, ct),
                ex => MessageBox.Show(this, ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Exclamation),
                modalContext: context);
        }

        internal Task<AsyncProgressResult<(byte[] Data, RWVersion RenderWareVersion)>> RunBuildCollisionTreeAsync(
            string assetName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<(byte[] Data, RWVersion RenderWareVersion)>> buildAsync,
            Action<Exception> onError,
            EditorModalContext? modalContext = null) =>
            RunAssetGuardedAsync(
                progressCoordinator,
                "Building Collision Tree",
                buildAsync,
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Building collision tree for {assetName}..."),
                onSuccess: result =>
                {
                    asset.Data = result.Data;
                    asset.InvokePropertyChanged(true);
                    SetupCollButton();
                },
                onError: onError,
                modalContext: modalContext);

        private async void removeCollTreeButton_Click(object sender, EventArgs e)
        {
            if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    IsModalActionBusy,
                    assetHost))
                return;

            EditorModalContext context = CaptureModalContext();
            byte[] originalData = asset.Data?.ToArray();
            string assetName = asset.assetName;

            await RunRemoveCollisionTreeAsync(
                assetName,
                (_, ct) => ModelExportAndCollisionCoordinator.RemoveCollisionTreeAsync(originalData, ct),
                ex => MessageBox.Show(this, $"Unable to remove collision tree: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                modalContext: context);
        }

        internal Task<AsyncProgressResult<(byte[] Data, RWVersion RenderWareVersion)>> RunRemoveCollisionTreeAsync(
            string assetName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<(byte[] Data, RWVersion RenderWareVersion)>> removeAsync,
            Action<Exception> onError,
            EditorModalContext? modalContext = null) =>
            RunAssetGuardedAsync(
                progressCoordinator,
                "Removing Collision Tree",
                removeAsync,
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Removing collision tree from {assetName}..."),
                onSuccess: result =>
                {
                    asset.Data = result.Data;
                    asset.InvokePropertyChanged(true);
                    SetupCollButton();
                },
                onError: onError,
                modalContext: modalContext);

        private void UpdateStats()
        {
            var model = Program.Renderer?.Assets?.GetModelFromRenderingDictionary(asset.assetID);
            var stats = ModelExportAndCollisionCoordinator.FormatCollisionStats(model?.vertexAmount, model?.triangleAmount);
            numVertsLabel.Text = stats.VertexCountText;
            numTrisLabel.Text = stats.TriangleCountText;
        }
    }
}
