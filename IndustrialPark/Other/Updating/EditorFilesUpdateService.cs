using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Other.Updating
{
    /// <summary>
    /// Handles version.json parsing, remote version comparison, and download orchestration
    /// for IndustrialPark-EditorFiles without any WinForms UI dependencies.
    /// </summary>
    internal sealed class EditorFilesUpdateService
    {
        internal const string EditorFilesVersionUrl = "https://raw.githubusercontent.com/igorseabra4/IndustrialPark-EditorFiles/master/version.json";
        internal const string EditorFilesArchiveUrl = "https://github.com/igorseabra4/IndustrialPark-EditorFiles/archive/master.zip";

        internal static EditorFilesUpdateService Default { get; } = new();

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

                string parsedVersion = obj["version"].Value<string>();
                if (string.IsNullOrWhiteSpace(parsedVersion))
                    return false;

                version = parsedVersion;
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

        internal async Task<UpdateStatus> VerifyEditorFilesAsync(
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
                string localVersionJson = await File.ReadAllTextAsync(versionJsonPath, cancellationToken).ConfigureAwait(false);
                if (!TryParseEditorFilesVersion(localVersionJson, out _))
                    return UpdateStatus.Error;

                string updatedJson = await fetchRemoteVersionJsonAsync(cancellationToken).ConfigureAwait(false);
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

        internal async Task<UpdateStatus> CheckForUpdatesOnEditorFilesCoreAsync(
            bool downloadWhenNotFound,
            Func<CancellationToken, Task<UpdateStatus>> verifyEditorFilesAsync,
            Func<CancellationToken, Task<bool>> downloadEditorFilesAsync,
            UpdatePromptCallbacks prompts = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(verifyEditorFilesAsync);
            ArgumentNullException.ThrowIfNull(downloadEditorFilesAsync);

            UpdateStatus result = await verifyEditorFilesAsync(cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
                return UpdateStatus.UserDeclined;

            if (downloadWhenNotFound && result == UpdateStatus.DoesNotExist)
            {
                return await DownloadIfAcceptedAsync(
                    "The IndustrialPark-EditorFiles folder has not been found under Resources. Do you wish to download it?",
                    "Editor Files Not Found",
                    prompts,
                    downloadEditorFilesAsync,
                    cancellationToken).ConfigureAwait(false);
            }

            if (result == UpdateStatus.Available)
            {
                return await DownloadIfAcceptedAsync(
                    "An update for IndustrialPark-EditorFiles has been found. Do you wish to download it now? Any previously existing files in the folder will be overwritten.",
                    "Update Found",
                    prompts,
                    downloadEditorFilesAsync,
                    cancellationToken).ConfigureAwait(false);
            }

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

            bool accepted = prompts?.Confirm?.Invoke(message, title) == true;
            if (!accepted || cancellationToken.IsCancellationRequested)
                return UpdateStatus.UserDeclined;

            return await downloadEditorFilesAsync(cancellationToken).ConfigureAwait(false)
                ? UpdateStatus.Downloaded
                : UpdateStatus.Error;
        }
    }
}
