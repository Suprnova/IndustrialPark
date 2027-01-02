using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.SoundUtility;

public static class SoundUtility_PS2VAG
{
    private static readonly SemaphoreSlim initializationLock = new(1, 1);

    private static string GetPs2VagDir(IResourcePathProvider resourcePathProvider = null) =>
        Path.Combine((resourcePathProvider ?? ArchiveHostDefaults.Current.Resources).ResourcesFolder, "PS2VAGTool");

    private static string GetPs2VagPath(IResourcePathProvider resourcePathProvider = null) =>
        Path.Combine(GetPs2VagDir(resourcePathProvider), "AIFF2VAG.exe");

    private static string ps2vagDir => GetPs2VagDir();
    private static string ps2vagPath => GetPs2VagPath();

    private static readonly string ps2vagDownloadUrl = "https://github.com/eurotools/es-ps2-vag-tool/releases/latest/download/AIFF2VAG.exe";

    public static bool IsInstalled(IResourcePathProvider resourcePathProvider = null) => File.Exists(GetPs2VagPath(resourcePathProvider));

    public static byte[] ConvertSoundToPS2VAG(
        string fileName,
        bool looping,
        int samplerate,
        IArchivePromptService promptService = null,
        IResourcePathProvider resourcePathProvider = null)
    {
        var prompts = promptService ?? ArchiveHostDefaults.Current.Prompts;

        try
        {
            if (!SoundUtility_ffmpeg.InitFfmpeg(prompts, resourcePathProvider))
                return null;

            if (!InitPS2VAG(prompts, resourcePathProvider))
                return null;

            return ConvertSoundToPS2VAGAsync(fileName, looping, samplerate).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            prompts.ShowMessage("Unable to convert sound: " + ex);
            return null;
        }
    }

    public static async Task<byte[]> ConvertSoundToPS2VAGAsync(
        string fileName,
        bool looping,
        int samplerate,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        string tempDir = null;

        try
        {
            if (!await SoundUtility_ffmpeg.EnsureInstalledAsync(progress, cancellationToken).ConfigureAwait(false))
                return null;

            if (!await EnsureInstalledAsync(progress, cancellationToken).ConfigureAwait(false))
                return null;

            tempDir = Path.Combine(Path.GetTempPath(), $"PS2VAGConversion_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);

            string wavPath = Path.Combine(tempDir, "input.wav");
            string vagPath = Path.Combine(tempDir, "input.vag");

            await SoundUtility_ffmpeg.ConvertFfmpegAsync(
                $"-i \"{fileName}\" -ac 1 -ar {samplerate} \"{wavPath}\"",
                cancellationToken).ConfigureAwait(false);

            if (!File.Exists(wavPath))
                throw new InvalidOperationException("FFmpeg did not produce the expected WAV file.");

            await ConvertPS2VAGAsync(wavPath, looping, cancellationToken).ConfigureAwait(false);

            if (!File.Exists(vagPath))
                throw new InvalidOperationException("PS2 VAG Tool did not produce the expected VAG file.");

            return await File.ReadAllBytesAsync(vagPath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (tempDir != null)
                SoundUtility_ffmpeg.TryDeleteDirectory(tempDir);
        }
    }

    private static bool InitPS2VAG(IArchivePromptService promptService = null, IResourcePathProvider resourcePathProvider = null)
    {
        if (IsInstalled(resourcePathProvider))
            return true;

        var prompts = promptService ?? ArchiveHostDefaults.Current.Prompts;
        var shouldDownload = prompts.Confirm(
            "PS2 VAG Tool not found. Do you wish to download it?",
            "PS2 VAG Tool not found",
            ArchivePromptIcon.Error);

        if (!shouldDownload)
            return false;

        try
        {
            DownloadPS2VAGToolAsync().GetAwaiter().GetResult();
            return IsInstalled(resourcePathProvider);
        }
        catch (Exception ex)
        {
            prompts.ShowMessage("Unable to download PS2 VAG Tool: " + ex.Message);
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

            await DownloadPS2VAGToolAsync(progress, cancellationToken).ConfigureAwait(false);
            return IsInstalled();
        }
        finally
        {
            initializationLock.Release();
        }
    }

    private static async Task ConvertPS2VAGAsync(string inPath, bool looping, CancellationToken cancellationToken)
    {
        var result = await ExternalProcessRunner.Default.RunAsync(
            new ExternalProcessRequest(
                FileName: ps2vagPath,
                Arguments: [inPath, looping ? "-L" : "-1"],
                WorkingDirectory: ps2vagDir),
            cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
            throw new InvalidOperationException($"PS2 VAG Tool exited with code {result.ExitCode}.");
    }

    public static async Task DownloadPS2VAGToolAsync(
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        string tempPath = ps2vagPath + $".{Guid.NewGuid():N}.download";

        try
        {
            Directory.CreateDirectory(ps2vagDir);

            await ExternalProcessRunner.Default.DownloadFileAsync(
                ps2vagDownloadUrl,
                tempPath,
                progress,
                cancellationToken).ConfigureAwait(false);

            if (!File.Exists(tempPath) || new FileInfo(tempPath).Length == 0)
                throw new InvalidDataException("The downloaded PS2 VAG Tool file is empty.");

            File.Move(tempPath, ps2vagPath, true);
        }
        finally
        {
            SoundUtility_ffmpeg.TryDeleteFile(tempPath);
        }
    }
}
