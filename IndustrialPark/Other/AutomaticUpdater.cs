using Newtonsoft.Json;
using System;
using System.ComponentModel;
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

    public static class AutomaticUpdater
    {
        public static DateTime LastCheckedForUpdate;

        private static readonly HttpClient httpClient = new(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        });

        private static string AutomaticUpdaterPath => Path.Combine(Application.StartupPath, "Updater.exe");
        private static string pendingReleasePath;

        public static UpdateStatus CheckForUpdates(bool throttle)
        {
            if (throttle && LastCheckedForUpdate != DateTime.MinValue && DateTime.Now.Subtract(LastCheckedForUpdate).TotalHours < 21)
                return UpdateStatus.Throttled;

            if (!File.Exists(AutomaticUpdaterPath))
                return UpdateStatus.DoesNotExist;

            string releasePath = Path.Combine(Path.GetTempPath(), $"IndustrialPark_release_{Guid.NewGuid():N}.json");
            var start = new System.Diagnostics.ProcessStartInfo
            {
                FileName = AutomaticUpdaterPath,
                UseShellExecute = false,
                WorkingDirectory = Application.StartupPath,
            };
            start.ArgumentList.Add("--check");
            start.ArgumentList.Add(releasePath);
            try
            {
                using var updater = System.Diagnostics.Process.Start(start);
                if (updater == null)
                    return UpdateStatus.Error;

                updater.WaitForExit();
                LastCheckedForUpdate = DateTime.Now;

                if (updater.ExitCode == 0)
                {
                    if (!File.Exists(releasePath))
                        return UpdateStatus.Error;
                    pendingReleasePath = releasePath;
                    return UpdateStatus.Downloaded;
                }

                CheckForUpdatesOnEditorFiles(false);
                if (updater.ExitCode == 1)
                    return UpdateStatus.AlreadyUpToDate;
                if (updater.ExitCode == 2)
                    return UpdateStatus.UserDeclined;
                return UpdateStatus.Error;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException or IOException)
            {
                MessageBox.Show("Failed to check for application updates: " + ex.Message, "Update Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return UpdateStatus.Error;
            }
        }

        public static async Task<UpdateStatus> CheckForUpdatesAsync(bool throttle, CancellationToken cancellationToken = default)
        {
            if (throttle && LastCheckedForUpdate != DateTime.MinValue && DateTime.Now.Subtract(LastCheckedForUpdate).TotalHours < 21)
                return UpdateStatus.Throttled;

            if (!File.Exists(AutomaticUpdaterPath))
                return UpdateStatus.DoesNotExist;

            string releasePath = Path.Combine(Path.GetTempPath(), $"IndustrialPark_release_{Guid.NewGuid():N}.json");
            var start = new System.Diagnostics.ProcessStartInfo
            {
                FileName = AutomaticUpdaterPath,
                UseShellExecute = false,
                WorkingDirectory = Application.StartupPath,
            };
            start.ArgumentList.Add("--check");
            start.ArgumentList.Add(releasePath);
            try
            {
                using var updater = System.Diagnostics.Process.Start(start);
                if (updater == null)
                    return UpdateStatus.Error;

                await updater.WaitForExitAsync(cancellationToken);
                LastCheckedForUpdate = DateTime.Now;

                if (updater.ExitCode == 0)
                {
                    if (!File.Exists(releasePath))
                        return UpdateStatus.Error;
                    pendingReleasePath = releasePath;
                    return UpdateStatus.Downloaded;
                }

                if (!cancellationToken.IsCancellationRequested)
                    await CheckForUpdatesOnEditorFilesAsync(false, cancellationToken);
                if (updater.ExitCode == 1)
                    return UpdateStatus.AlreadyUpToDate;
                if (updater.ExitCode == 2)
                    return UpdateStatus.UserDeclined;
                return UpdateStatus.Error;
            }
            catch (OperationCanceledException)
            {
                return UpdateStatus.UserDeclined;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException or IOException)
            {
                if (!cancellationToken.IsCancellationRequested)
                    MessageBox.Show("Failed to check for application updates: " + ex.Message, "Update Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return UpdateStatus.Error;
            }
        }

        public static void CloseForUpdate(Form form)
        {
            if (form == null || form.IsDisposed)
                return;

            if (pendingReleasePath == null)
                throw new InvalidOperationException("No update has been selected.");

            string releasePath = pendingReleasePath;
            pendingReleasePath = null;
            FormClosedEventHandler onClosed = (_, _) =>
            {
                try
                {
                    var start = new System.Diagnostics.ProcessStartInfo(AutomaticUpdaterPath)
                    {
                        UseShellExecute = false,
                        WorkingDirectory = Application.StartupPath,
                    };
                    start.ArgumentList.Add("--apply");
                    start.ArgumentList.Add(Application.ExecutablePath);
                    start.ArgumentList.Add(releasePath);
                    start.ArgumentList.Add(Environment.ProcessId.ToString());
                    using var process = System.Diagnostics.Process.Start(start)
                        ?? throw new InvalidOperationException("The update installer could not be started.");
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Failed to start the update: " + ex.Message, "Update Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            form.FormClosed += onClosed;
            form.Close();
            if (!form.IsDisposed)
            {
                form.FormClosed -= onClosed;
                File.Delete(releasePath);
            }
        }

        public static void CheckForUpdatesNow(Form form)
        {
            switch (CheckForUpdates(false))
            {
                case UpdateStatus.AlreadyUpToDate:
                    MessageBox.Show("No update found.", "No update found.", MessageBoxButtons.OK, MessageBoxIcon.None);
                    break;
                case UpdateStatus.Error:
                    MessageBox.Show("There was an error checking for updates.", "Error", MessageBoxButtons.OK, MessageBoxIcon.None);
                    break;
                case UpdateStatus.Downloaded:
                    CloseForUpdate(form);
                    break;
            }
        }

        public static async Task CheckForUpdatesNowAsync(Form form, CancellationToken cancellationToken = default)
        {
            var status = await CheckForUpdatesAsync(false, cancellationToken);
            if (cancellationToken.IsCancellationRequested || form == null || form.IsDisposed)
                return;

            switch (status)
            {
                case UpdateStatus.AlreadyUpToDate:
                    MessageBox.Show("No update found.", "No update found.", MessageBoxButtons.OK, MessageBoxIcon.None);
                    break;
                case UpdateStatus.Error:
                    MessageBox.Show("There was an error checking for updates.", "Error", MessageBoxButtons.OK, MessageBoxIcon.None);
                    break;
                case UpdateStatus.Downloaded:
                    CloseForUpdate(form);
                    break;
            }
        }

        public static string editorFilesFolder => Path.Combine(Program.ResourcesFolder, "IndustrialPark-EditorFiles", "IndustrialPark-EditorFiles-master");
        
        private static string editorFilesVersionJson => Path.Combine(editorFilesFolder, "version.json");

        public static UpdateStatus CheckForUpdatesOnEditorFiles(bool downloadWhenNotFound)
        {
            var result = VerifyEditorFiles();
            if (downloadWhenNotFound && result == UpdateStatus.DoesNotExist)
                return DownloadIfAccepted("The IndustrialPark-EditorFiles folder has not been found under Resources. Do you wish to download it?", "Editor Files Not Found");
            if (result == UpdateStatus.Available)
                return DownloadIfAccepted("An update for IndustrialPark-EditorFiles has been found. Do you wish to download it now? Any previously existing files in the folder will be overwritten.", "Update Found");
            return result;
        }

        public static async Task<UpdateStatus> CheckForUpdatesOnEditorFilesAsync(bool downloadWhenNotFound, CancellationToken cancellationToken = default)
        {
            var result = await VerifyEditorFilesAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested)
                return UpdateStatus.UserDeclined;

            if (downloadWhenNotFound && result == UpdateStatus.DoesNotExist)
                return await DownloadIfAcceptedAsync("The IndustrialPark-EditorFiles folder has not been found under Resources. Do you wish to download it?", "Editor Files Not Found", cancellationToken);
            if (result == UpdateStatus.Available)
                return await DownloadIfAcceptedAsync("An update for IndustrialPark-EditorFiles has been found. Do you wish to download it now? Any previously existing files in the folder will be overwritten.", "Update Found", cancellationToken);
            return result;
        }

        private static UpdateStatus DownloadIfAccepted(string message, string title) =>
            MessageBox.Show(message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes ?
            (DownloadEditorFiles() ? UpdateStatus.Downloaded : UpdateStatus.Error) : UpdateStatus.UserDeclined;

        private static async Task<UpdateStatus> DownloadIfAcceptedAsync(string message, string title, CancellationToken cancellationToken)
        {
            if (MessageBox.Show(message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
                return UpdateStatus.UserDeclined;

            return await DownloadEditorFilesAsync(cancellationToken) ? UpdateStatus.Downloaded : UpdateStatus.Error;
        }

        private static UpdateStatus VerifyEditorFiles()
        {
            if (!Directory.Exists(editorFilesFolder) || !File.Exists(editorFilesVersionJson))
                return UpdateStatus.DoesNotExist;

            try
            {
                string localVersion = JsonConvert.DeserializeObject<IPversion>(File.ReadAllText(editorFilesVersionJson)).version;
                string versionInfoURL = "https://raw.githubusercontent.com/igorseabra4/IndustrialPark-EditorFiles/master/version.json";
                string updatedJson;

                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(versionInfoURL);
                request.AutomaticDecompression = DecompressionMethods.GZip;
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                using (StreamReader reader = new StreamReader(response.GetResponseStream()))
                    updatedJson = reader.ReadToEnd();

                IPversion updatedVersion = JsonConvert.DeserializeObject<IPversion>(updatedJson);
                return (localVersion != updatedVersion.version) ? UpdateStatus.Available : UpdateStatus.AlreadyUpToDate;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Failed to check for update:\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return UpdateStatus.Error;
            }
        }

        private static async Task<UpdateStatus> VerifyEditorFilesAsync(CancellationToken cancellationToken = default)
        {
            if (!Directory.Exists(editorFilesFolder) || !File.Exists(editorFilesVersionJson))
                return UpdateStatus.DoesNotExist;

            try
            {
                string localVersionJson = await File.ReadAllTextAsync(editorFilesVersionJson, cancellationToken);
                string localVersion = JsonConvert.DeserializeObject<IPversion>(localVersionJson).version;
                string versionInfoURL = "https://raw.githubusercontent.com/igorseabra4/IndustrialPark-EditorFiles/master/version.json";
                string updatedJson = await httpClient.GetStringAsync(versionInfoURL, cancellationToken);

                IPversion updatedVersion = JsonConvert.DeserializeObject<IPversion>(updatedJson);
                return (localVersion != updatedVersion.version) ? UpdateStatus.Available : UpdateStatus.AlreadyUpToDate;
            }
            catch (OperationCanceledException)
            {
                return UpdateStatus.UserDeclined;
            }
            catch (Exception ex)
            {
                if (!cancellationToken.IsCancellationRequested)
                    MessageBox.Show("Failed to check for update:\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return UpdateStatus.Error;
            }
        }

        public static bool DownloadEditorFiles()
        {
            return DownloadAndUnzip(
                "https://github.com/igorseabra4/IndustrialPark-EditorFiles/archive/master.zip",
                Path.Combine(Program.ResourcesFolder, "IndustrialPark-EditorFiles.zip"),
                Path.Combine(Program.ResourcesFolder, "IndustrialPark-EditorFiles"),
                "IndustrialPark-EditorFiles");
        }

        public static Task<bool> DownloadEditorFilesAsync(CancellationToken cancellationToken = default)
        {
            return DownloadAndUnzipAsync(
                "https://github.com/igorseabra4/IndustrialPark-EditorFiles/archive/master.zip",
                Path.Combine(Program.ResourcesFolder, "IndustrialPark-EditorFiles.zip"),
                Path.Combine(Program.ResourcesFolder, "IndustrialPark-EditorFiles"),
                "IndustrialPark-EditorFiles",
                cancellationToken);
        }

        public static bool DownloadAndUnzip(string zipUrl, string destZipPath, string destFolder, string downloadName)
        {
            try
            {
                MessageBox.Show("Will begin download of " + downloadName + " from GitHub to " + destFolder + ". Please wait as this might take a while. Any previously existing files in the folder will be overwritten.");

                using (var webClient = new WebClient())
                    webClient.DownloadFile(new Uri(zipUrl), destZipPath);

                ZipFile.ExtractToDirectory(destZipPath, destFolder, overwriteFiles: true);

                MessageBox.Show("Downloaded " + downloadName + " from " + zipUrl + " to " + destFolder);
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Failed to download:\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally
            {
                if (File.Exists(destZipPath))
                    File.Delete(destZipPath);
            }
        }

        public static async Task<bool> DownloadAndUnzipAsync(string zipUrl, string destZipPath, string destFolder, string downloadName, CancellationToken cancellationToken = default)
        {
            try
            {
                MessageBox.Show("Will begin download of " + downloadName + " from GitHub to " + destFolder + ". Please wait as this might take a while. Any previously existing files in the folder will be overwritten.");

                using (var response = await httpClient.GetAsync(zipUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
                {
                    response.EnsureSuccessStatusCode();
                    await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
                    await using var fileStream = new FileStream(destZipPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                    await responseStream.CopyToAsync(fileStream, cancellationToken);
                }

                await Task.Run(() => ZipFile.ExtractToDirectory(destZipPath, destFolder, overwriteFiles: true), cancellationToken);

                if (!cancellationToken.IsCancellationRequested)
                    MessageBox.Show("Downloaded " + downloadName + " from " + zipUrl + " to " + destFolder);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                if (!cancellationToken.IsCancellationRequested)
                    MessageBox.Show("Failed to download:\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally
            {
                if (File.Exists(destZipPath))
                    File.Delete(destZipPath);
            }
        }
    }
}
