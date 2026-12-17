using Assimp;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Models;
using RenderWareFile;
using SharpDX;
using System;
using System.IO;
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
            progressCoordinator = WinFormsAsyncProgress.CreateCoordinator(this, operationRunner);
            FormClosing += (_, _) =>
            {
                progressCoordinator.Cancel();
                progressCoordinator.Dispose();
                operationRunner.Cancel();
                operationRunner.Dispose();
            };
            UpdateStats();
        }

        private new AssetRenderWareModel asset => (AssetRenderWareModel)base.asset;

        protected override void OnAssetReplaced()
        {
            UpdateStats();
        }

        private async void exportButton_Click(object sender, EventArgs e)
        {
            if (progressCoordinator.IsRunning)
                return;

            (bool ok, ExportFormatDescription format, string textureExtension) = ChooseTarget.GetTarget();

            if (!ok)
                return;

            using SaveFileDialog a = new SaveFileDialog()
            {
                FileName = asset.assetName,
                Filter = format == null ? "RenderWare DFF|*.dff" : format.Description + "|*." + format.FileExtension,
            };

            if (a.ShowDialog() != DialogResult.OK)
                return;

            string fileName = a.FileName;
            byte[] assetData = asset.Data;

            await progressCoordinator.RunAsync(
                "Exporting Collision Model",
                async (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (format == null)
                        await File.WriteAllBytesAsync(fileName, assetData, ct).ConfigureAwait(false);
                    else
                        ExportAssimp(Path.ChangeExtension(fileName, format.FileExtension), ReadFileMethods.ReadRenderWareFile(assetData), true, format, textureExtension, Matrix.Identity);
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Exporting {asset.assetName}..."),
                onError: ex => MessageBox.Show($"Unable to export collision model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        private async void importButton_Click(object sender, EventArgs e)
        {
            if (progressCoordinator.IsRunning)
                return;

            using OpenFileDialog openFile = new OpenFileDialog()
            {
                Filter = GetImportFilter(),
            };

            if (openFile.ShowDialog() != DialogResult.OK)
                return;

            string fileName = openFile.FileName;
            RWVersion rwVersion = asset.RenderWareVersion;

            await progressCoordinator.RunAsync(
                "Importing Collision Model",
                (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return Task.FromResult(ReadFileMethods.ExportRenderWareFile(CreateCollDFFFromAssimp(fileName), rwVersion));
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Converting {Path.GetFileName(fileName)}..."),
                onSuccess: newData =>
                {
                    asset.Data = newData;
                    UpdateStats();
                    asset.InvokePropertyChanged(true);
                },
                onError: ex => MessageBox.Show($"Unable to import collision model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        private async void buildCollTreeButton_Click(object sender, EventArgs e)
        {
            if (progressCoordinator.IsRunning)
                return;

            byte[] originalData = asset.Data;
            GameVersion game = asset.game;
            bool isNative = asset.IsNativeData;

            await progressCoordinator.RunAsync(
                "Building Collision Tree",
                (_, ct) => Task.FromResult(AssetRenderWareModel.BuildCollisionTreeData(originalData, game, isNative, cancellationToken: ct)),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Building collision tree for {asset.assetName}..."),
                onSuccess: result =>
                {
                    asset.Data = result.Data;
                    asset.InvokePropertyChanged(true);
                },
                onError: ex => MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Exclamation));
        }

        private void removeCollTreeButton_Click(object sender, EventArgs e)
        {
            asset.RemoveCollisionTree();
            asset.InvokePropertyChanged(true);
        }

        private void UpdateStats()
        {
            var model = Program.Renderer?.Assets?.GetModelFromRenderingDictionary(asset.assetID);
            numVertsLabel.Text = (model?.vertexAmount ?? 0).ToString();
            numTrisLabel.Text = (model?.triangleAmount ?? 0).ToString();
        }
    }
}
