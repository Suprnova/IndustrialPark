using IndustrialPark.Async;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.SoundUtility;

public static class SoundUtility_ffmpeg
{
    private static readonly SemaphoreSlim installLock = new(1, 1);

    private static string resourcesFolder => IndustrialPark.Program.ResourcesFolder;
    private static string ffmpegFolder => Path.Combine(resourcesFolder, "ffmpeg");
    private static string ffmpegPath => Path.Combine(ffmpegFolder, "bin", "ffmpeg.exe");
    private static string versionFile => Path.Combine(ffmpegFolder, "version.txt");

    private static string releaseVersionUrl => "https://www.gyan.dev/ffmpeg/builds/release-version";
    private static string ffmpegDownloadUrl(string version) => $"https://github.com/GyanD/codexffmpeg/releases/download/{version}/ffmpeg-{version}-essentials_build.zip";
    public static string ffmpegOutPath => Path.Combine(ffmpegFolder, "test_sound_out.wav");

    #region Initialization

    public static bool InitFfmpeg()
    {
        if (IsInstalled())
            return true;

        var result = MessageBox.Show(
            "FFmpeg was not found. Do you wish to download it?",
            "FFmpeg not found",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (result != DialogResult.Yes)
            return false;

        return UpdateFfmpeg();
    }

    public static async Task<bool> EnsureInstalledAsync(
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        if (IsInstalled())
            return true;

        await UpdateFfmpegAsync(progress, cancellationToken).ConfigureAwait(false);
        return IsInstalled();
    }

    public static bool IsInstalled() => File.Exists(ffmpegPath) && File.Exists(versionFile);

    #endregion

    #region Conversion

    public static void ConvertFfmpeg(string args) =>
        ConvertFfmpegAsync(args).GetAwaiter().GetResult();

    public static async Task ConvertFfmpegAsync(string args, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(ffmpegPath))
            throw new InvalidOperationException("FFmpeg has not been installed.");

        var result = await ExternalProcessRunner.Default.RunAsync(
            new ExternalProcessRequest(
                FileName: ffmpegPath,
                RawArguments: args,
                WorkingDirectory: ffmpegFolder),
            cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg exited with code {result.ExitCode}.");
    }

    #endregion

    #region Version management

    public static string GetInstalledVersion() => File.Exists(versionFile) ? File.ReadAllText(versionFile).Trim() : null;

    public static string GetLatestVersion() => GetLatestVersionAsync().GetAwaiter().GetResult();

    public static async Task<string> GetLatestVersionAsync(CancellationToken cancellationToken = default) =>
        (await ExternalProcessRunner.Default.DownloadStringAsync(releaseVersionUrl, cancellationToken).ConfigureAwait(false)).Trim();

    public static bool IsUpdateAvailable() => IsUpdateAvailableAsync().GetAwaiter().GetResult();

    public static async Task<bool> IsUpdateAvailableAsync(CancellationToken cancellationToken = default)
    {
        var installedVersion = GetInstalledVersion();

        if (installedVersion == null)
            return true;

        var latestVersion = await GetLatestVersionAsync(cancellationToken).ConfigureAwait(false);

        return !string.Equals(
            installedVersion,
            latestVersion,
            StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Installation / Updating

    public static bool UpdateFfmpeg()
    {
        try
        {
            UpdateFfmpegAsync().GetAwaiter().GetResult();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Failed to download or install FFmpeg.\n\n{ex.Message}",
                "FFmpeg installation failed",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);

            return false;
        }
    }

    public static async Task UpdateFfmpegAsync(
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        await installLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        string tempFolder = null;
        string stagingFolder = null;
        string backupFolder = null;

        try
        {
            progress?.Report(OperationProgress.Indeterminate("Checking latest FFmpeg version..."));
            var version = await GetLatestVersionAsync(cancellationToken).ConfigureAwait(false);

            tempFolder = Path.Combine(resourcesFolder, $"ffmpeg-temp-{Guid.NewGuid():N}");
            stagingFolder = Path.Combine(resourcesFolder, $"ffmpeg-staging-{Guid.NewGuid():N}");
            backupFolder = Path.Combine(resourcesFolder, $"ffmpeg-backup-{Guid.NewGuid():N}");

            Directory.CreateDirectory(tempFolder);
            Directory.CreateDirectory(stagingFolder);

            var zipPath = Path.Combine(tempFolder, "ffmpeg.zip");
            var extractedFolder = Path.Combine(tempFolder, "extracted");

            await ExternalProcessRunner.Default.DownloadFileAsync(
                ffmpegDownloadUrl(version),
                zipPath,
                progress,
                cancellationToken).ConfigureAwait(false);

            progress?.Report(OperationProgress.Indeterminate("Extracting FFmpeg..."));
            await Task.Run(() => ZipFile.ExtractToDirectory(zipPath, extractedFolder), cancellationToken).ConfigureAwait(false);

            var binPath = Directory.GetFiles(extractedFolder, "ffmpeg.exe", SearchOption.AllDirectories)
                .Select(Path.GetDirectoryName)
                .FirstOrDefault(path => path != null && Path.GetFileName(path).Equals("bin", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException("The downloaded archive does not contain bin/ffmpeg.exe.");

            var stagingBin = Path.Combine(stagingFolder, "bin");
            Directory.Move(binPath, stagingBin);

            var stagedExecutable = Path.Combine(stagingBin, "ffmpeg.exe");
            progress?.Report(OperationProgress.Indeterminate("Verifying FFmpeg..."));

            var verifyResult = await ExternalProcessRunner.Default.RunAsync(
                new ExternalProcessRequest(
                    FileName: stagedExecutable,
                    Arguments: ["-version"],
                    WorkingDirectory: stagingFolder,
                    Timeout: TimeSpan.FromSeconds(15)),
                cancellationToken).ConfigureAwait(false);

            if (verifyResult.ExitCode != 0)
                throw new InvalidOperationException("The downloaded FFmpeg executable failed verification.");

            await File.WriteAllTextAsync(Path.Combine(stagingFolder, "version.txt"), version, cancellationToken).ConfigureAwait(false);

            if (Directory.Exists(ffmpegFolder))
                Directory.Move(ffmpegFolder, backupFolder);

            try
            {
                Directory.Move(stagingFolder, ffmpegFolder);
            }
            catch
            {
                if (Directory.Exists(backupFolder) && !Directory.Exists(ffmpegFolder))
                    Directory.Move(backupFolder, ffmpegFolder);

                throw;
            }

            if (Directory.Exists(backupFolder))
                TryDeleteDirectory(backupFolder);
        }
        finally
        {
            if (stagingFolder != null)
                TryDeleteDirectory(stagingFolder);
            if (tempFolder != null)
                TryDeleteDirectory(tempFolder);
            installLock.Release();
        }
    }

    public static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch
        {
        }
    }

    public static void TryDeleteFile(string path)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }

    #endregion
}
