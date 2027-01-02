using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Windows.Forms;
using IndustrialPark.ArchiveEditors;

namespace IndustrialPark.AssetEditors
{
    public partial class InternalSoundEditor : InternalEditor
    {
        private readonly AsyncOperationRunner operationRunner = new();
        private readonly AsyncProgressCoordinator progressCoordinator;
        private readonly SoundTableSyncCoordinator soundTableSyncCoordinator;
        private readonly SoundEditorWorkflowController workflowController;
        internal Action StopSoundAction = SoundUtility_vgmstream.StopSound;

        public InternalSoundEditor(AssetSound asset, ArchiveEditor ae) : base(asset, ae)
        {
            InitializeComponent();
            progressCoordinator = Lifecycle.Track(WinFormsAsyncProgress.CreateCoordinator(this, operationRunner));
            Lifecycle.Track(operationRunner);
            workflowController = new SoundEditorWorkflowController(
                isClosed: () => Lifecycle.IsClosed,
                isDisposedOrDisposing: () => IsDisposed || Disposing,
                isOperationRunning: () => operationRunner.IsRunning,
                isProgressRunning: () => progressCoordinator?.IsRunning ?? false,
                getStopSoundAction: () => StopSoundAction,
                showError: message => MessageBox.Show(this, message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                showWarning: message => MessageBox.Show(this, message, "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning));
            Lifecycle.OnConfirmedClose(() => workflowController.StopSound());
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
            workflowController.StopSound();
        }

        private void OnSoundTableChanged()
        {
            MarshalToUiThread(() =>
            {
                if (!workflowController.IsAlive)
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
                if (!workflowController.IsAlive)
                    return;

                try
                {
                    var sndiHost = SoundEditorCoordinator.TryGetSndiHost(archiveEditor?.archive);
                    var snapshot = SoundEditorCoordinator.BuildDisplaySnapshot(
                        sndiHost,
                        asset,
                        warning => ShowWarning(warning));
                    soundSizeLabel.Text = snapshot.SizeText;
                    propertyGridSoundData.SelectedObject = snapshot.SelectedObject;
                    SetSoundLengthLabel(snapshot.Duration);
                    if (!workflowController.IsProgressRunning)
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
            if (!workflowController.IsAlive || propertyGridSoundData.SelectedObject == null)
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

        protected internal override bool IsModalActionBusy => workflowController?.IsModalActionBusy ?? false;

        private bool CanStartTransfer() =>
            workflowController.CanStartTransfer(archiveEditor?.archive, assetHost);

        private bool CanContinueTransfer(EditorModalContext context) =>
            CanContinueModalAction(context, requireArchive: true);

        private void ShowTransferError(string message) =>
            workflowController.TryShowError(message);

        private void ShowWarning(string message) =>
            workflowController.TryShowWarning(message);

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
