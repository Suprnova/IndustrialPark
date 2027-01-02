using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.SoundUtility;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalSoundEditor
    {
        internal void ApplyRawImport(byte[] file, bool sendToSndi, bool ps2Looping, Action<Exception> onSndiError = null)
        {
            workflowController.ApplyRawImport(
                archiveEditor?.archive,
                asset,
                file,
                sendToSndi,
                ps2Looping,
                suppressTableSync: SuppressSoundTableSync,
                beginTransactionScope: () => archiveEditor.BeginTransactionScope(),
                onSndiError: onSndiError,
                onAfterCommit: () =>
                {
                    SoundUtility_vgmstream.ClearSound();
                    RefreshPropertyGrid();
                });
        }

        private async void buttonImportRaw_Click(object sender, EventArgs e)
        {
            if (!CanStartTransfer())
                return;

            EditorModalContext context = CaptureModalContext();

            using OpenFileDialog openFileDialog = new() { Title = "Select your audio file (GameCube DSP, GameCube FSB3, XBOX PCM, PS2 VAG)" };
            if (ShowModalDialog(openFileDialog) != DialogResult.OK || !CanContinueTransfer(context))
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
            if (ShowModalDialog(saveFileDialog) != DialogResult.OK || !CanContinueTransfer(context))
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
            if (ShowModalDialog(saveFileDialog) != DialogResult.OK || !CanContinueTransfer(context))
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
            if (ShowModalDialog(openFileDialog) != DialogResult.OK || !CanContinueTransfer(context))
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
            workflowController.ApplyJawData(
                archiveEditor?.archive,
                asset,
                jawData,
                beginTransactionScope: () => archiveEditor.BeginTransactionScope());
        }

        private void ApplyImportLabelState(SoundEditorImportLabelState state)
        {
            if (!workflowController.IsAlive)
                return;

            importSoundStatusLabel.Text = state.StatusText;
            soundLengthLabel.Visible = state.SoundLengthVisible;
            soundSizeLabel.Visible = state.SoundSizeVisible;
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

            if (ShowModalDialog(openFileDialog) != DialogResult.OK)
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
                ex => ShowTransferError(ex.Message),
                modalContext: context);
        }

        internal Task<AsyncProgressResult<byte[]>> RunImportSoundAsync(
            Archive importArchive,
            string displayName,
            Func<IProgress<OperationProgress>, CancellationToken, Task<byte[]>> encodeSoundAsync,
            Action<Exception> onError,
            EditorModalContext? modalContext = null) =>
            workflowController.ExecuteEncodedImportAsync(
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
                        if (!workflowController.IsAlive)
                            return;

                        RefreshPropertyGrid();
                        ApplyImportLabelState(SoundEditorImportLabelState.Idle);
                    },
                    expectedArchive: importArchive,
                    modalContext: modalContext));
    }
}
