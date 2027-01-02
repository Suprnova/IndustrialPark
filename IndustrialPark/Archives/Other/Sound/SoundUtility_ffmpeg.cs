using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.SoundUtility;

public static class SoundUtility_ffmpeg
{
    private static readonly SemaphoreSlim installLock = new(1, 1);

    internal const int MaxVersionLength = 32;
    internal const string ExpectedDownloadHost = "github.com";
    internal const string ExpectedDownloadPathPrefix = "/GyanD/codexffmpeg/releases/download/";

    private static readonly Regex ValidVersionRegex = new(
        @"\A[0-9]+(\.[0-9]+){1,3}\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static string GetResourcesFolder(IResourcePathProvider resourcePathProvider = null) =>
        (resourcePathProvider ?? ArchiveHostDefaults.Current.Resources).ResourcesFolder;
    private static string GetFfmpegFolder(IResourcePathProvider resourcePathProvider = null) =>
        Path.Combine(GetResourcesFolder(resourcePathProvider), "ffmpeg");
    private static string GetFfmpegPath(IResourcePathProvider resourcePathProvider = null) =>
        Path.Combine(GetFfmpegFolder(resourcePathProvider), "bin", "ffmpeg.exe");
    private static string GetVersionFile(IResourcePathProvider resourcePathProvider = null) =>
        Path.Combine(GetFfmpegFolder(resourcePathProvider), "version.txt");

    private static string resourcesFolder => GetResourcesFolder();
    private static string ffmpegFolder => GetFfmpegFolder();
    private static string ffmpegPath => GetFfmpegPath();
    private static string versionFile => GetVersionFile();

    internal const string ReleaseVersionUrl = "https://www.gyan.dev/ffmpeg/builds/release-version";
    private static string releaseVersionUrl => ReleaseVersionUrl;
    internal static string ffmpegDownloadUrl(string version) => GetDownloadUri(version).AbsoluteUri;
    public static string ffmpegOutPath => Path.Combine(ffmpegFolder, "test_sound_out.wav");

    internal static string ValidateVersion(string version)
    {
        if (string.IsNullOrEmpty(version) || version.Length > MaxVersionLength || !ValidVersionRegex.IsMatch(version))
            throw new InvalidDataException("Invalid FFmpeg version string received.");

        return version;
    }

    internal static Uri ValidateDownloadUri(string downloadUrl)
    {
        if (string.IsNullOrWhiteSpace(downloadUrl) ||
            downloadUrl.Contains("..", StringComparison.Ordinal) ||
            downloadUrl.Contains('\\') ||
            downloadUrl.Contains('?') ||
            downloadUrl.Contains('#') ||
            downloadUrl.Contains("%2e", StringComparison.OrdinalIgnoreCase) ||
            downloadUrl.Contains("%2f", StringComparison.OrdinalIgnoreCase) ||
            downloadUrl.Contains("%5c", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Invalid FFmpeg download URL.");
        }

        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, ExpectedDownloadHost, StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            !uri.AbsolutePath.StartsWith(ExpectedDownloadPathPrefix, StringComparison.Ordinal) ||
            uri.AbsolutePath.Contains("..", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Invalid FFmpeg download URL origin or path.");
        }

        return uri;
    }

    internal static Uri GetDownloadUri(string version)
    {
        var validatedVersion = ValidateVersion(version);
        var url = $"https://{ExpectedDownloadHost}{ExpectedDownloadPathPrefix}{validatedVersion}/ffmpeg-{validatedVersion}-essentials_build.zip";
        return ValidateDownloadUri(url);
    }

    #region Initialization

    public static bool InitFfmpeg(IArchivePromptService promptService = null, IResourcePathProvider resourcePathProvider = null)
    {
        if (IsInstalled(resourcePathProvider))
            return true;

        var prompts = promptService ?? ArchiveHostDefaults.Current.Prompts;
        var shouldDownload = prompts.Confirm(
            "FFmpeg was not found. Do you wish to download it?",
            "FFmpeg not found",
            ArchivePromptIcon.Question);

        if (!shouldDownload)
            return false;

        return UpdateFfmpeg(prompts, resourcePathProvider, null);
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

    public static bool IsInstalled(IResourcePathProvider resourcePathProvider = null) =>
        File.Exists(GetFfmpegPath(resourcePathProvider)) && File.Exists(GetVersionFile(resourcePathProvider));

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

    public static Task<string> GetLatestVersionAsync(CancellationToken cancellationToken = default) =>
        GetLatestVersionAsync(null, cancellationToken);

    internal static async Task<string> GetLatestVersionAsync(
        IExternalProcessRunner processRunner,
        CancellationToken cancellationToken = default)
    {
        var runner = processRunner ?? ExternalProcessRunner.Default;
        var rawVersion = await runner.DownloadStringAsync(releaseVersionUrl, cancellationToken).ConfigureAwait(false);
        return ValidateVersion(rawVersion?.Trim());
    }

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

    public static bool UpdateFfmpeg(IArchivePromptService promptService = null) =>
        UpdateFfmpeg(promptService, null, null);

    internal static bool UpdateFfmpeg(
        IArchivePromptService promptService,
        IResourcePathProvider resourcePathProvider,
        IExternalProcessRunner processRunner)
    {
        try
        {
            UpdateFfmpegAsync(null, resourcePathProvider, processRunner).GetAwaiter().GetResult();
            return true;
        }
        catch (Exception ex)
        {
            (promptService ?? ArchiveHostDefaults.Current.Prompts).ShowMessage(
                $"Failed to download or install FFmpeg.\n\n{ex.Message}",
                "FFmpeg installation failed",
                ArchivePromptIcon.Error);

            return false;
        }
    }

    public static Task UpdateFfmpegAsync(
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        UpdateFfmpegAsync(progress, null, null, cancellationToken);

    internal static async Task UpdateFfmpegAsync(
        IProgress<OperationProgress> progress,
        IResourcePathProvider resourcePathProvider,
        IExternalProcessRunner processRunner,
        CancellationToken cancellationToken = default)
    {
        var runner = processRunner ?? ExternalProcessRunner.Default;
        var targetResourcesFolder = GetResourcesFolder(resourcePathProvider);
        var targetFfmpegFolder = GetFfmpegFolder(resourcePathProvider);

        await installLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        string tempFolder = null;
        string stagingFolder = null;
        string backupFolder = null;

        try
        {
            progress?.Report(OperationProgress.Indeterminate("Checking latest FFmpeg version..."));
            var version = await GetLatestVersionAsync(runner, cancellationToken).ConfigureAwait(false);
            var downloadUri = GetDownloadUri(version);

            tempFolder = Path.Combine(targetResourcesFolder, $"ffmpeg-temp-{Guid.NewGuid():N}");
            stagingFolder = Path.Combine(targetResourcesFolder, $"ffmpeg-staging-{Guid.NewGuid():N}");
            backupFolder = Path.Combine(targetResourcesFolder, $"ffmpeg-backup-{Guid.NewGuid():N}");

            Directory.CreateDirectory(tempFolder);
            Directory.CreateDirectory(stagingFolder);

            var zipPath = Path.Combine(tempFolder, "ffmpeg.zip");
            var extractedFolder = Path.Combine(tempFolder, "extracted");

            await runner.DownloadFileAsync(
                downloadUri.AbsoluteUri,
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

            var verifyResult = await runner.RunAsync(
                new ExternalProcessRequest(
                    FileName: stagedExecutable,
                    Arguments: ["-version"],
                    WorkingDirectory: stagingFolder,
                    Timeout: TimeSpan.FromSeconds(15)),
                cancellationToken).ConfigureAwait(false);

            if (verifyResult.ExitCode != 0)
                throw new InvalidOperationException("The downloaded FFmpeg executable failed verification.");

            await File.WriteAllTextAsync(Path.Combine(stagingFolder, "version.txt"), version, cancellationToken).ConfigureAwait(false);

            if (Directory.Exists(targetFfmpegFolder))
                Directory.Move(targetFfmpegFolder, backupFolder);

            try
            {
                Directory.Move(stagingFolder, targetFfmpegFolder);
            }
            catch
            {
                if (Directory.Exists(backupFolder) && !Directory.Exists(targetFfmpegFolder))
                    Directory.Move(backupFolder, targetFfmpegFolder);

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
