using System;
using System.IO;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.Other.Async;

/// <summary>
/// Stages a downloaded update release file until form close and cleans up replaced,
/// canceled, failed-launch, or unconsumed files outside internal locks.
/// </summary>
public sealed class PendingUpdateStager : IPendingUpdateLifecycle, IDisposable
{
    private readonly object syncRoot = new();
    private readonly Action<string> deleteFile;
    private readonly Func<bool> isShutdownRequested;
    private readonly Func<ShutdownState> getState;
    private string pendingUpdateReleasePath;
    private bool disposed;

    public PendingUpdateStager(
        Action<string> deleteFile = null,
        Func<bool> isShutdownRequested = null,
        Func<ShutdownState> getState = null)
    {
        this.deleteFile = deleteFile;
        this.isShutdownRequested = isShutdownRequested;
        this.getState = getState;
    }

    public bool IsShutdownRequested
    {
        get
        {
            if (IsDisposed)
                return true;

            return isShutdownRequested?.Invoke() == true;
        }
    }

    public ShutdownState State
    {
        get
        {
            if (getState != null)
                return getState();

            return IsDisposed ? ShutdownState.Closing : ShutdownState.Idle;
        }
    }

    public string PendingUpdateReleasePath
    {
        get
        {
            lock (syncRoot)
            {
                return pendingUpdateReleasePath;
            }
        }
    }

    private bool IsDisposed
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
    /// Stages a downloaded update release file to be launched when the form closes.
    /// Deletes the provided file immediately if already disposed or closing, or deletes
    /// any previously staged file replaced by a different path.
    /// </summary>
    public void StagePendingUpdate(string releasePath)
    {
        if (string.IsNullOrWhiteSpace(releasePath))
            throw new ArgumentException("Release path must not be null or whitespace.", nameof(releasePath));

        bool isClosing = getState?.Invoke() == ShutdownState.Closing;
        string fileToDelete = null;

        lock (syncRoot)
        {
            if (disposed || isClosing)
            {
                fileToDelete = releasePath;
            }
            else
            {
                if (!string.IsNullOrEmpty(pendingUpdateReleasePath) &&
                    !string.Equals(pendingUpdateReleasePath, releasePath, StringComparison.OrdinalIgnoreCase))
                {
                    fileToDelete = pendingUpdateReleasePath;
                }

                pendingUpdateReleasePath = releasePath;
            }
        }

        TryDeleteFile(fileToDelete, deleteFile);
    }

    /// <summary>
    /// Clears any staged pending update release path and safely deletes the temporary file outside locks.
    /// </summary>
    public void CancelPendingUpdate()
    {
        string releasePath;
        lock (syncRoot)
        {
            releasePath = pendingUpdateReleasePath;
            pendingUpdateReleasePath = null;
        }

        TryDeleteFile(releasePath, deleteFile);
    }

    /// <summary>
    /// Consumes any staged pending update release path and launches the updater installer.
    /// Safe to call multiple times; launches at most once per staged update and cleans up
    /// the staged file if <paramref name="launchUpdater"/> throws.
    /// </summary>
    public bool TryLaunchPendingUpdate(Action<string> launchUpdater, Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(launchUpdater);

        string releasePath;
        lock (syncRoot)
        {
            releasePath = pendingUpdateReleasePath;
            pendingUpdateReleasePath = null;
        }

        if (string.IsNullOrEmpty(releasePath))
            return false;

        try
        {
            launchUpdater(releasePath);
            return true;
        }
        catch (Exception ex)
        {
            TryDeleteFile(releasePath, deleteFile);
            onError?.Invoke(ex);
            return false;
        }
    }

    /// <summary>
    /// Marks the stager disposed and deletes any unconsumed staged release file outside locks.
    /// </summary>
    public void Dispose()
    {
        string releasePath;
        lock (syncRoot)
        {
            if (disposed)
                return;

            disposed = true;
            releasePath = pendingUpdateReleasePath;
            pendingUpdateReleasePath = null;
        }

        TryDeleteFile(releasePath, deleteFile);
    }

    /// <summary>
    /// Safely deletes a temporary release file, swallowing expected I/O and access exceptions.
    /// </summary>
    public static bool TryDeleteFile(string path, Action<string> deleteAction = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            return true;

        try
        {
            if (deleteAction != null)
            {
                deleteAction(path);
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
