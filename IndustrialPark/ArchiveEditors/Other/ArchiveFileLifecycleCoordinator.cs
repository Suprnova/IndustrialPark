using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors;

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

public sealed class ArchiveFileLifecycleCoordinator
{
    private static readonly HashSet<ErrorReason> ErrorsToIgnore =
        [ErrorReason.NoError, ErrorReason.NoData, ErrorReason.SkipBuildTesting];

    private readonly AsyncProgressOperationHost asyncOperationHost;
    private readonly IArchiveDisposalCoordinator disposalCoordinator;
    private readonly Func<bool> isDisposed;
    private readonly Func<bool> isDisposing;
    private readonly Func<bool> isClosing;
    private readonly Func<Archive> getCurrentArchive;
    private readonly Action<Archive> setCurrentArchive;

    public ArchiveFileLifecycleCoordinator(
        AsyncProgressOperationHost asyncOperationHost,
        IArchiveDisposalCoordinator disposalCoordinator,
        Func<bool> isDisposed,
        Func<bool> isDisposing,
        Func<bool> isClosing,
        Func<Archive> getCurrentArchive,
        Action<Archive> setCurrentArchive)
    {
        ArgumentNullException.ThrowIfNull(asyncOperationHost);
        ArgumentNullException.ThrowIfNull(disposalCoordinator);
        ArgumentNullException.ThrowIfNull(getCurrentArchive);
        ArgumentNullException.ThrowIfNull(setCurrentArchive);

        this.asyncOperationHost = asyncOperationHost;
        this.disposalCoordinator = disposalCoordinator;
        this.isDisposed = isDisposed ?? (() => false);
        this.isDisposing = isDisposing ?? (() => false);
        this.isClosing = isClosing ?? (() => false);
        this.getCurrentArchive = getCurrentArchive;
        this.setCurrentArchive = setCurrentArchive;
    }

    public static async Task<bool> ConfirmUnsavedChangesAsync(
        Func<bool> hasUnsavedChanges,
        Func<UnsavedChangesChoice> promptUnsavedChanges,
        Func<Task<bool>> saveAsync,
        Func<bool> canContinue)
    {
        ArgumentNullException.ThrowIfNull(hasUnsavedChanges);
        ArgumentNullException.ThrowIfNull(promptUnsavedChanges);
        ArgumentNullException.ThrowIfNull(saveAsync);

        if (hasUnsavedChanges())
        {
            UnsavedChangesChoice choice = promptUnsavedChanges();
            if (choice == UnsavedChangesChoice.Cancel)
                return false;
            if (choice == UnsavedChangesChoice.Save && !await saveAsync())
                return false;
        }

        return canContinue == null || canContinue();
    }

    public static bool ConfirmDuplicateOpenFile(
        string candidateFilePath,
        IEnumerable<string> openArchiveFilePaths,
        Func<string, bool> confirmDuplicate,
        Func<bool> canContinue)
    {
        if (string.IsNullOrWhiteSpace(candidateFilePath) || openArchiveFilePaths == null)
            return true;

        string candidateName = Path.GetFileName(candidateFilePath);
        bool shouldOpen = true;
        foreach (string openPath in openArchiveFilePaths)
        {
            if (Path.GetFileName(openPath) == candidateName)
            {
                bool confirmed = confirmDuplicate != null && confirmDuplicate(candidateName);
                if (canContinue != null && !canContinue())
                    return false;
                if (!confirmed)
                    shouldOpen = false;
            }
        }

        return shouldOpen;
    }

