using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

public interface IArchiveIoProgressSession : IDisposable
{
    IProgress<OperationProgress> Progress { get; }
    event EventHandler CancelRequested;
    void Report(OperationProgress progress);
    void Close();
}

public sealed record ArchiveIoOutcome<T>(
    bool Executed,
    bool Canceled,
    T Result,
    Exception Error)
{
    public bool Succeeded => Executed && !Canceled && Error == null;
}

public sealed record ArchiveBatchItemResult<TItem, TResult>(
    TItem Item,
    bool Succeeded,
    bool Canceled,
    TResult Result,
    Exception Error);

public sealed class ArchiveIoCoordinator : IDisposable
{
    private readonly AsyncOperationRunner runner;
    private readonly bool ownsRunner;
    private readonly Action<bool> setUiInteractive;
    private readonly Func<string, bool, IArchiveIoProgressSession> createProgressSession;
    private readonly Func<bool> isExternalBusy;

    private int activeGate;
    private bool disposed;

    public ArchiveIoCoordinator(
        Action<bool> setUiInteractive = null,
        Func<string, bool, IArchiveIoProgressSession> createProgressSession = null,
        TimeSpan? progressThrottleInterval = null,
        Func<TimeSpan> clock = null,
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
            runner = new AsyncOperationRunner(progressThrottleInterval, clock);
            ownsRunner = true;
        }

