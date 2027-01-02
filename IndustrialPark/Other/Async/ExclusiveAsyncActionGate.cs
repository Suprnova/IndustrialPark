using System;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.Other.Async;

/// <summary>
/// Lock-free exclusive async action gate that rejects overlapping calls, enforces
/// shutdown/closing/disposal guards, and suppresses expected cancellation or disposal exceptions.
/// </summary>
public sealed class ExclusiveAsyncActionGate
{
    private readonly Func<bool> isShutdownRequested;
    private readonly Func<bool> isClosingOrSaving;
    private readonly Func<CancellationToken> getShutdownToken;
    private int state;

    public ExclusiveAsyncActionGate(
        Func<bool> isShutdownRequested,
        Func<bool> isClosingOrSaving,
        Func<CancellationToken> getShutdownToken)
    {
        this.isShutdownRequested = isShutdownRequested ?? throw new ArgumentNullException(nameof(isShutdownRequested));
        this.isClosingOrSaving = isClosingOrSaving ?? throw new ArgumentNullException(nameof(isClosingOrSaving));
        this.getShutdownToken = getShutdownToken ?? throw new ArgumentNullException(nameof(getShutdownToken));
    }

    public bool IsRunning => Volatile.Read(ref state) != 0;

    public async Task<WorkspaceActionStatus> RunGuardedAsync(
        Func<CancellationToken, Task> action,
        Func<bool> isUiDisposed = null,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (isShutdownRequested() || isClosingOrSaving() || isUiDisposed?.Invoke() == true)
            return WorkspaceActionStatus.RejectedShuttingDown;

        if (Interlocked.CompareExchange(ref state, 1, 0) != 0)
            return WorkspaceActionStatus.RejectedBusy;

        try
        {
            if (isShutdownRequested() || isClosingOrSaving() || isUiDisposed?.Invoke() == true)
                return WorkspaceActionStatus.RejectedShuttingDown;

            CancellationToken token = getShutdownToken();
            await action(token);
            return WorkspaceActionStatus.Completed;
        }
        catch (OperationCanceledException)
        {
            return WorkspaceActionStatus.Canceled;
        }
        catch (ObjectDisposedException)
        {
            return WorkspaceActionStatus.Disposed;
        }
        catch (Exception ex)
        {
            if (!isShutdownRequested() && isUiDisposed?.Invoke() != true)
                onError?.Invoke(ex);

            return WorkspaceActionStatus.Failed;
        }
        finally
        {
            Volatile.Write(ref state, 0);
        }
    }
}
