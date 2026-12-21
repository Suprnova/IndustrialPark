using IndustrialPark;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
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

    [Fact]
    public void RemoteControl_SendMessageTimeoutHelpers_ClassifyResultsAndValidateTimeout()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), RemoteControl.DefaultIpcTimeout);

        Assert.Equal(
            RemoteControl.HeavyModManagerIpcStatus.TimedOut,
            RemoteControl.InterpretSendMessageTimeoutResult(IntPtr.Zero, IntPtr.Zero, RemoteControl.ERROR_TIMEOUT));
        Assert.Equal(
            RemoteControl.HeavyModManagerIpcStatus.Failed,
            RemoteControl.InterpretSendMessageTimeoutResult(IntPtr.Zero, IntPtr.Zero, 5));
        Assert.Equal(
            RemoteControl.HeavyModManagerIpcStatus.Delivered,
            RemoteControl.InterpretSendMessageTimeoutResult(new IntPtr(1), new IntPtr(1), 0));
        Assert.Equal(
            RemoteControl.HeavyModManagerIpcStatus.Rejected,
            RemoteControl.InterpretSendMessageTimeoutResult(new IntPtr(1), IntPtr.Zero, 0));

        Assert.Equal(5000u, RemoteControl.ToWin32TimeoutMilliseconds(TimeSpan.FromSeconds(5)));
        Assert.Equal(1u, RemoteControl.ToWin32TimeoutMilliseconds(TimeSpan.FromTicks(1)));
        Assert.Equal(uint.MaxValue, RemoteControl.ToWin32TimeoutMilliseconds(TimeSpan.FromDays(60)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RemoteControl.ToWin32TimeoutMilliseconds(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => RemoteControl.ToWin32TimeoutMilliseconds(TimeSpan.FromMilliseconds(-1)));
    }

    [Fact]
    public void RemoteControl_SendMessageToHeavyModManager_DelegatesToBoundedIpcAndPreservesBoolContract()
    {
        var previousIpc = RemoteControl.HeavyModManagerIpc;
        try
        {
            var fakeIpc = new FakeHeavyModManagerIpc((message, timeout) => RemoteControl.HeavyModManagerIpcStatus.Delivered);
            RemoteControl.HeavyModManagerIpc = fakeIpc;

            Assert.True(RemoteControl.SendMessageToHeavyModManager("run BFBB GameCube HB01 my-mod"));
            Assert.Single(fakeIpc.Calls);
            Assert.Equal("run BFBB GameCube HB01 my-mod", fakeIpc.Calls[0].Message);
            Assert.Equal(RemoteControl.DefaultIpcTimeout, fakeIpc.Calls[0].Timeout);

            foreach (var status in new[]
            {
                RemoteControl.HeavyModManagerIpcStatus.NotRunning,
                RemoteControl.HeavyModManagerIpcStatus.Rejected,
                RemoteControl.HeavyModManagerIpcStatus.TimedOut,
                RemoteControl.HeavyModManagerIpcStatus.Failed,
            })
            {
                RemoteControl.HeavyModManagerIpc = new FakeHeavyModManagerIpc((_, _) => status);
                Assert.False(RemoteControl.SendMessageToHeavyModManager("run BFBB GameCube HB01 my-mod"));
            }

            Assert.Throws<ArgumentNullException>(() => RemoteControl.SendMessageToHeavyModManager(null));
            Assert.Throws<ArgumentOutOfRangeException>(() => RemoteControl.SendMessageToHeavyModManager("run", TimeSpan.Zero));
        }
        finally
        {
            RemoteControl.HeavyModManagerIpc = previousIpc;
        }
    }

    [Fact]
    public async Task RemoteControl_RunGameAsync_HandlesHeavyModManagerIpcOutcomes()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ip_hmm_ipc_" + Guid.NewGuid().ToString("N"));
        string filesDir = Path.Combine(tempRoot, "files");
        string levelDir = Path.Combine(filesDir, "hb");
        string sysDir = Path.Combine(tempRoot, "sys");
        string dolphinExe = Path.Combine(tempRoot, "Dolphin.exe");
        string dolPath = Path.Combine(sysDir, "main.dol");
        string hipPath = Path.Combine(levelDir, "hb01.hip");
        string iniPath = Path.Combine(filesDir, "SB.INI");
        string modJsonPath = Path.Combine(tempRoot, "mod.json");
        const string initialIniContent = "BOOT_MOVIE=1\nBOOT=HB00\n";

        try
        {
            Directory.CreateDirectory(levelDir);
            Directory.CreateDirectory(sysDir);
            File.WriteAllText(dolphinExe, "fake dolphin");
            File.WriteAllText(dolPath, "fake dol");
            File.WriteAllText(hipPath, "fake hip");
            File.WriteAllText(iniPath, initialIniContent);
            File.WriteAllText(modJsonPath, "{}");

            string expectedModId = Path.GetFileNameWithoutExtension(tempRoot);
            string expectedCommand = RemoteControl.BuildHeavyModManagerRunCommand(
                GameVersion.BFBB,
                Platform.GameCube,
                "HB01",
                expectedModId);

            // 1. Delivered: completes without invoking Dolphin or mutating SB.INI.
            var deliveredIpc = new FakeHeavyModManagerIpc((_, _) => RemoteControl.HeavyModManagerIpcStatus.Delivered);
            var deliveredProcessController = new FakeNoOpProcessController();
            await RemoteControl.RunGameAsync(
                GameVersion.BFBB,
                Platform.GameCube,
                hipPath,
                deliveredIpc,
                deliveredProcessController,
                dolphinExe,
                TimeSpan.FromSeconds(2),
                TestContext.Current.CancellationToken);

            Assert.Single(deliveredIpc.Calls);
            Assert.Equal(expectedCommand, deliveredIpc.Calls[0].Message);
            Assert.Equal(TimeSpan.FromSeconds(2), deliveredIpc.Calls[0].Timeout);
            Assert.Empty(deliveredProcessController.StartedProcesses);
            Assert.Equal(initialIniContent, File.ReadAllText(iniPath));

            // 2. TimedOut: throws actionable TimeoutException, does not retry, does not fall back to Dolphin.
            var timedOutIpc = new FakeHeavyModManagerIpc((_, _) => RemoteControl.HeavyModManagerIpcStatus.TimedOut);
            var timedOutProcessController = new FakeNoOpProcessController();
            TimeoutException timeoutEx = await Assert.ThrowsAsync<TimeoutException>(() =>
                RemoteControl.RunGameAsync(
                    GameVersion.BFBB,
                    Platform.GameCube,
                    hipPath,
                    timedOutIpc,
                    timedOutProcessController,
                    dolphinExe,
                    TimeSpan.FromSeconds(2),
                    TestContext.Current.CancellationToken));

            Assert.Contains("Heavy Mod Manager", timeoutEx.Message);
            Assert.Single(timedOutIpc.Calls);
            Assert.Empty(timedOutProcessController.StartedProcesses);
            Assert.Equal(initialIniContent, File.ReadAllText(iniPath));

            // 3. NotRunning: preserves Dolphin fallback (updates BOOT= and launches Dolphin).
            var notRunningIpc = new FakeHeavyModManagerIpc((_, _) => RemoteControl.HeavyModManagerIpcStatus.NotRunning);
            var fallbackProcessController = new FakeNoOpProcessController();
            await RemoteControl.RunGameAsync(
                GameVersion.BFBB,
                Platform.GameCube,
                hipPath,
                notRunningIpc,
                fallbackProcessController,
                dolphinExe,
                TimeSpan.FromSeconds(2),
                TestContext.Current.CancellationToken);

            Assert.Single(notRunningIpc.Calls);
            Assert.Single(fallbackProcessController.StartedProcesses);
            Assert.Equal(["BOOT_MOVIE=1", "BOOT=HB01"], File.ReadAllLines(iniPath));

            // 4. NotRunning, Rejected, and Failed preserve distinct diagnostic messages when Dolphin files are absent.
            File.Delete(dolPath);

            Exception notRunningEx = await Assert.ThrowsAsync<Exception>(() =>
                RemoteControl.RunGameAsync(
                    GameVersion.BFBB,
                    Platform.GameCube,
                    hipPath,
                    new FakeHeavyModManagerIpc((_, _) => RemoteControl.HeavyModManagerIpcStatus.NotRunning),
                    new FakeNoOpProcessController(),
                    dolphinPath: null,
                    TimeSpan.FromSeconds(2),
                    TestContext.Current.CancellationToken));
            Assert.Contains("Heavy Mod Manager is not running.", notRunningEx.Message);

            Exception rejectedEx = await Assert.ThrowsAsync<Exception>(() =>
                RemoteControl.RunGameAsync(
                    GameVersion.BFBB,
                    Platform.GameCube,
                    hipPath,
                    new FakeHeavyModManagerIpc((_, _) => RemoteControl.HeavyModManagerIpcStatus.Rejected),
                    new FakeNoOpProcessController(),
                    dolphinPath: null,
                    TimeSpan.FromSeconds(2),
                    TestContext.Current.CancellationToken));
            Assert.Contains("Heavy Mod Manager rejected", rejectedEx.Message);
            Assert.DoesNotContain("Heavy Mod Manager is not running.", rejectedEx.Message);

            Exception failedEx = await Assert.ThrowsAsync<Exception>(() =>
                RemoteControl.RunGameAsync(
                    GameVersion.BFBB,
                    Platform.GameCube,
                    hipPath,
                    new FakeHeavyModManagerIpc((_, _) => RemoteControl.HeavyModManagerIpcStatus.Failed),
                    new FakeNoOpProcessController(),
                    dolphinPath: null,
                    TimeSpan.FromSeconds(2),
                    TestContext.Current.CancellationToken));
            Assert.Contains("Failed to communicate with Heavy Mod Manager.", failedEx.Message);
            Assert.DoesNotContain("Heavy Mod Manager is not running.", failedEx.Message);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
            }
        }
    }

    [Fact]
    public async Task RemoteControl_RunGameAsync_HonorsCancellationBeforeAndDuringHeavyModManagerIpc()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ip_hmm_cancel_" + Guid.NewGuid().ToString("N"));
        string levelDir = Path.Combine(tempRoot, "files", "hb");
        string hipPath = Path.Combine(levelDir, "hb01.hip");
        string modJsonPath = Path.Combine(tempRoot, "mod.json");

        try
        {
            Directory.CreateDirectory(levelDir);
            File.WriteAllText(hipPath, "fake hip");
            File.WriteAllText(modJsonPath, "{}");

            // 1. Pre-canceled token must not invoke IPC at all.
            var preCanceledIpc = new FakeHeavyModManagerIpc((_, _) => RemoteControl.HeavyModManagerIpcStatus.Delivered);
            using (var preCanceledCts = new CancellationTokenSource())
            {
                preCanceledCts.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    RemoteControl.RunGameAsync(
                        GameVersion.BFBB,
                        Platform.GameCube,
                        hipPath,
                        preCanceledIpc,
                        new FakeNoOpProcessController(),
                        dolphinPath: null,
                        TimeSpan.FromSeconds(5),
                        preCanceledCts.Token));
            }
            Assert.Empty(preCanceledIpc.Calls);

            // 2. Mid-flight cancellation unblocks RunGameAsync promptly while bounded IPC finishes safely.
            using var ipcStarted = new ManualResetEventSlim(false);
            using var releaseIpc = new ManualResetEventSlim(false);
            using var ipcFinished = new ManualResetEventSlim(false);

            var blockingIpc = new FakeHeavyModManagerIpc((_, _) =>
            {
                ipcStarted.Set();
                releaseIpc.Wait(TimeSpan.FromSeconds(5));
                ipcFinished.Set();
                return RemoteControl.HeavyModManagerIpcStatus.TimedOut;
            });

            using var cts = new CancellationTokenSource();
            Task runTask = RemoteControl.RunGameAsync(
                GameVersion.BFBB,
                Platform.GameCube,
                hipPath,
                blockingIpc,
                new FakeNoOpProcessController(),
                dolphinPath: null,
                TimeSpan.FromSeconds(5),
                cts.Token);

            Assert.True(ipcStarted.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                runTask.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            Assert.False(ipcFinished.IsSet);

            releaseIpc.Set();
            Assert.True(ipcFinished.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
            }
        }
    }

    [Fact]
    public async Task GameLaunchCoordinator_RecoversAfterHeavyModManagerIpcTimeoutAndCancellation()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ip_hmm_coord_" + Guid.NewGuid().ToString("N"));
        string levelDir = Path.Combine(tempRoot, "files", "hb");
        string hipPath = Path.Combine(levelDir, "hb01.hip");
        string modJsonPath = Path.Combine(tempRoot, "mod.json");

        try
        {
            Directory.CreateDirectory(levelDir);
            File.WriteAllText(hipPath, "fake hip");
            File.WriteAllText(modJsonPath, "{}");

            var coordinator = new GameLaunchCoordinator();
            var target = new StageLaunchTarget(GameVersion.BFBB, Platform.GameCube, hipPath);

            // 1. Timeout reports Failed with TimeoutException and releases IsLaunching.
            Exception capturedError = null;
            var timedOutIpc = new FakeHeavyModManagerIpc((_, _) => RemoteControl.HeavyModManagerIpcStatus.TimedOut);

            GameLaunchStatus timeoutStatus = await coordinator.LaunchAsync(
                target,
                (launchTarget, ct) => RemoteControl.RunGameAsync(
                    launchTarget.Game,
                    launchTarget.Platform,
                    launchTarget.FilePath,
                    timedOutIpc,
                    new FakeNoOpProcessController(),
                    dolphinPath: null,
                    TimeSpan.FromSeconds(1),
                    ct),
                isBlockedOrShuttingDown: () => false,
                onError: ex => capturedError = ex,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(GameLaunchStatus.Failed, timeoutStatus);
            Assert.IsType<TimeoutException>(capturedError);
            Assert.False(coordinator.IsLaunching);

            // 2. Subsequent launch succeeds instead of returning RejectedBusy.
            var deliveredIpc = new FakeHeavyModManagerIpc((_, _) => RemoteControl.HeavyModManagerIpcStatus.Delivered);
            GameLaunchStatus retryStatus = await coordinator.LaunchAsync(
                target,
                (launchTarget, ct) => RemoteControl.RunGameAsync(
                    launchTarget.Game,
                    launchTarget.Platform,
                    launchTarget.FilePath,
                    deliveredIpc,
                    new FakeNoOpProcessController(),
                    dolphinPath: null,
                    TimeSpan.FromSeconds(1),
                    ct),
                isBlockedOrShuttingDown: () => false,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(GameLaunchStatus.Launched, retryStatus);
            Assert.False(coordinator.IsLaunching);

            // 3. Shutdown cancellation during in-flight IPC returns Canceled without invoking onError and releases IsLaunching.
            using var ipcStarted = new ManualResetEventSlim(false);
            using var releaseIpc = new ManualResetEventSlim(false);
            var blockingIpc = new FakeHeavyModManagerIpc((_, _) =>
            {
                ipcStarted.Set();
                releaseIpc.Wait(TimeSpan.FromSeconds(5));
                return RemoteControl.HeavyModManagerIpcStatus.TimedOut;
            });

            Exception cancelError = null;
            using var shutdownCts = new CancellationTokenSource();
            Task<GameLaunchStatus> canceledLaunchTask = coordinator.LaunchAsync(
                target,
                (launchTarget, ct) => RemoteControl.RunGameAsync(
                    launchTarget.Game,
                    launchTarget.Platform,
                    launchTarget.FilePath,
                    blockingIpc,
                    new FakeNoOpProcessController(),
                    dolphinPath: null,
                    TimeSpan.FromSeconds(5),
                    ct),
                isBlockedOrShuttingDown: () => false,
                onError: ex => cancelError = ex,
                cancellationToken: shutdownCts.Token);

            Assert.True(ipcStarted.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            Assert.True(coordinator.IsLaunching);
            shutdownCts.Cancel();

            GameLaunchStatus canceledStatus = await canceledLaunchTask.WaitAsync(
                TimeSpan.FromSeconds(2),
                TestContext.Current.CancellationToken);
            releaseIpc.Set();

            Assert.Equal(GameLaunchStatus.Canceled, canceledStatus);
            Assert.Null(cancelError);
            Assert.False(coordinator.IsLaunching);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
            }
        }
    }

    private sealed class FakeHeavyModManagerIpc : RemoteControl.IHeavyModManagerIpc
    {
        private readonly Func<string, TimeSpan, RemoteControl.HeavyModManagerIpcStatus> handler;

        public FakeHeavyModManagerIpc(Func<string, TimeSpan, RemoteControl.HeavyModManagerIpcStatus> handler)
        {
            this.handler = handler;
        }

        public List<(string Message, TimeSpan Timeout)> Calls { get; } = [];

        public RemoteControl.HeavyModManagerIpcStatus SendMessage(string message, TimeSpan timeout)
        {
            Calls.Add((message, timeout));
            return handler(message, timeout);
        }
    }

    private sealed class FakeNoOpProcess : RemoteControl.IManagedProcess
    {
        public bool HasExited => true;
        public bool CloseMainWindow() => true;
        public bool WaitForExit(int milliseconds) => true;
        public Task WaitForExitAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public void Dispose() { }
    }

    private sealed class FakeNoOpProcessController : RemoteControl.IProcessController
    {
        public List<ProcessStartInfo> StartedProcesses { get; } = [];

        public RemoteControl.IManagedProcess[] GetProcessesByName(string processName) => [];

        public RemoteControl.IManagedProcess Start(ProcessStartInfo startInfo)
        {
            StartedProcesses.Add(startInfo);
            return new FakeNoOpProcess();
        }
    }
}
