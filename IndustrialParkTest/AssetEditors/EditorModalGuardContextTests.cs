using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.AssetEditors;

[Collection("Asset reference display")]
public class EditorModalGuardContextTests
{
    [Fact]
    public void EditorModalContext_CapturesGenerationHostAndArchiveWithValueEquality()
    {
        var hostA = CreateTextHost("modal_ctx_asset");
        var hostB = CreateTextHost("modal_ctx_asset");
        var archiveA = CreateArchive("archive_a");
        var archiveB = CreateArchive("archive_b");

        var ctx1 = new EditorModalContext(Generation: 3, ExpectedHost: hostA, ExpectedArchive: archiveA);
        var ctx2 = new EditorModalContext(Generation: 3, ExpectedHost: hostA, ExpectedArchive: archiveA);
        var ctxDiffGen = ctx1 with { Generation = 4 };
        var ctxDiffHost = ctx1 with { ExpectedHost = hostB };
        var ctxDiffArchive = ctx1 with { ExpectedArchive = archiveB };

        Assert.Equal(3, ctx1.Generation);
        Assert.Same(hostA, ctx1.ExpectedHost);
        Assert.Same(archiveA, ctx1.ExpectedArchive);
        Assert.Equal(ctx1, ctx2);
        Assert.NotEqual(ctx1, ctxDiffGen);
        Assert.NotEqual(ctx1, ctxDiffHost);
        Assert.NotEqual(ctx1, ctxDiffArchive);
    }

    [Theory]
    [InlineData(false, false, false, true, true, true, true)]
    [InlineData(false, false, false, true, false, false, true)]
    [InlineData(false, false, false, true, false, true, false)]
    [InlineData(false, false, false, false, true, true, false)]
    [InlineData(false, false, false, false, true, false, false)]
    [InlineData(true, false, false, true, true, true, false)]
    [InlineData(false, true, false, true, true, true, false)]
    [InlineData(false, false, true, true, true, true, false)]
    [InlineData(true, true, true, true, true, true, false)]
    public void CanStartModalAction_CoversLifecycleBusyHostAndArchiveCombinations(
        bool isClosed,
        bool isDisposed,
        bool isBusy,
        bool hasHost,
        bool hasArchive,
        bool requireArchive,
        bool expected)
    {
        AssetHost host = hasHost ? CreateTextHost("start_guard_asset") : null;
        Archive archive = hasArchive ? CreateArchive("start_guard_archive") : null;

        Assert.Equal(
            expected,
            InternalEditorActionHelper.CanStartModalAction(
                isClosed,
                isDisposed,
                isBusy,
                host,
                archive,
                requireArchive));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    public void CanContinueModalAction_BoolOverload_MatchesModelEditorWorkflowCoordinator(
        bool isAssetCurrent,
        bool isBusy,
        bool expected)
    {
        Assert.Equal(expected, InternalEditorActionHelper.CanContinueModalAction(isAssetCurrent, isBusy));
        Assert.Equal(expected, ModelEditorWorkflowCoordinator.CanContinueModalAction(isAssetCurrent, isBusy));
    }

    [Fact]
    public void CanContinueModalAction_ContextOverload_RejectsRebindArchiveSwapCloseDisposalAndBusy()
    {
        var host1 = CreateTextHost("modal_continue_asset");
        var host2 = CreateTextHost("modal_continue_asset");
        var archive1 = CreateArchive("modal_archive_1");
        var archive2 = CreateArchive("modal_archive_2");

        var context = new EditorModalContext(Generation: 5, ExpectedHost: host1, ExpectedArchive: archive1);

        // Matching state without archive requirement.
        Assert.True(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 5,
            currentHost: host1));

        // Matching state with archive requirement.
        Assert.True(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: archive1,
            requireArchive: true));

