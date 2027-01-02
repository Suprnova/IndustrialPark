using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class MainFormStartupTeardownCoordinatorTests
{
    [Fact]
    public void RunStartupWithRollback_RunsAllStartupStepsInOrderAndSkipsRollbackOnSuccess()
    {
        var executed = new List<string>();
        bool rollbackRan = false;

        MainFormStartupTeardownCoordinator.RunStartupWithRollback(
            startupSteps:
            [
                () => executed.Add("init-io"),
                () => executed.Add("start-timers"),
                () => executed.Add("create-renderer"),
                () => executed.Add("setup-toolbar")
            ],
            rollbackSteps:
            [
                () => rollbackRan = true
            ]);

        Assert.Equal(["init-io", "start-timers", "create-renderer", "setup-toolbar"], executed);
        Assert.False(rollbackRan);
    }

    [Fact]
    public void RunStartupWithRollback_EarlyStartupFailureTriggersRollbackInOrderAndRethrowsOriginalException()
    {
        var events = new List<string>();
        var expected = new InvalidOperationException("early startup boom");

        var actual = Assert.Throws<InvalidOperationException>(() =>
            MainFormStartupTeardownCoordinator.RunStartupWithRollback(
                startupSteps:
                [
                    () => events.Add("startup-1"),
                    () => throw expected,
                    () => events.Add("startup-3-unreachable")
                ],
                rollbackSteps:
                [
                    () => events.Add("rollback-1"),
                    () => events.Add("rollback-2"),
                    () => events.Add("rollback-3")
                ]));

        Assert.Same(expected, actual);
        Assert.Equal(["startup-1", "rollback-1", "rollback-2", "rollback-3"], events);
    }

    [Fact]
    public void RunStartupWithRollback_LateStartupFailureRollsBackPreviouslyCreatedResources()
    {
        var events = new List<string>();
        object activeRenderer = null;
        object globalRenderer = null;
        var expected = new UnauthorizedAccessException("cannot create user folder");

        var actual = Assert.Throws<UnauthorizedAccessException>(() =>
            MainFormStartupTeardownCoordinator.RunStartupWithRollback(
                startupSteps:
                [
                    () => events.Add("io-created"),
                    () =>
                    {
                        activeRenderer = new object();
                        globalRenderer = activeRenderer;
                        events.Add("renderer-assigned");
                    },
                    () => events.Add("subscriptions-wired"),
                    () => throw expected
                ],
                rollbackSteps:
                [
                    () =>
                    {
                        if (activeRenderer != null && ReferenceEquals(globalRenderer, activeRenderer))
                            globalRenderer = null;
                        events.Add("clear-global-renderer");
                    },
                    () => events.Add("cleanup-subscriptions-and-io"),
                    () => events.Add("dispose-renderer"),
                    () => events.Add("dispose-form")
                ]));

        Assert.Same(expected, actual);
        Assert.Null(globalRenderer);
        Assert.Equal(
            [
                "io-created",
                "renderer-assigned",
                "subscriptions-wired",
                "clear-global-renderer",
                "cleanup-subscriptions-and-io",
                "dispose-renderer",
                "dispose-form"
            ],
            events);
    }

    [Fact]
    public void RunStartupWithRollback_IsolatesSecondaryRollbackExceptionsAndPreservesOriginalException()
    {
        var events = new List<string>();
        var recordedRollbackErrors = new List<Exception>();
        var original = new InvalidOperationException("original startup failure");
        var secondary1 = new ObjectDisposedException("timer");
        var secondary2 = new ApplicationException("secondary teardown failure");

        var actual = Assert.Throws<InvalidOperationException>(() =>
            MainFormStartupTeardownCoordinator.RunStartupWithRollback(
                startup: () =>
                {
                    events.Add("startup");
                    throw original;
                },
                rollbackSteps:
                [
                    () =>
                    {
                        events.Add("rollback-1");
                        throw secondary1;
                    },
                    null,
                    () =>
                    {
                        events.Add("rollback-2");
                        throw secondary2;
                    },
                    () => events.Add("rollback-3")
                ],
                onRollbackError: ex =>
                {
                    recordedRollbackErrors.Add(ex);
                    if (ReferenceEquals(ex, secondary2))
                        throw new InvalidOperationException("error handler itself threw");
                }));

        Assert.Same(original, actual);
        Assert.Equal(["startup", "rollback-1", "rollback-2", "rollback-3"], events);
        Assert.Equal(2, recordedRollbackErrors.Count);
        Assert.Same(secondary1, recordedRollbackErrors[0]);
        Assert.Same(secondary2, recordedRollbackErrors[1]);
    }

    [Fact]
    public void RunTeardown_HandlesNullListNullStepsAndIsolatesStepExceptions()
    {
        MainFormStartupTeardownCoordinator.RunTeardown(null);

        var executed = new List<string>();
        var errors = new List<Exception>();
        var failure = new InvalidOperationException("step failed");

        MainFormStartupTeardownCoordinator.RunTeardown(
            [
                null,
                () => executed.Add("step-1"),
                () => throw failure,
                () => executed.Add("step-3")
            ],
            onStepError: errors.Add);

        Assert.Equal(["step-1", "step-3"], executed);
        Assert.Single(errors);
        Assert.Same(failure, errors[0]);
    }

    [Fact]
    public async Task RunTeardown_IsIdempotentAcrossRepeatedCallsAndCancelsAndDisposesArchiveIoCoordinator()
    {
        using var ioCoordinator = new ArchiveIoCoordinator(
            setUiInteractive: _ => { },
            createProgressSession: (_, _) => null);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        CancellationToken testToken = TestContext.Current.CancellationToken;
        Task<ArchiveIoOutcome<bool>> activeOperation = ioCoordinator.RunAsync(
            "Startup I/O",
            async (_, ct) =>
            {
                entered.SetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                }
                catch (OperationCanceledException)
                {
                    canceled.TrySetResult();
                    throw;
                }
            },
            cancellationToken: testToken);

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), testToken);
        Assert.True(ioCoordinator.IsRunning);

        int timerStops = 0;
        Action[] teardownSteps =
        [
            () => timerStops++,
            () => ioCoordinator.Cancel(),
            () => ioCoordinator.Dispose()
        ];

        var teardownErrors = new List<Exception>();
        MainFormStartupTeardownCoordinator.RunTeardown(teardownSteps, onStepError: teardownErrors.Add);
        MainFormStartupTeardownCoordinator.RunTeardown(teardownSteps, onStepError: teardownErrors.Add);
        MainFormStartupTeardownCoordinator.RunTeardown(teardownSteps, onStepError: teardownErrors.Add);

        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5), testToken);
        ArchiveIoOutcome<bool> activeOutcome = await activeOperation.WaitAsync(TimeSpan.FromSeconds(5), testToken);

        Assert.Empty(teardownErrors);
        Assert.Equal(3, timerStops);
        Assert.True(activeOutcome.Canceled);
        Assert.False(ioCoordinator.IsRunning);

        ArchiveIoOutcome<bool> afterDispose = await ioCoordinator.RunAsync(
            "After teardown",
            (_, _) => Task.CompletedTask,
            cancellationToken: testToken);
        Assert.False(afterDispose.Executed);
        Assert.False(afterDispose.Succeeded);
        Assert.False(afterDispose.Canceled);
        Assert.Null(afterDispose.Error);
    }
}