    public async Task<bool> NewArchiveAsync(
        Func<bool> hasUnsavedChanges,
        Func<UnsavedChangesChoice> promptUnsavedChanges,
        Func<Task<bool>> saveAsync,
        Func<NewArchiveSpec> promptNewArchive,
        Action<bool> disposeArchive,
        Func<NewArchiveSpec, Archive> createArchive,
        Action<Archive> initializeNewArchive,
        Action<Exception> onError)
    {
        ArgumentNullException.ThrowIfNull(promptNewArchive);
        ArgumentNullException.ThrowIfNull(disposeArchive);
        ArgumentNullException.ThrowIfNull(createArchive);
        ArgumentNullException.ThrowIfNull(initializeNewArchive);

        if (!CanContinueWhenIdle(requireArchive: false))
            return false;

        try
        {
            if (!await ConfirmUnsavedChangesAsync(
                    hasUnsavedChanges,
                    promptUnsavedChanges,
                    saveAsync,
                    () => CanContinueWhenIdle(requireArchive: false)))
                return false;

            NewArchiveSpec spec = promptNewArchive();
            if (spec == null || !CanContinueWhenIdle(requireArchive: false))
                return false;

            disposeArchive(true);
            Archive created = createArchive(spec);
            setCurrentArchive(created);
            initializeNewArchive(created);
            return true;
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex);
            return false;
        }
    }

    public async Task<bool> OpenArchiveFlowAsync(
        Func<bool> hasUnsavedChanges,
        Func<UnsavedChangesChoice> promptUnsavedChanges,
        Func<Task<bool>> saveAsync,
        Func<string> selectFileToOpen,
        Func<IEnumerable<string>> getOpenArchiveFilePaths,
        Func<string, bool> confirmDuplicateFile,
        Func<string, Task<bool>> openFileAsync,
        Action updateFilesizeStatus)
    {
        ArgumentNullException.ThrowIfNull(selectFileToOpen);
        ArgumentNullException.ThrowIfNull(openFileAsync);

        if (!CanContinueWhenIdle(requireArchive: false))
            return false;

        if (!await ConfirmUnsavedChangesAsync(
                hasUnsavedChanges,
                promptUnsavedChanges,
                saveAsync,
                () => CanContinueWhenIdle(requireArchive: false)))
            return false;

        string fileName = selectFileToOpen();
        if (string.IsNullOrEmpty(fileName) || !CanContinueWhenIdle(requireArchive: false))
            return false;

        bool shouldOpen = ConfirmDuplicateOpenFile(
            fileName,
            getOpenArchiveFilePaths?.Invoke(),
            confirmDuplicateFile,
            () => CanContinueWhenIdle(requireArchive: false));

        if (!CanContinueWhenIdle(requireArchive: false))
            return false;

        bool opened = shouldOpen && await openFileAsync(fileName);
        if (CanContinue(requireArchive: false))
            updateFilesizeStatus?.Invoke();

        return opened;
    }

    public async Task<bool> CloseArchiveFlowAsync(
        Func<bool> hasUnsavedChanges,
        Func<UnsavedChangesChoice> promptUnsavedChanges,
        Func<Task<bool>> saveAsync,
        Func<Task> closeArchiveEditorAsync,
        Action activateMainForm)
    {
        ArgumentNullException.ThrowIfNull(closeArchiveEditorAsync);

        if (!CanContinueWhenIdle(requireArchive: false))
            return false;

        if (!await ConfirmUnsavedChangesAsync(
                hasUnsavedChanges,
                promptUnsavedChanges,
                saveAsync,
                () => CanContinueWhenIdle(requireArchive: false)))
            return false;

        await closeArchiveEditorAsync();
        activateMainForm?.Invoke();
        return true;
    }

    public async Task<bool> OpenFileAsync(
        string fileName,
        bool notifyEditorUpdate,
        bool showErrorDialog,
        Action<bool> disposeArchive,
        Func<IDisposable> beginPauseMatrixRecalculation,
        Func<string, IProgress<OperationProgress>, CancellationToken, ArchiveOpenResult> openArchive,
        Action<string, ArchiveOpenResult> applyOpenResult,
        Action<string> showOpenError,
        Action<EditorUpdateKind> onEditorUpdate,
        Action<ArchiveVersionMismatch> showVersionMismatchWarning = null,
        Action<string> showTextureDisplayWarning = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(disposeArchive);
        ArgumentNullException.ThrowIfNull(openArchive);
        ArgumentNullException.ThrowIfNull(applyOpenResult);

        if (asyncOperationHost.IsRunning || !CanContinue(requireArchive: false))
            return false;

        disposeArchive(true);
        IDisposable pauseScope = beginPauseMatrixRecalculation?.Invoke();
        ArchiveOpenResult committedResult = null;

        try
        {
            string displayName = Path.GetFileName(fileName);
            AsyncOperationOutcome<ArchiveOpenResult> outcome = await asyncOperationHost.RunWithProgressAsync(
                "Opening " + displayName,
                (progress, ct) => Task.FromResult(openArchive(fileName, progress, ct)),
                cancellable: false,
                initialProgress: OperationProgress.Indeterminate($"Opening {displayName}..."),
                cancellationToken: cancellationToken);

            if (!outcome.Executed || outcome.Canceled)
            {
                ReleaseOpenResult(outcome.Result);
                return false;
            }

            if (outcome.Error != null)
            {
                ReleaseOpenResult(outcome.Result);
                if (showErrorDialog && CanContinue(requireArchive: false))
                    showOpenError?.Invoke($"There was an error opening the archive: {outcome.Error.Message}");
                return false;
            }

            if (!CanContinue(requireArchive: false))
            {
                ReleaseOpenResult(outcome.Result);
                return false;
            }

            applyOpenResult(fileName, outcome.Result);
            committedResult = outcome.Result;
        }
        finally
        {
            pauseScope?.Dispose();
            if (notifyEditorUpdate && CanContinue(requireArchive: false))
                onEditorUpdate?.Invoke(EditorUpdateKind.All);
        }

        if (committedResult != null)
        {
            Archive committedArchive = committedResult.Archive;
            if (committedResult.VersionMismatchWarning is { } mismatch &&
                showVersionMismatchWarning != null &&
                CanContinue(committedArchive))
            {
                showVersionMismatchWarning(mismatch);
            }

            string textureErrorMessage = FormatTextureDisplayErrors(committedResult.PreDecodedTextures?.Errors);
            if (textureErrorMessage != null &&
                showTextureDisplayWarning != null &&
                CanContinue(committedArchive))
            {
                showTextureDisplayWarning(textureErrorMessage);
            }
        }

        return true;
    }

    public static IReadOnlyList<AssetError> FilterSignificantOpenErrors(IEnumerable<AssetError> errors) =>
        errors?.Where(e => !ErrorsToIgnore.Contains(e.reason)).ToList() ?? [];

    public static string FormatTextureDisplayErrors(IReadOnlyList<TextureDecodeError> textureErrors)
    {
        if (textureErrors == null || textureErrors.Count == 0)
            return null;

        return textureErrors.Count == 1
            ? textureErrors[0].Message
            : $"{textureErrors.Count} texture(s) could not be added to texture display:\n{string.Join("\n", textureErrors.Select(e => e.Message))}";
    }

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

        if (!CanContinue(requireArchive: true))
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
            if (!CanContinue(targetArchive))
                return false;
            if (choice != UnsavedChangesChoice.Save && choice != UnsavedChangesChoice.Discard)
                return false;
            shouldCreateBackup = choice == UnsavedChangesChoice.Save;
        }

        createBackup = shouldCreateBackup.Value;
        return true;
    }

    public async Task<bool> SaveArchiveAsync(
        string path,
        bool? createBackupSetting,
        Func<string, bool> fileExists,
        Func<string, UnsavedChangesChoice> promptBackupChoice,
        Action<string> showError,
        Func<Archive, string, bool, ArchiveSaveSnapshot> captureSnapshot = null,
        Action<ArchiveSaveSnapshot> writeSnapshot = null,
        Action<Archive, ArchiveSaveSnapshot> applySavedSnapshot = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryResolveSaveTargetAndBackup(path, createBackupSetting, fileExists, promptBackupChoice, out string target, out bool createBackup))
            return false;

        Archive targetArchive = getCurrentArchive();
        if (!CanContinue(targetArchive))
            return false;

        captureSnapshot ??= (arch, targetPath, backup) => arch.CaptureSaveSnapshot(targetPath, backup);
        writeSnapshot ??= Archive.WriteSaveSnapshot;
        applySavedSnapshot ??= (arch, snapshot) => arch.ApplySavedSnapshot(snapshot);

        ArchiveSaveSnapshot saveSnapshot;
        try
        {
            saveSnapshot = captureSnapshot(targetArchive, target, createBackup);
        }
        catch (Exception ex)
        {
            if (CanContinue(targetArchive))
                showError?.Invoke($"Error saving archive: {ex.Message}");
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
                showError?.Invoke($"Error saving archive: {outcome.Error.Message}");
            return false;
        }

        if (outcome.Succeeded && CanContinue(targetArchive))
            applySavedSnapshot(targetArchive, saveSnapshot);

        return outcome.Succeeded;
    }

    public void DisposeArchive(
        bool showProgressBar,
        Action stopPendingUiWork,
        Func<IArchiveDisposalProgress> createProgress,
        Action beforeDispose,
        Action beginTextureUpdates,
        Action endTextureUpdates,
        Action afterDisposeCleanup)
    {
        stopPendingUiWork?.Invoke();

        Archive archiveToDispose = getCurrentArchive();
        if (archiveToDispose == null)
            return;

        bool canShowProgressBar = showProgressBar && !isDisposed() && !isDisposing();
        disposalCoordinator.Dispose(new ArchiveDisposalContext
        {
            ShowProgressBar = canShowProgressBar,
            AssetCount = archiveToDispose.AssetCount,
            CreateProgress = createProgress,
            SubscribeToAssetRemoved = onAssetRemoved =>
                archiveToDispose.Subscriber.SubscribeToAssetRemoved((_, _) => onAssetRemoved()),
            BeforeDispose = beforeDispose,
            BeginTextureUpdates = beginTextureUpdates,
            DisposeArchive = () => archiveToDispose.Dispose(),
            EndTextureUpdates = endTextureUpdates,
            AfterDisposeCleanup = () =>
            {
                setCurrentArchive(null);
                afterDisposeCleanup?.Invoke();
            }
        });
    }

    private static void ReleaseOpenResult(ArchiveOpenResult result)
    {
        result?.PreDecodedTextures?.ReleaseBuffers();
        result?.Archive?.Dispose();
    }

    private bool CanContinue(bool requireArchive) =>
        ArchiveEditorAsyncGuard.CanContinue(isDisposed(), isDisposing(), isClosing(), requireArchive, getCurrentArchive());

    private bool CanContinueWhenIdle(bool requireArchive) =>
        ArchiveEditorAsyncGuard.CanContinueWhenIdle(asyncOperationHost.IsRunning, isDisposed(), isDisposing(), isClosing(), requireArchive, getCurrentArchive());

    private bool CanContinue(Archive expectedArchive) =>
        ArchiveEditorAsyncGuard.CanContinue(isDisposed(), isDisposing(), isClosing(), requireArchive: true, archive: getCurrentArchive(), expectedArchive: expectedArchive);
}
