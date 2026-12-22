using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.SoundUtility;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalSoundEditor : InternalEditor
    {
        private readonly AsyncOperationRunner operationRunner = new();
        private readonly AsyncProgressCoordinator progressCoordinator;
        private readonly SoundTableSyncCoordinator soundTableSyncCoordinator;
        internal Action StopSoundAction = SoundUtility_vgmstream.StopSound;

        public InternalSoundEditor(AssetSound asset, ArchiveEditor ae) : base(asset, ae)
        {
            InitializeComponent();
            progressCoordinator = Lifecycle.Track(WinFormsAsyncProgress.CreateCoordinator(this, operationRunner));
            Lifecycle.Track(operationRunner);
            Lifecycle.OnConfirmedClose(SoundUtility_vgmstream.StopSound);
            RefreshPropertyGrid();

            if (archiveEditor?.archive != null)
                soundTableSyncCoordinator = Lifecycle.Track(new SoundTableSyncCoordinator(archiveEditor.archive, OnSoundTableChanged));

            var (game, platform) = SoundEditorCoordinator.ResolveGameAndPlatform(ae?.archive, assetHost);
            var capabilities = SoundEditorCoordinator.GetCapabilities(game, platform, asset.assetType);
            if (capabilities.CompressEnabled)
                compressCheckBox.Enabled = true;
            if (!capabilities.Ps2LoopingEnabled)
                checkBoxPS2Looping.Enabled = false;
            if (capabilities.ForceMonoEnabled)
                forceMonoCheckBox.Enabled = true;
        }

        protected override void OnAssetReplaced()
        {
            StopSoundAction?.Invoke();
        }

        private void OnSoundTableChanged()
        {
            MarshalToUiThread(() =>
            {
                if (Lifecycle.IsClosed || IsDisposed)
                    return;

                RefreshPropertyGrid();
            });
        }

        private IDisposable SuppressSoundTableSync() =>
            soundTableSyncCoordinator?.SuppressNotifications();

        public override void RefreshPropertyGrid()
        {
            MarshalToUiThread(() =>
            {
                if (Lifecycle.IsClosed || IsDisposed)
                    return;

                try
                {
                    var sndiHost = SoundEditorCoordinator.TryGetSndiHost(archiveEditor?.archive);
                    var snapshot = SoundEditorCoordinator.BuildDisplaySnapshot(
                        sndiHost,
                        asset,
                        warning =>
                        {
                            if (!Lifecycle.IsClosed && !IsDisposed && !Disposing)
                                MessageBox.Show(this, warning, "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        });
                    soundSizeLabel.Text = snapshot.SizeText;
                    propertyGridSoundData.SelectedObject = snapshot.SelectedObject;
                    SetSoundLengthLabel(snapshot.Duration);
                    if (!progressCoordinator.IsRunning)
                        importSoundStatusLabel.Text = "";
                }
                catch (Exception e)
                {
                    propertyGridSoundData.SelectedObject = null;
                    SetSoundLengthLabel(null);
                    importSoundStatusLabel.Text = e.Message;
                }
                if (!propertyGridSoundData.IsDisposed && !propertyGridSoundData.Disposing)
                    propertyGridSoundData.Refresh();
            });
        }

        private void propertyGridSoundData_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || propertyGridSoundData.SelectedObject == null)
                return;
            if (archiveEditor?.archive is not Archive archive)
                return;

            using (SuppressSoundTableSync())
            using (archiveEditor.BeginTransactionScope())
            {
                SoundEditorCoordinator.TryApplySoundInfoEdit(archive, asset, propertyGridSoundData.SelectedObject);
            }
            SoundUtility_vgmstream.ClearSound();
            RefreshPropertyGrid();
        }

        private new AssetSound asset => (AssetSound)base.asset;

        internal void ApplyRawImport(byte[] file, bool sendToSndi, bool ps2Looping, Action<Exception> onSndiError = null)
        {
            if (Lifecycle.IsClosed || IsDisposed || archiveEditor?.archive is not Archive archive)
                return;

            SoundTransferWorkflowCoordinator.ApplyRawImport(
                archive,
                asset,
                file,
                sendToSndi,
                ps2Looping,
                suppressTableSync: SuppressSoundTableSync,
                beginTransactionScope: () => archiveEditor.BeginTransactionScope(),
                onSndiError: ex =>
                {
                    if (onSndiError != null)
                        onSndiError(ex);
                    else
                        MessageBox.Show(this, ex.Message);
                },
                onAfterCommit: () =>
                {
                    SoundUtility_vgmstream.ClearSound();
                    RefreshPropertyGrid();
                });
        }

        protected internal override bool IsModalActionBusy => progressCoordinator?.IsRunning ?? false;

        private bool CanStartTransfer() =>
            SoundTransferWorkflowCoordinator.CanStartTransfer(Lifecycle.IsClosed, IsDisposed || Disposing, IsModalActionBusy, archiveEditor?.archive) &&
            assetHost != null;

        private bool CanContinueTransfer(EditorModalContext context, bool? isBusyOverride = null) =>
            CanContinueModalAction(context, requireArchive: true, isBusyOverride: isBusyOverride);

        private void ShowTransferError(string message)
        {
            if (!Lifecycle.IsClosed && !IsDisposed && !Disposing)
                MessageBox.Show(this, message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private async void buttonImportRaw_Click(object sender, EventArgs e)
        {
            if (!CanStartTransfer())
                return;

            EditorModalContext context = CaptureModalContext();

            using OpenFileDialog openFileDialog = new() { Title = "Select your audio file (GameCube DSP, GameCube FSB3, XBOX PCM, PS2 VAG)" };
            if (openFileDialog.ShowDialog(this) != DialogResult.OK || !CanContinueTransfer(context))
                return;

            string fileName = openFileDialog.FileName;
            bool sendToSndi = checkBoxSendToSNDI.Checked;
            bool ps2Looping = checkBoxPS2Looping.Checked;

            await RunAssetGuardedAsync(
                progressCoordinator,
                "Importing Raw Audio",
                (_, ct) => SoundEditorCoordinator.ReadSoundFileBytesAsync(fileName, ct),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Reading {Path.GetFileName(fileName)}..."),
                onSuccess: file => ApplyRawImport(file, sendToSndi, ps2Looping),
                onError: ex => ShowTransferError($"Unable to read audio file: {ex.Message}"),
                expectedArchive: context.ExpectedArchive,
                modalContext: context);
        }

        private async void buttonExportRaw_Click(object sender, EventArgs e)
        {
            if (!CanStartTransfer())
                return;

            EditorModalContext context = CaptureModalContext();

            using SaveFileDialog saveFileDialog = new()
            {
                FileName = asset.assetName + SoundEditorCoordinator.GetRawExportExtension(asset.game, archiveEditor.archive.Platform),
                Filter = "All files|*"
            };
            if (saveFileDialog.ShowDialog(this) != DialogResult.OK || !CanContinueTransfer(context))
                return;

            string fileName = saveFileDialog.FileName;
            string assetName = asset.assetName;
            Action<Exception> showExportError = ex => ShowTransferError($"Unable to export raw audio file: {ex.Message}");

            await SoundEditorCoordinator.ExportRawSoundAsync(
                () => SoundEditorCoordinator.GetRequiredSoundData(archiveEditor?.archive, asset.assetID, asset.Data),
                async (soundData, _) => await RunAssetGuardedAsync(
                    progressCoordinator,
                    "Exporting Raw Audio",
                    (_, ct) => SoundTransferWorkflowCoordinator.WriteRawSoundFileAsync(fileName, soundData, ct),
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate($"Exporting {assetName}..."),
                    onError: showExportError,
                    expectedArchive: context.ExpectedArchive,
                    modalContext: context),
                onError: showExportError);
        }

        private async void buttonExport_Click(object sender, EventArgs e)
        {
            if (!CanStartTransfer())
                return;

            EditorModalContext context = CaptureModalContext();

            using SaveFileDialog saveFileDialog = new() { FileName = asset.assetName + ".wav", Filter = "WAV files|*.wav" };
            if (saveFileDialog.ShowDialog(this) != DialogResult.OK || !CanContinueTransfer(context))
                return;

            if (!SoundService.ConfirmVgmstreamToolsOnUiThread() || !CanContinueTransfer(context))
                return;

            string outputPath = saveFileDialog.FileName;
            uint assetId = asset.assetID;
            string assetName = asset.assetName;
            Action<Exception> showExportError = ex => ShowTransferError($"Unable to export [{assetId:X8}] {assetName}: {ex.Message}");

            if (!SoundTransferWorkflowCoordinator.TryCaptureSoundData(archiveEditor?.archive, asset, out byte[] soundData, out Exception snapshotError))
            {
                showExportError(snapshotError);
                return;
            }

            await RunAssetGuardedAsync(
                progressCoordinator,
                "Exporting Sound",
                (p, ct) => SoundUtility_vgmstream.ExportToFileAsync(soundData, outputPath, p, ct),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Exporting {assetName}..."),
                onError: showExportError,
                expectedArchive: context.ExpectedArchive,
                modalContext: context);
        }

        private async void buttonGenerateJawData_Click(object sender, EventArgs e)
        {
            if (!CanStartTransfer())
                return;

            EditorModalContext context = CaptureModalContext();

            if (!SoundService.ConfirmVgmstreamToolsOnUiThread(includeFfmpeg: true) || !CanContinueTransfer(context))
                return;

            Action<Exception> showJawError = ex => ShowTransferError("Unable to convert sound: " + ex.Message);
            if (!SoundTransferWorkflowCoordinator.TryCaptureSoundData(archiveEditor?.archive, asset, out byte[] soundData, out Exception snapshotError))
            {
                showJawError(snapshotError);
                return;
            }

            float multiplier = (float)numericUpDownJawMultiplier.Value;

            await RunAssetGuardedAsync(
                progressCoordinator,
                "Generating JAW Data",
                (p, ct) => SoundUtility_vgmstream.GenerateJawDataAsync(soundData, multiplier, p, ct),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate("Generating JAW data..."),
                onSuccess: jawData =>
                {
                    if (jawData != null)
                        ApplyJawData(jawData);
                },
                onError: showJawError,
                expectedArchive: context.ExpectedArchive,
                modalContext: context);
        }

        private async void buttonImportJawData_Click(object sender, EventArgs e)
        {
            if (!CanStartTransfer())
                return;

            EditorModalContext context = CaptureModalContext();

            using OpenFileDialog openFileDialog = new() { Title = "Select your JAW data file" };
            if (openFileDialog.ShowDialog(this) != DialogResult.OK || !CanContinueTransfer(context))
                return;

            string fileName = openFileDialog.FileName;

            await RunAssetGuardedAsync(
                progressCoordinator,
                "Importing JAW Data",
                (_, ct) => SoundEditorCoordinator.ReadSoundFileBytesAsync(fileName, ct),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Reading {Path.GetFileName(fileName)}..."),
                onSuccess: ApplyJawData,
                onError: ex => ShowTransferError($"Unable to read JAW data file: {ex.Message}"),
                expectedArchive: context.ExpectedArchive,
                modalContext: context);
        }

        private void ApplyJawData(byte[] jawData)
        {
            if (Lifecycle.IsClosed || IsDisposed || jawData == null || archiveEditor?.archive is not Archive archive)
                return;

            bool errorShown = false;
            bool applied = SoundTransferWorkflowCoordinator.ApplyJawData(
                archive,
                asset,
                jawData,
                beginTransactionScope: () => archiveEditor.BeginTransactionScope(),
                onError: ex =>
                {
                    errorShown = true;
                    ShowTransferError($"Unable to apply JAW data: {ex.Message}");
                });

            if (!applied && !errorShown)
                ShowTransferError("Unable to apply JAW data because the archive's JAW table could not be parsed as an editable JAW asset.");
        }

        private async void buttonPlay_Click(object sender, EventArgs e)
        {
            if (!SoundEditorCoordinator.CanBeginSoundPlayback(
                    Lifecycle.IsClosed,
                    IsDisposed || Disposing,
                    operationRunner.IsRunning || progressCoordinator.IsRunning) ||
                assetHost == null ||
                archiveEditor?.archive == null)
                return;

            EditorModalContext context = CaptureModalContext();

            if (!SoundService.ConfirmVgmstreamToolsOnUiThread())
                return;

            if (!CanContinueTransfer(context, isBusyOverride: operationRunner.IsRunning || progressCoordinator.IsRunning))
                return;

            uint assetId = asset.assetID;
            if (!SoundTransferWorkflowCoordinator.TryCaptureSoundData(archiveEditor?.archive, asset, out byte[] soundData, out Exception snapshotError))
            {
                ShowTransferError("Unable to play sound: " + snapshotError.Message);
                return;
            }

            await PlaySoundSnapshotAsync(
                (p, ct) => SoundUtility_vgmstream.PlaySoundAsync(assetId, soundData, p, ct),
                ex => ShowTransferError("Unable to play sound: " + ex.Message),
                modalContext: context);
        }

        private void SetSoundActionsEnabled(bool enabled)
        {
            if (Lifecycle.IsClosed || IsDisposed || Disposing)
                return;

            SoundEditorActionState state = SoundEditorCoordinator.GetSoundActionState(enabled);
            buttonPlay.Enabled = state.PlayEnabled;
            buttonStop.Enabled = state.StopEnabled;
            buttonImportSound.Enabled = state.ImportSoundEnabled;
            buttonImportRaw.Enabled = state.ImportRawEnabled;
            buttonExportRaw.Enabled = state.ExportRawEnabled;
            buttonExport.Enabled = state.ExportEnabled;
            buttonGenerateJawData.Enabled = state.GenerateJawDataEnabled;
            buttonImportJawData.Enabled = state.ImportJawDataEnabled;
        }

        private void ApplyImportLabelState(SoundEditorImportLabelState state)
        {
            if (Lifecycle.IsClosed || IsDisposed || Disposing)
                return;

            importSoundStatusLabel.Text = state.StatusText;
            soundLengthLabel.Visible = state.SoundLengthVisible;
            soundSizeLabel.Visible = state.SoundSizeVisible;
        }

        internal Task PlaySoundSnapshotAsync(
            Func<IProgress<OperationProgress>, CancellationToken, Task> playAsync,
            Action<Exception> onError,
            EditorModalContext? modalContext = null)
        {
            long capturedGeneration = modalContext?.Generation ?? AssetGeneration;
            AssetHost expectedHost = modalContext.HasValue ? modalContext.Value.ExpectedHost : assetHost;
            Archive expectedArchive = modalContext?.ExpectedArchive;

            bool IsStillCurrent() =>
                IsAssetCurrent(capturedGeneration, expectedHost) &&
                (expectedArchive == null || IsForArchive(expectedArchive));

            return SoundTransferWorkflowCoordinator.ExecutePlaybackAsync(
                operationRunner,
                canBeginPlayback: () =>
                    SoundEditorCoordinator.CanBeginSoundPlayback(
                        Lifecycle.IsClosed,
                        IsDisposed || Disposing,
                        operationRunner.IsRunning || progressCoordinator.IsRunning) &&
                    IsStillCurrent(),
                isAssetCurrent: IsStillCurrent,
                shouldRestoreActions: () => SoundEditorCoordinator.ShouldRestoreSoundActionsAfterPlayback(
                    Lifecycle.IsClosed,
                    IsDisposed || Disposing,
                    operationRunner.IsRunning || progressCoordinator.IsRunning),
                setActionsEnabled: SetSoundActionsEnabled,
                playAsync: playAsync,
                onError: onError);
        }

        private async void buttonImportSound_Click(object sender, EventArgs e)
        {
            if (!CanStartTransfer())
                return;

            EditorModalContext context = CaptureModalContext();

            using OpenFileDialog openFileDialog = new OpenFileDialog()
            {
                Title = "Select your audio file"
            };

            if (openFileDialog.ShowDialog(this) != DialogResult.OK)
                return;

            if (!CanContinueTransfer(context))
                return;

            Archive importArchive = context.ExpectedArchive;
            var game = importArchive.Game;
            var platform = importArchive.Platform;
            string fileName = openFileDialog.FileName;
            bool ps2Looping = checkBoxPS2Looping.Checked;
            bool compress = compressCheckBox.Checked;
            bool forceMono = forceMonoCheckBox.Checked;
            int sampleRate = SoundEditorCoordinator.ResolveImportSampleRate(forceSampleRateCheckbox.Checked, samplerateNumeric.Value);

            if (!SoundService.ConfirmRequiredEncodeToolsOnUiThread(game, platform, compress))
                return;

            if (!CanContinueTransfer(context))
                return;

            await RunImportSoundAsync(
                importArchive,
                Path.GetFileName(fileName),
                (p, ct) => SoundService.CreateSoundFileAsync(
                    game,
                    platform,
                    fileName,
                    ps2Looping,
                    compress,
                    forceMono,
                    sampleRate,
                    p,
                    ct),
                ex => MessageBox.Show(this, ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                modalContext: context);
        }

        internal Task<AsyncProgressResult<byte[]>> RunImportSoundAsync(
            Archive importArchive,
            string displayName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<byte[]>> encodeSoundAsync,
            Action<Exception> onError,
            EditorModalContext? modalContext = null) =>
            SoundTransferWorkflowCoordinator.ExecuteEncodedImportAsync(
                canBeginImport: () => SoundEditorCoordinator.CanBeginSoundImport(
                    Lifecycle.IsClosed,
                    IsDisposed || Disposing,
                    progressCoordinator.IsRunning),
                isClosed: () => Lifecycle.IsClosed,
                isDisposed: () => IsDisposed || Disposing,
                applyLabelState: ApplyImportLabelState,
                runGuardedAsync: markFinallyInvoked => RunAssetGuardedAsync(
                    progressCoordinator,
                    "Importing Sound",
                    encodeSoundAsync,
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate($"Encoding {displayName}..."),
                    onProgress: report =>
                    {
                        if (!string.IsNullOrEmpty(report.Status))
                            importSoundStatusLabel.Text = report.Status;
                    },
                    onSuccess: data => SoundTransferWorkflowCoordinator.ApplyEncodedSoundImport(
                        archiveEditor?.archive,
                        asset,
                        data,
                        suppressTableSync: SuppressSoundTableSync,
                        beginTransactionScope: () => archiveEditor.BeginTransactionScope(),
                        onAfterCommit: SoundUtility_vgmstream.ClearSound),
                    onError: onError,
                    onFinally: () =>
                    {
                        markFinallyInvoked();
                        if (Lifecycle.IsClosed || IsDisposed || Disposing)
                            return;

                        RefreshPropertyGrid();
                        ApplyImportLabelState(SoundEditorImportLabelState.Idle);
                    },
                    expectedArchive: importArchive,
                    modalContext: modalContext));

        private void buttonStop_Click(object sender, EventArgs e)
        {
            SoundUtility_vgmstream.StopSound();
        }

        private void checkBox1_CheckedChanged(object sender, EventArgs e)
        {
            samplerateNumeric.Enabled = forceSampleRateCheckbox.Checked;
        }

        private void SetSoundLengthLabel(TimeSpan? duration)
        {
            soundLengthLabel.Text = SoundEditorCoordinator.FormatSoundLength(duration);
        }

    }
}
