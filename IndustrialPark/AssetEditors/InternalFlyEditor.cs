using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalFlyEditor : InternalEditor
    {
        private readonly FlyPlaybackController playbackController = new();
        private readonly FlyEditorSessionController sessionController = new();
        private bool playing;
        private bool recording;
        private bool suppressHostRefresh;

        private void SyncSessionFromFields() => sessionController.SyncState(playing, recording);

        private void SyncFieldsFromSession()
        {
            playing = sessionController.IsPlaying;
            recording = sessionController.IsRecording;
        }

        public InternalFlyEditor(AssetFLY asset, ArchiveEditor archive)
            : this(ResolveAssetHost(asset, archive), archive)
        {
        }

        public InternalFlyEditor(AssetHost assetHost, ArchiveEditor archive) : base(assetHost, archive)
        {
            if (this.assetHost.EvilHopAsset is not FlyAsset && this.asset is not AssetFLY)
                throw new ArgumentException("InternalFlyEditor requires a FlyAsset or AssetFLY host.", nameof(assetHost));

            InitializeComponent();
            Lifecycle.OnConfirmedClose(() => Program.Renderer?.StopFly(this));
            UpdateListbox();
        }

        public override void RefreshPropertyGrid()
        {
            MarshalToUiThread(() =>
            {
                if (IsDisposed || Disposing || !IsControlAlive(listBoxFlyEntries) || !IsControlAlive(propertyGridSpecific))
                    return;

                if (!suppressHostRefresh && !recording)
                {
                    int previousSelectedIndex = listBoxFlyEntries.SelectedIndex;
                    UpdateListbox();
                    ApplyClampedSelection(previousSelectedIndex);
                }

                listBoxFlyEntries.Refresh();
                propertyGridSpecific.Refresh();
            });
        }

        internal static FlyFrame[] ToFlyFrames(IList<FlyAsset.Key> keys) =>
            FlyFrameHostCodec.ToFlyFrames(keys);

        internal static List<FlyAsset.Key> ToFlyKeys(IEnumerable<FlyFrame> frames) =>
            FlyFrameHostCodec.ToFlyKeys(frames);

        internal FlyFrame[] GetFrames() =>
            FlyFrameHostCodec.GetFrames(assetHost, base.asset);

        internal void SaveFrames(IEnumerable<FlyFrame> frames, bool renumber = true)
        {
            var entries = FlyFrameHostCodec.PrepareFramesForSave(frames, renumber);

            bool previousSuppress = suppressHostRefresh;
            suppressHostRefresh = true;
            try
            {
                FlyFrameHostCodec.WriteFramesToHost(entries, assetHost, base.asset);
                FlyFrameHostCodec.NotifyHostChanged(assetHost, base.asset);
            }
            finally
            {
                suppressHostRefresh = previousSuppress;
            }
        }

        internal int EditorFrameCount => listBoxFlyEntries.Items.Count + playbackController.BufferedRecordingCount;

        internal static void WriteFramesToHost(IList<FlyFrame> entries, AssetHost assetHost, IndustrialPark.Assets.Asset legacyAsset) =>
            FlyFrameHostCodec.WriteFramesToHost(entries, assetHost, legacyAsset);

        private void SyncListBoxFramesToHost()
        {
            var entries = new List<FlyFrame>(listBoxFlyEntries.Items.Count);
            foreach (FlyFrame entry in listBoxFlyEntries.Items)
                entries.Add(entry);

            bool previousSuppress = suppressHostRefresh;
            suppressHostRefresh = true;
            try
            {
                FlyFrameHostCodec.SyncFramesToHost(entries, assetHost, base.asset, playbackController);
            }
            finally
            {
                suppressHostRefresh = previousSuppress;
            }
        }

        internal static void SyncFramesToHost(
            IList<FlyFrame> entries,
            AssetHost assetHost,
            IndustrialPark.Assets.Asset legacyAsset,
            FlyPlaybackController playbackController) =>
            FlyFrameHostCodec.SyncFramesToHost(entries, assetHost, legacyAsset, playbackController);

        protected override void OnAssetReplaced()
        {
            SyncSessionFromFields();
            if (sessionController.IsPlaying || sessionController.IsRecording)
            {
                var stopResult = Stop(drainRecordedFrames: false);
                ApplyButtonState(stopResult.ButtonState);
            }
            else
            {
                playbackController.Reset();
            }

            UpdateListbox();
            if (IsControlAlive(propertyGridSpecific))
                propertyGridSpecific.SelectedObject = null;
        }

        private bool forceClose;

        internal override void ForceClose()
        {
            if (IsDisposed || Disposing)
                return;

            forceClose = true;
            try
            {
                Close();
            }
            finally
            {
                forceClose = false;
            }
        }

        private void InternalFlyEditor_FormClosing(object sender, FormClosingEventArgs e)
        {
            SyncSessionFromFields();
            switch (sessionController.EvaluateCloseAction(e.CloseReason, forceClose))
            {
                case FlyEditorCloseAction.CancelClose:
                    e.Cancel = true;
                    break;
                case FlyEditorCloseAction.StopAndClose:
                    Stop(drainRecordedFrames: false);
                    break;
                default:
                    Program.Renderer?.StopFly(this);
                    break;
            }
        }

        private void UpdateListbox()
        {
            var frames = GetFrames();
            playbackController.Rebuild(frames);

            if (!IsControlAlive(listBoxFlyEntries))
                return;

            listBoxFlyEntries.BeginUpdate();
            try
            {
                listBoxFlyEntries.Items.Clear();
                if (frames.Length > 0)
                    listBoxFlyEntries.Items.AddRange(frames);
            }
            finally
            {
                listBoxFlyEntries.EndUpdate();
            }
        }

        private void ApplyClampedSelection(int requestedIndex)
        {
            int clampedIndex = FlyPlaybackController.ClampSelectionIndex(requestedIndex, listBoxFlyEntries.Items.Count);
            listBoxFlyEntries.SelectedIndex = clampedIndex;
            if (IsControlAlive(propertyGridSpecific))
                propertyGridSpecific.SelectedObject = clampedIndex >= 0 ? (FlyFrame)listBoxFlyEntries.Items[clampedIndex] : null;
        }

        private void CommitListBoxItems(int requestedSelectionIndex)
        {
            int count = listBoxFlyEntries.Items.Count;
            var entries = new List<FlyFrame>(count);
            List<int> changedIndices = null;
            for (int i = 0; i < count; i++)
            {
                var entry = (FlyFrame)listBoxFlyEntries.Items[i];
                if (entry.FrameNumber != i)
                    (changedIndices ??= new List<int>()).Add(i);
                entries.Add(entry);
            }

            SaveFrames(entries, renumber: true);
            playbackController.Rebuild(entries);

            if (changedIndices != null)
            {
                foreach (int index in changedIndices)
                    listBoxFlyEntries.Items[index] = entries[index];
            }

            ApplyClampedSelection(requestedSelectionIndex);
        }

        private void BeginRecordingSession()
        {
            int existingCount = IsControlAlive(listBoxFlyEntries) ? listBoxFlyEntries.Items.Count : 0;
            FlyFrame lastExistingFrame = existingCount > 0 ? (FlyFrame)listBoxFlyEntries.Items[existingCount - 1] : null;
            playbackController.BeginRecording(existingCount, lastExistingFrame);
        }

        private void CommitRecordedFrames(FlyFrame[] bufferedFrames)
        {
            if (bufferedFrames == null || bufferedFrames.Length == 0 || !IsControlAlive(listBoxFlyEntries))
                return;

            int selectedIndex = listBoxFlyEntries.SelectedIndex;
            listBoxFlyEntries.BeginUpdate();
            try
            {
                listBoxFlyEntries.Items.AddRange(bufferedFrames);
                CommitListBoxItems(selectedIndex);
            }
            finally
            {
                listBoxFlyEntries.EndUpdate();
            }
        }

        private void listBoxFlyEntries_SelectedIndexChanged(object sender, EventArgs e)
        {
            propertyGridSpecific.SelectedObject = (FlyFrame)listBoxFlyEntries.SelectedItem;
        }

        private void buttonAdd_Click(object sender, EventArgs e)
        {
            int selectedIndex = listBoxFlyEntries.SelectedIndex;
            var entry = new FlyFrame() { FrameNumber = listBoxFlyEntries.Items.Count };
            SetFlyToView(entry);

            listBoxFlyEntries.BeginUpdate();
            try
            {
                listBoxFlyEntries.Items.Add(entry);
                CommitListBoxItems(selectedIndex);
            }
            finally
            {
                listBoxFlyEntries.EndUpdate();
            }
        }

        private void buttonRemove_Click(object sender, EventArgs e)
        {
            int selectedIndex = listBoxFlyEntries.SelectedIndex;
            if (selectedIndex == -1)
                return;

            listBoxFlyEntries.BeginUpdate();
            try
            {
                listBoxFlyEntries.Items.RemoveAt(selectedIndex);
                CommitListBoxItems(selectedIndex);
            }
            finally
            {
                listBoxFlyEntries.EndUpdate();
            }
        }

        private void propertyGridSpecific_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            SyncListBoxFramesToHost();
        }

        private void buttonGetView_Click(object sender, EventArgs e)
        {
            if (listBoxFlyEntries.SelectedIndex == -1 || propertyGridSpecific.SelectedObject is not FlyFrame flyFrame)
                return;

            if (!SetFlyToView(flyFrame))
                return;

            SyncListBoxFramesToHost();
        }

        private bool SetFlyToView(FlyFrame entry)
        {
            var camera = Program.Renderer?.Camera;
            if (entry == null || camera == null)
                return false;

            entry.CameraPosition = camera.Position;
            entry.CameraNormalizedRight = camera.Right;
            entry.CameraNormalizedUp = camera.Up;
            entry.CameraNormalizedBackward = -camera.Forward;
            return true;
        }

        private void buttonView_Click(object sender, EventArgs e)
        {
            if (propertyGridSpecific.SelectedObject is FlyFrame flyEntry)
                Program.Renderer?.Camera?.SetPositionFlyEntry(flyEntry);
        }

        private void buttonPlay_Click(object sender, EventArgs e)
        {
            SyncSessionFromFields();
            var renderer = Program.Renderer;
            switch (sessionController.EvaluatePlayToggle(renderer != null))
            {
                case FlyToggleAction.Stop:
                    var stopResult = Stop(drainRecordedFrames: false);
                    ApplyButtonState(stopResult.ButtonState);
                    break;
                case FlyToggleAction.Start:
                    ApplyButtonState(sessionController.StartPlaying());
                    SyncFieldsFromSession();
                    renderer.PlayFly(this);
                    break;
            }
        }

        private void buttonRecord_Click(object sender, EventArgs e)
        {
            SyncSessionFromFields();
            var renderer = Program.Renderer;
            switch (sessionController.EvaluateRecordToggle(renderer != null))
            {
                case FlyToggleAction.Stop:
                    var stopResult = Stop(drainRecordedFrames: true);
                    CommitRecordedFrames(stopResult.BufferedFrames);
                    ApplyButtonState(stopResult.ButtonState);
                    break;
                case FlyToggleAction.Start:
                    BeginRecordingSession();
                    ApplyButtonState(sessionController.StartRecording());
                    SyncFieldsFromSession();
                    renderer.RecordFly(this);
                    break;
            }
        }

        private static bool IsControlAlive(Control control) =>
            control != null && !control.IsDisposed && !control.Disposing;

        private void ApplyButtonState(FlyEditorButtonState state)
        {
            if (state.PlayButtonText != null && IsControlAlive(buttonPlay))
                buttonPlay.Text = state.PlayButtonText;

            if (state.RecordButtonText != null && IsControlAlive(buttonRecord))
                buttonRecord.Text = state.RecordButtonText;

            if (IsControlAlive(buttonAdd))
                buttonAdd.Enabled = state.AddEnabled;
            if (IsControlAlive(buttonRemove))
                buttonRemove.Enabled = state.RemoveEnabled;
            if (IsControlAlive(buttonGetPos))
                buttonGetPos.Enabled = state.GetPosEnabled;
            if (IsControlAlive(buttonPlay))
                buttonPlay.Enabled = state.PlayEnabled;
            if (IsControlAlive(buttonRecord))
                buttonRecord.Enabled = state.RecordEnabled;
            if (IsControlAlive(buttonView))
                buttonView.Enabled = state.ViewEnabled;
        }

        internal void StopFromRenderer()
        {
            SyncSessionFromFields();
            var stopResult = sessionController.Stop(playbackController, drainRecordedFrames: true);
            SyncFieldsFromSession();

            if (IsDisposed || Disposing)
                return;

            if (IsControlAlive(labelFrame))
                labelFrame.Text = "";

            if (stopResult.WasRecording && IsControlAlive(listBoxFlyEntries))
                CommitRecordedFrames(stopResult.BufferedFrames);

            if (stopResult.WasPlaying || stopResult.WasRecording)
                ApplyButtonState(stopResult.ButtonState);
        }

        private FlySessionStopResult Stop(bool drainRecordedFrames)
        {
            SyncSessionFromFields();
            var stopResult = sessionController.Stop(playbackController, drainRecordedFrames);
            SyncFieldsFromSession();
            if (IsControlAlive(labelFrame))
                labelFrame.Text = "";
            Program.Renderer?.StopFly(this);
            return stopResult;
        }

        public void Play()
        {
            if (IsDisposed || Disposing || !IsControlAlive(labelFrame))
            {
                Program.Renderer?.StopFly(this);
                return;
            }

            if (playbackController.StepPlayback(out FlyFrame entry, out int displayedFrame, out bool frameAdvanced))
                Program.Renderer?.Camera?.SetPositionFlyEntry(entry);

            if (frameAdvanced && IsControlAlive(labelFrame))
                labelFrame.Text = "Frame: " + displayedFrame;
        }

        public void Record()
        {
            if (IsDisposed || Disposing || !IsControlAlive(listBoxFlyEntries) || !IsControlAlive(labelFrame))
            {
                Program.Renderer?.StopFly(this);
                return;
            }

            if (!playbackController.IsRecordingSessionActive)
                BeginRecordingSession();

            var newFly = new FlyFrame
            {
                ApertureX = 0.98f,
                ApertureY = 0.735f,
                Focal = 26.69057f
            };
            SetFlyToView(newFly);

            if (playbackController.TryBufferRecordedFrame(newFly, out int recordedFrameNumber))
                labelFrame.Text = "Frame: " + recordedFrameNumber;
        }
    }
}