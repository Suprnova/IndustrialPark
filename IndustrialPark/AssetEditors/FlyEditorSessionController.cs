using IndustrialPark.Assets;
using System;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public readonly record struct FlyEditorButtonState(
    bool AddEnabled,
    bool RemoveEnabled,
    bool GetPosEnabled,
    bool PlayEnabled,
    bool RecordEnabled,
    bool ViewEnabled,
    string PlayButtonText,
    string RecordButtonText);

public readonly record struct FlySessionStopResult(
    bool WasPlaying,
    bool WasRecording,
    FlyFrame[] BufferedFrames,
    FlyEditorButtonState ButtonState);

internal sealed class FlyEditorSessionController
{
    public static FlyEditorButtonState IdleButtons => new(
        AddEnabled: true,
        RemoveEnabled: true,
        GetPosEnabled: true,
        PlayEnabled: true,
        RecordEnabled: true,
        ViewEnabled: true,
        PlayButtonText: "Preview",
        RecordButtonText: "Start Recording");

    public static FlyEditorButtonState PlayingButtons => new(
        AddEnabled: false,
        RemoveEnabled: false,
        GetPosEnabled: false,
        PlayEnabled: true,
        RecordEnabled: false,
        ViewEnabled: false,
        PlayButtonText: "Stop Preview",
        RecordButtonText: null);

    public static FlyEditorButtonState RecordingButtons => new(
        AddEnabled: false,
        RemoveEnabled: false,
        GetPosEnabled: false,
        PlayEnabled: false,
        RecordEnabled: true,
        ViewEnabled: false,
        PlayButtonText: null,
        RecordButtonText: "Stop Recording");

    public bool IsPlaying { get; private set; }
    public bool IsRecording { get; private set; }

    public void SyncState(bool isPlaying, bool isRecording)
    {
        IsPlaying = isPlaying;
        IsRecording = isRecording;
    }

    public FlyToggleAction EvaluatePlayToggle(bool hasRenderer) =>
        FlyPlaybackController.EvaluateToggleAction(IsPlaying, hasRenderer);

    public FlyToggleAction EvaluateRecordToggle(bool hasRenderer) =>
        FlyPlaybackController.EvaluateToggleAction(IsRecording, hasRenderer);

    public FlyEditorCloseAction EvaluateCloseAction(CloseReason closeReason, bool forceClose) =>
        FlyPlaybackController.EvaluateCloseAction(IsPlaying, IsRecording, closeReason, forceClose);

    public FlyEditorButtonState StartPlaying()
    {
        IsPlaying = true;
        IsRecording = false;
        return PlayingButtons;
    }

    public FlyEditorButtonState StartRecording()
    {
        IsPlaying = false;
        IsRecording = true;
        return RecordingButtons;
    }

    public FlySessionStopResult Stop(FlyPlaybackController playbackController, bool drainRecordedFrames)
    {
        bool wasPlaying = IsPlaying;
        bool wasRecording = IsRecording;
        FlyFrame[] bufferedFrames = wasRecording && drainRecordedFrames && playbackController != null
            ? playbackController.DrainRecordedFrames()
            : Array.Empty<FlyFrame>();

        IsPlaying = false;
        IsRecording = false;
        playbackController?.Reset();

        return new FlySessionStopResult(
            WasPlaying: wasPlaying,
            WasRecording: wasRecording,
            BufferedFrames: bufferedFrames,
            ButtonState: new FlyEditorButtonState(
                AddEnabled: true,
                RemoveEnabled: true,
                GetPosEnabled: true,
                PlayEnabled: true,
                RecordEnabled: true,
                ViewEnabled: true,
                PlayButtonText: wasPlaying ? "Preview" : null,
                RecordButtonText: wasRecording ? "Start Recording" : null));
    }
}
