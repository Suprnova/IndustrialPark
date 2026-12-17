using IndustrialPark.Assets;
using System.Collections.Generic;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public enum FlyEditorCloseAction
    {
        AllowClose,
        StopAndClose,
        CancelClose,
    }

    internal sealed class FlyPlaybackController
    {
        public static FlyEditorCloseAction EvaluateCloseAction(
            bool isPlaying,
            bool isRecording,
            CloseReason closeReason,
            bool forceClose)
        {
            if (!isPlaying && !isRecording)
                return FlyEditorCloseAction.AllowClose;

            if (!forceClose && closeReason == CloseReason.UserClosing)
                return FlyEditorCloseAction.CancelClose;

            return FlyEditorCloseAction.StopAndClose;
        }

        private readonly Dictionary<int, FlyFrame> framesByNumber = new();

        public int CurrentFrame { get; private set; }
        public int MaxFrame { get; private set; }
        public int IndexedFrameCount => framesByNumber.Count;
        private bool switcher;

        public void Rebuild(IEnumerable<FlyFrame> frames)
        {
            framesByNumber.Clear();
            MaxFrame = 0;

            if (frames == null)
                return;

            foreach (FlyFrame entry in frames)
            {
                if (entry == null)
                    continue;

                if (entry.FrameNumber > MaxFrame)
                    MaxFrame = entry.FrameNumber;

                // Preserve first-match semantics of the original linear scan when duplicate frame numbers exist.
                framesByNumber.TryAdd(entry.FrameNumber, entry);
            }
        }

        public void AddOrUpdateFrame(FlyFrame entry)
        {
            if (entry == null)
                return;

            if (entry.FrameNumber > MaxFrame)
                MaxFrame = entry.FrameNumber;

            framesByNumber.TryAdd(entry.FrameNumber, entry);
        }

        public bool TryGetFrame(int frameNumber, out FlyFrame frame) =>
            framesByNumber.TryGetValue(frameNumber, out frame);

        public void Reset()
        {
            CurrentFrame = 0;
            switcher = false;
        }

        public bool StepPlayback(out FlyFrame frame, out int displayedFrame, out bool frameAdvanced)
        {
            bool found = framesByNumber.TryGetValue(CurrentFrame, out frame);

            switcher = !switcher;
            if (switcher)
            {
                CurrentFrame++;
                if (CurrentFrame > MaxFrame)
                    CurrentFrame = 0;
                displayedFrame = CurrentFrame;
                frameAdvanced = true;
            }
            else
            {
                displayedFrame = CurrentFrame;
                frameAdvanced = false;
            }

            return found;
        }

        public bool ShouldRecordFrame()
        {
            switcher = !switcher;
            return switcher;
        }
    }
}
