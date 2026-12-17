using IndustrialPark.Async;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors;

public interface IAsyncProgressBar : IProgressBar, IDisposable
{
    event EventHandler CancelRequested;
    IProgress<OperationProgress> CreateProgress();
    void Show();
    void Close();
}

public sealed record AsyncOperationOutcome<T>(
    bool Executed,
    bool Canceled,
    T Result,
    Exception Error)
{
    public bool Succeeded => Executed && !Canceled && Error == null;
}

public sealed class AsyncProgressOperationHost : IDisposable
{
    private readonly AsyncOperationRunner runner;
    private readonly bool ownsRunner;
    private readonly Action<bool> setUiEnabled;
    private readonly Func<string, bool, IAsyncProgressBar> createProgressBar;
    private readonly Func<bool> isExternalBusy;

    private int activeGate;
    private bool disposed;

    public AsyncProgressOperationHost(
        Action<bool> setUiEnabled = null,
        Func<string, bool, IAsyncProgressBar> createProgressBar = null,
        AsyncOperationRunner sharedRunner = null,
        Func<bool> isExternalBusy = null)
    {
        if (sharedRunner != null)
        {
            runner = sharedRunner;
            ownsRunner = false;
        }
        else
        {
            runner = new AsyncOperationRunner();
            ownsRunner = true;
        }

        this.setUiEnabled = setUiEnabled;
        this.createProgressBar = createProgressBar;
        this.isExternalBusy = isExternalBusy;
    }

    public bool IsRunning =>
        Volatile.Read(ref activeGate) != 0 ||
        runner.IsRunning ||
        (isExternalBusy?.Invoke() ?? false);

    public void Cancel()
    {
        runner.Cancel();
    }

    public Task<AsyncOperationOutcome<bool>> RunGuardedAsync(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        return RunGuardedAsync(async () =>
        {
            await work();
            return true;
        });
    }

    public async Task<AsyncOperationOutcome<T>> RunGuardedAsync<T>(Func<Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        ObjectDisposedException.ThrowIf(disposed, this);

        if (!TryEnterGate())
            return new AsyncOperationOutcome<T>(Executed: false, Canceled: false, Result: default, Error: null);

        bool uiDisabled = false;
        try
        {
            setUiEnabled?.Invoke(false);
            uiDisabled = true;

            T result = await work();
            return new AsyncOperationOutcome<T>(Executed: true, Canceled: false, Result: result, Error: null);
        }
        catch (OperationCanceledException)
        {
            return new AsyncOperationOutcome<T>(Executed: true, Canceled: true, Result: default, Error: null);
        }
        catch (Exception ex)
        {
            return new AsyncOperationOutcome<T>(Executed: true, Canceled: false, Result: default, Error: ex);
        }
        finally
        {
            Volatile.Write(ref activeGate, 0);
            if (uiDisabled)
                setUiEnabled?.Invoke(true);
        }
    }

    public Task<AsyncOperationOutcome<bool>> RunWithProgressAsync(
        string title,
        Func<IProgress<OperationProgress>, CancellationToken, Task> work,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        return RunWithProgressAsync(
            title,
            async (progress, ct) =>
            {
                await work(progress, ct).ConfigureAwait(false);
                return true;
            },
            cancellable,
            initialProgress,
            cancellationToken);
    }

    public async Task<AsyncOperationOutcome<T>> RunWithProgressAsync<T>(
        string title,
        Func<IProgress<OperationProgress>, CancellationToken, Task<T>> work,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        ObjectDisposedException.ThrowIf(disposed, this);

        if (!TryEnterGate())
            return new AsyncOperationOutcome<T>(Executed: false, Canceled: false, Result: default, Error: null);

        IAsyncProgressBar progressBar = null;
        EventHandler cancelHandler = null;
        bool uiDisabled = false;

        try
        {
            setUiEnabled?.Invoke(false);
            uiDisabled = true;

            IProgress<OperationProgress> progress = null;
            if (createProgressBar != null)
            {
                progressBar = createProgressBar(title ?? string.Empty, cancellable);
                if (progressBar != null)
                {
                    cancelHandler = (_, _) => runner.Cancel();
                    progressBar.CancelRequested += cancelHandler;

                    if (initialProgress != null)
                        progressBar.ReportProgress(initialProgress);

                    progressBar.Show();
                    progress = progressBar.CreateProgress();
                }
            }

            T result = await runner.RunAsync(work, progress, cancellationToken);
            return new AsyncOperationOutcome<T>(Executed: true, Canceled: false, Result: result, Error: null);
        }
        catch (OperationCanceledException)
        {
            return new AsyncOperationOutcome<T>(Executed: true, Canceled: true, Result: default, Error: null);
        }
        catch (Exception ex)
        {
            return new AsyncOperationOutcome<T>(Executed: true, Canceled: false, Result: default, Error: ex);
        }
        finally
        {
            if (progressBar != null)
            {
                if (cancelHandler != null)
                    progressBar.CancelRequested -= cancelHandler;
                progressBar.Close();
                progressBar.Dispose();
            }

            Volatile.Write(ref activeGate, 0);

            if (uiDisabled)
                setUiEnabled?.Invoke(true);
        }
    }

    private bool TryEnterGate()
    {
        if (runner.IsRunning || (isExternalBusy?.Invoke() ?? false))
            return false;

        return Interlocked.CompareExchange(ref activeGate, 1, 0) == 0;
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        if (ownsRunner)
            runner.Dispose();
    }
}
