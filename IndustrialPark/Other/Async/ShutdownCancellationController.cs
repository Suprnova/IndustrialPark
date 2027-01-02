using System;
using System.Threading;

namespace IndustrialPark.Other.Async;

/// <summary>
/// Manages the shutdown <see cref="CancellationTokenSource"/> lifecycle with
/// disposal-safe token access and lock-free cancellation execution.
/// </summary>
public sealed class ShutdownCancellationController : IDisposable
{
    private readonly object syncRoot = new();
    private CancellationTokenSource shutdownCts = new();
    private bool cancelRequested;
    private bool disposed;

    public bool IsShutdownRequested
    {
        get
        {
            lock (syncRoot)
            {
                return disposed || cancelRequested || (shutdownCts?.IsCancellationRequested ?? true);
            }
        }
    }

    public bool IsDisposed
    {
        get
        {
            lock (syncRoot)
            {
                return disposed;
            }
        }
    }

    /// <summary>
    /// Returns the active shutdown token, or a pre-canceled token once disposal begins.
    /// Never throws <see cref="ObjectDisposedException"/>.
    /// </summary>
    public CancellationToken GetShutdownToken()
    {
        lock (syncRoot)
        {
            if (disposed || shutdownCts == null)
                return new CancellationToken(canceled: true);

            return shutdownCts.Token;
        }
    }

    /// <summary>
    /// Cancels the shutdown token outside internal locks so synchronous token callbacks
    /// cannot deadlock when reading coordinator state or marshaling to the UI thread.
    /// Safe to call multiple times or after disposal.
    /// </summary>
    public void Cancel()
    {
        CancellationTokenSource ctsToCancel;
        lock (syncRoot)
        {
            if (disposed || cancelRequested)
                return;

            cancelRequested = true;
            ctsToCancel = shutdownCts;
        }

        TryCancelOutsideLock(ctsToCancel);
    }

    /// <summary>
    /// Idempotently marks the controller disposed, cancels any active shutdown token
    /// outside internal locks, and disposes the underlying <see cref="CancellationTokenSource"/>.
    /// </summary>
    public void Dispose()
    {
        CancellationTokenSource ctsToDispose;
        lock (syncRoot)
        {
            if (disposed)
                return;

            disposed = true;
            cancelRequested = true;
            ctsToDispose = shutdownCts;
            shutdownCts = null;
        }

        if (ctsToDispose == null)
            return;

        try
        {
            TryCancelOutsideLock(ctsToDispose);
        }
        finally
        {
            ctsToDispose.Dispose();
        }
    }

    private static void TryCancelOutsideLock(CancellationTokenSource cts)
    {
        if (cts == null)
            return;

        try
        {
            if (!cts.IsCancellationRequested)
                cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
