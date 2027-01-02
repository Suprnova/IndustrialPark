using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.AssetEditors;

public sealed class SoundEditorWorkflowControllerTests
{
    private static Archive CreateArchive(
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube) =>
        new(
            platform,
            game,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2026-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

    private static (Archive Archive, AssetSound Sound, AssetHost Host) CreateSoundFixture(
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.Xbox)
    {
        var archive = CreateArchive(game, platform);
        var sound = new AssetSound("test_sound", AssetType.Sound, game, platform, [1, 2, 3, 4]);
        var layer = archive.GetOrCreateLayerOfType(LayerType.Default);
        archive.AddNewAsset(sound, layer);
        archive.TryGetHost(sound.assetID, out AssetHost host);
        return (archive, sound, host);
    }

    [Fact]
    public void IsModalActionBusy_UnifiesOperationRunnerAndProgressCoordinator_AndGatesAllEntryPoints()
    {
        var (archive, _, host) = CreateSoundFixture();
        try
        {
            bool closed = false;
            bool disposed = false;
            bool operationRunning = false;
            bool progressRunning = false;

            var controller = new SoundEditorWorkflowController(
                isClosed: () => closed,
                isDisposedOrDisposing: () => disposed,
                isOperationRunning: () => operationRunning,
                isProgressRunning: () => progressRunning);

            var modalContext = new EditorModalContext(1, host, archive);

            // Idle: not busy, all actions allowed.
            Assert.False(controller.IsModalActionBusy);
            Assert.Equal(SoundEditorWorkflowState.Idle, controller.WorkflowState);
            Assert.True(controller.CanStartTransfer(archive, host));
            Assert.True(controller.CanStartPlayback(archive, host));
            Assert.True(controller.CanBeginPlayback());
            Assert.True(controller.CanBeginEncodedImport());
            Assert.True(controller.ShouldRestoreActionsAfterPlayback());
            Assert.True(InternalEditorActionHelper.CanStartModalAction(closed, disposed, controller.IsModalActionBusy, host));
            Assert.True(InternalEditorActionHelper.CanContinueModalAction(modalContext, closed, disposed, controller.IsModalActionBusy, 1, host, archive, requireArchive: true));

            // Playback active on operationRunner only -> IsModalActionBusy is true, blocking transfers, encoded import, and asset removal.
            operationRunning = true;
            Assert.True(controller.IsModalActionBusy);
            Assert.False(controller.CanStartTransfer(archive, host));
            Assert.False(controller.CanStartPlayback(archive, host));
            Assert.False(controller.CanBeginPlayback());
            Assert.False(controller.CanBeginEncodedImport());
            Assert.False(controller.ShouldRestoreActionsAfterPlayback());
            Assert.False(InternalEditorActionHelper.CanStartModalAction(closed, disposed, controller.IsModalActionBusy, host));
            Assert.False(InternalEditorActionHelper.CanContinueModalAction(modalContext, closed, disposed, controller.IsModalActionBusy, 1, host, archive, requireArchive: true));

            // Progress coordinator active only -> IsModalActionBusy is true.
            operationRunning = false;
            progressRunning = true;
            Assert.True(controller.IsModalActionBusy);
            Assert.False(controller.CanStartTransfer(archive, host));
            Assert.False(controller.CanStartPlayback(archive, host));
            Assert.False(controller.CanBeginEncodedImport());
            Assert.False(InternalEditorActionHelper.CanStartModalAction(closed, disposed, controller.IsModalActionBusy, host));

            // Both active -> IsModalActionBusy is true.
            operationRunning = true;
            Assert.True(controller.IsModalActionBusy);

            // Both idle again -> unblocked; missing archive/host still rejected.
            operationRunning = false;
            progressRunning = false;
            Assert.False(controller.IsModalActionBusy);
            Assert.False(controller.CanStartTransfer(null, host));
            Assert.False(controller.CanStartTransfer(archive, null));
            Assert.False(controller.CanStartPlayback(null, host));
            Assert.False(controller.CanStartPlayback(archive, null));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task IsModalActionBusy_TracksLiveAsyncOperationRunnerDuringPlayback()
    {
        var ct = TestContext.Current.CancellationToken;
        var (archive, _, host) = CreateSoundFixture();
        using var runner = new AsyncOperationRunner();
        try
        {
            var controller = new SoundEditorWorkflowController(
                isClosed: () => false,
                isDisposedOrDisposing: () => false,
                isOperationRunning: () => runner.IsRunning,
                isProgressRunning: () => false);

            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var actionStates = new List<bool>();

            Task<bool> playTask = controller.ExecutePlaybackAsync(
                runner,
                isAssetCurrent: () => true,
                setActionsEnabled: enabled => actionStates.Add(enabled),
                playAsync: async (_, token) =>
                {
                    started.TrySetResult();
                    await release.Task.WaitAsync(token);
                });

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

            Assert.True(runner.IsRunning);
            Assert.True(controller.IsModalActionBusy);
            Assert.Equal(SoundEditorWorkflowState.Playing, controller.WorkflowState);
            Assert.False(controller.CanStartTransfer(archive, host));
            Assert.False(controller.CanBeginEncodedImport());
            Assert.False(InternalEditorActionHelper.CanStartModalAction(false, false, controller.IsModalActionBusy, host));

            // Overlapping playback attempt while busy is rejected cleanly.
            bool overlapInvoked = false;
            bool overlapResult = await controller.ExecutePlaybackAsync(
                runner,
                isAssetCurrent: () => true,
                setActionsEnabled: _ => { },
                playAsync: (_, _) =>
                {
                    overlapInvoked = true;
                    return Task.CompletedTask;
                });
            Assert.False(overlapResult);
            Assert.False(overlapInvoked);

            release.TrySetResult();
            Assert.True(await playTask.WaitAsync(TimeSpan.FromSeconds(5), ct));
            Assert.False(controller.IsModalActionBusy);
            Assert.Equal(SoundEditorWorkflowState.Idle, controller.WorkflowState);
            Assert.Equal([false, true], actionStates);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void TryShowErrorAndWarning_SuppressDialogsWhenClosedOrDisposing()
    {
        bool closed = false;
        bool disposedOrDisposing = false;
        var shownErrors = new List<string>();
        var shownWarnings = new List<string>();

        var controller = new SoundEditorWorkflowController(
            isClosed: () => closed,
            isDisposedOrDisposing: () => disposedOrDisposing,
            isOperationRunning: () => false,
            isProgressRunning: () => false,
            showError: msg => shownErrors.Add(msg),
            showWarning: msg => shownWarnings.Add(msg));

        // Open and alive: dialogs presented.
        Assert.True(controller.TryShowError("import failed"));
        Assert.True(controller.TryShowWarning("loop warning"));
        Assert.Single(shownErrors, "import failed");
        Assert.Single(shownWarnings, "loop warning");

        // Null/empty messages are ignored.
        Assert.False(controller.TryShowError(""));
        Assert.False(controller.TryShowError(null));
        Assert.False(controller.TryShowWarning(""));

        // Closed: dialogs suppressed.
        closed = true;
        Assert.Equal(SoundEditorWorkflowState.Closed, controller.WorkflowState);
        Assert.False(controller.TryShowError("closed error"));
        Assert.False(controller.TryShowWarning("closed warning"));

        // Disposing/disposed: dialogs suppressed.
        closed = false;
        disposedOrDisposing = true;
        Assert.Equal(SoundEditorWorkflowState.Closed, controller.WorkflowState);
        Assert.False(controller.TryShowError("disposing error"));
        Assert.False(controller.TryShowWarning("disposing warning"));

        // Both closed and disposing: dialogs suppressed.
        closed = true;
        Assert.False(controller.TryShowError("both error"));

        Assert.Single(shownErrors);
        Assert.Single(shownWarnings);
    }

    [Fact]
    public void ApplyRawImport_AndApplyJawData_RouteErrorsThroughLifecycleGuard()
    {
        var (archive, sound, _) = CreateSoundFixture(GameVersion.BFBB, Platform.PlayStation2);
        try
        {
            bool closed = false;
            bool disposedOrDisposing = false;
            var shownErrors = new List<string>();

            var controller = new SoundEditorWorkflowController(
                isClosed: () => closed,
                isDisposedOrDisposing: () => disposedOrDisposing,
                isOperationRunning: () => false,
                isProgressRunning: () => false,
                showError: msg => shownErrors.Add(msg));

            // 1. ApplyRawImport with sendToSndi on invalid/unparseable PS2 data triggers SNDI error via TryShowError when alive.
            bool committed = controller.ApplyRawImport(
                archive,
                sound,
                [1, 2, 3],
                sendToSndi: true,
                ps2Looping: false);
            Assert.True(committed);
            Assert.NotEmpty(shownErrors);

            // 2. ApplyRawImport when closed mid-operation suppresses error dialog.
            shownErrors.Clear();
            controller.ApplyRawImport(
                archive,
                sound,
                [1, 2, 3],
                sendToSndi: true,
                ps2Looping: false,
                suppressTableSync: () =>
                {
                    closed = true;
                    return null;
                });
            Assert.Empty(shownErrors);

            // 3. ApplyRawImport when already closed or disposing returns false and does not mutate or show dialogs.
            byte[] beforeData = sound.Data;
            Assert.False(controller.ApplyRawImport(archive, sound, [9, 9, 9], sendToSndi: true, ps2Looping: false));
            Assert.Same(beforeData, sound.Data);
            Assert.Empty(shownErrors);

            // 4. ApplyJawData when disposing suppresses error dialog even if JAW table fails.
            closed = false;
            disposedOrDisposing = true;
            Assert.False(controller.ApplyJawData(archive, sound, [1, 2, 3, 4]));
            Assert.Empty(shownErrors);

            // 5. ApplyJawData when closing inside transaction scope suppresses error dialog.
            disposedOrDisposing = false;
            bool jawApplied = controller.ApplyJawData(
                archive,
                sound,
                [1, 2, 3, 4],
                beginTransactionScope: () =>
                {
                    disposedOrDisposing = true;
                    throw new InvalidOperationException("transaction failed while closing");
                });
            Assert.False(jawApplied);
            Assert.Empty(shownErrors);

            // 6. ApplyJawData when alive reports error through lifecycle-guarded presenter.
            disposedOrDisposing = false;
            bool jawFailedWhileAlive = controller.ApplyJawData(
                archive,
                sound,
                [1, 2, 3, 4],
                beginTransactionScope: () => throw new InvalidOperationException("jaw failure"));
            Assert.False(jawFailedWhileAlive);
            string errorMessage = Assert.Single(shownErrors);
            Assert.Contains("jaw failure", errorMessage);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void StopSound_RoutesThroughCurrentStopSoundActionDelegate_AndHandlesReassignmentAndNull()
    {
        int firstDelegateCalls = 0;
        int secondDelegateCalls = 0;
        Action stopAction = () => firstDelegateCalls++;

        var controller = new SoundEditorWorkflowController(
            isClosed: () => false,
            isDisposedOrDisposing: () => false,
            isOperationRunning: () => false,
            isProgressRunning: () => false,
            getStopSoundAction: () => stopAction);

        // Initial delegate invoked (e.g., buttonStop_Click / OnAssetReplaced / OnConfirmedClose).
        Assert.True(controller.StopSound());
        Assert.Equal(1, firstDelegateCalls);
        Assert.Equal(0, secondDelegateCalls);

        // Dynamic reassignment of StopSoundAction is honored on subsequent calls.
        stopAction = () => secondDelegateCalls++;
        Assert.True(controller.StopSound());
        Assert.True(controller.StopSound());
        Assert.Equal(1, firstDelegateCalls);
        Assert.Equal(2, secondDelegateCalls);

        // Null StopSoundAction is handled safely without throwing.
        stopAction = null;
        Assert.False(controller.StopSound());
    }

    [Fact]
    public async Task ExecutePlaybackAsync_SuppressesStaleErrors_AndHandlesCancellationAndErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        using var runner = new AsyncOperationRunner();

        bool isCurrent = true;
        var controller = new SoundEditorWorkflowController(
            isClosed: () => false,
            isDisposedOrDisposing: () => false,
            isOperationRunning: () => runner.IsRunning,
            isProgressRunning: () => false);

        // 1. Current asset error is reported and actions are restored.
        Exception reportedError = null;
        var states = new List<bool>();
        bool result1 = await controller.ExecutePlaybackAsync(
            runner,
            isAssetCurrent: () => isCurrent,
            setActionsEnabled: enabled => states.Add(enabled),
            playAsync: (_, _) => Task.FromException(new InvalidOperationException("decode error")),
            onError: ex => reportedError = ex);

        Assert.False(result1);
        Assert.NotNull(reportedError);
        Assert.Equal("decode error", reportedError.Message);
        Assert.Equal([false, true], states);

        // 2. Stale asset error is suppressed while actions are still restored.
        reportedError = null;
        states.Clear();
        bool result2 = await controller.ExecutePlaybackAsync(
            runner,
            isAssetCurrent: () => isCurrent,
            setActionsEnabled: enabled => states.Add(enabled),
            playAsync: (_, _) =>
            {
                isCurrent = false;
                return Task.FromException(new InvalidOperationException("stale error"));
            },
            onError: ex => reportedError = ex);

        Assert.False(result2);
        Assert.Null(reportedError);
        Assert.Equal([false, true], states);

        // 3. Cancellation does not invoke onError and restores actions.
        isCurrent = true;
        reportedError = null;
        states.Clear();
        bool result3 = await controller.ExecutePlaybackAsync(
            runner,
            isAssetCurrent: () => isCurrent,
            setActionsEnabled: enabled => states.Add(enabled),
            playAsync: (_, _) => Task.FromCanceled(new CancellationToken(canceled: true)),
            onError: ex => reportedError = ex);

        Assert.False(result3);
        Assert.Null(reportedError);
        Assert.Equal([false, true], states);
        Assert.Equal(SoundEditorWorkflowState.Idle, controller.WorkflowState);
        Assert.False(ct.IsCancellationRequested);
    }

    [Fact]
    public async Task ExecuteEncodedImportAsync_RespectsUnifiedBusyState_AndTransitionsLabelsAndWorkflowState()
    {
        bool closed = false;
        bool disposed = false;
        bool operationRunning = false;
        bool progressRunning = false;

        var controller = new SoundEditorWorkflowController(
            isClosed: () => closed,
            isDisposedOrDisposing: () => disposed,
            isOperationRunning: () => operationRunning,
            isProgressRunning: () => progressRunning);

        var labelStates = new List<SoundEditorImportLabelState>();

        // 1. Blocked when operationRunner is busy (e.g., playback active).
        operationRunning = true;
        bool ran = false;
        AsyncProgressResult<byte[]> blockedResult = await controller.ExecuteEncodedImportAsync(
            applyLabelState: s => labelStates.Add(s),
            runGuardedAsync: _ =>
            {
                ran = true;
                return Task.FromResult(new AsyncProgressResult<byte[]>(true, false, [1, 2], null));
            });

        Assert.False(blockedResult.Executed);
        Assert.False(ran);
        Assert.Empty(labelStates);

        // 2. Normal execution transitions Idle -> Importing -> Idle and restores labels if onFinally wasn't invoked.
        operationRunning = false;
        SoundEditorWorkflowState observedDuringImport = SoundEditorWorkflowState.Idle;
        AsyncProgressResult<byte[]> successResult = await controller.ExecuteEncodedImportAsync(
            applyLabelState: s => labelStates.Add(s),
            runGuardedAsync: _ =>
            {
                observedDuringImport = controller.WorkflowState;
                return Task.FromResult(new AsyncProgressResult<byte[]>(true, false, [7, 8], null));
            });

        Assert.True(successResult.Executed);
        Assert.Equal([7, 8], successResult.Value);
        Assert.Equal(SoundEditorWorkflowState.Importing, observedDuringImport);
        Assert.Equal(SoundEditorWorkflowState.Idle, controller.WorkflowState);
        Assert.Equal([SoundEditorImportLabelState.InProgress, SoundEditorImportLabelState.Idle], labelStates);

        // 3. When form closes during import, label restoration is skipped.
        labelStates.Clear();
        AsyncProgressResult<byte[]> closedResult = await controller.ExecuteEncodedImportAsync(
            applyLabelState: s => labelStates.Add(s),
            runGuardedAsync: _ =>
            {
                closed = true;
                return Task.FromResult(new AsyncProgressResult<byte[]>(true, false, [3, 4], null));
            });

        Assert.True(closedResult.Executed);
        Assert.Equal([SoundEditorImportLabelState.InProgress], labelStates);
        Assert.Equal(SoundEditorWorkflowState.Closed, controller.WorkflowState);
    }
}
