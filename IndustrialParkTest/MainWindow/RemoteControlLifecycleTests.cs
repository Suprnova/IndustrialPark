using IndustrialPark;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.Other;

namespace IndustrialParkTest.MainWindow;

[Collection("Asset reference display")]
public class RemoteControlLifecycleTests
{
    [Fact]
    public async Task RunGameAsync_DolAssociationBranch_UsesInjectedProcessControllerWithoutReadingStaticController()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ip_rc_dol_assoc_" + Guid.NewGuid().ToString("N"));
        string filesDir = Path.Combine(tempRoot, "files");
        string levelDir = Path.Combine(filesDir, "hb");
        string sysDir = Path.Combine(tempRoot, "sys");
        string dolPath = Path.Combine(sysDir, "main.dol");
        string hipPath = Path.Combine(levelDir, "hb01.hip");
        string iniPath = Path.Combine(filesDir, "SB.INI");
        const string initialIniContent = "BOOT_MOVIE=1\nBOOT=HB00\n";

        var previousStaticController = RemoteControl.ProcessController;
        try
        {
            Directory.CreateDirectory(levelDir);
            Directory.CreateDirectory(sysDir);
            File.WriteAllText(dolPath, "fake dol");
            File.WriteAllText(hipPath, "fake hip");
            File.WriteAllText(iniPath, initialIniContent);

            var staticSentinel = new ThrowingProcessController();
            RemoteControl.ProcessController = staticSentinel;

            // 1. Successful launch through .dol association uses the injected controller for both CloseDolphinAsync and Start.
            var closingProcess = new TrackingManagedProcess { HasExitedValue = false };
            var injectedController = new TrackingProcessController([closingProcess]);

            await RemoteControl.RunGameAsync(
                GameVersion.BFBB,
                Platform.GameCube,
                hipPath,
                heavyModManagerIpc: null,
                processController: injectedController,
                dolphinPath: null,
                ipcTimeout: null,
                cancellationToken: TestContext.Current.CancellationToken,
                isDolAssociated: () => true);

            Assert.Equal(0, staticSentinel.CallCount);
            Assert.Equal(1, closingProcess.CloseMainWindowCalls);
            Assert.True(closingProcess.Disposed);
            Assert.Single(injectedController.StartedProcesses);
            Assert.True(injectedController.StartedProcesses[0].Disposed);
            Assert.Equal(dolPath, injectedController.LastStartInfo.FileName);
            Assert.True(injectedController.LastStartInfo.UseShellExecute);
            Assert.Equal(["BOOT_MOVIE=1", "BOOT=HB01"], File.ReadAllLines(iniPath));

            // 2. Launch failure through .dol association still uses injected controller and rolls back INI.
            File.WriteAllText(iniPath, initialIniContent);
            var failingController = new TrackingProcessController([], startFactory: _ => null);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                RemoteControl.RunGameAsync(
                    GameVersion.BFBB,
                    Platform.GameCube,
                    hipPath,
                    heavyModManagerIpc: null,
                    processController: failingController,
                    dolphinPath: null,
                    ipcTimeout: null,
                    cancellationToken: TestContext.Current.CancellationToken,
                    isDolAssociated: () => true));

