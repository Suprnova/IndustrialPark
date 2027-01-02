using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public partial class AddMultipleAssets : Form
    {
        private const string CustomOptionLabel = "Custom";
        private readonly GameVersion game;
        private readonly Platform platform;
        private readonly IRawAssetFileLoader rawAssetFileLoader;
        private readonly CancellationTokenSource loadCts = new();
        private readonly int normalClientHeight;
        private bool isLoadingFiles;
        private bool loadCtsDisposed;

        internal bool IsLoadCtsDisposed => loadCtsDisposed;
        internal CancellationToken LoadCancellationToken => loadCts.Token;

        public AddMultipleAssets() : this(GameVersion.BFBB, Platform.GameCube, null)
        {
        }

        public AddMultipleAssets(GameVersion game, Platform platform, IRawAssetFileLoader rawAssetFileLoader = null)
        {
            this.game = game;
            this.platform = platform;
            this.rawAssetFileLoader = rawAssetFileLoader ?? FileSystemRawAssetFileLoader.Instance;

            InitializeComponent();

            comboBoxAssetTypes.Items.AddRange(Enum.GetValues<AssetType>().OrderBy(f => f.ToString()).Cast<object>().ToArray());
            comboBoxAssetTypes.Items.Add(CustomOptionLabel);

            buttonOK.Enabled = false;
            normalClientHeight = ClientSize.Height;
        }

        internal sealed class AddMultipleAssetsState
        {
            private readonly List<string> sourceFileNames = [];
            private readonly List<string> assetNames = [];
            private readonly List<byte[]> assetData = [];

            public AssetType? AssetType { get; private set; }
            public bool IsCustomType { get; private set; }
            public bool HasValidAssetType =>
                IsCustomType || (AssetType.HasValue && AssetType.Value != default);
            public IReadOnlyList<string> AssetNames => assetNames;
            public IReadOnlyList<byte[]> AssetData => assetData;
            public bool CanConfirm => assetNames.Count > 0 && HasValidAssetType;

            public static string FormatAssetName(string filePath, AssetType? assetType) =>
                assetType == global::EvilHop.Common.AssetType.Animation
                    ? Path.GetFileName(filePath)
                    : Path.GetFileNameWithoutExtension(filePath);

            public void AddFile(string filePath, byte[] data)
            {
                string fileName = Path.GetFileName(filePath);
                sourceFileNames.Add(fileName);
                assetNames.Add(FormatAssetName(fileName, AssetType));
                assetData.Add(data);
            }

            public void SetAssetType(AssetType? newAssetType)
            {
                AssetType = newAssetType;
                IsCustomType = false;
                SyncAssetNames();
            }

            public void SetCustomType()
            {
                AssetType = null;
                IsCustomType = true;
                SyncAssetNames();
            }

            public bool RemoveAt(int index)
            {
                if (index < 0 || index >= sourceFileNames.Count)
                    return false;

                sourceFileNames.RemoveAt(index);
                assetNames.RemoveAt(index);
                assetData.RemoveAt(index);
                return true;
            }

            private void SyncAssetNames()
            {
                assetNames.Clear();
                foreach (string fileName in sourceFileNames)
                    assetNames.Add(FormatAssetName(fileName, AssetType));
            }
        }

        private readonly AddMultipleAssetsState state = new();
        AssetFlags assetFlags = AssetFlags.None;

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!loadCtsDisposed)
                loadCts.Cancel();
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            DisposeLoadCts();
            base.OnFormClosed(e);
        }

        private void DisposeLoadCts()
        {
            if (loadCtsDisposed)
                return;

            loadCtsDisposed = true;
            try
            {
                loadCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            loadCts.Dispose();
        }

        private void SetLoadingState(bool loading)
        {
            isLoadingFiles = loading;
            buttonImportRawData.Enabled = !loading;
            comboBoxAssetTypes.Enabled = !loading;
            listBox1.Enabled = !loading;
            checkBoxOverwrite.Enabled = !loading;
            customTypeText.Enabled = !loading;
            buttonOK.Enabled = !loading && state.CanConfirm;
            UseWaitCursor = loading;
        }

        internal static bool CanStartRawDataImport(bool isLoading, bool isDisposed, bool disposing, bool loadCtsDisposed) =>
            !isLoading && !isDisposed && !disposing && !loadCtsDisposed;

        internal static bool ShouldAbortRawDataImport(bool isDisposed, bool disposing, bool loadCtsDisposed, CancellationToken token) =>
            isDisposed || disposing || loadCtsDisposed || token.IsCancellationRequested;

        private async void buttonImportRawData_Click(object sender, EventArgs e)
        {
            if (!CanStartRawDataImport(isLoadingFiles, IsDisposed, Disposing, loadCtsDisposed))
                return;

            using OpenFileDialog openFileDialog = new OpenFileDialog() { Multiselect = true };

            if (openFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) != DialogResult.OK || openFileDialog.FileNames.Length == 0)
                return;

            if (!CanStartRawDataImport(isLoadingFiles, IsDisposed, Disposing, loadCtsDisposed))
                return;

            await ImportRawDataFilesAsync(openFileDialog.FileNames);
        }

        internal async Task ImportRawDataFilesAsync(string[] selectedFiles)
        {
            if (!CanStartRawDataImport(isLoadingFiles, IsDisposed, Disposing, loadCtsDisposed) || selectedFiles == null || selectedFiles.Length == 0)
                return;

            CancellationToken token = loadCts.Token;
            SetLoadingState(true);
            try
            {
                RawAssetFileLoadResult loadResult = await RawAssetFileLoaderHelper.LoadFilesAsync(
                    selectedFiles,
                    rawAssetFileLoader,
                    token);

                if (ShouldAbortRawDataImport(IsDisposed, Disposing, loadCtsDisposed, token))
                    return;

                foreach (RawAssetFileLoadEntry entry in loadResult.LoadedFiles)
                    state.AddFile(entry.FilePath, entry.Data);

                UpdateListBox();

                if (loadResult.Errors.Count > 0)
                {
                    string message = loadResult.Errors.Count == 1
                        ? $"Unable to read \"{Path.GetFileName(loadResult.Errors[0].FilePath)}\": {loadResult.Errors[0].Error.Message}"
                        : $"Unable to read {loadResult.Errors.Count} file(s):\n{string.Join("\n", loadResult.Errors.Select(err => $"{Path.GetFileName(err.FilePath)}: {err.Error.Message}"))}";
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), message, "Error reading raw asset files", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error reading raw asset files: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                    SetLoadingState(false);
            }
        }

        private void UpdateListBox()
        {
            listBox1.BeginUpdate();
            try
            {
                listBox1.Items.Clear();

                foreach (string s in state.AssetNames)
                    listBox1.Items.Add(s);
            }
            finally
            {
                listBox1.EndUpdate();
            }

            buttonOK.Enabled = !isLoadingFiles && state.CanConfirm;
        }

        private void comboBoxAssetTypes_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (comboBoxAssetTypes.SelectedItem is AssetType selectedType)
            {
                state.SetAssetType(selectedType);
                assetFlags = AssetService.AssetFlagsFromAssetType(selectedType, game, platform);
            }
            else if (Equals(comboBoxAssetTypes.SelectedItem, CustomOptionLabel))
            {
                state.SetCustomType();
                assetFlags = AssetFlags.None;
            }
            else
            {
                state.SetAssetType(null);
                assetFlags = AssetFlags.None;
            }

            bool isCustomType = state.IsCustomType;
            customTypeGroup.Visible = isCustomType;
            ClientSize = new System.Drawing.Size(ClientSize.Width, normalClientHeight + (isCustomType ? customTypeGroup.Height + 7 : 0));
            label1.Visible = assetFlags == AssetFlags.None;
            UpdateListBox();
        }

        private void listBox1_KeyDown(object sender, KeyEventArgs e)
        {
            if (isLoadingFiles)
                return;

            if (e.KeyCode == Keys.Delete && state.RemoveAt(listBox1.SelectedIndex))
                UpdateListBox();
        }

        private void buttonOK_Click(object sender, EventArgs e)
        {
            if (!state.CanConfirm)
            {
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Select a valid asset type and import at least one file before confirming.", "Asset type required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                return;
            }
            if (state.IsCustomType && !AssetTypeCodeValidator.IsValidCustomTypeCode(customTypeText.Text))
            {
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Enter a custom asset type code of 1 to 4 single byte characters.", "Invalid custom type", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                return;
            }
            Close();
        }

        internal List<AssetRecord> BuildRecords(GameVersion game, Platform platform)
        {
            AssetType resolvedType;
            if (state.IsCustomType)
            {
                resolvedType = EvilHopExtensions.AssetTypeFromCode(customTypeText.Text);
            }
            else if (state.AssetType is AssetType selectedType && selectedType != default)
            {
                resolvedType = selectedType;
            }
            else
            {
                throw new InvalidOperationException("Cannot build asset records without a valid selected asset type.");
            }

            List<AssetRecord> records = new List<AssetRecord>();
            for (int i = 0; i < state.AssetNames.Count; i++)
            {
                records.Add(new AssetRecord(
                    state.AssetNames[i],
                    resolvedType,
                    assetFlags,
                    state.AssetData[i],
                    game,
                    platform,
                    customAssetTypeCode: state.IsCustomType ? customTypeText.Text : null));
            }
            return records;
        }

        public static (List<AssetRecord> Records, bool overwrite) GetAssets(GameVersion game, Platform platform, IWin32Window owner = null)
        {
            using AddMultipleAssets a = new AddMultipleAssets(game, platform);
            DialogResult d = a.ShowDialog(ModalOwnerResolver.Resolve(owner));
            if (d == DialogResult.OK)
            {
                return (a.BuildRecords(game, platform), a.checkBoxOverwrite.Checked);
            }
            return (null, false);
        }
    }
}
