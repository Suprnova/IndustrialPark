using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Other.Updating
{
    /// <summary>
    /// Coordinates Updater.exe process execution, thread-safe update check timestamp
    /// and pending release path state, temp release cleanup, and exit-code gating.
    /// </summary>
    internal sealed class AppUpdateProcessCoordinator
    {
        private const int ExitCodeUpdateReady = 0;
        private const int ExitCodeAlreadyUpToDate = 1;
        private const int ExitCodeUserDeclined = 2;

        internal static AppUpdateProcessCoordinator Default { get; } = new();

        private long lastCheckedForUpdateBinary = DateTime.MinValue.ToBinary();
        private string pendingReleasePath;

        internal DateTime LastCheckedForUpdate
        {
            get => DateTime.FromBinary(Interlocked.Read(ref lastCheckedForUpdateBinary));
            set => Interlocked.Exchange(ref lastCheckedForUpdateBinary, value.ToBinary());
        }

        internal string PendingReleasePath => Volatile.Read(ref pendingReleasePath);

        internal string TakePendingReleasePath() => Interlocked.Exchange(ref pendingReleasePath, null);

        internal sealed class ProcessUpdaterHandle(Process process) : AutomaticUpdater.IUpdaterProcessHandle
        {
            public int ExitCode => process.ExitCode;
            public bool HasExited => process.HasExited;
            public Task WaitForExitAsync(CancellationToken cancellationToken) => process.WaitForExitAsync(cancellationToken);
            public void Kill(bool entireProcessTree) => process.Kill(entireProcessTree);
            public void Dispose() => process.Dispose();
        }

        internal static void TryTerminateUpdaterProcess(AutomaticUpdater.IUpdaterProcessHandle updater)
        {
            if (updater == null)
                return;

            try
            {
                if (!updater.HasExited)
                    updater.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                // Process already exited or cannot be terminated.
            }
        }

        internal async Task<UpdateStatus> CheckForUpdatesCoreAsync(
            bool throttle,
            string updaterPath,
            Func<string, bool> fileExists,
            Func<ProcessStartInfo, AutomaticUpdater.IUpdaterProcessHandle> startUpdater,
            Func<CancellationToken, Task<UpdateStatus>> checkEditorFilesAsync,
            UpdatePromptCallbacks prompts = null,
            Action<string> deleteTempFile = null,
            string releasePath = null,
            string workingDirectory = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(fileExists);
            ArgumentNullException.ThrowIfNull(startUpdater);
            ArgumentNullException.ThrowIfNull(checkEditorFilesAsync);

            DateTime lastChecked = LastCheckedForUpdate;
            if (throttle && lastChecked != DateTime.MinValue && DateTime.Now.Subtract(lastChecked).TotalHours < 21)
                return UpdateStatus.Throttled;

            if (string.IsNullOrEmpty(updaterPath) || !fileExists(updaterPath))
                return UpdateStatus.DoesNotExist;

            string resolvedReleasePath = releasePath ?? Path.Combine(Path.GetTempPath(), $"IndustrialPark_release_{Guid.NewGuid():N}.json");
            var start = new ProcessStartInfo
            {
                FileName = updaterPath,
                UseShellExecute = false,
                WorkingDirectory = workingDirectory ?? (Path.GetDirectoryName(updaterPath) ?? string.Empty),
            };
            start.ArgumentList.Add("--check");
            start.ArgumentList.Add(resolvedReleasePath);

            bool retainReleaseFile = false;
            bool releaseFileCleanedUp = false;

            void CleanupReleaseFileOnce()
            {
                if (releaseFileCleanedUp)
                    return;

                releaseFileCleanedUp = true;
                TryDeleteFile(resolvedReleasePath, deleteTempFile);
            }

            try
            {
                using AutomaticUpdater.IUpdaterProcessHandle updater = startUpdater(start);
                if (updater == null)
                    return UpdateStatus.Error;

                try
                {
                    await updater.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    TryTerminateUpdaterProcess(updater);
                    CleanupReleaseFileOnce();
                    return UpdateStatus.UserDeclined;
                }

                LastCheckedForUpdate = DateTime.Now;

                if (updater.ExitCode == ExitCodeUpdateReady)
                {
                    if (!fileExists(resolvedReleasePath))
                        return UpdateStatus.Error;

                    if (cancellationToken.IsCancellationRequested)
                    {
                        CleanupReleaseFileOnce();
                        return UpdateStatus.UserDeclined;
                    }

                    string previousPending = Interlocked.Exchange(ref pendingReleasePath, resolvedReleasePath);
                    retainReleaseFile = true;
                    if (!string.IsNullOrEmpty(previousPending) &&
                        !string.Equals(previousPending, resolvedReleasePath, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDeleteFile(previousPending, deleteTempFile);
                    }

                    return UpdateStatus.Downloaded;
                }

                // Non-Downloaded outcomes must not keep the temporary release JSON file.
                CleanupReleaseFileOnce();

                if (updater.ExitCode == ExitCodeAlreadyUpToDate || updater.ExitCode == ExitCodeUserDeclined)
                {
                    if (cancellationToken.IsCancellationRequested)
                        return UpdateStatus.UserDeclined;

                    UpdateStatus editorFilesStatus = await checkEditorFilesAsync(cancellationToken).ConfigureAwait(false);
                    if (cancellationToken.IsCancellationRequested)
                        return UpdateStatus.UserDeclined;

                    if (editorFilesStatus == UpdateStatus.Error)
                        return UpdateStatus.Error;

                    return updater.ExitCode == ExitCodeAlreadyUpToDate
                        ? UpdateStatus.AlreadyUpToDate
                        : UpdateStatus.UserDeclined;
                }

                return UpdateStatus.Error;
            }
            catch (OperationCanceledException)
            {
                CleanupReleaseFileOnce();
                return UpdateStatus.UserDeclined;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException or IOException)
            {
                CleanupReleaseFileOnce();
                if (!cancellationToken.IsCancellationRequested)
                    prompts?.ShowError?.Invoke("Failed to check for application updates: " + ex.Message);
                return UpdateStatus.Error;
            }
            finally
            {
                if (!retainReleaseFile)
                    CleanupReleaseFileOnce();
            }
        }

        internal static ProcessStartInfo CreateApplyUpdateProcessStartInfo(
            string releasePath,
            string updaterPath,
            string executablePath,
            string workingDirectory,
            int? processId = null)
        {
            var start = new ProcessStartInfo(updaterPath)
            {
                UseShellExecute = false,
                WorkingDirectory = workingDirectory ?? (Path.GetDirectoryName(updaterPath) ?? string.Empty),
            };
            start.ArgumentList.Add("--apply");
            start.ArgumentList.Add(executablePath);
            start.ArgumentList.Add(releasePath);
            start.ArgumentList.Add((processId ?? Environment.ProcessId).ToString());
            return start;
        }

        internal static void StartApplyUpdateProcess(ProcessStartInfo startInfo)
        {
            ArgumentNullException.ThrowIfNull(startInfo);
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("The update installer could not be started.");
        }

        internal static bool TryDeleteFile(string path, Action<string> deleteAction = null)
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

        internal bool DiscardPendingRelease(Action<string> deleteAction = null)
        {
            string releasePath = TakePendingReleasePath();
            if (string.IsNullOrEmpty(releasePath))
                return false;

            TryDeleteFile(releasePath, deleteAction);
            return true;
        }
    }
}
