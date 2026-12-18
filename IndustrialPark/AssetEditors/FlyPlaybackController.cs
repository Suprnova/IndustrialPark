using IndustrialPark.Assets;
using System;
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

    public enum FlyToggleAction
    {
        Ignore,
        Start,
        Stop,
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

        public static FlyToggleAction EvaluateToggleAction(bool isActive, bool hasRenderer)
        {
            if (isActive)
                return FlyToggleAction.Stop;

            return hasRenderer ? FlyToggleAction.Start : FlyToggleAction.Ignore;
        }

        public static int ClampSelectionIndex(int requestedIndex, int itemCount)
        {
            if (requestedIndex < 0 || itemCount <= 0)
                return -1;

            return requestedIndex < itemCount ? requestedIndex : itemCount - 1;
        }

        private readonly Dictionary<int, FlyFrame> framesByNumber = new();
        private readonly List<FlyFrame> recordedFrames = new();
        private int recordingBaseFrameCount;
        private FlyFrame recordingLastFrame;

        public int CurrentFrame { get; private set; }
        public int MaxFrame { get; private set; }
        public int IndexedFrameCount => framesByNumber.Count;
        public int BufferedRecordingCount => recordedFrames.Count;
        public bool IsRecordingSessionActive { get; private set; }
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

        public void BeginRecording(int existingFrameCount, FlyFrame lastExistingFrame)
        {
            recordedFrames.Clear();
            recordingBaseFrameCount = Math.Max(0, existingFrameCount);
            recordingLastFrame = lastExistingFrame;
            switcher = false;
            IsRecordingSessionActive = true;
        }

        public bool TryBufferRecordedFrame(FlyFrame candidate, out int recordedFrameNumber)
        {
            if (candidate == null)
            {
                recordedFrameNumber = -1;
                return false;
            }

            if (recordingLastFrame != null && recordingLastFrame.NearlySimilar(candidate))
            {
                recordedFrameNumber = -1;
                return false;
            }

            if (!ShouldRecordFrame())
            {
                recordedFrameNumber = -1;
                return false;
            }

            int frameNumber = recordingBaseFrameCount + recordedFrames.Count;
            candidate.FrameNumber = frameNumber;
            recordedFrames.Add(candidate);
            recordingLastFrame = candidate;
            recordedFrameNumber = frameNumber;
            return true;
        }

        public FlyFrame[] DrainRecordedFrames()
        {
            FlyFrame[] result = recordedFrames.Count > 0
                ? recordedFrames.ToArray()
                : Array.Empty<FlyFrame>();

            DiscardRecordedFrames();
            return result;
        }

        public void DiscardRecordedFrames()
        {
            recordedFrames.Clear();
            recordingBaseFrameCount = 0;
            recordingLastFrame = null;
            IsRecordingSessionActive = false;
        }

        public void Reset()
        {
            CurrentFrame = 0;
            switcher = false;
            DiscardRecordedFrames();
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
