using System;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Async;

public interface IProgressDialog : IDisposable
{
    event EventHandler CancelRequested;
    CancellationToken CancellationToken { get; }
    bool IsDisposed { get; }
    IProgress<OperationProgress> CreateProgress();
    void ReportProgress(OperationProgress progress);
    void Show();
    void Close();
}

public interface IProgressDialogFactory
{
    IProgressDialog Create(string title, bool cancellable);
}

public interface IAsyncProgressHost
{
    bool IsDisposed { get; }
    void SetEnabled(bool enabled);
}

public sealed record AsyncProgressResult<T>(
    bool Executed,
    bool Canceled,
    T Value,
    Exception Error)
{
    public bool Succeeded => Executed && !Canceled && Error == null;
}

public sealed class AsyncProgressCoordinator : IDisposable
{
    private readonly AsyncOperationRunner runner;
    private readonly bool ownsRunner;
    private readonly IAsyncProgressHost host;
    private readonly IProgressDialogFactory dialogFactory;
    private readonly Func<bool> isExternalBusy;

    private int activeGate;
    private bool disposed;

    public AsyncProgressCoordinator(
        IAsyncProgressHost host = null,
        IProgressDialogFactory dialogFactory = null,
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

        this.host = host;
        this.dialogFactory = dialogFactory;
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

    public Task CancelAndDrainAsync(CancellationToken cancellationToken = default) =>
        runner.CancelAndDrainAsync(cancellationToken);

    public Task<AsyncProgressResult<bool>> RunAsync(
        string title,
        Func<IProgress<OperationProgress>, CancellationToken, Task> work,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default,
        Action<OperationProgress> onProgress = null,
        Action onSuccess = null,
        Action<Exception> onError = null,
        Action onFinally = null)
    {
        ArgumentNullException.ThrowIfNull(work);

        return RunAsync(
            title,
            async (progress, ct) =>
            {
                await work(progress, ct).ConfigureAwait(false);
                return true;
            },
            cancellable,
            initialProgress,
            cancellationToken,
            onProgress,
            onSuccess != null ? _ => onSuccess() : null,
            onError,
            onFinally);
    }

    public async Task<AsyncProgressResult<T>> RunAsync<T>(
        string title,
        Func<IProgress<OperationProgress>, CancellationToken, Task<T>> work,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default,
        Action<OperationProgress> onProgress = null,
        Action<T> onSuccess = null,
        Action<Exception> onError = null,
        Action onFinally = null)
    {
        ArgumentNullException.ThrowIfNull(work);
        ObjectDisposedException.ThrowIf(disposed, this);

        if (host?.IsDisposed == true)
            return new AsyncProgressResult<T>(Executed: false, Canceled: false, Value: default, Error: null);

        if (!TryEnterGate())
            return new AsyncProgressResult<T>(Executed: false, Canceled: false, Value: default, Error: null);

        IProgressDialog dialog = null;
        EventHandler cancelHandler = null;
        CancellationTokenSource linkedCts = null;
        bool hostDisabled = false;

        try
        {
            if (host != null && !host.IsDisposed)
            {
                host.SetEnabled(false);
                hostDisabled = true;
            }

            IProgress<OperationProgress> baseProgress = null;
            CancellationToken effectiveToken = cancellationToken;

            if (dialogFactory != null)
            {
                dialog = dialogFactory.Create(title ?? string.Empty, cancellable);
                if (dialog != null)
                {
                    cancelHandler = (_, _) => runner.Cancel();
                    dialog.CancelRequested += cancelHandler;

                    if (initialProgress != null && !dialog.IsDisposed)
                        dialog.ReportProgress(initialProgress);

                    if (!dialog.IsDisposed)
                        dialog.Show();

                    baseProgress = dialog.CreateProgress();

                    if (dialog.CancellationToken.CanBeCanceled)
                    {
                        if (cancellationToken.CanBeCanceled)
                        {
                            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, dialog.CancellationToken);
                            effectiveToken = linkedCts.Token;
                        }
                        else
                        {
                            effectiveToken = dialog.CancellationToken;
                        }
                    }
                }
            }

            IProgress<OperationProgress> progress = CreateEffectiveProgress(baseProgress, dialog, onProgress);

            T result = await runner.RunAsync(work, progress, effectiveToken);

            if (host?.IsDisposed != true)
                onSuccess?.Invoke(result);

            return new AsyncProgressResult<T>(Executed: true, Canceled: false, Value: result, Error: null);
        }
        catch (OperationCanceledException)
        {
            return new AsyncProgressResult<T>(Executed: true, Canceled: true, Value: default, Error: null);
        }
        catch (Exception ex)
        {
            if (host?.IsDisposed != true)
                onError?.Invoke(ex);

            return new AsyncProgressResult<T>(Executed: true, Canceled: false, Value: default, Error: ex);
        }
        finally
        {
            linkedCts?.Dispose();

            if (dialog != null)
            {
                if (cancelHandler != null)
                    dialog.CancelRequested -= cancelHandler;

                try
                {
                    if (!dialog.IsDisposed)
                        dialog.Close();
                }
                finally
                {
                    dialog.Dispose();
                }
            }

            Volatile.Write(ref activeGate, 0);

            if (hostDisabled && host != null && !host.IsDisposed)
                host.SetEnabled(true);

            if (host?.IsDisposed != true)
                onFinally?.Invoke();
        }
    }

    private IProgress<OperationProgress> CreateEffectiveProgress(
        IProgress<OperationProgress> baseProgress,
        IProgressDialog dialog,
        Action<OperationProgress> onProgress)
    {
        if (onProgress == null)
            return baseProgress;

        void HandleReport(OperationProgress report)
        {
            if (report == null)
                return;

            if (dialog != null && !dialog.IsDisposed)
                baseProgress?.Report(report);

            if (host?.IsDisposed != true)
                onProgress(report);
        }

        return SynchronizationContext.Current != null
            ? new Progress<OperationProgress>(HandleReport)
            : new InlineProgress(HandleReport);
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

    private sealed class InlineProgress(Action<OperationProgress> handler) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => handler(value);
    }
}
