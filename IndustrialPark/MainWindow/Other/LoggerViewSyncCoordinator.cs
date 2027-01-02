using System;
using IndustrialPark.Other;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// WinForms-free coordinator that tracks log window visibility, synced line position,
/// reset/clear state, and coalesced UI flush scheduling.
/// </summary>
internal sealed class LoggerViewSyncCoordinator
{
    private readonly object syncRoot = new object();
    private bool isVisible;
    private int syncedLineCount;
    private long syncedGeneration;
    private bool requiresReset;
    private bool flushScheduled;
    private bool pendingShow;

    internal bool IsVisible
    {
        get
        {
            lock (syncRoot)
                return isVisible;
        }
    }

    internal int SyncedLineCount
    {
        get
        {
            lock (syncRoot)
                return syncedLineCount;
        }
    }

    internal bool RequiresReset
    {
        get
        {
            lock (syncRoot)
                return requiresReset;
        }
    }

    internal bool SetVisible(bool visible)
    {
        lock (syncRoot)
        {
            bool changed = isVisible != visible;
            isVisible = visible;
            return changed;
        }
    }

    /// <summary>
    /// Records that a log entry was added. Returns true if the caller should schedule a UI flush.
    /// Returns false when hidden and non-important, or when a flush is already scheduled (coalesced).
    /// </summary>
    internal bool NotifyEntryLogged(bool important)
    {
        lock (syncRoot)
        {
            if (important)
                pendingShow = true;

            if ((!isVisible && !pendingShow) || flushScheduled)
                return false;

            flushScheduled = true;
            return true;
        }
    }

    /// <summary>
    /// Records that the logger was cleared. Returns true if the caller should schedule a UI flush.
    /// </summary>
    internal bool NotifyCleared()
    {
        lock (syncRoot)
        {
            requiresReset = true;
            syncedLineCount = 0;

            if (!isVisible || flushScheduled)
                return false;

            flushScheduled = true;
            return true;
        }
    }

    /// <summary>
    /// Resets the scheduled flush flag when UI marshaling could not be enqueued
    /// (for example, before handle creation or after control disposal).
    /// </summary>
    internal void CancelScheduledFlush()
    {
        lock (syncRoot)
        {
            flushScheduled = false;
        }
    }

    /// <summary>
    /// Synchronizes unsynced log entries into the view callbacks. Intended to be invoked on the UI thread.
    /// Returns true if text was updated or the window was requested to show.
    /// </summary>
    internal bool Flush(
        Logger logger,
        Action<string> replaceText,
        Action<string> appendText,
        Action showWindow = null)
    {
        if (logger == null)
            return false;

        int currentSyncedLineCount;
        long currentSyncedGeneration;
        bool forceReset;
        bool shouldShow;

        lock (syncRoot)
        {
            flushScheduled = false;
            shouldShow = pendingShow;
            pendingShow = false;
            if (!isVisible && !shouldShow)
                return false;

            currentSyncedLineCount = syncedLineCount;
            currentSyncedGeneration = syncedGeneration;
            forceReset = requiresReset;
        }

        string delta = logger.GetDelta(
            currentSyncedLineCount,
            currentSyncedGeneration,
            out int newLineCount,
            out long newGeneration,
            out bool requiresReplace);

        if (forceReset)
        {
            requiresReplace = true;
            if (currentSyncedLineCount > 0 && currentSyncedGeneration == newGeneration)
                delta = logger.Get();
        }

        lock (syncRoot)
        {
            syncedLineCount = newLineCount;
            syncedGeneration = newGeneration;
            if (forceReset && !flushScheduled)
                requiresReset = false;
        }

        bool updated = false;
        if (requiresReplace)
        {
            replaceText?.Invoke(delta);
            updated = true;
        }
        else if (delta.Length > 0)
        {
            appendText?.Invoke(delta);
            updated = true;
        }

        if (shouldShow)
        {
            showWindow?.Invoke();
            updated = true;
        }

        return updated;
    }
}
