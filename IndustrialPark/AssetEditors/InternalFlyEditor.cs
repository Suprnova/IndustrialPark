using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalFlyEditor : InternalEditor
    {
        private readonly FlyPlaybackController playbackController = new();

        public InternalFlyEditor(AssetFLY asset, ArchiveEditor archive) : base(asset, archive)
        {
            InitializeComponent();
            UpdateListbox();
        }

        public override void RefreshPropertyGrid()
        {
            if (IsDisposed || Disposing)
                return;

            listBoxFlyEntries.Refresh();
            propertyGridSpecific.Refresh();
        }

        private new AssetFLY asset => (AssetFLY)base.asset;

        protected override void OnAssetReplaced()
        {
            UpdateListbox();
            propertyGridSpecific.SelectedObject = null;
        }

        private void InternalFlyEditor_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (recording || playing)
            {
                e.Cancel = true;
            }
            else
            {
                Program.Renderer?.StopFly();
            }
        }

        private void UpdateListbox()
        {
            var frames = asset.Frames;
            playbackController.Rebuild(frames);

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
            var count = 0;
            foreach (FlyFrame entry in listBoxFlyEntries.Items)
            {
                entry.FrameNumber = count++;
                entries.Add(entry);
            }
            asset.Frames = entries.ToArray();
            asset.InvokePropertyChanged(true);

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
            asset.InvokePropertyChanged(true);
        }

        private void buttonGetView_Click(object sender, EventArgs e)
        {
            if (listBoxFlyEntries.SelectedIndex == -1 || propertyGridSpecific.SelectedObject is not FlyFrame flyFrame)
                return;

            if (!SetFlyToView(flyFrame))
                return;

            asset.InvokePropertyChanged(true);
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

        private void Stop()
        {
            playing = false;
            recording = false;

            playbackController.Reset();
            labelFrame.Text = "";
            Program.Renderer?.StopFly();
        }

        public void Play()
        {
            if (playbackController.StepPlayback(out FlyFrame entry, out int displayedFrame, out bool frameAdvanced))
                Program.Renderer?.Camera?.SetPositionFlyEntry(entry);

            if (frameAdvanced)
                labelFrame.Text = "Frame: " + displayedFrame;
        }

        public void Record()
        {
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