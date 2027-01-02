using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using IndustrialParkRandomizer.Helpers;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;
using RandomizerEngine = IndustrialPark.Randomizer.Randomizer;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class RandomizerWorkflowCoordinatorTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_coord_tests_{Guid.NewGuid():N}");

    public RandomizerWorkflowCoordinatorTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, recursive: true);
    }

    #region RandomizerRunCoordinator lifecycle & gating

    [Fact]
    public async Task RunAsync_ExecutesOnBackgroundThread_ManagesUiAndProgress_AndWritesOutputsOnSuccess()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        var enabledTransitions = new List<bool>();
        int progressCreated = 0;
        int progressClosed = 0;
        int outputsWritten = 0;
        RandomizerRunResult completedResult = null;
        int callerThreadId = Environment.CurrentManagedThreadId;
        int workerThreadId = -1;

        var result = await coordinator.RunAsync(
            executeRandomizer: (progress, ct) =>
            {
                workerThreadId = Environment.CurrentManagedThreadId;
                progress.PerformStep("step");
                return RandomizerRunResult.Success("Randomization complete!", "BOOT=HB02", "bb/bb01.hop");
            },
            writeOutputs: r =>
            {
                outputsWritten++;
                Assert.Equal("BOOT=HB02", r.Ini);
            },
            createProgress: () =>
            {
                progressCreated++;
                return NullProgressBar.Instance;
            },
            closeProgress: _ => progressClosed++,
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            onCompleted: r => completedResult = r,
            isUiDisposed: () => false);

        Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);
        Assert.True(result.Succeeded);
        Assert.Equal("Randomization complete!", result.Message);
        Assert.Equal(1, progressCreated);
        Assert.Equal(1, progressClosed);
        Assert.Equal([false, true], enabledTransitions);
        Assert.Equal(1, outputsWritten);
        Assert.Same(result, completedResult);
        Assert.NotEqual(-1, workerThreadId);
        Assert.False(coordinator.IsRunning);
        _ = callerThreadId;
    }

    [Fact]
    public async Task RunAsync_RejectsOverlappingRunWithRejectedBusy()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        using var started = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        int secondWorkCalls = 0;

        Task<RandomizerRunResult> firstTask = coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                started.Set();
                release.Wait(TestContext.Current.CancellationToken);
                return RandomizerRunResult.Success("Done", "ShowMenuOnBoot=0", "");
            });

        Assert.True(started.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        Assert.True(coordinator.IsRunning);

        var secondResult = await coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                secondWorkCalls++;
                return RandomizerRunResult.Success("Second", "ShowMenuOnBoot=1", "");
            });

        Assert.Equal(RandomizerRunStatus.RejectedBusy, secondResult.Status);
        Assert.Equal(0, secondWorkCalls);

        release.Set();
        var firstResult = await firstTask;
        Assert.Equal(RandomizerRunStatus.Succeeded, firstResult.Status);
        Assert.False(coordinator.IsRunning);
    }

    [Fact]
    public async Task RunAsync_ReturnsDisposed_WhenLifecycleShuttingDownOrUiAlreadyDisposed()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        int workCalls = 0;
        var disposedUiResult = await coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                workCalls++;
                return RandomizerRunResult.Success("ok", "BOOT=HB02", "");
            },
            isUiDisposed: () => true);

        Assert.Equal(RandomizerRunStatus.Disposed, disposedUiResult.Status);
        Assert.Equal(0, workCalls);

        lifecycle.CancelShutdown();
        var shuttingDownResult = await coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                workCalls++;
                return RandomizerRunResult.Success("ok", "BOOT=HB02", "");
            },
            isUiDisposed: () => false);

        Assert.Equal(RandomizerRunStatus.Disposed, shuttingDownResult.Status);
        Assert.Equal(0, workCalls);
    }

    [Fact]
    public async Task RunAsync_CloseDuringRun_CancelsCleanly_ClosesProgressBar_SkipsOutputsAndUiCallbacks()
    {
        var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        using var workStarted = new ManualResetEventSlim(false);
        using var releaseWork = new ManualResetEventSlim(false);
        bool uiDisposed = false;
        int progressClosed = 0;
        int outputsWritten = 0;
        int completedCalls = 0;
        bool observedCancellation = false;
        var enabledTransitions = new List<bool>();

        Task<RandomizerRunResult> runTask = coordinator.RunAsync(
            executeRandomizer: (_, ct) =>
            {
                workStarted.Set();
                releaseWork.Wait(TestContext.Current.CancellationToken);
                observedCancellation = ct.IsCancellationRequested;
                return RandomizerRunResult.Success("Complete", "BOOT=HB02", "");
            },
            writeOutputs: _ => outputsWritten++,
            createProgress: () => NullProgressBar.Instance,
            closeProgress: _ =>
            {
                progressClosed++;
                throw new ObjectDisposedException("ProgressBar");
            },
            setUiEnabled: enabled =>
            {
                if (enabled)
                    throw new InvalidOperationException("Should not re-enable disposed UI");
                enabledTransitions.Add(enabled);
            },
            onCompleted: _ => completedCalls++,
            isUiDisposed: () => Volatile.Read(ref uiDisposed));

        Assert.True(workStarted.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        // Simulate RandomizerMenu closing / AutomaticUpdater.CloseForUpdate(this) mid-run.
        Volatile.Write(ref uiDisposed, true);
        lifecycle.CancelShutdown();
        lifecycle.Dispose();
        releaseWork.Set();

        var result = await runTask;

        Assert.Equal(RandomizerRunStatus.Disposed, result.Status);
        Assert.True(observedCancellation);
        Assert.Equal(1, progressClosed);
        Assert.Equal([false], enabledTransitions);
        Assert.Equal(0, outputsWritten);
        Assert.Equal(0, completedCalls);
        Assert.False(coordinator.IsRunning);
    }

    [Fact]
    public async Task RunAsync_WhenWorkThrowsException_ClosesProgressBar_ReEnablesUi_AndReportsFailure()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        int progressClosed = 0;
        int outputsWritten = 0;
        var enabledTransitions = new List<bool>();
        RandomizerRunResult completedResult = null;

        var result = await coordinator.RunAsync(
            executeRandomizer: (_, _) => throw new IOException("Disk full"),
            writeOutputs: _ => outputsWritten++,
            createProgress: () => NullProgressBar.Instance,
            closeProgress: _ => progressClosed++,
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            onCompleted: r => completedResult = r);

        Assert.Equal(RandomizerRunStatus.Failed, result.Status);
        Assert.IsType<IOException>(result.Error);
        Assert.Contains("Disk full", result.Message);
        Assert.Equal(1, progressClosed);
        Assert.Equal(0, outputsWritten);
        Assert.Equal([false, true], enabledTransitions);
        Assert.Same(result, completedResult);
    }

    [Fact]
    public async Task RunAsync_RequestCancel_CancelsOnlyActiveRun_ReEnablesUi_InvokesOnCompleted_AndAllowsSubsequentRun()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        using var workStarted = new ManualResetEventSlim(false);
        using var releaseWork = new ManualResetEventSlim(false);
        int progressClosed = 0;
        int outputsWritten = 0;
        var enabledTransitions = new List<bool>();
        RandomizerRunResult completedResult = null;
        bool observedCancellation = false;

        Task<RandomizerRunResult> firstRun = coordinator.RunAsync(
            executeRandomizer: (_, ct) =>
            {
                workStarted.Set();
                releaseWork.Wait(TestContext.Current.CancellationToken);
                observedCancellation = ct.IsCancellationRequested;
                ct.ThrowIfCancellationRequested();
                return RandomizerRunResult.Success("Done", "BOOT=HB02", "");
            },
            writeOutputs: _ => outputsWritten++,
            createCancellableProgress: runCts =>
            {
                Assert.NotNull(runCts);
                return NullProgressBar.Instance;
            },
            closeProgress: _ => progressClosed++,
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            onCompleted: r => completedResult = r,
            isUiDisposed: () => false);

        Assert.True(workStarted.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        coordinator.RequestCancel();
        releaseWork.Set();

        RandomizerRunResult firstResult = await firstRun;

        Assert.Equal(RandomizerRunStatus.Canceled, firstResult.Status);
        Assert.True(observedCancellation);
        Assert.False(lifecycle.IsShutdownRequested);
        Assert.Equal(1, progressClosed);
        Assert.Equal(0, outputsWritten);
        Assert.Equal([false, true], enabledTransitions);
        Assert.Same(firstResult, completedResult);
        Assert.False(coordinator.IsRunning);

        // A subsequent run must still succeed because RequestCancel did not trigger permanent shutdown.
        RandomizerRunResult secondResult = await coordinator.RunAsync(
            executeRandomizer: (_, ct) =>
            {
                Assert.False(ct.IsCancellationRequested);
                return RandomizerRunResult.Success("Second ok", "BOOT=HB03", "");
            });

        Assert.Equal(RandomizerRunStatus.Succeeded, secondResult.Status);
        Assert.Equal("Second ok", secondResult.Message);
    }

    [Fact]
    public async Task RunAsync_ProgressBarCtsCancel_CancelsActiveRunWithoutShuttingDownLifecycle()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        using var workStarted = new ManualResetEventSlim(false);
        CancellationTokenSource boundProgressCts = null;
        RandomizerRunResult completedResult = null;
        var enabledTransitions = new List<bool>();

        Task<RandomizerRunResult> runTask = coordinator.RunAsync(
            executeRandomizer: (_, ct) =>
            {
                workStarted.Set();
                ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
                ct.ThrowIfCancellationRequested();
                return RandomizerRunResult.Success("Done", "BOOT=HB02", "");
            },
            createCancellableProgress: runCts =>
            {
                boundProgressCts = runCts;
                return NullProgressBar.Instance;
            },
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            onCompleted: r => completedResult = r);

        Assert.True(workStarted.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        Assert.NotNull(boundProgressCts);

        // Simulates clicking Cancel on ProgressBar(text, runCts).
        boundProgressCts.Cancel();

        RandomizerRunResult result = await runTask;

        Assert.Equal(RandomizerRunStatus.Canceled, result.Status);
        Assert.False(lifecycle.IsShutdownRequested);
        Assert.Equal([false, true], enabledTransitions);
        Assert.Same(result, completedResult);
    }

    [Fact]
    public async Task RunAsync_DeferredCloseDuringRun_ReturnsDisposed_SkipsOutputsUiReEnableAndOnCompleted()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        using var workStarted = new ManualResetEventSlim(false);
        using var releaseWork = new ManualResetEventSlim(false);
        bool closeDeferred = false;
        int progressClosed = 0;
        int outputsWritten = 0;
        int completedCalls = 0;
        var enabledTransitions = new List<bool>();
        bool observedCancellation = false;

        Task<RandomizerRunResult> runTask = coordinator.RunAsync(
            executeRandomizer: (_, ct) =>
            {
                workStarted.Set();
                releaseWork.Wait(TestContext.Current.CancellationToken);
                observedCancellation = ct.IsCancellationRequested;
                ct.ThrowIfCancellationRequested();
                return RandomizerRunResult.Success("Done", "BOOT=HB02", "");
            },
            writeOutputs: _ => outputsWritten++,
            createCancellableProgress: _ => NullProgressBar.Instance,
            closeProgress: _ => progressClosed++,
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            onCompleted: _ => completedCalls++,
            isUiDisposed: () => false,
            isCloseDeferred: () => Volatile.Read(ref closeDeferred));

        Assert.True(workStarted.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        // Simulates RandomizerMenu_FormClosing with CloseReason.UserClosing while IsRunning == true.
        Volatile.Write(ref closeDeferred, true);
        coordinator.RequestCancel();
        releaseWork.Set();

        RandomizerRunResult result = await runTask;

        Assert.Equal(RandomizerRunStatus.Disposed, result.Status);
        Assert.True(observedCancellation);
        Assert.False(lifecycle.IsShutdownRequested);
        Assert.Equal(1, progressClosed);
        Assert.Equal(0, outputsWritten);
        Assert.Equal(0, completedCalls);
        Assert.Equal([false], enabledTransitions);
        Assert.False(coordinator.IsRunning);
    }

    [Fact]
    public async Task RunAsync_RequestCancelDuringPreflight_CancelsCleanlyWithoutCreatingProgressOrShuttingDown()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        var preflightEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int progressCreated = 0;
        int executeCalls = 0;
        RandomizerRunResult completedResult = null;

        Task<RandomizerRunResult> runTask = coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                executeCalls++;
                return RandomizerRunResult.Success("ok", "BOOT=HB02", "");
            },
            createCancellableProgress: _ =>
            {
                progressCreated++;
                return NullProgressBar.Instance;
            },
            onCompleted: r => completedResult = r,
            preflightAsync: async ct =>
            {
                preflightEntered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return null;
            });

        await preflightEntered.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        coordinator.RequestCancel();

        RandomizerRunResult result = await runTask;

        Assert.Equal(RandomizerRunStatus.Canceled, result.Status);
        Assert.Equal(0, progressCreated);
        Assert.Equal(0, executeCalls);
        Assert.Same(result, completedResult);
        Assert.False(lifecycle.IsShutdownRequested);
    }

    [Fact]
    public async Task RunAsync_DisablesUiBeforePreflight_AndReEnablesOnPreflightSuccessCancelDeclineFailOrThrow()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        // Case 1: Successful preflight -> UI disabled before preflight, not disabled twice, re-enabled in finally.
        var events = new List<string>();
        RandomizerRunResult okResult = await coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                events.Add("execute");
                return RandomizerRunResult.Success("Done", "BOOT=HB02", "");
            },
            createProgress: () =>
            {
                events.Add("progress");
                return NullProgressBar.Instance;
            },
            setUiEnabled: enabled => events.Add(enabled ? "ui:true" : "ui:false"),
            preflightAsync: _ =>
            {
                events.Add("preflight");
                return Task.FromResult<RandomizerRunResult>(null);
            });

        Assert.Equal(RandomizerRunStatus.Succeeded, okResult.Status);
        Assert.Equal(["ui:false", "preflight", "progress", "execute", "ui:true"], events);

        // Case 2-5: Preflight declines, fails, throws OperationCanceledException, or throws an unexpected exception.
        (string Name, Func<CancellationToken, Task<RandomizerRunResult>> Preflight, RandomizerRunStatus Expected)[] abortCases =
        [
            ("declined", _ => Task.FromResult(RandomizerRunCoordinator.MapEditorFilesPreflightStatus(UpdateStatus.UserDeclined)), RandomizerRunStatus.Canceled),
            ("failed", _ => Task.FromResult(RandomizerRunCoordinator.MapEditorFilesPreflightStatus(UpdateStatus.Error)), RandomizerRunStatus.Failed),
            ("throws-cancel", ct => Task.FromException<RandomizerRunResult>(new OperationCanceledException(ct)), RandomizerRunStatus.Canceled),
            ("throws-error", _ => Task.FromException<RandomizerRunResult>(new InvalidOperationException("preflight boom")), RandomizerRunStatus.Failed)
        ];

        foreach (var (_, preflight, expected) in abortCases)
        {
            var caseEvents = new List<string>();
            int executeCalls = 0;

            RandomizerRunResult abortResult = await coordinator.RunAsync(
                executeRandomizer: (_, _) =>
                {
                    executeCalls++;
                    return RandomizerRunResult.Success("Done", "BOOT=HB02", "");
                },
                setUiEnabled: enabled => caseEvents.Add(enabled ? "ui:true" : "ui:false"),
                preflightAsync: ct =>
                {
                    caseEvents.Add("preflight");
                    return preflight(ct);
                });

            Assert.Equal(expected, abortResult.Status);
            Assert.Equal(0, executeCalls);
            Assert.Equal(["ui:false", "preflight", "ui:true"], caseEvents);
        }
    }

    [Fact]
    public async Task RunAsync_DeferredCloseDuringPreflight_SkipsUiReEnableAndExecuteRandomizer()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        var preflightEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var enabledTransitions = new List<bool>();
        int executeCalls = 0;
        int completedCalls = 0;

        Task<RandomizerRunResult> runTask = coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                executeCalls++;
                return RandomizerRunResult.Success("Done", "BOOT=HB02", "");
            },
            setUiEnabled: enabled => enabledTransitions.Add(enabled),
            onCompleted: _ => completedCalls++,
            isUiDisposed: () => false,
            isCloseDeferred: () => lifecycle.IsClosingOrSaving,
            preflightAsync: async ct =>
            {
                preflightEntered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return null;
            });

        await preflightEntered.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal([false], enabledTransitions);

        Assert.True(lifecycle.BeginDeferredClose());
        coordinator.RequestCancel();

        RandomizerRunResult result = await runTask;

        Assert.Equal(RandomizerRunStatus.Disposed, result.Status);
        Assert.Equal([false], enabledTransitions);
        Assert.Equal(0, executeCalls);
        Assert.Equal(0, completedCalls);
        Assert.Equal(ShutdownState.DeferringClose, lifecycle.State);
    }

    [Theory]
    [InlineData(false, CloseReason.None, RandomizerCloseAction.AllowClose)]
    [InlineData(false, CloseReason.WindowsShutDown, RandomizerCloseAction.AllowClose)]
    [InlineData(false, CloseReason.MdiFormClosing, RandomizerCloseAction.AllowClose)]
    [InlineData(false, CloseReason.UserClosing, RandomizerCloseAction.AllowClose)]
    [InlineData(false, CloseReason.TaskManagerClosing, RandomizerCloseAction.AllowClose)]
    [InlineData(false, CloseReason.FormOwnerClosing, RandomizerCloseAction.AllowClose)]
    [InlineData(false, CloseReason.ApplicationExitCall, RandomizerCloseAction.AllowClose)]
    [InlineData(true, CloseReason.UserClosing, RandomizerCloseAction.CancelRunAndDeferClose)]
    [InlineData(true, CloseReason.WindowsShutDown, RandomizerCloseAction.CancelRunAndAllowClose)]
    [InlineData(true, CloseReason.TaskManagerClosing, RandomizerCloseAction.CancelRunAndAllowClose)]
    [InlineData(true, CloseReason.ApplicationExitCall, RandomizerCloseAction.CancelRunAndAllowClose)]
    [InlineData(true, CloseReason.FormOwnerClosing, RandomizerCloseAction.CancelRunAndAllowClose)]
    [InlineData(true, CloseReason.MdiFormClosing, RandomizerCloseAction.CancelRunAndAllowClose)]
    [InlineData(true, CloseReason.None, RandomizerCloseAction.CancelRunAndAllowClose)]
    public void RandomizerMenuClosePolicy_EvaluateCloseAction_MatchesExpectedPolicy(
        bool isRunning,
        CloseReason closeReason,
        RandomizerCloseAction expected)
    {
        Assert.Equal(expected, RandomizerMenuClosePolicy.EvaluateCloseAction(isRunning, closeReason));
    }

    #endregion

    #region Canceled & failed run output guards

    [Fact]
    public async Task CanceledAndFailedRuns_SkipModJsonAndIniWrites_WithoutNullReferenceException()
    {
        var backupDir = Path.Combine(tempRoot, "backup");
        var modDir = Path.Combine(tempRoot, "hmm_mod");
        var hmmDestDir = Path.Combine(modDir, "files");
        var extractedDestDir = Path.Combine(tempRoot, "extracted_files");
        Directory.CreateDirectory(backupDir);
        Directory.CreateDirectory(extractedDestDir);

        var iniPath = Path.Combine(extractedDestDir, "sb.ini");
        string[] originalIniLines = ["ShowMenuOnBoot=1", "BOOT=HB01"];
        await File.WriteAllLinesAsync(iniPath, originalIniLines, TestContext.Current.CancellationToken);

        var randomizer = new RandomizerEngine(0);
        randomizer.settings.SetAllFalse();
        randomizer.SetSeed("guard-test");

        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        foreach (var (updateStatus, expectedStatus, expectedMessage) in new[]
        {
            (UpdateStatus.UserDeclined, RandomizerRunStatus.Canceled, "Canceled"),
            (UpdateStatus.Error, RandomizerRunStatus.Failed, "Error")
        })
        {
            var host = new HeadlessRandomizerHost(editorFilesUpdateStatus: updateStatus);

            // HMM mode
            var mod = new Mod { ModId = "test-mod", Game = HMM_Game.BFBB };
            var hmmResult = await coordinator.RunAsync(
                executeRandomizer: (p, ct) => randomizer.PerformWithResult(backupDir, hmmDestDir, p, host, ct),
                writeOutputs: r => RandomizerRunCoordinator.TryWriteOutputs(r, isHmm: true, mod, modDir, hmmDestDir, "sb.ini"));

            Assert.Equal(expectedStatus, hmmResult.Status);
            Assert.Equal(expectedMessage, hmmResult.Message);
            Assert.Null(hmmResult.Ini);
            Assert.False(File.Exists(Path.Combine(modDir, "mod.json")));
            Assert.Equal("", mod.INIReplacements);

            // Extracted-files mode
            var extractedResult = await coordinator.RunAsync(
                executeRandomizer: (p, ct) => randomizer.PerformWithResult(backupDir, extractedDestDir, p, host, ct),
                writeOutputs: r => RandomizerRunCoordinator.TryWriteOutputs(r, isHmm: false, mod: null, modDir: null, extractedDestDir, "sb.ini"));

            Assert.Equal(expectedStatus, extractedResult.Status);
            Assert.Null(extractedResult.Ini);
            Assert.Equal(originalIniLines, await File.ReadAllLinesAsync(iniPath, TestContext.Current.CancellationToken));
        }

        // Direct guard check: even a Succeeded result with null Ini must not write outputs or throw.
        var nullIniResult = new RandomizerRunResult(RandomizerRunStatus.Succeeded, "ok", Ini: null, RemoveFiles: "");
        Assert.False(RandomizerRunCoordinator.TryWriteOutputs(nullIniResult, isHmm: true, new Mod(), modDir, hmmDestDir, "sb.ini"));
        Assert.False(RandomizerRunCoordinator.TryWriteOutputs(nullIniResult, isHmm: false, null, null, extractedDestDir, "sb.ini"));
        Assert.False(File.Exists(Path.Combine(modDir, "mod.json")));
    }

    [Fact]
    public void TryWriteOutputs_OnSucceededRun_WritesModJsonInHmmMode_AndPatchesIniInExtractedMode()
    {
        var modDir = Path.Combine(tempRoot, "ok_hmm_mod");
        var hmmDestDir = Path.Combine(modDir, "files");
        var extractedDestDir = Path.Combine(tempRoot, "ok_extracted");
        Directory.CreateDirectory(extractedDestDir);

        var iniPath = Path.Combine(extractedDestDir, "sb.ini");
        File.WriteAllLines(iniPath,
        [
            "; comment",
            "ShowMenuOnBoot=1",
            "BOOT=HB01",
            "BOOT_EXTRA=KEEP"
        ]);

        var success = RandomizerRunResult.Success(
            "Randomization complete!",
            "ShowMenuOnBoot=0\nBOOT=HB02",
            "bb/bb01.hop");

        var mod = new Mod
        {
            Game = HMM_Game.BFBB,
            ModId = "bfbb-randomizer-123",
            ModName = "Randomized Game"
        };

        Assert.True(RandomizerRunCoordinator.TryWriteOutputs(success, isHmm: true, mod, modDir, hmmDestDir, "sb.ini"));
        var modJsonPath = Path.Combine(modDir, "mod.json");
        Assert.True(File.Exists(modJsonPath));
        var deserializedMod = JsonConvert.DeserializeObject<Mod>(File.ReadAllText(modJsonPath));
        Assert.NotNull(deserializedMod);
        Assert.Equal("ShowMenuOnBoot=0\nBOOT=HB02", deserializedMod.INIReplacements);
        Assert.Equal("bb/bb01.hop", deserializedMod.RemoveFiles);
        Assert.Equal(HMM_Game.BFBB, deserializedMod.Game);

        Assert.True(RandomizerRunCoordinator.TryWriteOutputs(success, isHmm: false, null, null, extractedDestDir, "sb.ini"));
        var patchedIni = File.ReadAllLines(iniPath);
        Assert.Equal(
        [
            "; comment",
            "ShowMenuOnBoot=0",
            "BOOT=HB02",
            "BOOT_EXTRA=KEEP"
        ], patchedIni);
    }

    [Fact]
    public void PerformWithResult_WhenResolveUnknownPlatformReturnsNull_CancelsWithoutLooping()
    {
        var backupDir = Path.Combine(tempRoot, "scooby_null_platform_backup");
        var destDir = Path.Combine(tempRoot, "scooby_null_platform_dest");
        Directory.CreateDirectory(destDir);

        WriteSyntheticScoobyHipWithoutHipb(Path.Combine(backupDir, "b0", "b001.hip"));

        var randomizer = new RandomizerEngine(1);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.SetSeed("cancel-platform");

        var host = new NullPlatformRandomizerHost(tempRoot);

        var result = randomizer.PerformWithResult(backupDir, destDir, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);

        Assert.Equal(RandomizerRunStatus.Canceled, result.Status);
        Assert.Null(result.Ini);
        Assert.Equal(1, host.ResolveCalls);
    }

    private sealed class NullPlatformRandomizerHost(string editorFilesFolder) : IRandomizerHost
    {
        public int ResolveCalls { get; private set; }
        public IArchiveHost ArchiveHost => HeadlessArchiveHost.Instance;
        public string EditorFilesFolder { get; } = editorFilesFolder;
        public UpdateStatus CheckForUpdatesOnEditorFiles() => UpdateStatus.AlreadyUpToDate;
        public GameVersion? ResolveUnknownGame(IReadOnlyList<GameVersion> candidates) => null;
        public Platform? ResolveUnknownPlatform()
        {
            ResolveCalls++;
            return null;
        }
        public void ReportDiagnostic(RandomizerDiagnostic diagnostic) { }
    }

    #endregion

    #region RandomizerIniPatcher

    [Fact]
    public void RandomizerIniPatcher_MatchesExactKeys_PreservesCommentsSectionsBlankLinesAndValuesWithEquals()
    {
        string[] original =
        [
            "[Settings]",
            "; BOOT=HB00",
            "# TakeDamage=1",
            "// ShowMenuOnBoot=1",
            "",
            "   ",
            "MalformedLineWithoutEquals",
            "=LeadingEqualsOnly",
            "BOOT=HB01",
            "BOOT_EXTRA=UNCHANGED",
            "  G.TakeDamage = 1",
            "G.TakeDamageMultiplier=2",
            "TakeDamage=1",
            "TakeDamageExtra=3",
            "Expr=old=val"
        ];
        string[] originalSnapshot = (string[])original.Clone();

        string replacements = string.Join("\r\n",
        [
            "",
            "   ",
            "NoEqualsHere",
            "=BlankKey",
            "   =WhitespaceKey",
            "; BOOT=COMMENTED_REPLACEMENT",
            "[Section=Ignored]",
            "BOOT=HB02",
            "G.TakeDamage=0",
            "TakeDamage=0",
            "Expr=a=b=c",
            ""
        ]);

        string[] patched = RandomizerIniPatcher.Apply(original, replacements);

        // Input array is not mutated in-place.
        Assert.Equal(originalSnapshot, original);

        Assert.Equal(
        [
            "[Settings]",
            "; BOOT=HB00",
            "# TakeDamage=1",
            "// ShowMenuOnBoot=1",
            "",
            "   ",
            "MalformedLineWithoutEquals",
            "=LeadingEqualsOnly",
            "BOOT=HB02",
            "BOOT_EXTRA=UNCHANGED",
            "G.TakeDamage=0",
            "G.TakeDamageMultiplier=2",
            "TakeDamage=0",
            "TakeDamageExtra=3",
            "Expr=a=b=c"
        ], patched);
    }

    [Fact]
    public void RandomizerIniPatcher_HandlesNullAndEmptyInputsSafely()
    {
        Assert.Empty(RandomizerIniPatcher.Apply(null, "BOOT=HB02"));
        Assert.Empty(RandomizerIniPatcher.Apply(null, (IEnumerable<string>)null));

        string[] original = ["BOOT=HB01"];
        Assert.Equal(["BOOT=HB01"], RandomizerIniPatcher.Apply(original, (string)null));
        Assert.Equal(["BOOT=HB01"], RandomizerIniPatcher.Apply(original, ""));
        Assert.Equal(["BOOT=HB01"], RandomizerIniPatcher.Apply(original, (IEnumerable<string>)null));
    }

    #endregion

    #region WinFormsRandomizerHost UI marshaling dispatch & Help ProcessStartInfo

    [Fact]
    public void WinFormsRandomizerHost_MarshalsResolvePlatformAndReportDiagnostic_ThroughOwnerMarshaler()
    {
        var fakeOwner = (Control)RuntimeHelpers.GetUninitializedObject(typeof(Control));
        using var cts = new CancellationTokenSource();

        int marshalGameCalls = 0;
        int marshalPlatformCalls = 0;
        int marshalActionCalls = 0;
        var shownMessages = new List<string>();
        IReadOnlyList<GameVersion> receivedCandidates = null;

        var host = new WinFormsRandomizerHost(
            archiveHost: HeadlessArchiveHost.Instance,
            editorFilesFolder: tempRoot,
            owner: fakeOwner,
            cancellationToken: cts.Token,
            resolveUnknownPlatformDialog: () => Platform.Xbox,
            showDiagnosticMessage: msg => shownMessages.Add(msg),
            marshalPlatform: (ctrl, fn, ct) =>
            {
                marshalPlatformCalls++;
                Assert.Same(fakeOwner, ctrl);
                Assert.Equal(cts.Token, ct);
                return fn();
            },
            marshalAction: (ctrl, act, ct) =>
            {
                marshalActionCalls++;
                Assert.Same(fakeOwner, ctrl);
                Assert.Equal(cts.Token, ct);
                act();
                return true;
            },
            resolveUnknownGameDialog: candidates =>
            {
                receivedCandidates = candidates;
                return GameVersion.TSSM;
            },
            marshalGame: (ctrl, fn, ct) =>
            {
                marshalGameCalls++;
                Assert.Same(fakeOwner, ctrl);
                Assert.Equal(cts.Token, ct);
                return fn();
            });

        GameVersion[] expectedCandidates = [GameVersion.Incredibles, GameVersion.TSSM];
        Assert.Equal(GameVersion.TSSM, host.ResolveUnknownGame(expectedCandidates));
        Assert.Equal(1, marshalGameCalls);
        Assert.Equal(expectedCandidates, receivedCandidates);

        Assert.Equal(Platform.Xbox, host.ResolveUnknownPlatform());
        Assert.Equal(1, marshalPlatformCalls);

        host.ReportDiagnostic(new RandomizerDiagnostic("TEST", "Warning message"));
        Assert.Equal(1, marshalActionCalls);
        Assert.Equal(["Warning message"], shownMessages);

        // Null or empty diagnostic is ignored without marshaling.
        host.ReportDiagnostic(null);
        host.ReportDiagnostic(new RandomizerDiagnostic("TEST", ""));
        Assert.Equal(1, marshalActionCalls);
    }

    [Fact]
    public void WinFormsRandomizerHost_ReturnsSafely_WhenCanceledOrOwnerDisposed()
    {
        var fakeOwner = (Control)RuntimeHelpers.GetUninitializedObject(typeof(Control));
        using var cts = new CancellationTokenSource();

        int dialogCalls = 0;
        int messageCalls = 0;

        // Simulate disposed owner where UiThreadMarshaler skips invocation and returns default/false.
        var disposedOwnerHost = new WinFormsRandomizerHost(
            archiveHost: HeadlessArchiveHost.Instance,
            editorFilesFolder: tempRoot,
            owner: fakeOwner,
            cancellationToken: cts.Token,
            resolveUnknownPlatformDialog: () =>
            {
                dialogCalls++;
                return Platform.GameCube;
            },
            showDiagnosticMessage: _ => messageCalls++,
            marshalPlatform: (_, _, _) => null,
            marshalAction: (_, _, _) => false,
            resolveUnknownGameDialog: _ =>
            {
                dialogCalls++;
                return GameVersion.TSSM;
            },
            marshalGame: (_, _, _) => null);

        Assert.Null(disposedOwnerHost.ResolveUnknownGame([GameVersion.Incredibles, GameVersion.TSSM]));
        Assert.Null(disposedOwnerHost.ResolveUnknownPlatform());
        disposedOwnerHost.ReportDiagnostic(new RandomizerDiagnostic("TEST", "Ignored"));
        Assert.Equal(0, dialogCalls);
        Assert.Equal(0, messageCalls);

        // Canceled token short-circuits before marshaling or calling update checks.
        cts.Cancel();
        int marshalCalls = 0;
        var canceledHost = new WinFormsRandomizerHost(
            archiveHost: HeadlessArchiveHost.Instance,
            editorFilesFolder: tempRoot,
            owner: fakeOwner,
            cancellationToken: cts.Token,
            resolveUnknownPlatformDialog: () =>
            {
                dialogCalls++;
                return Platform.GameCube;
            },
            showDiagnosticMessage: _ => messageCalls++,
            marshalPlatform: (_, _, _) =>
            {
                marshalCalls++;
                return Platform.GameCube;
            },
            marshalAction: (_, _, _) =>
            {
                marshalCalls++;
                return true;
            },
            resolveUnknownGameDialog: _ =>
            {
                dialogCalls++;
                return GameVersion.TSSM;
            },
            marshalGame: (_, _, _) =>
            {
                marshalCalls++;
                return GameVersion.TSSM;
            });

        Assert.Null(canceledHost.ResolveUnknownGame([GameVersion.Incredibles, GameVersion.TSSM]));
        Assert.Null(canceledHost.ResolveUnknownPlatform());
        canceledHost.ReportDiagnostic(new RandomizerDiagnostic("TEST", "Ignored"));
        Assert.Equal(UpdateStatus.UserDeclined, canceledHost.CheckForUpdatesOnEditorFiles());
        Assert.Equal(0, marshalCalls);
        Assert.Equal(0, dialogCalls);
        Assert.Equal(0, messageCalls);
    }

    [Fact]
    public void RandomizerMenu_CreateHelpProcessStartInfo_EnablesShellExecuteForWikiUrl()
    {
        ProcessStartInfo startInfo = RandomizerMenu.CreateHelpProcessStartInfo();

        Assert.Equal("https://www.heavyironmodding.org/wiki/Randomizer", startInfo.FileName);
        Assert.True(startInfo.UseShellExecute);
    }

    [Fact]
    public async Task WinFormsRandomizerHost_CheckForUpdatesOnEditorFilesAsync_ExecutesAsynchronouslyAndRespectsPreflightAndCancellation()
    {
        var ct = TestContext.Current.CancellationToken;
        int asyncCalls = 0;

        var host = new WinFormsRandomizerHost(
            archiveHost: HeadlessArchiveHost.Instance,
            editorFilesFolder: tempRoot,
            owner: null,
            cancellationToken: CancellationToken.None,
            resolveUnknownPlatformDialog: () => Platform.GameCube,
            showDiagnosticMessage: _ => { },
            marshalPlatform: (_, fn, _) => fn(),
            marshalAction: (_, act, _) => { act(); return true; },
            checkForUpdatesOnEditorFilesAsync: async token =>
            {
                asyncCalls++;
                await Task.Yield();
                token.ThrowIfCancellationRequested();
                return UpdateStatus.Downloaded;
            });

        // Synchronous call without preflight or explicit sync delegate never blocks on async delegate.
        Assert.Equal(UpdateStatus.AlreadyUpToDate, host.CheckForUpdatesOnEditorFiles());
        Assert.Equal(0, asyncCalls);

        // Async path invokes the async delegate cleanly.
        Assert.Equal(UpdateStatus.Downloaded, await host.CheckForUpdatesOnEditorFilesAsync(ct));
        Assert.Equal(1, asyncCalls);

        // Preflight status short-circuits async delegate too.
        var preflightHost = new WinFormsRandomizerHost(
            archiveHost: HeadlessArchiveHost.Instance,
            editorFilesFolder: tempRoot,
            owner: null,
            cancellationToken: CancellationToken.None,
            resolveUnknownPlatformDialog: () => Platform.GameCube,
            showDiagnosticMessage: _ => { },
            marshalPlatform: (_, fn, _) => fn(),
            marshalAction: (_, act, _) => { act(); return true; },
            preflightEditorFilesUpdateStatus: UpdateStatus.Error,
            checkForUpdatesOnEditorFilesAsync: _ =>
            {
                asyncCalls++;
                return Task.FromResult(UpdateStatus.AlreadyUpToDate);
            });

        Assert.Equal(UpdateStatus.Error, await preflightHost.CheckForUpdatesOnEditorFilesAsync(ct));
        Assert.Equal(1, asyncCalls);

        // Canceled method token returns UserDeclined without invoking delegate.
        using var canceledCts = new CancellationTokenSource();
        canceledCts.Cancel();
        Assert.Equal(UpdateStatus.UserDeclined, await host.CheckForUpdatesOnEditorFilesAsync(canceledCts.Token));
        Assert.Equal(1, asyncCalls);

        // Mid-flight cancellation inside async delegate maps to UserDeclined.
        using var midFlightCts = new CancellationTokenSource();
        var cancelingHost = new WinFormsRandomizerHost(
            archiveHost: HeadlessArchiveHost.Instance,
            editorFilesFolder: tempRoot,
            owner: null,
            cancellationToken: CancellationToken.None,
            resolveUnknownPlatformDialog: () => Platform.GameCube,
            showDiagnosticMessage: _ => { },
            marshalPlatform: (_, fn, _) => fn(),
            marshalAction: (_, act, _) => { act(); return true; },
            checkForUpdatesOnEditorFilesAsync: async token =>
            {
                midFlightCts.Cancel();
                await Task.Yield();
                token.ThrowIfCancellationRequested();
                return UpdateStatus.AlreadyUpToDate;
            });

        Assert.Equal(UpdateStatus.UserDeclined, await cancelingHost.CheckForUpdatesOnEditorFilesAsync(midFlightCts.Token));
    }

    [Fact]
    public async Task RunAsync_PropagatesSetupAndCompletionExceptionsViaOnError_AndRestoresUi()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        // 1. Exception in createCancellableProgress is preserved in Failed result and UI is re-enabled.
        var progressUiTransitions = new List<bool>();
        int executeCalls = 0;
        RandomizerRunResult progressFailure = await coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                executeCalls++;
                return RandomizerRunResult.Success("ok", "BOOT=HB02", "");
            },
            createCancellableProgress: _ => throw new InvalidOperationException("progress handle failed"),
            setUiEnabled: enabled => progressUiTransitions.Add(enabled));

        Assert.Equal(RandomizerRunStatus.Failed, progressFailure.Status);
        Assert.IsType<InvalidOperationException>(progressFailure.Error);
        Assert.Contains("progress handle failed", progressFailure.Message);
        Assert.Equal([false, true], progressUiTransitions);
        Assert.Equal(0, executeCalls);
        Assert.False(coordinator.IsRunning);

        // 2. Exception in setUiEnabled(false) is preserved in Failed result without hanging the gate.
        RandomizerRunResult uiToggleFailure = await coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                executeCalls++;
                return RandomizerRunResult.Success("ok", "BOOT=HB02", "");
            },
            setUiEnabled: _ => throw new InvalidOperationException("ui toggle failed"));

        Assert.Equal(RandomizerRunStatus.Failed, uiToggleFailure.Status);
        Assert.IsType<InvalidOperationException>(uiToggleFailure.Error);
        Assert.Contains("ui toggle failed", uiToggleFailure.Message);
        Assert.Equal(0, executeCalls);
        Assert.False(coordinator.IsRunning);

        // 3. Exception in onCompleted overrides stale Succeeded result with Failed preserving the exception.
        RandomizerRunResult completionFailure = await coordinator.RunAsync(
            executeRandomizer: (_, _) => RandomizerRunResult.Success("Done", "BOOT=HB02", ""),
            onCompleted: _ => throw new InvalidOperationException("completion dialog failed"));

        Assert.Equal(RandomizerRunStatus.Failed, completionFailure.Status);
        Assert.IsType<InvalidOperationException>(completionFailure.Error);
        Assert.Contains("completion dialog failed", completionFailure.Message);
        Assert.False(coordinator.IsRunning);

        // 4. Exception during shutdown/disposal returns Disposed instead of surfacing a user error.
        bool uiDisposed = false;
        RandomizerRunResult disposedFailure = await coordinator.RunAsync(
            executeRandomizer: (_, _) => RandomizerRunResult.Success("Done", "BOOT=HB02", ""),
            createCancellableProgress: _ =>
            {
                uiDisposed = true;
                throw new InvalidOperationException("closing mid-setup");
            },
            isUiDisposed: () => uiDisposed);

        Assert.Equal(RandomizerRunStatus.Disposed, disposedFailure.Status);
        Assert.Null(disposedFailure.Error);
    }

    [Fact]
    public void WinFormsRandomizerHost_CreateDefaultDiagnosticMessageHandler_PassesOwnerWhenLiveAndFallsBackWhenNullOrDisposed()
    {
        var fakeOwner = (Control)RuntimeHelpers.GetUninitializedObject(typeof(Control));
        var ownedCalls = new List<(IWin32Window Owner, string Message)>();
        var ownerlessCalls = new List<string>();

        Action<string> liveHandler = WinFormsRandomizerHost.CreateDefaultDiagnosticMessageHandler(
            owner: fakeOwner,
            showOwnedMessage: (w, m) => ownedCalls.Add((w, m)),
            showOwnerlessMessage: ownerlessCalls.Add);

        liveHandler("Live owner warning");
        var ownedCall = Assert.Single(ownedCalls);
        Assert.Same(fakeOwner, ownedCall.Owner);
        Assert.Equal("Live owner warning", ownedCall.Message);
        Assert.Empty(ownerlessCalls);

        ownedCalls.Clear();
        Action<string> nullOwnerHandler = WinFormsRandomizerHost.CreateDefaultDiagnosticMessageHandler(
            owner: null,
            showOwnedMessage: (w, m) => ownedCalls.Add((w, m)),
            showOwnerlessMessage: ownerlessCalls.Add);

        nullOwnerHandler("Ownerless warning");
        Assert.Empty(ownedCalls);
        Assert.Equal(["Ownerless warning"], ownerlessCalls);

        ownerlessCalls.Clear();
        Action<string> disposedOwnerHandler = WinFormsRandomizerHost.CreateDefaultDiagnosticMessageHandler(
            owner: fakeOwner,
            showOwnedMessage: (w, m) => ownedCalls.Add((w, m)),
            showOwnerlessMessage: ownerlessCalls.Add,
            isOwnerDisposed: _ => true);

        disposedOwnerHandler("Disposed owner warning");
        Assert.Empty(ownedCalls);
        Assert.Equal(["Disposed owner warning"], ownerlessCalls);
    }

    [Fact]
    public void MainFormAsyncLifecycleCoordinator_DisposeIsIdempotent()
    {
        var lifecycle = new MainFormAsyncLifecycleCoordinator();
        lifecycle.Dispose();
        lifecycle.Dispose();

        Assert.True(lifecycle.IsShutdownRequested);
        Assert.True(lifecycle.GetShutdownToken().IsCancellationRequested);
    }

    #endregion

    private static void WriteSyntheticScoobyHipWithoutHipb(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var staging = new Archive(
            Platform.GameCube,
            GameVersion.N100F,
            new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            "2004-05-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

        var layerIndex = staging.AddLayer(LayerType.Default);
        staging.AddNewAssetHost(
            AssetHost.FromEvilHop(
                new EvilHop.Assets.TimerAsset
                {
                    Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("SCOOBY_TIMER")),
                    Name = "SCOOBY_TIMER",
                    Seconds = 2.5f
                },
                GameVersion.N100F,
                Platform.GameCube),
            layerIndex);

        var records = staging.Hosts.Select(host => host.ToAssetRecord(GameVersion.N100F, Platform.GameCube)).ToList();
        var package = ArchiveService.GeneratePackage(
            Platform.GameCube,
            GameVersion.N100F,
            new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            "2004-05-01");

        var container = new ArchiveContainer(
            game: GameVersion.N100F,
            platform: Platform.GameCube,
            package: package,
            assets: records,
            layers:
            [
                new ArchiveLayerEntry
                {
                    Type = LayerType.Default,
                    AssetIds = records.Select(r => r.AssetID).ToList(),
                    DebugValue = -1
                }
            ],
            hipb: null);

        new EvilHopContainerAdapter().Save(container, path, includeHipb: false);
    }
}
