using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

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
        AssetHost.FromLegacy(new AssetTEXT(name), Platform.GameCube);

    private static Archive CreateArchive(string name) =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, name, false, false, false);
}
