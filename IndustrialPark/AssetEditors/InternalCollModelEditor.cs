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

        public InternalCollModelEditor(AssetRenderWareModel asset, ArchiveEditor archive) : base(asset, archive)
        {
            InitializeComponent();
            FormClosing += (_, _) =>
            {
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
            if (operationRunner.IsRunning)
                return;

            (bool ok, ExportFormatDescription format, string textureExtension) = ChooseTarget.GetTarget();

            if (!ok)
                return;

            SaveFileDialog a = new SaveFileDialog()
            {
                FileName = asset.assetName,
                Filter = format == null ? "RenderWare DFF|*.dff" : format.Description + "|*." + format.FileExtension,
            };

            if (a.ShowDialog() != DialogResult.OK)
                return;

            string fileName = a.FileName;
            byte[] assetData = asset.Data;

            using var progressBar = new ProgressBar("Exporting Collision Model", cancellable: true);
            progressBar.CancelRequested += (_, _) => operationRunner.Cancel();
            progressBar.ReportProgress(OperationProgress.Indeterminate($"Exporting {asset.assetName}..."));
            progressBar.Show(this);

            Enabled = false;
            try
            {
                await operationRunner.RunAsync(async (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (format == null)
                        await File.WriteAllBytesAsync(fileName, assetData, ct).ConfigureAwait(false);
                    else
                        ExportAssimp(Path.ChangeExtension(fileName, format.FileExtension), ReadFileMethods.ReadRenderWareFile(assetData), true, format, textureExtension, Matrix.Identity);
                }, progressBar.CreateProgress(), progressBar.CancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show($"Unable to export collision model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!progressBar.IsDisposed)
                    progressBar.Close();
                if (!IsDisposed)
                    Enabled = true;
            }
        }

        private async void importButton_Click(object sender, EventArgs e)
        {
            if (operationRunner.IsRunning)
                return;

            OpenFileDialog openFile = new OpenFileDialog()
            {
                Filter = GetImportFilter(),
            };

            if (openFile.ShowDialog() != DialogResult.OK)
                return;

            string fileName = openFile.FileName;
            RWVersion rwVersion = asset.RenderWareVersion;

            using var progressBar = new ProgressBar("Importing Collision Model", cancellable: true);
            progressBar.CancelRequested += (_, _) => operationRunner.Cancel();
            progressBar.ReportProgress(OperationProgress.Indeterminate($"Converting {Path.GetFileName(fileName)}..."));
            progressBar.Show(this);

            Enabled = false;
            try
            {
                byte[] newData = await operationRunner.RunAsync((_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return Task.FromResult(ReadFileMethods.ExportRenderWareFile(CreateCollDFFFromAssimp(fileName), rwVersion));
                }, progressBar.CreateProgress(), progressBar.CancellationToken);

                if (!IsDisposed)
                {
                    asset.Data = newData;
                    UpdateStats();
                    asset.InvokePropertyChanged(true);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show($"Unable to import collision model: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!progressBar.IsDisposed)
                    progressBar.Close();
                if (!IsDisposed)
                    Enabled = true;
            }
        }

        private async void buildCollTreeButton_Click(object sender, EventArgs e)
        {
            if (operationRunner.IsRunning)
                return;

            byte[] originalData = asset.Data;
            GameVersion game = asset.game;
            bool isNative = asset.IsNativeData;

            using var progressBar = new ProgressBar("Building Collision Tree", cancellable: true);
            progressBar.CancelRequested += (_, _) => operationRunner.Cancel();
            progressBar.ReportProgress(OperationProgress.Indeterminate($"Building collision tree for {asset.assetName}..."));
            progressBar.Show(this);

            Enabled = false;
            try
            {
                var (newData, _) = await operationRunner.RunAsync(
                    (_, ct) => Task.FromResult(AssetRenderWareModel.BuildCollisionTreeData(originalData, game, isNative, cancellationToken: ct)),
                    progressBar.CreateProgress(),
                    progressBar.CancellationToken);

                if (!IsDisposed)
                {
                    asset.Data = newData;
                    asset.InvokePropertyChanged(true);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
            }
            finally
            {
                if (!progressBar.IsDisposed)
                    progressBar.Close();
                if (!IsDisposed)
                    Enabled = true;
            }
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
