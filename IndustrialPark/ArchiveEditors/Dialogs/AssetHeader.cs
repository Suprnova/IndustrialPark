using IndustrialPark.Archives;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class AssetHeader : Form
    {
        private const string CustomOptionLabel = "Custom";
        internal const AssetFlags CheckboxFlagsMask =
            AssetFlags.SourceFile | AssetFlags.SourceVirtual | AssetFlags.ReadTransform | AssetFlags.WriteTransform;

        private readonly GameVersion game;
        private readonly Platform platform;
        private readonly IRawAssetFileLoader rawAssetFileLoader;
        private readonly CancellationTokenSource loadCts = new();
        private AssetFlags preservedNonCheckboxFlags = AssetFlags.None;
        private bool programIsChangingStuff = false;
        private bool isLoadingRawData;
        private bool loadCtsDisposed;
        private bool hasRawData;
        private bool hasSelectedAssetType;
        private bool hasValidAssetID;
        private bool hasValidChecksum;
        System.Drawing.Color defaultColor;
        private int normalClientHeight;
        private string originalCustomCode;
        private bool isCustomType;

        internal bool IsLoadCtsDisposed => loadCtsDisposed;
        internal CancellationToken LoadCancellationToken => loadCts.Token;

        public AssetHeader() : this(GameVersion.BFBB, Platform.GameCube, null)
        {
        }

        public AssetHeader(GameVersion game, Platform platform, IRawAssetFileLoader rawAssetFileLoader = null)
        {
            this.game = game;
            this.platform = platform;
            this.rawAssetFileLoader = rawAssetFileLoader ?? FileSystemRawAssetFileLoader.Instance;

            InitializeComponent();

            comboBoxAssetTypes.BeginUpdate();
            try
            {
                foreach (AssetType o in Enum.GetValues<AssetType>().OrderBy(f => f.ToString()))
                    comboBoxAssetTypes.Items.Add(new AssetTypeContainer(o));
                comboBoxAssetTypes.Items.Add(CustomOptionLabel);
            }
            finally
            {
                comboBoxAssetTypes.EndUpdate();
            }

            defaultColor = textBoxAssetID.BackColor;
            hasRawData = false;
            hasSelectedAssetType = false;
            hasValidAssetID = false;
            hasValidChecksum = true;
            programIsChangingStuff = true;
            textBoxChecksum.Text = "0x00000000";
            programIsChangingStuff = false;
            UpdateConfirmButtonState();
            InitializeCustomTypeEditor(null);
        }

        public AssetHeader(AssetRecord record)
            : this(record, record?.Game ?? GameVersion.BFBB, record?.Platform ?? Platform.GameCube, null)
        {
        }

        public AssetHeader(AssetRecord record, GameVersion game, Platform platform, IRawAssetFileLoader rawAssetFileLoader = null)
        {
            this.game = game;
            this.platform = platform;
            this.rawAssetFileLoader = rawAssetFileLoader ?? FileSystemRawAssetFileLoader.Instance;

            InitializeComponent();
            hasRawData = true;
            hasSelectedAssetType = true;
            hasValidAssetID = true;
            hasValidChecksum = true;

            programIsChangingStuff = true;

            if (record.AssetType == AssetType.Texture || record.AssetType == AssetType.StreamingTexture)
            {
                comboBoxAssetTypes.Items.Add(new AssetTypeContainer(AssetType.Texture));
                comboBoxAssetTypes.Items.Add(new AssetTypeContainer(AssetType.StreamingTexture));

                comboBoxAssetTypes.SelectedIndex = record.AssetType == AssetType.Texture ? 0 : 1;
            }
            //else if (record.AssetType == AssetType.Sound || record.AssetType == AssetType.StreamingSound)
            //{
            //    comboBoxAssetTypes.Items.Add(new AssetTypeContainer(AssetType.Sound));
            //    comboBoxAssetTypes.Items.Add(new AssetTypeContainer(AssetType.StreamingSound));
            //}
            else if (record.AssetType == AssetType.SimpleObject || record.AssetType == EvilHopExtensions.AssetTypeTrack)
            {
                comboBoxAssetTypes.Items.Add(new AssetTypeContainer(AssetType.SimpleObject));
                comboBoxAssetTypes.Items.Add(new AssetTypeContainer(EvilHopExtensions.AssetTypeTrack));

                comboBoxAssetTypes.SelectedIndex = record.AssetType == AssetType.SimpleObject ? 0 : 1;
            }
            else
            {
                comboBoxAssetTypes.Items.Add(new AssetTypeContainer(record.AssetKind));
                comboBoxAssetTypes.SelectedIndex = 0;
            }

            defaultColor = textBoxAssetID.BackColor;

            textBoxAssetID.Text = "0x" + record.AssetID.ToString("X8");
            preservedNonCheckboxFlags = ExtractPreservedFlags(record.Flags);
            checkSourceFile.Checked = (record.Flags & AssetFlags.SourceFile) != 0;
            checkSourceVirtual.Checked = (record.Flags & AssetFlags.SourceVirtual) != 0;
            checkReadT.Checked = (record.Flags & AssetFlags.ReadTransform) != 0;
            checkWriteT.Checked = (record.Flags & AssetFlags.WriteTransform) != 0;

            assetID = record.AssetID;
            assetKind = record.AssetKind;
            assetName = record.AssetName ?? "";
            assetFileName = record.AssetFileName ?? "";
            checksum = record.Checksum;
            data = record.Data ?? [];

            textBoxAssetName.Text = assetName;
            textBoxAssetFileName.Text = assetFileName;
            labelRawDataSize.Text = "Raw Data Size: " + data.Length.ToString();
            textBoxChecksum.Text = "0x" + checksum.ToString("X8");

            programIsChangingStuff = false;
            isCustomType = !record.AssetKind.IsDynamic && !record.AssetKind.IsJspInfo && !record.AssetType.IsKnownAssetType();
            InitializeCustomTypeEditor(record.CustomAssetTypeCode ?? (isCustomType ? record.AssetType.GetCode().TrimEnd(' ') : null));
            UpdateConfirmButtonState();
        }

        internal static AssetFlags ExtractPreservedFlags(AssetFlags flags) =>
            flags & ~CheckboxFlagsMask;

        internal static AssetFlags CombineFlags(
            bool sourceFile,
            bool sourceVirtual,
            bool readTransform,
            bool writeTransform,
            AssetFlags preservedNonCheckboxFlags)
        {
            AssetFlags checkboxFlags =
                (sourceFile ? AssetFlags.SourceFile : AssetFlags.None) |
                (sourceVirtual ? AssetFlags.SourceVirtual : AssetFlags.None) |
                (readTransform ? AssetFlags.ReadTransform : AssetFlags.None) |
                (writeTransform ? AssetFlags.WriteTransform : AssetFlags.None);
            return (preservedNonCheckboxFlags & ~CheckboxFlagsMask) | checkboxFlags;
        }

        public static AssetRecord GetAsset(GameVersion game, Platform platform, AssetRecord existing = null, IWin32Window owner = null)
        {
            using var a = existing == null
                ? new AssetHeader(game, platform)
                : new AssetHeader(existing, game, platform);
            if (a.ShowDialog(ModalOwnerResolver.Resolve(owner)) == DialogResult.OK)
            {
                AssetFlags flags = CombineFlags(
                    a.checkSourceFile.Checked,
                    a.checkSourceVirtual.Checked,
                    a.checkReadT.Checked,
                    a.checkWriteT.Checked,
                    a.preservedNonCheckboxFlags);

                var resolvedKind = a.isCustomType
                    ? new AssetKind(EvilHopExtensions.AssetTypeFromCode(a.customTypeText.Text))
                    : a.assetKind;

                return new AssetRecord
                {
                    AssetID = a.assetID,
                    AssetKind = resolvedKind,
                    Flags = flags,
                    AssetName = a.assetName,
                    AssetFileName = a.assetFileName,
                    Checksum = a.checksum,
                    CustomAssetTypeCode = a.isCustomType ? a.customTypeText.Text : null,
                    Data = a.data,
                    Game = game,
                    Platform = platform
                };
            }
            return null;
        }

        uint assetID = 0;
        AssetKind assetKind = default;
        string assetName = "";
        string assetFileName = "";

        int checksum = 0;
        byte[] data = new byte[0];

        private void InitializeCustomTypeEditor(string customCode)
        {
            originalCustomCode = customCode;
            normalClientHeight = ClientSize.Height;
            customTypeText.Text = originalCustomCode ?? "";
            UpdateCustomTypeEditor();
        }

        private void UpdateCustomTypeEditor()
        {
            customTypeGroup.Visible = isCustomType;
            ClientSize = new System.Drawing.Size(ClientSize.Width, normalClientHeight + (isCustomType ? customTypeGroup.Height + 7 : 0));
        }

        private void comboBoxAssetTypes_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (programIsChangingStuff || comboBoxAssetTypes.Items.Count < 2)
                return;

            if (comboBoxAssetTypes.SelectedItem is AssetTypeContainer container && container.assetType.HasValue)
            {
                assetKind = container.assetType.Value;
                hasSelectedAssetType = true;
                isCustomType = !assetKind.IsDynamic && !assetKind.IsJspInfo && !assetKind.AssetType.IsKnownAssetType();
            }
            else if (Equals(comboBoxAssetTypes.SelectedItem, CustomOptionLabel))
            {
                assetKind = default;
                hasSelectedAssetType = true;
                isCustomType = true;
            }
            else
            {
                assetKind = default;
                hasSelectedAssetType = false;
                isCustomType = false;
            }
            UpdateCustomTypeEditor();

            AssetFlags flags = !hasSelectedAssetType || isCustomType
                ? AssetFlags.None
                : AssetService.AssetFlagsFromAssetType(assetKind, game, platform);
            preservedNonCheckboxFlags = ExtractPreservedFlags(flags);

            checkSourceFile.Checked = (flags & AssetFlags.SourceFile) != 0;
            checkSourceVirtual.Checked = (flags & AssetFlags.SourceVirtual) != 0;
            checkReadT.Checked = (flags & AssetFlags.ReadTransform) != 0;
            checkWriteT.Checked = (flags & AssetFlags.WriteTransform) != 0;

            label1.Visible = flags == AssetFlags.None;
            UpdateConfirmButtonState();
        }

        internal static bool TryParseHexUInt32(string text, out uint value)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                value = 0;
                return false;
            }

            ReadOnlySpan<char> span = text.AsSpan().Trim();
            if (span.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                span = span[2..];

            if (span.IsEmpty)
            {
                value = 0;
                return false;
            }

            return uint.TryParse(span, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
        }

        internal static bool TryParseHexInt32(string text, out int value)
        {
            if (TryParseHexUInt32(text, out uint parsed))
            {
                value = unchecked((int)parsed);
                return true;
            }

            value = 0;
            return false;
        }

        private void textBoxAssetID_TextChanged(object sender, EventArgs e)
        {
            if (programIsChangingStuff)
                return;

            if (TryParseHexUInt32(textBoxAssetID.Text, out uint parsedAssetID))
            {
                textBoxAssetID.BackColor = defaultColor;
                assetID = parsedAssetID;
                hasValidAssetID = true;
            }
            else
            {
                textBoxAssetID.BackColor = System.Drawing.Color.Red;
                hasValidAssetID = false;
            }

            UpdateConfirmButtonState();
        }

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

        internal static bool HasValidAssetTypeSelection(bool hasSelectedAssetType, AssetKind assetKind, bool isCustomType) =>
            hasSelectedAssetType && (isCustomType || assetKind.AssetType != default);

        internal static bool CanConfirmSelection(
            bool hasRawData,
            bool hasSelectedAssetType,
            AssetKind assetKind,
            bool isCustomType,
            bool hasValidAssetID = true,
            bool hasValidChecksum = true) =>
            hasRawData &&
            HasValidAssetTypeSelection(hasSelectedAssetType, assetKind, isCustomType) &&
            hasValidAssetID &&
            hasValidChecksum;

        private void UpdateConfirmButtonState()
        {
            buttonOK.Enabled = !isLoadingRawData &&
                CanConfirmSelection(hasRawData, hasSelectedAssetType, assetKind, isCustomType, hasValidAssetID, hasValidChecksum);
        }

        private void SetLoadingState(bool loading)
        {
            isLoadingRawData = loading;
            buttonImportRawData.Enabled = !loading;
            UpdateConfirmButtonState();
            UseWaitCursor = loading;
        }

        internal static bool CanStartRawDataImport(bool isLoading, bool isDisposed, bool disposing, bool loadCtsDisposed) =>
            !isLoading && !isDisposed && !disposing && !loadCtsDisposed;

        internal static bool ShouldAbortRawDataImport(bool isDisposed, bool disposing, bool loadCtsDisposed, CancellationToken token) =>
            isDisposed || disposing || loadCtsDisposed || token.IsCancellationRequested;

        private async void buttonImportRawData_Click(object sender, EventArgs e)
        {
            if (!CanStartRawDataImport(isLoadingRawData, IsDisposed, Disposing, loadCtsDisposed))
                return;

            using OpenFileDialog openFileDialog = new OpenFileDialog();
            if (openFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) != DialogResult.OK || string.IsNullOrEmpty(openFileDialog.FileName))
                return;

            if (!CanStartRawDataImport(isLoadingRawData, IsDisposed, Disposing, loadCtsDisposed))
                return;

            await ImportRawDataFileAsync(openFileDialog.FileName);
        }

        internal async Task ImportRawDataFileAsync(string selectedFile)
        {
            if (!CanStartRawDataImport(isLoadingRawData, IsDisposed, Disposing, loadCtsDisposed) || string.IsNullOrEmpty(selectedFile))
                return;

            CancellationToken token = loadCts.Token;
            SetLoadingState(true);
            try
            {
                RawAssetFileLoadResult loadResult = await RawAssetFileLoaderHelper.LoadFilesAsync(
                    [selectedFile],
                    rawAssetFileLoader,
                    token);

                if (ShouldAbortRawDataImport(IsDisposed, Disposing, loadCtsDisposed, token))
                    return;

                if (loadResult.LoadedFiles.Count > 0)
                {
                    RawAssetFileLoadEntry entry = loadResult.LoadedFiles[0];
                    data = entry.Data;
                    textBoxAssetName.Text = Path.GetFileName(entry.FilePath);
                    labelRawDataSize.Text = "Raw Data Size: " + data.Length.ToString();
                    hasRawData = true;
                    UpdateConfirmButtonState();
                }
                else if (loadResult.Errors.Count > 0)
                {
                    RawAssetFileLoadError error = loadResult.Errors[0];
                    MessageBox.Show(
                        ModalOwnerResolver.Resolve(this),
                        $"Unable to read \"{Path.GetFileName(error.FilePath)}\": {error.Error.Message}",
                        "Error reading raw asset file",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Error reading raw asset file: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                    SetLoadingState(false);
            }
        }

        private void textBoxAssetName_TextChanged(object sender, EventArgs e)
        {
            if (programIsChangingStuff)
                return;

            if (textBoxAssetName.Text.Contains(";"))
                textBoxAssetName.Text = textBoxAssetName.Text.Replace(";", "_");
            else
            {
                assetName = textBoxAssetName.Text;
                textBoxAssetID.Text = "0x" + BKDRHash.Calculate(assetName ?? "").ToString("X8");
            }
        }

        private void textBoxAssetFilename_TextChanged(object sender, EventArgs e)
        {
            if (programIsChangingStuff)
                return;

            assetFileName = textBoxAssetFileName.Text;
        }

        private void textBoxChecksum_TextChanged(object sender, EventArgs e)
        {
            if (programIsChangingStuff)
                return;

            if (TryParseHexInt32(textBoxChecksum.Text, out int parsedChecksum))
            {
                textBoxChecksum.BackColor = defaultColor;
                checksum = parsedChecksum;
                hasValidChecksum = true;
            }
            else
            {
                textBoxChecksum.BackColor = System.Drawing.Color.Red;
                hasValidChecksum = false;
            }

            UpdateConfirmButtonState();
        }

        internal static bool IsValidCustomTypeCode(string code, string originalCode = null)
        {
            bool unchanged = code == originalCode && originalCode != null;
            bool known = Enum.GetValues<AssetType>()
                .Any(t => t.GetCode().Trim() == code.Trim());
            return code.Length >= 1 && code.Length <= 4 && !code.Any(c => c > byte.MaxValue) &&
                (unchanged || (!string.IsNullOrWhiteSpace(code) && !known && !code.Any(c => c < 32 || c > 126)));
        }

        private void buttonOK_Click(object sender, EventArgs e)
        {
            if (!HasValidAssetTypeSelection(hasSelectedAssetType, assetKind, isCustomType))
            {
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Select a valid asset type before confirming.", "Asset type required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                return;
            }
            if (isCustomType && !IsValidCustomTypeCode(customTypeText.Text, originalCustomCode))
            {
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Enter an unrecognized asset type code of 1 to 4 printable single-byte characters.", "Invalid custom type", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                return;
            }
            if (!TryParseHexUInt32(textBoxAssetID.Text, out uint parsedAssetID))
            {
                textBoxAssetID.BackColor = System.Drawing.Color.Red;
                hasValidAssetID = false;
                UpdateConfirmButtonState();
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Enter a valid 32-bit hexadecimal Asset ID before confirming.", "Invalid Asset ID", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                return;
            }
            assetID = parsedAssetID;
            hasValidAssetID = true;
            textBoxAssetID.BackColor = defaultColor;

            if (!TryParseHexInt32(textBoxChecksum.Text, out int parsedChecksum))
            {
                textBoxChecksum.BackColor = System.Drawing.Color.Red;
                hasValidChecksum = false;
                UpdateConfirmButtonState();
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Enter a valid 32-bit hexadecimal Checksum before confirming.", "Invalid Checksum", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                return;
            }
            checksum = parsedChecksum;
            hasValidChecksum = true;
            textBoxChecksum.BackColor = defaultColor;

            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
