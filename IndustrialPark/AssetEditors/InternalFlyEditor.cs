using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalFlyEditor : InternalEditor
    {
        private readonly FlyPlaybackController playbackController = new();
        private bool suppressHostRefresh;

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

                    if (previousSelectedIndex >= 0 && listBoxFlyEntries.Items.Count > 0)
                    {
                        int clampedIndex = Math.Min(previousSelectedIndex, listBoxFlyEntries.Items.Count - 1);
                        listBoxFlyEntries.SelectedIndex = clampedIndex;
                        propertyGridSpecific.SelectedObject = (FlyFrame)listBoxFlyEntries.SelectedItem;
                    }
                    else
                    {
                        propertyGridSpecific.SelectedObject = null;
                    }
                }

                listBoxFlyEntries.Refresh();
                propertyGridSpecific.Refresh();
            });
        }

        internal static FlyFrame[] ToFlyFrames(IList<FlyAsset.Key> keys)
        {
            if (keys == null || keys.Count == 0)
                return Array.Empty<FlyFrame>();

            var frames = new FlyFrame[keys.Count];
            for (int i = 0; i < keys.Count; i++)
            {
                var key = keys[i];
                frames[i] = new FlyFrame
                {
                    FrameNumber = key.Frame,
                    CameraNormalizedRight = new WireVector(key.Right.X, key.Right.Y, key.Right.Z),
                    CameraNormalizedUp = new WireVector(key.Up.X, key.Up.Y, key.Up.Z),
                    CameraNormalizedBackward = new WireVector(key.At.X, key.At.Y, key.At.Z),
                    CameraPosition = new WireVector(key.Position.X, key.Position.Y, key.Position.Z),
                    ApertureX = key.Aperture.X,
                    ApertureY = key.Aperture.Y,
                    Focal = key.FocalLength,
                };
            }
            return frames;
        }

        internal static List<FlyAsset.Key> ToFlyKeys(IEnumerable<FlyFrame> frames)
        {
            var keys = new List<FlyAsset.Key>();
            if (frames == null)
                return keys;

            foreach (var frame in frames)
            {
                if (frame == null)
                    continue;

                keys.Add(new FlyAsset.Key
                {
                    Frame = Math.Max(0, frame.FrameNumber),
                    Right = new Vector3(frame.CameraNormalizedRight.X, frame.CameraNormalizedRight.Y, frame.CameraNormalizedRight.Z),
                    Up = new Vector3(frame.CameraNormalizedUp.X, frame.CameraNormalizedUp.Y, frame.CameraNormalizedUp.Z),
                    At = new Vector3(frame.CameraNormalizedBackward.X, frame.CameraNormalizedBackward.Y, frame.CameraNormalizedBackward.Z),
                    Position = new Vector3(frame.CameraPosition.X, frame.CameraPosition.Y, frame.CameraPosition.Z),
                    Aperture = new Vector2(frame.ApertureX, frame.ApertureY),
                    FocalLength = frame.Focal,
                });
            }
            return keys;
        }

        internal FlyFrame[] GetFrames()
        {
            if (assetHost?.EvilHopAsset is FlyAsset evilFly)
                return ToFlyFrames(evilFly.Keys);

            if (base.asset is AssetFLY legacyFly)
                return legacyFly.Frames ?? Array.Empty<FlyFrame>();

            return Array.Empty<FlyFrame>();
        }

        internal void SaveFrames(IEnumerable<FlyFrame> frames, bool renumber = true)
        {
            var entries = new List<FlyFrame>();
            int count = 0;
            if (frames != null)
            {
                foreach (var entry in frames)
                {
                    if (entry == null)
                        continue;
                    if (renumber)
                        entry.FrameNumber = count++;
                    entries.Add(entry);
                }
            }

            bool previousSuppress = suppressHostRefresh;
            suppressHostRefresh = true;
            try
            {
                WriteFramesToHost(entries);
                NotifyHostChanged();
            }
            finally
            {
                suppressHostRefresh = previousSuppress;
            }
        }

        internal int EditorFrameCount => listBoxFlyEntries.Items.Count;

        private void WriteFramesToHost(IList<FlyFrame> entries) =>
            WriteFramesToHost(entries, assetHost, base.asset);

        internal static void WriteFramesToHost(IList<FlyFrame> entries, AssetHost assetHost, IndustrialPark.Assets.Asset legacyAsset)
        {
            if (assetHost?.EvilHopAsset is FlyAsset evilFly)
            {
                var keys = ToFlyKeys(entries);
                evilFly.Keys.Clear();
                foreach (var key in keys)
                    evilFly.Keys.Add(key);
            }
            else if (legacyAsset is AssetFLY legacyFly)
            {
                legacyFly.Frames = entries is FlyFrame[] arr ? arr : [.. entries];
            }
        }

        private void SyncListBoxFramesToHost()
        {
            var entries = new List<FlyFrame>(listBoxFlyEntries.Items.Count);
            foreach (FlyFrame entry in listBoxFlyEntries.Items)
                entries.Add(entry);

            bool previousSuppress = suppressHostRefresh;
            suppressHostRefresh = true;
            try
            {
                SyncFramesToHost(entries, assetHost, base.asset, playbackController);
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
            FlyPlaybackController playbackController)
        {
            WriteFramesToHost(entries, assetHost, legacyAsset);
            playbackController?.Rebuild(entries);
            NotifyHostChanged(assetHost, legacyAsset);
        }

        private void NotifyHostChanged() =>
            NotifyHostChanged(assetHost, base.asset);

        private static void NotifyHostChanged(AssetHost assetHost, IndustrialPark.Assets.Asset legacyAsset)
        {
            if (assetHost?.EvilHopAsset is FlyAsset)
                assetHost.NotifyAssetChanged(true);
            else if (legacyAsset is AssetFLY legacyFly)
                legacyFly.InvokePropertyChanged(true);
        }

        protected override void OnAssetReplaced()
        {
            bool wasPlaying = playing;
            bool wasRecording = recording;
            if (wasPlaying || wasRecording)
            {
                Stop();
                RestoreIdleButtonStates(wasPlaying, wasRecording);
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
            switch (FlyPlaybackController.EvaluateCloseAction(playing, recording, e.CloseReason, forceClose))
            {
                case FlyEditorCloseAction.CancelClose:
                    e.Cancel = true;
                    break;
                case FlyEditorCloseAction.StopAndClose:
                    Stop();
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

        private void UpdateAssetEntries()
        {
            int selectedIndex = listBoxFlyEntries.SelectedIndex;

            List<FlyFrame> entries = new List<FlyFrame>(listBoxFlyEntries.Items.Count);
            foreach (FlyFrame entry in listBoxFlyEntries.Items)
                entries.Add(entry);

            SaveFrames(entries, renumber: true);

            UpdateListbox();

            try
            {
                listBoxFlyEntries.SelectedIndex = selectedIndex;
            }
            catch
            {
                try
                {
                    listBoxFlyEntries.SelectedIndex = selectedIndex - 1;
                }
                catch { }
            }
        }

        private void listBoxFlyEntries_SelectedIndexChanged(object sender, EventArgs e)
        {
            propertyGridSpecific.SelectedObject = (FlyFrame)listBoxFlyEntries.SelectedItem;
        }

        private void buttonAdd_Click(object sender, EventArgs e)
        {
            var entry = new FlyFrame() { FrameNumber = listBoxFlyEntries.Items.Count };
            SetFlyToView(entry);
            listBoxFlyEntries.Items.Add(entry);
            UpdateAssetEntries();
        }

        private void buttonRemove_Click(object sender, EventArgs e)
        {
            if (listBoxFlyEntries.SelectedIndex != -1)
            {
                listBoxFlyEntries.Items.RemoveAt(listBoxFlyEntries.SelectedIndex);
                UpdateAssetEntries();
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

        private bool playing = false;

        private void buttonPlay_Click(object sender, EventArgs e)
        {
            if (playing)
            {
                Stop();

                buttonPlay.Text = "Preview";

                buttonAdd.Enabled = true;
                buttonRemove.Enabled = true;
                buttonRecord.Enabled = true;
                buttonGetPos.Enabled = true;
                buttonView.Enabled = true;
            }
            else
            {
                playing = true;

                buttonPlay.Text = "Stop Preview";

                buttonAdd.Enabled = false;
                buttonRemove.Enabled = false;
                buttonRecord.Enabled = false;
                buttonGetPos.Enabled = false;
                buttonView.Enabled = false;

                Program.Renderer?.PlayFly(this);
            }
        }

        private bool recording = false;

        private void buttonRecord_Click(object sender, EventArgs e)
        {
            if (recording)
            {
                Stop();

                buttonRecord.Text = "Start Recording";
                UpdateAssetEntries();

                buttonAdd.Enabled = true;
                buttonRemove.Enabled = true;
                buttonGetPos.Enabled = true;
                buttonPlay.Enabled = true;
                buttonView.Enabled = true;
            }
            else
            {
                buttonAdd.Enabled = false;
                buttonRemove.Enabled = false;
                buttonGetPos.Enabled = false;
                buttonPlay.Enabled = false;
                buttonView.Enabled = false;

                recording = true;
                Program.Renderer?.RecordFly(this);
                buttonRecord.Text = "Stop Recording";
            }
        }

        private static bool IsControlAlive(Control control) =>
            control != null && !control.IsDisposed && !control.Disposing;

        private void RestoreIdleButtonStates(bool wasPlaying, bool wasRecording)
        {
            if (wasPlaying && IsControlAlive(buttonPlay))
                buttonPlay.Text = "Preview";

            if (wasRecording && IsControlAlive(buttonRecord))
                buttonRecord.Text = "Start Recording";

            if (IsControlAlive(buttonAdd))
                buttonAdd.Enabled = true;
            if (IsControlAlive(buttonRemove))
                buttonRemove.Enabled = true;
            if (IsControlAlive(buttonGetPos))
                buttonGetPos.Enabled = true;
            if (IsControlAlive(buttonPlay))
                buttonPlay.Enabled = true;
            if (IsControlAlive(buttonRecord))
                buttonRecord.Enabled = true;
            if (IsControlAlive(buttonView))
                buttonView.Enabled = true;
        }

        internal void StopFromRenderer()
        {
            bool wasPlaying = playing;
            bool wasRecording = recording;

            playing = false;
            recording = false;
            playbackController.Reset();

            if (IsDisposed || Disposing)
                return;

            if (IsControlAlive(labelFrame))
                labelFrame.Text = "";

            if (wasRecording && IsControlAlive(listBoxFlyEntries))
                UpdateAssetEntries();

            if (wasPlaying || wasRecording)
                RestoreIdleButtonStates(wasPlaying, wasRecording);
        }

        private void Stop()
        {
            playing = false;
            recording = false;

            playbackController.Reset();
            if (IsControlAlive(labelFrame))
                labelFrame.Text = "";
            Program.Renderer?.StopFly(this);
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

            var newFly = new FlyFrame
            {
                FrameNumber = listBoxFlyEntries.Items.Count,
                ApertureX = 0.98f,
                ApertureY = 0.735f,
                Focal = 26.69057f
            };
            SetFlyToView(newFly);

            var lastIndex = listBoxFlyEntries.Items.Count - 1;

            if (lastIndex < 0 || !((FlyFrame)listBoxFlyEntries.Items[lastIndex]).NearlySimilar(newFly))
            {
                if (playbackController.ShouldRecordFrame())
                {
                    listBoxFlyEntries.Items.Add(newFly);
                    playbackController.AddOrUpdateFrame(newFly);
                }
                labelFrame.Text = "Frame: " + newFly.FrameNumber;
            }
        }
    }
}