using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.MainWindow.Other;

internal enum GameLaunchStatus
{
    Launched,
    RejectedBusy,
    RejectedShuttingDown,
    MissingStageTarget,
    Canceled,
    Failed,
}

/// <summary>
/// Headless coordinator for stage launch target capture and re-entrancy-guarded game launches.
/// </summary>
internal sealed class GameLaunchCoordinator
{
    private int isLaunching;

    public bool IsLaunching => Volatile.Read(ref isLaunching) != 0;

    internal static StageLaunchTarget? TryCaptureLaunchableStageTarget<TEditor>(
        IEnumerable<TEditor> editors,
        Func<TEditor, string> getLevelName,
        Func<TEditor, StageLaunchTarget?> createTarget)
    {
        ArgumentNullException.ThrowIfNull(getLevelName);
        ArgumentNullException.ThrowIfNull(createTarget);

        if (editors == null)
            return null;

        foreach (TEditor editor in editors)
        {
            if (editor == null)
                continue;

            if (MainFormWorkspaceCoordinator.IsLaunchableStageLevelName(getLevelName(editor)))
                return createTarget(editor);
        }

        return null;
    }

    internal async Task<GameLaunchStatus> LaunchAsync(
        StageLaunchTarget target,
        Func<StageLaunchTarget, CancellationToken, Task> runGameAsync,
        Func<bool> isBlockedOrShuttingDown,
        Action<Exception> onError = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runGameAsync);

        if (isBlockedOrShuttingDown?.Invoke() == true)
            return GameLaunchStatus.RejectedShuttingDown;

        if (Interlocked.CompareExchange(ref isLaunching, 1, 0) != 0)
            return GameLaunchStatus.RejectedBusy;

        try
        {
            await runGameAsync(target, cancellationToken);
            return GameLaunchStatus.Launched;
        }
        catch (OperationCanceledException)
        {
            return GameLaunchStatus.Canceled;
        }
        catch (Exception ex)
        {
            if (isBlockedOrShuttingDown?.Invoke() != true)
                onError?.Invoke(ex);
            return GameLaunchStatus.Failed;
        }
        finally
        {
            Volatile.Write(ref isLaunching, 0);
        }
    }

    internal Task<GameLaunchStatus> TryLaunchFromTargetAsync(
        Func<StageLaunchTarget?> captureTarget,
        Func<StageLaunchTarget, CancellationToken, Task> runGameAsync,
        Func<bool> isBlockedOrShuttingDown,
        Action onNoStageFound = null,
        Action<Exception> onError = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(captureTarget);
        ArgumentNullException.ThrowIfNull(runGameAsync);

        if (IsLaunching)
            return Task.FromResult(GameLaunchStatus.RejectedBusy);

        if (isBlockedOrShuttingDown?.Invoke() == true)
            return Task.FromResult(GameLaunchStatus.RejectedShuttingDown);

        StageLaunchTarget? target = captureTarget();
        if (!target.HasValue)
        {
            onNoStageFound?.Invoke();
            return Task.FromResult(GameLaunchStatus.MissingStageTarget);
        }

        return LaunchAsync(target.Value, runGameAsync, isBlockedOrShuttingDown, onError, cancellationToken);
    }
}
