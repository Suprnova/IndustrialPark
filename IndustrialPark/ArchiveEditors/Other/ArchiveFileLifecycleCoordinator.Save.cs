using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed partial class ArchiveFileLifecycleCoordinator
{
    public async Task<bool> SaveAsync(
        Action stopSound,
        Func<CancellationToken, Task<bool>> saveAsAsync,
        Func<string, CancellationToken, Task<bool>> saveArchiveAsync,
        Action onSaved,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(saveAsAsync);
        ArgumentNullException.ThrowIfNull(saveArchiveAsync);

        if (asyncOperationHost.IsRunning || !CanContinue(requireArchive: true))
            return false;

        Archive targetArchive = getCurrentArchive();
        stopSound?.Invoke();

        if (targetArchive.CurrentFilePath == null)
            return await saveAsAsync(cancellationToken);

        if (!await saveArchiveAsync(null, cancellationToken))
            return false;

        if (CanContinue(targetArchive))
            onSaved?.Invoke();

        return true;
    }

    public async Task<bool> SaveAsAsync(
        Func<Archive, (bool Confirmed, string FileName)> selectSavePath,
        Func<string, CancellationToken, Task<bool>> saveArchiveAsync,
        Action<string> applySaveAsUiUpdate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selectSavePath);
        ArgumentNullException.ThrowIfNull(saveArchiveAsync);

        if (!ArchiveEditorAsyncGuard.TryPromptWithArchiveGuard(
                isBusy: () => asyncOperationHost.IsRunning,
                isDisposed: isDisposed,
                isDisposing: isDisposing,
                isClosing: isClosing,
                getCurrentArchive: getCurrentArchive,
                showDialog: selectSavePath,
                out Archive targetArchive,
                out string fileName))
            return false;

        if (!await saveArchiveAsync(fileName, cancellationToken))
            return false;

        if (CanContinue(targetArchive))
            applySaveAsUiUpdate?.Invoke(fileName);

        return true;
    }

    public bool TryResolveSaveTargetAndBackup(
        string path,
        bool? createBackupSetting,
        Func<string, bool> fileExists,
        Func<string, UnsavedChangesChoice> promptBackupChoice,
        out string target,
        out bool createBackup)
    {
        target = null;
        createBackup = false;

        if (!CanContinueWhenIdle(requireArchive: true))
            return false;

        Archive targetArchive = getCurrentArchive();
        target = path ?? targetArchive.CurrentFilePath;
        bool? shouldCreateBackup = createBackupSetting;
        if (!(fileExists ?? File.Exists)(target))
            shouldCreateBackup ??= false;

        if (!shouldCreateBackup.HasValue)
        {
            string localFileName = Path.GetFileName(target);
            UnsavedChangesChoice choice = promptBackupChoice != null
                ? promptBackupChoice(localFileName)
                : UnsavedChangesChoice.Cancel;
            if (!CanContinueWhenIdle(targetArchive))
                return false;
            if (choice != UnsavedChangesChoice.Save && choice != UnsavedChangesChoice.Discard)
                return false;
            shouldCreateBackup = choice == UnsavedChangesChoice.Save;
        }

        createBackup = shouldCreateBackup.Value;
        return true;
    }

    public async Task<bool> SaveArchiveAsync(
        ArchiveSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryResolveSaveTargetAndBackup(
                request.Path,
                request.CreateBackupSetting,
                request.FileExists,
                request.PromptBackupChoice,
                out string target,
                out bool createBackup))
            return false;

        Archive targetArchive = getCurrentArchive();
        if (!CanContinueWhenIdle(targetArchive))
            return false;

        var captureSnapshot = request.CaptureSnapshot ?? ((arch, targetPath, backup) => arch.CaptureSaveSnapshot(targetPath, backup));
        var writeSnapshot = request.WriteSnapshot ?? Archive.WriteSaveSnapshot;
        var applySavedSnapshot = request.ApplySavedSnapshot ?? ((arch, snapshot) => arch.ApplySavedSnapshot(snapshot));

        ArchiveSaveSnapshot saveSnapshot;
        try
        {
            saveSnapshot = captureSnapshot(targetArchive, target, createBackup);
        }
        catch (Exception ex)
        {
            if (CanContinue(targetArchive))
                request.ShowError?.Invoke($"Error saving archive: {ex.Message}");
            return false;
        }

        string fileName = Path.GetFileName(target);
        AsyncOperationOutcome<bool> outcome = await asyncOperationHost.RunWithProgressAsync(
            $"Saving {fileName}",
            (_, _) =>
            {
                writeSnapshot(saveSnapshot);
                return Task.CompletedTask;
            },
            cancellable: false,
            initialProgress: OperationProgress.Indeterminate($"Saving {fileName}..."),
            cancellationToken: cancellationToken);

        if (outcome.Error != null)
        {
            if (CanContinue(targetArchive))
                request.ShowError?.Invoke($"Error saving archive: {outcome.Error.Message}");
            return false;
        }

        if (outcome.Succeeded && CanContinue(targetArchive))
            applySavedSnapshot(targetArchive, saveSnapshot);

        return outcome.Succeeded;
    }

    public Task<bool> SaveArchiveAsync(
        string path,
        bool? createBackupSetting,
        Func<string, bool> fileExists,
        Func<string, UnsavedChangesChoice> promptBackupChoice,
        Action<string> showError,
        Func<Archive, string, bool, ArchiveSaveSnapshot> captureSnapshot = null,
        Action<ArchiveSaveSnapshot> writeSnapshot = null,
        Action<Archive, ArchiveSaveSnapshot> applySavedSnapshot = null,
        CancellationToken cancellationToken = default) =>
        SaveArchiveAsync(
            new ArchiveSaveRequest
            {
                Path = path,
                CreateBackupSetting = createBackupSetting,
                FileExists = fileExists,
                PromptBackupChoice = promptBackupChoice,
                ShowError = showError,
                CaptureSnapshot = captureSnapshot,
                WriteSnapshot = writeSnapshot,
                ApplySavedSnapshot = applySavedSnapshot
            },
            cancellationToken);
}
