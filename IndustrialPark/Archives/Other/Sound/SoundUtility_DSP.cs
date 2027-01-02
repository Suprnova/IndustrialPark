using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.SoundUtility;

public static class SoundUtility_DSP
{
    private static readonly SemaphoreSlim initializationLock = new(1, 1);

    private static string GetResourcesFolder(IResourcePathProvider resourcePathProvider = null) =>
        (resourcePathProvider ?? ArchiveHostDefaults.Current.Resources).ResourcesFolder;

    private static string vgaudioDir => Path.Combine(GetResourcesFolder(), "VGAudio");
    private static string vgaudioPath => Path.Combine(vgaudioDir, "VGAudioCli.exe");

    private static readonly string vgaudioDownloadUrl = "https://github.com/Thealexbarney/VGAudio/releases/download/v2.2.1/VGAudioCli.exe";

    public static bool IsInstalled(IResourcePathProvider resourcePathProvider = null) =>
        File.Exists(Path.Combine(GetResourcesFolder(resourcePathProvider), "VGAudio", "VGAudioCli.exe"));

    public static byte[] ConvertSoundToDSP(
        string fileName,
        int samplerate,
        IArchivePromptService promptService = null,
        IResourcePathProvider resourcePathProvider = null)
    {
        promptService ??= ArchiveHostDefaults.Current.Prompts;
        try
        {
            if (!SoundUtility_ffmpeg.InitFfmpeg(promptService, resourcePathProvider))
                return null;

            if (!InitVGAudio(promptService, resourcePathProvider))
                return null;

            return ConvertSoundToDSPAsync(fileName, samplerate).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            promptService.ShowMessage(
                "Unable to convert sound: " + ex.Message,
                "DSP conversion failed",
                ArchivePromptIcon.Error);

            return null;
        }
    }

    public static async Task<byte[]> ConvertSoundToDSPAsync(
        string fileName,
        int samplerate,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        string tempFolder = null;

        try
        {
            if (!await SoundUtility_ffmpeg.EnsureInstalledAsync(progress, cancellationToken).ConfigureAwait(false))
                return null;

            if (!await EnsureInstalledAsync(progress, cancellationToken).ConfigureAwait(false))
                return null;

            tempFolder = Path.Combine(Path.GetTempPath(), $"DSPConversion_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempFolder);

            string wavPath = Path.Combine(tempFolder, "input.wav");
            string dspPath = Path.Combine(tempFolder, "output.dsp");

            await SoundUtility_ffmpeg.ConvertFfmpegAsync(
                $"-i \"{fileName}\" -ac 1 -ar {samplerate} \"{wavPath}\"",
                cancellationToken).ConfigureAwait(false);

            if (!File.Exists(wavPath))
                throw new InvalidOperationException("FFmpeg did not produce an output file.");

            await ConvertVGAudioAsync(wavPath, dspPath, cancellationToken).ConfigureAwait(false);

            if (!File.Exists(dspPath))
                throw new InvalidOperationException("VGAudio did not produce an output file.");

            return await File.ReadAllBytesAsync(dspPath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (tempFolder != null)
                SoundUtility_ffmpeg.TryDeleteDirectory(tempFolder);
        }
    }

    #region VGAudio initialization

    private static bool InitVGAudio(
        IArchivePromptService promptService = null,
        IResourcePathProvider resourcePathProvider = null)
    {
        if (IsInstalled(resourcePathProvider))
            return true;

        promptService ??= ArchiveHostDefaults.Current.Prompts;

        if (!promptService.Confirm(
            "VGAudio not found. Do you wish to download it?",
            "VGAudio not found",
            ArchivePromptIcon.Question))
            return false;

        try
        {
            DownloadVGAudioAsync().GetAwaiter().GetResult();
            return IsInstalled(resourcePathProvider);
        }
        catch (Exception ex)
        {
            promptService.ShowMessage(
                "Unable to download VGAudio: " + ex.Message,
                "VGAudio download failed",
                ArchivePromptIcon.Error);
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

            await DownloadVGAudioAsync(progress, cancellationToken).ConfigureAwait(false);
            return IsInstalled();
        }
        finally
        {
            initializationLock.Release();
        }
    }

    #endregion

    #region VGAudio conversion

    private static async Task ConvertVGAudioAsync(string inPath, string outPath, CancellationToken cancellationToken)
    {
        var result = await ExternalProcessRunner.Default.RunAsync(
            new ExternalProcessRequest(
                FileName: vgaudioPath,
                Arguments: [inPath, outPath, "-f", "gcadpcm"],
                WorkingDirectory: vgaudioDir),
            cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
            throw new InvalidOperationException($"VGAudio exited with error code {result.ExitCode}.");
    }

    #endregion

    #region VGAudio download

    public static async Task DownloadVGAudioAsync(
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        string tempPath = vgaudioPath + $".{Guid.NewGuid():N}.download";

        try
        {
            Directory.CreateDirectory(vgaudioDir);

            await ExternalProcessRunner.Default.DownloadFileAsync(
                vgaudioDownloadUrl,
                tempPath,
                progress,
                cancellationToken).ConfigureAwait(false);

            if (!File.Exists(tempPath) || new FileInfo(tempPath).Length == 0)
                throw new InvalidDataException("The downloaded VGAudio executable is empty.");

            File.Move(tempPath, vgaudioPath, true);
        }
        finally
        {
            SoundUtility_ffmpeg.TryDeleteFile(tempPath);
        }
    }

    #endregion
}

