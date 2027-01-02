using IndustrialPark.Archives;
using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialPark.ArchiveEditors.Dialogs;

public partial class AssetHeader : Form
{
    internal const AssetFlags CheckboxFlagsMask = AssetHeaderState.CheckboxFlagsMask;

    private readonly AssetHeaderState state;
    private readonly IRawAssetFileLoader rawAssetFileLoader;
    private readonly CancellationTokenSource loadCts = new();
    private readonly Color defaultColor;
    private readonly int normalClientHeight;
    private bool programIsChangingStuff;
    private bool isLoadingRawData;
    private bool loadCtsDisposed;

    internal bool IsLoadCtsDisposed => loadCtsDisposed;
    internal CancellationToken LoadCancellationToken => loadCts.Token;

    public AssetHeader() : this(GameVersion.BFBB, Platform.GameCube, null) { }
    public AssetHeader(GameVersion game, Platform platform, IRawAssetFileLoader rawAssetFileLoader = null)
        : this(null, game, platform, rawAssetFileLoader) { }
    public AssetHeader(AssetRecord record)
        : this(record, record?.Game ?? GameVersion.BFBB, record?.Platform ?? Platform.GameCube, null) { }

    public AssetHeader(AssetRecord record, GameVersion game, Platform platform, IRawAssetFileLoader rawAssetFileLoader = null)
    {
        this.rawAssetFileLoader = rawAssetFileLoader ?? FileSystemRawAssetFileLoader.Instance;
        state = record == null ? new AssetHeaderState(game, platform) : new AssetHeaderState(record, game, platform);

        InitializeComponent();
        defaultColor = textBoxAssetID.BackColor;
        normalClientHeight = ClientSize.Height;

        checkSourceFile.CheckedChanged += FlagCheckBox_CheckedChanged;
        checkSourceVirtual.CheckedChanged += FlagCheckBox_CheckedChanged;
        checkReadT.CheckedChanged += FlagCheckBox_CheckedChanged;
        checkWriteT.CheckedChanged += FlagCheckBox_CheckedChanged;
        customTypeText.TextChanged += (_, _) => { if (!programIsChangingStuff) state.SetCustomTypeCode(customTypeText.Text); };

        InitializeControlsFromState();
    }

    internal static AssetFlags ExtractPreservedFlags(AssetFlags flags) => AssetHeaderState.ExtractPreservedFlags(flags);
    internal static AssetFlags CombineFlags(bool sourceFile, bool sourceVirtual, bool readTransform, bool writeTransform, AssetFlags preservedNonCheckboxFlags) =>
        AssetHeaderState.CombineFlags(sourceFile, sourceVirtual, readTransform, writeTransform, preservedNonCheckboxFlags);
    internal static bool TryParseHexUInt32(string text, out uint value) => AssetTypeCodeValidator.TryParseHexUInt32(text, out value);
    internal static bool TryParseHexInt32(string text, out int value) => AssetTypeCodeValidator.TryParseHexInt32(text, out value);
    internal static bool HasValidAssetTypeSelection(bool hasSelectedAssetType, AssetKind assetKind, bool isCustomType) =>
        AssetHeaderState.HasValidAssetTypeSelection(hasSelectedAssetType, assetKind, isCustomType);
    internal static bool CanConfirmSelection(bool hasRawData, bool hasSelectedAssetType, AssetKind assetKind, bool isCustomType, bool hasValidAssetID = true, bool hasValidChecksum = true) =>
        AssetHeaderState.CanConfirmSelection(hasRawData, hasSelectedAssetType, assetKind, isCustomType, hasValidAssetID, hasValidChecksum);
    internal static bool IsValidCustomTypeCode(string code, string originalCode = null) =>
        AssetTypeCodeValidator.IsValidCustomTypeCode(code, originalCode);
    internal static bool CanStartRawDataImport(bool isLoading, bool isDisposed, bool disposing, bool loadCtsDisposed) =>
        !isLoading && !isDisposed && !disposing && !loadCtsDisposed;
    internal static bool ShouldAbortRawDataImport(bool isDisposed, bool disposing, bool loadCtsDisposed, CancellationToken token) =>
        isDisposed || disposing || loadCtsDisposed || token.IsCancellationRequested;