        // Generation mismatch (rebind).
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 6,
            currentHost: host1,
            currentArchive: archive1,
            requireArchive: true));

        // Host reference replacement (even if generation somehow matched).
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 5,
            currentHost: host2,
            currentArchive: archive1,
            requireArchive: true));

        // Null expected host is never valid.
        var nullHostContext = new EditorModalContext(Generation: 5, ExpectedHost: null, ExpectedArchive: archive1);
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            nullHostContext,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 5,
            currentHost: null,
            currentArchive: archive1,
            requireArchive: false));

        // Archive swap rejected when requireArchive is true.
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: archive2,
            requireArchive: true));

        // Archive cleared rejected when requireArchive is true.
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: null,
            requireArchive: true));

        // Missing expected archive rejected when requireArchive is true.
        var nullArchiveContext = new EditorModalContext(Generation: 5, ExpectedHost: host1, ExpectedArchive: null);
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            nullArchiveContext,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: null,
            requireArchive: true));

        // Closed, disposed, and busy transitions all reject continuation.
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: true,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: archive1,
            requireArchive: true));

        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: true,
            isBusy: false,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: archive1,
            requireArchive: true));

        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: true,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: archive1,
            requireArchive: true));
    }

    [Fact]
    public void CanOpenEditorAfterHeaderEdit_AllowsClosedOrDisposedOldEditor_AndRejectsBusyArchiveStateSwapAndRebind()
    {
        var host1 = CreateTextHost("header_reopen_asset");
        var host2 = CreateTextHost("header_reopen_asset");
        var archive1 = CreateArchive("header_archive_1");
        var archive2 = CreateArchive("header_archive_2");

        var context = new EditorModalContext(Generation: 5, ExpectedHost: host1, ExpectedArchive: archive1);

        // Matching state without archive requirement (old editor may already be closed/disposed).
        Assert.True(InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
            context,
            isEditorBusy: false,
            isArchiveEditorDisposed: false,
            isArchiveEditorBusyOrClosing: false,
            currentGeneration: 5,
            currentHost: host1));

        // Matching state with archive requirement.
        Assert.True(InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
            context,
            isEditorBusy: false,
            isArchiveEditorDisposed: false,
            isArchiveEditorBusyOrClosing: false,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: archive1,
            requireArchive: true));

        // Old editor became busy.
        Assert.False(InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
            context,
            isEditorBusy: true,
            isArchiveEditorDisposed: false,
            isArchiveEditorBusyOrClosing: false,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: archive1,
            requireArchive: true));

        // Archive editor disposed.
        Assert.False(InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
            context,
            isEditorBusy: false,
            isArchiveEditorDisposed: true,
            isArchiveEditorBusyOrClosing: false,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: archive1,
            requireArchive: true));

        // Archive editor busy or closing.
        Assert.False(InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
            context,
            isEditorBusy: false,
            isArchiveEditorDisposed: false,
            isArchiveEditorBusyOrClosing: true,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: archive1,
            requireArchive: true));

        // Generation mismatch (rebind).
        Assert.False(InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
            context,
            isEditorBusy: false,
            isArchiveEditorDisposed: false,
            isArchiveEditorBusyOrClosing: false,
            currentGeneration: 6,
            currentHost: host1,
            currentArchive: archive1,
            requireArchive: true));

        // Host reference replacement.
        Assert.False(InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
            context,
            isEditorBusy: false,
            isArchiveEditorDisposed: false,
            isArchiveEditorBusyOrClosing: false,
            currentGeneration: 5,
            currentHost: host2,
            currentArchive: archive1,
            requireArchive: true));

        // Null expected host is never valid.
        var nullHostContext = new EditorModalContext(Generation: 5, ExpectedHost: null, ExpectedArchive: archive1);
        Assert.False(InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
            nullHostContext,
            isEditorBusy: false,
            isArchiveEditorDisposed: false,
            isArchiveEditorBusyOrClosing: false,
            currentGeneration: 5,
            currentHost: null,
            currentArchive: archive1,
            requireArchive: false));

        // Archive swap rejected when requireArchive is true.
        Assert.False(InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
            context,
            isEditorBusy: false,
            isArchiveEditorDisposed: false,
            isArchiveEditorBusyOrClosing: false,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: archive2,
            requireArchive: true));

        // Archive cleared rejected when requireArchive is true.
        Assert.False(InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
            context,
            isEditorBusy: false,
            isArchiveEditorDisposed: false,
            isArchiveEditorBusyOrClosing: false,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: null,
            requireArchive: true));

        // Missing expected archive rejected when requireArchive is true.
        var nullArchiveContext = new EditorModalContext(Generation: 5, ExpectedHost: host1, ExpectedArchive: null);
        Assert.False(InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
            nullArchiveContext,
            isEditorBusy: false,
            isArchiveEditorDisposed: false,
            isArchiveEditorBusyOrClosing: false,
            currentGeneration: 5,
            currentHost: host1,
            currentArchive: null,
            requireArchive: true));
    }

    [Fact]
    public void SimulatedHeaderEdit_ReopensWhenOldEditorClosesOrDisposes_AndBlocksArchiveEditorBusyClosingDisposalSwapOrRebind()
    {
        var archive1 = CreateArchive("header_sim_archive_1");
        var archive2 = CreateArchive("header_sim_archive_2");
        var originalHost = CreateTextHost("header_sim_asset");
        var reboundHost = CreateTextHost("header_sim_asset");
        var editedHost = CreateTextHost("header_sim_asset_edited");

        (bool Result, AssetHost OpenedHost) RunHeaderEdit(
            Action<EditorLifecycleHelper, Action> duringEdit,
            bool returnNullHost = false,
            bool startClosed = false,
            bool startDisposed = false,
            bool startBusy = false)
        {
            var lifecycle = new EditorLifecycleHelper();
            if (startClosed)
                lifecycle.CompleteClose(cancelled: false);

            bool isEditorDisposed = startDisposed;
            bool isEditorBusy = startBusy;
            bool isArchiveEditorDisposed = false;
            bool isArchiveEditorBusyOrClosing = false;
            long generation = 1;
            AssetHost currentHost = originalHost;
            Archive currentArchive = archive1;
            AssetHost capturedOpenedHost = null;

            bool started = InternalEditorActionHelper.CanStartModalAction(
                lifecycle.IsClosed,
                isEditorDisposed,
                isEditorBusy,
                currentHost);
            if (!started)
                return (false, null);

            var context = new EditorModalContext(generation, currentHost, currentArchive);
            bool result = InternalEditorActionHelper.TryEditHeader(
                context.ExpectedHost,
                _ =>
                {
                    duringEdit?.Invoke(lifecycle, () => isEditorDisposed = true);
                    return returnNullHost ? null : editedHost;
                },
                h => capturedOpenedHost = h,
                canOpenEditor: () => InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
                    context,
                    isEditorBusy,
                    isArchiveEditorDisposed,
                    isArchiveEditorBusyOrClosing,
                    generation,
                    currentHost,
                    currentArchive,
                    requireArchive: context.ExpectedArchive != null));

            return (result, capturedOpenedHost);
        }

        // 1. Old editor closes and disposes synchronously during EditHeader (matches HostRemoved -> CloseAssetEditor): must reopen.
        var (reopenedResult, reopenedAfterCloseAndDispose) = RunHeaderEdit((lifecycle, markDisposed) =>
        {
            lifecycle.CompleteClose(cancelled: false);
            markDisposed();
        });
        Assert.True(reopenedResult);
        Assert.Same(editedHost, reopenedAfterCloseAndDispose);

        // 2. Cancelled/failed EditHeader returning null does not reopen even if old editor stayed open.
        var (cancelledResult, cancelledOpen) = RunHeaderEdit(duringEdit: null, returnNullHost: true);
        Assert.False(cancelledResult);
        Assert.Null(cancelledOpen);

        // 3. Pre-edit guard still rejects closed, disposed, or busy editors before invoking editHeader.
        var (closedStartResult, closedStart) = RunHeaderEdit(duringEdit: null, startClosed: true);
        Assert.False(closedStartResult);
        Assert.Null(closedStart);
        var (disposedStartResult, disposedStart) = RunHeaderEdit(duringEdit: null, startDisposed: true);
        Assert.False(disposedStartResult);
        Assert.Null(disposedStart);
        var (busyStartResult, busyStart) = RunHeaderEdit(duringEdit: null, startBusy: true);
        Assert.False(busyStartResult);
        Assert.Null(busyStart);

        // 4. Archive swap, archive editor disposal, busy/closing archive editor, old editor busy, and host rebind all block reopening.
        void AssertBlockedAfterEdit(
            Action<Action, Action, Action, Action, Action> mutateDuringEdit)
        {
            var lifecycle = new EditorLifecycleHelper();
            bool isEditorBusy = false;
            bool isArchiveEditorDisposed = false;
            bool isArchiveEditorBusyOrClosing = false;
            long generation = 1;
            AssetHost currentHost = originalHost;
            Archive currentArchive = archive1;
            AssetHost opened = null;

            var context = new EditorModalContext(generation, currentHost, currentArchive);
            bool result = InternalEditorActionHelper.TryEditHeader(
                context.ExpectedHost,
                _ =>
                {
                    lifecycle.CompleteClose(cancelled: false);
                    mutateDuringEdit(
                        () => currentArchive = archive2,
                        () => isArchiveEditorDisposed = true,
                        () => isArchiveEditorBusyOrClosing = true,
                        () => isEditorBusy = true,
                        () => { generation++; currentHost = reboundHost; });
                    return editedHost;
                },
                h => opened = h,
                canOpenEditor: () => InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
                    context,
                    isEditorBusy,
                    isArchiveEditorDisposed,
                    isArchiveEditorBusyOrClosing,
                    generation,
                    currentHost,
                    currentArchive,
                    requireArchive: context.ExpectedArchive != null));

            Assert.False(result);
            Assert.Null(opened);
        }

        AssertBlockedAfterEdit((swapArchive, _, _, _, _) => swapArchive());
        AssertBlockedAfterEdit((_, disposeArchiveEditor, _, _, _) => disposeArchiveEditor());
        AssertBlockedAfterEdit((_, _, markArchiveBusyOrClosing, _, _) => markArchiveBusyOrClosing());
        AssertBlockedAfterEdit((_, _, _, markEditorBusy, _) => markEditorBusy());
        AssertBlockedAfterEdit((_, _, _, _, rebindHost) => rebindHost());
    }

    [Fact]
    public void SimulatedConfirmedRemoval_AbortsWhenReboundOrBusyDuringConfirm_AndRemovesCapturedAssetIdWhenCurrent()
    {
        var lifecycle = new EditorLifecycleHelper();
        bool busy = false;
        using var coordinator = lifecycle.Track(new AsyncProgressCoordinator(isExternalBusy: () => busy));

        var archive = CreateArchive("remove_test_archive");
        var host1 = CreateTextHost("remove_target");
        var host2 = CreateTextHost("remove_target");
        long generation = 0;
        AssetHost currentHost = host1;
        var removedIds = new List<uint>();

        bool RunConfirmedRemoval(Action duringConfirm)
        {
            EditorModalContext context = default;
            return InternalEditorActionHelper.TryRunConfirmedAction(
                canStart: () =>
                {
                    if (!InternalEditorActionHelper.CanStartModalAction(
                            lifecycle.IsClosed,
                            isDisposed: false,
                            coordinator.IsRunning,
                            currentHost,
                            archive,
                            requireArchive: true))
                    {
                        return false;
                    }

                    context = new EditorModalContext(generation, currentHost, archive);
                    return true;
                },
                confirm: () =>
                {
                    duringConfirm?.Invoke();
                    return true;
                },
                canApplyAfterConfirm: () => InternalEditorActionHelper.CanContinueModalAction(
                    context,
                    lifecycle.IsClosed,
                    isDisposed: false,
                    coordinator.IsRunning,
                    generation,
                    currentHost,
                    archive,
                    requireArchive: true),
                apply: () => removedIds.Add(context.ExpectedHost.AssetID));
        }

        // 1. Rebind during confirmation dialog aborts deletion.
        Assert.False(RunConfirmedRemoval(() =>
        {
            generation++;
            currentHost = host2;
        }));
        Assert.Empty(removedIds);

        // 2. Concurrent operation starting during confirmation dialog aborts deletion.
        Assert.False(RunConfirmedRemoval(() => busy = true));
        Assert.Empty(removedIds);
        busy = false;

        // 3. Uninterrupted confirmation removes the captured host's AssetID.
        Assert.True(RunConfirmedRemoval(duringConfirm: null));
        Assert.Equal([host2.AssetID], removedIds);
    }

    [Fact]
    public async Task SimulatedMultiStepAndPlaybackModals_EnforceSharedGuardAcrossRebindBusyArchiveSwapAndClose()
    {
        var lifecycle = new EditorLifecycleHelper();
        bool coordinatorBusy = false;
        using var operationRunner = lifecycle.Track(new AsyncOperationRunner());
        using var coordinator = lifecycle.Track(new AsyncProgressCoordinator(isExternalBusy: () => coordinatorBusy));

        var archive1 = CreateArchive("sound_archive_1");
        var archive2 = CreateArchive("sound_archive_2");
        var host1 = CreateTextHost("sound_asset");
        var host2 = CreateTextHost("sound_asset");

        long generation = 0;
        AssetHost currentHost = host1;
        Archive currentArchive = archive1;

        EditorModalContext Capture() => new(generation, currentHost, currentArchive);

        bool CanContinueTransfer(EditorModalContext ctx, bool? isBusyOverride = null) =>
            InternalEditorActionHelper.CanContinueModalAction(
                ctx,
                lifecycle.IsClosed,
                isDisposed: false,
                isBusyOverride ?? coordinator.IsRunning,
                generation,
                currentHost,
                currentArchive,
                requireArchive: true);

        // 1. Multi-step modal: archive swap between dialog 1 and dialog 2 aborts before dialog 2.
        var exportContext = Capture();
        Assert.True(CanContinueTransfer(exportContext));
        currentArchive = archive2;
        Assert.False(CanContinueTransfer(exportContext));
        currentArchive = archive1;

        // 2. Playback modal checks operationRunner.IsRunning || coordinator.IsRunning via busy override.
        var playContext = Capture();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ct = TestContext.Current.CancellationToken;

        Task activePlayback = operationRunner.RunAsync(async (_, _) =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
        }, cancellationToken: ct);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.True(operationRunner.IsRunning);
        Assert.False(coordinator.IsRunning);
        Assert.False(CanContinueTransfer(playContext, isBusyOverride: operationRunner.IsRunning || coordinator.IsRunning));

        release.TrySetResult();
        await activePlayback;
        Assert.False(operationRunner.IsRunning);
        Assert.True(CanContinueTransfer(playContext, isBusyOverride: operationRunner.IsRunning || coordinator.IsRunning));

        // 3. Rebind during modal invalidates context.
        generation++;
        currentHost = host2;
        Assert.False(CanContinueTransfer(playContext));

        // 4. Confirmed close invalidates even a freshly captured context.
        var freshContext = Capture();
        Assert.True(CanContinueTransfer(freshContext));
        Assert.True(lifecycle.CompleteClose(cancelled: false));
        Assert.False(CanContinueTransfer(freshContext));
    }

    private static AssetHost CreateTextHost(string name) =>
        LogicAssetHostTestFixtures.CreateTextHost(name);

    private static Archive CreateArchive(string name) =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, name, false, false, false);
}
