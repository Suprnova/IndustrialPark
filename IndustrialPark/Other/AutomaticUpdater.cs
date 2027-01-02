using IndustrialPark.Other.Async;
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other.Updating;

namespace IndustrialPark.Other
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

        public static UpdatePromptCallbacks CreateWinForms(IWin32Window owner = null) =>
            WinFormsUpdatePromptAdapter.CreateWinForms(owner);
    }

    public static class AutomaticUpdater
    {
        private static readonly HttpClient httpClient = new(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        });

        private static string AutomaticUpdaterPath => Path.Combine(Application.StartupPath, "Updater.exe");

        public static DateTime LastCheckedForUpdate
        {
            get => AppUpdateProcessCoordinator.Default.LastCheckedForUpdate;
            set => AppUpdateProcessCoordinator.Default.LastCheckedForUpdate = value;
        }

        internal static string PendingReleasePath => AppUpdateProcessCoordinator.Default.PendingReleasePath;

        internal interface IUpdaterProcessHandle : IDisposable
        {
            int ExitCode { get; }
            bool HasExited { get; }
            Task WaitForExitAsync(CancellationToken cancellationToken);
            void Kill(bool entireProcessTree);
        }

        internal static void TryTerminateUpdaterProcess(IUpdaterProcessHandle updater) =>
            AppUpdateProcessCoordinator.TryTerminateUpdaterProcess(updater);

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
                    return process != null ? new AppUpdateProcessCoordinator.ProcessUpdaterHandle(process) : null;
                },
                ct => CheckForUpdatesOnEditorFilesAsync(false, ct, owner, effectivePrompts),
                effectivePrompts,
                deleteTempFile: null,
                releasePath: null,
                workingDirectory: Application.StartupPath,
                cancellationToken: cancellationToken);
        }

        internal static Task<UpdateStatus> CheckForUpdatesCoreAsync(
            bool throttle,
            string updaterPath,
            Func<string, bool> fileExists,
            Func<ProcessStartInfo, IUpdaterProcessHandle> startUpdater,
            Func<CancellationToken, Task<UpdateStatus>> checkEditorFilesAsync,
            UpdatePromptCallbacks prompts = null,
            Action<string> deleteTempFile = null,
            string releasePath = null,
            string workingDirectory = null,
            CancellationToken cancellationToken = default) =>
            AppUpdateProcessCoordinator.Default.CheckForUpdatesCoreAsync(
                throttle,
                updaterPath,
                fileExists,
                startUpdater,
                checkEditorFilesAsync,
                prompts,
                deleteTempFile,
                releasePath,
                workingDirectory,
                cancellationToken);

        internal static ProcessStartInfo CreateApplyUpdateProcessStartInfo(
            string releasePath,
            string updaterPath = null,
            string executablePath = null,
            int? processId = null)
        {
            string resolvedUpdaterPath = updaterPath ?? AutomaticUpdaterPath;
            string resolvedWorkingDirectory = updaterPath == null
                ? Application.StartupPath
                : (Path.GetDirectoryName(resolvedUpdaterPath) ?? string.Empty);

            return AppUpdateProcessCoordinator.CreateApplyUpdateProcessStartInfo(
                releasePath,
                resolvedUpdaterPath,
                executablePath ?? Application.ExecutablePath,
                resolvedWorkingDirectory,
                processId);
        }

        public static void StartApplyUpdateProcess(string releasePath) =>
            AppUpdateProcessCoordinator.StartApplyUpdateProcess(CreateApplyUpdateProcessStartInfo(releasePath));

        internal static bool TryDeleteFile(string path, Action<string> deleteAction = null) =>
            AppUpdateProcessCoordinator.TryDeleteFile(path, deleteAction);

        public static void DiscardPendingRelease() => DiscardPendingRelease(deleteAction: null);

        internal static bool DiscardPendingRelease(Action<string> deleteAction) =>
            AppUpdateProcessCoordinator.Default.DiscardPendingRelease(deleteAction);

        public static void CloseForUpdate(
            Form form,
            IPendingUpdateLifecycle lifecycleCoordinator = null,
            IWin32Window owner = null,
            UpdatePromptCallbacks prompts = null) =>
            UpdateCloseCoordinator.Default.CloseForUpdate(
                form,
                lifecycleCoordinator,
                owner,
                prompts,
                StartApplyUpdateProcess);

        internal static void CloseForUpdateWithLifecycle(
            Func<bool> isFormUnavailable,
            Action closeForm,
            IPendingUpdateLifecycle lifecycleCoordinator,
            Action<string> deleteTempFile = null) =>
            UpdateCloseCoordinator.Default.CloseForUpdateWithLifecycle(
                isFormUnavailable,
                closeForm,
                lifecycleCoordinator,
                deleteTempFile);

        public static Task CheckForUpdatesNowAsync(
            Form form,
            CancellationToken cancellationToken = default,
            IPendingUpdateLifecycle lifecycleCoordinator = null,
            IWin32Window owner = null,
            UpdatePromptCallbacks prompts = null)
        {
            IWin32Window effectiveOwner = owner ?? form;
            UpdatePromptCallbacks effectivePrompts = prompts ?? UpdatePromptCallbacks.CreateWinForms(effectiveOwner);
            return UpdateCloseCoordinator.Default.CheckForUpdatesNowAsync(
                form,
                ct => CheckForUpdatesAsync(false, ct, effectiveOwner, effectivePrompts),
                lifecycleCoordinator,
                effectiveOwner,
                effectivePrompts,
                StartApplyUpdateProcess,
                cancellationToken);
        }

        internal static Task CheckForUpdatesNowCoreAsync(
            Func<CancellationToken, Task<UpdateStatus>> checkForUpdatesAsync,
            Func<bool> isFormUnavailable,
            Action closeForUpdate,
            IPendingUpdateLifecycle lifecycleCoordinator = null,
            UpdatePromptCallbacks prompts = null,
            Action<string> deleteTempFile = null,
            CancellationToken cancellationToken = default) =>
            UpdateCloseCoordinator.Default.CheckForUpdatesNowCoreAsync(
                checkForUpdatesAsync,
                isFormUnavailable,
                closeForUpdate,
                lifecycleCoordinator,
                prompts,
                deleteTempFile,
                cancellationToken);

        internal static void HandleCheckForUpdatesNowStatus(
            UpdateStatus status,
            UpdatePromptCallbacks prompts,
            Action closeForUpdate) =>
            UpdateCloseCoordinator.HandleCheckForUpdatesNowStatus(status, prompts, closeForUpdate);

        public static string editorFilesFolder =>
            Path.Combine(Program.ResourcesFolder, "IndustrialPark-EditorFiles", "IndustrialPark-EditorFiles-master");

        public static Task<UpdateStatus> CheckForUpdatesOnEditorFilesAsync(
            bool downloadWhenNotFound,
            CancellationToken cancellationToken = default,
            IWin32Window owner = null,
            UpdatePromptCallbacks prompts = null)
        {
            UpdatePromptCallbacks effectivePrompts = prompts ?? UpdatePromptCallbacks.CreateWinForms(owner);
            return CheckForUpdatesOnEditorFilesCoreAsync(
                downloadWhenNotFound,
                ct => EditorFilesUpdateService.Default.VerifyEditorFilesAsync(
                    editorFilesFolder,
                    token => httpClient.GetStringAsync(EditorFilesUpdateService.EditorFilesVersionUrl, token),
                    onError: effectivePrompts.ShowError,
                    cancellationToken: ct),
                ct => DownloadEditorFilesAsync(ct, owner, effectivePrompts),
                effectivePrompts,
                cancellationToken);
        }

        internal static Task<UpdateStatus> CheckForUpdatesOnEditorFilesCoreAsync(
            bool downloadWhenNotFound,
            Func<CancellationToken, Task<UpdateStatus>> verifyEditorFilesAsync,
            Func<CancellationToken, Task<bool>> downloadEditorFilesAsync,
            UpdatePromptCallbacks prompts = null,
            CancellationToken cancellationToken = default) =>
            EditorFilesUpdateService.Default.CheckForUpdatesOnEditorFilesCoreAsync(
                downloadWhenNotFound,
                verifyEditorFilesAsync,
                downloadEditorFilesAsync,
                prompts,
                cancellationToken);

        internal static bool TryParseEditorFilesVersion(string versionJson, out string version) =>
            EditorFilesUpdateService.TryParseEditorFilesVersion(versionJson, out version);

        internal static UpdateStatus CompareEditorFileVersions(string localVersionJson, string remoteVersionJson) =>
            EditorFilesUpdateService.CompareEditorFileVersions(localVersionJson, remoteVersionJson);

        internal static Task<UpdateStatus> VerifyEditorFilesAsync(
            string editorFilesDir,
            Func<CancellationToken, Task<string>> fetchRemoteVersionJsonAsync,
            Action<string> onError = null,
            CancellationToken cancellationToken = default) =>
            EditorFilesUpdateService.Default.VerifyEditorFilesAsync(
                editorFilesDir,
                fetchRemoteVersionJsonAsync,
                onError,
                cancellationToken);

        public static Task<bool> DownloadEditorFilesAsync(
            CancellationToken cancellationToken = default,
            IWin32Window owner = null,
            UpdatePromptCallbacks prompts = null) =>
            DownloadAndUnzipAsync(
                EditorFilesUpdateService.EditorFilesArchiveUrl,
                Path.Combine(Program.ResourcesFolder, "IndustrialPark-EditorFiles.zip"),
                Path.Combine(Program.ResourcesFolder, "IndustrialPark-EditorFiles"),
                "IndustrialPark-EditorFiles",
                cancellationToken,
                owner,
                prompts);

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
                    using var response = await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    await using var responseStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    await using var fileStream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                    await responseStream.CopyToAsync(fileStream, ct).ConfigureAwait(false);
                },
                showMessage: effectivePrompts.ShowInfo,
                showError: effectivePrompts.ShowError,
                deleteTempFile: null,
                cancellationToken: cancellationToken);
        }

        internal static Task<bool> DownloadAndUnzipCoreAsync(
            string zipUrl,
            string destZipPath,
            string destFolder,
            string downloadName,
            Func<string, string, CancellationToken, Task> downloadToFileAsync,
            Action<string> showMessage = null,
            Action<string> showError = null,
            Action<string> deleteTempFile = null,
            CancellationToken cancellationToken = default) =>
            AtomicArchiveInstaller.Default.DownloadAndInstallAsync(
                zipUrl,
                destZipPath,
                destFolder,
                downloadName,
                downloadToFileAsync,
                showMessage,
                showError,
                deleteTempFile,
                cancellationToken);
    }
}
