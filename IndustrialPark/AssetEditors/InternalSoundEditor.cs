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
                    var snapshot = SoundEditorCoordinator.BuildDisplaySnapshot(sndiHost, asset);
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

            using (SuppressSoundTableSync())
            using (archiveEditor.BeginTransactionScope())
            {
                asset.Data = file;

                if (sendToSndi)
                {
                    try
                    {
                        archive.SoundManager.AddToSoundInfo(asset);

                        var data = asset.Data;
                        if (ps2Looping && data != null && data.Length >= 32)
                        {
                            EntrySoundInfo_PS2.SetLoopingRange(ref data);
                            asset.Data = data;
                        }
                    }
                    catch (Exception ex)
                    {
                        if (onSndiError != null)
                            onSndiError(ex);
                        else
                            MessageBox.Show(ex.Message);
                    }
                }

                asset.InvokePropertyChanged(false);
                SoundEditorCoordinator.TryGetSndiHost(archive)?.NotifyAssetChanged(false);
            }

            SoundUtility_vgmstream.ClearSound();
            RefreshPropertyGrid();
        }

        private async void buttonImportRaw_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning || archiveEditor?.archive == null)
                return;

            using OpenFileDialog openFileDialog = new OpenFileDialog()
            {
                Title = "Select your audio file (GameCube DSP, GameCube FSB3, XBOX PCM, PS2 VAG)"
            };

            if (openFileDialog.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed || archiveEditor?.archive == null)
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
                onError: ex => MessageBox.Show($"Unable to read audio file: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        private async void buttonExportRaw_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning || archiveEditor?.archive is not Archive initialArchive)
                return;

            var platform = initialArchive.Platform;
            using SaveFileDialog saveFileDialog = new SaveFileDialog()
            {
                FileName = asset.assetName + SoundEditorCoordinator.GetRawExportExtension(asset.game, platform),
                Filter = "All files|*"
            };

            if (saveFileDialog.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed || archiveEditor?.archive == null)
                return;

            string fileName = saveFileDialog.FileName;
            string assetName = asset.assetName;
            Action<Exception> showExportError = ex =>
            {
                if (!Lifecycle.IsClosed && !IsDisposed && !Disposing)
                    MessageBox.Show($"Unable to export raw audio file: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };

            await SoundEditorCoordinator.ExportRawSoundAsync(
                () => SoundEditorCoordinator.GetRequiredSoundData(archiveEditor?.archive, asset.assetID, asset.Data),
                async (soundData, _) => await RunAssetGuardedAsync(
                    progressCoordinator,
                    "Exporting Raw Audio",
                    async (_, ct) =>
                    {
                        ct.ThrowIfCancellationRequested();
                        await File.WriteAllBytesAsync(fileName, soundData, ct).ConfigureAwait(false);
                    },
                    cancellable: true,
                    initialProgress: OperationProgress.Indeterminate($"Exporting {assetName}..."),
                    onError: showExportError),
                onError: showExportError);
        }

        private async void buttonExport_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning || archiveEditor?.archive == null)
                return;

            using SaveFileDialog saveFileDialog = new SaveFileDialog()
            {
                FileName = asset.assetName + ".wav",
                Filter = "WAV files|*.wav"
            };

            if (saveFileDialog.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed || archiveEditor?.archive == null)
                return;

            if (!SoundService.ConfirmVgmstreamToolsOnUiThread())
                return;

            if (Lifecycle.IsClosed || IsDisposed || archiveEditor?.archive == null)
                return;

            string outputPath = saveFileDialog.FileName;
            uint assetId = asset.assetID;
            string assetName = asset.assetName;
            Action<Exception> showExportError = ex =>
            {
                if (!IsDisposed)
                    MessageBox.Show($"Unable to export [{assetId:X8}] {assetName}: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };

            if (!SoundEditorCoordinator.TrySnapshotRawSoundData(
                    () => SoundEditorCoordinator.GetRequiredSoundData(archiveEditor?.archive, asset.assetID, asset.Data),
                    out byte[] soundData,
                    out Exception snapshotError))
            {
                showExportError(snapshotError);
                return;
            }

            await RunAssetGuardedAsync(
                progressCoordinator,
                "Exporting Sound",
                async (p, ct) => await SoundUtility_vgmstream.ExportToFileAsync(soundData, outputPath, p, ct).ConfigureAwait(false),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Exporting {assetName}..."),
                onError: showExportError);
        }

        private async void buttonGenerateJawData_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning || archiveEditor?.archive == null)
                return;

            if (!SoundService.ConfirmVgmstreamToolsOnUiThread(includeFfmpeg: true))
                return;

            if (Lifecycle.IsClosed || IsDisposed || archiveEditor?.archive == null)
                return;

            Action<Exception> showJawError = ex =>
            {
                if (!IsDisposed)
                    MessageBox.Show("Unable to convert sound: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };

            if (!SoundEditorCoordinator.TrySnapshotRawSoundData(
                    () => SoundEditorCoordinator.GetRequiredSoundData(archiveEditor?.archive, asset.assetID, asset.Data),
                    out byte[] soundData,
                    out Exception snapshotError))
            {
                showJawError(snapshotError);
                return;
            }

            float multiplier = (float)numericUpDownJawMultiplier.Value;

            await RunAssetGuardedAsync(
                progressCoordinator,
                "Generating JAW Data",
                async (p, ct) => await SoundUtility_vgmstream.GenerateJawDataAsync(soundData, multiplier, p, ct).ConfigureAwait(false),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate("Generating JAW data..."),
                onSuccess: jawData =>
                {
                    if (jawData != null)
                        ApplyJawData(jawData);
                },
                onError: showJawError);
        }

        private async void buttonImportJawData_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning || archiveEditor?.archive == null)
                return;

            using OpenFileDialog openFileDialog = new OpenFileDialog()
            {
                Title = "Select your JAW data file"
            };

            if (openFileDialog.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed || archiveEditor?.archive == null)
                return;

            string fileName = openFileDialog.FileName;

            await RunAssetGuardedAsync(
                progressCoordinator,
                "Importing JAW Data",
                (_, ct) => SoundEditorCoordinator.ReadSoundFileBytesAsync(fileName, ct),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate($"Reading {Path.GetFileName(fileName)}..."),
                onSuccess: jawData => ApplyJawData(jawData),
                onError: ex => MessageBox.Show($"Unable to read JAW data file: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        private void ApplyJawData(byte[] jawData)
        {
            if (Lifecycle.IsClosed || IsDisposed || jawData == null || archiveEditor?.archive is not Archive archive)
                return;

            try
            {
                using (archiveEditor.BeginTransactionScope())
                {
                    SoundEditorCoordinator.TryApplyJawData(archive, asset, jawData);
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show(ex.Message);
            }
        }

        private async void buttonPlay_Click(object sender, EventArgs e)
        {
            if (!SoundEditorCoordinator.CanBeginSoundPlayback(
                    Lifecycle.IsClosed,
                    IsDisposed || Disposing,
                    operationRunner.IsRunning || progressCoordinator.IsRunning) ||
                archiveEditor?.archive == null)
                return;

            if (!SoundService.ConfirmVgmstreamToolsOnUiThread())
                return;

            if (!SoundEditorCoordinator.CanBeginSoundPlayback(
                    Lifecycle.IsClosed,
                    IsDisposed || Disposing,
                    operationRunner.IsRunning || progressCoordinator.IsRunning) ||
                archiveEditor?.archive == null)
                return;

            uint assetId = asset.assetID;
            if (!SoundEditorCoordinator.TrySnapshotRawSoundData(
                    () => SoundEditorCoordinator.GetRequiredSoundData(archiveEditor?.archive, asset.assetID, asset.Data),
                    out byte[] soundData,
                    out Exception snapshotError))
            {
                if (!IsDisposed)
                    MessageBox.Show("Unable to play sound: " + snapshotError.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            await PlaySoundSnapshotAsync(
                (p, ct) => SoundUtility_vgmstream.PlaySoundAsync(assetId, soundData, p, ct),
                ex => MessageBox.Show("Unable to play sound: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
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

        internal async Task PlaySoundSnapshotAsync(
            Func<IProgress<OperationProgress>, CancellationToken, Task> playAsync,
            Action<Exception> onError)
        {
            if (!SoundEditorCoordinator.CanBeginSoundPlayback(
                    Lifecycle.IsClosed,
                    IsDisposed || Disposing,
                    operationRunner.IsRunning || progressCoordinator.IsRunning))
                return;

            long capturedGeneration = AssetGeneration;
            AssetHost expectedHost = assetHost;

            SetSoundActionsEnabled(false);
            try
            {
                await operationRunner.RunAsync(playAsync);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (IsAssetCurrent(capturedGeneration, expectedHost))
                    onError?.Invoke(ex);
            }
            finally
            {
                if (SoundEditorCoordinator.ShouldRestoreSoundActionsAfterPlayback(
                        Lifecycle.IsClosed,
                        IsDisposed || Disposing,
                        operationRunner.IsRunning || progressCoordinator.IsRunning))
                {
                    SetSoundActionsEnabled(true);
                }
            }
        }

        private async void buttonImportSound_Click(object sender, EventArgs e)
        {
            if (Lifecycle.IsClosed || IsDisposed || progressCoordinator.IsRunning || archiveEditor?.archive == null)
                return;

            using OpenFileDialog openFileDialog = new OpenFileDialog()
            {
                Title = "Select your audio file"
            };

            if (openFileDialog.ShowDialog(this) != DialogResult.OK)
                return;

            if (Lifecycle.IsClosed || IsDisposed || archiveEditor?.archive is not Archive importArchive)
                return;

            var game = importArchive.Game;
            var platform = importArchive.Platform;
            string fileName = openFileDialog.FileName;
            bool ps2Looping = checkBoxPS2Looping.Checked;
            bool compress = compressCheckBox.Checked;
            bool forceMono = forceMonoCheckBox.Checked;
            int sampleRate = ResolveImportSampleRate(forceSampleRateCheckbox.Checked, samplerateNumeric.Value);

            if (!SoundService.ConfirmRequiredEncodeToolsOnUiThread(game, platform, compress))
                return;

            if (Lifecycle.IsClosed || IsDisposed || !IsForArchive(importArchive))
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
                ex => MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        internal async Task<AsyncProgressResult<byte[]>> RunImportSoundAsync(
            Archive importArchive,
            string displayName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<byte[]>> encodeSoundAsync,
            Action<Exception> onError)
        {
            if (!SoundEditorCoordinator.CanBeginSoundImport(Lifecycle.IsClosed, IsDisposed || Disposing, progressCoordinator.IsRunning))
                return new AsyncProgressResult<byte[]>(Executed: false, Canceled: false, Value: null, Error: null);

            SoundEditorImportLabelState labelState = SoundEditorImportLabelState.InProgress;
            ApplyImportLabelState(labelState);

            bool onFinallyInvoked = false;
            AsyncProgressResult<byte[]> result = new(Executed: false, Canceled: false, Value: null, Error: null);
            try
            {
                result = await RunAssetGuardedAsync(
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
                    onSuccess: data =>
                    {
                        if (data == null || archiveEditor?.archive is not Archive currentArchive)
                            return;

                        using (SuppressSoundTableSync())
                        using (archiveEditor.BeginTransactionScope())
                        {
                            asset.Data = data;
                            currentArchive.SoundManager.AddToSoundInfo(asset);

                            asset.InvokePropertyChanged(false);
                            SoundEditorCoordinator.TryGetSndiHost(currentArchive)?.NotifyAssetChanged(false);
                        }
                        SoundUtility_vgmstream.ClearSound();
                    },
                    onError: onError,
                    onFinally: () =>
                    {
                        onFinallyInvoked = true;
                        if (Lifecycle.IsClosed || IsDisposed || Disposing)
                            return;

                        RefreshPropertyGrid();
                        ApplyImportLabelState(SoundEditorImportLabelState.Idle);
                    },
                    expectedArchive: importArchive);

                return result;
            }
            finally
            {
                if (SoundEditorCoordinator.ShouldRestoreImportLabels(
                        Lifecycle.IsClosed,
                        IsDisposed || Disposing,
                        result.Executed,
                        onFinallyInvoked))
                {
                    ApplyImportLabelState(SoundEditorCoordinator.ResolveImportLabelState(
                        labelState,
                        importCompleted: true,
                        executed: result.Executed,
                        isClosed: Lifecycle.IsClosed,
                        isDisposed: IsDisposed || Disposing));
                }
            }
        }

        private void buttonStop_Click(object sender, EventArgs e)
        {
            SoundUtility_vgmstream.StopSound();
        }

        public static void VagHeaderToLittleEndian(ref byte[] data) =>
            VagUtility.VagHeaderToLittleEndian(ref data);

        private void checkBox1_CheckedChanged(object sender, EventArgs e)
        {
            samplerateNumeric.Enabled = forceSampleRateCheckbox.Checked;
        }

        internal static int ResolveImportSampleRate(bool forceSampleRate, decimal numericValue) =>
            SoundEditorCoordinator.ResolveImportSampleRate(forceSampleRate, numericValue);

        internal static TimeSpan? TryCalculateDuration(double numerator, double rate) =>
            SoundEditorCoordinator.TryCalculateDuration(numerator, rate);

        internal static TimeSpan? CalculateSoundDuration(EntrySoundInfo_XBOX entry) =>
            SoundEditorCoordinator.CalculateSoundDuration(entry);

        internal static TimeSpan? CalculateSoundDuration(EntrySoundInfo_PS2 entry) =>
            SoundEditorCoordinator.CalculateSoundDuration(entry);

        internal static TimeSpan? CalculateSoundDuration(EntrySoundInfo_GCN_V1 entry) =>
            SoundEditorCoordinator.CalculateSoundDuration(entry);

        internal static TimeSpan? CalculateSoundDuration(FSB3_SampleHeader entry) =>
            SoundEditorCoordinator.CalculateSoundDuration(entry);

        internal static string FormatSoundLength(TimeSpan? duration) =>
            SoundEditorCoordinator.FormatSoundLength(duration);

        private void SetSoundLengthLabel(TimeSpan? duration)
        {
            soundLengthLabel.Text = FormatSoundLength(duration);
        }

    }
}
