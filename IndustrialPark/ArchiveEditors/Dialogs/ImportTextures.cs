using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using static IndustrialPark.Archives.TextureIOHelper;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public partial class ImportTextures : Form
    {
        public ImportTextures()
        {
            InitializeComponent();

            buttonOK.Enabled = false;

            listBox1.AllowDrop = true;
        }

        public static string filter => "All supported formats|*.bmp;*.png;*.gif;*.jpg;*.jpeg;*.jpe;*.jif;*.jfif;*.jfi;*.tif;*.tiff;*.rwtex|All files|*";

        private List<string> filePaths = new List<string>();

        private void buttonImportRawData_Click(object sender, EventArgs e)
        {
            using OpenFileDialog openFileDialog = new OpenFileDialog()
            {
                Multiselect = true,
                Filter = filter
            };

            if (openFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
                AddFiles(openFileDialog.FileNames);
        }

        private void UpdateListBox()
        {
            listBox1.BeginUpdate();
            try
            {
                listBox1.Items.Clear();

                foreach (string s in filePaths)
                    listBox1.Items.Add(Path.GetFileName(s));
            }
            finally
            {
                listBox1.EndUpdate();
            }

            buttonOK.Enabled = listBox1.Items.Count > 0;
        }

        private void listBox1_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete && listBox1.SelectedIndex >= 0 && listBox1.SelectedIndex < listBox1.Items.Count)
            {
                filePaths.RemoveAt(listBox1.SelectedIndex);
                UpdateListBox();
            }
        }

        private void buttonOK_Click(object sender, EventArgs e)
        {
            Close();
        }

        public static async Task<(List<AssetRecord> Records, bool overwrite)> GetAssetsAsync(
            GameVersion game,
            Platform platform,
            IWin32Window owner = null,
            CancellationToken cancellationToken = default,
            Func<bool> canShowUi = null)
        {
            if (!CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
                return (null, false);

            using ImportTextures a = new ImportTextures();
            if (a.ShowDialog(ModalOwnerResolver.Resolve(owner)) != DialogResult.OK)
                return (null, false);

            List<string> filePaths = [.. a.filePaths];
            bool appendRw3 = a.checkBoxRW3.Checked;
            bool flip = a.checkBoxFlipTextures.Checked;
            bool mipmaps = a.checkBoxMipmaps.Checked;
            bool compress = a.checkBoxCompress.Checked;
            bool transFix = a.checkBoxTransFix.Checked;
            bool overwrite = a.checkBoxOverwrite.Checked;

            using var coordinator = WinFormsAsyncProgress.CreateDialogCoordinator(owner);

            return await RunTextureImportAsync(
                coordinator,
                (progress, ct) => ImportTexturesCoordinator.ImportTexturesAsync(
                    game,
                    platform,
                    filePaths,
                    appendRw3,
                    flip,
                    mipmaps,
                    compress,
                    transFix,
                    progress,
                    ct),
                overwrite,
                owner,
                cancellationToken,
                canShowUi);
        }

        internal static bool CanShowPostAwaitUi(
            IWin32Window owner,
            CancellationToken cancellationToken,
            Func<bool> canShowUi)
        {
            if (cancellationToken.IsCancellationRequested)
                return false;

            if (canShowUi != null && !canShowUi())
                return false;

            if (owner is Control ownerControl && (ownerControl.IsDisposed || ownerControl.Disposing))
                return false;

            return true;
        }

        internal static async Task<(List<AssetRecord> Records, bool overwrite)> RunTextureImportAsync(
            AsyncProgressCoordinator coordinator,
            Func<IProgress<OperationProgress>, CancellationToken, Task<List<AssetRecord>>> importWork,
            bool overwrite,
            IWin32Window owner = null,
            CancellationToken cancellationToken = default,
            Func<bool> canShowUi = null,
            Action<string> showError = null)
        {
            ArgumentNullException.ThrowIfNull(coordinator);
            ArgumentNullException.ThrowIfNull(importWork);

            if (!CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
                return (null, false);

            showError ??= message => MessageBox.Show(ModalOwnerResolver.Resolve(owner), message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);

            AsyncProgressResult<List<AssetRecord>> outcome = await coordinator.RunAsync(
                "Importing Textures",
                importWork,
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate("Preparing texture import..."),
                cancellationToken: cancellationToken,
                onError: ex =>
                {
                    if (CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
                        showError($"Unable to import textures: {ex.Message}");
                });

            return outcome.Succeeded && !cancellationToken.IsCancellationRequested ? (outcome.Value, overwrite) : (null, false);
        }

        private void checkBoxTransFix_CheckedChanged(object sender, EventArgs e)
        {
            var flags = ImportTexturesCoordinator.ReconcileCompressionFlags(
                checkBoxTransFix.Checked,
                checkBoxCompress.Checked,
                transFixChanged: true);
            checkBoxCompress.Checked = flags.Compress;
        }

        private void checkBoxCompress_CheckedChanged(object sender, EventArgs e)
        {
            var flags = ImportTexturesCoordinator.ReconcileCompressionFlags(
                checkBoxTransFix.Checked,
                checkBoxCompress.Checked,
                transFixChanged: false);
            checkBoxTransFix.Checked = flags.TransFix;
        }

        private void listBox1_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = DragDropEffects.Copy;
            else
                e.Effect = DragDropEffects.None;
        }

        private void listBox1_DragDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
                return;
            AddFiles(files);
        }

        private void AddFiles(string[] files)
        {
            var partition = ImportTexturesCoordinator.PartitionFilesByNameLength(files);
            filePaths.AddRange(partition.Accepted);

            UpdateListBox();

            string warning = ImportTexturesCoordinator.FormatSkippedTexturesWarning(partition.Skipped);
            if (warning != null)
                MessageBox.Show(ModalOwnerResolver.Resolve(this), warning);
        }
    }
}
