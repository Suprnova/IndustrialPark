using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Other.Async;

public sealed class AsyncOperationRunner : IDisposable
{
    public static readonly TimeSpan DefaultProgressThrottleInterval = TimeSpan.FromMilliseconds(50);

    private readonly object stateLock = new();
    private readonly TimeSpan progressThrottleInterval;
    private readonly Func<TimeSpan> clock;

    private CancellationTokenSource activeCts;
    private TaskCompletionSource activeCompletion;
    private bool isRunning;
    private bool disposed;

    public AsyncOperationRunner(TimeSpan? progressThrottleInterval = null, Func<TimeSpan> clock = null)
    {
        this.progressThrottleInterval = progressThrottleInterval ?? DefaultProgressThrottleInterval;
        if (this.progressThrottleInterval < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(progressThrottleInterval), "Throttle interval cannot be negative.");

        this.clock = clock ?? (() => Stopwatch.GetElapsedTime(0));
    }

    public bool IsRunning
    {
        get
        {
            lock (stateLock)
                return isRunning;
        }
    }

    internal bool IsDisposed
    {
        get
        {
            lock (stateLock)
                return disposed;
        }
    }

    public bool HasActiveOperation
    {
        get
        {
            lock (stateLock)
                return activeCompletion != null && !activeCompletion.Task.IsCompleted;
        }
    }

    public Task RunAsync(
        Func<IProgress<OperationProgress>, CancellationToken, Task> work,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        return RunAsync<object>(async (p, ct) =>
        {
            await work(p, ct).ConfigureAwait(false);
            return null;
        }, progress, cancellationToken);
    }

    public async Task<T> RunAsync<T>(
        Func<IProgress<OperationProgress>, CancellationToken, Task<T>> work,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        CancellationTokenSource linkedCts;
        TaskCompletionSource completion;
        lock (stateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (isRunning)
                throw new InvalidOperationException("An async operation is already running.");

            isRunning = true;
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            activeCts = linkedCts;
            activeCompletion = completion;
        }

        var throttledProgress = progress != null
            ? new ThrottledProgress(progress, progressThrottleInterval, clock)
            : null;

        try
        {
            linkedCts.Token.ThrowIfCancellationRequested();

            IProgress<OperationProgress> effectiveProgress = (IProgress<OperationProgress>)throttledProgress ?? NullProgress.Instance;
            T result = await Task.Run(
                () => work(effectiveProgress, linkedCts.Token),
                linkedCts.Token).ConfigureAwait(false);

            throttledProgress?.FlushPending();
            return result;
        }
        finally
        {
            lock (stateLock)
            {
                if (ReferenceEquals(activeCts, linkedCts))
                    activeCts = null;
                if (ReferenceEquals(activeCompletion, completion))
                    activeCompletion = null;
                isRunning = false;
            }

            linkedCts.Dispose();
            completion.TrySetResult();
        }
    }

    public Task DrainAsync(CancellationToken cancellationToken = default)
    {
        Task pending;
        lock (stateLock)
        {
            pending = activeCompletion?.Task;
        }

        if (pending == null || pending.IsCompleted)
            return Task.CompletedTask;

        return cancellationToken.CanBeCanceled
            ? pending.WaitAsync(cancellationToken)
            : pending;
    }

    public Task CancelAndDrainAsync(CancellationToken cancellationToken = default)
    {
        CancellationTokenSource ctsToCancel;
        Task pending;
        lock (stateLock)
        {
            ctsToCancel = activeCts;
            pending = activeCompletion?.Task;
        }

        if (ctsToCancel != null)
        {
            try
            {
                ctsToCancel.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (pending == null || pending.IsCompleted)
            return Task.CompletedTask;

        return cancellationToken.CanBeCanceled
            ? pending.WaitAsync(cancellationToken)
            : pending;
    }

    public void Cancel()
    {
        CancellationTokenSource ctsToCancel;
        lock (stateLock)
        {
            ctsToCancel = activeCts;
        }

        if (ctsToCancel == null)
            return;

        try
        {
            ctsToCancel.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        CancellationTokenSource ctsToCancel;
        lock (stateLock)
        {
            if (disposed)
                return;

            disposed = true;
            ctsToCancel = activeCts;
        }

        if (ctsToCancel != null)
        {
            try
            {
                ctsToCancel.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private sealed class NullProgress : IProgress<OperationProgress>
    {
        public static readonly NullProgress Instance = new();
        public void Report(OperationProgress value) { }
    }

    private sealed class ThrottledProgress : IProgress<OperationProgress>
    {
        private readonly object gate = new();
        private readonly IProgress<OperationProgress> inner;
        private readonly TimeSpan interval;
        private readonly Func<TimeSpan> clock;

        private bool hasReported;
        private TimeSpan lastReportTime;
        private OperationProgress pendingReport;

        public ThrottledProgress(IProgress<OperationProgress> inner, TimeSpan interval, Func<TimeSpan> clock)
        {
            this.inner = inner;
            this.interval = interval;
            this.clock = clock;
        }

        public void Report(OperationProgress value)
        {
            if (value == null)
                return;

            bool shouldDeliver;
            lock (gate)
            {
                TimeSpan now = clock();
                bool isTerminal = !value.IsIndeterminate && value.Completed >= value.Total;

                if (!hasReported || interval <= TimeSpan.Zero || isTerminal || (now - lastReportTime) >= interval)
                {
                    hasReported = true;
                    lastReportTime = now;
                    pendingReport = null;
                    shouldDeliver = true;
                }
                else
                {
                    pendingReport = value;
                    shouldDeliver = false;
                }
            }

            if (shouldDeliver)
                inner.Report(value);
        }

        public void FlushPending()
        {
            OperationProgress toFlush;
            lock (gate)
            {
                toFlush = pendingReport;
                pendingReport = null;
                if (toFlush != null)
                {
                    hasReported = true;
                    lastReportTime = clock();
                }
            }

            if (toFlush != null)
                inner.Report(toFlush);
        }
    }
}
