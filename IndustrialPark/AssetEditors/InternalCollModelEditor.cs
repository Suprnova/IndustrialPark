using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Models;
using RenderWareFile;
using SharpDX;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using static IndustrialPark.Models.Assimp_IO;

namespace IndustrialPark.ArchiveEditors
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
        }

        private new AssetRenderWareModel asset => (AssetRenderWareModel)base.asset;

        protected override void OnAssetReplaced()
        {
            UpdateStats();
        }

        private async void exportButton_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
                return;

            (bool ok, ExportFormatDescription format, string textureExtension) = ChooseTarget.GetTarget();

            if (!ok || Lifecycle.IsClosed || IsDisposed)
                return;

            using SaveFileDialog a = new SaveFileDialog()
            {
                FileName = asset.assetName,
                Filter = ModelExportAndCollisionCoordinator.BuildExportDialogFilter(format),
            };

            if (a.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed)
                return;

            string fileName = a.FileName;
            string assetName = asset.assetName;
            byte[] assetData = asset.Data?.ToArray();
            AssetType assetType = asset.assetType;

            await progressCoordinator.RunAsync(
                "Exporting Collision Model",
                (p, ct) => ModelExportAndCollisionCoordinator.ExportModelAsync(
                    fileName,
                    assetData,
                    assetType,
                    format,
                    textureExtension,
                    allowBspToObj: false,
                    progress: p,
                    cancellationToken: ct),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Exporting {assetName}..."),
                onError: ex => MessageBox.Show($"Unable to export collision model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        private async void importButton_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
                return;

            using OpenFileDialog openFile = new OpenFileDialog()
            {
                Filter = GetImportFilter(),
            };

            if (openFile.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed)
                return;

            string fileName = openFile.FileName;
            RWVersion rwVersion = asset.RenderWareVersion;
            long generation = AssetGeneration;
            AssetHost expectedHost = assetHost;

            await progressCoordinator.RunAsync(
                "Importing Collision Model",
                (_, ct) => ModelExportAndCollisionCoordinator.ConvertCollisionModelAsync(fileName, rwVersion, ct),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Converting {Path.GetFileName(fileName)}..."),
                onSuccess: newData =>
                {
                    if (!IsAssetCurrent(generation, expectedHost))
                        return;

                    asset.Data = newData;
                    UpdateStats();
                    asset.InvokePropertyChanged(true);
                },
                onError: ex =>
                {
                    if (IsAssetCurrent(generation, expectedHost))
                        MessageBox.Show($"Unable to import collision model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
        }

        private async void buildCollTreeButton_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
                return;

            byte[] originalData = asset.Data?.ToArray();
            string assetName = asset.assetName;
            GameVersion game = asset.game;
            bool isNative = asset.IsNativeData;
            long generation = AssetGeneration;
            AssetHost expectedHost = assetHost;

            await progressCoordinator.RunAsync(
                "Building Collision Tree",
                (_, ct) => ModelExportAndCollisionCoordinator.BuildCollisionTreeAsync(originalData, game, isNative, ct),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Building collision tree for {assetName}..."),
                onSuccess: result =>
                {
                    if (!IsAssetCurrent(generation, expectedHost))
                        return;

                    asset.Data = result.Data;
                    asset.InvokePropertyChanged(true);
                },
                onError: ex =>
                {
                    if (IsAssetCurrent(generation, expectedHost))
                        MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                });
        }

        private void removeCollTreeButton_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning)
                return;

            asset.RemoveCollisionTree();
            asset.InvokePropertyChanged(true);
        }

        private void UpdateStats()
        {
            var model = Program.Renderer?.Assets?.GetModelFromRenderingDictionary(asset.assetID);
            var stats = ModelExportAndCollisionCoordinator.FormatCollisionStats(model?.vertexAmount, model?.triangleAmount);
            numVertsLabel.Text = stats.VertexCountText;
            numTrisLabel.Text = stats.TriangleCountText;
        }
    }
}
