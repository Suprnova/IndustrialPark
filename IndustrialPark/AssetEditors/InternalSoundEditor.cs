using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.SoundUtility;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalSoundEditor : InternalEditor
    {
        private readonly AsyncOperationRunner operationRunner = new();

        public InternalSoundEditor(AssetSound asset, ArchiveEditor ae) : base(asset, ae)
        {
            InitializeComponent();
            RefreshPropertyGrid();

            var archive = ae.archive;

            if (archive.Platform == Platform.Xbox || (archive.Platform == Platform.GameCube && archive.Game >= GameVersion.Incredibles && asset.assetType == AssetType.StreamingSound))
                compressCheckBox.Enabled = true;
            if (archive.Platform != Platform.PlayStation2 || (archive.Platform == Platform.PlayStation2 && asset.assetType == AssetType.StreamingSound))
                checkBoxPS2Looping.Enabled = false;
            if (archive.Platform == Platform.Xbox || (archive.Platform == Platform.GameCube && archive.Game >= GameVersion.Incredibles))
                forceMonoCheckBox.Enabled = true;
        }

        public override void RefreshPropertyGrid()
        {
            try
            {
                var sndi = archiveEditor.archive.TableManager.GetSNDI();
                soundSizeLabel.Text = ArchiveEditor.ConvertSize(asset.Data.Length);
                if (sndi == null)
                {
                    propertyGridSoundData.SelectedObject = null;
                    return;
                }
                switch (sndi)
                {
                    case AssetSNDI_PS2 ps2:
                        {
                            var entry = ps2.GetEntry(asset.assetID, asset.assetType);
                            propertyGridSoundData.SelectedObject = new SoundInfoPs2Wrapper(entry, asset.Data, asset.assetType == AssetType.StreamingSound);
                            CalculateSoundLength(entry);
                        }
                        break;
                    case AssetSNDI_XBOX xbox:
                        {
                            var entry = xbox.GetEntry(asset.assetID, asset.assetType);
                            propertyGridSoundData.SelectedObject = new SoundInfoXboxWrapper(entry);
                            CalculateSoundLength(entry);
                        }
                        break;
                    case AssetSNDI_GCN_V1 gcn1:
                        {
                            var entry = gcn1.GetEntry(asset.assetID, asset.assetType);
                            propertyGridSoundData.SelectedObject = new SoundInfoGcn1Wrapper(entry);
                            CalculateSoundLength(entry);
                        }
                        break;
                    case AssetSNDI_GCN_V2 gcn2:
                        {
                            var entry = gcn2.GetEntry(asset.assetID);
                            soundSizeLabel.Text = ArchiveEditor.ConvertSize(entry.LengthCompressedBytes);
                            propertyGridSoundData.SelectedObject = entry.Clone();
                            CalculateSoundLength(entry);
                        }
                        break;
                }
            }
            catch (Exception e)
            {
                MessageBox.Show(e.Message);
            }
            propertyGridSoundData.Refresh();
        }

        private void propertyGridSoundData_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (propertyGridSoundData.SelectedObject == null)
                return;
            var sndi = archiveEditor.archive.TableManager.GetSNDI();
            archiveEditor.BeginTransaction();
            if (sndi != null)
            {
                if (sndi is AssetSNDI_PS2 ps2)
                {
                    ps2.SetEntry(((SoundInfoPs2Wrapper)propertyGridSoundData.SelectedObject).Entry, asset.assetType);
                    asset.Data = ((SoundInfoPs2Wrapper)propertyGridSoundData.SelectedObject).SoundData;
                    sndi.InvokePropertyChanged(false);
                    asset.InvokePropertyChanged(false);
                }
                else if (sndi is AssetSNDI_XBOX xbox)
                {
                    xbox.SetEntry(((SoundInfoXboxWrapper)propertyGridSoundData.SelectedObject).Entry, asset.assetType);
                    xbox.InvokePropertyChanged(false);
                }
                else if (sndi is AssetSNDI_GCN_V1 gcn1)
                {
                    gcn1.SetEntry(((SoundInfoGcn1Wrapper)propertyGridSoundData.SelectedObject).Entry, asset.assetType);
                    gcn1.InvokePropertyChanged(false);
                }
                else if (sndi is AssetSNDI_GCN_V2 gcn2)
                {
                    gcn2.SetEntry((FSB3_SampleHeader)propertyGridSoundData.SelectedObject);
                    gcn2.InvokePropertyChanged(false);
                }
            }
            archiveEditor.EndTransaction();
            SoundUtility_vgmstream.ClearSound();
        }

        private void InternalAssetEditor_FormClosing(object sender, FormClosingEventArgs e)
        {
            operationRunner.Cancel();
            operationRunner.Dispose();
            SoundUtility_vgmstream.StopSound();
        }

        private new AssetSound asset => (AssetSound)base.asset;

        private void buttonImportRaw_Click(object sender, EventArgs e)
        {
            using OpenFileDialog openFileDialog = new OpenFileDialog()
            {
                Title = "Select your audio file (GameCube DSP, GameCube FSB3, XBOX PCM, PS2 VAG)"
            };

            if (openFileDialog.ShowDialog() == DialogResult.OK)
            {
                byte[] file = File.ReadAllBytes(openFileDialog.FileName);
                asset.Data = file;

                if (checkBoxSendToSNDI.Checked)
                {
                    try
                    {
                        archiveEditor.archive.SoundManager.AddToSoundInfo(asset);

                        var data = asset.Data;
                        if (checkBoxPS2Looping.Checked)
                            EntrySoundInfo_PS2.SetLoopingRange(ref data);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(ex.Message);
                    }
                }

                archiveEditor.BeginTransaction();
                asset.InvokePropertyChanged(false);
                archiveEditor.archive.TableManager.GetSNDI()?.InvokePropertyChanged(false);
                archiveEditor.EndTransaction();

                SoundUtility_vgmstream.ClearSound();
                RefreshPropertyGrid();
            }
        }

        private void buttonExportRaw_Click(object sender, EventArgs e)
        {
            var platform = archiveEditor.archive.Platform;
            using SaveFileDialog saveFileDialog = new SaveFileDialog()
            {
                FileName = asset.assetName + (
                (platform == Platform.GameCube && asset.game < GameVersion.Incredibles) ? ".DSP" :
                (platform == Platform.Xbox) ? ".WAV" :
                (platform == Platform.PlayStation2) ? ".VAG" :
                ""),
                Filter = "All files|*"
            };

            if (saveFileDialog.ShowDialog() == DialogResult.OK)
                File.WriteAllBytes(saveFileDialog.FileName, archiveEditor.archive.GetSoundData(asset.assetID, asset.Data));
        }

        private async void buttonExport_Click(object sender, EventArgs e)
        {
            if (operationRunner.IsRunning)
                return;

            using SaveFileDialog saveFileDialog = new SaveFileDialog()
            {
                FileName = asset.assetName + ".wav",
                Filter = "WAV files|*.wav"
            };

            if (saveFileDialog.ShowDialog() != DialogResult.OK)
                return;

            if (!SoundService.ConfirmVgmstreamToolsOnUiThread())
                return;

            string outputPath = saveFileDialog.FileName;
            uint assetId = asset.assetID;
            string assetName = asset.assetName;
            byte[] soundData = archiveEditor.archive.GetSoundData(asset.assetID, asset.Data);

            using var progressBar = new ProgressBar("Exporting Sound", cancellable: true);
            progressBar.CancelRequested += (_, _) => operationRunner.Cancel();
            progressBar.ReportProgress(OperationProgress.Indeterminate($"Exporting {assetName}..."));
            progressBar.Show(this);

            Enabled = false;
            try
            {
                var progress = progressBar.CreateProgress();
                await operationRunner.RunAsync(
                    async (p, ct) => await SoundUtility_vgmstream.ExportToFileAsync(soundData, outputPath, p, ct).ConfigureAwait(false),
                    progress,
                    progressBar.CancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show($"Unable to export [{assetId:X8}] {assetName}: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!progressBar.IsDisposed)
                    progressBar.Close();
                if (!IsDisposed)
                    Enabled = true;
            }
        }

        private async void buttonGenerateJawData_Click(object sender, EventArgs e)
        {
            if (operationRunner.IsRunning)
                return;

            if (!SoundService.ConfirmVgmstreamToolsOnUiThread(includeFfmpeg: true))
                return;

            byte[] soundData = archiveEditor.archive.GetSoundData(asset.assetID, asset.Data);
            float multiplier = (float)numericUpDownJawMultiplier.Value;

            using var progressBar = new ProgressBar("Generating JAW Data", cancellable: true);
            progressBar.CancelRequested += (_, _) => operationRunner.Cancel();
            progressBar.ReportProgress(OperationProgress.Indeterminate("Generating JAW data..."));
            progressBar.Show(this);

            Enabled = false;
            try
            {
                var progress = progressBar.CreateProgress();
                byte[] jawData = await operationRunner.RunAsync(
                    async (p, ct) => await SoundUtility_vgmstream.GenerateJawDataAsync(soundData, multiplier, p, ct).ConfigureAwait(false),
                    progress,
                    progressBar.CancellationToken);

                if (jawData != null && !IsDisposed)
                    ApplyJawData(jawData);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show("Unable to convert sound: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!progressBar.IsDisposed)
                    progressBar.Close();
                if (!IsDisposed)
                    Enabled = true;
            }
        }

        private void buttonImportJawData_Click(object sender, EventArgs e)
        {
            using OpenFileDialog openFileDialog = new OpenFileDialog()
            {
                Title = "Select your JAW data file"
            };

            if (openFileDialog.ShowDialog() == DialogResult.OK)
                ApplyJawData(File.ReadAllBytes(openFileDialog.FileName));
        }

        private void ApplyJawData(byte[] jawData)
        {
            try
            {
                using (archiveEditor.BeginTransactionScope())
                {
                    AssetJAW JAW = archiveEditor.archive.TableManager.GetJAW(true);
                    JAW.AddEntry(jawData, asset.assetID);

                    asset.InvokePropertyChanged(false);
                    JAW.InvokePropertyChanged(false);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }
        }

        private async void buttonPlay_Click(object sender, EventArgs e)
        {
            if (operationRunner.IsRunning)
                return;

            if (!SoundService.ConfirmVgmstreamToolsOnUiThread())
                return;

            uint assetId = asset.assetID;
            byte[] soundData = archiveEditor.archive.GetSoundData(asset.assetID, asset.Data);

            buttonPlay.Enabled = false;
            try
            {
                await operationRunner.RunAsync(
                    async (p, ct) => await SoundUtility_vgmstream.PlaySoundAsync(assetId, soundData, p, ct).ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show("Unable to play sound: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!IsDisposed)
                    buttonPlay.Enabled = true;
            }
        }

        private async void buttonImportSound_Click(object sender, EventArgs e)
        {
            if (operationRunner.IsRunning)
                return;

            using OpenFileDialog openFileDialog = new OpenFileDialog()
            {
                Title = "Select your audio file"
            };

            if (openFileDialog.ShowDialog() != DialogResult.OK)
                return;

            var game = archiveEditor.archive.Game;
            var platform = archiveEditor.archive.Platform;
            string fileName = openFileDialog.FileName;
            bool ps2Looping = checkBoxPS2Looping.Checked;
            bool compress = compressCheckBox.Checked;
            bool forceMono = forceMonoCheckBox.Checked;
            int sampleRate = (int)samplerateNumeric.Value;

            if (!SoundService.ConfirmRequiredEncodeToolsOnUiThread(game, platform, compress))
                return;

            importSoundStatusLabel.Text = "Import in progress...";
            soundLengthLabel.Visible = false;
            soundSizeLabel.Visible = false;
            Enabled = false;

            using var progressBar = new ProgressBar("Importing Sound", cancellable: true);
            progressBar.CancelRequested += (_, _) => operationRunner.Cancel();
            progressBar.ReportProgress(OperationProgress.Indeterminate($"Encoding {Path.GetFileName(fileName)}..."));
            progressBar.Show(this);

            try
            {
                var progress = new Progress<OperationProgress>(report =>
                {
                    if (!progressBar.IsDisposed)
                        progressBar.ReportProgress(report);
                    if (!IsDisposed && !string.IsNullOrEmpty(report.Status))
                        importSoundStatusLabel.Text = report.Status;
                });

                byte[] data = await operationRunner.RunAsync(
                    async (p, ct) => await SoundService.CreateSoundFileAsync(
                        game,
                        platform,
                        fileName,
                        ps2Looping,
                        compress,
                        forceMono,
                        sampleRate,
                        p,
                        ct).ConfigureAwait(false),
                    progress,
                    progressBar.CancellationToken);

                if (data != null && !IsDisposed)
                {
                    using (archiveEditor.BeginTransactionScope())
                    {
                        asset.Data = data;
                        archiveEditor.archive.SoundManager.AddToSoundInfo(asset);

                        asset.InvokePropertyChanged(false);
                        archiveEditor.archive.TableManager.GetSNDI()?.InvokePropertyChanged(false);
                    }
                    SoundUtility_vgmstream.ClearSound();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!progressBar.IsDisposed)
                    progressBar.Close();
                if (!IsDisposed)
                {
                    Enabled = true;
                    RefreshPropertyGrid();
                    importSoundStatusLabel.Text = "";
                    soundLengthLabel.Visible = true;
                    soundSizeLabel.Visible = true;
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

        internal static TimeSpan? TryCalculateDuration(double numerator, double rate)
        {
            if (!double.IsFinite(numerator) || !double.IsFinite(rate) || numerator < 0 || rate <= 0)
                return null;

            double seconds = numerator / rate;
            if (!double.IsFinite(seconds) || seconds < 0 || seconds > TimeSpan.MaxValue.TotalSeconds)
                return null;

            return TimeSpan.FromSeconds(seconds);
        }

        internal static TimeSpan? CalculateSoundDuration(EntrySoundInfo_XBOX entry) =>
            entry == null ? null : TryCalculateDuration(entry.dataSize, entry.nAvgBytesPerSec);

        internal static TimeSpan? CalculateSoundDuration(EntrySoundInfo_PS2 entry) =>
            entry == null ? null : TryCalculateDuration((entry.DataSize / 0x10) * 28.0, entry.SampleRate);

        internal static TimeSpan? CalculateSoundDuration(EntrySoundInfo_GCN_V1 entry) =>
            entry == null ? null : TryCalculateDuration(entry.num_samples, entry.sample_rate);

        internal static TimeSpan? CalculateSoundDuration(FSB3_SampleHeader entry) =>
            entry == null ? null : TryCalculateDuration(entry.LengthSamples, entry.Frequency);

        internal static string FormatSoundLength(TimeSpan? duration) =>
            duration.HasValue ? $"Length: {duration.Value:mm\\:ss\\.fff}" : "Length: Unknown";

        private void CalculateSoundLength(EntrySoundInfo_XBOX entry)
        {
            SetSoundLengthLabel(CalculateSoundDuration(entry));
        }

        private void CalculateSoundLength(EntrySoundInfo_PS2 entry)
        {
            SetSoundLengthLabel(CalculateSoundDuration(entry));
        }

        private void CalculateSoundLength(EntrySoundInfo_GCN_V1 entry)
        {
            SetSoundLengthLabel(CalculateSoundDuration(entry));
        }

        private void CalculateSoundLength(FSB3_SampleHeader entry)
        {
            SetSoundLengthLabel(CalculateSoundDuration(entry));
        }

        private void SetSoundLengthLabel(TimeSpan? duration)
        {
            soundLengthLabel.Text = FormatSoundLength(duration);
        }

    }
}
