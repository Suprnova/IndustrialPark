using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed partial class ArchiveFileLifecycleCoordinator
{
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
            if (CanContinue(requireArchive: false))
                onError?.Invoke(ex);
            return false;
        }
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

    private bool CanContinue(bool requireArchive) =>
        ArchiveEditorAsyncGuard.CanContinue(isDisposed(), isDisposing(), isClosing(), requireArchive, getCurrentArchive());

    private bool CanContinueWhenIdle(bool requireArchive) =>
        ArchiveEditorAsyncGuard.CanContinueWhenIdle(asyncOperationHost.IsRunning, isDisposed(), isDisposing(), isClosing(), requireArchive, getCurrentArchive());

    private bool CanContinueWhenIdle(Archive expectedArchive) =>
        ArchiveEditorAsyncGuard.CanContinueWhenIdle(asyncOperationHost.IsRunning, isDisposed(), isDisposing(), isClosing(), requireArchive: true, archive: getCurrentArchive(), expectedArchive: expectedArchive);

    private bool CanContinue(Archive expectedArchive) =>
        ArchiveEditorAsyncGuard.CanContinue(isDisposed(), isDisposing(), isClosing(), requireArchive: true, archive: getCurrentArchive(), expectedArchive: expectedArchive);
}