            Assert.Equal(0, staticSentinel.CallCount);
            Assert.Equal(initialIniContent, File.ReadAllText(iniPath));
        }
        finally
        {
            RemoteControl.ProcessController = previousStaticController;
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
    public async Task SendMessageToHeavyModManagerAsync_WithCancellationTokenNone_ExecutesOffCallerThread()
    {
        using var ipcStarted = new ManualResetEventSlim(false);
        using var releaseIpc = new ManualResetEventSlim(false);
        int callerThreadId = Environment.CurrentManagedThreadId;
        int ipcThreadId = -1;

        var blockingIpc = new BlockingHeavyModManagerIpc((message, timeout) =>
        {
            ipcThreadId = Environment.CurrentManagedThreadId;
            ipcStarted.Set();
            releaseIpc.Wait(TimeSpan.FromSeconds(5));
            return HeavyModManagerIpcStatus.Delivered;
        });

        var previousIpc = RemoteControl.HeavyModManagerIpc;
        try
        {
            RemoteControl.HeavyModManagerIpc = blockingIpc;

            // Calling with CancellationToken.None must offload SendMessage to a thread-pool thread
            // and return an incomplete Task immediately instead of blocking the caller thread.
#pragma warning disable xUnit1051
            Task<HeavyModManagerIpcStatus> sendTask = RemoteControl.SendMessageToHeavyModManagerAsync(
                "run BFBB GameCube HB01 my-mod",
                TimeSpan.FromSeconds(5),
                CancellationToken.None);
#pragma warning restore xUnit1051

            Assert.True(ipcStarted.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
            Assert.False(sendTask.IsCompleted);
            Assert.NotEqual(callerThreadId, ipcThreadId);

            releaseIpc.Set();

            HeavyModManagerIpcStatus status = await sendTask.WaitAsync(
                TimeSpan.FromSeconds(2),
                TestContext.Current.CancellationToken);
            Assert.Equal(HeavyModManagerIpcStatus.Delivered, status);
        }
        finally
        {
            releaseIpc.Set();
            RemoteControl.HeavyModManagerIpc = previousIpc;
        }
    }

    [Fact]
    public void CloseDolphin_LargeTimeouts_ClampWaitForExitToIntMaxValueWithoutOverflow()
    {
        var previousController = RemoteControl.ProcessController;
        try
        {
            var maxValueProcess = new TrackingManagedProcess { HasExitedValue = false, WaitForExitSyncResult = true };
            RemoteControl.ProcessController = new TrackingProcessController([maxValueProcess]);

            bool closedMaxValue = RemoteControl.CloseDolphin(TimeSpan.MaxValue);

            Assert.True(closedMaxValue);
            Assert.Equal(1, maxValueProcess.CloseMainWindowCalls);
            Assert.True(maxValueProcess.Disposed);
            Assert.Equal([int.MaxValue], maxValueProcess.WaitForExitArguments);

            var thirtyDayProcess = new TrackingManagedProcess { HasExitedValue = false, WaitForExitSyncResult = true };
            RemoteControl.ProcessController = new TrackingProcessController([thirtyDayProcess]);

            bool closedThirtyDays = RemoteControl.CloseDolphin(TimeSpan.FromDays(30));

            Assert.True(closedThirtyDays);
            Assert.Equal(1, thirtyDayProcess.CloseMainWindowCalls);
            Assert.True(thirtyDayProcess.Disposed);
            Assert.Equal([int.MaxValue], thirtyDayProcess.WaitForExitArguments);

            Assert.Throws<ArgumentOutOfRangeException>(() => RemoteControl.CloseDolphin(TimeSpan.Zero));
            Assert.Throws<ArgumentOutOfRangeException>(() => RemoteControl.CloseDolphin(TimeSpan.FromMilliseconds(-1)));
        }
        finally
        {
            RemoteControl.ProcessController = previousController;
        }
    }

    private sealed class ThrowingProcessController : IProcessController
    {
        public int CallCount { get; private set; }

        public IManagedProcess[] GetProcessesByName(string processName)
        {
            CallCount++;
            throw new InvalidOperationException("Static RemoteControl.ProcessController must not be called.");
        }

        public IManagedProcess Start(ProcessStartInfo startInfo)
        {
            CallCount++;
            throw new InvalidOperationException("Static RemoteControl.ProcessController must not be called.");
        }
    }

    private sealed class TrackingManagedProcess : IManagedProcess
    {
        public bool HasExitedValue { get; set; }
        public bool WaitForExitSyncResult { get; set; } = true;
        public int CloseMainWindowCalls { get; private set; }
        public List<int> WaitForExitArguments { get; } = [];
        public bool Disposed { get; private set; }

        public bool HasExited => HasExitedValue;

        public bool CloseMainWindow()
        {
            CloseMainWindowCalls++;
            return true;
        }

        public bool WaitForExit(int milliseconds)
        {
            WaitForExitArguments.Add(milliseconds);
            return WaitForExitSyncResult;
        }

        public Task WaitForExitAsync(CancellationToken cancellationToken)
        {
            HasExitedValue = true;
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            Disposed = true;
        }
    }

    private sealed class TrackingProcessController : IProcessController
    {
        private readonly IManagedProcess[] existingProcesses;
        private readonly Func<ProcessStartInfo, IManagedProcess> startFactory;

        public TrackingProcessController(
            IManagedProcess[] existingProcesses,
            Func<ProcessStartInfo, IManagedProcess> startFactory = null)
        {
            this.existingProcesses = existingProcesses;
            this.startFactory = startFactory;
        }

        public List<TrackingManagedProcess> StartedProcesses { get; } = [];
        public ProcessStartInfo LastStartInfo { get; private set; }

        public IManagedProcess[] GetProcessesByName(string processName) => existingProcesses;

        public IManagedProcess Start(ProcessStartInfo startInfo)
        {
            LastStartInfo = startInfo;
            if (startFactory != null)
                return startFactory(startInfo);

            var started = new TrackingManagedProcess();
            StartedProcesses.Add(started);
            return started;
        }
    }

    private sealed class BlockingHeavyModManagerIpc : IHeavyModManagerIpc
    {
        private readonly Func<string, TimeSpan, HeavyModManagerIpcStatus> handler;

        public BlockingHeavyModManagerIpc(Func<string, TimeSpan, HeavyModManagerIpcStatus> handler)
        {
            this.handler = handler;
        }

        public HeavyModManagerIpcStatus SendMessage(string message, TimeSpan timeout) => handler(message, timeout);
    }
}
