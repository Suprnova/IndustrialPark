using IndustrialPark;
using System;
using System.ComponentModel;
using System.IO;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class GameLaunchAndOsActionTests
{
    [Fact]
    public void TryCaptureLaunchableStageTarget_FindsFirstLaunchableStageAndSkipsNonStages()
    {
        var editors = new[]
        {
            (Level: "boot", Path: @"C:\game\boot.hip"),
            (Level: "font", Path: @"C:\game\font.hip"),
            (Level: "plat", Path: @"C:\game\plat.hip"),
            (Level: "hb1", Path: @"C:\game\hb1.hip"),
            (Level: (string)null, Path: @"C:\game\null.hip"),
            (Level: "hb01", Path: @"C:\game\hb01.hip"),
            (Level: "jf01", Path: @"C:\game\jf01.hip"),
        };

        StageLaunchTarget? target = GameLaunchCoordinator.TryCaptureLaunchableStageTarget(
            editors,
            e => e.Level,
            e => new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, e.Path));

        Assert.True(target.HasValue);
        Assert.Equal(@"C:\game\hb01.hip", target.Value.FilePath);

        Assert.Null(GameLaunchCoordinator.TryCaptureLaunchableStageTarget<(string, string)>(
            null,
            e => e.Item1,
            e => new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, e.Item2)));
    }

    [Fact]
    public async Task GameLaunchCoordinator_EnforcesReentrancyGuardAndHandlesCancelErrorAndShutdown()
    {
        var coordinator = new GameLaunchCoordinator();
        var target = new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, @"C:\game\hb01.hip");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<GameLaunchStatus> first = coordinator.LaunchAsync(
            target,
            (_, _) => gate.Task,
            isBlockedOrShuttingDown: () => false,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(coordinator.IsLaunching);

        GameLaunchStatus overlap = await coordinator.LaunchAsync(
            target,
            (_, _) => Task.CompletedTask,
            isBlockedOrShuttingDown: () => false,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(GameLaunchStatus.RejectedBusy, overlap);

        gate.SetResult();
        Assert.Equal(GameLaunchStatus.Launched, await first);
        Assert.False(coordinator.IsLaunching);

        Assert.Equal(
            GameLaunchStatus.RejectedShuttingDown,
            await coordinator.LaunchAsync(
                target,
                (_, _) => Task.CompletedTask,
                isBlockedOrShuttingDown: () => true,
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(
            GameLaunchStatus.Canceled,
            await coordinator.LaunchAsync(
                target,
                (_, _) => Task.FromException(new OperationCanceledException()),
                isBlockedOrShuttingDown: () => false,
                cancellationToken: TestContext.Current.CancellationToken));

        Exception captured = null;
        Assert.Equal(
            GameLaunchStatus.Failed,
            await coordinator.LaunchAsync(
                target,
                (_, _) => Task.FromException(new IOException("dolphin missing")),
                isBlockedOrShuttingDown: () => false,
                onError: ex => captured = ex,
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.IsType<IOException>(captured);
        Assert.False(coordinator.IsLaunching);
    }

    [Fact]
    public async Task GameLaunchCoordinator_TryLaunchFromTargetAsync_ReportsMissingStage()
    {
        var coordinator = new GameLaunchCoordinator();
        bool noStageCalled = false;

        GameLaunchStatus status = await coordinator.TryLaunchFromTargetAsync(
            captureTarget: () => null,
            runGameAsync: (_, _) => Task.CompletedTask,
            isBlockedOrShuttingDown: () => false,
            onNoStageFound: () => noStageCalled = true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(GameLaunchStatus.MissingStageTarget, status);
        Assert.True(noStageCalled);
    }

    [Fact]
    public void OsActionHelper_ClassifiesOsExceptionsAndPropagatesUnexpectedOnes()
    {
        Assert.False(OsActionHelper.IsOsInvocationException(null));
        Assert.True(OsActionHelper.IsOsInvocationException(new UnauthorizedAccessException()));
        Assert.True(OsActionHelper.IsOsInvocationException(new SecurityException()));
        Assert.True(OsActionHelper.IsOsInvocationException(new Win32Exception(5)));
        Assert.True(OsActionHelper.IsOsInvocationException(new IOException()));
        Assert.False(OsActionHelper.IsOsInvocationException(new InvalidOperationException()));

        Assert.False(OsActionHelper.TryRunOsAction(null));

        int calls = 0;
        Assert.True(OsActionHelper.TryRunOsAction(() => calls++));
        Assert.Equal(1, calls);

        Exception reported = null;
        Assert.False(OsActionHelper.TryRunOsAction(() => throw new Win32Exception(2), ex => reported = ex));
        Assert.IsType<Win32Exception>(reported);

        Assert.Throws<InvalidOperationException>(() =>
            OsActionHelper.TryRunOsAction(() => throw new InvalidOperationException("unexpected")));
    }
}
