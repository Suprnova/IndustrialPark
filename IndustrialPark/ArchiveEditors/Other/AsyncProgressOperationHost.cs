using IndustrialPark.Other.Async;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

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
    private readonly Func<bool> isExternalBusy;
    private readonly Action<string, Exception> onError;
    private readonly AsyncProgressCoordinator coordinator;

    private readonly object guardedOperationGate = new();
    private int activeGate;
    private TaskCompletionSource activeGuardedOperationTcs;
    private CancellationTokenSource activeGuardedOperationCts;
    private bool disposed;

    public AsyncProgressOperationHost(
        Action<bool> setUiEnabled = null,
        Func<string, bool, IAsyncProgressBar> createProgressBar = null,
        AsyncOperationRunner sharedRunner = null,
        Func<bool> isExternalBusy = null,
        Action<string, Exception> onError = null)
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
        this.isExternalBusy = isExternalBusy;
        this.onError = onError;
        coordinator = new AsyncProgressCoordinator(
            host: setUiEnabled != null
                ? new CallbackProgressHost(setUiEnabled, () => Volatile.Read(ref disposed) || (coordinator?.IsDisposed ?? false))
                : null,
            dialogFactory: createProgressBar != null ? new ProgressBarDialogFactoryAdapter(createProgressBar) : null,
            sharedRunner: runner,
            isExternalBusy: () => Volatile.Read(ref activeGate) != 0 || (this.isExternalBusy?.Invoke() ?? false));
    }

    public bool HasActiveGuardedOperation => Volatile.Read(ref activeGate) != 0;

    public bool IsRunning =>
        HasActiveGuardedOperation ||
        coordinator.IsRunning;

    public void Cancel()
    {
        CancelActiveGuardedOperation();
        coordinator.Cancel();
    }

    public async Task CancelAndDrainAsync(CancellationToken cancellationToken = default)
    {
        CancelActiveGuardedOperation();
        Task coordinatorDrain = coordinator.CancelAndDrainAsync(cancellationToken);
        Task guardedTask;
        lock (guardedOperationGate)
        {
            guardedTask = activeGuardedOperationTcs?.Task;
        }

        await coordinatorDrain.ConfigureAwait(false);
        if (guardedTask != null && !guardedTask.IsCompleted)
        {
            if (cancellationToken.CanBeCanceled)
                await guardedTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            else
                await guardedTask.ConfigureAwait(false);
        }
    }

    public Task<AsyncOperationOutcome<bool>> RunGuardedAsync(
        Func<Task> work,
        string operationName = null,
        bool reportError = true)
    {
        ArgumentNullException.ThrowIfNull(work);

        return RunGuardedAsync(_ => work(), operationName, reportError);
    }

    public Task<AsyncOperationOutcome<bool>> RunGuardedAsync(
        Func<CancellationToken, Task> work,
        string operationName = null,
        bool reportError = true)
    {
        ArgumentNullException.ThrowIfNull(work);

        return RunGuardedAsync(async ct =>
        {
            await work(ct);
            return true;
        }, operationName, reportError);
    }

    public Task<AsyncOperationOutcome<T>> RunGuardedAsync<T>(
        Func<Task<T>> work,
        string operationName = null,
        bool reportError = true)
    {
        ArgumentNullException.ThrowIfNull(work);

        return RunGuardedAsync(_ => work(), operationName, reportError);
    }

    public async Task<AsyncOperationOutcome<T>> RunGuardedAsync<T>(
        Func<CancellationToken, Task<T>> work,
        string operationName = null,
        bool reportError = true)
    {
        ArgumentNullException.ThrowIfNull(work);

        if (IsUnavailable)
            return new AsyncOperationOutcome<T>(Executed: false, Canceled: false, Result: default, Error: null);

        if (!TryEnterGate(out TaskCompletionSource completionSource, out CancellationTokenSource operationCts))
            return new AsyncOperationOutcome<T>(Executed: false, Canceled: false, Result: default, Error: null);

        bool uiDisabled = false;
        AsyncOperationOutcome<T> outcome;
        try
        {
            if (IsUnavailable)
                return new AsyncOperationOutcome<T>(Executed: false, Canceled: false, Result: default, Error: null);

            setUiEnabled?.Invoke(false);
            uiDisabled = true;

            T result = await work(operationCts.Token);
            outcome = new AsyncOperationOutcome<T>(Executed: true, Canceled: false, Result: result, Error: null);
        }
        catch (ObjectDisposedException) when (IsUnavailable)
        {
            return new AsyncOperationOutcome<T>(Executed: false, Canceled: false, Result: default, Error: null);
        }
        catch (OperationCanceledException)
        {
            outcome = new AsyncOperationOutcome<T>(Executed: true, Canceled: true, Result: default, Error: null);
        }
        catch (Exception ex)
        {
            outcome = new AsyncOperationOutcome<T>(Executed: true, Canceled: false, Result: default, Error: ex);
        }
        finally
        {
            lock (guardedOperationGate)
            {
                Volatile.Write(ref activeGate, 0);
                if (ReferenceEquals(activeGuardedOperationTcs, completionSource))
                    activeGuardedOperationTcs = null;
                if (ReferenceEquals(activeGuardedOperationCts, operationCts))
                    activeGuardedOperationCts = null;
            }

            operationCts.Dispose();

            if (uiDisabled && !Volatile.Read(ref disposed) && !coordinator.IsDisposed)
                setUiEnabled?.Invoke(true);

            completionSource.TrySetResult();
        }

        if (reportError && outcome.Error != null)
            ReportError(operationName, outcome.Error);

        return outcome;
    }

    public Task<AsyncOperationOutcome<bool>> RunWithProgressAsync(
        string title,
        Func<IProgress<OperationProgress>, CancellationToken, Task> work,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default,
        bool reportError = false)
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
            cancellationToken,
            reportError);
    }

    public async Task<AsyncOperationOutcome<T>> RunWithProgressAsync<T>(
        string title,
        Func<IProgress<OperationProgress>, CancellationToken, Task<T>> work,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default,
        bool reportError = false)
    {
        ArgumentNullException.ThrowIfNull(work);

        if (IsUnavailable)
            return new AsyncOperationOutcome<T>(Executed: false, Canceled: false, Result: default, Error: null);

        AsyncProgressResult<T> result = await coordinator.RunAsync(
            title,
            work,
            cancellable,
            initialProgress,
            cancellationToken);

        var outcome = new AsyncOperationOutcome<T>(
            Executed: result.Executed,
            Canceled: result.Canceled,
            Result: result.Value,
            Error: result.Error);

        if (reportError && outcome.Error != null)
            ReportError(title, outcome.Error);

        return outcome;
    }

    public void ReportError(string operationName, Exception error)
    {
        if (error == null || onError == null || IsUnavailable)
            return;

        onError(operationName, error);
    }

    private bool IsUnavailable => Volatile.Read(ref disposed) || coordinator.IsDisposed || runner.IsDisposed;

    private bool TryEnterGate(out TaskCompletionSource completionSource, out CancellationTokenSource operationCts)
    {
        if (coordinator.IsRunning)
        {
            completionSource = null;
            operationCts = null;
            return false;
        }

        lock (guardedOperationGate)
        {
            if (activeGate != 0 || IsUnavailable)
            {
                completionSource = null;
                operationCts = null;
                return false;
            }

            completionSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            operationCts = new CancellationTokenSource();
            activeGuardedOperationTcs = completionSource;
            activeGuardedOperationCts = operationCts;
            Volatile.Write(ref activeGate, 1);
            return true;
        }
    }

    private void CancelActiveGuardedOperation()
    {
        CancellationTokenSource cts;
        lock (guardedOperationGate)
        {
            cts = activeGuardedOperationCts;
        }

        if (cts == null)
            return;

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Guarded operation already completed and disposed its token source.
        }
    }

    public void Dispose()
    {
        if (Volatile.Read(ref disposed))
            return;

        Volatile.Write(ref disposed, true);
        CancelActiveGuardedOperation();
        coordinator.Dispose();
        if (ownsRunner)
            runner.Dispose();
    }

    private sealed class CallbackProgressHost(Action<bool> setUiEnabled, Func<bool> isDisposed) : IAsyncProgressHost
    {
        public bool IsDisposed => isDisposed();

        public void SetEnabled(bool enabled)
        {
            if (!IsDisposed)
                setUiEnabled(enabled);
        }
    }

    private sealed class ProgressBarDialogFactoryAdapter(Func<string, bool, IAsyncProgressBar> createProgressBar) : IProgressDialogFactory
    {
        public IProgressDialog Create(string title, bool cancellable)
        {
            IAsyncProgressBar bar = createProgressBar(title, cancellable);
            return bar != null ? new ProgressBarDialogAdapter(bar) : null;
        }
    }

    private sealed class ProgressBarDialogAdapter(IAsyncProgressBar bar) : IProgressDialog
    {
        public event EventHandler CancelRequested
        {
            add => bar.CancelRequested += value;
            remove => bar.CancelRequested -= value;
        }

        public CancellationToken CancellationToken => bar.CancellationToken;
        public bool IsDisposed => false;
        public IProgress<OperationProgress> CreateProgress() => bar.CreateProgress();
        public void ReportProgress(OperationProgress progress) => bar.ReportProgress(progress);
        public void Show() => bar.Show();
        public void Close() => bar.Close();
        public void Dispose() => bar.Dispose();
    }
}
