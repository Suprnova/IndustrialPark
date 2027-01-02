using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.Threading;

namespace IndustrialPark.ArchiveEditors.Other;

public enum UnsavedChangesChoice
{
    Save,
    Discard,
    Cancel
}

public sealed record NewArchiveSpec(
    Platform Platform,
    GameVersion Game,
    DateTime FileDate,
    string DateString,
    bool AutoLayers,
    bool AddDefaultAssets);

public sealed class ArchiveOpenFileRequest
{
    public string FileName { get; init; }
    public bool NotifyEditorUpdate { get; init; }
    public bool ShowErrorDialog { get; init; }
    public Action<bool> DisposeArchive { get; init; }
    public Func<IDisposable> BeginPauseMatrixRecalculation { get; init; }
    public Func<string, IProgress<OperationProgress>, CancellationToken, ArchiveOpenResult> OpenArchive { get; init; }
    public Action<string, ArchiveOpenResult> ApplyOpenResult { get; init; }
    public Action<string> ShowOpenError { get; init; }
    public Action<EditorUpdateKind> OnEditorUpdate { get; init; }
    public Action<ArchiveVersionMismatch> ShowVersionMismatchWarning { get; init; }
    public Action<string> ShowTextureDisplayWarning { get; init; }
}

public sealed class ArchiveSaveRequest
{
    public string Path { get; init; }
    public bool? CreateBackupSetting { get; init; }
    public Func<string, bool> FileExists { get; init; }
    public Func<string, UnsavedChangesChoice> PromptBackupChoice { get; init; }
    public Action<string> ShowError { get; init; }
    public Func<Archive, string, bool, ArchiveSaveSnapshot> CaptureSnapshot { get; init; }
    public Action<ArchiveSaveSnapshot> WriteSnapshot { get; init; }
    public Action<Archive, ArchiveSaveSnapshot> ApplySavedSnapshot { get; init; }
}
