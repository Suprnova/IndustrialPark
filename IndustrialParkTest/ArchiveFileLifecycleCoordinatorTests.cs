using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveFileLifecycleCoordinatorTests
{
    private static Archive CreateArchive() =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", true, false);

    private static ArchiveFileLifecycleCoordinator CreateCoordinator(
        AsyncProgressOperationHost host,
        Func<Archive> getArchive,
        Action<Archive> setArchive,
        Func<bool> isDisposed = null,
        Func<bool> isClosing = null,
        IArchiveDisposalCoordinator disposalCoordinator = null) =>
        new(
            host,
            disposalCoordinator ?? new ArchiveDisposalCoordinator(),
            isDisposed ?? (() => false),
            () => false,
            isClosing ?? (() => false),
            getArchive,
            setArchive);

    [Fact]
    public async Task ConfirmUnsavedChangesAsync_CoversAllChoicesAndSaveFailure()
    {
        Assert.True(await ArchiveFileLifecycleCoordinator.ConfirmUnsavedChangesAsync(
            () => false, () => UnsavedChangesChoice.Cancel, () => Task.FromResult(false), () => true));

        Assert.True(await ArchiveFileLifecycleCoordinator.ConfirmUnsavedChangesAsync(
            () => true, () => UnsavedChangesChoice.Discard, () => Task.FromResult(false), () => true));

        Assert.False(await ArchiveFileLifecycleCoordinator.ConfirmUnsavedChangesAsync(
            () => true, () => UnsavedChangesChoice.Cancel, () => Task.FromResult(true), () => true));

        Assert.True(await ArchiveFileLifecycleCoordinator.ConfirmUnsavedChangesAsync(
            () => true, () => UnsavedChangesChoice.Save, () => Task.FromResult(true), () => true));

        Assert.False(await ArchiveFileLifecycleCoordinator.ConfirmUnsavedChangesAsync(
            () => true, () => UnsavedChangesChoice.Save, () => Task.FromResult(false), () => true));

        Assert.False(await ArchiveFileLifecycleCoordinator.ConfirmUnsavedChangesAsync(
            () => true, () => UnsavedChangesChoice.Save, () => Task.FromResult(true), () => false));
    }

    [Fact]
    public void ConfirmDuplicateOpenFile_DetectsCaseInsensitiveFileNameMatches()
    {
        bool prompted = false;
        Assert.True(ArchiveFileLifecycleCoordinator.ConfirmDuplicateOpenFile(
            "/dir/level.hip",
            ["/other/other.hip"],
            _ => { prompted = true; return false; },
            () => true));
        Assert.False(prompted);

        Assert.False(ArchiveFileLifecycleCoordinator.ConfirmDuplicateOpenFile(
            "/dir/level.hip",
            ["/other/level.hip"],
            _ => { prompted = true; return false; },
            () => true));
        Assert.True(prompted);

        Assert.True(ArchiveFileLifecycleCoordinator.ConfirmDuplicateOpenFile(
            "/dir/level.hip",
            ["/other/level.hip"],
            _ => true,
            () => true));
    }

    [Fact]
    public async Task NewArchiveAsync_HappyPathCancelAndError()
    {
        Archive current = null;
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => current, a => current = a);

            bool disposedOld = false;
            Archive initialized = null;
            bool ok = await coordinator.NewArchiveAsync(
                hasUnsavedChanges: () => false,
                promptUnsavedChanges: () => UnsavedChangesChoice.Discard,
                saveAsync: () => Task.FromResult(true),
                promptNewArchive: () => new NewArchiveSpec(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", true, false),
                disposeArchive: _ => disposedOld = true,
                createArchive: _ => CreateArchive(),
                initializeNewArchive: a => initialized = a,
                onError: _ => { });

            Assert.True(ok);
            Assert.True(disposedOld);
            Assert.NotNull(current);
            Assert.Same(current, initialized);

            bool canceled = await coordinator.NewArchiveAsync(
                hasUnsavedChanges: () => false,
                promptUnsavedChanges: () => UnsavedChangesChoice.Discard,
                saveAsync: () => Task.FromResult(true),
                promptNewArchive: () => null,
                disposeArchive: _ => { },
                createArchive: _ => CreateArchive(),
                initializeNewArchive: _ => { },
                onError: _ => { });

            Assert.False(canceled);

            Exception reported = null;
            bool errored = await coordinator.NewArchiveAsync(
                hasUnsavedChanges: () => false,
                promptUnsavedChanges: () => UnsavedChangesChoice.Discard,
                saveAsync: () => Task.FromResult(true),
                promptNewArchive: () => new NewArchiveSpec(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", true, false),
                disposeArchive: _ => { },
                createArchive: _ => throw new InvalidOperationException("create boom"),
                initializeNewArchive: _ => { },
                onError: ex => reported = ex);

            Assert.False(errored);
            Assert.Equal("create boom", reported?.Message);
        }
        finally
        {
            current?.Dispose();
        }
    }

    [Fact]
    public async Task NewArchiveAsync_AbortsWithoutPromptingOrDisposing_WhenBusyStartsDuringConfirmUnsavedChanges()
    {
        Archive current = CreateArchive();
        using var host = new AsyncProgressOperationHost();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<AsyncOperationOutcome<bool>> busyTask = null;
        try
        {
            var coordinator = CreateCoordinator(host, () => current, a => current = a);

            bool promptedNewArchive = false;
            bool disposedArchive = false;
            bool createdArchive = false;
            bool initializedArchive = false;

            bool ok = await coordinator.NewArchiveAsync(
                hasUnsavedChanges: () => true,
                promptUnsavedChanges: () =>
                {
                    busyTask = host.RunGuardedAsync(() => gate.Task);
                    return UnsavedChangesChoice.Discard;
                },
                saveAsync: () => Task.FromResult(true),
                promptNewArchive: () =>
                {
                    promptedNewArchive = true;
                    return new NewArchiveSpec(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", true, false);
                },
                disposeArchive: _ => disposedArchive = true,
                createArchive: _ =>
                {
                    createdArchive = true;
                    return CreateArchive();
                },
                initializeNewArchive: _ => initializedArchive = true,
                onError: _ => { });

            Assert.False(ok);
            Assert.False(promptedNewArchive);
            Assert.False(disposedArchive);
            Assert.False(createdArchive);
            Assert.False(initializedArchive);
        }
        finally
        {
            gate.TrySetResult();
            if (busyTask != null)
                await busyTask;
            current?.Dispose();
        }
    }

    [Fact]
    public async Task NewArchiveAsync_AbortsWithoutDisposingOrCreating_WhenBusyStartsDuringPromptNewArchive()
    {
        Archive current = CreateArchive();
        using var host = new AsyncProgressOperationHost();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<AsyncOperationOutcome<bool>> busyTask = null;
        try
        {
            var coordinator = CreateCoordinator(host, () => current, a => current = a);

            bool disposedArchive = false;
            bool createdArchive = false;
            bool initializedArchive = false;

            bool ok = await coordinator.NewArchiveAsync(
                hasUnsavedChanges: () => false,
                promptUnsavedChanges: () => UnsavedChangesChoice.Discard,
                saveAsync: () => Task.FromResult(true),
                promptNewArchive: () =>
                {
                    busyTask = host.RunGuardedAsync(() => gate.Task);
                    return new NewArchiveSpec(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", true, false);
                },
                disposeArchive: _ => disposedArchive = true,
                createArchive: _ =>
                {
                    createdArchive = true;
                    return CreateArchive();
                },
                initializeNewArchive: _ => initializedArchive = true,
                onError: _ => { });

            Assert.False(ok);
            Assert.False(disposedArchive);
            Assert.False(createdArchive);
            Assert.False(initializedArchive);
        }
        finally
        {
            gate.TrySetResult();
            if (busyTask != null)
                await busyTask;
            current?.Dispose();
        }
    }

    [Fact]
    public async Task NewArchiveAsync_SucceedsAfterSaveThroughAsyncOperationHostCompletes()
    {
        Archive current = CreateArchive();
        Archive initial = current;
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => current, a => current = a);

            bool saved = false;
            bool promptedNewArchive = false;
            bool disposedArchive = false;
            Archive initialized = null;

            bool ok = await coordinator.NewArchiveAsync(
                hasUnsavedChanges: () => true,
                promptUnsavedChanges: () => UnsavedChangesChoice.Save,
                saveAsync: async () =>
                {
                    var outcome = await host.RunWithProgressAsync(
                        "Saving",
                        (_, _) =>
                        {
                            saved = true;
                            return Task.CompletedTask;
                        },
                        cancellable: false,
                        cancellationToken: TestContext.Current.CancellationToken);
                    return outcome.Succeeded;
                },
                promptNewArchive: () =>
                {
                    promptedNewArchive = true;
                    return new NewArchiveSpec(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", true, false);
                },
                disposeArchive: _ =>
                {
                    disposedArchive = true;
                    initial.Dispose();
                },
                createArchive: _ => CreateArchive(),
                initializeNewArchive: a => initialized = a,
                onError: _ => { });

            Assert.True(ok);
            Assert.True(saved);
            Assert.True(promptedNewArchive);
            Assert.True(disposedArchive);
            Assert.NotNull(current);
            Assert.NotSame(initial, current);
            Assert.Same(current, initialized);
        }
        finally
        {
            current?.Dispose();
            if (!ReferenceEquals(current, initial))
                initial.Dispose();
        }
    }

    [Fact]
    public async Task OpenArchiveFlowAsync_AbortsAtEntry_WhenAsyncOperationHostIsRunning()
    {
        Archive current = CreateArchive();
        using var host = new AsyncProgressOperationHost();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<AsyncOperationOutcome<bool>> busyTask = host.RunGuardedAsync(() => gate.Task);
        try
        {
            var coordinator = CreateCoordinator(host, () => current, a => current = a);

            bool promptedUnsaved = false;
            bool selectedFile = false;
            bool confirmedDuplicate = false;
            bool openedFile = false;
            bool updatedFilesize = false;

            bool ok = await coordinator.OpenArchiveFlowAsync(
                hasUnsavedChanges: () => { promptedUnsaved = true; return true; },
                promptUnsavedChanges: () => { promptedUnsaved = true; return UnsavedChangesChoice.Discard; },
                saveAsync: () => Task.FromResult(true),
                selectFileToOpen: () => { selectedFile = true; return "level.hip"; },
                getOpenArchiveFilePaths: () => ["other.hip"],
                confirmDuplicateFile: _ => { confirmedDuplicate = true; return true; },
                openFileAsync: _ => { openedFile = true; return Task.FromResult(true); },
                updateFilesizeStatus: () => updatedFilesize = true);

            Assert.False(ok);
            Assert.False(promptedUnsaved);
            Assert.False(selectedFile);
            Assert.False(confirmedDuplicate);
            Assert.False(openedFile);
            Assert.False(updatedFilesize);
        }
        finally
        {
            gate.TrySetResult();
            await busyTask;
            current?.Dispose();
        }
    }

    [Fact]
    public async Task OpenArchiveFlowAsync_AbortsAfterEachModalPrompt_WhenBusyStartsDuringPrompt()
    {
        Archive current = CreateArchive();
        try
        {
            // 1) Busy starts during ConfirmUnsavedChangesAsync prompt
            using (var host = new AsyncProgressOperationHost())
            {
                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<AsyncOperationOutcome<bool>> busyTask = null;
                try
                {
                    var coordinator = CreateCoordinator(host, () => current, a => current = a);
                    bool selectedFile = false;
                    bool openedFile = false;
                    bool updatedFilesize = false;

                    bool ok = await coordinator.OpenArchiveFlowAsync(
                        hasUnsavedChanges: () => true,
                        promptUnsavedChanges: () =>
                        {
                            busyTask = host.RunGuardedAsync(() => gate.Task);
                            return UnsavedChangesChoice.Discard;
                        },
                        saveAsync: () => Task.FromResult(true),
                        selectFileToOpen: () => { selectedFile = true; return "level.hip"; },
                        getOpenArchiveFilePaths: () => [],
                        confirmDuplicateFile: _ => true,
                        openFileAsync: _ => { openedFile = true; return Task.FromResult(true); },
                        updateFilesizeStatus: () => updatedFilesize = true);

                    Assert.False(ok);
                    Assert.False(selectedFile);
                    Assert.False(openedFile);
                    Assert.False(updatedFilesize);
                }
                finally
                {
                    gate.TrySetResult();
                    if (busyTask != null)
                        await busyTask;
                }
            }

            // 2) Busy starts during selectFileToOpen
            using (var host = new AsyncProgressOperationHost())
            {
                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<AsyncOperationOutcome<bool>> busyTask = null;
                try
                {
                    var coordinator = CreateCoordinator(host, () => current, a => current = a);
                    bool checkedDuplicates = false;
                    bool openedFile = false;
                    bool updatedFilesize = false;

                    bool ok = await coordinator.OpenArchiveFlowAsync(
                        hasUnsavedChanges: () => false,
                        promptUnsavedChanges: () => UnsavedChangesChoice.Discard,
                        saveAsync: () => Task.FromResult(true),
                        selectFileToOpen: () =>
                        {
                            busyTask = host.RunGuardedAsync(() => gate.Task);
                            return "/dir/level.hip";
                        },
                        getOpenArchiveFilePaths: () => { checkedDuplicates = true; return ["/other/level.hip"]; },
                        confirmDuplicateFile: _ => true,
                        openFileAsync: _ => { openedFile = true; return Task.FromResult(true); },
                        updateFilesizeStatus: () => updatedFilesize = true);

                    Assert.False(ok);
                    Assert.False(checkedDuplicates);
                    Assert.False(openedFile);
                    Assert.False(updatedFilesize);
                }
                finally
                {
                    gate.TrySetResult();
                    if (busyTask != null)
                        await busyTask;
                }
            }

            // 3) Busy starts during confirmDuplicateFile
            using (var host = new AsyncProgressOperationHost())
            {
                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<AsyncOperationOutcome<bool>> busyTask = null;
                try
                {
                    var coordinator = CreateCoordinator(host, () => current, a => current = a);
                    bool openedFile = false;
                    bool updatedFilesize = false;

                    bool ok = await coordinator.OpenArchiveFlowAsync(
                        hasUnsavedChanges: () => false,
                        promptUnsavedChanges: () => UnsavedChangesChoice.Discard,
                        saveAsync: () => Task.FromResult(true),
                        selectFileToOpen: () => "/dir/level.hip",
                        getOpenArchiveFilePaths: () => ["/other/level.hip"],
                        confirmDuplicateFile: _ =>
                        {
                            busyTask = host.RunGuardedAsync(() => gate.Task);
                            return true;
                        },
                        openFileAsync: _ => { openedFile = true; return Task.FromResult(true); },
                        updateFilesizeStatus: () => updatedFilesize = true);

                    Assert.False(ok);
                    Assert.False(openedFile);
                    Assert.False(updatedFilesize);
                }
                finally
                {
                    gate.TrySetResult();
                    if (busyTask != null)
                        await busyTask;
                }
            }
        }
        finally
        {
            current?.Dispose();
        }
    }

    [Fact]
    public async Task OpenArchiveFlowAsync_SucceedsAfterSaveThroughAsyncOperationHostCompletes()
    {
        Archive current = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => current, a => current = a);

            bool saved = false;
            string openedPath = null;
            bool updatedFilesize = false;

            bool ok = await coordinator.OpenArchiveFlowAsync(
                hasUnsavedChanges: () => true,
                promptUnsavedChanges: () => UnsavedChangesChoice.Save,
                saveAsync: async () =>
                {
                    var outcome = await host.RunWithProgressAsync(
                        "Saving",
                        (_, _) =>
                        {
                            saved = true;
                            return Task.CompletedTask;
                        },
                        cancellable: false,
                        cancellationToken: TestContext.Current.CancellationToken);
                    return outcome.Succeeded;
                },
                selectFileToOpen: () => "/dir/next.hip",
                getOpenArchiveFilePaths: () => [],
                confirmDuplicateFile: _ => true,
                openFileAsync: path =>
                {
                    openedPath = path;
                    return Task.FromResult(true);
                },
                updateFilesizeStatus: () => updatedFilesize = true);

            Assert.True(ok);
            Assert.True(saved);
            Assert.Equal("/dir/next.hip", openedPath);
            Assert.True(updatedFilesize);
        }
        finally
        {
            current?.Dispose();
        }
    }

    [Fact]
    public async Task CloseArchiveFlowAsync_AbortsAtEntryAndAfterPrompt_WhenBusy_AndSucceedsAfterNormalSave()
    {
        Archive current = CreateArchive();
        try
        {
            // 1) Aborts at entry when busy
            using (var host = new AsyncProgressOperationHost())
            {
                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<AsyncOperationOutcome<bool>> busyTask = host.RunGuardedAsync(() => gate.Task);
                try
                {
                    var coordinator = CreateCoordinator(host, () => current, a => current = a);
                    bool prompted = false;
                    bool closed = false;
                    bool activated = false;

                    bool ok = await coordinator.CloseArchiveFlowAsync(
                        hasUnsavedChanges: () => { prompted = true; return true; },
                        promptUnsavedChanges: () => { prompted = true; return UnsavedChangesChoice.Discard; },
                        saveAsync: () => Task.FromResult(true),
                        closeArchiveEditorAsync: () => { closed = true; return Task.CompletedTask; },
                        activateMainForm: () => activated = true);

                    Assert.False(ok);
                    Assert.False(prompted);
                    Assert.False(closed);
                    Assert.False(activated);
                }
                finally
                {
                    gate.TrySetResult();
                    await busyTask;
                }
            }

            // 2) Aborts when busy starts during ConfirmUnsavedChangesAsync prompt
            using (var host = new AsyncProgressOperationHost())
            {
                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<AsyncOperationOutcome<bool>> busyTask = null;
                try
                {
                    var coordinator = CreateCoordinator(host, () => current, a => current = a);
                    bool closed = false;
                    bool activated = false;

                    bool ok = await coordinator.CloseArchiveFlowAsync(
                        hasUnsavedChanges: () => true,
                        promptUnsavedChanges: () =>
                        {
                            busyTask = host.RunGuardedAsync(() => gate.Task);
                            return UnsavedChangesChoice.Discard;
                        },
                        saveAsync: () => Task.FromResult(true),
                        closeArchiveEditorAsync: () => { closed = true; return Task.CompletedTask; },
                        activateMainForm: () => activated = true);

                    Assert.False(ok);
                    Assert.False(closed);
                    Assert.False(activated);
                }
                finally
                {
                    gate.TrySetResult();
                    if (busyTask != null)
                        await busyTask;
                }
            }

            // 3) Succeeds after normal saveAsync completes through AsyncProgressOperationHost
            using (var host = new AsyncProgressOperationHost())
            {
                var coordinator = CreateCoordinator(host, () => current, a => current = a);
                bool saved = false;
                bool closed = false;
                bool activated = false;

                bool ok = await coordinator.CloseArchiveFlowAsync(
                    hasUnsavedChanges: () => true,
                    promptUnsavedChanges: () => UnsavedChangesChoice.Save,
                    saveAsync: async () =>
                    {
                        var outcome = await host.RunWithProgressAsync(
                            "Saving",
                            (_, _) =>
                            {
                                saved = true;
                                return Task.CompletedTask;
                            },
                            cancellable: false,
                            cancellationToken: TestContext.Current.CancellationToken);
                        return outcome.Succeeded;
                    },
                    closeArchiveEditorAsync: () =>
                    {
                        closed = true;
                        return Task.CompletedTask;
                    },
                    activateMainForm: () => activated = true);

                Assert.True(ok);
                Assert.True(saved);
                Assert.True(closed);
                Assert.True(activated);
            }
        }
        finally
        {
            current?.Dispose();
        }
    }

    [Fact]
    public async Task OpenFileAsync_HappyPathErrorAndDisposedCleanup()
    {
        Archive current = null;
        bool isDisposed = false;
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => current, a => current = a, isDisposed: () => isDisposed);

            int pauseDisposed = 0;
            bool applied = false;
            EditorUpdateKind? updateKind = null;

            bool ok = await coordinator.OpenFileAsync(
                fileName: "hb01.hip",
                notifyEditorUpdate: true,
                showErrorDialog: true,
                disposeArchive: _ => { },
                beginPauseMatrixRecalculation: () => new TrackingScope(() => pauseDisposed++),
                openArchive: (_, _, _) => new ArchiveOpenResult
                {
                    Archive = CreateArchive(),
                    Errors = []
                },
                applyOpenResult: (_, result) =>
                {
                    current = result.Archive;
                    applied = true;
                },
                showOpenError: _ => { },
                onEditorUpdate: kind => updateKind = kind,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(ok);
            Assert.True(applied);
            Assert.Equal(1, pauseDisposed);
            Assert.Equal(EditorUpdateKind.All, updateKind);

            string shownError = null;
            bool failed = await coordinator.OpenFileAsync(
                fileName: "bad.hip",
                notifyEditorUpdate: true,
                showErrorDialog: true,
                disposeArchive: _ => { },
                beginPauseMatrixRecalculation: () => new TrackingScope(() => pauseDisposed++),
                openArchive: (_, _, _) => throw new InvalidOperationException("corrupt hip"),
                applyOpenResult: (_, _) => { },
                showOpenError: msg => shownError = msg,
                onEditorUpdate: _ => { },
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.False(failed);
            Assert.Contains("corrupt hip", shownError);
            Assert.Equal(2, pauseDisposed);

            // Simulate form becoming disposed during async load: archive must be released, not applied
            Archive leakedArchive = CreateArchive();
            bool appliedAfterDispose = false;
            bool disposedResult = await coordinator.OpenFileAsync(
                fileName: "late.hip",
                notifyEditorUpdate: true,
                showErrorDialog: true,
                disposeArchive: _ => { },
                beginPauseMatrixRecalculation: () => new TrackingScope(() => pauseDisposed++),
                openArchive: (_, _, _) =>
                {
                    isDisposed = true;
                    return new ArchiveOpenResult { Archive = leakedArchive, Errors = [] };
                },
                applyOpenResult: (_, _) => appliedAfterDispose = true,
                showOpenError: _ => { },
                onEditorUpdate: _ => { },
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.False(disposedResult);
            Assert.False(appliedAfterDispose);
            Assert.Equal(3, pauseDisposed);
        }
        finally
        {
            current?.Dispose();
        }
    }

    [Fact]
    public void TryResolveSaveTargetAndBackup_HandlesPromptYesNoCancelAndNonExistentFile()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive, _ => { });

            Assert.True(coordinator.TryResolveSaveTargetAndBackup(
                "level.hip", null, _ => false, _ => UnsavedChangesChoice.Cancel, out string target, out bool backup));
            Assert.Equal("level.hip", target);
            Assert.False(backup);

            Assert.True(coordinator.TryResolveSaveTargetAndBackup(
                "level.hip", null, _ => true, _ => UnsavedChangesChoice.Save, out _, out backup));
            Assert.True(backup);

            Assert.True(coordinator.TryResolveSaveTargetAndBackup(
                "level.hip", null, _ => true, _ => UnsavedChangesChoice.Discard, out _, out backup));
            Assert.False(backup);

            Assert.False(coordinator.TryResolveSaveTargetAndBackup(
                "level.hip", null, _ => true, _ => UnsavedChangesChoice.Cancel, out _, out _));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task SaveArchiveAsync_HappyPathAndError()
    {
        var archive = CreateArchive();
        try
        {
            using var host = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(host, () => archive, _ => { });

            bool wrote = false;
            bool applied = false;
            bool ok = await coordinator.SaveArchiveAsync(
                path: "/tmp/test.hip",
                createBackupSetting: false,
                fileExists: _ => false,
                promptBackupChoice: _ => UnsavedChangesChoice.Discard,
                showError: _ => { },
                captureSnapshot: (a, p, b) => a.CaptureSaveSnapshot(p, b),
                writeSnapshot: _ => wrote = true,
                applySavedSnapshot: (_, _) => applied = true,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(ok);
            Assert.True(wrote);
            Assert.True(applied);

            string error = null;
            bool failed = await coordinator.SaveArchiveAsync(
                path: "/tmp/test.hip",
                createBackupSetting: false,
                fileExists: _ => false,
                promptBackupChoice: _ => UnsavedChangesChoice.Discard,
                showError: msg => error = msg,
                captureSnapshot: (a, p, b) => a.CaptureSaveSnapshot(p, b),
                writeSnapshot: _ => throw new InvalidOperationException("disk error"),
                applySavedSnapshot: (_, _) => { },
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.False(failed);
            Assert.Contains("disk error", error);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void DisposeArchive_ClearsReferenceAndRunsLifecycleCallbacks()
    {
        Archive current = CreateArchive();
        using var host = new AsyncProgressOperationHost();
        var coordinator = CreateCoordinator(host, () => current, a => current = a);

        var order = new List<string>();
        coordinator.DisposeArchive(
            showProgressBar: false,
            stopPendingUiWork: () => order.Add("stop"),
            createProgress: () => null,
            beforeDispose: () => order.Add("before"),
            beginTextureUpdates: () => order.Add("texBegin"),
            endTextureUpdates: () => order.Add("texEnd"),
            afterDisposeCleanup: () => order.Add("after"));

        Assert.Null(current);
        Assert.Equal(["stop", "before", "texBegin", "texEnd", "after"], order);
    }

    [Fact]
    public void FilterSignificantOpenErrorsAndFormatTextureDisplayErrors_FilterAndFormatCorrectly()
    {
        var filtered = ArchiveFileLifecycleCoordinator.FilterSignificantOpenErrors([
            new AssetError { assetID = 1u, assetName = "ok", assetType = new AssetKind(AssetType.Marker), reason = ErrorReason.NoError, exception = "" },
            new AssetError { assetID = 2u, assetName = "nodata", assetType = new AssetKind(AssetType.Marker), reason = ErrorReason.NoData, exception = "" },
            new AssetError { assetID = 3u, assetName = "broken", assetType = new AssetKind(AssetType.Marker), reason = ErrorReason.ParseException, exception = "boom" }
        ]);
        Assert.Single(filtered);
        Assert.Equal(3u, filtered[0].assetID);

        Assert.Null(ArchiveFileLifecycleCoordinator.FormatTextureDisplayErrors(null));
        Assert.Null(ArchiveFileLifecycleCoordinator.FormatTextureDisplayErrors([]));
        Assert.Equal("single error", ArchiveFileLifecycleCoordinator.FormatTextureDisplayErrors([
            new TextureDecodeError(1u, "tex1", "single error")
        ]));

        string multi = ArchiveFileLifecycleCoordinator.FormatTextureDisplayErrors([
            new TextureDecodeError(1u, "tex1", "err1"),
            new TextureDecodeError(2u, "tex2", "err2")
        ]);
        Assert.Contains("2 texture(s)", multi);
        Assert.Contains("err1", multi);
        Assert.Contains("err2", multi);
    }

    private sealed class TrackingScope(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
