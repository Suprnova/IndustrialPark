using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.SoundUtility;

public static class SoundUtility_XboxADPCM
{
    private static readonly SemaphoreSlim initializationLock = new(1, 1);

    private static string GetXboxAdpcmDir(IResourcePathProvider resourcePathProvider = null) =>
        Path.Combine((resourcePathProvider ?? ArchiveHostDefaults.Current.Resources).ResourcesFolder, "XboxADPCM");

    private static string GetXboxAdpcmPath(IResourcePathProvider resourcePathProvider = null) =>
        Path.Combine(GetXboxAdpcmDir(resourcePathProvider), "XboxADPCM.exe");

    private static string xboxadpcmDir => GetXboxAdpcmDir();
    private static string xboxadpcmPath => GetXboxAdpcmPath();

    private static readonly string xboxadpcmDownloadUrl = "https://github.com/Sergeanur/XboxADPCM/releases/latest/download/XboxADPCM.exe";

    public static bool IsInstalled(IResourcePathProvider resourcePathProvider = null) => File.Exists(GetXboxAdpcmPath(resourcePathProvider));

    public static byte[] ConvertSoundToXboxADPCM(
        string fileName,
        bool compress,
        bool forcemono,
        int samplerate,
        IArchivePromptService promptService = null,
        IResourcePathProvider resourcePathProvider = null)
    {
        var prompts = promptService ?? ArchiveHostDefaults.Current.Prompts;

        try
        {
            if (!SoundUtility_ffmpeg.InitFfmpeg(prompts, resourcePathProvider))
                return null;

            if (compress && !InitXboxADPCM(prompts, resourcePathProvider))
                return null;

            return ConvertSoundToXboxADPCMAsync(fileName, compress, forcemono, samplerate).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            prompts.ShowMessage("Unable to convert sound: " + ex);
            return null;
        }
    }

    public static async Task<byte[]> ConvertSoundToXboxADPCMAsync(
        string fileName,
        bool compress,
        bool forcemono,
        int samplerate,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        string tempDir = null;

        try
        {
            if (!await SoundUtility_ffmpeg.EnsureInstalledAsync(progress, cancellationToken).ConfigureAwait(false))
                return null;

            tempDir = Path.Combine(Path.GetTempPath(), $"XboxADPCMConversion_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);

            string wavPath = Path.Combine(tempDir, "input.wav");

            await SoundUtility_ffmpeg.ConvertFfmpegAsync(
                $"-i \"{fileName}\" -bitexact -map_metadata -1 -ac {(forcemono ? "1" : "2")} -ar {samplerate} \"{wavPath}\"",
                cancellationToken).ConfigureAwait(false);

            if (!File.Exists(wavPath))
                throw new InvalidOperationException("FFmpeg did not produce the expected WAV file.");

            if (!compress)
                return await File.ReadAllBytesAsync(wavPath, cancellationToken).ConfigureAwait(false);

            if (!await EnsureInstalledAsync(progress, cancellationToken).ConfigureAwait(false))
                return null;

            string outputPath = Path.Combine(tempDir, "output.wav");

            await ConvertXboxADPCMAsync(wavPath, outputPath, cancellationToken).ConfigureAwait(false);

            if (!File.Exists(outputPath))
                throw new InvalidOperationException("XboxADPCM did not produce the expected output file.");

            return await File.ReadAllBytesAsync(outputPath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (tempDir != null)
                SoundUtility_ffmpeg.TryDeleteDirectory(tempDir);
        }
    }

    private static bool InitXboxADPCM(IArchivePromptService promptService = null, IResourcePathProvider resourcePathProvider = null)
    {
        if (IsInstalled(resourcePathProvider))
            return true;

        var prompts = promptService ?? ArchiveHostDefaults.Current.Prompts;
        var shouldDownload = prompts.Confirm(
            "XboxADPCM not found. Do you wish to download it?",
            "XboxADPCM not found",
            ArchivePromptIcon.Error);

        if (!shouldDownload)
            return false;

        try
        {
            DownloadXboxADPCMAsync().GetAwaiter().GetResult();
            return IsInstalled(resourcePathProvider);
        }
        catch (Exception ex)
        {
            prompts.ShowMessage("Unable to download XboxADPCM: " + ex.Message);
            return false;
        }
    }

    public static async Task<bool> EnsureInstalledAsync(
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        if (IsInstalled())
            return true;

        await initializationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsInstalled())
                return true;

            await DownloadXboxADPCMAsync(progress, cancellationToken).ConfigureAwait(false);
            return IsInstalled();
        }
        finally
        {
            initializationLock.Release();
        }
    }

    private static async Task ConvertXboxADPCMAsync(string inPath, string outPath, CancellationToken cancellationToken)
    {
        var result = await ExternalProcessRunner.Default.RunAsync(
            new ExternalProcessRequest(
                FileName: xboxadpcmPath,
                Arguments: [inPath, outPath],
                WorkingDirectory: xboxadpcmDir),
            cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
            throw new InvalidOperationException($"XboxADPCM exited with code {result.ExitCode}.");
    }

    public static async Task DownloadXboxADPCMAsync(
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        string tempPath = xboxadpcmPath + $".{Guid.NewGuid():N}.download";

        try
        {
            Directory.CreateDirectory(xboxadpcmDir);

            await ExternalProcessRunner.Default.DownloadFileAsync(
                xboxadpcmDownloadUrl,
                tempPath,
                progress,
                cancellationToken).ConfigureAwait(false);

            if (!File.Exists(tempPath) || new FileInfo(tempPath).Length == 0)
                throw new InvalidDataException("The downloaded XboxADPCM file is empty.");

            File.Move(tempPath, xboxadpcmPath, true);
        }
        finally
        {
            SoundUtility_ffmpeg.TryDeleteFile(tempPath);
        }
    }
}
