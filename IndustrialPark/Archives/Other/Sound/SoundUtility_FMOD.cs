using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.SoundUtility;

public static class SoundUtility_FMOD
{
    private static readonly SemaphoreSlim initializationLock = new(1, 1);

    private static string GetResourcesFolder(IResourcePathProvider resourcePathProvider = null) =>
        (resourcePathProvider ?? ArchiveHostDefaults.Current.Resources).ResourcesFolder;

    private static string fsbankDir => Path.Combine(GetResourcesFolder(), "FSBank");
    private static string fsbankPath => Path.Combine(fsbankDir, "fsbank.exe");

    public static bool IsInstalled(IResourcePathProvider resourcePathProvider = null) =>
        File.Exists(Path.Combine(GetResourcesFolder(resourcePathProvider), "FSBank", "fsbank.exe"));

    public static byte[] ConvertSoundToFSB3(
        string fileName,
        int frequency,
        bool forcemono,
        bool compress,
        IArchivePromptService promptService = null,
        IResourcePathProvider resourcePathProvider = null)
    {
        promptService ??= ArchiveHostDefaults.Current.Prompts;
        try
        {
            if (!SoundUtility_ffmpeg.InitFfmpeg(promptService, resourcePathProvider))
                return null;

            return ConvertSoundToFSB3Async(fileName, frequency, forcemono, compress).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            promptService.ShowMessage(
                "Unable to convert sound: " + ex.Message,
                "FSB conversion failed",
                ArchivePromptIcon.Error);

            return null;
        }
    }

    public static async Task<byte[]> ConvertSoundToFSB3Async(
        string fileName,
        int frequency,
        bool forcemono,
        bool compress,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        string tempFolder = null;

        try
        {
            if (!await SoundUtility_ffmpeg.EnsureInstalledAsync(progress, cancellationToken).ConfigureAwait(false))
                return null;

            if (!await EnsureInstalledAsync(cancellationToken).ConfigureAwait(false))
                return null;

            tempFolder = Path.Combine(Path.GetTempPath(), $"FSBConversion_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempFolder);

            string wavPath = Path.Combine(tempFolder, "input.wav");
            string fsbPath = Path.Combine(tempFolder, "output.fsb");
            string listPath = Path.Combine(tempFolder, "list.txt");

            await SoundUtility_ffmpeg.ConvertFfmpegAsync(
                $"-i \"{fileName}\" -ac {(forcemono ? "1" : "2")} -ar {frequency} \"{wavPath}\"",
                cancellationToken).ConfigureAwait(false);

            if (!File.Exists(wavPath))
                throw new InvalidOperationException("FFmpeg did not produce an output file.");

            await File.WriteAllTextAsync(listPath, wavPath, cancellationToken).ConfigureAwait(false);

            await ConvertFSBankAsync(listPath, fsbPath, compress, cancellationToken).ConfigureAwait(false);

            if (!File.Exists(fsbPath))
                throw new InvalidOperationException("FSBank did not produce an output file.");

            return await File.ReadAllBytesAsync(fsbPath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (tempFolder != null)
                SoundUtility_ffmpeg.TryDeleteDirectory(tempFolder);
        }
    }

    #region FSBank initialization

    public static async Task<bool> EnsureInstalledAsync(CancellationToken cancellationToken = default)
    {
        if (IsInstalled())
            return true;

        await initializationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsInstalled())
                return true;

            string archivePath = Path.Combine(GetResourcesFolder(), "FSBank.zip");
            if (!File.Exists(archivePath))
                throw new FileNotFoundException("FSBank archive was not found.", archivePath);

            Directory.CreateDirectory(fsbankDir);
            await Task.Run(() => ZipFile.ExtractToDirectory(archivePath, fsbankDir, overwriteFiles: true), cancellationToken)
                .ConfigureAwait(false);

            if (!File.Exists(fsbankPath))
                throw new InvalidDataException("FSBank.exe was not found after extracting the archive.");

            return true;
        }
        finally
        {
            initializationLock.Release();
        }
    }

    #endregion

    #region FSBank conversion

    private static async Task ConvertFSBankAsync(string inPath, string outPath, bool compress, CancellationToken cancellationToken)
    {
        var result = await ExternalProcessRunner.Default.RunAsync(
            new ExternalProcessRequest(
                FileName: fsbankPath,
                Arguments: ["-o", outPath, inPath, "-p", "gc", "-f", compress ? "gcadpcm" : "pcm", "-h"],
                WorkingDirectory: fsbankDir),
            cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
            throw new InvalidOperationException($"FSBank exited with error code {result.ExitCode}.");
    }

    #endregion
}
