using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalSoundEditor
    {
        private async void buttonPlay_Click(object sender, EventArgs e)
        {
            if (!workflowController.CanStartPlayback(archiveEditor?.archive, assetHost))
                return;

            EditorModalContext context = CaptureModalContext();

            if (!SoundService.ConfirmVgmstreamToolsOnUiThread())
                return;

            if (!CanContinueTransfer(context))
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
            if (!workflowController.IsAlive)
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

            return workflowController.ExecutePlaybackAsync(
                operationRunner,
                isAssetCurrent: IsStillCurrent,
                setActionsEnabled: SetSoundActionsEnabled,
                playAsync: playAsync,
                onError: onError);
        }

        private void buttonStop_Click(object sender, EventArgs e)
        {
            workflowController.StopSound();
        }
    }
}