    public static AssetRecord GetAsset(GameVersion game, Platform platform, AssetRecord existing = null, IWin32Window owner = null)
    {
        using var a = existing == null ? new AssetHeader(game, platform) : new AssetHeader(existing, game, platform);
        return a.ShowDialog(ModalOwnerResolver.Resolve(owner)) == DialogResult.OK ? a.state.BuildAssetRecord() : null;
    }

    private void RunWithoutEvents(Action action)
    {
        programIsChangingStuff = true;
        try { action(); }
        finally { programIsChangingStuff = false; }
    }

    private void InitializeControlsFromState()
    {
        RunWithoutEvents(() =>
        {
            comboBoxAssetTypes.BeginUpdate();
            try
            {
                foreach (object option in state.AssetTypeOptions)
                    comboBoxAssetTypes.Items.Add(option);
                if (state.InitialSelectedAssetTypeIndex >= 0)
                    comboBoxAssetTypes.SelectedIndex = state.InitialSelectedAssetTypeIndex;
            }
            finally { comboBoxAssetTypes.EndUpdate(); }

            textBoxAssetID.Text = state.AssetIDText;
            textBoxAssetName.Text = state.AssetName;
            textBoxAssetFileName.Text = state.AssetFileName;
            textBoxChecksum.Text = state.ChecksumText;
            labelRawDataSize.Text = "Raw Data Size: " + state.Data.Length;
            customTypeText.Text = state.CustomTypeCode;
            label1.Visible = state.ShowUnknownFlagsNote;
            SyncFlagCheckBoxes();
        });

        UpdateCustomTypeEditor();
        UpdateConfirmButtonState();
    }

    private void SyncFlagCheckBoxes()
    {
        checkSourceFile.Checked = state.SourceFile;
        checkSourceVirtual.Checked = state.SourceVirtual;
        checkReadT.Checked = state.ReadTransform;
        checkWriteT.Checked = state.WriteTransform;
    }

    private void UpdateCustomTypeEditor()
    {
        customTypeGroup.Visible = state.IsCustomType;
        ClientSize = new Size(ClientSize.Width, normalClientHeight + (state.IsCustomType ? customTypeGroup.Height + 7 : 0));
    }

    private void UpdateConfirmButtonState() => buttonOK.Enabled = !isLoadingRawData && state.CanConfirm;

    private void SetLoadingState(bool loading)
    {
        isLoadingRawData = loading;
        buttonImportRawData.Enabled = !loading;
        UpdateConfirmButtonState();
        UseWaitCursor = loading;
    }

    private void FlagCheckBox_CheckedChanged(object sender, EventArgs e)
    {
        if (!programIsChangingStuff)
            state.SetCheckboxFlags(checkSourceFile.Checked, checkSourceVirtual.Checked, checkReadT.Checked, checkWriteT.Checked);
    }

    private void comboBoxAssetTypes_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (programIsChangingStuff || !state.SelectAssetTypeOption(comboBoxAssetTypes.SelectedItem))
            return;

