using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;

namespace IndustrialPark.Updater;

/// <summary>Manages the temporary installer and its cleanup process.</summary>
internal static class UpdateWorker
{
    internal static readonly TimeSpan DefaultProcessExitTimeout = TimeSpan.FromSeconds(30);

    internal interface IProcessWaitHandle : IDisposable
    {
        bool WaitForExit(int milliseconds);
    }

    private sealed class ProcessWaitHandle(Process process) : IProcessWaitHandle
    {
        public bool WaitForExit(int milliseconds) => process.WaitForExit(milliseconds);
        public void Dispose() => process.Dispose();
    }

    /// <summary>Parses a CLI process ID and rejects non-positive or invalid values.</summary>
    internal static int ParseProcessId(string value, string paramName)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int processId) || processId <= 0)
            throw new ArgumentException($"Invalid process ID: '{value}'. Expected a positive integer.", paramName);
        return processId;
    }

    /// <summary>Removes a temporary worker directory after its process exits.</summary>
    internal static void Cleanup(string directoryPath, string processId)
    {
        int parsedProcessId = ParseProcessId(processId, nameof(processId));
        string directory = Path.GetFullPath(directoryPath);
        string parent = Path.GetDirectoryName(directory);
        string name = Path.GetFileName(directory);
        if (!string.Equals(parent, Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) ||
            !name.StartsWith("IndustrialPark_updater_", StringComparison.Ordinal) ||
            !Guid.TryParseExact(name["IndustrialPark_updater_".Length..], "N", out _))
            throw new InvalidDataException("Invalid temporary updater directory.");
        WaitForExit(parsedProcessId);
        Directory.Delete(directory, true);
    }

    /// <summary>Waits for the application, installs the release and restarts it.</summary>
    internal static void Install(string appDir, string releasePath, string appProcessId, string parentProcessId,
        string targetExe, ref bool installed)
    {
        int parsedParentProcessId = ParseProcessId(parentProcessId, nameof(parentProcessId));
        int parsedAppProcessId = ParseProcessId(appProcessId, nameof(appProcessId));
        WaitForExit(parsedParentProcessId);
        WaitForExit(parsedAppProcessId);
        var release = JsonSerializer.Deserialize<ReleaseInfo>(File.ReadAllText(releasePath))
            ?? throw new InvalidDataException("The selected release could not be read.");
        File.Delete(releasePath);
        new UpdateService(new GitHubReleaseProvider()).InstallUpdate(release, appDir);
        installed = true;
        LaunchApplication(targetExe);
    }

    /// <summary>Starts cleanup from the backup or restored installation after a worker exits.</summary>
    internal static void CleanupAfterInstall(string[] args, bool installed)
    {
        if (args.Length != 6 || args[0] != "--install" ||
            !Path.GetFileName(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)).StartsWith("IndustrialPark_updater_", StringComparison.Ordinal))
            return;

        try
        {
            string cleanupDir = installed ? Path.Combine(args[1], UpdateService.OldFolderName) : args[1];
            var cleanup = new ProcessStartInfo(Path.Combine(cleanupDir, "Updater.exe")) { UseShellExecute = false };
            cleanup.ArgumentList.Add("--cleanup");
            cleanup.ArgumentList.Add(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
            cleanup.ArgumentList.Add(Environment.ProcessId.ToString());
            using Process process = Process.Start(cleanup) ?? throw new InvalidOperationException("The cleanup process could not be started.");
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not clean up temporary updater files: " + ex.Message, "Update Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>Copies the updater to a temporary directory and starts the installer.</summary>
    internal static void StartInstaller(
        string appDir,
        string targetExe,
        string releasePath,
        int appProcessId,
        Func<ProcessStartInfo, IDisposable> startProcess = null,
        Action<string> deleteDirectory = null)
    {
        string workerDir = Path.Combine(Path.GetTempPath(), $"IndustrialPark_updater_{Guid.NewGuid():N}");
        bool started = false;
        try
        {
            Directory.CreateDirectory(workerDir);
            foreach (string name in new[] { "Updater.exe", "Updater.dll", "Updater.deps.json", "Updater.runtimeconfig.json", "IndustrialPark.dll" })
                File.Copy(Path.Combine(appDir, name), Path.Combine(workerDir, name));
            CopyDirectory(Path.Combine(appDir, "Library"), Path.Combine(workerDir, "Library"));

            var start = new ProcessStartInfo(Path.Combine(workerDir, "Updater.exe")) { UseShellExecute = false };
            start.ArgumentList.Add("--install");
            start.ArgumentList.Add(appDir);
            start.ArgumentList.Add(releasePath);
            start.ArgumentList.Add(appProcessId.ToString());
            start.ArgumentList.Add(Environment.ProcessId.ToString());
            start.ArgumentList.Add(targetExe);
            Func<ProcessStartInfo, IDisposable> starter = startProcess ?? (info => Process.Start(info));
            using IDisposable process = starter(start) ?? throw new InvalidOperationException("The update installer could not be started.");
            started = true;
        }
        finally
        {
            if (!started)
                TryDeleteDirectory(workerDir, deleteDirectory);
        }
    }

    internal static bool TryDeleteDirectory(string path, Action<string> deleteDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            return true;

        try
        {
            if (deleteDirectory != null)
            {
                deleteDirectory(path);
            }
            else if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Copies a directory and its contents for the temporary worker.</summary>
    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        foreach (string directory in Directory.GetDirectories(source))
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
    }

    /// <summary>Waits for a process up to a bounded timeout unless it has already exited.</summary>
    internal static void WaitForExit(
        int processId,
        TimeSpan? timeout = null,
        Func<int, IProcessWaitHandle> getProcessById = null)
    {
        TimeSpan effectiveTimeout = timeout ?? DefaultProcessExitTimeout;
        if (effectiveTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");

        int timeoutMs = (int)Math.Min(effectiveTimeout.TotalMilliseconds, int.MaxValue);
        Func<int, IProcessWaitHandle> resolveProcess = getProcessById ?? (pid => new ProcessWaitHandle(Process.GetProcessById(pid)));

        try
        {
            using IProcessWaitHandle process = resolveProcess(processId);
            if (process == null)
                return;

            if (!process.WaitForExit(timeoutMs))
                throw new TimeoutException($"Timed out after {effectiveTimeout.TotalSeconds:0.#}s waiting for process {processId} to exit.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // The process has already exited or its handle is no longer accessible.
        }
    }

    /// <summary>Starts the application after installation and disposes the process handle.</summary>
    internal static void LaunchApplication(string targetExe, Func<ProcessStartInfo, IDisposable> startProcess = null)
    {
        var startInfo = new ProcessStartInfo(targetExe) { UseShellExecute = true };
        Func<ProcessStartInfo, IDisposable> starter = startProcess ?? (info => Process.Start(info));
        using IDisposable process = starter(startInfo);
    }
}
