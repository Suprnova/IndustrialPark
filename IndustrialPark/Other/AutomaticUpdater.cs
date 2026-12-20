using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark
{
    public enum UpdateStatus
    {
        Throttled,
        AlreadyUpToDate,
        Available,
        Downloaded,
        UserDeclined,
        DoesNotExist,
        Error,
    }

    public sealed class UpdatePromptCallbacks
    {
        public Func<string, string, bool> Confirm { get; init; }
        public Action<string> ShowInfo { get; init; }
        public Action<string> ShowError { get; init; }

        public static UpdatePromptCallbacks CreateWinForms(IWin32Window owner = null)
        {
            IWin32Window ResolveOwner() =>
                owner is Control control && (control.IsDisposed || control.Disposing || !control.IsHandleCreated)
                    ? null
                    : owner;

            return new UpdatePromptCallbacks
            {
                Confirm = (message, title) =>
                {
                    var effectiveOwner = ResolveOwner();
                    var result = effectiveOwner != null
                        ? MessageBox.Show(effectiveOwner, message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Information)
                        : MessageBox.Show(message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    return result == DialogResult.Yes;
                },
                ShowInfo = message =>
                {
                    var effectiveOwner = ResolveOwner();
                    if (effectiveOwner != null)
                        MessageBox.Show(effectiveOwner, message);
                    else
                        MessageBox.Show(message);
                },
                ShowError = message =>
                {
                    var effectiveOwner = ResolveOwner();
                    if (effectiveOwner != null)
                        MessageBox.Show(effectiveOwner, message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    else
                        MessageBox.Show(message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
        }
    }

    public static class AutomaticUpdater
    {
        private const string EditorFilesVersionUrl = "https://raw.githubusercontent.com/igorseabra4/IndustrialPark-EditorFiles/master/version.json";
        private const string EditorFilesArchiveUrl = "https://github.com/igorseabra4/IndustrialPark-EditorFiles/archive/master.zip";

        public static DateTime LastCheckedForUpdate;

        private static readonly HttpClient httpClient = new(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        });

        private static string AutomaticUpdaterPath => Path.Combine(Application.StartupPath, "Updater.exe");
        private static string pendingReleasePath;
        internal static string PendingReleasePath => Volatile.Read(ref pendingReleasePath);

        internal interface IUpdaterProcessHandle : IDisposable
        {
            int ExitCode { get; }
            bool HasExited { get; }
            Task WaitForExitAsync(CancellationToken cancellationToken);
            void Kill(bool entireProcessTree);
        }

        private sealed class ProcessUpdaterHandle(Process process) : IUpdaterProcessHandle
        {
            public int ExitCode => process.ExitCode;
            public bool HasExited => process.HasExited;
            public Task WaitForExitAsync(CancellationToken cancellationToken) => process.WaitForExitAsync(cancellationToken);
            public void Kill(bool entireProcessTree) => process.Kill(entireProcessTree);
            public void Dispose() => process.Dispose();
        }

        internal static void TryTerminateUpdaterProcess(IUpdaterProcessHandle updater)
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

        public static Task<UpdateStatus> CheckForUpdatesAsync(
            bool throttle,
            CancellationToken cancellationToken = default,
            IWin32Window owner = null,
            UpdatePromptCallbacks prompts = null)
        {
            UpdatePromptCallbacks effectivePrompts = prompts ?? UpdatePromptCallbacks.CreateWinForms(owner);
            return CheckForUpdatesCoreAsync(
                throttle,
                AutomaticUpdaterPath,
                File.Exists,
                start =>
                {
                    Process process = Process.Start(start);
                    return process != null ? new ProcessUpdaterHandle(process) : null;
                },
                ct => CheckForUpdatesOnEditorFilesAsync(false, ct, owner, effectivePrompts),
                effectivePrompts,
                deleteTempFile: null,
                releasePath: null,
                workingDirectory: Application.StartupPath,
                cancellationToken: cancellationToken);
        }

        internal static async Task<UpdateStatus> CheckForUpdatesCoreAsync(
            bool throttle,
            string updaterPath,
            Func<string, bool> fileExists,
            Func<ProcessStartInfo, IUpdaterProcessHandle> startUpdater,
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

            if (throttle && LastCheckedForUpdate != DateTime.MinValue && DateTime.Now.Subtract(LastCheckedForUpdate).TotalHours < 21)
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

            UpdatePromptCallbacks effectivePrompts = prompts ?? UpdatePromptCallbacks.CreateWinForms();
            try
            {
                using IUpdaterProcessHandle updater = startUpdater(start);
                if (updater == null)
                    return UpdateStatus.Error;

                try
                {
                    await updater.WaitForExitAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    TryTerminateUpdaterProcess(updater);
                    TryDeleteFile(resolvedReleasePath, deleteTempFile);
                    return UpdateStatus.UserDeclined;
                }

                LastCheckedForUpdate = DateTime.Now;

                if (updater.ExitCode == 0)
                {
                    if (!fileExists(resolvedReleasePath))
                        return UpdateStatus.Error;

                    if (cancellationToken.IsCancellationRequested)
                    {
                        TryDeleteFile(resolvedReleasePath, deleteTempFile);
                        return UpdateStatus.UserDeclined;
                    }

                    string previousPending = Interlocked.Exchange(ref pendingReleasePath, resolvedReleasePath);
                    if (!string.IsNullOrEmpty(previousPending) && !string.Equals(previousPending, resolvedReleasePath, StringComparison.OrdinalIgnoreCase))
                        TryDeleteFile(previousPending, deleteTempFile);

                    return UpdateStatus.Downloaded;
                }

                if (!cancellationToken.IsCancellationRequested)
                    await checkEditorFilesAsync(cancellationToken);
                if (updater.ExitCode == 1)
                    return UpdateStatus.AlreadyUpToDate;
                if (updater.ExitCode == 2)
                    return UpdateStatus.UserDeclined;
                return UpdateStatus.Error;
            }
            catch (OperationCanceledException)
            {
                TryDeleteFile(resolvedReleasePath, deleteTempFile);
                return UpdateStatus.UserDeclined;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException or IOException)
            {
                if (!cancellationToken.IsCancellationRequested)
                    effectivePrompts.ShowError?.Invoke("Failed to check for application updates: " + ex.Message);
                return UpdateStatus.Error;
            }
        }

        internal static ProcessStartInfo CreateApplyUpdateProcessStartInfo(
            string releasePath,
            string updaterPath = null,
            string executablePath = null,
            int? processId = null)
        {
            string resolvedUpdaterPath = updaterPath ?? AutomaticUpdaterPath;
            var start = new ProcessStartInfo(resolvedUpdaterPath)
            {
                UseShellExecute = false,
                WorkingDirectory = updaterPath == null
                    ? Application.StartupPath
                    : (Path.GetDirectoryName(resolvedUpdaterPath) ?? string.Empty),
            };
            start.ArgumentList.Add("--apply");
            start.ArgumentList.Add(executablePath ?? Application.ExecutablePath);
            start.ArgumentList.Add(releasePath);
            start.ArgumentList.Add((processId ?? Environment.ProcessId).ToString());
            return start;
        }

        public static void StartApplyUpdateProcess(string releasePath)
        {
            var start = CreateApplyUpdateProcessStartInfo(releasePath);
            using var process = Process.Start(start)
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

        public static void DiscardPendingRelease() => DiscardPendingRelease(deleteAction: null);

        internal static bool DiscardPendingRelease(Action<string> deleteAction)
        {
            string releasePath = Interlocked.Exchange(ref pendingReleasePath, null);
            if (string.IsNullOrEmpty(releasePath))
                return false;

            TryDeleteFile(releasePath, deleteAction);
            return true;
        }

        public static void CloseForUpdate(
            Form form,
            MainFormAsyncLifecycleCoordinator lifecycleCoordinator = null,
            IWin32Window owner = null,
            UpdatePromptCallbacks prompts = null)
        {
            if (lifecycleCoordinator != null)
            {
                CloseForUpdateWithLifecycle(
                    isFormUnavailable: () => form == null || form.IsDisposed || form.Disposing,
                    closeForm: () => form.Close(),
                    lifecycleCoordinator: lifecycleCoordinator);
                return;
            }

            if (form == null || form.IsDisposed || form.Disposing)
            {
                DiscardPendingRelease();
                return;
            }

            string releasePath = Interlocked.Exchange(ref pendingReleasePath, null);
            if (releasePath == null)
                throw new InvalidOperationException("No update has been selected.");

            UpdatePromptCallbacks effectivePrompts = prompts ?? UpdatePromptCallbacks.CreateWinForms(owner ?? form);
            FormClosedEventHandler onClosed = (_, _) =>
            {
                try
                {
                    StartApplyUpdateProcess(releasePath);
                }
                catch (Exception ex)
                {
                    effectivePrompts.ShowError?.Invoke("Failed to start the update: " + ex.Message);
                }
            };
            form.FormClosed += onClosed;
            form.Close();
            if (!form.IsDisposed)
            {
                form.FormClosed -= onClosed;
                TryDeleteFile(releasePath);
            }
        }

        internal static void CloseForUpdateWithLifecycle(
            Func<bool> isFormUnavailable,
            Action closeForm,
            MainFormAsyncLifecycleCoordinator lifecycleCoordinator,
            Action<string> deleteTempFile = null)
        {
            ArgumentNullException.ThrowIfNull(lifecycleCoordinator);

            if (isFormUnavailable?.Invoke() == true || lifecycleCoordinator.IsShutdownRequested)
            {
                DiscardPendingRelease(deleteTempFile);
                return;
            }

            string releasePath = Interlocked.Exchange(ref pendingReleasePath, null);
            if (releasePath == null)
                throw new InvalidOperationException("No update has been selected.");

            lifecycleCoordinator.StagePendingUpdate(releasePath);
            closeForm?.Invoke();
            if (lifecycleCoordinator.State == ShutdownState.Idle)
                lifecycleCoordinator.CancelPendingUpdate();
        }

        public static Task CheckForUpdatesNowAsync(
            Form form,
            CancellationToken cancellationToken = default,
            MainFormAsyncLifecycleCoordinator lifecycleCoordinator = null,
            IWin32Window owner = null,
            UpdatePromptCallbacks prompts = null)
        {
            IWin32Window effectiveOwner = owner ?? form;
            UpdatePromptCallbacks effectivePrompts = prompts ?? UpdatePromptCallbacks.CreateWinForms(effectiveOwner);
            return CheckForUpdatesNowCoreAsync(
                checkForUpdatesAsync: ct => CheckForUpdatesAsync(false, ct, effectiveOwner, effectivePrompts),
                isFormUnavailable: () => form == null || form.IsDisposed || form.Disposing,
                closeForUpdate: () => CloseForUpdate(form, lifecycleCoordinator, effectiveOwner, effectivePrompts),
                lifecycleCoordinator: lifecycleCoordinator,
                prompts: effectivePrompts,
                deleteTempFile: null,
                cancellationToken: cancellationToken);
        }

        internal static async Task CheckForUpdatesNowCoreAsync(
            Func<CancellationToken, Task<UpdateStatus>> checkForUpdatesAsync,
            Func<bool> isFormUnavailable,
            Action closeForUpdate,
            MainFormAsyncLifecycleCoordinator lifecycleCoordinator = null,
            UpdatePromptCallbacks prompts = null,
            Action<string> deleteTempFile = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(checkForUpdatesAsync);

            UpdatePromptCallbacks effectivePrompts = prompts ?? UpdatePromptCallbacks.CreateWinForms();
            UpdateStatus status = await checkForUpdatesAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested ||
                lifecycleCoordinator?.IsShutdownRequested == true ||
                isFormUnavailable?.Invoke() == true)
            {
                if (status == UpdateStatus.Downloaded)
                    DiscardPendingRelease(deleteTempFile);
                return;
            }

            HandleCheckForUpdatesNowStatus(
                status,
                effectivePrompts,
                closeForUpdate);
        }

        internal static void HandleCheckForUpdatesNowStatus(
            UpdateStatus status,
            UpdatePromptCallbacks prompts,
            Action closeForUpdate)
        {
            UpdatePromptCallbacks effectivePrompts = prompts ?? UpdatePromptCallbacks.CreateWinForms();
            switch (status)
            {
                case UpdateStatus.AlreadyUpToDate:
                    effectivePrompts.ShowInfo?.Invoke("No update found.");
                    break;
                case UpdateStatus.Error:
                    effectivePrompts.ShowError?.Invoke("There was an error checking for updates.");
                    break;
                case UpdateStatus.Downloaded:
                    closeForUpdate?.Invoke();
                    break;
            }
        }

        public static string editorFilesFolder => Path.Combine(Program.ResourcesFolder, "IndustrialPark-EditorFiles", "IndustrialPark-EditorFiles-master");

        public static Task<UpdateStatus> CheckForUpdatesOnEditorFilesAsync(
            bool downloadWhenNotFound,
            CancellationToken cancellationToken = default,
            IWin32Window owner = null,
            UpdatePromptCallbacks prompts = null)
        {
            UpdatePromptCallbacks effectivePrompts = prompts ?? UpdatePromptCallbacks.CreateWinForms(owner);
            return CheckForUpdatesOnEditorFilesCoreAsync(
                downloadWhenNotFound,
                ct => VerifyEditorFilesAsync(effectivePrompts, ct),
                ct => DownloadEditorFilesAsync(ct, owner, effectivePrompts),
                effectivePrompts,
                cancellationToken);
        }

        internal static async Task<UpdateStatus> CheckForUpdatesOnEditorFilesCoreAsync(
            bool downloadWhenNotFound,
            Func<CancellationToken, Task<UpdateStatus>> verifyEditorFilesAsync,
            Func<CancellationToken, Task<bool>> downloadEditorFilesAsync,
            UpdatePromptCallbacks prompts = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(verifyEditorFilesAsync);
            ArgumentNullException.ThrowIfNull(downloadEditorFilesAsync);

            var result = await verifyEditorFilesAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested)
                return UpdateStatus.UserDeclined;

            UpdatePromptCallbacks effectivePrompts = prompts ?? UpdatePromptCallbacks.CreateWinForms();
            if (downloadWhenNotFound && result == UpdateStatus.DoesNotExist)
                return await DownloadIfAcceptedAsync(
                    "The IndustrialPark-EditorFiles folder has not been found under Resources. Do you wish to download it?",
                    "Editor Files Not Found",
                    effectivePrompts,
                    downloadEditorFilesAsync,
                    cancellationToken);
            if (result == UpdateStatus.Available)
                return await DownloadIfAcceptedAsync(
                    "An update for IndustrialPark-EditorFiles has been found. Do you wish to download it now? Any previously existing files in the folder will be overwritten.",
                    "Update Found",
                    effectivePrompts,
                    downloadEditorFilesAsync,
                    cancellationToken);
            return result;
        }

        private static async Task<UpdateStatus> DownloadIfAcceptedAsync(
            string message,
            string title,
            UpdatePromptCallbacks prompts,
            Func<CancellationToken, Task<bool>> downloadEditorFilesAsync,
            CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
                return UpdateStatus.UserDeclined;

            bool accepted = prompts?.Confirm != null
                ? prompts.Confirm(message, title)
                : MessageBox.Show(message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes;

            if (!accepted || cancellationToken.IsCancellationRequested)
                return UpdateStatus.UserDeclined;

            return await downloadEditorFilesAsync(cancellationToken) ? UpdateStatus.Downloaded : UpdateStatus.Error;
        }

        internal static bool TryParseEditorFilesVersion(string versionJson, out string version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(versionJson))
                return false;

            try
            {
                JToken token = JToken.Parse(versionJson);
                if (token is not JObject obj || obj["version"] == null || obj["version"].Type != JTokenType.String)
                    return false;

                IPversion parsed = token.ToObject<IPversion>();
                if (parsed == null || string.IsNullOrWhiteSpace(parsed.version))
                    return false;

                version = parsed.version;
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        internal static UpdateStatus CompareEditorFileVersions(string localVersionJson, string remoteVersionJson)
        {
            if (!TryParseEditorFilesVersion(localVersionJson, out string localVersion) ||
                !TryParseEditorFilesVersion(remoteVersionJson, out string remoteVersion))
            {
                return UpdateStatus.Error;
            }

            return !string.Equals(localVersion, remoteVersion, StringComparison.Ordinal)
                ? UpdateStatus.Available
                : UpdateStatus.AlreadyUpToDate;
        }

        private static Task<UpdateStatus> VerifyEditorFilesAsync(
            UpdatePromptCallbacks prompts = null,
            CancellationToken cancellationToken = default)
        {
            UpdatePromptCallbacks effectivePrompts = prompts ?? UpdatePromptCallbacks.CreateWinForms();
            return VerifyEditorFilesAsync(
                editorFilesFolder,
                ct => httpClient.GetStringAsync(EditorFilesVersionUrl, ct),
                onError: message =>
                {
                    if (effectivePrompts.ShowError != null)
                        effectivePrompts.ShowError(message);
                    else
                        MessageBox.Show(message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                },
                cancellationToken: cancellationToken);
        }

        internal static async Task<UpdateStatus> VerifyEditorFilesAsync(
            string editorFilesDir,
            Func<CancellationToken, Task<string>> fetchRemoteVersionJsonAsync,
            Action<string> onError = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(fetchRemoteVersionJsonAsync);

            string versionJsonPath = string.IsNullOrEmpty(editorFilesDir)
                ? null
                : Path.Combine(editorFilesDir, "version.json");
            if (string.IsNullOrEmpty(editorFilesDir) || !Directory.Exists(editorFilesDir) || !File.Exists(versionJsonPath))
                return UpdateStatus.DoesNotExist;

            try
            {
                string localVersionJson = await File.ReadAllTextAsync(versionJsonPath, cancellationToken);
                if (!TryParseEditorFilesVersion(localVersionJson, out _))
                    return UpdateStatus.Error;

                string updatedJson = await fetchRemoteVersionJsonAsync(cancellationToken);
                return CompareEditorFileVersions(localVersionJson, updatedJson);
            }
            catch (OperationCanceledException)
            {
                return UpdateStatus.UserDeclined;
            }
            catch (Exception ex)
            {
                if (!cancellationToken.IsCancellationRequested)
                    onError?.Invoke("Failed to check for update:\n" + ex.Message);
                return UpdateStatus.Error;
            }
        }

        public static Task<bool> DownloadEditorFilesAsync(
            CancellationToken cancellationToken = default,
            IWin32Window owner = null,
            UpdatePromptCallbacks prompts = null)
        {
            return DownloadAndUnzipAsync(
                EditorFilesArchiveUrl,
                Path.Combine(Program.ResourcesFolder, "IndustrialPark-EditorFiles.zip"),
                Path.Combine(Program.ResourcesFolder, "IndustrialPark-EditorFiles"),
                "IndustrialPark-EditorFiles",
                cancellationToken,
                owner,
                prompts);
        }

        public static Task<bool> DownloadAndUnzipAsync(
            string zipUrl,
            string destZipPath,
            string destFolder,
            string downloadName,
            CancellationToken cancellationToken = default,
            IWin32Window owner = null,
            UpdatePromptCallbacks prompts = null)
        {
            UpdatePromptCallbacks effectivePrompts = prompts ?? UpdatePromptCallbacks.CreateWinForms(owner);
            return DownloadAndUnzipCoreAsync(
                zipUrl,
                destZipPath,
                destFolder,
                downloadName,
                downloadToFileAsync: async (url, path, ct) =>
                {
                    using var response = await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                    response.EnsureSuccessStatusCode();
                    await using var responseStream = await response.Content.ReadAsStreamAsync(ct);
                    await using var fileStream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                    await responseStream.CopyToAsync(fileStream, ct);
                },
                showMessage: message =>
                {
                    if (effectivePrompts.ShowInfo != null)
                        effectivePrompts.ShowInfo(message);
                    else
                        MessageBox.Show(message);
                },
                showError: message =>
                {
                    if (effectivePrompts.ShowError != null)
                        effectivePrompts.ShowError(message);
                    else
                        MessageBox.Show(message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                },
                deleteTempFile: null,
                cancellationToken: cancellationToken);
        }

        internal static async Task<bool> DownloadAndUnzipCoreAsync(
            string zipUrl,
            string destZipPath,
            string destFolder,
            string downloadName,
            Func<string, string, CancellationToken, Task> downloadToFileAsync,
            Action<string> showMessage = null,
            Action<string> showError = null,
            Action<string> deleteTempFile = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(downloadToFileAsync);

            try
            {
                showMessage?.Invoke("Will begin download of " + downloadName + " from GitHub to " + destFolder + ". Please wait as this might take a while. Any previously existing files in the folder will be overwritten.");

                await downloadToFileAsync(zipUrl, destZipPath, cancellationToken);

                await Task.Run(() => ZipFile.ExtractToDirectory(destZipPath, destFolder, overwriteFiles: true), cancellationToken);

                if (!cancellationToken.IsCancellationRequested)
                    showMessage?.Invoke("Downloaded " + downloadName + " from " + zipUrl + " to " + destFolder);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                if (!cancellationToken.IsCancellationRequested)
                    showError?.Invoke("Failed to download:\n" + ex.Message);
                return false;
            }
            finally
            {
                TryDeleteFile(destZipPath, deleteTempFile);
            }
        }
    }
}