        UpdateCustomTypeEditor();
        RunWithoutEvents(() =>
        {
            SyncFlagCheckBoxes();
            label1.Visible = state.ShowUnknownFlagsNote;
        });
        UpdateConfirmButtonState();
    }

    private void textBoxAssetID_TextChanged(object sender, EventArgs e)
    {
        if (programIsChangingStuff) return;
        textBoxAssetID.BackColor = state.UpdateAssetIDText(textBoxAssetID.Text) ? defaultColor : Color.Red;
        UpdateConfirmButtonState();
    }

    private void textBoxAssetName_TextChanged(object sender, EventArgs e)
    {
        if (programIsChangingStuff) return;
        string currentText = textBoxAssetName.Text;
        string sanitized = state.SetAssetName(currentText);
        RunWithoutEvents(() =>
        {
            if (!string.Equals(currentText, sanitized, StringComparison.Ordinal))
            {
                int selectionStart = textBoxAssetName.SelectionStart;
                textBoxAssetName.Text = sanitized;
                textBoxAssetName.SelectionStart = Math.Min(selectionStart, sanitized.Length);
            }
            textBoxAssetID.Text = state.AssetIDText;
            textBoxAssetID.BackColor = defaultColor;
        });
        UpdateConfirmButtonState();
    }

    private void textBoxAssetFilename_TextChanged(object sender, EventArgs e)
    {
        if (!programIsChangingStuff) state.SetAssetFileName(textBoxAssetFileName.Text);
    }

    private void textBoxChecksum_TextChanged(object sender, EventArgs e)
    {
        if (programIsChangingStuff) return;
        textBoxChecksum.BackColor = state.UpdateChecksumText(textBoxChecksum.Text) ? defaultColor : Color.Red;
        UpdateConfirmButtonState();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!loadCtsDisposed) loadCts.Cancel();
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        DisposeLoadCts();
        base.OnFormClosed(e);
    }

    private void DisposeLoadCts()
    {
        if (loadCtsDisposed) return;
        loadCtsDisposed = true;
        try { loadCts.Cancel(); }
        catch (ObjectDisposedException) { }
        loadCts.Dispose();
    }

    private async void buttonImportRawData_Click(object sender, EventArgs e)
    {
        if (!CanStartRawDataImport(isLoadingRawData, IsDisposed, Disposing, loadCtsDisposed))
            return;

        using OpenFileDialog openFileDialog = new OpenFileDialog();
        if (openFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) != DialogResult.OK || string.IsNullOrEmpty(openFileDialog.FileName))
            return;

        if (CanStartRawDataImport(isLoadingRawData, IsDisposed, Disposing, loadCtsDisposed))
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
            RawAssetFileLoadResult loadResult = await RawAssetFileLoaderHelper.LoadFilesAsync([selectedFile], rawAssetFileLoader, token);
            if (ShouldAbortRawDataImport(IsDisposed, Disposing, loadCtsDisposed, token))
                return;

            if (loadResult.LoadedFiles.Count > 0)
            {
                RawAssetFileLoadEntry entry = loadResult.LoadedFiles[0];
                state.ApplyImportedRawData(entry.FilePath, entry.Data);
                RunWithoutEvents(() =>
                {
                    textBoxAssetName.Text = state.AssetName;
                    textBoxAssetID.Text = state.AssetIDText;
                    textBoxAssetID.BackColor = defaultColor;
                    labelRawDataSize.Text = "Raw Data Size: " + state.Data.Length;
                });
                UpdateConfirmButtonState();
            }
            else if (loadResult.Errors.Count > 0)
            {
                RawAssetFileLoadError error = loadResult.Errors[0];
                MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Unable to read \"{Path.GetFileName(error.FilePath)}\": {error.Error.Message}", "Error reading raw asset file", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        catch (OperationCanceledException) { }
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

    private void buttonOK_Click(object sender, EventArgs e)
    {
        AssetHeaderValidationResult validation = state.ValidateForConfirm();
        if (!validation.IsValid)
        {
            if (validation.Failure is AssetHeaderValidationFailure.InvalidAssetID or AssetHeaderValidationFailure.InvalidChecksum)
            {
                textBoxAssetID.BackColor = state.HasValidAssetID ? defaultColor : Color.Red;
                textBoxChecksum.BackColor = state.HasValidChecksum ? defaultColor : Color.Red;
                UpdateConfirmButtonState();
            }
            MessageBox.Show(ModalOwnerResolver.Resolve(this), validation.Message, validation.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.None;
            return;
        }

        textBoxAssetID.BackColor = defaultColor;
        textBoxChecksum.BackColor = defaultColor;
        DialogResult = DialogResult.OK;
        Close();
    }
}
