using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.AssetEditors;

public sealed class InternalEditorHelpersTests
{
    private sealed class HeadlessNoOpProgressDialogFactory : IProgressDialogFactory
    {
        public static readonly HeadlessNoOpProgressDialogFactory Instance = new();
        public IProgressDialog Create(string title, bool cancellable) => null;
    }

    private static AssetHost CreateTextHost(uint id, string name) =>
        AssetHost.FromEvilHop(
            new TextAsset { Id = new AssetId(id), Name = name },
            GameVersion.BFBB,
            Platform.GameCube);

    private static Archive CreateArchive(string name) =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, name, false, false, false);

    #region InternalEditorAsyncGuardRunner

    [Fact]
    public void AsyncGuardRunner_Constructor_ValidatesNullDelegates()
    {
        var host = CreateTextHost(0x91000001u, "CTOR_HOST");
        var archive = CreateArchive("ctor.hip");

        Assert.Throws<ArgumentNullException>(() => new InternalEditorAsyncGuardRunner(null, () => false, () => false, () => 0, () => host, () => archive));
        Assert.Throws<ArgumentNullException>(() => new InternalEditorAsyncGuardRunner(() => false, null, () => false, () => 0, () => host, () => archive));
        Assert.Throws<ArgumentNullException>(() => new InternalEditorAsyncGuardRunner(() => false, () => false, null, () => 0, () => host, () => archive));
        Assert.Throws<ArgumentNullException>(() => new InternalEditorAsyncGuardRunner(() => false, () => false, () => false, null, () => host, () => archive));
        Assert.Throws<ArgumentNullException>(() => new InternalEditorAsyncGuardRunner(() => false, () => false, () => false, () => 0, null, () => archive));
        Assert.Throws<ArgumentNullException>(() => new InternalEditorAsyncGuardRunner(() => false, () => false, () => false, () => 0, () => host, null));
    }

    [Fact]
    public void AsyncGuardRunner_CaptureIsCurrentAndCanContinue_ReflectStateTransitions()
    {
        var host1 = CreateTextHost(0x91000002u, "HOST_1");
        var host2 = CreateTextHost(0x91000002u, "HOST_2");
        var archive1 = CreateArchive("a1.hip");
        var archive2 = CreateArchive("a2.hip");

        bool isClosed = false;
        bool isDisposedOrDisposing = false;
        bool isBusy = false;
        long generation = 7;
        AssetHost currentHost = host1;
        Archive currentArchive = archive1;

        var runner = new InternalEditorAsyncGuardRunner(
            isClosed: () => isClosed,
            isDisposedOrDisposing: () => isDisposedOrDisposing,
            isModalActionBusy: () => isBusy,
            getAssetGeneration: () => generation,
            getAssetHost: () => currentHost,
            getArchive: () => currentArchive);

        EditorModalContext ctx = runner.CaptureModalContext();
        Assert.Equal(7, ctx.Generation);
        Assert.Same(host1, ctx.ExpectedHost);
        Assert.Same(archive1, ctx.ExpectedArchive);

        Assert.True(runner.IsAssetCurrent(7, host1));
        Assert.True(runner.CanContinueModalAction(ctx, requireArchive: true));
        Assert.False(runner.CanContinueModalAction(ctx, requireArchive: true, isBusyOverride: true));

        isBusy = true;
        Assert.False(runner.CanContinueModalAction(ctx, requireArchive: true));
        Assert.True(runner.CanContinueModalAction(ctx, requireArchive: true, isBusyOverride: false));
        isBusy = false;

        currentArchive = archive2;
        Assert.True(runner.IsAssetCurrent(7, host1));
        Assert.True(runner.CanContinueModalAction(ctx, requireArchive: false));
        Assert.False(runner.CanContinueModalAction(ctx, requireArchive: true));
        currentArchive = archive1;

        currentHost = host2;
        Assert.False(runner.IsAssetCurrent(7, host1));
        Assert.False(runner.CanContinueModalAction(ctx));
        currentHost = host1;

        generation = 8;
        Assert.False(runner.IsAssetCurrent(7, host1));
        Assert.False(runner.CanContinueModalAction(ctx));
        generation = 7;

        isDisposedOrDisposing = true;
        Assert.False(runner.IsAssetCurrent(7, host1));
        Assert.False(runner.CanContinueModalAction(ctx));
        isDisposedOrDisposing = false;

        isClosed = true;
        Assert.False(runner.IsAssetCurrent(7, host1));
        Assert.False(runner.CanContinueModalAction(ctx));
    }

    [Fact]
    public async Task AsyncGuardRunner_RunAssetGuardedAsync_ValidatesArguments()
    {
        var host = CreateTextHost(0x91000003u, "ARG_HOST");
        var runner = new InternalEditorAsyncGuardRunner(
            () => false, () => false, () => false, () => 0, () => host, () => null);
        using var coordinator = new AsyncProgressCoordinator(dialogFactory: HeadlessNoOpProgressDialogFactory.Instance);
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            runner.RunAssetGuardedAsync(null, "Null Coord", (_, _) => Task.CompletedTask, cancellationToken: ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            runner.RunAssetGuardedAsync(coordinator, "Null Work", (Func<IProgress<OperationProgress>, CancellationToken, Task>)null, cancellationToken: ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            runner.RunAssetGuardedAsync<int>(null, "Null Coord Generic", (_, _) => Task.FromResult(1), cancellationToken: ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            runner.RunAssetGuardedAsync<int>(coordinator, "Null Work Generic", null, cancellationToken: ct));
    }

    [Fact]
    public async Task AsyncGuardRunner_RunAssetGuardedAsync_DeliversCallbacksWhenCurrent_AndShortCircuitsWhenStale()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = CreateTextHost(0x91000004u, "CURRENT_HOST");
        var archive = CreateArchive("current.hip");
        long generation = 1;

        var runner = new InternalEditorAsyncGuardRunner(
            () => false, () => false, () => false, () => generation, () => host, () => archive);
        using var coordinator = new AsyncProgressCoordinator(dialogFactory: HeadlessNoOpProgressDialogFactory.Instance);

        var progressMessages = new List<string>();
        bool voidSuccessCalled = false;
        bool voidFinallyCalled = false;

        AsyncProgressResult<bool> voidResult = await runner.RunAssetGuardedAsync(
            coordinator,
            "Void Success",
            (progress, _) =>
            {
                progress?.Report(OperationProgress.Indeterminate("working"));
                return Task.CompletedTask;
            },
            cancellationToken: ct,
            onProgress: p => progressMessages.Add(p.Status),
            onSuccess: () => voidSuccessCalled = true,
            onError: _ => Assert.Fail("onError should not run on success"),
            onFinally: () => voidFinallyCalled = true);

        Assert.True(voidResult.Succeeded);
        Assert.True(voidResult.Value);
        Assert.True(voidSuccessCalled);
        Assert.True(voidFinallyCalled);
        Assert.Contains("working", progressMessages);

        // Generic overload with matching modalContext succeeds
        EditorModalContext ctx = runner.CaptureModalContext();
        string capturedValue = null;
        bool genericFinallyCalled = false;

        AsyncProgressResult<string> genericResult = await runner.RunAssetGuardedAsync(
            coordinator,
            "Generic Success",
            (_, _) => Task.FromResult("ok"),
            cancellationToken: ct,
            onSuccess: val => capturedValue = val,
            onFinally: () => genericFinallyCalled = true,
            modalContext: ctx);

        Assert.True(genericResult.Succeeded);
        Assert.Equal("ok", genericResult.Value);
        Assert.Equal("ok", capturedValue);
        Assert.True(genericFinallyCalled);

        // Stale modalContext short-circuits before executing work
        generation = 2;
        bool staleWorkRan = false;
        bool staleFinallyRan = false;

        AsyncProgressResult<string> staleResult = await runner.RunAssetGuardedAsync(
            coordinator,
            "Stale Short Circuit",
            (_, _) =>
            {
                staleWorkRan = true;
                return Task.FromResult("should-not-run");
            },
            cancellationToken: ct,
            onFinally: () => staleFinallyRan = true,
            modalContext: ctx);

        Assert.False(staleResult.Executed);
        Assert.False(staleResult.Canceled);
        Assert.Null(staleResult.Error);
        Assert.False(staleWorkRan);
        Assert.False(staleFinallyRan);
    }

    [Fact]
    public async Task AsyncGuardRunner_RunAssetGuardedAsync_SuppressesStaleCallbacksAndDisposingFinally()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = CreateTextHost(0x91000005u, "MIDFLIGHT_HOST");
        var archive1 = CreateArchive("mid1.hip");
        var archive2 = CreateArchive("mid2.hip");

        bool isClosed = false;
        bool isDisposedOrDisposing = false;
        long generation = 10;
        Archive currentArchive = archive1;

        var runner = new InternalEditorAsyncGuardRunner(
            () => isClosed, () => isDisposedOrDisposing, () => false, () => generation, () => host, () => currentArchive);
        using var coordinator = new AsyncProgressCoordinator(dialogFactory: HeadlessNoOpProgressDialogFactory.Instance);

        // 1. Mid-flight generation bump suppresses progress/success but still runs onFinally while open
        var started1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool progress1 = false;
        bool success1 = false;
        bool finally1 = false;

        Task<AsyncProgressResult<string>> task1 = runner.RunAssetGuardedAsync(
            coordinator,
            "Midflight Rebind",
            async (progress, _) =>
            {
                started1.TrySetResult();
                await release1.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                progress?.Report(OperationProgress.Indeterminate("stale"));
                return "stale";
            },
            cancellationToken: ct,
            onProgress: _ => progress1 = true,
            onSuccess: _ => success1 = true,
            onFinally: () => finally1 = true);

        await started1.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        generation = 11;
        release1.TrySetResult();

        AsyncProgressResult<string> result1 = await task1.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.True(result1.Succeeded);
        Assert.False(progress1);
        Assert.False(success1);
        Assert.True(finally1);

        // 2. Mid-flight archive swap suppresses error callback while still running onFinally
        var started2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool error2 = false;
        bool finally2 = false;

        Task<AsyncProgressResult<bool>> task2 = runner.RunAssetGuardedAsync(
            coordinator,
            "Midflight Archive Swap Fault",
            async (_, _) =>
            {
                started2.TrySetResult();
                await release2.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                throw new InvalidOperationException("archive swapped");
            },
            cancellationToken: ct,
            onError: _ => error2 = true,
            onFinally: () => finally2 = true,
            expectedArchive: archive1);

        await started2.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        currentArchive = archive2;
        release2.TrySetResult();

        AsyncProgressResult<bool> result2 = await task2.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.IsType<InvalidOperationException>(result2.Error);
        Assert.False(error2);
        Assert.True(finally2);

        // 3. Fault while still current forwards error and runs onFinally
        Exception capturedError3 = null;
        bool finally3 = false;

        AsyncProgressResult<bool> result3 = await runner.RunAssetGuardedAsync(
            coordinator,
            "Current Fault",
            (_, _) => Task.FromException(new InvalidOperationException("boom")),
            cancellationToken: ct,
            onError: ex => capturedError3 = ex,
            onFinally: () => finally3 = true);

        Assert.IsType<InvalidOperationException>(result3.Error);
        Assert.Same(result3.Error, capturedError3);
        Assert.True(finally3);

        // 4. Mid-flight disposing suppresses onSuccess, onError, and onFinally
        var started4 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release4 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool success4 = false;
        bool finally4 = false;

        Task<AsyncProgressResult<bool>> task4 = runner.RunAssetGuardedAsync(
            coordinator,
            "Midflight Disposing",
            async (_, _) =>
            {
                started4.TrySetResult();
                await release4.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            },
            cancellationToken: ct,
            onSuccess: () => success4 = true,
            onFinally: () => finally4 = true);

        await started4.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        isDisposedOrDisposing = true;
        release4.TrySetResult();

        AsyncProgressResult<bool> result4 = await task4.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.True(result4.Succeeded);
        Assert.False(success4);
        Assert.False(finally4);
    }

    #endregion

    #region InternalEditorDockingHelper

    [Fact]
    public void DockingHelper_ProcessDockingWindowMessage_HandlesTransitionsAndEdgeCases()
    {
        bool isInDockingZone = false;
        int dropCount = 0;

        // WM_MOVING updates zone to true when pointer enters docking zone
        Assert.True(InternalEditorDockingHelper.ProcessDockingWindowMessage(
            InternalEditorDockingHelper.WM_MOVING,
            isDocked: false,
            isMainFormLive: true,
            ref isInDockingZone,
            queryPointerInDockingZone: () => true,
            onFormDropped: () => dropCount++));
        Assert.True(isInDockingZone);
        Assert.Equal(0, dropCount);

        // Unrelated window message does not alter docking zone state or trigger drop
        Assert.False(InternalEditorDockingHelper.ProcessDockingWindowMessage(
            msg: 0x000F, // WM_PAINT
            isDocked: false,
            isMainFormLive: true,
            ref isInDockingZone,
            queryPointerInDockingZone: () => false,
            onFormDropped: () => dropCount++));
        Assert.True(isInDockingZone);
        Assert.Equal(0, dropCount);

        // WM_MOVING updates zone to false when pointer leaves docking zone
        Assert.True(InternalEditorDockingHelper.ProcessDockingWindowMessage(
            InternalEditorDockingHelper.WM_MOVING,
            isDocked: false,
            isMainFormLive: true,
            ref isInDockingZone,
            queryPointerInDockingZone: () => false,
            onFormDropped: () => dropCount++));
        Assert.False(isInDockingZone);

        // WM_EXITSIZEMOVE outside docking zone returns false and does not invoke drop
        Assert.False(InternalEditorDockingHelper.ProcessDockingWindowMessage(
            InternalEditorDockingHelper.WM_EXITSIZEMOVE,
            isDocked: false,
            isMainFormLive: true,
            ref isInDockingZone,
            queryPointerInDockingZone: () => true,
            onFormDropped: () => dropCount++));
        Assert.Equal(0, dropCount);

        // WM_EXITSIZEMOVE inside docking zone invokes drop and resets state
        isInDockingZone = true;
        Assert.True(InternalEditorDockingHelper.ProcessDockingWindowMessage(
            InternalEditorDockingHelper.WM_EXITSIZEMOVE,
            isDocked: false,
            isMainFormLive: true,
            ref isInDockingZone,
            queryPointerInDockingZone: () => true,
            onFormDropped: () => dropCount++));
        Assert.False(isInDockingZone);
        Assert.Equal(1, dropCount);

        // Null onFormDropped callback does not throw on drop
        isInDockingZone = true;
        Assert.True(InternalEditorDockingHelper.ProcessDockingWindowMessage(
            InternalEditorDockingHelper.WM_EXITSIZEMOVE,
            isDocked: false,
            isMainFormLive: true,
            ref isInDockingZone,
            queryPointerInDockingZone: () => true,
            onFormDropped: null));
        Assert.False(isInDockingZone);

        // Docked or non-live MainForm clears stale state and returns false
        isInDockingZone = true;
        Assert.False(InternalEditorDockingHelper.ProcessDockingWindowMessage(
            InternalEditorDockingHelper.WM_EXITSIZEMOVE,
            isDocked: true,
            isMainFormLive: true,
            ref isInDockingZone,
            queryPointerInDockingZone: () => true,
            onFormDropped: () => dropCount++));
        Assert.False(isInDockingZone);
        Assert.Equal(1, dropCount);
    }

    #endregion

    #region Unified IsClosedOrDisposing Error Guard

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, true, true, true)]
    public void IsClosedOrDisposing_ChecksClosedDisposedAndDisposingConsistently(
        bool isClosed,
        bool isDisposed,
        bool isDisposing,
        bool expected)
    {
        Assert.Equal(expected, InternalEditorActionHelper.IsClosedOrDisposing(isClosed, isDisposed, isDisposing));
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    public void CommandErrorGuards_SuppressDialogsWhenClosedDisposedOrDisposing(
        bool isClosed,
        bool isDisposed,
        bool isDisposing,
        bool expectErrorDialog)
    {
        bool wikiDialogShown = false;
        Assert.False(InternalEditorActionHelper.TryOpenWikiUrl(
            "https://example.invalid/wiki/TEXT",
            _ => throw new Win32Exception("No browser"),
            onError: _ =>
            {
                if (!InternalEditorActionHelper.IsClosedOrDisposing(isClosed, isDisposed, isDisposing))
                    wikiDialogShown = true;
            }));
        Assert.Equal(expectErrorDialog, wikiDialogShown);

        bool removeDialogShown = false;
        Assert.False(InternalEditorActionHelper.TryRunConfirmedAction(
            canStart: () => true,
            confirm: () => true,
            canApplyAfterConfirm: () => true,
            apply: () => throw new InvalidOperationException("Remove failed"),
            onError: _ =>
            {
                if (!InternalEditorActionHelper.IsClosedOrDisposing(isClosed, isDisposed, isDisposing))
                    removeDialogShown = true;
            }));
        Assert.Equal(expectErrorDialog, removeDialogShown);
    }

    #endregion
}