        this.setUiInteractive = setUiInteractive;
        this.createProgressSession = createProgressSession;
        this.isExternalBusy = isExternalBusy;
    }

    public bool IsRunning => Volatile.Read(ref activeGate) != 0 || runner.IsRunning || (isExternalBusy?.Invoke() ?? false);

    public void Cancel()
    {
        runner.Cancel();
    }

    public Task CancelAndDrainAsync(CancellationToken cancellationToken = default) =>
        runner.CancelAndDrainAsync(cancellationToken);

    public Task<ArchiveIoOutcome<bool>> RunAsync(
        string title,
        Func<IProgress<OperationProgress>, CancellationToken, Task> work,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default)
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
            cancellationToken);
    }

    public async Task<ArchiveIoOutcome<T>> RunAsync<T>(
        string title,
        Func<IProgress<OperationProgress>, CancellationToken, Task<T>> work,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        if (IsUnavailable)
            return new ArchiveIoOutcome<T>(Executed: false, Canceled: false, Result: default, Error: null);

        if (runner.IsRunning || (isExternalBusy?.Invoke() ?? false) || Interlocked.CompareExchange(ref activeGate, 1, 0) != 0)
            return new ArchiveIoOutcome<T>(Executed: false, Canceled: false, Result: default, Error: null);

        IArchiveIoProgressSession progressSession = null;
        EventHandler cancelHandler = null;
        bool uiDisabled = false;

        try
        {
            if (IsUnavailable)
                return new ArchiveIoOutcome<T>(Executed: false, Canceled: false, Result: default, Error: null);

            setUiInteractive?.Invoke(false);
            uiDisabled = true;

            if (createProgressSession != null)
            {
                progressSession = createProgressSession(title ?? string.Empty, cancellable);
                if (progressSession != null)
                {
                    cancelHandler = (_, _) => runner.Cancel();
                    progressSession.CancelRequested += cancelHandler;
                    if (initialProgress != null)
                        progressSession.Report(initialProgress);
                }
            }

            if (IsUnavailable)
                return new ArchiveIoOutcome<T>(Executed: false, Canceled: false, Result: default, Error: null);

            T result = await runner.RunAsync(work, progressSession?.Progress, cancellationToken);
            return new ArchiveIoOutcome<T>(Executed: true, Canceled: false, Result: result, Error: null);
        }
        catch (ObjectDisposedException) when (IsUnavailable)
        {
            return new ArchiveIoOutcome<T>(Executed: false, Canceled: false, Result: default, Error: null);
        }
        catch (OperationCanceledException)
        {
            return new ArchiveIoOutcome<T>(Executed: true, Canceled: true, Result: default, Error: null);
        }
        catch (Exception ex)
        {
            return new ArchiveIoOutcome<T>(Executed: true, Canceled: false, Result: default, Error: ex);
        }
        finally
        {
            if (progressSession != null)
            {
                if (cancelHandler != null)
                    progressSession.CancelRequested -= cancelHandler;

                try
                {
                    progressSession.Close();
                }
                finally
                {
                    progressSession.Dispose();
                }
            }

            Volatile.Write(ref activeGate, 0);

            if (uiDisabled && !Volatile.Read(ref disposed))
                setUiInteractive?.Invoke(true);
        }
    }

    public async Task<ArchiveIoOutcome<IReadOnlyList<ArchiveBatchItemResult<TItem, TResult>>>> RunBatchAsync<TItem, TResult>(
        string title,
        IReadOnlyList<TItem> items,
        Func<TItem, int, int, IProgress<OperationProgress>, CancellationToken, Task<TResult>> itemWork,
        Action onBatchCompleted = null,
        bool cancellable = true,
        OperationProgress initialProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(itemWork);

        ArchiveIoOutcome<IReadOnlyList<ArchiveBatchItemResult<TItem, TResult>>> outcome = await RunAsync<IReadOnlyList<ArchiveBatchItemResult<TItem, TResult>>>(
            title,
            async (progress, ct) =>
            {
                var results = new List<ArchiveBatchItemResult<TItem, TResult>>(items.Count);

                for (int i = 0; i < items.Count; i++)
                {
                    if (ct.IsCancellationRequested)
                    {
                        results.Add(new ArchiveBatchItemResult<TItem, TResult>(
                            items[i], Succeeded: false, Canceled: true, Result: default, Error: null));
                        continue;
                    }

                    var item = items[i];
                    try
                    {
                        TResult itemResult = await itemWork(item, i, items.Count, progress, ct).ConfigureAwait(false);
                        results.Add(new ArchiveBatchItemResult<TItem, TResult>(
                            item, Succeeded: true, Canceled: false, Result: itemResult, Error: null));
                    }
                    catch (OperationCanceledException)
                    {
                        results.Add(new ArchiveBatchItemResult<TItem, TResult>(
                            item, Succeeded: false, Canceled: true, Result: default, Error: null));
                        throw;
                    }
                    catch (Exception ex)
                    {
                        results.Add(new ArchiveBatchItemResult<TItem, TResult>(
                            item, Succeeded: false, Canceled: false, Result: default, Error: ex));
                    }
                }

                return results;
            },
            cancellable,
            initialProgress,
            cancellationToken);

        if (outcome.Executed)
            onBatchCompleted?.Invoke();

        return outcome;
    }

    public static IProgressBar CreateProgressBarAdapter(
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken = default,
        string statusPrefix = null) =>
        new OperationProgressBarAdapter(progress, cancellationToken, statusPrefix);

    private bool IsUnavailable => Volatile.Read(ref disposed) || runner.IsDisposed;

    public void Dispose()
    {
        if (Volatile.Read(ref disposed))
            return;

        Volatile.Write(ref disposed, true);
        if (ownsRunner)
            runner.Dispose();
    }

    private sealed class OperationProgressBarAdapter(
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken,
        string statusPrefix) : IProgressBar
    {
        private int total;
        private int current;
        private int step = 1;

        public CancellationToken CancellationToken => cancellationToken;

        public void SetProgressBar(int min, int max, int step)
        {
            int safeMin = Math.Max(0, min);
            int safeMax = Math.Max(safeMin, max);
            total = Math.Max(1, safeMax - safeMin);
            current = 0;
            this.step = Math.Max(1, step);
            progress?.Report(OperationProgress.Create(0, total, statusPrefix ?? string.Empty));
        }

        public void PerformStep(string label = "")
        {
            current = Math.Min(total > 0 ? total : current + step, current + step);
            string status = string.IsNullOrEmpty(statusPrefix)
                ? label ?? string.Empty
                : string.IsNullOrEmpty(label)
                    ? statusPrefix
                    : $"{statusPrefix} {label}";

            if (total > 0)
                progress?.Report(OperationProgress.Create(current, total, status));
            else
                progress?.Report(OperationProgress.Indeterminate(status));
        }

        public void ReportProgress(OperationProgress value)
        {
            if (value != null)
                progress?.Report(value);
        }
    }
}
